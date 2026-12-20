using UnityEngine;

namespace ZombieWaves.Player
{
    /// <summary>
    /// Drives the soldier body's Animator from the motor and health state:
    /// walk/run blend while upright, and drop to prone, prone idle/crawl and getting up.
    /// Downed players use the same prone pose and crawl. Reviving a teammate kneels down and works on them.
    /// It only reads gameplay state, so a remote player's body can be driven the same way.
    /// </summary>
    public class PlayerBodyAnimator : MonoBehaviour
    {
        public enum BodyState { Upright, GoingDown, Low, GettingUp, Reviving }

        [SerializeField] private Animator animator;
        [SerializeField] private PlayerMotor motor;
        [SerializeField] private PlayerHealth health;
        [Tooltip("The local player only sees the body's shadow (first person). Remote players see it fully.")]
        [SerializeField] private bool firstPersonOwner = true;
        [Tooltip("How long the body takes to drop when knocked down (no motor transition then).")]
        [SerializeField] private float downedFallTime = 0.8f;
        [SerializeField] private float reviveGetUpTime = 1.0f;
        [Header("Knife")]
        [SerializeField] private ZombieWaves.Weapons.MeleeController melee;
        [Tooltip("Knife model in the body's right hand, shown only while slashing.")]
        [SerializeField] private GameObject handKnife;
        [Header("Revive")]
        [SerializeField] private PlayerReviveState reviveState;
        [Tooltip("Seconds to stand back up after a revive (the clip is sped up to fit).")]
        [SerializeField] private float reviveStandTime = 1.0f;

        public const string LocomotionState = "Locomotion";
        public const string ProneDownState = "ProneDown";
        public const string ProneMoveState = "ProneMove";
        public const string ProneUpState = "ProneUp";
        public const string MeleeLayer = "UpperBody";
        public const string KnifeAttackState = "KnifeAttack";
        public const string UpperEmptyState = "Empty";
        public const string ReviveKneelState = "ReviveKneel";
        public const string ReviveLoopState = "ReviveLoop";
        public const string ReviveStandState = "ReviveStand";
        /// <summary>Seconds the stand-up clip is fitted into (PlayerBodyBuilder uses it for the state speed).</summary>
        public const float ReviveStandSeconds = 1.0f;

        private static readonly int MoveXId = Animator.StringToHash("MoveX");
        private static readonly int MoveZId = Animator.StringToHash("MoveZ");
        private static readonly int TransitionSpeedId = Animator.StringToHash("TransitionSpeed");
        private static readonly int CrawlBlendId = Animator.StringToHash("CrawlBlend");
        private static readonly int CrawlSpeedId = Animator.StringToHash("CrawlSpeed");
        private static readonly int MeleeSpeedId = Animator.StringToHash("MeleeSpeed");
        private int meleeLayer = -1;
        private float knifeClipLength = 1f;
        private float meleeWeight;

        private float downClipLength = 2.27f, upClipLength = 3.07f, crawlClipSpeed = 0.5f;
        private float stateEnd;
        private Renderer[] renderers;
        private bool thirdPersonVisible;

        public BodyState State { get; private set; } = BodyState.Upright;
        public Animator Animator => animator;

        /// <summary>Shows the full body to the local player (third-person debug view).</summary>
        public bool ThirdPersonVisible
        {
            get => thirdPersonVisible;
            set { thirdPersonVisible = value; ApplyVisibility(); }
        }

        private void Awake()
        {
            if (motor == null) motor = GetComponent<PlayerMotor>();
            if (health == null) health = GetComponent<PlayerHealth>();
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (animator != null)
            {
                renderers = animator.GetComponentsInChildren<Renderer>(true);
                // read real clip lengths so the body finishes its move when the camera does
                if (animator.runtimeAnimatorController != null)
                    foreach (var clip in animator.runtimeAnimatorController.animationClips)
                    {
                        if (clip.name == "ProneDown") downClipLength = clip.length;
                        else if (clip.name == "ProneUp") upClipLength = clip.length;
                        else if (clip.name == "ProneCrawl" && clip.averageSpeed.magnitude > 0.05f) crawlClipSpeed = clip.averageSpeed.magnitude;
                        else if (clip.name.Contains("Attack")) knifeClipLength = clip.length;
                    }
                meleeLayer = animator.GetLayerIndex(MeleeLayer);
            }
            if (melee == null) melee = GetComponent<ZombieWaves.Weapons.MeleeController>();
            if (reviveState == null) reviveState = GetComponent<PlayerReviveState>();
            if (handKnife != null) handKnife.SetActive(false);
            ApplyVisibility();
        }

        private void OnEnable() { if (melee != null) melee.Started += OnKnife; }
        private void OnDisable() { if (melee != null) melee.Started -= OnKnife; }

        /// <summary>True while the body plays the knife slash (for tests).</summary>
        public bool PlayingKnifeAttack => meleeLayer >= 0 && animator != null
            && (animator.GetCurrentAnimatorStateInfo(meleeLayer).IsName(KnifeAttackState) || animator.GetNextAnimatorStateInfo(meleeLayer).IsName(KnifeAttackState));

        /// <summary>True while the body kneels over a teammate (for tests).</summary>
        public bool PlayingRevive
        {
            get
            {
                if (animator == null) return false;
                var cur = animator.GetCurrentAnimatorStateInfo(0);
                var next = animator.GetNextAnimatorStateInfo(0);
                return cur.IsName(ReviveKneelState) || cur.IsName(ReviveLoopState) || next.IsName(ReviveKneelState) || next.IsName(ReviveLoopState);
            }
        }

        private void OnKnife()
        {
            if (animator == null || meleeLayer < 0 || State != BodyState.Upright) return;
            animator.SetFloat(MeleeSpeedId, knifeClipLength / Mathf.Max(0.1f, melee.Duration));
            animator.CrossFadeInFixedTime(KnifeAttackState, 0.05f, meleeLayer, 0f);
        }

        /// <summary>How the body draws: shadow only for the local first-person player, fully otherwise.</summary>
        public UnityEngine.Rendering.ShadowCastingMode ShadowMode => firstPersonOwner && !thirdPersonVisible
            ? UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly
            : UnityEngine.Rendering.ShadowCastingMode.On;

        private void ApplyVisibility()
        {
            if (renderers == null) return;
            var mode = ShadowMode;
            foreach (var r in renderers) if (r != null) r.shadowCastingMode = mode;
            if (handKnife != null)
                foreach (var r in handKnife.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = mode;
        }

        private void Update()
        {
            if (handKnife != null)
            {
                bool show = melee != null && melee.IsAttacking;
                if (handKnife.activeSelf != show) handKnife.SetActive(show);
            }
            if (animator == null || motor == null || animator.runtimeAnimatorController == null) return;

            bool downed = health != null && health.State != PlayerHealth.LifeState.Alive;
            bool wantLow = motor.IsProne || downed;
            bool reviving = !wantLow && reviveState != null && reviveState.IsReviving;
            float now = Time.time;

            switch (State)
            {
                case BodyState.Reviving:
                    if (wantLow) GoLow(now);
                    else if (!reviving)
                    {
                        animator.CrossFadeInFixedTime(ReviveStandState, 0.12f);
                        State = BodyState.GettingUp;
                        stateEnd = now + reviveStandTime;
                    }
                    break;
                case BodyState.Upright:
                case BodyState.GettingUp:
                    if (wantLow) GoLow(now);
                    else if (reviving)
                    {
                        animator.CrossFadeInFixedTime(ReviveKneelState, 0.15f);
                        State = BodyState.Reviving;
                    }
                    else if (State == BodyState.GettingUp && now >= stateEnd)
                    {
                        animator.CrossFadeInFixedTime(LocomotionState, 0.2f);
                        State = BodyState.Upright;
                    }
                    break;

                case BodyState.GoingDown:
                case BodyState.Low:
                    if (!wantLow)
                    {
                        float d = motor.IsChangingStance ? motor.StanceChangeRemaining : reviveGetUpTime;
                        Play(ProneUpState, d, upClipLength);
                        State = BodyState.GettingUp;
                        stateEnd = now + d;
                    }
                    else if (State == BodyState.GoingDown && now >= stateEnd)
                    {
                        animator.CrossFadeInFixedTime(ProneMoveState, 0.2f);
                        State = BodyState.Low;
                    }
                    break;
            }

            // knife slash on the upper body: faded in only while it plays, so it never fights the walk/prone poses
            if (meleeLayer >= 0)
            {
                bool slashing = State == BodyState.Upright && ((melee != null && melee.IsAttacking) || PlayingKnifeAttack);
                meleeWeight = Mathf.MoveTowards(meleeWeight, slashing ? 1f : 0f, Time.deltaTime * 10f);
                animator.SetLayerWeight(meleeLayer, meleeWeight);
            }

            // movement relative to where the body faces, in m/s
            Vector3 v = transform.InverseTransformDirection(motor.Velocity);
            animator.SetFloat(MoveXId, v.x, 0.1f, Time.deltaTime);
            animator.SetFloat(MoveZId, v.z, 0.1f, Time.deltaTime);

            // prone: blend idle -> crawl, and play the crawl at the speed we actually move (backwards when reversing)
            float planar = new Vector2(v.x, v.z).magnitude;
            animator.SetFloat(CrawlBlendId, Mathf.Clamp01(planar / 0.25f), 0.1f, Time.deltaTime);
            float crawlRate = planar > 0.05f ? Mathf.Clamp(planar / crawlClipSpeed, 0.5f, 3f) : 1f;
            if (v.z < -0.05f) crawlRate = -crawlRate;
            animator.SetFloat(CrawlSpeedId, crawlRate);
        }

        private void GoLow(float now)
        {
            float d = motor.IsProne && motor.IsChangingStance ? motor.StanceChangeRemaining : downedFallTime;
            Play(ProneDownState, d, downClipLength);
            State = BodyState.GoingDown;
            stateEnd = now + d;
        }

        private void Play(string state, float duration, float clipLength)
        {
            animator.SetFloat(TransitionSpeedId, clipLength / Mathf.Max(0.1f, duration));
            animator.CrossFadeInFixedTime(state, 0.12f);
        }
    }
}
