using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace BarOwner.UI
{
    /// <summary>
    /// A card you drag left or right (the hiring app). Let go past the threshold and it flies off that way and
    /// calls <see cref="Swiped"/> (-1 = left/nope, +1 = right/hire); otherwise it springs back to the middle.
    /// It tilts as you drag and exposes how far over it is (<see cref="Lean"/>, -1..1) for the HIRE/NOPE stamps.
    /// <see cref="Fling"/> does the same from a button or the arrow keys.
    /// </summary>
    public class SwipeCard : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        public event Action<int> Swiped;

        public float Threshold = 150f;
        public float MaxTilt = 14f;

        private RectTransform _rt;
        private Vector2 _home, _grabLocal, _offset;
        private bool _dragging;
        private int _flying;     // -1 / +1 while flying off
        private float _flyTime;

        /// <summary>-1 (fully to the left) .. 1 (fully to the right).</summary>
        public float Lean => Mathf.Clamp(_offset.x / Threshold, -1f, 1f);
        public bool Busy => _dragging || _flying != 0;

        private void Awake()
        {
            _rt = (RectTransform)transform;
            _home = _rt.anchoredPosition;
        }

        public void OnBeginDrag(PointerEventData e)
        {
            if (_flying != 0) return;
            _dragging = true;
            RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)_rt.parent, e.position, e.pressEventCamera, out _grabLocal);
            _grabLocal -= _offset;
        }

        public void OnDrag(PointerEventData e)
        {
            if (!_dragging) return;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)_rt.parent, e.position, e.pressEventCamera, out var local))
                _offset = new Vector2(local.x - _grabLocal.x, (local.y - _grabLocal.y) * 0.3f);
        }

        public void OnEndDrag(PointerEventData e)
        {
            if (!_dragging) return;
            _dragging = false;
            if (Mathf.Abs(_offset.x) >= Threshold) Fling(_offset.x > 0f ? 1 : -1);
        }

        /// <summary>Send it off to one side (a button or a key).</summary>
        public void Fling(int direction)
        {
            if (_flying != 0 || direction == 0) return;
            _dragging = false;
            _flying = direction > 0 ? 1 : -1;
            _flyTime = 0f;
            PubSfx.Ui(PubSfx.Swipe);
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (_flying != 0)
            {
                _flyTime += dt;
                _offset = Vector2.Lerp(_offset, new Vector2(_flying * 900f, _offset.y - 80f), 1f - Mathf.Exp(-9f * dt));
                if (_flyTime > 0.28f)
                {
                    int dir = _flying;
                    _flying = 0;
                    _offset = Vector2.zero;
                    Apply();
                    Swiped?.Invoke(dir);
                    return;
                }
            }
            else if (!_dragging)
                _offset = Vector2.Lerp(_offset, Vector2.zero, 1f - Mathf.Exp(-14f * dt));
            Apply();
        }

        private void Apply()
        {
            _rt.anchoredPosition = _home + _offset;
            _rt.localRotation = Quaternion.Euler(0f, 0f, -Mathf.Clamp(_offset.x / Threshold, -1.5f, 1.5f) * MaxTilt);
        }
    }
}
