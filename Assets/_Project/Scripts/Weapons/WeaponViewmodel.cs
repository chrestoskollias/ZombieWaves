using UnityEngine;
using ZombieWaves.Player;

namespace ZombieWaves.Weapons
{
    /// <summary>
    /// The gun you see in your hands. Purely visual: it listens to WeaponController
    /// events and moves the model procedurally (aim, sway, bob, recoil kick,
    /// reload dip, weapon swap, sprint pose) and flashes the muzzle.
    /// When the first-person arms are imported, they get parented in here.
    /// </summary>
    public class WeaponViewmodel : MonoBehaviour
    {
        [SerializeField] private WeaponController weapons;
        [SerializeField] private PlayerController player;
        [SerializeField] private WeaponEffects effects;
        [Tooltip("Knife swing (optional).")]
        [SerializeField] private MeleeController melee;
        [Tooltip("First-person knife model: blade along +Z, grip at the origin.")]
        [SerializeField] private GameObject knifePrefab;
        [Tooltip("Grenade throws (optional).")]
        [SerializeField] private ThrowController throwing;
        [Tooltip("Gun in the body's hand: tracers start from it in the third-person view.")]
        [SerializeField] private BodyWeaponHolder bodyGun;

        [Header("Feel")]
        [SerializeField] private float swayAmount = 0.02f;
        [SerializeField] private float swaySmoothing = 10f;
        [SerializeField] private float bobFrequency = 9f;
        [SerializeField] private float bobAmount = 0.012f;
        [SerializeField] private float kickBack = 0.045f;
        [SerializeField] private float kickPitch = 5f;
        [SerializeField] private float kickRecovery = 14f;
        [SerializeField] private float muzzleFlashTime = 0.05f;

        private Transform model;
        private Transform muzzle;
        private GameObject muzzleFlash;
        private WeaponDefinition def;
        private Vector2 sway;
        private float kick;
        private float bobTime;
        private float flashUntil;
        private float sprintBlend;
        private float reviveLower;
        public bool GunLoweredForRevive => reviveLower > 0.9f;
        private int viewmodelLayer;
        private Transform knife;

        // Knife slash path in front of the camera (right to left, COD style).
        private static readonly Vector3 KnifeIn = new Vector3(0.26f, -0.32f, 0.22f);
        private static readonly Vector3 KnifeFrom = new Vector3(0.22f, 0.06f, 0.34f);
        private static readonly Vector3 KnifeTo = new Vector3(-0.16f, -0.05f, 0.42f);
        private static readonly Vector3 KnifeOut = new Vector3(-0.12f, -0.42f, 0.3f);
        private static readonly Vector3 KnifeRotFrom = new Vector3(-30f, -45f, 0f); // blade up and ahead-left, flat side to the camera
        private static readonly Vector3 KnifeRotTo = new Vector3(10f, -80f, 0f);

        private readonly Transform[] throwModels = new Transform[3]; // by ThrowableKind
        public Transform HeldThrowable { get; private set; }

        public Transform Knife => knife;
        public bool KnifeVisible => knife != null && knife.gameObject.activeSelf;

        public Transform Muzzle => muzzle;
        /// <summary>The gun model in your hands (null when none).</summary>
        public Transform GunModel => model;
        /// <summary>Where the gun sits (camera space) before sway, bob, recoil and reload moves: hip or aimed.</summary>
        public Vector3 RestGunPosition => def != null && weapons != null ? Vector3.Lerp(def.hipOffset, def.adsOffset, weapons.AimAmount) : Vector3.zero;

        private void Awake()
        {
            viewmodelLayer = LayerMask.NameToLayer("Viewmodel");
            if (knifePrefab != null)
            {
                var k = Instantiate(knifePrefab, transform);
                k.name = "FP_Knife";
                knife = k.transform;
                if (viewmodelLayer >= 0) SetLayer(k, viewmodelLayer);
                foreach (var r in k.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                foreach (var c in k.GetComponentsInChildren<Collider>()) Destroy(c);
                k.SetActive(false);
            }
            var cfg = throwing != null ? throwing.Config : null;
            if (cfg != null)
                for (int i = 0; i < throwModels.Length; i++)
                {
                    var prefab = cfg.ModelFor((ThrowableKind)i);
                    if (prefab == null) continue;
                    var g = Instantiate(prefab, transform);
                    g.name = "FP_" + (ThrowableKind)i;
                    if (viewmodelLayer >= 0) SetLayer(g, viewmodelLayer);
                    foreach (var r in g.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    foreach (var c in g.GetComponentsInChildren<Collider>()) Destroy(c);
                    g.SetActive(false);
                    throwModels[i] = g.transform;
                }
        }

        private void OnEnable()
        {
            if (weapons == null) return;
            weapons.Equipped += OnEquipped;
            weapons.Fired += OnFired;
            weapons.Tracer += OnTracer;
            weapons.ChainLightning += OnChainLightning;
        }

        private void OnDisable()
        {
            if (weapons == null) return;
            weapons.Equipped -= OnEquipped;
            weapons.Fired -= OnFired;
            weapons.Tracer -= OnTracer;
            weapons.ChainLightning -= OnChainLightning;
        }

        private void OnEquipped(WeaponInstance w)
        {
            if (model != null) Destroy(model.gameObject);
            model = null; muzzle = null; muzzleFlash = null;
            def = w?.Definition;
            if (def == null || def.viewmodelPrefab == null) return;
            var go = Instantiate(def.viewmodelPrefab, transform);
            model = go.transform;
            model.localPosition = def.hipOffset + Vector3.down * 0.3f;
            model.localRotation = Quaternion.identity;
            if (viewmodelLayer >= 0) SetLayer(go, viewmodelLayer);
            foreach (var r in go.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            muzzle = model.Find("Muzzle");
            if (muzzle != null)
            {
                var f = muzzle.Find("MuzzleFlash");
                if (f != null) { muzzleFlash = f.gameObject; muzzleFlash.SetActive(false); }
            }
            GunParts = go.GetComponentInChildren<GunAnimator>(true);
            if (GunParts != null) GunParts.Bind(weapons);
            modelRenderers = go.GetComponentsInChildren<Renderer>(true);
            scopeHidden = false;
        }

        /// <summary>The working parts (bolt, magazine...) of the gun in your hands.</summary>
        public GunAnimator GunParts { get; private set; }
        private Renderer[] modelRenderers;
        private bool scopeHidden;
        /// <summary>Looking through a telescopic sight: the gun model is hidden and the HUD draws the scope.</summary>
        public bool ScopeView => def != null && def.scoped && weapons != null && !weapons.CameraBehindPlayer && weapons.AimAmount > 0.92f;
        public bool ModelHiddenForScope => scopeHidden;

        private void OnFired(WeaponInstance w)
        {
            kick = 1f;
            if (muzzleFlash != null)
            {
                muzzleFlash.SetActive(true);
                muzzleFlash.transform.localRotation = Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
                muzzleFlash.transform.localScale = Vector3.one * Random.Range(0.8f, 1.25f);
                flashUntil = Time.time + muzzleFlashTime;
            }
        }

        private void OnTracer(Vector3 start, Vector3 end, Color color)
        {
            if (effects == null) return;
            // Start the trail a little in front of the camera, where the barrel appears on screen.
            Vector3 from = weapons != null && weapons.Mounted != null && weapons.Mounted.Muzzle != null ? weapons.Mounted.Muzzle.position // the mounted gun is in the world
                         : ThirdPersonMuzzle(out Vector3 m) ? m : muzzle != null ? MuzzleWorldOnMainCamera() : start;
            effects.SpawnTracer(from, end, color);
        }

        private void OnChainLightning(System.Collections.Generic.List<Vector3> points)
        {
            if (effects == null || points.Count == 0) return;
            var list = new System.Collections.Generic.List<Vector3>(points.Count + 1);
            list.Add(ThirdPersonMuzzle(out Vector3 m) ? m : muzzle != null ? MuzzleWorldOnMainCamera() : points[0]);
            list.AddRange(points);
            effects.SpawnLightning(list);
        }

        /// <summary>In the third-person view the first-person gun is hidden, so effects leave from the gun in the body's hand.</summary>
        private bool ThirdPersonMuzzle(out Vector3 position)
        {
            position = default;
            if (bodyGun == null || weapons == null || !weapons.CameraBehindPlayer || !bodyGun.GunVisible || bodyGun.Muzzle == null) return false;
            position = bodyGun.Muzzle.position;
            return true;
        }

        /// <summary>
        /// The gun is drawn by a separate camera with its own FOV, so its world position
        /// does not line up with the main view. Project it through screen space instead.
        /// </summary>
        private Vector3 MuzzleWorldOnMainCamera()
        {
            var mainCam = player != null ? player.Look.Camera : Camera.main;
            var vmCam = GetViewmodelCamera();
            if (mainCam == null || vmCam == null) return muzzle.position;
            Vector3 screen = vmCam.WorldToScreenPoint(muzzle.position);
            return mainCam.ScreenToWorldPoint(new Vector3(screen.x, screen.y, Mathf.Max(0.3f, screen.z)));
        }

        private Camera vmCamCache;
        private Camera GetViewmodelCamera()
        {
            if (vmCamCache == null && transform.parent != null)
            {
                var t = transform.parent.Find("ViewmodelCamera");
                if (t != null) vmCamCache = t.GetComponent<Camera>();
            }
            return vmCamCache;
        }

        private void LateUpdate()
        {
            if (muzzleFlash != null && muzzleFlash.activeSelf && Time.time >= flashUntil) muzzleFlash.SetActive(false);
            float knifeLower = Mathf.Max(UpdateKnife(), UpdateThrow());
            if (model == null || def == null || weapons == null) return;

            float dt = Time.deltaTime;
            // reviving a teammate: the gun drops out of view
            reviveLower = Mathf.MoveTowards(reviveLower, weapons.ReviveBusy ? 1f : 0f, dt / 0.2f);
            float rl = Mathf.SmoothStep(0f, 1f, reviveLower);
            float aim = weapons.AimAmount;
            var motor = player != null ? player.Motor : null;
            var input = player != null ? player.LastInput : default;

            // sway: lag behind mouse movement
            Vector2 targetSway = -input.LookDelta * swayAmount * (1f - 0.8f * aim);
            targetSway = Vector2.ClampMagnitude(targetSway, 0.06f);
            sway = Vector2.Lerp(sway, targetSway, 1f - Mathf.Exp(-swaySmoothing * dt));

            // bob while walking
            float speed = motor != null ? motor.HorizontalSpeed : 0f;
            bool grounded = motor == null || motor.IsGrounded;
            if (grounded) bobTime += dt * bobFrequency * Mathf.Clamp(speed / 4.5f, 0f, 1.6f);
            float bobScale = Mathf.Clamp01(speed / 4.5f) * (1f - 0.85f * aim);
            Vector3 bob = new Vector3(Mathf.Cos(bobTime * 0.5f) * bobAmount, Mathf.Abs(Mathf.Sin(bobTime * 0.5f)) * bobAmount, 0f) * bobScale;

            // sprint pose
            bool sprinting = motor != null && motor.IsSprinting;
            sprintBlend = Mathf.MoveTowards(sprintBlend, sprinting ? 1f : 0f, dt * 6f);

            // recoil kick
            kick = Mathf.Lerp(kick, 0f, 1f - Mathf.Exp(-kickRecovery * dt));
            float kickScale = Mathf.Lerp(1f, 0.5f, aim);

            // reload: the gun is turned and lowered so the hands' work is in view (per gun, GunAnimator);
            // a gun without a hand-animated reload just dips
            bool handReload = GunParts != null && GunParts.Style != ReloadStyle.None;
            float reload = !handReload && weapons.IsReloading ? Mathf.Sin(weapons.ReloadProgress * Mathf.PI) : 0f;
            Vector3 reloadPos = handReload ? GunParts.ReloadViewOffset : new Vector3(0f, -0.12f, 0f) * reload;
            Vector3 reloadRot = handReload ? GunParts.ReloadViewEuler : new Vector3(25f, 0f, 10f) * reload;
            float swap = weapons.IsSwitching ? 1f - weapons.SwitchProgress : 0f;

            Vector3 pos = Vector3.Lerp(def.hipOffset, def.adsOffset, aim)
                          + bob
                          + new Vector3(sway.x, sway.y, 0f)
                          + new Vector3(0f, 0f, -kickBack * kick * kickScale)
                          + new Vector3(-0.04f, -0.05f, -0.03f) * sprintBlend
                          + reloadPos
                          + new Vector3(0f, -0.3f, 0f) * swap
                          + new Vector3(0.06f, -0.3f, -0.06f) * knifeLower
                          + new Vector3(0.05f, -0.45f, -0.08f) * rl;
            Quaternion rot = Quaternion.Euler(-kickPitch * kick * kickScale + reloadRot.x + 12f * sprintBlend + 30f * swap + 40f * knifeLower + 50f * rl,
                                              -25f * sprintBlend + sway.x * 200f + reloadRot.y,
                                              sway.x * 150f + reloadRot.z + 8f * sprintBlend - 15f * knifeLower);

            float follow = 1f - Mathf.Exp(-25f * dt);
            model.localPosition = Vector3.Lerp(model.localPosition, pos, follow);
            model.localRotation = Quaternion.Slerp(model.localRotation, rot, follow);

            // through the scope you see the scope picture, not the gun
            bool hide = ScopeView;
            if (hide != scopeHidden && modelRenderers != null)
            {
                scopeHidden = hide;
                foreach (var r in modelRenderers) if (r != null && (muzzleFlash == null || !r.transform.IsChildOf(muzzleFlash.transform))) r.enabled = !hide;
            }
        }

        /// <summary>Moves the knife along its slash. Returns how far the gun should be lowered (0..1).</summary>
        private float UpdateKnife()
        {
            bool attacking = melee != null && melee.IsAttacking;
            if (knife != null && knife.gameObject.activeSelf != attacking) knife.gameObject.SetActive(attacking);
            if (!attacking) return 0f;

            float t = melee.AttackProgress;
            // the gun drops out of the way quickly and comes back at the end
            float lower = t < 0.12f ? t / 0.12f : t > 0.72f ? (1f - t) / 0.28f : 1f;
            lower = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(lower));
            if (knife == null) return lower;

            // the blade passes the centre of the screen when the hit lands
            float impact = melee.ImpactFraction;
            float slashStart = Mathf.Max(0.02f, impact - 0.12f), slashEnd = Mathf.Min(0.6f, impact + 0.14f);
            Vector3 pos; Vector3 euler;
            if (t < slashStart)
            {
                float a = Mathf.SmoothStep(0f, 1f, t / slashStart);
                pos = Vector3.Lerp(KnifeIn, KnifeFrom, a);
                euler = KnifeRotFrom;
            }
            else if (t < slashEnd)
            {
                float s = Mathf.SmoothStep(0f, 1f, (t - slashStart) / (slashEnd - slashStart));
                pos = Vector3.Lerp(KnifeFrom, KnifeTo, s) + new Vector3(0f, 0.03f, 0.05f) * Mathf.Sin(s * Mathf.PI);
                euler = Vector3.Lerp(KnifeRotFrom, KnifeRotTo, s);
            }
            else
            {
                float a = Mathf.SmoothStep(0f, 1f, (t - slashEnd) / (1f - slashEnd));
                pos = Vector3.Lerp(KnifeTo, KnifeOut, a);
                euler = KnifeRotTo + new Vector3(30f, 0f, 0f) * a;
            }
            knife.localPosition = pos;
            knife.localRotation = Quaternion.Euler(euler);
            return lower;
        }

        // Throw path (left hand): up from below the screen, cocked back by the shoulder, then forward and out.
        // (the cocked pose sits on the left of the screen, so you see the grenade before it goes)
        private static readonly Vector3 ThrowIn = new Vector3(-0.24f, -0.45f, 0.45f);
        private static readonly Vector3 ThrowCocked = new Vector3(-0.24f, -0.06f, 0.45f);
        private static readonly Vector3 ThrowOut = new Vector3(0.02f, 0.1f, 0.75f);

        /// <summary>Moves the grenade in the hand through the throw. Returns how far the gun should be lowered (0..1).</summary>
        private float UpdateThrow()
        {
            bool throwingNow = throwing != null && throwing.IsThrowing;
            int kind = throwingNow ? (int)throwing.ThrowingKind : -1;
            bool inHand = throwingNow && throwing.HoldingThrowable;
            HeldThrowable = null;
            for (int i = 0; i < throwModels.Length; i++)
            {
                if (throwModels[i] == null) continue;
                bool show = inHand && i == kind;
                if (throwModels[i].gameObject.activeSelf != show) throwModels[i].gameObject.SetActive(show);
                if (show) HeldThrowable = throwModels[i];
            }
            if (!throwingNow) return 0f;

            float t = throwing.ThrowProgress;
            float lower = t < 0.12f ? t / 0.12f : t > 0.75f ? (1f - t) / 0.25f : 1f;
            lower = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(lower));
            if (HeldThrowable == null) return lower;

            float release = throwing.ReleaseFraction;
            float cock = release * 0.55f;
            Vector3 pos; Vector3 euler;
            if (t < cock)
            {
                float a = Mathf.SmoothStep(0f, 1f, t / cock);
                pos = Vector3.Lerp(ThrowIn, ThrowCocked, a);
                euler = new Vector3(-20f * a, 20f, 10f);
            }
            else
            {
                float a = Mathf.Clamp01((t - cock) / (release - cock));
                a = a * a; // the arm speeds up into the throw
                pos = Vector3.Lerp(ThrowCocked, ThrowOut, a) + new Vector3(0f, 0.06f, 0f) * Mathf.Sin(a * Mathf.PI);
                euler = new Vector3(-20f + 80f * a, 20f, 10f);
            }
            HeldThrowable.localPosition = pos;
            HeldThrowable.localRotation = Quaternion.Euler(euler);
            return lower;
        }

        private static void SetLayer(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform c in go.transform) SetLayer(c.gameObject, layer);
        }
    }
}
