using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.UI
{
    /// <summary>
    /// A small frame-rate readout in the bottom-right corner: average fps and frame time, plus the worst frame of
    /// the last second (hitches show up there). Green 60+, amber 30–60, red below. Off by default; F3 shows/hides it (remembered).
    /// </summary>
    public class FpsCounter : MonoBehaviour
    {
        private const string PrefKey = "bo.showFps"; // (renamed: off by default now; F3 shows it)

        private Text _text;
        private GameObject _pill;
        private float _sum, _worst;
        private int _frames;
        private float _nextAt;
        private bool _shown;

        public static FpsCounter Create(Transform canvas, Font font)
        {
            var go = new GameObject("FpsCounter", typeof(RectTransform));
            go.transform.SetParent(canvas, false);
            var fps = go.AddComponent<FpsCounter>();
            fps.Build(font);
            return fps;
        }

        private void Build(Font font)
        {
            var rt = (RectTransform)transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1f, 0f);
            rt.anchoredPosition = new Vector2(-12f, 10f);
            _text = PubUi.Label(transform, "", Vector2.zero, new Vector2(200f, 22f), 15, HudKit.Cream, TextAnchor.MiddleRight);
            if (font != null) _text.font = font;
            _text.rectTransform.anchorMin = _text.rectTransform.anchorMax = _text.rectTransform.pivot = new Vector2(1f, 0f);
            _text.supportRichText = true;
            _pill = HudKit.Pillify(_text, new Color(0.06f, 0.04f, 0.03f, 0.55f), new Vector2(10f, 3f)).gameObject;
            // Release builds always start with it hidden (so it never ends up in footage); F3 still shows it.
            _shown = (Application.isEditor || Debug.isDebugBuild) && PlayerPrefs.GetInt(PrefKey, 0) == 1;
            _pill.SetActive(_shown);
        }

        private void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.f3Key.wasPressedThisFrame)
            {
                _shown = !_shown;
                PlayerPrefs.SetInt(PrefKey, _shown ? 1 : 0);
                if (_pill != null) _pill.SetActive(_shown);
            }
            float dt = Time.unscaledDeltaTime;
            _sum += dt;
            _frames++;
            if (dt > _worst) _worst = dt;
            if (Time.unscaledTime < _nextAt) return;
            _nextAt = Time.unscaledTime + 0.5f;
            if (_shown && _text != null && _frames > 0)
            {
                float avgMs = _sum / _frames * 1000f;
                float fps = 1000f / Mathf.Max(0.01f, avgMs);
                string colour = fps >= 59f ? HudKit.GreenHex : fps >= 30f ? HudKit.AmberHex : HudKit.RedHex;
                _text.text = Loc.F("<color={0}><b>{1:0}</b> fps</color>  <color={2}>{3:0.0} ms · worst {4:0}</color>", colour, fps, HudKit.DimHex, avgMs, _worst * 1000f);
            }
            _sum = 0f;
            _frames = 0;
            _worst = 0f;
        }
    }
}
