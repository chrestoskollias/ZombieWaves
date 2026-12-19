using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZombieWaves.Weapons
{
    /// <summary>
    /// The guns a player carries: two slots (COD style). Taking a third gun replaces
    /// the one in your hands. Knows nothing about firing; WeaponController does that.
    /// </summary>
    public class WeaponInventory : MonoBehaviour
    {
        public const int SlotCount = 2;

        [SerializeField] private List<WeaponDefinition> startingWeapons = new List<WeaponDefinition>();

        private readonly WeaponInstance[] slots = new WeaponInstance[SlotCount];
        public int CurrentSlot { get; private set; }
        public WeaponInstance Current => slots[CurrentSlot];

        /// <summary>Raised whenever the weapon in hand or the slot contents change.</summary>
        public event Action Changed;

        private void Awake()
        {
            for (int i = 0; i < startingWeapons.Count && i < SlotCount; i++)
                if (startingWeapons[i] != null) slots[i] = new WeaponInstance(startingWeapons[i]);
            CurrentSlot = 0;
        }

        public WeaponInstance GetSlot(int index) => index >= 0 && index < SlotCount ? slots[index] : null;

        public bool Has(WeaponDefinition def) => IndexOf(def) >= 0;

        public int IndexOf(WeaponDefinition def)
        {
            for (int i = 0; i < SlotCount; i++) if (slots[i] != null && slots[i].Definition == def) return i;
            return -1;
        }

        public int OtherSlot => (CurrentSlot + 1) % SlotCount;
        public bool HasOtherWeapon => slots[OtherSlot] != null;

        /// <summary>
        /// Gives a gun. Already carried: refills its ammo. Free slot: goes there and is equipped.
        /// Both full: replaces the gun in hand. Returns the slot used.
        /// </summary>
        public int Give(WeaponDefinition def)
        {
            int existing = IndexOf(def);
            if (existing >= 0) { slots[existing].RefillAll(); Select(existing, true); return existing; }
            int slot = -1;
            for (int i = 0; i < SlotCount; i++) if (slots[i] == null) { slot = i; break; }
            if (slot < 0) slot = CurrentSlot;
            slots[slot] = new WeaponInstance(def);
            CurrentSlot = slot;
            Changed?.Invoke();
            return slot;
        }

        public bool Select(int index, bool force = false)
        {
            if (index < 0 || index >= SlotCount || slots[index] == null) return false;
            if (index == CurrentSlot && !force) return false;
            CurrentSlot = index;
            Changed?.Invoke();
            return true;
        }

        public bool SwitchToOther() => HasOtherWeapon && Select(OtherSlot);

        /// <summary>Back to the loadout a new game starts with (full ammo).</summary>
        public void ResetToStartingWeapons()
        {
            for (int i = 0; i < SlotCount; i++)
                slots[i] = i < startingWeapons.Count && startingWeapons[i] != null ? new WeaponInstance(startingWeapons[i]) : null;
            CurrentSlot = 0;
            Changed?.Invoke();
        }

        public void RefillAllReserve()
        {
            foreach (var w in slots) w?.RefillReserve();
            Changed?.Invoke();
        }
    }
}
