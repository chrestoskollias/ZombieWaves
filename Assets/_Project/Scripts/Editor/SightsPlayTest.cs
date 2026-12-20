using System.Collections;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using ZombieWaves.Input;
using ZombieWaves.Player;
using ZombieWaves.Rounds;
using ZombieWaves.UI;
using ZombieWaves.Weapons;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Automated test of aiming down sights: for every gun the front sight's tip must sit centred
    /// in the rear notch, exactly on the screen centre where the bullets go, and the hip crosshair
    /// must hide while aiming and come back after.
    /// Menu: ZombieWaves > Tests > Run Sights Play Test. Writes Temp/SightsPlayTest.txt.
    /// </summary>
    [InitializeOnLoad]
    public static class SightsPlayTest
    {
        private const string PendingKey = "ZombieWaves.SightsPlayTest.Pending";

        static SightsPlayTest()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("ZombieWaves/Tests/Run Sights Play Test")]
        public static void Run()
        {
            if (EditorApplication.isPlaying) { StartRunner(); return; }
            SessionState.SetBool(PendingKey, true);
            EditorApplication.isPlaying = true;
        }

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(PendingKey, false))
            {
                SessionState.SetBool(PendingKey, false);
                StartRunner();
            }
        }

        private static void StartRunner()
        {
            var go = new GameObject("~SightsPlayTestRunner");
            go.hideFlags = HideFlags.DontSave;
            go.AddComponent<SightsPlayTestRunner>();
        }
    }

    [DefaultExecutionOrder(-200)]
    public class SightsPlayTestRunner : MonoBehaviour
    {
        private static readonly string[] Guns =
        {
            "WPN_Pistol", "WPN_SMG", "WPN_Shotgun", "WPN_AssaultRifle", "WPN_LMG", "WPN_ArcCaster",
            "WPN_Pistol_Upgraded", "WPN_AssaultRifle_Upgraded",
        };

        private PlayerController player;
        private WeaponController weapons;
        private WeaponInventory inventory;
        private WeaponViewmodel viewmodel;
        private PlayerHUD hud;
        private Camera mainCam, vmCam;
        private readonly StringBuilder report = new StringBuilder();
        private int passed, failed;
        private bool aim;

        private void Update()
        {
            if (player != null) player.ExternalInput = new PlayerInputFrame { SelectSlot = -1, AimHeld = aim };
        }

        private IEnumerator Start()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (s.isLoaded && s.name != "Arena01" && s != gameObject.scene)
                    foreach (var r in s.GetRootGameObjects()) r.SetActive(false);
            }
            yield return null;
            player = FindAnyObjectByType<PlayerController>();
            var rounds = FindAnyObjectByType<RoundManager>();
            { var pum = FindAnyObjectByType<ZombieWaves.PowerUps.PowerUpManager>(); if (pum != null) pum.DropsEnabled = false; }
            if (player == null || rounds == null)
            {
                Check("Scene has a player and rounds", false, $"player {player != null}, rounds {rounds != null}");
                Finish(); yield break;
            }
            rounds.StopRounds();
            rounds.Spawner.DespawnAll();
            weapons = player.GetComponent<WeaponController>();
            inventory = player.GetComponentInChildren<WeaponInventory>();
            viewmodel = player.GetComponentInChildren<WeaponViewmodel>();
            hud = player.GetComponent<PlayerHUD>();
            mainCam = player.Look.Camera;
            var vmT = viewmodel != null && viewmodel.transform.parent != null ? viewmodel.transform.parent.Find("ViewmodelCamera") : null;
            vmCam = vmT != null ? vmT.GetComponent<Camera>() : null;
            Check("Player has weapons, viewmodel, HUD and both cameras", weapons != null && inventory != null && viewmodel != null && hud != null && mainCam != null && vmCam != null,
                  $"weapons {weapons != null}, inventory {inventory != null}, viewmodel {viewmodel != null}, hud {hud != null}, cam {mainCam != null}, vm cam {vmCam != null}");
            if (vmCam == null || inventory == null) { Finish(); yield break; }
            Check("Gun camera looks from the same spot as the main camera", Vector3.Distance(vmCam.transform.position, mainCam.transform.position) < 0.001f && Quaternion.Angle(vmCam.transform.rotation, mainCam.transform.rotation) < 0.05f,
                  $"{Vector3.Distance(vmCam.transform.position, mainCam.transform.position) * 1000f:F2} mm, {Quaternion.Angle(vmCam.transform.rotation, mainCam.transform.rotation):F3} deg");

            player.Motor.Teleport(new Vector3(0f, 0.05f, -29.5f), Quaternion.Euler(0f, 180f, 0f));
            player.Look.SetLookRotation(180f, 0f);
            yield return Wait(0.5f);

            foreach (var gun in Guns) yield return CheckGun(gun);
            Finish();
        }

        private IEnumerator CheckGun(string asset)
        {
            var def = AssetDatabase.LoadAssetAtPath<WeaponDefinition>("Assets/_Project/ScriptableObjects/Weapons/" + asset + ".asset");
            if (def == null) { Check(asset + ": weapon asset exists", false, "missing"); yield break; }
            string n = def.displayName;
            aim = false;
            int slot = inventory.IndexOf(def);
            if (slot < 0) slot = inventory.Give(def);
            inventory.Select(slot, true);
            yield return Wait(Mathf.Max(0.8f, def.equipTime + 0.4f));
            Check($"{n}: crosshair shows from the hip", hud.CrosshairShown > 0.95f, $"{hud.CrosshairShown:F2}");

            aim = true;
            yield return Wait(def.adsTime + 0.6f);
            Check($"{n}: fully aimed", weapons.AimAmount > 0.99f, $"{weapons.AimAmount:F2}");
            Check($"{n}: crosshair hides while aiming down sights", hud.CrosshairShown < 0.05f, $"{hud.CrosshairShown:F2}");

            var model = viewmodel.transform.childCount > 0 ? FindModel() : null;
            var dot = model != null ? model.Find("IronSights/FrontDot") : null;
            var earL = model != null ? model.Find("IronSights/RearEarL") : null;
            var earR = model != null ? model.Find("IronSights/RearEarR") : null;
            Check($"{n}: gun has a front sight with a bright tip and a notched rear sight", dot != null && earL != null && earR != null && model.Find("SightRear") == null,
                  $"dot {dot != null}, ears {earL != null && earR != null}");
            if (dot == null || earL == null || earR == null) { aim = false; yield break; }

            // measure over half a second of standing still: the sight picture must stay put
            float worstDot = 0f, worstAngle = 0f, highestEar = float.MinValue;
            bool notchStraddles = true;
            Vector2 c = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            float end = Time.time + 0.5f;
            while (Time.time < end)
            {
                yield return new WaitForEndOfFrame();
                Vector3 tip = dot.TransformPoint(new Vector3(0f, 0.5f, 0f));
                Vector3 s = vmCam.WorldToScreenPoint(tip);
                worstDot = Mathf.Max(worstDot, Vector2.Distance(new Vector2(s.x, s.y), c));
                worstAngle = Mathf.Max(worstAngle, Vector3.Angle(tip - mainCam.transform.position, mainCam.transform.forward));
                Vector3 l = vmCam.WorldToScreenPoint(earL.TransformPoint(new Vector3(0.5f, 0.5f, -0.5f)));
                Vector3 r = vmCam.WorldToScreenPoint(earR.TransformPoint(new Vector3(-0.5f, 0.5f, -0.5f)));
                highestEar = Mathf.Max(highestEar, Mathf.Max(l.y, r.y) - c.y);
                if (!(l.x < c.x - 3f && r.x > c.x + 3f)) notchStraddles = false;
            }
            Check($"{n}: front sight tip sits on the screen centre (where bullets go)", worstDot <= 3f, $"worst {worstDot:F1} px off, {worstAngle:F2} deg from the aim line");
            Check($"{n}: rear sight doesn't cover the aim point", highestEar <= 3f, $"ear tops {highestEar:F1} px from centre");
            Check($"{n}: the tip shows through the rear notch", notchStraddles, notchStraddles ? "gap either side" : "notch not around the centre");

            aim = false;
            yield return Wait(def.adsTime + 0.5f);
            Check($"{n}: crosshair comes back after aiming", hud.CrosshairShown > 0.95f, $"{hud.CrosshairShown:F2}");
        }

        private Transform FindModel()
        {
            foreach (Transform t in viewmodel.transform)
                if (t.gameObject.activeSelf && t.Find("Muzzle") != null) return t;
            return null;
        }

        private static IEnumerator Wait(float seconds)
        {
            float end = Time.time + seconds;
            while (Time.time < end) yield return null;
        }

        private void Check(string name, bool ok, string detail)
        {
            passed += ok ? 1 : 0;
            failed += ok ? 0 : 1;
            string line = $"{(ok ? "PASS" : "FAIL")}  {name}  ({detail})";
            report.AppendLine(line);
            if (ok) Debug.Log("[SightsTest] " + line); else Debug.LogError("[SightsTest] " + line);
        }

        private void Finish()
        {
            if (player != null) player.ExternalInput = null;
            string summary = $"Sights play test finished: {passed} passed, {failed} failed.";
            report.AppendLine(summary);
            System.IO.File.WriteAllText("Temp/SightsPlayTest.txt", report.ToString());
            if (failed == 0) Debug.Log("[SightsTest] " + summary); else Debug.LogError("[SightsTest] " + summary);
            EditorApplication.isPlaying = false;
        }
    }
}
