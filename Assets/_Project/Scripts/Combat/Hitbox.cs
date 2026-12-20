using UnityEngine;

namespace ZombieWaves.Combat
{
    /// <summary>
    /// Put on a collider (head, body...) to pass damage on to the owner's Health
    /// with a multiplier. Headshots use the weapon's headshot multiplier.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public class Hitbox : MonoBehaviour, IDamageable
    {
        [SerializeField] private Health owner;
        [SerializeField] private bool isHead;
        [SerializeField] private float damageMultiplier = 1f;

        public bool IsHead => isHead;
        public Health Owner => owner;
        public bool CanTakeDamage => owner != null && owner.CanTakeDamage;

        private void Awake()
        {
            if (owner == null) owner = GetComponentInParent<Health>();
        }

        public void Setup(Health health, bool head, float multiplier)
        {
            owner = health; isHead = head; damageMultiplier = multiplier;
        }

        public void TakeDamage(DamageInfo info)
        {
            if (owner == null) return;
            info.Amount *= damageMultiplier;
            info.IsHeadshot |= isHead;
            if (info.HitPart == null) info.HitPart = this;
            owner.TakeDamage(info);
        }

        /// <summary>Finds what should receive damage for a collider that was hit.</summary>
        public static IDamageable Resolve(Collider c, out Health health, out bool head)
        {
            health = null; head = false;
            if (c == null) return null;
            var hb = c.GetComponent<Hitbox>();
            if (hb != null) { health = hb.owner; head = hb.isHead; return hb; }
            var d = c.GetComponentInParent<IDamageable>();
            health = d as Health;
            return d;
        }
    }
}
