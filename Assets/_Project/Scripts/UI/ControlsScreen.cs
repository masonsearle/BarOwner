using System;
using System.Collections.Generic;
using BarOwner.Player;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.UI
{
    /// <summary>
    /// Settings → Change keys (GDD L8): every game control with the key it's on. Click a key, press the new one
    /// (Esc cancels); a key used twice shows in red with what else is on it. Reset puts everything back. The gamepad
    /// layout is fixed and listed underneath.
    /// </summary>
    public class ControlsScreen : MonoBehaviour
    {
        private static readonly Color Cream = new(1f, 0.94f, 0.84f), Muted = new(1f, 0.88f, 0.7f, 0.6f);
        private static readonly Color Gold = new(0.98f, 0.76f, 0.36f), Clash = new(1f, 0.45f, 0.38f);

        private Action _onClose;
        private Action<Button> _style;
        private Font _body, _display;
        private readonly List<(GameAction action, Button key, Text keyText, Text label, Text note)> _rows = new();
        private InputActionRebindingExtensions.RebindingOperation _op;
        private int _finishedFrame = -1;

        public bool IsOpen => gameObject.activeSelf;
        public bool Rebinding => _op != null;

        public static ControlsScreen Create(Transform parent, Action<Button> style, Font body, Font display, Action onClose)
        {
            var root = PubUi.Fill("ControlsMenu", parent);
            var screen = root.gameObject.AddComponent<ControlsScreen>();
            screen._style = style;
            screen._body = body != null ? body : PubUi.Font;
            screen._display = display != null ? display : screen._body;
            screen._onClose = onClose;
            screen.Build();
            root.gameObject.SetActive(false);
            return screen;
        }

        public void Open()
        {
            gameObject.SetActive(true);
            transform.SetAsLastSibling();
            Refresh();
        }

        public void Close()
        {
            CancelRebind();
            gameObject.SetActive(false);
            _onClose?.Invoke();
        }

        private void OnDisable() => CancelRebind();

        private void Update()
        {
            // Esc backs out (unless it was the Esc that just cancelled a rebind); gamepad B too.
            if (Rebinding || Time.frameCount <= _finishedFrame + 1) return;
            bool back = Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame
                        || Gamepad.current != null && Gamepad.current.buttonEast.wasPressedThisFrame;
            if (back) Close();
        }

        // ---------------------------------------------------------------- layout

        private void Build()
        {
            var dim = gameObject.AddComponent<Image>();
            dim.color = new Color(0.05f, 0.03f, 0.02f, 0.6f);

            var actions = (GameAction[])Enum.GetValues(typeof(GameAction));
            int perColumn = Mathf.CeilToInt(actions.Length / 2f);
            const float colW = 440f, gap = 70f, rowStep = 48f, keyW = 150f;
            float inset = HudKit.FrameSprite != null ? HudKit.FrameInset : 36f;
            float contentH = 70f + perColumn * rowStep + 20f + 88f + 16f + 52f;
            var size = new Vector2(colW * 2f + gap + inset * 2f, contentH + inset * 2f);

            var card = PubUi.Img(transform, "Card", Vector2.zero, size, new Color(0.12f, 0.085f, 0.06f, 0.97f), PubUi.Rounded, raycast: true);
            HudKit.Frame(card);
            card.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(0f, -8f);
            card.gameObject.AddComponent<PopIn>().From = 0.94f;
            var c = card.transform;
            float top = contentH / 2f;

            var title = PubUi.Label(c, Loc.T("CONTROLS"), new Vector2(0f, top - 30f), new Vector2(600f, 60f), 44, Cream, TextAnchor.MiddleCenter, FontStyle.Bold);
            title.font = _display;
            HudKit.Ribbon(title);

            float y0 = top - 70f - rowStep / 2f;
            for (int i = 0; i < actions.Length; i++)
            {
                int col = i / perColumn, row = i % perColumn;
                float cx = (col == 0 ? -1f : 1f) * (colW + gap) / 2f, y = y0 - row * rowStep;
                var a = actions[i];

                var back = PubUi.Img(c, "Row", new Vector2(cx, y), new Vector2(colW, rowStep - 6f), new Color(0.07f, 0.05f, 0.04f, 0.5f), PubUi.RoundedSmall);
                var label = PubUi.Label(c, GameInput.Name(a), new Vector2(cx - colW / 2f + 14f + (colW - keyW - 30f) / 2f, y),
                    new Vector2(colW - keyW - 30f, 30f), 19, Cream, TextAnchor.MiddleLeft);
                label.font = _body;
                var note = PubUi.Label(c, "", new Vector2(cx - colW / 2f + 14f + (colW - keyW - 30f) / 2f, y - 12f),
                    new Vector2(colW - keyW - 30f, 18f), 13, Clash, TextAnchor.MiddleLeft);
                note.font = _body;

                var key = PubUi.Btn(c, "", new Vector2(cx + colW / 2f - keyW / 2f - 6f, y), new Vector2(keyW, rowStep - 12f),
                    new Color(0.16f, 0.11f, 0.08f, 0.92f), Cream, 20, null);
                key.onClick.RemoveAllListeners();
                var keyText = PubUi.Label(key.transform, "", Vector2.zero, new Vector2(keyW, rowStep - 12f), 20, Cream, TextAnchor.MiddleCenter, FontStyle.Bold);
                keyText.font = _body;
                key.onClick.AddListener(() => StartRebind(a));
                _style?.Invoke(key);
                _rows.Add((a, key, keyText, label, note));
            }

            float yPad = y0 - perColumn * rowStep + rowStep / 2f - 20f;
            var pad = PubUi.Label(c, Loc.T("Gamepad: left stick walk · right stick look · A jump · X pick up · Y use · LT throw · LB/RB turn item · " +
                                           "d-pad up talk, down phone, right status, left guide · View build mode · Start menu\n" +
                                           "In menus, the laptop, the phone and build mode: right stick moves the pointer · A click · B back / cancel · triggers scroll · " +
                                           "build mode: left stick moves the view, LB/RB rotate, Y sell"),
                new Vector2(0f, yPad - 44f), new Vector2(colW * 2f + gap, 88f), 15, Muted, TextAnchor.MiddleCenter);
            pad.font = _body;
            pad.horizontalOverflow = HorizontalWrapMode.Wrap;

            float yButtons = yPad - 88f - 16f - 26f;
            MakeButton(c, Loc.T("Reset to defaults"), new Vector2(-140f, yButtons), new Vector2(260f, 50f), () =>
            {
                CancelRebind();
                GameInput.ResetAll();
                Refresh();
            });
            MakeButton(c, Loc.T("Back"), new Vector2(140f, yButtons), new Vector2(260f, 50f), Close);
        }

        private void MakeButton(Transform parent, string text, Vector2 pos, Vector2 size, Action onClick)
        {
            var b = PubUi.Btn(parent, text, pos, size, new Color(0.16f, 0.11f, 0.08f, 0.92f), Cream, 22, null);
            foreach (var t in b.GetComponentsInChildren<Text>(true)) { t.font = _body; t.rectTransform.sizeDelta = size; }
            b.onClick.RemoveAllListeners();
            b.onClick.AddListener(() => onClick());
            _style?.Invoke(b);
        }

        // ---------------------------------------------------------------- rebinding

        private void StartRebind(GameAction a)
        {
            CancelRebind();
            foreach (var r in _rows)
            {
                if (r.action != a) continue;
                r.keyText.text = Loc.T("Press a key…");
                r.keyText.color = Gold;
            }
            foreach (var r in _rows) r.key.interactable = r.action == a;
            _op = GameInput.Rebind(a, changed =>
            {
                _op = null;
                _finishedFrame = Time.frameCount;
                Refresh();
            });
        }

        private void CancelRebind()
        {
            if (_op == null) return;
            var op = _op;
            _op = null;
            op.Cancel();
        }

        private void Refresh()
        {
            foreach (var r in _rows)
            {
                r.key.interactable = true;
                r.keyText.text = GameInput.Label(r.action);
                var clash = GameInput.ClashWith(r.action);
                r.keyText.color = clash.HasValue ? Clash : Cream;
                r.note.text = clash.HasValue ? Loc.F("Also: {0}", GameInput.Name(clash.Value)) : "";
                // (Caption nudged up to make room for the clash note.)
                var lp = r.label.rectTransform.anchoredPosition;
                lp.y = r.note.rectTransform.anchoredPosition.y + 12f + (clash.HasValue ? 7f : 0f);
                r.label.rectTransform.anchoredPosition = lp;
            }
        }
    }
}
