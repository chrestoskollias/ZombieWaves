using UnityEngine;
using ZombieWaves.Interaction;
using ZombieWaves.Weapons;

namespace ZombieWaves.Player
{
    /// <summary>
    /// The reviver's side of a revive: while this player is reviving a teammate they kneel
    /// (camera drops, can't move or jump), the gun is lowered and can't be fired, and the body
    /// plays the kneeling animation (PlayerBodyAnimator reads <see cref="IsReviving"/>).
    /// </summary>
    [DefaultExecutionOrder(-50)] // before PlayerController, so movement/shooting stop the same frame
    public class PlayerReviveState : MonoBehaviour
    {
        [SerializeField] private PlayerController player;
        [SerializeField] private WeaponController weapons;

        public bool IsReviving { get; private set; }
        public ReviveTarget Target { get; private set; }
        /// <summary>Online: the other player is reviving someone (their PC says so).</summary>
        public bool RemoteReviving { get; set; }

        private void Awake()
        {
            if (player == null) player = GetComponent<PlayerController>();
            if (weapons == null) weapons = GetComponent<WeaponController>();
        }

        private void Update()
        {
            Target = ReviveTarget.RevivedBy(player);
            bool reviving = Target != null || RemoteReviving;
            if (reviving == IsReviving) return;
            IsReviving = reviving;
            if (weapons != null) weapons.SetReviveBusy(reviving);
            if (player != null) player.Motor.Reviving = reviving;
        }

        private void OnDisable()
        {
            if (!IsReviving) return;
            IsReviving = false;
            Target = null;
            if (weapons != null) weapons.SetReviveBusy(false);
            if (player != null) player.Motor.Reviving = false;
        }
    }
}
