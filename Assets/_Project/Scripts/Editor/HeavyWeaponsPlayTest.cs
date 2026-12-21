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
using ZombieWaves.PowerUps;
using ZombieWaves.Rounds;
using ZombieWaves.Weapons;
using ZombieWaves.Zombies;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Automated test of the M2 .50 cal emplacement and the RPG-7.
    /// Menu: ZombieWaves > Tests > Run Heavy Weapons Play Test.
    /// Writes Temp/HeavyWeaponsPlayTest.txt and leaves Play mode. Nothing is saved.
    /// </summary>
    [InitializeOnLoad]
    public static class HeavyWeaponsPlayTest
    {
        private const string PendingKey = "ZombieWaves.HeavyWeaponsPlayTest.Pending";

        static HeavyWeaponsPlayTest()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("ZombieWaves/Tests/Run Heavy Weapons Play Test")]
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
            var go = new GameObject("~HeavyWeaponsPlayTestRunner");
            go.hideFlags = HideFlags.DontSave;
            go.AddComponent<HeavyWeaponsPlayTestRunner>();
        }
    }

    [DefaultExecutionOrder(-200)]
    public class HeavyWeaponsPlayTestRunner : MonoBehaviour
    {
        private PlayerController player;
        private WeaponController weapons;
        private WeaponInventory inventory;
        private PlayerHealth health;
        private PlayerPoints points;
        private PlayerInteractor interactor;
        private ZombieSpawner spawner;
        private MountedGun gun;
        private readonly StringBuilder report = new StringBuilder();
        private int passed, failed;
        private bool fireHeld, pulseInteract, pulseReload, pulseCrouch;
        private float lookYaw = float.NaN, lookPitch;

        private void Update()
        {
            if (player == null) return;
            var f = new PlayerInputFrame { SelectSlot = -1, FireHeld = fireHeld, FirePressed = fireHeld };
            if (pulseCrouch) { f.CrouchPressed = true; pulseCrouch = false; }
            if (pulseInteract) { f.InteractPressed = true; pulseInteract = false; }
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
            { var pum = FindAnyObjectByType<PowerUpManager>(); if (pum != null) pum.DropsEnabled = false; }
            gun = FindAnyObjectByType<MountedGun>();
            Check("Scene has a player, rounds and the M2 emplacement", player != null && rounds != null && gun != null,
                  $"player {player != null}, rounds {rounds != null}, M2 {gun != null}");
            if (player == null || rounds == null || gun == null) { Finish(); yield break; }
            rounds.StopRounds();
            spawner = rounds.Spawner;
            spawner.DespawnAll();
            weapons = player.GetComponent<WeaponController>();
            inventory = player.GetComponentInChildren<WeaponInventory>();
            health = player.GetComponent<PlayerHealth>();
            points = player.GetComponent<PlayerPoints>();
            interactor = player.GetComponentInChildren<PlayerInteractor>();

            yield return MountedGunChecks();
            yield return RpgChecks();
            Finish();
        }

        // ------------------------------------------------------------------ M2

        private Vector3 Behind(float d) => gun.transform.TransformPoint(new Vector3(0f, 0.05f, -d));

        private IEnumerator StandBehindGun()
        {
            player.Motor.Teleport(Behind(1.5f), Quaternion.Euler(0f, gun.transform.eulerAngles.y, 0f));
            player.Look.SetLookRotation(gun.transform.eulerAngles.y, 10f);
            yield return Wait(0.3f);
        }

        private IEnumerator MountedGunChecks()
        {
            var def = gun.Definition;
            Check("M2 definition: .50 cal, 100-round belt, full auto", def != null && def.displayName == "M2 .50 Cal" && def.magazineSize == 100 && def.fireMode == FireMode.FullAuto,
                  def != null ? $"{def.displayName}, belt {def.magazineSize}, {def.fireMode}" : "none");
            Check("The M2 is not in the Mystery Box or on a wall (it stays on its mount)",
                  !MysteryBox.All.Any(b => b.Weapons.Any(e => e.weapon == def)) && !FindObjectsByType<WeaponPickup>(FindObjectsSortMode.None).Any(w => w.Weapon == def), "");
            var obstacles = gun.GetComponentsInChildren<UnityEngine.AI.NavMeshObstacle>();
            Check("Sandbags and the post carve the navmesh (zombies walk around)", obstacles.Length >= 6 && obstacles.All(o => o.carving), $"{obstacles.Length} obstacles");

            yield return StandBehindGun();
            var before = weapons.Current?.Definition;
            Check("Looking at it: 'Press F to man the M2 .50 Cal'", ReferenceEquals(interactor.Focus, gun) && interactor.Prompt == "Press F to man the M2 .50 Cal", $"'{interactor.Prompt}'");

            // can't man it crouched
            pulseCrouch = true;
            yield return Wait(0.6f);
            Check("Crouched: 'Stand up to man the M2 .50 Cal' and F does nothing", gun.GetPrompt(player) == "Stand up to man the M2 .50 Cal" && !gun.CanInteract(player), $"'{gun.GetPrompt(player)}'");
            pulseCrouch = true;
            float up = Time.time + 3f;
            while ((player.Motor.Stance != Stance.Standing || player.Motor.IsChangingStance) && Time.time < up) yield return null;
            yield return Wait(0.2f);

            pulseInteract = true;
            yield return Wait(0.8f);
            Check("F mans the gun", gun.Manned && gun.Operator == player && ReferenceEquals(player.Mount, gun), $"manned {gun.Manned}");
            Check("While manning, your weapon is the M2 belt (100/300)", weapons.Mounted == gun && weapons.Current == gun.Ammo && weapons.Current.AmmoInMagazine == 100 && weapons.Current.ReserveAmmo == 300,
                  $"{weapons.Current?.Definition.displayName} {weapons.Current?.AmmoInMagazine}/{weapons.Current?.ReserveAmmo}");
            float flat = Vector2.Distance(new Vector2(player.transform.position.x, player.transform.position.z), new Vector2(gun.YawPivot.position.x, gun.YawPivot.position.z));
            Check("You stand on the gun's grips, behind the post", flat > 0.9f && flat < 1.2f, $"{flat:F2} m from the post");
            Check("Prompt now says 'Press F to leave the M2 .50 Cal'", interactor.Prompt == "Press F to leave the M2 .50 Cal", $"'{interactor.Prompt}'");
            var parts = gun.Parts;
            Check("Both hands are on the spade grips", parts != null && parts.Bound
                  && Vector3.Distance(parts.RightTarget.position, parts.RightGrip.position) < 0.005f && Vector3.Distance(parts.LeftTarget.position, parts.LeftSupport.position) < 0.005f,
                  parts != null ? $"bound {parts.Bound}" : "no parts");

            // switching guns is blocked
            int slotBefore = inventory.CurrentSlot;
            player.ExternalInput = new PlayerInputFrame { SelectSlot = 1 - Mathf.Max(0, slotBefore) };
            yield return Wait(0.3f);
            Check("Can't switch weapons while manning", weapons.Current == gun.Ammo, weapons.Current?.Definition.displayName);

            // traverse limits
            float centre = gun.transform.eulerAngles.y;
            player.Look.SetLookRotation(centre + 120f, 0f);
            yield return Wait(0.2f);
            float yawOff = Mathf.Abs(Mathf.DeltaAngle(centre, player.transform.eulerAngles.y));
            Check("Traverse stops at the gun's limit", yawOff <= gun.YawLimit + 0.5f && yawOff > gun.YawLimit - 2f, $"{yawOff:F1}° of {gun.YawLimit}");
            Check("The gun turns with you", Mathf.Abs(Mathf.DeltaAngle(gun.YawPivot.eulerAngles.y, player.transform.eulerAngles.y)) < 1.5f, $"gun {gun.YawPivot.eulerAngles.y:F1}, view {player.transform.eulerAngles.y:F1}");
            player.Look.SetLookRotation(centre, -60f);
            yield return Wait(0.2f);
            Check("Elevation stops at the gun's limit", Mathf.Abs(player.Look.Pitch + gun.MaxElevation) < 0.6f, $"{player.Look.Pitch:F1}");
            player.Look.SetLookRotation(centre, 60f);
            yield return Wait(0.2f);
            Check("Depression stops at the gun's limit", Mathf.Abs(player.Look.Pitch - gun.MaxDepression) < 0.6f, $"{player.Look.Pitch:F1}");
            player.Look.SetLookRotation(centre, 0f);
            yield return Wait(0.2f);

            // fire at a zombie down range
            var walker = spawner.FindType("walker");
            Vector3 downRange = Quaternion.Euler(0f, centre, 0f) * Vector3.forward;
            var z = spawner.Spawn(walker, gun.transform.position + downRange * 10f, Quaternion.LookRotation(-downRange), 1f, 0.01f);
            yield return Wait(0.3f);
            AimAt(z.transform.position + Vector3.up * 1.2f);
            var zh = z.GetComponent<Health>();
            int fired = 0;
            System.Action<WeaponInstance> count = _ => fired++;
            weapons.Fired += count;
            fireHeld = true;
            float until = Time.time + 2f;
            while (Time.time < until && !zh.IsDead) { AimAt(z.transform.position + Vector3.up * 1.2f); yield return null; }
            fireHeld = false;
            yield return Wait(0.3f);
            weapons.Fired -= count;
            Check("Firing uses belt rounds", fired > 0 && gun.Ammo.AmmoInMagazine == 100 - fired, $"fired {fired}, belt {gun.Ammo.AmmoInMagazine}");
            Check("The .50 drops a zombie in a couple of rounds", zh.IsDead && fired <= 4, $"dead {zh.IsDead}, {fired} rounds");
            spawner.DespawnAll();

            // reload: cover up, new can, cover down, handle racked
            pulseReload = true;
            yield return Wait(0.3f);
            Check("R reloads the belt", weapons.IsReloading, "");
            yield return Wait(def.reloadTime * 0.4f);
            Check("Mid-reload you step in beside the gun and the cover is up", gun.ReloadStepAmount > 0.95f && parts != null && parts.FeedCoverOpen > 0.5f,
                  $"step {gun.ReloadStepAmount:F2}, cover {(parts != null ? parts.FeedCoverOpen : -1f):F2}");
            yield return Wait(def.reloadTime * 0.6f + 0.6f);
            Check("Reload finishes with a full belt", !weapons.IsReloading && gun.Ammo.AmmoInMagazine == 100, $"{gun.Ammo.AmmoInMagazine}/{gun.Ammo.ReserveAmmo}");
            Check("...and you're back on the grips with the cover shut", gun.ReloadStepAmount < 0.05f && parts.FeedCoverOpen < 0.05f, $"step {gun.ReloadStepAmount:F2}");

            // leave
            pulseInteract = true;
            yield return Wait(0.8f);
            Check("F again steps you off", !gun.Manned && player.Mount == null, $"manned {gun.Manned}");
            Check("Your own gun comes back", weapons.Mounted == null && weapons.Current != null && weapons.Current.Definition == before, weapons.Current?.Definition.displayName);
            Check("View limits are cleared", player.Look.MinPitch < -60f && player.Look.MaxPitch > 60f, $"{player.Look.MinPitch}..{player.Look.MaxPitch}");
            Check("You can walk again", player.GetComponent<CharacterController>().enabled, "");

            // the belt is shared: ammo stays as you left it
            gun.Ammo.AmmoInMagazine = 0; gun.Ammo.ReserveAmmo = 0;
            yield return StandBehindGun();
            points.ResetTo(1000);
            Check("Empty and short of points: rearm prompt, F does nothing", gun.GetPrompt(player) == "Press F to rearm the M2 .50 Cal [Cost: 1500]" && !gun.CanInteract(player), $"'{gun.GetPrompt(player)}'");
            points.ResetTo(2000);
            pulseInteract = true;
            yield return Wait(0.4f);
            Check("Rearm costs 1500 and fills the belt", points.Points == 500 && gun.Ammo.MagazineFull && gun.Ammo.ReserveAmmo == def.maxReserveAmmo && !gun.Manned,
                  $"points {points.Points}, {gun.Ammo.AmmoInMagazine}/{gun.Ammo.ReserveAmmo}");

            // Max Ammo refills the M2 too
            gun.Ammo.AmmoInMagazine = 5; gun.Ammo.ReserveAmmo = 0;
            FindAnyObjectByType<PowerUpManager>().Apply(PowerUpType.MaxAmmo);
            yield return Wait(0.2f);
            Check("Max Ammo refills the M2", gun.Ammo.MagazineFull && gun.Ammo.ReserveAmmo == def.maxReserveAmmo, $"{gun.Ammo.AmmoInMagazine}/{gun.Ammo.ReserveAmmo}");

            // knocked down while manning
            gun.Mount(player);
            yield return Wait(0.4f);
            health.Health.TakeDamage(new DamageInfo(health.Health.Current + 10f, player.transform.position, Vector3.forward, null, "test"));
            yield return Wait(0.4f);
            Check("Knocked down on the gun: you fall off it and pull your pistol", health.IsDowned && !gun.Manned && player.Mount == null && weapons.InLastStand,
                  $"downed {health.IsDowned}, manned {gun.Manned}, last stand {weapons.InLastStand}");
            Check("A downed player can't man it", !gun.CanInteract(player), "");
            health.Revive();
            yield return Wait(0.8f);
            Check("Revived: back to your own gun", !health.IsDowned && weapons.Current != null && weapons.Current.Definition == before, weapons.Current?.Definition.displayName);
        }

        // ------------------------------------------------------------------ RPG-7

        private IEnumerator RpgChecks()
        {
            var rpg = AssetDatabase.LoadAssetAtPath<WeaponDefinition>("Assets/_Project/ScriptableObjects/Weapons/WPN_RPG7.asset");
            Check("RPG-7 exists and fires rockets", rpg != null && rpg.special == SpecialEffect.Rocket && rpg.projectilePrefab != null && rpg.magazineSize == 1,
                  rpg != null ? $"{rpg.special}, mag {rpg.magazineSize}" : "missing");
            if (rpg == null) yield break;
            Check("The RPG-7 is in the Mystery Box", MysteryBox.All.Count > 0 && MysteryBox.All.All(b => b.Weapons.Any(e => e.weapon == rpg && e.weight > 0f)), $"{MysteryBox.All.Count} boxes");
            Check("Its upgrade is the Hellbringer", rpg.upgradedVersion != null && rpg.upgradedVersion.displayName == "Hellbringer" && rpg.upgradedVersion.special == SpecialEffect.Rocket,
                  rpg.upgradedVersion != null ? rpg.upgradedVersion.displayName : "none");

            // in front of the M2's sandbags, looking south down its clear lane
            player.Motor.Teleport(new Vector3(-3.5f, 0.05f, -18.6f), Quaternion.Euler(0f, 180f, 0f));
            player.Look.SetLookRotation(180f, 0f);
            inventory.Select(inventory.Give(rpg), true);
            float until = Time.time + 3f;
            while (weapons.IsSwitching && Time.time < until) yield return null;
            yield return Wait(0.4f);
            Check("RPG-7 in hand, loaded", weapons.Current != null && weapons.Current.Definition == rpg && weapons.Current.AmmoInMagazine == 1, weapons.Current?.Definition.displayName);

            var walker = spawner.FindType("walker");
            var zs = new[] { new Vector3(-3.5f, 0f, -30f), new Vector3(-2.7f, 0f, -30f), new Vector3(-4.3f, 0f, -30.4f) }
                .Select(p => spawner.Spawn(walker, p, Quaternion.Euler(0f, 0f, 0f), 1f, 0.01f)).ToArray();
            yield return Wait(0.3f);
            foreach (var zz in zs) zz.GetComponent<UnityEngine.AI.NavMeshAgent>().isStopped = true;
            AimAt(new Vector3(-3.5f, 1.0f, -30f));
            yield return Wait(0.2f);
            var last = RocketProjectile.Last;
            Vector3 lastBoom = RocketProjectile.LastExplosion;
            float hpBefore = health.Health.Current;
            fireHeld = true;
            yield return null; yield return null;
            fireHeld = false;
            yield return null;
            var rocket = RocketProjectile.Last;
            Check("Firing launches a rocket", rocket != null && rocket != last, "");
            Check("The tube is empty after the shot", weapons.Current.AmmoInMagazine == 0, $"{weapons.Current.AmmoInMagazine}");
            until = Time.time + 3f;
            while (Time.time < until && rocket != null) yield return null; // destroyed when it goes off
            Vector3 boom = RocketProjectile.LastExplosion;
            Check("It flies down range and explodes on the zombies", boom != lastBoom && !float.IsNaN(boom.x) && Vector3.Distance(boom, new Vector3(-3.5f, 1f, -30f)) < 2.5f, $"{boom}");
            yield return Wait(0.3f);
            int dead = zs.Count(zz => zz == null || zz.GetComponent<Health>().IsDead);
            Check("The blast kills the group", dead == 3, $"{dead}/3 dead");
            Check("You're far enough away not to be hurt", health.Health.Current >= hpBefore - 0.01f, $"{hpBefore:F0} -> {health.Health.Current:F0}");
            spawner.DespawnAll();

            yield return Wait(0.6f);
            if (weapons.Current.AmmoInMagazine == 0 && !weapons.IsReloading) pulseReload = true;
            yield return Wait(0.3f);
            Check("It reloads", weapons.IsReloading || weapons.Current.AmmoInMagazine == 1, "");
            until = Time.time + rpg.reloadTime + 2f;
            while (weapons.IsReloading && Time.time < until) yield return null;
            Check("A new rocket is in the tube", weapons.Current.AmmoInMagazine == 1, $"{weapons.Current.AmmoInMagazine}/{weapons.Current.ReserveAmmo}");
        }

        // ------------------------------------------------------------------ helpers

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v.normalized; }

        private void AimAt(Vector3 world)
        {
            var cam = player.Look.Camera.transform.position;
            Vector3 d = world - cam;
            float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            float pitch = -Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg;
            player.Look.SetLookRotation(yaw, pitch);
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
            if (ok) Debug.Log("[HeavyWeaponsTest] " + line); else Debug.LogError("[HeavyWeaponsTest] " + line);
        }

        private void Finish()
        {
            if (player != null) player.ExternalInput = null;
            string summary = $"Heavy weapons play test finished: {passed} passed, {failed} failed.";
            report.AppendLine(summary);
            System.IO.File.WriteAllText("Temp/HeavyWeaponsPlayTest.txt", report.ToString());
            if (failed == 0) Debug.Log("[HeavyWeaponsTest] " + summary); else Debug.LogError("[HeavyWeaponsTest] " + summary);
            EditorApplication.isPlaying = false;
        }
    }
}
