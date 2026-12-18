using UnityEngine;

namespace ZombieWaves.Weapons
{
    /// <summary>
    /// A gun the player is carrying: which definition, plus its current ammo.
    /// Plain data (no MonoBehaviour) so it is easy to save or send over the network.
    /// </summary>
    [System.Serializable]
    public class WeaponInstance
    {
        public WeaponDefinition Definition;
        public int AmmoInMagazine;
        public int ReserveAmmo;

        public WeaponInstance(WeaponDefinition definition)
        {
            Definition = definition;
            AmmoInMagazine = definition.magazineSize;
            ReserveAmmo = definition.maxReserveAmmo;
        }

        public bool MagazineFull => AmmoInMagazine >= Definition.magazineSize;
        public bool CanReload => !MagazineFull && ReserveAmmo > 0;
        public bool IsEmpty => AmmoInMagazine <= 0 && ReserveAmmo <= 0;

        /// <summary>Moves rounds from reserve into the magazine. Returns rounds loaded.</summary>
        public int Reload(int maxRounds = int.MaxValue)
        {
            int need = Definition.magazineSize - AmmoInMagazine;
            int take = Mathf.Min(need, ReserveAmmo, maxRounds);
            AmmoInMagazine += take;
            ReserveAmmo -= take;
            return take;
        }

        public void RefillReserve() => ReserveAmmo = Definition.maxReserveAmmo;
        public void RefillAll() { AmmoInMagazine = Definition.magazineSize; ReserveAmmo = Definition.maxReserveAmmo; }
    }
}
