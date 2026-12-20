using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using ZombieWaves.Zombies;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Adds the death ragdoll and the dismemberment parts to the three zombie prefabs.
    /// Menu: ZombieWaves > Setup > Build Zombie Ragdolls And Gore. Safe to run again (it removes
    /// what it added last time first). The zombie builder calls it at the end, so a rebuilt zombie
    /// keeps its ragdoll and gore.
    ///
    /// Everything comes from the two free zombie packs already in the project: each pack has a
    /// "BodyParts" version of its zombie, split at the joints with bloody wound ends.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class GoreBuilder
    {
        private const string ShirtParts = "Assets/ZombieMale_AAB/Prefabs/URP/ZombieMale_AAB_BodyParts_URP.prefab";
        private const string ShirtlessParts = "Assets/NewPunch/ShirtlessZombieFree/Prefabs/ShirtlessZombie_BodyParts_FREE_URP.prefab";
        private static readonly string[] PartModels =
        {
            "Assets/ZombieMale_AAB/Model/ZombieMale_AAB_BodyParts.fbx",
            "Assets/NewPunch/ShirtlessZombieFree/Models/ShirtlessZombie_BodyParts_FREE.fbx",
        };
        private const string BloodMatPath = "Assets/_Project/Art/Materials/FX/M_FX_Blood.mat";
        private const string SplatTexPath = "Assets/_Project/Art/Textures/T_FX_BloodSplat.png";
        private const string SplatMatPath = "Assets/_Project/Art/Materials/FX/M_FX_BloodSplat.mat";
        private const string CorpsePhysicsPath = "Assets/_Project/Art/Materials/Zombies/PM_Corpse.physicMaterial";
        public const string PartsRootName = "GoreParts";
        public const string RagdollOnlyPrefix = "RagdollOnly_";

        private struct ZombieSetup { public string id; public string parts; public bool shirt; }
        private static readonly ZombieSetup[] Zombies =
        {
            new ZombieSetup { id = "walker", parts = ShirtParts, shirt = true },
            new ZombieSetup { id = "runner", parts = ShirtlessParts, shirt = true },
            new ZombieSetup { id = "brute", parts = ShirtParts, shirt = false },
        };

        [MenuItem("ZombieWaves/Setup/Build Zombie Ragdolls And Gore")]
        public static void BuildAll()
        {
            ProjectLayers.Ensure();
            SetupCollisionMatrix();
            MakePartsReadable();
            var blood = AssetDatabase.LoadAssetAtPath<Material>(BloodMatPath);
            if (blood == null) throw new FileNotFoundException("Blood particle material missing: " + BloodMatPath);
            var splat = BuildSplatMaterial(blood);
            var phys = BuildCorpsePhysics();
            foreach (var z in Zombies) BuildZombie(z, blood, splat, phys);
            AssetDatabase.SaveAssets();
            Debug.Log("[GoreBuilder] Ragdolls and gore added to the zombie prefabs.");
        }

        // ================================================================== project set-up

        public static void SetupCollisionMatrix()
        {
            int rag = ProjectLayers.Layer(ZombieRagdoll.LayerName);
            foreach (var other in new[] { "Player", "Viewmodel", "Enemy", "Interactable", "Ignore Raycast", "UI" })
            {
                int l = LayerMask.NameToLayer(other);
                if (l >= 0) Physics.IgnoreLayerCollision(rag, l, true);
            }
            Physics.IgnoreLayerCollision(rag, rag, false);
            Physics.IgnoreLayerCollision(rag, 0, false);
        }

        private static void MakePartsReadable()
        {
            foreach (var path in PartModels)
            {
                var mi = AssetImporter.GetAtPath(path) as ModelImporter;
                if (mi == null) throw new FileNotFoundException("Body-part model missing (import the free zombie packs): " + path);
                if (mi.isReadable) continue;
                mi.isReadable = true; // the torn-off pieces are baked from these meshes at runtime
                mi.SaveAndReimport();
            }
        }

        private static PhysicsMaterial BuildCorpsePhysics()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CorpsePhysicsPath));
            var pm = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(CorpsePhysicsPath);
            if (pm == null) { pm = new PhysicsMaterial("PM_Corpse"); AssetDatabase.CreateAsset(pm, CorpsePhysicsPath); }
            pm.dynamicFriction = 0.8f;
            pm.staticFriction = 0.9f;
            pm.bounciness = 0f;
            pm.frictionCombine = PhysicsMaterialCombine.Maximum;
            pm.bounceCombine = PhysicsMaterialCombine.Minimum;
            EditorUtility.SetDirty(pm);
            return pm;
        }

        /// <summary>A splatter shape drawn in code (white, the colour comes from the material), and its material.</summary>
        private static Material BuildSplatMaterial(Material blood)
        {
            // Always redrawn (same random seed, so the same picture): fixes to the drawing reach the project.
            {
                const int N = 256;
                var tex = new Texture2D(N, N, TextureFormat.RGBA32, false);
                var rng = new System.Random(1234);
                var blobs = new List<Vector3>(); // x, y, radius (0..1 space)
                blobs.Add(new Vector3(0.5f, 0.5f, 0.27f));
                for (int i = 0; i < 9; i++)
                {
                    double ang = rng.NextDouble() * Mathf.PI * 2, dist = 0.12 + rng.NextDouble() * 0.16;
                    blobs.Add(new Vector3(0.5f + (float)(System.Math.Cos(ang) * dist), 0.5f + (float)(System.Math.Sin(ang) * dist), 0.07f + (float)rng.NextDouble() * 0.09f));
                }
                for (int i = 0; i < 16; i++) // droplets
                {
                    double ang = rng.NextDouble() * Mathf.PI * 2, dist = 0.3 + rng.NextDouble() * 0.16;
                    blobs.Add(new Vector3(0.5f + (float)(System.Math.Cos(ang) * dist), 0.5f + (float)(System.Math.Sin(ang) * dist), 0.012f + (float)rng.NextDouble() * 0.022f));
                }
                var px = new Color32[N * N];
                for (int y = 0; y < N; y++)
                    for (int x = 0; x < N; x++)
                    {
                        float u = (x + 0.5f) / N, v = (y + 0.5f) / N;
                        float field = 0f;
                        foreach (var b in blobs)
                        {
                            float d = Vector2.Distance(new Vector2(u, v), new Vector2(b.x, b.y)) / b.z;
                            field = Mathf.Max(field, 1f - d);
                        }
                        // Rough edges only where there is blood; fully clear elsewhere and towards the border,
                        // so the square decal never shows.
                        float noise = Mathf.PerlinNoise(u * 9f, v * 9f) * 0.35f;
                        float a = field > 0f ? Mathf.Clamp01((field + noise * 0.4f - 0.05f) * 6f) : 0f;
                        float border = Mathf.Clamp01(Mathf.Min(Mathf.Min(u, 1f - u), Mathf.Min(v, 1f - v)) * 14f);
                        a *= border;
                        float inner = Mathf.Clamp01(field * 2.2f); // darker, thicker centre
                        byte c = (byte)Mathf.RoundToInt(Mathf.Lerp(255f, 190f, inner));
                        px[y * N + x] = new Color32(c, c, c, (byte)Mathf.RoundToInt(a * 255f));
                    }
                tex.SetPixels32(px);
                tex.Apply();
                Directory.CreateDirectory(Path.GetDirectoryName(SplatTexPath));
                File.WriteAllBytes(SplatTexPath, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(SplatTexPath);
                var ti = (TextureImporter)AssetImporter.GetAtPath(SplatTexPath);
                ti.alphaIsTransparency = true;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.mipmapEnabled = true;
                ti.SaveAndReimport();
            }
            var splatTex = AssetDatabase.LoadAssetAtPath<Texture2D>(SplatTexPath);
            var mat = AssetDatabase.LoadAssetAtPath<Material>(SplatMatPath);
            if (mat == null) { mat = new Material(blood); AssetDatabase.CreateAsset(mat, SplatMatPath); }
            else mat.CopyPropertiesFromMaterial(blood);
            mat.shader = blood.shader;
            mat.name = "M_FX_BloodSplat";
            mat.SetTexture("_BaseMap", splatTex);
            mat.SetColor("_BaseColor", GoreFX.BloodColor);
            mat.renderQueue = 2990; // before other transparent effects, after the floor
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // ================================================================== one zombie

        private static void BuildZombie(ZombieSetup z, Material blood, Material splat, PhysicsMaterial phys)
        {
            string path = ZombieBuilder.PrefabPath(z.id);
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                RemovePrevious(root);
                var anim = root.GetComponentInChildren<Animator>();
                if (anim == null || !anim.isHuman) throw new System.Exception(path + ": no humanoid animator");
                Transform B(HumanBodyBones b) => anim.GetBoneTransform(b);

                var ragdoll = BuildRagdoll(root, anim, phys, out var extras);

                // The normal body, then the split copy used for gore.
                var whole = anim.GetComponentsInChildren<SkinnedMeshRenderer>(true).Cast<Renderer>().ToArray();
                var parts = BuildParts(anim, z, whole);

                var gore = root.AddComponent<ZombieGore>();
                gore.Configure(ragdoll, whole, parts, new[]
                {
                    B(HumanBodyBones.Head),
                    B(HumanBodyBones.LeftUpperArm), B(HumanBodyBones.LeftLowerArm), B(HumanBodyBones.LeftHand),
                    B(HumanBodyBones.RightUpperArm), B(HumanBodyBones.RightLowerArm), B(HumanBodyBones.RightHand),
                    B(HumanBodyBones.LeftUpperLeg), B(HumanBodyBones.LeftLowerLeg), B(HumanBodyBones.LeftFoot),
                    B(HumanBodyBones.RightUpperLeg), B(HumanBodyBones.RightLowerLeg), B(HumanBodyBones.RightFoot),
                }, blood, splat, phys);

                PrefabUtility.SaveAsPrefabAsset(root, path);
                Debug.Log($"[GoreBuilder] {z.id}: {ragdoll.Bones.Count} ragdoll bodies ({ragdoll.Bones.Sum(b => b.mass):F1} kg), {extras} extra colliders, {parts.Length} gore parts.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void RemovePrevious(GameObject root)
        {
            foreach (var c in root.GetComponentsInChildren<ZombieGore>(true)) Object.DestroyImmediate(c);
            foreach (var c in root.GetComponentsInChildren<ZombieRagdoll>(true)) Object.DestroyImmediate(c);
            foreach (var j in root.GetComponentsInChildren<Joint>(true)) Object.DestroyImmediate(j);
            foreach (var rb in root.GetComponentsInChildren<Rigidbody>(true)) if (rb.gameObject != root) Object.DestroyImmediate(rb);
            foreach (var t in root.GetComponentsInChildren<Transform>(true).Where(t => t != null && (t.name == PartsRootName || t.name.StartsWith(RagdollOnlyPrefix))).ToArray())
                if (t != null) Object.DestroyImmediate(t.gameObject);
        }

        // ================================================================== ragdoll

        private static ZombieRagdoll BuildRagdoll(GameObject root, Animator anim, PhysicsMaterial phys, out int extras)
        {
            Transform B(HumanBodyBones b) => anim.GetBoneTransform(b);
            Transform chest = B(HumanBodyBones.Chest) ?? B(HumanBodyBones.Spine); // where the zombie builder put the chest hitbox
            Transform neck = B(HumanBodyBones.Neck) ?? B(HumanBodyBones.Head);
            var head = B(HumanBodyBones.Head);
            var hips = B(HumanBodyBones.Hips);

            // Rest pose: the prefab stands at the origin facing +Z.
            Vector3 fwd = root.transform.forward, up = root.transform.up;
            var list = new List<RagdollBone>();
            int Add(string name, Transform bone, int parent, float mass, Vector3 tip, Vector3 flex, float minFlex, float maxFlex, float side, float twist)
            {
                if (bone == null) throw new System.Exception("Missing bone for ragdoll part " + name);
                if (bone.GetComponent<Collider>() == null) throw new System.Exception("No hitbox collider on " + bone.name + " (" + name + ")");
                var rb = bone.gameObject.AddComponent<Rigidbody>();
                rb.isKinematic = true;
                rb.useGravity = true;
                rb.mass = mass;
                rb.interpolation = RigidbodyInterpolation.None;
                var rbData = new RagdollBone { name = name, bone = bone, body = rb, parent = parent, mass = mass };
                if (parent >= 0) SetJoint(rbData, bone, tip, flex, minFlex, maxFlex, side, twist);
                list.Add(rbData);
                return list.Count - 1;
            }

            Transform ua_l = B(HumanBodyBones.LeftUpperArm), la_l = B(HumanBodyBones.LeftLowerArm), h_l = B(HumanBodyBones.LeftHand);
            Transform ua_r = B(HumanBodyBones.RightUpperArm), la_r = B(HumanBodyBones.RightLowerArm), h_r = B(HumanBodyBones.RightHand);
            Transform th_l = B(HumanBodyBones.LeftUpperLeg), ca_l = B(HumanBodyBones.LeftLowerLeg), ft_l = B(HumanBodyBones.LeftFoot);
            Transform th_r = B(HumanBodyBones.RightUpperLeg), ca_r = B(HumanBodyBones.RightLowerLeg), ft_r = B(HumanBodyBones.RightFoot);

            // Weights add up to about 67 kg; joint ranges in degrees from the rest pose (positive = bending the natural way).
            int iHips = Add("Hips", hips, -1, 12.5f, Vector3.zero, Vector3.zero, 0, 0, 0, 0);
            int iChest = Add("Chest", chest, iHips, 15f, neck.position, fwd, -20f, 40f, 20f, 25f);
            Add("Head", head, iChest, 5f, head.position + up * 0.2f, fwd, -40f, 45f, 30f, 45f);
            int iUaL = Add("UpperArmL", ua_l, iChest, 2.2f, la_l.position, fwd, -40f, 95f, 60f, 45f);
            // Elbows: forearm roll kept tiny (3°). A larger roll range lets Unity's joint solver give way on the
            // straightening limit under a hard shove (measured: 3 in 16 pushes bent backwards at 35°, none at 3°).
            Add("LowerArmL", la_l, iUaL, 1.8f, h_l.position, ElbowFlex(ua_l, la_l, h_l, fwd), -25f, 110f, 5f, 3f);
            int iUaR = Add("UpperArmR", ua_r, iChest, 2.2f, la_r.position, fwd, -40f, 95f, 60f, 45f);
            Add("LowerArmR", la_r, iUaR, 1.8f, h_r.position, ElbowFlex(ua_r, la_r, h_r, fwd), -25f, 110f, 5f, 3f);
            int iThL = Add("UpperLegL", th_l, iHips, 8.5f, ca_l.position, fwd, -20f, 100f, 30f, 20f);
            Add("LowerLegL", ca_l, iThL, 5f, ft_l.position, -fwd, -2f, 130f, 3f, 3f);
            int iThR = Add("UpperLegR", th_r, iHips, 8.5f, ca_r.position, fwd, -20f, 100f, 30f, 20f);
            Add("LowerLegR", ca_r, iThR, 5f, ft_r.position, -fwd, -2f, 130f, 3f, 3f);

            // Hands and feet get colliders only the ragdoll uses, so they rest on the floor instead of sinking in.
            var extraList = new List<Collider>
            {
                HandCollider(h_l, la_l), HandCollider(h_r, la_r),
                FootCollider(ft_l, B(HumanBodyBones.LeftToes), fwd), FootCollider(ft_r, B(HumanBodyBones.RightToes), fwd),
            };
            extras = extraList.Count;

            foreach (var b in list)
                foreach (var c in b.bone.GetComponents<Collider>()) c.sharedMaterial = phys;
            foreach (var c in extraList) c.sharedMaterial = phys;

            var ragdoll = root.AddComponent<ZombieRagdoll>();
            ragdoll.Configure(anim, list.ToArray(), extraList.ToArray());
            return ragdoll;
        }

        /// <summary>The way the elbow keeps bending from its rest angle.</summary>
        private static Vector3 ElbowFlex(Transform upper, Transform lower, Transform hand, Vector3 fallback)
        {
            Vector3 u = (lower.position - upper.position).normalized;
            Vector3 f = (hand.position - lower.position).normalized;
            Vector3 flex = f - u;
            flex -= Vector3.Dot(flex, f) * f;
            return flex.sqrMagnitude < 1e-4f ? fallback : flex.normalized;
        }

        /// <summary>
        /// Sets up the joint so that bending "the natural way" (the tip moving towards flexDir) is allowed
        /// from minFlex to maxFlex degrees. Unity's joints measure twist the opposite way to
        /// Quaternion.AngleAxis (measured with a test rig), hence the swapped, negated limits.
        /// </summary>
        private static void SetJoint(RagdollBone rb, Transform bone, Vector3 tip, Vector3 flexDir, float minFlex, float maxFlex, float side, float twist)
        {
            Vector3 d = (tip - bone.position).normalized;
            Vector3 f = flexDir - Vector3.Dot(flexDir, d) * d;
            if (f.sqrMagnitude < 1e-6f) throw new System.Exception("Bend direction is along the bone for " + rb.name);
            f.Normalize();
            Vector3 a = Vector3.Cross(d, f).normalized;
            Vector3 moved = Quaternion.AngleAxis(10f, a) * d;
            if (Vector3.Dot(moved - d, f) < 0f) a = -a; // positive AngleAxis turn = bending the natural way
            rb.axis = bone.InverseTransformDirection(a).normalized;
            rb.swingAxis = bone.InverseTransformDirection(f).normalized;
            rb.lowTwist = -maxFlex;
            rb.highTwist = -minFlex;
            rb.swing1 = side;
            rb.swing2 = twist;
        }

        private static Collider HandCollider(Transform hand, Transform lowerArm)
        {
            var go = new GameObject(RagdollOnlyPrefix + "Hand");
            go.layer = hand.gameObject.layer;
            go.transform.SetParent(hand, false);
            Vector3 dir = (hand.position - lowerArm.position).normalized;
            go.transform.position = hand.position + dir * 0.07f;
            var s = go.AddComponent<SphereCollider>();
            s.radius = 0.05f / Mathf.Max(0.0001f, go.transform.lossyScale.x);
            s.enabled = false;
            return s;
        }

        private static Collider FootCollider(Transform foot, Transform toes, Vector3 fwd)
        {
            var go = new GameObject(RagdollOnlyPrefix + "Foot");
            go.layer = foot.gameObject.layer;
            go.transform.SetParent(foot, false);
            Vector3 toe = toes != null ? toes.position + fwd * 0.06f : foot.position + fwd * 0.17f;
            Vector3 heel = foot.position - fwd * 0.04f;
            heel.y = toe.y = Mathf.Max(0.045f, Mathf.Min(foot.position.y, toe.y));
            go.transform.position = (heel + toe) * 0.5f;
            go.transform.rotation = Quaternion.LookRotation((toe - heel).normalized, Vector3.up);
            var c = go.AddComponent<CapsuleCollider>();
            float scale = Mathf.Max(0.0001f, go.transform.lossyScale.x);
            c.direction = 2;
            c.radius = 0.045f / scale;
            c.height = (Vector3.Distance(heel, toe) + 0.09f) / scale;
            c.enabled = false;
            return c;
        }

        // ================================================================== gore parts

        private static GorePart[] BuildParts(Animator anim, ZombieSetup z, Renderer[] whole)
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(z.parts);
            if (src == null) throw new FileNotFoundException("Body-part prefab missing: " + z.parts);
            var bonesByName = new Dictionary<string, Transform>();
            foreach (var t in anim.GetComponentsInChildren<Transform>(true))
                if (!bonesByName.ContainsKey(t.name)) bonesByName[t.name] = t;

            // The zombie's own skin material (the Runner's has the glowing eyes switched on).
            var wholeMats = whole.SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct().ToList();

            var temp = (GameObject)Object.Instantiate(src);
            temp.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                var partsRoot = new GameObject(PartsRootName);
                partsRoot.layer = anim.gameObject.layer;
                partsRoot.transform.SetParent(anim.transform, false);

                var result = new List<GorePart>();
                float worstOffset = 0f;
                foreach (var smr in temp.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (!z.shirt && smr.name.Contains("Shirt")) continue;
                    var region = RegionFor(smr.name);

                    var bones = new Transform[smr.bones.Length];
                    for (int i = 0; i < bones.Length; i++)
                    {
                        var sb = smr.bones[i];
                        if (sb == null) continue;
                        if (!bonesByName.TryGetValue(sb.name, out var mine))
                            throw new System.Exception($"{z.id}: body part {smr.name} uses bone '{sb.name}' that the zombie doesn't have");
                        bones[i] = mine;
                        // Same skeleton? Compare the rest positions relative to the hips.
                        var srcHips = temp.GetComponentInChildren<Animator>().GetBoneTransform(HumanBodyBones.Hips);
                        var myHips = anim.GetBoneTransform(HumanBodyBones.Hips);
                        float off = Vector3.Distance(srcHips.InverseTransformPoint(sb.position), myHips.InverseTransformPoint(mine.position));
                        worstOffset = Mathf.Max(worstOffset, off);
                    }

                    var go = new GameObject(smr.name);
                    go.layer = anim.gameObject.layer;
                    go.transform.SetParent(partsRoot.transform, false);
                    var r = go.AddComponent<SkinnedMeshRenderer>();
                    r.sharedMesh = smr.sharedMesh;
                    r.bones = bones;
                    r.rootBone = smr.rootBone != null && bonesByName.TryGetValue(smr.rootBone.name, out var rb) ? rb : anim.GetBoneTransform(HumanBodyBones.Hips);
                    var mats = smr.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++) mats[i] = MatchMaterial(mats[i], wholeMats);
                    r.sharedMaterials = mats;
                    r.quality = smr.quality;
                    r.updateWhenOffscreen = false;
                    var b = smr.localBounds;
                    b.Expand(1.0f); // bodies lying on the floor stay visible
                    r.localBounds = b;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                    r.enabled = false;
                    result.Add(new GorePart { renderer = r, region = region });
                }
                if (worstOffset > 0.02f)
                    throw new System.Exception($"{z.id}: body-part skeleton doesn't match the zombie ({worstOffset:F3} m apart)");
                Debug.Log($"[GoreBuilder] {z.id}: body-part skeleton matches (largest difference {worstOffset * 1000f:F1} mm).");
                return result.ToArray();
            }
            finally
            {
                Object.DestroyImmediate(temp);
            }
        }

        /// <summary>Use the zombie's own copy of a material when it has one with the same textures.</summary>
        private static Material MatchMaterial(Material m, List<Material> wholeMats)
        {
            if (m == null) return null;
            if (wholeMats.Contains(m)) return m;
            var tex = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : null;
            if (tex != null)
            {
                var same = wholeMats.FirstOrDefault(w => w.HasProperty("_BaseMap") && w.GetTexture("_BaseMap") == tex);
                if (same != null) return same;
            }
            if (m.shader != null && m.shader.name == "Standard")
            {
                var body = wholeMats.FirstOrDefault(w => w.name.Contains("Body"));
                if (body != null) return body;
            }
            return m;
        }

        public static GoreRegion RegionFor(string name)
        {
            string n = name.ToLowerInvariant().Replace("shirt_open_", "").Replace("trousers_", "").Replace("_", "");
            bool left = n.EndsWith("l"), right = n.EndsWith("r");
            string core = (left || right) ? n.Substring(0, n.Length - 1) : n;
            switch (core)
            {
                case "head": case "head01": return GoreRegion.Head;
                case "torso": case "hips": case "chest01": case "ribcage": case "pelvis": return GoreRegion.Torso;
            }
            if (n == "head01" || n == "head") return GoreRegion.Head;
            if (left || right)
            {
                switch (core)
                {
                    case "arm": return left ? GoreRegion.UpperArmL : GoreRegion.UpperArmR;
                    case "forearm": return left ? GoreRegion.ForeArmL : GoreRegion.ForeArmR;
                    case "hand": return left ? GoreRegion.HandL : GoreRegion.HandR;
                    case "leg": return left ? GoreRegion.ThighL : GoreRegion.ThighR;
                    case "knee": case "lowerleg": return left ? GoreRegion.LowerLegL : GoreRegion.LowerLegR;
                    case "foot": return left ? GoreRegion.FootL : GoreRegion.FootR;
                }
            }
            switch (n)
            {
                case "torso": case "hips": case "chest01": case "ribcage": case "pelvis": return GoreRegion.Torso;
            }
            throw new System.Exception("Don't know which body region '" + name + "' is");
        }
    }
}
