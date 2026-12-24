using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using ZombieWaves.Combat;
using ZombieWaves.Player;
using ZombieWaves.Rounds;
using ZombieWaves.Weapons;
using ZombieWaves.Zombies;

namespace ZombieWaves.PowerUps
{
    /// <summary>
    /// Power-up drops. A zombie killed by a player sometimes drops one (a few per round at most).
    /// Walking into it gives it to the whole team:
    ///   Max Ammo       - every player's guns are filled up
    ///   Double Points  - all points earned count twice, for 30 s
    ///   Instant Kill   - any hit kills a zombie, for 30 s
    /// Picking up a timed one that is already running starts its 30 s again.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public class PowerUpManager : MonoBehaviour
    {
        public const float EffectDuration = 30f;
        public const float PickupLifetime = 30f;
        public const float PickupRadius = 1.2f;

        [SerializeField] private RoundManager rounds;
        [SerializeField] private ZombieSpawner spawner;
        [SerializeField] private PowerUpPickup maxAmmoPrefab;
        [SerializeField] private PowerUpPickup doublePointsPrefab;
        [SerializeField] private PowerUpPickup instantKillPrefab;
        [Tooltip("Chance that a zombie killed by a player drops a power-up.")]
        [Range(0f, 1f)] [SerializeField] private float dropChance = 0.04f;
        [SerializeField] private int maxDropsPerRound = 3;
        [SerializeField] private bool dropsEnabled = true;

        public float DropChance => dropChance;
        public int MaxDropsPerRound => maxDropsPerRound;
        /// <summary>Tests turn random drops off so they can count points and ammo exactly.</summary>
        public bool DropsEnabled { get => dropsEnabled; set => dropsEnabled = value; }
        public int DropsThisRound { get; private set; }
        public float DoublePointsLeft => Mathf.Max(0f, doublePointsUntil - Time.time);
        public float InstantKillLeft => Mathf.Max(0f, instantKillUntil - Time.time);
        public bool DoublePointsActive => DoublePointsLeft > 0f;
        public bool InstantKillActive => InstantKillLeft > 0f;
        public IReadOnlyList<PowerUpPickup> Pickups => pickups;

        /// <summary>(type, player who picked it up)</summary>
        public event Action<PowerUpType, PlayerController> Collected;
        public event Action<PowerUpPickup> Dropped;

        public static string DisplayName(PowerUpType t)
        {
            switch (t)
            {
                case PowerUpType.MaxAmmo: return "Max Ammo";
                case PowerUpType.DoublePoints: return "Double Points";
                case PowerUpType.InstantKill: return "Instant Kill";
                default: return t.ToString();
            }
        }

        private readonly List<PowerUpPickup> pickups = new List<PowerUpPickup>();
        private float doublePointsUntil = -1f, instantKillUntil = -1f;
        private PowerUpType? lastDropped;
        private Func<int> pointsProvider;
        private Func<bool> killProvider;

        private void Awake()
        {
            if (rounds == null) rounds = GetComponent<RoundManager>();
            if (spawner == null) spawner = GetComponent<ZombieSpawner>();
            pointsProvider = () => DoublePointsActive ? 2 : 1;
            killProvider = () => InstantKillActive;
            PlayerPoints.EarnMultiplierProvider = pointsProvider;
            ZombieController.InstantKillProvider = killProvider;
        }

        private void OnDestroy()
        {
            if (PlayerPoints.EarnMultiplierProvider == pointsProvider) PlayerPoints.EarnMultiplierProvider = null;
            if (ZombieController.InstantKillProvider == killProvider) ZombieController.InstantKillProvider = null;
        }

        private void OnEnable()
        {
            if (spawner != null) spawner.ZombieKilled += OnZombieKilled;
            if (rounds != null) { rounds.RoundStarted += OnRoundStarted; rounds.NewGame += ClearAll; }
        }

        private void OnDisable()
        {
            if (spawner != null) spawner.ZombieKilled -= OnZombieKilled;
            if (rounds != null) { rounds.RoundStarted -= OnRoundStarted; rounds.NewGame -= ClearAll; }
        }

        private void OnRoundStarted(int round) => DropsThisRound = 0;

        private void OnZombieKilled(ZombieController zombie, DamageInfo info)
        {
            if (!dropsEnabled || zombie == null || DropsThisRound >= maxDropsPerRound) return;
            if (info.Source == null || info.Source.GetComponentInParent<PlayerHealth>() == null) return; // only player kills
            if (UnityEngine.Random.value >= dropChance) return;
            Drop(PickType(), zombie.transform.position);
        }

        /// <summary>A random type, never the same as the last drop.</summary>
        public PowerUpType PickType()
        {
            var options = new List<PowerUpType>();
            foreach (PowerUpType t in Enum.GetValues(typeof(PowerUpType)))
                if (PrefabFor(t) != null && t != lastDropped) options.Add(t);
            if (options.Count == 0) return lastDropped ?? PowerUpType.MaxAmmo;
            return options[UnityEngine.Random.Range(0, options.Count)];
        }

        private PowerUpPickup PrefabFor(PowerUpType t) =>
            t == PowerUpType.MaxAmmo ? maxAmmoPrefab : t == PowerUpType.DoublePoints ? doublePointsPrefab : instantKillPrefab;

        /// <summary>Puts a power-up on the ground near this spot (snapped to where players can walk).</summary>
        public PowerUpPickup Drop(PowerUpType type, Vector3 position)
        {
            var prefab = PrefabFor(type);
            if (prefab == null) return null;
            if (NavMesh.SamplePosition(position, out var hit, 2f, NavMesh.AllAreas)) position = hit.position;
            var p = Instantiate(prefab, position, Quaternion.identity);
            SceneManagerMove(p.gameObject);
            ZombieWaves.UI.WorldText.Apply(p.gameObject); // labels hide behind walls
            p.Init(this, PickupLifetime);
            pickups.Add(p);
            DropsThisRound++;
            lastDropped = type;
            Dropped?.Invoke(p);
            return p;
        }

        private void SceneManagerMove(GameObject go)
        {
            if (go.scene != gameObject.scene) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, gameObject.scene);
        }

        private void Update()
        {
            if (Net.Online.IsGuest) return; // the host decides who picks up what
            for (int i = pickups.Count - 1; i >= 0; i--)
            {
                var p = pickups[i];
                if (p == null) { pickups.RemoveAt(i); continue; }
                foreach (var ph in PlayerHealth.All)
                {
                    if (ph == null || !ph.IsAliveAndStanding) continue;
                    Vector3 d = ph.transform.position - p.transform.position;
                    if (Mathf.Abs(d.y) > 2f) continue;
                    d.y = 0f;
                    if (d.sqrMagnitude > PickupRadius * PickupRadius) continue;
                    Collect(p, ph.GetComponent<PlayerController>());
                    break;
                }
            }
        }

        /// <summary>Online guest: a power-up the host dropped.</summary>
        public PowerUpPickup RemoteDrop(PowerUpType type, Vector3 position, float timeLeft)
        {
            var p = Drop(type, position);
            if (p != null) p.Init(this, timeLeft);
            return p;
        }

        /// <summary>Online guest: someone picked one up.</summary>
        public void RemoteCollect(PowerUpPickup p, PowerUpType type)
        {
            if (p != null) { pickups.Remove(p); Destroy(p.gameObject); }
            Apply(type);
            Collected?.Invoke(type, null);
        }

        /// <summary>Online guest joining part-way: the timed ones already running.</summary>
        public void RemoteTimers(float doublePoints, float instantKill)
        {
            if (doublePoints > 0f) doublePointsUntil = Time.time + doublePoints;
            if (instantKill > 0f) instantKillUntil = Time.time + instantKill;
        }

        private void Collect(PowerUpPickup p, PlayerController player)
        {
            pickups.Remove(p);
            var type = p.Type;
            Destroy(p.gameObject);
            Apply(type);
            Collected?.Invoke(type, player);
        }

        /// <summary>Gives the effect to the whole team (also used by tests and debug).</summary>
        public void Apply(PowerUpType type)
        {
            switch (type)
            {
                case PowerUpType.MaxAmmo:
                    foreach (var ph in PlayerHealth.All)
                    {
                        if (ph == null) continue;
                        var inv = ph.GetComponent<WeaponInventory>();
                        if (inv != null) inv.RefillAll();
                        var throwables = ph.GetComponent<ThrowableInventory>(); // grenades too, COD style
                        if (throwables != null) throwables.RefillAll();
                    }
                    foreach (var gun in MountedGun.All) if (gun != null) gun.Ammo.RefillAll(); // the .50 cal's belts too
                    break;
                case PowerUpType.DoublePoints:
                    doublePointsUntil = Time.time + EffectDuration;
                    break;
                case PowerUpType.InstantKill:
                    instantKillUntil = Time.time + EffectDuration;
                    break;
            }
        }

        internal void NotifyExpired(PowerUpPickup p)
        {
            pickups.Remove(p);
            if (p != null) Destroy(p.gameObject);
        }

        /// <summary>New game: no power-ups on the ground or running.</summary>
        public void ClearAll()
        {
            foreach (var p in pickups) if (p != null) Destroy(p.gameObject);
            pickups.Clear();
            doublePointsUntil = instantKillUntil = -1f;
            DropsThisRound = 0;
            lastDropped = null;
        }
    }
}
