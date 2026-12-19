using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using ZombieWaves.Level;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Phase 3 buyable doors. The map is split into areas that players open by paying to clear debris:
    ///   Start building (ground floor + upstairs)  - open from the start
    ///   Front door debris  -> Street       750
    ///   Back door debris   -> Back Alley   1000
    ///   Square gate debris -> Town Square  1250
    /// Fences close the side passages between the street and the back alley and the gap between the
    /// street and the square, and invisible player clips fill the barricade windows (zombies still climb
    /// through), so the only ways out are the doors.
    /// Debris models are left out of the NavMesh bake; the carving Blocker alone keeps zombies out
    /// until the door is bought.
    /// Menu: ZombieWaves > Setup > Build Buyable Doors (re-bakes the NavMesh and saves Arena01).
    /// </summary>
    public static class DoorsBuilder
    {
        private const string ArenaPath = "Assets/_Project/Scenes/Arena01.unity";

        public const int FrontCost = 750, BackCost = 1000, SquareCost = 1250;
        public const string FrontName = "Debris_FrontDoor", BackName = "Debris_BackDoor", SquareName = "Debris_SquareGate";
        public const string FencesName = "AreaFences", ClipName = "PlayerClip", AlleySpawnName = "ZSpawn_Alley_N";

        /// <summary>The square gate sits in a wall across the street's south side.</summary>
        public static readonly Vector3 SquareGatePosition = new Vector3(0f, 0f, -14f);
        private const float FenceHeight = 3.0f, FenceThick = 0.3f;

        [MenuItem("ZombieWaves/Setup/Build Buyable Doors")]
        public static void Build()
        {
            Scene arena = SceneManager.GetSceneByPath(ArenaPath);
            if (!arena.IsValid() || !arena.isLoaded) arena = EditorSceneManager.OpenScene(ArenaPath, OpenSceneMode.Additive);
            GameObject greybox = null;
            foreach (var r in arena.GetRootGameObjects()) if (r.name == "Greybox") greybox = r;
            if (greybox == null) throw new System.InvalidOperationException("Arena01 has no Greybox: run ZombieWaves > Greybox > Rebuild Arena01 first.");

            ArenaGreyboxBuilder.CreateMaterials();
            Apply(greybox.transform, arena);
            ArenaGreyboxBuilder.BakeNavMesh(greybox);

            EditorSceneManager.MarkSceneDirty(arena);
            EditorSceneManager.SaveScene(arena);
            Debug.Log("[DoorsBuilder] Buyable doors built, NavMesh re-baked, Arena01 saved.");
        }

        /// <summary>Adds the doors, fences, window clips and the alley spawn point. Safe to run again.</summary>
        public static void Apply(Transform greybox, Scene arena)
        {
            // ---- fences and the square gate (rebuilt every time)
            var old = greybox.Find(FencesName);
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var fences = ArenaGreyboxBuilder.Group(FencesName, greybox);

            // side passages between the building and the blocks either side (street <-> back alley)
            ArenaGreyboxBuilder.BoxMinMax("Fence_WestPassage", fences, new Vector3(-12.3f, 0f, -FenceThick / 2), new Vector3(-8.15f, FenceHeight, FenceThick / 2), "Boundary");
            ArenaGreyboxBuilder.BoxMinMax("Fence_EastPassage", fences, new Vector3(8.15f, 0f, -FenceThick / 2), new Vector3(12.3f, FenceHeight, FenceThick / 2), "Boundary");
            // wall between the street and the square with a 2 m gate in the middle
            float z = SquareGatePosition.z;
            ArenaGreyboxBuilder.BoxMinMax("SquareWall_West", fences, new Vector3(-16.3f, 0f, z - FenceThick / 2), new Vector3(-1f, FenceHeight, z + FenceThick / 2), "Boundary");
            ArenaGreyboxBuilder.BoxMinMax("SquareWall_East", fences, new Vector3(1f, 0f, z - FenceThick / 2), new Vector3(16.3f, FenceHeight, z + FenceThick / 2), "Boundary");
            ArenaGreyboxBuilder.BoxMinMax("SquareGate_Lintel", fences, new Vector3(-1f, 2.4f, z - FenceThick / 2), new Vector3(1f, FenceHeight, z + FenceThick / 2), "Boundary");
            ArenaGreyboxBuilder.BuildDebris(SquareName, fences, SquareGatePosition, 0f);

            // ---- the three doors
            MakeDoor(Find(greybox, FrontName), FrontCost, "Street", new[] { "Street" });
            MakeDoor(Find(greybox, BackName), BackCost, "Back Alley", new[] { "Alley" });
            MakeDoor(Find(greybox, SquareName), SquareCost, "Town Square", new[] { "Square" });

            // ---- windows: players can't climb out, zombies still climb in
            foreach (var b in greybox.GetComponentsInChildren<Barricade>(true)) AddPlayerClip(b.transform);

            // ---- one more zombie spawn point, used once the back alley is open
            SpawnPoint alley = null;
            Transform zombieSpawns = null;
            foreach (var r in arena.GetRootGameObjects())
                if (r.name == "SpawnPoints") zombieSpawns = r.transform.Find("Zombies");
            if (zombieSpawns == null) throw new System.InvalidOperationException("Arena01 has no SpawnPoints/Zombies group.");
            var existing = zombieSpawns.Find(AlleySpawnName);
            if (existing != null) Object.DestroyImmediate(existing.gameObject);
            ArenaGreyboxBuilder.Spawn(zombieSpawns, AlleySpawnName, new Vector3(18f, 0f, 19f), 180f, SpawnPoint.SpawnKind.Zombie, "Alley");
            alley = zombieSpawns.Find(AlleySpawnName).GetComponent<SpawnPoint>();
            Debug.Log("[DoorsBuilder] Alley spawn point at " + alley.transform.position);
        }

        private static Transform Find(Transform greybox, string name)
        {
            foreach (var t in greybox.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            throw new System.InvalidOperationException("Greybox has no " + name);
        }

        private static void MakeDoor(Transform debris, int cost, string destination, string[] areas)
        {
            // junk models: movable (they fall away when bought) and left out of the NavMesh bake
            foreach (Transform c in debris)
            {
                if (c.GetComponent<Renderer>() == null) continue;
                GameObjectUtility.SetStaticEditorFlags(c.gameObject, 0);
                var mod = c.GetComponent<NavMeshModifier>();
                if (mod == null) mod = c.gameObject.AddComponent<NavMeshModifier>();
                mod.ignoreFromBuild = true;
            }

            // trigger on both sides: look at the debris and press F
            var zoneT = debris.Find("InteractZone");
            if (zoneT == null)
            {
                zoneT = new GameObject("InteractZone").transform;
                zoneT.SetParent(debris, false);
            }
            zoneT.gameObject.layer = ProjectLayers.Layer("Interactable");
            zoneT.localPosition = new Vector3(0f, 1.2f, 0f);
            zoneT.localRotation = Quaternion.identity;
            var zone = zoneT.GetComponent<BoxCollider>();
            if (zone == null) zone = zoneT.gameObject.AddComponent<BoxCollider>();
            zone.isTrigger = true;
            zone.size = new Vector3(2.4f, 2.4f, 3.2f);
            if (zoneT.GetComponent<NavMeshModifier>() == null) zoneT.gameObject.AddComponent<NavMeshModifier>().ignoreFromBuild = true;

            var door = debris.GetComponent<BuyableDoor>();
            if (door == null) door = debris.gameObject.AddComponent<BuyableDoor>();
            var so = new SerializedObject(door);
            so.FindProperty("cost").intValue = cost;
            so.FindProperty("destination").stringValue = destination;
            var list = so.FindProperty("opensAreas");
            list.arraySize = areas.Length;
            for (int i = 0; i < areas.Length; i++) list.GetArrayElementAtIndex(i).stringValue = areas[i];
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// An invisible wall in the window opening that only stops players. It is on the Ignore Raycast
        /// layer, which guns, the knife and the interact check all skip; zombies climb through with a
        /// scripted vault, so it doesn't stop them either.
        /// </summary>
        private static void AddPlayerClip(Transform barricade)
        {
            var old = barricade.Find(ClipName);
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var clip = new GameObject(ClipName);
            clip.layer = 2; // Ignore Raycast
            clip.transform.SetParent(barricade, false);
            // barricade origin = bottom middle of the window in the wall plane, +Z outwards
            clip.transform.localPosition = new Vector3(0f, 0.8f, 0f);
            var box = clip.AddComponent<BoxCollider>();
            box.size = new Vector3(2.0f, 1.6f, 0.3f);
            clip.AddComponent<NavMeshModifier>().ignoreFromBuild = true;
        }
    }
}
