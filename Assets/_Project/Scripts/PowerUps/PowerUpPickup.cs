using UnityEngine;

namespace ZombieWaves.PowerUps
{
    public enum PowerUpType { MaxAmmo, DoublePoints, InstantKill }

    /// <summary>
    /// A power-up lying on the ground: it floats, spins and glows. A standing player who walks
    /// into it collects it for the whole team (see <see cref="PowerUpManager"/>). It blinks during
    /// its last seconds and then disappears.
    /// </summary>
    public class PowerUpPickup : MonoBehaviour
    {
        public const float BlinkTime = 8f;

        [SerializeField] private PowerUpType type;
        [Tooltip("The part that floats and spins.")]
        [SerializeField] private Transform visual;

        public PowerUpType Type => type;
        public float TimeLeft => Mathf.Max(0f, expiresAt - Time.time);
        public bool Expired => Time.time >= expiresAt;
        /// <summary>False during the "off" half of a blink.</summary>
        public bool VisibleNow { get; private set; } = true;

        private PowerUpManager manager;
        private float expiresAt = float.MaxValue;
        private float spawnTime;
        private Renderer[] renderers;
        private Light[] lights;

        public void Init(PowerUpManager owner, float lifetime)
        {
            manager = owner;
            spawnTime = Time.time;
            expiresAt = Time.time + lifetime;
        }

        private void Awake()
        {
            renderers = GetComponentsInChildren<Renderer>(true);
            lights = GetComponentsInChildren<Light>(true);
        }

        private void Update()
        {
            if (visual != null)
            {
                float t = Time.time - spawnTime;
                visual.localPosition = new Vector3(0f, 1.0f + Mathf.Sin(t * 2.2f) * 0.12f, 0f);
                visual.localRotation = Quaternion.Euler(0f, t * 90f, 0f);
            }
            bool show = TimeLeft > BlinkTime || Mathf.Repeat(Time.time, TimeLeft > 3f ? 0.5f : 0.25f) < (TimeLeft > 3f ? 0.32f : 0.15f);
            if (show != VisibleNow)
            {
                VisibleNow = show;
                foreach (var r in renderers) if (r != null) r.enabled = show;
                foreach (var l in lights) if (l != null) l.enabled = show;
            }
            if (Expired && manager != null) manager.NotifyExpired(this);
        }
    }
}
