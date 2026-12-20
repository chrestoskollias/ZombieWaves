using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using ZombieWaves.Combat;
using ZombieWaves.Input;
using ZombieWaves.Level;
using ZombieWaves.Player;
using ZombieWaves.Zombies;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Automated Phase 2 play test. Menu: ZombieWaves > Tests > Run Phase 2 Play Test.
    /// Enters Play mode, spawns zombies against the player and checks chasing, attacking,
    /// barricades, stagger, death, pooling, points and frame rate with a 30-zombie horde.
    /// Writes Temp/Phase2PlayTest.txt and leaves Play mode. Nothing it does is saved.
    /// </summary>
    [InitializeOnLoad]
    public static class Phase2PlayTest
    {
        private const string PendingKey = "ZombieWaves.Phase2PlayTest.Pending";

        static Phase2PlayTest()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("ZombieWaves/Tests/Run Phase 2 Play Test")]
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
            var go = new GameObject("~Phase2PlayTestRunner");
            go.hideFlags = HideFlags.DontSave;
            go.AddComponent<Phase2PlayTestRunner>();
        }
    }

    [DefaultExecutionOrder(-200)]
    public class Phase2PlayTestRunner : MonoBehaviour
    {
        private PlayerController player;
        private PlayerHealth ph;
        private PlayerPoints points;
        private ZombieSpawner spawner;
        private ZombieTestSpawner testSpawner;
        private ZombieDefinition walker, runner, brute;
        private readonly StringBuilder report = new StringBuilder();
        private int passed, failed;

        private void Update()
        {
            if (player != null) player.ExternalInput = new PlayerInputFrame { SelectSlot = -1 }; // stand still
        }

        private IEnumerator Start()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (s.isLoaded && s.name != "Arena01" && s != gameObject.scene)
                    foreach (var r in s.GetRootGameObjects()) r.SetActive(false);
            }
            yield return null;
            yield return null;

            // This test drives zombies itself: switch the round system off for it.
            var roundManager = FindAnyObjectByType<ZombieWaves.Rounds.RoundManager>();
            { var pum = FindAnyObjectByType<ZombieWaves.PowerUps.PowerUpManager>(); if (pum != null) pum.DropsEnabled = false; } // random power-ups would change points and ammo
            if (roundManager != null) roundManager.StopRounds();

            player = FindAnyObjectByType<PlayerController>();
            spawner = FindAnyObjectByType<ZombieSpawner>();
            testSpawner = FindAnyObjectByType<ZombieTestSpawner>();
            if (player == null || spawner == null || testSpawner == null)
            {
                Fail("Scene has a player, ZombieSpawner and ZombieTestSpawner", $"player {player != null}, spawner {spawner != null}, test spawner {testSpawner != null}");
                Finish(); yield break;
            }
            ph = player.GetComponent<PlayerHealth>();
            points = player.GetComponent<PlayerPoints>();
            Check("Player has PlayerPoints (starts with 500)", points != null && points.Points == 500, points != null ? $"points {points.Points}" : "missing");
            if (points == null || ph == null) { Finish(); yield break; }

            walker = spawner.FindType("walker"); runner = spawner.FindType("runner"); brute = spawner.FindType("brute");
            Check("Three zombie types exist", walker && runner && brute, $"walker {walker != null}, runner {runner != null}, brute {brute != null}");
            if (!walker || !runner || !brute) { Finish(); yield break; }
            Check("Walker is slow and tanky, Runner fast and weak",
                  runner.moveSpeed > 3f * walker.moveSpeed && runner.maxHealth < walker.maxHealth,
                  $"walker {walker.moveSpeed} m/s {walker.maxHealth} hp, runner {runner.moveSpeed} m/s {runner.maxHealth} hp");
            Check("Brute hits hardest and breaks boards fastest",
                  brute.damage > walker.damage && brute.tearInterval < walker.tearInterval / 2f && brute.maxHealth > walker.maxHealth,
                  $"brute {brute.damage} dmg, {brute.tearInterval}s per board, {brute.maxHealth} hp");
            Check("Pool is pre-warmed (12 of each type)",
                  spawner.PooledCount(walker) >= 12 && spawner.PooledCount(runner) >= 12 && spawner.PooledCount(brute) >= 12 && spawner.AliveCount == 0,
                  $"pooled {spawner.PooledCount(walker)}/{spawner.PooledCount(runner)}/{spawner.PooledCount(brute)}, created {spawner.TotalCreated}");
            var pooledPrefab = spawner.GetComponentsInChildren<NavMeshAgent>(true).FirstOrDefault();
            Check("Pooled zombies wait with their NavMeshAgent off", pooledPrefab != null && !pooledPrefab.enabled && !pooledPrefab.gameObject.activeSelf, pooledPrefab != null ? "inactive" : "none found");

            yield return ChaseAndAttack();
            yield return Dodge();
            yield return HitsStaggerDeath();
            yield return BarricadeBreach();
            yield return Horde();
            Finish();
        }

        // ------------------------------------------------------------------ chase + attack

        private IEnumerator ChaseAndAttack()
        {
            yield return Place(new Vector3(-20f, 0.05f, -6f), 270f);
            HealPlayer();
            var z = spawner.Spawn(runner, new Vector3(-30f, 0f, -6f), Quaternion.Euler(0f, 90f, 0f));
            Check("Spawner hands out a zombie from the pool", z != null && z.gameObject.activeSelf && spawner.AliveCount == 1, $"alive {spawner.AliveCount}");
            if (z == null) yield break;
            var agent = z.GetComponent<NavMeshAgent>();
            Check("Zombie is placed on the NavMesh", agent.enabled && agent.isOnNavMesh, $"on navmesh {agent.isOnNavMesh}");

            float maxSpeed = 0f, t0 = Time.time;
            while (z.CurrentState != ZombieController.State.Attacking && Time.time - t0 < 8f)
            {
                maxSpeed = Mathf.Max(maxSpeed, new Vector2(agent.velocity.x, agent.velocity.z).magnitude);
                yield return null;
            }
            Check("Zombie targets the nearest living player", z.Target == ph, $"target {(z.Target ? z.Target.name : "none")}");
            Check("Runner chases the player and starts an attack", z.CurrentState == ZombieController.State.Attacking, $"state {z.CurrentState} after {Time.time - t0:F1} s");
            Check("Runner runs at ~4.2 m/s", Mathf.Abs(maxSpeed - runner.moveSpeed) < 0.5f, $"top speed {maxSpeed:F2}");
            Check("Runner uses the run animation", z.Animator != null && z.Animator.GetFloat("Gait") > 0.99f, "gait " + (z.Animator != null ? z.Animator.GetFloat("Gait").ToString("F2") : "no animator"));

            float hp0 = ph.Health.Current, start = Time.time, hitAt = -1f;
            bool attackAnim = false;
            while (Time.time - start < 2f && hitAt < 0f)
            {
                var st = z.Animator.GetCurrentAnimatorStateInfo(0);
                var nx = z.Animator.GetNextAnimatorStateInfo(0);
                attackAnim |= st.IsName(ZombieController.AttackState) || nx.IsName(ZombieController.AttackState);
                if (ph.Health.Current < hp0) hitAt = Time.time - start;
                yield return null;
            }
            Check("Attack plays the attack animation", attackAnim, attackAnim ? "Attack state" : "never entered");
            Check("Attack lands after the wind-up (dodge window)", hitAt > 0f && Mathf.Abs(hitAt - runner.attackWindup) < 0.12f, $"hit after {hitAt:F2} s, wind-up {runner.attackWindup} s");
            Check("Attack deals the type's damage", Mathf.Approximately(hp0 - ph.Health.Current, runner.damage), $"{hp0 - ph.Health.Current:F0} damage");
            z.Health.Kill(null);
            yield return Wait(0.2f);
            z.Despawn();
        }

        private IEnumerator Dodge()
        {
            yield return Place(new Vector3(-20f, 0.05f, -6f), 270f);
            HealPlayer();
            var z = spawner.Spawn(walker, new Vector3(-22.5f, 0f, -6f), Quaternion.Euler(0f, 90f, 0f));
            float t0 = Time.time;
            while (z.CurrentState != ZombieController.State.Attacking && Time.time - t0 < 6f) yield return null;
            Check("Walker reaches the player and winds up", z.CurrentState == ZombieController.State.Attacking, $"state {z.CurrentState}");
            yield return Wait(0.2f);
            player.Motor.Teleport(new Vector3(-14f, 0.05f, -6f), Quaternion.Euler(0f, 270f, 0f)); // step back out of reach
            yield return Wait(walker.attackWindup + 0.3f);
            Check("Backing off during the wind-up dodges the hit", Mathf.Approximately(ph.Health.Current, ph.Health.Max) && z.AttacksLanded == 0, $"health {ph.Health.Current}, hits {z.AttacksLanded}");
            yield return Wait(walker.attackDuration);
            Check("Zombie resumes the chase after a missed swing", z.CurrentState == ZombieController.State.Chasing || z.CurrentState == ZombieController.State.Attacking, $"state {z.CurrentState}");
            z.Despawn();
        }

        // ------------------------------------------------------------------ damage, stagger, death, pool

        private IEnumerator HitsStaggerDeath()
        {
            yield return Place(new Vector3(-20f, 0.05f, -6f), 270f);
            HealPlayer();
            ph.Health.SetMax(ph.Health.Max, true);
            var z = spawner.Spawn(walker, new Vector3(-27f, 0f, -6f), Quaternion.Euler(0f, 90f, 0f));
            yield return Wait(0.8f);
            GameObject src = player.gameObject;

            // Bullets hit the bones' colliders
            var head = z.Animator.GetBoneTransform(HumanBodyBones.Head);
            var chest = z.Animator.GetBoneTransform(HumanBodyBones.Chest) ?? z.Animator.GetBoneTransform(HumanBodyBones.Spine);
            Physics.SyncTransforms();
            bool headHit = RayHits(head.position + Vector3.up * 0.05f, z, out bool isHead);
            Check("Ray at the head hits a head hitbox", headHit && isHead, $"hit {headHit}, head {isHead}");
            bool chestHit = RayHits(chest.position, z, out bool chestIsHead);
            Check("Ray at the chest hits a body hitbox", chestHit && !chestIsHead, $"hit {chestHit}, head {chestIsHead}");

            int p0 = points.Points;
            z.Health.TakeDamage(new DamageInfo(30f, z.transform.position, Vector3.forward, src, "test"));
            yield return null;
            Check("Hit gives +10 points", points.Points - p0 == PlayerPoints.HitPoints, $"+{points.Points - p0}");
            Check("Small hit does not stagger", z.CurrentState != ZombieController.State.Staggered, $"state {z.CurrentState}");

            p0 = points.Points;
            z.Health.TakeDamage(new DamageInfo(walker.staggerDamage + 5f, z.transform.position, Vector3.forward, src, "test"));
            yield return null;
            Check("Big hit staggers the zombie", z.CurrentState == ZombieController.State.Staggered, $"state {z.CurrentState}");
            Check("Stagger plays the hit animation", z.Animator.GetCurrentAnimatorStateInfo(0).IsName(ZombieController.HitState) || z.Animator.GetNextAnimatorStateInfo(0).IsName(ZombieController.HitState), "Hit state");
            yield return Wait(walker.staggerTime + 0.2f);
            Check("Zombie recovers from the stagger", z.CurrentState == ZombieController.State.Chasing || z.CurrentState == ZombieController.State.Attacking, $"state {z.CurrentState}");

            p0 = points.Points;
            int k0 = points.Kills, killed0 = spawner.TotalKilled, pooled0 = spawner.PooledCount(walker);
            z.Health.TakeDamage(new DamageInfo(1000f, z.transform.position, Vector3.forward, src, "test"));
            yield return null;
            Check("Kill gives +60 points (not +70)", points.Points - p0 == PlayerPoints.KillPoints, $"+{points.Points - p0}");
            Check("Kill is counted", points.Kills == k0 + 1 && spawner.TotalKilled == killed0 + 1, $"kills {points.Kills}, spawner {spawner.TotalKilled}");
            int enemyLayer = LayerMask.NameToLayer("Enemy");
            Check("Dead zombie stops and its body no longer blocks (no colliders left on the Enemy layer)", z.CurrentState == ZombieController.State.Dead && !z.GetComponent<NavMeshAgent>().enabled
                  && z.GetComponentsInChildren<Collider>().All(c => !c.enabled || c.gameObject.layer != enemyLayer), $"state {z.CurrentState}");
            yield return Wait(0.3f);
            Check("Death turns the body into a physics ragdoll", z.Ragdoll != null && z.Ragdoll.Active && !z.Animator.enabled, $"ragdoll {(z.Ragdoll != null && z.Ragdoll.Active)}");
            yield return Wait(4.0f);
            Check("Body stays for ~5 s", z.gameObject.activeSelf, "still visible at 4.3 s");
            yield return Wait(1.2f);
            Check("Body despawns back into the pool after 5 s", !z.gameObject.activeSelf && spawner.PooledCount(walker) == pooled0 + 1 && spawner.AliveCount == 0, $"active {z.gameObject.activeSelf}, pooled {spawner.PooledCount(walker)}");

            var again = spawner.Spawn(walker, new Vector3(-27f, 0f, -6f), Quaternion.identity);
            Check("Pool reuses zombies instead of creating new ones", again == z && Mathf.Approximately(again.Health.Current, walker.maxHealth)
                  && again.GetComponentsInChildren<Collider>(true).All(c => c.enabled != again.Ragdoll.IsRagdollOnly(c)) && !again.Ragdoll.Active, $"same {again == z}, hp {again.Health.Current}");
            again.Despawn();
        }

        private static bool RayHits(Vector3 target, ZombieController z, out bool head)
        {
            head = false;
            Vector3 from = target + z.transform.forward * 3f;
            if (!Physics.Raycast(from, (target - from).normalized, out var hit, 5f, ~0, QueryTriggerInteraction.Ignore)) return false;
            Hitbox.Resolve(hit.collider, out var health, out head);
            return health == z.Health;
        }

        // ------------------------------------------------------------------ barricade

        private IEnumerator BarricadeBreach()
        {
            var w1 = spawner.Barricades.FirstOrDefault(b => b.name == "Barricade_W1");
            if (w1 == null) { Fail("Barricade W1 exists", "missing"); yield break; }
            foreach (var b in spawner.Barricades) while (!b.IsFullyRepaired) RepairDirect(b);

            yield return Place(new Vector3(w1.PlayerRepairPoint.position.x, 0.05f, w1.PlayerRepairPoint.position.z + 0.2f), 180f);
            // Repairing gives points
            w1.TryTearBoard();
            int p0 = points.Points;
            w1.Interact(player);
            Check("Repairing a board gives +10 points", points.Points - p0 == PlayerPoints.RepairPoints && w1.IsFullyRepaired, $"+{points.Points - p0}");

            yield return Place(new Vector3(-4f, 0.05f, 6f), 180f);
            HealPlayer();
            var z = spawner.Spawn(brute, new Vector3(-5f, 0f, -5f), Quaternion.identity);
            var seen = new HashSet<ZombieController.State>();
            float t0 = Time.time, tearStart = -1f, brokenAt = -1f, insideAt = -1f;
            Barricade chosen = null;
            while (Time.time - t0 < 25f)
            {
                seen.Add(z.CurrentState);
                if (chosen == null && z.TargetBarricade != null) chosen = z.TargetBarricade;
                if (tearStart < 0f && z.CurrentState == ZombieController.State.Tearing) tearStart = Time.time;
                if (brokenAt < 0f && w1.IsBroken) brokenAt = Time.time;
                if (z.transform.position.z > 0.6f && z.CurrentState != ZombieController.State.Vaulting) { insideAt = Time.time; break; }
                yield return null;
            }
            Check("Zombie outside heads for a window", seen.Contains(ZombieController.State.ToWindow) && chosen == w1, $"window {(chosen ? chosen.name : "none")}");
            Check("Zombie tears the boards off", brokenAt > 0f && z.BoardsTorn == w1.MaxBoards, $"torn {z.BoardsTorn}/{w1.MaxBoards}");
            float tearTime = brokenAt - tearStart;
            Check("Brute breaks 5 boards in ~3 s", brokenAt > 0f && tearTime < 4f, $"{tearTime:F1} s");
            Check("Zombie climbs through the broken window", seen.Contains(ZombieController.State.Vaulting) && insideAt > 0f, $"inside after {insideAt - t0:F1} s, at {z.transform.position.ToString("F1")}");
            var agent = z.GetComponent<NavMeshAgent>();
            Check("Zombie lands on the inside NavMesh", agent.enabled && agent.isOnNavMesh, $"on navmesh {agent.isOnNavMesh}");

            float hp0 = ph.Health.Current; t0 = Time.time;
            while (ph.Health.Current >= hp0 && Time.time - t0 < 10f) yield return null;
            Check("Zombie that got in attacks the player", ph.Health.Current < hp0, $"health {ph.Health.Current}");
            z.Despawn();
            foreach (var b in spawner.Barricades) while (!b.IsFullyRepaired) RepairDirect(b);
            HealPlayer();
        }

        private void RepairDirect(Barricade b)
        {
            // Stand the player on the inside for the call, then the test puts them back.
            Vector3 keep = player.transform.position;
            player.transform.position = b.PlayerRepairPoint.position;
            b.Interact(player);
            player.transform.position = keep;
        }

        // ------------------------------------------------------------------ horde

        private IEnumerator Horde()
        {
            yield return Place(new Vector3(-1.5f, 0.05f, 6f), 180f);
            HealPlayer();
            int points0 = points.Points;
            var routine = testSpawner.StartCoroutine(testSpawner.SpawnHorde(30));
            float t0 = Time.time;
            while (testSpawner.IsSpawning && Time.time - t0 < 15f) yield return null;
            var active = spawner.Active.ToList();
            int w = active.Count(z => z.Definition == walker), r = active.Count(z => z.Definition == runner), b = active.Count(z => z.Definition == brute);
            Check("Horde of 30 mixed zombies spawns", active.Count == 30 && w > 0 && r > 0 && b > 0, $"{active.Count} alive: {w} walkers, {r} runners, {b} brutes");
            Check("All horde zombies are on the NavMesh", active.All(z => z.GetComponent<NavMeshAgent>().isOnNavMesh), $"{active.Count(z => z.GetComponent<NavMeshAgent>().isOnNavMesh)}/30");

            var frames = new List<float>(8000);
            float downedAt = -1f, start = Time.time, realStart = Time.realtimeSinceStartup;
            float slowest = 0f, slowestAt = 0f;
            string slowestInfo = "";
            int maxInside = 0;
            while (Time.time - start < 120f)
            {
                float dt = Time.unscaledDeltaTime;
                frames.Add(dt);
                if (frames.Count > 10 && dt > slowest)
                {
                    slowest = dt; slowestAt = Time.realtimeSinceStartup - realStart;
                    slowestInfo = string.Join(",", spawner.Active.GroupBy(z => z.CurrentState).Select(g => g.Key + ":" + g.Count()));
                }
                if (ph.State != PlayerHealth.LifeState.Alive) { downedAt = Time.time - start; break; }
                if (frames.Count % 30 == 0)
                    maxInside = Mathf.Max(maxInside, spawner.Active.Count(z => z.transform.position.z > 0.5f && z.transform.position.z < 10f && Mathf.Abs(z.transform.position.x) < 8f && z.transform.position.y < 2f));
                yield return null;
            }
            int broken = spawner.Barricades.Count(x => x.IsBroken);
            Check("Horde chews through the barricades", broken > 0, $"{broken} windows broken");
            Check("Zombies get inside", maxInside > 0, $"up to {maxInside} inside at once");
            Check("Horde kills (downs) the player", downedAt > 0f, downedAt > 0f ? $"downed after {downedAt:F0} s" : "player survived 120 s");

            frames.RemoveRange(0, Mathf.Min(10, frames.Count));
            float avg = frames.Count > 0 ? frames.Average() : 1f;
            frames.Sort();
            float p99 = frames.Count > 0 ? frames[Mathf.Clamp((int)(frames.Count * 0.99f), 0, frames.Count - 1)] : 1f;
            float worst = frames.Count > 0 ? frames[frames.Count - 1] : 1f;
            string timing = $"avg {1f / avg:F0} fps ({avg * 1000f:F1} ms), 99% of frames under {p99 * 1000f:F1} ms, slowest {worst * 1000f:F0} ms, {frames.Count} frames, vSync {QualitySettings.vSyncCount}";
            Check("30 zombies hold 60 fps on average", 1f / avg >= 58f, timing);
            report.AppendLine($"      slowest frame {slowest * 1000f:F0} ms at {slowestAt:F1} s real time, zombie states then: {slowestInfo}; whole run took {Time.realtimeSinceStartup - realStart:F1} s real time");

            yield return Wait(2f);
            Check("Zombies ignore a downed player", spawner.Active.All(z => z.CurrentState != ZombieController.State.Attacking), $"{spawner.Active.Count(z => z.CurrentState == ZombieController.State.Attacking)} still attacking");

            spawner.KillAll();
            yield return null;
            Check("Kill-all clears the horde", spawner.AliveCount == 0, $"alive {spawner.AliveCount}");
            Check("Pool did not grow past what the horde needed", spawner.TotalCreated <= 3 * 12 + 30, $"created {spawner.TotalCreated}");
        }

        // ------------------------------------------------------------------ helpers

        private void HealPlayer()
        {
            if (ph.State != PlayerHealth.LifeState.Alive) ph.Revive();
            ph.Health.SetMax(ph.Health.Max, true);
        }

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
            if (ok) Pass(name, detail); else Fail(name, detail);
        }

        private void Pass(string name, string detail)
        {
            passed++;
            string line = $"PASS  {name}  ({detail})";
            report.AppendLine(line);
            Debug.Log("[PlayTest2] " + line);
        }

        private void Fail(string name, string detail)
        {
            failed++;
            string line = $"FAIL  {name}  ({detail})";
            report.AppendLine(line);
            Debug.LogError("[PlayTest2] " + line);
        }

        private void Finish()
        {
            if (player != null) player.ExternalInput = null;
            string summary = $"Phase 2 play test finished: {passed} passed, {failed} failed.";
            report.AppendLine(summary);
            System.IO.File.WriteAllText("Temp/Phase2PlayTest.txt", report.ToString());
            if (failed == 0) Debug.Log("[PlayTest2] " + summary); else Debug.LogError("[PlayTest2] " + summary);
            EditorApplication.isPlaying = false;
        }
    }
}
