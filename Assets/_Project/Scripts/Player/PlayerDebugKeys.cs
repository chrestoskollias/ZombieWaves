using UnityEngine;
using UnityEngine.InputSystem;
using ZombieWaves.Combat;
using ZombieWaves.Level;

namespace ZombieWaves.Player
{
    /// <summary>
    /// Test keys, only in the editor and development builds:
    /// K = take 60 damage, L = revive, B = break the nearest barricade's boards.
    /// </summary>
    public class PlayerDebugKeys : MonoBehaviour
    {
        private Health health;
        private PlayerHealth playerHealth;

        private void Awake()
        {
            health = GetComponent<Health>();
            playerHealth = GetComponent<PlayerHealth>();
        }

        private void Update()
        {
            if (!Debug.isDebugBuild) return; // editor and development builds only
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.kKey.wasPressedThisFrame && health != null)
                health.TakeDamage(new DamageInfo(60f, transform.position, -transform.forward, null, "debug"));
            if (kb.lKey.wasPressedThisFrame && playerHealth != null) playerHealth.Revive();
            if (kb.bKey.wasPressedThisFrame)
            {
                Barricade nearest = null; float best = float.MaxValue;
                foreach (var b in FindObjectsByType<Barricade>(FindObjectsInactive.Exclude))
                {
                    float d = (b.transform.position - transform.position).sqrMagnitude;
                    if (d < best) { best = d; nearest = b; }
                }
                if (nearest != null) nearest.TearAllBoards();
            }
        }
    }
}
