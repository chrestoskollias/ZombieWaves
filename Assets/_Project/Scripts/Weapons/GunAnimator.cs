using UnityEngine;

namespace ZombieWaves.Weapons
{
    /// <summary>
    /// Moves a gun model's working parts so it feels like a real weapon:
    /// the bolt carrier or slide snaps back with every shot (a pistol's slide locks back on the last round),
    /// a pump-action's fore-end is racked after each shot, the trigger is pulled,
    /// and on a reload the magazine drops out, a fresh one goes in and the bolt is charged.
    /// The LMG's feed cover opens for the new belt.
    /// Visual only. Sits on the gun model (first-person and third-person copies); the owner calls Bind.
    /// Parts slide along their parent's +Z, which is the back of the gun in the model pack's space.
    /// </summary>
    public class GunAnimator : MonoBehaviour
    {
        [Header("Parts (any can be empty)")]
        [SerializeField] private Transform bolt;      // bolt carrier, slide, cocking handle or pump
        [SerializeField] private Transform magazine;
        [SerializeField] private Transform trigger;
        [SerializeField] private Transform feedCover; // LMG: opens on reload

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
        [Tooltip("Direction the magazine drops, in its parent's space (down its own axis).")]
        [SerializeField] private Vector3 magazineDirection = Vector3.down;
        [SerializeField] private float magazineDrop = 0.22f;

        [Header("Other")]
        [SerializeField] private float triggerTravel = 0.003f;
        [SerializeField] private float feedCoverAngle = -65f;

        private Vector3 boltRest, magRest, triggerRest;
        private Quaternion feedRest;
        private WeaponController weapons;
        private float lastShot = -10f;
        private bool rested;

        public bool Bound => weapons != null;
        /// <summary>How far the bolt/slide/pump is back right now (0..1).</summary>
        public float BoltBack { get; private set; }
        /// <summary>How far the magazine is out right now (0 seated, 1 fully out and hidden).</summary>
        public float MagazineOut { get; private set; }
        public float FeedCoverOpen { get; private set; }
        public float TriggerPulled { get; private set; }
        public Transform Bolt => bolt;
        public Transform Magazine => magazine;
        public Transform FeedCover => feedCover;
        public bool CyclesOnShot => cyclesOnShot;
        public bool LocksWhenEmpty => locksWhenEmpty;

        private void Awake() => CaptureRest();

        private void CaptureRest()
        {
            if (rested) return;
            rested = true;
            if (bolt != null) boltRest = bolt.localPosition;
            if (magazine != null) magRest = magazine.localPosition;
            if (trigger != null) triggerRest = trigger.localPosition;
            if (feedCover != null) feedRest = feedCover.localRotation;
        }

        public void Bind(WeaponController controller)
        {
            CaptureRest();
            if (weapons != null) weapons.Fired -= OnFired;
            weapons = controller;
            if (weapons != null) weapons.Fired += OnFired;
        }

        private void OnDestroy()
        {
            if (weapons != null) weapons.Fired -= OnFired;
        }

        private void OnFired(WeaponInstance w) => lastShot = Time.time;

        private void LateUpdate()
        {
            if (weapons == null) return;
            var w = weapons.Current;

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

            // reload: magazine out, fresh one in, then charge the bolt
            float magOut = 0f, charge = 0f, cover = 0f;
            if (weapons.IsReloading && magazine != null)
            {
                float p = weapons.ReloadProgress;
                magOut = p < 0.12f ? 0f : p < 0.32f ? Smooth((p - 0.12f) / 0.2f) : p < 0.55f ? 1f : p < 0.75f ? 1f - Smooth((p - 0.55f) / 0.2f) : 0f;
                cover = p < 0.1f ? Smooth(p / 0.1f) : p < 0.85f ? 1f : 1f - Smooth((p - 0.85f) / 0.1f);
                if (locksWhenEmpty) { if (p >= 0.8f) locked = false; } // slide release at the end
                else charge = p > 0.8f && p < 0.97f ? Mathf.Sin((p - 0.8f) / 0.17f * Mathf.PI) : 0f;
            }
            BoltBack = Mathf.Max(cycle, charge, locked ? 1f : 0f);
            MagazineOut = magOut;
            FeedCoverOpen = cover;
            TriggerPulled = since < 0.09f ? 1f : 0f;

            if (bolt != null) bolt.localPosition = boltRest + Vector3.forward * (boltTravel * BoltBack);
            if (trigger != null) trigger.localPosition = triggerRest + Vector3.forward * (triggerTravel * TriggerPulled);
            if (magazine != null)
            {
                magazine.localPosition = magRest + magazineDirection.normalized * (magazineDrop * magOut);
                bool show = magOut < 0.98f; // out of sight at the bottom of the swap
                if (magazine.gameObject.activeSelf != show) magazine.gameObject.SetActive(show);
            }
            if (feedCover != null) feedCover.localRotation = feedRest * Quaternion.Euler(feedCoverAngle * cover, 0f, 0f);
        }

        private static float Smooth(float t) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t));
    }
}
