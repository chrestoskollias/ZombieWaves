using System;
using UnityEngine;
using ZombieWaves.Input;
using ZombieWaves.Player;

namespace ZombieWaves.Weapons
{
    /// <summary>
    /// Throwing grenades: G (right bumper) throws your lethal, T (D-pad up) a flashbang.
    /// The gun is lowered for the throw like the knife, the grenade leaves the hand part-way
    /// through, and no shooting happens until the throw is over. Gameplay only: the first-person
    /// hands (WeaponViewmodel) and the body animation (PlayerBodyAnimator) listen to its events.
    /// Also holds the player's flashbang blindness, which the HUD draws.
    /// </summary>
    public class ThrowController : MonoBehaviour, IPlayerTickable
    {
        [SerializeField] private ThrowableInventory inventory;
        [SerializeField] private WeaponController weapons;
        [SerializeField] private MeleeController melee;
        [SerializeField] private PlayerMotor motor;
        [SerializeField] private PlayerHealth health;

        public int TickOrder => 8; // before the knife and the gun, so both see a throw the same frame

        public bool IsThrowing { get; private set; }
        public ThrowableKind ThrowingKind { get; private set; }
        /// <summary>0..1 through the current throw.</summary>
        public float ThrowProgress => IsThrowing ? Mathf.Clamp01((Time.time - startTime) / Duration) : 0f;
        public float Duration => Config != null ? Config.throwDuration : 0.8f;
        public float ReleaseFraction => Config != null ? Config.releaseTime / Config.throwDuration : 0.42f;
        /// <summary>True between pressing the button and letting go (the grenade is in the hand).</summary>
        public bool HoldingThrowable => IsThrowing && !released;
        public ThrowableInventory Inventory => inventory;
        public ThrowablesConfig Config => inventory != null ? inventory.Config : null;
        public int ThrowCount { get; private set; }
        /// <summary>Why the last throw didn't start (for tests and debugging).</summary>
        public string LastRefusal { get; private set; }
        public ThrowableProjectile LastThrown { get; private set; }

        /// <summary>How white the screen is from a flashbang right now (0..1).</summary>
        // Fully white for the first 40% of the time, then fades back.
        public float BlindAmount => blindUntil <= Time.time ? 0f : blindPeak * Mathf.Clamp01((blindUntil - Time.time) / Mathf.Max(0.01f, blindLength * 0.6f));
        public float BlindTimeLeft => Mathf.Max(0f, blindUntil - Time.time);

        /// <summary>A throw started (animations).</summary>
        public event Action<ThrowableKind> Started;
        /// <summary>The grenade left the hand.</summary>
        public event Action<ThrowableProjectile> Released;

        private float startTime;
        private bool released;
        private float blindUntil, blindPeak, blindLength;

        private void Awake()
        {
            if (inventory == null) inventory = GetComponent<ThrowableInventory>();
            if (weapons == null) weapons = GetComponent<WeaponController>();
            if (melee == null) melee = GetComponent<MeleeController>();
            if (motor == null) motor = GetComponent<PlayerMotor>();
            if (health == null) health = GetComponent<PlayerHealth>();
        }

        public void Tick(PlayerController player, in PlayerInputFrame input, float dt)
        {
            bool down = health != null && health.State != PlayerHealth.LifeState.Alive;
            if (down) { if (IsThrowing) Stop(); return; }

            if (!IsThrowing)
            {
                if (input.LethalPressed && inventory != null) TryBegin(inventory.LethalKind);
                else if (input.TacticalPressed) TryBegin(ThrowableKind.Flashbang);
            }
            if (!IsThrowing) return;

            float t = Time.time - startTime;
            if (!released && t >= (Config != null ? Config.releaseTime : 0.34f)) Release();
            if (t >= Duration) Stop();
        }

        /// <summary>Starts a throw if you have one of that kind and your hands are free.</summary>
        public bool TryBegin(ThrowableKind kind)
        {
            LastRefusal = null;
            if (IsThrowing || inventory == null || Config == null) { LastRefusal = "busy or not set up"; return false; }
            if (inventory.CountOf(kind) <= 0) { LastRefusal = "none left"; return false; }
            if (melee != null && melee.IsAttacking) { LastRefusal = "knifing"; return false; }
            if (weapons != null && (weapons.IsSwitching || weapons.ReviveBusy)) { LastRefusal = weapons.IsSwitching ? "switching guns" : "reviving"; return false; }
            if (motor != null && motor.IsChangingStance) { LastRefusal = "changing stance"; return false; }
            if (!inventory.TryTake(kind)) { LastRefusal = "none left"; return false; }

            IsThrowing = true;
            ThrowingKind = kind;
            released = false;
            startTime = Time.time;
            ThrowCount++;
            if (weapons != null) weapons.SetThrowBusy(true);
            Started?.Invoke(kind);
            return true;
        }

        private void Stop()
        {
            // Downed with the pin out: the grenade drops at your feet (COD does the same).
            if (IsThrowing && !released) Release(drop: true);
            IsThrowing = false;
            if (weapons != null) weapons.SetThrowBusy(false);
        }

        private void Release(bool drop = false)
        {
            released = true;
            var prefab = Config.PrefabFor(ThrowingKind);
            if (prefab == null) return;

            Vector3 origin, fwd;
            if (weapons != null) weapons.GetShotRay(50f, out origin, out fwd);
            else { origin = transform.position + Vector3.up * 1.6f; fwd = transform.forward; }
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
            if (right.sqrMagnitude < 0.5f) right = transform.right;

            // Thrown from the left hand, a little ahead of the eyes, aimed slightly up so it carries.
            Vector3 start = origin + fwd * 0.45f - right * 0.18f - Vector3.up * 0.08f;
            if (Physics.Linecast(origin, start, out var block, ThrowableProjectile.EnvironmentMask, QueryTriggerInteraction.Ignore))
                start = block.point - fwd * 0.12f; // up against a wall: let go just in front of it
            Vector3 dir = Quaternion.AngleAxis(-Config.throwLift, right) * fwd;
            Vector3 velocity = drop ? Vector3.zero : dir * Config.throwSpeed;
            if (motor != null) velocity += motor.Velocity * 0.6f;

            var p = Instantiate(prefab, start, Quaternion.LookRotation(fwd));
            p.Launch(ThrowingKind, Config, transform.root.gameObject, velocity);
            LastThrown = p;
            Released?.Invoke(p);
        }

        /// <summary>A flashbang went off in view: the screen whites out, then fades back.</summary>
        public void Blind(float amount, float seconds)
        {
            amount = Mathf.Clamp01(amount);
            if (amount <= 0.01f || seconds <= 0f) return;
            if (amount < BlindAmount) return; // already more blinded than this
            blindPeak = amount;
            blindLength = seconds;
            blindUntil = Time.time + seconds;
        }
    }
}
