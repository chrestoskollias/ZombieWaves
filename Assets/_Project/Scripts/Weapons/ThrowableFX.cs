using UnityEngine;

namespace ZombieWaves.Weapons
{
    /// <summary>
    /// The look of grenades going off, built from particle systems at runtime (no extra assets):
    /// explosion fireball, smoke and sparks; molotov glass and flames; flashbang burst; a flickering light.
    /// Purely visual.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class ThrowableFX
    {
        public static void Explosion(Vector3 point, ThrowablesConfig cfg)
        {
            var root = new GameObject("~FragExplosion");
            root.transform.position = point + Vector3.up * 0.2f;

            // fireball
            var fire = Burst(root.transform, "Fireball", cfg.fireMaterial, 28, new Vector2(0.25f, 0.55f), new Vector2(1.2f, 2.6f), new Vector2(2f, 7f), 0.6f);
            Gradient(fire, new Color(1f, 0.95f, 0.7f), new Color(1f, 0.55f, 0.15f), new Color(0.6f, 0.15f, 0.05f));
            SizeOverLife(fire, 0.6f, 1.3f);
            // smoke that rises and spreads
            var smoke = Burst(root.transform, "Smoke", cfg.smokeMaterial, 22, new Vector2(1.6f, 3f), new Vector2(1.6f, 3.2f), new Vector2(0.6f, 2.6f), 0.8f);
            var main = smoke.main; main.gravityModifier = -0.08f; main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.18f, 0.17f, 0.16f, 0.85f), new Color(0.32f, 0.3f, 0.28f, 0.7f));
            Gradient(smoke, Color.white, Color.white, Color.white, 0.85f, 0f);
            SizeOverLife(smoke, 0.5f, 1.6f);
            // sparks / fragments flying out
            var sparks = Burst(root.transform, "Sparks", cfg.sparkMaterial, 50, new Vector2(0.35f, 0.9f), new Vector2(0.04f, 0.09f), new Vector2(8f, 18f), 0.2f);
            var sm = sparks.main; sm.gravityModifier = 1.2f; sm.startColor = new Color(1f, 0.8f, 0.4f);
            var r = sparks.GetComponent<ParticleSystemRenderer>(); r.renderMode = ParticleSystemRenderMode.Stretch; r.velocityScale = 0.04f; r.lengthScale = 1f;
            // dust kicked up along the floor
            var dust = Burst(root.transform, "Dust", cfg.smokeMaterial, 14, new Vector2(0.8f, 1.6f), new Vector2(0.8f, 1.6f), new Vector2(3f, 6f), 0.3f);
            var dm = dust.main; dm.startColor = new Color(0.45f, 0.4f, 0.33f, 0.6f);
            var dshape = dust.shape; dshape.shapeType = ParticleSystemShapeType.Circle; dshape.rotation = new Vector3(90f, 0f, 0f); dshape.radius = 0.3f;
            Gradient(dust, Color.white, Color.white, Color.white, 0.7f, 0f);

            var light = AddFadingLight(root, new Color(1f, 0.65f, 0.3f), 14f, 12f, 0.35f);
            light.transform.localPosition = Vector3.up * 0.6f;
            Object.Destroy(root, 4f);
        }

        public static void FlashBurst(Vector3 point, ThrowablesConfig cfg)
        {
            var root = new GameObject("~FlashBurst");
            root.transform.position = point + Vector3.up * 0.15f;
            var core = Burst(root.transform, "Flash", cfg.flashMaterial, 6, new Vector2(0.12f, 0.2f), new Vector2(3f, 5f), new Vector2(0f, 0.5f), 0.05f);
            var cm = core.main; cm.startColor = Color.white;
            Gradient(core, Color.white, Color.white, Color.white, 1f, 0f);
            var sparks = Burst(root.transform, "Sparks", cfg.sparkMaterial, 30, new Vector2(0.2f, 0.5f), new Vector2(0.03f, 0.06f), new Vector2(5f, 11f), 0.1f);
            var sm = sparks.main; sm.startColor = new Color(1f, 1f, 0.9f); sm.gravityModifier = 0.8f;
            var r = sparks.GetComponent<ParticleSystemRenderer>(); r.renderMode = ParticleSystemRenderMode.Stretch; r.velocityScale = 0.04f;
            var smoke = Burst(root.transform, "Smoke", cfg.smokeMaterial, 10, new Vector2(1.5f, 2.5f), new Vector2(0.7f, 1.4f), new Vector2(0.3f, 1.2f), 0.3f);
            var mm = smoke.main; mm.startColor = new Color(0.75f, 0.75f, 0.75f, 0.55f); mm.gravityModifier = -0.05f;
            Gradient(smoke, Color.white, Color.white, Color.white, 0.6f, 0f);
            AddFadingLight(root, new Color(0.95f, 0.97f, 1f), 40f, 20f, 0.25f);
            Object.Destroy(root, 3f);
        }

        public static void Shatter(Vector3 point, ThrowablesConfig cfg)
        {
            var root = new GameObject("~MolotovShatter");
            root.transform.position = point;
            var glass = Burst(root.transform, "Glass", cfg.sparkMaterial, 24, new Vector2(0.3f, 0.7f), new Vector2(0.02f, 0.05f), new Vector2(2f, 5f), 0.1f);
            var gm = glass.main; gm.gravityModifier = 1.5f; gm.startColor = new Color(0.6f, 0.9f, 0.7f, 0.9f);
            var puff = Burst(root.transform, "Puff", cfg.fireMaterial, 18, new Vector2(0.3f, 0.6f), new Vector2(0.6f, 1.4f), new Vector2(1f, 3.5f), 0.3f);
            Gradient(puff, new Color(1f, 0.9f, 0.6f), new Color(1f, 0.5f, 0.1f), new Color(0.5f, 0.1f, 0.02f));
            AddFadingLight(root, new Color(1f, 0.6f, 0.25f), 6f, 8f, 0.4f);
            Object.Destroy(root, 2f);
        }

        /// <summary>Looping flames over a disc of this radius (molotov fire) or a ball (a burning body).</summary>
        public static ParticleSystem Flames(Transform parent, ThrowablesConfig cfg, float radius, float flameSize, float rate, bool onFloor)
        {
            var go = new GameObject("Flames");
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.9f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 1.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(flameSize * 0.5f, flameSize);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = -0.35f; // flames rise
            main.simulationSpace = ParticleSystemSimulationSpace.World; // a running zombie leaves a trail
            main.maxParticles = 400;
            var em = ps.emission; em.rateOverTime = rate;
            var shape = ps.shape;
            if (onFloor) { shape.shapeType = ParticleSystemShapeType.Circle; shape.rotation = new Vector3(-90f, 0f, 0f); shape.radius = radius; shape.radiusThickness = 1f; }
            else { shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = radius; }
            Gradient(ps, new Color(1f, 0.92f, 0.6f), new Color(1f, 0.5f, 0.12f), new Color(0.5f, 0.08f, 0.02f), 0.9f, 0f);
            SizeOverLife(ps, 1f, 0.35f);
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = cfg.fireMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ps.Play();
            return ps;
        }

        public static ParticleSystem Smoke(Transform parent, ThrowablesConfig cfg, float radius)
        {
            var go = new GameObject("Smoke");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.up * 0.6f;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(2f, 3.5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 1f);
            main.startSize = new ParticleSystem.MinMaxCurve(1f, 2.2f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new Color(0.15f, 0.14f, 0.13f, 0.5f);
            main.gravityModifier = -0.1f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = 7f;
            var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Circle; shape.rotation = new Vector3(-90f, 0f, 0f); shape.radius = radius;
            Gradient(ps, Color.white, Color.white, Color.white, 0.6f, 0f);
            SizeOverLife(ps, 0.6f, 1.8f);
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = cfg.smokeMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ps.Play();
            return ps;
        }

        /// <summary>The little flame on a lit molotov's rag.</summary>
        public static void RagFlame(Transform at, ThrowablesConfig cfg)
        {
            var ps = Flames(at, cfg, 0.025f, 0.12f, 40f, false);
            var main = ps.main; main.startLifetime = new ParticleSystem.MinMaxCurve(0.15f, 0.3f); main.startSpeed = new ParticleSystem.MinMaxCurve(0.1f, 0.4f);
            AddFlickerLight(ps.gameObject, new Color(1f, 0.6f, 0.25f), 1.2f, 2.5f);
        }

        public static Light AddFlickerLight(GameObject go, Color color, float intensity, float range)
        {
            var l = go.AddComponent<Light>();
            l.type = LightType.Point; l.color = color; l.intensity = intensity; l.range = range; l.shadows = LightShadows.None;
            go.AddComponent<FlickerLight>().Base = intensity;
            return l;
        }

        private static Light AddFadingLight(GameObject parent, Color color, float intensity, float range, float seconds)
        {
            var go = new GameObject("Light");
            go.transform.SetParent(parent.transform, false);
            var l = go.AddComponent<Light>();
            l.type = LightType.Point; l.color = color; l.intensity = intensity; l.range = range; l.shadows = LightShadows.None;
            go.AddComponent<FadingLight>().Init(intensity, seconds);
            return l;
        }

        private static ParticleSystem Burst(Transform parent, string name, Material mat, int count, Vector2 life, Vector2 size, Vector2 speed, float radius)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = false;
            main.duration = 0.1f;
            main.playOnAwake = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(life.x, life.y);
            main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed.x, speed.y);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = 0f; em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
            var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = Mathf.Max(0.01f, radius);
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ps.Play();
            return ps;
        }

        private static void Gradient(ParticleSystem ps, Color a, Color b, Color c, float startAlpha = 1f, float endAlpha = 0f)
        {
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new UnityEngine.Gradient();
            g.SetKeys(new[] { new GradientColorKey(a, 0f), new GradientColorKey(b, 0.35f), new GradientColorKey(c, 1f) },
                      new[] { new GradientAlphaKey(startAlpha, 0f), new GradientAlphaKey(startAlpha, 0.4f), new GradientAlphaKey(endAlpha, 1f) });
            col.color = g;
        }

        private static void SizeOverLife(ParticleSystem ps, float from, float to)
        {
            var s = ps.sizeOverLifetime;
            s.enabled = true;
            s.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, from, 1f, to));
        }
    }

    /// <summary>A light that dies away over a moment (explosion flash).</summary>
    public class FadingLight : MonoBehaviour
    {
        private Light l; private float start, length, peak;
        public void Init(float intensity, float seconds) { l = GetComponent<Light>(); peak = intensity; length = Mathf.Max(0.01f, seconds); start = Time.time; }
        private void Update()
        {
            if (l == null) return;
            float t = (Time.time - start) / length;
            l.intensity = peak * Mathf.Clamp01(1f - t) * Mathf.Clamp01(1f - t);
            if (t >= 1f) l.enabled = false;
        }
    }

    /// <summary>A fire's flickering light.</summary>
    public class FlickerLight : MonoBehaviour
    {
        public float Base = 2f;
        private Light l; private float seed;
        private void Awake() { l = GetComponent<Light>(); seed = Random.value * 10f; }
        private void Update()
        {
            if (l == null || !l.enabled) return;
            float n = Mathf.PerlinNoise(seed, Time.time * 9f);
            l.intensity = Base * (0.7f + 0.6f * n);
        }
    }
}
