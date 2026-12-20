using System.Collections;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using ZombieWaves.Combat;
using ZombieWaves.Level;
using ZombieWaves.Player;
using ZombieWaves.Rounds;
using ZombieWaves.Zombies;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Automated test of zombies climbing in through a broken window: every zombie type puts its hands
    /// on the sill, steps up onto it, comes down inside and walks on, with no part of the body passing
    /// through the wall or the floor. Also renders frame-by-frame contact sheets of each climb
    /// (Temp/WindowClimb_[type]_[view].png).
    /// Menu: ZombieWaves > Tests > Run Window Climb Play Test. Writes Temp/WindowClimbPlayTest.txt.
    /// </summary>
    [InitializeOnLoad]
    public static class WindowClimbPlayTest
    {
        private const string PendingKey = "ZombieWaves.WindowClimbPlayTest.Pending";

        static WindowClimbPlayTest()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("ZombieWaves/Tests/Run Window Climb Play Test")]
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
            var go = new GameObject("~WindowClimbPlayTestRunner");
            go.hideFlags = HideFlags.DontSave;
            go.AddComponent<WindowClimbPlayTestRunner>();
        }
    }

    public class WindowClimbPlayTestRunner : MonoBehaviour
    {
        private const float MaxPenetration = 0.03f; // metres a body part may sink into the wall or floor
        private const float HalfWall = 0.15f, HalfWidth = 0.8f, Opening = 1.3f; // window W1..W5 size

        private static readonly (HumanBodyBones bone, float radius)[] Bones =
        {
            (HumanBodyBones.Hips, 0.12f), (HumanBodyBones.Spine, 0.12f), (HumanBodyBones.Chest, 0.13f), (HumanBodyBones.Neck, 0.05f), (HumanBodyBones.Head, 0.10f),
            (HumanBodyBones.LeftUpperLeg, 0.07f), (HumanBodyBones.RightUpperLeg, 0.07f), (HumanBodyBones.LeftLowerLeg, 0.05f), (HumanBodyBones.RightLowerLeg, 0.05f),
            (HumanBodyBones.LeftFoot, 0.04f), (HumanBodyBones.RightFoot, 0.04f), (HumanBodyBones.LeftToes, 0.02f), (HumanBodyBones.RightToes, 0.02f),
            (HumanBodyBones.LeftUpperArm, 0.05f), (HumanBodyBones.RightUpperArm, 0.05f), (HumanBodyBones.LeftLowerArm, 0.04f), (HumanBodyBones.RightLowerArm, 0.04f),
            (HumanBodyBones.LeftHand, 0.02f), (HumanBodyBones.RightHand, 0.02f),
        };

        private ZombieSpawner spawner;
        private PlayerController player;
        private readonly StringBuilder report = new StringBuilder();
        private int passed, failed;

        private IEnumerator Start()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (s.isLoaded && s.name != "Arena01" && s != gameObject.scene)
                    foreach (var r in s.GetRootGameObjects()) r.SetActive(false);
            }
            yield return null;
            player = FindAnyObjectByType<PlayerController>();
            var rounds = FindAnyObjectByType<RoundManager>();
            { var pum = FindAnyObjectByType<ZombieWaves.PowerUps.PowerUpManager>(); if (pum != null) pum.DropsEnabled = false; }
            if (player == null || rounds == null)
            {
                Check("Scene has a player and rounds", false, $"player {player != null}, rounds {rounds != null}");
                Finish(); yield break;
            }
            rounds.StopRounds();
            spawner = rounds.Spawner;
            spawner.DespawnAll();
            var ph = player.GetComponent<Health>();

            foreach (var type in new[] { "walker", "runner", "brute" })
                yield return Climb(type, "Barricade_W1", type == "walker", ph);
            yield return Climb("walker", "Barricade_W4", false, ph);   // upstairs: higher sill on the outside
            yield return Climb("runner", "Barricade_W3", true, ph);   // west wall
            yield return KilledMidClimb(ph);
            Finish();
        }

        // ------------------------------------------------------------------ one climb

        private IEnumerator Climb(string typeId, string windowName, bool shots, Health ph)
        {
            string label = $"{typeId} at {windowName.Replace("Barricade_", "")}";
            var w = spawner.Barricades.FirstOrDefault(b => b.name == windowName);
            var type = spawner.FindType(typeId);
            if (w == null || type == null) { Check(label + ": window and zombie type exist", false, $"window {w != null}, type {type != null}"); yield break; }
            foreach (var b in spawner.Barricades) b.RepairAllInstant();
            w.TearAllBoards();

            Vector3 o = w.transform.position, f = Vector3.ProjectOnPlane(-w.transform.forward, Vector3.up).normalized, r = Vector3.Cross(Vector3.up, f);
            // Player waits inside, away from the window, so the zombie wants to come in.
            player.Motor.Teleport(w.PlayerRepairPoint.position + f * 4.5f + r * 1.5f + Vector3.up * 0.05f, Quaternion.LookRotation(-f));
            Heal(ph);
            yield return null;

            var z = spawner.Spawn(type, w.ZombieAttackPoint.position - f * 2.0f, Quaternion.LookRotation(f));
            var climb = z.Animator != null ? z.Animator.GetComponent<ZombieWindowClimb>() : null;
            Check(label + ": zombie has the climb component", climb != null, climb != null ? "yes" : "missing");
            if (climb == null) { z.Despawn(); yield break; }

            Texture2D[] sheets = shots ? new[] { new Texture2D(1920, 1600, TextureFormat.RGB24, false), new Texture2D(1920, 1600, TextureFormat.RGB24, false) } : null;
            Vector3[] camPos = { o - f * 1.9f + r * 2.2f + Vector3.up * 0.4f, o + f * 2.6f - r * 2.0f + Vector3.up * 0.6f };

            float t0 = Time.time, climbStart = -1f, climbEnd = -1f, lastShot = -1f, maxPen = 0f;
            string penAt = "none";
            float handErr = 0f; int handSamples = 0; float hipsErr = 0f, hipsErrU = 0f, hipsErrDt = 0f;
            bool rightFootOnSill = false, leftFootOnSill = false, headUnderTop = true, sawHandsOnSill = false;
            int shot = 0;
            // Measure and photograph at the end of each frame, after the climb's LateUpdate and the
            // animator have placed every bone: that is the pose the player actually sees. (Mid-frame the
            // zombie has already moved on while its bones still hold last frame's pose.)
            UnityEngine.Events.UnityAction measure = () =>
            {
                if (z == null) return;
                if (climb.Active)
                {
                    if (climbStart < 0f) climbStart = Time.time;
                    float u = climb.Progress;
                    Measure(z, w, u, ref maxPen, ref penAt);
                    if (u > 0.15f && u < 0.85f)
                    {
                        float e = Vector3.Distance(z.Animator.GetBoneTransform(HumanBodyBones.Hips).position, climb.HipsTarget);
                        if (e > hipsErr) { hipsErr = e; hipsErrU = u; hipsErrDt = Time.deltaTime; }
                    }
                    var a = z.Animator;
                    Vector3 L(HumanBodyBones bb) { Vector3 d = a.GetBoneTransform(bb).position - o; return new Vector3(Vector3.Dot(d, r), d.y, Vector3.Dot(d, f)); }
                    if (u > 0.2f && u < 0.34f)
                    {
                        // Hands flat on the sill: wrists just above its top, over the sill's depth.
                        foreach (var hb in new[] { HumanBodyBones.LeftHand, HumanBodyBones.RightHand })
                        {
                            Vector3 h = L(hb);
                            float err = Mathf.Max(Mathf.Abs(h.y - 0.05f) - 0.05f, 0f) + Mathf.Max(Mathf.Abs(h.z) - (HalfWall + 0.05f), 0f);
                            handErr = Mathf.Max(handErr, err); handSamples++;
                        }
                        sawHandsOnSill = true;
                    }
                    if (u > 0.40f && u < 0.50f)
                    {
                        Vector3 rf = L(HumanBodyBones.RightFoot);
                        if (rf.y > -0.01f && rf.y < 0.2f && Mathf.Abs(rf.z) < HalfWall + 0.05f) rightFootOnSill = true;
                    }
                    if (u > 0.50f && u < 0.56f)
                    {
                        Vector3 lf = L(HumanBodyBones.LeftFoot);
                        if (lf.y > -0.01f && lf.y < 0.2f && Mathf.Abs(lf.z) < HalfWall + 0.05f) leftFootOnSill = true;
                    }
                    Vector3 head = L(HumanBodyBones.Head);
                    if (Mathf.Abs(head.z) < HalfWall + 0.1f && head.y > Opening - 0.1f * z.transform.lossyScale.y) headUnderTop = false;
                }
                else if (climbStart > 0f && climbEnd < 0f) climbEnd = Time.time;

                if (shots && (climbStart > 0f) && shot < 20 && Time.time - lastShot >= type.vaultTime / 15f)
                {
                    lastShot = Time.time;
                    for (int v = 0; v < 2; v++) Snap(sheets[v], shot, camPos[v], o + Vector3.up * 0.15f);
                    shot++;
                }
            };
            Application.onBeforeRender += measure;
            while (Time.time - t0 < 30f)
            {
                Heal(ph);
                if (climbEnd > 0f && (!shots || shot >= 20) && Time.time - climbEnd > 0.3f) break;
                yield return null;
            }
            Application.onBeforeRender -= measure;
            if (shots)
                for (int v = 0; v < 2; v++)
                {
                    sheets[v].Apply();
                    System.IO.File.WriteAllBytes($"Temp/WindowClimb_{typeId}_{(v == 0 ? "outside" : "inside")}.png", sheets[v].EncodeToPNG());
                    Destroy(sheets[v]);
                }

            float took = climbEnd - climbStart;
            Check(label + ": climbs through the window", climbStart > 0f && climbEnd > 0f, climbStart > 0f ? $"started after {climbStart - t0:F1} s" : $"never climbed (state {z.CurrentState})");
            Check(label + ": climb takes its set time", climbEnd > 0f && Mathf.Abs(took - type.vaultTime) < 0.25f, $"{took:F2} s (set {type.vaultTime:F2} s)");
            Check(label + ": body follows the climb path", hipsErr < 0.06f * z.transform.lossyScale.y, $"hips at most {hipsErr * 100f:F1} cm off, at {hipsErrU * 100f:F0}% of the climb, frame {hipsErrDt * 1000f:F0} ms, clocks up to {climb.DebugLag * 100f:F1}% apart");
            Check(label + ": both hands on the sill", sawHandsOnSill && handErr < 0.04f, $"worst {handErr * 100f:F1} cm off over {handSamples} samples");
            Check(label + ": right foot steps up onto the sill", rightFootOnSill, rightFootOnSill ? "yes" : "no");
            Check(label + ": left foot follows onto the sill", leftFootOnSill, leftFootOnSill ? "yes" : "no");
            Check(label + ": ducks under the top of the window", headUnderTop, headUnderTop ? "yes" : "head hit the top");
            Check(label + ": no body part goes through the wall or floor", maxPen <= MaxPenetration, $"worst {maxPen * 100f:F1} cm ({penAt})");
            var agent = z.GetComponent<NavMeshAgent>();
            float inside = Vector3.Dot(z.transform.position - o, f);
            Check(label + ": lands inside and walks on", climbEnd > 0f && inside > 0.5f && agent.enabled && agent.isOnNavMesh && z.CurrentState != ZombieController.State.Vaulting,
                  $"{inside:F2} m inside, on navmesh {agent.isOnNavMesh}, {z.CurrentState}");
            Check(label + ": climb IK switched off afterwards", !climb.Active, climb.Active ? "still on" : "off");
            Check(label + ": off-screen animation saving restored afterwards", z.Animator.cullingMode == AnimatorCullingMode.CullUpdateTransforms, z.Animator.cullingMode.ToString());
            z.Despawn();
            yield return null;
        }

        private IEnumerator KilledMidClimb(Health ph)
        {
            var w = spawner.Barricades.First(b => b.name == "Barricade_W2");
            foreach (var b in spawner.Barricades) b.RepairAllInstant();
            w.TearAllBoards();
            Vector3 f = Vector3.ProjectOnPlane(-w.transform.forward, Vector3.up).normalized;
            player.Motor.Teleport(w.PlayerRepairPoint.position + f * 4.5f + Vector3.up * 0.05f, Quaternion.LookRotation(-f));
            var z = spawner.Spawn(spawner.FindType("walker"), w.ZombieAttackPoint.position - f * 1.5f, Quaternion.LookRotation(f));
            var climb = z.Animator.GetComponent<ZombieWindowClimb>();
            float t0 = Time.time;
            while (Time.time - t0 < 20f && !(climb.Active && climb.Progress > 0.45f)) { Heal(ph); yield return null; }
            bool reached = climb.Active;
            z.Health.TakeDamage(new DamageInfo(z.Health.Current + 50f, z.transform.position + Vector3.up, f, player.gameObject, "test"));
            yield return new WaitForSeconds(0.3f);
            Check("Killed mid-climb: dies in the window and goes limp", reached && z.IsDead && !climb.Active && (z.Ragdoll == null || z.Ragdoll.Active),
                  $"reached {reached}, dead {z.IsDead}, climb on {climb.Active}, ragdoll {(z.Ragdoll != null ? z.Ragdoll.Active.ToString() : "none")}");
            yield return new WaitForSeconds(1.5f);
            var hips = z.Animator.GetBoneTransform(HumanBodyBones.Hips);
            Check("Killed mid-climb: body doesn't fall through the floor", hips.position.y > w.PlayerRepairPoint.position.y - 0.3f, $"hips at {hips.position.y:F2} m");
            z.Despawn();
            yield return null;
        }

        // ------------------------------------------------------------------ helpers

        private static void Measure(ZombieController z, Barricade w, float u, ref float maxPen, ref string at)
        {
            var a = z.Animator;
            Vector3 o = w.transform.position, f = Vector3.ProjectOnPlane(-w.transform.forward, Vector3.up).normalized, r = Vector3.Cross(Vector3.up, f);
            float outY = w.ZombieAttackPoint.position.y - o.y, inY = w.PlayerRepairPoint.position.y - o.y;
            float scale = z.transform.lossyScale.y;
            foreach (var (bone, radius) in Bones)
            {
                var t = a.GetBoneTransform(bone);
                if (t == null) continue;
                float rad = radius * scale;
                Vector3 d = t.position - o;
                float x = Vector3.Dot(d, r), y = d.y, zz = Vector3.Dot(d, f);
                float pen = 0f;
                float zPen = HalfWall + rad - Mathf.Abs(zz);
                if (zPen > 0f)
                {
                    float clear = Mathf.Min(HalfWidth - rad - Mathf.Abs(x), Mathf.Min(y - rad, Opening - rad - y));
                    if (clear < 0f) pen = Mathf.Min(zPen, -clear);
                }
                // Feet blend in from the walk cycle, whose toes graze the ground: floors count once the climb has hold of them.
                bool foot = bone == HumanBodyBones.LeftFoot || bone == HumanBodyBones.RightFoot || bone == HumanBodyBones.LeftToes || bone == HumanBodyBones.RightToes;
                if (Mathf.Abs(zz) > HalfWall && (!foot || (u > 0.12f && u < 0.9f)))
                {
                    float floor = zz < 0f ? outY : inY;
                    pen = Mathf.Max(pen, floor - (y - rad));
                }
                if (pen > maxPen) { maxPen = pen; at = $"{bone} at {u * 100f:F0}% of the climb, {x:F2} across, {y:F2} up, {zz:F2} in from the sill centre"; }
            }
        }

        private static void Snap(Texture2D sheet, int cell, Vector3 pos, Vector3 look)
        {
            var go = new GameObject("~ClimbShotCamera");
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = 55f;
            cam.transform.position = pos;
            cam.transform.LookAt(look);
            cam.cullingMask = ~(1 << LayerMask.NameToLayer("Viewmodel"));
            var rt = new RenderTexture(480, 320, 24);
            cam.targetTexture = rt;
            cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(480, 320, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 480, 320), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            sheet.SetPixels((cell % 4) * 480, (4 - cell / 4) * 320, 480, 320, tex.GetPixels());
            cam.targetTexture = null;
            Destroy(rt); Destroy(tex); Destroy(go);
        }

        private static void Heal(Health h) { if (h != null && !h.IsDead && h.Current < h.Max) h.Heal(h.Max); }

        private void Check(string name, bool ok, string detail)
        {
            passed += ok ? 1 : 0;
            failed += ok ? 0 : 1;
            string line = $"{(ok ? "PASS" : "FAIL")}  {name}  ({detail})";
            report.AppendLine(line);
            if (ok) Debug.Log("[ClimbTest] " + line); else Debug.LogError("[ClimbTest] " + line);
        }

        private void Finish()
        {
            string summary = $"Window climb play test finished: {passed} passed, {failed} failed.";
            report.AppendLine(summary);
            System.IO.File.WriteAllText("Temp/WindowClimbPlayTest.txt", report.ToString());
            if (failed == 0) Debug.Log("[ClimbTest] " + summary); else Debug.LogError("[ClimbTest] " + summary);
            EditorApplication.isPlaying = false;
        }
    }
}
