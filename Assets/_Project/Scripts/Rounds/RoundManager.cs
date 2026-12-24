using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using ZombieWaves.Level;
using ZombieWaves.Player;
using ZombieWaves.Weapons;
using ZombieWaves.Zombies;

namespace ZombieWaves.Rounds
{
    /// <summary>
    /// Runs the game: endless zombie rounds, starting at round 1, each harder than the last
    /// (see <see cref="RoundRules"/>). A round ends when all its zombies are dead; after a
    /// short break the next one starts. The game is over when no player is left standing.
    /// On the game-over screen, Enter starts a new game from round 1.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public class RoundManager : MonoBehaviour
    {
        public enum Phase { Stopped, Starting, Active, Intermission, GameOver }

        public const string BestRoundKey = "ZombieWaves.BestRound";

        [SerializeField] private ZombieSpawner spawner;
        [Tooltip("Areas whose zombie spawn points are used (the areas players can reach).")]
        [SerializeField] private List<string> activeAreas = new List<string> { "StartRoom", "Room2" };
        [SerializeField] private bool startOnPlay = true;
        [Tooltip("Seconds before round 1 starts.")]
        [SerializeField] private float firstRoundDelay = 5f;
        [Tooltip("Break between rounds, in seconds.")]
        [SerializeField] private float intermission = 10f;
        [Tooltip("A zombie that moves less than 1 m in this many seconds (while not busy at a window or attacking) is respawned.")]
        [SerializeField] private float stuckTime = 30f;

        public Phase CurrentPhase { get; private set; } = Phase.Stopped;
        public int Round { get; private set; }
        /// <summary>Zombies of this round still to come plus those alive now.</summary>
        public int ZombiesLeft => Net.Online.IsGuest ? remoteLeft : CurrentPhase == Phase.Active ? toSpawn.Count + Spawner.AliveCount : 0;
        public int ZombiesThisRound { get; private set; }
        public float PhaseTimeLeft => Mathf.Max(0f, phaseEndsAt - Time.time);
        public int BestRound => PlayerPrefs.GetInt(BestRoundKey, 0);
        /// <summary>Round the last game ended on (0 before any game over).</summary>
        public int LastGameRound { get; private set; }
        public ZombieSpawner Spawner => spawner;
        /// <summary>Areas whose zombie spawn points are in use (the start areas plus those behind opened doors).</summary>
        public IReadOnlyList<string> ActiveAreas => activeAreas;

        public event Action<int> RoundStarted;
        public event Action<int> RoundCleared;
        public event Action<int> GameOver;
        public event Action NewGame;

        private readonly List<ZombieDefinition> toSpawn = new List<ZombieDefinition>();
        private readonly Dictionary<ZombieController, (Vector3 pos, float since)> watch = new Dictionary<ZombieController, (Vector3, float)>();
        private readonly List<ZombieController> stuck = new List<ZombieController>();
        private float phaseEndsAt, nextSpawnAt, nextStuckCheck;
        private bool warnedNoSpawn;
        private int remoteLeft;
        private List<string> startingAreas;

        private void Awake()
        {
            if (spawner == null) spawner = GetComponent<ZombieSpawner>();
            startingAreas = new List<string>(activeAreas);
            // downed players bleed out faster in later rounds
            PlayerHealth.BleedOutTimeProvider = () => RoundRules.BleedOutTime(Round);
        }

        private void OnDestroy()
        {
            PlayerHealth.BleedOutTimeProvider = null;
        }

        private void OnEnable() { BuyableDoor.AnyOpened += OnDoorOpened; }
        private void OnDisable() { BuyableDoor.AnyOpened -= OnDoorOpened; }

        private void OnDoorOpened(BuyableDoor door, PlayerController buyer)
        {
            if (door == null || door.gameObject.scene != gameObject.scene) return;
            OpenAreas(door.OpensAreas);
        }

        /// <summary>Starts using the zombie spawn points of these areas.</summary>
        public void OpenAreas(IEnumerable<string> areas)
        {
            if (areas == null) return;
            foreach (var a in areas)
                if (!string.IsNullOrEmpty(a) && !activeAreas.Contains(a)) activeAreas.Add(a);
            warnedNoSpawn = false;
        }

        private void Start()
        {
            if (startOnPlay && !Net.Online.IsGuest) BeginGame(); // online the host runs the rounds
        }

        // ================================================================== control

        /// <summary>New game from round 1 (no reset of players; see <see cref="Restart"/>).</summary>
        public void BeginGame()
        {
            Round = 0;
            toSpawn.Clear();
            watch.Clear();
            CurrentPhase = Phase.Starting;
            phaseEndsAt = Time.time + firstRoundDelay;
        }

        /// <summary>Stops the rounds and clears the zombies (tests and debug).</summary>
        public void StopRounds()
        {
            CurrentPhase = Phase.Stopped;
            toSpawn.Clear();
            watch.Clear();
            if (spawner != null) spawner.DespawnAll();
        }

        /// <summary>The k-th zombie still to come this round (0 = the next one), or null.</summary>
        public ZombieDefinition PeekSpawn(int k) => k >= 0 && k < toSpawn.Count ? toSpawn[toSpawn.Count - 1 - k] : null;

        /// <summary>Starts round <paramref name="round"/> straight away (tests and debug).</summary>
        public void SkipToRound(int round)
        {
            if (spawner != null) spawner.DespawnAll();
            StartRound(Mathf.Max(1, round));
        }

        /// <summary>
        /// Play again: zombies cleared, barricades boarded up, every player revived at a spawn
        /// point with full health, starting points and the starting guns, then round 1.
        /// </summary>
        public void Restart()
        {
            StopRounds();
            if (spawner != null)
                foreach (var b in spawner.Barricades) if (b != null) b.RepairAllInstant();
            ZombieWaves.Interaction.MysteryBox.ResetAllBoxes();
            // the debris goes back and only the start areas spawn zombies again
            BuyableDoor.ResetAllDoors();
            activeAreas.Clear();
            activeAreas.AddRange(startingAreas);

            ResetPlayers();
            NewGame?.Invoke();
            BeginGame();
        }

        // ================================================================== online guest

        /// <summary>Online guest: shows the host's rounds. Silent when joining part-way (no "round started" rewards).</summary>
        public void RemoteRound(Phase phase, int round, int total, int left, float timeLeft, bool silent)
        {
            var was = CurrentPhase;
            int wasRound = Round;
            Round = round;
            ZombiesThisRound = total;
            remoteLeft = left;
            CurrentPhase = phase;
            phaseEndsAt = Time.time + timeLeft;
            if (silent || (was == phase && wasRound == round)) return;
            if (phase == Phase.Active) RoundStarted?.Invoke(round);
            else if (phase == Phase.Intermission) RoundCleared?.Invoke(round);
            else if (phase == Phase.GameOver)
            {
                LastGameRound = round;
                if (round > BestRound) { PlayerPrefs.SetInt(BestRoundKey, round); PlayerPrefs.Save(); }
                GameOver?.Invoke(round);
            }
        }

        /// <summary>Online guest: the host started a new game (doors, boards and the box follow the host by themselves).</summary>
        public void RemoteNewGame()
        {
            ResetPlayers();
            NewGame?.Invoke();
        }

        /// <summary>Everyone back at a spawn point with full health, starting points and guns. Online each PC resets its own player.</summary>
        private void ResetPlayers()
        {
            var spawns = new List<SpawnPoint>();
            foreach (var s in FindObjectsByType<SpawnPoint>(FindObjectsInactive.Exclude))
                if (s.kind == SpawnPoint.SpawnKind.Player && s.gameObject.scene == gameObject.scene) spawns.Add(s);
            spawns.Sort((a, b) => string.CompareOrdinal(a.name, b.name));

            for (int i = 0; i < PlayerHealth.All.Count; i++)
            {
                var ph = PlayerHealth.All[i];
                if (ph == null || ph.Remote) continue;
                ph.Revive();
                var perks = ph.GetComponent<PlayerPerks>();
                if (perks != null) perks.ClearAll(); // back to normal health
                ph.Health.SetMax(ph.Health.Max, true);
                var inv = ph.GetComponent<WeaponInventory>();
                if (inv != null) inv.ResetToStartingWeapons();
                var pts = ph.GetComponent<PlayerPoints>();
                if (pts != null) pts.ResetToStart();
                var pc = ph.GetComponent<PlayerController>();
                if (pc != null && spawns.Count > 0)
                {
                    var sp = spawns[(Net.Online.Active ? Net.Online.LocalSlot : i) % spawns.Count].transform;
                    pc.Motor.Teleport(sp.position + Vector3.up * 0.05f, sp.rotation);
                    pc.Look.SetLookRotation(sp.eulerAngles.y, 0f);
                }
            }
        }

        // ================================================================== loop

        private void Update()
        {
            if (CurrentPhase == Phase.Stopped || spawner == null) return;
            if (Net.Online.IsGuest && CurrentPhase != Phase.GameOver) return;

            if (CurrentPhase == Phase.GameOver)
            {
                var kb = Keyboard.current;
                if (kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame))
                {
                    if (Net.Online.IsGuest) Net.NetWorld.AskRestart(); else Restart();
                }
                return;
            }

            if (NobodyStanding()) { EndGame(); return; }

            switch (CurrentPhase)
            {
                case Phase.Starting:
                case Phase.Intermission:
                    if (Time.time >= phaseEndsAt) StartRound(Round + 1);
                    break;
                case Phase.Active:
                    UpdateActive();
                    break;
            }
        }

        private static bool NobodyStanding()
        {
            int players = 0;
            foreach (var p in PlayerHealth.All)
            {
                if (p == null) continue;
                players++;
                if (p.IsAliveAndStanding) return false;
            }
            return players > 0;
        }

        private static int PlayerCount()
        {
            int n = 0;
            foreach (var p in PlayerHealth.All) if (p != null) n++;
            return Mathf.Max(1, n);
        }

        private void StartRound(int round)
        {
            Round = round;
            BuildSpawnList(round);
            ZombiesThisRound = toSpawn.Count;
            watch.Clear();
            CurrentPhase = Phase.Active;
            nextSpawnAt = Time.time + 1.5f; // a moment to read "Round N"
            nextStuckCheck = Time.time + 5f;
            RoundStarted?.Invoke(round);
        }

        private void BuildSpawnList(int round)
        {
            toSpawn.Clear();
            var walker = spawner.FindType("walker");
            var runner = spawner.FindType("runner");
            var brute = spawner.FindType("brute");
            int count = RoundRules.ZombieCount(round, PlayerCount());
            int brutes = brute != null ? Mathf.RoundToInt(count * RoundRules.BruteShare(round)) : 0;
            int runners = runner != null ? Mathf.RoundToInt(count * RoundRules.RunnerShare(round)) : 0;
            if (RoundRules.BruteShare(round) > 0f && brute != null) brutes = Mathf.Max(1, brutes);
            if (RoundRules.RunnerShare(round) > 0f && runner != null) runners = Mathf.Max(1, runners);
            var fallback = walker != null ? walker : runner != null ? runner : brute;
            for (int i = 0; i < count; i++)
                toSpawn.Add(i < brutes ? brute : i < brutes + runners ? runner : fallback);
            for (int i = toSpawn.Count - 1; i > 0; i--)
            {
                int j = UnityEngine.Random.Range(0, i + 1);
                (toSpawn[i], toSpawn[j]) = (toSpawn[j], toSpawn[i]);
            }
            // Keep the very first zombies of a round easy: Brutes never lead the charge.
            // Zombies are taken from the END of the list, so the last three are the first to come.
            int n = toSpawn.Count;
            for (int k = 0; k < Mathf.Min(3, n); k++)
            {
                int i = n - 1 - k;
                if (toSpawn[i] != brute) continue;
                for (int j = 0; j < n - 3; j++)
                    if (toSpawn[j] != brute) { (toSpawn[i], toSpawn[j]) = (toSpawn[j], toSpawn[i]); break; }
            }
        }

        private void UpdateActive()
        {
            if (toSpawn.Count > 0 && Time.time >= nextSpawnAt && spawner.AliveCount < RoundRules.MaxAliveAtOnce)
            {
                var type = toSpawn[toSpawn.Count - 1];
                var z = type != null
                    ? spawner.SpawnAtRandomPoint(type, activeAreas, RoundRules.HealthMultiplier(Round), RoundRules.SpeedMultiplier(Round, type.runs))
                    : null;
                if (z != null)
                {
                    toSpawn.RemoveAt(toSpawn.Count - 1);
                    watch[z] = (z.transform.position, Time.time);
                }
                else if (!warnedNoSpawn)
                {
                    warnedNoSpawn = true;
                    Debug.LogError("[RoundManager] No zombie spawn point found for areas: " + string.Join(", ", activeAreas));
                }
                nextSpawnAt = Time.time + RoundRules.SpawnInterval(Round);
            }

            if (Time.time >= nextStuckCheck) { nextStuckCheck = Time.time + 5f; RespawnStuck(); }

            if (toSpawn.Count == 0 && spawner.AliveCount == 0)
            {
                CurrentPhase = Phase.Intermission;
                phaseEndsAt = Time.time + intermission;
                watch.Clear();
                RoundCleared?.Invoke(Round);
            }
        }

        /// <summary>A zombie that hasn't got anywhere for a long time goes back in the queue.</summary>
        private void RespawnStuck()
        {
            stuck.Clear();
            foreach (var z in spawner.Active)
            {
                if (z == null || z.IsDead) continue;
                var st = z.CurrentState;
                bool busy = st == ZombieController.State.Tearing || st == ZombieController.State.Attacking
                         || st == ZombieController.State.Vaulting || st == ZombieController.State.Staggered;
                Vector3 p = z.transform.position;
                if (!watch.TryGetValue(z, out var w) || busy || (p - w.pos).sqrMagnitude > 1f)
                {
                    watch[z] = (p, Time.time);
                    continue;
                }
                if (Time.time - w.since >= stuckTime) stuck.Add(z);
            }
            foreach (var z in stuck)
            {
                watch.Remove(z);
                toSpawn.Add(z.Definition);
                z.Despawn();
            }
        }

        private void EndGame()
        {
            CurrentPhase = Phase.GameOver;
            toSpawn.Clear();
            LastGameRound = Round;
            if (Round > BestRound) { PlayerPrefs.SetInt(BestRoundKey, Round); PlayerPrefs.Save(); }
            GameOver?.Invoke(Round);
        }
    }
}
