using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using ZombieWaves.Weapons;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Builds the first-person / third-person gun models from the Asset Store pack "Low Poly Weapons VOL.1".
    /// Each VM_ prefab holds the pack model (turned to face +Z, its sight line levelled), plus:
    ///   Muzzle (flash and light) at the barrel tip,
    ///   Grip where the hand holds it (the third-person body uses it),
    ///   IronSights: a small tritium dot on the real front post (its top edge is the aim point), and invisible
    ///     markers on the real rear sight (RearEarL/RearEarR beside a notch, or RearPeep in an aperture);
    ///     a scoped gun has ScopeRear / ScopeFront on the scope's axis instead,
    ///   a GunAnimator that works the bolt, slide or pump, trigger, magazine and LMG feed cover.
    /// The prefab's origin is the trigger, on the bore line. SightY is the sight line height above it.
    /// All sight numbers below were measured on the pack meshes (pack space: muzzle towards -Z, metres).
    /// Menu: ZombieWaves > Setup > Build Low Poly Weapons (also run by Build All Phase 1 Content).
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class LowPolyWeaponsBuilder
    {
        public const string PackFolder = "Assets/Low Poly Weapons VOL.1";
        private const string VmFolder = "Assets/_Project/Prefabs/Weapons";
        private const string MatFolder = "Assets/_Project/Art/Materials/Weapons";
        public const string MaterialPath = MatFolder + "/M_Gun_LowPoly.mat";
        private const string MaskPath = MatFolder + "/T_Gun_LowPoly_MetalSmooth.asset";

        public enum SightKind { Notch, Peep, Scope }

        public class Spec
        {
            public string prefab, pack;
            public SightKind kind;
            public float frontY, frontZ;     // aim point: top of the front post (or the scope's front lens)
            public float rearY, rearZ;       // centre of the rear notch bottom / aperture (or the scope's rear lens)
            public float rearHalf;           // half the notch width, or the aperture radius
            public float boreX;              // the M249 model is built off-centre
            public float eyeRelief = -1f;    // eye to rear sight; -1: from the stock (cheek weld)
            public float gripDown = 0.055f, gripBack = 0.045f;
            public string bolt, magazine, trigger = "Trigger", feedCover;
            public bool cycles = true, locksEmpty;
            public float boltTravel = 0.04f, cycleDelay, cycleTime = 0.07f, magDrop = 0.22f;
            public string scope; public Vector3 scopePos;
            public bool arcFlash;
        }

        public static readonly Spec[] Specs =
        {
            new Spec { prefab = "VM_M1911", pack = "M1911", kind = SightKind.Notch,
                       frontY = 0.043f, frontZ = -0.135f, rearY = 0.043f, rearZ = 0.047f, rearHalf = 0.002f,
                       eyeRelief = 0.26f, gripDown = 0.05f, gripBack = 0.03f,
                       bolt = "M1911/Slide", magazine = "M1911/Magazin", trigger = "M1911/Trigger",
                       locksEmpty = true, boltTravel = 0.03f, cycleTime = 0.08f, magDrop = 0.17f },
            new Spec { prefab = "VM_Uzi", pack = "Uzi", kind = SightKind.Notch,
                       frontY = 0.062f, frontZ = -0.133f, rearY = 0.062f, rearZ = 0.12f, rearHalf = 0.0015f,
                       eyeRelief = 0.2f, gripDown = 0.05f, gripBack = 0.03f,
                       bolt = "Bolt", cycles = false, boltTravel = 0.05f, magazine = "Magazin", magDrop = 0.2f },
            new Spec { prefab = "VM_Benelli", pack = "Bennelli_M4", kind = SightKind.Peep,
                       frontY = 0.029f, frontZ = -0.43f, rearY = 0.0295f, rearZ = 0.12f, rearHalf = 0.0025f,
                       bolt = "Pump", boltTravel = 0.085f, cycleDelay = 0.12f, cycleTime = 0.42f },
            new Spec { prefab = "VM_M4", pack = "M4_8", kind = SightKind.Peep,
                       frontY = 0.098f, frontZ = -0.205f, rearY = 0.110f, rearZ = 0.112f, rearHalf = 0.0012f,
                       bolt = "Bolt", cycles = false, boltTravel = 0.06f, magazine = "Mag", magDrop = 0.22f },
            new Spec { prefab = "VM_M249", pack = "M249", kind = SightKind.Peep,
                       frontY = 0.106f, frontZ = -0.24f, rearY = 0.1075f, rearZ = 0.19f, rearHalf = 0.0015f, boreX = 0.0207f,
                       bolt = "Bolt", cycles = false, boltTravel = 0.06f, magazine = "Magazin", magDrop = 0.2f, feedCover = "Slide" },
            new Spec { prefab = "VM_AK74", pack = "AK74", kind = SightKind.Notch,
                       frontY = 0.043f, frontZ = -0.412f, rearY = 0.043f, rearZ = -0.10f, rearHalf = 0.0012f,
                       bolt = "Bolt", boltTravel = 0.07f, cycleTime = 0.075f, magazine = "Mag", magDrop = 0.22f },
            new Spec { prefab = "VM_M107", pack = "M107", kind = SightKind.Scope,
                       frontY = 0.0995f, frontZ = -0.196f, rearY = 0.0995f, rearZ = 0.096f, rearHalf = 0.019f,
                       eyeRelief = 0.09f, scope = "TAN_LR_Scope_01", scopePos = new Vector3(0f, 0.0995f, -0.05f),
                       bolt = "Bolt", cycles = false, boltTravel = 0.05f, magazine = "Magazin", magDrop = 0.22f },
        };

        /// <summary>What the builder worked out for one gun (root space: +Z forward, origin at the trigger).</summary>
        public struct Result
        {
            public GameObject prefab;
            public float sightY;     // sight line height
            public float rearZ;      // where the rear sight is along the gun
            public float eyeRelief;  // eye to rear sight when aiming
            public Vector3 AdsOffset => new Vector3(0f, -sightY, eyeRelief - rearZ);
            public Vector3 HipOffset(float right = 0.12f) => new Vector3(right, -sightY - 0.075f, eyeRelief - rearZ + 0.035f);
        }

        public static readonly Dictionary<string, Result> Results = new Dictionary<string, Result>();

        [MenuItem("ZombieWaves/Setup/Build Low Poly Weapons")]
        public static void BuildAll()
        {
            Results.Clear();
            Directory.CreateDirectory(VmFolder);
            var mat = Material();
            foreach (var s in Specs) Results[s.prefab] = Build(s, mat);
            AssetDatabase.SaveAssets();
            Debug.Log("[LowPolyWeaponsBuilder] Built " + Specs.Length + " guns from Low Poly Weapons VOL.1.");
        }

        public static Result Get(string prefab)
        {
            if (!Results.ContainsKey(prefab)) BuildAll();
            return Results[prefab];
        }

        // ------------------------------------------------------------------ one gun

        private static Result Build(Spec s, Material mat)
        {
            var packPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{PackFolder}/Prefabs/{s.pack}.prefab");
            if (packPrefab == null) throw new FileNotFoundException("Low Poly Weapons VOL.1 is missing " + s.pack);

            var root = new GameObject(s.prefab);
            try
            {
                var pack = (GameObject)PrefabUtility.InstantiatePrefab(packPrefab);
                PrefabUtility.UnpackPrefabInstance(pack, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                pack.name = "Model";
                pack.transform.SetParent(root.transform, false);
                pack.transform.localPosition = Vector3.zero;
                pack.transform.localRotation = Quaternion.identity;
                var editorJunk = pack.transform.Find("CINEMA_4D_Editor");
                if (editorJunk != null) Object.DestroyImmediate(editorJunk.gameObject);

                if (!string.IsNullOrEmpty(s.scope))
                {
                    var scopePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{PackFolder}/Prefabs/{s.scope}.prefab");
                    if (scopePrefab == null) throw new FileNotFoundException("Low Poly Weapons VOL.1 is missing " + s.scope);
                    var sc = (GameObject)PrefabUtility.InstantiatePrefab(scopePrefab);
                    PrefabUtility.UnpackPrefabInstance(sc, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                    sc.name = "Scope";
                    sc.transform.SetParent(pack.transform, false);
                    sc.transform.localPosition = s.scopePos;
                    sc.transform.localRotation = Quaternion.identity;
                }

                foreach (var c in pack.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
                foreach (var r in pack.GetComponentsInChildren<MeshRenderer>(true))
                {
                    r.sharedMaterial = mat;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                }

                // pack-space measurements, done while the model is still unrotated at the origin
                Vector3 trig = TriggerCentre(pack.transform, s);
                Bounds all = PackBounds(pack.transform);
                float buttZ = all.max.z;
                Vector3 muzzlePack = MuzzleCentre(pack.transform, all);
                var ms = Measure(pack, s);
                float postFace = ms.postFace;

                // turn to face +Z, then pitch so the front post tip and the rear sight are level
                float tan = (ms.frontTop - ms.rearY) / (s.rearZ - postFace);
                float pitch = Mathf.Atan(tan) * Mathf.Rad2Deg;
                Quaternion R = Quaternion.AngleAxis(pitch, Vector3.right) * Quaternion.Euler(0f, 180f, 0f);
                Vector3 origin = R * new Vector3(s.boreX, trig.y, trig.z);
                pack.transform.localRotation = R;
                pack.transform.localPosition = -origin;
                System.Func<Vector3, Vector3> F = p => R * p - origin;

                Vector3 front = F(new Vector3(s.boreX, ms.frontTop, postFace));
                Vector3 rear = F(new Vector3(s.boreX, ms.rearY, s.rearZ));
                float sightY = (front.y + rear.y) * 0.5f;
                if (Mathf.Abs(front.y - rear.y) > 0.0002f) throw new System.Exception($"{s.prefab}: sight line not level ({front.y:F4} vs {rear.y:F4})");
                float eye = s.eyeRelief > 0f ? s.eyeRelief : (buttZ - 0.16f) - s.rearZ; // pack +Z is the back
                Quaternion level = Quaternion.AngleAxis(pitch, Vector3.right);

                // muzzle + flash, just past the barrel tip
                Vector3 muzzle = F(muzzlePack) + new Vector3(0f, 0f, 0.008f);
                Muzzle(root.transform, muzzle, s.arcFlash);

                // grip: on the pistol grip below and behind the trigger
                var grip = new GameObject("Grip").transform;
                grip.SetParent(root.transform, false);
                grip.localPosition = F(new Vector3(s.boreX, trig.y - s.gripDown, trig.z + s.gripBack));

                // sights
                var sights = new GameObject("IronSights").transform;
                sights.SetParent(root.transform, false);
                if (s.kind == SightKind.Scope)
                {
                    Marker(sights, "ScopeRear", rear, level, Vector3.one * (s.rearHalf * 2f));
                    Marker(sights, "ScopeFront", front, level, Vector3.one * (s.rearHalf * 2f));
                }
                else
                {
                    // tritium dot on the back face of the real front post; its top edge is the aim point
                    const float dotH = 0.0025f, dotW = 0.0022f;
                    var dot = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    Object.DestroyImmediate(dot.GetComponent<Collider>());
                    dot.name = "FrontDot";
                    dot.transform.SetParent(sights, false);
                    dot.transform.localRotation = level;
                    dot.transform.localPosition = front + level * new Vector3(0f, -dotH * 0.5f, -0.0007f);
                    dot.transform.localScale = new Vector3(dotW, dotH, 0.0012f);
                    var dr = dot.GetComponent<MeshRenderer>();
                    dr.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(IronSightsBuilder.DotMaterialPath);
                    dr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

                    if (s.kind == SightKind.Notch)
                    {
                        // invisible markers on the real ears: their top inner corners are the notch edges at the sight line
                        const float m = 0.004f;
                        Marker(sights, "RearEarL", rear + level * new Vector3(-(s.rearHalf + m * 0.5f), -m * 0.5f, m * 0.5f), level, Vector3.one * m);
                        Marker(sights, "RearEarR", rear + level * new Vector3(s.rearHalf + m * 0.5f, -m * 0.5f, m * 0.5f), level, Vector3.one * m);
                    }
                    else Marker(sights, "RearPeep", rear, level, Vector3.one * (ms.rearHalf * 2f));
                }

                // working parts
                var anim = pack.AddComponent<GunAnimator>();
                var so = new SerializedObject(anim);
                Transform boltT = Find(pack.transform, s.bolt), magT = Find(pack.transform, s.magazine);
                so.FindProperty("bolt").objectReferenceValue = boltT;
                so.FindProperty("magazine").objectReferenceValue = magT;
                so.FindProperty("trigger").objectReferenceValue = Find(pack.transform, s.trigger);
                so.FindProperty("feedCover").objectReferenceValue = Find(pack.transform, s.feedCover);
                so.FindProperty("boltTravel").floatValue = s.boltTravel;
                so.FindProperty("cyclesOnShot").boolValue = s.cycles;
                so.FindProperty("cycleDelay").floatValue = s.cycleDelay;
                so.FindProperty("cycleTime").floatValue = s.cycleTime;
                so.FindProperty("locksWhenEmpty").boolValue = s.locksEmpty;
                so.FindProperty("magazineDrop").floatValue = s.magDrop;
                so.FindProperty("magazineDirection").vector3Value = magT != null ? magT.localRotation * Vector3.down : Vector3.down;
                so.ApplyModifiedPropertiesWithoutUndo();

                string path = $"{VmFolder}/{s.prefab}.prefab";
                var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
                return new Result { prefab = prefab, sightY = sightY, rearZ = rear.z, eyeRelief = eye };
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static Transform Find(Transform pack, string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            var t = pack.Find(path);
            if (t == null) throw new System.Exception($"{pack.name}: part '{path}' not found in the pack model");
            return t;
        }

        private static Vector3 TriggerCentre(Transform pack, Spec s)
        {
            var t = Find(pack, s.trigger);
            var r = t.GetComponent<Renderer>();
            return r != null ? r.bounds.center : t.position;
        }

        private static Bounds PackBounds(Transform pack)
        {
            var rs = pack.GetComponentsInChildren<Renderer>(true);
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        /// <summary>Middle of the barrel's end face (the vertices within 4 mm of the very front).</summary>
        private static Vector3 MuzzleCentre(Transform pack, Bounds all)
        {
            float zmin = float.MaxValue;
            var filters = pack.GetComponentsInChildren<MeshFilter>(true);
            foreach (var mf in filters)
                foreach (var v in mf.sharedMesh.vertices) zmin = Mathf.Min(zmin, mf.transform.TransformPoint(v).z);
            Vector3 lo = Vector3.one * float.MaxValue, hi = Vector3.one * float.MinValue;
            foreach (var mf in filters)
                foreach (var v in mf.sharedMesh.vertices)
                {
                    var p = mf.transform.TransformPoint(v);
                    if (p.z > zmin + 0.004f) continue;
                    lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p);
                }
            return new Vector3((lo.x + hi.x) * 0.5f, (lo.y + hi.y) * 0.5f, zmin);
        }

        /// <summary>The real sight points, measured on the pack meshes (pack space).</summary>
        private struct Sights { public float postFace, frontTop, rearY, rearHalf; }

        /// <summary>
        /// Finds the exact sight points with rays against the meshes, starting from the rough numbers in the spec:
        /// the back face of the front post and its tip; for a notch the top of the rear ears (the front tip lines up with them),
        /// for an aperture the middle of the hole.
        /// </summary>
        private static Sights Measure(GameObject pack, Spec s)
        {
            var m = new Sights { postFace = s.frontZ, frontTop = s.frontY, rearY = s.rearY, rearHalf = s.rearHalf };
            if (s.kind == SightKind.Scope) return m;
            var temp = new List<MeshCollider>();
            foreach (var mf in pack.GetComponentsInChildren<MeshFilter>(true))
            {
                var mc = mf.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = mf.sharedMesh;
                temp.Add(mc);
            }
            var keep = pack.transform.position;
            Vector3 o = new Vector3(0f, -500f, 0f); // far from the level so nothing else is in the way
            pack.transform.position = o;
            Physics.SyncTransforms();
            bool Hit(Vector3 from, float len, out RaycastHit hit)
            {
                hit = default;
                float best = float.MaxValue;
                foreach (var h in Physics.RaycastAll(o + from, Vector3.back, len))
                    if (temp.Contains(h.collider as MeshCollider) && h.distance < best) { best = h.distance; hit = h; }
                return best < float.MaxValue;
            }
            const float step = 0.0001f;
            try
            {
                // back face of the front post, just under its tip
                if (Hit(new Vector3(s.boreX, s.frontY - 0.0012f, s.frontZ + 0.05f), 0.1f, out var face)) m.postFace = face.point.z - o.z;
                else Debug.LogWarning($"[LowPolyWeaponsBuilder] {s.pack}: front post face not found");
                // tip: the highest blocked height on the post
                float top = float.NaN;
                for (float y = s.frontY - 0.004f; y <= s.frontY + 0.004f; y += step)
                    if (Hit(new Vector3(s.boreX, y, m.postFace + 0.003f), 0.012f, out _)) top = y;
                if (!float.IsNaN(top)) m.frontTop = top;
                else Debug.LogWarning($"[LowPolyWeaponsBuilder] {s.pack}: front post tip not found");

                if (s.kind == SightKind.Notch)
                {
                    float ears = float.NaN;
                    foreach (float side in new[] { -1f, 1f })
                        for (float y = s.rearY - 0.006f; y <= s.rearY + 0.006f; y += step)
                            if (Hit(new Vector3(s.boreX + side * (s.rearHalf + 0.0015f), y, s.rearZ + 0.03f), 0.06f, out _))
                                ears = float.IsNaN(ears) ? y : Mathf.Max(ears, y);
                    if (!float.IsNaN(ears)) m.rearY = ears; else Debug.LogWarning($"[LowPolyWeaponsBuilder] {s.pack}: rear ears not found");
                }
                else
                {
                    // aperture: the open run of heights through the ring around the guess
                    if (Hit(new Vector3(s.boreX, s.rearY, s.rearZ + 0.03f), 0.06f, out _)) Debug.LogWarning($"[LowPolyWeaponsBuilder] {s.pack}: aperture guess is blocked");
                    else
                    {
                        float hi = s.rearY, lo = s.rearY;
                        while (hi < s.rearY + 0.01f && !Hit(new Vector3(s.boreX, hi + step, s.rearZ + 0.03f), 0.06f, out _)) hi += step;
                        while (lo > s.rearY - 0.01f && !Hit(new Vector3(s.boreX, lo - step, s.rearZ + 0.03f), 0.06f, out _)) lo -= step;
                        m.rearY = (hi + lo) * 0.5f;
                        m.rearHalf = (hi - lo) * 0.5f;
                    }
                }
            }
            finally
            {
                pack.transform.position = keep;
                foreach (var mc in temp) Object.DestroyImmediate(mc);
                Physics.SyncTransforms();
            }
            Debug.Log($"[LowPolyWeaponsBuilder] {s.pack}: post face z {m.postFace:F4}, tip y {m.frontTop:F4}, rear y {m.rearY:F4}, rear half {m.rearHalf * 1000f:F1} mm");
            return m;
        }

        private static void Marker(Transform parent, string name, Vector3 pos, Quaternion rot, Vector3 scale)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = pos;
            t.localRotation = rot;
            t.localScale = scale;
        }

        private static void Muzzle(Transform root, Vector3 pos, bool arc)
        {
            var muzzle = new GameObject("Muzzle").transform;
            muzzle.SetParent(root, false);
            muzzle.localPosition = pos;
            var flash = new GameObject("MuzzleFlash").transform;
            flash.SetParent(muzzle, false);
            for (int i = 0; i < 2; i++)
            {
                var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Object.DestroyImmediate(q.GetComponent<Collider>());
                q.name = i == 0 ? "FlashFront" : "FlashSide";
                q.transform.SetParent(flash, false);
                q.transform.localPosition = new Vector3(0f, 0f, i == 0 ? 0.01f : 0.06f);
                q.transform.localEulerAngles = i == 0 ? Vector3.zero : new Vector3(0f, 90f, 0f);
                q.transform.localScale = i == 0 ? new Vector3(0.12f, 0.12f, 1f) : new Vector3(0.16f, 0.07f, 1f);
                var r = q.GetComponent<MeshRenderer>();
                r.sharedMaterial = Phase1ContentBuilder.GetMat(arc ? "FlashArc" : "Flash");
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            var light = flash.gameObject.AddComponent<Light>();
            light.type = LightType.Point;
            light.range = 4f;
            light.intensity = 4f;
            light.color = arc ? new Color(0.4f, 0.85f, 1f) : new Color(1f, 0.75f, 0.4f);
            light.shadows = LightShadows.None;
            flash.gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------ material

        /// <summary>
        /// URP Lit material on the pack's colour atlas, with a generated metal/smoothness map:
        /// the atlas is a 4 x 4 grid of flat colours, so each cell gets its own finish
        /// (bare steel and parkerized greys are metal, wood and polymer are not).
        /// </summary>
        public static Material Material()
        {
            Directory.CreateDirectory(MatFolder);
            var mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(mat, MaterialPath);
            }
            mat.shader = Shader.Find("Universal Render Pipeline/Lit");
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(PackFolder + "/Textures_Guns.png"));
            // the pack's flat palette reads too pale under the arena's lights: darken it to gunmetal
            mat.SetColor("_BaseColor", new Color(0.62f, 0.62f, 0.62f, 1f));
            mat.SetTexture("_MetallicGlossMap", MetalSmoothMap());
            mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            mat.SetFloat("_SmoothnessTextureChannel", 0f);
            mat.SetFloat("_Smoothness", 1f);
            mat.SetFloat("_Metallic", 1f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Texture2D MetalSmoothMap()
        {
            // rows from the top of the atlas; (metallic, smoothness) per cell
            // guns are parkerized / phosphated steel and polymer: mostly matte, only a little metallic sheen
            Vector2[,] cells =
            {
                { new Vector2(0.05f, 0.3f), new Vector2(0.35f, 0.38f), new Vector2(0.3f, 0.36f), new Vector2(0.3f, 0.35f) },   // olive paint, steel greys
                { new Vector2(0.25f, 0.33f), new Vector2(0.2f, 0.3f), new Vector2(0.1f, 0.28f), new Vector2(0.03f, 0.25f) },   // dark finishes, polymer black
                { new Vector2(0f, 0.3f), new Vector2(0f, 0.28f), new Vector2(0f, 0.28f), new Vector2(0f, 0.34f) },             // woods
                { new Vector2(0.05f, 0.35f), new Vector2(0.05f, 0.35f), new Vector2(0.03f, 0.3f), new Vector2(0.03f, 0.28f) }, // paint colours
            };
            const int N = 64, Cell = N / 4;
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(MaskPath);
            bool create = tex == null;
            if (create) tex = new Texture2D(N, N, TextureFormat.RGBA32, true, true);
            var px = new Color[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    var c = cells[3 - y / Cell, x / Cell]; // texture rows count up from the bottom
                    px[y * N + x] = new Color(c.x, 0f, 0f, c.y);
                }
            tex.SetPixels(px);
            tex.filterMode = FilterMode.Point;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.Apply(true);
            tex.name = "T_Gun_LowPoly_MetalSmooth";
            if (create) AssetDatabase.CreateAsset(tex, MaskPath);
            else EditorUtility.SetDirty(tex);
            return tex;
        }
    }
}
