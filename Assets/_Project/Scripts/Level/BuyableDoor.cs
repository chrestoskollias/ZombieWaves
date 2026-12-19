using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using ZombieWaves.Interaction;
using ZombieWaves.Player;

namespace ZombieWaves.Level
{
    /// <summary>
    /// A pile of debris blocking a doorway or gate. A standing player pays its cost with F to clear it:
    /// the junk falls away, players and zombies can walk through, and the zombie spawn points of the
    /// areas behind it start being used (see <see cref="AnyOpened"/>). A new game puts the debris back.
    /// Children: "Blocker" (collider + carving NavMeshObstacle that fills the gap), "InteractZone"
    /// (trigger on the Interactable layer) and the junk models (any child with a renderer).
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public class BuyableDoor : MonoBehaviour, IInteractable
    {
        public static readonly List<BuyableDoor> All = new List<BuyableDoor>();

        /// <summary>Raised when any door is cleared (the door, the buyer or null).</summary>
        public static event Action<BuyableDoor, PlayerController> AnyOpened;

        [SerializeField] private int cost = 750;
        [Tooltip("Where it leads, shown in the prompt, e.g. Street.")]
        [SerializeField] private string destination = "Street";
        [Tooltip("Zombie spawn areas that start being used once it is open.")]
        [SerializeField] private string[] opensAreas = { "Street" };
        [SerializeField] private float clearTime = 0.9f;

        private Collider blocker;
        private NavMeshObstacle obstacle;
        private Collider zone;
        private Transform[] pieces;
        private Vector3[] homePos, homeScale, fallDir;
        private Quaternion[] homeRot;
        private float openedAt = -1f;

        public int Cost => cost;
        public string Destination => destination;
        public IReadOnlyList<string> OpensAreas => opensAreas;
        public bool IsOpen { get; private set; }
        /// <summary>True once the junk has finished falling away (it is hidden then).</summary>
        public bool IsCleared => IsOpen && openedAt >= 0f && Time.time - openedAt >= clearTime;
        public bool IsHoldRepeat => false;
        public float RepeatInterval => 0f;

        public event Action<PlayerController> Opened;

        private void Awake()
        {
            var b = transform.Find("Blocker");
            if (b != null) { blocker = b.GetComponent<Collider>(); obstacle = b.GetComponent<NavMeshObstacle>(); }
            var z = transform.Find("InteractZone");
            if (z != null) zone = z.GetComponent<Collider>();

            var list = new List<Transform>();
            foreach (Transform c in transform)
                if (c.GetComponent<Renderer>() != null) list.Add(c);
            pieces = list.ToArray();
            homePos = new Vector3[pieces.Length];
            homeScale = new Vector3[pieces.Length];
            homeRot = new Quaternion[pieces.Length];
            fallDir = new Vector3[pieces.Length];
            for (int i = 0; i < pieces.Length; i++)
            {
                homePos[i] = pieces[i].localPosition;
                homeRot[i] = pieces[i].localRotation;
                homeScale[i] = pieces[i].localScale;
                // each piece tumbles a little to one side as it sinks
                float a = (i * 137.5f) * Mathf.Deg2Rad;
                fallDir[i] = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 0.35f;
            }
        }

        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() { All.Remove(this); }

        private static bool Standing(PlayerController player)
        {
            var ph = player != null ? player.GetComponent<PlayerHealth>() : null;
            return ph != null && ph.IsAliveAndStanding;
        }

        public string GetPrompt(PlayerController player)
        {
            if (IsOpen || !Standing(player)) return null;
            return $"Press F to clear the way to the {destination} [Cost: {cost}]";
        }

        public bool CanInteract(PlayerController player)
        {
            if (IsOpen || !Standing(player)) return false;
            var pts = player.GetComponent<PlayerPoints>();
            return pts != null && pts.Points >= cost;
        }

        public void Interact(PlayerController player)
        {
            if (!CanInteract(player)) return;
            if (!player.GetComponent<PlayerPoints>().TrySpend(cost)) return;
            Open(player);
        }

        /// <summary>Clears the debris (no charge when called directly; used by tests and debug).</summary>
        public void Open(PlayerController buyer = null)
        {
            if (IsOpen) return;
            IsOpen = true;
            openedAt = Time.time;
            if (blocker != null) blocker.enabled = false;
            if (obstacle != null) obstacle.enabled = false;
            if (zone != null) zone.enabled = false;
            Opened?.Invoke(buyer);
            AnyOpened?.Invoke(this, buyer);
        }

        /// <summary>Puts the debris back (new game).</summary>
        public void ResetClosed()
        {
            IsOpen = false;
            openedAt = -1f;
            for (int i = 0; i < pieces.Length; i++)
            {
                pieces[i].gameObject.SetActive(true);
                pieces[i].localPosition = homePos[i];
                pieces[i].localRotation = homeRot[i];
                pieces[i].localScale = homeScale[i];
            }
            if (blocker != null) blocker.enabled = true;
            if (obstacle != null) obstacle.enabled = true;
            if (zone != null) zone.enabled = true;
        }

        public static void ResetAllDoors()
        {
            foreach (var d in All.ToArray()) if (d != null) d.ResetClosed();
        }

        private void Update()
        {
            if (!IsOpen || openedAt < 0f || !AnyPieceActive()) return;
            float t = Mathf.Clamp01((Time.time - openedAt) / Mathf.Max(0.01f, clearTime));
            float ease = t * t;
            for (int i = 0; i < pieces.Length; i++)
            {
                var p = pieces[i];
                if (t >= 1f) { p.gameObject.SetActive(false); continue; }
                p.localPosition = homePos[i] + fallDir[i] * ease + Vector3.down * (2.6f * ease);
                p.localRotation = homeRot[i] * Quaternion.Euler(70f * ease * (i % 2 == 0 ? 1f : -1f), 0f, 40f * ease);
                p.localScale = homeScale[i] * (1f - 0.6f * ease);
            }
        }

        private bool AnyPieceActive()
        {
            foreach (var p in pieces) if (p.gameObject.activeSelf) return true;
            return false;
        }
    }
}
