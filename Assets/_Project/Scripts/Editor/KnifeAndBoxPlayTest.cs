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
using ZombieWaves.Rounds;
using ZombieWaves.Weapons;
using ZombieWaves.Zombies;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Automated test of the knife and the Mystery Box. Menu: ZombieWaves > Tests > Run Knife And Box Play Test.
    /// Writes Temp/KnifeAndBoxPlayTest.txt and leaves Play mode. Nothing is saved.
    /// </summary>
    [InitializeOnLoad]
    public static class KnifeAndBoxPlayTest
    {
        private const string PendingKey = "ZombieWaves.KnifeAndBoxPlayTest.Pending";

        static KnifeAndBoxPlayTest()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("ZombieWaves/Tests/Run Knife And Box Play Test")]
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
            var go = new GameObject("~KnifeAndBoxPlayTestRunner");
            go.hideFlags = HideFlags.DontSave;
            go.AddComponent<KnifeAndBoxPlayTestRunner>();
        }
    }

    [DefaultExecutionOrder(-200)]
    public class KnifeAndBoxPlayTestRunner : MonoBehaviour
    {
        private PlayerController player;
        private PlayerHealth ph;
        private PlayerPoints points;
        private WeaponController weapons;
        private WeaponInventory inventory;
        private MeleeController melee;
        private WeaponViewmodel viewmodel;
        private PlayerBodyAnimator body;
        private PlayerInteractor interactor;
        private RoundManager rounds;
        private ZombieSpawner spawner;
        private MysteryBox box;
        private readonly StringBuilder report = new StringBuilder();
        private int passed, failed;

        // input sent to the player this frame
        private bool pulseMelee, pulseInteract, pulseReload, holdFire, pulseFire;

        private void Update()
        {
            if (player == null) return;
            var f = new PlayerInputFrame { SelectSlot = -1 };
            if (pulseMelee) { f.MeleePressed = true; pulseMelee = false; }
            if (pulseInteract) { f.InteractPressed = true; f.InteractHeld = true; pulseInteract = false; }
            if (pulseReload) { f.ReloadPressed = true; pulseReload = false; }
            if (pulseFire) { f.FirePressed = true; f.FireHeld = true; pulseFire = false; }
            if (holdFire) { f.FireHeld = true; f.FirePressed = true; }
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
            { var pum = FindAnyObjectByType<ZombieWaves.PowerUps.PowerUpManager>(); if (pum != null) pum.DropsEnabled = false; } // random power-ups would change points and ammo
            box = FindAnyObjectByType<MysteryBox>();
            spawner = rounds != null ? rounds.Spawner : null;
            if (player == null || rounds == null || spawner == null || box == null)
            {
                Check("Scene has a player, rounds, a spawner and a Mystery Box", false, $"player {player != null}, rounds {rounds != null}, spawner {spawner != null}, box {box != null}");
                Finish(); yield break;
            }
            rounds.StopRounds(); // a quiet level: only the zombies this test makes
            ph = player.GetComponent<PlayerHealth>();
            points = player.GetComponent<PlayerPoints>();
            weapons = player.GetComponent<WeaponController>();
            inventory = player.GetComponent<WeaponInventory>();
            melee = player.GetComponent<MeleeController>();
            viewmodel = player.GetComponentInChildren<WeaponViewmodel>();
            body = player.GetComponent<PlayerBodyAnimator>();
            interactor = player.GetComponent<PlayerInteractor>();
            ph.Health.SetMax(1000000f, true); // zombies can't put the player down during this test

            SetupChecks();
            yield return KnifeKills();
            yield return KnifeOnToughZombie();
            yield return KnifeCancelsReloadAndBlocksShooting();
            yield return KnifeMissAndDowned();
            yield return BoxRules();
            yield return BoxBuyAndTake();
            yield return BoxTimeout();
            yield return BoxResetOnNewGame();
            Finish();
        }

        // ------------------------------------------------------------------ setup

        private void SetupChecks()
        {
            var asset = AssetDatabase.LoadAssetAtPath<InputActionAsset>("Assets/_Project/Input/ZombieWavesControls.inputactions");
            var action = asset != null ? asset.FindAction("Player/Melee") : null;
            string binds = action != null ? string.Join(", ", action.bindings.Select(b => b.path)) : "none";
            Check("Knife is on E and the right stick press", action != null && binds.Contains("<Keyboard>/e") && !binds.Contains("<Keyboard>/v") && binds.Contains("<Gamepad>/rightStickPress"), binds);
            Check("Player has a knife", melee != null && Mathf.Approximately(melee.Damage, 150f), melee != null ? $"{melee.Damage} damage" : "missing");
            Check("First-person knife model is set up", viewmodel != null && viewmodel.Knife != null && !viewmodel.KnifeVisible, viewmodel?.Knife != null ? "hidden until used" : "missing");
            var handKnife = new SerializedObject(body).FindProperty("handKnife").objectReferenceValue as GameObject;
            Check("Body holds a knife in its right hand (hidden until used)", handKnife != null && handKnife.transform.parent.name.ToLower().Contains("hand") && !handKnife.activeSelf,
                  handKnife != null ? $"under {handKnife.transform.parent.name}" : "missing");
            var r = handKnife != null ? handKnife.GetComponentInChildren<Renderer>(true) : null;
            Check("Knife uses URP materials (no pink)", r != null && r.sharedMaterials.All(m => m != null && m.shader.name.StartsWith("Universal Render Pipeline")),
                  r != null ? string.Join(", ", r.sharedMaterials.Select(m => m.shader.name)) : "no renderer");
            var anim = body != null ? body.Animator : null;
            int layer = anim != null ? anim.GetLayerIndex(PlayerBodyAnimator.MeleeLayer) : -1;
            Check("Body animator has the upper-body knife slash", layer > 0 && anim.HasState(layer, Animator.StringToHash(PlayerBodyAnimator.KnifeAttackState)), $"layer {layer}");
        }

        // ------------------------------------------------------------------ knife

        private IEnumerator KnifeKills()
        {
            yield return Place(new Vector3(-1.5f, 0.05f, 6f), 180f);
            var walker = spawner.FindType("walker");
            var z = spawner.Spawn(walker, player.transform.position + Vector3.back * 1.3f, Quaternion.identity, RoundRules.HealthMultiplier(1));
            yield return Wait(0.2f);
            yield return Place(new Vector3(-1.5f, 0.05f, 6f), 180f, 0f);
            int p0 = points.Points, k0 = points.Kills, hits0 = melee.HitCount;
            string before = $"before the slash: dead {z.IsDead}, health {z.Health.Current:F0}, state {z.CurrentState}, distance {Vector3.Distance(z.transform.position, player.transform.position):F2} m";
            pulseMelee = true;
            yield return null; yield return null;
            Check("Pressing the knife starts a slash", melee.IsAttacking && weapons.MeleeBusy, $"attacking {melee.IsAttacking}, gun put away {weapons.MeleeBusy}");
            yield return Wait(0.05f);
            Check("First-person knife shows during the slash", viewmodel.KnifeVisible, "visible");
            var handKnife = new SerializedObject(body).FindProperty("handKnife").objectReferenceValue as GameObject;
            Check("Body knife shows and the body plays the slash", handKnife.activeSelf && body.PlayingKnifeAttack, $"knife {handKnife.activeSelf}, slash {body.PlayingKnifeAttack}");
            yield return Wait(0.2f);
            Check("One slash kills a round 1 zombie", z.IsDead && melee.HitCount == hits0 + 1, $"dead {z.IsDead}, health {z.Health.Current:F0}, hits +{melee.HitCount - hits0}; {before}");
            Check("A knife kill pays 130 points and counts as a kill", points.Points - p0 == PlayerPoints.KnifeKillPoints && points.Kills == k0 + 1, $"+{points.Points - p0}, kills +{points.Kills - k0}");
            yield return Wait(melee.Duration);
            Check("Slash ends: knife put away, gun back", !melee.IsAttacking && !weapons.MeleeBusy && !viewmodel.KnifeVisible && !handKnife.activeSelf,
                  $"attacking {melee.IsAttacking}, busy {weapons.MeleeBusy}, fp knife {viewmodel.KnifeVisible}, body knife {handKnife.activeSelf}");
        }

        private IEnumerator KnifeOnToughZombie()
        {
            yield return Place(new Vector3(-1.5f, 0.05f, 6f), 180f);
            var z = spawner.Spawn(spawner.FindType("walker"), player.transform.position + Vector3.back * 1.3f, Quaternion.identity, 2f); // 300 health, like round 17
            yield return Wait(0.2f);
            yield return Place(new Vector3(-1.5f, 0.05f, 6f), 180f, 0f);
            int p0 = points.Points;
            pulseMelee = true;
            yield return Wait(0.3f);
            Check("Tougher zombie (later rounds) survives one slash", !z.IsDead && Mathf.Abs(z.Health.Current - 150f) < 0.5f && points.Points - p0 == PlayerPoints.HitPoints,
                  $"health {z.Health.Current:F0}/{z.Health.Max:F0}, +{points.Points - p0}");
            yield return Wait(melee.Duration);
            yield return Place(new Vector3(-1.5f, 0.05f, 6f), 180f, 0f);
            pulseMelee = true;
            yield return Wait(0.3f);
            Check("A second slash finishes it", z.IsDead, $"health {z.Health.Current:F0}");
            yield return Wait(melee.Duration);
            spawner.DespawnAll();
        }

        private IEnumerator KnifeCancelsReloadAndBlocksShooting()
        {
            spawner.DespawnAll();
            yield return Place(new Vector3(-1.5f, 0.05f, 6f), 180f);
            var w = weapons.Current;
            w.RefillAll();
            pulseFire = true;
            yield return Wait(0.3f);
            pulseReload = true;
            yield return Wait(0.2f);
            Check("Reloading after a shot", weapons.IsReloading && w.AmmoInMagazine == w.Definition.magazineSize - 1, $"reloading {weapons.IsReloading}, mag {w.AmmoInMagazine}");
            pulseMelee = true;
            yield return null; yield return null;
            Check("Knife cancels the reload (COD style)", !weapons.IsReloading && w.AmmoInMagazine == w.Definition.magazineSize - 1, $"reloading {weapons.IsReloading}, mag {w.AmmoInMagazine}");
            int mag = w.AmmoInMagazine;
            holdFire = true;
            yield return Wait(0.3f);
            holdFire = false;
            Check("No shooting during the slash", w.AmmoInMagazine == mag && weapons.AimAmount < 0.01f, $"mag {mag} -> {w.AmmoInMagazine}");
            yield return Wait(melee.Duration);
            pulseFire = true;
            yield return Wait(0.2f);
            Check("Shooting works again after the slash", w.AmmoInMagazine == mag - 1, $"mag {mag} -> {w.AmmoInMagazine}");
            yield return Wait(0.5f);
        }

        private IEnumerator KnifeMissAndDowned()
        {
            spawner.DespawnAll();
            yield return Place(new Vector3(-1.5f, 0.05f, 6f), 180f);
            int p0 = points.Points, a0 = melee.AttackCount, h0 = melee.HitCount;
            pulseMelee = true;
            yield return Wait(0.3f);
            Check("Slashing at nothing: a swing, no hit, no points", melee.AttackCount == a0 + 1 && melee.HitCount == h0 && points.Points == p0, $"swings +{melee.AttackCount - a0}, hits +{melee.HitCount - h0}, points +{points.Points - p0}");
            yield return Wait(melee.Duration);

            ph.Health.SetMax(100f, true);
            ph.Health.TakeDamage(new DamageInfo(100000f, player.transform.position, Vector3.forward, null, "test"));
            rounds.StopRounds();
            yield return null;
            int a1 = melee.AttackCount;
            pulseMelee = true;
            yield return Wait(0.2f);
            Check("No knife while downed", ph.IsDowned && melee.AttackCount == a1 && !melee.IsAttacking, $"downed {ph.IsDowned}, swings +{melee.AttackCount - a1}");
            ph.Revive();
            ph.Health.SetMax(1000000f, true);
            rounds.StopRounds();
            yield return Wait(0.5f);
        }

        // ------------------------------------------------------------------ mystery box

        private IEnumerator BoxRules()
        {
            Check("Mystery Box costs 650", box.Cost == 650, $"{box.Cost}");
            var list = box.Weapons.Where(e => e.weapon != null).ToList();
            Check("Box holds 8 guns (RPG-7 included), never the starting pistol", list.Count == 8 && list.Any(e => e.weapon.weaponId == "rpg7") && list.All(e => e.weapon.weaponClass != WeaponClass.Pistol),
                  string.Join(", ", list.Select(e => $"{e.weapon.displayName} x{e.weight}")));

            var counts = new Dictionary<WeaponDefinition, int>();
            const int N = 4000;
            for (int i = 0; i < N; i++) { var w = box.Roll(null); counts[w] = counts.TryGetValue(w, out int c) ? c + 1 : 1; }
            var arc = list.First(e => e.weapon.weaponClass == WeaponClass.Special).weapon;
            float arcShare = counts.TryGetValue(arc, out int ac) ? ac / (float)N : 0f;
            Check("Every box gun can come out; the Arc Caster is rare (~1 in 18)", counts.Count == 8 && arcShare > 0.035f && arcShare < 0.085f,
                  string.Join(", ", counts.Select(kv => $"{kv.Key.displayName} {kv.Value * 100f / N:F0}%")));

            inventory.ResetToStartingWeapons();
            var smg = list.First(e => e.weapon.weaponClass == WeaponClass.SMG).weapon;
            inventory.Give(smg);
            bool smgCame = false;
            for (int i = 0; i < 1000; i++) if (box.Roll(inventory) == smg) { smgCame = true; break; }
            Check("Box never gives a gun you already carry", !smgCame, "1000 rolls while carrying the SMG");
            inventory.ResetToStartingWeapons();

            // stand in front of it
            yield return Place(KnifeAndBoxBuilder.BoxPosition + new Vector3(1.3f, 0.05f, 0f), -90f, 20f);
            points.ResetTo(500);
            yield return Wait(0.2f);
            Check("Walking up to the box shows its price", ReferenceEquals(interactor.Focus, box) && interactor.Prompt == "Press F for Mystery Box [Cost: 650]", $"prompt '{interactor.Prompt}'");
            pulseInteract = true;
            yield return Wait(0.2f);
            Check("With only 500 points nothing happens", box.State == MysteryBox.BoxState.Idle && points.Points == 500, $"state {box.State}, points {points.Points}");
        }

        private IEnumerator BoxBuyAndTake()
        {
            points.ResetTo(2000);
            int uses0 = box.UseCount;
            pulseInteract = true;
            yield return Wait(0.1f);
            Check("Pressing F with enough points pays 650 and spins", box.State == MysteryBox.BoxState.Spinning && points.Points == 1350 && box.UseCount == uses0 + 1 && box.Owner == player,
                  $"state {box.State}, points {points.Points}");
            Check("Result is a box gun the player doesn't carry", box.Result != null && !inventory.Has(box.Result), box.Result != null ? box.Result.displayName : "none");
            Check("No prompt while it spins", interactor.Prompt == null, $"'{interactor.Prompt}'");

            var seen = new HashSet<WeaponDefinition>();
            var lid = box.transform.Find("LidHinge");
            float maxLid = 0f, maxRise = 0f;
            var display = box.transform.Find("Display");
            float t0 = Time.time;
            while (box.State == MysteryBox.BoxState.Spinning && Time.time - t0 < 8f)
            {
                if (box.Showing != null) seen.Add(box.Showing);
                maxLid = Mathf.Max(maxLid, Quaternion.Angle(Quaternion.identity, lid.localRotation));
                maxRise = Mathf.Max(maxRise, display.localPosition.y);
                yield return null;
            }
            float spin = Time.time - t0;
            Check("Lid opens and guns flick past as they rise", maxLid > 90f && seen.Count >= 3 && maxRise > 0.8f, $"lid {maxLid:F0} deg, {seen.Count} guns shown, rose to {maxRise:F2} m");
            Check("Spin lasts about 4.5 s, then a gun is offered", box.State == MysteryBox.BoxState.Offering && spin > 4.2f && spin < 4.8f, $"state {box.State} after {spin:F1} s");
            yield return null;
            var shownModel = display.Cast<Transform>().FirstOrDefault(c => c.gameObject.activeSelf);
            Check("The offered gun is the one floating above the box", box.Showing == box.Result && shownModel != null && shownModel.name == "Box_" + box.Result.weaponId,
                  shownModel != null ? shownModel.name : "nothing shown");
            Check("Prompt says take it", interactor.Prompt == $"Press F to take {box.Result.displayName}", $"'{interactor.Prompt}'");

            var result = box.Result;
            pulseInteract = true;
            yield return Wait(0.1f);
            Check("Taking it puts the gun in your hands", inventory.Current != null && inventory.Current.Definition == result && inventory.GetSlot(0) != null && inventory.Current.MagazineFull,
                  $"in hand {inventory.Current?.Definition.displayName}, slots {inventory.GetSlot(0)?.Definition.displayName} / {inventory.GetSlot(1)?.Definition.displayName}");
            yield return Wait(1f);
            Check("Box closes again and can be used again", box.State == MysteryBox.BoxState.Idle && box.Showing == null && interactor.Prompt == "Press F for Mystery Box [Cost: 650]", $"state {box.State}, prompt '{interactor.Prompt}'");

            // with two guns the box gun replaces the one in your hands
            var first = inventory.Current.Definition;
            pulseInteract = true;
            yield return Wait(0.1f);
            var second = box.Result;
            t0 = Time.time;
            while (box.State != MysteryBox.BoxState.Offering && Time.time - t0 < 8f) yield return null;
            yield return null;
            Check("Second spin skips both guns you carry", second != null && second != first && !inventory.Has(second), $"{second?.displayName}");
            inventory.Select(inventory.IndexOf(first));
            yield return Wait(0.8f);
            Check("With two guns the prompt says swap", interactor.Prompt == $"Press F to swap {first.displayName} for {second.displayName}", $"'{interactor.Prompt}'");
            pulseInteract = true;
            yield return Wait(0.1f);
            Check("Swap replaces the gun in your hands", !inventory.Has(first) && inventory.Current.Definition == second && inventory.GetSlot(0) != null && inventory.GetSlot(1) != null,
                  $"{inventory.GetSlot(0)?.Definition.displayName} / {inventory.GetSlot(1)?.Definition.displayName}");
            yield return Wait(1f);
        }

        private IEnumerator BoxTimeout()
        {
            points.ResetTo(1000);
            inventory.ResetToStartingWeapons();
            yield return Wait(0.5f);
            pulseInteract = true;
            yield return Wait(0.1f);
            float t0 = Time.time;
            while (box.State != MysteryBox.BoxState.Offering && Time.time - t0 < 8f) yield return null;
            t0 = Time.time;
            while (box.State == MysteryBox.BoxState.Offering && Time.time - t0 < 15f) yield return null;
            float offered = Time.time - t0;
            yield return Wait(1f);
            Check("Left alone, the gun sinks back after 10 s (points are not refunded)",
                  offered > 9.7f && offered < 10.4f && box.State == MysteryBox.BoxState.Idle && inventory.GetSlot(1) == null && points.Points == 350,
                  $"offered {offered:F1} s, state {box.State}, slot 2 {inventory.GetSlot(1)?.Definition.displayName ?? "empty"}, points {points.Points}");
        }

        private IEnumerator BoxResetOnNewGame()
        {
            points.ResetTo(1000);
            pulseInteract = true;
            yield return Wait(0.5f);
            bool spinning = box.State == MysteryBox.BoxState.Spinning;
            rounds.Restart();
            yield return null;
            Check("A new game closes the box", spinning && box.State == MysteryBox.BoxState.Idle && box.Showing == null && box.Owner == null, $"was spinning {spinning}, now {box.State}");
            rounds.StopRounds();
        }

        // ------------------------------------------------------------------ helpers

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
            if (ok) Debug.Log("[KnifeBoxTest] " + line); else Debug.LogError("[KnifeBoxTest] " + line);
        }

        private void Finish()
        {
            if (player != null) player.ExternalInput = null;
            string summary = $"Knife and box play test finished: {passed} passed, {failed} failed.";
            report.AppendLine(summary);
            System.IO.File.WriteAllText("Temp/KnifeAndBoxPlayTest.txt", report.ToString());
            if (failed == 0) Debug.Log("[KnifeBoxTest] " + summary); else Debug.LogError("[KnifeBoxTest] " + summary);
            EditorApplication.isPlaying = false;
        }
    }
}
