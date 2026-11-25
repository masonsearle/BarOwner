using BarOwner.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using BarOwner.Localization;

namespace BarOwner.Player
{
    /// <summary>
    /// Reads the project-wide input actions (Assets/InputSystem_Actions) for the LOCAL player only.
    /// Starts disabled; PlayerMotor enables it on the owning client when the player spawns.
    /// Also re-captures the cursor when you click back into the game (Esc / the pause menu is GameMenus' job).
    /// </summary>
    public class PlayerInputReader : MonoBehaviour
    {
        private InputAction _move, _look, _jump, _sprint, _grab, _interact;

        /// <summary>True when the local player should respond to gameplay input (cursor captured).</summary>
        public bool GameplayActive => isActiveAndEnabled && !GameMenus.AnyOpen && Cursor.lockState == CursorLockMode.Locked && !Games.Minigame.Active;

        public Vector2 Move => GameplayActive && _move != null ? _move.ReadValue<Vector2>() : Vector2.zero;
        public Vector2 Look => GameplayActive && _look != null ? _look.ReadValue<Vector2>() : Vector2.zero;
        public bool Sprint => GameplayActive && _sprint != null && _sprint.IsPressed();
        public bool JumpPressed => GameplayActive && _jump != null && _jump.WasPressedThisFrame();

        /// <summary>Left mouse / right trigger: pick up, or drop what you're holding.</summary>
        public bool GrabPressed => GameplayActive && _grab != null && _grab.WasPressedThisFrame();

        /// <summary>E / gamepad north: use the thing you're looking at.</summary>
        public bool InteractPressed => GameplayActive && _interact != null && _interact.WasPressedThisFrame();

        /// <summary>Interact button currently down (for hold-to-use things like taps).</summary>
        public bool InteractHeld => GameplayActive && _interact != null && _interact.IsPressed();

        /// <summary>F / d-pad up: talk to (or inspect) the person you're looking at.</summary>
        public bool TalkPressed
        {
            get
            {
                if (!GameplayActive) return false;
                bool key = Keyboard.current != null && Keyboard.current.fKey.wasPressedThisFrame;
                bool pad = Gamepad.current != null && Gamepad.current.dpad.up.wasPressedThisFrame;
                return key || pad;
            }
        }

        /// <summary>Right mouse / left trigger: throw the held object.</summary>
        public bool ThrowPressed
        {
            get
            {
                if (!GameplayActive) return false;
                bool mouse = Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame;
                bool pad = Gamepad.current != null && Gamepad.current.leftTrigger.wasPressedThisFrame;
                return mouse || pad;
            }
        }

        /// <summary>Q / R held: turn the held object left / right (-1..1). (E is Interact.)</summary>
        public float Rotate
        {
            get
            {
                if (!GameplayActive || Keyboard.current == null) return 0f;
                float r = 0f;
                if (Keyboard.current.qKey.isPressed) r -= 1f;
                if (Keyboard.current.rKey.isPressed) r += 1f;
                return r;
            }
        }

        /// <summary>Mouse wheel in notches (+1 / -1), used to push/pull the held object.</summary>
        public float Scroll
        {
            get
            {
                if (!GameplayActive || Mouse.current == null) return 0f;
                float y = Mouse.current.scroll.ReadValue().y;
                return Mathf.Abs(y) < 0.01f ? 0f : Mathf.Sign(y);
            }
        }

        private void Awake()
        {
            var actions = InputSystem.actions;
            if (actions == null)
            {
                Debug.LogError("[PlayerInputReader] No project-wide input actions assigned. " +
                               Loc.T("Set them in Edit > Project Settings > Input System Package."));
                return;
            }

            _move = actions.FindAction("Player/Move");
            _look = actions.FindAction("Player/Look");
            _jump = actions.FindAction("Player/Jump");
            _sprint = actions.FindAction("Player/Sprint");
            _grab = actions.FindAction("Player/Attack");
            _interact = actions.FindAction("Player/Interact");
            actions.FindActionMap("Player")?.Enable();
        }

        private void OnEnable() => SetCursorLocked(true);
        private void OnDisable() => SetCursorLocked(false);

        private void Update()
        {
            // Re-capture on mouse *release* (after alt-tabbing) so that click never counts as a grab.
            if (!GameMenus.AnyOpen && Cursor.lockState != CursorLockMode.Locked && Mouse.current != null &&
                Mouse.current.leftButton.wasReleasedThisFrame)
                SetCursorLocked(true);
        }

        private static void SetCursorLocked(bool locked)
        {
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }
    }
}
