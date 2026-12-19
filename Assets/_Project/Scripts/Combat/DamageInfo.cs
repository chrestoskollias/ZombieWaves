using UnityEngine;

namespace ZombieWaves.Combat
{
    /// <summary>One hit of damage: how much, where, from whom.</summary>
    public struct DamageInfo
    {
        /// <summary>WeaponId of a knife slash (worth more points on a kill).</summary>
        public const string KnifeWeaponId = "knife";

        public float Amount;
        public Vector3 Point;
        public Vector3 Direction;
        public GameObject Source;     // who caused it (player, zombie...)
        public bool IsHeadshot;
        public string WeaponId;

        public DamageInfo(float amount, Vector3 point, Vector3 direction, GameObject source, string weaponId = null, bool headshot = false)
        {
            Amount = amount; Point = point; Direction = direction; Source = source; WeaponId = weaponId; IsHeadshot = headshot;
        }
    }

    /// <summary>Anything that can be shot or hurt.</summary>
    public interface IDamageable
    {
        bool CanTakeDamage { get; }
        void TakeDamage(DamageInfo info);
    }
}
