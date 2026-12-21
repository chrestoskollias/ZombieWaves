using UnityEngine;
using UnityEngine.InputSystem;

namespace ZombieWaves.Input
{
    /// <summary>
    /// Reads the "Player" action map from ZombieWavesControls and turns it
    /// into a <see cref="PlayerInputFrame"/> once per frame.
    /// This is the only script in the game that talks to the Input System.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class PlayerInputReader : MonoBehaviour
    {
        [SerializeField] private InputActionAsset actions;

        [Header("Look sensitivity")]
        [Tooltip("Degrees per mouse count.")]
        [SerializeField] private float mouseSensitivity = 0.08f;
        [Tooltip("Degrees per second at full stick.")]
        [SerializeField] private float gamepadLookSpeed = 160f;
        [SerializeField] private bool invertY;

        private InputAction move, look, lookPad, fire, aim, reload, interact, switchWeapon, weapon1, weapon2, sprint, crouch, prone, melee, lethal, tactical, jump, pause;
        private InputActionMap map;

        public PlayerInputFrame Current { get; private set; }
        public bool InputEnabled { get; set; } = true;

        public float MouseSensitivity { get => mouseSensitivity; set => mouseSensitivity = value; }

        private void Awake()
        {
            if (actions == null)
            {
                Debug.LogError("[PlayerInputReader] No InputActionAsset assigned.", this);
                enabled = false;
                return;
            }
            // Each player gets its own copy so two local players never share state.
            actions = Instantiate(actions);
            map = actions.FindActionMap("Player", true);
            move = map.FindAction("Move", true);
            look = map.FindAction("Look", true);
            lookPad = map.FindAction("LookGamepad", true);
            fire = map.FindAction("Fire", true);
            aim = map.FindAction("Aim", true);
            reload = map.FindAction("Reload", true);
            interact = map.FindAction("Interact", true);
            switchWeapon = map.FindAction("SwitchWeapon", true);
            weapon1 = map.FindAction("Weapon1", true);
            weapon2 = map.FindAction("Weapon2", true);
            sprint = map.FindAction("Sprint", true);
            crouch = map.FindAction("Crouch", true);
            prone = map.FindAction("Prone", true);
            melee = map.FindAction("Melee", true);
            lethal = map.FindAction("Lethal", true);
            tactical = map.FindAction("Tactical", true);
            jump = map.FindAction("Jump", true);
            pause = map.FindAction("Pause", true);
        }

        private void OnEnable() { map?.Enable(); }
        private void OnDisable() { map?.Disable(); }
        private void OnDestroy() { if (actions != null) Destroy(actions); }

        private void Update()
        {
            var f = new PlayerInputFrame { SelectSlot = -1 };
            f.PausePressed = pause.WasPressedThisFrame();

            if (InputEnabled)
            {
                f.Move = Vector2.ClampMagnitude(move.ReadValue<Vector2>(), 1f);

                Vector2 mouse = look.ReadValue<Vector2>() * mouseSensitivity;
                Vector2 pad = lookPad.ReadValue<Vector2>() * (gamepadLookSpeed * Time.deltaTime);
                Vector2 delta = mouse + pad;
                if (invertY) delta.y = -delta.y;
                f.LookDelta = delta;

                f.FireHeld = fire.IsPressed();
                f.FirePressed = fire.WasPressedThisFrame();
                f.AimHeld = aim.IsPressed();
                f.ReloadPressed = reload.WasPressedThisFrame();
                f.InteractHeld = interact.IsPressed();
                f.InteractPressed = interact.WasPressedThisFrame();
                f.SwitchPressed = switchWeapon.WasPressedThisFrame();
                if (weapon1.WasPressedThisFrame()) f.SelectSlot = 0;
                if (weapon2.WasPressedThisFrame()) f.SelectSlot = 1;
                f.SprintHeld = sprint.IsPressed();
                f.CrouchPressed = crouch.WasPressedThisFrame();
                f.CrouchHeld = crouch.IsPressed();
                f.PronePressed = prone.WasPressedThisFrame();
                f.MeleePressed = melee.WasPressedThisFrame();
                f.LethalPressed = lethal.WasPressedThisFrame();
                f.TacticalPressed = tactical.WasPressedThisFrame();
                f.LethalHeld = lethal.IsPressed();
                f.TacticalHeld = tactical.IsPressed();
                f.JumpPressed = jump.WasPressedThisFrame();
            }
            Current = f;
        }
    }
}
