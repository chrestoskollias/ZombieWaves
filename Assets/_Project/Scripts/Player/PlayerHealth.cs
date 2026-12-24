using System;
using UnityEngine;
using ZombieWaves.Combat;
using ZombieWaves.Weapons;

namespace ZombieWaves.Player
{
    /// <summary>
    /// Player-specific health rules on top of the shared Health component:
    /// health regenerates after a short break, reaching 0 puts you in the
    /// downed state (crawl, pistol only, bleed-out bar) instead of dying.
    /// A teammate holding F revives you (ReviveTarget); the bar pauses while they do.
    /// If it runs out you are dead and spectate until someone buys a revive (ReviveMachine).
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
        [Tooltip("Used when no RoundManager sets the time (it shortens every round).")]
        [SerializeField] private float bleedOutTime = 30f;

        /// <summary>Set by the RoundManager: bleed-out seconds for the current round.</summary>
        public static Func<float> BleedOutTimeProvider;

        private Health health;
        private PlayerMotor motor;
        private WeaponController weapons;
        private float bleedTotal = 30f;
        private float bleedLeft;
        private float beingRevivedUntil;

        public LifeState State { get; private set; } = LifeState.Alive;
        public bool IsDowned => State == LifeState.Downed;
        /// <summary>Standing and able to fight: the only players zombies go after.</summary>
        public bool IsAliveAndStanding => State == LifeState.Alive && isActiveAndEnabled;
        public Health Health => health;
        public bool IsDead => State == LifeState.Dead;
        public float BleedOutRemaining => IsDowned ? Mathf.Max(0f, bleedLeft) : 0f;
        /// <summary>Length of the current (or next) bleed-out, in seconds.</summary>
        public float BleedOutTime => IsDowned ? bleedTotal : CurrentBleedOutTime();
        /// <summary>1 = just went down, 0 = bled out. This is the bar shown while downed.</summary>
        public float BleedOutFraction => IsDowned ? Mathf.Clamp01(bleedLeft / Mathf.Max(0.01f, bleedTotal)) : 0f;
        /// <summary>True while a teammate is reviving you (the bar is paused).</summary>
        public bool BeingRevived => IsDowned && Time.time < beingRevivedUntil;

        /// <summary>Online: the other player's body. Their PC decides their health; this copy shows it.</summary>
        public bool Remote { get; private set; }
        /// <summary>Someone here revived the other player: passed on to their PC.</summary>
        public Action ForwardRevive;

        public void MakeRemote() => Remote = true;

        public void RemoteState(LifeState state, float left, float total, bool beingRevived)
        {
            bleedLeft = left;
            bleedTotal = Mathf.Max(1f, total);
            if (beingRevived) beingRevivedUntil = Time.time + 0.5f;
            if (state == State) return;
            var before = State;
            State = state;
            if (state == LifeState.Alive) { beingRevivedUntil = 0f; Revived?.Invoke(); return; }
            if (before == LifeState.Alive) Downed?.Invoke();
            if (state == LifeState.Dead) BledOut?.Invoke();
        }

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
            if (Remote || State != LifeState.Alive) return;
            State = LifeState.Downed;
            bleedTotal = CurrentBleedOutTime();
            bleedLeft = bleedTotal;
            if (motor != null) motor.Downed = true;
            if (weapons != null) weapons.EnterLastStand();
            Downed?.Invoke();
        }

        private void Update()
        {
            if (Remote)
            {
                if (State == LifeState.Downed && !BeingRevived) bleedLeft = Mathf.Max(0f, bleedLeft - Time.deltaTime);
                return;
            }
            switch (State)
            {
                case LifeState.Alive:
                    if (health.Current < health.Max && Time.time - health.LastDamageTime >= regenDelay)
                        health.Heal(regenPerSecond * Time.deltaTime);
                    break;
                case LifeState.Downed:
                    if (motor != null) motor.HeldStill = BeingRevived;
                    if (!BeingRevived) bleedLeft -= Time.deltaTime;
                    if (bleedLeft <= 0f) BleedOutNow();
                    break;
            }
        }

        /// <summary>True when this health belongs to a player: weapons never hurt teammates.</summary>
        public static bool Is(Health h) => h != null && h.GetComponent<PlayerHealth>() != null;

        private float CurrentBleedOutTime() => Mathf.Max(1f, BleedOutTimeProvider != null ? BleedOutTimeProvider() : bleedOutTime);

        /// <summary>Called every frame by a teammate's revive: holds the bleed-out bar.</summary>
        public void HoldBleedOut() => beingRevivedUntil = Time.time + 0.15f;

        /// <summary>The bar ran out: dead, spectating until a teammate buys a revive.</summary>
        public void BleedOutNow()
        {
            if (State != LifeState.Downed) return;
            bleedLeft = 0f;
            State = LifeState.Dead;
            if (motor != null) motor.HeldStill = false;
            BledOut?.Invoke();
        }

        /// <summary>Back on your feet (teammate revive, revive machine, new game, or debug).</summary>
        public void Revive()
        {
            if (State == LifeState.Alive) return;
            if (Remote) { ForwardRevive?.Invoke(); return; }
            State = LifeState.Alive;
            health.Revive(1f);
            beingRevivedUntil = 0f;
            if (motor != null) { motor.Downed = false; motor.HeldStill = false; }
            if (weapons != null) weapons.ExitLastStand();
            Revived?.Invoke();
        }
    }
}
