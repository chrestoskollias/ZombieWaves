using UnityEngine;
using ZombieWaves.Player;
using ZombieWaves.Weapons;

namespace ZombieWaves.Interaction
{
    /// <summary>
    /// A wall-buy gun (COD style). Press Interact to buy it for its price. With two guns already,
    /// it replaces the one in your hands. Buying a gun you already carry refills its ammo for half price.
    /// The name plate under the gun only shows when the player is close.
    /// </summary>
    public class WeaponPickup : MonoBehaviour, IInteractable
    {
        [SerializeField] private WeaponDefinition weapon;
        [SerializeField] private int cost = 1000;
        [SerializeField] private TextMesh nameLabel;
        [SerializeField] private float showNameDistance = 1.8f;

        private float labelAlpha;

        public WeaponDefinition Weapon => weapon;
        public int Cost => cost;
        public int AmmoCost => AmmoCostFor(cost);
        public bool NameVisible => nameLabel != null && nameLabel.gameObject.activeSelf && labelAlpha > 0.5f;
        public bool IsHoldRepeat => false;
        public float RepeatInterval => 0f;

        /// <summary>COD rule: ammo for a wall gun you carry costs half its price.</summary>
        public static int AmmoCostFor(int gunCost) => Mathf.CeilToInt(gunCost * 0.5f);

        /// <summary>Ammo for the upgraded version of a wall gun costs this much.</summary>
        public const int UpgradedAmmoCost = 2500;

        private void Awake()
        {
            if (nameLabel != null) SetLabelAlpha(0f);
        }

        private void Update()
        {
            if (nameLabel == null) return;
            var cam = Camera.main;
            bool near = false;
            if (cam != null)
            {
                Vector3 d = cam.transform.position - transform.position;
                d.y = 0f;
                near = d.sqrMagnitude <= showNameDistance * showNameDistance;
            }
            float target = near ? 1f : 0f;
            if (!Mathf.Approximately(labelAlpha, target))
                SetLabelAlpha(Mathf.MoveTowards(labelAlpha, target, Time.deltaTime / 0.15f));
        }

        private void SetLabelAlpha(float a)
        {
            labelAlpha = a;
            var c = nameLabel.color; c.a = a; nameLabel.color = c;
            nameLabel.gameObject.SetActive(a > 0f);
        }

        private bool Owns(PlayerController player, out WeaponInstance owned)
        {
            owned = null;
            var inv = player.GetComponent<WeaponInventory>();
            if (inv == null || weapon == null) return false;
            int i = inv.IndexOf(weapon);
            if (i < 0) return false;
            owned = inv.GetSlot(i);
            return true;
        }

        private static bool AmmoFull(WeaponInstance w) => w.MagazineFull && w.ReserveAmmo >= w.Definition.maxReserveAmmo;

        private int PriceFor(PlayerController player) =>
            Owns(player, out var owned) ? (owned.Definition.IsUpgraded ? UpgradedAmmoCost : AmmoCost) : cost;

        public bool CanInteract(PlayerController player)
        {
            if (weapon == null || player.GetComponent<WeaponInventory>() == null) return false;
            var points = player.GetComponent<PlayerPoints>();
            if (points == null) return false;
            if (Owns(player, out var owned) && AmmoFull(owned)) return false;
            return points.Points >= PriceFor(player);
        }

        public string GetPrompt(PlayerController player)
        {
            if (weapon == null) return null;
            if (Owns(player, out var owned))
            {
                string n = owned.Definition.displayName; // the upgraded name if you carry the upgraded gun
                return AmmoFull(owned) ? $"{n} ammo is full" : $"Press F to buy {n} ammo [Cost: {PriceFor(player)}]";
            }
            return $"Press F to buy {weapon.displayName} [Cost: {cost}]";
        }

        public void Interact(PlayerController player)
        {
            if (!CanInteract(player)) return;
            var inv = player.GetComponent<WeaponInventory>();
            var points = player.GetComponent<PlayerPoints>();
            if (!points.TrySpend(PriceFor(player))) return;
            inv.Give(weapon);
        }
    }
}
