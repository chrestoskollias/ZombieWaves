using System;
using UnityEngine;

namespace ZombieWaves.Player
{
    /// <summary>
    /// The player's points (the in-game money). Zombies award points for hits and
    /// kills, barricades for repairs; Phase 3 spends them on walls, doors and the crate.
    /// Each player has their own total.
    /// </summary>
    public class PlayerPoints : MonoBehaviour
    {
        public const int HitPoints = 10;
        public const int KillPoints = 60;
        public const int KnifeKillPoints = 130; // COD: a knife kill is worth more
        public const int RepairPoints = 10;

        [SerializeField] private int startingPoints = 500;

        public int Points { get; private set; }
        public int Kills { get; private set; }

        /// <summary>(amount, new total, reason)</summary>
        public event Action<int, int, string> Changed;

        private void Awake() => Points = startingPoints;

        public void Add(int amount, string reason)
        {
            if (amount <= 0) return;
            Points += amount;
            Changed?.Invoke(amount, Points, reason);
        }

        public bool TrySpend(int amount)
        {
            if (amount < 0 || Points < amount) return false;
            Points -= amount;
            Changed?.Invoke(-amount, Points, "spend");
            return true;
        }

        public void AddKill() => Kills++;

        /// <summary>Used by tests and debug tools.</summary>
        public int StartingPoints => startingPoints;

        /// <summary>New game: starting points, no kills.</summary>
        public void ResetToStart() => ResetTo(startingPoints);

        public void ResetTo(int value) { Points = Mathf.Max(0, value); Kills = 0; Changed?.Invoke(0, Points, "reset"); }
    }
}
