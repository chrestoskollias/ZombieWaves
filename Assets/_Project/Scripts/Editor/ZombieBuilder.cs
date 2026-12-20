using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using ZombieWaves.Combat;
using ZombieWaves.Zombies;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Builds everything Phase 2 needs from the free Asset Store packs:
    ///   - the zombie Animator Controller (Kevin Iglesias zombie clips + a run clip for Runners)
    ///   - three zombie prefabs (Walker, Runner, Brute) with hitboxes on the bones
    ///   - the three ZombieDefinition assets with their tuning
    ///   - the spawner and test spawner in Arena01
    /// Menu: ZombieWaves > Setup > Build Phase 2 Zombies. Safe to run again: assets are
    /// updated in place so references to them keep working.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class ZombieBuilder
    {
        public const string ControllerPath = "Assets/_Project/Animations/AC_Zombie.controller";
        public const string PrefabFolder = "Assets/_Project/Prefabs/Zombies";
        public const string DefinitionFolder = "Assets/_Project/ScriptableObjects/Zombies";
        public const string MaterialFolder = "Assets/_Project/Art/Materials/Zombies";
        private const string ArenaPath = "Assets/_Project/Scenes/Arena01.unity";

        private const string ShirtModel = "Assets/ZombieMale_AAB/Prefabs/URP/ZombieMale_AAB_URP.prefab";
        private const string ShirtlessModel = "Assets/NewPunch/ShirtlessZombieFree/Prefabs/ShirtlessZombie_FREE_URP.prefab";
        private const string ShirtBodyUrp = "Assets/ZombieMale_AAB/Model/Materials/URP/ZombieMale_Body_MAT_URP.mat";
        private const string ShirtlessBodyUrp = "Assets/NewPunch/ShirtlessZombieFree/Materials/URP/ZombieBB_Body_URP.mat";
        private const string ZombieAnimDir = "Assets/Kevin Iglesias/Zombie Animations/Animations/";
        private const string RunClipPath = "Assets/Kevin Iglesias/Human Animations/Animations/Male/Movement/Run/HumanM@Run01_Forward.fbx";

        // Ground speeds the in-place clips were recorded at (from their root-motion twins).
        private const float WalkClipSpeed = 0.90f;  // Zombie@Walk01 [RM]
        private const float RunClipSpeed = 3.80f;   // HumanM@Run01_Forward [RM]

        public static string DefinitionPath(string id) => $"{DefinitionFolder}/ZMB_{char.ToUpper(id[0]) + id.Substring(1)}.asset";
        public static string PrefabPath(string id) => $"{PrefabFolder}/Zombie_{char.ToUpper(id[0]) + id.Substring(1)}.prefab";

        [MenuItem("ZombieWaves/Setup/Build Phase 2 Zombies")]
        public static void BuildAll()
        {
            ProjectLayers.Ensure();
            foreach (var f in new[] { PrefabFolder, DefinitionFolder, MaterialFolder, Path.GetDirectoryName(ControllerPath) })
                Directory.CreateDirectory(f);
            AssetDatabase.Refresh();

            var clips = LoadClips();
            var controller = BuildController(clips);
            float attackImpact = FindAttackImpact(clips.attack);
            var runnerBody = BuildRunnerMaterial();

            var walker = Definition("walker", "Walker", d =>
            {
                d.maxHealth = 150f; d.staggerDamage = 60f; d.staggerTime = 0.45f; d.staggerCooldown = 1.2f;
                d.moveSpeed = 1.0f; d.runs = false; d.turnSpeed = 300f;
                d.damage = 50f; d.attackRange = 1.4f; d.attackWindup = 0.65f; d.attackDuration = 1.4f;
                d.tearInterval = 1.8f; d.vaultTime = 2.3f; d.scale = 1f;
            });
            var runner = Definition("runner", "Runner", d =>
            {
                d.maxHealth = 100f; d.staggerDamage = 40f; d.staggerTime = 0.35f; d.staggerCooldown = 0.9f;
                d.moveSpeed = 4.2f; d.runs = true; d.turnSpeed = 540f;
                d.damage = 40f; d.attackRange = 1.5f; d.attackWindup = 0.5f; d.attackDuration = 1.1f;
                d.tearInterval = 1.3f; d.vaultTime = 1.5f; d.scale = 1f;
            });
            var brute = Definition("brute", "Brute", d =>
            {
                d.maxHealth = 450f; d.staggerDamage = 150f; d.staggerTime = 0.5f; d.staggerCooldown = 2.5f;
                d.moveSpeed = 0.9f; d.runs = false; d.turnSpeed = 240f;
                d.damage = 90f; d.attackRange = 1.7f; d.attackWindup = 0.85f; d.attackDuration = 1.7f;
                d.tearInterval = 0.6f; d.vaultTime = 2.6f; d.scale = 1.25f;
            });

            walker.prefab = BuildPrefab("walker", ShirtModel, controller, clips, attackImpact, null, keepShirt: true);
            runner.prefab = BuildPrefab("runner", ShirtlessModel, controller, clips, attackImpact, runnerBody, keepShirt: true);
            brute.prefab = BuildPrefab("brute", ShirtModel, controller, clips, attackImpact, null, keepShirt: false);
            foreach (var d in new[] { walker, runner, brute }) EditorUtility.SetDirty(d);
            AssetDatabase.SaveAssets();
            GoreBuilder.BuildAll(); // the prefabs were made from scratch: add the ragdoll and gore again
            ZombieClimbBuilder.Apply(); // window climb clip, IK and climb times

            PlaceSpawner(new[] { walker, runner, brute });
            Debug.Log($"[ZombieBuilder] Phase 2 zombies built (attack impact at {attackImpact:F2}s of {clips.attack.length:F2}s).");
        }

        // ================================================================== clips

        private struct Clips { public AnimationClip idle, walk, run, attack, hit, death; }

        private static Clips LoadClips() => new Clips
        {
            idle = Clip(ZombieAnimDir + "Zombie@Idle01.fbx", "Zombie@Idle01"),
            walk = Clip(ZombieAnimDir + "Zombie@Walk01.fbx", "Zombie@Walk01"),
            attack = Clip(ZombieAnimDir + "Zombie@Attack01.fbx", "Zombie@Attack01"),
            hit = Clip(ZombieAnimDir + "Zombie@Damage01.fbx", "Zombie@Damage01"),
            death = Clip(ZombieAnimDir + "Zombie@Death01_A.fbx", "Zombie@Death01_A"),
            run = Clip(RunClipPath, "HumanM@Run01_Forward"),
        };

        private static AnimationClip Clip(string path, string name)
        {
            var c = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().FirstOrDefault(x => x.name == name);
            if (c == null) throw new FileNotFoundException($"Animation '{name}' not found in {path}. Import the free zombie packs first.");
            return c;
        }

        /// <summary>Samples the attack clip to find when the lunging hand is furthest forward.</summary>
        private static float FindAttackImpact(AnimationClip attack)
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(ShirtModel);
            var go = (GameObject)Object.Instantiate(src);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.transform.position = new Vector3(0f, -500f, 0f);
            var anim = go.GetComponent<Animator>();
            Transform lh = anim.GetBoneTransform(HumanBodyBones.LeftHand), rh = anim.GetBoneTransform(HumanBodyBones.RightHand);
            float best = float.MinValue, bestT = attack.length * 0.3f;
            AnimationMode.StartAnimationMode();
            try
            {
                const int steps = 80;
                for (int i = 0; i <= steps * 0.7f; i++)
                {
                    float t = attack.length * i / steps;
                    AnimationMode.BeginSampling();
                    AnimationMode.SampleAnimationClip(go, attack, t);
                    AnimationMode.EndSampling();
                    float fwd = Mathf.Max(go.transform.InverseTransformPoint(lh.position).z, go.transform.InverseTransformPoint(rh.position).z);
                    if (fwd > best) { best = fwd; bestT = t; }
                }
            }
            finally
            {
                AnimationMode.StopAnimationMode();
                Object.DestroyImmediate(go);
            }
            return bestT;
        }

        // ================================================================== animator controller

        private static AnimatorController BuildController(Clips c)
        {
            var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (ac == null) ac = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            else
            {
                // Rebuild in place (same asset, same GUID) so prefabs keep their reference.
                foreach (var p in ac.parameters) ac.RemoveParameter(p);
                var oldSm = ac.layers[0].stateMachine;
                foreach (var st in oldSm.states.ToArray()) oldSm.RemoveState(st.state);
                foreach (var sub in AssetDatabase.LoadAllAssetsAtPath(ControllerPath).OfType<BlendTree>().ToArray())
                    Object.DestroyImmediate(sub, true);
            }
            ac.AddParameter("MoveBlend", AnimatorControllerParameterType.Float);
            ac.AddParameter("Gait", AnimatorControllerParameterType.Float);
            foreach (var n in new[] { "LocoRate", "AttackRate", "HitRate" })
                ac.AddParameter(new AnimatorControllerParameter { name = n, type = AnimatorControllerParameterType.Float, defaultFloat = 1f });

            var sm = ac.layers[0].stateMachine;

            // Locomotion: idle <-> (walk | run), played faster or slower to match the ground speed.
            var gait = new BlendTree { name = "Gait", blendType = BlendTreeType.Simple1D, blendParameter = "Gait", useAutomaticThresholds = false, hideFlags = HideFlags.HideInHierarchy };
            AssetDatabase.AddObjectToAsset(gait, ac);
            gait.AddChild(c.walk, 0f);
            gait.AddChild(c.run, 1f);
            var loco = new BlendTree { name = "Locomotion", blendType = BlendTreeType.Simple1D, blendParameter = "MoveBlend", useAutomaticThresholds = false, hideFlags = HideFlags.HideInHierarchy };
            AssetDatabase.AddObjectToAsset(loco, ac);
            loco.AddChild(c.idle, 0f);
            loco.AddChild(gait, 1f);

            var locoState = sm.AddState(ZombieController.LocomotionState, new Vector3(300, 0, 0));
            locoState.motion = loco;
            locoState.speedParameter = "LocoRate";
            locoState.speedParameterActive = true;
            sm.defaultState = locoState;

            State(sm, ZombieController.AttackState, c.attack, "AttackRate", 100);
            State(sm, ZombieController.TearState, c.attack, "AttackRate", 200);
            State(sm, ZombieController.HitState, c.hit, "HitRate", 300);
            State(sm, ZombieController.DeathState, c.death, null, 400);
            State(sm, ZombieController.VaultState, c.walk, null, 500).speed = 1.4f;

            EditorUtility.SetDirty(ac);
            AssetDatabase.SaveAssets();
            return ac;
        }

        private static AnimatorState State(AnimatorStateMachine sm, string name, Motion motion, string speedParam, float y)
        {
            var s = sm.AddState(name, new Vector3(300, y, 0));
            s.motion = motion;
            if (speedParam != null) { s.speedParameter = speedParam; s.speedParameterActive = true; }
            return s;
        }

        // ================================================================== materials

        /// <summary>Our own copy of the shirtless zombie's skin with the glowing eyes switched on.</summary>
        private static Material BuildRunnerMaterial()
        {
            var src = AssetDatabase.LoadAssetAtPath<Material>(ShirtlessBodyUrp);
            if (src == null) throw new FileNotFoundException("Shirtless zombie material missing: " + ShirtlessBodyUrp);
            string path = MaterialFolder + "/M_Zombie_Runner_Body.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) { mat = new Material(src); AssetDatabase.CreateAsset(mat, path); }
            else mat.CopyPropertiesFromMaterial(src);
            mat.name = "M_Zombie_Runner_Body";
            mat.EnableKeyword("_EMISSION");
            // URP 17.7 only keeps _EMISSION on with Realtime Direct Emission.
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeDirectEmission;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // ================================================================== prefabs

        private static GameObject BuildPrefab(string id, string modelPath, AnimatorController controller, Clips clips,
                                              float attackImpact, Material bodyOverride, bool keepShirt)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (model == null) throw new FileNotFoundException("Zombie model missing (import the free zombie packs): " + modelPath);
            int enemy = ProjectLayers.Layer("Enemy");

            var root = new GameObject("Zombie_" + char.ToUpper(id[0]) + id.Substring(1));
            root.layer = enemy;

            var body = (GameObject)PrefabUtility.InstantiatePrefab(model);
            PrefabUtility.UnpackPrefabInstance(body, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            body.name = "Body";
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = Vector3.zero;
            body.transform.localRotation = Quaternion.identity;

            // The pack's editor-only eye-glow helper edits shared materials; we use our own material instead.
            foreach (var mb in body.GetComponentsInChildren<MonoBehaviour>(true)) Object.DestroyImmediate(mb);

            var urpBody = AssetDatabase.LoadAssetAtPath<Material>(modelPath == ShirtModel ? ShirtBodyUrp : ShirtlessBodyUrp);
            foreach (var r in body.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null) continue;
                    // A few hidden body parts still point at the Built-in "Standard" material (pink in URP).
                    if (mats[i].shader != null && mats[i].shader.name == "Standard") mats[i] = urpBody;
                    if (bodyOverride != null && mats[i] == urpBody) mats[i] = bodyOverride;
                }
                r.sharedMaterials = mats;
                if (r is SkinnedMeshRenderer smr)
                {
                    smr.updateWhenOffscreen = false;
                    // Room for lunges and bodies lying on the floor, so they aren't culled too early.
                    var b = smr.localBounds;
                    b.Expand(1.0f);
                    smr.localBounds = b;
                }
            }
            if (!keepShirt)
            {
                var shirt = body.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.name.Contains("Shirt"));
                if (shirt != null) Object.DestroyImmediate(shirt.gameObject);
            }

            var animator = body.GetComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false; // the NavMeshAgent moves the zombie
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;

            foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = enemy;

            // ---- gameplay components on the root
            var health = root.AddComponent<Health>();
            var rb = root.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            rb.interpolation = RigidbodyInterpolation.None;

            var agent = root.AddComponent<NavMeshAgent>();
            agent.radius = 0.32f;
            agent.height = 1.8f;
            agent.baseOffset = 0f;
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.MedQualityObstacleAvoidance;
            agent.autoTraverseOffMeshLink = false;
            agent.enabled = false; // switched on when the zombie spawns on the NavMesh

            AddHitboxes(animator, health);

            var zc = root.AddComponent<ZombieController>();
            zc.ConfigureAnimation(animator, attackImpact, clips.attack.length, WalkClipSpeed, RunClipSpeed, clips.hit.length, null);

            string path = PrefabPath(id);
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        /// <summary>Colliders on the bones so bullets hit the body where it actually is.</summary>
        private static void AddHitboxes(Animator animator, Health health)
        {
            Transform B(HumanBodyBones b) => animator.GetBoneTransform(b);

            var head = B(HumanBodyBones.Head);
            if (head != null)
            {
                var col = head.gameObject.AddComponent<SphereCollider>();
                col.radius = 0.12f / Mathf.Max(0.0001f, head.lossyScale.x);
                col.center = head.InverseTransformPoint(head.position + Vector3.up * 0.08f);
                head.gameObject.AddComponent<Hitbox>().Setup(health, true, 1f);
            }
            Capsule(B(HumanBodyBones.Chest) ?? B(HumanBodyBones.Spine), B(HumanBodyBones.Neck), 0.17f, health, 1f);
            Capsule(B(HumanBodyBones.Hips), B(HumanBodyBones.Spine), 0.16f, health, 1f);
            Capsule(B(HumanBodyBones.LeftUpperLeg), B(HumanBodyBones.LeftLowerLeg), 0.085f, health, 0.75f);
            Capsule(B(HumanBodyBones.RightUpperLeg), B(HumanBodyBones.RightLowerLeg), 0.085f, health, 0.75f);
            Capsule(B(HumanBodyBones.LeftLowerLeg), B(HumanBodyBones.LeftFoot), 0.065f, health, 0.75f);
            Capsule(B(HumanBodyBones.RightLowerLeg), B(HumanBodyBones.RightFoot), 0.065f, health, 0.75f);
            Capsule(B(HumanBodyBones.LeftUpperArm), B(HumanBodyBones.LeftLowerArm), 0.065f, health, 0.75f);
            Capsule(B(HumanBodyBones.RightUpperArm), B(HumanBodyBones.RightLowerArm), 0.065f, health, 0.75f);
            Capsule(B(HumanBodyBones.LeftLowerArm), B(HumanBodyBones.LeftHand), 0.055f, health, 0.75f);
            Capsule(B(HumanBodyBones.RightLowerArm), B(HumanBodyBones.RightHand), 0.055f, health, 0.75f);
        }

        private static void Capsule(Transform from, Transform to, float worldRadius, Health health, float multiplier)
        {
            if (from == null || to == null) return;
            var col = from.gameObject.AddComponent<CapsuleCollider>();
            Vector3 localTo = from.InverseTransformPoint(to.position);
            float scale = Mathf.Max(0.0001f, from.lossyScale.x);
            float len = localTo.magnitude;
            // Point the capsule along whichever local axis the bone runs.
            Vector3 a = new Vector3(Mathf.Abs(localTo.x), Mathf.Abs(localTo.y), Mathf.Abs(localTo.z));
            col.direction = a.x > a.y && a.x > a.z ? 0 : a.y > a.z ? 1 : 2;
            col.center = localTo * 0.5f;
            col.radius = worldRadius / scale;
            col.height = len + 2f * col.radius;
            from.gameObject.AddComponent<Hitbox>().Setup(health, false, multiplier);
        }

        // ================================================================== definitions

        private static ZombieDefinition Definition(string id, string displayName, System.Action<ZombieDefinition> tune)
        {
            string path = DefinitionPath(id);
            var d = AssetDatabase.LoadAssetAtPath<ZombieDefinition>(path);
            if (d == null) { d = ScriptableObject.CreateInstance<ZombieDefinition>(); AssetDatabase.CreateAsset(d, path); }
            d.zombieId = id;
            d.displayName = displayName;
            tune(d);
            EditorUtility.SetDirty(d);
            return d;
        }

        // ================================================================== scene

        private static void PlaceSpawner(ZombieDefinition[] types)
        {
            Scene arena = SceneManager.GetSceneByPath(ArenaPath);
            if (!arena.IsValid() || !arena.isLoaded) arena = EditorSceneManager.OpenScene(ArenaPath, OpenSceneMode.Additive);
            foreach (var r in arena.GetRootGameObjects())
                if (r.name == "Zombies") Object.DestroyImmediate(r);

            var go = new GameObject("Zombies");
            SceneManager.MoveGameObjectToScene(go, arena);
            var spawner = go.AddComponent<ZombieSpawner>();
            var so = new SerializedObject(spawner);
            var arr = so.FindProperty("types");
            arr.arraySize = types.Length;
            for (int i = 0; i < types.Length; i++) arr.GetArrayElementAtIndex(i).objectReferenceValue = types[i];
            so.FindProperty("prewarmPerType").intValue = 12;
            so.ApplyModifiedPropertiesWithoutUndo();

            var rounds = go.AddComponent<ZombieWaves.Rounds.RoundManager>();
            var rso = new SerializedObject(rounds);
            rso.FindProperty("spawner").objectReferenceValue = spawner;
            rso.ApplyModifiedPropertiesWithoutUndo();

            var test = go.AddComponent<ZombieTestSpawner>();
            var tso = new SerializedObject(test);
            tso.FindProperty("spawner").objectReferenceValue = spawner;
            tso.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.MarkSceneDirty(arena);
            EditorSceneManager.SaveScene(arena);
        }
    }
}
