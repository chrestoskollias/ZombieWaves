using UnityEngine;

namespace ZombieWaves.Weapons
{
    public enum ThrowableKind { Frag, Molotov, Flashbang }

    /// <summary>
    /// Everything about grenades, molotovs and flashbangs in one asset: the models, the effect
    /// materials, and the numbers (fuses, damage, how many you can carry, prices).
    /// Built by ZombieWaves > Setup > Build Throwables.
    /// </summary>
    [CreateAssetMenu(menuName = "ZombieWaves/Throwables Config")]
    public class ThrowablesConfig : ScriptableObject
    {
        public const string FireWeaponId = "fire";
        public const string FragWeaponId = "frag";

        [Header("Thrown objects (Rigidbody + ThrowableProjectile)")]
        public ThrowableProjectile fragPrefab;
        public ThrowableProjectile molotovPrefab;
        public ThrowableProjectile flashbangPrefab;

        [Header("Models in the hand (no physics)")]
        public GameObject fragModel;
        public GameObject molotovModel;
        public GameObject flashbangModel;

        [Header("Effect materials")]
        public Material fireMaterial;    // additive, soft dot
        public Material smokeMaterial;   // alpha blended, soft dot
        public Material sparkMaterial;   // additive
        public Material flashMaterial;   // additive white

        [Header("Throwing")]
        [Tooltip("Seconds the whole throw takes (no shooting until it is over).")]
        public float throwDuration = 0.8f;
        [Tooltip("Seconds from the key press to the grenade leaving the hand.")]
        public float releaseTime = 0.34f;
        public float throwSpeed = 15f;
        [Tooltip("Degrees the throw is aimed above where you look, so it carries.")]
        public float throwLift = 9f;

        [Header("Carrying (COD style)")]
        public int startingLethals = 2;
        public int maxLethals = 4;
        public int lethalsPerRound = 2;
        public int maxTacticals = 3;

        [Header("Wall-buy prices")]
        public int fragPrice = 250;
        public int molotovPrice = 750;
        public int flashbangPrice = 500;

        [Header("Frag grenade")]
        public float fragFuse = 2.5f;
        public float fragRadius = 7f;
        [Tooltip("Full damage inside this distance, then it falls to 20% at the edge.")]
        public float fragInnerRadius = 2.5f;
        [Tooltip("Damage at round 10 and later (scaled down early on like zombie health, stops growing at round 20).")]
        public float fragDamage = 300f;
        [Tooltip("Most damage your own grenade does to you (at your feet). Players have 100 health.")]
        public float fragSelfDamage = 75f;
        public float fragSelfRadius = 4.5f;

        [Header("Molotov")]
        public float fireRadius = 2.4f;
        public float fireDuration = 8f;
        [Tooltip("Damage per second to a burning zombie at round 10 (scaled like zombie health).")]
        public float fireZombieDps = 70f;
        [Tooltip("Zombies keep burning this long after leaving the fire.")]
        public float burnAfter = 2.5f;
        public float firePlayerDps = 12f;

        [Header("Flashbang")]
        public float flashFuse = 1.6f;
        public float stunRadius = 12f;
        [Tooltip("Stun time right next to the flash; half that at the edge.")]
        public float stunTime = 5f;
        public float blindRadius = 20f;
        public float blindTime = 3.5f;

        public ThrowableProjectile PrefabFor(ThrowableKind k) => k == ThrowableKind.Frag ? fragPrefab : k == ThrowableKind.Molotov ? molotovPrefab : flashbangPrefab;
        public GameObject ModelFor(ThrowableKind k) => k == ThrowableKind.Frag ? fragModel : k == ThrowableKind.Molotov ? molotovModel : flashbangModel;
        public int PriceFor(ThrowableKind k) => k == ThrowableKind.Frag ? fragPrice : k == ThrowableKind.Molotov ? molotovPrice : flashbangPrice;
        public int MaxFor(ThrowableKind k) => k == ThrowableKind.Flashbang ? maxTacticals : maxLethals;

        public static string DisplayName(ThrowableKind k) => k == ThrowableKind.Frag ? "Frag Grenades" : k == ThrowableKind.Molotov ? "Molotovs" : "Flashbangs";

        /// <summary>
        /// Damage scale for a round: grenades and fire keep up with zombie health until round 20,
        /// then fall behind (like COD, where explosives lose their punch in high rounds).
        /// </summary>
        public static float RoundScale(int round) => Rounds.RoundRules.HealthMultiplier(Mathf.Min(Mathf.Max(1, round), 20));
    }
}
