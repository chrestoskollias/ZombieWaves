using UnityEngine;
using ZombieWaves.Combat;

namespace ZombieWaves.Weapons
{
    /// <summary>
    /// An RPG-7 rocket in flight: it leaves the tube slower, its motor lights a moment later and pushes it up to
    /// full speed, it drops a little, and it leaves a smoke trail. It goes off on the first thing it hits (or at the
    /// end of its range) with a blast like a frag grenade's, scaled up with the round, plus the direct hit.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public class RocketProjectile : MonoBehaviour
    {
        [SerializeField] private TrailRenderer smokeTrail;
        [SerializeField] private Light motorLight;
        [SerializeField] private GameObject motorFlame;

        /// <summary>Online: a copy of the other player's rocket: it waits where it hits until their PC says it went off.</summary>
        public bool Cosmetic { get; set; }
        /// <summary>It went off here.</summary>
        public event System.Action<RocketProjectile, Vector3> WentOff;
        /// <summary>Any rocket left its tube: (rocket, gun, who fired, direction).</summary>
        public static event System.Action<RocketProjectile, WeaponDefinition, GameObject, Vector3> Launched;
        private bool stopped;

        private WeaponDefinition def;
        private GameObject owner;
        private Vector3 velocity;
        private float age, travelled;
        private bool exploded;
        private static readonly RaycastHit[] Hits = new RaycastHit[128];
        private static int mask;

        /// <summary>Where it went off (for tests); NaN while flying.</summary>
        public Vector3 ExplodedAt { get; private set; } = new Vector3(float.NaN, float.NaN, float.NaN);
        public static RocketProjectile Last { get; private set; }
        /// <summary>Where the last rocket went off (for tests: the rocket itself is destroyed on impact).</summary>
        public static Vector3 LastExplosion { get; private set; } = new Vector3(float.NaN, float.NaN, float.NaN);

        public const float LaunchSpeedFraction = 0.4f; // the booster throws it out; the motor lights after MotorDelay
        public const float MotorDelay = 0.12f;
        public const float Drop = 1.2f;               // m/s² of fall: it flies nearly flat

        public static RocketProjectile Launch(WeaponDefinition def, GameObject owner, Vector3 position, Vector3 direction)
        {
            GameObject go = def.projectilePrefab != null
                ? Instantiate(def.projectilePrefab, position, Quaternion.LookRotation(direction))
                : new GameObject("Rocket");
            go.transform.SetPositionAndRotation(position, Quaternion.LookRotation(direction));
            var r = go.GetComponent<RocketProjectile>();
            if (r == null) r = go.AddComponent<RocketProjectile>();
            r.def = def;
            r.owner = owner;
            r.velocity = direction.normalized * def.projectileSpeed * LaunchSpeedFraction;
            if (r.motorFlame != null) r.motorFlame.SetActive(false);
            if (r.motorLight != null) r.motorLight.enabled = false;
            Last = r;
            Launched?.Invoke(r, def, owner, direction);
            return r;
        }

        private void Update()
        {
            if (exploded || def == null) return;
            float dt = Time.deltaTime;
            age += dt;
            if (stopped) { if (age > 2f) Destroy(gameObject); return; }
            bool motor = age >= MotorDelay;
            if (motorFlame != null && motorFlame.activeSelf != motor) motorFlame.SetActive(motor);
            if (motorLight != null) motorLight.enabled = motor;
            if (motor)
            {
                float speed = velocity.magnitude;
                float target = def.projectileSpeed;
                if (speed < target) velocity = velocity.normalized * Mathf.MoveTowards(speed, target, target * 4f * dt);
            }
            velocity += Vector3.down * (Drop * dt);

            Vector3 step = velocity * dt;
            float len = step.magnitude;
            if (len > 1e-5f && FirstHit(transform.position, step / len, len + 0.05f, out RaycastHit hit))
            {
                transform.position = hit.point;
                if (Cosmetic) { stopped = true; age = 0f; return; }
                Explode(hit.point, hit.normal, hit.collider);
                return;
            }
            transform.position += step;
            if (len > 1e-5f) transform.rotation = Quaternion.LookRotation(velocity);
            travelled += len;
            if (travelled > def.range && Cosmetic) { stopped = true; age = 0f; return; }
            if (travelled > def.range) Explode(transform.position, -velocity.normalized, null);
        }

        private bool FirstHit(Vector3 from, Vector3 dir, float dist, out RaycastHit best)
        {
            best = default;
            float bestD = float.MaxValue;
            if (mask == 0) mask = ~(1 << LayerMask.NameToLayer("Viewmodel"));
            int n = Physics.RaycastNonAlloc(from, dir, Hits, dist, mask, QueryTriggerInteraction.Ignore); // everything but the first-person view
            for (int i = 0; i < n; i++)
            {
                var h = Hits[i];
                if (owner != null && h.collider.transform.IsChildOf(owner.transform)) continue;
                if (h.collider.transform.IsChildOf(transform)) continue;
                if (h.collider.GetComponentInParent<ZombieWaves.Player.PlayerHealth>() != null) continue; // flies past teammates
                if (h.distance < bestD) { bestD = h.distance; best = h; }
            }
            return bestD < float.MaxValue;
        }

        public void Explode(Vector3 point, Vector3 normal, Collider directHit)
        {
            if (exploded) return;
            exploded = true;
            ExplodedAt = point;
            LastExplosion = point;
            WentOff?.Invoke(this, point);
            float scale = ThrowablesConfig.RoundScale(ThrowableEffects.CurrentRound());
            Vector3 center = point + normal * 0.25f; // just off the wall / floor it hit, so the wall doesn't shield the blast from its own side

            // the direct hit: the warhead's full punch on whatever it struck, before the blast
            if (directHit != null)
            {
                Hitbox.Resolve(directHit, out Health h, out _);
                if (h != null && h.CanTakeDamage && h.GetComponent<ZombieWaves.Player.PlayerHealth>() == null)
                {
                    var info = new DamageInfo(def.damage * scale, point, velocity.normalized, owner, def.weaponId) { HitPart = directHit.GetComponent<Hitbox>() };
                    h.TakeDamage(info);
                    var weapons = owner != null ? owner.GetComponent<WeaponController>() : null;
                    if (weapons != null) weapons.ReportExternalHit(new ShotHit { Point = point, Normal = normal, Collider = directHit, HitDamageable = true, Killed = h.IsDead, Damage = def.damage * scale });
                }
            }
            ThrowableEffects.Blast(center, def.blastRadius, def.blastInnerRadius, def.damage * scale, def.blastSelfRadius, def.blastSelfDamage, owner, def.weaponId);
            var inventory = owner != null ? owner.GetComponent<ThrowableInventory>() : null;
            var cfg = inventory != null ? inventory.Config : null;
            if (cfg != null) ThrowableFX.Explosion(point, cfg);

            LeaveTrailAndGo();
        }

        /// <summary>Online: the other player's rocket went off here.</summary>
        public static void RemoteExplode(RocketProjectile copy, WeaponDefinition def, ThrowablesConfig cfg, Vector3 point)
        {
            ThrowableEffects.CosmeticBlast(point, def.blastRadius, cfg);
            if (copy == null) return;
            copy.exploded = true;
            copy.transform.position = point;
            copy.LeaveTrailAndGo();
        }

        private void LeaveTrailAndGo()
        {
            // the smoke trail stays and thins out on its own; the rocket itself is gone
            if (smokeTrail != null)
            {
                smokeTrail.transform.SetParent(null, true);
                smokeTrail.emitting = false;
                smokeTrail.autodestruct = true;
            }
            Destroy(gameObject);
        }
    }
}
