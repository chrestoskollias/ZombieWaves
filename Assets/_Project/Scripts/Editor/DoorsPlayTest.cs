using System.Collections;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using ZombieWaves.Input;
using ZombieWaves.Interaction;
using ZombieWaves.Level;
using ZombieWaves.Player;
using ZombieWaves.Rounds;
using ZombieWaves.Zombies;

namespace ZombieWaves.EditorTools
{
    /// <summary>
    /// Automated test of the buyable doors. Menu: ZombieWaves > Tests > Run Doors Play Test.
    /// Writes Temp/DoorsPlayTest.txt and leaves Play mode. Nothing is saved.
    /// </summary>
    [InitializeOnLoad]
    public static class DoorsPlayTest
    {
        private const string PendingKey = "ZombieWaves.DoorsPlayTest.Pending";

        static DoorsPlayTest()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("ZombieWaves/Tests/Run Doors Play Test")]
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
            var go = new GameObject("~DoorsPlayTestRunner");
            go.hideFlags = HideFlags.DontSave;
            go.AddComponent<DoorsPlayTestRunner>();
        }
    }

    [DefaultExecutionOrder(-200)]
    public class DoorsPlayTestRunner : MonoBehaviour
    {
        private PlayerController player;
        private PlayerHealth ph;
        private PlayerPoints points;
        private PlayerInteractor interactor;
        private RoundManager rounds;
        private ZombieSpawner spawner;
        private BuyableDoor front, back, square;
        private readonly StringBuilder report = new StringBuilder();
        private int passed, failed;

        private bool pulseInteract, pulseJump;
        private Vector2 move;

        private void Update()
        {
            if (player == null) return;
            var f = new PlayerInputFrame { SelectSlot = -1, Move = move };
            if (pulseInteract) { f.InteractPressed = true; f.InteractHeld = true; pulseInteract = false; }
            if (pulseJump) { f.JumpPressed = true; pulseJump = false; }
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
            spawner = rounds != null ? rounds.Spawner : null;
            var doors = FindObjectsByType<BuyableDoor>();
            front = doors.FirstOrDefault(d => d.name == DoorsBuilder.FrontName);
            back = doors.FirstOrDefault(d => d.name == DoorsBuilder.BackName);
            square = doors.FirstOrDefault(d => d.name == DoorsBuilder.SquareName);
            if (player == null || rounds == null || spawner == null || front == null || back == null || square == null)
            {
                Check("Scene has a player, rounds, a spawner and three doors", false, $"player {player != null}, rounds {rounds != null}, spawner {spawner != null}, doors {doors.Length}");
                Finish(); yield break;
            }
            rounds.StopRounds();
            ph = player.GetComponent<PlayerHealth>();
            points = player.GetComponent<PlayerPoints>();
            interactor = player.GetComponent<PlayerInteractor>();
            ph.Health.SetMax(1000000f, true);

            yield return Layout();
            yield return Fences();
            yield return Windows();
            yield return FrontDoor();
            yield return ZombieUsesDoor();
            yield return SquareGate();
            yield return BackDoor();
            yield return ResetOnNewGame();
            Finish();
        }

        // ------------------------------------------------------------------ tests

        private IEnumerator Layout()
        {
            Check("Three doors: Street 750, Back Alley 1000, Town Square 1250",
                  front.Cost == 750 && front.Destination == "Street" && back.Cost == 1000 && back.Destination == "Back Alley" && square.Cost == 1250 && square.Destination == "Town Square",
                  $"{front.Cost} {front.Destination}, {back.Cost} {back.Destination}, {square.Cost} {square.Destination}");
            Check("All doors start closed", !front.IsOpen && !back.IsOpen && !square.IsOpen, "");
            Check("Each door opens its area", front.OpensAreas.Contains("Street") && back.OpensAreas.Contains("Alley") && square.OpensAreas.Contains("Square"), "");
            Check("Only the start areas spawn zombies at first", rounds.ActiveAreas.Count == 2 && rounds.ActiveAreas.Contains("StartRoom") && rounds.ActiveAreas.Contains("Room2"), string.Join(",", rounds.ActiveAreas));
            Check("There is a spawn point for the back alley", FindObjectsByType<SpawnPoint>().Any(s => s.area == "Alley" && s.kind == SpawnPoint.SpawnKind.Zombie), "");
            yield return Wait(0.3f); // carving settles
            Check("Zombies can't path from the street into the building", PathStatus(new Vector3(-30, 0, -6), new Vector3(-3, 0, 5)) != NavMeshPathStatus.PathComplete, "");
            Check("Zombies can't path from the street into the square", PathStatus(new Vector3(-30, 0, -6), new Vector3(0, 0, -30)) != NavMeshPathStatus.PathComplete, "");
            Check("Zombies can't path from the street into the back alley", PathStatus(new Vector3(-30, 0, -6), new Vector3(0, 0, 16)) != NavMeshPathStatus.PathComplete, "");
            Check("Alley zombies still reach the west window", PathStatus(new Vector3(-10, 0, 18), new Vector3(-9.1f, 0, 5)) == NavMeshPathStatus.PathComplete, "");
            Check("Street zombies still reach the front windows", PathStatus(new Vector3(-30, 0, -6), new Vector3(-5, 0, -1)) == NavMeshPathStatus.PathComplete, "");
        }

        private IEnumerator Fences()
        {
            yield return Place(new Vector3(-10f, 0.05f, -3f), 0f);
            yield return Walk(Vector2.up, 2f, jump: true);
            Check("West side passage is fenced (street to alley)", player.transform.position.z < 0f, $"z {player.transform.position.z:F2}");
            yield return Place(new Vector3(10f, 0.05f, -3f), 0f);
            yield return Walk(Vector2.up, 2f, jump: true);
            Check("East side passage is fenced (street to alley)", player.transform.position.z < 0f, $"z {player.transform.position.z:F2}");
            yield return Place(new Vector3(6f, 0.05f, -11f), 180f);
            yield return Walk(Vector2.up, 2f, jump: true);
            Check("Wall stops you walking into the square", player.transform.position.z > -14f, $"z {player.transform.position.z:F2}");
            yield return Place(new Vector3(0f, 0.05f, -12f), 180f);
            yield return Walk(Vector2.up, 2f, jump: true);
            Check("Gate debris stops you walking into the square", player.transform.position.z > -13.4f, $"z {player.transform.position.z:F2}");
        }

        private IEnumerator Windows()
        {
            var w1 = FindObjectsByType<Barricade>().First(b => b.name == "Barricade_W1");
            w1.TearAllBoards();
            yield return Place(new Vector3(-5f, 0.05f, 1.2f), 180f);
            for (int i = 0; i < 6; i++) { pulseJump = true; yield return Walk(Vector2.up, 0.5f, jump: false); }
            Check("Players can't climb out of a broken ground-floor window", player.transform.position.z > 0.2f, $"z {player.transform.position.z:F2}");
            w1.RepairAllInstant();
            var w4 = FindObjectsByType<Barricade>().First(b => b.name == "Barricade_W4");
            w4.TearAllBoards();
            yield return Place(new Vector3(-4f, 3.85f, 8.8f), 0f);
            for (int i = 0; i < 6; i++) { pulseJump = true; yield return Walk(Vector2.up, 0.5f, jump: false); }
            Check("Players can't climb out of a broken upstairs window", player.transform.position.z < 9.8f, $"z {player.transform.position.z:F2}");
            w4.RepairAllInstant();
            Check("Window clips are not hit by bullets (Ignore Raycast layer)", FindObjectsByType<Barricade>().All(b => b.transform.Find(DoorsBuilder.ClipName) != null && b.transform.Find(DoorsBuilder.ClipName).gameObject.layer == 2), "");
        }

        private IEnumerator FrontDoor()
        {
            points.ResetTo(500);
            yield return Place(new Vector3(0f, 0.05f, 1.6f), 180f);
            yield return Wait(0.2f);
            Check("Looking at the front debris shows its price", interactor.Prompt == "Press F to clear the way to the Street [Cost: 750]", $"'{interactor.Prompt}'");
            pulseInteract = true;
            yield return Wait(0.2f);
            Check("Can't clear it without 750 points", !front.IsOpen && points.Points == 500, $"open {front.IsOpen}, points {points.Points}");

            points.ResetTo(2000);
            pulseInteract = true;
            yield return Wait(0.2f);
            Check("Pressing F with enough points pays 750 and opens it", front.IsOpen && points.Points == 1250, $"open {front.IsOpen}, points {points.Points}");
            Check("Street zombie spawns are now used", rounds.ActiveAreas.Contains("Street"), string.Join(",", rounds.ActiveAreas));
            Check("Prompt goes away once it's open", interactor.Prompt == null || !interactor.Prompt.Contains("Street"), $"'{interactor.Prompt}'");
            yield return Wait(1f);
            Check("The debris falls away and is hidden", front.IsCleared && front.GetComponentsInChildren<Renderer>(false).Length == 0, $"visible pieces {front.GetComponentsInChildren<Renderer>(false).Length}");
            Check("Zombies can now path from the street into the building", PathStatus(new Vector3(-30, 0, -6), new Vector3(-3, 0, 5)) == NavMeshPathStatus.PathComplete, "");
            yield return Walk(Vector2.up, 1.5f, jump: false);
            Check("Player walks out through the front door", player.transform.position.z < -1f, $"z {player.transform.position.z:F2}");
            Check("Square and alley stay shut", PathStatus(new Vector3(-30, 0, -6), new Vector3(0, 0, -30)) != NavMeshPathStatus.PathComplete
                                                && PathStatus(new Vector3(-30, 0, -6), new Vector3(0, 0, 16)) != NavMeshPathStatus.PathComplete, "");
        }

        private IEnumerator ZombieUsesDoor()
        {
            yield return Place(new Vector3(-2f, 0.05f, 4f), 180f);
            var walker = spawner.FindType("walker");
            var z = spawner.Spawn(walker, new Vector3(2f, 0f, -6f), Quaternion.Euler(0f, 0f, 0f), 1f, 1f);
            float t0 = Time.time;
            while (Time.time - t0 < 15f && z != null && z.transform.position.z < 1f) yield return null;
            Check("A zombie in the street walks in through the open door", z != null && z.transform.position.z >= 1f && z.TargetBarricade == null,
                  z != null ? $"z {z.transform.position.z:F2} state {z.CurrentState} after {Time.time - t0:F1} s" : "no zombie");
            spawner.DespawnAll();
            yield return null;
        }

        private IEnumerator SquareGate()
        {
            points.ResetTo(1000);
            yield return Place(new Vector3(0f, 0.05f, -11.8f), 180f);
            yield return Wait(0.2f);
            Check("Gate prompt shows its price", interactor.Prompt == "Press F to clear the way to the Town Square [Cost: 1250]", $"'{interactor.Prompt}'");
            pulseInteract = true;
            yield return Wait(0.2f);
            Check("Can't open the gate with 1000 points", !square.IsOpen && points.Points == 1000, $"points {points.Points}");
            points.ResetTo(1300);
            pulseInteract = true;
            yield return Wait(1.2f);
            Check("Gate opens for 1250", square.IsOpen && points.Points == 50 && rounds.ActiveAreas.Contains("Square"), $"points {points.Points}, areas {string.Join(",", rounds.ActiveAreas)}");
            yield return Walk(Vector2.up, 2f, jump: false);
            Check("Player walks through the gate into the square", player.transform.position.z < -15.5f, $"z {player.transform.position.z:F2}");
            Check("Zombies can path from the square to the street", PathStatus(new Vector3(0, 0, -38), new Vector3(-30, 0, -6)) == NavMeshPathStatus.PathComplete, "");
        }

        private IEnumerator BackDoor()
        {
            points.ResetTo(1000);
            yield return Place(new Vector3(0f, 0.05f, 8.4f), 0f);
            yield return Wait(0.2f);
            Check("Back debris prompt shows its price", interactor.Prompt == "Press F to clear the way to the Back Alley [Cost: 1000]", $"'{interactor.Prompt}'");
            pulseInteract = true;
            yield return Wait(1.2f);
            Check("Back door opens for 1000", back.IsOpen && points.Points == 0 && rounds.ActiveAreas.Contains("Alley"), $"points {points.Points}");
            yield return Walk(Vector2.up, 2f, jump: false);
            Check("Player walks out into the back alley", player.transform.position.z > 11f, $"z {player.transform.position.z:F2}");
            var z = spawner.SpawnAtRandomPoint(spawner.FindType("walker"), new[] { "Alley" });
            Check("Zombies spawn at the alley spawn point", z != null && (z.transform.position - new Vector3(18f, 0f, 19f)).magnitude < 3f, z != null ? z.transform.position.ToString() : "none");
            spawner.DespawnAll();
        }

        private IEnumerator ResetOnNewGame()
        {
            rounds.Restart();
            yield return Wait(0.3f);
            Check("A new game puts all the debris back", !front.IsOpen && !back.IsOpen && !square.IsOpen
                  && front.GetComponentsInChildren<Renderer>(false).Length > 0 && square.GetComponentsInChildren<Renderer>(false).Length > 0, "");
            Check("A new game goes back to the start areas", rounds.ActiveAreas.Count == 2 && !rounds.ActiveAreas.Contains("Street"), string.Join(",", rounds.ActiveAreas));
            Check("Zombies are shut out of the building again", PathStatus(new Vector3(-30, 0, -6), new Vector3(-3, 0, 5)) != NavMeshPathStatus.PathComplete, "");
            rounds.StopRounds();
            yield return Place(new Vector3(0f, 0.05f, 1.6f), 180f);
            yield return Walk(Vector2.up, 1.5f, jump: false);
            Check("And players are shut in", player.transform.position.z > 0.3f, $"z {player.transform.position.z:F2}");
        }

        // ------------------------------------------------------------------ helpers

        private static NavMeshPathStatus PathStatus(Vector3 from, Vector3 to)
        {
            if (!NavMesh.SamplePosition(from, out var a, 2f, NavMesh.AllAreas)) return NavMeshPathStatus.PathInvalid;
            if (!NavMesh.SamplePosition(to, out var b, 2f, NavMesh.AllAreas)) return NavMeshPathStatus.PathInvalid;
            var path = new NavMeshPath();
            NavMesh.CalculatePath(a.position, b.position, NavMesh.AllAreas, path);
            if (path.status == NavMeshPathStatus.PathComplete && (path.corners[path.corners.Length - 1] - b.position).sqrMagnitude > 1f) return NavMeshPathStatus.PathPartial;
            return path.status;
        }

        private IEnumerator Walk(Vector2 dir, float seconds, bool jump)
        {
            move = dir;
            float end = Time.time + seconds, nextJump = Time.time + 0.3f;
            while (Time.time < end)
            {
                if (jump && Time.time >= nextJump) { pulseJump = true; nextJump = Time.time + 0.6f; }
                yield return null;
            }
            move = Vector2.zero;
            yield return Wait(0.2f);
        }

        private IEnumerator Place(Vector3 pos, float yaw, float pitch = 0f)
        {
            move = Vector2.zero;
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
            if (ok) Debug.Log("[DoorsTest] " + line); else Debug.LogError("[DoorsTest] " + line);
        }

        private void Finish()
        {
            if (player != null) player.ExternalInput = null;
            string summary = $"Doors play test finished: {passed} passed, {failed} failed.";
            report.AppendLine(summary);
            System.IO.File.WriteAllText("Temp/DoorsPlayTest.txt", report.ToString());
            if (failed == 0) Debug.Log("[DoorsTest] " + summary); else Debug.LogError("[DoorsTest] " + summary);
            EditorApplication.isPlaying = false;
        }
    }
}
