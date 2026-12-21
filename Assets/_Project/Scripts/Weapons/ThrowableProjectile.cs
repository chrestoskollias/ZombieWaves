using UnityEngine;

namespace ZombieWaves.Weapons
{
    /// <summary>
    /// A grenade, molotov or flashbang in flight. Frags and flashbangs bounce and go off when
    /// their fuse runs out; a molotov breaks on the first thing it hits and starts a fire.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public class ThrowableProjectile : MonoBehaviour
    {
        [Tooltip("Small flame on the molotov's rag while it flies (optional).")]
        [SerializeField] private Transform ragFlamePoint;

        public ThrowableKind Kind { get; private set; }
        public GameObject Thrower { get; private set; }
        public bool Detonated { get; private set; }
        public Vector3 DetonatedAt { get; private set; }
        public float FuseLeft => Mathf.Max(0f, detonateAt - Time.time);

        private ThrowablesConfig config;
        private Rigidbody body;
        private float detonateAt;
        private bool launched;

        /// <summary>Walls, floors and props: what blocks explosions, flashes and line of sight.</summary>
        public static int EnvironmentMask
        {
            get
            {
                if (envMask == 0)
                {
                    int m = ~0;
                    foreach (var n in new[] { "Player", "Viewmodel", "Enemy", "Interactable", "Ragdoll", "Ignore Raycast" })
                    {
                        int l = LayerMask.NameToLayer(n);
                        if (l >= 0) m &= ~(1 << l);
                    }
                    envMask = m;
                }
                return envMask;
            }
        }
        private static int envMask;

        private void Awake() => body = GetComponent<Rigidbody>();

        /// <param name="fuse">Seconds until it goes off; below 0 uses the kind's normal fuse (a cooked grenade passes what's left of its cook).</param>
        public void Launch(ThrowableKind kind, ThrowablesConfig cfg, GameObject thrower, Vector3 velocity, float fuse = -1f)
        {
            Kind = kind;
            config = cfg;
            Thrower = thrower;
            launched = true;
            if (body == null) body = GetComponent<Rigidbody>();
            body.isKinematic = false;
            body.linearVelocity = velocity;
            // a tumbling spin
            body.angularVelocity = transform.right * (kind == ThrowableKind.Molotov ? 9f : 12f) + Random.insideUnitSphere * 3f;

            // never bump into the person throwing it
            if (thrower != null)
            {
                var mine = GetComponentsInChildren<Collider>();
                foreach (var theirs in thrower.GetComponentsInChildren<Collider>(true))
                    foreach (var c in mine) Physics.IgnoreCollision(c, theirs, true);
            }

            if (fuse < 0f) fuse = cfg.FuseFor(kind); // a molotov that hits nothing breaks after 6 s
            detonateAt = Time.time + fuse;

            if (kind == ThrowableKind.Molotov && ragFlamePoint != null)
                ThrowableFX.RagFlame(ragFlamePoint, cfg);
        }

        private void Update()
        {
            if (!launched || Detonated) return;
            if (Time.time >= detonateAt) Detonate(transform.position, Vector3.up);
            else if (transform.position.y < -50f) Destroy(gameObject); // fell out of the world
        }

        private void OnCollisionEnter(Collision c)
        {
            if (!launched || Detonated || Kind != ThrowableKind.Molotov) return;
            var contact = c.contactCount > 0 ? c.GetContact(0) : default;
            Vector3 point = c.contactCount > 0 ? contact.point : transform.position;
            Vector3 normal = c.contactCount > 0 ? contact.normal : Vector3.up;
            Detonate(point, normal, c.collider);
        }

        /// <summary>Goes off right now (also used by tests).</summary>
        public void Detonate(Vector3 point, Vector3 normal, Collider directHit = null)
        {
            if (Detonated) return;
            Detonated = true;
            DetonatedAt = point;
            switch (Kind)
            {
                case ThrowableKind.Frag: ThrowableEffects.FragExplosion(point, config, Thrower); break;
                case ThrowableKind.Flashbang: ThrowableEffects.Flash(point, config, Thrower); break;
                case ThrowableKind.Molotov: ThrowableEffects.Molotov(point, normal, config, Thrower, directHit); break;
            }
            Destroy(gameObject);
        }
    }
}
