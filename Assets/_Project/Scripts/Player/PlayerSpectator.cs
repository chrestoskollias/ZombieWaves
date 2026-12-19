using System.Collections.Generic;
using UnityEngine;

namespace ZombieWaves.Player
{
    /// <summary>
    /// Spectator mode after bleeding out: your body and gun disappear, you stop colliding,
    /// and your camera follows a teammate from over their shoulder. Fire switches to the next
    /// teammate. A revive (teammate buying one at the Revive machine, or a new game) brings you back.
    /// </summary>
    public class PlayerSpectator : MonoBehaviour
    {
        [SerializeField] private PlayerController player;
        [SerializeField] private PlayerHealth health;
        [SerializeField] private float followDistance = 2.4f;
        [SerializeField] private float followHeight = 0.5f;
        [SerializeField] private LayerMask cameraBlockMask = 1; // Default layer: walls and floors

        private readonly List<Renderer> hidden = new List<Renderer>();
        private CharacterController controller;
        private Transform cam;
        private Vector3 camLocalPos;
        private Quaternion camLocalRot;
        private int targetIndex;

        public bool IsSpectating { get; private set; }
        public PlayerHealth Target { get; private set; }
        public Transform CameraTransform => cam;

        private void Awake()
        {
            if (player == null) player = GetComponent<PlayerController>();
            if (health == null) health = GetComponent<PlayerHealth>();
            controller = GetComponent<CharacterController>();
        }

        private void OnEnable()
        {
            if (health == null) return;
            health.BledOut += Begin;
            health.Revived += End;
        }

        private void OnDisable()
        {
            if (health == null) return;
            health.BledOut -= Begin;
            health.Revived -= End;
            if (IsSpectating) End();
        }

        private void Begin()
        {
            if (IsSpectating) return;
            IsSpectating = true;
            cam = player != null && player.Look.Camera != null ? player.Look.Camera.transform : null;
            if (cam != null) { camLocalPos = cam.localPosition; camLocalRot = cam.localRotation; }
            hidden.Clear();
            foreach (var r in GetComponentsInChildren<Renderer>(false))
                if (r.enabled) { r.enabled = false; hidden.Add(r); }
            if (controller != null) controller.enabled = false;
            Target = null;
            PickTarget(0);
        }

        private void End()
        {
            if (!IsSpectating) return;
            IsSpectating = false;
            foreach (var r in hidden) if (r != null) r.enabled = true;
            hidden.Clear();
            if (controller != null) controller.enabled = true;
            if (cam != null) { cam.localPosition = camLocalPos; cam.localRotation = camLocalRot; }
            Target = null;
        }

        /// <summary>Picks the next teammate who is still in the game (standing or downed).</summary>
        private void PickTarget(int step)
        {
            var list = PlayerHealth.All;
            int n = list.Count;
            if (n == 0) { Target = null; return; }
            int start = Target != null ? list.IndexOf(Target) : targetIndex;
            for (int k = 1; k <= n; k++)
            {
                int i = ((start + (step == 0 ? k - 1 : k)) % n + n) % n;
                var p = list[i];
                if (p == null || p == health || p.IsDead) continue;
                Target = p;
                targetIndex = i;
                return;
            }
            Target = null;
        }

        private void LateUpdate()
        {
            if (!IsSpectating || cam == null) return;
            if (Target == null || Target.IsDead || !Target.isActiveAndEnabled) PickTarget(0);
            if (player != null && player.LastInput.FirePressed) PickTarget(1);
            if (Target == null) return;

            Transform t = Target.transform;
            Vector3 head = t.position + Vector3.up * (Target.IsDowned ? 0.6f : 1.6f);
            Vector3 fwd = Vector3.ProjectOnPlane(t.forward, Vector3.up).normalized;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            Vector3 wanted = head - fwd * followDistance + Vector3.up * followHeight;
            Vector3 dir = wanted - head;
            float dist = dir.magnitude;
            if (Physics.SphereCast(head, 0.2f, dir / dist, out var hit, dist, cameraBlockMask, QueryTriggerInteraction.Ignore))
                wanted = head + dir / dist * Mathf.Max(0.3f, hit.distance - 0.05f);
            cam.position = wanted;
            cam.rotation = Quaternion.LookRotation(head + fwd * 2f - wanted, Vector3.up);
        }
    }
}
