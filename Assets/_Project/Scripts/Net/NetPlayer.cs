using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using ZombieWaves.Combat;
using ZombieWaves.Player;
using ZombieWaves.Weapons;

namespace ZombieWaves.Net
{
    /// <summary>Everything about a player that changes now and then. Written by that player's own PC only.</summary>
    public struct PlayerCond : INetworkSerializeByMemcpy, IEquatable<PlayerCond>
    {
        public const ushort Ready = 1, LastStand = 2, Reviving = 4, Reloading = 8, Melee = 16, Throwing = 32, ThrowInHand = 64, ThrowHolding = 128, BeingRevived = 256;
        public ushort Flags;
        public byte Life, Weapon, SlotA, SlotB, Slot, ThrowKind, ReloadSerial, MeleeSerial;
        public short Magazine;
        public float Health, MaxHealth, BleedLeft, BleedTotal, ReloadDuration;
        public int Points, Kills;

        public bool Is(ushort f) => (Flags & f) != 0;
        public bool Equals(PlayerCond o) =>
            Flags == o.Flags && Life == o.Life && Weapon == o.Weapon && SlotA == o.SlotA && SlotB == o.SlotB && Slot == o.Slot
            && ThrowKind == o.ThrowKind && ReloadSerial == o.ReloadSerial && MeleeSerial == o.MeleeSerial && Magazine == o.Magazine
            && Health == o.Health && MaxHealth == o.MaxHealth && BleedLeft == o.BleedLeft && BleedTotal == o.BleedTotal
            && ReloadDuration == o.ReloadDuration && Points == o.Points && Kills == o.Kills;
        public override bool Equals(object obj) => obj is PlayerCond c && Equals(c);
        public override int GetHashCode() => (Flags, Life, Weapon, Health, Points, Magazine).GetHashCode();
    }

    /// <summary>Where a player is and looks, sent many times a second.</summary>
    public struct PlayerMotion : INetworkSerializeByMemcpy
    {
        public double Time;
        public Vector3 Position, Velocity;
        public float Yaw, Pitch;
        public byte Stance, Sprinting, Aim;
    }

    /// <summary>
    /// One player in the session. On that player's own PC it reads their (normal, local) Player and sends it out;
    /// on the other PC it makes their body and drives it. Damage, points and revives for a player are always
    /// passed on to their own PC, which is the only one that changes them.
    /// </summary>
    [DefaultExecutionOrder(-60)] // the other player's body moves before its animation reads it
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public class NetPlayer : NetworkBehaviour
    {
        public static readonly List<NetPlayer> All = new List<NetPlayer>();
        public static NetPlayer Local { get; private set; }
        public static NetPlayer BySlot(int slot)
        {
            foreach (var p in All) if (p != null && p.Slot == slot) return p;
            return null;
        }
        public static NetPlayer ByClient(ulong id)
        {
            foreach (var p in All) if (p != null && p.OwnerClientId == id) return p;
            return null;
        }

        private const double PlaybackDelay = 0.1;
        private const float SendInterval = 1f / 30f;

        private readonly NetworkVariable<PlayerCond> cond = new NetworkVariable<PlayerCond>(default,
            NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        /// <summary>0 = host, 1 = guest.</summary>
        public int Slot => OwnerClientId == NetworkManager.ServerClientId ? 0 : 1;
        /// <summary>This player in the arena: the local Player, or the body we made for the other one.</summary>
        public PlayerController Body { get; private set; }
        public PlayerHealth BodyHealth { get; private set; }

        private WeaponController weapons;
        private MeleeController melee;
        private ThrowController throwing;
        private PlayerPoints points;
        private WeaponInventory inventory;
        private PlayerReviveState reviveState;
        private BodyWeaponHolder holder;
        private WeaponEffects effects;

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            if (IsOwner) Local = this;
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            if (Local == this) Local = null;
            if (Body == null) return;
            if (IsOwner) Unhook();
            else
            {
                if (NetWorld.Instance != null) NetWorld.Instance.PlayerGone(Body);
                Destroy(Body.gameObject);
            }
            Body = null;
        }

        private void Take(PlayerController pc)
        {
            Body = pc;
            BodyHealth = pc.GetComponent<PlayerHealth>();
            weapons = pc.GetComponent<WeaponController>();
            melee = pc.GetComponent<MeleeController>();
            throwing = pc.GetComponent<ThrowController>();
            points = pc.GetComponent<PlayerPoints>();
            inventory = pc.GetComponent<WeaponInventory>();
            reviveState = pc.GetComponent<PlayerReviveState>();
            holder = pc.GetComponent<BodyWeaponHolder>();
            effects = pc.GetComponent<WeaponEffects>();
        }

        private void Update()
        {
            if (!IsSpawned) return;
            var world = NetWorld.Instance;
            if (Body == null)
            {
                if (world == null || !world.IsSpawned) return; // still in the menu, or loading
                if (IsOwner)
                {
                    var mine = world.FindLocalPlayer();
                    if (mine == null) return;
                    Take(mine);
                    mine.name = "Player " + (Slot + 1);
                    world.PlaceAtSpawn(mine, Slot);
                    Hook();
                }
                else
                {
                    if (!cond.Value.Is(PlayerCond.Ready) || motion.Count == 0) return;
                    motion.Sample(double.MaxValue, out var at, out _, out _, out _);
                    Take(NetPuppet.Create(world.PlayerPrefab, "Player " + (Slot + 1), at, world.gameObject.scene));
                    BodyHealth.Health.Forward = ForwardHurt;
                    BodyHealth.ForwardRevive = () => ReviveRpc();
                    points.ForwardAdd = (amount, reason) => AddPointsRpc(amount, reason ?? "");
                    points.ForwardKill = () => AddKillRpc();
                }
            }
            if (!IsOwner) DriveBody();
        }

        private void LateUpdate()
        {
            if (!IsSpawned || !IsOwner || Body == null) return;
            // a teammate is kneeling over us: the bleed-out bar waits
            foreach (var p in All)
                if (p != this && p.cond.Value.Is(PlayerCond.Reviving) && BodyHealth.IsDowned) BodyHealth.HoldBleedOut();
            WriteCond();
            if (Time.unscaledTime >= nextSend)
            {
                nextSend = Time.unscaledTime + SendInterval;
                var m = Body.Motor;
                MotionRpc(new PlayerMotion
                {
                    Time = Online.SendTime, Position = Body.transform.position, Velocity = m.Velocity,
                    Yaw = Body.transform.eulerAngles.y, Pitch = Body.Look.Pitch,
                    Stance = (byte)m.Stance, Sprinting = (byte)(m.IsSprinting ? 1 : 0), Aim = (byte)Mathf.RoundToInt(weapons.AimAmount * 255f)
                });
            }
        }

        // ================================================================== our own player: send

        private float nextSend;
        private byte reloadSerial, meleeSerial, nextThrowId;
        private float reloadDuration;
        private readonly List<Vector3> shotEnds = new List<Vector3>();

        private void Hook()
        {
            weapons.Tracer += OnTracer;
            weapons.Fired += OnFired;
            weapons.ChainLightning += OnLightning;
            weapons.ReloadStarted += OnReload;
            melee.Started += OnMelee;
            throwing.Released += OnThrown;
            RocketProjectile.Launched += OnRocket;
        }

        private void Unhook()
        {
            RocketProjectile.Launched -= OnRocket;
            if (weapons == null) return;
            weapons.Tracer -= OnTracer;
            weapons.Fired -= OnFired;
            weapons.ChainLightning -= OnLightning;
            weapons.ReloadStarted -= OnReload;
            melee.Started -= OnMelee;
            throwing.Released -= OnThrown;
        }

        private void WriteCond()
        {
            var w = weapons.Current;
            var world = NetWorld.Instance;
            if (world == null) return;
            int f = PlayerCond.Ready;
            if (weapons.InLastStand) f |= PlayerCond.LastStand;
            if (reviveState != null && reviveState.IsReviving) f |= PlayerCond.Reviving;
            if (weapons.IsReloading) f |= PlayerCond.Reloading;
            if (melee.IsAttacking) f |= PlayerCond.Melee;
            if (throwing.IsThrowing) f |= PlayerCond.Throwing;
            if (throwing.HoldingThrowable) f |= PlayerCond.ThrowInHand;
            if (throwing.IsHolding) f |= PlayerCond.ThrowHolding;
            if (BodyHealth.BeingRevived) f |= PlayerCond.BeingRevived;
            cond.Value = new PlayerCond
            {
                Flags = (ushort)f,
                Life = (byte)BodyHealth.State,
                Weapon = world.WeaponIndex(w?.Definition),
                SlotA = world.WeaponIndex(inventory.GetSlot(0)?.Definition),
                SlotB = world.WeaponIndex(inventory.GetSlot(1)?.Definition),
                Slot = (byte)inventory.CurrentSlot,
                ThrowKind = (byte)throwing.ThrowingKind,
                ReloadSerial = reloadSerial,
                MeleeSerial = meleeSerial,
                Magazine = (short)(w != null ? w.AmmoInMagazine : 0),
                Health = Mathf.Ceil(BodyHealth.Health.Current),
                MaxHealth = BodyHealth.Health.Max,
                BleedLeft = Mathf.Round(BodyHealth.BleedOutRemaining * 2f) * 0.5f,
                BleedTotal = BodyHealth.IsDowned ? BodyHealth.BleedOutTime : 0f,
                ReloadDuration = reloadDuration,
                Points = points.Points,
                Kills = points.Kills,
            };
        }

        private void OnReload(WeaponInstance w) { reloadSerial++; reloadDuration = weapons.ReloadDuration; }
        private void OnMelee() => meleeSerial++;
        private void OnTracer(Vector3 start, Vector3 end, Color c) => shotEnds.Add(end);
        private void OnFired(WeaponInstance w) { ShotRpc(shotEnds.ToArray()); shotEnds.Clear(); }
        private void OnLightning(List<Vector3> bolt) => LightningRpc(bolt.ToArray());

        private void OnThrown(ThrowableProjectile p)
        {
            byte id = nextThrowId++;
            var v = p.GetComponent<Rigidbody>().linearVelocity;
            p.WentOff += (proj, point, normal) => { if (IsSpawned) WentOffRpc(id, (byte)proj.Kind, point, normal); };
            ThrownRpc(id, (byte)p.Kind, p.transform.position, p.transform.rotation, v);
        }

        private void OnRocket(RocketProjectile r, WeaponDefinition def, GameObject owner, Vector3 dir)
        {
            if (Body == null || owner != Body.gameObject) return;
            byte id = nextThrowId++, weapon = NetWorld.Instance.WeaponIndex(def);
            r.WentOff += (proj, point) => { if (IsSpawned) RocketHitRpc(id, weapon, point); };
            RocketRpc(id, weapon, r.transform.position, dir);
        }

        // ================================================================== the other player: show

        private readonly PoseBuffer motion = new PoseBuffer();
        private PlayerMotion latest;
        private PlayerCond shown;
        private bool shownOnce;
        private readonly Dictionary<byte, ThrowableProjectile> thrown = new Dictionary<byte, ThrowableProjectile>();
        private readonly Dictionary<byte, RocketProjectile> rockets = new Dictionary<byte, RocketProjectile>();

        [Rpc(SendTo.NotMe, Delivery = RpcDelivery.Unreliable, InvokePermission = RpcInvokePermission.Owner)]
        private void MotionRpc(PlayerMotion m)
        {
            if (m.Time <= latest.Time) return;
            latest = m;
            motion.Add(m.Time, m.Position, m.Yaw, m.Pitch, m.Velocity);
        }

        private void DriveBody()
        {
            float dt = Time.deltaTime;
            var c = cond.Value;
            var life = (PlayerHealth.LifeState)c.Life;
            if (motion.Sample(Online.ReceiveTime - PlaybackDelay, out var pos, out float yaw, out float pitch, out var vel))
            {
                Body.transform.position = pos;
                Body.Look.RemoteView(yaw, pitch);
                Body.Motor.RemoteTick(vel, (Stance)latest.Stance, latest.Sprinting != 0, life != PlayerHealth.LifeState.Alive, c.Is(PlayerCond.Reviving), dt);
            }

            var world = NetWorld.Instance;
            var def = world.WeaponAt(c.Weapon);
            weapons.RemoteWeapon(def, c.Is(PlayerCond.LastStand));
            weapons.RemoteAim(latest.Aim / 255f, c.Magazine);
            if (reviveState != null) reviveState.RemoteReviving = c.Is(PlayerCond.Reviving);

            if (shownOnce && c.Equals(shown))
            {
                if (c.Is(PlayerCond.BeingRevived)) BodyHealth.HoldBleedOut();
                return;
            }
            inventory.RemoteSlots(world.WeaponAt(c.SlotA), world.WeaponAt(c.SlotB), c.Slot);
            BodyHealth.Health.RemoteSet(c.Health, c.MaxHealth, life != PlayerHealth.LifeState.Alive);
            BodyHealth.RemoteState(life, c.BleedLeft, c.BleedTotal, c.Is(PlayerCond.BeingRevived));
            points.RemoteSet(c.Points, c.Kills);
            if (c.Is(PlayerCond.Reloading) && (c.ReloadSerial != shown.ReloadSerial || !weapons.IsReloading)) weapons.RemoteReload(true, c.ReloadDuration);
            else if (!c.Is(PlayerCond.Reloading)) weapons.RemoteReload(false, 0f);
            if (c.MeleeSerial != shown.MeleeSerial && shownOnce) melee.RemoteSwing(false); // a new swing straight after the last one
            melee.RemoteSwing(c.Is(PlayerCond.Melee));
            throwing.RemoteThrow(c.Is(PlayerCond.Throwing), c.Is(PlayerCond.ThrowInHand), c.Is(PlayerCond.ThrowHolding), (ThrowableKind)c.ThrowKind);
            shown = c;
            shownOnce = true;
        }

        private Vector3 MuzzlePosition()
        {
            if (weapons.Mounted != null && weapons.Mounted.Muzzle != null) return weapons.Mounted.Muzzle.position;
            if (holder != null && holder.GunVisible && holder.Muzzle != null) return holder.Muzzle.position;
            return Body.Look.CameraPivot.position;
        }

        [Rpc(SendTo.NotMe, Delivery = RpcDelivery.Unreliable, InvokePermission = RpcInvokePermission.Owner)]
        private void ShotRpc(Vector3[] ends)
        {
            if (Body == null || weapons.Current == null) return;
            Vector3 from = MuzzlePosition();
            var color = weapons.Current.Definition.tracerColor;
            foreach (var end in ends)
            {
                effects.SpawnTracer(from, end, color);
                // sparks and a hole on the wall, or blood where it hit a zombie
                Vector3 dir = (end - from).normalized;
                if (Physics.Raycast(end - dir * 0.4f, dir, out var hit, 0.8f, ~((1 << LayerMask.NameToLayer("Player")) | (1 << LayerMask.NameToLayer("Viewmodel")) | (1 << LayerMask.NameToLayer("Interactable"))), QueryTriggerInteraction.Ignore))
                    weapons.ReportExternalHit(new ShotHit { Point = hit.point, Normal = hit.normal, Collider = hit.collider, HitDamageable = Hitbox.Resolve(hit.collider, out _, out _) != null });
            }
            weapons.RemoteFired();
        }

        [Rpc(SendTo.NotMe, Delivery = RpcDelivery.Unreliable, InvokePermission = RpcInvokePermission.Owner)]
        private void LightningRpc(Vector3[] bolt)
        {
            if (Body == null || bolt.Length == 0) return;
            var list = new List<Vector3> { MuzzlePosition() };
            list.AddRange(bolt);
            effects.SpawnLightning(list);
        }

        [Rpc(SendTo.NotMe, InvokePermission = RpcInvokePermission.Owner)]
        private void ThrownRpc(byte id, byte kind, Vector3 at, Quaternion rot, Vector3 velocity)
        {
            if (Body == null || throwing.Config == null) return;
            var prefab = throwing.Config.PrefabFor((ThrowableKind)kind);
            if (prefab == null) return;
            var p = Instantiate(prefab, at, rot);
            p.Cosmetic = true;
            p.Launch((ThrowableKind)kind, throwing.Config, Body.gameObject, velocity, 8f);
            thrown[id] = p;
        }

        [Rpc(SendTo.NotMe, InvokePermission = RpcInvokePermission.Owner)]
        private void WentOffRpc(byte id, byte kind, Vector3 point, Vector3 normal)
        {
            if (Body == null || throwing.Config == null) return;
            thrown.TryGetValue(id, out var copy);
            thrown.Remove(id);
            ThrowableProjectile.RemoteDetonate(copy, (ThrowableKind)kind, throwing.Config, Body.gameObject, point, normal);
        }

        [Rpc(SendTo.NotMe, InvokePermission = RpcInvokePermission.Owner)]
        private void RocketRpc(byte id, byte weapon, Vector3 at, Vector3 dir)
        {
            var def = NetWorld.Instance != null ? NetWorld.Instance.WeaponAt(weapon) : null;
            if (Body == null || def == null) return;
            var r = RocketProjectile.Launch(def, Body.gameObject, at, dir);
            r.Cosmetic = true;
            rockets[id] = r;
        }

        [Rpc(SendTo.NotMe, InvokePermission = RpcInvokePermission.Owner)]
        private void RocketHitRpc(byte id, byte weapon, Vector3 point)
        {
            var def = NetWorld.Instance != null ? NetWorld.Instance.WeaponAt(weapon) : null;
            if (Body == null || def == null) return;
            rockets.TryGetValue(id, out var copy);
            rockets.Remove(id);
            RocketProjectile.RemoteExplode(copy, def, throwing.Config, point);
        }

        // ================================================================== things that happen to a player: sent to their own PC

        private bool ForwardHurt(DamageInfo info)
        {
            if (!IsSpawned) return true;
            if (info.Source != null && info.Source.GetComponentInParent<PlayerController>() != null) return true; // no friendly fire (a molotov's flames)
            ushort zombie = NetWorld.Instance != null ? NetWorld.Instance.ZombieId(info.Source) : (ushort)0;
            HurtRpc(info.Amount, info.Point, info.Direction, zombie, info.WeaponId ?? "");
            return true;
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Everyone)]
        private void HurtRpc(float amount, Vector3 point, Vector3 dir, ushort zombie, FixedString32Bytes weapon)
        {
            if (Body == null || BodyHealth.State != PlayerHealth.LifeState.Alive) return;
            var z = NetWorld.Instance != null ? NetWorld.Instance.ZombieById(zombie) : null;
            BodyHealth.Health.TakeDamage(new DamageInfo(amount, point, dir, z != null ? z.gameObject : null, weapon.Length > 0 ? weapon.ToString() : null));
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Everyone)]
        private void AddPointsRpc(int amount, FixedString32Bytes reason) { if (Body != null) points.Add(amount, reason.ToString()); }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Everyone)]
        private void AddKillRpc() { if (Body != null) { points.AddKill(); weapons.ReportKill(); } }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Everyone)]
        private void ReviveRpc() { if (Body != null && BodyHealth.IsDowned) BodyHealth.Revive(); }

        /// <summary>A teammate paid at the Revive machine.</summary>
        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Everyone)]
        public void BringBackRpc(int spot)
        {
            if (Body != null && BodyHealth.State != PlayerHealth.LifeState.Alive && NetWorld.Instance != null && NetWorld.Instance.ReviveMachine != null)
                NetWorld.Instance.ReviveMachine.BringBack(BodyHealth, spot);
        }

        /// <summary>The host couldn't give what was paid for (someone was quicker): points back.</summary>
        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Everyone)]
        public void RefundRpc(int amount) { if (Body != null) points.RemoteSet(points.Points + amount, points.Kills); }
    }
}
