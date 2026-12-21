using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using ZombieWaves.Interaction;
using ZombieWaves.PowerUps;
using ZombieWaves.Rounds;
using ZombieWaves.Weapons;
using ZombieWaves.Zombies;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// The rest of Phase 3:
    ///  - an upgraded version of every gun (WPN_x_Upgraded): double damage, 1.5x magazine, 2x reserve,
    ///    a little faster, purple tracers and an original name;
    ///  - the Upgrade Forge (5000) in the Town Square, behind every door;
    ///  - power-up drops (Max Ammo, Double Points, Instant Kill) with their floating pickups.
    /// Menu: ZombieWaves > Setup > Build Upgrade Forge And Power-Ups.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class UpgradeAndPowerUpsBuilder
    {
        private const string ArenaPath = "Assets/_Project/Scenes/Arena01.unity";
        private const string WeaponFolder = "Assets/_Project/ScriptableObjects/Weapons";
        private const string MaterialFolder = "Assets/_Project/Art/Materials/PowerUps";
        private const string PrefabFolder = "Assets/_Project/Prefabs/PowerUps";
        private const string HammerPrefab = "Assets/MoCapCentral/MC_Sample/Demo/Objects/Hammer/SM_Prop_Hammer.prefab";
        private const string ForgeName = "UpgradeForge";

        public const int ForgeCost = 5000;
        // the forge's front face, bottom middle; the body goes back (local -Z) to 1 cm off the square's west wall
        public const float ForgeWidth = 1.4f, ForgeHeight = 1.0f, ForgeDepth = 0.9f;
        public static readonly Vector3 ForgePosition = new Vector3(-16f + ForgeDepth + 0.01f, 0f, -26f);
        public const float ForgeYaw = 90f; // faces east into the square

        public static readonly Color UpgradeColor = new Color(0.78f, 0.45f, 1f);

        // base asset name -> upgraded name (all original)
        private static readonly (string asset, string name)[] Upgrades =
        {
            ("WPN_Pistol", "Iron Verdict"),
            ("WPN_SMG", "Hornet Queen"),
            ("WPN_AssaultRifle", "Ranger Prime"),
            ("WPN_Shotgun", "Riot Breaker"),
            ("WPN_LMG", "Bastion LMG"),
            ("WPN_ArcCaster", "Storm Caster"),
            ("WPN_AK74", "Red Fury"),
            ("WPN_M107", "Thunderclap"),
            ("WPN_RPG7", "Hellbringer"),
        };

        [MenuItem("ZombieWaves/Setup/Build Upgrade Forge And Power-Ups")]
        public static void BuildAll()
        {
            EnsureWorldTextMaterial();
            BuildUpgradedWeapons();
            Directory.CreateDirectory(MaterialFolder);
            Directory.CreateDirectory(PrefabFolder);
            var prefabs = BuildPickupPrefabs();
            AssetDatabase.SaveAssets();

            Scene arena = SceneManager.GetSceneByPath(ArenaPath);
            if (!arena.IsValid() || !arena.isLoaded) arena = EditorSceneManager.OpenScene(ArenaPath, OpenSceneMode.Additive);
            PlaceForge(arena);
            AddPowerUpManager(arena, prefabs);
            EditorSceneManager.MarkSceneDirty(arena);
            EditorSceneManager.SaveScene(arena);
            AssetDatabase.SaveAssets();
            Debug.Log("[UpgradeAndPowerUpsBuilder] Upgrade Forge and power-ups built.");
        }

        /// <summary>Resources/WorldText.mat: the depth-tested material every 3D sign gets in play (see WorldText).</summary>
        public static void EnsureWorldTextMaterial()
        {
            const string path = "Assets/_Project/Resources/WorldText.mat";
            var shader = Shader.Find("ZombieWaves/WorldText");
            if (shader == null) throw new FileNotFoundException("Shader ZombieWaves/WorldText missing (Art/Shaders/WorldText.shader)");
            Directory.CreateDirectory("Assets/_Project/Resources");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) { mat = new Material(shader); AssetDatabase.CreateAsset(mat, path); }
            mat.shader = shader;
            mat.renderQueue = 3000;
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
        }

        // ------------------------------------------------------------------ upgraded guns

        public static void BuildUpgradedWeapons()
        {
            foreach (var (asset, upName) in Upgrades)
            {
                string basePath = $"{WeaponFolder}/{asset}.asset";
                var baseDef = AssetDatabase.LoadAssetAtPath<WeaponDefinition>(basePath);
                if (baseDef == null) throw new FileNotFoundException("Weapon missing: " + basePath);

                string upPath = $"{WeaponFolder}/{asset}_Upgraded.asset";
                var up = AssetDatabase.LoadAssetAtPath<WeaponDefinition>(upPath);
                if (up == null)
                {
                    up = ScriptableObject.CreateInstance<WeaponDefinition>();
                    AssetDatabase.CreateAsset(up, upPath);
                }
                EditorUtility.CopySerialized(baseDef, up); // start from the normal gun's numbers
                up.name = asset + "_Upgraded";
                up.weaponId = baseDef.weaponId + "_upgraded";
                up.displayName = upName;
                up.damage = baseDef.damage * (baseDef.special == SpecialEffect.ChainLightning ? 1.5f : 2f);
                if (baseDef.special == SpecialEffect.Rocket) up.blastRadius = baseDef.blastRadius * 1.25f; // a bigger warhead
                up.magazineSize = Mathf.CeilToInt(baseDef.magazineSize * 1.5f);
                up.maxReserveAmmo = baseDef.maxReserveAmmo * 2;
                up.roundsPerMinute = baseDef.roundsPerMinute * 1.1f;
                up.penetration = baseDef.penetration + 1;
                if (baseDef.special == SpecialEffect.ChainLightning) up.chainTargets = baseDef.chainTargets + 2;
                up.tracerColor = UpgradeColor;
                up.upgradedVersion = null;
                up.baseVersion = baseDef;
                EditorUtility.SetDirty(up);

                baseDef.upgradedVersion = up;
                baseDef.baseVersion = null;
                EditorUtility.SetDirty(baseDef);
            }
            AssetDatabase.SaveAssets();
        }

        // ------------------------------------------------------------------ materials

        private static Material Mat(string name, Color color, float emission, float smoothness = 0.4f, float metallic = 0f)
        {
            string path = $"{MaterialFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_Metallic", metallic);
            if (emission > 0f)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", color * emission);
            }
            else
            {
                mat.DisableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", Color.black);
            }
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        public static Color PowerUpColor(PowerUpType t) =>
            t == PowerUpType.MaxAmmo ? new Color(0.3f, 1f, 0.35f) :
            t == PowerUpType.DoublePoints ? new Color(1f, 0.8f, 0.15f) : new Color(1f, 0.2f, 0.15f);

        private static string Label(PowerUpType t) =>
            t == PowerUpType.MaxAmmo ? "AMMO" : t == PowerUpType.DoublePoints ? "2X" : "KILL";

        private static float LabelSize(PowerUpType t) =>
            t == PowerUpType.MaxAmmo ? 0.016f : t == PowerUpType.DoublePoints ? 0.026f : 0.018f;

        // ------------------------------------------------------------------ pickups

        private static PowerUpPickup[] BuildPickupPrefabs()
        {
            var types = (PowerUpType[])System.Enum.GetValues(typeof(PowerUpType));
            var result = new PowerUpPickup[types.Length];
            foreach (var t in types)
            {
                Color c = PowerUpColor(t);
                var root = new GameObject("PowerUp_" + t);
                var visual = new GameObject("Visual").transform;
                visual.SetParent(root.transform, false);
                visual.localPosition = new Vector3(0f, 1f, 0f);

                // a glowing coin standing on its edge, with the label on both faces
                var disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                disc.name = "Coin";
                Object.DestroyImmediate(disc.GetComponent<Collider>());
                disc.transform.SetParent(visual, false);
                disc.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                disc.transform.localScale = new Vector3(0.7f, 0.04f, 0.7f);
                disc.GetComponent<MeshRenderer>().sharedMaterial = Mat("M_PowerUp_" + t, c, 1.6f);

                var dark = new Color(0.04f, 0.04f, 0.04f);
                Text3D(visual, "LabelFront", Label(t), new Vector3(0f, 0f, -0.05f), Quaternion.identity, LabelSize(t), dark);
                Text3D(visual, "LabelBack", Label(t), new Vector3(0f, 0f, 0.05f), Quaternion.Euler(0f, 180f, 0f), LabelSize(t), dark);

                var lightGo = new GameObject("Glow");
                lightGo.transform.SetParent(visual, false);
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = c;
                light.range = 3.5f;
                light.intensity = 2f;
                light.shadows = LightShadows.None;

                var pickup = root.AddComponent<PowerUpPickup>();
                var so = new SerializedObject(pickup);
                so.FindProperty("type").enumValueIndex = (int)t;
                so.FindProperty("visual").objectReferenceValue = visual;
                so.ApplyModifiedPropertiesWithoutUndo();

                string path = $"{PrefabFolder}/PowerUp_{t}.prefab";
                var saved = PrefabUtility.SaveAsPrefabAsset(root, path);
                Object.DestroyImmediate(root);
                result[(int)t] = saved.GetComponent<PowerUpPickup>();
            }
            return result;
        }

        private static void Text3D(Transform parent, string name, string text, Vector3 pos, Quaternion rot, float size, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot; // a TextMesh reads from its -Z side
            var tm = go.AddComponent<TextMesh>();
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            tm.font = font;
            go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            tm.text = text;
            tm.fontSize = 96;
            tm.characterSize = size;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.fontStyle = FontStyle.Bold;
            tm.color = color;
        }

        // ------------------------------------------------------------------ the forge

        private static GameObject Part(Transform parent, string name, Vector3 center, Vector3 size, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }

        public static void PlaceForge(Scene arena)
        {
            foreach (var r in arena.GetRootGameObjects())
                if (r.name == ForgeName) Object.DestroyImmediate(r);

            var body = Mat("M_Forge_Body", new Color(0.16f, 0.16f, 0.18f), 0f, 0.55f, 0.6f);
            var trim = Mat("M_Forge_Trim", new Color(0.35f, 0.3f, 0.26f), 0f, 0.35f, 0.8f);
            var glowMat = Mat("M_Forge_Glow", UpgradeColor, 2.2f);

            var root = new GameObject(ForgeName);
            SceneManager.MoveGameObjectToScene(root, arena);
            root.transform.SetPositionAndRotation(ForgePosition, Quaternion.Euler(0f, ForgeYaw, 0f));
            var t = root.transform;
            float zc = -ForgeDepth / 2f;

            // body: a heavy workbench with a glowing slot along the front and a glowing top
            Part(t, "Body", new Vector3(0f, 0.45f, zc), new Vector3(ForgeWidth, 0.9f, ForgeDepth), body);
            Part(t, "Plinth", new Vector3(0f, 0.04f, zc + 0.02f), new Vector3(ForgeWidth + 0.08f, 0.08f, ForgeDepth + 0.04f), trim);
            Part(t, "Top", new Vector3(0f, 0.94f, zc + 0.02f), new Vector3(ForgeWidth + 0.06f, 0.08f, ForgeDepth + 0.04f), trim);
            Part(t, "FrontSlot", new Vector3(0f, 0.62f, 0.005f), new Vector3(ForgeWidth - 0.2f, 0.07f, 0.02f), glowMat);
            Part(t, "TopGlow", new Vector3(0f, 0.985f, zc), new Vector3(ForgeWidth - 0.15f, 0.01f, ForgeDepth - 0.2f), glowMat);
            // anvil on top
            Part(t, "AnvilBase", new Vector3(0.25f, 1.06f, zc), new Vector3(0.22f, 0.16f, 0.22f), body);
            Part(t, "AnvilTop", new Vector3(0.25f, 1.18f, zc), new Vector3(0.5f, 0.1f, 0.22f), trim);

            // a free hammer model resting by the anvil; it hammers while the forge works
            Transform hammer = null;
            var hammerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HammerPrefab);
            if (hammerPrefab != null)
            {
                var pivot = new GameObject("HammerPivot").transform;
                pivot.SetParent(t, false);
                pivot.localPosition = new Vector3(-0.3f, 1.0f, zc);
                var h = (GameObject)PrefabUtility.InstantiatePrefab(hammerPrefab, arena);
                h.name = "Hammer";
                h.SetActive(true); // the sample prefab is saved switched off
                h.transform.SetParent(pivot, false);
                foreach (var c in h.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
                var b = Bounds(h);
                float longest = Mathf.Max(b.size.x, b.size.y, b.size.z);
                if (longest > 0.001f) h.transform.localScale *= 0.45f / longest;
                b = Bounds(h);
                h.transform.position += pivot.position - new Vector3(b.center.x, b.min.y, b.center.z); // sit on the pivot
                hammer = pivot;
            }

            // sign above the front: name and price
            Sign(t, "Title", "UPGRADE FORGE", new Vector3(0f, 1.55f, zc), 0.011f, UpgradeColor);
            Sign(t, "Price", ForgeCost.ToString(), new Vector3(0f, 1.38f, zc), 0.011f, new Color(1f, 0.85f, 0.3f));

            var lightGo = new GameObject("Glow");
            lightGo.transform.SetParent(t, false);
            lightGo.transform.localPosition = new Vector3(0f, 1.4f, 0.5f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = UpgradeColor;
            light.range = 4f;
            light.intensity = 1.2f;
            light.shadows = LightShadows.None;

            var block = root.AddComponent<BoxCollider>();
            // from just above the floor to the top of the anvil; not deeper than the body so it stays off the wall
            block.center = new Vector3(0f, 0.62f, zc);
            block.size = new Vector3(ForgeWidth + 0.08f, 1.2f, ForgeDepth);

            var obstacle = root.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.center = block.center;
            obstacle.size = block.size;
            obstacle.carving = true;

            var zone = new GameObject("InteractZone");
            zone.layer = ProjectLayers.Layer("Interactable");
            zone.transform.SetParent(t, false);
            zone.transform.localPosition = new Vector3(0f, 1.0f, 0.45f);
            var trigger = zone.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.size = new Vector3(ForgeWidth + 0.2f, 1.8f, 0.9f);

            var machine = root.AddComponent<UpgradeMachine>();
            var so = new SerializedObject(machine);
            so.FindProperty("cost").intValue = ForgeCost;
            so.FindProperty("glow").objectReferenceValue = light;
            so.FindProperty("hammer").objectReferenceValue = hammer;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static Bounds Bounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        /// <summary>A sign that faces the same way as the forge's front (+Z).</summary>
        private static void Sign(Transform parent, string name, string text, Vector3 pos, float size, Color color) =>
            Text3D(parent, name, text, pos, Quaternion.Euler(0f, 180f, 0f), size, color);

        // ------------------------------------------------------------------ manager

        private static void AddPowerUpManager(Scene arena, PowerUpPickup[] prefabs)
        {
            RoundManager rounds = null;
            foreach (var r in arena.GetRootGameObjects())
            {
                rounds = r.GetComponentInChildren<RoundManager>(true);
                if (rounds != null) break;
            }
            if (rounds == null) throw new System.InvalidOperationException("No RoundManager in " + ArenaPath);
            var mgr = rounds.GetComponent<PowerUpManager>();
            if (mgr == null) mgr = rounds.gameObject.AddComponent<PowerUpManager>();
            var so = new SerializedObject(mgr);
            so.FindProperty("rounds").objectReferenceValue = rounds;
            var spawner = rounds.GetComponent<ZombieSpawner>();
            if (spawner == null) spawner = rounds.Spawner;
            if (spawner == null) throw new System.InvalidOperationException("The RoundManager has no ZombieSpawner");
            so.FindProperty("spawner").objectReferenceValue = spawner;
            so.FindProperty("maxAmmoPrefab").objectReferenceValue = prefabs[(int)PowerUpType.MaxAmmo];
            so.FindProperty("doublePointsPrefab").objectReferenceValue = prefabs[(int)PowerUpType.DoublePoints];
            so.FindProperty("instantKillPrefab").objectReferenceValue = prefabs[(int)PowerUpType.InstantKill];
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(mgr);
        }
    }
}
