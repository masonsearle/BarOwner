using System;
using UnityEngine;
using UnityEngine.UI;

namespace BarOwner.UI
{
    /// <summary>
    /// Tiny helpers for UI built in code (the phone, the hiring app, the messages app, the laptop's restyle).
    /// Everything is placed by hand from the centre of its parent unless an anchor is given, which keeps the
    /// layouts predictable. Rounded and circle sprites are generated once at runtime.
    /// </summary>
    public static class PubUi
    {
        public static Font Font;

        private static Sprite _circle, _rounded, _roundedSmall;

        /// <summary>A soft-edged white circle (tint it).</summary>
        public static Sprite Circle => _circle != null ? _circle : _circle = MakeRounded(64, 32, 0);

        /// <summary>A white rounded rectangle for 9-slicing (Image.Type.Sliced), corner radius 16 px.</summary>
        public static Sprite Rounded => _rounded != null ? _rounded : _rounded = MakeRounded(64, 16, 16);

        /// <summary>The same with 8 px corners (buttons, chips).</summary>
        /// <summary>A round blob that fades out to its edge (spotlights, soft floor shadows): no hard rim.</summary>
        public static Sprite SoftCircle => _soft != null ? _soft : _soft = MakeSoft(128);
        private static Sprite _soft;

        private static Sprite MakeSoft(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[size * size];
            float r = size / 2f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = new Vector2(x + 0.5f - r, y + 0.5f - r).magnitude / r;
                    float a = Mathf.Clamp01(1f - d);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(a * a * (3f - 2f * a) * 255f));
                }
            tex.SetPixels32(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        public static Sprite RoundedSmall => _roundedSmall != null ? _roundedSmall : _roundedSmall = MakeRounded(32, 8, 8);

        private static Sprite MakeRounded(int size, int radius, int border)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    // Distance outside the rounded rectangle (negative inside), anti-aliased over a pixel.
                    float cx = Mathf.Clamp(x + 0.5f, radius, size - radius), cy = Mathf.Clamp(y + 0.5f, radius, size - radius);
                    float d = new Vector2(x + 0.5f - cx, y + 0.5f - cy).magnitude - radius;
                    byte a = (byte)(Mathf.Clamp01(0.5f - d) * 255f);
                    px[y * size + x] = new Color32(255, 255, 255, a);
                }
            tex.SetPixels32(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect,
                new Vector4(border, border, border, border));
        }

        /// <summary>A soft vertical gradient (top colour to bottom colour) as a sprite, for wallpapers.</summary>
        public static Sprite Gradient(Color top, Color bottom)
        {
            const int h = 64;
            var tex = new Texture2D(2, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            for (int y = 0; y < h; y++)
            {
                Color c = Color.Lerp(bottom, top, y / (h - 1f));
                tex.SetPixel(0, y, c);
                tex.SetPixel(1, y, c);
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, 2, h), new Vector2(0.5f, 0.5f), 100f);
        }

        /// <summary>A new RectTransform at <paramref name="pos"/> (from the anchor, centre by default) of <paramref name="size"/>.</summary>
        public static RectTransform Box(string name, Transform parent, Vector2 pos, Vector2 size, Vector2? anchor = null)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            Vector2 a = anchor ?? new Vector2(0.5f, 0.5f);
            rt.anchorMin = rt.anchorMax = a;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        /// <summary>Fill the parent, inset by the given margins.</summary>
        public static RectTransform Fill(string name, Transform parent, float left = 0f, float bottom = 0f, float right = 0f, float top = 0f)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
            return rt;
        }

        public static Image Img(Transform parent, string name, Vector2 pos, Vector2 size, Color colour, Sprite sprite = null, Vector2? anchor = null, bool raycast = false)
        {
            var rt = Box(name, parent, pos, size, anchor);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = colour;
            if (sprite != null)
            {
                img.sprite = sprite;
                img.type = sprite.border.sqrMagnitude > 0f ? Image.Type.Sliced : Image.Type.Simple;
            }
            img.raycastTarget = raycast;
            return img;
        }

        public static Image FillImg(Transform parent, string name, Color colour, Sprite sprite = null, float inset = 0f, bool raycast = false)
        {
            var rt = Fill(name, parent, inset, inset, inset, inset);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = colour;
            if (sprite != null)
            {
                img.sprite = sprite;
                img.type = sprite.border.sqrMagnitude > 0f ? Image.Type.Sliced : Image.Type.Simple;
            }
            img.raycastTarget = raycast;
            return img;
        }

        public static Text Label(Transform parent, string text, Vector2 pos, Vector2 size, int fontSize, Color colour,
            TextAnchor align = TextAnchor.MiddleLeft, FontStyle style = FontStyle.Normal, Vector2? anchor = null)
        {
            var rt = Box("Text", parent, pos, size, anchor);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = Font;
            t.fontSize = fontSize;
            t.fontStyle = style;
            t.color = colour;
            t.alignment = align;
            t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            t.raycastTarget = false;
            t.text = text;
            return t;
        }

        public static UnityEngine.UI.Button Btn(Transform parent, string text, Vector2 pos, Vector2 size, Color background, Color textColour,
            int fontSize, Action onClick, Vector2? anchor = null, Sprite sprite = null)
        {
            var img = Img(parent, "Button", pos, size, background, sprite ?? RoundedSmall, anchor, raycast: true);
            var b = img.gameObject.AddComponent<UnityEngine.UI.Button>();
            var colours = b.colors;
            colours.highlightedColor = new Color(1.1f, 1.1f, 1.1f, 1f);
            colours.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
            colours.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.6f);
            b.colors = colours;
            b.targetGraphic = img;
            b.onClick.AddListener(() => PubSfx.Ui(PubSfx.Click, 0.6f));
            if (onClick != null) b.onClick.AddListener(() => onClick());
            if (!string.IsNullOrEmpty(text))
            {
                var t = Label(img.transform, text, Vector2.zero, size, fontSize, textColour, TextAnchor.MiddleCenter, FontStyle.Bold);
                t.horizontalOverflow = HorizontalWrapMode.Overflow;
            }
            return b;
        }

        /// <summary>Remove every child (for rebuilding a view).</summary>
        public static void Clear(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(t.GetChild(i).gameObject);
        }

        /// <summary>A colour from a hex string like "#3fa34d" (white if it doesn't parse).</summary>
        public static Color Hex(string hex) => ColorUtility.TryParseHtmlString(hex, out var c) ? c : Color.white;
    }
}
