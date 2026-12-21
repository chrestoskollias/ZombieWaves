using System.IO;
using UnityEditor;
using UnityEngine;
using ZombieWaves.Input;
using ZombieWaves.Player;
using ZombieWaves.Rounds;
using ZombieWaves.Weapons;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Play-mode helpers for looking at the first-person gun and hands: give a gun, render the player's view
    /// (world + viewmodel camera) and side / top / front views of the viewmodel layer. Pictures go to Temp/Arms.
    /// Used while tuning hand poses and by the reload play test's contact sheets.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class ViewmodelShots
    {
        public const string Folder = "Temp/Arms";

        public static PlayerController Player => Object.FindAnyObjectByType<PlayerController>();

        /// <summary>Quiet arena (no rounds, no drops), player in the start room looking at the far wall, gun in hand.</summary>
        public static void Setup(string weaponAsset, bool aim = false)
        {
            var player = Player;
            var rounds = Object.FindAnyObjectByType<RoundManager>();
            if (rounds != null) { rounds.StopRounds(); rounds.Spawner.DespawnAll(); }
            var pum = Object.FindAnyObjectByType<ZombieWaves.PowerUps.PowerUpManager>();
            if (pum != null) pum.DropsEnabled = false;
            player.Motor.Teleport(new Vector3(0f, 0.05f, 8.5f), Quaternion.Euler(0f, 180f, 0f));
            player.Look.SetLookRotation(180f, 0f);
            player.ExternalInput = new PlayerInputFrame { SelectSlot = -1, AimHeld = aim };
            var inv = player.GetComponentInChildren<WeaponInventory>();
            var def = AssetDatabase.LoadAssetAtPath<WeaponDefinition>($"Assets/_Project/ScriptableObjects/Weapons/{weaponAsset}.asset");
            inv.Select(inv.Give(def), true);
        }

        public static void Input(PlayerInputFrame f) => Player.ExternalInput = f;

        /// <summary>The player's view as the game draws it (main camera with the viewmodel camera stacked on top).</summary>
        public static string View(string name, int w = 1280, int h = 720)
        {
            var cam = Player.Look.Camera;
            var vm = cam.transform.Find("ViewmodelCamera").GetComponent<Camera>();
            var rt = new RenderTexture(w, h, 24) { antiAliasing = 4 };
            cam.targetTexture = rt; vm.targetTexture = rt;
            try { cam.Render(); return Save(rt, name); }
            finally { cam.targetTexture = null; vm.targetTexture = null; Object.DestroyImmediate(rt); }
        }

        /// <summary>The viewmodel layer seen from outside: right side, top and front (grey background).</summary>
        public static void Orbit(string name, float distance = 1.1f)
        {
            var cam = Player.Look.Camera.transform;
            var go = new GameObject("ViewmodelShotsCam");
            var c = go.AddComponent<Camera>();
            c.cullingMask = 1 << LayerMask.NameToLayer("Viewmodel");
            c.clearFlags = CameraClearFlags.SolidColor;
            c.backgroundColor = new Color(0.5f, 0.55f, 0.6f);
            c.nearClipPlane = 0.01f;
            c.fieldOfView = 40f;
            var rt = new RenderTexture(900, 600, 24) { antiAliasing = 4 };
            c.targetTexture = rt;
            try
            {
                Vector3 centre = cam.TransformPoint(new Vector3(0.05f, -0.2f, 0.2f));
                string[] names = { "right", "top", "front", "left" };
                Vector3[] dirs = { cam.right, cam.up, cam.forward, -cam.right };
                Vector3[] ups = { cam.up, cam.forward, cam.up, cam.up };
                for (int i = 0; i < names.Length; i++)
                {
                    go.transform.position = centre + dirs[i] * distance;
                    go.transform.rotation = Quaternion.LookRotation(-dirs[i], ups[i]);
                    c.Render();
                    Save(rt, $"{name}_{names[i]}");
                }
            }
            finally { Object.DestroyImmediate(go); Object.DestroyImmediate(rt); }
        }

        // ------------------------------------------------------------------ reload sheets

        private static float[] sheetAt;
        private static int sheetNext;
        private static string sheetName;
        private static bool sheetOrbit;
        private static int sheetShell;
        /// <summary>True while a reload sheet is still being captured.</summary>
        public static bool SheetBusy => sheetAt != null;

        /// <summary>
        /// Empties (or tops up, for a tactical reload) the gun, starts a reload and captures the view at each
        /// reload progress in <paramref name="at"/> (0..1; for a shell-by-shell reload, of the first shell).
        /// Time runs slowed down so the frames land close to the asked points.
        /// </summary>
        public static void ReloadSheet(string name, float[] at, bool empty = true, bool orbit = true, float timeScale = 0.1f)
        {
            var w = Player.GetComponentInChildren<WeaponController>();
            w.Current.AmmoInMagazine = empty ? 0 : 1;
            w.Current.ReserveAmmo = w.Current.Definition.maxReserveAmmo;
            Input(new PlayerInputFrame { SelectSlot = -1, ReloadPressed = true });
            sheetAt = at; sheetNext = 0; sheetName = name; sheetOrbit = orbit; sheetShell = 0;
            Time.timeScale = timeScale;
            EditorApplication.update -= SheetUpdate;
            EditorApplication.update += SheetUpdate;
        }

        private static void SheetUpdate()
        {
            if (!EditorApplication.isPlaying || sheetAt == null) { Stop(); return; }
            var w = Player.GetComponentInChildren<WeaponController>();
            Input(new PlayerInputFrame { SelectSlot = -1 });
            float p = w.ReloadProgress;
            if (w.IsReloading && sheetNext < sheetAt.Length && p >= sheetAt[sheetNext])
            {
                string n = $"{sheetName}_{sheetNext:00}_{Mathf.RoundToInt(p * 100f):000}";
                View(n);
                if (sheetOrbit) Orbit(n);
                sheetNext++;
            }
            if (sheetNext >= sheetAt.Length) Stop();
            void Stop()
            {
                EditorApplication.update -= SheetUpdate;
                sheetAt = null;
                Time.timeScale = 1f;
            }
        }

        private static string Save(RenderTexture rt, string name)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            Directory.CreateDirectory(Folder);
            string path = $"{Folder}/{name}.png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            return path;
        }
    }
}
