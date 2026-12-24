using System;
using UnityEngine;
using ZombieWaves.Player;
using ZombieWaves.Weapons;

namespace ZombieWaves.Interaction
{
    /// <summary>
    /// The Upgrade Forge: a standing player pays to upgrade the gun in their hands into its stronger
    /// version (more damage, bigger magazine, more reserve ammo, a new name). The gun is swapped
    /// straight away; the forge then glows and hammers for a few seconds and can't be used meanwhile.
    /// </summary>
    public class UpgradeMachine : MonoBehaviour, IInteractable
    {
        [SerializeField] private int cost = 5000;
        [Tooltip("Seconds the forge works after an upgrade; nobody can use it meanwhile.")]
        [SerializeField] private float workTime = 3f;
        [SerializeField] private Light glow;
        [Tooltip("Spins and bobs while the forge works.")]
        [SerializeField] private Transform hammer;

        public int Cost => cost;
        public float WorkTime => workTime;
        public int UseCount { get; private set; }
        public bool IsWorking => Time.time < workingUntil;
        public bool IsHoldRepeat => false;
        public float RepeatInterval => 0f;

        /// <summary>(player, gun before, gun after)</summary>
        public event Action<PlayerController, WeaponDefinition, WeaponDefinition> Upgraded;

        private float workingUntil = -1f;
        private Vector3 hammerRestPos;
        private Quaternion hammerRestRot;
        private float baseIntensity = 1f;

        private void Awake()
        {
            if (hammer != null) { hammerRestPos = hammer.localPosition; hammerRestRot = hammer.localRotation; }
            if (glow != null) baseIntensity = glow.intensity;
        }

        /// <summary>The gun this player would upgrade, or null (downed, no gun, or busy).</summary>
        private static WeaponController GunOf(PlayerController player, out WeaponInstance gun)
        {
            gun = null;
            if (player == null) return null;
            var ph = player.GetComponent<PlayerHealth>();
            if (ph == null || !ph.IsAliveAndStanding) return null;
            var wc = player.GetComponent<WeaponController>();
            if (wc == null || wc.InLastStand) return null;
            gun = wc.Current;
            return wc;
        }

        public string GetPrompt(PlayerController player)
        {
            var wc = GunOf(player, out var gun);
            if (wc == null || gun == null) return null;
            if (IsWorking) return "The Upgrade Forge is working...";
            var def = gun.Definition;
            if (def.IsUpgraded) return $"{def.displayName} is already upgraded";
            if (!def.CanBeUpgraded) return $"{def.displayName} can't be upgraded";
            return $"Press F to upgrade {def.displayName} [Cost: {cost}]";
        }

        public bool CanInteract(PlayerController player)
        {
            if (IsWorking) return false;
            var wc = GunOf(player, out var gun);
            if (wc == null || gun == null || !gun.Definition.CanBeUpgraded) return false;
            var pts = player.GetComponent<PlayerPoints>();
            return pts != null && pts.Points >= cost;
        }

        public void Interact(PlayerController player)
        {
            if (!CanInteract(player)) return;
            var wc = player.GetComponent<WeaponController>();
            var inv = wc.Inventory;
            var before = wc.Current.Definition;
            if (inv == null || inv.Current != wc.Current) return;
            if (!player.GetComponent<PlayerPoints>().TrySpend(cost)) return;
            if (!inv.Upgrade(inv.CurrentSlot)) { player.GetComponent<PlayerPoints>().Add(cost, "refund"); return; }
            UseCount++;
            workingUntil = Time.time + workTime;
            Upgraded?.Invoke(player, before, inv.Current.Definition);
        }

        /// <summary>Online: the other player used the forge, so it hammers here too.</summary>
        public void ShowWorking() => workingUntil = Time.time + workTime;

        /// <summary>New game: ready straight away.</summary>
        public void ResetState() => workingUntil = -1f;

        private void Update()
        {
            bool working = IsWorking;
            if (glow != null)
                glow.intensity = working
                    ? baseIntensity * (2.2f + Mathf.Sin(Time.time * 18f) * 0.8f)
                    : baseIntensity * (1f + Mathf.Sin(Time.time * 2f) * 0.2f);
            if (hammer != null)
            {
                if (working)
                {
                    float beat = Mathf.Abs(Mathf.Sin(Time.time * 9f));
                    hammer.localPosition = hammerRestPos + Vector3.up * (0.12f * beat);
                    hammer.localRotation = hammerRestRot * Quaternion.Euler(0f, 0f, -35f * beat);
                }
                else
                {
                    hammer.localPosition = hammerRestPos;
                    hammer.localRotation = hammerRestRot;
                }
            }
        }
    }
}
