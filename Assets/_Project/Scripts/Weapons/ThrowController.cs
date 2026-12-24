using System;
using UnityEngine;
using ZombieWaves.Input;
using ZombieWaves.Player;

namespace ZombieWaves.Weapons
{
    /// <summary>
    /// Throwing grenades: G (right bumper) throws your lethal, T (D-pad up) a flashbang.
    /// Tap to throw straight away. Keep the button held and the arm stays drawn back with the grenade
    /// ready (ThrowTrajectory shows where it will land); let go to throw. While holding a frag,
    /// reload (R) pulls the pin: it now goes off cookFuse (5) seconds later, in your hand or not.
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
        public float ThrowProgress => IsThrowing ? Mathf.Clamp01(clock / Duration) : 0f;
        /// <summary>Button held: the arm waits drawn back with the grenade ready.</summary>
        public bool IsHolding { get; private set; }
        /// <summary>The pin is out on a frag still in the hand.</summary>
        public bool Cooking => IsThrowing && !released && cooking;
        /// <summary>Seconds until a cooked grenade goes off (in the hand or after it's thrown).</summary>
        public float CookTimeLeft => cooking ? Mathf.Max(0f, cookEndsAt - Time.time) : 0f;
        /// <summary>The grenade in your hand can be cooked right now (a frag, pin still in).</summary>
        public bool CanCookNow => IsThrowing && !released && !cooking && ThrowablesConfig.CanCook(ThrowingKind);
        public int CookCount { get; private set; }
        /// <summary>Held a cooked grenade too long: it went off in the hand.</summary>
        public int CookedInHandCount { get; private set; }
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

        private float clock;            // seconds into the throw (stops while holding)
        private bool released, fromLethalButton, cooking;
        private float cookEndsAt;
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
                if (input.LethalPressed && inventory != null) { if (TryBegin(inventory.LethalKind)) fromLethalButton = true; }
                else if (input.TacticalPressed) { if (TryBegin(ThrowableKind.Flashbang)) fromLethalButton = false; }
                if (!IsThrowing) return;
                // the press frame: the button is down (a test may only send the press)
                IsHolding = false;
                return;
            }

            float hold = Config != null ? Mathf.Min(Config.holdTime, Config.releaseTime) : 0.2f;
            float releaseAt = Config != null ? Config.releaseTime : 0.34f;
            if (!released)
            {
                // pull the pin
                if (input.ReloadPressed && CanCookNow) Cook();
                // held it too long: it goes off in your hand
                if (cooking && Time.time >= cookEndsAt) { CookedInHandCount++; Release(drop: true); Stop(); return; }

                bool held = fromLethalButton ? input.LethalHeld : input.TacticalHeld;
                if (clock < hold)
                {
                    clock = Mathf.Min(clock + dt, held ? hold : clock + dt);
                    IsHolding = held && clock >= hold;
                }
                else if (held) IsHolding = true;            // waiting, arm drawn back
                else { IsHolding = false; clock += dt; }   // let go: throw
                if (clock >= releaseAt) Release();
                return;
            }
            clock += dt;
            if (clock >= Duration) Stop();
        }

        /// <summary>Pulls the pin on the frag in your hand (also used by tests).</summary>
        public bool Cook()
        {
            if (!CanCookNow || Config == null) return false;
            cooking = true;
            cookEndsAt = Time.time + Config.cookFuse;
            CookCount++;
            return true;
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
            cooking = false;
            IsHolding = false;
            clock = 0f;
            ThrowCount++;
            if (weapons != null) weapons.SetThrowBusy(true);
            Started?.Invoke(kind);
            return true;
        }

        /// <summary>Online: the other player's throw, for their body's animation (their PC throws the grenade).</summary>
        public void RemoteThrow(bool on, bool inHand, bool holding, ThrowableKind kind)
        {
            bool begin = on && !IsThrowing;
            IsThrowing = on;
            released = !inHand;
            IsHolding = on && holding;
            ThrowingKind = kind;
            if (begin) Started?.Invoke(kind);
        }

        private void Stop()
        {
            // Downed with the pin out: the grenade drops at your feet (COD does the same).
            if (IsThrowing && !released) Release(drop: true);
            IsThrowing = false;
            IsHolding = false;
            if (weapons != null) weapons.SetThrowBusy(false);
        }

        /// <summary>Where the grenade would leave the hand and how fast, if it were thrown now (also drives the aim arc).</summary>
        public void GetRelease(bool drop, out Vector3 start, out Vector3 velocity, out Vector3 forward)
        {
            Vector3 origin, fwd;
            if (weapons != null) weapons.GetShotRay(50f, out origin, out fwd);
            else { origin = transform.position + Vector3.up * 1.6f; fwd = transform.forward; }
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
            if (right.sqrMagnitude < 0.5f) right = transform.right;

            // Thrown from the left hand, a little ahead of the eyes, aimed slightly up so it carries.
            start = origin + fwd * 0.45f - right * 0.18f - Vector3.up * 0.08f;
            if (Physics.Linecast(origin, start, out var block, ThrowableProjectile.EnvironmentMask, QueryTriggerInteraction.Ignore))
                start = block.point - fwd * 0.12f; // up against a wall: let go just in front of it
            Vector3 dir = Quaternion.AngleAxis(-(Config != null ? Config.throwLift : 9f), right) * fwd;
            velocity = drop ? Vector3.zero : dir * (Config != null ? Config.throwSpeed : 15f);
            if (motor != null) velocity += motor.Velocity * 0.6f;
            forward = fwd;
        }

        private void Release(bool drop = false)
        {
            released = true;
            IsHolding = false;
            var prefab = Config.PrefabFor(ThrowingKind);
            if (prefab == null) return;

            GetRelease(drop, out Vector3 start, out Vector3 velocity, out Vector3 fwd);
            var p = Instantiate(prefab, start, Quaternion.LookRotation(fwd));
            // a cooked frag keeps counting down from when the pin came out
            p.Launch(ThrowingKind, Config, transform.root.gameObject, velocity, cooking ? Mathf.Max(0f, cookEndsAt - Time.time) : -1f);
            LastThrown = p;
            LastThrowWasCooked = cooking;
            cooking = false;
            Released?.Invoke(p);
        }

        public bool LastThrowWasCooked { get; private set; }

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
