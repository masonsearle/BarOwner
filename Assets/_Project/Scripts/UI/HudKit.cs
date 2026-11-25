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
                // The player's own key if they've rebound it ("[B]" → "[N]").
                string inner = prompt.Substring(open + 1, close - open - 1);
                string mine = Player.GameInput.Remap(inner);
                sb.Append("<color=").Append(GoldHex).Append("><b>[").Append(mine ?? inner).Append("]</b></color>");
                i = close + 1;
            }
            return sb.ToString();
        }

        // ---------------------------------------------------------------- the wood-and-leather card frame

        /// <summary>The art's 512² panel: wood frame to ~58 px, leather to the dashed line at ~70 px, dashed corners end ~90 px.</summary>
        private const float FrameBorderPx = 96f;
        /// <summary>How much smaller than 1:1 the frame draws on cards (1.5 → about 39 units of wood).</summary>
        public const float FrameScale = 1.5f;
        /// <summary>From the card's edge to comfortably inside the dashed line: keep content at least this far in.</summary>
        public static float FrameInset => 70f / FrameScale + 18f;
        private static Sprite _frame;
        private static Texture _frameFrom;

        /// <summary>
        /// The panel art 9-sliced so the whole stitched corner stays put (the importer's old 64 px border cut through
        /// it, so the dashed line drifted inwards on wide cards and text ran over it). Null if the art isn't in.
        /// </summary>
        public static Sprite FrameSprite
        {
            get
            {
                var art = UiArt.Get(a => a.panel);
                if (art == null) return null;
                if (_frame != null && _frameFrom == art.texture) return _frame;
                _frameFrom = art.texture;
                _frame = Sprite.Create(art.texture, art.rect, new Vector2(0.5f, 0.5f), art.pixelsPerUnit, 0, SpriteMeshType.FullRect,
                    new Vector4(FrameBorderPx, FrameBorderPx, FrameBorderPx, FrameBorderPx));
                _frame.name = "UI_Panel_Frame";
                return _frame;
            }
        }

        /// <summary>Dress a card in the wood frame (if the art's in). Returns whether it did.</summary>
        public static bool Frame(Image img)
        {
            var sprite = FrameSprite;
            if (img == null || sprite == null) return false;
            img.sprite = sprite;
            img.type = Image.Type.Sliced;
            img.color = Color.white;
            img.pixelsPerUnitMultiplier = FrameScale;
            return true;
        }

        /// <summary>
        /// Frame a card whose content was laid out from its middle for the old plain card (about 25 units of margin):
        /// the card grows so that content now sits inside the stitching.
        /// </summary>
        public static void FrameAndGrow(Image img, float contentMargin = 25f)
        {
            if (!Frame(img)) return;
            float grow = Mathf.Max(0f, FrameInset - contentMargin);
            img.rectTransform.sizeDelta += new Vector2(grow * 2f, grow * 2f);
        }

        /// <summary>
        /// The art's brass-framed plaque behind a card title (pass 6). Sized to the words: the text area is the red
        /// field, x 168..856 and y 38..122 of the 1024×160 art, so the plaque is about twice the font size high.
        /// Sits just behind the title and outside any layout. Call it once the title is where it's staying.
        /// </summary>
        public static Image Ribbon(Text title)
        {
            var sprite = UiArt.Get(a => a.ribbon);
            if (sprite == null || title == null) return null;
            var trt = title.rectTransform;
            if (trt.anchorMin != trt.anchorMax) return null;
            var go = new GameObject("Ribbon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(LayoutElement));
            go.GetComponent<LayoutElement>().ignoreLayout = true;
            var rt = (RectTransform)go.transform;
            rt.SetParent(trt.parent, false);
            rt.SetSiblingIndex(trt.GetSiblingIndex());
            rt.anchorMin = rt.anchorMax = trt.anchorMin;
            rt.pivot = trt.pivot;

            float height = Mathf.Max(56f, title.fontSize * 1.7f);
            float multiplier = sprite.rect.height / height;            // border px → units at this height
            float textWidth = Mathf.Min(title.preferredWidth, Mathf.Max(trt.rect.width, 200f));
            float width = Mathf.Max(textWidth + 2f * (168f / multiplier) + 24f, 2f * 240f / multiplier + 40f);
            rt.sizeDelta = new Vector2(width, height);
            var half = new Vector2(0.5f, 0.5f);
            Vector2 centre = trt.anchoredPosition + Vector2.Scale(half - trt.pivot, trt.rect.size);
            rt.anchoredPosition = centre - Vector2.Scale(half - rt.pivot, rt.sizeDelta);

            var img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = multiplier;
            img.raycastTarget = false;
            title.color = Cream;
            return img;
        }

        /// <summary>A small padlock in the top-right corner of a button or tile (pass 6 art), shown while <paramref name="locked"/>.</summary>
        public static void LockBadge(RectTransform on, bool locked, float size = 22f)
        {
            if (on == null) return;
            var existing = on.Find("Lock");
            var sprite = UiArt.Get(a => a.iconLock);
            if (existing == null)
            {
                if (!locked || sprite == null) return;
                var go = new GameObject("Lock", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(LayoutElement));
                go.GetComponent<LayoutElement>().ignoreLayout = true;
                var rt = (RectTransform)go.transform;
                rt.SetParent(on, false);
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1f, 1f);
                rt.anchoredPosition = new Vector2(-4f, -4f);
                rt.sizeDelta = new Vector2(size, size);
                var img = go.GetComponent<Image>();
                img.sprite = sprite;
                img.preserveAspect = true;
                img.raycastTarget = false;
                existing = rt;
            }
            if (existing.gameObject.activeSelf != locked) existing.gameObject.SetActive(locked);
        }

        /// <summary>Rating as stars: gold ones for what you've got, faint ones for the rest (0..5, rounded).</summary>
        public static string StarText(float rating, string colour = GoldHex)
        {
            int n = Mathf.Clamp(Mathf.RoundToInt(rating), 0, 5);
            return $"<color={colour}>{new string('★', n)}</color><color=#ffffff33>{new string('★', 5 - n)}</color>";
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
