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
    /// in the rear notch or aperture, exactly on the screen centre where the bullets go (a scoped gun
    /// shows the scope picture instead), and the hip crosshair must hide while aiming and come back after.
    /// It also checks each gun's working parts: muzzle at the barrel tip, bolt/slide/pump and trigger on a shot,
    /// magazine out and in on a reload.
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
            "WPN_Pistol", "WPN_SMG", "WPN_Shotgun", "WPN_AssaultRifle", "WPN_LMG", "WPN_AK74", "WPN_M107", "WPN_ArcCaster",
            "WPN_Pistol_Upgraded", "WPN_AssaultRifle_Upgraded", "WPN_M107_Upgraded",
        };

        private PlayerController player;
        private WeaponController weapons;
        private WeaponInventory inventory;
        private WeaponViewmodel viewmodel;
        private PlayerHUD hud;
        private Camera mainCam, vmCam;
        private readonly StringBuilder report = new StringBuilder();
        private int passed, failed;
        private bool aim, pulseFire, pulseReload;

        private void Update()
        {
            if (player == null) return;
            var f = new PlayerInputFrame { SelectSlot = -1, AimHeld = aim };
            if (pulseFire) { f.FirePressed = true; f.FireHeld = true; pulseFire = false; }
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
            yield return ThirdPerson();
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
            Check($"{n}: no third-person reticle in first person", hud.AimReticleShown < 0.05f, $"{hud.AimReticleShown:F2}");

            var model = viewmodel.transform.childCount > 0 ? FindModel() : null;
            Vector2 c = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            if (def.scoped)
            {
                // through a scope: the scope picture replaces the gun, and the scope's axis is the aim line
                var sr = model != null ? model.Find("IronSights/ScopeRear") : null;
                var sf = model != null ? model.Find("IronSights/ScopeFront") : null;
                Check($"{n}: gun has a scope", sr != null && sf != null && model.Find("Model/Scope") != null, $"axis markers {sr != null && sf != null}");
                yield return new WaitForEndOfFrame();
                Check($"{n}: aimed in, the scope view fills the screen and the gun model hides", hud.ScopeOverlayShown && viewmodel.ScopeView && viewmodel.ModelHiddenForScope,
                      $"overlay {hud.ScopeOverlayShown}, scope view {viewmodel.ScopeView}, model hidden {viewmodel.ModelHiddenForScope}");
                Check($"{n}: zooms right in through the scope", mainCam.fieldOfView < def.adsFieldOfView + 1f, $"FOV {mainCam.fieldOfView:F1}");
                if (sr != null && sf != null)
                {
                    float worst = 0f;
                    float end2 = Time.time + 0.4f;
                    while (Time.time < end2)
                    {
                        yield return new WaitForEndOfFrame();
                        foreach (var m in new[] { sr, sf })
                        {
                            Vector3 sp = vmCam.WorldToScreenPoint(m.position);
                            worst = Mathf.Max(worst, Vector2.Distance(new Vector2(sp.x, sp.y), c));
                        }
                    }
                    Check($"{n}: the scope's axis is the aim line (both lenses on the screen centre)", worst <= 3f, $"worst {worst:F1} px off");
                }
                aim = false;
                yield return Wait(0.12f);
                Check($"{n}: starting to lower the gun drops the scope view straight away", !hud.ScopeOverlayShown && !viewmodel.ModelHiddenForScope,
                      $"overlay {hud.ScopeOverlayShown}, model hidden {viewmodel.ModelHiddenForScope}");
                yield return Wait(def.adsTime + 0.5f);
                Check($"{n}: crosshair comes back after aiming", hud.CrosshairShown > 0.95f, $"{hud.CrosshairShown:F2}");
                yield return WorkingParts(def, n);
                yield break;
            }
            Check($"{n}: no scope picture on an iron-sighted gun", !hud.ScopeOverlayShown && !viewmodel.ModelHiddenForScope, $"overlay {hud.ScopeOverlayShown}");

            var dot = model != null ? model.Find("IronSights/FrontDot") : null;
            var earL = model != null ? model.Find("IronSights/RearEarL") : null;
            var earR = model != null ? model.Find("IronSights/RearEarR") : null;
            var peep = model != null ? model.Find("IronSights/RearPeep") : null;
            Check($"{n}: gun has a front sight with a bright tip and a rear notch or aperture", dot != null && ((earL != null && earR != null) || peep != null) && model.Find("SightRear") == null,
                  $"dot {dot != null}, ears {earL != null && earR != null}, aperture {peep != null}");
            if (dot == null || ((earL == null || earR == null) && peep == null)) { aim = false; yield break; }

            // measure over half a second of standing still: the sight picture must stay put
            float worstDot = 0f, worstAngle = 0f, highestEar = float.MinValue, worstPeep = 0f, smallestHole = float.MaxValue;
            bool notchStraddles = true;
            float end = Time.time + 0.5f;
            while (Time.time < end)
            {
                yield return new WaitForEndOfFrame();
                Vector3 tip = dot.TransformPoint(new Vector3(0f, 0.5f, 0f));
                Vector3 s = vmCam.WorldToScreenPoint(tip);
                worstDot = Mathf.Max(worstDot, Vector2.Distance(new Vector2(s.x, s.y), c));
                worstAngle = Mathf.Max(worstAngle, Vector3.Angle(tip - mainCam.transform.position, mainCam.transform.forward));
                if (peep != null)
                {
                    Vector3 pc = vmCam.WorldToScreenPoint(peep.position);
                    Vector3 pe = vmCam.WorldToScreenPoint(peep.TransformPoint(new Vector3(0.5f, 0f, 0f)));
                    worstPeep = Mathf.Max(worstPeep, Vector2.Distance(new Vector2(pc.x, pc.y), c));
                    smallestHole = Mathf.Min(smallestHole, Mathf.Abs(pe.x - pc.x));
                }
                else
                {
                    Vector3 l = vmCam.WorldToScreenPoint(earL.TransformPoint(new Vector3(0.5f, 0.5f, -0.5f)));
                    Vector3 r = vmCam.WorldToScreenPoint(earR.TransformPoint(new Vector3(-0.5f, 0.5f, -0.5f)));
                    highestEar = Mathf.Max(highestEar, Mathf.Max(l.y, r.y) - c.y);
                    if (!(l.x < c.x - 3f && r.x > c.x + 3f)) notchStraddles = false;
                }
            }
            Check($"{n}: front sight tip sits on the screen centre (where bullets go)", worstDot <= 3f, $"worst {worstDot:F1} px off, {worstAngle:F2} deg from the aim line");
            if (peep != null)
            {
                Check($"{n}: the rear aperture is centred on the aim point", worstPeep <= 3f, $"worst {worstPeep:F1} px off");
                Check($"{n}: the front tip shows inside the aperture", smallestHole > 4f, $"aperture radius {smallestHole:F1} px");
            }
            else
            {
                Check($"{n}: rear sight doesn't cover the aim point", highestEar <= 3f, $"ear tops {highestEar:F1} px from centre");
                Check($"{n}: the tip shows through the rear notch", notchStraddles, notchStraddles ? "gap either side" : "notch not around the centre");
            }

            aim = false;
            yield return Wait(def.adsTime + 0.5f);
            Check($"{n}: crosshair comes back after aiming", hud.CrosshairShown > 0.95f, $"{hud.CrosshairShown:F2}");
            yield return WorkingParts(def, n);
        }

        /// <summary>The gun's real parts move: the bolt or slide cycles on a shot, the magazine comes out on a reload.</summary>
        private IEnumerator WorkingParts(WeaponDefinition def, string n)
        {
            var parts = viewmodel.GunParts;
            if (def.weaponClass == WeaponClass.Special)
            {
                // no bolt or magazine to work, but the hands still hold it where the parts say
                Check($"{n}: wonder weapon: both hands hold it, no bolt or magazine", parts != null && parts.Bound && parts.Bolt == null && parts.Magazine == null,
                      parts == null ? "no parts" : $"bound {parts.Bound}, bolt {parts.Bolt != null}, mag {parts.Magazine != null}");
                yield break;
            }
            Check($"{n}: gun has working parts, hooked up to the trigger", parts != null && parts.Bound, parts == null ? "none" : $"bound {parts.Bound}");
            if (parts == null) yield break;
            var model = FindModel();
            var muzzle = model != null ? model.Find("Muzzle") : null;
            Bounds b = default; bool first = true;
            foreach (var r in model.GetComponentsInChildren<MeshRenderer>())
            {
                if (r.transform.IsChildOf(muzzle) || r.name == "FrontDot") continue;
                if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds);
            }
            float ahead = muzzle != null ? Vector3.Dot(muzzle.position - b.center, model.forward) : -1f;
            Check($"{n}: muzzle flash comes out of the barrel tip", muzzle != null && Mathf.Abs(model.InverseTransformPoint(muzzle.position).x) < 0.002f && ahead > 0.1f,
                  muzzle == null ? "no muzzle" : $"{ahead:F2} m ahead of the middle, x {model.InverseTransformPoint(muzzle.position).x * 1000f:F1} mm");

            var w = weapons.Current;
            w.AmmoInMagazine = Mathf.Max(2, w.AmmoInMagazine);
            float bestBolt = 0f, bestTrigger = 0f;
            Vector3 boltRest = parts.Bolt != null ? parts.Bolt.localPosition : Vector3.zero;
            float boltMoved = 0f;
            pulseFire = true;
            float end = Time.time + 0.6f;
            while (Time.time < end)
            {
                yield return new WaitForEndOfFrame();
                bestBolt = Mathf.Max(bestBolt, parts.BoltBack);
                bestTrigger = Mathf.Max(bestTrigger, parts.TriggerPulled);
                if (parts.Bolt != null) boltMoved = Mathf.Max(boltMoved, Vector3.Distance(parts.Bolt.localPosition, boltRest));
            }
            if (parts.CyclesOnShot)
                Check($"{n}: the bolt / slide / pump works on every shot", bestBolt > 0.5f && boltMoved > 0.01f, $"{boltMoved * 1000f:F0} mm");
            else
                Check($"{n}: the cocking handle stays put while firing", boltMoved < 0.001f, $"{boltMoved * 1000f:F1} mm");
            Check($"{n}: the trigger is pulled", bestTrigger > 0.5f, $"{bestTrigger:F1}");
            yield return Wait(Mathf.Max(0.1f, 60f / def.roundsPerMinute));
            Check($"{n}: everything is back at rest after the shot", parts.BoltBack < 0.01f && (parts.Bolt == null || Vector3.Distance(parts.Bolt.localPosition, boltRest) < 0.0005f),
                  $"bolt {parts.BoltBack:F2}");

            if (parts.Magazine == null || def.reloadOneAtATime) yield break;
            Vector3 magRest = parts.Magazine.localPosition;
            w.AmmoInMagazine = parts.LocksWhenEmpty ? 0 : 1;
            if (parts.LocksWhenEmpty)
            {
                for (int i = 0; i < 3; i++) yield return new WaitForEndOfFrame();
                Check($"{n}: the slide locks back on an empty magazine", parts.BoltBack > 0.99f, $"{parts.BoltBack:F2}");
            }
            pulseReload = true;
            yield return null;
            yield return null;
            Check($"{n}: reload starts", weapons.IsReloading, $"{weapons.IsReloading}");
            float most = 0f, mostDrop = 0f, charged = 0f; bool hidden = false;
            end = Time.time + weapons.ReloadDuration + 0.3f;
            while (Time.time < end)
            {
                yield return new WaitForEndOfFrame();
                most = Mathf.Max(most, parts.MagazineOut);
                if (parts.Magazine.gameObject.activeSelf) mostDrop = Mathf.Max(mostDrop, Vector3.Distance(parts.Magazine.localPosition, magRest));
                hidden |= !parts.Magazine.gameObject.activeSelf;
                if (weapons.IsReloading && weapons.ReloadProgress > 0.8f) charged = Mathf.Max(charged, parts.BoltBack);
            }
            Check($"{n}: reloading drops the magazine out and puts a fresh one in", most > 0.95f && mostDrop > 0.1f && hidden, $"out {most:F2}, {mostDrop * 100f:F0} cm, swapped {hidden}");
            Check($"{n}: the magazine is seated again after the reload", parts.Magazine.gameObject.activeSelf && Vector3.Distance(parts.Magazine.localPosition, magRest) < 0.0005f && w.AmmoInMagazine == w.Definition.magazineSize,
                  $"{Vector3.Distance(parts.Magazine.localPosition, magRest) * 1000f:F1} mm, ammo {w.AmmoInMagazine}");
            if (parts.FeedCover != null) Check($"{n}: the feed cover opened for the new belt and closed again", parts.FeedCoverOpen < 0.01f, $"{parts.FeedCoverOpen:F2}");
            if (parts.LocksWhenEmpty) Check($"{n}: the slide goes forward again at the end of the reload", parts.BoltBack < 0.01f, $"{parts.BoltBack:F2}");
            else
            {
                // one round still chambered: a tactical reload, the bolt isn't touched
                Check($"{n}: tactical reload (round chambered): the bolt isn't racked", charged < 0.05f, $"{charged:F2}");
                // run dry: now the reload ends by racking the bolt (or slapping the bolt catch)
                yield return Wait(0.3f);
                w.AmmoInMagazine = 0;
                pulseReload = true;
                yield return null;
                yield return null;
                bool chargesNow = parts.ChargesThisReload;
                charged = 0f;
                end = Time.time + weapons.ReloadDuration + 0.3f;
                while (Time.time < end)
                {
                    yield return new WaitForEndOfFrame();
                    if (weapons.IsReloading && weapons.ReloadProgress > 0.6f) charged = Mathf.Max(charged, parts.BoltBack);
                }
                if (parts.ChargePulls > 0)
                    Check($"{n}: empty reload ends with the bolt racked", chargesNow && charged > 0.5f, $"charges {chargesNow}, {charged:F2}");
                else
                    Check($"{n}: empty reload ends with the bolt catch pressed (bolt-release gun)", chargesNow && w.AmmoInMagazine == w.Definition.magazineSize, $"charges {chargesNow}");
                Check($"{n}: bolt forward after the empty reload", parts.BoltBack < 0.01f && w.AmmoInMagazine == w.Definition.magazineSize, $"{parts.BoltBack:F2}, ammo {w.AmmoInMagazine}");
            }
        }

        private IEnumerator ThirdPerson()
        {
            var keys = player.GetComponent<PlayerDebugKeys>();
            Check("Third person: player has the third-person view switch", keys != null, keys != null ? "yes" : "missing");
            if (keys == null) yield break;
            var def = AssetDatabase.LoadAssetAtPath<WeaponDefinition>("Assets/_Project/ScriptableObjects/Weapons/WPN_Pistol.asset");
            aim = false;
            inventory.Select(inventory.IndexOf(def) >= 0 ? inventory.IndexOf(def) : inventory.Give(def), true);
            player.Motor.Teleport(new Vector3(0f, 0.05f, -29.5f), Quaternion.Euler(0f, 180f, 0f));
            player.Look.SetLookRotation(180f, 12f); // looking a little down: the shots land on the floor ahead
            yield return Wait(0.8f);

            // first person: shots start at the camera
            weapons.GetShotRay(def.range, out Vector3 o1, out Vector3 d1);
            Check("First person: shots start at the camera and go along the view", Vector3.Distance(o1, mainCam.transform.position) < 0.001f && Vector3.Angle(d1, mainCam.transform.forward) < 0.01f,
                  $"{Vector3.Distance(o1, mainCam.transform.position) * 1000f:F1} mm, {Vector3.Angle(d1, mainCam.transform.forward):F3} deg");

            keys.SetThirdPerson(true);
            yield return Wait(0.5f);
            Check("Third person: camera is behind the player", weapons.CameraBehindPlayer && Vector3.Distance(mainCam.transform.position, mainCam.transform.parent.position) > 1f,
                  $"{Vector3.Distance(mainCam.transform.position, mainCam.transform.parent.position):F2} m from the eyes");
            Check("Third person: hip crosshair shows when not aiming", hud.CrosshairShown > 0.95f, $"{hud.CrosshairShown:F2}");
            Check("Third person: no aim reticle when not aiming", hud.AimReticleShown < 0.05f, $"{hud.AimReticleShown:F2}");

            aim = true;
            yield return Wait(def.adsTime + 0.6f);
            Vector2 c = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            Check("Third person: aiming brings up the aim reticle", hud.AimReticleShown > 0.95f, $"{hud.AimReticleShown:F2}");
            Check("Third person: the hip crosshair hides while the reticle shows", hud.CrosshairShown < 0.05f, $"{hud.CrosshairShown:F2}");
            Check("Third person: reticle sits on the screen centre", Vector2.Distance(hud.AimReticleScreenPosition, c) <= 1f, $"{Vector2.Distance(hud.AimReticleScreenPosition, c):F1} px off");
            Check("Third person: reticle ring is small while aimed", hud.AimReticleDiameter > 8f && hud.AimReticleDiameter < 80f, $"{hud.AimReticleDiameter:F0} px");

            weapons.GetShotRay(def.range, out Vector3 o3, out Vector3 d3);
            Check("Third person: shots start at the player's eyes, not the camera", Vector3.Distance(o3, mainCam.transform.parent.position) < 0.001f,
                  $"{Vector3.Distance(o3, mainCam.transform.parent.position) * 1000f:F1} mm from the eyes");
            // the shot line must pass through what's under the reticle
            bool aimHit = Physics.Raycast(mainCam.transform.position + mainCam.transform.forward * 3f, mainCam.transform.forward, out RaycastHit under, 200f, ~0, QueryTriggerInteraction.Ignore);
            float miss = aimHit ? Vector3.Cross(d3, under.point - o3).magnitude : -1f;
            Check("Third person: the shot line goes through the point under the reticle", aimHit && miss < 0.01f, aimHit ? $"{miss * 100f:F2} cm off at {under.distance:F1} m" : "nothing under the reticle");

            // real shots land inside the reticle ring
            var hits = new System.Collections.Generic.List<Vector3>();
            System.Action<ShotHit> onHit = h => hits.Add(h.Point);
            weapons.Hit += onHit;
            for (int i = 0; i < 4; i++)
            {
                weapons.Current.AmmoInMagazine = Mathf.Max(weapons.Current.AmmoInMagazine, 2);
                player.Look.SetLookRotation(180f, 12f); // undo recoil so each shot aims at the same spot
                yield return Wait(0.1f);
                pulseFire = true;
                yield return Wait(0.45f);
            }
            weapons.Hit -= onHit;
            float worst = 0f;
            foreach (var p in hits)
            {
                Vector3 sp = mainCam.WorldToScreenPoint(p);
                worst = Mathf.Max(worst, Vector2.Distance(new Vector2(sp.x, sp.y), c));
            }
            Check("Third person: shots land inside the reticle ring", hits.Count >= 4 && worst <= hud.AimReticleDiameter * 0.5f + 2f,
                  $"{hits.Count} hits, worst {worst:F1} px from centre, ring radius {hud.AimReticleDiameter * 0.5f:F1} px");

            aim = false;
            yield return Wait(def.adsTime + 0.5f);
            Check("Third person: reticle goes away when you stop aiming", hud.AimReticleShown < 0.05f && hud.CrosshairShown > 0.95f, $"reticle {hud.AimReticleShown:F2}, crosshair {hud.CrosshairShown:F2}");

            keys.SetThirdPerson(false);
            aim = true;
            yield return Wait(def.adsTime + 0.5f);
            Check("Back in first person: aiming uses the gun sights again (no reticle)", hud.AimReticleShown < 0.05f && !weapons.CameraBehindPlayer, $"reticle {hud.AimReticleShown:F2}");
            aim = false;
            yield return Wait(0.3f);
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
