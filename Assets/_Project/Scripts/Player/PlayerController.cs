using UnityEngine;
using ZombieWaves.Input;

namespace ZombieWaves.Player
{
    /// <summary>
    /// The player's "brain". It is the only place that takes the input frame and
    /// hands it to the separate systems (look, movement, weapons, interaction).
    /// Each system knows nothing about the others or about the Input System,
    /// which keeps them easy to network later.
    /// </summary>
    [RequireComponent(typeof(PlayerMotor), typeof(PlayerLook))]
    public class PlayerController : MonoBehaviour
    {
        [SerializeField] private PlayerInputReader inputReader;
        [SerializeField] private PlayerMotor motor;
        [SerializeField] private PlayerLook look;

        private readonly System.Collections.Generic.List<IPlayerTickable> tickables = new System.Collections.Generic.List<IPlayerTickable>();
        private bool paused;
        private PlayerHealth health;

        public PlayerMotor Motor => motor;
        public PlayerLook Look => look;
        public bool Paused => paused;
        public PlayerInputFrame LastInput { get; private set; }

        /// <summary>
        /// Set while the player mans a mounted gun: the gun places the player and the view, there is no walking,
        /// and only the systems marked IRunsWhileMounted (the gun rules, the Interact button) keep running.
        /// </summary>
        public IPlayerMount Mount { get; set; }

        /// <summary>
        /// When set, this input is used instead of the local keyboard/mouse/gamepad.
        /// Used by automated editor tests now, and by remote (networked) players later.
        /// </summary>
        public PlayerInputFrame? ExternalInput { get; set; }

        /// <summary>Scale applied to look speed (weapons lower it while aiming).</summary>
        public float LookSensitivityScale { get; set; } = 1f;

        private void Awake()
        {
            if (motor == null) motor = GetComponent<PlayerMotor>();
            if (look == null) look = GetComponent<PlayerLook>();
            if (inputReader == null) inputReader = GetComponent<PlayerInputReader>();
            health = GetComponent<PlayerHealth>();
            GetComponentsInChildren(true, tickables);
            tickables.Sort((a, b) => a.TickOrder.CompareTo(b.TickOrder));
        }

        private void Start() => SetPaused(false);

        private void Update()
        {
            float dt = Time.deltaTime;
            PlayerInputFrame input = ExternalInput ?? (inputReader != null ? inputReader.Current : new PlayerInputFrame { SelectSlot = -1 });

            if (input.PausePressed) SetPaused(!paused);
            // Clicking back into the game window re-locks the cursor.
            if (!paused && Cursor.lockState != CursorLockMode.Locked && input.FirePressed) LockCursor(true);

            if (paused) input = new PlayerInputFrame { SelectSlot = -1 };
            // Shooting or aiming stops a sprint (COD style).
            if (input.FireHeld || input.AimHeld) input.SprintHeld = false;
            LastInput = input;

            // bled out: spectating a teammate (PlayerSpectator moves the camera), nothing else runs
            if (health != null && health.IsDead) return;

            look.Tick(input, LookSensitivityScale, dt);
            if (Mount != null)
            {
                Mount.TickMounted(this, input, dt);
                if (Mount != null) // still on the gun (being knocked down lets go of it)
                {
                    foreach (var t in tickables) if (t is IRunsWhileMounted) t.Tick(this, input, dt);
                    return;
                }
            }
            motor.Tick(input, dt);
            foreach (var t in tickables) t.Tick(this, input, dt);
        }

        public void SetPaused(bool value)
        {
            paused = value;
            LockCursor(!paused);
        }

        private static void LockCursor(bool locked)
        {
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }
    }

    /// <summary>A mounted gun the player is manning. Called each frame after the look has turned, before the gun rules.</summary>
    public interface IPlayerMount
    {
        void TickMounted(PlayerController player, in PlayerInputFrame input, float dt);
    }

    /// <summary>Marks the systems that keep running while the player mans a mounted gun.</summary>
    public interface IRunsWhileMounted { }

    /// <summary>Systems that the PlayerController updates each frame with the input frame.</summary>
    public interface IPlayerTickable
    {
        int TickOrder { get; }
        void Tick(PlayerController player, in PlayerInputFrame input, float dt);
    }
}
