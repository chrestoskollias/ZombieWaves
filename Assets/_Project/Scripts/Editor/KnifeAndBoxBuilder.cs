using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using ZombieWaves.Interaction;
using ZombieWaves.Player;
using ZombieWaves.Weapons;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// The knife and the Mystery Box.
    /// Knife: a prefab made from the free "Combat Knife" pack (URP materials, blade along +Z,
    /// grip at the origin), used in first person and in the body's right hand; the player
    /// gets a MeleeController; the body gets the "Human Melee Animations FREE" one-handed
    /// slash on an upper-body layer (see PlayerBodyBuilder).
    /// Box: built from simple shapes upstairs against the west wall of Room 2.
    /// Menu: ZombieWaves > Setup > Build Knife and Mystery Box.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class KnifeAndBoxBuilder
    {
        public const string KnifePrefabPath = "Assets/_Project/Prefabs/Weapons/Knife.prefab";
        private const string KnifeFbx = "Assets/Combat Knife/fbx + materials/CombatKnife.fbx";
        private const string KnifeSourcePrefab = "Assets/Combat Knife/2kblackblade.prefab";
        private const string KnifeMatFolder = "Assets/_Project/Art/Materials/Knife";
        private const string BoxMatFolder = "Assets/_Project/Art/Materials/MysteryBox";
        private const string WeaponFolder = "Assets/_Project/ScriptableObjects/Weapons";
        private const string ArenaPath = "Assets/_Project/Scenes/Arena01.unity";
        private const float KnifeLength = 0.3f;

        public static readonly Vector3 BoxPosition = new Vector3(-7.35f, 3.8f, 5f);
        public const float BoxYaw = 90f; // front faces +X, into Room 2

        [MenuItem("ZombieWaves/Setup/Build Knife and Mystery Box")]
        public static void BuildAll()
        {
            BuildKnifePrefab();
            PlayerBodyBuilder.Build();          // adds the knife slash layer to the body animator
            PlayerPrefabBuilder.BuildPrefab();  // adds MeleeController, knife in hand and first-person knife
            PlayerPrefabBuilder.PlaceInArena();
            PlaceMysteryBox();
            AssetDatabase.SaveAssets();
            Debug.Log("[KnifeAndBoxBuilder] Knife and Mystery Box built.");
        }

        // ================================================================== knife model

        public static GameObject BuildKnifePrefab()
        {
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(KnifeFbx);
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(KnifeSourcePrefab);
            if (fbx == null || source == null)
                throw new FileNotFoundException("Combat knife missing (import \"[Free] Modern Combat Knife\" from the Asset Store): " + KnifeFbx);

            // URP copies of the pack's Built-in materials
            var srcRenderer = source.GetComponentInChildren<MeshRenderer>();
            var mats = srcRenderer.sharedMaterials.Select(ToUrp).ToArray();

            var root = new GameObject("Knife");
            var model = (GameObject)Object.Instantiate(fbx);
            model.name = "Model";
            model.transform.SetParent(root.transform, false);
            model.transform.localPosition = Vector3.zero;
            var mr = model.GetComponentInChildren<MeshRenderer>();
            var mf = model.GetComponentInChildren<MeshFilter>();
            mr.sharedMaterials = mats;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;

            // Work out the knife's long axis and which end the handle is (sub-mesh 0 = handle material)
            var mesh = mf.sharedMesh;
            Matrix4x4 toRoot = root.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            Bounds all = TransformBounds(mesh.bounds, toRoot);
            int handleIndex = 0;
            for (int i = 0; i < mats.Length; i++) if (srcRenderer.sharedMaterials[i] != null && srcRenderer.sharedMaterials[i].name.ToLower().Contains("handle")) handleIndex = i;
            Bounds handle = TransformBounds(mesh.GetSubMesh(handleIndex).bounds, toRoot);
            Vector3 size = all.size;
            Vector3 axis = size.x >= size.y && size.x >= size.z ? Vector3.right : size.y >= size.z ? Vector3.up : Vector3.forward;
            float handleSide = Vector3.Dot(handle.center - all.center, axis);
            Vector3 bladeDir = handleSide > 0f ? -axis : axis; // from the handle towards the tip

            // Rotate so the blade points +Z, scale to a real knife length, grip end at the origin
            Quaternion turn = Quaternion.FromToRotation(bladeDir, Vector3.forward);
            float length = Vector3.Dot(size, new Vector3(Mathf.Abs(axis.x), Mathf.Abs(axis.y), Mathf.Abs(axis.z)));
            float scale = KnifeLength / Mathf.Max(1e-5f, length);
            var pivot = new GameObject("Pivot").transform;
            pivot.SetParent(root.transform, false);
            model.transform.SetParent(pivot, true);
            pivot.localRotation = turn;
            pivot.localScale = Vector3.one * scale;
            // where is the handle end now?
            Vector3 handleEnd = all.center - bladeDir * (length * 0.5f);
            Vector3 handleEndNow = pivot.localRotation * (handleEnd * scale);
            pivot.localPosition = -handleEndNow;

            foreach (var c in root.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
            Directory.CreateDirectory(Path.GetDirectoryName(KnifePrefabPath));
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, KnifePrefabPath);
            Object.DestroyImmediate(root);
            Debug.Log($"[KnifeAndBoxBuilder] Knife prefab saved (long axis {axis}, blade {bladeDir}, scale {scale:0.###}).");
            return prefab;
        }

        private static Bounds TransformBounds(Bounds b, Matrix4x4 m)
        {
            var result = new Bounds(m.MultiplyPoint3x4(b.center), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                result.Encapsulate(m.MultiplyPoint3x4(corner));
            }
            return result;
        }

        private static Material ToUrp(Material src)
        {
            Directory.CreateDirectory(KnifeMatFolder);
            string path = $"{KnifeMatFolder}/URP_{src.name.Replace("(", "_").Replace(")", "")}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", src.HasProperty("_Color") ? src.GetColor("_Color") : Color.white);
            mat.SetTexture("_BaseMap", src.HasProperty("_MainTex") ? src.GetTexture("_MainTex") : null);
            var bump = src.HasProperty("_BumpMap") ? src.GetTexture("_BumpMap") : null;
            mat.SetTexture("_BumpMap", bump);
            if (bump != null) mat.EnableKeyword("_NORMALMAP"); else mat.DisableKeyword("_NORMALMAP");
            var ao = src.HasProperty("_OcclusionMap") ? src.GetTexture("_OcclusionMap") : null;
            mat.SetTexture("_OcclusionMap", ao);
            if (ao != null) mat.EnableKeyword("_OCCLUSIONMAP"); else mat.DisableKeyword("_OCCLUSIONMAP");
            mat.SetFloat("_Metallic", src.HasProperty("_Metallic") ? src.GetFloat("_Metallic") : 0f);
            // Toned down: a mirror-smooth blade only reflects the blue sky in our rooms (no reflection probes yet)
            mat.SetFloat("_Smoothness", Mathf.Min(0.55f, src.HasProperty("_Glossiness") ? src.GetFloat("_Glossiness") : 0.5f));
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // ================================================================== player hookup

        /// <summary>Adds the knife to a player being built (called from PlayerPrefabExtensions).</summary>
        public static void ApplyMelee(GameObject root)
        {
            var knifePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(KnifePrefabPath);
            if (knifePrefab == null) knifePrefab = BuildKnifePrefab();

            var cam = root.GetComponentInChildren<Camera>().transform;
            var weapons = root.GetComponent<WeaponController>();
            var melee = root.GetComponent<MeleeController>();
            if (melee == null) melee = root.AddComponent<MeleeController>();
            var so = new SerializedObject(melee);
            so.FindProperty("weapons").objectReferenceValue = weapons;
            so.FindProperty("motor").objectReferenceValue = root.GetComponent<PlayerMotor>();
            so.FindProperty("health").objectReferenceValue = root.GetComponent<PlayerHealth>();
            so.FindProperty("look").objectReferenceValue = root.GetComponent<PlayerLook>();
            so.FindProperty("aimOrigin").objectReferenceValue = cam;
            so.FindProperty("hitMask").intValue = new SerializedObject(weapons).FindProperty("hitMask").intValue;
            so.ApplyModifiedPropertiesWithoutUndo();

            var vm = root.GetComponentInChildren<WeaponViewmodel>(true);
            PlayerPrefabBuilder.Set(vm, "melee", melee);
            PlayerPrefabBuilder.Set(vm, "knifePrefab", knifePrefab);

            // Knife in the body's right hand, for other players (and your own shadow)
            var bodyAnim = root.GetComponent<PlayerBodyAnimator>();
            var animator = bodyAnim != null ? bodyAnim.Animator : root.GetComponentInChildren<Animator>();
            if (bodyAnim != null && animator != null && animator.isHuman)
            {
                var hand = animator.GetBoneTransform(HumanBodyBones.RightHand);
                var index = animator.GetBoneTransform(HumanBodyBones.RightIndexProximal);
                var middle = animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
                var little = animator.GetBoneTransform(HumanBodyBones.RightLittleProximal);
                var old = hand.Find("HandKnife");
                if (old != null) Object.DestroyImmediate(old.gameObject);
                var k = (GameObject)PrefabUtility.InstantiatePrefab(knifePrefab);
                PrefabUtility.UnpackPrefabInstance(k, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                k.name = "HandKnife";
                // Fist grip: the handle runs across the palm (little finger to index side) and the blade
                // comes out past the thumb, so it points the same way as the swing.
                Vector3 fingers = ((middle != null ? middle.position : hand.position + hand.forward * 0.08f) - hand.position).normalized;
                Vector3 across = index != null && little != null ? index.position - little.position : hand.up;
                Vector3 blade = Vector3.ProjectOnPlane(across, fingers).normalized;
                Vector3 palm = hand.position + fingers * 0.07f;
                k.transform.SetPositionAndRotation(palm - blade * 0.06f, Quaternion.LookRotation(blade, fingers));
                k.transform.SetParent(hand, true);
                int layer = ProjectLayers.Layer("Player");
                foreach (var t in k.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
                k.SetActive(false);
                PlayerPrefabBuilder.Set(bodyAnim, "melee", melee);
                PlayerPrefabBuilder.Set(bodyAnim, "handKnife", k);
            }
        }

        // ================================================================== mystery box

        public static void PlaceMysteryBox()
        {
            Scene arena = SceneManager.GetSceneByPath(ArenaPath);
            if (!arena.IsValid() || !arena.isLoaded) arena = EditorSceneManager.OpenScene(ArenaPath, OpenSceneMode.Additive);
            foreach (var r in arena.GetRootGameObjects())
                if (r.name == "MysteryBox") Object.DestroyImmediate(r);

            var wood = Lit("M_Box_Wood", new Color(0.24f, 0.15f, 0.08f), 0.25f, 0f);
            var trim = Lit("M_Box_Trim", new Color(0.55f, 0.45f, 0.2f), 0.6f, 0.9f);
            var inside = Lit("M_Box_Inside", new Color(0.05f, 0.04f, 0.03f), 0.1f, 0f);

            const float L = 1.6f, D = 0.7f, H = 0.62f, T = 0.05f;
            var root = new GameObject("MysteryBox");
            SceneManager.MoveGameObjectToScene(root, arena);
            root.transform.SetPositionAndRotation(BoxPosition, Quaternion.Euler(0f, BoxYaw, 0f));

            // open-topped crate
            Part(root.transform, "Bottom", new Vector3(0f, T / 2, 0f), new Vector3(L, T, D), wood, true);
            Part(root.transform, "Front", new Vector3(0f, H / 2, D / 2 - T / 2), new Vector3(L, H, T), wood, true);
            Part(root.transform, "Back", new Vector3(0f, H / 2, -D / 2 + T / 2), new Vector3(L, H, T), wood, true);
            Part(root.transform, "Left", new Vector3(-L / 2 + T / 2, H / 2, 0f), new Vector3(T, H, D), wood, true);
            Part(root.transform, "Right", new Vector3(L / 2 - T / 2, H / 2, 0f), new Vector3(T, H, D), wood, true);
            Part(root.transform, "Inside", new Vector3(0f, T + 0.005f, 0f), new Vector3(L - 2 * T, 0.01f, D - 2 * T), inside, false);
            foreach (float x in new[] { -L / 2 + 0.06f, L / 2 - 0.06f })
                Part(root.transform, "Band", new Vector3(x, H / 2, 0f), new Vector3(0.06f, H + 0.01f, D + 0.01f), trim, false);
            // block for the player and bullets (one collider round the whole crate)
            var block = root.AddComponent<BoxCollider>();
            block.center = new Vector3(0f, H / 2, 0f);
            block.size = new Vector3(L, H, D);

            // lid, hinged along the back edge
            var hinge = new GameObject("LidHinge").transform;
            hinge.SetParent(root.transform, false);
            hinge.localPosition = new Vector3(0f, H, -D / 2);
            Part(hinge, "Lid", new Vector3(0f, T / 2, D / 2), new Vector3(L + 0.02f, T, D + 0.02f), wood, false);
            Part(hinge, "LidBand", new Vector3(0f, T + 0.005f, D / 2), new Vector3(L * 0.9f, 0.01f, 0.08f), trim, false);

            // glowing question marks on the front
            Mark(root.transform, new Vector3(-0.45f, H * 0.5f, D / 2 + 0.006f), Quaternion.Euler(0f, 180f, 0f));
            Mark(root.transform, new Vector3(0.45f, H * 0.5f, D / 2 + 0.006f), Quaternion.Euler(0f, 180f, 0f));

            var display = new GameObject("Display").transform;
            display.SetParent(root.transform, false);
            display.localPosition = new Vector3(0f, 0.25f, 0f);

            var lightGo = new GameObject("Glow");
            lightGo.transform.SetParent(root.transform, false);
            lightGo.transform.localPosition = new Vector3(0f, H + 0.5f, 0.1f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(0.55f, 0.85f, 1f);
            light.range = 3.5f;
            light.intensity = 2.5f;
            light.shadows = LightShadows.None;

            // where the player stands to use it
            var zone = new GameObject("InteractZone");
            zone.layer = ProjectLayers.Layer("Interactable");
            zone.transform.SetParent(root.transform, false);
            zone.transform.localPosition = new Vector3(0f, 0.8f, 0.55f);
            var trigger = zone.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.size = new Vector3(L + 0.2f, 1.6f, 1.0f);

            // zombies walk round it
            var obstacle = root.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.center = new Vector3(0f, H / 2, 0f);
            obstacle.size = new Vector3(L, H, D);
            obstacle.carving = true;

            var box = root.AddComponent<MysteryBox>();
            var so = new SerializedObject(box);
            so.FindProperty("cost").intValue = MysteryBox.DefaultCost;
            so.FindProperty("lid").objectReferenceValue = hinge;
            so.FindProperty("display").objectReferenceValue = display;
            so.FindProperty("glow").objectReferenceValue = light;
            var list = so.FindProperty("weapons");
            // COD style: the starting pistol never comes out; the wonder weapon is rare
            var entries = new (string file, float weight)[]
            {
                ("WPN_SMG", 3f), ("WPN_Shotgun", 3f), ("WPN_AssaultRifle", 3f), ("WPN_AK74", 3f), ("WPN_LMG", 2f), ("WPN_M107", 2f), ("WPN_RPG7", 1.5f), ("WPN_ArcCaster", 1f),
            };
            list.arraySize = entries.Length;
            for (int i = 0; i < entries.Length; i++)
            {
                var w = AssetDatabase.LoadAssetAtPath<WeaponDefinition>($"{WeaponFolder}/{entries[i].file}.asset");
                if (w == null) throw new FileNotFoundException("Weapon missing: " + entries[i].file);
                var e = list.GetArrayElementAtIndex(i);
                e.FindPropertyRelative("weapon").objectReferenceValue = w;
                e.FindPropertyRelative("weight").floatValue = entries[i].weight;
            }
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.MarkSceneDirty(arena);
            EditorSceneManager.SaveScene(arena);
            Debug.Log("[KnifeAndBoxBuilder] Mystery Box placed in Room 2.");
        }

        private static GameObject Part(Transform parent, string name, Vector3 pos, Vector3 size, Material mat, bool keepCollider)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            Object.DestroyImmediate(go.GetComponent<Collider>()); // the crate has one collider on its root
            return go;
        }

        private static void Mark(Transform parent, Vector3 pos, Quaternion rot)
        {
            var go = new GameObject("QuestionMark");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            var tm = go.AddComponent<TextMesh>();
            tm.text = "?";
            tm.fontSize = 96;
            tm.characterSize = 0.035f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.fontStyle = FontStyle.Bold;
            tm.color = new Color(0.6f, 0.9f, 1f);
        }

        private static Material Lit(string name, Color color, float smoothness, float metallic)
        {
            Directory.CreateDirectory(BoxMatFolder);
            string path = $"{BoxMatFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_Metallic", metallic);
            EditorUtility.SetDirty(mat);
            return mat;
        }
    }

    public static partial class PlayerPrefabExtensions
    {
        static partial void ApplyMelee(GameObject root) => KnifeAndBoxBuilder.ApplyMelee(root);
    }
}
