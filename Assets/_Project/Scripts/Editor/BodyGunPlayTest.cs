using System.Collections;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using ZombieWaves.Combat;
using ZombieWaves.Input;
using ZombieWaves.Player;
using ZombieWaves.Rounds;
using ZombieWaves.Weapons;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Automated test of the gun in the body's hand (third person and what other players see):
    /// the right gun is in the right hand, the arms hold it (hip, aimed, reload), the barrel points
    /// where the shots go, and it hides while knifing or downed.
    /// Menu: ZombieWaves > Tests > Run Body Gun Play Test. Writes Temp/BodyGunPlayTest.txt.
    /// </summary>
    [InitializeOnLoad]
    public static class BodyGunPlayTest
    {
        private const string PendingKey = "ZombieWaves.BodyGunPlayTest.Pending";

        static BodyGunPlayTest()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("ZombieWaves/Tests/Run Body Gun Play Test")]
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
            var go = new GameObject("~BodyGunPlayTestRunner");
            go.hideFlags = HideFlags.DontSave;
            go.AddComponent<BodyGunPlayTestRunner>();
        }
    }

    [DefaultExecutionOrder(-200)]
    public class BodyGunPlayTestRunner : MonoBehaviour
    {
        private static readonly string[] Guns =
        {
            "WPN_Pistol", "WPN_SMG", "WPN_Shotgun", "WPN_AssaultRifle", "WPN_LMG", "WPN_AK74", "WPN_M107", "WPN_ArcCaster",
            "WPN_Pistol_Upgraded", "WPN_AssaultRifle_Upgraded",
        };
        private const float MaxBarrelError = 2f; // degrees between the barrel and the shot direction

        private PlayerController player;
        private WeaponController weapons;
        private WeaponInventory inventory;
        private BodyWeaponHolder holder;
        private PlayerBodyAnimator body;
        private PlayerDebugKeys debugKeys;
        private Animator animator;
        private Camera mainCam;
        private readonly StringBuilder report = new StringBuilder();
        private int passed, failed;
        private bool aim, pulseFire, pulseMelee, pulseReload;

        private void Update()
        {
            if (player == null) return;
            var f = new PlayerInputFrame { SelectSlot = -1, AimHeld = aim };
            if (pulseFire) { f.FirePressed = true; f.FireHeld = true; pulseFire = false; }
            if (pulseMelee) { f.MeleePressed = true; pulseMelee = false; }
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
            holder = player.GetComponent<BodyWeaponHolder>();
            body = player.GetComponent<PlayerBodyAnimator>();
            debugKeys = player.GetComponent<PlayerDebugKeys>();
            animator = body != null ? body.Animator : null;
            mainCam = player.Look.Camera;
            Check("Player has the body gun holder, body, weapons and third-person switch", holder != null && body != null && animator != null && weapons != null && inventory != null && debugKeys != null,
                  $"holder {holder != null}, body {body != null}, weapons {weapons != null}, debug keys {debugKeys != null}");
            if (holder == null || animator == null || debugKeys == null) { Finish(); yield break; }

            var hand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            Check("Gun mount sits in the body's right hand", holder.GunRoot != null && holder.GunRoot.parent == hand, holder.GunRoot != null ? $"under {holder.GunRoot.parent.name}" : "missing");
            int arms = animator.GetLayerIndex(BodyWeaponHolder.ArmsLayer), knife = animator.GetLayerIndex(PlayerBodyAnimator.MeleeLayer);
            Check("Body has an arms layer for holding guns, under the knife layer", arms > 0 && knife > arms, $"arms layer {arms}, knife layer {knife}");

            player.Motor.Teleport(new Vector3(0f, 0.05f, -29.5f), Quaternion.Euler(0f, 180f, 0f));
            player.Look.SetLookRotation(180f, 0f);
            yield return Give("WPN_Pistol");

            // ---- first person: the hand gun is there, but only as a shadow
            Check("First person: the body holds the gun", holder.GunVisible && holder.ShownWeapon == weapons.Current.Definition, $"visible {holder.GunVisible}, {Name(holder.ShownWeapon)}");
            Check("First person: the body gun only casts a shadow (you see the first-person gun instead)", AllShadow(UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly), Modes());

            // ---- third person
            debugKeys.SetThirdPerson(true);
            yield return Wait(0.4f);
            Check("Third person: the body gun is drawn", AllShadow(UnityEngine.Rendering.ShadowCastingMode.On), Modes());
            Check("Third person: arms hold the pistol at the hip", holder.ArmsState == BodyWeaponHolder.PistolHipState && holder.ArmsWeight > 0.99f && animator.GetLayerWeight(arms) > 0.99f,
                  $"{holder.ArmsState}, weight {holder.ArmsWeight:F2}");
            float grip = GripToPalm(hand);
            Check("Gun grip sits in the palm", grip < 0.02f, $"{grip * 100f:F1} cm");

            foreach (var gun in Guns) yield return CheckGun(gun, hand);

            // ---- looking up and down: the upper body follows and the barrel stays on the aim
            yield return Give("WPN_AssaultRifle");
            aim = true;
            foreach (float pitch in new[] { -35f, 35f })
            {
                player.Look.SetLookRotation(180f, pitch);
                yield return Wait(0.5f);
                Check($"Aiming {(pitch < 0 ? "up" : "down")} {Mathf.Abs(pitch):F0} deg: barrel follows the aim", holder.BarrelAimError < MaxBarrelError, $"{holder.BarrelAimError:F2} deg");
            }
            player.Look.SetLookRotation(180f, 0f);
            yield return Wait(0.3f);

            // ---- firing: the flash shows at the body gun's muzzle
            bool flashed = false;
            Transform flash = holder.Muzzle != null ? holder.Muzzle.Find("MuzzleFlash") : null;
            pulseFire = true;
            for (int i = 0; i < 6 && !flashed; i++) { yield return null; flashed = flash != null && flash.gameObject.activeSelf; }
            Check("Firing flashes the body gun's muzzle", flashed, flash != null ? $"flash {flashed}" : "no flash on the model");
            aim = false;
            yield return Wait(0.4f);

            // ---- reload
            inventory.Current.AmmoInMagazine = 2;
            pulseReload = true;
            yield return Wait(0.25f);
            Check("Reloading plays the rifle reload on the arms", weapons.IsReloading && holder.ArmsState == BodyWeaponHolder.RifleReloadState, $"reloading {weapons.IsReloading}, {holder.ArmsState}");
            float until = Time.time + 5f;
            while (weapons.IsReloading && Time.time < until) yield return null;
            yield return Wait(0.3f);
            Check("After the reload the arms go back to the hip stance", !weapons.IsReloading && holder.ArmsState == BodyWeaponHolder.RifleHipState && holder.GunVisible,
                  $"reloading {weapons.IsReloading}, {holder.ArmsState}, visible {holder.GunVisible}");

            // ---- knife: the gun is put away while slashing
            pulseMelee = true;
            yield return Wait(0.12f);
            Check("Knifing hides the body gun", !holder.GunVisible && body.PlayingKnifeAttack, $"gun visible {holder.GunVisible}, slash {body.PlayingKnifeAttack}");
            until = Time.time + 3f;
            while ((body.PlayingKnifeAttack || weapons.MeleeBusy) && Time.time < until) yield return null;
            yield return Wait(0.3f);
            Check("After the slash the gun is back in hand", holder.GunVisible, $"visible {holder.GunVisible}");

            // ---- downed: no gun in the hand while down; back after the revive
            var ph = player.GetComponent<PlayerHealth>();
            var h = player.GetComponent<Health>();
            if (ph != null && h != null)
            {
                h.TakeDamage(new DamageInfo(h.Current + 10f, player.transform.position, Vector3.forward, null, "test"));
                yield return Wait(1.2f);
                Check("Downed: the body gun is hidden", ph.IsDowned && !holder.GunVisible, $"downed {ph.IsDowned}, gun visible {holder.GunVisible}");
                ph.Revive();
                until = Time.time + 5f;
                while (!holder.GunVisible && Time.time < until) yield return null;
                yield return Wait(0.3f);
                Check("Revived: the gun is back in hand", !ph.IsDowned && holder.GunVisible && holder.ShownWeapon == weapons.Current.Definition,
                      $"downed {ph.IsDowned}, visible {holder.GunVisible}, {Name(holder.ShownWeapon)} / {Name(weapons.Current?.Definition)}");
            }
            else Check("Player has health for the downed check", false, "missing PlayerHealth/Health");

            // ---- back to first person
            debugKeys.SetThirdPerson(false);
            yield return Wait(0.3f);
            Check("Back in first person: the body gun is a shadow only again", AllShadow(UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly), Modes());

            Finish();
        }

        private IEnumerator CheckGun(string asset, Transform hand)
        {
            yield return Give(asset);
            var def = weapons.Current != null ? weapons.Current.Definition : null;
            bool pistol = def != null && def.weaponClass == WeaponClass.Pistol;
            Check($"{asset}: the body holds this gun", holder.GunVisible && holder.ShownWeapon == def && holder.Model != null && holder.Model.name.Contains(def.weaponId),
                  $"visible {holder.GunVisible}, {Name(holder.ShownWeapon)}, model {(holder.Model != null ? holder.Model.name : "none")}");
            Check($"{asset}: hip stance, barrel on the aim", holder.ArmsState == (pistol ? BodyWeaponHolder.PistolHipState : BodyWeaponHolder.RifleHipState) && holder.BarrelAimError < MaxBarrelError,
                  $"{holder.ArmsState}, {holder.BarrelAimError:F2} deg");
            float grip = GripToPalm(hand);
            aim = true;
            yield return Wait(0.6f);
            Check($"{asset}: aiming raises the gun, barrel on the aim", holder.ArmsState == (pistol ? BodyWeaponHolder.PistolAimState : BodyWeaponHolder.RifleAimState) && holder.AimBlend > 0.99f && holder.BarrelAimError < MaxBarrelError,
                  $"{holder.ArmsState}, blend {holder.AimBlend:F2}, {holder.BarrelAimError:F2} deg");
            Vector3 vp = holder.Muzzle != null ? mainCam.WorldToViewportPoint(holder.Muzzle.position) : new Vector3(-1f, -1f, -1f);
            Check($"{asset}: muzzle is on screen in front of the camera while aiming", vp.z > 0f && vp.x > 0f && vp.x < 1f && vp.y > 0f && vp.y < 1f, $"viewport ({vp.x:F2}, {vp.y:F2}, {vp.z:F2} m)");
            Check($"{asset}: grip stays in the palm", grip < 0.02f && GripToPalm(hand) < 0.02f, $"hip {grip * 100f:F1} cm, aimed {GripToPalm(hand) * 100f:F1} cm");
            aim = false;
            yield return Wait(0.4f);
        }

        private IEnumerator Give(string asset)
        {
            var def = AssetDatabase.LoadAssetAtPath<WeaponDefinition>("Assets/_Project/ScriptableObjects/Weapons/" + asset + ".asset");
            if (def == null) { Check(asset + " exists", false, "missing asset"); yield break; }
            if (weapons.Current == null || weapons.Current.Definition != def) inventory.Select(inventory.Give(def), true);
            float until = Time.time + 3f;
            while (weapons.IsSwitching && Time.time < until) yield return null;
            yield return Wait(0.5f);
        }

        /// <summary>Distance from the gun's grip to the palm (5 cm along the fingers from the wrist).</summary>
        private float GripToPalm(Transform hand)
        {
            if (holder.Model == null) return 99f;
            var middle = animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
            Vector3 palm = hand.position + (middle.position - hand.position).normalized * 0.05f;
            Vector3 grip = holder.Model.TransformPoint(BodyWeaponHolder.GripPoint(holder.Model));
            return Vector3.Distance(grip, palm);
        }

        private bool AllShadow(UnityEngine.Rendering.ShadowCastingMode mode)
        {
            if (holder.Model == null) return false;
            int n = 0;
            foreach (var r in holder.Model.GetComponentsInChildren<Renderer>(true))
            {
                if (r.transform.parent != null && r.transform.parent.name == "Muzzle") continue; // the flash never casts shadows
                if (r.name == "MuzzleFlash" || r.GetComponentInParent<Light>(true) != null) continue;
                n++;
                if (r.shadowCastingMode != mode) return false;
            }
            return n > 0;
        }

        private string Modes()
        {
            if (holder.Model == null) return "no model";
            var r = holder.Model.GetComponentInChildren<MeshRenderer>(true);
            return r != null ? r.shadowCastingMode.ToString() : "no renderer";
        }

        private static string Name(WeaponDefinition d) => d != null ? d.name : "none";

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
            if (ok) Debug.Log("[BodyGunTest] " + line); else Debug.LogError("[BodyGunTest] " + line);
        }

        private void Finish()
        {
            if (player != null) player.ExternalInput = null;
            string summary = $"Body gun play test finished: {passed} passed, {failed} failed.";
            report.AppendLine(summary);
            System.IO.File.WriteAllText("Temp/BodyGunPlayTest.txt", report.ToString());
            if (failed == 0) Debug.Log("[BodyGunTest] " + summary); else Debug.LogError("[BodyGunTest] " + summary);
            EditorApplication.isPlaying = false;
        }
    }
}
