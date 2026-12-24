using System.Collections.Generic;
using UnityEngine;
using ZombieWaves.Combat;
using ZombieWaves.Player;
using ZombieWaves.Rounds;
using ZombieWaves.Zombies;

namespace ZombieWaves.Weapons
{
    /// <summary>
    /// What happens when a grenade goes off: frag damage, molotov fires, flashbang stuns and blindness.
    /// Walls block all of them (line of sight from the blast). The visuals are in ThrowableFX.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class ThrowableEffects
    {
        private static readonly Collider[] Buffer = new Collider[1024];

        /// <summary>Last blast, for tests: how many things it damaged and killed.</summary>
        public static int LastBlastHits { get; private set; }
        public static int LastBlastKills { get; private set; }

        private static RoundManager rounds;
        public static int CurrentRound()
        {
            if (rounds == null) rounds = Object.FindAnyObjectByType<RoundManager>();
            return rounds != null ? Mathf.Max(1, rounds.Round) : 1;
        }

        // ================================================================== frag

        public static void FragExplosion(Vector3 point, ThrowablesConfig cfg, GameObject thrower)
        {
            Vector3 center = point + Vector3.up * 0.15f; // the grenade lies on the floor: measure from just above it
            float scale = ThrowablesConfig.RoundScale(CurrentRound());
            Blast(center, cfg.fragRadius, cfg.fragInnerRadius, cfg.fragDamage * scale, cfg.fragSelfRadius, cfg.fragSelfDamage, thrower, ThrowablesConfig.FragWeaponId);
            ThrowableFX.Explosion(point, cfg);
        }

        /// <summary>Online: the other player's grenade or rocket went off. Everything you see, none of the damage (their PC does that).</summary>
        public static void CosmeticBlast(Vector3 point, float radius, ThrowablesConfig cfg)
        {
            Vector3 center = point + Vector3.up * 0.15f;
            int n = Physics.OverlapSphereNonAlloc(center, radius, Buffer, ~0, QueryTriggerInteraction.Ignore);
            var loose = new HashSet<Rigidbody>();
            for (int i = 0; i < n; i++)
            {
                var rb = Buffer[i].attachedRigidbody;
                if (rb != null && !rb.isKinematic && rb.GetComponent<ThrowableProjectile>() == null) loose.Add(rb);
            }
            foreach (var rb in loose) rb.AddExplosionForce(6f * rb.mass, center, radius, 0.8f, ForceMode.Impulse);
            ShakePlayers(center, 16f, 3.2f);
            if (cfg != null) ThrowableFX.Explosion(point, cfg);
        }

        /// <summary>
        /// An explosion's damage (frag grenade, rocket): full damage inside the inner radius, down to a fifth at the edge,
        /// walls block it; bodies lying around get thrown; the one who set it off is hurt if too close; nearby players' views shake.
        /// </summary>
        public static void Blast(Vector3 center, float radius, float innerRadius, float full, float selfRadius, float selfDamage, GameObject thrower, string weaponId)
        {
            var weapons = thrower != null ? thrower.GetComponent<WeaponController>() : null;

            // Loose bodies already lying around get thrown by the blast too (collected before anything dies,
            // so a zombie this grenade kills isn't pushed twice: its ragdoll takes the killing blow itself).
            var loose = new HashSet<Rigidbody>();
            int n = Physics.OverlapSphereNonAlloc(center, radius, Buffer, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var rb = Buffer[i].attachedRigidbody;
                if (rb != null && !rb.isKinematic && rb.GetComponent<ThrowableProjectile>() == null) loose.Add(rb);
            }

            LastBlastHits = 0; LastBlastKills = 0;
            foreach (var target in TargetsInRange(center, radius))
            {
                float d = target.distance;
                float k = d <= innerRadius ? 1f : Mathf.Lerp(1f, 0.2f, (d - innerRadius) / Mathf.Max(0.01f, radius - innerRadius));
                Vector3 dir = (target.point - center); dir.y = Mathf.Max(dir.y, 0f);
                dir = (dir.normalized + Vector3.up * 0.6f).normalized; // blasts lift bodies off the ground
                var info = new DamageInfo(full * k, target.point, dir, thrower, weaponId) { HitPart = target.hitbox };
                target.health.TakeDamage(info);
                LastBlastHits++;
                if (target.health.IsDead) LastBlastKills++;
                weapons?.ReportExternalHit(new ShotHit { Point = target.point, Normal = -dir, HitDamageable = true, Killed = target.health.IsDead, Damage = full * k });
            }

            // your own grenade hurts you if you're too close (never your teammates)
            var self = thrower != null ? thrower.GetComponent<PlayerHealth>() : null;
            if (self != null && self.State == PlayerHealth.LifeState.Alive)
            {
                Vector3 chest = self.transform.position + Vector3.up * 0.9f;
                float d = Vector3.Distance(center, chest);
                if (d < selfRadius && Clear(center, chest))
                {
                    float dmg = selfDamage * (1f - d / selfRadius);
                    self.Health.TakeDamage(new DamageInfo(dmg, chest, (chest - center).normalized, thrower, weaponId));
                }
            }

            foreach (var rb in loose)
                if (rb != null && !rb.isKinematic)
                    rb.AddExplosionForce(6f * rb.mass, center, radius, 0.8f, ForceMode.Impulse);

            ShakePlayers(center, 16f, 3.2f);
        }

        // ================================================================== molotov

        public static void Molotov(Vector3 point, Vector3 normal, ThrowablesConfig cfg, GameObject thrower, Collider directHit, bool cosmetic = false)
        {
            // A zombie hit straight on catches fire at once.
            if (directHit != null)
            {
                Hitbox.Resolve(directHit, out Health h, out _);
                if (h != null && h.GetComponent<PlayerHealth>() == null) ZombieBurn.Ignite(h, cfg, thrower, cfg.burnAfter);
            }
            // The fire spreads on the floor under where it broke (off a wall: on the floor in front of it).
            Vector3 from = point + new Vector3(normal.x, 0f, normal.z) * 0.35f + Vector3.up * 0.3f;
            Vector3 floor = Physics.Raycast(from, Vector3.down, out var hit, 6f, EnvironmentMask, QueryTriggerInteraction.Ignore) ? hit.point : point;
            ThrowableFX.Shatter(point, cfg);
            FireZone.Create(floor, cfg, thrower, cosmetic);
        }

        // ================================================================== flashbang

        public static void Flash(Vector3 point, ThrowablesConfig cfg, GameObject thrower, bool cosmetic = false)
        {
            Vector3 center = point + Vector3.up * 0.15f;
            LastBlastHits = 0;
            // zombies that can see it stand there dazed
            var stunned = new HashSet<ZombieController>();
            int n = cosmetic ? 0 : Physics.OverlapSphereNonAlloc(center, cfg.stunRadius, Buffer, ~0, QueryTriggerInteraction.Collide);
            for (int i = 0; i < n; i++)
            {
                var z = Buffer[i].GetComponentInParent<ZombieController>();
                if (z == null || z.IsDead || stunned.Contains(z)) continue;
                Vector3 eyes = z.transform.position + Vector3.up * 1.5f * z.transform.lossyScale.y;
                float d = Vector3.Distance(center, eyes);
                if (d > cfg.stunRadius || !Clear(center, eyes)) continue;
                stunned.Add(z);
                if (z.Stun(cfg.stunTime * Mathf.Lerp(1f, 0.5f, d / cfg.stunRadius))) LastBlastHits++;
            }

            // players looking at it get a white screen; behind a wall, nothing
            foreach (var ph in PlayerHealth.All)
            {
                if (ph == null || ph.Remote || ph.State != PlayerHealth.LifeState.Alive) continue; // each PC blinds its own player
                var tc = ph.GetComponent<ThrowController>();
                var look = ph.GetComponent<PlayerLook>();
                if (tc == null || look == null || look.Camera == null) continue;
                Transform cam = look.Camera.transform;
                Vector3 eye = cam.parent != null ? cam.parent.position : cam.position; // the eyes, also in third person
                float d = Vector3.Distance(center, eye);
                if (d > cfg.blindRadius || !Clear(center, eye)) continue;
                float facing = Vector3.Dot(cam.forward, (center - eye).normalized); // 1 = staring at it
                float look01 = Mathf.InverseLerp(-0.3f, 0.7f, facing);               // behind you still flashes a little
                float near = 1f - d / cfg.blindRadius;
                float amount = Mathf.Clamp01((0.25f + 0.75f * look01) * Mathf.Lerp(0.35f, 1.2f, near));
                tc.Blind(amount, cfg.blindTime * amount);
            }
            ShakePlayers(center, 8f, 0.8f);
            ThrowableFX.FlashBurst(point, cfg);
        }

        // ================================================================== helpers

        public static int EnvironmentMask => ThrowableProjectile.EnvironmentMask;

        /// <summary>Nothing solid between the two points.</summary>
        public static bool Clear(Vector3 a, Vector3 b) => !Physics.Linecast(a, b, EnvironmentMask, QueryTriggerInteraction.Ignore);

        public struct Target { public Health health; public Hitbox hitbox; public Vector3 point; public float distance; internal float rank; }

        /// <summary>
        /// Everything that can be hurt (zombies, test dummies, not players) in range of a blast with a clear
        /// line to it. Each one once, by its body part nearest the blast (that part takes the gore).
        /// </summary>
        public static List<Target> TargetsInRange(Vector3 center, float radius)
        {
            var best = new Dictionary<Health, Target>();
            int n = Physics.OverlapSphereNonAlloc(center, radius, Buffer, ~0, QueryTriggerInteraction.Collide);
            for (int i = 0; i < n; i++)
            {
                var c = Buffer[i];
                if (c == null || !c.enabled) continue;
                var d = Hitbox.Resolve(c, out Health h, out _);
                if (d == null || h == null || !h.CanTakeDamage || h.GetComponent<PlayerHealth>() != null) continue;
                Vector3 p = c.ClosestPoint(center);
                if ((p - center).sqrMagnitude < 1e-6f) p = c.bounds.center;
                float dist = Vector3.Distance(center, p);
                if (dist > radius) continue;
                var hb = c.GetComponent<Hitbox>();
                float rank = hb != null ? dist : dist + 0.5f; // a body part beats the zombie's movement capsule
                if (best.TryGetValue(h, out var cur) && cur.rank <= rank) continue;
                // walls block the blast (aim at the part's middle so the floor under the feet doesn't count)
                if (!Clear(center, Vector3.Lerp(p, c.bounds.center, 0.5f))) continue;
                best[h] = new Target { health = h, hitbox = hb, point = p, distance = dist, rank = rank };
            }
            return new List<Target>(best.Values);
        }

        private static void ShakePlayers(Vector3 center, float range, float strength)
        {
            foreach (var ph in PlayerHealth.All)
            {
                if (ph == null || ph.Remote) continue;
                var look = ph.GetComponent<PlayerLook>();
                if (look == null) continue;
                float d = Vector3.Distance(center, ph.transform.position);
                if (d > range) continue;
                float k = (1f - d / range) * strength;
                look.AddRecoil(k, Random.Range(-k, k) * 0.6f);
            }
        }
    }
}
