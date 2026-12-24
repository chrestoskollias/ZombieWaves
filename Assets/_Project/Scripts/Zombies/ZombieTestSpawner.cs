using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ZombieWaves.Zombies
{
    /// <summary>
    /// Debug keys on top of the round system:
    ///   H : send an extra horde of 30 mixed zombies at the building
    ///   J : kill every zombie
    /// Shows how many zombies are alive and the frame rate in the top-left corner.
    /// </summary>
    public class ZombieTestSpawner : MonoBehaviour
    {
        [SerializeField] private ZombieSpawner spawner;
        [SerializeField] private int hordeSize = 30;
        [SerializeField, Range(0f, 1f)] private float runnerShare = 0.25f;
        [SerializeField, Range(0f, 1f)] private float bruteShare = 0.15f;
        [SerializeField] private float spawnInterval = 0.15f;
        [SerializeField] private bool showOverlay = true;

        private float fpsTimer;
        private int fpsFrames;
        private float worstFrame, worstShown;
        public float Fps { get; private set; }
        public bool IsSpawning { get; private set; }

        private void Awake()
        {
            if (spawner == null) spawner = GetComponent<ZombieSpawner>();
        }

        private void Update()
        {
            // Frame-rate readout (averaged over half a second).
            fpsFrames++;
            fpsTimer += Time.unscaledDeltaTime;
            worstFrame = Mathf.Max(worstFrame, Time.unscaledDeltaTime);
            if (fpsTimer >= 0.5f)
            {
                Fps = fpsFrames / fpsTimer;
                worstShown = worstFrame;
                fpsFrames = 0; fpsTimer = 0f; worstFrame = 0f;
            }

            var kb = Keyboard.current;
            if (kb == null || spawner == null || !Debug.isDebugBuild || Net.Online.IsGuest) return; // the host runs the zombies
            if (kb.hKey.wasPressedThisFrame && !IsSpawning) StartCoroutine(SpawnHorde(hordeSize));
            if (kb.jKey.wasPressedThisFrame) spawner.KillAll();
        }

        /// <summary>Spawns a mixed horde at the spawn points that feed the building.</summary>
        public IEnumerator SpawnHorde(int count)
        {
            IsSpawning = true;
            var walker = spawner.FindType("walker");
            var runner = spawner.FindType("runner");
            var brute = spawner.FindType("brute");
            int runners = runner != null ? Mathf.RoundToInt(count * runnerShare) : 0;
            int brutes = brute != null ? Mathf.RoundToInt(count * bruteShare) : 0;
            var order = new System.Collections.Generic.List<ZombieDefinition>(count);
            for (int i = 0; i < count; i++)
                order.Add(i < brutes ? brute : i < brutes + runners ? runner : (walker ?? runner ?? brute));
            for (int i = order.Count - 1; i > 0; i--) // shuffle so types are mixed through the horde
            {
                int j = Random.Range(0, i + 1);
                (order[i], order[j]) = (order[j], order[i]);
            }
            var areas = new[] { "StartRoom", "Room2" };
            foreach (var t in order)
            {
                spawner.SpawnAtRandomPoint(t, areas);
                if (spawnInterval > 0f) yield return new WaitForSeconds(spawnInterval);
            }
            IsSpawning = false;
        }

        private void OnGUI()
        {
            if (!showOverlay || spawner == null || !Debug.isDebugBuild) return;
            var style = new GUIStyle(GUI.skin.label) { fontSize = 16 };
            style.normal.textColor = Color.white;
            GUI.Label(new Rect(12, 10, 600, 24),
                $"Zombies alive: {spawner.AliveCount}   Killed: {spawner.TotalKilled}   FPS: {Fps:0} (slowest frame {worstShown * 1000f:0} ms)", style);
            GUI.Label(new Rect(12, 32, 600, 24), "Debug   H: extra horde of 30    J: kill all zombies", style);
        }
    }
}
