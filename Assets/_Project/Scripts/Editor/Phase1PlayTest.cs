using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using ZombieWaves.Input;
using ZombieWaves.Combat;
using ZombieWaves.Interaction;
using ZombieWaves.Level;
using ZombieWaves.Player;
using ZombieWaves.Weapons;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Automated Phase 1 play test. Menu: ZombieWaves > Tests > Run Phase 1 Play Test.
    /// Enters Play mode, drives the player with simulated input (no keyboard needed)
    /// and prints PASS / FAIL lines to the Console, then leaves Play mode.
    /// Nothing it does in Play mode is saved.
    /// </summary>
    [InitializeOnLoad]
    public static class Phase1PlayTest
    {
        private const string PendingKey = "ZombieWaves.Phase1PlayTest.Pending";

        static Phase1PlayTest()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("ZombieWaves/Tests/Run Phase 1 Play Test")]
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
            var go = new GameObject("~Phase1PlayTestRunner");
            go.hideFlags = HideFlags.DontSave;
            go.AddComponent<Phase1PlayTestRunner>();
        }
    }

    [DefaultExecutionOrder(-200)] // runs before PlayerController so simulated input lands the same frame
    public class Phase1PlayTestRunner : MonoBehaviour
    {
        private PlayerController player;
        private PlayerInputFrame frame;
        private bool pulseCrouch, pulseProne, pulseJump, pulseFire, pulseReload, pulseSwitch, pulseInteract;
        private int pulseSlot = -1;
        private readonly StringBuilder report = new StringBuilder();
        private int passed, failed;

        private void Update()
        {
            if (player == null) return;
            var f = frame;
            f.SelectSlot = frame.SelectSlot;
            if (pulseCrouch) { f.CrouchPressed = true; pulseCrouch = false; }
            if (pulseJump) { f.JumpPressed = true; pulseJump = false; }
            if (pulseProne) { f.PronePressed = true; pulseProne = false; }
            if (pulseFire) { f.FirePressed = true; f.FireHeld = true; pulseFire = false; }
            if (pulseReload) { f.ReloadPressed = true; pulseReload = false; }
            if (pulseSwitch) { f.SwitchPressed = true; pulseSwitch = false; }
            if (pulseInteract) { f.InteractPressed = true; f.InteractHeld = true; pulseInteract = false; }
            if (pulseSlot >= 0) { f.SelectSlot = pulseSlot; pulseSlot = -1; }
            player.ExternalInput = f;
            // one-shot look delta
            frame.LookDelta = Vector2.zero;
        }

        private IEnumerator Start()
        {
            // Other open scenes (e.g. a tutorial scene) can overlap the arena: hide them for the test only.
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (s.isLoaded && s.name != "Arena01" && s != gameObject.scene)
                    foreach (var r in s.GetRootGameObjects()) r.SetActive(false);
            }
            yield return null;

            // This test drives zombies itself: switch the round system off for it.
            var roundManager = FindAnyObjectByType<ZombieWaves.Rounds.RoundManager>();
            if (roundManager != null) roundManager.StopRounds();

            player = FindAnyObjectByType<PlayerController>();
            if (player == null) { Fail("Player exists in scene", "no PlayerController found"); Finish(); yield break; }
            var cc = player.GetComponent<CharacterController>();
            frame = Idle();

            // ---------- Movement (step 4)
            yield return Place(new Vector3(-4f, 0.05f, 8.5f), 180f);
            frame.Move = Vector2.up;
            Vector3 start = player.transform.position;
            yield return Wait(1.0f);
            float walk = player.Motor.HorizontalSpeed;
            Check("Walk speed ~4.5 m/s", Mathf.Abs(walk - 4.5f) < 0.3f, $"speed {walk:F2}");
            Check("Walking moves the player", Vector3.Distance(start, player.transform.position) > 3f, $"moved {Vector3.Distance(start, player.transform.position):F2} m");

            yield return Place(new Vector3(-4f, 0.05f, 8.5f), 180f);
            frame.Move = Vector2.up; frame.SprintHeld = true;
            yield return Wait(0.6f);
            Check("Sprint speed ~7 m/s", player.Motor.IsSprinting && Mathf.Abs(player.Motor.HorizontalSpeed - 7f) < 0.4f, $"sprinting {player.Motor.IsSprinting}, speed {player.Motor.HorizontalSpeed:F2}");
            frame.SprintHeld = false;

            yield return Place(new Vector3(-4f, 0.05f, 8.5f), 180f);
            pulseCrouch = true;
            yield return Wait(0.5f);
            frame.Move = Vector2.up;
            yield return Wait(0.6f);
            Check("Crouch lowers the player to 1.1 m", player.Motor.IsCrouching && Mathf.Abs(cc.height - 1.1f) < 0.05f, $"crouching {player.Motor.IsCrouching}, height {cc.height:F2}");
            Check("Crouch speed ~2.2 m/s", Mathf.Abs(player.Motor.HorizontalSpeed - 2.2f) < 0.3f, $"speed {player.Motor.HorizontalSpeed:F2}");
            frame.Move = Vector2.zero;
            pulseCrouch = true;
            yield return Wait(0.5f);
            Check("Crouch again stands up", !player.Motor.IsCrouching && Mathf.Abs(cc.height - 1.8f) < 0.05f, $"height {cc.height:F2}");

            yield return Place(new Vector3(-4f, 0.05f, 6f), 180f);
            float groundY = player.transform.position.y, peak = groundY;
            pulseJump = true;
            for (float t = 0; t < 1.0f; t += Time.deltaTime) { peak = Mathf.Max(peak, player.transform.position.y); yield return null; }
            Check("Jump goes ~1 m up and lands", peak - groundY > 0.7f && player.Motor.IsGrounded, $"peak +{peak - groundY:F2} m, grounded {player.Motor.IsGrounded}");

            float yaw0 = player.transform.eulerAngles.y;
            frame.LookDelta = new Vector2(90f, 0f);
            yield return null; yield return null;
            float dyaw = Mathf.DeltaAngle(yaw0, player.transform.eulerAngles.y);
            Check("Look turns the body", Mathf.Abs(dyaw - 90f) < 1f, $"turned {dyaw:F1} degrees");
            frame.LookDelta = new Vector2(0f, 30f);
            yield return null; yield return null;
            Check("Look tilts the camera up", Mathf.Abs(player.Look.Pitch + 30f) < 1f, $"pitch {player.Look.Pitch:F1}");
            player.Look.SetLookRotation(player.transform.eulerAngles.y, 0f);

            yield return Place(new Vector3(6.6f, 0.05f, 0.6f), 0f);
            frame.Move = Vector2.up;
            yield return Wait(3.5f);
            frame.Move = Vector2.zero;
            yield return Wait(0.3f);
            Check("Stairs reach Room 2 upstairs", player.transform.position.y > 3.6f, $"y {player.transform.position.y:F2} at {player.transform.position}");

            yield return Place(new Vector3(0f, 0.05f, 2f), 180f);
            frame.Move = Vector2.up;
            yield return Wait(1.5f);
            Check("Debris blocks the front door", player.transform.position.z > 0.3f, $"z {player.transform.position.z:F2}");
            frame.Move = Vector2.zero;

            yield return ProneTests();
            yield return WeaponTests();
            yield return InteractionTests();
            yield return HealthTests();

            Finish();
        }

        // ------------------------------------------------------------------ prone
        private IEnumerator ProneTests()
        {
            var motor = player.Motor;
            var cc = player.GetComponent<CharacterController>();
            var body = player.GetComponent<PlayerBodyAnimator>();
            var weapons = player.GetComponent<WeaponController>();
            Transform pivot = player.Look.Camera.transform.parent;
            yield return Place(new Vector3(-4f, 0.05f, 6f), 180f);
            yield return Wait(0.6f);
            float standSpread = weapons != null ? weapons.CurrentSpread : 0f;

            pulseProne = true;
            yield return Wait(0.15f);
            Check("Prone key starts dropping to prone", motor.IsProne && motor.IsChangingStance, $"prone {motor.IsProne}, changing {motor.IsChangingStance}");
            Vector3 p0 = player.transform.position;
            frame.Move = Vector2.up;
            yield return Wait(0.3f);
            frame.Move = Vector2.zero;
            Check("Can't move while dropping to prone", Vector3.Distance(p0, player.transform.position) < 0.05f, $"moved {Vector3.Distance(p0, player.transform.position):F2} m");
            Check("Body plays the drop-to-prone animation", body != null && body.State == PlayerBodyAnimator.BodyState.GoingDown
                  && body.Animator.GetCurrentAnimatorStateInfo(0).IsName(PlayerBodyAnimator.ProneDownState)
                  || body != null && body.Animator.GetNextAnimatorStateInfo(0).IsName(PlayerBodyAnimator.ProneDownState),
                  body == null ? "no body" : $"state {body.State}");
            yield return Wait(motor.GoProneTime);
            Check("Prone lowers the camera and capsule", Mathf.Abs(pivot.localPosition.y - 0.3f) < 0.05f && Mathf.Abs(cc.height - 0.7f) < 0.05f,
                  $"eye {pivot.localPosition.y:F2}, height {cc.height:F2}");
            yield return Wait(0.3f);
            Check("Body lies prone (prone idle/crawl animation)", body != null && body.State == PlayerBodyAnimator.BodyState.Low
                  && body.Animator.GetCurrentAnimatorStateInfo(0).IsName(PlayerBodyAnimator.ProneMoveState),
                  body == null ? "no body" : $"state {body.State}");
            Check("Aim is steadier prone", weapons == null || weapons.CurrentSpread < standSpread * 0.8f, weapons == null ? "" : $"spread {standSpread:F2} -> {weapons.CurrentSpread:F2}");

            frame.Move = Vector2.up;
            yield return Wait(1.0f);
            float expected = motor.ProneSpeed * motor.WeaponSpeedMultiplier;
            Check("Crawl speed while prone", Mathf.Abs(motor.HorizontalSpeed - expected) < 0.1f, $"speed {motor.HorizontalSpeed:F2} (expected {expected:F2})");
            Check("Body crawls forward while moving", body != null && body.Animator.GetFloat("CrawlBlend") > 0.8f && body.Animator.GetFloat("CrawlSpeed") > 0f,
                  body == null ? "no body" : $"blend {body.Animator.GetFloat("CrawlBlend"):F2}, rate {body.Animator.GetFloat("CrawlSpeed"):F2}");
            frame.Move = Vector2.down;
            yield return Wait(0.6f);
            Check("Body crawls backward when reversing", body != null && body.Animator.GetFloat("CrawlSpeed") < 0f, body == null ? "no body" : $"rate {body.Animator.GetFloat("CrawlSpeed"):F2}");
            frame.Move = Vector2.zero;
            yield return Wait(0.3f);

            pulseJump = true;
            yield return Wait(0.15f);
            Check("Jump gets up from prone (no jump)", !motor.IsProne && motor.IsChangingStance && motor.IsGrounded, $"prone {motor.IsProne}, changing {motor.IsChangingStance}");
            Check("Body plays the get-up animation", body != null && body.State == PlayerBodyAnimator.BodyState.GettingUp, body == null ? "no body" : $"state {body.State}");
            yield return Wait(motor.GetUpTime + 0.4f);
            Check("Standing again after getting up", motor.Stance == Stance.Standing && Mathf.Abs(cc.height - 1.8f) < 0.05f && Mathf.Abs(pivot.localPosition.y - 1.65f) < 0.05f,
                  $"stance {motor.Stance}, height {cc.height:F2}, eye {pivot.localPosition.y:F2}");
            Check("Body back to walk/run animations", body != null && body.State == PlayerBodyAnimator.BodyState.Upright
                  && body.Animator.GetCurrentAnimatorStateInfo(0).IsName(PlayerBodyAnimator.LocomotionState), body == null ? "no body" : $"state {body.State}");

            // hold crouch to go prone (crouches first, then drops)
            pulseCrouch = true; frame.CrouchHeld = true;
            yield return Wait(0.6f);
            frame.CrouchHeld = false;
            Check("Holding crouch drops to prone", motor.IsProne, $"stance {motor.Stance}");
            yield return Wait(motor.GoProneTime);
            pulseCrouch = true;
            yield return Wait(motor.GetUpTime + 0.3f);
            Check("Crouch from prone gets up to a crouch", motor.Stance == Stance.Crouching && Mathf.Abs(cc.height - 1.1f) < 0.05f, $"stance {motor.Stance}, height {cc.height:F2}");
            pulseProne = true;
            yield return Wait(motor.GoProneTime + 0.2f);
            pulseProne = true;
            yield return Wait(motor.GetUpTime + 0.3f);
            Check("Prone key again stands up", motor.Stance == Stance.Standing, $"stance {motor.Stance}");

            // no room to stand: lying under something low you can only crouch... or stay down
            var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            slab.name = "~TestLowCeiling";
            slab.transform.position = new Vector3(-4f, 1.0f, 3.5f);
            slab.transform.localScale = new Vector3(2f, 0.1f, 2f);
            yield return Place(new Vector3(-4f, 0.05f, 6f), 180f);
            pulseProne = true;
            yield return Wait(motor.GoProneTime + 0.2f);
            player.Motor.Teleport(new Vector3(-4f, 0.05f, 3.5f), Quaternion.Euler(0f, 180f, 0f));
            yield return Wait(0.2f);
            pulseProne = true;
            yield return Wait(motor.GetUpTime + 0.3f);
            Check("Can't stand up under a low ceiling", motor.IsProne, $"stance {motor.Stance}");
            Object.Destroy(slab);
            yield return Wait(0.1f);
            pulseProne = true;
            yield return Wait(motor.GetUpTime + 0.4f);
            Check("Stands once there is room", motor.Stance == Stance.Standing, $"stance {motor.Stance}");
        }

        // ------------------------------------------------------------------ weapons (steps 5 and 6)

        private IEnumerator WeaponTests()
        {
            var weapons = player.GetComponent<WeaponController>();
            var inv = player.GetComponent<WeaponInventory>();
            if (weapons == null || inv == null) { Fail("Player has weapons", "WeaponController or WeaponInventory missing"); yield break; }
            var dummyA = GameObject.Find("TestDummy_A")?.GetComponent<TestDummy>();
            var dummyB = GameObject.Find("TestDummy_B")?.GetComponent<TestDummy>();
            var dummyC = GameObject.Find("TestDummy_C")?.GetComponent<TestDummy>();
            if (dummyA == null || dummyB == null || dummyC == null) { Fail("Test dummies exist", "missing"); yield break; }
            var hA = dummyA.GetComponent<Health>();

            var w = weapons.Current;
            Check("Start with the Service Pistol (8 / 80)", w != null && w.Definition.weaponId == "pistol" && w.AmmoInMagazine == 8 && w.ReserveAmmo == 80,
                  w == null ? "no weapon" : $"{w.Definition.displayName} {w.AmmoInMagazine}/{w.ReserveAmmo}");

            int hits = 0, kills = 0;
            System.Action<ShotHit> onHit = h => { if (h.HitDamageable) hits++; if (h.Killed) kills++; };
            weapons.Hit += onHit;

            yield return Place(new Vector3(-3f, 0.05f, 3f), 90f);
            yield return Wait(0.5f); // equip time
            AimAt(dummyA.transform.position + Vector3.up * 1.0f);
            yield return null;
            pulseFire = true;
            yield return Wait(0.3f);
            Check("Pistol body shot does 40 damage", Mathf.Approximately(hA.Current, 160f), $"dummy health {hA.Current}");
            Check("Firing uses one round", weapons.Current.AmmoInMagazine == 7, $"magazine {weapons.Current.AmmoInMagazine}");
            var hud = player.GetComponent<ZombieWaves.UI.PlayerHUD>();
            Check("HUD bottom right shows rounds left (7 / 80)", hud != null && hud.MagazineShown == "7" && hud.ReserveShown == "/ 80",
                  hud == null ? "no HUD" : $"shows '{hud.MagazineShown}' '{hud.ReserveShown}'");
            Check("HUD shows one bullet icon per round (7 of 8 lit)", hud != null && hud.PipsShown == 8 && hud.PipsLit == 7,
                  hud == null ? "no HUD" : $"{hud.PipsLit} of {hud.PipsShown} lit");

            frame.AimHeld = true; // aim down sights so the small head is hit reliably
            yield return Wait(0.3f);
            AimAt(dummyA.transform.position + Vector3.up * 1.72f);
            yield return null;
            pulseFire = true;
            yield return Wait(0.3f);
            frame.AimHeld = false;
            Check("Headshot does 2.5x damage (100)", Mathf.Approximately(hA.Current, 60f), $"dummy health {hA.Current}");

            for (int i = 0; i < 2; i++) { AimAt(dummyA.transform.position + Vector3.up * 1.0f); yield return null; pulseFire = true; yield return Wait(0.3f); }
            Check("Dummy dies at 0 health", hA.IsDead && dummyA.Kills == 1, $"dead {hA.IsDead}, kills {dummyA.Kills}");
            Check("Hit and kill events reach the HUD", hits >= 4 && kills >= 1, $"hits {hits}, kills {kills}");

            pulseReload = true;
            yield return Wait(0.2f);
            Check("Reload starts", weapons.IsReloading, $"reloading {weapons.IsReloading}");
            Check("Reload wheel shows instead of 'Reloading' text", hud.ReloadWheelVisible && hud.StatusShown == "",
                  $"wheel {hud.ReloadWheelVisible}, text '{hud.StatusShown}'");
            float fillEarly = hud.ReloadWheelFill;
            yield return Wait(0.6f);
            float fillMid = hud.ReloadWheelFill;
            Check("Reload wheel fills as the reload progresses", fillMid > fillEarly + 0.2f && fillMid < 0.9f, $"fill {fillEarly:F2} -> {fillMid:F2}");
            yield return Wait(1.0f);
            Check("Reload wheel hides when done", !hud.ReloadWheelVisible && hud.MagazineShown == "8", $"wheel {hud.ReloadWheelVisible}, shows '{hud.MagazineShown}'");
            Check("Reload fills the magazine from reserve (8 / 76)", weapons.Current.AmmoInMagazine == 8 && weapons.Current.ReserveAmmo == 76,
                  $"{weapons.Current.AmmoInMagazine}/{weapons.Current.ReserveAmmo}");
            yield return Wait(3f); // dummy stands back up
            Check("Dummy respawns", !hA.IsDead && Mathf.Approximately(hA.Current, 200f), $"health {hA.Current}");

            // ---- buy a second gun from the weapon wall
            var arPickup = GameObject.Find("WeaponPickup_assault_rifle");
            if (arPickup == null) { Fail("AR pickup exists", "missing"); yield break; }
            var arBuy = arPickup.GetComponent<WeaponPickup>();
            var points = player.GetComponent<PlayerPoints>();
            var arLabel = arPickup.transform.Find("Label");
            yield return Place(new Vector3(arPickup.transform.position.x, 0.05f, 4f), 0f);
            yield return Wait(0.4f);
            Check("Wall gun names are hidden from across the room", arLabel != null && !arLabel.gameObject.activeSelf && !arBuy.NameVisible,
                  arLabel != null ? $"name shown {arLabel.gameObject.activeSelf}" : "no label");
            yield return Place(new Vector3(arPickup.transform.position.x, 0.05f, 8.6f), 0f);
            AimAt(arPickup.transform.position);
            yield return Wait(0.4f);
            Check("Walking up to a wall gun shows its name", arBuy.NameVisible && arLabel.GetComponent<TextMesh>().text == "Ranger AR", $"name shown {arBuy.NameVisible}");
            float facing = Vector3.Dot(arLabel.forward, player.Look.Camera.transform.forward);
            Check("Wall gun name reads the right way round (not mirrored)", facing > 0.5f, $"facing {facing:F2}");
            var neighbour = GameObject.Find("WeaponPickup_shotgun").GetComponent<WeaponPickup>();
            Check("Only the gun you're at shows its name, not its neighbour", !neighbour.NameVisible, $"Riot Pump name shown {neighbour.NameVisible}");
            var interactor = player.GetComponent<PlayerInteractor>();
            Check("Wall gun prompt shows its price", interactor != null && interactor.Prompt == "Press F to buy Ranger AR [Cost: 1400]",
                  interactor != null ? $"prompt '{interactor.Prompt}'" : "no interactor");
            points.ResetTo(1000);
            pulseInteract = true;
            yield return Wait(0.5f);
            Check("Can't buy the AR with only 1000 points", inv.GetSlot(1) == null && points.Points == 1000, $"slot2 {inv.GetSlot(1)?.Definition.displayName ?? "empty"}, points {points.Points}");
            points.ResetTo(10000);
            pulseInteract = true;
            yield return Wait(0.8f);
            Check("Buying the AR costs 1400", points.Points == 10000 - 1400, $"points {points.Points}");
            Check("Buying the AR puts it in slot 2 and equips it", inv.GetSlot(1) != null && inv.GetSlot(1).Definition.weaponId == "assault_rifle" && weapons.Current.Definition.weaponId == "assault_rifle",
                  $"slot2 {(inv.GetSlot(1) != null ? inv.GetSlot(1).Definition.displayName : "empty")}, holding {weapons.Current.Definition.displayName}");

            pulseSwitch = true;
            yield return Wait(0.6f);
            Check("Switch weapon swaps to the pistol", weapons.Current.Definition.weaponId == "pistol" && !weapons.IsSwitching, $"holding {weapons.Current.Definition.displayName}");
            pulseSlot = 1;
            yield return Wait(0.7f);
            Check("Key 2 selects the AR", weapons.Current.Definition.weaponId == "assault_rifle", $"holding {weapons.Current.Definition.displayName}");

            // ---- aim down sights
            frame.AimHeld = true;
            yield return Wait(0.5f);
            float fov = player.Look.Camera.fieldOfView;
            Check("Aiming down sights zooms in (FOV ~52)", weapons.AimAmount > 0.99f && fov < 56f, $"aim {weapons.AimAmount:F2}, fov {fov:F1}");
            Check("Aiming lowers spread", weapons.CurrentSpread < 1f, $"spread {weapons.CurrentSpread:F2} degrees");
            frame.Move = Vector2.up;
            yield return Wait(0.5f);
            Check("Moving while aiming is slower (~2.5 m/s)", Mathf.Abs(player.Motor.HorizontalSpeed - 4.5f * 0.6f * 0.93f) < 0.3f, $"speed {player.Motor.HorizontalSpeed:F2}");
            frame.Move = Vector2.zero; frame.AimHeld = false;
            yield return Wait(0.4f);
            Check("Releasing aim zooms back out", weapons.AimAmount < 0.01f && player.Look.Camera.fieldOfView > 70f, $"aim {weapons.AimAmount:F2}, fov {player.Look.Camera.fieldOfView:F1}");

            // ---- full auto
            yield return Place(new Vector3(-3f, 0.05f, 3f), 90f);
            int before = weapons.Current.AmmoInMagazine;
            AimAt(dummyA.transform.position + Vector3.up * 1.0f);
            frame.FireHeld = true;
            yield return Wait(0.5f);
            frame.FireHeld = false;
            int fired = before - weapons.Current.AmmoInMagazine;
            Check("AR fires full auto (~5 rounds in 0.5 s)", fired >= 4 && fired <= 7, $"fired {fired}");
            yield return Wait(3.5f);

            // ---- ammo for a gun you carry is half price
            {
                yield return Place(new Vector3(arPickup.transform.position.x, 0.05f, 8.6f), 0f);
                AimAt(arPickup.transform.position);
                yield return Wait(0.3f);
                var ar = inv.GetSlot(inv.IndexOf(arBuy.Weapon));
                bool partly = !ar.MagazineFull;
                Check("Carried wall gun offers ammo for half price", interactor.Prompt == "Press F to buy Ranger AR ammo [Cost: 700]", $"prompt '{interactor.Prompt}'");
                int p0 = points.Points;
                pulseInteract = true;
                yield return Wait(0.5f);
                Check("Buying ammo costs 700 and refills the AR", partly && points.Points == p0 - 700 && ar.MagazineFull && ar.ReserveAmmo == ar.Definition.maxReserveAmmo,
                      $"points -{p0 - points.Points}, mag {ar.AmmoInMagazine}, reserve {ar.ReserveAmmo}");
                yield return Wait(0.3f);
                p0 = points.Points;
                Check("Full ammo: no charge", interactor.Prompt == "Ranger AR ammo is full", $"prompt '{interactor.Prompt}'");
                pulseInteract = true;
                yield return Wait(0.4f);
                Check("Pressing F with full ammo spends nothing", points.Points == p0, $"points {p0} -> {points.Points}");
                int[] expect = { 500, 1000, 1200, 1400, 1750, 2500 };
                string[] ids = { "pistol", "smg", "shotgun", "assault_rifle", "lmg", "arc_caster" };
                string got = "";
                bool all = true;
                for (int k = 0; k < ids.Length; k++)
                {
                    var wp = GameObject.Find("WeaponPickup_" + ids[k])?.GetComponent<WeaponPickup>();
                    got += $"{ids[k]} {(wp != null ? wp.Cost : -1)}, ";
                    all &= wp != null && wp.Cost == expect[k];
                }
                Check("Every wall gun has a price by strength", all, got);
            }

            // ---- a third gun replaces the one in your hands
            var shotgunPickup = GameObject.Find("WeaponPickup_shotgun");
            yield return Place(new Vector3(shotgunPickup.transform.position.x, 0.05f, 8.6f), 0f);
            AimAt(shotgunPickup.transform.position);
            yield return Wait(0.2f);
            pulseInteract = true;
            yield return Wait(0.8f);
            Check("Third gun replaces the one in hand (pistol kept)", inv.GetSlot(0).Definition.weaponId == "pistol" && inv.GetSlot(1).Definition.weaponId == "shotgun",
                  $"slots {inv.GetSlot(0).Definition.displayName} + {inv.GetSlot(1).Definition.displayName}");

            // ---- shotgun pellets
            yield return Place(new Vector3(-0.5f, 0.05f, 3f), 90f);
            yield return Wait(0.3f);
            float hpBefore = hA.Current;
            AimAt(dummyA.transform.position + Vector3.up * 1.0f);
            yield return null;
            pulseFire = true;
            yield return Wait(0.3f);
            Check("Shotgun pellets deal big close damage", hpBefore - hA.Current >= 100f, $"damage {hpBefore - hA.Current:F0}");
            yield return Wait(3.5f);

            // ---- special: Arc Caster chains between dummies
            var arcPickup = GameObject.Find("WeaponPickup_arc_caster");
            yield return Place(new Vector3(arcPickup.transform.position.x, 0.05f, 8.6f), 0f);
            AimAt(arcPickup.transform.position);
            yield return Wait(0.2f);
            pulseInteract = true;
            yield return Wait(1.0f);
            foreach (var d in new[] { dummyA, dummyB, dummyC }) { var hh = d.GetComponent<Health>(); if (hh.IsDead) hh.Revive(); else hh.Heal(1000f); }
            float tA = dummyA.TotalDamage, tB = dummyB.TotalDamage, tC = dummyC.TotalDamage;
            yield return Place(new Vector3(-3f, 0.05f, 3f), 90f);
            yield return Wait(0.3f);
            AimAt(dummyA.transform.position + Vector3.up * 1.0f);
            yield return null;
            pulseFire = true;
            yield return Wait(0.3f);
            Check("Arc Caster lightning chains to the other dummies", dummyA.TotalDamage > tA && dummyB.TotalDamage > tB && dummyC.TotalDamage > tC,
                  $"damage A {dummyA.TotalDamage - tA:F0}, B {dummyB.TotalDamage - tB:F0}, C {dummyC.TotalDamage - tC:F0}");

            weapons.Hit -= onHit;
            yield return Wait(3.5f);
        }

        // ------------------------------------------------------------------ interaction (step 8)

        private IEnumerator InteractionTests()
        {
            var inv = player.GetComponent<WeaponInventory>();
            var weapons = player.GetComponent<WeaponController>();
            var interactor = player.GetComponent<PlayerInteractor>();

            // ammo crate
            var crate = GameObject.Find("AmmoCrate");
            if (crate == null) { Fail("Ammo crate exists", "missing"); }
            else
            {
                weapons.Current.ReserveAmmo = 0;
                yield return Place(crate.transform.position + new Vector3(1.4f, 0f, 0f), 270f);
                AimAt(crate.transform.position);
                yield return Wait(0.2f);
                Check("Ammo crate shows its prompt", interactor.Prompt == "Press F for ammo", $"prompt '{interactor.Prompt}'");
                pulseInteract = true;
                yield return Wait(0.3f);
                Check("Ammo crate refills reserve ammo", weapons.Current.ReserveAmmo == weapons.Current.Definition.maxReserveAmmo, $"reserve {weapons.Current.ReserveAmmo}");
            }

            // barricade repair
            var bar = GameObject.Find("Barricade_W1")?.GetComponent<Barricade>();
            if (bar == null) { Fail("Barricade W1 exists", "missing"); yield break; }
            bar.TearAllBoards();
            Check("Zombie side can tear boards off", bar.BoardsRemaining == 0 && bar.IsBroken, $"boards {bar.BoardsRemaining}");
            Vector3 rp = bar.PlayerRepairPoint.position;
            yield return Place(new Vector3(rp.x, rp.y + 0.05f, rp.z), 180f);
            AimAt(bar.transform.position + Vector3.up * 0.6f);
            yield return Wait(0.2f);
            Check("Barricade shows 'Hold F to repair'", interactor.Prompt == "Hold F to repair barricade", $"prompt '{interactor.Prompt}'");
            pulseInteract = true; frame.InteractHeld = true;
            yield return Wait(0.9f * bar.MaxBoards + 0.6f);
            frame.InteractHeld = false;
            Check("Holding F repairs every board", bar.IsFullyRepaired, $"boards {bar.BoardsRemaining}/{bar.MaxBoards}");
            yield return Wait(0.2f);
            Check("Prompt hides when fully repaired", string.IsNullOrEmpty(interactor.Prompt), $"prompt '{interactor.Prompt}'");
        }

        // ------------------------------------------------------------------ health and downed (step 7)

        private IEnumerator HealthTests()
        {
            var ph = player.GetComponent<PlayerHealth>();
            var weapons = player.GetComponent<WeaponController>();
            if (ph == null) { Fail("Player has PlayerHealth", "missing"); yield break; }
            yield return Place(new Vector3(-4f, 0.05f, 6f), 180f);
            pulseSlot = 1; // hold the non-pistol gun
            yield return Wait(0.8f);
            string heldBefore = weapons.Current.Definition.weaponId;

            ph.Health.TakeDamage(new DamageInfo(60f, player.transform.position, Vector3.forward, null, "test"));
            Check("Player takes damage", Mathf.Approximately(ph.Health.Current, 90f), $"health {ph.Health.Current}");
            yield return Wait(5.3f);
            Check("Health regenerates after 4 s", ph.Health.Current > 140f, $"health {ph.Health.Current:F0}");

            ph.Health.TakeDamage(new DamageInfo(500f, player.transform.position, Vector3.forward, null, "test"));
            yield return Wait(0.8f);
            Check("0 health puts the player in the downed state", ph.State == PlayerHealth.LifeState.Downed && player.Motor.Downed, $"state {ph.State}");
            Check("Downed players switch to a pistol", weapons.InLastStand && weapons.Current.Definition.weaponClass == WeaponClass.Pistol, $"holding {weapons.Current.Definition.displayName}");
            frame.Move = Vector2.up;
            yield return Wait(0.6f);
            Check("Downed players crawl (~0.9 m/s)", player.Motor.HorizontalSpeed < 1.2f, $"speed {player.Motor.HorizontalSpeed:F2}");
            frame.Move = Vector2.zero;
            Check("Bleed-out timer is running", ph.BleedOutRemaining > 25f && ph.BleedOutRemaining < 30f, $"{ph.BleedOutRemaining:F1} s left");

            ph.Revive();
            yield return Wait(1.0f);
            Check("Revive restores full health", ph.State == PlayerHealth.LifeState.Alive && Mathf.Approximately(ph.Health.Current, ph.Health.Max), $"state {ph.State}, health {ph.Health.Current}");
            Check("Revive gives the previous gun back", weapons.Current.Definition.weaponId == heldBefore && !weapons.InLastStand, $"holding {weapons.Current.Definition.displayName}");
        }

        private void AimAt(Vector3 target)
        {
            Vector3 eye = player.Look.Camera.transform.position;
            Vector3 d = target - eye;
            float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            float pitch = -Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg;
            player.Look.SetLookRotation(yaw, pitch);
        }

        // ------------------------------------------------------------------ helpers

        private static PlayerInputFrame Idle() => new PlayerInputFrame { SelectSlot = -1 };

        private IEnumerator Place(Vector3 pos, float yaw)
        {
            frame = Idle();
            player.Motor.Teleport(pos, Quaternion.Euler(0f, yaw, 0f));
            player.Look.SetLookRotation(yaw, 0f);
            yield return Wait(0.3f);
        }

        private static IEnumerator Wait(float seconds)
        {
            float end = Time.time + seconds;
            while (Time.time < end) yield return null;
        }

        private void Check(string name, bool ok, string detail)
        {
            if (ok) Pass(name, detail); else Fail(name, detail);
        }

        private void Pass(string name, string detail)
        {
            passed++;
            string line = $"PASS  {name}  ({detail})";
            report.AppendLine(line);
            Debug.Log("[PlayTest] " + line);
        }

        private void Fail(string name, string detail)
        {
            failed++;
            string line = $"FAIL  {name}  ({detail})";
            report.AppendLine(line);
            Debug.LogError("[PlayTest] " + line);
        }

        private void Finish()
        {
            if (player != null) player.ExternalInput = null;
            string summary = $"Phase 1 play test finished: {passed} passed, {failed} failed.";
            report.AppendLine(summary);
            System.IO.File.WriteAllText("Temp/Phase1PlayTest.txt", report.ToString()); // survives a console clear
            if (failed == 0) Debug.Log("[PlayTest] " + summary); else Debug.LogError("[PlayTest] " + summary);
            EditorApplication.isPlaying = false;
        }
    }
}
