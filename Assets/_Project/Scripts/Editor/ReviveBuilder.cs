using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using ZombieWaves.Interaction;
using ZombieWaves.Player;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// The revive system.
    /// Player: ReviveTarget (teammates hold F on you while you are down), PlayerReviveState
    /// (kneel, gun lowered while you revive someone) and PlayerSpectator (after bleeding out).
    /// Body: kneel / work / stand states from the free MoCapCentral sample (see PlayerBodyBuilder).
    /// Revive machine: the free MoCapCentral vending machine model with a REVIVE sign, in the
    /// start room's north-east corner (past the top of the stairs, against the east wall).
    /// Menu: ZombieWaves > Setup > Build Revive System.
    /// </summary>
    public static class ReviveBuilder
    {
        private const string ArenaPath = "Assets/_Project/Scenes/Arena01.unity";
        private const string VendPrefab = "Assets/MoCapCentral/MC_Sample/Demo/Objects/VendingMachine/SM_Vend.prefab";

        // The model's front is its local +Z face at the origin; it is 1.10 wide, 2.0 tall, 1.32 deep.
        private const float Width = 1.10f, Height = 2.0f, Depth = 1.32f;
        // Back against the east wall (inner face x = 7.85), front facing west into the room.
        public static readonly Vector3 MachinePosition = new Vector3(7.85f - Depth - 0.01f, 0f, 8.9f);
        public const float MachineYaw = -90f;

        [MenuItem("ZombieWaves/Setup/Build Revive System")]
        public static void BuildAll()
        {
            PlayerBodyBuilder.Build();          // adds the kneel/revive states to the body animator
            PlayerPrefabBuilder.BuildPrefab();  // adds ReviveTarget, PlayerReviveState, PlayerSpectator
            PlayerPrefabBuilder.PlaceInArena();
            PlaceReviveMachine();
            AssetDatabase.SaveAssets();
            Debug.Log("[ReviveBuilder] Revive system built.");
        }

        // ================================================================== player

        public static void ApplyRevive(GameObject root)
        {
            var health = root.GetComponent<PlayerHealth>();

            var zoneGo = new GameObject("ReviveZone");
            zoneGo.layer = ProjectLayers.Layer("Interactable");
            zoneGo.transform.SetParent(root.transform, false);
            zoneGo.transform.localPosition = new Vector3(0f, 0.4f, 0f);
            var zone = zoneGo.AddComponent<SphereCollider>();
            zone.isTrigger = true;
            zone.radius = 0.6f;
            zone.enabled = false; // ReviveTarget switches it on while the player is down

            var target = root.AddComponent<ReviveTarget>();
            PlayerPrefabBuilder.Set(target, "health", health);
            PlayerPrefabBuilder.Set(target, "zone", zone);

            var state = root.AddComponent<PlayerReviveState>();
            PlayerPrefabBuilder.Set(state, "player", root.GetComponent<PlayerController>());
            PlayerPrefabBuilder.Set(state, "weapons", root.GetComponent<ZombieWaves.Weapons.WeaponController>());

            var spectator = root.AddComponent<PlayerSpectator>();
            PlayerPrefabBuilder.Set(spectator, "player", root.GetComponent<PlayerController>());
            PlayerPrefabBuilder.Set(spectator, "health", health);

            var body = root.GetComponent<PlayerBodyAnimator>();
            if (body != null) PlayerPrefabBuilder.Set(body, "reviveState", state);
        }

        // ================================================================== revive machine

        [MenuItem("ZombieWaves/Setup/Place Revive Machine")]
        public static void PlaceReviveMachine()
        {
            var vend = AssetDatabase.LoadAssetAtPath<GameObject>(VendPrefab);
            if (vend == null) throw new FileNotFoundException("Vending machine model missing (MoCapCentral free sample): " + VendPrefab);

            Scene arena = SceneManager.GetSceneByPath(ArenaPath);
            if (!arena.IsValid() || !arena.isLoaded) arena = EditorSceneManager.OpenScene(ArenaPath, OpenSceneMode.Additive);
            foreach (var r in arena.GetRootGameObjects())
                if (r.name == "ReviveMachine") Object.DestroyImmediate(r);

            var root = new GameObject("ReviveMachine");
            SceneManager.MoveGameObjectToScene(root, arena);
            root.transform.SetPositionAndRotation(MachinePosition, Quaternion.Euler(0f, MachineYaw, 0f));

            var model = (GameObject)PrefabUtility.InstantiatePrefab(vend, arena);
            model.name = "Model";
            model.transform.SetParent(root.transform, false);

            // one collider for players and bullets
            var block = root.AddComponent<BoxCollider>();
            block.center = new Vector3(0f, Height / 2f, -Depth / 2f);
            block.size = new Vector3(Width, Height, Depth);

            // zombies walk round it
            var obstacle = root.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.center = block.center;
            obstacle.size = block.size;
            obstacle.carving = true;

            // sign on the glass: a red cross and REVIVE
            Sign(root.transform, "Cross", "+", new Vector3(0f, 1.66f, 0.03f), 0.05f, new Color(1f, 0.15f, 0.1f));
            Sign(root.transform, "Title", "REVIVE", new Vector3(0f, 1.40f, 0.03f), 0.017f, new Color(1f, 0.92f, 0.85f));
            Sign(root.transform, "Price", ReviveMachine.DefaultCost.ToString(), new Vector3(0f, 1.24f, 0.03f), 0.012f, new Color(1f, 0.85f, 0.3f));

            var lightGo = new GameObject("Glow");
            lightGo.transform.SetParent(root.transform, false);
            lightGo.transform.localPosition = new Vector3(0f, 1.9f, 0.6f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.25f, 0.2f);
            light.range = 2.5f;
            light.intensity = 0.8f;
            light.shadows = LightShadows.None;

            // where the player stands to use it
            var zone = new GameObject("InteractZone");
            zone.layer = ProjectLayers.Layer("Interactable");
            zone.transform.SetParent(root.transform, false);
            zone.transform.localPosition = new Vector3(0f, 1.0f, 0.45f);
            var trigger = zone.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.size = new Vector3(Width + 0.2f, 1.8f, 0.9f);

            // bled-out players reappear in front of it, facing the room
            var spots = new Transform[2];
            for (int i = 0; i < spots.Length; i++)
            {
                spots[i] = new GameObject("RespawnPoint_" + (i + 1)).transform;
                spots[i].SetParent(root.transform, false);
                spots[i].localPosition = new Vector3(i == 0 ? -0.45f : 0.45f, 0f, 1.1f);
            }

            var machine = root.AddComponent<ReviveMachine>();
            var so = new SerializedObject(machine);
            so.FindProperty("cost").intValue = ReviveMachine.DefaultCost;
            so.FindProperty("glow").objectReferenceValue = light;
            var list = so.FindProperty("respawnPoints");
            list.arraySize = spots.Length;
            for (int i = 0; i < spots.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = spots[i];
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.MarkSceneDirty(arena);
            EditorSceneManager.SaveScene(arena);
            Debug.Log("[ReviveBuilder] Revive machine placed at " + MachinePosition);
        }

        private static void Sign(Transform parent, string name, string text, Vector3 pos, float size, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(0f, 180f, 0f); // TextMesh reads from its -Z side
            var tm = go.AddComponent<TextMesh>();
            tm.text = text;
            tm.fontSize = 96;
            tm.characterSize = size;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.fontStyle = FontStyle.Bold;
            tm.color = color;
        }
    }

    public static partial class PlayerPrefabExtensions
    {
        static partial void ApplyRevive(GameObject root) => ReviveBuilder.ApplyRevive(root);
    }
}
