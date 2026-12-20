using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using ZombieWaves.Combat;
using ZombieWaves.Input;
using ZombieWaves.Player;
using ZombieWaves.Rounds;
using ZombieWaves.UI;
using ZombieWaves.Weapons;
using ZombieWaves.Zombies;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Automated round-system play test. Menu: ZombieWaves > Tests > Run Rounds Play Test.
    /// Checks the difficulty formulas, then plays rounds 1, 2, 12 and 20, game over and
    /// play-again. Writes Temp/RoundsPlayTest.txt and leaves Play mode. Nothing is saved
    /// (the best-round record is put back the way it was).
    /// </summary>
    [InitializeOnLoad]
    public static class RoundsPlayTest
    {
        private const string PendingKey = "ZombieWaves.RoundsPlayTest.Pending";

        static RoundsPlayTest()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("ZombieWaves/Tests/Run Rounds Play Test")]
        public static void Run()
        {
            if (EditorApplication.isPlaying) { StartRunner(); return; }
            SessionState.SetBool(PendingKey, true);
            EditorApplication.isPlaying = true;
        }

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(PendingKey, false))
            {
                SessionState.SetBool(PendingKey, false);
                StartRunner();
            }
        }

        private static void StartRunner()
        {
            var go = new GameObject("~RoundsPlayTestRunner");
            go.hideFlags = HideFlags.DontSave;
            go.AddComponent<RoundsPlayTestRunner>();
        }
    }

    [DefaultExecutionOrder(-200)]
    public class RoundsPlayTestRunner : MonoBehaviour
    {
        private PlayerController player;
        private PlayerHealth ph;
        private PlayerPoints points;
        private PlayerHUD hud;
        private RoundManager rounds;
        private ZombieSpawner spawner;
        private readonly StringBuilder report = new StringBuilder();
        private int passed, failed;

        private readonly List<ZombieController> spawned = new List<ZombieController>();
        private readonly List<float> spawnTimes = new List<float>();
        private bool killOnSpawn;
        private int roundsStarted, roundsCleared;
        private int bestBefore;
        private bool hadBest;

        private void Update()
        {
            if (player != null) player.ExternalInput = new PlayerInputFrame { SelectSlot = -1 }; // stand still
            if (killOnSpawn && player != null)
                foreach (var z in spawner.Active.ToArray())
                    if (!z.IsDead) z.Health.TakeDamage(new DamageInfo(100000f, z.transform.position, Vector3.forward, player.gameObject, "test"));
        }

        private void OnSpawned(ZombieController z) { spawned.Add(z); spawnTimes.Add(Time.time); }
        private void OnRoundStarted(int r) => roundsStarted++;
        private void OnRoundCleared(int r) => roundsCleared++;

        private IEnumerator Start()
        {
            hadBest = PlayerPrefs.HasKey(RoundManager.BestRoundKey);
            bestBefore = PlayerPrefs.GetInt(RoundManager.BestRoundKey, 0);

            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (s.isLoaded && s.name != "Arena01" && s != gameObject.scene)
                    foreach (var r in s.GetRootGameObjects()) r.SetActive(false);
            }

            RulesChecks();

            yield return null;
            player = FindAnyObjectByType<PlayerController>();
            rounds = FindAnyObjectByType<RoundManager>();
            { var pum = FindAnyObjectByType<ZombieWaves.PowerUps.PowerUpManager>(); if (pum != null) pum.DropsEnabled = false; } // random power-ups would change points and ammo
            spawner = rounds != null ? rounds.Spawner : null;
            if (player == null || rounds == null || spawner == null)
            {
                Fail("Scene has a player, a RoundManager and its ZombieSpawner", $"player {player != null}, rounds {rounds != null}, spawner {spawner != null}");
                Finish(); yield break;
            }
            ph = player.GetComponent<PlayerHealth>();
            points = player.GetComponent<PlayerPoints>();
            hud = player.GetComponent<PlayerHUD>();
            spawner.Spawned += OnSpawned;
            rounds.RoundStarted += OnRoundStarted;
            rounds.RoundCleared += OnRoundCleared;

            yield return Round1And2();
            yield return LateRound12();
            yield return Round20Cap();
            yield return GameOverAndRestart();
            Finish();
        }

        // ------------------------------------------------------------------ formulas

        private void RulesChecks()
        {
            Check("Round 1 has 6 zombies, round 2 has 9", RoundRules.ZombieCount(1, 1) == 6 && RoundRules.ZombieCount(2, 1) == 9,
                  $"{RoundRules.ZombieCount(1, 1)}, {RoundRules.ZombieCount(2, 1)}");
            Check("Two players get 75% more zombies", RoundRules.ZombieCount(1, 2) == 11 && RoundRules.ZombieCount(10, 2) == 58,
                  $"round 1: {RoundRules.ZombieCount(1, 2)}, round 10: {RoundRules.ZombieCount(10, 2)}");
            Check("Round 1 zombies have half health (easy)", Mathf.Approximately(RoundRules.HealthMultiplier(1), 0.5f), $"x{RoundRules.HealthMultiplier(1):F2}");
            Check("Full health by round 10, +10% a round after",
                  Mathf.Approximately(RoundRules.HealthMultiplier(10), 1f) && Mathf.Abs(RoundRules.HealthMultiplier(11) - 1.1f) < 0.001f && Mathf.Abs(RoundRules.HealthMultiplier(20) - 2.5937f) < 0.01f,
                  $"r10 x{RoundRules.HealthMultiplier(10):F2}, r11 x{RoundRules.HealthMultiplier(11):F2}, r20 x{RoundRules.HealthMultiplier(20):F2}");
            Check("No Runners before round 5, no Brutes before round 10",
                  RoundRules.RunnerShare(4) == 0f && RoundRules.RunnerShare(5) > 0f && RoundRules.BruteShare(9) == 0f && RoundRules.BruteShare(10) > 0f,
                  $"runners r4 {RoundRules.RunnerShare(4):F2} r5 {RoundRules.RunnerShare(5):F2}, brutes r9 {RoundRules.BruteShare(9):F2} r10 {RoundRules.BruteShare(10):F2}");

            bool harder = true;
            string where = "rounds 1 to 200 all checked";
            for (int r = 1; r < 200; r++)
            {
                bool ok = RoundRules.ZombieCount(r + 1, 1) > RoundRules.ZombieCount(r, 1)
                       && RoundRules.HealthMultiplier(r + 1) >= RoundRules.HealthMultiplier(r)
                       && RoundRules.SpeedMultiplier(r + 1, false) >= RoundRules.SpeedMultiplier(r, false)
                       && RoundRules.SpeedMultiplier(r + 1, true) >= RoundRules.SpeedMultiplier(r, true)
                       && RoundRules.RunnerShare(r + 1) >= RoundRules.RunnerShare(r)
                       && RoundRules.BruteShare(r + 1) >= RoundRules.BruteShare(r)
                       && RoundRules.SpawnInterval(r + 1) <= RoundRules.SpawnInterval(r)
                       && !float.IsInfinity(RoundRules.HealthMultiplier(r + 1));
                if (!ok) { harder = false; where = $"round {r + 1} is not harder than round {r}"; break; }
            }
            Check("Every round is at least as hard as the one before (no last round)", harder, where);
        }

        // ------------------------------------------------------------------ rounds 1 and 2

        private IEnumerator Round1And2()
        {
            Check("Game waits before round 1", rounds.CurrentPhase == RoundManager.Phase.Starting && rounds.Round == 0, $"phase {rounds.CurrentPhase}, round {rounds.Round}");
            yield return Place(new Vector3(-1.5f, 0.05f, 6f), 180f);
            Check("HUD says get ready", hud != null && hud.BannerShown != null && hud.BannerShown.StartsWith("GET READY"), $"banner '{hud?.BannerShown}'");

            float t0 = Time.time;
            while (rounds.Round < 1 && Time.time - t0 < 8f) yield return null;
            yield return null;
            Check("Round 1 starts by itself", rounds.Round == 1 && rounds.CurrentPhase == RoundManager.Phase.Active && roundsStarted == 1, $"round {rounds.Round}, phase {rounds.CurrentPhase}, after {Time.time - t0:F1} s");
            Check("HUD shows round 1", hud.RoundShown == "1" && hud.BannerShown == "ROUND 1", $"round '{hud.RoundShown}', banner '{hud.BannerShown}'");
            Check("Round 1 has 6 zombies to kill", rounds.ZombiesThisRound == 6 && rounds.ZombiesLeft == 6, $"{rounds.ZombiesThisRound} in round, {rounds.ZombiesLeft} left");

            spawned.Clear(); spawnTimes.Clear();
            t0 = Time.time;
            while (spawned.Count < 2 && Time.time - t0 < 8f) yield return null;
            Check("Round 1 zombies are easy Walkers (75 health, 1 m/s)",
                  spawned.Count >= 2 && spawned.All(z => z.Definition.zombieId == "walker" && Mathf.Approximately(z.Health.Max, 75f) && Mathf.Approximately(z.MoveSpeed, 1f)),
                  string.Join(", ", spawned.Select(z => $"{z.Definition.zombieId} {z.Health.Max:F0}hp {z.MoveSpeed:F2}m/s")));
            float gap = spawnTimes.Count >= 2 ? spawnTimes[1] - spawnTimes[0] : -1f;
            Check("Round 1 zombies come slowly (one every 2 s)", Mathf.Abs(gap - 2f) < 0.1f, $"{gap:F2} s apart");

            var pistol = player.GetComponent<WeaponInventory>().GetSlot(0);
            float pistolHit = pistol != null ? pistol.Definition.damage : 0f;
            Check("Two pistol body shots kill a round 1 zombie", pistolHit * 2f >= 75f && pistolHit < 75f, $"pistol {pistolHit} damage per shot");

            int p0 = points.Points;
            killOnSpawn = true;
            t0 = Time.time;
            while (roundsCleared < 1 && Time.time - t0 < 20f) yield return null;
            killOnSpawn = false;
            yield return null;
            Check("Killing all 6 clears round 1", roundsCleared == 1 && rounds.CurrentPhase == RoundManager.Phase.Intermission && spawned.Count == 6, $"cleared {roundsCleared}, phase {rounds.CurrentPhase}, spawned {spawned.Count}");
            Check("Round 1 kills paid 6 x 60 points", points.Points - p0 == 6 * PlayerPoints.KillPoints, $"+{points.Points - p0}");
            Check("HUD says round 1 survived", hud.BannerShown == "ROUND 1 SURVIVED", $"banner '{hud.BannerShown}'");

            t0 = Time.time;
            while (rounds.Round < 2 && Time.time - t0 < 12f) yield return null;
            float wait = Time.time - t0;
            Check("10 s break, then round 2 starts by itself", rounds.Round == 2 && rounds.CurrentPhase == RoundManager.Phase.Active && wait > 9.5f && wait < 10.6f, $"round {rounds.Round} after {wait:F1} s");
            Check("Round 2 has more zombies (9)", rounds.ZombiesThisRound == 9, $"{rounds.ZombiesThisRound}");
            yield return null; // the HUD redraws on its next Update
            Check("HUD shows round 2", hud.RoundShown == "2", $"'{hud.RoundShown}'");
        }

        // ------------------------------------------------------------------ a late round

        private IEnumerator LateRound12()
        {
            rounds.SkipToRound(12);
            spawned.Clear(); spawnTimes.Clear();
            int cleared0 = roundsCleared;
            killOnSpawn = true;
            float t0 = Time.time;
            while (roundsCleared == cleared0 && Time.time - t0 < 60f) yield return null;
            killOnSpawn = false;
            yield return null;

            int expected = RoundRules.ZombieCount(12, 1);
            int w = spawned.Count(z => z.Definition.zombieId == "walker");
            int r = spawned.Count(z => z.Definition.zombieId == "runner");
            int b = spawned.Count(z => z.Definition.zombieId == "brute");
            Check("Round 12 sends all its zombies (39) and clears", roundsCleared == cleared0 + 1 && spawned.Count == expected, $"spawned {spawned.Count}/{expected}, cleared {roundsCleared > cleared0}");
            Check("Round 12 mixes in Runners and Brutes", r == Mathf.RoundToInt(expected * RoundRules.RunnerShare(12)) && b == Mathf.RoundToInt(expected * RoundRules.BruteShare(12)) && w == expected - r - b,
                  $"{w} walkers, {r} runners, {b} brutes");
            var walker = spawned.FirstOrDefault(z => z.Definition.zombieId == "walker");
            var runner = spawned.FirstOrDefault(z => z.Definition.zombieId == "runner");
            Check("Round 12 zombies are tougher (Walker 182 health)", walker != null && Mathf.Abs(walker.Health.Max - 150f * 1.21f) < 0.5f, walker != null ? $"{walker.Health.Max:F1} hp" : "no walker");
            Check("Round 12 zombies are faster", walker != null && runner != null && Mathf.Abs(walker.MoveSpeed - 1.275f) < 0.01f && Mathf.Abs(runner.MoveSpeed - 4.62f) < 0.01f,
                  $"walker {walker?.MoveSpeed:F2} m/s, runner {runner?.MoveSpeed:F2} m/s");
            Check("The first zombies of a round are never Brutes", spawned.Take(3).All(z => z.Definition.zombieId != "brute"), string.Join(",", spawned.Take(3).Select(z => z.Definition.zombieId)));
            // the order is random, so check many shuffles, not just the one played
            int bad = 0;
            for (int i = 0; i < 300; i++)
            {
                rounds.SkipToRound(30); // 12% Brutes
                for (int k = 0; k < 3; k++) if (rounds.PeekSpawn(k) != null && rounds.PeekSpawn(k).zombieId == "brute") { bad++; break; }
            }
            rounds.SkipToRound(12);
            Check("No Brute in the first three in 300 shuffled rounds", bad == 0, $"{bad} rounds started with a Brute");
        }

        private IEnumerator Round20Cap()
        {
            float maxBefore = ph.Health.Max;
            ph.Health.SetMax(1000000f, true); // keep the player standing for this check only
            rounds.SkipToRound(20);
            int maxAlive = 0;
            float t0 = Time.time;
            while (Time.time - t0 < 14f)
            {
                maxAlive = Mathf.Max(maxAlive, spawner.AliveCount);
                yield return null;
            }
            Check("Round 20 has 63 zombies", rounds.ZombiesThisRound == 63, $"{rounds.ZombiesThisRound}");
            Check("No more than 24 zombies alive at once", maxAlive == RoundRules.MaxAliveAtOnce && rounds.ZombiesLeft > spawner.AliveCount, $"peak {maxAlive} alive, {rounds.ZombiesLeft} left in the round");
            ph.Health.SetMax(maxBefore, true);
        }

        // ------------------------------------------------------------------ game over

        private IEnumerator GameOverAndRestart()
        {
            int kills = points.Kills;
            ph.Health.TakeDamage(new DamageInfo(1000000f, player.transform.position, Vector3.forward, null, "test"));
            yield return null;
            yield return null;
            Check("Game over when no player is standing", rounds.CurrentPhase == RoundManager.Phase.GameOver && rounds.LastGameRound == 20, $"phase {rounds.CurrentPhase}, round {rounds.LastGameRound}");
            Check("Best round is saved", PlayerPrefs.GetInt(RoundManager.BestRoundKey, 0) >= 20 && rounds.BestRound >= 20, $"best {rounds.BestRound}");
            yield return null;
            Check("Game over screen shows the round reached", hud.GameOverVisible && hud.GameOverShown.Contains("You reached round 20") && hud.GameOverShown.Contains("Kills: " + kills),
                  hud.GameOverShown != null ? hud.GameOverShown.Replace("\n", " | ") : "hidden");

            int created = spawner.TotalCreated, alive = spawner.AliveCount;
            int spawnedBefore = spawned.Count;
            yield return Wait(3f);
            Check("No more zombies come after game over", spawned.Count == spawnedBefore, $"{spawned.Count - spawnedBefore} spawned");

            rounds.Restart();
            yield return null;
            var inv = player.GetComponent<WeaponInventory>();
            Check("Play again: back to the start", rounds.CurrentPhase == RoundManager.Phase.Starting && rounds.Round == 0 && spawner.AliveCount == 0, $"phase {rounds.CurrentPhase}, round {rounds.Round}, alive {spawner.AliveCount}");
            Check("Play again: player revived with full health", ph.State == PlayerHealth.LifeState.Alive && Mathf.Approximately(ph.Health.Current, ph.Health.Max), $"state {ph.State}, health {ph.Health.Current}/{ph.Health.Max}");
            Check("Play again: points and kills reset", points.Points == points.StartingPoints && points.Kills == 0, $"points {points.Points}, kills {points.Kills}");
            Check("Play again: starting gun only, full ammo", inv.GetSlot(0) != null && inv.GetSlot(1) == null && inv.GetSlot(0).MagazineFull && inv.CurrentSlot == 0, $"slot 1 {inv.GetSlot(0)?.Definition.displayName}, slot 2 {inv.GetSlot(1)?.Definition.displayName ?? "empty"}");
            Check("Play again: every barricade boarded up", spawner.Barricades.All(b => b.IsFullyRepaired), $"{spawner.Barricades.Count(b => b.IsFullyRepaired)}/{spawner.Barricades.Count}");
            Check("Play again: player back at a spawn point", Vector3.Distance(player.transform.position, new Vector3(-4f, 0f, 6f)) < 0.5f || Vector3.Distance(player.transform.position, new Vector3(-1.5f, 0f, 6f)) < 0.5f, player.transform.position.ToString("F1"));
            yield return null;
            Check("Game over screen hides", !hud.GameOverVisible, "hidden");
            float t0 = Time.time;
            while (rounds.Round < 1 && Time.time - t0 < 8f) yield return null;
            Check("Round 1 starts again", rounds.Round == 1 && rounds.ZombiesThisRound == 6, $"round {rounds.Round}, {rounds.ZombiesThisRound} zombies");
        }

        // ------------------------------------------------------------------ helpers

        private IEnumerator Place(Vector3 pos, float yaw)
        {
            player.Motor.Teleport(pos, Quaternion.Euler(0f, yaw, 0f));
            player.Look.SetLookRotation(yaw, 0f);
            yield return Wait(0.3f);
        }

        private static IEnumerator Wait(float seconds)
        {
            float end = Time.time + seconds;
            while (Time.time < end) yield return null;
        }

        private void Check(string name, bool ok, string detail)
        {
            passed += ok ? 1 : 0;
            failed += ok ? 0 : 1;
            string line = $"{(ok ? "PASS" : "FAIL")}  {name}  ({detail})";
            report.AppendLine(line);
            if (ok) Debug.Log("[RoundsTest] " + line); else Debug.LogError("[RoundsTest] " + line);
        }

        private void Fail(string name, string detail) => Check(name, false, detail);

        private void Finish()
        {
            if (hadBest) PlayerPrefs.SetInt(RoundManager.BestRoundKey, bestBefore);
            else PlayerPrefs.DeleteKey(RoundManager.BestRoundKey);
            PlayerPrefs.Save();
            if (spawner != null) spawner.Spawned -= OnSpawned;
            if (rounds != null) { rounds.RoundStarted -= OnRoundStarted; rounds.RoundCleared -= OnRoundCleared; }
            if (player != null) player.ExternalInput = null;
            string summary = $"Rounds play test finished: {passed} passed, {failed} failed.";
            report.AppendLine(summary);
            System.IO.File.WriteAllText("Temp/RoundsPlayTest.txt", report.ToString());
            if (failed == 0) Debug.Log("[RoundsTest] " + summary); else Debug.LogError("[RoundsTest] " + summary);
            EditorApplication.isPlaying = false;
        }
    }
}
