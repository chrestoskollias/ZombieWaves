using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ZombieWaves.UI
{
    /// <summary>
    /// Makes 3D signs (TextMesh: perk machines, wall guns, the forge, power-ups...) hide behind walls.
    /// Unity's built-in font material draws on top of everything; at the start of play every TextMesh
    /// gets a copy of Resources/WorldText.mat (shader ZombieWaves/WorldText) that does a depth test.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class WorldText
    {
        public const string MaterialResource = "WorldText";

        private static readonly Dictionary<Font, Material> materials = new Dictionary<Font, Material>();
        private static Material template;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Init()
        {
            materials.Clear();
            template = null;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            Font.textureRebuilt -= OnFontTextureRebuilt;
            Font.textureRebuilt += OnFontTextureRebuilt;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (s.isLoaded) ApplyToScene(s);
            }
        }

        private static void OnSceneLoaded(Scene s, LoadSceneMode mode) => ApplyToScene(s);

        private static void ApplyToScene(Scene s)
        {
            foreach (var root in s.GetRootGameObjects()) Apply(root);
        }

        /// <summary>Gives every TextMesh under this object the depth-tested material.</summary>
        public static void Apply(GameObject root)
        {
            if (root == null) return;
            foreach (var tm in root.GetComponentsInChildren<TextMesh>(true))
            {
                var mat = MaterialFor(tm.font);
                if (mat == null) continue;
                var r = tm.GetComponent<MeshRenderer>();
                if (r != null) r.sharedMaterial = mat;
            }
        }

        /// <summary>True if this TextMesh already uses the depth-tested material.</summary>
        public static bool IsApplied(TextMesh tm)
        {
            var r = tm != null ? tm.GetComponent<MeshRenderer>() : null;
            return r != null && r.sharedMaterial != null && r.sharedMaterial.shader != null && r.sharedMaterial.shader.name == "ZombieWaves/WorldText";
        }

        private static Material MaterialFor(Font font)
        {
            if (font == null || font.material == null) return null;
            if (materials.TryGetValue(font, out var m) && m != null) return m;
            if (template == null) template = Resources.Load<Material>(MaterialResource);
            if (template == null) { Debug.LogWarning("[WorldText] Resources/" + MaterialResource + ".mat missing"); return null; }
            m = new Material(template) { name = "WorldText (" + font.name + ")" };
            m.mainTexture = font.material.mainTexture;
            materials[font] = m;
            return m;
        }

        private static void OnFontTextureRebuilt(Font font)
        {
            if (font != null && materials.TryGetValue(font, out var m) && m != null) m.mainTexture = font.material.mainTexture;
        }
    }
}
