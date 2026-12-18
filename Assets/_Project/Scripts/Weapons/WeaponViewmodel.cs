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
        private int viewmodelLayer;

        public Transform Muzzle => muzzle;

        private void Awake()
        {
            viewmodelLayer = LayerMask.NameToLayer("Viewmodel");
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
        }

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
            Vector3 from = muzzle != null ? MuzzleWorldOnMainCamera() : start;
            effects.SpawnTracer(from, end, color);
        }

        private void OnChainLightning(System.Collections.Generic.List<Vector3> points)
        {
            if (effects == null || points.Count == 0) return;
            var list = new System.Collections.Generic.List<Vector3>(points.Count + 1);
            list.Add(muzzle != null ? MuzzleWorldOnMainCamera() : points[0]);
            list.AddRange(points);
            effects.SpawnLightning(list);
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
            if (model == null || def == null || weapons == null) return;

            float dt = Time.deltaTime;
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

            // reload dip and swap
            float reload = weapons.IsReloading ? Mathf.Sin(weapons.ReloadProgress * Mathf.PI) : 0f;
            float swap = weapons.IsSwitching ? 1f - weapons.SwitchProgress : 0f;

            Vector3 pos = Vector3.Lerp(def.hipOffset, def.adsOffset, aim)
                          + bob
                          + new Vector3(sway.x, sway.y, 0f)
                          + new Vector3(0f, 0f, -kickBack * kick * kickScale)
                          + new Vector3(-0.04f, -0.05f, -0.03f) * sprintBlend
                          + new Vector3(0f, -0.12f, 0f) * reload
                          + new Vector3(0f, -0.3f, 0f) * swap;
            Quaternion rot = Quaternion.Euler(-kickPitch * kick * kickScale + 25f * reload + 12f * sprintBlend + 30f * swap,
                                              -25f * sprintBlend + sway.x * 200f,
                                              sway.x * 150f + 10f * reload + 8f * sprintBlend);

            float follow = 1f - Mathf.Exp(-25f * dt);
            model.localPosition = Vector3.Lerp(model.localPosition, pos, follow);
            model.localRotation = Quaternion.Slerp(model.localRotation, rot, follow);
        }

        private static void SetLayer(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform c in go.transform) SetLayer(c.gameObject, layer);
        }
    }
}
