using System.Collections;
using System.Linq;
using System.Reflection;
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
using ZombieWaves.UI;
using ZombieWaves.Weapons;
using ZombieWaves.Zombies;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Automated test of the Upgrade Forge and power-up drops.
    /// Menu: ZombieWaves > Tests > Run Upgrade And Power-Ups Play Test.
    /// Writes Temp/UpgradeAndPowerUpsPlayTest.txt and leaves Play mode. Nothing is saved.
    /// </summary>
    [InitializeOnLoad]
    public static class UpgradeAndPowerUpsPlayTest
    {
        private const string PendingKey = "ZombieWaves.UpgradeAndPowerUpsPlayTest.Pending";

        static UpgradeAndPowerUpsPlayTest()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("ZombieWaves/Tests/Run Upgrade And Power-Ups Play Test")]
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
            var go = new GameObject("~UpgradeAndPowerUpsPlayTestRunner");
            go.hideFlags = HideFlags.DontSave;
            go.AddComponent<UpgradeAndPowerUpsPlayTestRunner>();
        }
    }

    [DefaultExecutionOrder(-200)]
    public class UpgradeAndPowerUpsPlayTestRunner : MonoBehaviour
    {
        private PlayerController player;
        private PlayerHealth ph;
        private PlayerPoints points;
        private WeaponController weapons;
        private WeaponInventory inv;
        private PlayerInteractor interactor;
        private PlayerHUD hud;
        private RoundManager rounds;
        private ZombieSpawner spawner;
        private PowerUpManager mgr;
        private UpgradeMachine forge;
        private WeaponDefinition pistol, ar, smg;
        private readonly StringBuilder report = new StringBuilder();
        private int passed, failed;

        private bool pulseInteract, pulseFire;

        private void Update()
        {
            if (player == null) return;
            var f = new PlayerInputFrame { SelectSlot = -1 };
            if (pulseInteract) { f.InteractPressed = true; f.InteractHeld = true; pulseInteract = false; }
            if (pulseFire) { f.FirePressed = true; f.FireHeld = true; pulseFire = false; }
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
            rounds = FindAnyObjectByType<RoundManager>();
            mgr = FindAnyObjectByType<PowerUpManager>();
            forge = FindAnyObjectByType<UpgradeMachine>();
            if (player == null || rounds == null || mgr == null || forge == null)
            {
                Check("Scene has a player, rounds, the power-up manager and the Upgrade Forge", false,
                      $"player {player != null}, rounds {rounds != null}, power-ups {mgr != null}, forge {forge != null}");
                Finish(); yield break;
            }
            rounds.StopRounds();
            mgr.DropsEnabled = false;
            spawner = rounds.Spawner;
            ph = player.GetComponent<PlayerHealth>();
            points = player.GetComponent<PlayerPoints>();
            weapons = player.GetComponent<WeaponController>();
            inv = player.GetComponent<WeaponInventory>();
            interactor = player.GetComponent<PlayerInteractor>();
            hud = player.GetComponent<PlayerHUD>();
            pistol = inv.GetSlot(0).Definition;
            ar = AssetDatabase.LoadAssetAtPath<WeaponDefinition>("Assets/_Project/ScriptableObjects/Weapons/WPN_AssaultRifle.asset");
            smg = AssetDatabase.LoadAssetAtPath<WeaponDefinition>("Assets/_Project/ScriptableObjects/Weapons/WPN_SMG.asset");

            var signs = FindObjectsByType<TextMesh>(FindObjectsInactive.Include);
            Check("Every 3D sign uses the depth-tested text material (hidden behind walls)", signs.Length > 10 && signs.All(WorldText.IsApplied),
                  $"{signs.Count(WorldText.IsApplied)}/{signs.Length}");

            yield return UpgradedGuns();
            yield return ForgeBasics();
            yield return UpgradedDamage();
            yield return ForgeBusyAndSecondGun();
            yield return WallAmmoForUpgradedGun();
            yield return BoxAndLastStand();
            yield return PowerUpSetup();
            yield return MaxAmmo();
            yield return TimedPowerUps();
            yield return RandomDrops();
            yield return NewGameClears();
            Finish();
        }

        // ------------------------------------------------------------------ upgrade forge

        private IEnumerator UpgradedGuns()
        {
            // hand-held guns only: the mounted M2 (ScriptableObjects/MountedGuns) never goes through the Forge
            var all = AssetDatabase.FindAssets("t:WeaponDefinition", new[] { "Assets/_Project/ScriptableObjects/Weapons" }).Select(g => AssetDatabase.LoadAssetAtPath<WeaponDefinition>(AssetDatabase.GUIDToAssetPath(g))).ToList();
            var bases = all.Where(d => !d.IsUpgraded).ToList();
            Check("Nine normal guns (RPG-7 included), each with an upgraded version", bases.Count == 9 && bases.All(d => d.upgradedVersion != null && d.upgradedVersion.baseVersion == d && d.CanBeUpgraded),
                  string.Join(", ", bases.Select(d => d.displayName + "->" + (d.upgradedVersion ? d.upgradedVersion.displayName : "none"))));
            Check("Upgraded guns: new name, double damage (Arc 1.5x), 1.5x magazine, 2x reserve",
                  bases.All(d => { var u = d.upgradedVersion; return u != null && u.displayName != d.displayName
                      && Mathf.Approximately(u.damage, d.damage * (d.special == SpecialEffect.ChainLightning ? 1.5f : 2f))
                      && u.magazineSize == Mathf.CeilToInt(d.magazineSize * 1.5f) && u.maxReserveAmmo == d.maxReserveAmmo * 2 && !u.CanBeUpgraded; }),
                  string.Join(", ", bases.Select(d => $"{d.upgradedVersion?.displayName} {d.upgradedVersion?.damage}dmg {d.upgradedVersion?.magazineSize}")));
            Check("All gun names are different", all.Select(d => d.displayName).Distinct().Count() == all.Count, $"{all.Count} guns");
            yield return null;
        }

        private IEnumerator ForgeBasics()
        {
            Check("Upgrade Forge costs 5000 and stands in the Town Square", forge.Cost == 5000 && forge.transform.position.z < -14f, forge.transform.position.ToString());
            points.ResetTo(1000);
            yield return StandAtForge();
            Check("Forge offers to upgrade the gun in your hands", interactor.Prompt == "Press F to upgrade M1911 [Cost: 5000]", $"'{interactor.Prompt}'");
            pulseInteract = true;
            yield return Wait(0.3f);
            Check("Can't upgrade without 5000 points", points.Points == 1000 && weapons.Current.Definition == pistol, $"points {points.Points}, gun {weapons.Current.Definition.displayName}");

            points.ResetTo(6000);
            weapons.Current.AmmoInMagazine = 2;
            pulseInteract = true;
            yield return Wait(0.3f);
            var cur = weapons.Current;
            Check("Upgrading costs 5000", points.Points == 1000, $"points {points.Points}");
            Check("The pistol becomes the Iron Verdict, fully loaded (12 / 160)", cur.Definition == pistol.upgradedVersion && cur.Definition.displayName == "Iron Verdict" && cur.AmmoInMagazine == 12 && cur.ReserveAmmo == 160,
                  $"{cur.Definition.displayName} {cur.AmmoInMagazine}/{cur.ReserveAmmo}");
            Check("Still in the same slot", inv.CurrentSlot == 0 && inv.GetSlot(0) == cur, $"slot {inv.CurrentSlot}");
            yield return Wait(0.6f);
            Check("HUD shows the new name in purple", hud.MagazineShown == "12" && hud.WeaponNameShown == "IRON VERDICT" && hud.WeaponNameColor == PlayerHUD.UpgradedColor,
                  $"'{hud.WeaponNameShown}' mag '{hud.MagazineShown}' colour {hud.WeaponNameColor}");
            Check("The forge works for a few seconds", forge.IsWorking && forge.UseCount == 1, $"working {forge.IsWorking}");
            yield return Wait(forge.WorkTime);
            Check("Forge says an upgraded gun is done", interactor.Prompt == "Iron Verdict is already upgraded", $"'{interactor.Prompt}'");
            points.ResetTo(6000);
            pulseInteract = true;
            yield return Wait(0.3f);
            Check("Can't upgrade twice", points.Points == 6000 && forge.UseCount == 1, $"points {points.Points}");
        }

        private IEnumerator UpgradedDamage()
        {
            // a walker right in front of the player at close range; one shot each with the normal and upgraded pistol
            float lastDamage = -1f;
            System.Action<ShotHit> onHit = h => { if (h.HitDamageable) lastDamage = h.Damage; };
            weapons.Hit += onHit;
            yield return Place(new Vector3(-2f, 0.05f, -24f), 180f);
            var walker = spawner.FindType("walker");
            var z = spawner.Spawn(walker, new Vector3(-2f, 0f, -26.5f), Quaternion.Euler(0f, 0f, 0f), 20f, 0.01f);
            yield return Wait(0.5f);
            AimAt(z.transform.position + Vector3.up * 1.1f);
            yield return Wait(0.2f);
            pulseFire = true;
            yield return Wait(0.4f);
            float up = lastDamage;
            Check("The Iron Verdict hits for 80 (normal pistol 40)", Mathf.Approximately(up, 80f), $"{up}");
            weapons.Hit -= onHit;
            spawner.DespawnAll();
            yield return Wait(0.3f);
        }

        private IEnumerator ForgeBusyAndSecondGun()
        {
            inv.Give(smg); // second slot, now in hand
            yield return Wait(0.6f);
            points.ResetTo(20000);
            yield return StandAtForge();
            pulseInteract = true;
            yield return Wait(0.3f);
            Check("The SMG becomes the Hornet Queen", weapons.Current.Definition == smg.upgradedVersion && weapons.Current.Definition.displayName == "Hornet Queen", weapons.Current.Definition.displayName);
            inv.Give(ar); // replaces the gun in hand (the Hornet Queen)
            yield return Wait(0.6f);
            Check("While the forge works nobody can use it", interactor.Prompt == "The Upgrade Forge is working..." && !forge.CanInteract(player), $"'{interactor.Prompt}'");
            int p0 = points.Points;
            pulseInteract = true;
            yield return Wait(0.3f);
            Check("Pressing F while it works does nothing", points.Points == p0 && weapons.Current.Definition == ar, weapons.Current.Definition.displayName);
            yield return Wait(forge.WorkTime);
            Check("Ready again after the work", interactor.Prompt == "Press F to upgrade M4 Carbine [Cost: 5000]", $"'{interactor.Prompt}'");
            pulseInteract = true;
            yield return Wait(0.3f);
            Check("The AR becomes the Ranger Prime", weapons.Current.Definition == ar.upgradedVersion && weapons.Current.Definition.displayName == "Ranger Prime", weapons.Current.Definition.displayName);
            yield return Wait(forge.WorkTime);
        }

        private IEnumerator WallAmmoForUpgradedGun()
        {
            var arPickup = GameObject.Find("WeaponPickup_assault_rifle");
            if (arPickup == null) { Check("AR wall-buy exists", false, "missing"); yield break; }
            var w = weapons.Current;
            w.AmmoInMagazine = 5; w.ReserveAmmo = 10;
            points.ResetTo(5000);
            yield return Place(new Vector3(arPickup.transform.position.x, 0.05f, 8.6f), 0f);
            AimAt(arPickup.transform.position);
            yield return Wait(0.3f);
            Check("AR wall-buy offers ammo for the upgraded gun", interactor.Prompt == "Press F to buy Ranger Prime ammo [Cost: 2500]", $"'{interactor.Prompt}'");
            pulseInteract = true;
            yield return Wait(0.4f);
            w = weapons.Current;
            Check("Ammo costs 2500 and the gun stays upgraded (45 / 420)", points.Points == 2500 && w.Definition == ar.upgradedVersion && w.AmmoInMagazine == 45 && w.ReserveAmmo == 420,
                  $"points {points.Points}, {w.Definition.displayName} {w.AmmoInMagazine}/{w.ReserveAmmo}");
        }

        private IEnumerator BoxAndLastStand()
        {
            var box = MysteryBox.All.FirstOrDefault();
            bool never = true;
            if (box != null)
                for (int i = 0; i < 200; i++)
                {
                    var r = box.Roll(inv);
                    if (r != null && (r.SameFamily(pistol) || r.SameFamily(ar))) never = false;
                }
            Check("The box never offers a gun you carry upgraded", box != null && never, box != null ? "200 spins" : "no box");

            yield return Place(new Vector3(-2f, 0.05f, 5f), 180f);
            ph.Health.TakeDamage(new DamageInfo(ph.Health.Current + 10f, player.transform.position, Vector3.forward, null, "test"));
            yield return Wait(0.8f);
            Check("Downed: you use your upgraded pistol", ph.IsDowned && weapons.InLastStand && weapons.Current.Definition == pistol.upgradedVersion, weapons.Current?.Definition.displayName);
            yield return StandAtForge();
            Check("Downed players get no forge prompt", string.IsNullOrEmpty(interactor.Prompt), $"'{interactor.Prompt}'");
            ph.Revive();
            yield return Wait(0.8f);
        }

        // ------------------------------------------------------------------ power-ups

        private IEnumerator PowerUpSetup()
        {
            Check("Power-ups: drop chance 4%, at most 3 per round", Mathf.Approximately(mgr.DropChance, 0.04f) && mgr.MaxDropsPerRound == 3, $"{mgr.DropChance}, {mgr.MaxDropsPerRound}");
            Check("No power-ups running at the start", !mgr.DoublePointsActive && !mgr.InstantKillActive && mgr.Pickups.Count == 0 && hud.PowerUpTimersShown == "", hud.PowerUpTimersShown);
            yield return null;
        }

        private IEnumerator MaxAmmo()
        {
            yield return Place(new Vector3(-2f, 0.05f, 5f), 180f);
            var a = inv.GetSlot(0); var b = inv.GetSlot(1);
            a.AmmoInMagazine = 1; a.ReserveAmmo = 0; b.AmmoInMagazine = 3; b.ReserveAmmo = 7;
            var p = mgr.Drop(PowerUpType.MaxAmmo, new Vector3(-2f, 0f, 2.5f));
            yield return Wait(0.5f);
            var visual = p != null ? p.transform.Find("Visual") : null;
            Check("A Max Ammo pickup floats on the floor", p != null && visual != null && visual.position.y > p.transform.position.y + 0.7f && Mathf.Abs(p.transform.position.y) < 0.2f,
                  p != null ? $"ground {p.transform.position.y:F2}, coin {visual?.position.y:F2}" : "none");
            Check("Dropped power-up labels hide behind walls too", p != null && p.GetComponentsInChildren<TextMesh>().All(WorldText.IsApplied), "");
            Check("Standing 2.5 m away doesn't pick it up", mgr.Pickups.Count == 1 && a.ReserveAmmo == 0, $"{mgr.Pickups.Count}");
            yield return Place(new Vector3(-2f, 0.05f, 2.8f), 180f);
            yield return Wait(0.3f);
            a = inv.GetSlot(0); b = inv.GetSlot(1);
            Check("Walking into it picks it up", mgr.Pickups.Count == 0 && p == null, $"{mgr.Pickups.Count}");
            Check("Max Ammo fills both guns", a.MagazineFull && a.ReserveAmmo == a.Definition.maxReserveAmmo && b.MagazineFull && b.ReserveAmmo == b.Definition.maxReserveAmmo,
                  $"{a.AmmoInMagazine}/{a.ReserveAmmo}, {b.AmmoInMagazine}/{b.ReserveAmmo}");
            Check("HUD announces MAX AMMO!", hud.PowerUpBannerShown == "MAX AMMO!", $"'{hud.PowerUpBannerShown}'");
            yield return Wait(3f);
            Check("The announcement goes away", hud.PowerUpBannerShown == "", $"'{hud.PowerUpBannerShown}'");
        }

        private IEnumerator TimedPowerUps()
        {
            // a downed player can't pick power-ups up
            yield return Place(new Vector3(-2f, 0.05f, 5f), 180f);
            ph.Health.TakeDamage(new DamageInfo(ph.Health.Current + 10f, player.transform.position, Vector3.forward, null, "test"));
            yield return Wait(0.3f);
            var dp = mgr.Drop(PowerUpType.DoublePoints, player.transform.position);
            yield return Wait(0.4f);
            Check("A downed player can't pick up a power-up", dp != null && mgr.Pickups.Count == 1 && !mgr.DoublePointsActive, $"{mgr.Pickups.Count}");
            ph.Revive();
            yield return Wait(0.4f);
            Check("Standing up on it picks it up: Double Points", mgr.Pickups.Count == 0 && mgr.DoublePointsActive && mgr.DoublePointsLeft > 29f, $"{mgr.DoublePointsLeft:F1} s");
            Check("HUD shows DOUBLE POINTS and the seconds left", hud.PowerUpTimersShown == "DOUBLE POINTS 30" && hud.PowerUpBannerShown == "DOUBLE POINTS!", $"'{hud.PowerUpTimersShown}' '{hud.PowerUpBannerShown}'");

            // double points: a kill is worth 120
            points.ResetTo(0);
            var walker = spawner.FindType("walker");
            var z = spawner.Spawn(walker, new Vector3(-2f, 0f, 2.5f), Quaternion.Euler(0f, 0f, 0f), 1f, 0.01f);
            yield return Wait(0.3f);
            z.GetComponent<Health>().TakeDamage(new DamageInfo(1000f, z.transform.position, Vector3.forward, player.gameObject, "test"));
            yield return Wait(0.2f);
            Check("Double Points: a kill pays 120 instead of 60", points.Points == 2 * PlayerPoints.KillPoints, $"{points.Points}");

            // instant kill: one pistol hit kills a brute
            var ik = mgr.Drop(PowerUpType.InstantKill, player.transform.position);
            yield return Wait(0.3f);
            Check("Instant Kill picked up; HUD shows both timers", mgr.InstantKillActive && hud.PowerUpTimersShown.StartsWith("DOUBLE POINTS 2") && hud.PowerUpTimersShown.EndsWith("     INSTANT KILL 30"), $"'{hud.PowerUpTimersShown}'");
            inv.Select(0);
            yield return Wait(0.8f);
            var brute = spawner.FindType("brute");
            var bz = spawner.Spawn(brute, new Vector3(-2f, 0f, 1.5f), Quaternion.Euler(0f, 0f, 0f), 5f, 0.01f);
            yield return Wait(0.5f);
            var bh = bz.GetComponent<Health>();
            float hp = bh.Current;
            AimAt(bz.transform.position + Vector3.up * 1.0f);
            yield return Wait(0.2f);
            pulseFire = true;
            yield return Wait(0.4f);
            Check("Instant Kill: one pistol shot kills a 5x-health Brute", bh.IsDead, $"brute had {hp:F0} health, dead {bh.IsDead}");
            // zombies hurt by something other than a player don't die from it
            var z2 = spawner.Spawn(walker, new Vector3(-4f, 0f, 1.5f), Quaternion.Euler(0f, 0f, 0f), 5f, 0.01f);
            yield return Wait(0.2f);
            var h2 = z2.GetComponent<Health>();
            h2.TakeDamage(new DamageInfo(1f, z2.transform.position, Vector3.forward, null, "test"));
            Check("Instant Kill only counts hits from players", !h2.IsDead, $"{h2.Current:F0} left");

            // a pickup left on the ground blinks, then disappears after 30 s; the timed effects end after 30 s
            var left = mgr.Drop(PowerUpType.MaxAmmo, new Vector3(4f, 0f, 2f));
            yield return Wait(23f);
            bool blinked = false;
            for (int i = 0; i < 60 && !blinked; i++) { if (left != null && !left.VisibleNow) blinked = true; yield return null; }
            Check("An unclaimed power-up blinks near the end", blinked, $"{(left != null ? left.TimeLeft : 0f):F1} s left");
            yield return Wait(7.5f);
            Check("It disappears after 30 s", left == null && mgr.Pickups.Count == 0, $"{mgr.Pickups.Count}");
            Check("Double Points and Instant Kill end after 30 s", !mgr.DoublePointsActive && !mgr.InstantKillActive && hud.PowerUpTimersShown == "", $"'{hud.PowerUpTimersShown}'");
            points.ResetTo(0);
            h2.TakeDamage(new DamageInfo(10000f, z2.transform.position, Vector3.forward, player.gameObject, "test"));
            yield return Wait(0.2f);
            Check("Kills pay 60 again", points.Points == PlayerPoints.KillPoints, $"{points.Points}");
            spawner.DespawnAll();
            yield return Wait(0.3f);
        }

        private IEnumerator RandomDrops()
        {
            var chance = typeof(PowerUpManager).GetField("dropChance", BindingFlags.NonPublic | BindingFlags.Instance);
            float oldChance = (float)chance.GetValue(mgr);
            chance.SetValue(mgr, 1f); // every player kill drops, to check the rules
            mgr.DropsEnabled = true;
            rounds.SkipToRound(1);
            rounds.StopRounds();
            mgr.ClearAll();
            yield return Place(new Vector3(-2f, 0.05f, 5f), 180f);

            var walker = spawner.FindType("walker");
            var noPlayer = spawner.Spawn(walker, new Vector3(4f, 0f, -6f), Quaternion.identity, 1f, 0.01f);
            yield return Wait(0.2f);
            noPlayer.GetComponent<Health>().Kill(null);
            yield return Wait(0.2f);
            Check("A zombie that dies without a player's hit drops nothing", mgr.Pickups.Count == 0, $"{mgr.Pickups.Count}");

            PowerUpType? prev = null; bool repeat = false; Vector3 firstPos = Vector3.zero; float firstDist = 99f;
            for (int i = 0; i < 5; i++)
            {
                var pos = new Vector3(-6f + i * 3f, 0f, -8f);
                var z = spawner.Spawn(walker, pos, Quaternion.identity, 1f, 0.01f);
                yield return Wait(0.15f);
                int before = mgr.Pickups.Count;
                z.GetComponent<Health>().TakeDamage(new DamageInfo(10000f, z.transform.position, Vector3.forward, player.gameObject, "test"));
                yield return Wait(0.15f);
                if (mgr.Pickups.Count > before)
                {
                    var p = mgr.Pickups[mgr.Pickups.Count - 1];
                    if (i == 0) { firstPos = p.transform.position; firstDist = Vector3.Distance(new Vector3(firstPos.x, 0f, firstPos.z), new Vector3(z.transform.position.x, 0f, z.transform.position.z)); }
                    if (prev.HasValue && prev.Value == p.Type) repeat = true;
                    prev = p.Type;
                }
            }
            Check("A player's kill can drop a power-up where the zombie fell", firstDist < 0.6f, $"{firstDist:F2} m away");
            Check("At most 3 drops in a round", mgr.Pickups.Count == 3 && mgr.DropsThisRound == 3, $"{mgr.Pickups.Count} on the ground");
            Check("Never the same power-up twice in a row", !repeat, string.Join(",", mgr.Pickups.Select(p => p.Type)));
            rounds.SkipToRound(2);
            Check("The count starts again each round", mgr.DropsThisRound == 0, $"{mgr.DropsThisRound}");
            rounds.StopRounds();
            chance.SetValue(mgr, oldChance);
            mgr.DropsEnabled = false;
            yield return Wait(0.3f);
        }

        private IEnumerator NewGameClears()
        {
            mgr.Drop(PowerUpType.DoublePoints, new Vector3(4f, 0f, 2f));
            mgr.Apply(PowerUpType.DoublePoints);
            mgr.Apply(PowerUpType.InstantKill);
            Check("Before a new game: upgraded guns, power-ups running", weapons.Current.Definition.IsUpgraded || inv.GetSlot(0).Definition.IsUpgraded, "");
            rounds.Restart();
            yield return Wait(0.5f);
            rounds.StopRounds();
            Check("A new game clears power-ups", mgr.Pickups.Count == 0 && !mgr.DoublePointsActive && !mgr.InstantKillActive, $"{mgr.Pickups.Count} on the ground");
            Check("A new game gives back the normal pistol", inv.GetSlot(0).Definition == pistol && inv.GetSlot(1) == null, inv.GetSlot(0).Definition.displayName);
        }

        // ------------------------------------------------------------------ helpers

        private IEnumerator StandAtForge()
        {
            Vector3 front = forge.transform.TransformPoint(new Vector3(0f, 0f, 1.0f)) + Vector3.up * 0.05f;
            float yaw = forge.transform.eulerAngles.y + 180f;
            yield return Place(front, yaw, 25f);
            yield return Wait(0.1f);
        }

        private void AimAt(Vector3 target)
        {
            var cam = player.Look.Camera.transform;
            Vector3 d = target - cam.position;
            float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            float pitch = -Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg;
            player.Look.SetLookRotation(yaw, pitch);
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
            if (ok) Debug.Log("[UpgradeTest] " + line); else Debug.LogError("[UpgradeTest] " + line);
        }

        private void Finish()
        {
            if (player != null) player.ExternalInput = null;
            string summary = $"Upgrade and power-ups play test finished: {passed} passed, {failed} failed.";
            report.AppendLine(summary);
            System.IO.File.WriteAllText("Temp/UpgradeAndPowerUpsPlayTest.txt", report.ToString());
            if (failed == 0) Debug.Log("[UpgradeTest] " + summary); else Debug.LogError("[UpgradeTest] " + summary);
            EditorApplication.isPlaying = false;
        }
    }
}
