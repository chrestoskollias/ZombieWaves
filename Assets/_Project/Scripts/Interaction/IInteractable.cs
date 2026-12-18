using ZombieWaves.Player;

namespace ZombieWaves.Interaction
{
    /// <summary>
    /// Anything the player can use with the Interact button (F / LB):
    /// barricades, ammo crates, weapon pickups, later doors and wall-buys.
    /// </summary>
    public interface IInteractable
    {
        /// <summary>Text shown on screen, e.g. "Hold F to repair barricade". Null hides the prompt.</summary>
        string GetPrompt(PlayerController player);
        bool CanInteract(PlayerController player);
        /// <summary>True: keeps acting every RepeatInterval seconds while the button is held.</summary>
        bool IsHoldRepeat { get; }
        float RepeatInterval { get; }
        void Interact(PlayerController player);
        UnityEngine.Transform transform { get; }
    }
}
