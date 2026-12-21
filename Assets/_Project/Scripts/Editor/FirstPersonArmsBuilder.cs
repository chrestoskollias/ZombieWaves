using UnityEditor;
using UnityEngine;
using ZombieWaves.Weapons;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// First-person arms: the Survivalist pack's FPS arms (gloved hands and shirt sleeves) on its own skeleton,
    /// with URP materials and no Animator (FirstPersonArms poses them with IK every frame).
    /// Saved as FP_Arms.prefab and put on the player's WeaponHolder next to the viewmodel.
    /// Runs as part of the player prefab build; menu ZombieWaves/Setup/Build First Person Arms rebuilds the arms prefab.
    /// </summary>
    public static class FirstPersonArmsBuilder
    {
        public const string SourcePrefab = "Assets/Survivalist/Prefab/FPS_Survivalist (2).prefab"; // the gloved variant
        public const string ArmsPrefabPath = "Assets/_Project/Prefabs/Player/FP_Arms.prefab";
        private const string UrpMaterialDir = "Assets/Survivalist/Materials URP/";

        [MenuItem("ZombieWaves/Setup/Build First Person Arms")]
        public static GameObject BuildArmsPrefab()
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefab);
            if (src == null) throw new System.IO.FileNotFoundException("Survivalist FPS arms missing: " + SourcePrefab);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(src);
            try
            {
                PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                go.name = "FP_Arms";
                var anim = go.GetComponent<Animator>();
                if (anim != null) Object.DestroyImmediate(anim);
                // keep only the visible first-person meshes: gloved arms and the sleeves
                foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    bool fps = smr.transform.parent != null && smr.transform.parent.name == "FPS_HANDS";
                    if (!fps || !smr.gameObject.activeSelf) { Object.DestroyImmediate(smr.gameObject); continue; }
                    var mats = smr.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        if (mats[i] == null) continue;
                        var urp = AssetDatabase.LoadAssetAtPath<Material>(UrpMaterialDir + "URP_" + mats[i].name + ".mat");
                        if (urp == null) throw new System.Exception("No URP material for " + mats[i].name);
                        mats[i] = urp;
                    }
                    smr.sharedMaterials = mats;
                    smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    smr.updateWhenOffscreen = true;
                }
                var check = new ArmRig(go.transform);
                if (!check.Valid) throw new System.Exception("FP arms: arm or finger bones missing");
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ArmsPrefabPath));
                var prefab = PrefabUtility.SaveAsPrefabAsset(go, ArmsPrefabPath);
                Debug.Log("[FirstPersonArmsBuilder] Saved " + ArmsPrefabPath);
                return prefab;
            }
            finally { Object.DestroyImmediate(go); }
        }

        public static void ApplyArms(GameObject root)
        {
            var vm = root.GetComponentInChildren<WeaponViewmodel>(true);
            if (vm == null) { Debug.LogError("[FirstPersonArmsBuilder] Player has no viewmodel"); return; }
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ArmsPrefabPath);
            if (prefab == null) prefab = BuildArmsPrefab();
            var arms = vm.GetComponent<FirstPersonArms>();
            if (arms == null) arms = vm.gameObject.AddComponent<FirstPersonArms>();
            PlayerPrefabBuilder.Set(arms, "viewmodel", vm);
            PlayerPrefabBuilder.Set(arms, "weapons", root.GetComponent<WeaponController>());
            PlayerPrefabBuilder.Set(arms, "melee", root.GetComponent<MeleeController>());
            PlayerPrefabBuilder.Set(arms, "throwing", root.GetComponent<ThrowController>());
            PlayerPrefabBuilder.Set(arms, "armsPrefab", prefab);
        }
    }

    public static partial class PlayerPrefabExtensions
    {
        static partial void ApplyArms(GameObject root) => FirstPersonArmsBuilder.ApplyArms(root);
    }
}
