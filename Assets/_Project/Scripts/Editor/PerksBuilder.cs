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
    /// Perks: PlayerPerks on the player prefab and four perk machines, one in each area so opening
    /// doors pays off. Machines use the free MoCapCentral vending machine model with a coloured light
    /// strip, the perk's name and price.
    ///   Quick Hands  3000  upstairs (Room 2), south wall
    ///   Iron Hide    2500  Street, against the square wall
    ///   Rapid Fire   2000  Town Square, east side
    ///   Steady Medic 1500  Back Alley, north wall
    /// Menu: ZombieWaves > Setup > Build Perks.
    /// </summary>
    public static class PerksBuilder
    {
        private const string ArenaPath = "Assets/_Project/Scenes/Arena01.unity";
        private const string VendPrefab = "Assets/MoCapCentral/MC_Sample/Demo/Objects/VendingMachine/SM_Vend.prefab";
        private const string MaterialFolder = "Assets/_Project/Art/Materials/Perks";
        private const string RootName = "PerkMachines";

        // model: front = local +Z face at the origin; 1.10 wide, 2.0 tall, 1.32 deep (body goes to -Z)
        private const float Width = 1.10f, Height = 2.0f, Depth = 1.32f;

        public struct Spot
        {
            public PerkType Perk; public int Cost; public Vector3 Position; public float Yaw;
            public Spot(PerkType perk, int cost, Vector3 pos, float yaw) { Perk = perk; Cost = cost; Position = pos; Yaw = yaw; }
        }

        // position = the front face's bottom middle; the back sits 1 cm off the wall behind it
        public static readonly Spot[] Spots =
        {
            new Spot(PerkType.QuickHands, 3000, new Vector3(-3f, 3.8f, 0.15f + Depth + 0.01f), 0f),      // faces north into Room 2
            new Spot(PerkType.IronHide, 2500, new Vector3(-9.5f, 0f, -13.85f + Depth + 0.01f), 0f),      // faces north into the street
            new Spot(PerkType.RapidFire, 2000, new Vector3(16f - Depth - 0.01f, 0f, -26f), -90f),        // faces west into the square
            new Spot(PerkType.SteadyMedic, 1500, new Vector3(-3f, 0f, 20f - Depth - 0.01f), 180f),       // faces south into the alley
        };

        [MenuItem("ZombieWaves/Setup/Build Perks")]
        public static void BuildAll()
        {
            PlayerPrefabBuilder.BuildPrefab();   // adds PlayerPerks
            PlayerPrefabBuilder.PlaceInArena();
            PlaceMachines();
            AssetDatabase.SaveAssets();
            Debug.Log("[PerksBuilder] Perks built.");
        }

        public static void ApplyPerks(GameObject root)
        {
            if (root.GetComponent<PlayerPerks>() == null) root.AddComponent<PlayerPerks>();
        }

        [MenuItem("ZombieWaves/Setup/Place Perk Machines")]
        public static void PlaceMachines()
        {
            var vend = AssetDatabase.LoadAssetAtPath<GameObject>(VendPrefab);
            if (vend == null) throw new FileNotFoundException("Vending machine model missing (MoCapCentral free sample): " + VendPrefab);

            Scene arena = SceneManager.GetSceneByPath(ArenaPath);
            if (!arena.IsValid() || !arena.isLoaded) arena = EditorSceneManager.OpenScene(ArenaPath, OpenSceneMode.Additive);
            foreach (var r in arena.GetRootGameObjects())
                if (r.name == RootName) Object.DestroyImmediate(r);
            var group = new GameObject(RootName);
            SceneManager.MoveGameObjectToScene(group, arena);

            Directory.CreateDirectory(MaterialFolder);
            foreach (var s in Spots) BuildMachine(group.transform, vend, arena, s);

            EditorSceneManager.MarkSceneDirty(arena);
            EditorSceneManager.SaveScene(arena);
            Debug.Log("[PerksBuilder] Perk machines placed.");
        }

        private static void BuildMachine(Transform group, GameObject vend, Scene arena, Spot s)
        {
            string name = PlayerPerks.DisplayName(s.Perk);
            Color color = PlayerPerks.PerkColor(s.Perk);

            var root = new GameObject("Perk_" + s.Perk);
            root.transform.SetParent(group, false);
            root.transform.SetPositionAndRotation(s.Position, Quaternion.Euler(0f, s.Yaw, 0f));

            var model = (GameObject)PrefabUtility.InstantiatePrefab(vend, arena);
            model.name = "Model";
            model.transform.SetParent(root.transform, false);

            var block = root.AddComponent<BoxCollider>();
            block.center = new Vector3(0f, Height / 2f, -Depth / 2f);
            block.size = new Vector3(Width, Height, Depth);

            var obstacle = root.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.center = block.center;
            obstacle.size = block.size;
            obstacle.carving = true;

            // glowing strip across the top of the front in the perk's colour
            var strip = GameObject.CreatePrimitive(PrimitiveType.Cube);
            strip.name = "ColourStrip";
            Object.DestroyImmediate(strip.GetComponent<Collider>());
            strip.transform.SetParent(root.transform, false);
            strip.transform.localPosition = new Vector3(0f, Height - 0.06f, 0.02f);
            strip.transform.localScale = new Vector3(Width, 0.1f, 0.04f);
            strip.GetComponent<MeshRenderer>().sharedMaterial = StripMaterial(s.Perk, color);

            // long names get smaller letters so they stay inside the glass (about 9 letters fit at full size)
            float titleSize = 0.0125f * Mathf.Min(1f, 9f / name.Length);
            Sign(root.transform, "Title", name.ToUpperInvariant(), new Vector3(0f, 1.62f, 0.03f), titleSize, color);
            Sign(root.transform, "Price", s.Cost.ToString(), new Vector3(0f, 1.46f, 0.03f), 0.012f, new Color(1f, 0.85f, 0.3f));

            var lightGo = new GameObject("Glow");
            lightGo.transform.SetParent(root.transform, false);
            lightGo.transform.localPosition = new Vector3(0f, 1.9f, 0.6f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.range = 3f;
            light.intensity = 1f;
            light.shadows = LightShadows.None;

            var zone = new GameObject("InteractZone");
            zone.layer = ProjectLayers.Layer("Interactable");
            zone.transform.SetParent(root.transform, false);
            zone.transform.localPosition = new Vector3(0f, 1.0f, 0.45f);
            var trigger = zone.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.size = new Vector3(Width + 0.2f, 1.8f, 0.9f);

            var machine = root.AddComponent<PerkMachine>();
            var so = new SerializedObject(machine);
            so.FindProperty("perk").enumValueIndex = (int)s.Perk;
            so.FindProperty("cost").intValue = s.Cost;
            so.FindProperty("glow").objectReferenceValue = light;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static Material StripMaterial(PerkType perk, Color color)
        {
            string path = $"{MaterialFolder}/M_Perk_{perk}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", color);
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", color * 2f);
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            EditorUtility.SetDirty(mat);
            return mat;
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
        static partial void ApplyPerks(GameObject root) => PerksBuilder.ApplyPerks(root);
    }
}
