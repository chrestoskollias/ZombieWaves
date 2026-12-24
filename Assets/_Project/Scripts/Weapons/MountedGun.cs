using System.Collections.Generic;
using UnityEngine;
using ZombieWaves.Input;
using ZombieWaves.Interaction;
using ZombieWaves.Player;

namespace ZombieWaves.Weapons
{
    /// <summary>
    /// A heavy machine gun on a pedestal mount (the M2 .50 cal behind its sandbags). Press F behind it to man it:
    /// you stand at the spade grips, the gun turns and tilts with your view (within the mount's limits) and both
    /// hands stay on the grips with their thumbs on the butterfly trigger. Its belt becomes your current weapon,
    /// so firing, damage, points, the ammo counter and the reload wheel all work as for a carried gun.
    /// Reloading: you lean in, the left hand opens the top cover, swaps the ammo can and lays the new belt on the
    /// feed tray, shuts the cover, and the right hand pulls the charging handle back twice.
    /// Press F again to step off. When it is completely empty it can be rearmed for points; Max Ammo refills it too.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    [DefaultExecutionOrder(-10)] // turn the gun before its working parts and the arms are posed
    public class MountedGun : MonoBehaviour, IInteractable, IPlayerMount
    {
        public static readonly List<MountedGun> All = new List<MountedGun>();

        [SerializeField] private WeaponDefinition definition;
        [Header("Moving parts")]
        [Tooltip("Turns left and right (the pintle).")]
        [SerializeField] private Transform yawPivot;
        [Tooltip("Tilts up and down (the cradle trunnion), child of the yaw pivot.")]
        [SerializeField] private Transform pitchPivot;
        [Tooltip("The gun itself (+Z forward), child of the pitch pivot; kicks back when firing. The working parts and hand targets are in its space.")]
        [SerializeField] private Transform gunRoot;
        [SerializeField] private Transform muzzle;
        [SerializeField] private GameObject muzzleFlash;
        [SerializeField] private GunAnimator parts;

        [Header("Mount")]
        [Tooltip("Degrees the gun turns either side of straight ahead.")]
        [SerializeField] private float yawLimit = 55f;
        [Tooltip("Highest elevation (degrees up).")]
        [SerializeField] private float maxElevation = 18f;
        [Tooltip("Lowest depression (degrees down).")]
        [SerializeField] private float maxDepression = 10f;
        [Tooltip("Where the operator stands: this far behind the pintle (flat).")]
        [SerializeField] private float operatorDistance = 1.05f;
        [Tooltip("The operator's eyes lean this far from their feet (player space) while on the grips.")]
        [SerializeField] private Vector3 eyeLean = new Vector3(0f, 0f, 0.03f);
        [Tooltip("The first-person shoulders move this far (player space, level) while on the grips: hunched forward over the gun, head up.")]
        [SerializeField] private Vector3 shoulderShift = new Vector3(0f, -0.02f, 0.12f);
        [Tooltip("While reloading the operator steps in beside the gun (player space: x right, z forward) to reach the cover and the ammo can.")]
        [SerializeField] private Vector3 reloadStep = new Vector3(-0.12f, 0f, 0.25f);
        [Tooltip("Extra eye lean while reloading: the head goes down over the gun.")]
        [SerializeField] private Vector3 reloadLean = new Vector3(0f, -0.1f, 0.08f);
        [Tooltip("Extra shoulder lean while reloading.")]
        [SerializeField] private Vector3 reloadShoulderShift = new Vector3(0f, 0f, 0.1f);
        [Tooltip("The view looks down at the hands this many degrees while reloading (the gun itself stays where it points).")]
        [SerializeField] private float reloadViewTilt = 15f;

        [Header("Firing")]
        [SerializeField] private float kickBack = 0.012f;
        [SerializeField] private float kickPitch = 0.5f;
        [SerializeField] private float muzzleFlashTime = 0.045f;

        [Header("Ammo")]
        [Tooltip("Points to rearm the gun once every belt is used up.")]
        [SerializeField] private int rearmCost = 1500;

        [System.NonSerialized] private WeaponInstance ammo; // never saved: the editor would otherwise bring it back empty after a script reload
        private WeaponController opWeapons;
        private PlayerHealth opHealth;
        private Camera viewCam;
        private float savedViewFov;
        private Vector3 savedPivot;
        private float reloadBlend; // stepped in beside the gun (the whole reload)
        private float leanBlend;   // leaning in over it, looking down (cover and ammo can; not while racking the handle)
        private float kick;
        private float flashUntil;

        public WeaponDefinition Definition => definition;
        public WeaponInstance Ammo
        {
            get
            {
                if (ammo == null || ammo.Definition != definition) ammo = new WeaponInstance(definition);
                return ammo;
            }
        }
        public GunAnimator Parts => parts;
        public Transform Muzzle => muzzle;
        public Transform YawPivot => yawPivot;
        public Transform PitchPivot => pitchPivot;
        /// <summary>Where the first-person shoulders go, relative to their usual place under the eyes (player space, level).</summary>
        public Vector3 ShoulderShift => shoulderShift + reloadShoulderShift * ReloadLeanAmount;
        /// <summary>0 on the grips, 1 leaning in to reload.</summary>
        public float ReloadLeanAmount => Mathf.SmoothStep(0f, 1f, leanBlend);
        /// <summary>0 on the grips, 1 stepped in beside the gun to reload.</summary>
        public float ReloadStepAmount => Mathf.SmoothStep(0f, 1f, reloadBlend);
        public PlayerController Operator { get; private set; }
        public bool Manned => Operator != null;
        public int RearmCost => rearmCost;
        public float YawLimit => yawLimit;
        public float MaxElevation => maxElevation;
        public float MaxDepression => maxDepression;
        /// <summary>Every belt used up: it needs rearming.</summary>
        public bool NeedsRearm => Ammo.AmmoInMagazine <= 0 && Ammo.ReserveAmmo <= 0;
        /// <summary>Times someone has stepped up to the gun (tests).</summary>
        public int TimesManned { get; private set; }

        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }

        private void OnDisable()
        {
            if (Operator != null) Dismount();
            All.Remove(this);
        }

        private void Awake()
        {
            if (muzzleFlash != null) muzzleFlash.SetActive(false);
        }

        // ------------------------------------------------------------------ interact

        public bool IsHoldRepeat => false;
        public float RepeatInterval => 0f;
        private string GunName => definition != null ? definition.displayName : "gun";

        public bool CanInteract(PlayerController player)
        {
            if (player == null || definition == null) return false;
            if (Operator == player) return true; // step off
            if (Operator != null) return false;
            if (NeedsRearm)
            {
                var points = player.GetComponent<PlayerPoints>();
                return points != null && points.Points >= rearmCost;
            }
            return CanMan(player, out _);
        }

        public string GetPrompt(PlayerController player)
        {
            if (player == null || definition == null) return null;
            if (Operator == player) return $"Press F to leave the {GunName}";
            if (Operator != null) return $"{GunName} in use";
            if (NeedsRearm) return $"Press F to rearm the {GunName} [Cost: {rearmCost}]";
            return CanMan(player, out string why) ? $"Press F to man the {GunName}" : why;
        }

        public void Interact(PlayerController player)
        {
            if (player == null) return;
            if (Operator == player) { Dismount(); return; }
            if (Operator != null) return;
            if (NeedsRearm)
            {
                var points = player.GetComponent<PlayerPoints>();
                if (points != null && points.TrySpend(rearmCost)) Ammo.RefillAll();
                return;
            }
            if (CanMan(player, out _)) Mount(player);
        }

        /// <summary>Online: the other player steps up to the gun or lets go; their PC places and moves them.</summary>
        public void RemoteMan(PlayerController player)
        {
            if (Operator == player) return;
            if (opWeapons != null)
            {
                opWeapons.Fired -= OnFired;
                opWeapons.RemoteMounted(null);
            }
            Operator = player;
            opHealth = null;
            opWeapons = player != null ? player.GetComponent<WeaponController>() : null;
            if (parts != null) { parts.Bind(opWeapons); if (opWeapons == null) parts.Rest(); }
            if (opWeapons == null) return;
            opWeapons.Fired += OnFired;
            opWeapons.RemoteMounted(this);
        }

        public bool CanMan(PlayerController player, out string why)
        {
            why = null;
            var health = player.GetComponent<PlayerHealth>();
            var weapons = player.GetComponent<WeaponController>();
            if (weapons == null || (health != null && (health.IsDowned || health.IsDead)) || weapons.InLastStand) return false;
            if (player.Mount != null) return false;
            if (weapons.MeleeBusy || weapons.ThrowBusy || weapons.ReviveBusy) return false;
            if (player.Motor.Stance != Stance.Standing || player.Motor.IsChangingStance) { why = $"Stand up to man the {GunName}"; return false; }
            return true;
        }

        // ------------------------------------------------------------------ manning

        /// <summary>Steps the player up to the gun.</summary>
        public void Mount(PlayerController player)
        {
            if (player == null || Operator != null) return;
            opWeapons = player.GetComponent<WeaponController>();
            if (opWeapons == null) return;
            opHealth = player.GetComponent<PlayerHealth>();
            Operator = player;
            TimesManned++;
            reloadBlend = 0f; leanBlend = 0f;

            var look = player.Look;
            savedPivot = look.CameraPivot != null ? look.CameraPivot.localPosition : Vector3.zero;
            // the view can turn as far as the gun can (pitch: positive is down)
            look.LimitView(transform.eulerAngles.y, yawLimit, -maxElevation, maxDepression);

            // the arms are drawn by the view camera: give it the main camera's FOV so the hands line up with the real grips
            viewCam = null;
            if (look.CameraPivot != null)
                foreach (var c in look.CameraPivot.GetComponentsInChildren<Camera>(true))
                    if (c != look.Camera) { viewCam = c; break; }
            if (viewCam != null) savedViewFov = viewCam.fieldOfView;

            opWeapons.Mount(this, Ammo);
            if (parts != null) parts.Bind(opWeapons);
            opWeapons.Fired += OnFired;
            if (opHealth != null) opHealth.Downed += OnOperatorDowned;
            player.Mount = this;
            PlaceOperator(player);
            AimAtOperatorView();
        }

        /// <summary>Steps the operator off, just behind the gun, with their own gun back up.</summary>
        public void Dismount()
        {
            var player = Operator;
            if (player == null) return;
            Operator = null;
            if (opWeapons != null) opWeapons.Fired -= OnFired;
            if (opHealth != null) opHealth.Downed -= OnOperatorDowned;
            if (parts != null) { parts.Bind(null); parts.Rest(); }

            var look = player.Look;
            look.ClearViewLimits();
            look.ViewTilt = 0f;
            if (look.CameraPivot != null) look.CameraPivot.localPosition = savedPivot;
            if (viewCam != null) viewCam.fieldOfView = savedViewFov;
            viewCam = null;
            player.Mount = null;

            Quaternion yaw = Quaternion.Euler(0f, player.transform.eulerAngles.y, 0f);
            Vector3 pin = yawPivot != null ? yawPivot.position : transform.position;
            Vector3 step = new Vector3(pin.x, transform.position.y, pin.z) - yaw * Vector3.forward * (operatorDistance + 0.3f);
            player.Motor.Teleport(step, yaw);
            if (opWeapons != null) opWeapons.Dismount();
            opWeapons = null; opHealth = null;
            reloadBlend = 0f; leanBlend = 0f;
        }

        private void OnOperatorDowned() => Dismount();

        public void TickMounted(PlayerController player, in PlayerInputFrame input, float dt)
        {
            if (player != Operator) return;
            if (opHealth != null && (opHealth.IsDowned || opHealth.IsDead)) { Dismount(); return; }
            bool reloading = opWeapons != null && opWeapons.IsReloading;
            reloadBlend = Mathf.MoveTowards(reloadBlend, reloading ? 1f : 0f, dt / 0.35f);
            // the left hand's work on the cover and the can is done by about 3/4 of the way: straighten up to rack the handle
            leanBlend = Mathf.MoveTowards(leanBlend, reloading && opWeapons.ReloadProgress < 0.76f ? 1f : 0f, dt / 0.35f);
            player.Look.ViewTilt = reloadViewTilt * ReloadLeanAmount;
            PlaceOperator(player);
        }

        /// <summary>The operator stands behind the pintle on the line the gun points along, eyes leaning in over the grips.</summary>
        private void PlaceOperator(PlayerController player)
        {
            Quaternion yaw = Quaternion.Euler(0f, player.transform.eulerAngles.y, 0f);
            Vector3 pin = yawPivot != null ? yawPivot.position : transform.position;
            float e = ReloadLeanAmount;
            Vector3 feet = new Vector3(pin.x, transform.position.y, pin.z) - yaw * Vector3.forward * operatorDistance + yaw * (reloadStep * ReloadStepAmount);
            player.Motor.PlaceMounted(feet, yaw);
            var pivot = player.Look.CameraPivot;
            if (pivot != null) pivot.localPosition = savedPivot + eyeLean + reloadLean * e;
        }

        private void AimAtOperatorView()
        {
            if (Operator == null) return;
            if (yawPivot != null) yawPivot.rotation = Quaternion.Euler(0f, Operator.transform.eulerAngles.y, 0f);
            if (pitchPivot != null) pitchPivot.localRotation = Quaternion.Euler(Operator.Look.Pitch, 0f, 0f);
        }

        private void OnFired(WeaponInstance w)
        {
            kick = 1f;
            if (muzzleFlash != null)
            {
                muzzleFlash.SetActive(true);
                muzzleFlash.transform.localRotation = Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
                muzzleFlash.transform.localScale = Vector3.one * Random.Range(0.85f, 1.2f);
                flashUntil = Time.time + muzzleFlashTime;
            }
        }

        private void LateUpdate()
        {
            if (Operator != null)
            {
                // the gun points where the operator aims (their view's own kick and reload tilt aside)
                AimAtOperatorView();
                if (viewCam != null && Operator.Look.Camera != null) viewCam.fieldOfView = Operator.Look.Camera.fieldOfView;
            }
            kick = Mathf.MoveTowards(kick, 0f, Time.deltaTime * 14f);
            if (gunRoot != null)
            {
                float k = kick * kick;
                gunRoot.localPosition = new Vector3(0f, 0f, -kickBack * k);
                gunRoot.localRotation = Quaternion.Euler(-kickPitch * k, 0f, 0f);
            }
            if (muzzleFlash != null && muzzleFlash.activeSelf && Time.time >= flashUntil) muzzleFlash.SetActive(false);
        }
    }
}
