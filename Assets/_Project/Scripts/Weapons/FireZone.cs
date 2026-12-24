using System.Collections.Generic;
using UnityEngine;
using ZombieWaves.Combat;
using ZombieWaves.Player;
using ZombieWaves.Zombies;

namespace ZombieWaves.Weapons
{
    /// <summary>
    /// The patch of fire a molotov leaves on the floor. Zombies that walk through it catch fire
    /// (and keep burning a little after they leave); players standing in it get hurt.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public class FireZone : MonoBehaviour
    {
        public static readonly List<FireZone> Active = new List<FireZone>();

        public float Radius { get; private set; }
        public bool Burning => Time.time < endsAt;
        public float TimeLeft => Mathf.Max(0f, endsAt - Time.time);

        private ThrowablesConfig config;
        private GameObject thrower;
        private float endsAt, nextTick;
        private bool cosmetic;
        private ParticleSystem flames, smoke;
        private Light glow;
        private static readonly Collider[] Buffer = new Collider[1024];

        public static FireZone Create(Vector3 floorPoint, ThrowablesConfig cfg, GameObject thrower, bool cosmetic = false)
        {
            var go = new GameObject("~MolotovFire");
            go.transform.position = floorPoint;
            var zone = go.AddComponent<FireZone>();
            zone.config = cfg;
            zone.thrower = thrower;
            zone.cosmetic = cosmetic;
            zone.Radius = cfg.fireRadius;
            zone.endsAt = Time.time + cfg.fireDuration;
            zone.nextTick = Time.time; // the first tick happens straight away
            zone.flames = ThrowableFX.Flames(go.transform, cfg, cfg.fireRadius * 0.85f, 0.9f, 150f, true);
            zone.smoke = ThrowableFX.Smoke(go.transform, cfg, cfg.fireRadius * 0.6f);
            var lightGo = new GameObject("Light");
            lightGo.transform.SetParent(go.transform, false);
            lightGo.transform.localPosition = Vector3.up * 0.8f;
            zone.glow = ThrowableFX.AddFlickerLight(lightGo, new Color(1f, 0.5f, 0.15f), 4f, cfg.fireRadius * 3.5f);
            return zone;
        }

        private void OnEnable() => Active.Add(this);
        private void OnDisable() => Active.Remove(this);

        private void Update()
        {
            if (!Burning)
            {
                // flames die down, then the object goes
                if (flames != null && flames.isEmitting) { flames.Stop(true, ParticleSystemStopBehavior.StopEmitting); smoke.Stop(true, ParticleSystemStopBehavior.StopEmitting); }
                var flicker = glow != null ? glow.GetComponent<FlickerLight>() : null;
                if (flicker != null) flicker.Base = Mathf.MoveTowards(flicker.Base, 0f, Time.deltaTime * 3f);
                if (Time.time > endsAt + 2.5f) Destroy(gameObject);
                return;
            }
            if (Time.time < nextTick) return;
            nextTick += ZombieBurn.TickInterval;
            Tick();
        }

        /// <summary>True if a point on the ground (a zombie's or player's feet) is in the flames.</summary>
        public bool Contains(Vector3 feet)
        {
            Vector3 d = feet - transform.position;
            return d.y > -1f && d.y < 1.2f && new Vector2(d.x, d.z).sqrMagnitude <= Radius * Radius;
        }

        private void Tick()
        {
            // zombies (and anything else that can burn): set alight
            var seen = new HashSet<Health>();
            int n = Physics.OverlapSphereNonAlloc(transform.position + Vector3.up * 0.6f, Radius + 0.6f, Buffer, ~0, QueryTriggerInteraction.Collide);
            for (int i = 0; i < n; i++)
            {
                Hitbox.Resolve(Buffer[i], out Health h, out _);
                if (h == null || h.IsDead || !seen.Add(h) || h.GetComponent<PlayerHealth>() != null) continue;
                if (Contains(h.transform.position)) ZombieBurn.Ignite(h, config, thrower, config.burnAfter, cosmetic);
            }
            if (cosmetic) return; // online: the thrower's PC does the damage
            // players standing in it
            foreach (var ph in PlayerHealth.All)
            {
                if (ph == null || ph.State != PlayerHealth.LifeState.Alive || !Contains(ph.transform.position)) continue;
                ph.Health.TakeDamage(new DamageInfo(config.firePlayerDps * ZombieBurn.TickInterval, ph.transform.position + Vector3.up * 0.3f, Vector3.up, thrower, ThrowablesConfig.FireWeaponId));
            }
        }
    }
}
