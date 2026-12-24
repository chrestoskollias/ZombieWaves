using UnityEngine;
using ZombieWaves.Combat;
using ZombieWaves.Weapons;

namespace ZombieWaves.Zombies
{
    /// <summary>
    /// A zombie on fire: flames on its body and damage every quarter second while it burns.
    /// Added the first time it catches fire; pooled zombies keep it and it switches itself off.
    /// Fire damage gives no points per tick (only the kill pays).
    /// </summary>
    public class ZombieBurn : MonoBehaviour
    {
        public const float TickInterval = 0.25f;

        public bool Burning => Time.time < burnUntil;
        public float BurnTimeLeft => Mathf.Max(0f, burnUntil - Time.time);
        public int Ticks { get; private set; }

        private Health health;
        private ThrowablesConfig config;
        private GameObject source;
        private float burnUntil, nextTick;
        private ParticleSystem flames;
        private Light glow;

        /// <summary>Sets this one alight (or keeps it burning) for at least this many more seconds.</summary>
        /// <param name="cosmetic">Online: flames only, the player who threw it does the damage on their own PC.</param>
        public static ZombieBurn Ignite(Health target, ThrowablesConfig cfg, GameObject source, float seconds, bool cosmetic = false)
        {
            if (target == null || target.IsDead || cfg == null) return null;
            var burn = target.GetComponent<ZombieBurn>();
            if (burn == null) burn = target.gameObject.AddComponent<ZombieBurn>();
            burn.Keep(cfg, source, seconds, cosmetic);
            return burn;
        }

        private void Awake() => health = GetComponent<Health>();

        private float damageUntil; // cosmetic flames never move this

        private void Keep(ThrowablesConfig cfg, GameObject by, float seconds, bool cosmetic)
        {
            config = cfg;
            if (!cosmetic) source = by;
            bool wasBurning = Time.time < damageUntil;
            burnUntil = Mathf.Max(burnUntil, Time.time + seconds);
            if (!cosmetic) damageUntil = Mathf.Max(damageUntil, Time.time + seconds);
            if (!wasBurning && !cosmetic) nextTick = Time.time + TickInterval;
            if (flames == null) CreateFlames();
            if (!flames.isEmitting) flames.Play();
            if (glow != null) glow.enabled = true;
        }

        private void CreateFlames()
        {
            var anim = GetComponentInChildren<Animator>();
            Transform at = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Spine) : null;
            float size = transform.lossyScale.y;
            if (at == null)
            {
                at = new GameObject("BurnPoint").transform;
                at.SetParent(transform, false);
                at.localPosition = Vector3.up * 1.0f;
            }
            flames = ThrowableFX.Flames(at, config, 0.35f * size, 0.6f * size, 34f, false);
            flames.transform.localPosition = Vector3.zero;
            glow = ThrowableFX.AddFlickerLight(flames.gameObject, new Color(1f, 0.55f, 0.2f), 2.2f, 4f);
        }

        private void Update()
        {
            if (flames == null) return;
            if (!Burning)
            {
                if (flames.isEmitting) flames.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                if (glow != null && glow.enabled) glow.enabled = false;
                return;
            }
            // Bodies keep burning for a moment after they die, but only the living take damage.
            if (health == null || health.IsDead || Time.time >= damageUntil || Time.time < nextTick) return;
            nextTick += TickInterval;
            float dps = config.fireZombieDps * ThrowablesConfig.RoundScale(ThrowableEffects.CurrentRound());
            Ticks++;
            health.TakeDamage(new DamageInfo(dps * TickInterval, transform.position + Vector3.up, Vector3.zero, source, ThrowablesConfig.FireWeaponId));
        }

        /// <summary>Back to the pool: put the fire out.</summary>
        private void OnDisable()
        {
            burnUntil = 0f;
            damageUntil = 0f;
            if (flames != null) flames.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (glow != null) glow.enabled = false;
        }
    }
}
