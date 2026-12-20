using System.IO;
using UnityEditor;
using UnityEngine;
using ZombieWaves.Weapons;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Gives every gun real iron sights: a rear sight with a notch (two ears and a gap)
    /// and a thin front post with a bright tip. When aiming down sights, the top of the
    /// front post sits centred in the notch, exactly where the bullets go (screen centre).
    /// The sight line height of each gun is written into its weapon assets (adsOffset.y),
    /// so the sight picture can't drift from the aim point.
    /// Menu: ZombieWaves > Setup > Build Iron Sights. Also run by Build All Phase 1 Content.
    /// </summary>
    public static class IronSightsBuilder
    {
        private const string VmFolder = "Assets/_Project/Prefabs/Weapons";
        private const string WeaponFolder = "Assets/_Project/ScriptableObjects/Weapons";
        public const string DotMaterialPath = "Assets/_Project/Art/Materials/Weapons/M_Gun_SightDot.mat";
        private const string MetalMaterialPath = "Assets/_Project/Art/Materials/Weapons/M_Gun_Metal.mat";

        public const float NotchGap = 0.010f;    // width of the gap in the rear sight
        private const float EarWidth = 0.006f;   // each side of the notch
        private const float NotchDepth = 0.010f; // how far the notch goes down from the top
        private const float RearThick = 0.008f;
        private const float DotHeight = 0.004f;  // bright tip of the front post

        /// <summary>One gun's sights, in the model's own space (+Z forward, +Y up).</summary>
        public struct Spec
        {
            public string prefab;
            public float sightY;     // sight line height: top of the rear ears and of the front post
            public float rearZ, rearBaseY;
            public float frontZ, frontBaseY, frontWidth;
            public Spec(string prefab, float sightY, float rearZ, float rearBaseY, float frontZ, float frontBaseY, float frontWidth)
            { this.prefab = prefab; this.sightY = sightY; this.rearZ = rearZ; this.rearBaseY = rearBaseY; this.frontZ = frontZ; this.frontBaseY = frontBaseY; this.frontWidth = frontWidth; }
        }

        // Base heights are the top of the part each sight stands on (slide, rail, receiver, barrel...).
        public static readonly Spec[] Specs =
        {
            new Spec("VM_Pistol",       0.036f, -0.060f, 0.028f, 0.105f, 0.028f, 0.0035f),
            new Spec("VM_SMG",          0.054f, -0.060f, 0.040f, 0.120f, 0.040f, 0.0040f),
            new Spec("VM_Shotgun",      0.040f, -0.060f, 0.030f, 0.500f, 0.024f, 0.0050f),
            new Spec("VM_AssaultRifle", 0.062f, -0.060f, 0.042f, 0.300f, 0.026f, 0.0040f),
            new Spec("VM_LMG",          0.070f, -0.060f, 0.052f, 0.550f, 0.017f, 0.0050f),
            new Spec("VM_ArcCaster",    0.060f, -0.050f, 0.040f, 0.170f, 0.040f, 0.0040f),
        };

        [MenuItem("ZombieWaves/Setup/Build Iron Sights")]
        public static void Build()
        {
            var metal = AssetDatabase.LoadAssetAtPath<Material>(MetalMaterialPath);
            var dot = DotMaterial();
            foreach (var s in Specs)
            {
                string path = VmFolder + "/" + s.prefab + ".prefab";
                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    foreach (var old in new[] { "SightRear", "SightFront", "Bead", "IronSights" })
                    {
                        var t = root.transform.Find(old);
                        if (t != null) Object.DestroyImmediate(t.gameObject);
                    }
                    var group = new GameObject("IronSights").transform;
                    group.SetParent(root.transform, false);

                    // rear sight: a base block below the notch, and two ears either side of it
                    float notchBottom = s.sightY - NotchDepth;
                    float fullWidth = NotchGap + 2f * EarWidth;
                    if (notchBottom > s.rearBaseY + 0.0005f)
                        Box(group, "RearBase", new Vector3(0f, (s.rearBaseY + notchBottom) * 0.5f, s.rearZ),
                            new Vector3(fullWidth, notchBottom - s.rearBaseY, RearThick), metal);
                    float earBottom = Mathf.Min(notchBottom, s.rearBaseY);
                    float earX = NotchGap * 0.5f + EarWidth * 0.5f;
                    Box(group, "RearEarL", new Vector3(-earX, (earBottom + s.sightY) * 0.5f, s.rearZ), new Vector3(EarWidth, s.sightY - earBottom, RearThick), metal);
                    Box(group, "RearEarR", new Vector3(earX, (earBottom + s.sightY) * 0.5f, s.rearZ), new Vector3(EarWidth, s.sightY - earBottom, RearThick), metal);

                    // front post with a bright tip whose top edge is the aim point
                    float postTop = s.sightY - DotHeight;
                    Box(group, "FrontPost", new Vector3(0f, (s.frontBaseY + postTop) * 0.5f, s.frontZ), new Vector3(s.frontWidth, postTop - s.frontBaseY, 0.006f), metal);
                    Box(group, "FrontDot", new Vector3(0f, s.sightY - DotHeight * 0.5f, s.frontZ), new Vector3(s.frontWidth, DotHeight, 0.006f), dot);

                    PrefabUtility.SaveAsPrefabAsset(root, path);
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }

                // every weapon asset that uses this model (normal and upgraded) aims along its sight line
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                foreach (var guid in AssetDatabase.FindAssets("t:WeaponDefinition", new[] { WeaponFolder }))
                {
                    var def = AssetDatabase.LoadAssetAtPath<WeaponDefinition>(AssetDatabase.GUIDToAssetPath(guid));
                    if (def == null || def.viewmodelPrefab != model) continue;
                    def.adsOffset = new Vector3(0f, -s.sightY, def.adsOffset.z);
                    EditorUtility.SetDirty(def);
                }
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[IronSightsBuilder] Iron sights built on " + Specs.Length + " guns.");
        }

        private static void Box(Transform parent, string name, Vector3 pos, Vector3 size, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = size;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>Unlit bright green, so the tip reads in any light (like a tritium sight).</summary>
        private static Material DotMaterial()
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(DotMaterialPath);
            if (mat == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(DotMaterialPath));
                mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                AssetDatabase.CreateAsset(mat, DotMaterialPath);
            }
            mat.SetColor("_BaseColor", new Color(0.45f, 1f, 0.3f));
            EditorUtility.SetDirty(mat);
            return mat;
        }
    }
}
