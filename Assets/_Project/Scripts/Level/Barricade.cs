using System;
using UnityEngine;
using ZombieWaves.Interaction;
using ZombieWaves.Player;

namespace ZombieWaves.Level
{
    /// <summary>
    /// A boarded-up window. Zombies tear boards off from the ZombieAttackPoint side
    /// (TryTearBoard), players hold Interact near the PlayerRepairPoint side to put
    /// them back one at a time.
    /// </summary>
    public class Barricade : MonoBehaviour, IInteractable
    {
        [Tooltip("Area this window belongs to, e.g. StartRoom or Room2.")]
        public string area = "StartRoom";
        [SerializeField] private float repairInterval = 0.9f;
        [SerializeField] private float boardFlyTime = 0.25f;

        private Transform[] boards;
        private Vector3[] boardHomePos;
        private Quaternion[] boardHomeRot;
        private bool[] present;
        private float[] animStart;

        public int MaxBoards => boards != null ? boards.Length : 0;
        public int BoardsRemaining { get; private set; }
        public bool IsBroken => BoardsRemaining == 0;
        public bool IsFullyRepaired => BoardsRemaining == MaxBoards;
        public Transform ZombieAttackPoint { get; private set; }
        public Transform PlayerRepairPoint { get; private set; }

        /// <summary>(boards remaining, player). Raised when a player puts one back (+10 points).</summary>
        public event Action<int, PlayerController> BoardRepaired;
        public event Action<int> BoardTorn;

        private float vaultBusyUntil;
        private UnityEngine.Object vaultUser;

        /// <summary>
        /// A zombie asks to climb through. Only one climbs at a time, so the others
        /// queue outside instead of piling into the window together.
        /// </summary>
        public bool TryClaimVault(UnityEngine.Object who, float duration)
        {
            if (!IsBroken) return false;
            if (Time.time < vaultBusyUntil && vaultUser != who) return false;
            vaultUser = who;
            vaultBusyUntil = Time.time + duration;
            return true;
        }

        /// <summary>Centre of the window opening, halfway up (where a climbing zombie passes).</summary>
        public Vector3 OpeningCentre => transform.TransformPoint(new Vector3(0f, 0.45f, 0f));

        private void Awake()
        {
            var holder = transform.Find("Boards");
            int n = holder != null ? holder.childCount : 0;
            boards = new Transform[n];
            boardHomePos = new Vector3[n];
            boardHomeRot = new Quaternion[n];
            present = new bool[n];
            animStart = new float[n];
            for (int i = 0; i < n; i++)
            {
                boards[i] = holder.GetChild(i);
                boardHomePos[i] = boards[i].localPosition;
                boardHomeRot[i] = boards[i].localRotation;
                present[i] = true;
                animStart[i] = -10f;
            }
            BoardsRemaining = n;
            ZombieAttackPoint = transform.Find("ZombieAttackPoint");
            PlayerRepairPoint = transform.Find("PlayerRepairPoint");
        }

        /// <summary>Zombie pulls one board off. Returns false if there is none left.</summary>
        public bool TryTearBoard()
        {
            for (int i = boards.Length - 1; i >= 0; i--)
            {
                if (!present[i]) continue;
                present[i] = false;
                boards[i].gameObject.SetActive(false);
                BoardsRemaining--;
                BoardTorn?.Invoke(BoardsRemaining);
                return true;
            }
            return false;
        }

        public void TearAllBoards() { while (TryTearBoard()) { } }

        /// <summary>New game: every board back up at once, no points.</summary>
        public void RepairAllInstant()
        {
            while (RepairOne(null)) { }
            for (int i = 0; i < boards.Length; i++) { boards[i].localPosition = boardHomePos[i]; boards[i].localRotation = boardHomeRot[i]; animStart[i] = -999f; }
        }

        /// <summary>One bit per board that is up (online: the host sends this).</summary>
        public byte BoardMask
        {
            get { int m = 0; for (int i = 0; i < present.Length && i < 8; i++) if (present[i]) m |= 1 << i; return (byte)m; }
        }

        public void RemoteBoards(byte mask)
        {
            for (int i = 0; i < present.Length && i < 8; i++)
            {
                bool up = (mask & (1 << i)) != 0;
                if (up == present[i]) continue;
                present[i] = up;
                BoardsRemaining += up ? 1 : -1;
                boards[i].gameObject.SetActive(up);
                if (up) { animStart[i] = Time.time; BoardRepaired?.Invoke(BoardsRemaining, null); }
                else BoardTorn?.Invoke(BoardsRemaining);
            }
        }

        private bool RepairOne(PlayerController by)
        {
            for (int i = 0; i < boards.Length; i++)
            {
                if (present[i]) continue;
                present[i] = true;
                animStart[i] = Time.time;
                boards[i].gameObject.SetActive(true);
                BoardsRemaining++;
                if (by != null)
                {
                    var points = by.GetComponent<PlayerPoints>();
                    if (points != null) points.Add(PlayerPoints.RepairPoints, "repair");
                }
                BoardRepaired?.Invoke(BoardsRemaining, by);
                return true;
            }
            return false;
        }

        private void Update()
        {
            // Boards fly back in from the inside when repaired.
            for (int i = 0; i < boards.Length; i++)
            {
                if (!present[i]) continue;
                float t = (Time.time - animStart[i]) / boardFlyTime;
                if (t >= 1f) { boards[i].localPosition = boardHomePos[i]; boards[i].localRotation = boardHomeRot[i]; continue; }
                float e = 1f - (1f - t) * (1f - t);
                boards[i].localPosition = Vector3.Lerp(boardHomePos[i] + new Vector3(0f, 0.4f, -1.2f), boardHomePos[i], e);
                boards[i].localRotation = Quaternion.Slerp(boardHomeRot[i] * Quaternion.Euler(0f, 0f, 60f), boardHomeRot[i], e);
            }
        }

        // ---------------------------------------------------------- IInteractable

        public bool IsHoldRepeat => true;
        public float RepeatInterval => repairInterval;
        public bool CanInteract(PlayerController player) => !IsFullyRepaired && IsOnInside(player);
        public string GetPrompt(PlayerController player) => CanInteract(player) ? "Hold F to repair barricade" : null;
        public void Interact(PlayerController player) { if (CanInteract(player)) RepairOne(player); }

        private bool IsOnInside(PlayerController player)
        {
            // +Z of the barricade points outside the building.
            Vector3 local = transform.InverseTransformPoint(player.transform.position);
            return local.z < 0f;
        }
    }
}
