using System.Collections;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using ZombieWaves.Combat;
using ZombieWaves.Input;
using ZombieWaves.Interaction;
using ZombieWaves.Player;
using ZombieWaves.Rounds;
using ZombieWaves.UI;
using ZombieWaves.Weapons;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Automated test of perks and perk machines. Menu: ZombieWaves > Tests > Run Perks Play Test.
    /// Writes Temp/PerksPlayTest.txt and leaves Play mode. Nothing is saved.
    /// </summary>
    [InitializeOnLoad]
    public static class PerksPlayTest
    {
        private const string PendingKey = "ZombieWaves.PerksPlayTest.Pending";

        static PerksPlayTest()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("ZombieWaves/Tests/Run Perks Play Test")]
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
            var go = new GameObject("~PerksPlayTestRunner");
            go.hideFlags = HideFlags.DontSave;
            go.AddComponent<PerksPlayTestRunner>();
        }
    }

    [DefaultExecutionOrder(-200)]
    public class PerksPlayTestRunner : MonoBehaviour
    {
        private PlayerController player, p2;
        private PlayerHealth ph, h2;
        private PlayerPoints points;
        private PlayerPerks perks;
        private WeaponController weapons;
        private PlayerInteractor interactor;
        private PlayerHUD hud;
        private RoundManager rounds;
        private PerkMachine[] machines;
        private readonly StringBuilder report = new StringBuilder();
        private int passed, failed;

        private bool pulseInteract, holdInteract, pulseReload, holdFire;

        private void Update()
        {
            if (player != null)
            {
                var f = new PlayerInputFrame { SelectSlot = -1 };
                if (pulseInteract) { f.InteractPressed = true; f.InteractHeld = true; pulseInteract = false; }
                if (holdInteract) f.InteractHeld = true;
                if (pulseReload) { f.ReloadPressed = true; pulseReload = false; }
                if (holdFire) { f.FirePressed = true; f.FireHeld = true; }
                player.ExternalInput = f;
            }
            if (p2 != null) { p2.ExternalInput = new PlayerInputFrame { SelectSlot = -1 }; RevivePlayTest.HideFirstPersonGun(p2); }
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
            rounds = FindAnyObjectByType<RoundManager>();
            { var pum = FindAnyObjectByType<ZombieWaves.PowerUps.PowerUpManager>(); if (pum != null) pum.DropsEnabled = false; } // random power-ups would change points and ammo
            machines = FindObjectsByType<PerkMachine>();
            if (player == null || rounds == null || player.GetComponent<PlayerPerks>() == null)
            {
                Check("Scene has a player with perks and rounds", false, $"player {player != null}, rounds {rounds != null}");
                Finish(); yield break;
            }
            rounds.StopRounds();
            ph = player.GetComponent<PlayerHealth>();
            points = player.GetComponent<PlayerPoints>();
            perks = player.GetComponent<PlayerPerks>();
            weapons = player.GetComponent<WeaponController>();
            interactor = player.GetComponent<PlayerInteractor>();
            hud = player.GetComponent<PlayerHUD>();

            yield return Layout();
            yield return Prompts();
            yield return IronHide();
            yield return QuickHands();
            yield return RapidFire();
            yield return Limit();
            yield return LostWhenDowned();
            yield return SteadyMedic();
            yield return ResetOnNewGame();
            Finish();
        }

        private PerkMachine M(PerkType p) => machines.FirstOrDefault(m => m.Perk == p);

        // ------------------------------------------------------------------ tests

        private IEnumerator Layout()
        {
            Check("Four perk machines", machines.Length == 4 && M(PerkType.IronHide) && M(PerkType.QuickHands) && M(PerkType.RapidFire) && M(PerkType.SteadyMedic), $"{machines.Length}");
            Check("Prices: Iron Hide 2500, Quick Hands 3000, Rapid Fire 2000, Steady Medic 1500",
                  M(PerkType.IronHide).Cost == 2500 && M(PerkType.QuickHands).Cost == 3000 && M(PerkType.RapidFire).Cost == 2000 && M(PerkType.SteadyMedic).Cost == 1500, "");
            Check("Quick Hands is upstairs in the start building", M(PerkType.QuickHands).transform.position.y > 3.5f && M(PerkType.QuickHands).transform.position.z > 0f && M(PerkType.QuickHands).transform.position.z < 10f, M(PerkType.QuickHands).transform.position.ToString());
            Check("Iron Hide is in the street", M(PerkType.IronHide).transform.position.z < -2f && M(PerkType.IronHide).transform.position.z > -14f, M(PerkType.IronHide).transform.position.ToString());
            Check("Rapid Fire is in the town square", M(PerkType.RapidFire).transform.position.z < -14f, M(PerkType.RapidFire).transform.position.ToString());
            Check("Steady Medic is in the back alley", M(PerkType.SteadyMedic).transform.position.z > 12f, M(PerkType.SteadyMedic).transform.position.ToString());
            Check("No perks at the start", perks.Count == 0 && hud.PerksShown == "" && Mathf.Approximately(ph.Health.Max, 150f) && Mathf.Approximately(perks.BaseMaxHealth, 150f), $"{perks.Count}, max {ph.Health.Max}, base {perks.BaseMaxHealth}");
            yield return null;
        }

        private IEnumerator Prompts()
        {
            points.ResetTo(500);
            foreach (var m in machines)
            {
                yield return StandAt(m);
                string name = PlayerPerks.DisplayName(m.Perk);
                Check($"{name} machine shows name, effect and price", interactor.Prompt == $"Press F to buy {name}: {PlayerPerks.Description(m.Perk)} [Cost: {m.Cost}]", $"'{interactor.Prompt}'");
            }
            yield return StandAt(M(PerkType.SteadyMedic));
            pulseInteract = true;
            yield return Wait(0.2f);
            Check("Can't buy a perk without enough points", perks.Count == 0 && points.Points == 500, $"perks {perks.Count}, points {points.Points}");
        }

        private IEnumerator IronHide()
        {
            points.ResetTo(10000);
            ph.Health.SetMax(150f, true);
            yield return StandAt(M(PerkType.IronHide));
            pulseInteract = true;
            yield return Wait(0.2f);
            Check("Buying Iron Hide costs 2500", perks.Has(PerkType.IronHide) && points.Points == 7500, $"points {points.Points}");
            Check("Iron Hide: double health (300), topped up", Mathf.Approximately(ph.Health.Max, 300f) && Mathf.Approximately(ph.Health.Current, 300f), $"{ph.Health.Current}/{ph.Health.Max}");
            Check("HUD shows the Iron Hide icon", hud.PerksShown == "IH", $"'{hud.PerksShown}'");
            Check("Prompt says you have it", interactor.Prompt == "You have Iron Hide", $"'{interactor.Prompt}'");
            pulseInteract = true;
            yield return Wait(0.2f);
            Check("Can't buy the same perk twice", perks.Count == 1 && points.Points == 7500, $"points {points.Points}");
        }

        private IEnumerator QuickHands()
        {
            // reload time before the perk
            yield return Place(new Vector3(-3f, 3.85f, 5f), 90f);
            float before = 0f;
            yield return MeasureReload(t => before = t);
            yield return StandAt(M(PerkType.QuickHands));
            pulseInteract = true;
            yield return Wait(0.2f);
            Check("Buying Quick Hands costs 3000", perks.Has(PerkType.QuickHands) && points.Points == 4500, $"points {points.Points}");
            yield return Place(new Vector3(-3f, 3.85f, 5f), 90f);
            float after = 0f;
            yield return MeasureReload(t => after = t);
            float def = weapons.Current.Definition.reloadTime;
            Check("Quick Hands halves the reload time", Mathf.Abs(before - def) < 0.1f && Mathf.Abs(after - def / 2f) < 0.1f, $"{before:F2} s -> {after:F2} s (gun {def:F2} s)");
            Check("HUD shows both icons in order", hud.PerksShown == "IH,QH", $"'{hud.PerksShown}'");
        }

        private IEnumerator RapidFire()
        {
            yield return Place(new Vector3(-3f, 3.85f, 5f), 90f);
            float before = 0f;
            yield return MeasureShotGap(t => before = t);
            yield return StandAt(M(PerkType.RapidFire));
            pulseInteract = true;
            yield return Wait(0.2f);
            Check("Buying Rapid Fire costs 2000", perks.Has(PerkType.RapidFire) && points.Points == 2500, $"points {points.Points}");
            yield return Place(new Vector3(-3f, 3.85f, 5f), 90f);
            float after = 0f;
            yield return MeasureShotGap(t => after = t);
            float expected = weapons.Current.Definition.SecondsPerShot;
            Check("Rapid Fire shoots about a third faster", Mathf.Abs(before - expected) < expected * 0.15f && Mathf.Abs(after - expected / 1.33f) < expected * 0.15f,
                  $"gap {before:F3} s -> {after:F3} s (gun {expected:F3} s)");
        }

        private IEnumerator Limit()
        {
            points.ResetTo(5000);
            yield return StandAt(M(PerkType.SteadyMedic));
            Check("With 3 perks the 4th machine says you're full", interactor.Prompt == $"You can only carry {PlayerPerks.MaxPerks} perks", $"'{interactor.Prompt}'");
            pulseInteract = true;
            yield return Wait(0.2f);
            Check("Can't buy a 4th perk", perks.Count == 3 && !perks.Has(PerkType.SteadyMedic) && points.Points == 5000, $"perks {perks.Count}, points {points.Points}");
            Check("HUD shows three icons", hud.PerksShown == "IH,QH,RF", $"'{hud.PerksShown}'");
        }

        private IEnumerator LostWhenDowned()
        {
            yield return Place(new Vector3(-2f, 0.05f, 5f), 180f);
            ph.Health.TakeDamage(new DamageInfo(ph.Health.Current + 10f, player.transform.position, Vector3.forward, null, "test"));
            yield return Wait(0.2f);
            Check("Going down loses every perk", ph.IsDowned && perks.Count == 0 && hud.PerksShown == "", $"downed {ph.IsDowned}, perks {perks.Count}, hud '{hud.PerksShown}'");
            Check("Perk effects are gone too", Mathf.Approximately(ph.Health.Max, 150f) && Mathf.Approximately(weapons.ReloadSpeedMultiplier, 1f) && Mathf.Approximately(weapons.FireRateMultiplier, 1f),
                  $"max {ph.Health.Max}, reload x{weapons.ReloadSpeedMultiplier}, fire x{weapons.FireRateMultiplier}");
            ph.Revive();
            yield return Wait(0.2f);
            Check("Revived with normal 150 health", Mathf.Approximately(ph.Health.Current, 150f) && Mathf.Approximately(ph.Health.Max, 150f), $"{ph.Health.Current}/{ph.Health.Max}");
        }

        private IEnumerator SteadyMedic()
        {
            points.ResetTo(5000);
            yield return StandAt(M(PerkType.SteadyMedic));
            pulseInteract = true;
            yield return Wait(0.2f);
            Check("Buying Steady Medic costs 1500", perks.Has(PerkType.SteadyMedic) && points.Points == 3500, $"points {points.Points}");

            p2 = RevivePlayTest.SpawnStandIn(new Vector3(-1.5f, 0.05f, 6f), 0f);
            yield return Wait(0.3f);
            h2 = p2.GetComponent<PlayerHealth>();
            var t2 = p2.GetComponent<ReviveTarget>();
            yield return Place(new Vector3(-1.5f, 0.05f, 4.8f), 0f, 35f);
            h2.Health.TakeDamage(new DamageInfo(h2.Health.Current + 10f, p2.transform.position, Vector3.forward, null, "test"));
            yield return Wait(0.3f);
            pulseInteract = true; holdInteract = true;
            yield return Wait(1.6f);
            bool notYet = h2.IsDowned;
            yield return Wait(0.6f);
            holdInteract = false;
            Check("Steady Medic revives in 2 s instead of 4", notYet && h2.IsAliveAndStanding && t2.RevivesCompleted == 1, $"down at 1.6 s {notYet}, state {h2.State}");
            Destroy(p2.gameObject);
            p2 = null;
            yield return Wait(0.2f);
        }

        private IEnumerator ResetOnNewGame()
        {
            Check("Still has a perk before the new game", perks.Count == 1, $"{perks.Count}");
            rounds.Restart();
            yield return Wait(0.3f);
            Check("A new game clears perks", perks.Count == 0 && hud.PerksShown == "" && Mathf.Approximately(ph.Health.Max, 150f) && Mathf.Approximately(ph.Health.Current, 150f),
                  $"perks {perks.Count}, health {ph.Health.Current}/{ph.Health.Max}");
            rounds.StopRounds();
        }

        // ------------------------------------------------------------------ helpers

        private IEnumerator StandAt(PerkMachine m)
        {
            Vector3 front = m.transform.TransformPoint(new Vector3(0f, 0f, 1.0f)) + Vector3.up * 0.05f;
            float yaw = m.transform.eulerAngles.y + 180f;
            yield return Place(front, yaw, 10f);
            yield return Wait(0.1f);
        }

        private IEnumerator MeasureReload(System.Action<float> done)
        {
            var w = weapons.Current;
            w.RefillAll();
            w.AmmoInMagazine = Mathf.Max(0, w.AmmoInMagazine - 2);
            yield return Wait(0.3f);
            pulseReload = true;
            float t0 = Time.time;
            yield return null;
            while (weapons.IsReloading && Time.time - t0 < 5f) yield return null;
            done(Time.time - t0);
            yield return Wait(0.2f);
        }

        private IEnumerator MeasureShotGap(System.Action<float> done)
        {
            var w = weapons.Current;
            w.RefillAll();
            yield return Wait(0.5f);
            int ammo = w.AmmoInMagazine;
            float first = -1f, second = -1f, t0 = Time.time;
            holdFire = true;
            while (second < 0f && Time.time - t0 < 3f)
            {
                yield return null;
                if (w.AmmoInMagazine < ammo)
                {
                    ammo = w.AmmoInMagazine;
                    if (first < 0f) first = Time.time; else second = Time.time;
                }
            }
            holdFire = false;
            done(second > 0f ? second - first : -1f);
            w.RefillAll();
            yield return Wait(0.3f);
        }

        private IEnumerator Place(Vector3 pos, float yaw, float pitch = 0f)
        {
            player.Motor.Teleport(pos, Quaternion.Euler(0f, yaw, 0f));
            player.Look.SetLookRotation(yaw, pitch);
            yield return Wait(0.15f);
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
            if (ok) Debug.Log("[PerksTest] " + line); else Debug.LogError("[PerksTest] " + line);
        }

        private void Finish()
        {
            if (player != null) player.ExternalInput = null;
            string summary = $"Perks play test finished: {passed} passed, {failed} failed.";
            report.AppendLine(summary);
            System.IO.File.WriteAllText("Temp/PerksPlayTest.txt", report.ToString());
            if (failed == 0) Debug.Log("[PerksTest] " + summary); else Debug.LogError("[PerksTest] " + summary);
            EditorApplication.isPlaying = false;
        }
    }
}
