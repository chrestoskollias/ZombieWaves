using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using ZombieWaves.Interaction;
using ZombieWaves.Player;
using ZombieWaves.Weapons;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Grenades, molotovs and flashbangs: greybox models, thrown projectiles, effect materials, the tuning asset,
    /// the player hookup (throwing, first-person hand, third-person hand) and the three wall buys in the starting room.
    /// Menu: ZombieWaves/Setup/Build Throwables.
    /// </summary>
    public static class ThrowablesBuilder
    {
        public const string ConfigPath = "Assets/_Project/ScriptableObjects/Throwables/ThrowablesConfig.asset";
        private const string MatFolder = "Assets/_Project/Art/Materials/Throwables";
        private const string FxMatFolder = "Assets/_Project/Art/Materials/FX";
        private const string PrefabFolder = "Assets/_Project/Prefabs/Throwables";
        private const string SoftDotPath = "Assets/_Project/Art/Textures/T_FX_SoftDot.asset";
        private const string ArenaPath = "Assets/_Project/Scenes/Arena01.unity";
        private const string TexFolder = "Assets/_Project/Art/Textures";

        // Asset Store models (free): "M67 Grenade" and "Flash Grenade". No free molotov exists, so it stays our own bottle.
        public const string M67Prefab = "Assets/M67/Prefabs/M67 modren Variant.prefab";
        private const string M67TexDir = "Assets/M67/Textures/M67 modern/M67 modern_";
        public const string FlashPrefab = "Assets/flashgrenade/Prefabs/flash.prefab";
        private const string FlashTexDir = "Assets/flashgrenade/Textures/URP/flash_low_FlashGrenade_";

        /// <summary>Wall buys on the starting room's west wall (inside face x = -7.85), facing east into the room.</summary>
        public static readonly (ThrowableKind kind, Vector3 pos)[] BuySpots =
        {
            (ThrowableKind.Frag, new Vector3(-7.81f, 1.45f, 7.0f)),
            (ThrowableKind.Flashbang, new Vector3(-7.81f, 1.45f, 8.0f)),
            (ThrowableKind.Molotov, new Vector3(-7.81f, 1.45f, 9.0f)),
        };

        [MenuItem("ZombieWaves/Setup/Build Throwables")]
        public static void BuildAll()
        {
            ProjectLayers.Ensure();
            BuildConfig();
            PlayerBodyBuilder.Build();          // adds the grenade throw to the body's upper-body layer
            PlayerPrefabBuilder.BuildPrefab();  // adds ThrowableInventory + ThrowController and the hand models
            PlayerPrefabBuilder.PlaceInArena();
            PlaceWallBuys();
            AssetDatabase.SaveAssets();
            Debug.Log("[ThrowablesBuilder] Throwables built.");
        }

        // ================================================================== assets

        public static ThrowablesConfig LoadOrBuildConfig()
        {
            var cfg = AssetDatabase.LoadAssetAtPath<ThrowablesConfig>(ConfigPath);
            return cfg != null && cfg.fragPrefab != null ? cfg : BuildConfig();
        }

        public static ThrowablesConfig BuildConfig()
        {
            Directory.CreateDirectory(MatFolder);
            Directory.CreateDirectory(PrefabFolder);
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath));

            var olive = Lit("M_Grenade_Olive", new Color(0.24f, 0.28f, 0.16f), 0.35f, 0.1f);
            var metal = Lit("M_Grenade_Metal", new Color(0.55f, 0.55f, 0.52f), 0.6f, 0.9f);
            var grey = Lit("M_Flashbang_Body", new Color(0.32f, 0.34f, 0.36f), 0.45f, 0.6f);
            var band = Lit("M_Flashbang_Band", new Color(0.75f, 0.68f, 0.15f), 0.4f, 0.2f);
            var glass = Lit("M_Molotov_Glass", new Color(0.2f, 0.38f, 0.22f), 0.9f, 0f);
            var rag = Lit("M_Molotov_Rag", new Color(0.62f, 0.52f, 0.38f), 0.1f, 0f);

            var frag = SaveModel(PackFragModel() ?? FragModel(olive, metal), "Frag");
            var molotov = SaveModel(MolotovModel(glass, rag), "Molotov");
            var flash = SaveModel(PackFlashbangModel() ?? FlashbangModel(grey, band, metal), "Flashbang");

            var cfg = AssetDatabase.LoadAssetAtPath<ThrowablesConfig>(ConfigPath);
            if (cfg == null) { cfg = ScriptableObject.CreateInstance<ThrowablesConfig>(); AssetDatabase.CreateAsset(cfg, ConfigPath); }
            cfg.fragModel = frag;
            cfg.molotovModel = molotov;
            cfg.flashbangModel = flash;
            cfg.fragPrefab = Projectile(frag, "Frag", 0.4f, 0.3f, new Vector3(0f, 0f, 0f), 0.038f, 0f);
            cfg.molotovPrefab = Projectile(molotov, "Molotov", 0.5f, 0.05f, new Vector3(0f, 0f, 0f), 0.04f, 0.12f);
            cfg.flashbangPrefab = Projectile(flash, "Flashbang", 0.35f, 0.25f, new Vector3(0f, 0f, 0f), 0.026f, 0.044f);

            var soft = AssetDatabase.LoadAssetAtPath<Texture2D>(SoftDotPath);
            cfg.fireMaterial = ParticleMat("M_FX_Fire", soft, new Color(1f, 0.62f, 0.25f, 1f), true);
            cfg.smokeMaterial = ParticleMat("M_FX_Smoke", soft, Color.white, false);
            cfg.sparkMaterial = ParticleMat("M_FX_GrenadeSpark", soft, new Color(1f, 0.85f, 0.55f, 1f), true);
            cfg.flashMaterial = ParticleMat("M_FX_FlashBurst", soft, Color.white, true);
            cfg.trajectoryMaterial = ParticleMat("M_FX_ThrowArc", DotTexture(), Color.white, false);
            EditorUtility.SetDirty(cfg);
            AssetDatabase.SaveAssets();
            return cfg;
        }

        // --- Asset Store models, re-centred, with our own URP materials (the packs ship built-in / HDRP materials)

        private static GameObject PackFragModel()
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(M67Prefab);
            if (src == null) { Debug.LogWarning("[ThrowablesBuilder] M67 Grenade pack not found, using the greybox frag: " + M67Prefab); return null; }
            var mat = PackMaterial("M_Grenade_M67", M67TexDir + "Base color.png", M67TexDir + "Normal.png", M67TexDir + "Metallic.png", M67TexDir + "AO.png", null, 0.45f);
            return Wrap(src, "M_Frag", mat);
        }

        private static GameObject PackFlashbangModel()
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(FlashPrefab);
            if (src == null) { Debug.LogWarning("[ThrowablesBuilder] Flash Grenade pack not found, using the greybox flashbang: " + FlashPrefab); return null; }
            var mat = PackMaterial("M_Grenade_Flash", FlashTexDir + "AlbedoTransparency.png", FlashTexDir + "Normal.png", FlashTexDir + "MetallicSmoothness.png", null, FlashTexDir + "Emission.png", 1f);
            return Wrap(src, "M_Flashbang", mat);
        }

        /// <summary>The pack model under a clean root, centred on it, every renderer using our material.</summary>
        private static GameObject Wrap(GameObject src, string name, Material mat)
        {
            var root = new GameObject(name);
            var m = (GameObject)PrefabUtility.InstantiatePrefab(src);
            PrefabUtility.UnpackPrefabInstance(m, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            m.name = "Mesh";
            m.transform.SetParent(root.transform, false);
            m.transform.localPosition = Vector3.zero;
            m.transform.localRotation = Quaternion.identity;
            foreach (var c in m.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            foreach (var a in m.GetComponentsInChildren<Animation>(true)) Object.DestroyImmediate(a);
            var rs = m.GetComponentsInChildren<Renderer>(true);
            foreach (var r in rs)
            {
                var mats = new Material[r.sharedMaterials.Length];
                for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                r.sharedMaterials = mats;
            }
            Bounds b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            m.transform.localPosition = -b.center; // the root is at the middle of the grenade
            return root;
        }

        private static Material PackMaterial(string name, string baseMap, string normal, string metallic, string occlusion, string emission, float smoothness)
        {
            string path = $"{MatFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) { mat = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(mat, path); }
            mat.SetTexture("_BaseMap", Tex(baseMap, true));
            mat.SetColor("_BaseColor", Color.white);
            var n = Tex(normal, false, true);
            mat.SetTexture("_BumpMap", n);
            if (n != null) mat.EnableKeyword("_NORMALMAP");
            var mg = Tex(metallic, false);
            mat.SetTexture("_MetallicGlossMap", mg);
            mat.SetFloat("_Metallic", 1f);
            if (mg != null) mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            mat.SetFloat("_SmoothnessTextureChannel", 0f); // smoothness from the metallic map's alpha
            mat.SetFloat("_Smoothness", smoothness);
            if (occlusion != null)
            {
                var ao = Tex(occlusion, false);
                mat.SetTexture("_OcclusionMap", ao);
                if (ao != null) mat.EnableKeyword("_OCCLUSIONMAP");
            }
            if (emission != null)
            {
                var em = Tex(emission, true);
                mat.SetTexture("_EmissionMap", em);
                mat.SetColor("_EmissionColor", em != null ? Color.white : Color.black);
                if (em != null) { mat.EnableKeyword("_EMISSION"); mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeDirectEmission; }
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>Loads a pack texture; data maps (metallic, AO) are read as linear, and 4K is more than a grenade needs.</summary>
        private static Texture2D Tex(string path, bool srgb, bool normal = false)
        {
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) { Debug.LogWarning("[ThrowablesBuilder] Texture missing: " + path); return null; }
            bool changed = false;
            if (normal && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; changed = true; }
            if (!normal && ti.sRGBTexture != srgb) { ti.sRGBTexture = srgb; changed = true; }
            if (ti.maxTextureSize > 1024) { ti.maxTextureSize = 1024; changed = true; }
            if (changed) ti.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>A soft round dot that repeats, so the aim arc draws as a dotted line.</summary>
        private static Texture2D DotTexture()
        {
            string path = $"{TexFolder}/T_FX_ArcDot.asset";
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (tex != null) return tex;
            const int W = 64, H = 32;
            tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, name = "T_FX_ArcDot" };
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    // one dot in the middle of the left half; the right half is the gap
                    float dx = (x - W * 0.25f) / (H * 0.5f), dy = (y - H * 0.5f + 0.5f) / (H * 0.5f);
                    float a = Mathf.Clamp01((1f - Mathf.Sqrt(dx * dx + dy * dy)) * 3f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            tex.Apply();
            AssetDatabase.CreateAsset(tex, path);
            return tex;
        }

        // --- greybox models (about real size; the long axis is local Y)

        private static GameObject FragModel(Material body, Material metal)
        {
            var root = new GameObject("M_Frag");
            Part(root, PrimitiveType.Sphere, "Body", new Vector3(0f, 0f, 0f), new Vector3(0.062f, 0.072f, 0.062f), body);
            Part(root, PrimitiveType.Cylinder, "Fuze", new Vector3(0f, 0.04f, 0f), new Vector3(0.026f, 0.012f, 0.026f), metal);
            Part(root, PrimitiveType.Cube, "Spoon", new Vector3(0.017f, 0.012f, 0f), new Vector3(0.008f, 0.06f, 0.014f), metal, new Vector3(0f, 0f, -12f));
            Part(root, PrimitiveType.Cylinder, "PinRing", new Vector3(-0.022f, 0.046f, 0f), new Vector3(0.022f, 0.002f, 0.022f), metal, new Vector3(0f, 0f, 90f));
            return root;
        }

        private static GameObject MolotovModel(Material glass, Material rag)
        {
            var root = new GameObject("M_Molotov");
            Part(root, PrimitiveType.Cylinder, "Bottle", new Vector3(0f, -0.02f, 0f), new Vector3(0.068f, 0.07f, 0.068f), glass);
            Part(root, PrimitiveType.Sphere, "Shoulder", new Vector3(0f, 0.05f, 0f), new Vector3(0.068f, 0.04f, 0.068f), glass);
            Part(root, PrimitiveType.Cylinder, "Neck", new Vector3(0f, 0.09f, 0f), new Vector3(0.026f, 0.035f, 0.026f), glass);
            Part(root, PrimitiveType.Cylinder, "Rag", new Vector3(0f, 0.115f, 0f), new Vector3(0.032f, 0.015f, 0.032f), rag);
            Part(root, PrimitiveType.Cube, "RagTail", new Vector3(0.006f, 0.14f, 0f), new Vector3(0.016f, 0.04f, 0.006f), rag, new Vector3(0f, 0f, -18f));
            var tip = new GameObject("RagFlame");
            tip.transform.SetParent(root.transform, false);
            tip.transform.localPosition = new Vector3(0.01f, 0.16f, 0f);
            return root;
        }

        private static GameObject FlashbangModel(Material body, Material band, Material metal)
        {
            var root = new GameObject("M_Flashbang");
            Part(root, PrimitiveType.Cylinder, "Body", Vector3.zero, new Vector3(0.042f, 0.05f, 0.042f), body);
            Part(root, PrimitiveType.Cylinder, "Band", new Vector3(0f, 0.025f, 0f), new Vector3(0.044f, 0.006f, 0.044f), band);
            Part(root, PrimitiveType.Cylinder, "Fuze", new Vector3(0f, 0.058f, 0f), new Vector3(0.024f, 0.01f, 0.024f), metal);
            Part(root, PrimitiveType.Cube, "Spoon", new Vector3(0.016f, 0.03f, 0f), new Vector3(0.007f, 0.06f, 0.012f), metal, new Vector3(0f, 0f, -6f));
            return root;
        }

        private static void Part(GameObject root, PrimitiveType type, string name, Vector3 pos, Vector3 scale, Material mat, Vector3 euler = default)
        {
            var g = GameObject.CreatePrimitive(type);
            Object.DestroyImmediate(g.GetComponent<Collider>());
            g.name = name;
            g.transform.SetParent(root.transform, false);
            g.transform.localPosition = pos;
            g.transform.localRotation = Quaternion.Euler(euler);
            g.transform.localScale = scale;
            g.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }

        private static GameObject SaveModel(GameObject go, string name)
        {
            string path = $"{PrefabFolder}/{name}Model.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(go, path);
            Object.DestroyImmediate(go);
            return prefab;
        }

        /// <summary>The thing that flies: rigidbody, small collider, the model, and the fuse logic.</summary>
        private static ThrowableProjectile Projectile(GameObject model, string name, float mass, float bounce, Vector3 center, float radius, float halfHeight)
        {
            var root = new GameObject("Thrown" + name);
            root.layer = LayerMask.NameToLayer("Ignore Raycast"); // bullets and the knife pass through it
            var m = (GameObject)PrefabUtility.InstantiatePrefab(model, root.transform);
            m.name = "Model";
            foreach (var t in m.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = root.layer;

            var mat = PhysicsMat("PM_" + name, bounce);
            Collider col;
            if (halfHeight <= 0f) { var s = root.AddComponent<SphereCollider>(); s.radius = radius; s.center = center; col = s; }
            else { var c = root.AddComponent<CapsuleCollider>(); c.radius = radius; c.height = halfHeight * 2f + radius * 2f; c.direction = 1; c.center = center + Vector3.up * (name == "Molotov" ? 0.04f : 0f); col = c; }
            col.sharedMaterial = mat;

            var rb = root.AddComponent<Rigidbody>();
            rb.mass = mass;
            rb.linearDamping = 0.05f;
            rb.angularDamping = 0.6f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            var p = root.AddComponent<ThrowableProjectile>();
            var flame = m.transform.Find("RagFlame");
            if (flame != null) PlayerPrefabBuilder.Set(p, "ragFlamePoint", flame);

            string path = $"{PrefabFolder}/Thrown{name}.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab.GetComponent<ThrowableProjectile>();
        }

        private static PhysicsMaterial PhysicsMat(string name, float bounce)
        {
            string path = $"{PrefabFolder}/{name}.physicMaterial";
            var pm = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(path);
            if (pm == null) { pm = new PhysicsMaterial(name); AssetDatabase.CreateAsset(pm, path); }
            pm.bounciness = bounce;
            pm.dynamicFriction = 0.6f;
            pm.staticFriction = 0.7f;
            pm.bounceCombine = PhysicsMaterialCombine.Maximum;
            pm.frictionCombine = PhysicsMaterialCombine.Average;
            EditorUtility.SetDirty(pm);
            return pm;
        }

        private static Material Lit(string name, Color color, float smoothness, float metallic)
        {
            string path = $"{MatFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) { mat = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(mat, path); }
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_Metallic", metallic);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material ParticleMat(string name, Texture tex, Color color, bool additive)
        {
            string path = $"{FxMatFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) { mat = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit")); AssetDatabase.CreateAsset(mat, path); }
            mat.SetTexture("_BaseMap", tex);
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", additive ? 2f : 0f);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", additive ? (float)UnityEngine.Rendering.BlendMode.One : (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            if (additive) mat.EnableKeyword("_BLENDMODE_ADD"); else mat.DisableKeyword("_BLENDMODE_ADD");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // ================================================================== player hookup

        /// <summary>Adds grenades to a player being built (called from PlayerPrefabExtensions).</summary>
        public static void ApplyThrowables(GameObject root)
        {
            var cfg = LoadOrBuildConfig();
            var inv = root.GetComponent<ThrowableInventory>();
            if (inv == null) inv = root.AddComponent<ThrowableInventory>();
            PlayerPrefabBuilder.Set(inv, "config", cfg);

            var tc = root.GetComponent<ThrowController>();
            if (tc == null) tc = root.AddComponent<ThrowController>();
            PlayerPrefabBuilder.Set(tc, "inventory", inv);
            PlayerPrefabBuilder.Set(tc, "weapons", root.GetComponent<WeaponController>());
            PlayerPrefabBuilder.Set(tc, "melee", root.GetComponent<MeleeController>());
            PlayerPrefabBuilder.Set(tc, "motor", root.GetComponent<PlayerMotor>());
            PlayerPrefabBuilder.Set(tc, "health", root.GetComponent<PlayerHealth>());

            var vm = root.GetComponentInChildren<WeaponViewmodel>(true);
            if (vm != null) PlayerPrefabBuilder.Set(vm, "throwing", tc);

            var arc = root.GetComponent<ThrowTrajectory>();
            if (arc == null) arc = root.AddComponent<ThrowTrajectory>();
            PlayerPrefabBuilder.Set(arc, "throwing", tc);

            // Grenade models in the body's left hand, for other players (and your own shadow)
            var bodyAnim = root.GetComponent<PlayerBodyAnimator>();
            var animator = bodyAnim != null ? bodyAnim.Animator : null;
            if (bodyAnim == null || animator == null || !animator.isHuman) return;
            var hand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            var middle = animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
            var index = animator.GetBoneTransform(HumanBodyBones.LeftIndexProximal);
            var little = animator.GetBoneTransform(HumanBodyBones.LeftLittleProximal);
            Vector3 fingers = ((middle != null ? middle.position : hand.position + hand.forward * 0.08f) - hand.position).normalized;
            Vector3 across = index != null && little != null ? (index.position - little.position).normalized : hand.up;
            // the palm faces away from the back of the hand: the cross product of the finger line and the knuckle line
            Vector3 palmNormal = Vector3.Cross(across, fingers).normalized;
            Vector3 grip = hand.position + fingers * 0.075f + palmNormal * 0.03f;

            int playerLayer = ProjectLayers.Layer("Player");
            var models = new[] { cfg.fragModel, cfg.molotovModel, cfg.flashbangModel };
            var held = new GameObject[models.Length];
            for (int i = 0; i < models.Length; i++)
            {
                string n = "Hand" + (ThrowableKind)i;
                var old = hand.Find(n);
                if (old != null) Object.DestroyImmediate(old.gameObject);
                var g = (GameObject)PrefabUtility.InstantiatePrefab(models[i]);
                PrefabUtility.UnpackPrefabInstance(g, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                g.name = n;
                var rag = g.transform.Find("RagFlame");
                if (rag != null) Object.DestroyImmediate(rag.gameObject);
                // held in the palm, long axis along the knuckles
                g.transform.SetPositionAndRotation(grip, Quaternion.LookRotation(fingers, across));
                g.transform.SetParent(hand, true);
                foreach (var t in g.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = playerLayer;
                g.SetActive(false);
                held[i] = g;
            }
            PlayerPrefabBuilder.Set(bodyAnim, "throwing", tc);
            var so = new SerializedObject(bodyAnim);
            var arr = so.FindProperty("handThrowables");
            arr.arraySize = held.Length;
            for (int i = 0; i < held.Length; i++) arr.GetArrayElementAtIndex(i).objectReferenceValue = held[i];
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ================================================================== wall buys

        public static void PlaceWallBuys()
        {
            var cfg = LoadOrBuildConfig();
            Scene arena = SceneManager.GetSceneByPath(ArenaPath);
            if (!arena.IsValid() || !arena.isLoaded) arena = EditorSceneManager.OpenScene(ArenaPath, OpenSceneMode.Additive);
            foreach (var r in arena.GetRootGameObjects())
                if (r.name == "ThrowableBuys") Object.DestroyImmediate(r);

            var plaqueMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Art/Materials/M_WeaponPlaque.mat");
            int interactLayer = ProjectLayers.Layer("Interactable");
            var group = new GameObject("ThrowableBuys");
            SceneManager.MoveGameObjectToScene(group, arena);

            foreach (var (kind, pos) in BuySpots)
            {
                var root = new GameObject("ThrowableBuy_" + kind);
                root.transform.SetParent(group.transform, false);
                root.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, 90f, 0f)); // local +Z faces east into the room

                var plaque = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Object.DestroyImmediate(plaque.GetComponent<Collider>());
                plaque.name = "Plaque";
                plaque.transform.SetParent(root.transform, false);
                plaque.transform.localPosition = new Vector3(0f, 0f, -0.02f);
                plaque.transform.localScale = new Vector3(0.7f, 0.5f, 0.04f);
                if (plaqueMat != null) plaque.GetComponent<MeshRenderer>().sharedMaterial = plaqueMat;

                // two of the grenade on display, side by side
                for (int i = 0; i < 2; i++)
                {
                    var g = (GameObject)PrefabUtility.InstantiatePrefab(cfg.ModelFor(kind), root.transform);
                    PrefabUtility.UnpackPrefabInstance(g, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                    g.name = "Display" + i;
                    g.transform.localPosition = new Vector3(i == 0 ? -0.12f : 0.12f, kind == ThrowableKind.Molotov ? -0.03f : 0.02f, 0.07f);
                    g.transform.localRotation = Quaternion.Euler(0f, 0f, i == 0 ? 8f : -8f);
                    g.transform.localScale = Vector3.one * (kind == ThrowableKind.Molotov ? 1.45f : 2f); // the bottle is taller
                    var rag = g.transform.Find("RagFlame");
                    if (rag != null) Object.DestroyImmediate(rag.gameObject);
                }

                var label = new GameObject("Label");
                label.transform.SetParent(root.transform, false);
                label.transform.localPosition = new Vector3(0f, -0.34f, 0.02f);
                label.transform.localRotation = Quaternion.Euler(0f, 180f, 0f); // readable from the room side
                var tm = label.AddComponent<TextMesh>();
                tm.text = ThrowablesConfig.DisplayName(kind); tm.characterSize = 0.03f; tm.fontSize = 48;
                tm.anchor = TextAnchor.MiddleCenter; tm.alignment = TextAlignment.Center;
                tm.color = new Color(1f, 1f, 1f, 0f);
                label.SetActive(false);

                var zone = new GameObject("InteractZone");
                zone.layer = interactLayer;
                zone.transform.SetParent(root.transform, false);
                zone.transform.localPosition = new Vector3(0f, -0.4f, 0.6f);
                var box = zone.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.size = new Vector3(0.9f, 1.6f, 1.2f);

                var buy = root.AddComponent<ThrowableBuy>();
                var so = new SerializedObject(buy);
                so.FindProperty("kind").enumValueIndex = (int)kind;
                so.FindProperty("config").objectReferenceValue = cfg;
                so.FindProperty("nameLabel").objectReferenceValue = tm;
                so.FindProperty("showNameDistance").floatValue = 1.25f; // the buys are 1 m apart: only the one you're at
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            EditorSceneManager.MarkSceneDirty(arena);
            EditorSceneManager.SaveScene(arena);
            Debug.Log("[ThrowablesBuilder] Wall buys placed in Arena01.");
        }
    }

    public static partial class PlayerPrefabExtensions
    {
        static partial void ApplyThrowables(GameObject root) => ThrowablesBuilder.ApplyThrowables(root);
    }
}
