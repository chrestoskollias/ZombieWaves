using UnityEditor;
using UnityEngine;

namespace ZombieWaves.EditorTools
{
    /// <summary>Makes sure the project has the physics/render layers the game uses.</summary>
    public static class ProjectLayers
    {
        public static readonly string[] Required = { "Player", "Viewmodel", "Enemy", "Interactable", "Ragdoll" };

        [MenuItem("ZombieWaves/Setup/Ensure Layers")]
        public static void Ensure()
        {
            var tagManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var layers = tagManager.FindProperty("layers");
            foreach (var name in Required)
            {
                if (LayerMask.NameToLayer(name) >= 0) continue;
                for (int i = 6; i < 32; i++)
                {
                    var p = layers.GetArrayElementAtIndex(i);
                    if (string.IsNullOrEmpty(p.stringValue))
                    {
                        p.stringValue = name;
                        Debug.Log($"[ProjectLayers] Added layer '{name}' at index {i}.");
                        break;
                    }
                }
            }
            tagManager.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }

        public static int Layer(string name)
        {
            int l = LayerMask.NameToLayer(name);
            if (l < 0) { Ensure(); l = LayerMask.NameToLayer(name); }
            return l;
        }
    }
}
