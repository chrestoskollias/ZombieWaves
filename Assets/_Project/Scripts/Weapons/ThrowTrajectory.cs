using System.Collections.Generic;
using UnityEngine;

namespace ZombieWaves.Weapons
{
    /// <summary>
    /// The aim arc: while a grenade is in your hand a dotted line shows the path it will fly, with a ring
    /// where it first lands. It follows the same physics as the real throw (speed, lift, your movement,
    /// gravity, air drag). The arc turns red as a cooked grenade is about to go off. Visual only.
    /// </summary>
    public class ThrowTrajectory : MonoBehaviour
    {
        [SerializeField] private ThrowController throwing;
        [Tooltip("Longest flight the arc shows, in seconds.")]
        [SerializeField] private float maxTime = 3f;
        [SerializeField] private float step = 1f / 60f;
        [SerializeField] private float lineWidth = 0.025f;
        [SerializeField] private float ringRadius = 0.3f;

        private LineRenderer line, ring;
        private readonly List<Vector3> points = new List<Vector3>(256);
        private const int RingSegments = 32;

        public bool Visible => line != null && line.enabled;
        public Vector3 LandingPoint { get; private set; }
        public bool HasLanding { get; private set; }
        public int PointCount => line != null ? line.positionCount : 0;
        public Color CurrentColor => line != null ? line.startColor : Color.clear;
        /// <summary>How many times the arc was worked out (tests).</summary>
        public int Updates { get; private set; }

        private void Awake()
        {
            if (throwing == null) throwing = GetComponent<ThrowController>();
        }

        private LineRenderer MakeLine(string name, bool loop)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.layer = LayerMask.NameToLayer("Ignore Raycast");
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.loop = loop;
            lr.widthMultiplier = lineWidth;
            lr.numCapVertices = 2;
            lr.textureMode = LineTextureMode.Tile;
            lr.textureScale = new Vector2(1f / Mathf.Max(0.01f, lineWidth * 4f), 1f); // a dot every ~4 line widths
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.sharedMaterial = throwing.Config != null ? throwing.Config.trajectoryMaterial : null;
            lr.alignment = LineAlignment.View;
            lr.enabled = false;
            return lr;
        }

        private void LateUpdate()
        {
            bool show = throwing != null && throwing.HoldingThrowable && throwing.Config != null && throwing.Config.PrefabFor(throwing.ThrowingKind) != null;
            if (!show)
            {
                if (line != null && line.enabled) { line.enabled = false; ring.enabled = false; }
                HasLanding = false;
                return;
            }
            if (line == null) { line = MakeLine("~ThrowArc", false); ring = MakeLine("~ThrowLanding", true); }

            var cfg = throwing.Config;
            var prefab = cfg.PrefabFor(throwing.ThrowingKind);
            var col = prefab.GetComponent<Collider>();
            float radius = col is SphereCollider sc ? sc.radius : col is CapsuleCollider cc ? cc.radius : 0.04f;
            var rb = prefab.GetComponent<Rigidbody>();
            float drag = rb != null ? rb.linearDamping : 0f;

            Updates++;
            throwing.GetRelease(false, out Vector3 p, out Vector3 v, out _);
            float time = maxTime;
            if (throwing.ThrowingKind != ThrowableKind.Molotov)
                time = Mathf.Min(time, throwing.Cooking ? throwing.CookTimeLeft : cfg.FuseFor(throwing.ThrowingKind));
            int mask = ThrowableProjectile.EnvironmentMask | (1 << LayerMask.NameToLayer("Enemy"));

            points.Clear();
            points.Add(p);
            HasLanding = false;
            Vector3 hitNormal = Vector3.up;
            Vector3 g = Physics.gravity;
            for (float t = 0f; t < time; t += step)
            {
                v += g * step;
                v *= 1f / (1f + drag * step);
                Vector3 next = p + v * step;
                Vector3 d = next - p;
                if (Physics.SphereCast(p, radius, d.normalized, out var hit, d.magnitude, mask, QueryTriggerInteraction.Ignore))
                {
                    p = hit.point + hit.normal * 0.01f;
                    points.Add(p);
                    hitNormal = hit.normal;
                    HasLanding = true;
                    break;
                }
                p = next;
                points.Add(p);
            }
            LandingPoint = p;

            // white, turning red as a cooked grenade runs out
            Color c = new Color(1f, 1f, 1f, 0.85f);
            if (throwing.Cooking && cfg.cookFuse > 0f)
            {
                float k = 1f - Mathf.Clamp01(throwing.CookTimeLeft / cfg.cookFuse);
                c = Color.Lerp(c, new Color(1f, 0.2f, 0.1f, 0.95f), k);
            }
            line.startColor = line.endColor = c;
            line.positionCount = points.Count;
            for (int i = 0; i < points.Count; i++) line.SetPosition(i, points[i]);
            line.enabled = true;

            ring.enabled = HasLanding;
            if (HasLanding)
            {
                ring.startColor = ring.endColor = c;
                Vector3 n = hitNormal.normalized;
                Vector3 a = Vector3.Cross(n, Mathf.Abs(n.y) > 0.9f ? Vector3.forward : Vector3.up).normalized;
                Vector3 b = Vector3.Cross(n, a);
                ring.positionCount = RingSegments;
                for (int i = 0; i < RingSegments; i++)
                {
                    float ang = i * Mathf.PI * 2f / RingSegments;
                    ring.SetPosition(i, p + (a * Mathf.Cos(ang) + b * Mathf.Sin(ang)) * ringRadius + n * 0.02f);
                }
            }
        }

        private void OnDisable()
        {
            if (line != null) { line.enabled = false; ring.enabled = false; }
        }
    }
}
