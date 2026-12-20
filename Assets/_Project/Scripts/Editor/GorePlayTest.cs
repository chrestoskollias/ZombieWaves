using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using ZombieWaves.Combat;
using ZombieWaves.Player;
using ZombieWaves.PowerUps;
using ZombieWaves.Rounds;
using ZombieWaves.Zombies;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Automated test of the zombie death ragdolls and the gore.
    /// Menu: ZombieWaves > Tests > Run Gore Play Test.
    /// Writes Temp/GorePlayTest.txt and leaves Play mode. Nothing is saved.
    /// </summary>
    [InitializeOnLoad]
    public static class GorePlayTest
    {
        private const string PendingKey = "ZombieWaves.GorePlayTest.Pending";

        static GorePlayTest()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("ZombieWaves/Tests/Run Gore Play Test")]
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
            var go = new GameObject("~GorePlayTestRunner");
            go.hideFlags = HideFlags.DontSave;
            go.AddComponent<GorePlayTestRunner>();
        }
    }

    [DefaultExecutionOrder(-200)]
    public class GorePlayTestRunner : MonoBehaviour
    {
        private PlayerController player;
        private PlayerHealth ph;
        private PlayerPoints points;
        private RoundManager rounds;
        private ZombieSpawner spawner;
        private ZombieDefinition walker, runner, brute;
        private readonly StringBuilder report = new StringBuilder();
        private int passed, failed;
        private int ragLayer, enemyLayer;
        private const float FloorY = 0f;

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
            rounds = FindAnyObjectByType<RoundManager>();
            if (player == null || rounds == null) { Check("Scene has a player and rounds", false, ""); Finish(); yield break; }
            rounds.StopRounds();
            var pum = FindAnyObjectByType<PowerUpManager>();
            if (pum != null) pum.DropsEnabled = false;
            spawner = rounds.Spawner;
            spawner.DespawnAll();
            ph = player.GetComponent<PlayerHealth>();
            points = player.GetComponent<PlayerPoints>();
            walker = spawner.FindType("walker"); runner = spawner.FindType("runner"); brute = spawner.FindType("brute");
            ragLayer = LayerMask.NameToLayer(ZombieRagdoll.LayerName);
            enemyLayer = LayerMask.NameToLayer("Enemy");
            // Player out of reach, looking at the test area.
            player.Motor.Teleport(new Vector3(0f, 0.05f, -29f), Quaternion.Euler(0f, 180f, 0f));
            player.Look.SetLookRotation(180f, 10f);
            yield return Wait(0.2f);

            yield return Setup();
            yield return AliveState();
            yield return RagdollDeath();
            yield return JointDirections("new zombie", null);
            yield return Momentum();
            yield return Decisions();
            yield return GoreCuts(walker);
            yield return GoreCuts(runner);
            yield return GoreCuts(brute);
            yield return HalfCut();
            yield return Weapons();
            yield return SinkAndPool();
            yield return ManyAtOnce();
            yield return RandomKills();
            Finish();
        }

        // ------------------------------------------------------------------ helpers

        private ZombieController SpawnStill(ZombieDefinition type, Vector3 pos, float yaw = 0f)
        {
            var z = spawner.Spawn(type, pos, Quaternion.Euler(0f, yaw, 0f), 50f, 0.01f);
            return z;
        }

        private Transform Bone(ZombieController z, HumanBodyBones b) => z.Animator.GetBoneTransform(b);

        /// <summary>Hits a hitbox the way a bullet would (from the player, through Hitbox).</summary>
        private void HitBone(ZombieController z, HumanBodyBones bone, float amount, float along = -1f, HumanBodyBones next = HumanBodyBones.LastBone, string weapon = "test", Vector3? dirOverride = null)
        {
            var t = Bone(z, bone);
            var hb = t.GetComponent<Hitbox>();
            Vector3 point = t.GetComponent<Collider>().bounds.center;
            if (along >= 0f && next != HumanBodyBones.LastBone) point = Vector3.Lerp(t.position, Bone(z, next).position, along);
            Vector3 dir = dirOverride ?? (point - player.Look.Camera.transform.position).normalized;
            if (!z.Health.IsDead) z.Health.SetMax(1f, true); // any hit kills; the damage amount still decides the gore
            hb.TakeDamage(new DamageInfo(amount, point, dir, player.gameObject, weapon));
        }

        private static string GibInfo(string name, Rigidbody g)
        {
            var box = g.GetComponent<BoxCollider>();
            string size = box != null ? " box " + Vector3.Scale(box.size, g.transform.lossyScale).ToString("F2") : " ragdoll limb";
            return $"{name} centre y={g.worldCenterOfMass.y:F2} speed {g.linearVelocity.magnitude:F2}{size}";
        }

        private static bool Finite(Vector3 v) => !(float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) || float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z));

        // ------------------------------------------------------------------ tests

        private IEnumerator Setup()
        {
            foreach (var d in new[] { walker, runner, brute })
            {
                var rag = d.prefab.GetComponent<ZombieRagdoll>();
                var gore = d.prefab.GetComponent<ZombieGore>();
                Check($"{d.displayName}: has a ragdoll (11 bodies, ~67 kg) and gore parts", rag != null && gore != null && rag.Bones.Count == 11
                      && Mathf.Abs(rag.Bones.Sum(b => b.mass) - 67.5f) < 1f && gore.PartCount >= 15,
                      $"bodies {rag?.Bones.Count}, mass {rag?.Bones.Sum(b => b.mass)}, parts {gore?.PartCount}");
            }
            Check("Ragdoll layer exists and ignores players, living zombies and interact zones", ragLayer >= 0
                  && Physics.GetIgnoreLayerCollision(ragLayer, LayerMask.NameToLayer("Player"))
                  && Physics.GetIgnoreLayerCollision(ragLayer, enemyLayer)
                  && Physics.GetIgnoreLayerCollision(ragLayer, LayerMask.NameToLayer("Interactable"))
                  && !Physics.GetIgnoreLayerCollision(ragLayer, 0) && !Physics.GetIgnoreLayerCollision(ragLayer, ragLayer), $"layer {ragLayer}");
            Check("Player camera shows the Ragdoll layer", (player.Look.Camera.cullingMask & (1 << ragLayer)) != 0, "culling mask");
            yield return null;
        }

        private IEnumerator AliveState()
        {
            var z = SpawnStill(walker, new Vector3(0f, 0f, -36f), 0f);
            yield return Wait(0.6f);
            var rag = z.Ragdoll;
            Check("Alive: bone bodies follow the animation (kinematic) and the animator runs", rag.Bones.All(b => b.body.isKinematic) && z.Animator.enabled && !rag.Active, "kinematic");
            Check("Alive: 10 joints ready, built from the rest pose", z.GetComponentsInChildren<CharacterJoint>(true).Length == 10, $"{z.GetComponentsInChildren<CharacterJoint>(true).Length} joints");
            var cols = z.GetComponentsInChildren<Collider>(true);
            Check("Alive: hitboxes on the Enemy layer, ragdoll-only hand/foot colliders off", cols.Where(c => !rag.IsRagdollOnly(c)).All(c => c.enabled && c.gameObject.layer == enemyLayer)
                  && cols.Where(rag.IsRagdollOnly).All(c => !c.enabled) && cols.Count(rag.IsRagdollOnly) == 4, $"{cols.Length} colliders");
            Check("Alive: normal body shown, split parts hidden", z.Gore.WholeBodyVisible() && !z.Gore.IsSplit && !z.Gore.RegionVisible(GoreRegion.Head), "whole");

            // A real pistol-style ray still finds the hitboxes.
            var cam = player.Look.Camera.transform;
            Vector3 chest = Bone(z, HumanBodyBones.Chest).GetComponent<Collider>().bounds.center;
            var hits = Physics.RaycastAll(cam.position, (chest - cam.position).normalized, 30f, ~((1 << LayerMask.NameToLayer("Player")) | (1 << LayerMask.NameToLayer("Viewmodel"))), QueryTriggerInteraction.Ignore);
            Check("Bullets still hit the zombie's hitboxes", hits.Any(h => h.collider.GetComponent<Hitbox>() != null && h.collider.GetComponent<Hitbox>().Owner == z.Health), $"{hits.Length} hits");
            z.Despawn();
            yield return null;
        }

        private IEnumerator RagdollDeath()
        {
            var z = SpawnStill(walker, new Vector3(0f, 0f, -36f), 0f);
            yield return Wait(0.6f);
            var rag = z.Ragdoll;
            var rest = rag.Bones.Select(b => b.parent >= 0 ? Vector3.Distance(b.bone.position, rag.Bones[b.parent].bone.position) : 0f).ToArray();
            Vector3 hips0 = Bone(z, HumanBodyBones.Hips).position;
            int p0 = points.Points;
            // Body shot from the player (pushing towards -Z), not strong enough to cut.
            HitBone(z, HumanBodyBones.Chest, 60f, dirOverride: Vector3.back);
            var chestBody = rag.BodyFor(Bone(z, HumanBodyBones.Chest));
            yield return new WaitForFixedUpdate();
            float chestPush = Vector3.Dot(chestBody.linearVelocity, Vector3.back);
            yield return null;
            Check("Kill still gives +60 points", points.Points - p0 == PlayerPoints.KillPoints, $"+{points.Points - p0}");
            Check("Death: ragdoll on, animator off, bodies free", rag.Active && !z.Animator.enabled && rag.Bones.All(b => !b.body.isKinematic), $"active {rag.Active}");
            var cols = z.GetComponentsInChildren<Collider>(true).Where(c => c.enabled).ToList();
            Check("Death: body colliders (and hands/feet) on the Ragdoll layer", cols.Count == 15 && cols.All(c => c.gameObject.layer == ragLayer), $"{cols.Count} enabled");
            var any = cols[0];
            var resolved = Hitbox.Resolve(any, out _, out _);
            Check("Bullets pass through the body (dead hitboxes take no damage)", resolved != null && !resolved.CanTakeDamage, "dead hitbox");
            Check("Body shot this strong doesn't tear anything off", z.Gore.Cuts.Count == 0 && !z.Gore.IsSplit, $"{z.Gore.Cuts.Count} cuts");

            yield return Wait(2.5f);
            Vector3 hips = Bone(z, HumanBodyBones.Hips).position;
            float minY = rag.Bones.Min(b => b.bone.position.y);
            Check("Body falls and lies on the floor", hips.y < FloorY + 0.5f && Bone(z, HumanBodyBones.Head).position.y < FloorY + 0.6f, $"hips {hips.y:F2}, head {Bone(z, HumanBodyBones.Head).position.y:F2}");
            Check("No part sinks through the floor", minY > FloorY - 0.06f, $"lowest bone {minY:F2}");
            Check("The hit pushes the chest the way the bullet went", chestPush > 0.3f, $"chest {chestPush:F2} m/s along the shot");
            Check("A body shot doesn't fling the body (lands within 1.5 m)", Vector3.Distance(new Vector3(hips.x, 0, hips.z), new Vector3(hips0.x, 0, hips0.z)) < 1.5f,
                  $"moved {(hips - hips0).ToString("F2")}");
            float worst = 0f, worstCm = 0f; string worstName = "";
            for (int i = 0; i < rag.Bones.Count; i++)
            {
                var b = rag.Bones[i];
                if (b.parent < 0) continue;
                float d = Vector3.Distance(b.bone.position, rag.Bones[b.parent].bone.position);
                float st = Mathf.Abs(d - rest[i]) / Mathf.Max(0.01f, rest[i]);
                float cm = Mathf.Abs(d - rest[i]) * 100f;
                if (cm > worstCm) { worstCm = cm; worst = st; worstName = b.name; }
            }
            Check("Joints hold together (no visibly stretched limbs: under 5 cm)", worstCm < 5f, $"worst {worstCm:F1} cm ({worst * 100f:F0}%) at {worstName}");
            Check("Body has come to rest", rag.Bones.All(b => b.body.linearVelocity.magnitude < 0.6f), $"fastest {rag.Bones.Max(b => b.body.linearVelocity.magnitude):F2} m/s");
            z.Despawn();
            yield return null;
        }

        /// <summary>Hangs a dead zombie by its hips and pushes its shins and forearms both ways.</summary>
        private IEnumerator JointDirections(string label, ZombieController reuse)
        {
            var z = reuse != null ? reuse : SpawnStill(walker, new Vector3(4f, 0f, -36f), 0f);
            yield return Wait(0.5f);
            Vector3 fwd = z.transform.forward;
            z.Health.Kill();
            yield return new WaitForFixedUpdate();
            var rag = z.Ragdoll;
            rag.Bones[0].body.isKinematic = true;
            rag.Bones[1].body.isKinematic = true;
            z.transform.position += Vector3.up * 1.6f;
            Physics.SyncTransforms();
            yield return Wait(1.0f);

            Transform th_l = Bone(z, HumanBodyBones.LeftUpperLeg), ca_l = Bone(z, HumanBodyBones.LeftLowerLeg), ft_l = Bone(z, HumanBodyBones.LeftFoot);
            Transform th_r = Bone(z, HumanBodyBones.RightUpperLeg), ca_r = Bone(z, HumanBodyBones.RightLowerLeg), ft_r = Bone(z, HumanBodyBones.RightFoot);
            Transform ua_l = Bone(z, HumanBodyBones.LeftUpperArm), la_l = Bone(z, HumanBodyBones.LeftLowerArm), h_l = Bone(z, HumanBodyBones.LeftHand);
            Transform ua_r = Bone(z, HumanBodyBones.RightUpperArm), la_r = Bone(z, HumanBodyBones.RightLowerArm), h_r = Bone(z, HumanBodyBones.RightHand);
            var calfL = rag.BodyFor(ca_l); var calfR = rag.BodyFor(ca_r); var foreL = rag.BodyFor(la_l); var foreR = rag.BodyFor(la_r);
            var foreLData = rag.Bones[rag.IndexOf(la_l)]; var foreRData = rag.Bones[rag.IndexOf(la_r)];

            float ElbowFlex(Transform ua, Transform la, Transform h, RagdollBone data)
            {
                Vector3 a = la.TransformDirection(data.axis);
                return Vector3.SignedAngle((la.position - ua.position).normalized, (h.position - la.position).normalized, a);
            }

            float t = 0f;
            while (t < 0.9f)
            {
                yield return new WaitForFixedUpdate();
                t += Time.fixedDeltaTime;
                calfL.AddForceAtPosition(fwd * 160f, ft_l.position, ForceMode.Force);   // try to bend the left knee forwards (wrong way)
                calfR.AddForceAtPosition(-fwd * 160f, ft_r.position, ForceMode.Force);  // bend the right knee backwards (right way)
                Vector3 aL = la_l.TransformDirection(foreLData.axis), aR = la_r.TransformDirection(foreRData.axis);
                Vector3 dL = (h_l.position - la_l.position).normalized, dR = (h_r.position - la_r.position).normalized;
                foreL.AddForceAtPosition(-Vector3.Cross(aL, dL) * 50f, h_l.position, ForceMode.Force); // straighten past straight (wrong way)
                foreR.AddForceAtPosition(Vector3.Cross(aR, dR) * 50f, h_r.position, ForceMode.Force);  // bend (right way)
            }

            Vector3 thL = (ca_l.position - th_l.position).normalized, cL = (ft_l.position - ca_l.position).normalized;
            Vector3 thR = (ca_r.position - th_r.position).normalized, cR = (ft_r.position - ca_r.position).normalized;
            float kneeL = Vector3.Angle(thL, cL), kneeR = Vector3.Angle(thR, cR);
            Check($"Knees don't bend forwards ({label})", kneeL < 12f, $"left knee {kneeL:F0} deg when pushed forwards");
            Check($"Knees bend backwards ({label})", kneeR > 45f && Vector3.Dot(cR, fwd) < Vector3.Dot(thR, fwd) - 0.3f, $"right knee {kneeR:F0} deg when pushed backwards");
            float elbowL = ElbowFlex(ua_l, la_l, h_l, foreLData), elbowR = ElbowFlex(ua_r, la_r, h_r, foreRData);
            Check($"Elbows don't bend backwards ({label})", elbowL > -6f, $"left elbow {elbowL:F0} deg when forced straight");
            Check($"Elbows bend the natural way ({label})", elbowR > 60f, $"right elbow {elbowR:F0} deg when pushed to bend");
            z.Despawn();
            yield return null;
        }

        private IEnumerator Momentum()
        {
            player.Motor.Teleport(new Vector3(0f, 0.05f, -29f), Quaternion.Euler(0f, 180f, 0f));
            var z = spawner.Spawn(runner, new Vector3(0f, 0f, -38.5f), Quaternion.identity, 50f, 1f);
            float t = 0f;
            while (t < 3f && z.GetComponent<UnityEngine.AI.NavMeshAgent>().velocity.magnitude < 3f) { t += Time.deltaTime; yield return null; }
            Vector3 runDir = z.GetComponent<UnityEngine.AI.NavMeshAgent>().velocity; runDir.y = 0f;
            float speed = runDir.magnitude;
            runDir.Normalize();
            yield return null;
            Vector3 hips0 = Bone(z, HumanBodyBones.Hips).position;
            z.Health.Kill(); // no push: any movement is the body's own speed
            yield return Wait(1.5f);
            Vector3 moved = Bone(z, HumanBodyBones.Hips).position - hips0;
            Check("A running zombie keeps its speed and tumbles forwards", speed > 3f && Vector3.Dot(moved, runDir) > 0.3f, $"ran {speed:F1} m/s, slid {Vector3.Dot(moved, runDir):F2} m forwards");
            z.Despawn();
            yield return null;
        }

        private IEnumerator Decisions()
        {
            var z = SpawnStill(walker, new Vector3(0f, 0f, -36f), 0f);
            yield return Wait(0.4f);
            var g = z.Gore;
            Transform la = Bone(z, HumanBodyBones.LeftLowerArm), h = Bone(z, HumanBodyBones.LeftHand), ca = Bone(z, HumanBodyBones.RightLowerLeg), ft = Bone(z, HumanBodyBones.RightFoot);
            Check("Where a hit lands decides what comes off",
                  g.CutForHit(Bone(z, HumanBodyBones.Head), Vector3.zero) == GoreCut.Head
                  && g.CutForHit(Bone(z, HumanBodyBones.LeftUpperArm), Vector3.zero) == GoreCut.ArmL
                  && g.CutForHit(la, Vector3.Lerp(la.position, h.position, 0.3f)) == GoreCut.ForeArmL
                  && g.CutForHit(la, Vector3.Lerp(la.position, h.position, 0.9f)) == GoreCut.HandL
                  && g.CutForHit(Bone(z, HumanBodyBones.LeftUpperLeg), Vector3.zero) == GoreCut.LegL
                  && g.CutForHit(ca, Vector3.Lerp(ca.position, ft.position, 0.4f)) == GoreCut.LowerLegR
                  && g.CutForHit(ca, Vector3.Lerp(ca.position, ft.position, 0.9f)) == GoreCut.FootR
                  && g.CutForHit(Bone(z, HumanBodyBones.Chest), Vector3.zero) == GoreCut.Half
                  && g.CutForHit(Bone(z, HumanBodyBones.Hips), Vector3.zero) == GoreCut.Half, "head/arm/forearm/hand/leg/shin/foot/body");

            DamageInfo Info(HumanBodyBones b, float amount, string weapon)
            {
                var t = Bone(z, b);
                return new DamageInfo(amount, t.GetComponent<Collider>().bounds.center, Vector3.back, player.gameObject, weapon) { HitPart = t.GetComponent<Hitbox>() };
            }
            var head100 = Info(HumanBodyBones.Head, 100f, "pistol");
            Check("Pistol headshot (100): usually takes the head off (78%)", g.Decide(head100, 100f, 0.7f, 1f, 0f).SequenceEqual(new[] { GoreCut.Head }) && g.Decide(head100, 100f, 0.85f, 1f, 0f).Count == 0, "roll 0.70 cuts, 0.85 doesn't");
            var smgBody = Info(HumanBodyBones.Chest, 26f, "smg");
            Check("SMG body shot never cuts", g.Decide(smgBody, 26f, 0f, 0f, 0f).Count == 0, "26 damage");
            var shotgunBody = Info(HumanBodyBones.Chest, 28f, "shotgun");
            Check("Close shotgun blast to the body (8 pellets) cuts it in half", g.Decide(shotgunBody, 224f, 0.99f, 1f, 0f).Contains(GoreCut.Half), "224 damage in one frame");
            Check("Point-blank overkill can tear off a second limb", g.Decide(shotgunBody, 224f, 0.5f, 0.2f, 0f).Count == 2 && g.Decide(shotgunBody, 224f, 0.5f, 0.8f, 0f).Count == 1, "extra roll");
            var arm30 = Info(HumanBodyBones.LeftUpperArm, 30f, "pistol");
            Check("Pistol arm shot (30): sometimes takes the arm (25%)", g.Decide(arm30, 30f, 0.2f, 1f, 0f).SequenceEqual(new[] { GoreCut.ArmL }) && g.Decide(arm30, 30f, 0.3f, 1f, 0f).Count == 0, "roll 0.2 cuts, 0.3 doesn't");
            Check("Knife: heads (40%) and limbs (50%), never cuts the body in half",
                  g.Decide(Info(HumanBodyBones.Head, 150f, DamageInfo.KnifeWeaponId), 150f, 0.35f, 0f, 0f).Contains(GoreCut.Head)
                  && g.Decide(Info(HumanBodyBones.Head, 150f, DamageInfo.KnifeWeaponId), 150f, 0.45f, 0f, 0f).Count == 0
                  && g.Decide(Info(HumanBodyBones.RightLowerArm, 150f, DamageInfo.KnifeWeaponId), 150f, 0.45f, 0f, 0f).Count == 1
                  && g.Decide(Info(HumanBodyBones.Chest, 150f, DamageInfo.KnifeWeaponId), 150f, 0f, 0f, 0f).Count == 0, "knife rolls");
            Check("Arc Caster lightning never cuts", g.Decide(Info(HumanBodyBones.Head, 500f, ZombieGore.NoGoreWeaponId), 500f, 0f, 0f, 0f).Count == 0, "arc_caster");
            Check("A kill with no hit spot (round reset, debug) never cuts", g.Decide(new DamageInfo(500f, Vector3.zero, Vector3.zero, null), 500f, 0f, 0f, 0f).Count == 0, "no hitbox");
            z.Despawn();
            yield return null;
        }

        private IEnumerator GoreCuts(ZombieDefinition type)
        {
            // amount, bone, along, next bone, expected cut, region that must disappear
            var cases = new (HumanBodyBones bone, float along, HumanBodyBones next, GoreCut cut, GoreRegion gone, GoreRegion stays)[]
            {
                (HumanBodyBones.Head, -1f, HumanBodyBones.LastBone, GoreCut.Head, GoreRegion.Head, GoreRegion.Torso),
                (HumanBodyBones.LeftLowerArm, 0.9f, HumanBodyBones.LeftHand, GoreCut.HandL, GoreRegion.HandL, GoreRegion.ForeArmL),
                (HumanBodyBones.RightLowerArm, 0.3f, HumanBodyBones.RightHand, GoreCut.ForeArmR, GoreRegion.ForeArmR, GoreRegion.UpperArmR),
                (HumanBodyBones.LeftUpperArm, -1f, HumanBodyBones.LastBone, GoreCut.ArmL, GoreRegion.UpperArmL, GoreRegion.Torso),
                (HumanBodyBones.RightLowerLeg, 0.4f, HumanBodyBones.RightFoot, GoreCut.LowerLegR, GoreRegion.LowerLegR, GoreRegion.ThighR),
                (HumanBodyBones.LeftLowerLeg, 0.9f, HumanBodyBones.LeftFoot, GoreCut.FootL, GoreRegion.FootL, GoreRegion.LowerLegL),
                (HumanBodyBones.RightUpperLeg, -1f, HumanBodyBones.LastBone, GoreCut.LegR, GoreRegion.ThighR, GoreRegion.Torso),
            };
            int ok = 0;
            var problems = new List<string>();
            int splats0 = GoreFX.SplatCount;
            var zs = new List<(ZombieController z, GoreCut cut, GoreRegion gone, GoreRegion stays, Vector3 cutPoint)>();
            var restLocal = new Vector3[cases.Length];
            for (int i = 0; i < cases.Length; i++)
            {
                var c = cases[i];
                var z = SpawnStill(type, new Vector3(-9f + i * 3f, 0f, -35.5f), 0f);
                zs.Add((z, c.cut, c.gone, c.stays, Vector3.zero));
            }
            yield return Wait(0.6f);
            var skin0 = zs.Select(x => SkinEdges(x.z)).ToList();
            for (int i = 0; i < cases.Length; i++)
            {
                var c = cases[i];
                var z = zs[i].z;
                Vector3 cutPoint = z.Gore.BoneFor(c.cut).position;
                restLocal[i] = z.Gore.BoneFor(c.cut).localPosition;
                // 150 to the head / 100 to a limb (75 after the limb multiplier): a sure cut, below the overkill level.
                HitBone(z, c.bone, c.bone == HumanBodyBones.Head ? 150f : 100f, c.along, c.next);
                zs[i] = (z, c.cut, c.gone, c.stays, cutPoint);
            }
            yield return null;
            foreach (var (z, cut, gone, stays, cutPoint) in zs)
            {
                var g = z.Gore;
                var bone = g.BoneFor(cut);
                var piece = g.Pieces.FirstOrDefault();
                bool solid = cut == GoreCut.HandL || cut == GoreCut.FootL; // hands and feet are cut into solid pieces
                int bi = z.Ragdoll.IndexOf(bone);
                bool good = g.Cuts.SequenceEqual(new[] { cut }) && g.IsSplit && !g.WholeBodyVisible() && g.RegionVisible(stays)
                            && g.Pieces.Count == 1 && piece != null && piece.gameObject.layer == ragLayer && !piece.isKinematic
                            && z.GetComponentsInChildren<ParticleSystem>().Length + (solid ? piece.GetComponentsInChildren<ParticleSystem>().Length : 0) >= 2
                            && (solid ? !g.RegionVisible(gone) && bone.localScale.x < 0.001f && g.Gibs.Count == 1 && piece == g.Gibs[0]
                                        && piece.GetComponentsInChildren<MeshFilter>().Sum(m => m.sharedMesh.vertexCount) > 100
                                      : g.RegionVisible(gone) && g.Gibs.Count == 0 && bi >= 0 && z.Ragdoll.Bones[bi].detached && z.Ragdoll.Bones[bi].joint == null
                                        && piece == z.Ragdoll.Bones[bi].body && bone.localScale.x > 0.99f);
                if (good) ok++; else problems.Add($"{cut}: cuts [{string.Join(",", g.Cuts)}] split {g.IsSplit} gone-visible {g.RegionVisible(gone)} stays-visible {g.RegionVisible(stays)} scale {bone.localScale.x:F4} pieces {g.Pieces.Count} gibs {g.Gibs.Count}");
            }
            Check($"{type.displayName}: head, hand, forearm, arm, lower leg, foot and leg each come off where hit (limbs stay floppy, hands and feet are solid)", ok == cases.Length, problems.Count == 0 ? $"{ok}/{cases.Length}" : string.Join(" | ", problems));
            yield return Wait(0.15f);
            Check($"{type.displayName}: torn-off pieces fly away from the body", zs.All(x => x.z.Gore.Pieces[0].linearVelocity.magnitude > 0.5f || Vector3.Distance(x.z.Gore.Pieces[0].worldCenterOfMass, x.cutPoint) > 0.15f),
                  string.Join(", ", zs.Select(x => $"{x.cut} {x.z.Gore.Pieces[0].linearVelocity.magnitude:F1}m/s")));
            Check($"{type.displayName}: blood pools on the floor", GoreFX.SplatCount >= Mathf.Min(GoreFX.MaxSplats, splats0 + cases.Length), $"{splats0} -> {GoreFX.SplatCount}");
            yield return Wait(2.6f);
            Check($"{type.displayName}: pieces land and stay on the floor", zs.All(x => { var p = x.z.Gore.Pieces[0].worldCenterOfMass; return p.y > FloorY && p.y < FloorY + 0.35f && x.z.Gore.Pieces[0].linearVelocity.magnitude < 0.5f; }),
                  string.Join(", ", zs.Select(x => GibInfo(x.cut.ToString(), x.z.Gore.Pieces[0]))));
            var stretch = zs.Select((x, i) => WorstStretch(x.z, skin0[i], x.cut.ToString())).ToList();
            var worstSkin = stretch.OrderByDescending(s => s.ratio).First();
            Check($"{type.displayName}: no skin stretches from a torn-off piece back to the body", stretch.All(s => s.ok),
                  $"worst {worstSkin.detail}; {zs.Sum(x => x.z.Gore.SkinPinCount)} skin pins");
            var gaps = zs.Select((x, i) => { var b = x.z.Gore.BoneFor(x.cut); return b.parent == null ? 0f : Vector3.Distance(b.position, b.parent.TransformPoint(restLocal[i])); }).ToList();
            Check($"{type.displayName}: torn-off limbs end up apart from the body, but not flung across the map (0.2-4 m)", gaps.Where((d, i) => zs[i].cut != GoreCut.HandL && zs[i].cut != GoreCut.FootL).All(d => d > 0.2f && d < 4f),
                  string.Join(", ", zs.Select((x, i) => $"{x.cut} {gaps[i]:F2} m")));
            var rest = zs.SelectMany(x => x.z.Ragdoll.Bones.Where(b => !b.cut).Select(b => (x.cut, b))).ToList();
            bool Calm() => rest.All(r => Finite(r.b.bone.position) && r.b.body.linearVelocity.magnitude < 0.8f && r.b.bone.position.y > FloorY - 0.06f);
            string Fastest()
            {
                var f = rest.OrderByDescending(r => r.b.body.linearVelocity.magnitude).First();
                return $"fastest {f.b.body.linearVelocity.magnitude:F2} m/s ({f.b.name} of the {f.cut} zombie, y {f.b.bone.position.y:F2}, spin {f.b.body.angularVelocity.magnitude:F1}), lowest {rest.Min(r => r.b.bone.position.y):F2}";
            }
            // A heavy body can still be rolling over at 2.6 s; jitter never stops. So a body still moving gets
            // one more second (before the corpse starts sinking) and must be at rest then.
            string calmDetail = Fastest();
            if (!Calm()) { yield return Wait(0.9f); calmDetail += $"; 0.9 s later {Fastest()}"; }
            Check($"{type.displayName}: bodies come to rest after losing limbs (no flying or jitter)", Calm(), calmDetail);
            foreach (var x in zs) x.z.Despawn();
            yield return null;
        }

        private static Mesh skinTmp;

        /// <summary>Longest triangle edge (m) of every split skin piece, in the pose it has now.</summary>
        private static Dictionary<SkinnedMeshRenderer, float> SkinEdges(ZombieController z)
        {
            var d = new Dictionary<SkinnedMeshRenderer, float>();
            foreach (var p in z.Gore.Parts) if (p.renderer != null) d[p.renderer] = MaxEdge(p.renderer);
            return d;
        }

        private static float MaxEdge(SkinnedMeshRenderer r)
        {
            if (skinTmp == null) skinTmp = new Mesh();
            r.BakeMesh(skinTmp, true);
            var v = skinTmp.vertices;
            var t = skinTmp.triangles;
            float m = 0f;
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                Vector3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                m = Mathf.Max(m, Mathf.Max((a - b).sqrMagnitude, Mathf.Max((b - c).sqrMagnitude, (c - a).sqrMagnitude)));
            }
            return v.Length == 0 ? -1f : Mathf.Sqrt(m);
        }

        /// <summary>Visible skin pieces whose longest edge grew far past the living pose (a stretched strip).</summary>
        private static (bool ok, float ratio, string detail) WorstStretch(ZombieController z, Dictionary<SkinnedMeshRenderer, float> before, string label)
        {
            bool ok = true; float worst = 0f; string detail = "none";
            foreach (var p in z.Gore.Parts)
            {
                var r = p.renderer;
                if (r == null || !r.enabled || !before.TryGetValue(r, out float e0)) continue;
                float e1 = MaxEdge(r);
                bool good = e0 > 0f && e1 >= 0f && e1 <= e0 * 2f + 0.04f;
                float ratio = e0 > 0f ? e1 / e0 : 99f;
                if (!good) ok = false;
                if (ratio > worst || (!good && detail == "none")) { worst = ratio; detail = $"{label}: {r.name} longest edge {e0 * 100f:F1} -> {e1 * 100f:F1} cm"; }
            }
            return (ok, worst, detail);
        }

        private IEnumerator HalfCut()
        {
            var z = SpawnStill(walker, new Vector3(0f, 0f, -36f), 0f);
            yield return Wait(0.6f);
            var halfSkin0 = SkinEdges(z);
            HitBone(z, HumanBodyBones.Hips, 400f);
            yield return null;
            var g = z.Gore;
            var rag = z.Ragdoll;
            Transform hips = Bone(z, HumanBodyBones.Hips), thL = Bone(z, HumanBodyBones.LeftUpperLeg), thR = Bone(z, HumanBodyBones.RightUpperLeg);
            Transform caL = Bone(z, HumanBodyBones.LeftLowerLeg), caR = Bone(z, HumanBodyBones.RightLowerLeg);
            var legBones = new[] { thL, caL, thR, caR }.Select(t => rag.Bones[rag.IndexOf(t)]).ToArray();
            Check("A huge body hit cuts the zombie in half: both legs come off at the hips", g.Cuts.Contains(GoreCut.Half)
                  && rag.Bones[rag.IndexOf(thL)].detached && rag.Bones[rag.IndexOf(thR)].detached && rag.Bones[rag.IndexOf(caL)].joint != null
                  && g.RegionVisible(GoreRegion.Torso) && g.RegionVisible(GoreRegion.ThighL) && g.Gibs.Count == 0,
                  $"cuts [{string.Join(",", g.Cuts)}]");
            Check("Both halves stay ragdolls (the legs keep their knees)", !rag.Bones[0].body.isKinematic && !rag.Bones[1].body.isKinematic && legBones.All(b => !b.body.isKinematic && !b.cut),
                  "hips, chest and legs all free");
            yield return Wait(2.5f);
            float hipsGap = Mathf.Min(Vector3.Distance(thL.position, hips.position), Vector3.Distance(thR.position, hips.position));
            Check("Both halves end up on the floor, apart, and the legs don't stand up on their own",
                  legBones.All(b => b.body.worldCenterOfMass.y < FloorY + 0.3f) && hips.position.y < FloorY + 0.6f && hipsGap > 0.2f,
                  $"leg parts y {string.Join("/", legBones.Select(b => b.body.worldCenterOfMass.y.ToString("F2")))}, hips y {hips.position.y:F2}, gap {hipsGap:F2} m");
            var halfStretch = WorstStretch(z, halfSkin0, "Half");
            Check("Cut in half: no skin stretches between the legs and the body", halfStretch.ok, halfStretch.detail);
            z.Despawn();
            yield return null;
        }

        private IEnumerator Weapons()
        {
            var z1 = SpawnStill(walker, new Vector3(-3f, 0f, -36f), 0f);
            var z2 = SpawnStill(walker, new Vector3(3f, 0f, -36f), 0f);
            yield return Wait(0.5f);
            HitBone(z1, HumanBodyBones.Head, 500f, weapon: ZombieGore.NoGoreWeaponId);
            z2.Health.Kill();
            yield return null;
            Check("Arc Caster and plain kills leave the body whole (but still a ragdoll)", z1.Gore.Cuts.Count == 0 && z2.Gore.Cuts.Count == 0 && z1.Ragdoll.Active && z2.Ragdoll.Active, "no cuts");
            ZombieGore.GoreEnabled = false;
            var z3 = SpawnStill(walker, new Vector3(0f, 0f, -38.5f), 0f);
            yield return Wait(0.4f);
            HitBone(z3, HumanBodyBones.Head, 150f);
            yield return null;
            Check("Gore can be switched off", z3.Gore.Cuts.Count == 0 && z3.Ragdoll.Active, "GoreEnabled = false");
            ZombieGore.GoreEnabled = true;
            z1.Despawn(); z2.Despawn(); z3.Despawn();
            yield return null;
        }

        private IEnumerator SinkAndPool()
        {
            var z = SpawnStill(walker, new Vector3(0f, 0f, -36f), 0f);
            yield return Wait(0.5f);
            HitBone(z, HumanBodyBones.Head, 150f);
            HitBone(z, HumanBodyBones.LeftLowerArm, 100f, 0.3f, HumanBodyBones.LeftHand); // already dead: no effect
            yield return null;
            Check("Only the killing hit tears limbs off", z.Gore.Cuts.Count == 1, $"[{string.Join(",", z.Gore.Cuts)}]");
            Vector3 head = Bone(z, HumanBodyBones.Head).position;
            yield return Wait(3.6f);
            float y0 = z.transform.position.y;
            yield return Wait(0.8f);
            Check("In its last second the body sinks into the floor (physics off)", z.gameObject.activeSelf && z.transform.position.y < y0 - 0.2f && z.Ragdoll.Sinking
                  && z.Ragdoll.Bones.All(b => b.body.isKinematic) && z.Gore.Gibs.All(g => g.isKinematic), $"root y {y0:F2} -> {z.transform.position.y:F2}");
            yield return Wait(0.8f);
            int spurtsLeft = z.GetComponentsInChildren<ParticleSystem>(true).Length;
            Check("Then it goes back to the pool, whole again", !z.gameObject.activeSelf && z.Gore.Gibs.Count == 0 && !z.Gore.IsSplit && z.Gore.WholeBodyVisible()
                  && Bone(z, HumanBodyBones.Head).localScale.x > 0.99f && spurtsLeft == 0, $"active {z.gameObject.activeSelf}, gibs {z.Gore.Gibs.Count}, blood sprays left {spurtsLeft}");
            yield return null;
            Check("Pooled zombie: joints rebuilt, bodies kinematic, hitboxes back on the Enemy layer",
                  z.GetComponentsInChildren<CharacterJoint>(true).Length == 10 && z.Ragdoll.Bones.All(b => b.body.isKinematic && !b.cut && !b.detached)
                  && z.GetComponentsInChildren<Collider>(true).Where(c => !z.Ragdoll.IsRagdollOnly(c)).All(c => c.gameObject.layer == enemyLayer), $"{z.GetComponentsInChildren<CharacterJoint>(true).Length} joints");

            // Re-use exactly this zombie and check it walks and dies properly again.
            ZombieController again = null;
            for (int i = 0; i < 40 && again != z; i++)
            {
                var s = spawner.Spawn(walker, new Vector3(4f, 0f, -36f), Quaternion.identity, 50f, 0.01f);
                if (s != z) { s.Despawn(); continue; }
                again = s;
            }
            Check("The pool gives the same zombie back", again == z, again == z ? "same" : "not found");
            if (again != null)
            {
                yield return Wait(0.5f);
                Check("Re-used zombie is whole and animated", again.Animator.enabled && again.Gore.WholeBodyVisible() && !again.Ragdoll.Active && Bone(again, HumanBodyBones.Head).localScale.x > 0.99f, "whole");
                yield return JointDirections("re-used zombie", again);
            }
        }

        private IEnumerator ManyAtOnce()
        {
            var list = new List<ZombieController>();
            for (int i = 0; i < 20; i++)
                list.Add(SpawnStill(i % 3 == 0 ? runner : i % 3 == 1 ? walker : brute, new Vector3(-10f + (i % 10) * 2.2f, 0f, -35.5f - (i / 10) * 3f), 0f));
            yield return Wait(0.6f);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (var z in list) HitBone(z, HumanBodyBones.Head, 150f);
            sw.Stop();
            Check("20 decapitations in one frame stay fast", sw.ElapsedMilliseconds < 150 && list.All(z => z.Gore.Cuts.Count == 1), $"{sw.ElapsedMilliseconds} ms");
            float worst = 0f, t = 0f;
            while (t < 1.5f) { yield return null; t += Time.unscaledDeltaTime; worst = Mathf.Max(worst, Time.unscaledDeltaTime); }
            Check("20 ragdolls and their pieces don't stall the game", worst < 0.1f, $"slowest frame {worst * 1000f:F0} ms");
            foreach (var z in list) z.Despawn();
            yield return null;
        }

        /// <summary>Moving zombies killed by the knife and by guns on random body parts: nothing may throw.</summary>
        private IEnumerator RandomKills()
        {
            var errors = new List<string>();
            Application.LogCallback onLog = (msg, stack, type) => { if (type == LogType.Exception || type == LogType.Error && !msg.StartsWith("[GoreTest]")) errors.Add(msg + " | " + stack.Split('\n').FirstOrDefault()); };
            Application.logMessageReceived += onLog;
            var rng = new System.Random(1234);
            var types = new[] { walker, runner, brute };
            var allBones = new[] { HumanBodyBones.Head, HumanBodyBones.Chest, HumanBodyBones.Hips, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm,
                                   HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg,
                                   HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg };
            var weaponsUsed = new[] { (DamageInfo.KnifeWeaponId, 150f), ("pistol", 100f), ("shotgun", 230f), ("smg", 60f) };
            int kills = 0, cutsSeen = 0, pointsOk = 0;
            for (int round = 0; round < 6; round++)
            {
                var list = new List<ZombieController>();
                for (int i = 0; i < 10; i++)
                    list.Add(spawner.Spawn(types[i % 3], new Vector3(-10f + i * 2.2f, 0f, -38f), Quaternion.identity, 1f, 1f)); // walking at the player
                yield return Wait(0.7f);
                foreach (var z in list)
                {
                    var bone = Bone(z, allBones[rng.Next(allBones.Length)]);
                    var (weapon, amount) = weaponsUsed[rng.Next(weaponsUsed.Length)];
                    var col = bone.GetComponent<Collider>();
                    Vector3 p = col.bounds.center + (Vector3)(Random.insideUnitSphere * 0.05f);
                    int p0 = points.Points;
                    try
                    {
                        UnityEngine.Random.InitState(rng.Next());
                        z.Health.SetMax(1f, true); // any hit kills; the real damage amount still decides the gore
                        bone.GetComponent<Hitbox>().TakeDamage(new DamageInfo(amount, p, (p - player.Look.Camera.transform.position).normalized, player.gameObject, weapon));
                    }
                    catch (System.Exception e) { errors.Add($"{weapon} on {bone.name}: {e.GetType().Name} {e.Message} | {e.StackTrace?.Split('\n').FirstOrDefault()}"); }
                    if (z.IsDead) kills++;
                    if (points.Points > p0) pointsOk++;
                    cutsSeen += z.Gore.Cuts.Count;
                }
                yield return Wait(1.0f);
                foreach (var z in list) z.Despawn();
                yield return null;
            }
            Application.logMessageReceived -= onLog;
            Check("60 random knife and gun kills on moving zombies: no errors, every kill pays", errors.Count == 0 && kills == 60 && pointsOk == 60,
                  errors.Count == 0 ? $"{kills} kills, {pointsOk} paid, {cutsSeen} limbs off" : string.Join(" || ", errors.Take(3)));
        }

        // ------------------------------------------------------------------ plumbing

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
            if (ok) Debug.Log("[GoreTest] " + line); else Debug.LogError("[GoreTest] " + line);
        }

        private void Finish()
        {
            string summary = $"Gore play test finished: {passed} passed, {failed} failed.";
            report.AppendLine(summary);
            System.IO.File.WriteAllText("Temp/GorePlayTest.txt", report.ToString());
            if (failed == 0) Debug.Log("[GoreTest] " + summary); else Debug.LogError("[GoreTest] " + summary);
            EditorApplication.isPlaying = false;
        }
    }
}
