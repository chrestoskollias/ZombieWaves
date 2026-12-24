using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using ZombieWaves.Combat;
using ZombieWaves.Interaction;
using ZombieWaves.Level;
using ZombieWaves.Player;
using ZombieWaves.PowerUps;
using ZombieWaves.Rounds;
using ZombieWaves.Weapons;
using ZombieWaves.Zombies;

namespace ZombieWaves.Net
{
    public struct RoundNet : INetworkSerializeByMemcpy, IEquatable<RoundNet>
    {
        public int Phase, Round, Total, Left;
        public double EndsAt; // session clock
        public bool Equals(RoundNet o) => Phase == o.Phase && Round == o.Round && Total == o.Total && Left == o.Left && Math.Abs(EndsAt - o.EndsAt) < 0.25;
    }

    public struct BoxNet : INetworkSerializeByMemcpy, IEquatable<BoxNet>
    {
        public byte State, Owner, Weapon;
        public bool Equals(BoxNet o) => State == o.State && Owner == o.Owner && Weapon == o.Weapon;
    }

    public struct GunNet : INetworkSerializeByMemcpy, IEquatable<GunNet>
    {
        public byte Operator;
        public short Magazine, Reserve;
        public bool Equals(GunNet o) => Operator == o.Operator && Magazine == o.Magazine && Reserve == o.Reserve;
    }

    public struct ZombieSnap : INetworkSerializeByMemcpy
    {
        public Vector3 Position;
        public float Yaw;
        public ushort Id;
    }

    public struct ZombieSpawnMsg : INetworkSerializeByMemcpy
    {
        public Vector3 Position;
        public float Yaw, MoveSpeed;
        public ushort Id;
        public byte Type;
    }

    public struct HitMsg : INetworkSerializeByMemcpy
    {
        public Vector3 Point, Direction;
        public float Amount;
        public ushort Zombie;
        public sbyte Hitbox;
        public byte Head;
        public FixedString32Bytes Weapon;
    }

    /// <summary>
    /// Everything in the arena that both players share, kept the same on both PCs. The host runs the zombies, rounds,
    /// doors, boards, mystery box, .50 cal and power-up drops with the normal scripts and sends what happens;
    /// the guest shows it, and asks the host when it wants to use something shared.
    /// Lives in the Arena scene and does nothing when playing alone.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public class NetWorld : NetworkBehaviour
    {
        public static NetWorld Instance { get; private set; }
        private const byte Nobody = 255;
        private const float SnapInterval = 1f / 15f;

        [SerializeField] private PlayerController playerPrefab;
        [Tooltip("Every gun in the game. The order is the gun's number on the network.")]
        [SerializeField] private WeaponDefinition[] weapons = new WeaponDefinition[0];
        [SerializeField] private ZombieDefinition[] zombieTypes = new ZombieDefinition[0];

        private readonly NetworkVariable<RoundNet> round = new NetworkVariable<RoundNet>();
        private readonly NetworkVariable<uint> doorsOpen = new NetworkVariable<uint>();
        private readonly NetworkVariable<ulong> boards = new NetworkVariable<ulong>();
        private readonly NetworkVariable<BoxNet> box = new NetworkVariable<BoxNet>();
        private readonly NetworkVariable<GunNet> gun = new NetworkVariable<GunNet>();

        private RoundManager rounds;
        private ZombieSpawner spawner;
        private PowerUpManager powerUps;
        private MysteryBox theBox;
        private MountedGun theGun;
        private readonly List<BuyableDoor> doors = new List<BuyableDoor>();
        private readonly List<Barricade> barricades = new List<Barricade>();
        public ReviveMachine ReviveMachine { get; private set; }
        private UpgradeMachine forge;

        public PlayerController PlayerPrefab => playerPrefab;
        public byte WeaponIndex(WeaponDefinition d) { int i = d != null ? Array.IndexOf(weapons, d) : -1; return i < 0 ? Nobody : (byte)i; }
        public WeaponDefinition WeaponAt(byte i) => i < weapons.Length ? weapons[i] : null;

        // ================================================================== setup

        private void Awake()
        {
            Instance = this;
            rounds = Find<RoundManager>();
            spawner = Find<ZombieSpawner>();
            powerUps = Find<PowerUpManager>();
            theBox = Find<MysteryBox>();
            theGun = Find<MountedGun>();
            ReviveMachine = Find<ReviveMachine>();
            forge = Find<UpgradeMachine>();
            doors.AddRange(FindAll<BuyableDoor>());
            barricades.AddRange(FindAll<Barricade>());
        }

        private T Find<T>() where T : Component { var l = FindAll<T>(); return l.Count > 0 ? l[0] : null; }

        /// <summary>All of a kind in this scene, sorted by name so both PCs number them the same.</summary>
        private List<T> FindAll<T>() where T : Component
        {
            var list = new List<T>();
            foreach (var c in FindObjectsByType<T>(FindObjectsInactive.Exclude)) if (c.gameObject.scene == gameObject.scene) list.Add(c);
            list.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            return list;
        }

        public PlayerController FindLocalPlayer()
        {
            foreach (var ph in PlayerHealth.All) if (ph != null && !ph.Remote) return ph.GetComponent<PlayerController>();
            return null;
        }

        public void PlaceAtSpawn(PlayerController pc, int slot)
        {
            var spawns = FindAll<SpawnPoint>().FindAll(s => s.kind == SpawnPoint.SpawnKind.Player);
            if (spawns.Count == 0) return;
            var sp = spawns[slot % spawns.Count].transform;
            pc.Motor.Teleport(sp.position + Vector3.up * 0.05f, sp.rotation);
            pc.Look.SetLookRotation(sp.eulerAngles.y, 0f);
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer)
            {
                spawner.ZombieKilled += OnZombieKilled;
                spawner.Returned += OnZombieReturned;
                powerUps.Dropped += OnDropped;
                powerUps.Collected += OnCollected;
                rounds.NewGame += OnNewGame;
                NetworkManager.OnClientDisconnectCallback += OnClientGone;
            }
        }

        public override void OnNetworkDespawn()
        {
            if (IsServer)
            {
                spawner.ZombieKilled -= OnZombieKilled;
                spawner.Returned -= OnZombieReturned;
                powerUps.Dropped -= OnDropped;
                powerUps.Collected -= OnCollected;
                rounds.NewGame -= OnNewGame;
                NetworkManager.OnClientDisconnectCallback -= OnClientGone;
            }
        }

        public override void OnDestroy()
        {
            if (Instance == this) Instance = null;
            base.OnDestroy();
        }

        // Guests whose arena is loaded and who have been told about everything already in it.
        private readonly List<ulong> ready = new List<ulong>();
        private RpcParams Guests => RpcTarget.Group(ready, RpcTargetUse.Temp);
        private bool AnyGuest => ready.Count > 0;
        private bool saidHello;

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void HelloRpc(RpcParams p = default)
        {
            ulong id = p.Receive.SenderClientId;
            if (!ready.Contains(id)) ready.Add(id);
            var to = RpcTarget.Single(id, RpcTargetUse.Temp);
            foreach (var kv in idOf)
                if (kv.Key != null && !kv.Key.IsDead) SpawnZombieRpc(SpawnMsg(kv.Key, kv.Value), RpcTarget.Single(id, RpcTargetUse.Temp));
            foreach (var kv in dropped)
                if (kv.Value != null) DropRpc(kv.Key, (byte)kv.Value.Type, kv.Value.transform.position, kv.Value.TimeLeft, RpcTarget.Single(id, RpcTargetUse.Temp));
            TimersRpc(powerUps.DoublePointsLeft, powerUps.InstantKillLeft, RpcTarget.Single(id, RpcTargetUse.Temp));
            // both are in: the count-down to round 1 starts over, so nobody misses the beginning
            if (rounds.CurrentPhase == RoundManager.Phase.Starting) rounds.BeginGame();
        }

        private void OnClientGone(ulong id) => ready.Remove(id);

        /// <summary>The other player left: whatever they were holding is free again.</summary>
        public void PlayerGone(PlayerController body)
        {
            if (theGun != null && theGun.Operator == body) theGun.RemoteMan(null);
            if (IsServer && theBox != null && theBox.Owner == body && theBox.State == MysteryBox.BoxState.Offering) theBox.ResetBox();
        }

        private void Update()
        {
            if (!IsSpawned) return;
            if (IsServer) HostUpdate(); else GuestUpdate();
        }

        // ================================================================== host

        private readonly Dictionary<ZombieController, ushort> idOf = new Dictionary<ZombieController, ushort>();
        private readonly Dictionary<ushort, ZombieController> zombies = new Dictionary<ushort, ZombieController>();
        private readonly List<ZombieSnap> snaps = new List<ZombieSnap>();
        private ushort nextZombieId = 1;
        private float nextSnap;

        public ushort ZombieId(GameObject go)
        {
            var z = go != null ? go.GetComponent<ZombieController>() : null;
            return z != null && idOf.TryGetValue(z, out var id) ? id : (ushort)0;
        }

        public ZombieController ZombieById(ushort id) => zombies.TryGetValue(id, out var z) ? z : null;
        public IReadOnlyDictionary<ushort, ZombieController> Zombies => zombies;

        private void HostUpdate()
        {
            var active = spawner.Active;
            for (int i = 0; i < active.Count; i++)
                if (active[i] != null && !active[i].IsDead) Register(active[i]);

            if (AnyGuest && Time.unscaledTime >= nextSnap)
            {
                nextSnap = Time.unscaledTime + SnapInterval;
                snaps.Clear();
                foreach (var kv in idOf)
                    if (kv.Key != null && !kv.Key.IsDead)
                        snaps.Add(new ZombieSnap { Id = kv.Value, Position = kv.Key.transform.position, Yaw = kv.Key.transform.eulerAngles.y });
                // 40 fit in one packet
                for (int i = 0; i < snaps.Count; i += 40)
                    SnapsRpc(Online.SendTime, snaps.GetRange(i, Mathf.Min(40, snaps.Count - i)).ToArray(), Guests);
            }

            round.Value = new RoundNet
            {
                Phase = (int)rounds.CurrentPhase, Round = rounds.Round, Total = rounds.ZombiesThisRound, Left = rounds.ZombiesLeft,
                EndsAt = NetworkManager.ServerTime.Time + rounds.PhaseTimeLeft
            };

            uint d = 0;
            for (int i = 0; i < doors.Count; i++) if (doors[i].IsOpen) d |= 1u << i;
            doorsOpen.Value = d;

            ulong b = 0;
            for (int i = 0; i < barricades.Count && i < 8; i++) b |= (ulong)barricades[i].BoardMask << (i * 8);
            boards.Value = b;

            if (theBox != null)
                box.Value = new BoxNet { State = (byte)theBox.State, Owner = SlotOf(theBox.Owner), Weapon = WeaponIndex(theBox.Result) };

            if (theGun != null)
                gun.Value = new GunNet { Operator = SlotOf(theGun.Operator), Magazine = (short)theGun.Ammo.AmmoInMagazine, Reserve = (short)theGun.Ammo.ReserveAmmo };
        }

        private static byte SlotOf(PlayerController pc)
        {
            if (pc == null) return Nobody;
            foreach (var p in NetPlayer.All) if (p != null && p.Body == pc) return (byte)p.Slot;
            return 0;
        }

        private static PlayerController BodyOf(byte slot)
        {
            var p = slot == Nobody ? null : NetPlayer.BySlot(slot);
            return p != null ? p.Body : null;
        }

        private ushort Register(ZombieController z)
        {
            if (idOf.TryGetValue(z, out var id)) return id;
            id = nextZombieId++;
            if (nextZombieId == 0) nextZombieId = 1;
            idOf[z] = id;
            zombies[id] = z;
            z.AnimPlayed += OnZombieAnim;
            if (AnyGuest) SpawnZombieRpc(SpawnMsg(z, id), Guests);
            return id;
        }

        private void Forget(ZombieController z)
        {
            if (!idOf.TryGetValue(z, out var id)) return;
            z.AnimPlayed -= OnZombieAnim;
            idOf.Remove(z);
            zombies.Remove(id);
        }

        private ZombieSpawnMsg SpawnMsg(ZombieController z, ushort id) => new ZombieSpawnMsg
        {
            Id = id, Type = (byte)Mathf.Max(0, Array.IndexOf(zombieTypes, z.Definition)), Position = z.transform.position,
            Yaw = z.transform.eulerAngles.y, MoveSpeed = z.MoveSpeed
        };

        private void OnZombieAnim(ZombieController z, int hash, float fade)
        {
            if (!AnyGuest || z.IsDead || !idOf.TryGetValue(z, out var id)) return;
            int window = z.TargetBarricade != null ? barricades.IndexOf(z.TargetBarricade) : -1;
            ZombieAnimRpc(id, hash, fade, (sbyte)window, z.transform.position, z.transform.eulerAngles.y, Guests);
        }

        private void OnZombieKilled(ZombieController z, DamageInfo info)
        {
            ushort id = Register(z);
            if (AnyGuest)
            {
                var cuts = new List<byte>();
                if (z.Gore != null) foreach (var c in z.Gore.LastCuts) cuts.Add((byte)c);
                float frame = z.Gore != null ? z.Gore.FrameDamage : info.Amount;
                ZombieDiedRpc(ToMsg(z, id, info), frame, SlotOf(info.Source != null ? info.Source.GetComponentInParent<PlayerController>() : null), cuts.ToArray(), Guests);
            }
            Forget(z);
        }

        private void OnZombieReturned(ZombieController z)
        {
            if (!idOf.TryGetValue(z, out var id)) return; // died normally: the guest's copy goes by itself
            Forget(z);
            if (AnyGuest) ZombieGoneRpc(id, Guests);
        }

        private static HitMsg ToMsg(ZombieController z, ushort id, DamageInfo info) => new HitMsg
        {
            Zombie = id, Amount = info.Amount, Point = info.Point, Direction = info.Direction, Head = (byte)(info.IsHeadshot ? 1 : 0),
            Hitbox = (sbyte)z.HitboxIndex(info.HitPart), Weapon = info.WeaponId ?? ""
        };

        private static DamageInfo FromMsg(ZombieController z, in HitMsg m, GameObject source) =>
            new DamageInfo(m.Amount, m.Point, m.Direction, source, m.Weapon.Length > 0 ? m.Weapon.ToString() : null, m.Head != 0) { HitPart = z.HitboxAt(m.Hitbox) };

        // ================================================================== guest: zombies

        private RoundNet shownRound;
        private bool roundShown;
        private BoxNet shownBox;
        private GunNet shownGun;
        private bool manning;

        private void GuestUpdate()
        {
            if (!saidHello)
            {
                if (NetPlayer.Local == null || NetPlayer.Local.Body == null) return;
                saidHello = true;
                HelloRpc();
            }

            var r = round.Value;
            if (!roundShown || !r.Equals(shownRound))
            {
                rounds.RemoteRound((RoundManager.Phase)r.Phase, r.Round, r.Total, r.Left, Mathf.Max(0f, (float)(r.EndsAt - NetworkManager.ServerTime.Time)), !roundShown);
                shownRound = r;
                roundShown = true;
            }

            for (int i = 0; i < doors.Count; i++)
            {
                bool open = (doorsOpen.Value & (1u << i)) != 0;
                if (open == doors[i].IsOpen) continue;
                if (open) doors[i].Open(); else doors[i].ResetClosed();
            }
            for (int i = 0; i < barricades.Count && i < 8; i++) barricades[i].RemoteBoards((byte)(boards.Value >> (i * 8)));

            if (theBox != null && !box.Value.Equals(shownBox))
            {
                shownBox = box.Value;
                theBox.RemoteState((MysteryBox.BoxState)shownBox.State, BodyOf(shownBox.Owner), WeaponAt(shownBox.Weapon));
            }
            if (theGun != null) GuestGun();
        }

        private void GuestGun()
        {
            var g = gun.Value;
            var me = NetPlayer.Local.Body;
            if (theGun.Operator == me) { manning = true; return; }
            if (manning)
            {
                manning = false; // stepped off, or knocked down
                LeaveGunRpc((short)theGun.Ammo.AmmoInMagazine, (short)theGun.Ammo.ReserveAmmo);
                shownGun = g;
                return;
            }
            var other = g.Operator == Online.LocalSlot ? null : BodyOf(g.Operator);
            if (theGun.Operator != other) theGun.RemoteMan(other);
            if (g.Equals(shownGun) || g.Operator == Online.LocalSlot) return;
            shownGun = g;
            theGun.Ammo.AmmoInMagazine = g.Magazine;
            theGun.Ammo.ReserveAmmo = g.Reserve;
        }

        [Rpc(SendTo.SpecifiedInParams)]
        private void SpawnZombieRpc(ZombieSpawnMsg m, RpcParams p = default)
        {
            if (zombies.ContainsKey(m.Id) || m.Type >= zombieTypes.Length) return;
            var z = spawner.SpawnPuppet(zombieTypes[m.Type], m.Position, Quaternion.Euler(0f, m.Yaw, 0f), m.MoveSpeed);
            if (z == null) return;
            zombies[m.Id] = z;
            idOf[z] = m.Id;
            ushort id = m.Id;
            z.Health.Forward = info => { if (IsSpawned) HitZombieRpc(ToMsg(z, id, info)); return true; };
            z.StunForward -= OnStunForward;
            z.StunForward += OnStunForward;
        }

        [Rpc(SendTo.SpecifiedInParams, Delivery = RpcDelivery.Unreliable)]
        private void SnapsRpc(double time, ZombieSnap[] list, RpcParams p = default)
        {
            foreach (var s in list)
                if (zombies.TryGetValue(s.Id, out var z) && z != null) z.PuppetPose(time, s.Position, s.Yaw);
        }

        [Rpc(SendTo.SpecifiedInParams)]
        private void ZombieAnimRpc(ushort id, int hash, float fade, sbyte window, Vector3 pos, float yaw, RpcParams p = default)
        {
            if (!zombies.TryGetValue(id, out var z) || z == null) return;
            z.PuppetAnim(hash, fade, window >= 0 && window < barricades.Count ? barricades[window] : null, pos, yaw);
        }

        [Rpc(SendTo.SpecifiedInParams)]
        private void ZombieDiedRpc(HitMsg m, float frameDamage, byte killer, byte[] cuts, RpcParams p = default)
        {
            if (!zombies.TryGetValue(m.Zombie, out var z) || z == null) return;
            var body = BodyOf(killer);
            var list = new List<GoreCut>();
            foreach (var c in cuts) list.Add((GoreCut)c);
            zombies.Remove(m.Zombie);
            idOf.Remove(z);
            z.KillPuppet(FromMsg(z, m, body != null ? body.gameObject : null), frameDamage, list);
        }

        [Rpc(SendTo.SpecifiedInParams)]
        private void ZombieGoneRpc(ushort id, RpcParams p = default)
        {
            if (!zombies.TryGetValue(id, out var z) || z == null) return;
            zombies.Remove(id);
            idOf.Remove(z);
            z.Despawn();
        }

        // ---- the guest's hits, decided by the host

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void HitZombieRpc(HitMsg m, RpcParams p = default)
        {
            var z = ZombieById(m.Zombie);
            var by = NetPlayer.ByClient(p.Receive.SenderClientId);
            if (z == null || z.IsDead || by == null || by.Body == null) return;
            z.Health.TakeDamage(FromMsg(z, m, by.Body.gameObject)); // points and the kill go back through the player's body
        }

        private void OnStunForward(ZombieController z, float seconds)
        {
            if (IsSpawned && idOf.TryGetValue(z, out var id)) StunZombieRpc(id, seconds);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void StunZombieRpc(ushort id, float seconds) { var z = ZombieById(id); if (z != null) z.Stun(seconds); }

        // ================================================================== power-ups

        private readonly Dictionary<ushort, PowerUpPickup> dropped = new Dictionary<ushort, PowerUpPickup>();
        private ushort nextDropId = 1;

        private void OnDropped(PowerUpPickup p)
        {
            ushort id = nextDropId++;
            dropped[id] = p;
            if (AnyGuest) DropRpc(id, (byte)p.Type, p.transform.position, p.TimeLeft, Guests);
        }

        private void OnCollected(PowerUpType type, PlayerController by)
        {
            ushort id = 0;
            foreach (var kv in dropped)
            {
                bool there = false;
                foreach (var q in powerUps.Pickups) if (q == kv.Value) there = true;
                if (!there && !ReferenceEquals(kv.Value, null) && kv.Value.Type == type) id = kv.Key;
            }
            dropped.Remove(id);
            if (AnyGuest) CollectRpc(id, (byte)type, Guests);
        }

        [Rpc(SendTo.SpecifiedInParams)]
        private void DropRpc(ushort id, byte type, Vector3 at, float timeLeft, RpcParams p = default) =>
            dropped[id] = powerUps.RemoteDrop((PowerUpType)type, at, timeLeft);

        [Rpc(SendTo.SpecifiedInParams)]
        private void CollectRpc(ushort id, byte type, RpcParams p = default)
        {
            dropped.TryGetValue(id, out var pick);
            dropped.Remove(id);
            powerUps.RemoteCollect(pick, (PowerUpType)type);
        }

        [Rpc(SendTo.SpecifiedInParams)]
        private void TimersRpc(float doublePoints, float instantKill, RpcParams p = default) => powerUps.RemoteTimers(doublePoints, instantKill);

        // ================================================================== new game

        private void OnNewGame() { dropped.Clear(); if (AnyGuest) NewGameRpc(Guests); }

        [Rpc(SendTo.SpecifiedInParams)]
        private void NewGameRpc(RpcParams p = default) { dropped.Clear(); rounds.RemoteNewGame(); }

        /// <summary>The guest pressed Enter on the game-over screen.</summary>
        public static void AskRestart() { if (Instance != null && Instance.IsSpawned) Instance.RestartRpc(); }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void RestartRpc() { if (rounds.CurrentPhase == RoundManager.Phase.GameOver) rounds.Restart(); }

        // ================================================================== using shared things

        /// <summary>Uses something the online way. False = not shared (or playing alone): use it directly.</summary>
        public static bool Intercept(IInteractable what, PlayerController player)
        {
            if (what == null || !Online.Active || Instance == null || !Instance.IsSpawned) return false;
            return Instance.Use(what, player);
        }

        private bool Use(IInteractable what, PlayerController player)
        {
            var points = player.GetComponent<PlayerPoints>();
            switch (what)
            {
                case ReviveMachine machine:
                {
                    if (!machine.CanInteract(player) || !points.TrySpend(machine.Cost)) return true;
                    int n = 0;
                    foreach (var p in NetPlayer.All)
                        if (p != null && !p.IsOwner && p.Body != null && p.BodyHealth.State != PlayerHealth.LifeState.Alive) p.BringBackRpc(n++);
                    machine.NoteBought(player, n);
                    return true;
                }
                case UpgradeMachine f:
                    if (f.CanInteract(player)) ForgeUsedRpc();
                    return false;
            }
            if (IsServer) return false; // the host's own scripts decide, and what changed is sent out

            switch (what)
            {
                case BuyableDoor door:
                    if (door.CanInteract(player) && points.TrySpend(door.Cost)) BuyDoorRpc((byte)doors.IndexOf(door));
                    return true;
                case Barricade b:
                    if (b.CanInteract(player)) RepairRpc((byte)barricades.IndexOf(b));
                    return true;
                case MysteryBox m:
                    if (!m.CanInteract(player)) return true;
                    if (m.State == MysteryBox.BoxState.Idle)
                    {
                        if (Time.time >= boxAskedUntil && points.TrySpend(m.Cost)) { boxAskedUntil = Time.time + 1f; SpinBoxRpc(); }
                    }
                    else
                    {
                        player.GetComponent<WeaponInventory>().Give(m.Result);
                        m.FinishTaking();
                        TakeGunRpc();
                    }
                    return true;
                case MountedGun g:
                    if (g.Operator == player) g.Dismount(); // noticed in GuestGun, which tells the host
                    else if (g.Operator != null) { }
                    else if (g.NeedsRearm)
                    {
                        if (points.TrySpend(g.RearmCost)) { g.Ammo.RefillAll(); RearmRpc(); }
                    }
                    else if (g.CanMan(player, out _)) ManGunRpc();
                    return true;
            }
            return false;
        }

        private float boxAskedUntil;

        [Rpc(SendTo.NotMe, InvokePermission = RpcInvokePermission.Everyone)]
        private void ForgeUsedRpc() { if (forge != null) forge.ShowWorking(); }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void BuyDoorRpc(byte i, RpcParams p = default)
        {
            var by = NetPlayer.ByClient(p.Receive.SenderClientId);
            if (i >= doors.Count || by == null) return;
            if (doors[i].IsOpen) by.RefundRpc(doors[i].Cost);
            else doors[i].Open(by.Body);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void RepairRpc(byte i, RpcParams p = default)
        {
            var by = NetPlayer.ByClient(p.Receive.SenderClientId);
            if (i < barricades.Count && by != null && by.Body != null) barricades[i].Interact(by.Body);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void SpinBoxRpc(RpcParams p = default)
        {
            var by = NetPlayer.ByClient(p.Receive.SenderClientId);
            if (by == null) return;
            if (by.Body == null || theBox.State != MysteryBox.BoxState.Idle) { by.RefundRpc(theBox.Cost); return; }
            theBox.Spin(by.Body, theBox.Roll(by.Body.GetComponent<WeaponInventory>()));
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void TakeGunRpc(RpcParams p = default)
        {
            var by = NetPlayer.ByClient(p.Receive.SenderClientId);
            if (by != null && theBox.State == MysteryBox.BoxState.Offering && theBox.Owner == by.Body) theBox.FinishTaking();
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void ManGunRpc(RpcParams p = default)
        {
            var by = NetPlayer.ByClient(p.Receive.SenderClientId);
            if (by == null || by.Body == null || theGun.Operator != null || theGun.NeedsRearm) return;
            theGun.RemoteMan(by.Body);
            GunGivenRpc((short)theGun.Ammo.AmmoInMagazine, (short)theGun.Ammo.ReserveAmmo, RpcTarget.Single(p.Receive.SenderClientId, RpcTargetUse.Temp));
        }

        [Rpc(SendTo.SpecifiedInParams)]
        private void GunGivenRpc(short magazine, short reserve, RpcParams p = default)
        {
            var me = NetPlayer.Local != null ? NetPlayer.Local.Body : null;
            theGun.Ammo.AmmoInMagazine = magazine;
            theGun.Ammo.ReserveAmmo = reserve;
            if (me != null && theGun.Operator == null && theGun.CanMan(me, out _)) theGun.Mount(me);
            else LeaveGunRpc(magazine, reserve);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void LeaveGunRpc(short magazine, short reserve, RpcParams p = default)
        {
            var by = NetPlayer.ByClient(p.Receive.SenderClientId);
            if (by == null || by.Body == null || theGun.Operator != by.Body) return;
            theGun.RemoteMan(null);
            theGun.Ammo.AmmoInMagazine = magazine;
            theGun.Ammo.ReserveAmmo = reserve;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void RearmRpc() => theGun.Ammo.RefillAll();
    }
}
