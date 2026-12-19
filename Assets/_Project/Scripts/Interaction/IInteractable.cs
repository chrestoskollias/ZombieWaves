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

    /// <summary>
    /// An interactable that fills its own hold bar (e.g. reviving a teammate takes 4 s of holding F).
    /// The interactor shows this value instead of its per-repeat progress.
    /// </summary>
    public interface IHoldProgress
    {
        float GetHoldProgress(PlayerController player);
    }
}
