using UnityEngine;
using ZombieWaves.Weapons;

namespace ZombieWaves.Player
{
    /// <summary>
    /// Puts the current gun in the body's right hand and poses the arms to hold it:
    /// a hip stance while walking, raised when aiming, and a reload. The upper body then turns
    /// (spine, chest, upper chest) so the barrel points where the shots go: at the crosshair or reticle.
    /// Seen in third person and by other players; in first person only its shadow shows.
    /// It only reads gameplay state, so a remote player's body can be driven the same way.
    /// </summary>
    public class BodyWeaponHolder : MonoBehaviour
    {
        public const string ArmsLayer = "Arms";
        public const string ArmsEmptyState = "ArmsEmpty";
        public const string RifleHipState = "RifleHip";
        public const string RifleAimState = "RifleAim";
        public const string RifleReloadState = "RifleReload";
        public const string PistolHipState = "PistolHip";
        public const string PistolAimState = "PistolAim";
        public const string PistolReloadState = "PistolReload";
        private static readonly int ReloadSpeedId = Animator.StringToHash("ReloadSpeed");

        [SerializeField] private PlayerBodyAnimator body;
        [SerializeField] private WeaponController weapons;
        [SerializeField] private MeleeController melee;
        [SerializeField] private PlayerLook look;
        [Tooltip("Child of the right hand bone; the gun model sits under it.")]
        [SerializeField] private Transform gunRoot;

        [Header("Grip, relative to the right hand (measured from the pose clips by the builder)")]
        [SerializeField] private Vector3 rifleHipPos; [SerializeField] private Quaternion rifleHipRot = Quaternion.identity;
        [SerializeField] private Vector3 rifleAimPos; [SerializeField] private Quaternion rifleAimRot = Quaternion.identity;
        [SerializeField] private Vector3 pistolHipPos; [SerializeField] private Quaternion pistolHipRot = Quaternion.identity;
        [SerializeField] private Vector3 pistolAimPos; [SerializeField] private Quaternion pistolAimRot = Quaternion.identity;
        [SerializeField] private float rifleReloadLength = 1.7f, pistolReloadLength = 1.7f;

        [Header("Feel")]
        [SerializeField] private float poseBlendTime = 0.15f;
        [Tooltip("How much the upper body turns to put the barrel on the aim (spine, chest and upper chest share it).")]
        [SerializeField, Range(0f, 1f)] private float aimCorrection = 1f;
        [SerializeField] private float maxCorrectionAngle = 75f;
        [SerializeField] private float muzzleFlashTime = 0.05f;

        private Animator animator;
        private int armsLayer = -1;
        private float armsWeight, aimBlend, correctWeight;
        private WeaponDefinition shownDef;
        private Transform model, muzzle;
        private GameObject muzzleFlash;
        private float flashUntil;
        private string currentState;
        private float lastReloadProgress;
        private Transform[] spine;
        private ArmRig arms;
        private ThrowController throwing;
        private GunAnimator parts;
        private float leftHandWeight;
        /// <summary>How much the left hand is held on the gun by IK (fore-end, or the reload's steps).</summary>
        public float LeftHandWeight => leftHandWeight;
        public ArmRig Arms => arms;
        public GunAnimator Parts => parts;
        private UnityEngine.Rendering.ShadowCastingMode appliedShadow = (UnityEngine.Rendering.ShadowCastingMode)(-1);

        /// <summary>The gun model in the hand is showing.</summary>
        public bool GunVisible => model != null && model.gameObject.activeSelf;
        public Transform Model => model;
        public Transform Muzzle => muzzle;
        public Transform GunRoot => gunRoot;
        public WeaponDefinition ShownWeapon => shownDef;
        /// <summary>The arms pose currently asked of the Animator (for tests).</summary>
        public string ArmsState => currentState;
        public float ArmsWeight => armsWeight;
        /// <summary>0 = hip stance, 1 = aimed.</summary>
        public float AimBlend => aimBlend;

        private void Awake()
        {
            if (body == null) body = GetComponent<PlayerBodyAnimator>();
            if (weapons == null) weapons = GetComponent<WeaponController>();
            if (melee == null) melee = GetComponent<MeleeController>();
            if (look == null) look = GetComponent<PlayerLook>();
            animator = body != null ? body.Animator : GetComponentInChildren<Animator>();
            throwing = GetComponent<ThrowController>();
            if (animator != null)
            {
                arms = new ArmRig(animator.transform);
                if (!arms.Valid) arms = null;
                armsLayer = animator.GetLayerIndex(ArmsLayer);
                if (animator.isHuman)
                    spine = new[]
                    {
                        animator.GetBoneTransform(HumanBodyBones.Spine),
                        animator.GetBoneTransform(HumanBodyBones.Chest),
                        animator.GetBoneTransform(HumanBodyBones.UpperChest),
                    };
            }
        }

        private void OnEnable() { if (weapons != null) weapons.Fired += OnFired; }
        private void OnDisable() { if (weapons != null) weapons.Fired -= OnFired; }

        private void OnFired(WeaponInstance w)
        {
            if (muzzleFlash == null || !GunVisible) return;
            muzzleFlash.SetActive(true);
            muzzleFlash.transform.localRotation = Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
            flashUntil = Time.time + muzzleFlashTime;
        }

        private void Update()
        {
            var def = weapons != null && weapons.Current != null ? weapons.Current.Definition : null;
            if (def != shownDef) BuildModel(def);

            bool slashing = (melee != null && melee.IsAttacking) || (body != null && body.PlayingKnifeAttack);
            bool show = model != null && body != null && body.State == PlayerBodyAnimator.BodyState.Upright && !slashing;
            if (model != null && model.gameObject.activeSelf != show) model.gameObject.SetActive(show);
            if (muzzleFlash != null && muzzleFlash.activeSelf && (Time.time > flashUntil || !show)) muzzleFlash.SetActive(false);

            if (body != null && body.ShadowMode != appliedShadow) ApplyShadow();

            float step = Time.deltaTime / Mathf.Max(0.01f, poseBlendTime);
            armsWeight = Mathf.MoveTowards(armsWeight, show ? 1f : 0f, step);
            if (animator == null || armsLayer < 0) return;
            animator.SetLayerWeight(armsLayer, armsWeight);
            if (def == null) { aimBlend = 0f; return; }

            bool pistol = def.weaponClass == WeaponClass.Pistol;
            bool reloading = weapons.IsReloading;
            bool aiming = !reloading && weapons.IsAiming;
            aimBlend = Mathf.MoveTowards(aimBlend, aiming ? 1f : 0f, step);
            correctWeight = Mathf.MoveTowards(correctWeight, reloading ? 0f : 1f, step); // the reload clip lowers the gun on its own

            string want = reloading ? (pistol ? PistolReloadState : RifleReloadState)
                        : aiming ? (pistol ? PistolAimState : RifleAimState)
                        : (pistol ? PistolHipState : RifleHipState);
            float progress = weapons.ReloadProgress;
            bool reloadRestarted = reloading && want == currentState && progress + 0.05f < lastReloadProgress; // one-shell-at-a-time reloads
            lastReloadProgress = reloading ? progress : 0f;
            if (want != currentState || reloadRestarted)
            {
                if (reloading)
                {
                    float len = pistol ? pistolReloadLength : rifleReloadLength;
                    animator.SetFloat(ReloadSpeedId, len / Mathf.Max(0.1f, weapons.ReloadDuration));
                    animator.CrossFadeInFixedTime(want, 0.1f, armsLayer, 0f);
                }
                else animator.CrossFadeInFixedTime(want, poseBlendTime, armsLayer);
                currentState = want;
            }
        }

        private void LateUpdate()
        {
            if (weapons != null && weapons.Mounted != null) { HandsOnMountedGun(weapons.Mounted); return; }
            mountedHandsWeight = 0f;
            if (model == null || animator == null) return;

            bool pistol = shownDef != null && shownDef.weaponClass == WeaponClass.Pistol;
            float t = weapons != null && weapons.IsReloading ? 0f : aimBlend;
            gunRoot.localPosition = pistol ? Vector3.Lerp(pistolHipPos, pistolAimPos, t) : Vector3.Lerp(rifleHipPos, rifleAimPos, t);
            gunRoot.localRotation = pistol ? Quaternion.Slerp(pistolHipRot, pistolAimRot, t) : Quaternion.Slerp(rifleHipRot, rifleAimRot, t);

            // Turn the upper body so the barrel lines up with the shot direction (the stance clips
            // twist the torso, and the player looks up and down). Two passes: the bones share the turn.
            float w = armsWeight * correctWeight * aimCorrection;
            if (spine != null && weapons != null && w >= 0.001f && model.gameObject.activeSelf) TurnSpine(w);
            LeftHandOnGun();
        }

        /// <summary>
        /// The left hand holds the gun where the first-person hands do (fore-end, or cupping a pistol grip) and follows
        /// the same reload: it takes the magazine out, swaps it and racks the bolt. Off while throwing or slashing.
        /// </summary>
        private void LeftHandOnGun()
        {
            bool busy = (throwing != null && throwing.IsThrowing) || (melee != null && melee.IsAttacking);
            bool on = arms != null && parts != null && model.gameObject.activeSelf && !busy && armsWeight > 0.5f;
            leftHandWeight = Mathf.MoveTowards(leftHandWeight, on ? 1f : 0f, Time.deltaTime / 0.15f);
            if (arms == null || parts == null || leftHandWeight <= 0.001f) return;
            var shoulder = arms.Upper(Side.Left).position;
            Vector3 hint = shoulder - animator.transform.right * 0.3f - animator.transform.up * 0.5f + animator.transform.forward * 0.1f;
            arms.Solve(Side.Left, parts.LeftWorldPosition, parts.LeftWorldRotation, hint, leftHandWeight);
            if (leftHandWeight > 0.5f) arms.SetFingers(Side.Left, parts.LeftShapeFrom, parts.LeftShapeTo, parts.LeftShapeBlend);
        }

        private float mountedHandsWeight;

        /// <summary>Manning a mounted gun: both hands go to its spade grips (and follow its reload) with IK.</summary>
        private void HandsOnMountedGun(MountedGun gun)
        {
            var p = gun.Parts;
            if (arms == null || animator == null || p == null) return;
            mountedHandsWeight = Mathf.MoveTowards(mountedHandsWeight, 1f, Time.deltaTime / 0.2f);
            Transform body = animator.transform;
            foreach (var side in new[] { Side.Left, Side.Right })
            {
                float s = side == Side.Left ? -1f : 1f;
                Vector3 hint = arms.Upper(side).position + body.right * (0.3f * s) - body.up * 0.5f + body.forward * 0.1f;
                bool left = side == Side.Left;
                arms.Solve(side, left ? p.LeftWorldPosition : p.RightWorldPosition, left ? p.LeftWorldRotation : p.RightWorldRotation, hint, mountedHandsWeight);
                if (mountedHandsWeight > 0.5f)
                {
                    if (left) arms.SetFingers(side, p.LeftShapeFrom, p.LeftShapeTo, p.LeftShapeBlend);
                    else arms.SetFingers(side, p.RightShapeFrom, p.RightShapeTo, p.RightShapeBlend);
                }
            }
        }

        private void TurnSpine(float w)
        {
            weapons.GetShotRay(shownDef.range, out _, out Vector3 aim);
            int n = 0;
            foreach (var b in spine) if (b != null) n++;
            if (n == 0) return;
            for (int pass = 0; pass < 2; pass++)
            {
                Quaternion delta = Quaternion.FromToRotation(model.forward, aim);
                delta.ToAngleAxis(out float angle, out Vector3 axis);
                if (angle > 180f) angle -= 360f;
                if (Mathf.Abs(angle) < 0.01f || float.IsNaN(axis.x)) break;
                angle = Mathf.Clamp(angle, -maxCorrectionAngle, maxCorrectionAngle) * w;
                Quaternion share = Quaternion.AngleAxis(angle / n, axis);
                foreach (var b in spine) if (b != null) b.rotation = share * b.rotation;
            }
        }

        /// <summary>Angle in degrees between the barrel and the shot direction (for tests).</summary>
        public float BarrelAimError
        {
            get
            {
                if (model == null || weapons == null || shownDef == null) return 180f;
                weapons.GetShotRay(shownDef.range, out _, out Vector3 aim);
                return Vector3.Angle(model.forward, aim);
            }
        }

        /// <summary>Grip point of a gun model in its own space (the middle of its "Grip" part).</summary>
        public static Vector3 GripPoint(Transform gunModel)
        {
            var grip = gunModel.Find("Grip");
            return grip != null ? grip.localPosition : new Vector3(0f, -0.03f, -0.1f); // the shotgun has a wrist, not a pistol grip
        }

        private void BuildModel(WeaponDefinition def)
        {
            if (model != null) Destroy(model.gameObject);
            model = null; muzzle = null; muzzleFlash = null; parts = null;
            shownDef = def;
            currentState = null;
            if (def == null || def.viewmodelPrefab == null || gunRoot == null) return;

            var go = Instantiate(def.viewmodelPrefab, gunRoot);
            go.name = "BodyGun_" + def.weaponId;
            model = go.transform;
            model.localRotation = Quaternion.identity;
            model.localPosition = -GripPoint(model);
            int layer = gameObject.layer;
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
            muzzle = model.Find("Muzzle");
            if (muzzle != null)
            {
                var f = muzzle.Find("MuzzleFlash");
                if (f != null) { muzzleFlash = f.gameObject; muzzleFlash.SetActive(false); }
            }
            parts = go.GetComponentInChildren<ZombieWaves.Weapons.GunAnimator>(true);
            if (parts != null) parts.Bind(weapons);
            appliedShadow = (UnityEngine.Rendering.ShadowCastingMode)(-1);
            if (body != null) ApplyShadow();
            go.SetActive(false); // Update shows it when the body can hold it
        }

        private void ApplyShadow()
        {
            appliedShadow = body.ShadowMode;
            if (model == null) return;
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                // the muzzle flash glows; it should never cast a shadow
                bool flash = muzzleFlash != null && r.transform.IsChildOf(muzzleFlash.transform);
                r.shadowCastingMode = flash ? UnityEngine.Rendering.ShadowCastingMode.Off : appliedShadow;
                if (flash && appliedShadow == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly) r.enabled = false;
                else if (flash) r.enabled = true;
            }
            foreach (var l in model.GetComponentsInChildren<Light>(true))
                l.enabled = appliedShadow != UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly; // first person has its own flash light
        }
    }
}
