using UnityEngine;

namespace ZombieWaves.Zombies
{
    /// <summary>
    /// Data for one zombie type (Walker, Runner, Brute). Tuning lives here so it can
    /// be changed in the Inspector without touching code. Round scaling (Phase 3)
    /// multiplies health on top of these numbers.
    /// </summary>
    [CreateAssetMenu(menuName = "ZombieWaves/Zombie Type", fileName = "ZMB_New")]
    public class ZombieDefinition : ScriptableObject
    {
        [Header("Identity")]
        public string zombieId = "walker";
        public string displayName = "Walker";
        [Tooltip("Prefab spawned for this type (built by ZombieWaves > Setup > Build Phase 2 Zombies).")]
        public GameObject prefab;

        [Header("Health")]
        public float maxHealth = 150f;
        [Tooltip("A single hit at least this big makes the zombie flinch.")]
        public float staggerDamage = 60f;
        public float staggerTime = 0.45f;
        [Tooltip("Minimum gap between flinches so it can't be stun-locked forever.")]
        public float staggerCooldown = 1.2f;

        [Header("Movement")]
        [Tooltip("Chase speed in metres per second.")]
        public float moveSpeed = 1.2f;
        [Tooltip("True = run animation, false = shambling walk.")]
        public bool runs;
        public float turnSpeed = 360f;

        [Header("Attacking players")]
        public float damage = 50f;
        [Tooltip("Reach, measured from the zombie's centre to the player's centre (flat distance).")]
        public float attackRange = 1.4f;
        [Tooltip("Time from the start of the swing to the hit. This is the window the player has to back off.")]
        public float attackWindup = 0.65f;
        [Tooltip("Whole swing including recovery.")]
        public float attackDuration = 1.3f;

        [Header("Barricades")]
        [Tooltip("Seconds per board torn off.")]
        public float tearInterval = 1.8f;
        [Tooltip("Seconds to climb through an open window.")]
        public float vaultTime = 1.1f;

        [Header("Look")]
        public float scale = 1f;
    }
}
