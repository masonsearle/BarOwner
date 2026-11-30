using System;
using BarOwner.Localization;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace BarOwner.UI
{
    /// <summary>
    /// A small "pick one" card in the middle of the screen (the mixer gun, the garnish tray): click an option and it
    /// closes. E / Tab / Esc or walking away closes it. Builds itself; local to each player.
    /// </summary>
    public class QuickPickPanel : MonoBehaviour
    {
        private static readonly Color Cream = new(1f, 0.94f, 0.84f), Muted = new(1f, 0.88f, 0.7f, 0.65f);
        private static QuickPickPanel _instance;

        private Transform _card, _list;
        private Text _title;
        private Transform _anchor;
        private Action<int> _onPick;
        private int _openedFrame;
        private bool _open;

        public static bool IsOpen => _instance != null && _instance._open;
        public static int LastClosedFrame { get; private set; } = -10;

        public static void Open(string title, string[] options, Action<int> onPick, Transform near)
        {
            if (_instance == null) Create();
            _instance.Show(title, options, onPick, near);
        }

        public static void Close()
        {
            if (IsOpen) _instance.Hide();
        }

        private static void Create()
        {
            var go = new GameObject("QuickPickPanel");
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 60;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            go.AddComponent<GraphicRaycaster>();
            if (PubUi.Font == null) PubUi.Font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _instance = go.AddComponent<QuickPickPanel>();
            var card = PubUi.Img(go.transform, "Card", Vector2.zero, new Vector2(520f, 420f), new Color(0.1f, 0.13f, 0.16f, 0.97f), PubUi.Rounded, raycast: true);
            _instance._card = card.transform;
            _instance._title = PubUi.Label(card.transform, "", new Vector2(0f, 170f), new Vector2(480f, 50f), 32, Cream, TextAnchor.MiddleCenter, FontStyle.Bold);
            PubUi.Label(card.transform, Loc.T("Click one  ·  [E] / [Esc] to close"), new Vector2(0f, -180f), new Vector2(480f, 30f), 17, Muted, TextAnchor.MiddleCenter);
            _instance._list = PubUi.Box("List", card.transform, Vector2.zero, new Vector2(480f, 300f));
            _instance._card.gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        private void Show(string title, string[] options, Action<int> onPick, Transform near)
        {
            _title.text = title;
            _onPick = onPick;
            _anchor = near;
            PubUi.Clear(_list);
            int rows = (options.Length + 1) / 2;
            for (int i = 0; i < options.Length; i++)
            {
                int index = i, col = i % 2, row = i / 2;
                var pos = new Vector2(options.Length == 1 ? 0f : -118f + col * 236f, (rows - 1) * 34f - row * 68f);
                PubUi.Btn(_list, options[i], pos, new Vector2(226f, 58f), new Color(0.16f, 0.2f, 0.24f, 0.95f), Cream, 22, () => Pick(index));
            }
            _open = true;
            _openedFrame = Time.frameCount;
            _card.gameObject.SetActive(true);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private void Pick(int index)
        {
            var pick = _onPick;
            Hide();
            pick?.Invoke(index);
        }

        private void Hide()
        {
            _open = false;
            _onPick = null;
            LastClosedFrame = Time.frameCount;
            _card.gameObject.SetActive(false);
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private void Update()
        {
            if (!_open) return;
            var cam = Camera.main;
            if (_anchor == null || cam != null && (cam.transform.position - _anchor.position).sqrMagnitude > 9f) { Hide(); return; }
            if (Time.frameCount > _openedFrame + 1)
            {
                var kb = Keyboard.current;
                if (Player.GameInput.Pressed(Player.GameAction.Interact) || kb != null && kb.tabKey.wasPressedThisFrame) { Hide(); return; }
            }
            if (Cursor.lockState != CursorLockMode.None) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
        }
    }
}
