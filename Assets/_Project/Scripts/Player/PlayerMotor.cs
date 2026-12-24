using UnityEngine;
using ZombieWaves.Input;

namespace ZombieWaves.Player
{
    /// <summary>
    /// Moves the player with a CharacterController: walk, sprint, crouch, prone, jump, gravity.
    /// It only reads a <see cref="PlayerInputFrame"/>, so later the same code can run
    /// on the host for a remote player's input.
    /// </summary>
    public enum Stance { Standing, Crouching, Prone }

    [RequireComponent(typeof(CharacterController))]
    public class PlayerMotor : MonoBehaviour
    {
        [Header("Speeds (m/s)")]
        [SerializeField] private float walkSpeed = 4.5f;
        [SerializeField] private float sprintSpeed = 7.0f;
        [SerializeField] private float crouchSpeed = 2.2f;
        [SerializeField] private float proneSpeed = 0.9f;
        [SerializeField] private float downedSpeed = 0.9f;
        [Tooltip("Speed multiplier while aiming down sights.")]
        [SerializeField] private float adsSpeedMultiplier = 0.6f;
        [SerializeField] private float groundAcceleration = 14f;
        [SerializeField] private float airAcceleration = 3f;

        [Header("Jump and gravity")]
        [SerializeField] private float jumpHeight = 1.0f;
        [SerializeField] private float gravity = -20f;

        [Header("Height")]
        [SerializeField] private float standHeight = 1.8f;
        [SerializeField] private float crouchHeight = 1.1f;
        [SerializeField] private float proneHeight = 0.7f;
        [SerializeField] private float downedHeight = 0.7f;
        [SerializeField] private float standEyeHeight = 1.65f;
        [SerializeField] private float crouchEyeHeight = 0.95f;
        [SerializeField] private float proneEyeHeight = 0.3f;
        [SerializeField] private float downedEyeHeight = 0.5f;
        [SerializeField] private float heightChangeSpeed = 8f;

        [Header("Prone")]
        [Tooltip("Seconds to drop from standing or crouching to prone. No moving or shooting meanwhile.")]
        [SerializeField] private float goProneTime = 0.9f;
        [Tooltip("Seconds to get up from prone.")]
        [SerializeField] private float getUpTime = 1.0f;
        [Tooltip("Holding crouch this long drops to prone (like pressing the prone key).")]
        [SerializeField] private float holdCrouchToProneTime = 0.4f;
        [SerializeField] private Transform cameraPivot;

        private CharacterController controller;
        private Vector3 horizontalVelocity;
        private float verticalVelocity;
        private float currentHeight;

        // stance change (dropping prone / getting up) eases the camera and capsule
        private float transitionStart, transitionDuration;
        private float heightFrom, eyeFrom;
        private float crouchHoldTimer;
        private bool crouchHoldUsed;

        public bool IsGrounded { get; private set; }
        public Stance Stance { get; private set; } = Stance.Standing;
        public bool IsCrouching => Stance == Stance.Crouching;
        public bool IsProne => Stance == Stance.Prone;
        /// <summary>True while dropping to prone or getting up from it.</summary>
        public bool IsChangingStance => transitionDuration > 0f && Time.time < transitionStart + transitionDuration;
        /// <summary>0..1 through the current stance change (1 when none).</summary>
        /// <summary>Seconds left in the current stance change (0 when none).</summary>
        public float StanceChangeRemaining => IsChangingStance ? transitionStart + transitionDuration - Time.time : 0f;
        public float GoProneTime => goProneTime;
        public float GetUpTime => getUpTime;
        public float ProneSpeed => proneSpeed;
        public float StanceChangeProgress => transitionDuration > 0f ? Mathf.Clamp01((Time.time - transitionStart) / transitionDuration) : 1f;
        /// <summary>Raised when the stance changes (old, new). The body animator listens to this.</summary>
        public event System.Action<Stance, Stance> StanceChanged;
        public bool IsSprinting { get; private set; }
        public bool IsMoving => horizontalVelocity.sqrMagnitude > 0.25f;
        public Vector3 Velocity => horizontalVelocity + Vector3.up * verticalVelocity;
        public float HorizontalSpeed => horizontalVelocity.magnitude;

        /// <summary>Set by the weapon (heavier guns are slower). 1 = normal.</summary>
        public float WeaponSpeedMultiplier { get; set; } = 1f;
        /// <summary>Set each frame by PlayerController.</summary>
        public bool AimingDownSights { get; set; }
        /// <summary>Downed players crawl and cannot jump or sprint.</summary>
        public bool Downed { get; set; }
        /// <summary>Kneeling over a downed teammate: no moving, jumping or stance changes; eyes at crouch height.</summary>
        public bool Reviving { get; set; }
        /// <summary>A downed player being revived stays put until the revive finishes or stops.</summary>
        public bool HeldStill { get; set; }

        private void Awake()
        {
            controller = GetComponent<CharacterController>();
            currentHeight = standHeight;
            ApplyHeight(standHeight, standEyeHeight);
        }

        public void Tick(in PlayerInputFrame input, float dt)
        {
            IsGrounded = controller.isGrounded;

            // --- stance: crouch toggle, prone toggle, hold crouch for prone (getting up needs headroom)
            if (Reviving && !Downed)
            {
                crouchHoldTimer = 0f; crouchHoldUsed = false;
            }
            else if (Downed)
            {
                if (Stance != Stance.Standing) SetStance(Stance.Standing, 0f);
                crouchHoldTimer = 0f; crouchHoldUsed = false;
            }
            else
            {
                bool consumedJump = false;
                if (!IsChangingStance)
                {
                    if (input.PronePressed)
                    {
                        if (IsProne) TryRise(Stance.Standing); else GoProne();
                    }
                    else if (input.CrouchPressed)
                    {
                        if (IsProne) TryRise(Stance.Crouching);
                        else if (IsCrouching) { if (HasHeadroom(standHeight)) SetStance(Stance.Standing, 0f); }
                        else SetStance(Stance.Crouching, 0f);
                    }
                    else if (input.JumpPressed && IsProne)
                    {
                        TryRise(Stance.Standing);
                        consumedJump = true;
                    }
                }
                else if (input.JumpPressed) consumedJump = true;

                // holding crouch drops to prone
                if (input.CrouchHeld)
                {
                    crouchHoldTimer += dt;
                    if (!crouchHoldUsed && crouchHoldTimer >= holdCrouchToProneTime && !IsProne && !IsChangingStance)
                    {
                        GoProne();
                        crouchHoldUsed = true;
                    }
                }
                else { crouchHoldTimer = 0f; crouchHoldUsed = false; }

                if (consumedJump) jumpBlockedThisFrame = true;
            }

            // --- sprint: forward only, not while crouched / prone / aiming / downed
            bool wantsSprint = input.SprintHeld && input.Move.y > 0.1f && !AimingDownSights && !Downed && !Reviving;
            if (wantsSprint && !IsChangingStance)
            {
                if (IsCrouching && HasHeadroom(standHeight)) SetStance(Stance.Standing, 0f);
                else if (IsProne) TryRise(Stance.Standing);
            }
            IsSprinting = wantsSprint && Stance == Stance.Standing && IsGrounded && !IsChangingStance;

            float speed = Downed ? downedSpeed
                        : IsProne ? proneSpeed
                        : IsCrouching ? crouchSpeed
                        : IsSprinting ? sprintSpeed
                        : walkSpeed;
            if (AimingDownSights) speed *= adsSpeedMultiplier;
            speed *= WeaponSpeedMultiplier;
            if (IsChangingStance) speed = 0f; // the body is busy going down or getting up
            if ((Reviving && !Downed) || HeldStill) speed = 0f; // kneeling over a teammate / being revived

            // --- horizontal movement relative to where the body faces
            Vector3 wish = transform.right * input.Move.x + transform.forward * input.Move.y;
            Vector3 target = wish * speed;
            float accel = IsGrounded ? groundAcceleration : airAcceleration;
            horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, target, accel * speed * dt + 0.001f);

            // --- jump and gravity
            if (IsGrounded && verticalVelocity < 0f) verticalVelocity = -2f; // keeps us stuck to slopes/stairs
            if (input.JumpPressed && !jumpBlockedThisFrame && IsGrounded && Stance == Stance.Standing && !IsChangingStance && !Downed && !Reviving)
                verticalVelocity = Mathf.Sqrt(2f * jumpHeight * -gravity);
            jumpBlockedThisFrame = false;
            verticalVelocity += gravity * dt;

            CollisionFlags flags = controller.Move((horizontalVelocity + Vector3.up * verticalVelocity) * dt);
            if ((flags & CollisionFlags.Above) != 0 && verticalVelocity > 0f) verticalVelocity = 0f;
            IsGrounded = controller.isGrounded;

            EaseHeight(dt);
        }

        /// <summary>
        /// Online: the other player's body. Their PC moves them; this only follows, so the stance, capsule,
        /// eye height and walk animation match.
        /// </summary>
        public void RemoteTick(Vector3 velocity, Stance stance, bool sprinting, bool downed, bool reviving, float dt)
        {
            horizontalVelocity = new Vector3(velocity.x, 0f, velocity.z);
            verticalVelocity = velocity.y;
            IsSprinting = sprinting;
            Downed = downed;
            Reviving = reviving;
            if (stance != Stance)
                SetStance(stance, downed ? 0f : stance == Stance.Prone ? goProneTime : Stance == Stance.Prone ? getUpTime : 0f);
            EaseHeight(dt);
        }

        private void EaseHeight(float dt)
        {
            // --- height change: eased over the prone transition, quick for crouch
            float targetHeight = Downed ? downedHeight : HeightFor(Stance);
            float targetEye = Downed ? downedEyeHeight : Reviving ? Mathf.Min(crouchEyeHeight, EyeFor(Stance)) : EyeFor(Stance);
            float eye;
            if (IsChangingStance)
            {
                float t = Mathf.SmoothStep(0f, 1f, StanceChangeProgress);
                currentHeight = Mathf.Lerp(heightFrom, targetHeight, t);
                eye = Mathf.Lerp(eyeFrom, targetEye, t);
            }
            else
            {
                currentHeight = Mathf.MoveTowards(currentHeight, targetHeight, heightChangeSpeed * dt);
                eye = cameraPivot != null
                    ? Mathf.Lerp(cameraPivot.localPosition.y, targetEye, 1f - Mathf.Exp(-heightChangeSpeed * dt))
                    : targetEye;
            }
            ApplyHeight(currentHeight, eye);
        }

        /// <summary>Instantly moves the player (spawning, respawning).</summary>
        public void Teleport(Vector3 position, Quaternion rotation)
        {
            controller.enabled = false;
            transform.SetPositionAndRotation(position, rotation);
            controller.enabled = true;
            horizontalVelocity = Vector3.zero;
            verticalVelocity = 0f;
        }

        /// <summary>
        /// Manning a mounted gun: the gun puts the player behind it every frame. The capsule is switched off meanwhile
        /// so it never snags on the emplacement; Teleport switches it back on when the player lets go.
        /// </summary>
        public void PlaceMounted(Vector3 position, Quaternion rotation)
        {
            if (controller.enabled) controller.enabled = false;
            transform.SetPositionAndRotation(position, rotation);
            horizontalVelocity = Vector3.zero;
            verticalVelocity = 0f;
            IsSprinting = false;
        }

        private bool jumpBlockedThisFrame;

        private float HeightFor(Stance s) => s == Stance.Prone ? proneHeight : s == Stance.Crouching ? crouchHeight : standHeight;
        private float EyeFor(Stance s) => s == Stance.Prone ? proneEyeHeight : s == Stance.Crouching ? crouchEyeHeight : standEyeHeight;

        private void GoProne()
        {
            if (!IsGrounded || IsProne) return;
            SetStance(Stance.Prone, goProneTime);
        }

        /// <summary>Get up from prone to the wanted stance, or to crouch if there is no room to stand.</summary>
        private void TryRise(Stance target)
        {
            if (HasHeadroom(HeightFor(target))) SetStance(target, getUpTime);
            else if (target == Stance.Standing && HasHeadroom(crouchHeight)) SetStance(Stance.Crouching, getUpTime);
        }

        private void SetStance(Stance next, float duration)
        {
            if (next == Stance) return;
            var previous = Stance;
            Stance = next;
            transitionStart = Time.time;
            transitionDuration = duration;
            heightFrom = currentHeight;
            eyeFrom = cameraPivot != null ? cameraPivot.localPosition.y : EyeFor(previous);
            StanceChanged?.Invoke(previous, next);
        }

        private bool HasHeadroom(float height)
        {
            float radius = controller.radius * 0.95f;
            Vector3 bottom = transform.position + Vector3.up * (currentHeight - radius);
            float distance = height - currentHeight + 0.05f;
            if (distance <= 0f) return true;
            int rag = LayerMask.NameToLayer("Ragdoll");
            int mask = ~((1 << gameObject.layer) | (rag >= 0 ? 1 << rag : 0)); // corpses don't stop you standing up
            return !Physics.SphereCast(bottom, radius, Vector3.up, out _, distance, mask, QueryTriggerInteraction.Ignore);
        }

        private void ApplyHeight(float height, float eye)
        {
            controller.height = height;
            controller.center = new Vector3(0f, height * 0.5f, 0f);
            if (cameraPivot != null)
            {
                var p = cameraPivot.localPosition;
                p.y = eye;
                cameraPivot.localPosition = p;
            }
        }
    }
}
