using UnityEngine;

namespace ZombieWaves.Weapons
{
    public enum WeaponClass { Pistol, SMG, Shotgun, AssaultRifle, LMG, Special, Sniper, Launcher }
    public enum FireMode { SemiAuto, FullAuto, Burst }
    public enum SpecialEffect { None, ChainLightning, Rocket }

    /// <summary>
    /// All the numbers that make one gun feel the way it does.
    /// Create new guns with Assets > Create > ZombieWaves > Weapon Definition.
    /// </summary>
    [CreateAssetMenu(menuName = "ZombieWaves/Weapon Definition", fileName = "WPN_New")]
    public class WeaponDefinition : ScriptableObject
    {
        [Header("Identity")]
        public string weaponId = "new_weapon";
        public string displayName = "New Weapon";
        public WeaponClass weaponClass = WeaponClass.Pistol;
        [Tooltip("Price for a wall-buy (used in a later phase).")]
        public int pointsCost = 500;

        [Header("Firing")]
        public FireMode fireMode = FireMode.SemiAuto;
        public float roundsPerMinute = 400f;
        [Tooltip("Shots per trigger pull in Burst mode.")]
        public int burstCount = 3;
        public int pelletsPerShot = 1;

        [Header("Damage")]
        public float damage = 40f;
        public float headshotMultiplier = 2f;
        public float range = 80f;
        [Tooltip("Damage starts dropping at this distance (m).")]
        public float falloffStart = 30f;
        [Tooltip("Damage is at its minimum from this distance (m).")]
        public float falloffEnd = 60f;
        [Range(0f, 1f)] public float minDamageMultiplier = 0.6f;
        [Tooltip("How many enemies one bullet can pass through.")]
        public int penetration = 1;

        [Header("Ammo")]
        public int magazineSize = 8;
        public int maxReserveAmmo = 80;
        public float reloadTime = 1.6f;
        [Tooltip("Shotgun style: load one round at a time; reloadTime is per round.")]
        public bool reloadOneAtATime;

        [Header("Accuracy (cone half-angle, degrees)")]
        public float hipSpread = 2f;
        public float adsSpread = 0.3f;
        [Tooltip("Extra spread while moving.")]
        public float moveSpread = 1.5f;

        [Header("Recoil (degrees per shot)")]
        public float recoilUp = 1f;
        public float recoilSide = 0.3f;
        [Range(0f, 1f)] public float adsRecoilMultiplier = 0.6f;

        [Header("Handling")]
        public float adsFieldOfView = 60f;
        [Tooltip("Seconds to go from hip to fully aimed.")]
        public float adsTime = 0.18f;
        [Tooltip("1 = normal move speed.")]
        public float moveSpeedMultiplier = 1f;
        [Range(0.1f, 1f)] public float adsSensitivityMultiplier = 0.7f;
        public float equipTime = 0.45f;
        [Tooltip("Aims through a telescopic sight: when fully aimed the gun model hides and the HUD shows the scope view.")]
        public bool scoped;

        [Header("Special")]
        public SpecialEffect special = SpecialEffect.None;
        public int chainTargets = 4;
        public float chainRadius = 6f;
        [Range(0f, 1f)] public float chainDamageFalloff = 0.7f;

        [Header("Rocket (special = Rocket)")]
        [Tooltip("What flies out of the tube: needs a RocketProjectile (built by the RPG-7 builder).")]
        public GameObject projectilePrefab;
        [Tooltip("Metres per second.")]
        public float projectileSpeed = 75f;
        [Tooltip("Full damage inside the inner radius, falling to a fifth at the edge. damage is the blast damage, scaled up with the round like a frag.")]
        public float blastRadius = 6f;
        public float blastInnerRadius = 2.5f;
        [Tooltip("Your own rocket hurts you this close (never your teammates).")]
        public float blastSelfRadius = 4.5f;
        public float blastSelfDamage = 80f;

        [Header("Upgrade")]
        [Tooltip("What the Upgrade Forge turns this gun into (empty = it can't be upgraded).")]
        public WeaponDefinition upgradedVersion;
        [Tooltip("Only set on an upgraded gun: the normal gun it was made from.")]
        public WeaponDefinition baseVersion;

        [Header("Presentation")]
        public GameObject viewmodelPrefab;
        [Tooltip("Gun position relative to the camera when not aiming.")]
        public Vector3 hipOffset = new Vector3(0.16f, -0.17f, 0.38f);
        [Tooltip("Gun position relative to the camera when aiming (sights centred).")]
        public Vector3 adsOffset = new Vector3(0f, -0.09f, 0.26f);
        public Color tracerColor = new Color(1f, 0.85f, 0.5f);
        public AudioClip fireSound;
        public AudioClip reloadSound;

        public float SecondsPerShot => 60f / Mathf.Max(1f, roundsPerMinute);

        /// <summary>True for a gun that came out of the Upgrade Forge.</summary>
        public bool IsUpgraded => baseVersion != null;
        public bool CanBeUpgraded => upgradedVersion != null && !IsUpgraded;
        /// <summary>The normal version of this gun (itself if it isn't upgraded).</summary>
        public WeaponDefinition BaseVersion => baseVersion != null ? baseVersion : this;
        /// <summary>Same gun, upgraded or not.</summary>
        public bool SameFamily(WeaponDefinition other) => other != null && other.BaseVersion == BaseVersion;

        public float DamageAtDistance(float distance)
        {
            if (distance <= falloffStart) return damage;
            float t = Mathf.InverseLerp(falloffStart, Mathf.Max(falloffStart + 0.01f, falloffEnd), distance);
            return damage * Mathf.Lerp(1f, minDamageMultiplier, t);
        }
    }
}
