using System;
using System.Collections.Generic;
using UnityEngine;
using ZombieWaves.Combat;
using ZombieWaves.Level;

namespace ZombieWaves.Zombies
{
    /// <summary>
    /// Creates zombies and recycles them. Dead zombies go back into a pool instead of
    /// being destroyed, and the pool is filled up front, so a big wave doesn't cause
    /// hitches from creating objects mid-fight. The round system (Phase 3) asks this
    /// for zombies; it doesn't decide when or how many.
    /// </summary>
    public class ZombieSpawner : MonoBehaviour
    {
        [SerializeField] private ZombieDefinition[] types;
        [Tooltip("Zombies of each type created when the level loads.")]
        [SerializeField] private int prewarmPerType = 12;

        private readonly Dictionary<ZombieDefinition, Stack<ZombieController>> pool = new Dictionary<ZombieDefinition, Stack<ZombieController>>();
        private readonly Dictionary<ZombieController, ZombieDefinition> typeOf = new Dictionary<ZombieController, ZombieDefinition>();
        private readonly List<ZombieController> active = new List<ZombieController>();
        private readonly List<Barricade> barricades = new List<Barricade>();
        private readonly List<SpawnPoint> zombieSpawns = new List<SpawnPoint>();
        private Transform poolRoot;

        public IReadOnlyList<ZombieDefinition> Types => types;
        public IReadOnlyList<ZombieController> Active => active;
        public IReadOnlyList<Barricade> Barricades => barricades;
        public IReadOnlyList<SpawnPoint> ZombieSpawnPoints => zombieSpawns;
        public int TotalCreated { get; private set; }
        public int TotalKilled { get; private set; }

        public int AliveCount
        {
            get { int n = 0; foreach (var z in active) if (!z.IsDead) n++; return n; }
        }

        public event Action<ZombieController> Spawned;
        public event Action<ZombieController, DamageInfo> ZombieKilled;
        /// <summary>A zombie went back to the pool.</summary>
        public event Action<ZombieController> Returned;

        /// <summary>Online guest: a copy of one of the host's zombies. It thinks nothing itself (see ZombieController.InitPuppet).</summary>
        public ZombieController SpawnPuppet(ZombieDefinition type, Vector3 position, Quaternion rotation, float moveSpeed)
        {
            if (type == null || type.prefab == null) return null;
            var stack = GetStack(type);
            var z = stack.Count > 0 ? stack.Pop() : Create(type);
            z.GetComponent<UnityEngine.AI.NavMeshAgent>().enabled = false;
            z.transform.SetParent(null, true);
            if (z.gameObject.scene != gameObject.scene)
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(z.gameObject, gameObject.scene);
            z.gameObject.SetActive(true);
            z.InitPuppet(type, this, position, rotation, moveSpeed);
            active.Add(z);
            return z;
        }

        internal void CountPuppetKill() => TotalKilled++;

        private void Awake()
        {
            poolRoot = new GameObject("ZombiePool").transform;
            poolRoot.SetParent(transform, false);
            RefreshLevel();
        }

        private void Start()
        {
            if (types == null) return;
            foreach (var t in types)
            {
                if (t == null || t.prefab == null) continue;
                var stack = GetStack(t);
                for (int i = stack.Count; i < prewarmPerType; i++) stack.Push(Create(t));
            }
        }

        /// <summary>Finds the barricades and zombie spawn points in this scene.</summary>
        public void RefreshLevel()
        {
            barricades.Clear();
            zombieSpawns.Clear();
            foreach (var b in FindObjectsByType<Barricade>(FindObjectsInactive.Exclude))
                if (b.gameObject.scene == gameObject.scene) barricades.Add(b);
            foreach (var s in FindObjectsByType<SpawnPoint>(FindObjectsInactive.Exclude))
                if (s.kind == SpawnPoint.SpawnKind.Zombie && s.gameObject.scene == gameObject.scene) zombieSpawns.Add(s);
            barricades.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            zombieSpawns.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
        }

        public ZombieDefinition FindType(string zombieId)
        {
            if (types == null) return null;
            foreach (var t in types) if (t != null && t.zombieId == zombieId) return t;
            return null;
        }

        public ZombieController Spawn(ZombieDefinition type, Vector3 position, Quaternion rotation, float healthMultiplier = 1f, float speedMultiplier = 1f)
        {
            if (type == null || type.prefab == null) return null;
            var stack = GetStack(type);
            var z = stack.Count > 0 ? stack.Pop() : Create(type);
            z.transform.SetParent(null, true);
            if (z.gameObject.scene != gameObject.scene)
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(z.gameObject, gameObject.scene);
            z.gameObject.SetActive(true);
            z.Init(type, this, position, rotation, healthMultiplier, speedMultiplier);
            active.Add(z);
            Spawned?.Invoke(z);
            return z;
        }

        /// <summary>Spawns at one of the zombie spawn points (optionally only those in the given areas).</summary>
        public ZombieController SpawnAtRandomPoint(ZombieDefinition type, ICollection<string> areas = null, float healthMultiplier = 1f, float speedMultiplier = 1f)
        {
            SpawnPoint chosen = null;
            int seen = 0;
            foreach (var s in zombieSpawns)
            {
                if (areas != null && !areas.Contains(s.area)) continue;
                seen++;
                if (UnityEngine.Random.Range(0, seen) == 0) chosen = s; // pick one at random
            }
            if (chosen == null) return null;
            Vector2 jitter = UnityEngine.Random.insideUnitCircle * 1.5f;
            return Spawn(type, chosen.transform.position + new Vector3(jitter.x, 0f, jitter.y), chosen.transform.rotation, healthMultiplier, speedMultiplier);
        }

        internal void NotifyKilled(ZombieController z, DamageInfo info)
        {
            TotalKilled++;
            ZombieKilled?.Invoke(z, info);
        }

        /// <summary>Called by a zombie when its body has been on the floor long enough.</summary>
        public void Return(ZombieController z)
        {
            if (z == null) return;
            active.Remove(z);
            Returned?.Invoke(z);
            z.gameObject.SetActive(false);
            z.transform.SetParent(poolRoot, false);
            if (typeOf.TryGetValue(z, out var t)) GetStack(t).Push(z);
            else Destroy(z.gameObject);
        }

        /// <summary>Kills every zombie (debug / tests). Bodies despawn as normal.</summary>
        public void KillAll()
        {
            foreach (var z in active.ToArray())
                if (!z.IsDead) z.Health.Kill();
        }

        /// <summary>Puts every zombie straight back in the pool (tests).</summary>
        public void DespawnAll()
        {
            foreach (var z in active.ToArray()) z.Despawn();
        }

        public int PooledCount(ZombieDefinition type) => pool.TryGetValue(type, out var s) ? s.Count : 0;

        private Stack<ZombieController> GetStack(ZombieDefinition t)
        {
            if (!pool.TryGetValue(t, out var s)) { s = new Stack<ZombieController>(); pool[t] = s; }
            return s;
        }

        private ZombieController Create(ZombieDefinition t)
        {
            var go = Instantiate(t.prefab, poolRoot);
            go.name = t.prefab.name + "_" + TotalCreated;
            go.SetActive(false);
            var z = go.GetComponent<ZombieController>();
            typeOf[z] = t;
            TotalCreated++;
            return z;
        }
    }
}
