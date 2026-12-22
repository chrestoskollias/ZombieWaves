using UnityEngine;

namespace ZombieWaves.Weapons
{
    /// <summary>How a gun is reloaded by hand.</summary>
    public enum ReloadStyle
    {
        None,        // no reload animation (wonder weapon)
        Magazine,    // left hand pulls the magazine, stows it, brings a fresh one, seats it, charges the bolt if the gun was run dry
        Shells,      // tube-fed shotgun: one shell at a time from the left hand into the loading port
        BoxAndCover, // M249: open the feed cover, swap the ammo box, lay the belt, close the cover, charge
        Rocket,      // RPG-7: a rocket from the left hand, pushed into the muzzle tail first
        BeltAndCover // M2: open the top cover, swap the ammo can, lay the belt, close the cover, the right hand racks the bolt twice
    }

    /// <summary>
    /// Moves a gun model's working parts so it feels like a real weapon, and says where the hands go.
    /// The bolt carrier or slide snaps back with every shot (a pistol's slide locks back on the last round),
    /// a pump-action's fore-end is racked after each shot and the trigger is pulled.
    /// A reload is choreographed by hand: the left hand takes the magazine out, stows it, brings a fresh one
    /// and seats it, then racks the bolt if the gun was run dry (a tactical reload keeps the round in the chamber).
    /// The magazine, shell or rocket follows the palm while it is held, so the two never come apart.
    /// Hand targets are "palm frames" in gun space (the prefab root: +Z forward, +Y up); the first-person
    /// arms and the third-person body put their palms on them with IK (ArmRig).
    /// Visual only. Sits on the gun model (first-person and third-person copies); the owner calls Bind.
    /// Parts slide along their parent's +Z, which is the back of the gun in the model pack's space.
    /// </summary>
    public class GunAnimator : MonoBehaviour
    {
        [Header("Parts (any can be empty)")]
        [SerializeField] private Transform bolt;      // bolt carrier, slide, cocking handle or pump
        [SerializeField] private Transform magazine;  // magazine, ammo box, ammo can or rocket
        [SerializeField] private Transform trigger;
        [SerializeField] private Transform feedCover; // LMG / HMG: opens on reload
        [SerializeField] private Transform shell;     // shotgun: the shell in the hand (hidden otherwise)

        [Header("Bolt")]
        [SerializeField] private float boltTravel = 0.04f;
        [Tooltip("The bolt moves with every shot (bolt carrier, pistol slide, pump). Off: it only moves when charged on a reload (a cocking handle that doesn't reciprocate).")]
        [SerializeField] private bool cyclesOnShot = true;
        [Tooltip("Seconds after the shot before the bolt starts moving (a pump is racked a moment after the shot).")]
        [SerializeField] private float cycleDelay;
        [Tooltip("Seconds the bolt takes to go back and forward again after a shot.")]
        [SerializeField] private float cycleTime = 0.07f;
        [Tooltip("Pistol style: the slide stays back while the magazine is empty.")]
        [SerializeField] private bool locksWhenEmpty;

        [Header("Magazine")]
        [Tooltip("Direction the magazine comes out, in its parent's space (down its own axis).")]
        [SerializeField] private Vector3 magazineDirection = Vector3.down;
        [SerializeField] private float magazineDrop = 0.22f;
        [Tooltip("Rocket: shown only while one is loaded.")]
        [SerializeField] private bool hideMagazineWhenEmpty;

        [Header("Other")]
        [SerializeField] private float triggerTravel = 0.003f;
        [SerializeField] private float feedCoverAngle = -65f;

        [Header("Hands (palm frames in gun space)")]
        [SerializeField] private ReloadStyle reloadStyle = ReloadStyle.None;
        [SerializeField] private Pose rightGrip = new Pose(Vector3.zero, Quaternion.identity);
        [SerializeField] private HandShape rightShape = HandShape.Grip;
        [SerializeField] private Pose leftSupport = new Pose(new Vector3(0f, -0.03f, 0.2f), Quaternion.identity);
        [SerializeField] private HandShape leftShape = HandShape.Wrap;
        [Tooltip("Left palm on the magazine (or rocket warhead) while it is seated.")]
        [SerializeField] private Pose magazineHand = new Pose(Vector3.zero, Quaternion.identity);
        [Tooltip("Where the old magazine is stowed and the new one comes from: below the screen (gun space).")]
        [SerializeField] private Vector3 pouch = new Vector3(-0.2f, -0.4f, 0f);
        [SerializeField] private Vector3 pouchTilt = new Vector3(0f, 0f, 30f);
        [Tooltip("Palm on the charging handle / slide / bolt with the bolt forward.")]
        [SerializeField] private Pose boltHand = new Pose(Vector3.zero, Quaternion.identity);
        [Tooltip("Which hand racks the bolt at the end of a belt reload (Right on the M2).")]
        [SerializeField] private Side chargeHand = Side.Left;
        [SerializeField] private int chargePulls = 1;
        [Tooltip("Palm on the feed cover with the cover shut.")]
        [SerializeField] private Pose coverHand = new Pose(Vector3.zero, Quaternion.identity);
        [Tooltip("Shotgun: shell lined up behind the loading port, ready to be pushed in (gun space).")]
        [SerializeField] private Pose shellAtPort = new Pose(Vector3.zero, Quaternion.identity);
        [Tooltip("Shotgun: palm on the shell when it sits at the port.")]
        [SerializeField] private Pose shellHand = new Pose(Vector3.zero, Quaternion.identity);
        [SerializeField] private float shellPush = 0.07f;

        [Header("Viewmodel pose while reloading (camera space)")]
        [SerializeField] private Vector3 reloadOffset = new Vector3(-0.03f, -0.04f, -0.02f);
        [SerializeField] private Vector3 reloadEuler = new Vector3(8f, 0f, 22f);
        [Tooltip("Once the magazine is in, the left hand goes up to the bolt / charging handle and back to the fore-end: the gun drops this much further (camera space), so that hand stays clear of the crosshair.")]
        [SerializeField] private Vector3 reloadLateOffset = Vector3.zero;

        private Vector3 boltRest, magRest, triggerRest;
        private Quaternion feedRest, magRestRot;
        private Matrix4x4 magRestG, boltRestG, coverRestG; // part poses in gun space at rest
        private Vector3 magDirG;                            // magazine out direction in gun space
        private WeaponController weapons;
        private float lastShot = -10f;
        private bool rested;
        private float reloadBlend;
        private float presentBlend;
        private float lateBlend;
        [Tooltip("While the left hand works on top of the gun (cocking knob, feed cover) the gun is tipped down and toward it, so the arm stays low (camera space).")]
        [SerializeField] private Vector3 presentOffset = new Vector3(-0.03f, -0.06f, 0.02f);
        [SerializeField] private Vector3 presentEuler = new Vector3(5f, 15f, 35f);
        private bool chargeThisReload;
        private bool wasReloading;

        public bool Bound => weapons != null;
        /// <summary>How far the bolt/slide/pump is back right now (0..1).</summary>
        public float BoltBack { get; private set; }
        /// <summary>How far the magazine is out right now (0 seated, 1 stowed and swapped).</summary>
        public float MagazineOut { get; private set; }
        public float FeedCoverOpen { get; private set; }
        public float TriggerPulled { get; private set; }
        public Transform Bolt => bolt;
        public Transform Magazine => magazine;
        public Transform FeedCover => feedCover;
        public Transform Shell => shell;
        public bool CyclesOnShot => cyclesOnShot;
        public bool LocksWhenEmpty => locksWhenEmpty;
        public ReloadStyle Style => reloadStyle;
        public Side ChargeHand => chargeHand;
        /// <summary>The magazine / shell / rocket is in the left hand right now (it follows the palm).</summary>
        public bool HoldingPart { get; private set; }
        /// <summary>This reload ends by racking the bolt (the gun was run dry).</summary>
        public bool ChargesThisReload => chargeThisReload;
        /// <summary>Pulls of the charging handle on an empty reload; 0 = a bolt-release gun (the hand presses the bolt catch).</summary>
        public int ChargePulls => chargePulls;

        // hand targets in gun space, and how the fingers are bent
        public Pose LeftTarget { get; private set; }
        public Pose RightTarget { get; private set; }
        public HandShape LeftShapeFrom { get; private set; } = HandShape.Wrap;
        public HandShape LeftShapeTo { get; private set; } = HandShape.Wrap;
        public float LeftShapeBlend { get; private set; }
        public HandShape RightShapeFrom { get; private set; } = HandShape.Grip;
        public HandShape RightShapeTo { get; private set; } = HandShape.Grip;
        public float RightShapeBlend { get; private set; }
        /// <summary>0 = hands on the gun as when shooting, 1 = doing the reload.</summary>
        public float ReloadBlend => reloadBlend;
        /// <summary>Palm frames at rest (gun space).</summary>
        public Pose RightGrip => rightGrip;
        public Pose LeftSupport => leftSupport;
        public Pose MagazineHand => magazineHand;

        /// <summary>Gun space (the prefab root).</summary>
        public Transform Space => transform.parent != null ? transform.parent : transform;

        public Vector3 LeftWorldPosition => Space.TransformPoint(LeftTarget.position);
        public Quaternion LeftWorldRotation => Space.rotation * LeftTarget.rotation;
        public Vector3 RightWorldPosition => Space.TransformPoint(RightTarget.position);
        public Quaternion RightWorldRotation => Space.rotation * RightTarget.rotation;

        /// <summary>The viewmodel's extra offset and turn while reloading (camera space), eased in and out.</summary>
        public Vector3 ReloadViewOffset => reloadOffset * Ease(reloadBlend) + reloadLateOffset * (Ease(lateBlend) * Ease(reloadBlend)) + presentOffset * Ease(presentBlend);
        public Vector3 ReloadViewEuler => reloadEuler * Ease(reloadBlend) + presentEuler * Ease(presentBlend);

        private void Awake() => CaptureRest();

        private void CaptureRest()
        {
            if (rested) return;
            rested = true;
            if (bolt != null) { boltRest = bolt.localPosition; boltRestG = ToGun(bolt); }
            if (magazine != null)
            {
                magRest = magazine.localPosition; magRestRot = magazine.localRotation; magRestG = ToGun(magazine);
                magDirG = Space.InverseTransformDirection(magazine.parent.TransformDirection(magazineDirection.normalized)).normalized;
            }
            if (trigger != null) triggerRest = trigger.localPosition;
            if (feedCover != null) { feedRest = feedCover.localRotation; coverRestG = ToGun(feedCover); }
            if (shell != null) shell.gameObject.SetActive(false);
            LeftTarget = leftSupport; RightTarget = rightGrip;
            LeftShapeFrom = LeftShapeTo = leftShape; RightShapeFrom = RightShapeTo = rightShape;
        }

        private Matrix4x4 ToGun(Transform t) => Rigid(Space.worldToLocalMatrix * t.localToWorldMatrix);

        public void Bind(WeaponController controller)
        {
            CaptureRest();
            if (weapons != null) { weapons.Fired -= OnFired; weapons.ReloadStarted -= OnReloadStarted; }
            weapons = controller;
            if (weapons != null) { weapons.Fired += OnFired; weapons.ReloadStarted += OnReloadStarted; }
        }

        private void OnDestroy()
        {
            if (weapons != null) { weapons.Fired -= OnFired; weapons.ReloadStarted -= OnReloadStarted; }
        }

        private void OnFired(WeaponInstance w) => lastShot = Time.time;

        /// <summary>Puts every part and both hand targets back at rest (the gun was let go of, maybe mid-reload).</summary>
        public void Rest()
        {
            CaptureRest();
            reloadBlend = 0f; presentBlend = 0f; lateBlend = 0f;
            BoltBack = 0f; MagazineOut = 0f; FeedCoverOpen = 0f; TriggerPulled = 0f; HoldingPart = false;
            if (bolt != null) bolt.localPosition = boltRest;
            if (trigger != null) trigger.localPosition = triggerRest;
            if (feedCover != null) feedCover.localRotation = feedRest;
            if (magazine != null) { magazine.localPosition = magRest; magazine.localRotation = magRestRot; magazine.gameObject.SetActive(true); }
            if (shell != null) shell.gameObject.SetActive(false);
            LeftTarget = leftSupport; RightTarget = rightGrip;
            LeftShapeFrom = LeftShapeTo = leftShape; LeftShapeBlend = 0f;
            RightShapeFrom = RightShapeTo = rightShape; RightShapeBlend = 0f;
        }

        private void OnReloadStarted(WeaponInstance w)
        {
            // a round still in the chamber: no need to rack the bolt (tactical reload)
            chargeThisReload = w != null && w.AmmoInMagazine <= 0;
        }

        private void LateUpdate()
        {
            if (weapons == null) return;
            var w = weapons.Current;
            float dt = Time.deltaTime;
            bool reloading = weapons.IsReloading;
            float p = weapons.ReloadProgress;
            wasReloading = reloading;
            reloadBlend = Mathf.MoveTowards(reloadBlend, reloading ? 1f : 0f, dt / 0.16f);

            // shot cycle: fast back, a little slower forward
            float since = Time.time - lastShot;
            float cycle = 0f;
            if (cyclesOnShot)
            {
                float t = (since - cycleDelay) / Mathf.Max(0.01f, cycleTime);
                if (t >= 0f && t < 1f) cycle = t < 0.35f ? t / 0.35f : 1f - (t - 0.35f) / 0.65f;
            }
            bool empty = w != null && w.AmmoInMagazine <= 0;
            bool locked = locksWhenEmpty && empty && since >= cycleDelay;

            var c = new Choreo { left = leftSupport, right = rightGrip, leftFrom = leftShape, leftTo = leftShape, rightFrom = rightShape, rightTo = rightShape, magVisible = true };
            if (reloading)
            {
                switch (reloadStyle)
                {
                    case ReloadStyle.Magazine: MagazineReload(p, ref c); break;
                    case ReloadStyle.Shells: ShellReload(p, ref c); break;
                    case ReloadStyle.BoxAndCover: CoverReload(p, ref c, false); break;
                    case ReloadStyle.BeltAndCover: CoverReload(p, ref c, true); break;
                    case ReloadStyle.Rocket: RocketReload(p, ref c); break;
                }
                if (locksWhenEmpty && chargeThisReload) locked = false; // the reload holds the slide (c.charge) until the hand lets it go
            }

            presentBlend = Mathf.MoveTowards(presentBlend, reloading && c.present ? 1f : 0f, dt / 0.18f);
            // the late drop stays as it is while the gun comes back up after the reload (it is scaled by reloadBlend),
            // so the gun rises in one smooth move
            if (reloading) lateBlend = Mathf.MoveTowards(lateBlend, c.late ? 1f : 0f, dt / 0.2f);
            else if (reloadBlend <= 0f) lateBlend = 0f;
            BoltBack = Mathf.Max(cycle, c.charge, locked ? 1f : 0f);
            MagazineOut = c.magOut;
            FeedCoverOpen = c.cover;
            TriggerPulled = since < 0.09f ? 1f : 0f;
            HoldingPart = c.holding;

            if (bolt != null) bolt.localPosition = boltRest + Vector3.forward * (boltTravel * BoltBack);
            if (trigger != null) trigger.localPosition = triggerRest + Vector3.forward * (triggerTravel * TriggerPulled);
            if (feedCover != null) feedCover.localRotation = feedRest * Quaternion.Euler(feedCoverAngle * FeedCoverOpen, 0f, 0f);
            if (magazine != null)
            {
                if (c.magSet) magazine.SetPositionAndRotation(Space.TransformPoint(c.magG.GetColumn(3)), Space.rotation * c.magG.rotation);
                else { magazine.localPosition = magRest; magazine.localRotation = magRestRot; }
                bool show = c.magVisible && !(hideMagazineWhenEmpty && empty && !(reloading && c.magSet));
                if (magazine.gameObject.activeSelf != show) magazine.gameObject.SetActive(show);
            }
            if (shell != null)
            {
                if (c.shellVisible) shell.SetPositionAndRotation(Space.TransformPoint(c.shellG.GetColumn(3)), Space.rotation * c.shellG.rotation);
                if (shell.gameObject.activeSelf != c.shellVisible) shell.gameObject.SetActive(c.shellVisible);
            }

            // hands: blend in and out of the reload so nothing snaps
            float b = Ease(reloadBlend);
            LeftTarget = Lerp(leftSupport, c.left, b);
            RightTarget = Lerp(rightGrip, c.right, b);
            if (reloading && b < 0.999f)
            {
                LeftShapeFrom = leftShape; LeftShapeTo = c.leftBlend > 0.5f ? c.leftTo : c.leftFrom; LeftShapeBlend = b;
                RightShapeFrom = rightShape; RightShapeTo = c.rightBlend > 0.5f ? c.rightTo : c.rightFrom; RightShapeBlend = b;
            }
            else if (reloading)
            {
                LeftShapeFrom = c.leftFrom; LeftShapeTo = c.leftTo; LeftShapeBlend = c.leftBlend;
                RightShapeFrom = c.rightFrom; RightShapeTo = c.rightTo; RightShapeBlend = c.rightBlend;
            }
            else
            {
                LeftShapeFrom = LeftShapeTo = leftShape; LeftShapeBlend = 0f;
                RightShapeFrom = RightShapeTo = rightShape; RightShapeBlend = 0f;
            }
        }

        // ------------------------------------------------------------------ choreography

        private struct Choreo
        {
            public Pose left, right;
            public HandShape leftFrom, leftTo, rightFrom, rightTo;
            public float leftBlend, rightBlend;
            public float charge, magOut, cover;
            public bool magSet, magVisible, holding, shellVisible, present, late;
            public Matrix4x4 magG, shellG;
        }

        private static float Seg(float p, float a, float b) => Mathf.Clamp01((p - a) / (b - a));
        private static float Ease(float t) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t));

        private static Pose Lerp(Pose a, Pose b, float t) =>
            new Pose(Vector3.Lerp(a.position, b.position, t), Quaternion.Slerp(a.rotation, b.rotation, t));

        private static Matrix4x4 M(Pose p) => Matrix4x4.TRS(p.position, p.rotation, Vector3.one);
        private static Pose P(Matrix4x4 m) => new Pose(m.GetColumn(3), m.rotation);
        private static Matrix4x4 Rigid(Matrix4x4 m) => Matrix4x4.TRS(m.GetColumn(3), m.rotation, Vector3.one);

        /// <summary>Hand pose that keeps its grip on a part that has moved from restG to nowG.</summary>
        private static Pose OnPart(Pose handAtRest, Matrix4x4 restG, Matrix4x4 nowG) =>
            P(Rigid(nowG) * Rigid(restG).inverse * M(handAtRest));

        /// <summary>Magazine pose (gun space) out along its axis by d.</summary>
        private Matrix4x4 MagOut(float d) => Matrix4x4.Translate(magDirG * d) * magRestG;

        private Matrix4x4 MagAtPouch() => Matrix4x4.TRS(pouch, magRestG.rotation * Quaternion.Euler(pouchTilt), Vector3.one);

        private static Matrix4x4 Blend(Matrix4x4 a, Matrix4x4 b, float t) =>
            Matrix4x4.TRS(Vector3.Lerp(a.GetColumn(3), b.GetColumn(3), t), Quaternion.Slerp(a.rotation, b.rotation, t), Vector3.one);

        private static void Shape(ref Choreo c, Side s, HandShape from, HandShape to, float t)
        {
            if (s == Side.Left) { c.leftFrom = from; c.leftTo = to; c.leftBlend = t; }
            else { c.rightFrom = from; c.rightTo = to; c.rightBlend = t; }
        }

        private Matrix4x4 BoltBackG()
        {
            Vector3 dir = bolt != null ? Space.InverseTransformDirection(bolt.parent.TransformDirection(Vector3.forward)) : Vector3.back;
            return Matrix4x4.Translate(dir * boltTravel) * boltRestG;
        }

        /// <summary>
        /// The magazine leaves its well, goes down out of sight, a fresh one comes up and is seated.
        /// a..b of p in five equal steps: reach, pull out, stow, bring the new one, seat it.
        /// </summary>
        private void SwapMagazine(float p, float a, float b, ref Choreo c, Pose from, HandShape fromShape)
        {
            float step = (b - a) / 5f;
            float t1 = a + step, t2 = a + 2 * step, t3 = a + 3 * step, t4 = a + 4 * step;
            Matrix4x4 rest = magRestG, outM = MagOut(magazineDrop), pouchM = MagAtPouch();
            Matrix4x4 magToHand = rest.inverse * M(magazineHand);
            c.magSet = true; c.magVisible = true;
            if (p < t1)
            {
                float u = Ease(Seg(p, a, t1));
                c.left = Lerp(from, magazineHand, u);
                c.magG = rest;
                Shape(ref c, Side.Left, fromShape, HandShape.Hold, u);
                return;
            }
            Matrix4x4 mg;
            if (p < t2) { float u = Ease(Seg(p, t1, t2)); mg = Blend(rest, outM, u); c.magOut = 0.5f * u; }
            else if (p < t3) { float u = Ease(Seg(p, t2, t3)); mg = Blend(outM, pouchM, u); c.magOut = 0.5f + 0.5f * u; c.magVisible = u < 0.98f; }
            else if (p < t4) { float u = Ease(Seg(p, t3, t4)); mg = Blend(pouchM, outM, u); c.magOut = 1f - 0.5f * u; }
            else { float u = Ease(Seg(p, t4, b)); mg = Blend(outM, rest, u); c.magOut = 0.5f - 0.5f * u; }
            c.magG = mg;
            c.left = P(mg * magToHand);
            c.holding = true;
            Shape(ref c, Side.Left, HandShape.Hold, HandShape.Hold, 1f);
        }

        /// <summary>
        /// Racks the bolt / slide / charging handle with a hand: reach, pull back, let it fly home.
        /// heldBack: the slide is locked back already (pistol): the hand pulls it from there and lets go.
        /// </summary>
        private Pose Charge(float p, float a, float b, ref Choreo c, Side hand, Pose from, HandShape fromShape, int pulls, bool heldBack)
        {
            Pose atRest = boltHand;
            Pose handBack = OnPart(atRest, boltRestG, BoltBackG());
            float reach = a + (b - a) * 0.3f;
            if (p < reach)
            {
                float u = Ease(Seg(p, a, reach));
                Shape(ref c, hand, fromShape, HandShape.Pinch, u);
                c.charge = heldBack ? 1f : 0f;
                return Lerp(from, heldBack ? handBack : atRest, u);
            }
            float k = Mathf.Clamp01((p - reach) / (b - reach)) * pulls;
            int n = Mathf.Min(pulls - 1, Mathf.FloorToInt(k));
            float q = k - n; // within one pull: back over 0..0.55, snap home 0.55..0.7, hand forward again 0.7..1
            if (n == pulls - 1 && q > 0.7f) q = 0.7f; // after the last pull the hand stays where it let go
            if (q < 0.55f)
            {
                float back = heldBack && n == 0 ? 1f : Ease(q / 0.55f);
                c.charge = back;
                Shape(ref c, hand, HandShape.Pinch, HandShape.Pinch, 1f);
                return Lerp(atRest, handBack, back);
            }
            if (q < 0.7f)
            {
                float u = Ease((q - 0.55f) / 0.15f);
                c.charge = 1f - u;
                Shape(ref c, hand, HandShape.Pinch, HandShape.Relaxed, u);
                return handBack;
            }
            float r = Ease((q - 0.7f) / 0.3f);
            c.charge = 0f;
            Shape(ref c, hand, HandShape.Relaxed, HandShape.Pinch, r);
            return Lerp(handBack, atRest, r);
        }

        private void MagazineReload(float p, ref Choreo c)
        {
            const float swapEnd = 0.62f;
            bool slideHeld = locksWhenEmpty && chargeThisReload;
            if (slideHeld) c.charge = 1f; // the slide stays locked back while the magazine is changed
            if (p < swapEnd) { SwapMagazine(p, 0f, swapEnd, ref c, leftSupport, leftShape); return; }
            c.late = true; // the magazine is in: the left hand now works higher on the gun
            Pose seated = magazineHand;
            if (chargeThisReload && bolt != null)
            {
                // a palm slap on the base of the magazine, then rack the bolt / slide
                const float slapEnd = 0.66f, chargeEnd = 0.9f;
                if (p < slapEnd)
                {
                    float u = Seg(p, swapEnd, slapEnd);
                    c.left = new Pose(seated.position + magDirG * (0.012f * Mathf.Sin(u * Mathf.PI)), seated.rotation);
                    Shape(ref c, Side.Left, HandShape.Hold, HandShape.Flat, Ease(u * 2f));
                    return;
                }
                Pose handBack = OnPart(boltHand, boltRestG, BoltBackG());
                if (chargeHand == Side.Right)
                {
                    // the left hand goes back to the fore-end while the right lets go of the grip and racks the handle
                    float l = Ease(Seg(p, slapEnd, 0.78f));
                    c.left = Lerp(seated, leftSupport, l);
                    Shape(ref c, Side.Left, HandShape.Flat, leftShape, l);
                    const float rackStart = 0.68f, rackEnd = 0.92f;
                    if (p < rackStart) return;
                    if (p < rackEnd) { c.right = Charge(p, rackStart, rackEnd, ref c, Side.Right, rightGrip, rightShape, chargePulls, slideHeld); return; }
                    float g = Ease(Seg(p, rackEnd, 1f));
                    c.charge = 0f;
                    c.right = Lerp(handBack, rightGrip, g);
                    Shape(ref c, Side.Right, HandShape.Relaxed, rightShape, g);
                    return;
                }
                if (chargePulls <= 0)
                {
                    // bolt release: the left thumb / palm presses the bolt catch on the side of the receiver
                    if (p < 0.82f)
                    {
                        float u = Seg(p, slapEnd, 0.82f);
                        float reachT = Ease(Mathf.Clamp01(u / 0.55f));
                        float press = u > 0.55f ? Mathf.Sin((u - 0.55f) / 0.45f * Mathf.PI) : 0f;
                        c.left = Lerp(seated, boltHand, reachT);
                        c.left = new Pose(c.left.position + Vector3.right * (0.006f * press), c.left.rotation);
                        Shape(ref c, Side.Left, HandShape.Flat, HandShape.Relaxed, reachT);
                        return;
                    }
                    float back = Ease(Seg(p, 0.82f, 0.97f));
                    c.left = Lerp(boltHand, leftSupport, back);
                    Shape(ref c, Side.Left, HandShape.Relaxed, leftShape, back);
                    return;
                }
                if (p < chargeEnd) { c.present = true; c.left = Charge(p, slapEnd, chargeEnd, ref c, Side.Left, seated, HandShape.Flat, chargePulls, slideHeld); return; }
                float v = Ease(Seg(p, chargeEnd, 1f));
                c.charge = 0f;
                c.left = Lerp(handBack, leftSupport, v);
                Shape(ref c, Side.Left, HandShape.Relaxed, leftShape, v);
            }
            else
            {
                // tactical reload: a tap on the magazine to make sure it's seated, then back on the gun
                const float tapEnd = 0.7f;
                if (p < tapEnd)
                {
                    float u = Seg(p, swapEnd, tapEnd);
                    c.left = new Pose(seated.position + magDirG * (0.015f * Mathf.Sin(u * Mathf.PI)), seated.rotation);
                    Shape(ref c, Side.Left, HandShape.Hold, HandShape.Flat, Ease(u * 2f));
                    return;
                }
                float v = Ease(Seg(p, tapEnd, 0.95f));
                c.left = Lerp(seated, leftSupport, v);
                Shape(ref c, Side.Left, HandShape.Flat, leftShape, v);
            }
        }

        /// <summary>One shell per call of the reload (the progress starts again for every shell).</summary>
        private void ShellReload(float p, ref Choreo c)
        {
            Matrix4x4 port = M(shellAtPort);
            Matrix4x4 shellToHand = port.inverse * M(shellHand);
            Matrix4x4 pushed = Matrix4x4.Translate(shellAtPort.rotation * Vector3.forward * shellPush) * port;
            Matrix4x4 pouchM = Matrix4x4.TRS(pouch, shellAtPort.rotation * Quaternion.Euler(pouchTilt), Vector3.one);
            Pose below = new Pose(shellHand.position + Vector3.down * 0.05f + Vector3.back * 0.02f, shellHand.rotation);
            if (p < 0.3f)
            {
                float u = Ease(Seg(p, 0f, 0.3f));
                c.left = Lerp(below, P(pouchM * shellToHand), u);
                Shape(ref c, Side.Left, HandShape.Relaxed, HandShape.Hold, u);
                return;
            }
            if (p >= 0.85f)
            {
                float u = Ease(Seg(p, 0.85f, 1f));
                c.left = Lerp(P(pushed * shellToHand), below, u);
                Shape(ref c, Side.Left, HandShape.Hold, HandShape.Relaxed, u);
                return;
            }
            Matrix4x4 sg = p < 0.62f ? Blend(pouchM, port, Ease(Seg(p, 0.3f, 0.62f))) : Blend(port, pushed, Ease(Seg(p, 0.62f, 0.85f)));
            c.shellVisible = true; c.shellG = sg; c.holding = true;
            c.left = P(sg * shellToHand);
            Shape(ref c, Side.Left, HandShape.Hold, HandShape.Hold, 1f);
        }

        /// <summary>Cover pose (gun space) opened by 0..1 about its hinge.</summary>
        private Matrix4x4 CoverAt(float open)
        {
            if (feedCover == null) return Matrix4x4.identity;
            Matrix4x4 parentG = Space.worldToLocalMatrix * feedCover.parent.localToWorldMatrix;
            return Rigid(parentG * Matrix4x4.TRS(feedCover.localPosition, feedRest * Quaternion.Euler(feedCoverAngle * open, 0f, 0f), Vector3.one));
        }

        private Pose OnCover(float open) => OnPart(coverHand, coverRestG, CoverAt(open));

        /// <summary>
        /// M249 (box) and M2 (can): open the feed cover, swap the ammo, lay the belt on the tray, shut the cover, charge.
        /// </summary>
        private void CoverReload(float p, ref Choreo c, bool rightHandCharges)
        {
            Pose tray = new Pose(coverHand.position + Vector3.down * 0.02f, coverHand.rotation);
            c.present = p < 0.16f || (p > 0.6f && p < 0.8f); // gun tipped toward the left hand while it works the cover
            if (p < 0.08f)
            {
                float u = Ease(Seg(p, 0f, 0.08f));
                c.left = Lerp(leftSupport, OnCover(0f), u);
                Shape(ref c, Side.Left, leftShape, HandShape.Pinch, u);
                return;
            }
            if (p < 0.16f)
            {
                c.cover = Ease(Seg(p, 0.08f, 0.16f));
                c.left = OnCover(c.cover);
                Shape(ref c, Side.Left, HandShape.Pinch, HandShape.Pinch, 1f);
                return;
            }
            c.cover = 1f;
            if (p < 0.6f) { SwapMagazine(p, 0.16f, 0.6f, ref c, OnCover(1f), HandShape.Pinch); return; }
            if (p < 0.66f)
            {
                float u = Ease(Seg(p, 0.6f, 0.66f));
                c.left = Lerp(magazineHand, tray, u); // lay the first round of the belt on the feed tray
                Shape(ref c, Side.Left, HandShape.Hold, HandShape.Pinch, u);
                return;
            }
            if (p < 0.71f)
            {
                float u = Ease(Seg(p, 0.66f, 0.71f));
                c.left = Lerp(tray, OnCover(1f), u);
                Shape(ref c, Side.Left, HandShape.Pinch, HandShape.Flat, u);
                return;
            }
            if (p < 0.78f)
            {
                float u = Ease(Seg(p, 0.71f, 0.78f));
                c.cover = 1f - u;
                c.left = OnCover(c.cover);
                Shape(ref c, Side.Left, HandShape.Flat, HandShape.Flat, 1f);
                return;
            }
            c.cover = 0f;
            Pose handBack = OnPart(boltHand, boltRestG, BoltBackG());
            // M249 (open bolt): with rounds still on the old belt the bolt is already held back, so only an empty gun
            // is charged. The M2 (closed bolt) is always charged to chamber the new belt.
            if (!rightHandCharges && !chargeThisReload)
            {
                float u = Ease(Seg(p, 0.78f, 0.9f));
                c.left = Lerp(OnCover(0f), leftSupport, u);
                Shape(ref c, Side.Left, HandShape.Flat, leftShape, u);
                return;
            }
            if (rightHandCharges || chargeHand == Side.Right)
            {
                float u = Ease(Seg(p, 0.78f, 0.88f));
                c.left = Lerp(OnCover(0f), leftSupport, u);
                Shape(ref c, Side.Left, HandShape.Flat, leftShape, u);
                if (bolt == null) return;
                if (p < 0.95f) { c.right = Charge(p, 0.78f, 0.95f, ref c, Side.Right, rightGrip, rightShape, Mathf.Max(1, chargePulls), false); return; }
                float v = Ease(Seg(p, 0.95f, 1f));
                c.right = Lerp(handBack, rightGrip, v);
                Shape(ref c, Side.Right, HandShape.Relaxed, rightShape, v);
                return;
            }
            if (bolt != null && p < 0.93f) { c.left = Charge(p, 0.78f, 0.93f, ref c, Side.Left, OnCover(0f), HandShape.Flat, Mathf.Max(1, chargePulls), false); return; }
            float w = Ease(Seg(p, 0.93f, 1f));
            c.left = Lerp(bolt != null ? handBack : OnCover(0f), leftSupport, w);
            Shape(ref c, Side.Left, HandShape.Relaxed, leftShape, w);
        }

        /// <summary>RPG-7: a rocket from below, lined up with the muzzle and pushed in tail first.</summary>
        /// <summary>
        /// RPG-7: the launcher is stood up in front of you (reloadEuler), the right hand lets go of the trigger grip and
        /// steadies the tube under the muzzle (boltHand), the left takes a rocket from the bag, lifts it over the muzzle,
        /// lines its tail up and lowers it in until the warhead seats; then both hands go back to the grips.
        /// </summary>
        private void RocketReload(float p, ref Choreo c)
        {
            Matrix4x4 rest = magRestG, outM = MagOut(magazineDrop), highM = MagOut(magazineDrop + 0.05f), pouchM = MagAtPouch();
            Matrix4x4 rocketToHand = rest.inverse * M(magazineHand);
            bool steady = boltHand.position != Vector3.zero; // a launcher has no bolt: boltHand is where the right hand steadies the tube

            // right hand: to the tube during the first fifth, back to the grip over the last
            if (steady)
            {
                if (p < 0.2f) { float r = Ease(Seg(p, 0f, 0.2f)); c.right = Lerp(rightGrip, boltHand, r); Shape(ref c, Side.Right, rightShape, HandShape.Wrap, r); }
                else if (p < 0.86f) { c.right = boltHand; Shape(ref c, Side.Right, HandShape.Wrap, HandShape.Wrap, 1f); }
                else { float r = Ease(Seg(p, 0.86f, 1f)); c.right = Lerp(boltHand, rightGrip, r); Shape(ref c, Side.Right, HandShape.Wrap, rightShape, r); }
            }

            c.magSet = true;
            if (p < 0.25f)
            {
                float u = Ease(Seg(p, 0f, 0.25f));
                c.left = Lerp(leftSupport, P(pouchM * rocketToHand), u);
                Shape(ref c, Side.Left, leftShape, HandShape.Hold, u);
                c.magVisible = false; c.magG = pouchM; c.magOut = 1f;
                return;
            }
            if (p < 0.84f)
            {
                Matrix4x4 mg;
                if (p < 0.5f) { float u = Ease(Seg(p, 0.25f, 0.5f)); mg = Blend(pouchM, highM, u); c.magOut = 1f - 0.4f * u; }      // up and over the muzzle
                else if (p < 0.6f) { float u = Ease(Seg(p, 0.5f, 0.6f)); mg = Blend(highM, outM, u); c.magOut = 0.6f - 0.1f * u; } // tail into the mouth
                else { float u = Ease(Seg(p, 0.6f, 0.84f)); mg = Blend(outM, rest, u); c.magOut = 0.5f - 0.5f * u; }              // lowered in until it seats
                c.magVisible = true; c.magG = mg; c.holding = true;
                c.left = P(mg * rocketToHand);
                Shape(ref c, Side.Left, HandShape.Hold, HandShape.Hold, 1f);
                return;
            }
            c.magSet = false;
            float v = Ease(Seg(p, 0.84f, 1f));
            c.left = Lerp(magazineHand, leftSupport, v);
            Shape(ref c, Side.Left, HandShape.Hold, leftShape, v);
        }
    }
}
