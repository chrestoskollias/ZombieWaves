using System;
using UnityEngine;
using ZombieWaves.Rounds;

namespace ZombieWaves.Weapons
{
    /// <summary>
    /// The grenades a player carries, COD style: one lethal slot (frag grenades or molotovs,
    /// whichever you last bought) and one tactical slot (flashbangs). You start with 2 frags and
    /// get 2 more lethals at the start of every round, up to 4. Flashbangs only come from the wall
    /// buy and Max Ammo.
    /// </summary>
    public class ThrowableInventory : MonoBehaviour
    {
        [SerializeField] private ThrowablesConfig config;

        public ThrowablesConfig Config => config;
        public ThrowableKind LethalKind { get; private set; } = ThrowableKind.Frag;
        public int LethalCount { get; private set; }
        public int TacticalCount { get; private set; }
        public int MaxLethals => config != null ? config.maxLethals : 4;
        public int MaxTacticals => config != null ? config.maxTacticals : 3;

        /// <summary>Anything changed (HUD).</summary>
        public event Action Changed;

        private RoundManager rounds;

        private void Awake() => ResetToStart();

        private void Start()
        {
            rounds = FindAnyObjectByType<RoundManager>();
            if (rounds != null) { rounds.RoundStarted += OnRoundStarted; rounds.NewGame += ResetToStart; }
        }

        private void OnDestroy()
        {
            if (rounds != null) { rounds.RoundStarted -= OnRoundStarted; rounds.NewGame -= ResetToStart; }
        }

        /// <summary>What a fresh player carries: 2 frags, no flashbangs.</summary>
        public void ResetToStart()
        {
            LethalKind = ThrowableKind.Frag;
            LethalCount = config != null ? config.startingLethals : 2;
            TacticalCount = 0;
            Changed?.Invoke();
        }

        // Round 1 is covered by the starting grenades; each later round tops the lethal slot up.
        private void OnRoundStarted(int round) { if (round > 1) AddRoundLethals(); }

        public void AddRoundLethals()
        {
            int per = config != null ? config.lethalsPerRound : 2;
            LethalCount = Mathf.Min(MaxLethals, LethalCount + per);
            Changed?.Invoke();
        }

        public int CountOf(ThrowableKind kind) =>
            kind == ThrowableKind.Flashbang ? TacticalCount : (kind == LethalKind ? LethalCount : 0);

        public int MaxOf(ThrowableKind kind) => kind == ThrowableKind.Flashbang ? MaxTacticals : MaxLethals;

        public bool IsFull(ThrowableKind kind) => CountOf(kind) >= MaxOf(kind);

        /// <summary>Uses one. False if there is none of that kind.</summary>
        public bool TryTake(ThrowableKind kind)
        {
            if (kind == ThrowableKind.Flashbang)
            {
                if (TacticalCount <= 0) return false;
                TacticalCount--;
            }
            else
            {
                if (kind != LethalKind || LethalCount <= 0) return false;
                LethalCount--;
            }
            Changed?.Invoke();
            return true;
        }

        /// <summary>
        /// A wall buy: fills that kind to the max. Buying the other lethal swaps the lethal slot over
        /// (your frags are traded for molotovs, or back).
        /// </summary>
        public void Fill(ThrowableKind kind)
        {
            if (kind == ThrowableKind.Flashbang) TacticalCount = MaxTacticals;
            else { LethalKind = kind; LethalCount = MaxLethals; }
            Changed?.Invoke();
        }

        /// <summary>Max Ammo: both slots full.</summary>
        public void RefillAll()
        {
            LethalCount = MaxLethals;
            TacticalCount = MaxTacticals;
            Changed?.Invoke();
        }

        /// <summary>For tests and debugging.</summary>
        public void Set(ThrowableKind lethalKind, int lethals, int tacticals)
        {
            LethalKind = lethalKind == ThrowableKind.Flashbang ? ThrowableKind.Frag : lethalKind;
            LethalCount = Mathf.Clamp(lethals, 0, MaxLethals);
            TacticalCount = Mathf.Clamp(tacticals, 0, MaxTacticals);
            Changed?.Invoke();
        }
    }
}
