using UnityEngine;
using ZombieWaves.Input;

namespace ZombieWaves.Player
{
    /// <summary>
    /// Moves the player with a CharacterController: walk, sprint, crouch, jump, gravity.
    /// It only reads a <see cref="PlayerInputFrame"/>, so later the same code can run
    /// on the host for a remote player's input.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class PlayerMotor : MonoBehaviour
    {
        [Header("Speeds (m/s)")]
        [SerializeField] private float walkSpeed = 4.5f;
        [SerializeField] private float sprintSpeed = 7.0f;
        [SerializeField] private float crouchSpeed = 2.2f;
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
        [SerializeField] private float downedHeight = 0.7f;
        [SerializeField] private float standEyeHeight = 1.65f;
        [SerializeField] private float crouchEyeHeight = 0.95f;
        [SerializeField] private float downedEyeHeight = 0.5f;
        [SerializeField] private float heightChangeSpeed = 8f;
        [SerializeField] private Transform cameraPivot;

        private CharacterController controller;
        private Vector3 horizontalVelocity;
        private float verticalVelocity;
        private float currentHeight;

        public bool IsGrounded { get; private set; }
        public bool IsCrouching { get; private set; }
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

        private void Awake()
        {
            controller = GetComponent<CharacterController>();
            currentHeight = standHeight;
            ApplyHeight(standHeight, standEyeHeight);
        }

        public void Tick(in PlayerInputFrame input, float dt)
        {
            IsGrounded = controller.isGrounded;

            // --- crouch toggle (needs headroom to stand back up)
            if (Downed) IsCrouching = false;
            else if (input.CrouchPressed)
            {
                if (IsCrouching) { if (CanStandUp()) IsCrouching = false; }
                else IsCrouching = true;
            }

            // --- sprint: forward only, not while crouched / aiming / downed
            bool wantsSprint = input.SprintHeld && input.Move.y > 0.1f && !AimingDownSights && !Downed;
            if (wantsSprint && IsCrouching && CanStandUp()) IsCrouching = false;
            IsSprinting = wantsSprint && !IsCrouching && IsGrounded;

            float speed = Downed ? downedSpeed
                        : IsCrouching ? crouchSpeed
                        : IsSprinting ? sprintSpeed
                        : walkSpeed;
            if (AimingDownSights) speed *= adsSpeedMultiplier;
            speed *= WeaponSpeedMultiplier;

            // --- horizontal movement relative to where the body faces
            Vector3 wish = transform.right * input.Move.x + transform.forward * input.Move.y;
            Vector3 target = wish * speed;
            float accel = IsGrounded ? groundAcceleration : airAcceleration;
            horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, target, accel * speed * dt + 0.001f);

            // --- jump and gravity
            if (IsGrounded && verticalVelocity < 0f) verticalVelocity = -2f; // keeps us stuck to slopes/stairs
            if (input.JumpPressed && IsGrounded && !IsCrouching && !Downed)
                verticalVelocity = Mathf.Sqrt(2f * jumpHeight * -gravity);
            verticalVelocity += gravity * dt;

            CollisionFlags flags = controller.Move((horizontalVelocity + Vector3.up * verticalVelocity) * dt);
            if ((flags & CollisionFlags.Above) != 0 && verticalVelocity > 0f) verticalVelocity = 0f;
            IsGrounded = controller.isGrounded;

            // --- smooth height change
            float targetHeight = Downed ? downedHeight : IsCrouching ? crouchHeight : standHeight;
            float targetEye = Downed ? downedEyeHeight : IsCrouching ? crouchEyeHeight : standEyeHeight;
            currentHeight = Mathf.MoveTowards(currentHeight, targetHeight, heightChangeSpeed * dt);
            float eye = cameraPivot != null
                ? Mathf.Lerp(cameraPivot.localPosition.y, targetEye, 1f - Mathf.Exp(-heightChangeSpeed * dt))
                : targetEye;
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

        private bool CanStandUp()
        {
            float radius = controller.radius * 0.95f;
            Vector3 bottom = transform.position + Vector3.up * (currentHeight - radius);
            float distance = standHeight - currentHeight + 0.05f;
            if (distance <= 0f) return true;
            int mask = ~(1 << gameObject.layer);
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
