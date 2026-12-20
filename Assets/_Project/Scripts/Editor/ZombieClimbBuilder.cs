using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using ZombieWaves.Zombies;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Window climbing for the zombies: builds the climb clip (spine, head, arm and leg shapes keyed at
    /// the climb's poses), puts it on the zombie controller's Vault state with IK switched on, adds the
    /// ZombieWindowClimb IK component to every zombie prefab and sets how long each type takes.
    /// Menu: ZombieWaves > Setup > Apply Zombie Window Climb. Also run by Build Phase 2 Zombies.
    /// </summary>
    public static class ZombieClimbBuilder
    {
        public const string ClipPath = "Assets/_Project/Animations/Zombie@WindowClimb.anim";
        public const string RateParam = "ClimbRate";
        private const string IdleClipPath = "Assets/Kevin Iglesias/Zombie Animations/Animations/Zombie@Idle01.fbx";

        /// <summary>Seconds to climb through: walker, runner, brute.</summary>
        public static readonly (string id, float seconds)[] ClimbTimes = { ("walker", 2.3f), ("runner", 1.5f), ("brute", 2.6f) };

        // The climb's poses (same times as ZombieWindowClimb's keys). Front-Back muscles bend forward
        // when negative; Nod Down-Up looks up when positive.
        private static readonly float[] Times = { 0f, 0.17f, 0.36f, 0.52f, 0.68f, 0.84f, 1f };
        private static readonly (string muscle, float[] values)[] Curves =
        {
            ("Spine Front-Back",        new[] { -0.10f, -0.30f, -0.35f, -0.40f, -0.30f, -0.30f, -0.10f }),
            ("Chest Front-Back",        new[] { -0.08f, -0.22f, -0.25f, -0.30f, -0.22f, -0.22f, -0.08f }),
            ("UpperChest Front-Back",   new[] { -0.05f, -0.15f, -0.18f, -0.20f, -0.15f, -0.15f, -0.05f }),
            ("Neck Nod Down-Up",        new[] {  0.00f,  0.30f,  0.40f,  0.55f,  0.30f,  0.25f,  0.05f }),
            ("Head Nod Down-Up",        new[] {  0.00f,  0.15f,  0.20f,  0.30f,  0.15f,  0.10f,  0.00f }),
            // Arms reach forward (IK puts the hands on the sill while it holds on).
            ("Left Arm Down-Up",        new[] {  0.05f,  0.15f,  0.10f,  0.05f,  0.10f,  0.20f,  0.10f }),
            ("Right Arm Down-Up",       new[] {  0.05f,  0.15f,  0.10f,  0.05f,  0.10f,  0.20f,  0.10f }),
            ("Left Arm Front-Back",     new[] { -0.60f, -0.80f, -0.70f, -0.70f, -0.80f, -0.70f, -0.60f }),
            ("Right Arm Front-Back",    new[] { -0.60f, -0.80f, -0.70f, -0.70f, -0.80f, -0.70f, -0.60f }),
            ("Left Forearm Stretch",    new[] {  0.60f,  0.50f,  0.30f,  0.40f,  0.60f,  0.60f,  0.60f }),
            ("Right Forearm Stretch",   new[] {  0.60f,  0.50f,  0.30f,  0.40f,  0.60f,  0.60f,  0.60f }),
            // Legs bend (IK puts the feet on the ground, sill and floor).
            ("Left Upper Leg Front-Back",  new[] { -0.05f, -0.25f, -0.35f, -0.70f, -0.45f, -0.35f, -0.05f }),
            ("Right Upper Leg Front-Back", new[] { -0.05f, -0.25f, -0.70f, -0.70f, -0.30f, -0.35f, -0.05f }),
            ("Left Lower Leg Stretch",     new[] {  0.90f,  0.60f,  0.50f, -0.40f,  0.00f,  0.30f,  0.90f }),
            ("Right Lower Leg Stretch",    new[] {  0.90f,  0.60f, -0.30f, -0.40f,  0.60f,  0.30f,  0.90f }),
        };

        [MenuItem("ZombieWaves/Setup/Apply Zombie Window Climb")]
        public static void Apply()
        {
            var clip = BuildClip();
            ApplyToController(clip);
            ApplyToPrefabs();
            ApplyClimbTimes();
            AssetDatabase.SaveAssets();
            Debug.Log("[ZombieClimbBuilder] Window climb applied.");
        }

        public static AnimationClip BuildClip()
        {
            var idle = AssetDatabase.LoadAllAssetsAtPath(IdleClipPath).OfType<AnimationClip>().FirstOrDefault(c => c.name == "Zombie@Idle01");
            if (idle == null) throw new FileNotFoundException("Zombie idle clip missing: " + IdleClipPath);
            var names = HumanTrait.MuscleName;
            foreach (var (m, v) in Curves)
            {
                if (System.Array.IndexOf(names, m) < 0) throw new System.Exception("Unknown muscle: " + m);
                if (v.Length != Times.Length) throw new System.Exception("Wrong key count for " + m);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(ClipPath));
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipPath);
            if (clip == null) { clip = new AnimationClip(); AssetDatabase.CreateAsset(clip, ClipPath); }
            clip.ClearCurves();
            clip.name = "Zombie@WindowClimb";
            clip.frameRate = 30f;

            // Root (body) placement from the idle: the IK moves the body along the climb.
            foreach (var b in AnimationUtility.GetCurveBindings(idle).Where(b => b.propertyName.StartsWith("RootT.") || b.propertyName.StartsWith("RootQ.")))
            {
                float v = AnimationUtility.GetEditorCurve(idle, b).Evaluate(0f);
                AnimationUtility.SetEditorCurve(clip, b, AnimationCurve.Constant(0f, 1f, v));
            }
            // Every other muscle holds the idle's pose; the first and last poses are the idle's exactly,
            // so the climb starts and ends on a natural standing pose (feet on the ground).
            var idleMuscles = AnimationUtility.GetCurveBindings(idle).Where(b => b.type == typeof(Animator) && System.Array.IndexOf(names, b.propertyName) >= 0)
                .ToDictionary(b => b.propertyName, b => AnimationUtility.GetEditorCurve(idle, b).Evaluate(0f));
            foreach (var kv in idleMuscles)
                if (!Curves.Any(c => c.muscle == kv.Key))
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), kv.Key), AnimationCurve.Constant(0f, 1f, kv.Value));
            foreach (var (m, v) in Curves)
            {
                var curve = new AnimationCurve();
                for (int i = 0; i < Times.Length; i++)
                {
                    bool end = i == 0 || i == Times.Length - 1;
                    curve.AddKey(new Keyframe(Times[i], end && idleMuscles.TryGetValue(m, out var iv) ? iv : v[i]));
                }
                for (int i = 0; i < curve.length; i++) AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
                for (int i = 0; i < curve.length; i++) AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), m), curve);
            }
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = false;
            settings.stopTime = 1f;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            EditorUtility.SetDirty(clip);
            return clip;
        }

        public static void ApplyToController(AnimationClip clip)
        {
            var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(ZombieBuilder.ControllerPath);
            if (ac == null) throw new FileNotFoundException("Zombie animator controller missing: " + ZombieBuilder.ControllerPath);
            if (!ac.parameters.Any(p => p.name == RateParam))
                ac.AddParameter(new AnimatorControllerParameter { name = RateParam, type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            var vault = ac.layers[0].stateMachine.states.Select(s => s.state).FirstOrDefault(s => s.name == ZombieController.VaultState);
            if (vault == null) throw new System.Exception("Zombie controller has no Vault state");
            vault.motion = clip;
            vault.speed = 1f;
            vault.speedParameter = RateParam;
            vault.speedParameterActive = true;
            vault.writeDefaultValues = true;
            var layers = ac.layers;
            layers[0].iKPass = true; // ZombieWindowClimb places the body, hands and feet
            ac.layers = layers;
            EditorUtility.SetDirty(ac);
        }

        public static void ApplyToPrefabs()
        {
            foreach (var (id, _) in ClimbTimes)
            {
                string path = ZombieBuilder.PrefabPath(id);
                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var anim = root.GetComponentInChildren<Animator>(true);
                    if (anim == null) throw new System.Exception("No animator in " + path);
                    if (anim.GetComponent<ZombieWindowClimb>() == null) anim.gameObject.AddComponent<ZombieWindowClimb>();
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
        }

        public static void ApplyClimbTimes()
        {
            foreach (var (id, seconds) in ClimbTimes)
            {
                var def = AssetDatabase.LoadAssetAtPath<ZombieDefinition>(ZombieBuilder.DefinitionPath(id));
                if (def == null) throw new FileNotFoundException("Zombie definition missing: " + ZombieBuilder.DefinitionPath(id));
                def.vaultTime = seconds;
                EditorUtility.SetDirty(def);
            }
        }
    }
}
