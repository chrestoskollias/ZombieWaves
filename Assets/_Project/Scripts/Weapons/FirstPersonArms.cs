using UnityEngine;

namespace ZombieWaves.Weapons
{
    /// <summary>
    /// The arms and gloved hands you see in first person (Survivalist pack FPS arms).
    /// Every frame, after the gun has been posed, two-bone IK puts the palms where the gun wants them
    /// (GunAnimator: grip and fore-end, or the steps of a reload) and the fingers curl round what they hold.
    /// The right hand takes the knife while slashing, the left hand holds a grenade while throwing.
    /// Purely visual, local player only, drawn by the viewmodel camera.
    /// </summary>
    [DefaultExecutionOrder(200)] // after the viewmodel, the gun's working parts, the knife and the grenade have moved
    public class FirstPersonArms : MonoBehaviour
    {
        [SerializeField] private WeaponViewmodel viewmodel;
        [SerializeField] private WeaponController weapons;
        [SerializeField] private MeleeController melee;
        [SerializeField] private ThrowController throwing;
        [Tooltip("Arms prefab: the Survivalist skeleton with only the FPS arm meshes (built by FirstPersonArmsBuilder).")]
        [SerializeField] private GameObject armsPrefab;
        [Tooltip("Shoulder midpoint relative to the camera.")]
        [SerializeField] private Vector3 shoulderCentre = new Vector3(0f, -0.2f, -0.12f);
        [Tooltip("How much the shoulders follow the gun when it moves (recoil, sway, lowering).")]
        [SerializeField, Range(0f, 1f)] private float shoulderFollow = 0.35f;

        // knife: palm on the handle (knife space: blade +Z, handle at the origin)
        [SerializeField] private Vector3 knifePalm = new Vector3(0f, 0.017f, -0.045f);
        [SerializeField] private Vector3 knifePalmEuler = new Vector3(0f, 90f, -90f);
        // grenade in the left palm (grenade space)
        [SerializeField] private Vector3 grenadePalmOffset = new Vector3(0f, -0.04f, 0f);

        private Transform armsRoot;
        private Vector3 rigToShoulders;    // shoulder midpoint in rig space
        private ArmRig rig;
        private Renderer[] renderers;
        private bool shown = true;

        public ArmRig Rig => rig;
        public Transform ArmsRoot => armsRoot;
        public bool Visible => shown && armsRoot != null && armsRoot.gameObject.activeSelf;

        private void Awake()
        {
            if (viewmodel == null) viewmodel = GetComponent<WeaponViewmodel>();
            if (weapons == null) weapons = GetComponentInParent<WeaponController>();
            if (armsPrefab == null) return;
            var go = Instantiate(armsPrefab, transform);
            go.name = "FP_Arms";
            armsRoot = go.transform;
            int layer = LayerMask.NameToLayer("Viewmodel");
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) if (layer >= 0) t.gameObject.layer = layer;
            renderers = go.GetComponentsInChildren<Renderer>(true);
            foreach (var r in renderers)
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (r is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = true; // bounds follow the IK, never culled by mistake
            }
            rig = new ArmRig(armsRoot);
            if (!rig.Valid) { Debug.LogError("[FirstPersonArms] arm bones not found"); rig = null; return; }
            var ul = rig.Upper(Side.Left); var ur = rig.Upper(Side.Right);
            rigToShoulders = armsRoot.InverseTransformPoint((ul.position + ur.position) * 0.5f);
            armsRoot.localRotation = Quaternion.identity;
            armsRoot.localPosition = shoulderCentre - rigToShoulders;
        }

        private void LateUpdate()
        {
            if (rig == null) return;
            var parts = viewmodel != null ? viewmodel.GunParts : null;
            bool knifeOut = viewmodel != null && viewmodel.KnifeVisible;
            Transform grenade = viewmodel != null ? viewmodel.HeldThrowable : null;
            bool gun = parts != null && viewmodel.GunModel != null && viewmodel.GunModel.gameObject.activeInHierarchy;
            // manning a mounted gun: the hands go on the real gun in the world (the view camera matches the main camera's FOV meanwhile)
            var mounted = weapons != null ? weapons.Mounted : null;
            if (mounted != null)
            {
                parts = mounted.Parts;
                gun = parts != null && !weapons.CameraBehindPlayer;
                knifeOut = false; grenade = null;
            }
            bool show = (gun || knifeOut || grenade != null) && (viewmodel == null || !viewmodel.ModelHiddenForScope);
            if (show != shown)
            {
                shown = show;
                foreach (var r in renderers) if (r != null) r.enabled = show;
            }
            if (!show) return;

            // shoulders: fixed under the eyes, drifting a little with the gun so the arms aren't stretched by recoil or sway
            Vector3 follow = Vector3.zero;
            if (gun && mounted == null)
            {
                Vector3 g = transform.InverseTransformPoint(viewmodel.GunModel.position);
                follow = Vector3.ClampMagnitude(g - viewmodel.RestGunPosition, 0.25f) * shoulderFollow;
                follow.y = Mathf.Max(follow.y, -0.06f); // lowering the gun: the hands go down, the shoulders don't sink
            }
            if (mounted != null)
            {
                // on a mounted gun the shoulders stay level under the eyes (looking down doesn't swing them), hunched in over the grips
                Quaternion level = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
                armsRoot.localPosition = transform.InverseTransformPoint(transform.position + level * (shoulderCentre + mounted.ShoulderShift)) - rigToShoulders;
            }
            else armsRoot.localPosition = shoulderCentre - rigToShoulders + follow;
            rig.ResetToBind();

            Vector3 up = transform.up, right = transform.right, fwd = transform.forward;
            Vector3 shoulderL = rig.Upper(Side.Left).position, shoulderR = rig.Upper(Side.Right).position;
            // elbows down and a little out
            Vector3 hintL = shoulderL + (-right * 0.25f - up * 0.45f + fwd * 0.1f);
            Vector3 hintR = shoulderR + (right * 0.25f - up * 0.45f + fwd * 0.1f);

            // right hand
            if (knifeOut)
            {
                Transform k = viewmodel.Knife;
                rig.Solve(Side.Right, k.TransformPoint(knifePalm), k.rotation * Quaternion.Euler(knifePalmEuler), hintR);
                rig.SetFingers(Side.Right, HandShape.Wrap, HandShape.Wrap, 0f);
            }
            else if (gun)
            {
                rig.Solve(Side.Right, parts.RightWorldPosition, parts.RightWorldRotation, hintR);
                rig.SetFingers(Side.Right, parts.RightShapeFrom, parts.RightShapeTo, parts.RightShapeBlend, parts.TriggerPulled);
            }

            // left hand
            if (grenade != null)
            {
                // palm under the grenade, fingers round it
                Vector3 c = grenade.position + transform.TransformDirection(grenadePalmOffset);
                Quaternion palm = Quaternion.LookRotation(right * 0.3f + fwd, up);
                rig.Solve(Side.Left, c, palm, hintL);
                rig.SetFingers(Side.Left, HandShape.Hold, HandShape.Hold, 0f);
            }
            else if (gun)
            {
                rig.Solve(Side.Left, parts.LeftWorldPosition, parts.LeftWorldRotation, hintL);
                rig.SetFingers(Side.Left, parts.LeftShapeFrom, parts.LeftShapeTo, parts.LeftShapeBlend);
            }
        }
    }
}
