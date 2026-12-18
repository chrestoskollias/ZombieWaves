using UnityEngine;

namespace ZombieWaves.Level
{
    /// <summary>
    /// A boarded-up window. Zombies tear boards off from the ZombieAttackPoint side,
    /// players repair them from the PlayerRepairPoint side.
    /// (Repair interaction is added in Phase 1 step 8.)
    /// </summary>
    public class Barricade : MonoBehaviour
    {
        [Tooltip("Area this window belongs to, e.g. StartRoom or Room2.")]
        public string area = "StartRoom";
    }
}
