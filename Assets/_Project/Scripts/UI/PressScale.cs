using UnityEngine;
using UnityEngine.EventSystems;

namespace BarOwner.UI
{
    /// <summary>A button that squashes a little while it's held and grows a touch on hover (app icons, the dock).</summary>
    public class PressScale : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerEnterHandler, IPointerExitHandler
    {
        public float Pressed = 0.9f, Hover = 1.05f;
        /// <summary>Optional: shown on the Image while held (the art's pressed button), the normal sprite otherwise.</summary>
        public Sprite PressedSprite;
        private Sprite _normalSprite;
        private UnityEngine.UI.Image _image;

        private float _target = 1f;
        private bool _down, _over;

        public void OnPointerDown(PointerEventData e) { _down = true; Pick(); }
        public void OnPointerUp(PointerEventData e) { _down = false; Pick(); }
        public void OnPointerEnter(PointerEventData e) { _over = true; Pick(); }
        public void OnPointerExit(PointerEventData e) { _over = false; _down = false; Pick(); }

        private void Pick()
        {
            _target = _down ? Pressed : _over ? Hover : 1f;
            if (PressedSprite == null) return;
            if (_image == null) { _image = GetComponent<UnityEngine.UI.Image>(); _normalSprite = _image != null ? _image.sprite : null; }
            if (_image != null) _image.sprite = _down ? PressedSprite : _normalSprite;
        }

        private void OnDisable()
        {
            _down = _over = false;
            _target = 1f;
            transform.localScale = Vector3.one;
        }

        private void Update()
        {
            float s = Mathf.Lerp(transform.localScale.x, _target, 1f - Mathf.Exp(-20f * Time.unscaledDeltaTime));
            transform.localScale = new Vector3(s, s, 1f);
        }
    }
}
