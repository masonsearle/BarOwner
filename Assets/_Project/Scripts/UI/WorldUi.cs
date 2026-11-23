using UnityEngine;
using UnityEngine.UI;

namespace BarOwner.UI
{
    /// <summary>Styling for the little world-space bits over people's heads (speech bubbles, patience bars).</summary>
    public static class WorldUi
    {
        private static readonly Color BubbleColour = new(1f, 0.97f, 0.91f, 0.96f);
        private static readonly Color Ink = new(0.16f, 0.11f, 0.08f);

        /// <summary>
        /// A comic speech bubble that fits its text: rounded, cream, dark text, a tail pointing down at the speaker,
        /// and a pop when it appears. Replaces the old fixed-size background.
        /// </summary>
        public static PopIn StyleBubble(Text text, GameObject oldBackground)
        {
            if (text == null) return null;
            if (oldBackground != null) oldBackground.SetActive(false);
            if (PubUi.Font != null) text.font = PubUi.Font;
            text.color = Ink;
            text.fontSize = Mathf.Max(text.fontSize, 34);
            var pill = HudKit.Pillify(text, BubbleColour, new Vector2(26f, 12f));
            foreach (var s in text.GetComponents<Shadow>()) Object.Destroy(s); // dark text on cream needs no shadow

            // The tail.
            var tail = new GameObject("Tail", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var trt = (RectTransform)tail.transform;
            trt.SetParent(pill, false);
            tail.AddComponent<LayoutElement>().ignoreLayout = true;
            trt.anchorMin = trt.anchorMax = new Vector2(0.5f, 0f);
            trt.sizeDelta = new Vector2(22f, 22f);
            trt.anchoredPosition = new Vector2(0f, 2f);
            trt.localRotation = Quaternion.Euler(0f, 0f, 45f);
            var timg = tail.GetComponent<Image>();
            timg.color = BubbleColour;
            timg.raycastTarget = false;
            trt.SetAsFirstSibling(); // behind the text

            return pill.gameObject.AddComponent<PopIn>();
        }

        /// <summary>Rounded patience bar (background and fill).</summary>
        public static void StyleBar(Image background, Image fill)
        {
            if (background != null)
            {
                background.sprite = PubUi.RoundedSmall;
                background.type = Image.Type.Sliced;
                background.color = new Color(0.08f, 0.05f, 0.04f, 0.75f);
            }
            if (fill != null)
            {
                fill.sprite = PubUi.RoundedSmall;
                fill.type = Image.Type.Sliced;
            }
        }
    }
}
