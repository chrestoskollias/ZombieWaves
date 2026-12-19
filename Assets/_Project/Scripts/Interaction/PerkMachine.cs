using System;
using UnityEngine;
using ZombieWaves.Player;

namespace ZombieWaves.Interaction
{
    /// <summary>
    /// A perk machine: a standing player presses F to buy its perk (see <see cref="PlayerPerks"/>).
    /// You can't buy one you already have, or more than <see cref="PlayerPerks.MaxPerks"/>.
    /// </summary>
    public class PerkMachine : MonoBehaviour, IInteractable
    {
        [SerializeField] private PerkType perk = PerkType.IronHide;
        [SerializeField] private int cost = 2500;
        [SerializeField] private Light glow;

        public PerkType Perk => perk;
        public int Cost => cost;
        public int UseCount { get; private set; }
        public bool IsHoldRepeat => false;
        public float RepeatInterval => 0f;

        public event Action<PlayerController> Bought;

        private static PlayerPerks PerksOf(PlayerController player, out bool standing)
        {
            standing = false;
            if (player == null) return null;
            var ph = player.GetComponent<PlayerHealth>();
            standing = ph != null && ph.IsAliveAndStanding;
            return player.GetComponent<PlayerPerks>();
        }

        public string GetPrompt(PlayerController player)
        {
            var perks = PerksOf(player, out bool standing);
            if (!standing || perks == null) return null;
            string name = PlayerPerks.DisplayName(perk);
            if (perks.Has(perk)) return $"You have {name}";
            if (perks.IsFull) return $"You can only carry {PlayerPerks.MaxPerks} perks";
            return $"Press F to buy {name}: {PlayerPerks.Description(perk)} [Cost: {cost}]";
        }

        public bool CanInteract(PlayerController player)
        {
            var perks = PerksOf(player, out bool standing);
            if (!standing || perks == null || perks.Has(perk) || perks.IsFull) return false;
            var pts = player.GetComponent<PlayerPoints>();
            return pts != null && pts.Points >= cost;
        }

        public void Interact(PlayerController player)
        {
            if (!CanInteract(player)) return;
            if (!player.GetComponent<PlayerPoints>().TrySpend(cost)) return;
            player.GetComponent<PlayerPerks>().TryAdd(perk);
            UseCount++;
            Bought?.Invoke(player);
        }

        private void Update()
        {
            if (glow != null) glow.intensity = 1.0f + Mathf.Sin(Time.time * 2.5f + transform.position.x) * 0.25f;
        }
    }
}
