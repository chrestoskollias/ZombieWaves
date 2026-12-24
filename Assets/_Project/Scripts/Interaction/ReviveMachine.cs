using System;
using System.Collections.Generic;
using UnityEngine;
using ZombieWaves.Player;
using ZombieWaves.Weapons;

namespace ZombieWaves.Interaction
{
    /// <summary>
    /// The Revive machine: when teammates have bled out (spectating) or are down, a player who is
    /// still standing can buy a revive for the whole party. Bled-out players come back next to the
    /// machine with full health and the starting pistol; downed players get up where they are.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public class ReviveMachine : MonoBehaviour, IInteractable
    {
        public const int DefaultCost = 1500;

        [SerializeField] private int cost = DefaultCost;
        [Tooltip("Where bled-out players reappear (in front of the machine).")]
        [SerializeField] private Transform[] respawnPoints;
        [SerializeField] private Light glow;

        public int Cost => cost;
        public int UseCount { get; private set; }
        public bool IsHoldRepeat => false;
        public float RepeatInterval => 0f;

        /// <summary>Raised after a purchase with the buyer and how many teammates came back.</summary>
        public event Action<PlayerController, int> Bought;

        private static bool NeedsRevive(PlayerHealth p) => p != null && (p.IsDead || p.IsDowned);

        /// <summary>Teammates of <paramref name="buyer"/> who are dead or downed.</summary>
        public static int TeammatesToRevive(PlayerController buyer)
        {
            int n = 0;
            foreach (var p in PlayerHealth.All)
                if (p != null && (buyer == null || p.gameObject != buyer.gameObject) && NeedsRevive(p)) n++;
            return n;
        }

        private static bool Standing(PlayerController player)
        {
            var ph = player != null ? player.GetComponent<PlayerHealth>() : null;
            return ph != null && ph.IsAliveAndStanding;
        }

        public string GetPrompt(PlayerController player)
        {
            if (!Standing(player)) return null;
            return TeammatesToRevive(player) > 0
                ? $"Press F to revive your team [Cost: {cost}]"
                : "Revive machine: your team is all standing";
        }

        public bool CanInteract(PlayerController player)
        {
            if (!Standing(player) || TeammatesToRevive(player) == 0) return false;
            var pts = player.GetComponent<PlayerPoints>();
            return pts != null && pts.Points >= cost;
        }

        public void Interact(PlayerController player)
        {
            if (!CanInteract(player)) return;
            if (!player.GetComponent<PlayerPoints>().TrySpend(cost)) return;

            var list = new List<PlayerHealth>();
            foreach (var p in PlayerHealth.All)
                if (p != null && p.gameObject != player.gameObject && NeedsRevive(p)) list.Add(p);

            int spot = 0;
            foreach (var p in list)
            {
                if (BringBack(p, spot)) spot++;
            }
            NoteBought(player, list.Count);
        }

        public void NoteBought(PlayerController player, int count)
        {
            UseCount++;
            Bought?.Invoke(player, count);
        }

        /// <summary>Revives one player on their own PC. True if they had bled out (and used a respawn point).</summary>
        public bool BringBack(PlayerHealth p, int spot)
        {
                bool wasDead = p.IsDead;
                p.Revive();
                if (!wasDead) return false;
                // bled out: you lose your guns (COD) and come back at the machine
                var inv = p.GetComponent<WeaponInventory>();
                if (inv != null) inv.ResetToStartingWeapons();
                var pc = p.GetComponent<PlayerController>();
                if (pc != null)
                {
                    Transform at = respawnPoints != null && respawnPoints.Length > 0 ? respawnPoints[spot % respawnPoints.Length] : transform;
                    pc.Motor.Teleport(at.position + Vector3.up * 0.05f, Quaternion.Euler(0f, at.eulerAngles.y, 0f));
                    pc.Look.SetLookRotation(at.eulerAngles.y, 0f);
                }
                return true;
        }

        private void Update()
        {
            // the sign light pulses when someone needs bringing back
            if (glow == null) return;
            bool needed = TeammatesToRevive(null) > 0;
            glow.intensity = needed ? 1.4f + Mathf.Sin(Time.time * 6f) * 0.5f : 0.8f;
        }
    }
}
