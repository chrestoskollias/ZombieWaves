using UnityEngine;
using ZombieWaves.Player;
using ZombieWaves.Weapons;

namespace ZombieWaves.Interaction
{
    /// <summary>
    /// A gun on the wall. Press Interact to take it (free in Phase 1, becomes a
    /// wall-buy with a points cost later). With two guns already, it replaces the one in your hands.
    /// </summary>
    public class WeaponPickup : MonoBehaviour, IInteractable
    {
        [SerializeField] private WeaponDefinition weapon;

        public WeaponDefinition Weapon => weapon;
        public bool IsHoldRepeat => false;
        public float RepeatInterval => 0f;

        public bool CanInteract(PlayerController player) => weapon != null && player.GetComponent<WeaponInventory>() != null;

        public string GetPrompt(PlayerController player)
        {
            if (weapon == null) return null;
            var inv = player.GetComponent<WeaponInventory>();
            return inv != null && inv.Has(weapon) ? $"Press F for {weapon.displayName} ammo" : $"Press F to take {weapon.displayName}";
        }

        public void Interact(PlayerController player)
        {
            var inv = player.GetComponent<WeaponInventory>();
            if (inv != null && weapon != null) inv.Give(weapon);
        }
    }
}
