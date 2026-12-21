using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using ZombieWaves.Interaction;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Wall-buy prices (COD style, by how strong each gun is) and the near-only name plates.
    /// Menu: ZombieWaves > Setup > Apply Wall-Buy Prices. Updates the guns already on the wall in Arena01.
    /// Phase1ContentBuilder uses the same table, so a full rebuild keeps the prices.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class WallBuyBuilder
    {
        private const string ArenaPath = "Assets/_Project/Scenes/Arena01.unity";

        // Damage per second: M1911 280, Benelli M4 ~280 (224 a shot, close range), Uzi 368, M4 Carbine 412, AK-74 420 (harder hitting,
        // more recoil), M249 460 (100 round belt). The Arc Caster (chains to nearby zombies) and the M107 are Mystery Box only.
        // Ammo is half price.
        public static readonly Dictionary<string, int> Prices = new Dictionary<string, int>
        {
            { "pistol", 500 },
            { "smg", 1000 },
            { "shotgun", 1200 },
            { "assault_rifle", 1400 },
            { "lmg", 1750 },
            { "ak74", 1500 },
            { "arc_caster", 2500 },
            { "m107", 3000 },
            { "rpg7", 3000 },
        };

        public static int PriceFor(string weaponId) => weaponId != null && Prices.TryGetValue(weaponId, out int p) ? p : 1000;

        /// <summary>Sets the price and the near-only name plate on one wall gun.</summary>
        public static void Configure(WeaponPickup pickup)
        {
            var label = pickup.transform.Find("Label");
            var tm = label != null ? label.GetComponent<TextMesh>() : null;
            if (tm != null)
            {
                var c = tm.color; c.a = 0f; tm.color = c;
                // the gun faces into the room with a 180 turn, which left the text mirrored: turn it back
                label.localRotation = Quaternion.Euler(0f, 180f, 0f);
                label.gameObject.SetActive(false); // hidden until the player walks up
            }
            var so = new SerializedObject(pickup);
            so.FindProperty("cost").intValue = PriceFor(pickup.Weapon != null ? pickup.Weapon.weaponId : null);
            so.FindProperty("nameLabel").objectReferenceValue = tm;
            so.FindProperty("showNameDistance").floatValue = 1.8f; // only the gun you're standing at, not its neighbours
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        [MenuItem("ZombieWaves/Setup/Apply Wall-Buy Prices")]
        public static void Apply()
        {
            Scene arena = SceneManager.GetSceneByPath(ArenaPath);
            if (!arena.IsValid() || !arena.isLoaded) arena = EditorSceneManager.OpenScene(ArenaPath, OpenSceneMode.Additive);
            int n = 0;
            foreach (var r in arena.GetRootGameObjects())
                foreach (var p in r.GetComponentsInChildren<WeaponPickup>(true)) { Configure(p); n++; }
            EditorSceneManager.MarkSceneDirty(arena);
            EditorSceneManager.SaveScene(arena);
            Debug.Log($"[WallBuy] Priced {n} wall guns.");
        }
    }
}
