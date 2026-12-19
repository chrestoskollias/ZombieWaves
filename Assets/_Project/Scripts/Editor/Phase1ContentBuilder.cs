using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using ZombieWaves.Combat;
using ZombieWaves.Interaction;
using ZombieWaves.Player;
using ZombieWaves.UI;
using ZombieWaves.Weapons;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Builds everything Phase 1 needs besides the level:
    /// effect materials, six greybox gun models, six WeaponDefinition assets,
    /// the player prefab (with weapons, health, interaction, HUD) and the test props
    /// in Arena01 (dummies, weapon pickups, ammo crate).
    /// Menu: ZombieWaves > Setup > Build All Phase 1 Content.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class Phase1ContentBuilder
    {
        private const string FxMatFolder = "Assets/_Project/Art/Materials/FX";
        private const string GunMatFolder = "Assets/_Project/Art/Materials/Weapons";
        private const string TexFolder = "Assets/_Project/Art/Textures";
        private const string VmFolder = "Assets/_Project/Prefabs/Weapons";
        private const string WeaponFolder = "Assets/_Project/ScriptableObjects/Weapons";
        private const string ArenaPath = "Assets/_Project/Scenes/Arena01.unity";

        public const string PistolPath = WeaponFolder + "/WPN_Pistol.asset";

        private static readonly Dictionary<string, Material> M = new Dictionary<string, Material>();

        [MenuItem("ZombieWaves/Setup/Build All Phase 1 Content")]
        public static void BuildAll()
        {
            ProjectLayers.Ensure();
            BuildMaterials();
            BuildWeapons();
            PlayerBodyBuilder.Build();
            PlayerPrefabBuilder.BuildPrefab();
            PlayerPrefabBuilder.PlaceInArena();
            BuildTestContent();
            AssetDatabase.SaveAssets();
            Debug.Log("[Phase1ContentBuilder] All Phase 1 content built.");
        }

        // ================================================================== materials

        public static void BuildMaterials()
        {
            Directory.CreateDirectory(FxMatFolder);
            Directory.CreateDirectory(GunMatFolder);
            Directory.CreateDirectory(TexFolder);
            M.Clear();

            var soft = RadialTexture("T_FX_SoftDot", 0.0f);
            var hole = RadialTexture("T_FX_BulletHole", 0.55f);

            M["Tracer"] = ParticleMat("M_FX_Tracer", soft, new Color(1f, 0.9f, 0.6f, 1f), additive: true);
            M["Spark"] = ParticleMat("M_FX_Spark", soft, Color.white, additive: true);
            M["Blood"] = ParticleMat("M_FX_Blood", soft, Color.white, additive: false);
            M["Lightning"] = ParticleMat("M_FX_Lightning", soft, new Color(0.6f, 0.95f, 1f, 1f), additive: true);
            M["Flash"] = ParticleMat("M_FX_MuzzleFlash", soft, new Color(1f, 0.75f, 0.35f, 1f), additive: true);
            M["FlashArc"] = ParticleMat("M_FX_MuzzleFlashArc", soft, new Color(0.45f, 0.9f, 1f, 1f), additive: true);
            M["Hole"] = ParticleMat("M_FX_BulletHole", hole, new Color(0.05f, 0.05f, 0.05f, 0.9f), additive: false);

            M["GunMetal"] = LitMat(GunMatFolder + "/M_Gun_Metal.mat", new Color(0.12f, 0.12f, 0.13f), 0.55f, 0.8f);
            M["GunPolymer"] = LitMat(GunMatFolder + "/M_Gun_Polymer.mat", new Color(0.2f, 0.2f, 0.19f), 0.3f, 0f);
            M["GunWood"] = LitMat(GunMatFolder + "/M_Gun_Wood.mat", new Color(0.38f, 0.22f, 0.12f), 0.35f, 0f);
            M["GunTan"] = LitMat(GunMatFolder + "/M_Gun_Tan.mat", new Color(0.55f, 0.47f, 0.33f), 0.3f, 0f);
            M["GunAccent"] = LitMat(GunMatFolder + "/M_Gun_ArcBody.mat", new Color(0.25f, 0.3f, 0.35f), 0.6f, 0.6f);
            var energy = LitMat(GunMatFolder + "/M_Gun_ArcEnergy.mat", new Color(0.3f, 0.85f, 1f), 0.8f, 0f);
            energy.EnableKeyword("_EMISSION");
            energy.SetColor("_EmissionColor", new Color(0.3f, 0.85f, 1f) * 3f);
            energy.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeDirectEmission; // URP 17.7 only keeps _EMISSION on with this flag
            EditorUtility.SetDirty(energy);
            M["GunEnergy"] = energy;

            M["Dummy"] = LitMat("Assets/_Project/Art/Materials/M_TestDummy.mat", new Color(0.78f, 0.66f, 0.48f), 0.2f, 0f);
            M["Crate"] = LitMat("Assets/_Project/Art/Materials/M_AmmoCrate.mat", new Color(0.25f, 0.35f, 0.18f), 0.25f, 0f);
            M["Plaque"] = LitMat("Assets/_Project/Art/Materials/M_WeaponPlaque.mat", new Color(0.3f, 0.24f, 0.18f), 0.2f, 0f);
            AssetDatabase.SaveAssets();
        }

        private static Texture2D RadialTexture(string name, float hardCore)
        {
            string path = $"{TexFolder}/{name}.asset";
            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (existing != null) return existing;
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = name };
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size / 2f, size / 2f)) / (size / 2f);
                    float a = hardCore > 0f ? (d < hardCore ? 1f : Mathf.Clamp01(1f - (d - hardCore) / (1f - hardCore))) : Mathf.Clamp01(1f - d);
                    a = a * a;
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            tex.Apply();
            AssetDatabase.CreateAsset(tex, path);
            return tex;
        }

        private static Material ParticleMat(string name, Texture tex, Color color, bool additive)
        {
            string path = $"{FxMatFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetTexture("_BaseMap", tex);
            mat.SetColor("_BaseColor", color);
            // Transparent surface; blend mode 0 = alpha, 2 = additive.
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

        private static Material LitMat(string path, Color color, float smoothness, float metallic)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_Metallic", metallic);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // ================================================================== guns

        private class GunBuilder
        {
            public readonly GameObject Root;
            public GunBuilder(string name) { Root = new GameObject(name); }

            public Transform Box(string name, Vector3 pos, Vector3 size, string mat, Vector3 euler = default)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Object.DestroyImmediate(go.GetComponent<Collider>());
                go.name = name;
                go.transform.SetParent(Root.transform, false);
                go.transform.localPosition = pos;
                go.transform.localEulerAngles = euler;
                go.transform.localScale = size;
                go.GetComponent<MeshRenderer>().sharedMaterial = M[mat];
                return go.transform;
            }

            /// <summary>Cylinder lying along Z.</summary>
            public Transform Tube(string name, Vector3 pos, float diameter, float length, string mat)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                Object.DestroyImmediate(go.GetComponent<Collider>());
                go.name = name;
                go.transform.SetParent(Root.transform, false);
                go.transform.localPosition = pos;
                go.transform.localEulerAngles = new Vector3(90f, 0f, 0f);
                go.transform.localScale = new Vector3(diameter, length * 0.5f, diameter);
                go.GetComponent<MeshRenderer>().sharedMaterial = M[mat];
                return go.transform;
            }

            public void Muzzle(Vector3 pos, bool arc = false)
            {
                var muzzle = new GameObject("Muzzle").transform;
                muzzle.SetParent(Root.transform, false);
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
                    r.sharedMaterial = M[arc ? "FlashArc" : "Flash"];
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

            public GameObject Save(string path)
            {
                var prefab = PrefabUtility.SaveAsPrefabAsset(Root, path);
                Object.DestroyImmediate(Root);
                return prefab;
            }
        }

        private static GameObject BuildPistolModel()
        {
            var g = new GunBuilder("VM_Pistol");
            g.Box("Slide", new Vector3(0f, 0.012f, 0.02f), new Vector3(0.03f, 0.032f, 0.19f), "GunMetal");
            g.Box("Frame", new Vector3(0f, -0.012f, 0.03f), new Vector3(0.028f, 0.018f, 0.16f), "GunPolymer");
            g.Box("Grip", new Vector3(0f, -0.06f, -0.04f), new Vector3(0.028f, 0.1f, 0.045f), "GunPolymer", new Vector3(-15f, 0f, 0f));
            g.Box("TriggerGuard", new Vector3(0f, -0.03f, 0.03f), new Vector3(0.008f, 0.025f, 0.05f), "GunPolymer");
            g.Box("SightRear", new Vector3(0f, 0.031f, -0.06f), new Vector3(0.02f, 0.008f, 0.008f), "GunMetal");
            g.Box("SightFront", new Vector3(0f, 0.031f, 0.105f), new Vector3(0.005f, 0.008f, 0.006f), "GunMetal");
            g.Muzzle(new Vector3(0f, 0.012f, 0.12f));
            return g.Save(VmFolder + "/VM_Pistol.prefab");
        }

        private static GameObject BuildSmgModel()
        {
            var g = new GunBuilder("VM_SMG");
            g.Box("Receiver", new Vector3(0f, 0f, 0.04f), new Vector3(0.045f, 0.06f, 0.28f), "GunPolymer");
            g.Tube("Barrel", new Vector3(0f, 0.008f, 0.22f), 0.022f, 0.1f, "GunMetal");
            g.Box("Magazine", new Vector3(0f, -0.1f, 0.08f), new Vector3(0.028f, 0.15f, 0.04f), "GunMetal", new Vector3(8f, 0f, 0f));
            g.Box("Grip", new Vector3(0f, -0.07f, -0.04f), new Vector3(0.03f, 0.09f, 0.04f), "GunPolymer", new Vector3(-12f, 0f, 0f));
            g.Box("Stock", new Vector3(0f, -0.005f, -0.17f), new Vector3(0.02f, 0.04f, 0.16f), "GunMetal");
            g.Box("Rail", new Vector3(0f, 0.035f, 0.03f), new Vector3(0.022f, 0.01f, 0.2f), "GunMetal");
            g.Box("SightRear", new Vector3(0f, 0.047f, -0.06f), new Vector3(0.022f, 0.016f, 0.01f), "GunMetal");
            g.Box("SightFront", new Vector3(0f, 0.047f, 0.12f), new Vector3(0.006f, 0.016f, 0.008f), "GunMetal");
            g.Muzzle(new Vector3(0f, 0.008f, 0.28f));
            return g.Save(VmFolder + "/VM_SMG.prefab");
        }

        private static GameObject BuildShotgunModel()
        {
            var g = new GunBuilder("VM_Shotgun");
            g.Box("Receiver", new Vector3(0f, 0f, 0.0f), new Vector3(0.048f, 0.06f, 0.2f), "GunMetal");
            g.Tube("Barrel", new Vector3(0f, 0.012f, 0.3f), 0.026f, 0.42f, "GunMetal");
            g.Tube("MagTube", new Vector3(0f, -0.016f, 0.25f), 0.022f, 0.32f, "GunMetal");
            g.Box("Pump", new Vector3(0f, -0.02f, 0.2f), new Vector3(0.045f, 0.04f, 0.14f), "GunWood");
            g.Box("Stock", new Vector3(0f, -0.03f, -0.2f), new Vector3(0.04f, 0.07f, 0.24f), "GunWood", new Vector3(8f, 0f, 0f));
            g.Box("Bead", new Vector3(0f, 0.03f, 0.5f), new Vector3(0.006f, 0.008f, 0.006f), "GunMetal");
            g.Box("SightRear", new Vector3(0f, 0.036f, -0.06f), new Vector3(0.02f, 0.012f, 0.01f), "GunMetal");
            g.Muzzle(new Vector3(0f, 0.012f, 0.52f));
            return g.Save(VmFolder + "/VM_Shotgun.prefab");
        }

        private static GameObject BuildRifleModel()
        {
            var g = new GunBuilder("VM_AssaultRifle");
            g.Box("Receiver", new Vector3(0f, 0f, 0.02f), new Vector3(0.05f, 0.065f, 0.32f), "GunTan");
            g.Box("Handguard", new Vector3(0f, 0.002f, 0.26f), new Vector3(0.048f, 0.05f, 0.18f), "GunPolymer");
            g.Tube("Barrel", new Vector3(0f, 0.008f, 0.42f), 0.018f, 0.16f, "GunMetal");
            g.Box("Magazine", new Vector3(0f, -0.11f, 0.08f), new Vector3(0.03f, 0.15f, 0.06f), "GunPolymer", new Vector3(15f, 0f, 0f));
            g.Box("Grip", new Vector3(0f, -0.075f, -0.05f), new Vector3(0.03f, 0.09f, 0.04f), "GunPolymer", new Vector3(-15f, 0f, 0f));
            g.Box("Stock", new Vector3(0f, -0.01f, -0.24f), new Vector3(0.035f, 0.06f, 0.2f), "GunPolymer");
            g.Box("Rail", new Vector3(0f, 0.037f, 0.05f), new Vector3(0.024f, 0.01f, 0.3f), "GunMetal");
            g.Box("SightRear", new Vector3(0f, 0.052f, -0.06f), new Vector3(0.024f, 0.02f, 0.012f), "GunMetal");
            g.Box("SightFront", new Vector3(0f, 0.052f, 0.3f), new Vector3(0.006f, 0.02f, 0.01f), "GunMetal");
            g.Muzzle(new Vector3(0f, 0.008f, 0.5f));
            return g.Save(VmFolder + "/VM_AssaultRifle.prefab");
        }

        private static GameObject BuildLmgModel()
        {
            var g = new GunBuilder("VM_LMG");
            g.Box("Receiver", new Vector3(0f, -0.005f, 0.03f), new Vector3(0.07f, 0.09f, 0.36f), "GunMetal");
            g.Box("FeedCover", new Vector3(0f, 0.045f, 0.02f), new Vector3(0.068f, 0.015f, 0.16f), "GunMetal");
            g.Tube("Barrel", new Vector3(0f, 0.005f, 0.42f), 0.026f, 0.4f, "GunMetal");
            g.Tube("Shroud", new Vector3(0f, 0.005f, 0.3f), 0.045f, 0.18f, "GunPolymer");
            g.Box("AmmoBox", new Vector3(-0.07f, -0.07f, 0.04f), new Vector3(0.08f, 0.1f, 0.12f), "GunTan");
            g.Box("Grip", new Vector3(0f, -0.09f, -0.07f), new Vector3(0.032f, 0.09f, 0.045f), "GunPolymer", new Vector3(-15f, 0f, 0f));
            g.Box("Stock", new Vector3(0f, -0.02f, -0.25f), new Vector3(0.04f, 0.08f, 0.2f), "GunPolymer");
            g.Box("Bipod", new Vector3(0f, -0.04f, 0.5f), new Vector3(0.05f, 0.02f, 0.02f), "GunMetal");
            g.Box("SightRear", new Vector3(0f, 0.063f, -0.06f), new Vector3(0.024f, 0.022f, 0.012f), "GunMetal");
            g.Box("SightFront", new Vector3(0f, 0.04f, 0.55f), new Vector3(0.006f, 0.05f, 0.01f), "GunMetal");
            g.Muzzle(new Vector3(0f, 0.005f, 0.63f));
            return g.Save(VmFolder + "/VM_LMG.prefab");
        }

        private static GameObject BuildArcCasterModel()
        {
            var g = new GunBuilder("VM_ArcCaster");
            g.Box("Body", new Vector3(0f, 0f, 0.02f), new Vector3(0.07f, 0.08f, 0.3f), "GunAccent");
            g.Box("Grip", new Vector3(0f, -0.075f, -0.05f), new Vector3(0.032f, 0.09f, 0.045f), "GunPolymer", new Vector3(-12f, 0f, 0f));
            g.Box("CellHousing", new Vector3(0f, -0.06f, 0.08f), new Vector3(0.05f, 0.05f, 0.09f), "GunMetal");
            for (int i = 0; i < 3; i++)
                g.Tube("Coil" + i, new Vector3(0f, 0.0f, 0.2f + i * 0.045f), 0.06f, 0.02f, "GunEnergy");
            g.Box("ProngTop", new Vector3(0f, 0.03f, 0.33f), new Vector3(0.012f, 0.012f, 0.09f), "GunMetal");
            g.Box("ProngLeft", new Vector3(-0.026f, -0.015f, 0.33f), new Vector3(0.012f, 0.012f, 0.09f), "GunMetal");
            g.Box("ProngRight", new Vector3(0.026f, -0.015f, 0.33f), new Vector3(0.012f, 0.012f, 0.09f), "GunMetal");
            g.Box("Core", new Vector3(0f, 0.0f, 0.33f), new Vector3(0.018f, 0.018f, 0.05f), "GunEnergy");
            g.Box("SightRear", new Vector3(0f, 0.05f, -0.05f), new Vector3(0.024f, 0.02f, 0.012f), "GunMetal");
            g.Box("SightFront", new Vector3(0f, 0.05f, 0.17f), new Vector3(0.006f, 0.02f, 0.01f), "GunEnergy");
            g.Muzzle(new Vector3(0f, 0f, 0.39f), arc: true);
            return g.Save(VmFolder + "/VM_ArcCaster.prefab");
        }

        public static void BuildWeapons()
        {
            if (M.Count == 0) BuildMaterials();
            Directory.CreateDirectory(VmFolder);
            Directory.CreateDirectory(WeaponFolder);

            var pistol = Weapon("WPN_Pistol", "pistol", "Service Pistol", WeaponClass.Pistol, 500, BuildPistolModel());
            pistol.fireMode = FireMode.SemiAuto; pistol.roundsPerMinute = 420; pistol.damage = 40; pistol.headshotMultiplier = 2.5f;
            pistol.range = 60; pistol.falloffStart = 15; pistol.falloffEnd = 40; pistol.minDamageMultiplier = 0.6f;
            pistol.magazineSize = 8; pistol.maxReserveAmmo = 80; pistol.reloadTime = 1.5f;
            pistol.hipSpread = 1.5f; pistol.adsSpread = 0.25f; pistol.moveSpread = 1.2f;
            pistol.recoilUp = 1.4f; pistol.recoilSide = 0.35f; pistol.adsFieldOfView = 62; pistol.adsTime = 0.14f;
            pistol.moveSpeedMultiplier = 1f; pistol.equipTime = 0.35f;
            pistol.hipOffset = new Vector3(0.14f, -0.15f, 0.32f); pistol.adsOffset = new Vector3(0f, -0.035f, 0.24f);

            var smg = Weapon("WPN_SMG", "smg", "Hornet SMG", WeaponClass.SMG, 1200, BuildSmgModel());
            smg.fireMode = FireMode.FullAuto; smg.roundsPerMinute = 850; smg.damage = 26; smg.headshotMultiplier = 2f;
            smg.range = 60; smg.falloffStart = 12; smg.falloffEnd = 35; smg.minDamageMultiplier = 0.55f;
            smg.magazineSize = 32; smg.maxReserveAmmo = 192; smg.reloadTime = 2.0f;
            smg.hipSpread = 2.6f; smg.adsSpread = 0.9f; smg.moveSpread = 1f;
            smg.recoilUp = 0.55f; smg.recoilSide = 0.35f; smg.adsFieldOfView = 60; smg.adsTime = 0.17f;
            smg.moveSpeedMultiplier = 0.98f; smg.equipTime = 0.4f;
            smg.hipOffset = new Vector3(0.15f, -0.16f, 0.36f); smg.adsOffset = new Vector3(0f, -0.047f, 0.22f);

            var shotgun = Weapon("WPN_Shotgun", "shotgun", "Riot Pump", WeaponClass.Shotgun, 1500, BuildShotgunModel());
            shotgun.fireMode = FireMode.SemiAuto; shotgun.roundsPerMinute = 75; shotgun.pelletsPerShot = 8; shotgun.damage = 28; shotgun.headshotMultiplier = 1.5f;
            shotgun.range = 30; shotgun.falloffStart = 6; shotgun.falloffEnd = 18; shotgun.minDamageMultiplier = 0.25f;
            shotgun.magazineSize = 6; shotgun.maxReserveAmmo = 48; shotgun.reloadTime = 0.5f; shotgun.reloadOneAtATime = true;
            shotgun.hipSpread = 5f; shotgun.adsSpread = 3.5f; shotgun.moveSpread = 0.5f;
            shotgun.recoilUp = 4.5f; shotgun.recoilSide = 1f; shotgun.adsFieldOfView = 64; shotgun.adsTime = 0.22f;
            shotgun.moveSpeedMultiplier = 0.95f; shotgun.equipTime = 0.5f; shotgun.penetration = 2;
            shotgun.hipOffset = new Vector3(0.15f, -0.16f, 0.34f); shotgun.adsOffset = new Vector3(0f, -0.036f, 0.2f);

            var ar = Weapon("WPN_AssaultRifle", "assault_rifle", "Ranger AR", WeaponClass.AssaultRifle, 1500, BuildRifleModel());
            ar.fireMode = FireMode.FullAuto; ar.roundsPerMinute = 650; ar.damage = 38; ar.headshotMultiplier = 2f;
            ar.range = 120; ar.falloffStart = 35; ar.falloffEnd = 80; ar.minDamageMultiplier = 0.7f;
            ar.magazineSize = 30; ar.maxReserveAmmo = 210; ar.reloadTime = 2.4f;
            ar.hipSpread = 2.4f; ar.adsSpread = 0.35f; ar.moveSpread = 1.4f;
            ar.recoilUp = 0.85f; ar.recoilSide = 0.3f; ar.adsFieldOfView = 52; ar.adsTime = 0.22f;
            ar.moveSpeedMultiplier = 0.93f; ar.equipTime = 0.5f; ar.penetration = 2;
            ar.hipOffset = new Vector3(0.15f, -0.17f, 0.38f); ar.adsOffset = new Vector3(0f, -0.052f, 0.2f);

            var lmg = Weapon("WPN_LMG", "lmg", "Bulwark LMG", WeaponClass.LMG, 3000, BuildLmgModel());
            lmg.fireMode = FireMode.FullAuto; lmg.roundsPerMinute = 600; lmg.damage = 46; lmg.headshotMultiplier = 2f;
            lmg.range = 120; lmg.falloffStart = 40; lmg.falloffEnd = 90; lmg.minDamageMultiplier = 0.75f;
            lmg.magazineSize = 100; lmg.maxReserveAmmo = 400; lmg.reloadTime = 5.0f;
            lmg.hipSpread = 3.8f; lmg.adsSpread = 0.8f; lmg.moveSpread = 2f;
            lmg.recoilUp = 0.75f; lmg.recoilSide = 0.45f; lmg.adsFieldOfView = 54; lmg.adsTime = 0.35f;
            lmg.moveSpeedMultiplier = 0.82f; lmg.equipTime = 0.8f; lmg.penetration = 3;
            lmg.hipOffset = new Vector3(0.16f, -0.18f, 0.4f); lmg.adsOffset = new Vector3(0f, -0.063f, 0.2f);

            var arc = Weapon("WPN_ArcCaster", "arc_caster", "Arc Caster", WeaponClass.Special, 5000, BuildArcCasterModel());
            arc.fireMode = FireMode.SemiAuto; arc.roundsPerMinute = 110; arc.damage = 160; arc.headshotMultiplier = 1.5f;
            arc.range = 60; arc.falloffStart = 60; arc.falloffEnd = 60; arc.minDamageMultiplier = 1f;
            arc.magazineSize = 12; arc.maxReserveAmmo = 48; arc.reloadTime = 2.8f;
            arc.hipSpread = 0.6f; arc.adsSpread = 0.15f; arc.moveSpread = 0.4f;
            arc.recoilUp = 2.2f; arc.recoilSide = 0.4f; arc.adsFieldOfView = 56; arc.adsTime = 0.25f;
            arc.moveSpeedMultiplier = 0.9f; arc.equipTime = 0.6f;
            arc.special = SpecialEffect.ChainLightning; arc.chainTargets = 4; arc.chainRadius = 6f; arc.chainDamageFalloff = 0.7f;
            arc.tracerColor = new Color(0.5f, 0.9f, 1f);
            arc.hipOffset = new Vector3(0.15f, -0.16f, 0.36f); arc.adsOffset = new Vector3(0f, -0.05f, 0.22f);

            foreach (var w in new[] { pistol, smg, shotgun, ar, lmg, arc }) EditorUtility.SetDirty(w);
            AssetDatabase.SaveAssets();
        }

        private static WeaponDefinition Weapon(string file, string id, string displayName, WeaponClass cls, int cost, GameObject model)
        {
            string path = $"{WeaponFolder}/{file}.asset";
            var def = AssetDatabase.LoadAssetAtPath<WeaponDefinition>(path);
            if (def == null)
            {
                def = ScriptableObject.CreateInstance<WeaponDefinition>();
                AssetDatabase.CreateAsset(def, path);
            }
            def.weaponId = id; def.displayName = displayName; def.weaponClass = cls; def.pointsCost = cost; def.viewmodelPrefab = model;
            def.pelletsPerShot = 1; def.reloadOneAtATime = false; def.penetration = 1; def.special = SpecialEffect.None;
            def.tracerColor = new Color(1f, 0.85f, 0.5f);
            return def;
        }

        public static IEnumerable<WeaponDefinition> AllWeapons()
        {
            foreach (var f in new[] { "WPN_Pistol", "WPN_SMG", "WPN_Shotgun", "WPN_AssaultRifle", "WPN_LMG", "WPN_ArcCaster" })
            {
                var w = AssetDatabase.LoadAssetAtPath<WeaponDefinition>($"{WeaponFolder}/{f}.asset");
                if (w != null) yield return w;
            }
        }

        public static Material GetMat(string key)
        {
            if (M.Count == 0) BuildMaterials();
            return M[key];
        }

        // ================================================================== test props in Arena01

        public static void BuildTestContent()
        {
            if (M.Count == 0) BuildMaterials();
            Scene arena = SceneManager.GetSceneByPath(ArenaPath);
            if (!arena.IsValid() || !arena.isLoaded) arena = EditorSceneManager.OpenScene(ArenaPath, OpenSceneMode.Additive);
            foreach (var r in arena.GetRootGameObjects())
                if (r.name == "Phase1TestContent") Object.DestroyImmediate(r);

            var root = new GameObject("Phase1TestContent");
            SceneManager.MoveGameObjectToScene(root, arena);

            int enemy = ProjectLayers.Layer("Enemy");
            int interactable = ProjectLayers.Layer("Interactable");

            Dummy(root.transform, "TestDummy_A", new Vector3(2.5f, 0f, 3.0f), 180f, enemy);
            Dummy(root.transform, "TestDummy_B", new Vector3(3.6f, 0f, 6.6f), 200f, enemy);
            Dummy(root.transform, "TestDummy_C", new Vector3(1.0f, 0f, 5.0f), 160f, enemy);

            // Weapon wall along the inside of the north wall (z = 10), avoiding the back door (x -1..1).
            float[] xs = { -7.0f, -5.6f, -4.2f, -2.6f, 2.0f, 3.5f };
            int i = 0;
            foreach (var w in AllWeapons())
            {
                if (i >= xs.Length) break;
                Pickup(root.transform, w, new Vector3(xs[i], 1.45f, 9.8f), interactable);
                i++;
            }

            AmmoCrateAt(root.transform, new Vector3(-7.0f, 0f, 2.0f), interactable);

            EditorSceneManager.MarkSceneDirty(arena);
            EditorSceneManager.SaveScene(arena);
        }

        private static void Dummy(Transform parent, string name, Vector3 pos, float yaw, int layer)
        {
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = pos;
            root.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            root.layer = layer;
            var health = root.AddComponent<Health>();
            health.SetMax(200f, true);
            var col = root.AddComponent<CapsuleCollider>();
            col.center = new Vector3(0f, 0.8f, 0f); col.height = 1.6f; col.radius = 0.28f;

            var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            Object.DestroyImmediate(body.GetComponent<Collider>());
            body.name = "Body";
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = new Vector3(0f, 0.8f, 0f);
            body.transform.localScale = new Vector3(0.56f, 0.8f, 0.4f);
            body.GetComponent<MeshRenderer>().sharedMaterial = M["Dummy"];
            body.layer = layer;

            var head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            head.name = "Head";
            head.transform.SetParent(root.transform, false);
            head.transform.localPosition = new Vector3(0f, 1.72f, 0f);
            head.transform.localScale = Vector3.one * 0.26f;
            head.GetComponent<MeshRenderer>().sharedMaterial = M["Dummy"];
            head.layer = layer;
            head.AddComponent<Hitbox>().Setup(health, true, 1f);

            var baseGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Object.DestroyImmediate(baseGo.GetComponent<Collider>());
            baseGo.name = "Stand";
            baseGo.transform.SetParent(root.transform, false);
            baseGo.transform.localPosition = new Vector3(0f, 0.03f, 0f);
            baseGo.transform.localScale = new Vector3(0.6f, 0.03f, 0.6f);
            baseGo.GetComponent<MeshRenderer>().sharedMaterial = M["Plaque"];

            var textGo = new GameObject("DamageText");
            textGo.transform.SetParent(root.transform, false);
            textGo.transform.localPosition = new Vector3(0f, 2.15f, 0f);
            var tm = textGo.AddComponent<TextMesh>();
            tm.characterSize = 0.05f; tm.fontSize = 48; tm.anchor = TextAnchor.MiddleCenter; tm.alignment = TextAlignment.Center;
            tm.text = "";
            textGo.SetActive(false);

            var dummy = root.AddComponent<TestDummy>();
            var so = new SerializedObject(dummy);
            var rends = so.FindProperty("renderers");
            rends.arraySize = 2;
            rends.GetArrayElementAtIndex(0).objectReferenceValue = body.GetComponent<Renderer>();
            rends.GetArrayElementAtIndex(1).objectReferenceValue = head.GetComponent<Renderer>();
            so.FindProperty("damageText").objectReferenceValue = tm;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void Pickup(Transform parent, WeaponDefinition weapon, Vector3 pos, int layer)
        {
            var root = new GameObject("WeaponPickup_" + weapon.weaponId);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = pos;
            root.transform.localRotation = Quaternion.Euler(0f, 180f, 0f); // faces into the room (-Z)

            var plaque = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(plaque.GetComponent<Collider>());
            plaque.name = "Plaque";
            plaque.transform.SetParent(root.transform, false);
            plaque.transform.localPosition = new Vector3(0f, 0f, -0.03f);
            plaque.transform.localScale = new Vector3(1.1f, 0.55f, 0.04f);
            plaque.GetComponent<MeshRenderer>().sharedMaterial = M["Plaque"];

            if (weapon.viewmodelPrefab != null)
            {
                var model = (GameObject)PrefabUtility.InstantiatePrefab(weapon.viewmodelPrefab, root.transform);
                PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                model.name = "Display";
                model.transform.localPosition = new Vector3(0f, 0f, 0.06f);
                model.transform.localRotation = Quaternion.Euler(0f, 90f, 0f); // side view
                model.transform.localScale = Vector3.one * 1.6f;
                var muzzle = model.transform.Find("Muzzle");
                if (muzzle != null) Object.DestroyImmediate(muzzle.gameObject);
            }

            var label = new GameObject("Label");
            label.transform.SetParent(root.transform, false);
            label.transform.localPosition = new Vector3(0f, -0.38f, 0.02f);
            var tm = label.AddComponent<TextMesh>();
            tm.text = weapon.displayName; tm.characterSize = 0.03f; tm.fontSize = 48;
            tm.anchor = TextAnchor.MiddleCenter; tm.alignment = TextAlignment.Center; tm.color = Color.white;

            var zone = new GameObject("InteractZone");
            zone.layer = layer;
            zone.transform.SetParent(root.transform, false);
            zone.transform.localPosition = new Vector3(0f, -0.4f, 0.6f);
            var box = zone.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(1.0f, 1.6f, 1.2f);

            var pickup = root.AddComponent<WeaponPickup>();
            var so = new SerializedObject(pickup);
            so.FindProperty("weapon").objectReferenceValue = weapon;
            so.ApplyModifiedPropertiesWithoutUndo();
            WallBuyBuilder.Configure(pickup); // price + name plate that only shows up close
        }

        private static void AmmoCrateAt(Transform parent, Vector3 pos, int layer)
        {
            var root = GameObject.CreatePrimitive(PrimitiveType.Cube);
            root.name = "AmmoCrate";
            root.transform.SetParent(parent, false);
            root.transform.localPosition = pos + Vector3.up * 0.35f;
            root.transform.localScale = new Vector3(1.0f, 0.7f, 0.6f);
            root.GetComponent<MeshRenderer>().sharedMaterial = M["Crate"];
            root.AddComponent<AmmoCrate>();

            var label = new GameObject("Label");
            label.transform.SetParent(root.transform, false);
            label.transform.localPosition = new Vector3(0f, 0.75f, 0f);
            label.transform.localScale = new Vector3(1f, 1.43f, 1.67f);
            var tm = label.AddComponent<TextMesh>();
            tm.text = "AMMO"; tm.characterSize = 0.04f; tm.fontSize = 48;
            tm.anchor = TextAnchor.MiddleCenter; tm.alignment = TextAlignment.Center; tm.color = new Color(1f, 0.85f, 0.3f);
            label.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);

            var zone = new GameObject("InteractZone");
            zone.layer = layer;
            zone.transform.SetParent(root.transform, false);
            var box = zone.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(1.6f, 2.0f, 2.4f);
        }
    }

    /// <summary>Adds the Phase 1 gameplay components to the player prefab (called by PlayerPrefabBuilder).</summary>
    public static partial class PlayerPrefabExtensions
    {
        static partial void ApplyWeapons(GameObject root)
        {
            var pistol = AssetDatabase.LoadAssetAtPath<WeaponDefinition>(Phase1ContentBuilder.PistolPath);
            if (pistol == null) { Phase1ContentBuilder.BuildWeapons(); pistol = AssetDatabase.LoadAssetAtPath<WeaponDefinition>(Phase1ContentBuilder.PistolPath); }

            var cam = root.GetComponentInChildren<Camera>().transform;
            var holder = cam.Find("WeaponHolder");

            var inventory = root.AddComponent<WeaponInventory>();
            var so = new SerializedObject(inventory);
            var list = so.FindProperty("startingWeapons");
            list.arraySize = 1;
            list.GetArrayElementAtIndex(0).objectReferenceValue = pistol;
            so.ApplyModifiedPropertiesWithoutUndo();

            var weapons = root.AddComponent<WeaponController>();
            int mask = ~((1 << ProjectLayers.Layer("Player")) | (1 << ProjectLayers.Layer("Viewmodel")) | (1 << ProjectLayers.Layer("Interactable")) | (1 << 2 /*Ignore Raycast*/));
            var wso = new SerializedObject(weapons);
            wso.FindProperty("inventory").objectReferenceValue = inventory;
            wso.FindProperty("look").objectReferenceValue = root.GetComponent<PlayerLook>();
            wso.FindProperty("motor").objectReferenceValue = root.GetComponent<PlayerMotor>();
            wso.FindProperty("aimOrigin").objectReferenceValue = cam;
            wso.FindProperty("hitMask").intValue = mask;
            wso.FindProperty("lastStandWeapon").objectReferenceValue = pistol;
            wso.ApplyModifiedPropertiesWithoutUndo();

            var effects = root.AddComponent<WeaponEffects>();
            var eso = new SerializedObject(effects);
            eso.FindProperty("weapons").objectReferenceValue = weapons;
            eso.FindProperty("tracerMaterial").objectReferenceValue = Phase1ContentBuilder.GetMat("Tracer");
            eso.FindProperty("sparkMaterial").objectReferenceValue = Phase1ContentBuilder.GetMat("Spark");
            eso.FindProperty("bloodMaterial").objectReferenceValue = Phase1ContentBuilder.GetMat("Blood");
            eso.FindProperty("bulletHoleMaterial").objectReferenceValue = Phase1ContentBuilder.GetMat("Hole");
            eso.FindProperty("lightningMaterial").objectReferenceValue = Phase1ContentBuilder.GetMat("Lightning");
            eso.ApplyModifiedPropertiesWithoutUndo();

            var vm = holder.gameObject.AddComponent<WeaponViewmodel>();
            var vso = new SerializedObject(vm);
            vso.FindProperty("weapons").objectReferenceValue = weapons;
            vso.FindProperty("player").objectReferenceValue = root.GetComponent<PlayerController>();
            vso.FindProperty("effects").objectReferenceValue = effects;
            vso.ApplyModifiedPropertiesWithoutUndo();
        }

        static partial void ApplyHealth(GameObject root)
        {
            var health = root.AddComponent<Health>();
            health.SetMax(150f, true);
            var hso = new SerializedObject(health);
            hso.FindProperty("maxHealth").floatValue = 150f;
            hso.ApplyModifiedPropertiesWithoutUndo();
            root.AddComponent<PlayerHealth>();
            root.AddComponent<PlayerPoints>();
            root.AddComponent<PlayerDebugKeys>();
        }

        static partial void ApplyInteraction(GameObject root)
        {
            var cam = root.GetComponentInChildren<Camera>().transform;
            var interactor = root.AddComponent<PlayerInteractor>();
            var so = new SerializedObject(interactor);
            so.FindProperty("viewOrigin").objectReferenceValue = cam;
            so.FindProperty("interactableMask").intValue = 1 << ProjectLayers.Layer("Interactable");
            so.ApplyModifiedPropertiesWithoutUndo();

            var hud = root.AddComponent<PlayerHUD>();
            var hso = new SerializedObject(hud);
            hso.FindProperty("player").objectReferenceValue = root.GetComponent<PlayerController>();
            hso.FindProperty("weapons").objectReferenceValue = root.GetComponent<WeaponController>();
            hso.FindProperty("playerHealth").objectReferenceValue = root.GetComponent<PlayerHealth>();
            hso.FindProperty("interactor").objectReferenceValue = interactor;
            hso.FindProperty("points").objectReferenceValue = root.GetComponent<PlayerPoints>();
            hso.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
