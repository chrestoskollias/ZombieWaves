using UnityEngine;

namespace ZombieWaves.Combat
{
    /// <summary>
    /// Shooting-range target. Flashes when hit, shows the damage, falls over when
    /// killed and stands back up after a few seconds.
    /// </summary>
    [RequireComponent(typeof(Health))]
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public class TestDummy : MonoBehaviour
    {
        [SerializeField] private Renderer[] renderers;
        [SerializeField] private float respawnDelay = 3f;
        [SerializeField] private TextMesh damageText;

        private Health health;
        private Color[] baseColors;
        private float flashUntil;
        private float respawnAt = -1f;
        private float accumulated;
        private float textHideAt;
        private Quaternion uprightRotation;
        private MaterialPropertyBlock block;
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        public int Kills { get; private set; }
        public float TotalDamage { get; private set; }

        private void Awake()
        {
            health = GetComponent<Health>();
            block = new MaterialPropertyBlock();
            if (renderers == null || renderers.Length == 0) renderers = GetComponentsInChildren<Renderer>();
            baseColors = new Color[renderers.Length];
            for (int i = 0; i < renderers.Length; i++)
                baseColors[i] = renderers[i].sharedMaterial != null && renderers[i].sharedMaterial.HasProperty(BaseColorId)
                    ? renderers[i].sharedMaterial.GetColor(BaseColorId) : Color.white;
            uprightRotation = transform.rotation;
        }

        private void OnEnable()
        {
            if (health == null) health = GetComponent<Health>();
            health.Damaged += OnDamaged;
            health.Died += OnDied;
        }

        private void OnDisable()
        {
            health.Damaged -= OnDamaged;
            health.Died -= OnDied;
        }

        private void OnDamaged(DamageInfo info, float left)
        {
            flashUntil = Time.time + 0.08f;
            TotalDamage += info.Amount;
            if (Time.time > textHideAt) accumulated = 0f;
            accumulated += info.Amount;
            textHideAt = Time.time + 1.2f;
            if (damageText != null)
            {
                damageText.text = Mathf.RoundToInt(accumulated) + (info.IsHeadshot ? "  HEADSHOT" : "");
                damageText.color = info.IsHeadshot ? new Color(1f, 0.85f, 0.2f) : Color.white;
            }
        }

        private void OnDied(DamageInfo info)
        {
            Kills++;
            respawnAt = Time.time + respawnDelay;
            Vector3 fallAxis = Vector3.Cross(Vector3.up, info.Direction.sqrMagnitude > 0f ? info.Direction : transform.forward);
            if (fallAxis.sqrMagnitude < 0.01f) fallAxis = transform.right;
            transform.rotation = Quaternion.AngleAxis(85f, fallAxis.normalized) * uprightRotation;
            if (damageText != null) damageText.text = "KILLED";
            textHideAt = Time.time + respawnDelay;
        }

        private void Update()
        {
            bool flash = Time.time < flashUntil;
            for (int i = 0; i < renderers.Length; i++)
            {
                renderers[i].GetPropertyBlock(block);
                block.SetColor(BaseColorId, flash ? new Color(1f, 0.25f, 0.2f) : (health.IsDead ? baseColors[i] * 0.5f : baseColors[i]));
                renderers[i].SetPropertyBlock(block);
            }
            if (damageText != null)
            {
                damageText.gameObject.SetActive(Time.time < textHideAt);
                var cam = Camera.main;
                if (cam != null) damageText.transform.rotation = Quaternion.LookRotation(damageText.transform.position - cam.transform.position);
            }
            if (respawnAt > 0f && Time.time >= respawnAt)
            {
                respawnAt = -1f;
                transform.rotation = uprightRotation;
                health.Revive();
            }
        }
    }
}
