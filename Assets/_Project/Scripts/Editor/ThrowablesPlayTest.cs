using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using ZombieWaves.Combat;
using ZombieWaves.Input;
using ZombieWaves.Interaction;
using ZombieWaves.Player;
using ZombieWaves.PowerUps;
using ZombieWaves.Rounds;
using ZombieWaves.UI;
using ZombieWaves.Weapons;
using ZombieWaves.Zombies;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Automated test of grenades, molotovs and flashbangs. Menu: ZombieWaves > Tests > Run Throwables Play Test.
    /// Writes Temp/ThrowablesPlayTest.txt (and pictures in Temp/ThrowablesShots) and leaves Play mode. Nothing is saved.
    /// </summary>
    [InitializeOnLoad]
    public static class ThrowablesPlayTest
    {
        private const string PendingKey = "ZombieWaves.ThrowablesPlayTest.Pending";

        static ThrowablesPlayTest()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("ZombieWaves/Tests/Run Throwables Play Test")]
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
            var go = new GameObject("~ThrowablesPlayTestRunner");
            go.hideFlags = HideFlags.DontSave;
            go.AddComponent<ThrowablesPlayTestRunner>();
        }
    }

    [DefaultExecutionOrder(-200)]
    public class ThrowablesPlayTestRunner : MonoBehaviour
    {
        private const string ShotDir = "Temp/ThrowablesShots";
        private static readonly Vector3 Home = new Vector3(-1.5f, 0.05f, 6f);

        private PlayerController player;
        private PlayerHealth ph;
        private PlayerPoints points;
        private WeaponController weapons;
        private MeleeController melee;
        private ThrowController throwing;
        private ThrowableInventory inv;
        private ThrowablesConfig cfg;
        private WeaponViewmodel viewmodel;
        private PlayerBodyAnimator body;
        private PlayerInteractor interactor;
        private PlayerHUD hud;
        private RoundManager rounds;
        private ZombieSpawner spawner;
        private readonly StringBuilder report = new StringBuilder();
        private int passed, failed;

        private bool pulseLethal, pulseTactical, pulseMelee, pulseInteract, holdFire, holdLethal, holdTactical, pulseReload;
        private ThrowTrajectory arc;

        private void Update()
        {
            if (player == null) return;
            var f = new PlayerInputFrame { SelectSlot = -1 };
            if (pulseLethal) { f.LethalPressed = true; pulseLethal = false; }
            if (pulseTactical) { f.TacticalPressed = true; pulseTactical = false; }
            if (pulseMelee) { f.MeleePressed = true; pulseMelee = false; }
            if (pulseInteract) { f.InteractPressed = true; f.InteractHeld = true; pulseInteract = false; }
            if (holdFire) { f.FireHeld = true; f.FirePressed = true; }
            if (holdLethal) f.LethalHeld = true;
            if (holdTactical) f.TacticalHeld = true;
            if (pulseReload) { f.ReloadPressed = true; pulseReload = false; }
            player.ExternalInput = f;
        }

        private IEnumerator Start()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (s.isLoaded && s.name != "Arena01" && s != gameObject.scene)
                    foreach (var r in s.GetRootGameObjects()) r.SetActive(false);
            }
            System.IO.Directory.CreateDirectory(ShotDir);
            yield return null;
            player = FindAnyObjectByType<PlayerController>();
            rounds = FindAnyObjectByType<RoundManager>();
            { var pum = FindAnyObjectByType<PowerUpManager>(); if (pum != null) pum.DropsEnabled = false; }
            spawner = rounds != null ? rounds.Spawner : null;
            if (player == null || rounds == null || spawner == null)
            {
                Check("Scene has a player, rounds and a spawner", false, $"player {player != null}, rounds {rounds != null}, spawner {spawner != null}");
                Finish(); yield break;
            }
            rounds.StopRounds();
            ph = player.GetComponent<PlayerHealth>();
            points = player.GetComponent<PlayerPoints>();
            weapons = player.GetComponent<WeaponController>();
            melee = player.GetComponent<MeleeController>();
            throwing = player.GetComponent<ThrowController>();
            inv = player.GetComponent<ThrowableInventory>();
            viewmodel = player.GetComponentInChildren<WeaponViewmodel>();
            body = player.GetComponent<PlayerBodyAnimator>();
            interactor = player.GetComponent<PlayerInteractor>();
            hud = player.GetComponent<PlayerHUD>();
            arc = player.GetComponent<ThrowTrajectory>();
            if (hud == null) hud = FindAnyObjectByType<PlayerHUD>();
            cfg = inv != null ? inv.Config : null;
            if (throwing == null || inv == null || cfg == null)
            {
                Check("Player can throw grenades", false, $"ThrowController {throwing != null}, ThrowableInventory {inv != null}, config {cfg != null}");
                Finish(); yield break;
            }
            ph.Health.SetMax(1000000f, true);

            yield return SetupChecks();
            yield return PackModels();
            yield return FragThrow();
            yield return HoldAndAim();
            yield return Cooking();
            yield return CookedTooLong();
            yield return ThrowBlocking();
            yield return FragDamage();
            yield return FragSelfDamageAndWalls();
            yield return MolotovThrow();
            yield return MolotovFire();
            yield return FlashbangStun();
            yield return FlashbangBlind();
            yield return DownedMidThrow();
            yield return Supply();
            yield return WallBuys();
            Finish();
        }

        // ------------------------------------------------------------------ setup

        private IEnumerator SetupChecks()
        {
            var asset = AssetDatabase.LoadAssetAtPath<InputActionAsset>("Assets/_Project/Input/ZombieWavesControls.inputactions");
            var lethal = asset != null ? asset.FindAction("Player/Lethal") : null;
            var tactical = asset != null ? asset.FindAction("Player/Tactical") : null;
            string lb = lethal != null ? string.Join(", ", lethal.bindings.Select(b => b.path)) : "none";
            string tb = tactical != null ? string.Join(", ", tactical.bindings.Select(b => b.path)) : "none";
            Check("Lethal grenade is on G and the right bumper", lb.Contains("<Keyboard>/g") && lb.Contains("<Gamepad>/rightShoulder"), lb);
            Check("Flashbang is on T and D-pad up", tb.Contains("<Keyboard>/t") && tb.Contains("<Gamepad>/dpad/up"), tb);
            Check("Throw keys don't clash with other controls", asset != null && asset.FindActionMap("Player").actions.Where(a => a != lethal && a != tactical)
                      .SelectMany(a => a.bindings).All(b => b.path != "<Keyboard>/g" && b.path != "<Keyboard>/t" && b.path != "<Gamepad>/rightShoulder" && b.path != "<Gamepad>/dpad/up"),
                  "no other action uses G, T, right bumper or D-pad up");

            Check("Start with 2 frag grenades and no flashbangs", inv.LethalKind == ThrowableKind.Frag && inv.LethalCount == 2 && inv.TacticalCount == 0,
                  $"{inv.LethalKind} x{inv.LethalCount}, flashbangs x{inv.TacticalCount}");
            yield return null;
            Check("HUD shows the grenade counts next to the ammo", hud != null && hud.ThrowablesRowVisible && hud.LethalCountShown == "x2" && hud.TacticalCountShown == "x0",
                  hud != null ? $"row {hud.ThrowablesRowVisible}, '{hud.LethalCountShown}' '{hud.TacticalCountShown}'" : "no HUD");
            var anim = body != null ? body.Animator : null;
            int layer = anim != null ? anim.GetLayerIndex(PlayerBodyAnimator.MeleeLayer) : -1;
            Check("Body animator has the grenade throw", layer > 0 && anim.HasState(layer, Animator.StringToHash(PlayerBodyAnimator.ThrowState)), $"layer {layer}");
            var held = new SerializedObject(body).FindProperty("handThrowables");
            bool handsOk = held.arraySize == 3;
            string handInfo = "";
            for (int i = 0; i < held.arraySize; i++)
            {
                var g = held.GetArrayElementAtIndex(i).objectReferenceValue as GameObject;
                handsOk &= g != null && !g.activeSelf && g.transform.parent != null && g.transform.parent.name.ToLower().Contains("hand");
                handInfo += (g != null ? $"{g.name} under {g.transform.parent.name}" : "missing") + "; ";
            }
            Check("Body has a frag, molotov and flashbang for its left hand (hidden until thrown)", handsOk, handInfo);
            var models = new[] { cfg.fragModel, cfg.molotovModel, cfg.flashbangModel };
            Check("Grenade models use URP materials (no pink)", models.All(m => m != null && m.GetComponentsInChildren<Renderer>().All(r => r.sharedMaterial != null && r.sharedMaterial.shader.name.StartsWith("Universal Render Pipeline"))),
                  string.Join(", ", models.Select(m => m != null ? m.name : "missing")));
            Check("Prices: frags 250, flashbangs 500, molotovs 750", cfg.fragPrice == 250 && cfg.flashbangPrice == 500 && cfg.molotovPrice == 750, $"{cfg.fragPrice} / {cfg.flashbangPrice} / {cfg.molotovPrice}");
        }

        // ------------------------------------------------------------------ throwing

        private IEnumerator FragThrow()
        {
            Vector3 from = new Vector3(-1.5f, 0.05f, 7.8f); // a clear run east (the test dummies stand around z 5)
            yield return Place(from, 90f);
            inv.Set(ThrowableKind.Frag, 2, 0);
            var w = weapons.Current;
            w.RefillAll();
            int mag = w.AmmoInMagazine;
            bool drawing = weapons.IsSwitching;
            yield return WaitFor(() => !weapons.IsSwitching, 2f); // like the knife, no throw while the gun is still being drawn
            Check("Starting gun is drawn and ready", !weapons.IsSwitching, $"was drawing {drawing}");
            float t0 = Time.time;
            pulseLethal = true;
            yield return null; yield return null;
            Check("G starts a throw and uses up a grenade", throwing.IsThrowing && throwing.ThrowingKind == ThrowableKind.Frag && inv.LethalCount == 1 && weapons.ThrowBusy,
                  $"throwing {throwing.IsThrowing}, frags left {inv.LethalCount}, gun lowered {weapons.ThrowBusy}, refused: {throwing.LastRefusal ?? "no"}, count {throwing.ThrowCount}");
            Check("HUD count drops to 1", hud.LethalCountShown == "x1", hud.LethalCountShown);
            yield return Wait(0.17f);
            var vmCam = viewmodel.HeldThrowable != null ? viewmodel.HeldThrowable.GetComponentInParent<Camera>() : null;
            if (vmCam == null) vmCam = player.Look.Camera;
            Vector3 vp = viewmodel.HeldThrowable != null ? vmCam.WorldToViewportPoint(viewmodel.HeldThrowable.position) : Vector3.zero;
            Check("First person: the grenade is in your left hand, on screen", viewmodel.HeldThrowable != null && viewmodel.HeldThrowable.gameObject.activeInHierarchy && viewmodel.HeldThrowable.name.Contains("Frag")
                      && vp.z > 0f && vp.x > 0.02f && vp.x < 0.5f && vp.y > 0.02f && vp.y < 0.98f,
                  viewmodel.HeldThrowable != null ? $"{viewmodel.HeldThrowable.name} at screen {vp.x:F2}, {vp.y:F2}" : "nothing in hand");
            Check("Third person: the body plays the throw holding the grenade", body.PlayingThrow && body.HandThrowableShown != null && body.HandThrowableShown.name.Contains("Frag"),
                  $"throw anim {body.PlayingThrow}, in hand {(body.HandThrowableShown != null ? body.HandThrowableShown.name : "nothing")}");
            yield return ShootScreen("1_first_person_throw");
            body.ThirdPersonVisible = true;
            var third = TempCamera(player.transform.position + player.transform.forward * 2.2f + player.transform.right * -0.8f + Vector3.up * 1.5f, player.transform.position + Vector3.up * 1.2f);
            Shoot(third, "2_third_person_throw");
            Destroy(third.gameObject);
            body.ThirdPersonVisible = false;

            holdFire = true;
            while (throwing.LastThrown == null && Time.time - t0 < 1f) yield return null;
            float released = Time.time - t0;
            var p = throwing.LastThrown;
            yield return Wait(0.05f);
            Check("Grenade leaves the hand about 0.34 s into the throw", p != null && released > 0.28f && released < 0.45f, $"{released:F2} s");
            Check("Thrown grenade flies forward and up", p != null && p.GetComponent<Rigidbody>().linearVelocity.x > 10f, p != null ? $"velocity {p.GetComponent<Rigidbody>().linearVelocity}" : "none");
            Check("Hands are empty once it's thrown", viewmodel.HeldThrowable == null && body.HandThrowableShown == null, "empty");
            float farthest = 0f;
            float Away(Vector3 q) => Vector3.Distance(new Vector3(q.x, 0f, q.z), new Vector3(from.x, 0f, from.z));
            while (throwing.IsThrowing && throwing.ThrowProgress < 0.9f && Time.time - t0 < 2f) { if (p != null) farthest = Mathf.Max(farthest, Away(p.transform.position)); yield return null; }
            holdFire = false; // let go just before the gun comes back up
            while (throwing.IsThrowing && Time.time - t0 < 2f) yield return null;
            float end = Time.time - t0;
            Check("No shooting while throwing", w.AmmoInMagazine == mag, $"magazine {mag} -> {w.AmmoInMagazine}");
            Check("Throw takes about 0.8 s, then the gun is back up", end > 0.75f && end < 0.9f && !weapons.ThrowBusy, $"{end:F2} s, lowered {weapons.ThrowBusy}");

            Vector3 last = p != null ? p.transform.position : Vector3.zero;
            float max = 0f;
            float tr = Time.time;
            while (p != null && !p.Detonated && Time.time - tr < 4f)
            {
                last = p.transform.position;
                max = Mathf.Max(max, last.y);
                farthest = Mathf.Max(farthest, Away(last));
                yield return null;
            }
            float fuse = Time.time - (t0 + released);
            float dist = Away(last);
            Check("Frag explodes about 2.5 s after it's thrown", fuse > 2.4f && fuse < 2.65f, $"{fuse:F2} s");
            Check("It carries across the room and bounces off the far wall", farthest > 8f && dist < farthest - 0.5f, $"reached {farthest:F1} m, came back and went off {dist:F1} m away");
            pulseFire();
            yield return Wait(0.2f);
            Check("Shooting works again after the throw", w.AmmoInMagazine == mag - 1, $"magazine {mag} -> {w.AmmoInMagazine}");
            yield return Wait(0.5f);
        }

        private void pulseFire() { StartCoroutine(FireOnce()); }
        private IEnumerator FireOnce() { holdFire = true; yield return null; holdFire = false; }

        private IEnumerator ThrowBlocking()
        {
            yield return Place(Home, 90f);
            inv.Set(ThrowableKind.Frag, 0, 0);
            int c0 = throwing.ThrowCount;
            pulseLethal = true; yield return Wait(0.1f);
            pulseTactical = true; yield return Wait(0.1f);
            Check("With none left, G and T do nothing", throwing.ThrowCount == c0 && !throwing.IsThrowing, $"throws +{throwing.ThrowCount - c0}");

            inv.Set(ThrowableKind.Frag, 2, 0);
            pulseMelee = true;
            yield return null; yield return null;
            pulseLethal = true;
            yield return Wait(0.1f);
            Check("Can't throw in the middle of a knife slash", melee.IsAttacking && !throwing.IsThrowing && inv.LethalCount == 2, $"knifing {melee.IsAttacking}, throwing {throwing.IsThrowing}");
            yield return Wait(melee.Duration + 0.1f);

            int a0 = melee.AttackCount;
            pulseLethal = true;
            yield return null; yield return null;
            pulseMelee = true;
            yield return Wait(0.1f);
            Check("Can't knife in the middle of a throw", throwing.IsThrowing && melee.AttackCount == a0, $"throwing {throwing.IsThrowing}, slashes +{melee.AttackCount - a0}");
            yield return WaitForDetonation(throwing);
        }

        // ------------------------------------------------------------------ models, aiming, cooking

        private IEnumerator PackModels()
        {
            string MeshFrom(GameObject m) => m == null ? "missing" : string.Join(", ", m.GetComponentsInChildren<MeshFilter>(true).Select(f => f.sharedMesh != null ? AssetDatabase.GetAssetPath(f.sharedMesh) : "none").Distinct());
            string frag = MeshFrom(cfg.fragModel), flash = MeshFrom(cfg.flashbangModel);
            Check("Frag grenade uses the M67 Grenade model from the Asset Store", frag.StartsWith("Assets/M67/") && !frag.Contains(","), frag);
            Check("Flashbang uses the Flash Grenade model from the Asset Store", flash.StartsWith("Assets/flashgrenade/") && !flash.Contains(","), flash);
            bool urp = true; string shaders = "";
            foreach (var m in new[] { cfg.fragModel, cfg.flashbangModel })
                foreach (var r in m.GetComponentsInChildren<Renderer>(true))
                    foreach (var mat in r.sharedMaterials)
                    {
                        urp &= mat != null && mat.shader.name == "Universal Render Pipeline/Lit" && mat.GetTexture("_BaseMap") != null && mat.GetTexture("_BumpMap") != null;
                        shaders = mat != null ? mat.name : "null";
                    }
            Check("They use URP materials with their textures (no pink)", urp, shaders);
            Bounds b = new Bounds(); bool first = true;
            foreach (var r in cfg.fragModel.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mf = r.GetComponent<MeshFilter>();
                var mb = mf.sharedMesh.bounds;
                foreach (var corner in new[] { mb.min, mb.max })
                {
                    Vector3 w = cfg.fragModel.transform.InverseTransformPoint(r.transform.TransformPoint(corner));
                    if (first) { b = new Bounds(w, Vector3.zero); first = false; } else b.Encapsulate(w);
                }
            }
            Check("Frag is real size and centred on its middle", b.size.y > 0.07f && b.size.y < 0.11f && b.center.magnitude < 0.02f, $"size {b.size}, centre {b.center}");
            var buy = FindObjectsByType<ThrowableBuy>(FindObjectsSortMode.None).FirstOrDefault(x => x.Kind == ThrowableKind.Frag);
            var disp = buy != null ? buy.transform.Find("Display0") : null;
            string dm = disp != null ? string.Join(",", disp.GetComponentsInChildren<MeshFilter>().Select(f => AssetDatabase.GetAssetPath(f.sharedMesh)).Distinct()) : "missing";
            Check("Wall buy shows the new model", dm.StartsWith("Assets/M67/"), dm);
            yield return null;
        }

        private IEnumerator HoldAndAim()
        {
            Vector3 from = new Vector3(-1.5f, 0.05f, 7.8f);
            yield return Place(from, 90f, 30f);
            inv.Set(ThrowableKind.Frag, 2, 0);
            yield return WaitFor(() => !weapons.IsSwitching, 2f);
            pulseLethal = true; holdLethal = true;
            yield return Wait(1f);
            Check("Holding G keeps the grenade in your hand, arm drawn back", throwing.IsThrowing && throwing.IsHolding && throwing.HoldingThrowable && throwing.LastThrown == null || (throwing.IsHolding && throwing.HoldingThrowable),
                  $"holding {throwing.IsHolding}, in hand {throwing.HoldingThrowable}, progress {throwing.ThrowProgress:F2}");
            Check("Third person: the body waits with the arm drawn back", body.ThrowPaused && body.PlayingThrow && body.HandThrowableShown != null, $"paused {body.ThrowPaused}, throw anim {body.PlayingThrow}");
            Check("The aim arc shows where it will land", arc != null && arc.Visible && arc.HasLanding && arc.PointCount > 10, arc != null ? $"visible {arc.Visible}, lands {arc.HasLanding} at {arc.LandingPoint}, {arc.PointCount} points" : "no ThrowTrajectory");
            Check("HUD tells you R cooks it", hud.CookTextShown == "Press R to cook", $"'{hud.CookTextShown}'");
            yield return ShootScreen("8_aim_arc");
            body.ThirdPersonVisible = true;
            var third = TempCamera(player.transform.position + player.transform.right * 2.5f + Vector3.up * 2.2f - player.transform.forward * 0.8f, arc.LandingPoint * 0.5f + player.transform.position * 0.5f + Vector3.up * 0.8f);
            Shoot(third, "9_aim_arc_third_person");
            Destroy(third.gameObject);
            body.ThirdPersonVisible = false;

            // turning moves the arc
            Vector3 land1 = arc.LandingPoint;
            weapons.GetShotRay(50f, out _, out Vector3 aim1);
            player.Look.SetLookRotation(70f, 30f);
            int frame0 = Time.frameCount;
            for (int i = 0; i < 5; i++) yield return new WaitForEndOfFrame();
            Vector3 land2 = arc.LandingPoint;
            weapons.GetShotRay(50f, out _, out Vector3 aim2);
            Check("The arc follows where you look", Vector3.Distance(land1, land2) > 0.5f,
                  $"{land1} -> {land2}; yaw {player.transform.eulerAngles.y:F0}, aim {aim1} -> {aim2}, holding {throwing.IsHolding}, visible {arc.Visible}, {Time.frameCount - frame0} frames, arc updates {arc.Updates}");
            player.Look.SetLookRotation(90f, 30f);
            yield return Wait(0.1f);
            Vector3 predicted = arc.LandingPoint;

            holdLethal = false;
            yield return WaitFor(() => throwing.LastThrown != null && !throwing.HoldingThrowable, 1f);
            yield return null; // the arc hides at the end of the frame
            var p = throwing.LastThrown;
            Check("Letting go of G throws it (and the arc goes away)", p != null && !arc.Visible, p != null ? $"thrown, arc visible {arc.Visible}" : "not thrown");
            var rb = p != null ? p.GetComponent<Rigidbody>() : null;
            Vector3 prevV = rb != null ? rb.linearVelocity : Vector3.zero;
            Vector3 landed = Vector3.zero; bool bounced = false;
            float t0 = Time.time;
            while (p != null && !p.Detonated && Time.time - t0 < 2f)
            {
                yield return new WaitForFixedUpdate();
                if (p == null) break;
                Vector3 v = rb.linearVelocity;
                if (prevV.y < -1f && v.y > prevV.y + 1.5f) { landed = p.transform.position; bounced = true; break; }
                prevV = v;
            }
            float miss = Vector3.Distance(new Vector3(landed.x, 0f, landed.z), new Vector3(predicted.x, 0f, predicted.z));
            Check("It lands where the arc said", bounced && miss < 0.6f, $"arc {predicted}, landed {landed}, {miss:F2} m off");
            yield return WaitFor(() => p == null || p.Detonated, 4f);
            yield return WaitFor(() => !throwing.IsThrowing, 1f);
        }

        private IEnumerator Cooking()
        {
            Vector3 from = new Vector3(-1.5f, 0.05f, 7.8f);
            yield return Place(from, 90f, 10f);
            inv.Set(ThrowableKind.Frag, 2, 0);
            var w = weapons.Current;
            w.RefillAll();
            pulseFire(); yield return Wait(0.3f);
            int mag = w.AmmoInMagazine;
            pulseLethal = true; holdLethal = true;
            yield return Wait(0.5f);
            pulseReload = true;
            yield return null; yield return null;
            float cookedAt = Time.time;
            Check("R while holding a frag pulls the pin (cooking)", throwing.Cooking && throwing.CookTimeLeft > 4.9f, $"cooking {throwing.Cooking}, {throwing.CookTimeLeft:F2} s left");
            Check("...instead of reloading the gun", !weapons.IsReloading && w.AmmoInMagazine == mag, $"reloading {weapons.IsReloading}");
            yield return Wait(0.2f);
            Check("HUD counts down the cook", hud.CookTextShown.StartsWith("COOKING"), $"'{hud.CookTextShown}'");
            yield return Wait(1.3f);
            Color c = arc.CurrentColor;
            Check("The arc turns red as the cook runs down", c.g < 0.8f, $"colour {c}");
            yield return ShootScreen("10_cooking");
            holdLethal = false;
            yield return WaitFor(() => throwing.LastThrown != null && !throwing.HoldingThrowable, 1f);
            var p = throwing.LastThrown;
            Check("A cooked frag is marked as cooked when thrown", p != null && throwing.LastThrowWasCooked, $"{throwing.LastThrowWasCooked}");
            yield return WaitFor(() => p == null || p.Detonated, 6f);
            float fuse = Time.time - cookedAt;
            Check("A cooked frag goes off 5 s after R", fuse > 4.9f && fuse < 5.12f, $"{fuse:F2} s after R");
            yield return WaitFor(() => !throwing.IsThrowing, 1f);
            Check("No reload happened after the throw", !weapons.IsReloading, "");

            // molotovs and flashbangs can't be cooked
            inv.Set(ThrowableKind.Molotov, 1, 1);
            pulseLethal = true; holdLethal = true;
            yield return Wait(0.4f);
            pulseReload = true;
            yield return Wait(0.1f);
            Check("Molotovs can't be cooked", throwing.IsHolding && !throwing.Cooking && throwing.CookCount == 1, $"cooking {throwing.Cooking}");
            holdLethal = false;
            yield return WaitFor(() => !throwing.IsThrowing, 2f);
            yield return Wait(0.5f);
            pulseTactical = true; holdTactical = true;
            yield return Wait(0.4f);
            pulseReload = true;
            yield return Wait(0.1f);
            Check("Flashbangs can't be cooked (and T can be held too)", throwing.IsHolding && throwing.ThrowingKind == ThrowableKind.Flashbang && !throwing.Cooking, $"holding {throwing.IsHolding}, cooking {throwing.Cooking}");
            player.Look.SetLookRotation(270f, 10f); // throw it away from us
            yield return null;
            holdTactical = false;
            yield return WaitFor(() => !throwing.IsThrowing, 2f);
            yield return Wait(2.5f);
            foreach (var z in FireZone.Active.ToList()) Destroy(z.gameObject);
        }

        private IEnumerator CookedTooLong()
        {
            yield return Place(Home, 90f);
            inv.Set(ThrowableKind.Frag, 1, 0);
            ph.Health.SetMax(100f, true);
            pulseLethal = true; holdLethal = true;
            yield return Wait(0.3f);
            pulseReload = true;
            yield return null; yield return null;
            float cookedAt = Time.time;
            yield return WaitFor(() => throwing.CookedInHandCount > 0, 6f);
            float held = Time.time - cookedAt;
            holdLethal = false;
            yield return Wait(0.2f);
            Check("Hold a cooked frag 5 s and it goes off in your hand", throwing.CookedInHandCount == 1 && held > 4.9f && held < 5.1f && !throwing.IsThrowing,
                  $"after {held:F2} s, throwing {throwing.IsThrowing}");
            Check("...and it hurts you", ph.Health.Current < 50f && !ph.IsDowned, $"health {ph.Health.Current:F0}/100");
            ph.Health.SetMax(1000000f, true);
            yield return Wait(0.5f);
        }

        // ------------------------------------------------------------------ frag

        private IEnumerator FragDamage()
        {
            yield return Place(Home, 90f);
            Vector3 c = new Vector3(2.5f, 0f, 5f);
            var zs = new List<ZombieController>();
            var walker = spawner.FindType("walker");
            float hm = RoundRules.HealthMultiplier(1);
            foreach (var off in new[] { new Vector3(0.9f, 0f, 0f), new Vector3(-0.7f, 0f, 0.8f), new Vector3(0f, 0f, -1.1f) })
                zs.Add(spawner.Spawn(walker, c + off, Quaternion.Euler(0f, 270f, 0f), hm));
            var far = spawner.Spawn(spawner.FindType("brute"), c + new Vector3(0f, 0f, 3.6f), Quaternion.identity, hm);
            yield return HoldStill(zs.Append(far));
            int p0 = points.Points, k0 = points.Kills;
            int cuts0 = 0;
            ZombieGore.Severed += CountCut;
            void CountCut(ZombieGore g, GoreCut cut) { cuts0++; }

            var frag = Instantiate(cfg.fragPrefab, c + Vector3.up * 0.4f, Quaternion.identity);
            frag.Launch(ThrowableKind.Frag, cfg, player.gameObject, Vector3.zero);
            var cam = TempCamera(c + new Vector3(-4.5f, 2.2f, -2.5f), c + Vector3.up * 0.6f);
            while (!frag.Detonated && frag != null) yield return null;
            yield return null; yield return null; yield return null;
            Shoot(cam, "3_frag_explosion");
            yield return Wait(0.5f);
            Shoot(cam, "4_frag_aftermath");
            Destroy(cam.gameObject);
            ZombieGore.Severed -= CountCut;

            Check("Frag kills the zombies around it (round 1)", zs.All(z => z.IsDead), string.Join(", ", zs.Select(z => z.IsDead ? "dead" : $"alive {z.Health.Current:F0}")));
            Check("Kills from the blast pay kill points and count", points.Kills - k0 >= 3 && points.Points - p0 == (points.Kills - k0) * PlayerPoints.KillPoints + (far.IsDead ? 0 : PlayerPoints.HitPoints),
                  $"+{points.Points - p0} points, +{points.Kills - k0} kills");
            Check("Blast tears zombies apart (limbs or halves)", cuts0 >= 1, $"{cuts0} cuts");
            float brute = far.Health.Current, bruteMax = far.Health.Max;
            Check("Further away the blast does less: brute 3.6 m off is hurt but alive", !far.IsDead && brute < bruteMax && brute > bruteMax * 0.3f, $"brute {brute:F0}/{bruteMax:F0}");
            var pieces = zs.Select(z => z.GetComponentInChildren<Rigidbody>()).Where(r => r != null).ToList();
            Check("Bodies are ragdolls thrown by the blast", zs.All(z => z.GetComponentsInChildren<Rigidbody>().Any(r => !r.isKinematic)), $"{pieces.Count} ragdolls");
            spawner.DespawnAll();
            yield return Wait(0.3f);
        }

        private IEnumerator FragSelfDamageAndWalls()
        {
            // own grenade at your feet: hurts but can't down you from full health
            yield return Place(Home, 90f);
            ph.Health.SetMax(100f, true);
            var frag = Instantiate(cfg.fragPrefab, Home + Vector3.up * 0.3f + Vector3.right * 0.6f, Quaternion.identity);
            frag.Launch(ThrowableKind.Frag, cfg, player.gameObject, Vector3.zero);
            yield return Wait(cfg.fragFuse + 0.2f);
            float hp = ph.Health.Current;
            Check("Your own grenade close by hurts you (at most 75, so it can't down you from full)", hp < 95f && hp >= 25f && !ph.IsDowned, $"health {hp:F0}/100");
            var targets = ThrowableEffects.TargetsInRange(Home + Vector3.up * 0.3f, 7f);
            Check("Blasts never target players (no friendly fire)", targets.All(t => t.health.GetComponent<PlayerHealth>() == null), $"{targets.Count} targets");
            ph.Health.SetMax(1000000f, true);

            // a zombie on the other side of a wall is safe
            var outside = spawner.Spawn(spawner.FindType("walker"), new Vector3(-9.6f, 0f, 8.2f), Quaternion.identity, 2f);
            var inside = spawner.Spawn(spawner.FindType("walker"), new Vector3(-5.6f, 0f, 8.2f), Quaternion.identity, 2f);
            yield return HoldStill(new[] { outside, inside });
            float o0 = outside.Health.Current;
            ThrowableEffects.FragExplosion(new Vector3(-7.2f, 0.05f, 8.2f), cfg, player.gameObject);
            yield return null;
            Check("Walls block the blast", Mathf.Approximately(outside.Health.Current, o0) && inside.Health.Current < inside.Health.Max,
                  $"outside {outside.Health.Current:F0}/{outside.Health.Max:F0} at {outside.transform.position}, inside {inside.Health.Current:F0}/{inside.Health.Max:F0}");
            spawner.DespawnAll();
            yield return Wait(0.3f);
        }

        // ------------------------------------------------------------------ molotov

        private IEnumerator MolotovThrow()
        {
            yield return Place(Home, 90f, 35f); // looking down at the floor a few metres ahead
            inv.Set(ThrowableKind.Molotov, 1, 0);
            pulseLethal = true;
            yield return null; yield return null;
            Check("G throws a molotov when that's what you carry", throwing.IsThrowing && throwing.ThrowingKind == ThrowableKind.Molotov && inv.LethalCount == 0, $"{throwing.ThrowingKind}");
            yield return Wait(0.15f);
            var flame = viewmodel.HeldThrowable != null ? viewmodel.HeldThrowable.GetComponentInChildren<ParticleSystem>() : null;
            Check("First person: molotov in hand", viewmodel.HeldThrowable != null && viewmodel.HeldThrowable.name.Contains("Molotov"), viewmodel.HeldThrowable != null ? viewmodel.HeldThrowable.name : "nothing");
            float t0 = Time.time;
            while (throwing.LastThrown == null && Time.time - t0 < 1f) yield return null;
            var p = throwing.LastThrown;
            yield return null;
            Check("Thrown molotov's rag is alight", p != null && p.GetComponentInChildren<ParticleSystem>() != null, "flame on the rag");
            t0 = Time.time;
            while (p != null && !p.Detonated && Time.time - t0 < 3f) yield return null;
            float broke = Time.time - t0;
            yield return null;
            var zone = FireZone.Active.LastOrDefault();
            Check("It smashes when it hits something and leaves fire on the floor", broke < 1.5f && zone != null && zone.transform.position.y < 0.3f,
                  $"broke after {broke:F2} s, fire at {(zone != null ? zone.transform.position.ToString() : "none")}");
            yield return WaitFor(() => !throwing.IsThrowing, 1f);
            if (zone != null) Destroy(zone.gameObject);
            yield return null;
        }

        private IEnumerator MolotovFire()
        {
            yield return Place(Home, 90f);
            Vector3 c = new Vector3(1.5f, 0f, 3.5f);
            var inFire = spawner.Spawn(spawner.FindType("walker"), c + new Vector3(0.5f, 0f, 0.3f), Quaternion.identity, RoundRules.HealthMultiplier(1));
            var outFire = spawner.Spawn(spawner.FindType("walker"), c + new Vector3(4.2f, 0f, 0f), Quaternion.identity, RoundRules.HealthMultiplier(1));
            var walkOut = spawner.Spawn(spawner.FindType("walker"), c + new Vector3(-0.5f, 0f, -0.5f), Quaternion.identity, 4f); // tough: lasts in the fire
            yield return HoldStill(new[] { inFire, outFire, walkOut }, 12f);
            int p0 = points.Points, k0 = points.Kills;

            var m = Instantiate(cfg.molotovPrefab, c + Vector3.up * 1.2f, Quaternion.identity);
            m.Launch(ThrowableKind.Molotov, cfg, player.gameObject, Vector3.down * 4f);
            yield return WaitFor(() => m == null || m.Detonated, 2f);
            yield return null;
            var zone = FireZone.Active.LastOrDefault();
            Check("Molotov leaves a fire patch 2.4 m in radius", zone != null && Mathf.Approximately(zone.Radius, 2.4f), zone != null ? $"radius {zone.Radius}" : "no fire");
            yield return Wait(0.4f);
            var burn = inFire.GetComponent<ZombieBurn>();
            Check("A zombie standing in it catches fire", burn != null && burn.Burning && inFire.Health.Current < inFire.Health.Max, $"burning {burn != null && burn.Burning}, health {inFire.Health.Current:F0}/{inFire.Health.Max:F0}");
            Check("A zombie outside it doesn't", outFire.GetComponent<ZombieBurn>() == null && Mathf.Approximately(outFire.Health.Current, outFire.Health.Max), "untouched");
            var cam = TempCamera(c + new Vector3(-3.5f, 2f, -3f), c + Vector3.up * 0.5f);
            Shoot(cam, "5_molotov_fire");
            Destroy(cam.gameObject);
            Check("Burning gives no points per tick (only the kill pays)", points.Points == p0, $"+{points.Points - p0} while burning");
            yield return WaitFor(() => inFire.IsDead, 4f);
            Check("Fire kills a round 1 zombie in about 2-3 s", inFire.IsDead, $"health {inFire.Health.Current:F0}");
            Check("The kill pays the normal 60", points.Points - p0 == PlayerPoints.KillPoints && points.Kills == k0 + 1, $"+{points.Points - p0}, kills +{points.Kills - k0}");

            // players in it get hurt
            yield return Place(c + new Vector3(-0.3f, 0.05f, 0f), 90f);
            yield return Wait(0.3f);
            float hp0 = ph.Health.Current;
            yield return Wait(1f);
            float lost = hp0 - ph.Health.Current;
            Check("Standing in the fire hurts you about 12 per second", lost > 8f && lost < 16f, $"-{lost:F1} in 1 s");
            yield return Place(Home, 90f);
            // walking out keeps the zombie burning for a moment
            walkOut.GetComponent<UnityEngine.AI.NavMeshAgent>().Warp(c + new Vector3(4.5f, 0f, 0f));
            float h1 = walkOut.Health.Current;
            yield return Wait(1.5f);
            float h2 = walkOut.Health.Current;
            yield return Wait(cfg.burnAfter);
            float h3 = walkOut.Health.Current;
            yield return Wait(0.6f);
            Check("Leaving the fire: it keeps burning about 2.5 s, then goes out", h2 < h1 && Mathf.Approximately(walkOut.Health.Current, h3) && !walkOut.GetComponent<ZombieBurn>().Burning,
                  $"{h1:F0} -> {h2:F0} -> {h3:F0} -> {walkOut.Health.Current:F0}");

            yield return WaitFor(() => zone == null || !zone.Burning, cfg.fireDuration);
            Check("The fire burns out after 8 s", zone == null || !zone.Burning, "out");
            yield return Wait(3f);
            Check("And then it's cleaned up", zone == null, "gone");
            spawner.DespawnAll();
            yield return Wait(0.2f);
        }

        // ------------------------------------------------------------------ flashbang

        private IEnumerator FlashbangStun()
        {
            yield return Place(Home, 90f);
            Vector3 c = new Vector3(2f, 0f, 6f);
            var seen = spawner.Spawn(spawner.FindType("walker"), c + new Vector3(3f, 0f, 0f), Quaternion.Euler(0f, 270f, 0f), 2f);
            var hidden = spawner.Spawn(spawner.FindType("walker"), new Vector3(-9.6f, 0f, 8.2f), Quaternion.identity, 2f);
            yield return WaitFor(() => seen.CurrentState != ZombieController.State.Spawning && hidden.CurrentState != ZombieController.State.Spawning, 4f);
            float h0 = seen.Health.Current;
            ThrowableEffects.Flash(c, cfg, player.gameObject);
            yield return null;
            Check("Flashbang stuns a zombie that sees it (about 4 s at 3 m)", seen.IsStunned && seen.StunTimeLeft > 3.5f && seen.StunTimeLeft < 5f, $"stunned {seen.IsStunned}, {seen.StunTimeLeft:F1} s");
            Check("...but not one behind a wall", !hidden.IsStunned, $"{hidden.CurrentState}");
            Check("Flashbangs do no damage", Mathf.Approximately(seen.Health.Current, h0), $"{seen.Health.Current:F0}");

            // a dazed zombie right next to you doesn't attack
            seen.GetComponent<UnityEngine.AI.NavMeshAgent>().Warp(Home + Vector3.right * 0.9f);
            ph.Health.SetMax(100f, true);
            Vector3 before = seen.transform.position;
            yield return Wait(2f);
            Check("A stunned zombie stands still and doesn't attack", seen.IsStunned && Vector3.Distance(before, seen.transform.position) < 0.3f && Mathf.Approximately(ph.Health.Current, 100f),
                  $"moved {Vector3.Distance(before, seen.transform.position):F2} m, your health {ph.Health.Current:F0}");
            ph.Health.SetMax(1000000f, true);
            yield return WaitFor(() => !seen.IsStunned, 4f);
            Check("When the stun wears off it comes for you again", !seen.IsStunned && seen.CurrentState != ZombieController.State.Staggered, $"{seen.CurrentState}");
            spawner.DespawnAll();
            yield return Wait(0.3f);
        }

        private IEnumerator FlashbangBlind()
        {
            yield return Place(Home, 90f, 35f);
            inv.Set(ThrowableKind.Frag, 0, 2);
            pulseTactical = true;
            yield return null; yield return null;
            Check("T throws a flashbang", throwing.IsThrowing && throwing.ThrowingKind == ThrowableKind.Flashbang && inv.TacticalCount == 1 && hud.TacticalCountShown == "x1",
                  $"{throwing.ThrowingKind}, left {inv.TacticalCount}, HUD '{hud.TacticalCountShown}'");
            yield return WaitFor(() => throwing.LastThrown != null, 1f);
            var p = throwing.LastThrown;
            yield return WaitFor(() => p == null || p.Detonated, 3f);
            yield return null;
            float facing = throwing.BlindAmount;
            yield return null;
            yield return ShootScreen("6_flashbang_whiteout");
            Check("Looking at it whites out your screen", facing > 0.6f && hud.FlashWhiteShown > 0.55f, $"blind {facing:F2}, HUD white {hud.FlashWhiteShown:F2}");
            yield return Wait(cfg.blindTime + 0.3f);
            Check("Your sight comes back within 3.5 s", throwing.BlindAmount == 0f && hud.FlashWhiteShown < 0.01f, $"blind {throwing.BlindAmount:F2}");

            // same throw, but turn away before it pops
            yield return Place(Home, 90f, 35f);
            pulseTactical = true;
            yield return WaitFor(() => throwing.LastThrown != null && throwing.LastThrown != p, 1f);
            var p2 = throwing.LastThrown;
            yield return Wait(0.6f);
            player.Look.SetLookRotation(270f, 0f);
            yield return WaitFor(() => p2 == null || p2.Detonated, 3f);
            yield return null;
            float away = throwing.BlindAmount;
            Check("Turned away it's much weaker", away < facing * 0.6f, $"facing {facing:F2}, turned away {away:F2}");
            yield return Wait(cfg.blindTime + 0.3f);
        }

        // ------------------------------------------------------------------ downed

        private IEnumerator DownedMidThrow()
        {
            yield return Place(Home, 90f);
            inv.Set(ThrowableKind.Frag, 1, 0);
            pulseLethal = true;
            yield return Wait(0.1f);
            ph.Health.SetMax(100f, true);
            ph.Health.TakeDamage(new DamageInfo(100000f, player.transform.position, Vector3.forward, null, "test"));
            rounds.StopRounds();
            yield return null; yield return null;
            var p = throwing.LastThrown;
            Check("Downed mid-throw: the grenade drops at your feet", ph.IsDowned && !throwing.IsThrowing && !weapons.ThrowBusy && p != null && !p.Detonated
                      && Vector3.Distance(new Vector3(p.transform.position.x, 0f, p.transform.position.z), new Vector3(Home.x, 0f, Home.z)) < 1.2f,
                  $"downed {ph.IsDowned}, throwing {throwing.IsThrowing}, grenade {(p != null ? p.transform.position.ToString() : "none")}");
            inv.Set(ThrowableKind.Frag, 2, 0);
            int c0 = throwing.ThrowCount;
            pulseLethal = true;
            yield return Wait(0.2f);
            Check("No throwing while downed", throwing.ThrowCount == c0, $"throws +{throwing.ThrowCount - c0}");
            ph.Revive();
            ph.Health.SetMax(1000000f, true);
            rounds.StopRounds();
            yield return Wait(3f); // let the dropped one go off
        }

        // ------------------------------------------------------------------ supply

        private IEnumerator Supply()
        {
            inv.Set(ThrowableKind.Frag, 1, 0);
            rounds.SkipToRound(2);
            yield return null;
            Check("Each new round gives 2 more", inv.LethalCount == 3, $"{inv.LethalCount}");
            rounds.SkipToRound(3);
            yield return null;
            Check("...up to 4 at most", inv.LethalCount == 4, $"{inv.LethalCount}");
            rounds.StopRounds();
            inv.Set(ThrowableKind.Molotov, 0, 0);
            FindAnyObjectByType<PowerUpManager>().Apply(PowerUpType.MaxAmmo);
            yield return null;
            Check("Max Ammo fills your grenades and flashbangs", inv.LethalKind == ThrowableKind.Molotov && inv.LethalCount == 4 && inv.TacticalCount == 3, $"{inv.LethalKind} x{inv.LethalCount}, flash x{inv.TacticalCount}");
            rounds.Restart();
            yield return null;
            Check("A new game resets to 2 frags", inv.LethalKind == ThrowableKind.Frag && inv.LethalCount == 2 && inv.TacticalCount == 0, $"{inv.LethalKind} x{inv.LethalCount}, flash x{inv.TacticalCount}");
            rounds.StopRounds();
            yield return Wait(0.3f);
        }

        private IEnumerator WallBuys()
        {
            var buys = FindObjectsByType<ThrowableBuy>(FindObjectsSortMode.None);
            ThrowableBuy Buy(ThrowableKind k) => buys.FirstOrDefault(b => b.Kind == k);
            Check("Three wall buys in the starting room", buys.Length == 3 && buys.All(b => b.transform.position.x < -7.5f && b.transform.position.z > 6.5f && b.transform.position.z < 9.5f),
                  string.Join(", ", buys.Select(b => $"{b.Kind} at {b.transform.position}")));
            if (buys.Length != 3) yield break;

            inv.Set(ThrowableKind.Frag, 1, 0);
            points.ResetTo(1000);
            var mol = Buy(ThrowableKind.Molotov);
            yield return Place(new Vector3(-6.8f, 0.05f, mol.transform.position.z), 270f);
            yield return Wait(0.3f);
            Check("Walking up shows the price", ReferenceEquals(interactor.Focus, mol) && interactor.Prompt == "Press F to buy Molotovs [Cost: 750]" && mol.NameVisible,
                  $"prompt '{interactor.Prompt}', name shown {mol.NameVisible}");
            var cam = TempCamera(new Vector3(-5.2f, 1.6f, 8f), new Vector3(-7.8f, 1.3f, 8f));
            Shoot(cam, "7_wall_buys");
            Destroy(cam.gameObject);
            pulseInteract = true;
            yield return Wait(0.2f);
            Check("Buying molotovs swaps out the frags and fills to 4", points.Points == 250 && inv.LethalKind == ThrowableKind.Molotov && inv.LethalCount == 4, $"points {points.Points}, {inv.LethalKind} x{inv.LethalCount}");
            Check("When full the prompt says so and F does nothing", interactor.Prompt == "Molotovs full", $"'{interactor.Prompt}'");
            pulseInteract = true;
            yield return Wait(0.2f);
            Check("...and nothing is charged", points.Points == 250, $"{points.Points}");

            var frag = Buy(ThrowableKind.Frag);
            yield return Place(new Vector3(-6.8f, 0.05f, frag.transform.position.z), 270f);
            yield return Wait(0.3f);
            Check("Frag grenades cost 250", interactor.Prompt == "Press F to buy Frag Grenades [Cost: 250]", $"'{interactor.Prompt}'");
            pulseInteract = true;
            yield return Wait(0.2f);
            Check("Buying frags swaps back", points.Points == 0 && inv.LethalKind == ThrowableKind.Frag && inv.LethalCount == 4, $"points {points.Points}, {inv.LethalKind} x{inv.LethalCount}");

            var flash = Buy(ThrowableKind.Flashbang);
            yield return Place(new Vector3(-6.8f, 0.05f, flash.transform.position.z), 270f);
            yield return Wait(0.3f);
            pulseInteract = true;
            yield return Wait(0.2f);
            Check("Not enough points: no flashbangs", interactor.Prompt == "Press F to buy Flashbangs [Cost: 500]" && inv.TacticalCount == 0, $"'{interactor.Prompt}', flash x{inv.TacticalCount}");
            points.ResetTo(500);
            pulseInteract = true;
            yield return Wait(0.2f);
            Check("Flashbangs: 500 for 3, and the lethal slot is kept", points.Points == 0 && inv.TacticalCount == 3 && inv.LethalKind == ThrowableKind.Frag && inv.LethalCount == 4,
                  $"points {points.Points}, flash x{inv.TacticalCount}, {inv.LethalKind} x{inv.LethalCount}");
            yield return Wait(0.2f);
            Check("HUD shows the new counts", hud.LethalCountShown == "x4" && hud.TacticalCountShown == "x3", $"'{hud.LethalCountShown}' '{hud.TacticalCountShown}'");
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Waits until they've risen out of the ground, then dazes them so they stay where they are.</summary>
        private IEnumerator HoldStill(IEnumerable<ZombieController> zs, float seconds = 10f)
        {
            var list = zs.ToList();
            yield return WaitFor(() => list.All(z => z.CurrentState != ZombieController.State.Spawning), 4f);
            foreach (var z in list) z.Stun(seconds);
            yield return null;
        }

        private IEnumerator WaitForDetonation(ThrowController tc)
        {
            yield return WaitFor(() => tc.LastThrown != null, 1f);
            var p = tc.LastThrown;
            yield return WaitFor(() => p == null || p.Detonated, 4f);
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

        private static IEnumerator WaitFor(System.Func<bool> done, float timeout)
        {
            float end = Time.time + timeout;
            while (!done() && Time.time < end) yield return null;
        }

        private Camera TempCamera(Vector3 pos, Vector3 lookAt)
        {
            var go = new GameObject("~TestCam");
            go.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(lookAt - pos));
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = 60f;
            cam.enabled = false;
            return cam;
        }

        /// <summary>What's on screen, first-person gun, grenade and HUD included.</summary>
        private IEnumerator ShootScreen(string name)
        {
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            System.IO.File.WriteAllBytes($"{ShotDir}/{name}.png", tex.EncodeToPNG());
            Destroy(tex);
        }

        private void Shoot(Camera cam, string name)
        {
            if (cam == null) return;
            var rt = RenderTexture.GetTemporary(1280, 720, 24);
            var old = cam.targetTexture;
            cam.targetTexture = rt;
            cam.Render();
            cam.targetTexture = old;
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            System.IO.File.WriteAllBytes($"{ShotDir}/{name}.png", tex.EncodeToPNG());
            Destroy(tex);
        }

        private void Check(string name, bool ok, string detail)
        {
            passed += ok ? 1 : 0;
            failed += ok ? 0 : 1;
            string line = $"{(ok ? "PASS" : "FAIL")}  {name}  ({detail})";
            report.AppendLine(line);
            if (ok) Debug.Log("[ThrowablesTest] " + line); else Debug.LogError("[ThrowablesTest] " + line);
        }

        private void Finish()
        {
            if (player != null) player.ExternalInput = null;
            string summary = $"Throwables play test finished: {passed} passed, {failed} failed.";
            report.AppendLine(summary);
            System.IO.File.WriteAllText("Temp/ThrowablesPlayTest.txt", report.ToString());
            if (failed == 0) Debug.Log("[ThrowablesTest] " + summary); else Debug.LogError("[ThrowablesTest] " + summary);
            EditorApplication.isPlaying = false;
        }
    }
}
