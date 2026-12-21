using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using ZombieWaves.Weapons;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Builds the M2 .50 cal emplacement: the gun from Low Poly Weapons VOL.1 on a steel pedestal mount
    /// (its cradle sits on the post, so the operator can stand right at the spade grips) behind a curved
    /// sandbag wall, with its weapon definition, and places it in the town square facing the south spawns.
    /// Gun space (GunRoot): origin on the trunnion, +X right, +Y up, +Z forward (the pack model faces -Z).
    /// </summary>
    public static class MountedGunBuilder
    {
        private const string PackPrefab = "Assets/Low Poly Weapons VOL.1/Prefabs/M2_50cal.prefab";
        private const string DefFolder = "Assets/_Project/ScriptableObjects/MountedGuns";
        public const string DefPath = DefFolder + "/WPN_M2.asset";
        public const string PrefabPath = "Assets/_Project/Prefabs/Weapons/EMP_M2.prefab";
        private const string MatFolder = "Assets/_Project/Art/Materials/Props";
        private const string ArenaPath = "Assets/_Project/Scenes/Arena01.unity";
        public const string SceneObjectName = "MountedGun_M2";
        public static readonly Vector3 ScenePosition = new Vector3(-3.5f, 0f, -16.5f);
        public const float SceneYaw = 180f; // facing south over the square

        /// <summary>Height of the pack model's base above the ground: the spade grips end up about 20 cm under a standing player's eyes, 43 cm ahead.</summary>
        public const float MountHeight = 1.02f;

        // measured on the pack model (its own space: muzzle toward -Z, shooter's right toward -X)
        private const float PinY = 0.354f, TrunnionY = 0.391f, TrunnionZ = 0.004f, PinBottomY = 0.355f;
        private const float GripX = 0.045f, GripY = 0.43f, GripZ = 0.597f;     // spade grips (round, about 2 cm across)
        private const float BoreY = 0.43f, MuzzleZ = -0.95f;

        [MenuItem("ZombieWaves/Build/M2 .50 Cal Emplacement")]
        public static void BuildAll()
        {
            BuildDefinition();
            BuildPrefab();
            Place();
            AssetDatabase.SaveAssets();
        }

        public static WeaponDefinition BuildDefinition()
        {
            Directory.CreateDirectory(DefFolder);
            var def = AssetDatabase.LoadAssetAtPath<WeaponDefinition>(DefPath);
            if (def == null)
            {
                def = ScriptableObject.CreateInstance<WeaponDefinition>();
                AssetDatabase.CreateAsset(def, DefPath);
            }
            def.weaponId = "m2_50cal"; def.displayName = "M2 .50 Cal"; def.weaponClass = WeaponClass.LMG; def.pointsCost = 0;
            def.fireMode = FireMode.FullAuto; def.roundsPerMinute = 550; def.burstCount = 3; def.pelletsPerShot = 1;
            def.damage = 220; def.headshotMultiplier = 2f; def.range = 200;
            def.falloffStart = 120; def.falloffEnd = 200; def.minDamageMultiplier = 0.8f; def.penetration = 4;
            def.magazineSize = 100; def.maxReserveAmmo = 300; def.reloadTime = 6f; def.reloadOneAtATime = false;
            // on a heavy mount: steady, little climb
            def.hipSpread = 0.9f; def.adsSpread = 0.35f; def.moveSpread = 0f;
            def.recoilUp = 0.35f; def.recoilSide = 0.2f; def.adsRecoilMultiplier = 0.7f;
            def.adsFieldOfView = 50f; def.adsTime = 0.25f; def.adsSensitivityMultiplier = 0.6f;
            def.moveSpeedMultiplier = 1f; def.equipTime = 0.5f; def.scoped = false;
            def.special = SpecialEffect.None; def.projectilePrefab = null;
            def.upgradedVersion = null; def.baseVersion = null;
            def.viewmodelPrefab = null; // the gun stays in the world; the arms reach out to it
            def.tracerColor = new Color(1f, 0.55f, 0.3f);
            EditorUtility.SetDirty(def);
            return def;
        }

        public static GameObject BuildPrefab()
        {
            var def = AssetDatabase.LoadAssetAtPath<WeaponDefinition>(DefPath) ?? BuildDefinition();
            var packAsset = AssetDatabase.LoadAssetAtPath<GameObject>(PackPrefab);
            if (packAsset == null) { Debug.LogError("[MountedGunBuilder] M2 pack prefab missing: " + PackPrefab); return null; }

            var bag = Lit("M_Sandbag", new Color(0.52f, 0.45f, 0.32f), 0.12f, 0f);
            var steel = Lit("M_MountSteel", new Color(0.17f, 0.18f, 0.17f), 0.45f, 0.75f);
            const float H = MountHeight;

            var root = new GameObject("EMP_M2");
            try
            {
                var rng = new System.Random(50);

                // ---------- curved sandbag wall in front (5 rows, staggered)
                var parapet = new GameObject("Parapet").transform;
                parapet.SetParent(root.transform, false);
                const float R = 1.05f, BagLen = 0.55f, BagH = 0.17f, BagD = 0.32f;
                for (int row = 0; row < 5; row++)
                {
                    float[] angles = row % 2 == 0 ? new[] { -60f, -30f, 0f, 30f, 60f } : new[] { -75f, -45f, -15f, 15f, 45f, 75f };
                    foreach (float a in angles)
                        Sandbag(parapet, bag, rng, a, R, BagH * 0.5f + row * BagH, BagLen, BagH, BagD);
                }
                // one collider and one navmesh hole per column of bags
                for (int i = -2; i <= 2; i++)
                {
                    float a = i * 30f;
                    var col = new GameObject($"Wall_{i + 2}");
                    col.transform.SetParent(parapet, false);
                    Vector3 radial = Quaternion.Euler(0f, a, 0f) * Vector3.forward;
                    col.transform.localPosition = radial * R;
                    col.transform.localRotation = Quaternion.LookRotation(radial, Vector3.up);
                    var box = col.AddComponent<BoxCollider>();
                    box.center = new Vector3(0f, 5 * BagH * 0.5f, 0f);
                    box.size = new Vector3(i == -2 || i == 2 ? 0.75f : 0.58f, 5 * BagH, BagD);
                    var obstacle = col.AddComponent<NavMeshObstacle>();
                    obstacle.shape = NavMeshObstacleShape.Box;
                    obstacle.center = box.center;
                    obstacle.size = box.size + new Vector3(0.05f, 0f, 0.05f);
                    obstacle.carving = true;
                }

                // ---------- steel pedestal: base plate, post up to the cradle, a ring of bags round its foot
                var pedestal = new GameObject("Pedestal").transform;
                pedestal.SetParent(root.transform, false);
                float postTop = H + PinBottomY;
                Prim(PrimitiveType.Cylinder, pedestal, "BasePlate", new Vector3(0f, 0.02f, 0f), Quaternion.identity, new Vector3(0.5f, 0.02f, 0.5f), steel);
                Prim(PrimitiveType.Cylinder, pedestal, "Post", new Vector3(0f, postTop * 0.5f, 0f), Quaternion.identity, new Vector3(0.1f, postTop * 0.5f, 0.1f), steel);
                Prim(PrimitiveType.Cylinder, pedestal, "Collar", new Vector3(0f, postTop - 0.03f, 0f), Quaternion.identity, new Vector3(0.14f, 0.03f, 0.14f), steel);
                Prim(PrimitiveType.Cylinder, pedestal, "Brace", new Vector3(0f, 0.45f, 0f), Quaternion.identity, new Vector3(0.16f, 0.05f, 0.16f), steel);
                for (int row = 0; row < 2; row++)
                    for (int k = 0; k < 6; k++)
                        Sandbag(pedestal, bag, rng, k * 60f + row * 30f, 0.38f, BagH * 0.5f + row * BagH, 0.42f, BagH, 0.26f);
                var postCol = pedestal.gameObject.AddComponent<CapsuleCollider>();
                postCol.center = new Vector3(0f, postTop * 0.5f, 0f); postCol.radius = 0.07f; postCol.height = postTop;
                var footCol = pedestal.gameObject.AddComponent<BoxCollider>();
                footCol.center = new Vector3(0f, BagH, 0f); footCol.size = new Vector3(0.95f, 2 * BagH, 0.95f);
                var footHole = pedestal.gameObject.AddComponent<NavMeshObstacle>();
                footHole.shape = NavMeshObstacleShape.Capsule;
                footHole.center = new Vector3(0f, 0.5f, 0f); footHole.radius = 0.55f; footHole.height = 1f;
                footHole.carving = true;

                // ---------- the gun: the pack model turned to face +Z, its cradle and gun on our own pivots
                var pack = (GameObject)PrefabUtility.InstantiatePrefab(packAsset);
                PrefabUtility.UnpackPrefabInstance(pack, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                pack.transform.SetParent(root.transform, false);
                pack.transform.localPosition = new Vector3(0f, H, 0f);
                pack.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                var junk = pack.transform.Find("CINEMA_4D_Editor");
                if (junk != null) Object.DestroyImmediate(junk.gameObject);
                Transform tripod = pack.transform.Find("M2");
                Transform cradle = tripod.Find("1");
                Transform gun = cradle.Find("Gun");

                var yaw = new GameObject("YawPivot").transform;
                yaw.SetParent(root.transform, false);
                yaw.localPosition = root.transform.InverseTransformPoint(cradle.position);
                var pitch = new GameObject("PitchPivot").transform;
                pitch.SetParent(yaw, false);
                pitch.localPosition = yaw.InverseTransformPoint(gun.position);
                var gunRoot = new GameObject("GunRoot").transform;
                gunRoot.SetParent(pitch, false);
                cradle.SetParent(yaw, true);
                gun.SetParent(gunRoot, true);
                Object.DestroyImmediate(pack); // the pedestal replaces the low tripod (its legs would be in the operator's way)
                var gunMat = LowPolyWeaponsBuilder.Material(); // the pack's textures on a URP material, as for the other guns
                foreach (var t in new[] { cradle, gun })
                {
                    foreach (var c in t.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
                    foreach (var r in t.GetComponentsInChildren<MeshRenderer>(true)) r.sharedMaterial = gunMat;
                }

                // muzzle and flash
                var muzzle = new GameObject("Muzzle").transform;
                muzzle.SetParent(gunRoot, false);
                muzzle.localPosition = G(new Vector3(0f, BoreY, MuzzleZ - 0.01f));
                GameObject flash = null;
                var m249 = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Weapons/VM_M249.prefab");
                var srcFlash = m249 != null ? m249.transform.Find("Muzzle/MuzzleFlash") : null;
                if (srcFlash != null)
                {
                    flash = Object.Instantiate(srcFlash.gameObject, muzzle, false);
                    flash.name = "MuzzleFlash";
                    flash.transform.localPosition = Vector3.zero;
                    flash.transform.localRotation = Quaternion.identity;
                    flash.transform.localScale = Vector3.one * 1.6f;
                    foreach (var t in flash.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 0;
                    foreach (var l in flash.GetComponentsInChildren<Light>(true)) l.range *= 1.5f;
                    flash.SetActive(false);
                }
                else Debug.LogWarning("[MountedGunBuilder] no muzzle flash found on VM_M249");

                // working parts and hands
                var partsGo = new GameObject("Parts");
                partsGo.transform.SetParent(gunRoot, false);
                var parts = partsGo.AddComponent<GunAnimator>();
                Transform boltT = gun.Find("Bolt"), magT = gun.Find("Magazin"), coverT = gun.Find("Slide"), triggerT = gun.Find("Trigger");
                var so = new SerializedObject(parts);
                so.FindProperty("bolt").objectReferenceValue = boltT;
                so.FindProperty("magazine").objectReferenceValue = magT;
                so.FindProperty("trigger").objectReferenceValue = triggerT;
                so.FindProperty("feedCover").objectReferenceValue = coverT;
                so.FindProperty("boltTravel").floatValue = 0.11f;          // the retracting slide handle comes well back
                so.FindProperty("cyclesOnShot").boolValue = false;         // it stays forward while firing
                so.FindProperty("locksWhenEmpty").boolValue = false;
                so.FindProperty("magazineDirection").vector3Value = magT.localRotation * Vector3.down;
                so.FindProperty("magazineDrop").floatValue = 0.22f;
                so.FindProperty("hideMagazineWhenEmpty").boolValue = false;
                so.FindProperty("triggerTravel").floatValue = -0.004f;     // the thumbs push the butterfly trigger forward
                so.FindProperty("feedCoverAngle").floatValue = -70f;       // the top cover is hinged at the front and lifts at the back
                so.FindProperty("reloadStyle").enumValueIndex = (int)ReloadStyle.BeltAndCover;
                so.FindProperty("chargeHand").enumValueIndex = (int)Side.Right;
                so.FindProperty("chargePulls").intValue = 2;               // pulled back and let go twice to chamber the first round

                // hands round the spade grips, palms facing each other, fingers round the front, thumbs up on the trigger
                Vector3 rightGrip = G(new Vector3(-GripX, GripY, GripZ)), leftGrip = G(new Vector3(GripX, GripY, GripZ));
                SetPose(so, "rightGrip", LowPolyWeaponsBuilder.Palm(rightGrip + new Vector3(0.016f, 0f, -0.01f), new Vector3(-0.3f, 0f, 1f), new Vector3(-1f, 0f, 0.3f)));
                so.FindProperty("rightShape").enumValueIndex = (int)HandShape.Wrap;
                SetPose(so, "leftSupport", LowPolyWeaponsBuilder.Palm(leftGrip + new Vector3(-0.016f, 0f, -0.01f), new Vector3(0.3f, 0f, 1f), new Vector3(1f, 0f, 0.3f)));
                so.FindProperty("leftShape").enumValueIndex = (int)HandShape.Wrap;

                var mb = BoundsIn(gunRoot, magT);
                SetPose(so, "magazineHand", LowPolyWeaponsBuilder.Palm(new Vector3(mb.min.x - 0.005f, mb.center.y + mb.extents.y * 0.3f, mb.center.z - mb.extents.z * 0.4f), new Vector3(0f, -0.15f, 1f), Vector3.right)); // palm on the can's left side, toward the operator
                so.FindProperty("pouch").vector3Value = new Vector3(-0.3f, -0.36f, -0.7f); // fresh cans at the operator's left hip
                var bb = BoundsIn(gunRoot, boltT);
                SetPose(so, "boltHand", LowPolyWeaponsBuilder.Palm(new Vector3(bb.max.x + 0.014f, bb.center.y + 0.002f, bb.center.z + 0.012f), new Vector3(-0.15f, 0.35f, 1f), new Vector3(-1f, 0f, -0.25f)));
                var cb = BoundsIn(gunRoot, coverT);
                // palm on the cover a third of the way back from its front hinge: it swings the cover up and pushes it shut
                // without the arm rising in front of the eyes (the cover stands nearly upright when open)
                SetPose(so, "coverHand", LowPolyWeaponsBuilder.Palm(new Vector3(cb.center.x - 0.01f, cb.max.y + 0.006f, cb.max.z - cb.size.z * 0.35f), Vector3.forward, Vector3.down));
                // the gun stays in the world: no viewmodel moves
                so.FindProperty("reloadOffset").vector3Value = Vector3.zero;
                so.FindProperty("reloadEuler").vector3Value = Vector3.zero;
                so.FindProperty("presentOffset").vector3Value = Vector3.zero;
                so.FindProperty("presentEuler").vector3Value = Vector3.zero;
                so.ApplyModifiedPropertiesWithoutUndo();

                // spare ammo cans on the ground inside the wall
                for (int i = 0; i < 3; i++)
                {
                    var can = Object.Instantiate(magT.gameObject, root.transform, true);
                    can.name = "SpareCan_" + i;
                    for (int c = can.transform.childCount - 1; c >= 0; c--) Object.DestroyImmediate(can.transform.GetChild(c).gameObject);
                    var r = can.GetComponent<Renderer>().bounds;
                    float lift = can.transform.position.y - r.min.y;
                    can.transform.position = root.transform.TransformPoint(new Vector3(-0.62f + 0.11f * i, 0f, 0.5f + 0.05f * i)) + Vector3.up * lift;
                    can.transform.rotation = Quaternion.Euler(0f, 75f + 8f * i, 0f) * can.transform.rotation;
                }

                // where the player stands to use it
                var zone = new GameObject("InteractZone");
                zone.layer = ProjectLayers.Layer("Interactable");
                zone.transform.SetParent(root.transform, false);
                zone.transform.localPosition = new Vector3(0f, 1.1f, -0.45f);
                var trigger = zone.AddComponent<BoxCollider>();
                trigger.isTrigger = true;
                trigger.size = new Vector3(1.6f, 1.4f, 1.6f);

                var mounted = root.AddComponent<MountedGun>();
                var mso = new SerializedObject(mounted);
                mso.FindProperty("definition").objectReferenceValue = def;
                mso.FindProperty("yawPivot").objectReferenceValue = yaw;
                mso.FindProperty("pitchPivot").objectReferenceValue = pitch;
                mso.FindProperty("gunRoot").objectReferenceValue = gunRoot;
                mso.FindProperty("muzzle").objectReferenceValue = muzzle;
                mso.FindProperty("muzzleFlash").objectReferenceValue = flash;
                mso.FindProperty("parts").objectReferenceValue = parts;
                mso.ApplyModifiedPropertiesWithoutUndo();

                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                    if (flash == null || !r.transform.IsChildOf(flash.transform)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;

                var saved = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                Debug.Log($"[MountedGunBuilder] saved {PrefabPath}: grips R {rightGrip:F3} L {leftGrip:F3}, can {mb.center:F3}, handle {bb.center:F3}, cover {cb.center:F3}");
                return saved;
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>Puts the emplacement in Arena01 (opened additively if needed) and saves the scene.</summary>
        public static void Place()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null) { Debug.LogError("[MountedGunBuilder] build the prefab first"); return; }
            Scene arena = SceneManager.GetSceneByPath(ArenaPath);
            if (!arena.IsValid() || !arena.isLoaded) arena = EditorSceneManager.OpenScene(ArenaPath, OpenSceneMode.Additive);
            foreach (var r in arena.GetRootGameObjects())
                if (r.name == SceneObjectName) Object.DestroyImmediate(r);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, arena);
            go.name = SceneObjectName;
            go.transform.SetPositionAndRotation(ScenePosition, Quaternion.Euler(0f, SceneYaw, 0f));
            EditorSceneManager.MarkSceneDirty(arena);
            EditorSceneManager.SaveScene(arena);
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Pack-model point to gun space (turned round, origin on the trunnion).</summary>
        private static Vector3 G(Vector3 pack) => new Vector3(-pack.x, pack.y - TrunnionY, -(pack.z - TrunnionZ));

        private static Bounds BoundsIn(Transform space, Transform part)
        {
            var r = part.GetComponent<Renderer>();
            var wb = r.bounds;
            var b = new Bounds(space.InverseTransformPoint(wb.center), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                Vector3 c = wb.center + Vector3.Scale(wb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                b.Encapsulate(space.InverseTransformPoint(c));
            }
            return b;
        }

        private static void SetPose(SerializedObject so, string field, Pose p)
        {
            so.FindProperty(field + ".position").vector3Value = p.position;
            so.FindProperty(field + ".rotation").quaternionValue = p.rotation;
        }

        /// <summary>A filled sack lying along the ring at angle a (degrees from the front), radius r.</summary>
        private static void Sandbag(Transform parent, Material mat, System.Random rng, float a, float r, float y, float len, float h, float d)
        {
            float J(float s) => ((float)rng.NextDouble() * 2f - 1f) * s;
            Vector3 radial = Quaternion.Euler(0f, a, 0f) * Vector3.forward;
            var rot = Quaternion.LookRotation(radial, Vector3.up) * Quaternion.Euler(J(3f), J(4f), 90f + J(3f));
            Prim(PrimitiveType.Capsule, parent, "Sandbag", radial * (r + J(0.015f)) + Vector3.up * y, rot,
                 new Vector3(h * (1f + J(0.06f)), len * 0.5f * (1f + J(0.05f)), d * (1f + J(0.05f))), mat);
        }

        private static GameObject Prim(PrimitiveType type, Transform parent, string name, Vector3 pos, Quaternion rot, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        private static Material Lit(string name, Color color, float smoothness, float metallic)
        {
            Directory.CreateDirectory(MatFolder);
            string path = $"{MatFolder}/{name}.mat";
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
}
