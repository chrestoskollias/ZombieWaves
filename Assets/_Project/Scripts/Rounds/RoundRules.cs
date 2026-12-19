using UnityEngine;

namespace ZombieWaves.Rounds
{
    /// <summary>
    /// How hard each round is. Pure maths, no scene objects, so it can be tested and tuned
    /// on its own. Round 1 is easy; every later round is at least as hard as the one before,
    /// and there is no last round.
    /// </summary>
    public static class RoundRules
    {
        /// <summary>Most zombies alive at once; the rest of the round waits its turn.</summary>
        public const int MaxAliveAtOnce = 24;

        /// <summary>Zombies in a round: 6, 9, 12 ... (+3 a round), and 75% more per extra player.</summary>
        public static int ZombieCount(int round, int players)
        {
            round = Mathf.Max(1, round);
            players = Mathf.Max(1, players);
            int solo = 3 + 3 * round;
            return Mathf.CeilToInt(solo * (1f + 0.75f * (players - 1)));
        }

        /// <summary>
        /// Zombie health versus the type's base health: half in round 1 (two pistol body
        /// shots kill a walker), full by round 10, then 10% more every round after that.
        /// </summary>
        public static float HealthMultiplier(int round)
        {
            round = Mathf.Max(1, round);
            if (round <= 10) return Mathf.Lerp(0.5f, 1f, (round - 1) / 9f);
            return Mathf.Pow(1.1f, round - 10);
        }

        /// <summary>Walkers and Brutes speed up by 2.5% a round, up to 35% faster. Runners up to 10%.</summary>
        public static float SpeedMultiplier(int round, bool runner)
        {
            float m = 1f + Mathf.Min(0.35f, 0.025f * (Mathf.Max(1, round) - 1));
            return runner ? Mathf.Min(1.1f, m) : m;
        }

        /// <summary>Share of Runners: none before round 5, then 15% rising 3% a round to 45%.</summary>
        public static float RunnerShare(int round) =>
            round < 5 ? 0f : Mathf.Min(0.45f, 0.15f + 0.03f * (round - 5));

        /// <summary>Share of Brutes: none before round 10, then 6% rising 1% a round to 20%.</summary>
        public static float BruteShare(int round) =>
            round < 10 ? 0f : Mathf.Min(0.2f, 0.06f + 0.01f * (round - 10));

        /// <summary>Seconds between spawns: 2 s in round 1, down 0.1 s a round to 0.4 s.</summary>
        public static float SpawnInterval(int round) =>
            Mathf.Max(0.4f, 2f - 0.1f * (Mathf.Max(1, round) - 1));

        /// <summary>
        /// How long a downed player lasts before bleeding out: 30 s in round 1, 4% shorter
        /// every round (about 21 s in round 10, 14 s in round 20), never under 8 s.
        /// </summary>
        public static float BleedOutTime(int round) =>
            Mathf.Max(8f, 30f * Mathf.Pow(0.96f, Mathf.Max(1, round) - 1));
    }
}
