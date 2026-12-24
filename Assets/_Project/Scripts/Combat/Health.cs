using System;
using UnityEngine;

namespace ZombieWaves.Combat
{
    /// <summary>
    /// Shared health for players, zombies and test dummies.
    /// Raises Damaged / Died / Healed / Revived events that other scripts listen to
    /// (HUD, effects, points, downed state...). Holds no game rules of its own.
    /// </summary>
    public class Health : MonoBehaviour, IDamageable
    {
        [SerializeField] private float maxHealth = 100f;
        [SerializeField] private bool invulnerable;

        public float Max => maxHealth;
        public float Current { get; private set; }
        public float Normalized => maxHealth > 0f ? Current / maxHealth : 0f;
        public bool IsDead { get; private set; }
        public bool CanTakeDamage => !IsDead && !invulnerable && isActiveAndEnabled;
        public float LastDamageTime { get; private set; } = -999f;

        /// <summary>(info, health left)</summary>
        public event Action<DamageInfo, float> Damaged;
        public event Action<DamageInfo> Died;
        public event Action<float> Healed;
        public event Action Revived;

        /// <summary>Lets the owner change a hit before it lands (Instant Kill power-up on zombies).</summary>
        public Func<DamageInfo, DamageInfo> IncomingDamageFilter;

        /// <summary>
        /// Online: set on things another PC decides about (zombies on the guest's PC, the other player's body).
        /// Gets the hit instead of this Health; returns true when it has been passed on.
        /// </summary>
        public Func<DamageInfo, bool> Forward;

        /// <summary>Online: shows the values the owner's PC sent (no events).</summary>
        public void RemoteSet(float current, float max, bool dead)
        {
            maxHealth = Mathf.Max(1f, max);
            Current = Mathf.Clamp(current, 0f, maxHealth);
            IsDead = dead;
        }

        private void Awake() => Current = maxHealth;

        public void SetMax(float value, bool refill)
        {
            maxHealth = Mathf.Max(1f, value);
            if (refill) Current = maxHealth; else Current = Mathf.Min(Current, maxHealth);
        }

        public void TakeDamage(DamageInfo info)
        {
            if (!CanTakeDamage || info.Amount <= 0f) return;
            if (Forward != null && Forward(info)) return;
            if (IncomingDamageFilter != null) info = IncomingDamageFilter(info);
            Current = Mathf.Max(0f, Current - info.Amount);
            LastDamageTime = Time.time;
            Damaged?.Invoke(info, Current);
            if (Current <= 0f)
            {
                IsDead = true;
                Died?.Invoke(info);
            }
        }

        public void Heal(float amount)
        {
            if (IsDead || amount <= 0f || Current >= maxHealth) return;
            Current = Mathf.Min(maxHealth, Current + amount);
            Healed?.Invoke(Current);
        }

        /// <summary>Brings a dead/downed owner back with full (or given) health.</summary>
        public void Revive(float healthFraction = 1f)
        {
            IsDead = false;
            Current = Mathf.Clamp01(healthFraction) * maxHealth;
            Revived?.Invoke();
        }

        public void Kill(GameObject source = null)
        {
            if (IsDead) return;
            TakeDamage(new DamageInfo(Current + 1f, transform.position, Vector3.zero, source) );
        }
    }
}
