using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace BarOwner.UI
{
    /// <summary>
    /// Menus on a gamepad (GDD L8, Steam Deck): whenever the mouse cursor would be showing (any menu, the laptop,
    /// the phone, a customer chat, build mode) and the pad was the last thing you touched, the right stick moves a
    /// glove pointer, A clicks, B right-clicks (cancel in build mode) and the triggers scroll. It's the Input
    /// System's <see cref="VirtualMouseInput"/>: a virtual mouse, so every screen that works with the mouse works
    /// with it, with no per-screen code. Touch the real mouse or keyboard and it hands back.
    /// </summary>
    public class GamepadCursor : MonoBehaviour
    {
        private VirtualMouseInput _virtual;
        private RectTransform _pointer;
        private Mouse _realMouse;
        private bool _padLast;

        /// <summary>Is the pad pointer up right now?</summary>
        public static bool Active { get; private set; }

        private static GamepadCursor _instance;

        /// <summary>Make the pad pointer (once: it survives the menu's scene reloads).</summary>
        public static GamepadCursor Create(Texture2D glove)
        {
            if (_instance != null) return _instance;
            var root = new GameObject("GamepadCursor", typeof(RectTransform), typeof(Canvas));
            DontDestroyOnLoad(root);
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000; // over every other canvas

            var pointerGo = new GameObject("Pointer", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var pointer = (RectTransform)pointerGo.transform;
            pointer.SetParent(root.transform, false);
            pointer.anchorMin = pointer.anchorMax = Vector2.zero;
            var img = pointerGo.GetComponent<Image>();
            img.raycastTarget = false;
            if (glove != null)
            {
                img.sprite = Sprite.Create(glove, new Rect(0, 0, glove.width, glove.height), new Vector2(20f / glove.width, 1f - 4f / glove.height));
                pointer.sizeDelta = new Vector2(glove.width, glove.height);
                pointer.pivot = img.sprite.pivot / new Vector2(glove.width, glove.height);
            }
            else
            {
                img.sprite = PubUi.Circle;
                img.color = new Color(0.98f, 0.76f, 0.36f);
                pointer.sizeDelta = new Vector2(22f, 22f);
                pointer.pivot = new Vector2(0.5f, 0.5f);
            }
            pointerGo.SetActive(false);

            var self = root.AddComponent<GamepadCursor>();
            _instance = self;
            self._pointer = pointer;

            // Set up while inactive: VirtualMouseInput adds its device and enables its actions in OnEnable.
            var holder = new GameObject("VirtualMouse");
            holder.SetActive(false);
            holder.transform.SetParent(root.transform, false);
            var v = holder.AddComponent<VirtualMouseInput>();
            v.cursorMode = VirtualMouseInput.CursorMode.SoftwareCursor;
            v.cursorGraphic = img;
            v.cursorTransform = pointer;
            v.cursorSpeed = 1100f;
            v.scrollSpeed = 30f;

            var stick = new InputAction("Pointer", InputActionType.Value, "<Gamepad>/rightStick");
            var click = new InputAction("Click", InputActionType.Button, "<Gamepad>/buttonSouth");
            var right = new InputAction("RightClick", InputActionType.Button, "<Gamepad>/buttonEast");
            var scroll = new InputAction("Scroll", InputActionType.Value);
            scroll.AddCompositeBinding("2DVector")
                .With("Up", "<Gamepad>/leftTrigger")
                .With("Down", "<Gamepad>/rightTrigger");
            v.stickAction = new InputActionProperty(stick);
            v.leftButtonAction = new InputActionProperty(click);
            v.rightButtonAction = new InputActionProperty(right);
            v.scrollWheelAction = new InputActionProperty(scroll);
            self._virtual = v;
            return self;
        }

        private void Update()
        {
            var pad = Gamepad.current;
            if (_realMouse == null || !_realMouse.added)
                _realMouse = InputSystem.devices.OfType<Mouse>().FirstOrDefault(m => !m.name.StartsWith("VirtualMouse"));

            // Who touched something last: the pad, or the real mouse/keyboard?
            if (pad != null && (pad.rightStick.ReadValue().sqrMagnitude > 0.09f || pad.leftStick.ReadValue().sqrMagnitude > 0.09f
                                || pad.buttonSouth.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame
                                || pad.startButton.wasPressedThisFrame || pad.dpad.ReadValue().sqrMagnitude > 0.25f))
                _padLast = true;
            if (_realMouse != null && (_realMouse.delta.ReadValue().sqrMagnitude > 4f || _realMouse.leftButton.wasPressedThisFrame)
                || Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame)
                _padLast = false;

            bool menu = Cursor.lockState != CursorLockMode.Locked;
            bool want = pad != null && _padLast && menu;
            if (want != Active)
            {
                Active = want;
                if (want)
                {
                    // Start where the real cursor was (or the middle of the screen).
                    Vector2 start = _realMouse != null ? _realMouse.position.ReadValue() : new Vector2(Screen.width / 2f, Screen.height / 2f);
                    _virtual.gameObject.SetActive(true);
                    var vm = _virtual.virtualMouse;
                    if (vm != null)
                    {
                        InputState.Change(vm.position, start);
                        _pointer.anchoredPosition = start;
                    }
                }
                else _virtual.gameObject.SetActive(false);
                _pointer.gameObject.SetActive(want);
            }
            // The pad has the pointer: keep the system cursor out of the way (menus switch it back on).
            if (Active && Cursor.visible) Cursor.visible = false;
            if (!Active && menu && !Cursor.visible) Cursor.visible = true;
        }
    }
}
