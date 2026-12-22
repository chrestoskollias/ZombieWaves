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
            // hands
            public ReloadStyle reload = ReloadStyle.Magazine;
            public bool pistolHold;            // two-handed pistol grip: the left hand cups the right
            public bool magInGrip;             // the magazine goes up the grip: the left palm takes it by its base
            public float supportZ = 0.2f;      // left hand under the gun this far ahead of the trigger (root space)
            public float shellPortZ = 0.05f;   // shotgun loading port, ahead of the trigger
            // reload pose: the gun is canted over (roll) and turned in (yaw) with the muzzle level, so the support hand
            // on the fore-end doesn't rise into the middle of the view
            public Vector3 reloadEuler = new Vector3(0f, -20f, -30f);
            // where the reloaded part goes in view (camera space); zero: by style. Each gun's is set so that no part of
            // either hand comes within a fifth of the screen height of the crosshair at any point of its reloads
            public Vector3 reloadView;
            // how much further the gun drops once the magazine is in, while the left hand works the bolt / charging
            // handle and goes back to the fore-end (camera space): the magazine change itself stays well in view
            public Vector3 reloadLate;
            public Vector3 magDir;             // which way the magazine comes out (pack space); zero: down along it
            public bool hideMagWhenEmpty;      // the RPG's rocket is gone once fired
            public float gripX = float.NaN;    // pack x of the grips and the underside when the sights are off to one side (RPG-7)
            public Vector2 rearGrip = new Vector2(float.NaN, 0f); // pack (y, z) of a second pistol grip behind the trigger: the left hand holds it
            public Vector3 tubeSteady = new Vector3(float.NaN, 0f, 0f); // pack point on a launcher's tube near the muzzle (centre y, z, radius): the right hand holds it while loading
        }

        public static readonly Spec[] Specs =
        {
            new Spec { prefab = "VM_M1911", pack = "M1911", kind = SightKind.Notch,
                       frontY = 0.043f, frontZ = -0.135f, rearY = 0.043f, rearZ = 0.047f, rearHalf = 0.002f,
                       eyeRelief = 0.26f, gripDown = 0.05f, gripBack = 0.03f,
                       bolt = "M1911/Slide", magazine = "M1911/Magazin", trigger = "M1911/Trigger",
                       locksEmpty = true, boltTravel = 0.03f, cycleTime = 0.08f, magDrop = 0.17f,
                       pistolHold = true, magInGrip = true,
                       reloadEuler = new Vector3(-5f, -15f, -25f), reloadView = new Vector3(0.06f, -0.23f, 0.4f) },
            new Spec { prefab = "VM_Uzi", pack = "Uzi", kind = SightKind.Notch,
                       frontY = 0.062f, frontZ = -0.133f, rearY = 0.062f, rearZ = 0.12f, rearHalf = 0.0015f,
                       eyeRelief = 0.2f, gripDown = 0.05f, gripBack = 0.03f,
                       bolt = "Bolt", cycles = false, boltTravel = 0.05f, magazine = "Magazin", magDrop = 0.2f,
                       magInGrip = true, supportZ = 0.1f, reloadView = new Vector3(0.08f, -0.23f, 0.4f), reloadLate = new Vector3(0.02f, -0.02f, 0f) },
            new Spec { prefab = "VM_Benelli", pack = "Bennelli_M4", kind = SightKind.Peep,
                       frontY = 0.029f, frontZ = -0.43f, rearY = 0.0295f, rearZ = 0.12f, rearHalf = 0.0025f,
                       bolt = "Pump", boltTravel = 0.085f, cycleDelay = 0.12f, cycleTime = 0.42f,
                       reload = ReloadStyle.Shells, supportZ = 0.27f, shellPortZ = 0.06f,
                       reloadEuler = new Vector3(5f, -15f, -65f), reloadView = new Vector3(0.063f, -0.15f, 0.42f) },
            new Spec { prefab = "VM_M4", pack = "M4_8", kind = SightKind.Peep,
                       frontY = 0.098f, frontZ = -0.205f, rearY = 0.110f, rearZ = 0.112f, rearHalf = 0.0012f,
                       bolt = "Bolt", cycles = false, boltTravel = 0.06f, magazine = "Mag", magDrop = 0.22f,
                       reloadLate = new Vector3(0.04f, -0.04f, 0f) },
            new Spec { prefab = "VM_M249", pack = "M249", kind = SightKind.Peep,
                       frontY = 0.106f, frontZ = -0.24f, rearY = 0.1075f, rearZ = 0.19f, rearHalf = 0.0015f, boreX = 0.0207f,
                       bolt = "Bolt", cycles = false, boltTravel = 0.06f, magazine = "Magazin", magDrop = 0.2f, feedCover = "Slide",
                       reload = ReloadStyle.BoxAndCover, supportZ = 0.24f,
                       reloadEuler = new Vector3(-8f, -18f, -12f), reloadView = new Vector3(0.09f, -0.2f, 0.38f) },
            new Spec { prefab = "VM_AK74", pack = "AK74", kind = SightKind.Notch,
                       frontY = 0.043f, frontZ = -0.412f, rearY = 0.043f, rearZ = -0.10f, rearHalf = 0.0012f,
                       bolt = "Bolt", boltTravel = 0.07f, cycleTime = 0.075f, magazine = "Mag", magDrop = 0.22f,
                       reloadLate = new Vector3(0.01f, -0.015f, 0f) },
            new Spec { prefab = "VM_M107", pack = "M107", kind = SightKind.Scope,
                       frontY = 0.0995f, frontZ = -0.196f, rearY = 0.0995f, rearZ = 0.096f, rearHalf = 0.019f,
                       eyeRelief = 0.09f, scope = "TAN_LR_Scope_01", scopePos = new Vector3(0f, 0.0995f, -0.05f),
                       bolt = "Bolt", cycles = false, boltTravel = 0.05f, magazine = "Magazin", magDrop = 0.22f, supportZ = 0.3f,
                       reloadLate = new Vector3(0.03f, -0.03f, 0f) },
            // RPG-7: the sights sit on the left of the tube, so the tube is built off to the right of the line of sight
            // (the cheek rests against it); the rocket goes in at the muzzle
            // (a notched leaf behind a hooded post); the trigger grip is the front one and the left hand holds the rear grip
            new Spec { prefab = "VM_RPG7", pack = "RPG7", kind = SightKind.Notch, boreX = 0.038f, gripX = 0f,
                       frontY = 0.084f, frontZ = -0.319f, rearY = 0.087f, rearZ = 0.018f, rearHalf = 0.003f, eyeRelief = 0.25f,
                       magazine = "Rocket", cycles = false, magDir = Vector3.back, hideMagWhenEmpty = true,
                       reload = ReloadStyle.Rocket, rearGrip = new Vector2(-0.085f, 0.072f), tubeSteady = new Vector3(0f, -0.29f, 0.03f), magDrop = 0.2f,
                       // stood upright in front of you, leaning back and to the left, muzzle just above the bottom of the view,
                       // left of the middle so the rocket going in stays clear of the crosshair
                       reloadEuler = new Vector3(-100f, 30f, 0f), reloadView = new Vector3(-0.1f, -0.13f, 0.33f) },
        };

        /// <summary>What the builder worked out for one gun (root space: +Z forward, origin at the trigger).</summary>
        public struct Result
        {
            public GameObject prefab;
            public float sightY;     // sight line height
            public float rearZ;      // where the rear sight is along the gun
            public float eyeRelief;  // eye to rear sight when aiming
            public bool shouldered;  // a launcher rides on the shoulder even when not aiming
            public Vector3 AdsOffset => new Vector3(0f, -sightY, eyeRelief - rearZ);
            // hip: lower than aiming and to the right, the stock off the cheek, with both hands in view
            // (no further out than 30 cm: short guns with a long eye relief would otherwise float away from the hands)
            // the gun sits in the lower right of the view, so neither it nor the hands cover the crosshair
            public Vector3 HipOffset(float right = 0.14f, float maxZ = 0.24f, float drop = 0.105f) => new Vector3(right, -sightY - drop, Mathf.Min(maxZ, eyeRelief - rearZ + 0.035f));
            /// <summary>Hip pose by class: a pistol is held out further, at arm's length.</summary>
            public Vector3 HipFor(bool pistol) => shouldered ? AdsOffset + new Vector3(0.1f, -0.07f, -0.05f)
                                                : pistol ? HipOffset(0.1f, 0.3f, 0.095f) : HipOffset(0.12f, 0.24f, 0.1f);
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
                float gx = float.IsNaN(s.gripX) ? s.boreX : s.gripX;
                grip.localPosition = F(new Vector3(gx, trig.y - s.gripDown, trig.z + s.gripBack));
                Vector3? rearGrip = float.IsNaN(s.rearGrip.x) ? (Vector3?)null : F(new Vector3(gx, s.rearGrip.x, s.rearGrip.y));
                Vector3? steady = float.IsNaN(s.tubeSteady.x) ? (Vector3?)null
                                : F(new Vector3(gx, s.tubeSteady.x, s.tubeSteady.y)) + new Vector3(s.tubeSteady.z + 0.012f, 0f, 0f); // palm on the tube's right side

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
                so.FindProperty("magazineDirection").vector3Value = magT != null ? magT.localRotation * (s.magDir != Vector3.zero ? s.magDir : Vector3.down) : Vector3.down;
                so.FindProperty("hideMagazineWhenEmpty").boolValue = s.hideMagWhenEmpty;
                bool shouldered = s.reload == ReloadStyle.Rocket;
                var hip = new Result { sightY = sightY, rearZ = rear.z, eyeRelief = eye, shouldered = shouldered }.HipFor(s.pistolHold);
                Hands(so, s, root.transform, pack, grip.localPosition, boltT, magT, Find(pack.transform, s.feedCover), hip, rearGrip, steady);
                so.ApplyModifiedPropertiesWithoutUndo();

                string path = $"{VmFolder}/{s.prefab}.prefab";
                var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
                return new Result { prefab = prefab, sightY = sightY, rearZ = rear.z, eyeRelief = eye, shouldered = shouldered };
            }
            finally { Object.DestroyImmediate(root); }
        }

        // ------------------------------------------------------------------ hands

        /// <summary>A palm frame: forward along the fingers, up out of the palm (gun space).</summary>
        public static Pose Palm(Vector3 pos, Vector3 fingers, Vector3 palmFacing) => new Pose(pos, Quaternion.LookRotation(fingers.normalized, palmFacing.normalized));

        private static void SetPose(SerializedObject so, string field, Pose p)
        {
            so.FindProperty(field + ".position").vector3Value = p.position;
            so.FindProperty(field + ".rotation").quaternionValue = p.rotation;
        }

        private static Bounds PartBounds(Transform part)
        {
            var rs = part.GetComponentsInChildren<Renderer>(true);
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        /// <summary>
        /// Where the hands go on this gun, worked out from its parts (root space: +X right, +Y up, +Z forward, origin at the trigger):
        /// right palm on the pistol grip; left palm under the fore-end (measured with a ray up from below), or cupping
        /// the right hand on a pistol; on the side of the magazine (or under its base when it goes up the grip);
        /// on the charging handle / slide; on the feed cover; and for the shotgun the loading port.
        /// </summary>
        public static void Hands(SerializedObject so, Spec s, Transform root, GameObject pack, Vector3 grip, Transform boltT, Transform magT, Transform coverT, Vector3 hip, Vector3? rearGrip = null, Vector3? tubeSteady = null)
        {
            if (tubeSteady.HasValue) // right hand round the tube under the muzzle, fingers round its far side
                SetPose(so, "boltHand", Palm(tubeSteady.Value, new Vector3(-0.3f, -1f, 0.1f), new Vector3(-1f, 0f, 0f)));
            Vector3 focus = grip; // the part the reload works on, brought into view
            so.FindProperty("reloadStyle").enumValueIndex = (int)s.reload;
            so.FindProperty("chargeHand").enumValueIndex = (int)Side.Left;
            so.FindProperty("chargePulls").intValue = 1;
            // right hand: palm on the right side of the grip, fingers round the front, index finger on the trigger
            SetPose(so, "rightGrip", Palm(grip + new Vector3(0.021f, 0.004f, -0.012f), new Vector3(-0.25f, 0.2f, 1f), new Vector3(-1f, 0f, 0.15f)));
            so.FindProperty("rightShape").enumValueIndex = (int)HandShape.Grip;

            if (rearGrip.HasValue)
            {
                // the left hand holds the rear grip like the right holds the front one (mirrored)
                SetPose(so, "leftSupport", Palm(rearGrip.Value + new Vector3(-0.021f, 0.004f, -0.012f), new Vector3(0.25f, 0.2f, 1f), new Vector3(1f, 0f, 0.15f)));
                so.FindProperty("leftShape").enumValueIndex = (int)HandShape.Grip;
            }
            else if (s.pistolHold)
            {
                // left palm fills the left side of the grip, fingers over the right hand's fingers
                SetPose(so, "leftSupport", Palm(grip + new Vector3(-0.024f, -0.008f, 0.004f), new Vector3(0.3f, -0.45f, 0.85f), new Vector3(1f, 0f, 0f)));
                so.FindProperty("leftShape").enumValueIndex = (int)HandShape.Wrap;
            }
            else
            {
                // no further out than the left arm reaches (shoulder about 20 cm below and 12 cm behind the eye)
                // and never back onto the magazine: the hand stays on the handguard, ahead of the magazine well
                float supportZ = s.supportZ;
                float minZ = magT != null && !s.magInGrip ? Mathf.Max(0.08f, PartBounds(magT).max.z + 0.035f) : 0.08f;
                var shoulder = new Vector3(-0.177f, -0.2f, -0.12f);
                while (supportZ > minZ && Vector3.Distance(shoulder, hip + new Vector3(0f, -0.03f, supportZ)) > 0.55f) supportZ -= 0.01f;
                float bottom = SurfaceBelow(pack, new Vector3(0f, 0f, supportZ));
                // palm cradling the underside from the left, thumb along the left side, fingers round the right side:
                // the fingers point mostly across and forward so the tips end at the top edge of the right side, not over the top
                SetPose(so, "leftSupport", Palm(new Vector3(-0.008f, bottom - 0.006f, supportZ), new Vector3(0.85f, 0.08f, 0.52f), new Vector3(0.22f, 1f, 0f)));
                if (supportZ < s.supportZ - 0.001f) Debug.Log($"[LowPolyWeaponsBuilder] {s.prefab}: support hand brought back to z {supportZ:F2} to stay in reach");
                so.FindProperty("leftShape").enumValueIndex = (int)HandShape.Cradle;
            }

            if (magT != null)
            {
                var mb = PartBounds(magT);
                Pose onMag = s.reload == ReloadStyle.Rocket
                    ? Palm(new Vector3(SideOf(pack, new Vector3(mb.min.x - 0.05f, mb.center.y, mb.max.z - 0.29f)) - 0.004f, mb.center.y, mb.max.z - 0.29f),
                           new Vector3(0.15f, 0.5f, 0.85f), Vector3.right) // palm on the left of the rocket, just behind the warhead's widest part
                    : s.magInGrip
                    ? Palm(new Vector3(mb.center.x, mb.min.y - 0.006f, mb.center.z), new Vector3(0.15f, 0f, 1f), Vector3.up) // palm under the base
                    : Palm(new Vector3(mb.min.x - 0.005f, mb.center.y - mb.extents.y * 0.25f, mb.center.z), new Vector3(0f, -0.15f, 1f), Vector3.right); // palm on its left side
                SetPose(so, "magazineHand", onMag);
                focus = s.reload == ReloadStyle.Rocket ? new Vector3(mb.center.x, mb.center.y, mb.max.z - 0.375f) // the muzzle it goes in at
                      : s.magInGrip ? new Vector3(mb.center.x, mb.min.y, mb.center.z) : new Vector3(mb.center.x, mb.max.y, mb.center.z);
                so.FindProperty("pouch").vector3Value = new Vector3(-0.16f, -0.42f, 0.02f);
            }
            if (boltT != null)
            {
                var bb = PartBounds(boltT);
                Pose onBolt;
                if (s.pistolHold) // overhand on the slide's rear serrations
                    onBolt = Palm(new Vector3(bb.center.x, bb.max.y + 0.006f, bb.min.z + 0.022f), new Vector3(1f, -0.2f, 0f), Vector3.down);
                else if (bb.center.x > 0.012f) // handle on the right: the right hand lets go of the grip and racks it
                {
                    onBolt = Palm(new Vector3(bb.max.x + 0.014f, bb.center.y + 0.002f, bb.center.z + 0.012f), new Vector3(-0.15f, 0.35f, 1f), new Vector3(-1f, 0f, -0.25f));
                    so.FindProperty("chargeHand").enumValueIndex = (int)Side.Right;
                }
                else if (s.reload == ReloadStyle.Shells) // pump: the left hand stays on it
                    onBolt = Palm(new Vector3(0f, bb.min.y - 0.004f, bb.center.z), new Vector3(0.9f, 0.25f, 0.35f), Vector3.up);
                else if (!s.magInGrip && magT != null) // T-handle at the back of a rifle: on empty the palm hits the bolt catch instead
                {
                    var mb = PartBounds(magT);
                    onBolt = Palm(new Vector3(mb.min.x - 0.012f, mb.max.y + 0.01f, mb.max.z + 0.005f), new Vector3(0.1f, 0.5f, 1f), new Vector3(1f, 0f, -0.1f));
                    so.FindProperty("chargePulls").intValue = 0;
                }
                else // on top (cocking knob): fingers hooked over it from behind
                    onBolt = Palm(new Vector3(bb.center.x, bb.max.y + 0.01f, bb.min.z - 0.008f), new Vector3(0f, -0.6f, 0.8f), new Vector3(0f, -0.8f, -0.6f));
                SetPose(so, "boltHand", onBolt);
            }
            if (coverT != null)
            {
                var cb = PartBounds(coverT);
                SetPose(so, "coverHand", Palm(new Vector3(cb.center.x, cb.max.y + 0.006f, cb.min.z + 0.03f), Vector3.forward, Vector3.down));
                focus = Vector3.Lerp(focus, cb.center, 0.5f);
            }
            if (s.reload == ReloadStyle.Shells)
            {
                float bottom = SurfaceBelow(pack, new Vector3(0f, 0f, s.shellPortZ));
                // shell nose-forward under the port, tilted up into it; the thumb pushes it home
                var port = new Pose(new Vector3(0f, bottom - 0.012f, s.shellPortZ - 0.03f), Quaternion.Euler(-20f, 0f, 0f));
                SetPose(so, "shellAtPort", port);
                focus = port.position;
                SetPose(so, "shellHand", Palm(port.position + port.rotation * new Vector3(0f, -0.022f, -0.035f), port.rotation * new Vector3(0f, 0.35f, 1f), port.rotation * Vector3.up));
                so.FindProperty("pouch").vector3Value = new Vector3(-0.14f, -0.4f, 0f);
                so.FindProperty("shell").objectReferenceValue = Shell(root);
            }
            // the reload pose turns the gun (reloadEuler) and moves it so the worked-on part sits low and just right of
            // the middle of the view, where the hands' work can be seen
            // a pistol is worked lower down, so the arm racking the slide passes under the line of sight
            // a gun with the magazine in the grip, and the M249's high feed cover, are worked lower and further out
            // (always below and right of the crosshair: the hands work in the lower right quarter, never over the aim point)
            Vector3 view = s.reloadView != Vector3.zero ? s.reloadView
                         : s.magInGrip ? new Vector3(0.05f, -0.2f, 0.4f)
                         : s.reload == ReloadStyle.BoxAndCover ? new Vector3(0.07f, -0.17f, 0.46f)
                         : new Vector3(0.06f, -0.14f, 0.42f);
            Vector3 reloadOffset = view - (hip + Quaternion.Euler(s.reloadEuler) * focus);
            so.FindProperty("reloadOffset").vector3Value = reloadOffset;
            so.FindProperty("reloadEuler").vector3Value = s.reloadEuler;
            so.FindProperty("reloadLateOffset").vector3Value = s.reloadLate;
            // the gun is tipped toward the left hand while it works a feed cover or charging handle; the M249's cover is
            // high on the gun, so it is tipped less and dropped lower, keeping the hand on it clear of the crosshair
            bool highCover = s.reload == ReloadStyle.BoxAndCover;
            so.FindProperty("presentOffset").vector3Value = highCover ? new Vector3(0.01f, -0.12f, -0.02f) : new Vector3(-0.03f, -0.06f, 0.02f);
            so.FindProperty("presentEuler").vector3Value = highCover ? new Vector3(5f, 10f, 15f) : new Vector3(5f, 15f, 35f);
            // the launcher is turned right round while loading: put the rocket bag at the left hip in camera terms
            // (the pouch is in gun space), below the view
            if (s.reload == ReloadStyle.Rocket)
                so.FindProperty("pouch").vector3Value = Quaternion.Inverse(Quaternion.Euler(s.reloadEuler)) * (new Vector3(-0.22f, -0.5f, 0.08f) - (hip + reloadOffset));
        }

        /// <summary>x of the gun's left surface at a point (root space), found with a ray from the left.</summary>
        public static float SideOf(GameObject pack, Vector3 from)
        {
            var temp = new List<MeshCollider>();
            foreach (var mf in pack.GetComponentsInChildren<MeshFilter>(true))
            {
                var mc = mf.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = mf.sharedMesh;
                temp.Add(mc);
            }
            var root = pack.transform.parent;
            var keep = root.position;
            Vector3 o = new Vector3(0f, -500f, 0f);
            root.position = o;
            Physics.SyncTransforms();
            try
            {
                float best = float.MaxValue, x = from.x + 0.05f;
                foreach (var h in Physics.RaycastAll(o + from, Vector3.right, 0.2f))
                    if (temp.Contains(h.collider as MeshCollider) && h.distance < best) { best = h.distance; x = h.point.x - o.x; }
                if (best == float.MaxValue) Debug.LogWarning($"[LowPolyWeaponsBuilder] {root.name}: nothing to the right of {from}");
                return x;
            }
            finally
            {
                root.position = keep;
                foreach (var mc in temp) Object.DestroyImmediate(mc);
                Physics.SyncTransforms();
            }
        }

        /// <summary>Height of the gun's underside at a point (root space), found with a ray up from below.</summary>
        public static float SurfaceBelow(GameObject pack, Vector3 at)
        {
            var temp = new List<MeshCollider>();
            foreach (var mf in pack.GetComponentsInChildren<MeshFilter>(true))
            {
                var mc = mf.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = mf.sharedMesh;
                temp.Add(mc);
            }
            var root = pack.transform.parent;
            var keep = root.position;
            Vector3 o = new Vector3(0f, -500f, 0f);
            root.position = o;
            Physics.SyncTransforms();
            try
            {
                float best = float.MaxValue, y = at.y - 0.03f;
                foreach (var h in Physics.RaycastAll(o + new Vector3(at.x, at.y - 0.4f, at.z), Vector3.up, 0.5f))
                    if (temp.Contains(h.collider as MeshCollider) && h.distance < best) { best = h.distance; y = h.point.y - o.y; }
                if (best == float.MaxValue) Debug.LogWarning($"[LowPolyWeaponsBuilder] {pack.transform.parent.name}: nothing under the gun at z {at.z:F2}");
                return y;
            }
            finally
            {
                root.position = keep;
                foreach (var mc in temp) Object.DestroyImmediate(mc);
                Physics.SyncTransforms();
            }
        }

        public const string RocketPrefabPath = VmFolder + "/PRJ_RPG7_Rocket.prefab";

        /// <summary>
        /// The flying RPG-7 rocket: the pack's own rocket model (warhead forward along +Z), a smoke trail from its
        /// tail, the motor's flame and light. RocketProjectile flies it.
        /// </summary>
        public static GameObject BuildRocketPrefab()
        {
            var packPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{PackFolder}/Prefabs/RPG7.prefab");
            if (packPrefab == null) throw new FileNotFoundException("Low Poly Weapons VOL.1 is missing RPG7");
            var source = packPrefab.transform.Find("Rocket");
            if (source == null) throw new System.Exception("RPG7 has no Rocket part");
            var cfgGuid = AssetDatabase.FindAssets("t:ThrowablesConfig");
            if (cfgGuid.Length == 0) throw new FileNotFoundException("ThrowablesConfig asset missing (Build Throwables first)");
            var cfg = AssetDatabase.LoadAssetAtPath<ThrowablesConfig>(AssetDatabase.GUIDToAssetPath(cfgGuid[0]));

            var root = new GameObject("PRJ_RPG7_Rocket");
            try
            {
                var srcMesh = source.GetComponent<MeshFilter>().sharedMesh;
                var body = new GameObject("Body");
                body.transform.SetParent(root.transform, false);
                body.AddComponent<MeshFilter>().sharedMesh = srcMesh;
                var br = body.AddComponent<MeshRenderer>();
                br.sharedMaterial = Material();
                // the pack's rocket points its warhead along -Z: turn it round, nose at +Z, middle at the origin
                body.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                Vector3 c = srcMesh.bounds.center;
                body.transform.localPosition = -(body.transform.localRotation * Vector3.Scale(c, source.localScale));
                body.transform.localScale = source.localScale;
                float tail = -srcMesh.bounds.extents.z * source.localScale.z;

                var trailGo = new GameObject("SmokeTrail");
                trailGo.transform.SetParent(root.transform, false);
                trailGo.transform.localPosition = new Vector3(0f, 0f, tail);
                var trail = trailGo.AddComponent<TrailRenderer>();
                trail.sharedMaterial = cfg.smokeMaterial;
                trail.time = 1.8f;
                trail.minVertexDistance = 0.15f;
                trail.widthCurve = new AnimationCurve(new Keyframe(0f, 0.12f), new Keyframe(0.25f, 0.45f), new Keyframe(1f, 1.1f));
                var g = new Gradient();
                g.SetKeys(new[] { new GradientColorKey(new Color(0.85f, 0.83f, 0.8f), 0f), new GradientColorKey(new Color(0.55f, 0.54f, 0.52f), 1f) },
                          new[] { new GradientAlphaKey(0.75f, 0f), new GradientAlphaKey(0.35f, 0.4f), new GradientAlphaKey(0f, 1f) });
                trail.colorGradient = g;
                trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                trail.textureMode = LineTextureMode.Stretch;

                // the motor's flame: a disc seen from behind (the shooter's view) and two long ones seen from the side
                var flame = new GameObject("MotorFlame");
                flame.transform.SetParent(root.transform, false);
                flame.transform.localPosition = new Vector3(0f, 0f, tail - 0.05f);
                for (int i = 0; i < 3; i++)
                {
                    var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    Object.DestroyImmediate(q.GetComponent<Collider>());
                    q.name = i == 0 ? "Back" : "Side" + i;
                    q.transform.SetParent(flame.transform, false);
                    q.transform.localRotation = i == 0 ? Quaternion.identity : Quaternion.Euler(0f, 90f, i == 1 ? 0f : 90f);
                    q.transform.localPosition = i == 0 ? Vector3.zero : new Vector3(0f, 0f, -0.06f);
                    q.transform.localScale = i == 0 ? new Vector3(0.18f, 0.18f, 1f) : new Vector3(0.26f, 0.1f, 1f);
                    var fr = q.GetComponent<MeshRenderer>();
                    fr.sharedMaterial = Phase1ContentBuilder.GetMat("Flash");
                    fr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }

                var lightGo = new GameObject("MotorLight");
                lightGo.transform.SetParent(root.transform, false);
                lightGo.transform.localPosition = new Vector3(0f, 0f, tail - 0.1f);
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Point; light.range = 4f; light.intensity = 3f;
                light.color = new Color(1f, 0.7f, 0.35f); light.shadows = LightShadows.None;

                var rocket = root.AddComponent<RocketProjectile>();
                var so = new SerializedObject(rocket);
                so.FindProperty("smokeTrail").objectReferenceValue = trail;
                so.FindProperty("motorLight").objectReferenceValue = light;
                so.FindProperty("motorFlame").objectReferenceValue = flame;
                so.ApplyModifiedPropertiesWithoutUndo();
                return PrefabUtility.SaveAsPrefabAsset(root, RocketPrefabPath);
            }
            finally { Object.DestroyImmediate(root); }
        }

        /// <summary>A 12-gauge shell: red hull and brass head, nose along +Z, 70 mm long.</summary>
        private static Transform Shell(Transform root)
        {
            var shell = new GameObject("Shell").transform;
            shell.SetParent(root, false);
            void Part(string name, float z, float length, float radius, string mat)
            {
                var c = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                Object.DestroyImmediate(c.GetComponent<Collider>());
                c.name = name;
                c.transform.SetParent(shell, false);
                c.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                c.transform.localPosition = new Vector3(0f, 0f, z);
                c.transform.localScale = new Vector3(radius * 2f, length * 0.5f, radius * 2f);
                var r = c.GetComponent<MeshRenderer>();
                r.sharedMaterial = Phase1ContentBuilder.GetMat(mat);
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            Part("Hull", 0.006f, 0.058f, 0.0093f, "ShellHull");
            Part("Head", -0.029f, 0.012f, 0.0096f, "ShellBrass");
            shell.gameObject.SetActive(false);
            return shell;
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
