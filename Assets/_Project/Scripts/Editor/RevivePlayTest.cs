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
    /// Automated test of the revive system with a stand-in second player (a second copy of the
    /// player prefab, driven by the test). Menu: ZombieWaves > Tests > Run Revive Play Test.
    /// Writes Temp/RevivePlayTest.txt and leaves Play mode. Nothing is saved.
    /// </summary>
    [InitializeOnLoad]
    public static class RevivePlayTest
    {
        private const string PendingKey = "ZombieWaves.RevivePlayTest.Pending";
        public const string PlayerPrefabPath = PlayerPrefabBuilder.PrefabPath;

        static RevivePlayTest()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("ZombieWaves/Tests/Run Revive Play Test")]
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
            var go = new GameObject("~RevivePlayTestRunner");
            go.hideFlags = HideFlags.DontSave;
            go.AddComponent<RevivePlayTestRunner>();
        }

        /// <summary>Adds a second player next to the first, with its camera, audio and HUD switched off.</summary>
        public static PlayerController SpawnStandIn(Vector3 pos, float yaw)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
            var go = Object.Instantiate(prefab, pos, Quaternion.Euler(0f, yaw, 0f));
            go.name = "Player 2";
            var hud = go.GetComponent<PlayerHUD>();
            if (hud != null) hud.enabled = false;
            foreach (var c in go.GetComponentsInChildren<Camera>(true)) c.enabled = false;
            foreach (var a in go.GetComponentsInChildren<AudioListener>(true)) a.enabled = false;
            var body = go.GetComponent<PlayerBodyAnimator>();
            if (body != null) body.ThirdPersonVisible = true; // player 1 sees player 2's body, as online
            var pc = go.GetComponent<PlayerController>();
            pc.ExternalInput = new PlayerInputFrame { SelectSlot = -1 };
            return pc;
        }

        /// <summary>
        /// Player 2's first-person gun would float in player 1's gun camera (same layer). Online,
        /// other players have no first-person gun at all. Called every frame, as each gun swap makes a new model.
        /// </summary>
        public static void HideFirstPersonGun(PlayerController p)
        {
            int vm = LayerMask.NameToLayer("Viewmodel");
            foreach (var r in p.GetComponentsInChildren<Renderer>(true)) if (r.gameObject.layer == vm) r.forceRenderingOff = true;
        }
    }

    [DefaultExecutionOrder(-200)]
    public class RevivePlayTestRunner : MonoBehaviour
    {
        private PlayerController p1, p2;
        private PlayerHealth h1, h2;
        private PlayerPoints pts1;
        private PlayerHUD hud1;
        private ReviveTarget t1, t2;
        private PlayerReviveState rs1, rs2;
        private PlayerSpectator spec2;
        private RoundManager rounds;
        private ReviveMachine machine;
        private readonly StringBuilder report = new StringBuilder();
        private int passed, failed;

        // input for each player this frame
        private bool hold1, pulse1, hold2, pulse2, fire1, fire2;
        private Vector2 move1;

        private void Update()
        {
            if (p1 != null) p1.ExternalInput = Frame(ref pulse1, hold1, ref fire1, move1);
            var none = Vector2.zero;
            if (p2 != null) { p2.ExternalInput = Frame(ref pulse2, hold2, ref fire2, none); RevivePlayTest.HideFirstPersonGun(p2); }
        }

        private static PlayerInputFrame Frame(ref bool pulse, bool hold, ref bool fire, Vector2 move)
        {
            var f = new PlayerInputFrame { SelectSlot = -1, Move = move };
            if (pulse) { f.InteractPressed = true; f.InteractHeld = true; pulse = false; }
            if (hold) f.InteractHeld = true;
            if (fire) { f.FirePressed = true; f.FireHeld = true; fire = false; }
            return f;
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
            p1 = FindAnyObjectByType<PlayerController>();
            rounds = FindAnyObjectByType<RoundManager>();
            { var pum = FindAnyObjectByType<ZombieWaves.PowerUps.PowerUpManager>(); if (pum != null) pum.DropsEnabled = false; } // random power-ups would change points and ammo
            machine = FindAnyObjectByType<ReviveMachine>();
            if (p1 == null || rounds == null || machine == null)
            {
                Check("Scene has a player, rounds and a Revive machine", false, $"player {p1 != null}, rounds {rounds != null}, machine {machine != null}");
                Finish(); yield break;
            }
            rounds.StopRounds();
            h1 = p1.GetComponent<PlayerHealth>();
            pts1 = p1.GetComponent<PlayerPoints>();
            hud1 = p1.GetComponent<PlayerHUD>();
            t1 = p1.GetComponent<ReviveTarget>();
            rs1 = p1.GetComponent<PlayerReviveState>();

            Check("Player prefab has the revive parts", t1 != null && rs1 != null && p1.GetComponent<PlayerSpectator>() != null,
                  $"target {t1 != null}, revive state {rs1 != null}, spectator {p1.GetComponent<PlayerSpectator>() != null}");
            if (t1 == null || rs1 == null) { Finish(); yield break; }

            p2 = RevivePlayTest.SpawnStandIn(new Vector3(-1.5f, 0.05f, 6f), 0f);
            yield return Wait(0.5f);
            h2 = p2.GetComponent<PlayerHealth>();
            t2 = p2.GetComponent<ReviveTarget>();
            rs2 = p2.GetComponent<PlayerReviveState>();
            spec2 = p2.GetComponent<PlayerSpectator>();
            Check("Two players in the game", PlayerHealth.All.Count == 2 && h2.IsAliveAndStanding, $"{PlayerHealth.All.Count} players");
            Check("Camera.main is still player 1's", Camera.main != null && Camera.main.transform.IsChildOf(p1.transform), Camera.main != null ? Camera.main.name : "none");

            yield return BleedRate();
            yield return PartialReviveCancels();
            yield return FullRevive();
            yield return TeammateRevivesYou();
            yield return BleedOutToSpectator();
            yield return MachineBuysBack();
            yield return MachineRevivesDownedInPlace();
            yield return GameOverAndRestart();
            Finish();
        }

        // ------------------------------------------------------------------ bleed-out bar

        private IEnumerator BleedRate()
        {
            Check("Bleed-out time: 30 s in round 1", Mathf.Approximately(RoundRules.BleedOutTime(1), 30f), $"{RoundRules.BleedOutTime(1):F1}");
            Check("Bleed-out time: ~21 s in round 10", Mathf.Abs(RoundRules.BleedOutTime(10) - 20.8f) < 0.1f, $"{RoundRules.BleedOutTime(10):F2}");
            Check("Bleed-out time: ~14 s in round 20", Mathf.Abs(RoundRules.BleedOutTime(20) - 13.8f) < 0.1f, $"{RoundRules.BleedOutTime(20):F2}");
            Check("Bleed-out time never under 8 s", Mathf.Approximately(RoundRules.BleedOutTime(80), 8f), $"{RoundRules.BleedOutTime(80):F1}");
            bool falling = true;
            for (int r = 1; r < 60; r++) if (RoundRules.BleedOutTime(r + 1) > RoundRules.BleedOutTime(r)) falling = false;
            Check("Bleed-out time gets shorter every round", falling, "rounds 1-60");

            rounds.SkipToRound(1); rounds.StopRounds();
            yield return Place(p1, new Vector3(-1.5f, 0.05f, 7.3f), 180f, 35f);
            Down(h2);
            yield return Wait(1.0f);
            Check("Downed in round 1: bar lasts 30 s", h2.IsDowned && Mathf.Approximately(h2.BleedOutTime, 30f), $"state {h2.State}, {h2.BleedOutTime:F1} s");
            Check("Bar drains gradually", h2.BleedOutFraction > 0.94f && h2.BleedOutFraction < 0.985f, $"{h2.BleedOutFraction:F3} after 1 s");
            Check("Revive zone switches on while down", ZoneOn(p2), "on");
            Check("Your HUD marks the downed teammate", hud1.TeammateMarkersShown == 1, $"{hud1.TeammateMarkersShown} markers");
            Check("Standing player has no bleed bar", !hud1.BleedBarVisible, "hidden");

            h2.Revive();
            yield return Wait(0.3f);
            Check("Revive zone off when standing", !ZoneOn(p2), "off");
            rounds.SkipToRound(10); rounds.StopRounds();
            Down(h2);
            yield return Wait(2.0f);
            Check("Downed in round 10: bar lasts ~21 s", Mathf.Abs(h2.BleedOutTime - 20.8f) < 0.1f, $"{h2.BleedOutTime:F2} s");
            float expect = 1f - 2f / h2.BleedOutTime;
            Check("Bar drains faster in round 10", Mathf.Abs(h2.BleedOutFraction - expect) < 0.02f && h2.BleedOutFraction < 1f - 2f / 30f,
                  $"{h2.BleedOutFraction:F3} after 2 s (round 1 would be {1f - 2f / 30f:F3})");
        }

        // ------------------------------------------------------------------ revive by holding F

        private IEnumerator PartialReviveCancels()
        {
            yield return Place(p1, new Vector3(-1.5f, 0.05f, 7.3f), 180f, 35f);
            yield return Wait(0.2f);
            var interactor = p1.GetComponent<PlayerInteractor>();
            Check("Looking at a downed teammate: \"Hold F to revive\"", interactor.Prompt == "Hold F to revive", interactor.Prompt ?? "no prompt");

            var weapons = p1.GetComponent<WeaponController>();
            var viewmodel = p1.GetComponentInChildren<WeaponViewmodel>();
            var body = p1.GetComponent<PlayerBodyAnimator>();
            int magBefore = weapons.Current.AmmoInMagazine;
            Vector3 posBefore = p1.transform.position;
            float eyeBefore = p1.Look.Camera.transform.parent.localPosition.y;
            float bleedBefore = h2.BleedOutRemaining;

            pulse1 = true; hold1 = true;
            yield return Wait(0.6f);
            move1 = Vector2.up; fire1 = true;
            yield return Wait(0.9f);
            Check("Holding F starts the revive", t2.Reviver == p1 && rs1.IsReviving, $"reviver {(t2.Reviver != null ? t2.Reviver.name : "none")}");
            Check("Hold bar fills over 4 s", Mathf.Abs(interactor.HoldProgress - 1.5f / 4f) < 0.06f, $"{interactor.HoldProgress:F2} after 1.5 s");
            Check("Prompt says Reviving...", interactor.Prompt == "Reviving...", interactor.Prompt ?? "none");
            Check("Bleed-out bar paused while being revived", h2.BeingRevived && Mathf.Abs(h2.BleedOutRemaining - bleedBefore) < 0.15f,
                  $"{bleedBefore:F2} -> {h2.BleedOutRemaining:F2}");
            Check("Reviver can't walk", Vector3.Distance(posBefore, p1.transform.position) < 0.05f, $"moved {Vector3.Distance(posBefore, p1.transform.position):F2} m");
            Check("Reviver can't shoot", weapons.Current.AmmoInMagazine == magBefore && weapons.ReviveBusy, $"mag {magBefore} -> {weapons.Current.AmmoInMagazine}");
            Check("Reviver's gun is lowered out of view", viewmodel != null && viewmodel.GunLoweredForRevive, "lowered");
            Check("Reviver's camera kneels", p1.Look.Camera.transform.parent.localPosition.y < eyeBefore - 0.3f, $"eye {eyeBefore:F2} -> {p1.Look.Camera.transform.parent.localPosition.y:F2}");
            Check("Reviver's body plays the kneeling revive", body != null && body.PlayingRevive && body.State == PlayerBodyAnimator.BodyState.Reviving, body != null ? body.State.ToString() : "no body");
            Check("Downed player is held still while revived", p2.Motor.HeldStill, "held");
            Check("Only one teammate can revive at a time", !t2.CanInteract(p2) , "the downed player can't revive themself");

            hold1 = false; move1 = Vector2.zero;
            yield return Wait(0.4f);
            Check("Letting go cancels the revive", t2.Reviver == null && t2.Progress == 0f && h2.IsDowned, $"reviver {(t2.Reviver != null ? "set" : "none")}, state {h2.State}");
            Check("Reviver gets the gun back", !weapons.ReviveBusy && !rs1.IsReviving && !p1.Motor.Reviving, "busy cleared");
            float b1 = h2.BleedOutRemaining;
            yield return Wait(0.5f);
            Check("Bar drains again after letting go", h2.BleedOutRemaining < b1 - 0.4f, $"{b1:F2} -> {h2.BleedOutRemaining:F2}");
            yield return Wait(1.2f);
            Check("Reviver stands back up", body == null || body.State == PlayerBodyAnimator.BodyState.Upright, body != null ? body.State.ToString() : "");
        }

        private IEnumerator FullRevive()
        {
            var inv2 = p2.GetComponent<WeaponInventory>();
            pulse1 = true; hold1 = true;
            yield return Wait(3.7f);
            Check("Not revived before 4 s", h2.IsDowned, $"state {h2.State}");
            yield return Wait(0.6f);
            hold1 = false;
            Check("Holding F for 4 s revives", h2.IsAliveAndStanding && t2.RevivesCompleted == 1, $"state {h2.State}, revives {t2.RevivesCompleted}");
            Check("Revived with full health", Mathf.Approximately(h2.Health.Current, h2.Health.Max), $"{h2.Health.Current}/{h2.Health.Max}");
            yield return Wait(0.3f);
            Check("Revived teammate gets their guns back", !p2.GetComponent<WeaponController>().InLastStand, inv2.Current.Definition.displayName);
            Check("Revived teammate can move again", !p2.Motor.HeldStill && !p2.Motor.Downed, "free");
            Check("Reviver is free again", !p1.GetComponent<WeaponController>().ReviveBusy && !p1.Motor.Reviving, "free");
            Check("Marker gone", hud1.TeammateMarkersShown == 0, $"{hud1.TeammateMarkersShown}");
        }

        private IEnumerator TeammateRevivesYou()
        {
            // the other way round: player 1 goes down, player 2 revives them
            yield return Place(p2, new Vector3(-1.5f, 0.05f, 4.8f), 0f, 35f);
            yield return Place(p1, new Vector3(-1.5f, 0.05f, 6f), 180f, 0f);
            Down(h1);
            yield return Wait(0.6f);
            Check("Your own bleed-out bar shows when down", hud1.BleedBarVisible && hud1.BleedBarShown > 0.9f && hud1.BleedBarShown < 1f, $"{hud1.BleedBarShown:F3}");
            Check("Downed players can't revive anyone", p1.GetComponent<PlayerInteractor>().Focus == null, "no focus");
            pulse2 = true; hold2 = true;
            yield return Wait(1.0f);
            float shown = hud1.BleedBarShown;
            yield return Wait(0.5f);
            Check("Your bar holds while a teammate revives you", h1.BeingRevived && Mathf.Abs(hud1.BleedBarShown - shown) < 0.01f, $"{shown:F3} -> {hud1.BleedBarShown:F3}");
            yield return Wait(3.0f);
            hold2 = false;
            Check("Player 2 revived player 1", h1.IsAliveAndStanding && !hud1.BleedBarVisible, $"state {h1.State}");
            yield return Wait(0.3f);
        }

        // ------------------------------------------------------------------ bleed out -> spectator

        private IEnumerator BleedOutToSpectator()
        {
            yield return Place(p2, new Vector3(-1.5f, 0.05f, 6f), 0f, 0f);
            yield return Place(p1, new Vector3(-3.5f, 0.05f, 5f), 90f, 0f);
            rounds.SkipToRound(60); rounds.StopRounds(); // shortest bar: 8 s
            Down(h2);
            yield return Wait(0.2f);
            Check("Round 60 bar is 8 s", Mathf.Approximately(h2.BleedOutTime, 8f), $"{h2.BleedOutTime:F1}");
            yield return Wait(8.2f);
            Check("Bar runs out: dead", h2.IsDead, $"state {h2.State}");
            yield return Wait(0.3f);
            Check("Dead player spectates", spec2.IsSpectating && spec2.Target == h1, $"spectating {spec2.IsSpectating}, target {(spec2.Target != null ? spec2.Target.name : "none")}");
            int visible = p2.GetComponentsInChildren<Renderer>().Count(r => r.enabled);
            Check("Dead player's body and gun disappear", visible == 0, $"{visible} renderers on");
            Check("Dead player stops colliding", !p2.GetComponent<CharacterController>().enabled, "controller off");
            var cam2 = spec2.CameraTransform;
            float dist = cam2 != null ? Vector3.Distance(cam2.position, p1.transform.position + Vector3.up * 1.6f) : 99f;
            float look = cam2 != null ? Vector3.Dot(cam2.forward, Vector3.ProjectOnPlane(p1.transform.forward, Vector3.up).normalized) : -1f;
            Check("Spectator camera follows the teammate from behind", dist < 3.5f && look > 0.7f, $"{dist:F2} m away, facing {look:F2}");
            p1.Motor.Teleport(new Vector3(-3f, 0.05f, 3f), Quaternion.Euler(0f, 0f, 0f));
            yield return Wait(0.2f);
            dist = Vector3.Distance(cam2.position, p1.transform.position + Vector3.up * 1.6f);
            Check("Spectator camera keeps following", dist < 3.5f, $"{dist:F2} m away");
            fire2 = true;
            yield return Wait(0.2f);
            Check("Fire with one teammate left keeps watching them", spec2.Target == h1, spec2.Target != null ? spec2.Target.name : "none");
            Check("Zombies ignore the dead player", !h2.IsAliveAndStanding, "not a target");
            Check("No marker for a dead teammate", hud1.TeammateMarkersShown == 0, $"{hud1.TeammateMarkersShown}");
            Check("A dead player can't be revived by hand", !t2.CanInteract(p1), "machine only");

            rounds.BeginGame();
            yield return Wait(0.5f);
            Check("One player standing: the game goes on", rounds.CurrentPhase != RoundManager.Phase.GameOver, $"phase {rounds.CurrentPhase}");
            rounds.StopRounds();
        }

        // ------------------------------------------------------------------ revive machine

        private IEnumerator MachineBuysBack()
        {
            var interactor = p1.GetComponent<PlayerInteractor>();
            Vector3 front = machine.transform.position + machine.transform.forward * 1.0f;
            yield return Place(p1, front + Vector3.up * 0.05f, machine.transform.eulerAngles.y + 180f, 10f);
            yield return Wait(0.2f);
            Check("Machine is in the start room's north-east corner", Vector3.Distance(machine.transform.position, ReviveBuilder.MachinePosition) < 0.01f, machine.transform.position.ToString());
            Check("Machine prompt shows the price", interactor.Prompt == "Press F to revive your team [Cost: 1500]", interactor.Prompt ?? "none");

            pts1.ResetTo(1000);
            pulse1 = true;
            yield return Wait(0.3f);
            Check("Can't buy with 1000 points", pts1.Points == 1000 && h2.IsDead && machine.UseCount == 0, $"points {pts1.Points}, state {h2.State}");

            pts1.ResetTo(5000);
            pulse1 = true;
            yield return Wait(0.4f);
            Check("Buying a revive costs 1500", pts1.Points == 3500 && machine.UseCount == 1, $"points {pts1.Points}");
            Check("Dead teammate comes back with full health", h2.IsAliveAndStanding && Mathf.Approximately(h2.Health.Current, h2.Health.Max), $"state {h2.State}");
            float d = Vector3.Distance(p2.transform.position, machine.transform.position);
            Check("They come back at the machine", d < 2f, $"{d:F2} m from it");
            var inv2 = p2.GetComponent<WeaponInventory>();
            Check("They come back with the starting pistol", inv2.Current != null && inv2.Current.Definition.weaponClass == WeaponClass.Pistol, inv2.Current != null ? inv2.Current.Definition.displayName : "none");
            Check("Spectating ends", !spec2.IsSpectating, "off");
            int visible = p2.GetComponentsInChildren<Renderer>().Count(r => r.enabled);
            Check("Their body is back", visible > 0 && p2.GetComponent<CharacterController>().enabled, $"{visible} renderers");
            var cam2 = p2.Look.Camera.transform;
            Check("Their camera is back in their head", cam2.localPosition.sqrMagnitude < 0.0001f, cam2.localPosition.ToString("F3"));

            yield return Wait(0.2f);
            Check("With nobody down the machine is idle", interactor.Prompt == "Revive machine: your team is all standing", interactor.Prompt ?? "none");
            pulse1 = true;
            yield return Wait(0.3f);
            Check("No charge when nobody needs it", pts1.Points == 3500 && machine.UseCount == 1, $"points {pts1.Points}");
        }

        private IEnumerator MachineRevivesDownedInPlace()
        {
            yield return Place(p2, new Vector3(-3f, 0.05f, 6f), 0f, 0f);
            Down(h2);
            yield return Wait(0.3f);
            Vector3 at = p2.transform.position;
            pulse1 = true;
            yield return Wait(0.3f);
            Check("Machine also revives downed teammates", h2.IsAliveAndStanding && pts1.Points == 2000, $"state {h2.State}, points {pts1.Points}");
            Check("A downed teammate gets up where they are", Vector3.Distance(p2.transform.position, at) < 0.3f, $"{Vector3.Distance(p2.transform.position, at):F2} m");
        }

        // ------------------------------------------------------------------ game over

        private IEnumerator GameOverAndRestart()
        {
            yield return Place(p1, new Vector3(-4f, 0.05f, 6f), 0f, 0f);
            Down(h2);
            yield return Wait(0.1f);
            h2.BleedOutNow();
            rounds.BeginGame();
            yield return Wait(0.3f);
            Check("One dead, one standing: no game over", rounds.CurrentPhase != RoundManager.Phase.GameOver, $"phase {rounds.CurrentPhase}");
            Down(h1);
            yield return Wait(0.3f);
            Check("Last player down: game over", rounds.CurrentPhase == RoundManager.Phase.GameOver, $"phase {rounds.CurrentPhase}");
            rounds.Restart();
            yield return Wait(0.5f);
            Check("New game brings everyone back", h1.IsAliveAndStanding && h2.IsAliveAndStanding && !spec2.IsSpectating, $"p1 {h1.State}, p2 {h2.State}");
            rounds.StopRounds();
        }

        // ------------------------------------------------------------------ helpers

        private static void Down(PlayerHealth h) =>
            h.Health.TakeDamage(new DamageInfo(h.Health.Current + 10f, h.transform.position, Vector3.forward, null, "test"));

        private static bool ZoneOn(PlayerController p)
        {
            var z = p.transform.Find("ReviveZone");
            var c = z != null ? z.GetComponent<Collider>() : null;
            return c != null && c.enabled;
        }

        private static IEnumerator Place(PlayerController p, Vector3 pos, float yaw, float pitch)
        {
            p.Motor.Teleport(pos, Quaternion.Euler(0f, yaw, 0f));
            p.Look.SetLookRotation(yaw, pitch);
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
            if (ok) Debug.Log("[ReviveTest] " + line); else Debug.LogError("[ReviveTest] " + line);
        }

        private void Finish()
        {
            if (p1 != null) p1.ExternalInput = null;
            string summary = $"Revive play test finished: {passed} passed, {failed} failed.";
            report.AppendLine(summary);
            System.IO.File.WriteAllText("Temp/RevivePlayTest.txt", report.ToString());
            if (failed == 0) Debug.Log("[ReviveTest] " + summary); else Debug.LogError("[ReviveTest] " + summary);
            EditorApplication.isPlaying = false;
        }
    }
}
