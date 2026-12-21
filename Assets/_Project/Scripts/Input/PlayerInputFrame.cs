using UnityEngine;

namespace ZombieWaves.Input
{
    /// <summary>
    /// Everything the player asked for during one frame, as plain data.
    /// Movement, looking and weapons only ever read this struct, never the
    /// Input System directly. For online co-op the same struct can be sent
    /// over the network, so the rest of the code does not need to change.
    /// </summary>
    [System.Serializable]
    public struct PlayerInputFrame
    {
        public Vector2 Move;        // -1..1 on each axis
        public Vector2 LookDelta;   // degrees to turn this frame (x = yaw, y = pitch)
        public bool FireHeld;
        public bool FirePressed;    // went down this frame
        public bool AimHeld;
        public bool ReloadPressed;
        public bool InteractHeld;
        public bool InteractPressed;
        public bool SwitchPressed;  // cycle to the other weapon
        public int SelectSlot;      // -1 = none, 0 or 1 = pick that slot
        public bool SprintHeld;
        public bool CrouchPressed;  // toggles crouch
        public bool CrouchHeld;     // holding crouch drops to prone
        public bool PronePressed;   // toggles prone
        public bool MeleePressed;   // knife (E / right stick press)
        public bool LethalPressed;  // throw a frag grenade or molotov (G / right bumper)
        public bool TacticalPressed; // throw a flashbang (T / D-pad up)
        public bool LethalHeld;     // keep holding to hold the grenade ready (aim, cook with reload); let go to throw
        public bool TacticalHeld;
        public bool JumpPressed;
        public bool PausePressed;
    }
}
