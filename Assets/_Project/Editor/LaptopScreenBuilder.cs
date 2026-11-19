using BarOwner.UI;
using UnityEngine;
using UnityEngine.UI;

namespace BarOwner.EditorTools
{
    public static partial class GreyboxBarBuilder
    {
        /// <summary>The office laptop's screen: frame, tabs, a content area and templates (pages are built at runtime).</summary>
        private static void BuildLaptopScreen(Transform canvas, Font font)
        {
            var res = UiResources();

            var dim = UiElement<Image>("LaptopScreen", canvas, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(4000f, 4000f));
            dim.color = new Color(0f, 0f, 0f, 0.6f);
            dim.raycastTarget = true;

            // Laptop body + screen.
            var body = UiElement<Image>("Body", dim.transform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1540f, 900f));
            body.sprite = res.standard;
            body.type = Image.Type.Sliced;
            body.color = new Color(0.16f, 0.16f, 0.18f);
            var screen = UiElement<Image>("Screen", body.transform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1480f, 840f));
            screen.color = new Color(0.07f, 0.09f, 0.13f);

            var title = UiElement<Text>("Title", screen.transform, new Vector2(0.5f, 1f), new Vector2(0f, -40f), new Vector2(1400f, 56f));
            title.font = font;
            title.fontSize = 34;
            title.fontStyle = FontStyle.Bold;
            title.alignment = TextAnchor.MiddleLeft;
            title.color = new Color(0.95f, 0.93f, 0.88f);
            title.supportRichText = true;

            Button MakeButton(string label, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, int fontSize)
            {
                var go = DefaultControls.CreateButton(res);
                go.name = $"Button_{label}";
                var rt = (RectTransform)go.transform;
                rt.SetParent(parent, false);
                rt.anchorMin = rt.anchorMax = anchor;
                rt.anchoredPosition = pos;
                rt.sizeDelta = size;
                go.GetComponent<Image>().color = new Color(0.95f, 0.78f, 0.45f);
                var t = go.GetComponentInChildren<Text>();
                t.text = label;
                t.font = font;
                t.fontSize = fontSize;
                t.color = new Color(0.12f, 0.07f, 0.03f);
                return go.GetComponent<Button>();
            }

            string[] tabs = { "Staff & rota", "Prices", "Orders", "Theme nights", "Accounts", "Reviews" };
            var tabButtons = new Button[tabs.Length];
            for (int i = 0; i < tabs.Length; i++)
                tabButtons[i] = MakeButton(tabs[i], screen.transform, new Vector2(0f, 1f), new Vector2(120f + i * 200f, -100f), new Vector2(190f, 46f), 22);
            var close = MakeButton("Close  [Tab / Esc]", screen.transform, new Vector2(1f, 1f), new Vector2(-150f, -100f), new Vector2(250f, 46f), 20);
            close.GetComponent<Image>().color = new Color(0.9f, 0.45f, 0.4f);

            // Content area: rows stacked top-down.
            var contentGo = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup));
            var content = (RectTransform)contentGo.transform;
            content.SetParent(screen.transform, false);
            content.anchorMin = new Vector2(0f, 0f);
            content.anchorMax = new Vector2(1f, 1f);
            content.offsetMin = new Vector2(30f, 25f);
            content.offsetMax = new Vector2(-30f, -140f);
            var layout = contentGo.GetComponent<VerticalLayoutGroup>();
            layout.spacing = 6f;
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            // Templates the page builder clones.
            var textTemplate = UiElement<Text>("TextTemplate", screen.transform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(400f, 40f));
            textTemplate.font = font;
            textTemplate.fontSize = 22;
            textTemplate.alignment = TextAnchor.MiddleLeft;
            textTemplate.color = new Color(0.92f, 0.92f, 0.9f);
            textTemplate.supportRichText = true;
            textTemplate.horizontalOverflow = HorizontalWrapMode.Wrap;
            textTemplate.verticalOverflow = VerticalWrapMode.Overflow;
            var buttonTemplate = MakeButton("Template", screen.transform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(120f, 44f), 20);

            var laptop = canvas.gameObject.AddComponent<LaptopScreen>();
            SetRef(laptop, "root", dim.gameObject);
            SetRef(laptop, "content", content);
            SetRef(laptop, "title", title);
            SetRefs(laptop, "tabButtons", tabButtons);
            SetRef(laptop, "closeButton", close);
            SetRef(laptop, "buttonTemplate", buttonTemplate);
            SetRef(laptop, "textTemplate", textTemplate);
            dim.gameObject.SetActive(false);
        }
    }
}
