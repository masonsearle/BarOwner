using UnityEngine;
using UnityEngine.UI;

namespace BarOwner.UI
{
    /// <summary>
    /// The HUD's shared look (runtime, because the rounded sprites are generated): warm dark "pills" that size
    /// themselves to their text, soft drop shadows instead of hard outlines, and a gold accent.
    /// </summary>
    public static class HudKit
    {
        public static readonly Color PillDark = new(0.09f, 0.06f, 0.045f, 0.78f);
        public static readonly Color PillLight = new(1f, 0.97f, 0.92f, 0.95f);
        public static readonly Color Gold = new(1f, 0.81f, 0.35f);
        public static readonly Color Cream = new(1f, 0.95f, 0.86f);
        public const string GoldHex = "#ffcf5a", GreenHex = "#7ee08a", AmberHex = "#ffb347", RedHex = "#ff6b5e", DimHex = "#c9b9a0";

        /// <summary>
        /// Put a self-sizing rounded backing behind a text that's already placed (same anchor, pivot and position);
        /// the text moves inside it. Returns the pill (toggle that, not the text).
        /// </summary>
        public static RectTransform Pillify(Text text, Color background, Vector2 padding, float minHeight = 0f)
        {
            var trt = text.rectTransform;
            var go = new GameObject(text.name + "_Pill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var pill = (RectTransform)go.transform;
            pill.SetParent(trt.parent, false);
            pill.SetSiblingIndex(trt.GetSiblingIndex());
            pill.anchorMin = trt.anchorMin;
            pill.anchorMax = trt.anchorMax;
            pill.pivot = trt.pivot;
            pill.anchoredPosition = trt.anchoredPosition;

            var img = go.GetComponent<Image>();
            img.sprite = PubUi.Rounded;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 1.6f; // rounder corners on short pills
            img.color = background;
            img.raycastTarget = false;
            // The art's warm dark glass pill for dark backings (its ~80% alpha is baked in).
            var artPill = UiArt.Get(a => a.pill);
            if (artPill != null && background.grayscale < 0.35f)
            {
                img.sprite = artPill;
                img.pixelsPerUnitMultiplier = 1.4f; // 30 px borders on pills ~44 high
                img.color = new Color(1f, 1f, 1f, Mathf.Clamp01(background.a / 0.8f));
            }
            var shadow = go.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.28f);
            shadow.effectDistance = new Vector2(0f, -3f);

            var layout = go.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset((int)padding.x, (int)padding.x, (int)padding.y, (int)padding.y);
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = layout.childForceExpandHeight = false;
            layout.spacing = 10f;
            var fit = go.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            if (minHeight > 0f) go.AddComponent<LayoutElement>().minHeight = minHeight;

            trt.SetParent(pill, false);
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            Soften(text);
            return pill;
        }

        /// <summary>A small icon at the front of a pill (tinted; skipped if the sprite's missing).</summary>
        public static Image Icon(RectTransform pill, Sprite sprite, Color tint, float size = 26f)
        {
            if (pill == null || sprite == null) return null;
            var go = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(pill, false);
            go.transform.SetAsFirstSibling();
            var img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.color = tint;
            img.preserveAspect = true;
            img.raycastTarget = false;
            var le = go.AddComponent<LayoutElement>();
            le.preferredWidth = le.preferredHeight = size;
            return img;
        }

        /// <summary>Swap a hard black outline for a soft shadow (reads cleaner on the pills and over the pub).</summary>
        public static void Soften(Text text)
        {
            foreach (var o in text.GetComponents<Outline>()) Object.Destroy(o);
            if (text.GetComponent<Shadow>() == null)
            {
                var s = text.gameObject.AddComponent<Shadow>();
                s.effectColor = new Color(0f, 0f, 0f, 0.45f);
                s.effectDistance = new Vector2(0f, -2f);
            }
        }

        /// <summary>Key hints stand out in prompts: "[E] Pour" → a gold, bold [E].</summary>
        public static string KeyCaps(string prompt)
        {
            if (string.IsNullOrEmpty(prompt) || prompt.IndexOf('[') < 0) return prompt;
            var sb = new System.Text.StringBuilder(prompt.Length + 48);
            int i = 0;
            while (i < prompt.Length)
            {
                int open = prompt.IndexOf('[', i);
                int close = open >= 0 ? prompt.IndexOf(']', open + 1) : -1;
                if (open < 0 || close < 0 || close - open > 14) { sb.Append(prompt, i, prompt.Length - i); break; }
                sb.Append(prompt, i, open - i);
                sb.Append("<color=").Append(GoldHex).Append("><b>").Append(prompt, open, close - open + 1).Append("</b></color>");
                i = close + 1;
            }
            return sb.ToString();
        }

        /// <summary>Ease-out-back (overshoots a touch, then settles): 0..1 → 0..1.</summary>
        public static float Pop(float t)
        {
            t = Mathf.Clamp01(t) - 1f;
            const float s = 1.7f;
            return 1f + t * t * ((s + 1f) * t + s);
        }
    }
}
