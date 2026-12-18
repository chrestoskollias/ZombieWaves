using System.Collections.Generic;
using UnityEngine;

namespace ZombieWaves.Weapons
{
    /// <summary>
    /// World effects for shooting: bullet trails, impact sparks / blood puffs,
    /// bullet holes and the special weapon's lightning arcs. Uses small pools so
    /// automatic fire does not create garbage. Purely visual.
    /// </summary>
    public class WeaponEffects : MonoBehaviour
    {
        [SerializeField] private WeaponController weapons;
        [SerializeField] private Material tracerMaterial;
        [SerializeField] private Material sparkMaterial;
        [SerializeField] private Material bloodMaterial;
        [SerializeField] private Material bulletHoleMaterial;
        [SerializeField] private Material lightningMaterial;
        [SerializeField] private float tracerLife = 0.06f;
        [SerializeField] private float lightningLife = 0.18f;
        [SerializeField] private int maxBulletHoles = 60;

        private class Timed { public GameObject Go; public float Until; }
        private readonly List<Timed> activeLines = new List<Timed>();
        private readonly Stack<LineRenderer> linePool = new Stack<LineRenderer>();
        private readonly Queue<GameObject> holes = new Queue<GameObject>();
        private ParticleSystem sparks, blood;
        private Transform fxRoot;

        private void Awake()
        {
            fxRoot = new GameObject("~WeaponFX").transform;
            sparks = CreateBurst("ImpactSparks", sparkMaterial, new Color(1f, 0.8f, 0.45f), 0.25f, 4f, 0.04f, 1.5f);
            blood = CreateBurst("ImpactBlood", bloodMaterial, new Color(0.55f, 0.03f, 0.03f), 0.35f, 2.5f, 0.09f, 2.5f);
        }

        private void OnDestroy()
        {
            if (fxRoot != null) Destroy(fxRoot.gameObject);
        }

        private void OnEnable() { if (weapons != null) weapons.Hit += OnHit; }
        private void OnDisable() { if (weapons != null) weapons.Hit -= OnHit; }

        private void Update()
        {
            float now = Time.time;
            for (int i = activeLines.Count - 1; i >= 0; i--)
            {
                if (now < activeLines[i].Until) continue;
                var lr = activeLines[i].Go.GetComponent<LineRenderer>();
                lr.gameObject.SetActive(false);
                linePool.Push(lr);
                activeLines.RemoveAt(i);
            }
        }

        private void OnHit(ShotHit hit)
        {
            var ps = hit.HitDamageable ? blood : sparks;
            if (ps != null)
            {
                var emit = new ParticleSystem.EmitParams
                {
                    position = hit.Point + hit.Normal * 0.02f,
                    applyShapeToPosition = true
                };
                ps.transform.SetPositionAndRotation(hit.Point, Quaternion.LookRotation(hit.Normal.sqrMagnitude > 0f ? hit.Normal : Vector3.up));
                ps.Emit(emit, hit.HitDamageable ? 10 : 14);
            }
            if (!hit.HitDamageable && hit.Collider != null && bulletHoleMaterial != null && hit.Collider.gameObject.isStatic)
                SpawnBulletHole(hit.Point, hit.Normal);
        }

        public void SpawnTracer(Vector3 from, Vector3 to, Color color)
        {
            var lr = GetLine();
            lr.positionCount = 2;
            lr.SetPosition(0, from);
            lr.SetPosition(1, to);
            lr.startWidth = 0.015f; lr.endWidth = 0.008f;
            lr.startColor = new Color(color.r, color.g, color.b, 0.0f);
            lr.endColor = new Color(color.r, color.g, color.b, 0.9f);
            lr.sharedMaterial = tracerMaterial;
            activeLines.Add(new Timed { Go = lr.gameObject, Until = Time.time + tracerLife });
        }

        public void SpawnLightning(List<Vector3> points)
        {
            var lr = GetLine();
            var jagged = new List<Vector3>();
            for (int i = 0; i < points.Count - 1; i++)
            {
                Vector3 a = points[i], b = points[i + 1];
                int segs = Mathf.Clamp(Mathf.CeilToInt(Vector3.Distance(a, b) / 0.6f), 2, 20);
                for (int s = 0; s < segs; s++)
                {
                    Vector3 p = Vector3.Lerp(a, b, s / (float)segs);
                    if (s > 0) p += Random.insideUnitSphere * 0.18f;
                    jagged.Add(p);
                }
            }
            jagged.Add(points[points.Count - 1]);
            lr.positionCount = jagged.Count;
            lr.SetPositions(jagged.ToArray());
            lr.startWidth = 0.06f; lr.endWidth = 0.03f;
            lr.startColor = new Color(0.5f, 0.9f, 1f, 1f);
            lr.endColor = new Color(0.8f, 1f, 1f, 1f);
            lr.sharedMaterial = lightningMaterial != null ? lightningMaterial : tracerMaterial;
            activeLines.Add(new Timed { Go = lr.gameObject, Until = Time.time + lightningLife });
        }

        private LineRenderer GetLine()
        {
            LineRenderer lr;
            if (linePool.Count > 0) lr = linePool.Pop();
            else
            {
                var go = new GameObject("Line");
                go.transform.SetParent(fxRoot, false);
                lr = go.AddComponent<LineRenderer>();
                lr.useWorldSpace = true;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.receiveShadows = false;
                lr.numCapVertices = 2;
            }
            lr.gameObject.SetActive(true);
            return lr;
        }

        private void SpawnBulletHole(Vector3 point, Vector3 normal)
        {
            GameObject hole;
            if (holes.Count >= maxBulletHoles) hole = holes.Dequeue();
            else
            {
                hole = GameObject.CreatePrimitive(PrimitiveType.Quad);
                hole.name = "BulletHole";
                Destroy(hole.GetComponent<Collider>());
                hole.transform.SetParent(fxRoot, false);
                var r = hole.GetComponent<MeshRenderer>();
                r.sharedMaterial = bulletHoleMaterial;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            hole.SetActive(true);
            hole.transform.SetPositionAndRotation(point + normal * 0.01f, Quaternion.LookRotation(-normal) * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f)));
            hole.transform.localScale = Vector3.one * Random.Range(0.06f, 0.09f);
            holes.Enqueue(hole);
        }

        private ParticleSystem CreateBurst(string name, Material mat, Color color, float life, float speed, float size, float gravity)
        {
            var go = new GameObject(name);
            go.transform.SetParent(fxRoot, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.6f, life);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.5f, speed);
            main.startSize = new ParticleSystem.MinMaxCurve(size * 0.5f, size);
            main.startColor = color;
            main.gravityModifier = gravity;
            main.maxParticles = 300;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = ps.emission; emission.enabled = false;
            var shape = ps.shape; shape.enabled = true; shape.shapeType = ParticleSystemShapeType.Cone; shape.angle = 35f; shape.radius = 0.01f;
            var col = ps.colorOverLifetime; col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                         new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return ps;
        }
    }
}
