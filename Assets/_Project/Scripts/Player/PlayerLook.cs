using UnityEngine;
using ZombieWaves.Input;

namespace ZombieWaves.Player
{
    /// <summary>
    /// Mouse / stick look. Yaw turns the whole body, pitch tilts the camera pivot.
    /// Also owns the camera field of view (zooms in when aiming down sights)
    /// and weapon recoil kick that recovers over time.
    /// </summary>
    public class PlayerLook : MonoBehaviour
    {
        [SerializeField] private Transform cameraPivot;
        [SerializeField] private Camera playerCamera;
        [SerializeField] private float minPitch = -85f;
        [SerializeField] private float maxPitch = 85f;
        [SerializeField] private float baseFieldOfView = 75f;
        [SerializeField] private float recoilRecoverySpeed = 9f;

        private float pitch;
        private Vector2 recoilOffset;     // x = yaw, y = pitch (degrees, positive pitch = up)
        private float targetFov;
        private float fovBlendSpeed = 10f;

        public float Pitch => pitch;
        public Camera Camera => playerCamera;
        public Transform CameraPivot => cameraPivot;
        /// <summary>Extra downward turn of the view only (degrees), e.g. looking down at your hands while reloading a mounted gun.</summary>
        public float ViewTilt { get; set; }

        // a mounted gun limits how far you can turn
        private bool viewLimited;
        private float yawCentre, yawRange, limitMinPitch, limitMaxPitch;
        public float MinPitch => viewLimited ? limitMinPitch : minPitch;
        public float MaxPitch => viewLimited ? limitMaxPitch : maxPitch;
        public float BaseFieldOfView => baseFieldOfView;

        private void Awake()
        {
            targetFov = baseFieldOfView;
            if (playerCamera != null) playerCamera.fieldOfView = baseFieldOfView;
        }

        /// <param name="sensitivityScale">lower while aiming down sights</param>
        public void Tick(in PlayerInputFrame input, float sensitivityScale, float dt)
        {
            Vector2 d = input.LookDelta * sensitivityScale;
            transform.Rotate(0f, d.x, 0f, Space.Self);
            pitch = Mathf.Clamp(pitch - d.y, MinPitch, MaxPitch);
            ClampYaw();

            recoilOffset = Vector2.Lerp(recoilOffset, Vector2.zero, 1f - Mathf.Exp(-recoilRecoverySpeed * dt));
            if (cameraPivot != null)
                cameraPivot.localRotation = Quaternion.Euler(Mathf.Clamp(pitch - recoilOffset.y, minPitch, maxPitch) + ViewTilt, recoilOffset.x, 0f);

            if (playerCamera != null)
                playerCamera.fieldOfView = Mathf.Lerp(playerCamera.fieldOfView, targetFov, 1f - Mathf.Exp(-fovBlendSpeed * dt));
        }

        /// <summary>Online: the other player's view, as their PC sent it.</summary>
        public void RemoteView(float yaw, float newPitch)
        {
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            pitch = newPitch;
            if (cameraPivot != null) cameraPivot.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        }

        /// <summary>Kick the view. Part of the kick stays (real aim drift), the rest recovers.</summary>
        public void AddRecoil(float upDegrees, float sideDegrees)
        {
            recoilOffset += new Vector2(sideDegrees, upDegrees);
            pitch = Mathf.Clamp(pitch - upDegrees * 0.35f, MinPitch, MaxPitch);
            transform.Rotate(0f, sideDegrees * 0.35f, 0f, Space.Self);
            ClampYaw();
        }

        /// <summary>
        /// Keeps the view within yawRange degrees either side of centreYaw (world) and between the pitches
        /// (positive = down). The view is brought inside the limits at once.
        /// </summary>
        public void LimitView(float centreYaw, float range, float minPitchLimit, float maxPitchLimit)
        {
            viewLimited = true;
            yawCentre = centreYaw; yawRange = Mathf.Max(0f, range);
            limitMinPitch = Mathf.Max(minPitch, minPitchLimit); limitMaxPitch = Mathf.Min(maxPitch, maxPitchLimit);
            pitch = Mathf.Clamp(pitch, MinPitch, MaxPitch);
            ClampYaw();
        }

        public void ClearViewLimits() => viewLimited = false;

        private void ClampYaw()
        {
            if (!viewLimited) return;
            float d = Mathf.DeltaAngle(yawCentre, transform.eulerAngles.y);
            if (Mathf.Abs(d) > yawRange) transform.rotation = Quaternion.Euler(0f, yawCentre + Mathf.Clamp(d, -yawRange, yawRange), 0f);
        }

        public void SetFieldOfView(float fov, float blendSpeed)
        {
            targetFov = fov;
            fovBlendSpeed = Mathf.Max(0.1f, blendSpeed);
        }

        public void ResetFieldOfView(float blendSpeed = 10f) => SetFieldOfView(baseFieldOfView, blendSpeed);

        public void SetLookRotation(float yaw, float newPitch)
        {
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            pitch = Mathf.Clamp(newPitch, MinPitch, MaxPitch);
            ClampYaw();
        }
    }
}
