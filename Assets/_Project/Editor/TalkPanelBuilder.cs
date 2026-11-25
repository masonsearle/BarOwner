using BarOwner.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.EditorTools
{
    public static partial class GreyboxBarBuilder
    {
        /// <summary>
        /// The talk panel: the licence (drawn at runtime by LicenceCard), notes about them, the conversation log, three
        /// things to say, and ask-to-leave / bye.
        /// </summary>
        private static void BuildTalkPanel(Transform canvas, Font font)
        {
            var res = UiResources();

            // Dim the game behind it a little (and catch clicks).
            var dim = UiElement<Image>("TalkPanel", canvas, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(4000f, 4000f));
            dim.color = new Color(0f, 0f, 0f, 0.4f);
            dim.raycastTarget = true;
            var root = dim.transform;

            Text MakeText(string name, Transform parent, Vector2 pos, Vector2 size, int fontSize, Color colour, TextAnchor align)
            {
                var t = UiElement<Text>(name, parent, new Vector2(0.5f, 0.5f), pos, size);
                t.font = font;
                t.fontSize = fontSize;
                t.color = colour;
                t.alignment = align;
                t.supportRichText = true;
                return t;
            }

            // ---- the licence (drawn at runtime)
            var licenceGo = new GameObject("Licence", typeof(RectTransform));
            var licenceRt = (RectTransform)licenceGo.transform;
            licenceRt.SetParent(root, false);
            licenceRt.anchoredPosition = new Vector2(-330f, 170f);
            licenceRt.sizeDelta = new Vector2(560f, 350f);
            var licence = licenceGo.AddComponent<LicenceCard>();
            SetRef(licence, "font", font);

            MakeText("Hint", root, new Vector2(-330f, -24f), new Vector2(600f, 26f), 16, new Color(1f, 0.9f, 0.8f, 0.8f), TextAnchor.MiddleCenter)
                .text = Loc.Key("Check: date of birth (3) · expiry (4b) · spelling · hologram · does the photo look like them?");

            // ---- notes about them
            var notesBg = UiElement<Image>("NotesBg", root, new Vector2(0.5f, 0.5f), new Vector2(320f, 170f), new Vector2(620f, 350f));
            notesBg.sprite = res.standard;
            notesBg.type = Image.Type.Sliced;
            notesBg.color = new Color(0.12f, 0.085f, 0.06f, 0.96f);
            var notes = MakeText("Notes", notesBg.transform, Vector2.zero, new Vector2(570f, 320f), 22, new Color(1f, 0.93f, 0.8f), TextAnchor.UpperLeft);

            // ---- conversation
            var chatBg = UiElement<Image>("ChatBg", root, new Vector2(0.5f, 0.5f), new Vector2(0f, -170f), new Vector2(1240f, 240f));
            chatBg.sprite = res.standard;
            chatBg.type = Image.Type.Sliced;
            chatBg.color = new Color(0.08f, 0.06f, 0.045f, 0.94f);
            var chat = MakeText("Dialogue", chatBg.transform, Vector2.zero, new Vector2(1190f, 222f), 21, Color.white, TextAnchor.LowerLeft);
            chat.horizontalOverflow = HorizontalWrapMode.Wrap;
            chat.verticalOverflow = VerticalWrapMode.Truncate;

            Button MakeButton(string label, Vector2 pos, Vector2 size, Color colour, TextAnchor align)
            {
                var go = DefaultControls.CreateButton(res);
                go.name = $"Button_{label}";
                var rt = (RectTransform)go.transform;
                rt.SetParent(root, false);
                rt.anchoredPosition = pos;
                rt.sizeDelta = size;
                go.GetComponent<Image>().color = colour;
                var t = go.GetComponentInChildren<Text>();
                t.text = label;
                t.font = font;
                t.fontSize = 21;
                t.alignment = align;
                t.supportRichText = true;
                t.color = new Color(0.15f, 0.08f, 0.03f);
                var trt = t.rectTransform;
                trt.offsetMin = new Vector2(18f, 0f);
                trt.offsetMax = new Vector2(-12f, 0f);
                return go.GetComponent<Button>();
            }

            // Three things to say (1 / 2 / 3), with leave and bye on the right.
            var options = new Button[3];
            for (int i = 0; i < 3; i++)
                options[i] = MakeButton($"Option{i + 1}", new Vector2(-150f, -322f - i * 52f), new Vector2(940f, 46f), new Color(0.98f, 0.86f, 0.6f), TextAnchor.MiddleLeft);
            var leave = MakeButton(Loc.Key("Ask them to leave"), new Vector2(480f, -322f), new Vector2(280f, 46f), new Color(0.9f, 0.5f, 0.4f), TextAnchor.MiddleCenter);
            var close = MakeButton(Loc.Key("Bye  [F / Esc]"), new Vector2(480f, -374f), new Vector2(280f, 46f), new Color(0.85f, 0.8f, 0.72f), TextAnchor.MiddleCenter);

            var panel = canvas.gameObject.AddComponent<CustomerPanel>();
            SetRef(panel, "root", dim.gameObject);
            SetRef(panel, "licence", licence);
            SetRef(panel, "notes", notes);
            SetRef(panel, "dialogue", chat);
            SetRefs(panel, "optionButtons", options);
            SetRef(panel, "askToLeaveButton", leave);
            SetRef(panel, "closeButton", close);
            dim.gameObject.SetActive(false);
        }
    }
}
