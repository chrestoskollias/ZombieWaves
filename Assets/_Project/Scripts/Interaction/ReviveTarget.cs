using System;
using System.Collections.Generic;
using UnityEngine;
using ZombieWaves.Player;

namespace ZombieWaves.Interaction
{
    /// <summary>
    /// Lets a teammate revive this player while they are downed (COD style): look at them and
    /// hold F for <see cref="ReviveTime"/> seconds. Letting go, walking away or going down
    /// yourself cancels it. Their bleed-out bar is paused while you revive.
    /// Lives on the player; its trigger zone is only switched on while the player is downed.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public class ReviveTarget : MonoBehaviour, IInteractable, IHoldProgress
    {
        public static readonly List<ReviveTarget> All = new List<ReviveTarget>();

        [SerializeField] private PlayerHealth health;
        [Tooltip("Trigger on the Interactable layer around the downed body.")]
        [SerializeField] private Collider zone;
        [SerializeField] private float reviveTime = 4f;

        private const float GapAllowed = 0.2f; // longer than this between holds = let go
        private float progress, lastTick;

        public PlayerHealth Health => health;
        public float ReviveTime => reviveTime;
        /// <summary>The teammate reviving this player right now, or null.</summary>
        public PlayerController Reviver { get; private set; }
        /// <summary>0..1 of the current revive.</summary>
        public float Progress => Reviver != null ? Mathf.Clamp01(progress / reviveTime) : 0f;
        public int RevivesCompleted { get; private set; }
        public bool IsHoldRepeat => true;
        public float RepeatInterval => 0.05f;

        public event Action<PlayerController> Revived;

        /// <summary>The downed player <paramref name="reviver"/> is reviving, or null.</summary>
        public static ReviveTarget RevivedBy(PlayerController reviver)
        {
            if (reviver == null) return null;
            foreach (var t in All)
                if (t != null && t.Reviver == reviver) return t;
            return null;
        }

        private void Awake()
        {
            if (health == null) health = GetComponent<PlayerHealth>();
            if (zone != null) zone.enabled = false;
        }

        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() { All.Remove(this); Cancel(); }

        private void Update()
        {
            bool downed = health != null && health.IsDowned;
            if (zone != null && zone.enabled != downed) zone.enabled = downed;
            if (Reviver != null && (!downed || Time.time - lastTick > GapAllowed || !CanRevive(Reviver))) Cancel();
        }

        private void Cancel()
        {
            Reviver = null;
            progress = 0f;
        }

        private bool CanRevive(PlayerController player)
        {
            if (player == null || player.gameObject == gameObject) return false;
            var ph = player.GetComponent<PlayerHealth>();
            return ph != null && ph.IsAliveAndStanding;
        }

        public bool CanInteract(PlayerController player)
        {
            if (health == null || !health.IsDowned || !CanRevive(player)) return false;
            return Reviver == null || Reviver == player;
        }

        public string GetPrompt(PlayerController player)
        {
            if (health == null || !health.IsDowned || !CanRevive(player)) return null;
            if (Reviver == player) return "Reviving...";
            if (Reviver != null) return null; // someone else is on it
            return "Hold F to revive";
        }

        public float GetHoldProgress(PlayerController player) => Reviver == player ? Progress : 0f;

        public void Interact(PlayerController player)
        {
            if (!CanInteract(player)) return;
            float now = Time.time;
            if (Reviver != player || now - lastTick > GapAllowed)
            {
                Reviver = player;
                progress = 0f;
            }
            else
            {
                var perks = player.GetComponent<PlayerPerks>();
                progress += Mathf.Min(now - lastTick, 0.1f) * (perks != null ? perks.ReviveSpeedMultiplier : 1f);
            }
            lastTick = now;
            health.HoldBleedOut();

            if (progress >= reviveTime)
            {
                var by = Reviver;
                Cancel();
                health.Revive();
                RevivesCompleted++;
                Revived?.Invoke(by);
            }
        }
    }
}
