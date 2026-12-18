using System;
using UnityEngine;
using ZombieWaves.Combat;
using ZombieWaves.Weapons;

namespace ZombieWaves.Player
{
    /// <summary>
    /// Player-specific health rules on top of the shared Health component:
    /// health regenerates after a short break, reaching 0 puts you in the
    /// downed state (crawl, pistol only, bleed-out timer) instead of dying.
    /// A teammate revive arrives with co-op; for now Revive() is public.
    /// </summary>
    [RequireComponent(typeof(Health))]
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public class PlayerHealth : MonoBehaviour
    {
        /// <summary>Every active player in the game (zombies pick their target from this).</summary>
        public static readonly System.Collections.Generic.List<PlayerHealth> All = new System.Collections.Generic.List<PlayerHealth>();

        public enum LifeState { Alive, Downed, Dead }

        [SerializeField] private float regenDelay = 4f;
        [SerializeField] private float regenPerSecond = 60f;
        [SerializeField] private float bleedOutTime = 30f;

        private Health health;
        private PlayerMotor motor;
        private WeaponController weapons;
        private float bleedOutAt;

        public LifeState State { get; private set; } = LifeState.Alive;
        public bool IsDowned => State == LifeState.Downed;
        /// <summary>Standing and able to fight: the only players zombies go after.</summary>
        public bool IsAliveAndStanding => State == LifeState.Alive && isActiveAndEnabled;
        public Health Health => health;
        public float BleedOutRemaining => IsDowned ? Mathf.Max(0f, bleedOutAt - Time.time) : 0f;
        public float BleedOutTime => bleedOutTime;

        public event Action Downed;
        public event Action Revived;
        public event Action BledOut;

        private void Awake()
        {
            health = GetComponent<Health>();
            motor = GetComponent<PlayerMotor>();
            weapons = GetComponent<WeaponController>();
        }

        private void OnEnable()
        {
            health.Died += OnHealthDepleted;
            if (!All.Contains(this)) All.Add(this);
        }

        private void OnDisable()
        {
            health.Died -= OnHealthDepleted;
            All.Remove(this);
        }

        private void OnHealthDepleted(DamageInfo info)
        {
            if (State != LifeState.Alive) return;
            State = LifeState.Downed;
            bleedOutAt = Time.time + bleedOutTime;
            if (motor != null) motor.Downed = true;
            if (weapons != null) weapons.EnterLastStand();
            Downed?.Invoke();
        }

        private void Update()
        {
            switch (State)
            {
                case LifeState.Alive:
                    if (health.Current < health.Max && Time.time - health.LastDamageTime >= regenDelay)
                        health.Heal(regenPerSecond * Time.deltaTime);
                    break;
                case LifeState.Downed:
                    if (Time.time >= bleedOutAt)
                    {
                        State = LifeState.Dead;
                        BledOut?.Invoke();
                    }
                    break;
            }
        }

        /// <summary>Back on your feet (teammate revive, or debug).</summary>
        public void Revive()
        {
            if (State == LifeState.Alive) return;
            State = LifeState.Alive;
            health.Revive(1f);
            if (motor != null) motor.Downed = false;
            if (weapons != null) weapons.ExitLastStand();
            Revived?.Invoke();
        }
    }
}
