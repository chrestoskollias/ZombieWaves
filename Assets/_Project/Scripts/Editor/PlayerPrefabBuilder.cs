using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using ZombieWaves.Input;
using ZombieWaves.Level;
using ZombieWaves.Player;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Builds Assets/_Project/Prefabs/Player.prefab from code and places it in Arena01.
    /// Menu: ZombieWaves > Setup > Build Player Prefab, and ... > Place Player In Arena01.
    /// </summary>
    public static class PlayerPrefabBuilder
    {
        public const string PrefabPath = "Assets/_Project/Prefabs/Player.prefab";
        private const string InputPath = "Assets/_Project/Input/ZombieWavesControls.inputactions";
        private const string ArenaPath = "Assets/_Project/Scenes/Arena01.unity";

        [MenuItem("ZombieWaves/Setup/Build Player Prefab")]
        public static GameObject BuildPrefab()
        {
            ProjectLayers.Ensure();
            int playerLayer = ProjectLayers.Layer("Player");
            int viewmodelLayer = ProjectLayers.Layer("Viewmodel");

            var root = new GameObject("Player");
            root.layer = playerLayer;

            var cc = root.AddComponent<CharacterController>();
            cc.radius = 0.35f;
            cc.height = 1.8f;
            cc.center = new Vector3(0f, 0.9f, 0f);
            cc.stepOffset = 0.35f;
            cc.slopeLimit = 45f;
            cc.skinWidth = 0.04f;
            cc.minMoveDistance = 0f;

            // Body: other players will see it; the local player only sees its shadow.
            var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.name = "Body_Placeholder";
            Object.DestroyImmediate(body.GetComponent<Collider>());
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = new Vector3(0f, 0.9f, 0f);
            body.transform.localScale = new Vector3(0.7f, 0.9f, 0.7f);
            body.layer = playerLayer;
            body.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;

            var pivot = new GameObject("CameraPivot").transform;
            pivot.SetParent(root.transform, false);
            pivot.localPosition = new Vector3(0f, 1.65f, 0f);

            var camGo = new GameObject("PlayerCamera");
            camGo.tag = "MainCamera";
            camGo.transform.SetParent(pivot, false);
            var cam = camGo.AddComponent<Camera>();
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 300f;
            cam.fieldOfView = 75f;
            cam.cullingMask = ~(1 << viewmodelLayer);
            camGo.AddComponent<AudioListener>();
            var camData = camGo.AddComponent<UniversalAdditionalCameraData>();
            camData.renderPostProcessing = true;

            // Separate overlay camera for the gun so it never clips into walls.
            var vmCamGo = new GameObject("ViewmodelCamera");
            vmCamGo.transform.SetParent(camGo.transform, false);
            var vmCam = vmCamGo.AddComponent<Camera>();
            vmCam.nearClipPlane = 0.01f;
            vmCam.farClipPlane = 10f;
            vmCam.fieldOfView = 60f;
            vmCam.cullingMask = 1 << viewmodelLayer;
            var vmData = vmCamGo.AddComponent<UniversalAdditionalCameraData>();
            vmData.renderType = CameraRenderType.Overlay;
            vmData.renderShadows = false;
            camData.cameraStack.Add(vmCam);

            var holder = new GameObject("WeaponHolder");
            holder.layer = viewmodelLayer;
            holder.transform.SetParent(camGo.transform, false);

            var reader = root.AddComponent<PlayerInputReader>();
            var motor = root.AddComponent<PlayerMotor>();
            var look = root.AddComponent<PlayerLook>();
            var controller = root.AddComponent<PlayerController>();

            Set(reader, "actions", AssetDatabase.LoadAssetAtPath<InputActionAsset>(InputPath));
            Set(motor, "cameraPivot", pivot);
            Set(look, "cameraPivot", pivot);
            Set(look, "playerCamera", cam);
            Set(controller, "inputReader", reader);
            Set(controller, "motor", motor);
            Set(controller, "look", look);

            PlayerPrefabExtensions.Apply(root); // later steps add weapons, health, interaction here

            Directory.CreateDirectory(Path.GetDirectoryName(PrefabPath));
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);
            Debug.Log("[PlayerPrefabBuilder] Saved " + PrefabPath);
            return prefab;
        }

        [MenuItem("ZombieWaves/Setup/Place Player In Arena01")]
        public static void PlaceInArena()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null) prefab = BuildPrefab();

            Scene arena = SceneManager.GetSceneByPath(ArenaPath);
            if (!arena.IsValid() || !arena.isLoaded) arena = EditorSceneManager.OpenScene(ArenaPath, OpenSceneMode.Additive);

            foreach (var r in arena.GetRootGameObjects())
                if (r.name == "Player" || r.name == "Main Camera") Object.DestroyImmediate(r);

            Transform spawn = null;
            foreach (var sp in Object.FindObjectsByType<SpawnPoint>(FindObjectsInactive.Exclude))
                if (sp.gameObject.scene == arena && sp.kind == SpawnPoint.SpawnKind.Player) { spawn = sp.transform; break; }

            var player = (GameObject)PrefabUtility.InstantiatePrefab(prefab, arena);
            if (spawn != null) player.transform.SetPositionAndRotation(spawn.position, spawn.rotation);

            EditorSceneManager.MarkSceneDirty(arena);
            EditorSceneManager.SaveScene(arena);
            Debug.Log("[PlayerPrefabBuilder] Player placed in Arena01 at " + (spawn != null ? spawn.name : "origin"));
        }

        public static void Set(Object target, string field, Object value)
        {
            var so = new SerializedObject(target);
            var p = so.FindProperty(field);
            if (p == null) { Debug.LogError($"[PlayerPrefabBuilder] {target.GetType().Name} has no field '{field}'"); return; }
            p.objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    /// <summary>Hook for later Phase 1 steps to add their components to the player prefab.</summary>
    public static partial class PlayerPrefabExtensions
    {
        public static void Apply(GameObject root) { ApplyWeapons(root); ApplyHealth(root); ApplyInteraction(root); ApplyBody(root); ApplyMelee(root); ApplyBodyWeapon(root); ApplyRevive(root); ApplyPerks(root); ApplyThrowables(root); ApplyArms(root); }
        static partial void ApplyWeapons(GameObject root);
        static partial void ApplyHealth(GameObject root);
        static partial void ApplyInteraction(GameObject root);
        static partial void ApplyBody(GameObject root);
        static partial void ApplyMelee(GameObject root);
        static partial void ApplyBodyWeapon(GameObject root);
        static partial void ApplyRevive(GameObject root);
        static partial void ApplyPerks(GameObject root);
        static partial void ApplyThrowables(GameObject root);
        static partial void ApplyArms(GameObject root);
    }
}
