using System;
using System.Collections.Generic;
using UnityEngine;
using ZombieWaves.Weapons;

namespace ZombieWaves.Player
{
    public enum PerkType { IronHide, QuickHands, RapidFire, SteadyMedic }

    /// <summary>
    /// The perks a player has bought at perk machines (original perks, bought in the world).
    /// At most <see cref="MaxPerks"/> at once; all are lost when the player goes down, and on a new game.
    ///   Iron Hide    - double health (300 instead of 150)
    ///   Quick Hands  - reload in half the time
    ///   Rapid Fire   - shoot a third faster
    ///   Steady Medic - revive teammates twice as fast
    /// </summary>
    public class PlayerPerks : MonoBehaviour
    {
        public const int MaxPerks = 3;
        public const float IronHideHealthMultiplier = 2f;
        public const float QuickHandsReloadSpeed = 2f;
        public const float RapidFireRate = 1.33f;
        public const float SteadyMedicReviveSpeed = 2f;

        public static string DisplayName(PerkType p)
        {
            switch (p)
            {
                case PerkType.IronHide: return "Iron Hide";
                case PerkType.QuickHands: return "Quick Hands";
                case PerkType.RapidFire: return "Rapid Fire";
                default: return "Steady Medic";
            }
        }

        public static string Description(PerkType p)
        {
            switch (p)
            {
                case PerkType.IronHide: return "double health";
                case PerkType.QuickHands: return "reload twice as fast";
                case PerkType.RapidFire: return "shoot faster";
                default: return "revive teammates twice as fast";
            }
        }

        /// <summary>Two letters for the HUD icon.</summary>
        public static string Short(PerkType p)
        {
            switch (p)
            {
                case PerkType.IronHide: return "IH";
                case PerkType.QuickHands: return "QH";
                case PerkType.RapidFire: return "RF";
                default: return "SM";
            }
        }

        public static Color PerkColor(PerkType p)
        {
            switch (p)
            {
                case PerkType.IronHide: return new Color(0.85f, 0.12f, 0.1f);
                case PerkType.QuickHands: return new Color(0.2f, 0.75f, 0.25f);
                case PerkType.RapidFire: return new Color(1f, 0.6f, 0.1f);
                default: return new Color(0.25f, 0.55f, 1f);
            }
        }

        private PlayerHealth playerHealth;
        private Combat.Health health;
        private WeaponController weapons;
        private float baseMaxHealth = 150f;
        public float BaseMaxHealth => baseMaxHealth;
        public float IronHideHealth => baseMaxHealth * IronHideHealthMultiplier;
        private readonly List<PerkType> owned = new List<PerkType>();

        /// <summary>In the order they were bought.</summary>
        public IReadOnlyList<PerkType> Owned => owned;
        public int Count => owned.Count;
        public bool IsFull => owned.Count >= MaxPerks;
        public float ReviveSpeedMultiplier => Has(PerkType.SteadyMedic) ? SteadyMedicReviveSpeed : 1f;

        public event Action Changed;

        private void Awake()
        {
            playerHealth = GetComponent<PlayerHealth>();
            weapons = GetComponent<WeaponController>();
            // read the Health component directly: PlayerHealth may not have run its own Awake yet
            health = GetComponent<Combat.Health>();
            if (health != null) baseMaxHealth = health.Max;
        }

        private void OnEnable() { if (playerHealth != null) playerHealth.Downed += OnDowned; }
        private void OnDisable() { if (playerHealth != null) playerHealth.Downed -= OnDowned; }

        private void OnDowned() => ClearAll();

        public bool Has(PerkType p) => owned.Contains(p);

        public bool TryAdd(PerkType p)
        {
            if (Has(p) || IsFull) return false;
            owned.Add(p);
            Apply();
            if (p == PerkType.IronHide && playerHealth != null && !playerHealth.IsDowned && !playerHealth.IsDead)
                health.Heal(IronHideHealth - baseMaxHealth);
            Changed?.Invoke();
            return true;
        }

        /// <summary>Loses every perk (going down, new game).</summary>
        public void ClearAll()
        {
            if (owned.Count == 0) { Apply(); return; }
            owned.Clear();
            Apply();
            Changed?.Invoke();
        }

        private void Apply()
        {
            if (health != null)
                health.SetMax(Has(PerkType.IronHide) ? IronHideHealth : baseMaxHealth, false);
            if (weapons != null)
            {
                weapons.ReloadSpeedMultiplier = Has(PerkType.QuickHands) ? QuickHandsReloadSpeed : 1f;
                weapons.FireRateMultiplier = Has(PerkType.RapidFire) ? RapidFireRate : 1f;
            }
        }
    }
}
