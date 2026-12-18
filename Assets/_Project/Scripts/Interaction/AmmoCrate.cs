using UnityEngine;
using ZombieWaves.Player;
using ZombieWaves.Weapons;

namespace ZombieWaves.Interaction
{
    /// <summary>Press Interact to refill the reserve ammo of both carried guns. (A points cost comes later.)</summary>
    public class AmmoCrate : MonoBehaviour, IInteractable
    {
        [SerializeField] private float cooldown = 1f;
        private float readyAt;

        public bool IsHoldRepeat => false;
        public float RepeatInterval => 0f;
        public int Uses { get; private set; }

        public bool CanInteract(PlayerController player)
        {
            if (Time.time < readyAt) return false;
            var inv = player.GetComponent<WeaponInventory>();
            if (inv == null) return false;
            for (int i = 0; i < WeaponInventory.SlotCount; i++)
            {
                var w = inv.GetSlot(i);
                if (w != null && w.ReserveAmmo < w.Definition.maxReserveAmmo) return true;
            }
            return false;
        }

        public string GetPrompt(PlayerController player) => CanInteract(player) ? "Press F for ammo" : "Ammo full";

        public void Interact(PlayerController player)
        {
            if (!CanInteract(player)) return;
            player.GetComponent<WeaponInventory>().RefillAllReserve();
            readyAt = Time.time + cooldown;
            Uses++;
        }
    }
}
