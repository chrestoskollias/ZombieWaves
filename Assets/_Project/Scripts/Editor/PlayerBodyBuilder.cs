using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using ZombieWaves.Player;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Builds the player's visible body: the Survivalist soldier (URP materials) with an Animator
    /// that blends Kevin Iglesias walk/run clips and MoCap Central prone clips.
    /// Menu: ZombieWaves > Setup > Build Player Body. "Build All Phase 1 Content" also runs it.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class PlayerBodyBuilder
    {
        public const string ControllerPath = "Assets/_Project/Animations/AC_PlayerBody.controller";
        public const string BodyPrefabPath = "Assets/_Project/Prefabs/Characters/PlayerBody.prefab";
        private const string SourceCharacter = "Assets/Survivalist/Prefab/Survivalist (2).prefab";
        private const string UrpMaterialDir = "Assets/Survivalist/Materials URP/";
        private const string ProneDir = "Assets/MoCapCentral/MC_Sample/Animations/ProneCrawl/";
        private const string SoldierDir = "Assets/Kevin Iglesias/Human Animations/Animations/";
        private const string KnifeAttackClipPath = SoldierDir + "Male/Combat/1H/HumanM@Attack1H01_R.fbx";
        public const string ThrowClipPath = "Assets/Kevin Iglesias/Human Animations/Animations/Male/Combat/Grenade/HumanM@ThrowGrenade01_L.fbx";
        private const string ReviveDir = "Assets/MoCapCentral/MC_Sample/Animations/Drill/";
        // Gun-holding clips from Kevin Iglesias "Human Animations" (free): hip stance, aimed, reload
        public const string RifleHipClipPath = SoldierDir + "Male/Combat/AssaultRifle/HumanM@AssaultRifle_Aim01.fbx";
        public const string RifleAimClipPath = SoldierDir + "Male/Combat/Rifle/HumanM@Rifle_Aim01.fbx";
        public const string RifleReloadClipPath = SoldierDir + "Male/Combat/AssaultRifle/HumanM@AssaultRifle_Reload01.fbx";
        public const string PistolHipClipPath = SoldierDir + "Male/Combat/Gun/HumanM@Gun_Aim01.fbx";
        public const string PistolAimClipPath = SoldierDir + "Male/Combat/Gun/HumanM@Gun_Aim02.fbx";
        public const string PistolReloadClipPath = SoldierDir + "Male/Combat/Gun/HumanM@Gun_Reload01.fbx";
        private const string UpperBodyMaskPath = "Assets/Kevin Iglesias/Human Animations/Models/Avatar Masks/Human Body Upper Mask.mask";

        // Sub-clips cut from the MoCap Central files (source frames at 30 fps).
        // The cut points were picked by sampling the poses: the drop/get-up without the
        // still lead-in/out, a still prone pose, and one crawl cycle whose ends match.
        private static readonly (string file, string clip, int first, int last, bool loop)[] ProneClips =
        {
            ("MCU_am_Stand_Trans_ProneCrawl", "ProneDown", 4, 72, false),
            ("MCU_am_ProneCrawl_Trans_Stand", "ProneUp", 12, 104, false),
            ("MCU_am_ProneCrawl_CrawlStartStop_Fwd", "ProneIdle", 0, 10, true),
            ("MCU_am_ProneCrawl_CrawlStartStop_Fwd", "ProneCrawl", 60, 112, true),
        };

        [MenuItem("ZombieWaves/Setup/Build Player Body")]
        public static GameObject Build()
        {
            ConfigureProneClips();
            var controller = BuildController();
            return BuildBodyPrefab(controller);
        }

        // ------------------------------------------------------------------ clips

        private static void ConfigureProneClips()
        {
            foreach (var group in ProneClips.GroupBy(c => c.file))
            {
                string path = ProneDir + group.Key + ".FBX";
                var importer = AssetImporter.GetAtPath(path) as ModelImporter;
                if (importer == null) throw new FileNotFoundException("Prone animation missing (import MC Sample from the Asset Store): " + path);

                var clips = (importer.clipAnimations.Length > 0 ? importer.clipAnimations : importer.defaultClipAnimations).ToList();
                var template = importer.defaultClipAnimations[0];
                bool changed = false;
                foreach (var want in group)
                {
                    var existing = clips.FirstOrDefault(c => c.name == want.clip);
                    if (existing != null && existing.firstFrame == want.first && existing.lastFrame == want.last && existing.loopTime == want.loop
                        && existing.lockRootRotation && existing.lockRootHeightY) continue;
                    if (existing != null) clips.Remove(existing);
                    clips.Add(new ModelImporterClipAnimation
                    {
                        name = want.clip,
                        takeName = template.takeName,
                        firstFrame = want.first,
                        lastFrame = want.last,
                        loopTime = want.loop,
                        loopPose = want.loop,
                        // keep the body facing forward and at its height: our CharacterController does the moving
                        lockRootRotation = true,
                        keepOriginalOrientation = true,
                        lockRootHeightY = true,
                        keepOriginalPositionY = true,
                        lockRootPositionXZ = false,
                        keepOriginalPositionXZ = false,
                    });
                    changed = true;
                }
                if (changed)
                {
                    importer.clipAnimations = clips.ToArray();
                    importer.SaveAndReimport();
                }
            }
        }

        private static AnimationClip ProneClip(string file, string clip) => LoadClip(ProneDir + file + ".FBX", clip);

        private static AnimationClip SoldierClip(string name)
        {
            // e.g. "HumanM@Walk01_Forward" -> the in-place version (not the [RM] root-motion one)
            foreach (var guid in AssetDatabase.FindAssets(name.Replace("@", " ") + " t:AnimationClip", new[] { SoldierDir }))
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetFileNameWithoutExtension(p) == name) return LoadClip(p, name);
            }
            throw new FileNotFoundException("Soldier animation missing (import Human Soldier Animations FREE): " + name);
        }

        private static AnimationClip LoadClip(string path, string clipName)
        {
            var clip = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().FirstOrDefault(c => c.name == clipName);
            if (clip == null) throw new FileNotFoundException($"Clip '{clipName}' not found in {path}");
            return clip;
        }

        // ------------------------------------------------------------------ animator controller

        private static AnimatorController BuildController()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ControllerPath));
            // Rebuild in place (same asset, same GUID) so prefabs that use it keep their reference.
            var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (ac == null) ac = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            else
            {
                for (int i = ac.layers.Length - 1; i >= 1; i--) ac.RemoveLayer(i);
                foreach (var param in ac.parameters) ac.RemoveParameter(param);
                var oldSm = ac.layers[0].stateMachine;
                foreach (var st in oldSm.states.ToArray()) oldSm.RemoveState(st.state);
                foreach (var sub in AssetDatabase.LoadAllAssetsAtPath(ControllerPath).OfType<BlendTree>().ToArray())
                    Object.DestroyImmediate(sub, true);
            }
            ac.AddParameter("MoveX", AnimatorControllerParameterType.Float);
            ac.AddParameter("MoveZ", AnimatorControllerParameterType.Float);
            ac.AddParameter(new AnimatorControllerParameter { name = "TransitionSpeed", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            ac.AddParameter("CrawlBlend", AnimatorControllerParameterType.Float);
            ac.AddParameter(new AnimatorControllerParameter { name = "CrawlSpeed", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });

            var sm = ac.layers[0].stateMachine;

            // Upright: 2D blend on the body-relative velocity (m/s): idle, walk in 8 directions, run forward
            var loco = sm.AddState(PlayerBodyAnimator.LocomotionState, new Vector3(300, 0, 0));
            var tree = new BlendTree { name = "Locomotion", blendType = BlendTreeType.FreeformDirectional2D, blendParameter = "MoveX", blendParameterY = "MoveZ", hideFlags = HideFlags.HideInHierarchy };
            AssetDatabase.AddObjectToAsset(tree, ac);
            const float w = 4.5f, d = 3.18f, r = 7f, rd = 4.95f;
            tree.AddChild(SoldierClip("HumanM@MilitaryIdle01"), Vector2.zero);
            tree.AddChild(SoldierClip("HumanM@Walk01_Forward"), new Vector2(0, w));
            tree.AddChild(SoldierClip("HumanM@Walk01_Backward"), new Vector2(0, -w));
            tree.AddChild(SoldierClip("HumanM@Walk01_Left"), new Vector2(-w, 0));
            tree.AddChild(SoldierClip("HumanM@Walk01_Right"), new Vector2(w, 0));
            tree.AddChild(SoldierClip("HumanM@Walk01_ForwardLeft"), new Vector2(-d, d));
            tree.AddChild(SoldierClip("HumanM@Walk01_ForwardRight"), new Vector2(d, d));
            tree.AddChild(SoldierClip("HumanM@Walk01_BackwardLeft"), new Vector2(-d, -d));
            tree.AddChild(SoldierClip("HumanM@Walk01_BackwardRight"), new Vector2(d, -d));
            tree.AddChild(SoldierClip("HumanM@Run01_Forward"), new Vector2(0, r));
            tree.AddChild(SoldierClip("HumanM@Run01_ForwardLeft"), new Vector2(-rd, rd));
            tree.AddChild(SoldierClip("HumanM@Run01_ForwardRight"), new Vector2(rd, rd));
            loco.motion = tree;
            sm.defaultState = loco;

            // Prone: drop down, lie still or crawl, get up (played by PlayerBodyAnimator with CrossFade)
            var down = sm.AddState(PlayerBodyAnimator.ProneDownState, new Vector3(300, 100, 0));
            down.motion = ProneClip("MCU_am_Stand_Trans_ProneCrawl", "ProneDown");
            down.speedParameter = "TransitionSpeed";
            down.speedParameterActive = true;

            var move = sm.AddState(PlayerBodyAnimator.ProneMoveState, new Vector3(300, 200, 0));
            var crawl = new BlendTree { name = "ProneMove", blendType = BlendTreeType.Simple1D, blendParameter = "CrawlBlend", useAutomaticThresholds = false, hideFlags = HideFlags.HideInHierarchy };
            AssetDatabase.AddObjectToAsset(crawl, ac);
            crawl.AddChild(ProneClip("MCU_am_ProneCrawl_CrawlStartStop_Fwd", "ProneIdle"), 0f);
            crawl.AddChild(ProneClip("MCU_am_ProneCrawl_CrawlStartStop_Fwd", "ProneCrawl"), 1f);
            move.motion = crawl;
            move.speedParameter = "CrawlSpeed";
            move.speedParameterActive = true;

            var up = sm.AddState(PlayerBodyAnimator.ProneUpState, new Vector3(300, 300, 0));
            up.motion = ProneClip("MCU_am_ProneCrawl_Trans_Stand", "ProneUp");
            up.speedParameter = "TransitionSpeed";
            up.speedParameterActive = true;

            AddReviveStates(sm);
            AddArmsLayer(ac);   // under the knife layer, so a slash overrides the gun pose
            AddKnifeLayer(ac);

            EditorUtility.SetDirty(ac);
            AssetDatabase.SaveAssets();
            return ac;
        }

        /// <summary>
        /// Reviving a teammate: kneel down, work on them (loops), stand back up.
        /// Uses the free MoCapCentral sample's low drilling motion, which kneels with both hands out low.
        /// </summary>
        private static void AddReviveStates(AnimatorStateMachine sm)
        {
            var kneel = sm.AddState(PlayerBodyAnimator.ReviveKneelState, new Vector3(600, 100, 0));
            kneel.motion = LoadClip(ReviveDir + "MCU_am_Stand_Trans_StandDrillLow.FBX", "MCU_am_Stand_Trans_StandDrillLow");
            kneel.speed = 1.5f; // gets down in about 1 s

            var loop = sm.AddState(PlayerBodyAnimator.ReviveLoopState, new Vector3(600, 200, 0));
            loop.motion = LoadClip(ReviveDir + "MCU_am_StandDrillLow_01_Drill.FBX", "MCU_am_StandDrillLow_01_Drill");

            var toLoop = kneel.AddTransition(loop);
            toLoop.hasExitTime = true;
            toLoop.exitTime = 0.92f;
            toLoop.duration = 0.1f;

            var stand = sm.AddState(PlayerBodyAnimator.ReviveStandState, new Vector3(600, 300, 0));
            var standClip = LoadClip(ReviveDir + "MCU_am_StandDrillLow_Trans_Stand.FBX", "MCU_am_StandDrillLow_Trans_Stand");
            stand.motion = standClip;
            stand.speed = standClip.length / PlayerBodyAnimator.ReviveStandSeconds;
        }

        public static AnimationClip FbxClip(string path) =>
            AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__"));

        /// <summary>
        /// Upper-body layer that holds the gun: rifle or pistol, hip stance / aimed / reload.
        /// BodyWeaponHolder fades it in while a gun is in hand and picks the state.
        /// </summary>
        private static void AddArmsLayer(AnimatorController ac)
        {
            var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(UpperBodyMaskPath);
            var states = new (string name, string path, bool reload)[]
            {
                (BodyWeaponHolder.RifleHipState, RifleHipClipPath, false),
                (BodyWeaponHolder.RifleAimState, RifleAimClipPath, false),
                (BodyWeaponHolder.RifleReloadState, RifleReloadClipPath, true),
                (BodyWeaponHolder.PistolHipState, PistolHipClipPath, false),
                (BodyWeaponHolder.PistolAimState, PistolAimClipPath, false),
                (BodyWeaponHolder.PistolReloadState, PistolReloadClipPath, true),
            };
            if (mask == null || states.Any(s => FbxClip(s.path) == null))
                throw new FileNotFoundException("Gun-holding clips missing (Kevin Iglesias Human Animations): " + string.Join(", ", states.Where(s => FbxClip(s.path) == null).Select(s => s.path)));

            ac.AddParameter(new AnimatorControllerParameter { name = "ReloadSpeed", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            var layerSm = new AnimatorStateMachine { name = BodyWeaponHolder.ArmsLayer, hideFlags = HideFlags.HideInHierarchy };
            AssetDatabase.AddObjectToAsset(layerSm, ac);
            ac.AddLayer(new AnimatorControllerLayer
            {
                name = BodyWeaponHolder.ArmsLayer,
                stateMachine = layerSm,
                avatarMask = mask,
                defaultWeight = 0f, // BodyWeaponHolder fades it in while a gun is held
                blendingMode = AnimatorLayerBlendingMode.Override,
            });
            var empty = layerSm.AddState(BodyWeaponHolder.ArmsEmptyState, new Vector3(300, 0, 0));
            layerSm.defaultState = empty;
            for (int i = 0; i < states.Length; i++)
            {
                var st = layerSm.AddState(states[i].name, new Vector3(300 + (i / 3) * 250, 100 + (i % 3) * 80, 0));
                st.motion = FbxClip(states[i].path);
                if (states[i].reload)
                {
                    st.speedParameter = "ReloadSpeed";
                    st.speedParameterActive = true;
                }
            }
        }

        /// <summary>
        /// Upper-body layer that plays the one-handed slash from "Human Melee Animations FREE"
        /// over walking/running, when the player uses the knife.
        /// </summary>
        private static void AddKnifeLayer(AnimatorController ac)
        {
            var clip = AssetDatabase.LoadAllAssetsAtPath(KnifeAttackClipPath).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__"));
            var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(UpperBodyMaskPath);
            if (clip == null || mask == null)
            {
                Debug.LogWarning("[PlayerBodyBuilder] Knife slash skipped: import Human Melee Animations FREE (" + KnifeAttackClipPath + ")");
                return;
            }
            ac.AddParameter(new AnimatorControllerParameter { name = "MeleeSpeed", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            var layerSm = new AnimatorStateMachine { name = PlayerBodyAnimator.MeleeLayer, hideFlags = HideFlags.HideInHierarchy };
            AssetDatabase.AddObjectToAsset(layerSm, ac);
            ac.AddLayer(new AnimatorControllerLayer
            {
                name = PlayerBodyAnimator.MeleeLayer,
                stateMachine = layerSm,
                avatarMask = mask,
                defaultWeight = 0f, // PlayerBodyAnimator fades it in for the slash
                blendingMode = AnimatorLayerBlendingMode.Override,
            });
            var empty = layerSm.AddState(PlayerBodyAnimator.UpperEmptyState, new Vector3(300, 0, 0));
            layerSm.defaultState = empty;
            var attack = layerSm.AddState(PlayerBodyAnimator.KnifeAttackState, new Vector3(300, 100, 0));
            attack.motion = clip;
            attack.speedParameter = "MeleeSpeed";
            attack.speedParameterActive = true;
            var back = attack.AddTransition(empty);
            back.hasExitTime = true;
            back.exitTime = 0.85f;
            back.duration = 0.15f;

            // Grenade throw (left hand) from the Kevin Iglesias pack, on the same upper-body layer.
            var throwClip = AssetDatabase.LoadAllAssetsAtPath(ThrowClipPath).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__"));
            if (throwClip == null) { Debug.LogWarning("[PlayerBodyBuilder] Grenade throw skipped: clip missing " + ThrowClipPath); return; }
            ac.AddParameter(new AnimatorControllerParameter { name = "ThrowSpeed", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            var throwState = layerSm.AddState(PlayerBodyAnimator.ThrowState, new Vector3(300, 200, 0));
            throwState.motion = throwClip;
            throwState.speedParameter = "ThrowSpeed";
            throwState.speedParameterActive = true;
            var throwBack = throwState.AddTransition(empty);
            throwBack.hasExitTime = true;
            throwBack.exitTime = 0.9f;
            throwBack.duration = 0.15f;
        }

        // ------------------------------------------------------------------ body prefab

        private static GameObject BuildBodyPrefab(AnimatorController controller)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(SourceCharacter);
            if (source == null) throw new FileNotFoundException("Survivalist character missing: " + SourceCharacter);

            var body = (GameObject)PrefabUtility.InstantiatePrefab(source);
            PrefabUtility.UnpackPrefabInstance(body, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            body.name = "PlayerBody";

            // The pack's prefabs use Built-in RP materials; swap each for its URP twin (URP_<name>)
            var missing = new List<string>();
            foreach (var r in body.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null) continue;
                    var urp = AssetDatabase.LoadAssetAtPath<Material>(UrpMaterialDir + "URP_" + mats[i].name + ".mat");
                    if (urp != null) mats[i] = urp; else missing.Add(mats[i].name);
                }
                r.sharedMaterials = mats;
                if (r is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = true; // prone body reaches outside the standing bounds
            }
            if (missing.Count > 0) Debug.LogWarning("[PlayerBodyBuilder] No URP material for: " + string.Join(", ", missing.Distinct()));

            var animator = body.GetComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false; // the CharacterController moves the player
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            int playerLayer = ProjectLayers.Layer("Player");
            foreach (var t in body.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = playerLayer;

            Directory.CreateDirectory(Path.GetDirectoryName(BodyPrefabPath));
            var prefab = PrefabUtility.SaveAsPrefabAsset(body, BodyPrefabPath);
            Object.DestroyImmediate(body);
            Debug.Log("[PlayerBodyBuilder] Saved " + BodyPrefabPath);
            return prefab;
        }
    }

    public static partial class PlayerPrefabExtensions
    {
        static partial void ApplyBody(GameObject root)
        {
            var placeholder = root.transform.Find("Body_Placeholder");
            if (placeholder != null) Object.DestroyImmediate(placeholder.gameObject);

            var bodyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerBodyBuilder.BodyPrefabPath);
            if (bodyPrefab == null) bodyPrefab = PlayerBodyBuilder.Build();
            var body = (GameObject)PrefabUtility.InstantiatePrefab(bodyPrefab, root.transform);
            body.transform.localPosition = Vector3.zero;
            body.transform.localRotation = Quaternion.identity;

            var anim = root.AddComponent<PlayerBodyAnimator>();
            PlayerPrefabBuilder.Set(anim, "animator", body.GetComponent<Animator>());
            PlayerPrefabBuilder.Set(anim, "motor", root.GetComponent<PlayerMotor>());
            PlayerPrefabBuilder.Set(anim, "health", root.GetComponent<PlayerHealth>());
        }
    }
}
