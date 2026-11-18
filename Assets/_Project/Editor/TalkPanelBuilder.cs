using BarOwner.UI;
using UnityEngine;
using UnityEngine.UI;

namespace BarOwner.EditorTools
{
    public static partial class GreyboxBarBuilder
    {
        /// <summary>The talk-to-a-customer screen: driving licence, notes, conversation and buttons.</summary>
        private static void BuildTalkPanel(Transform canvas, Font font)
        {
            var res = UiResources();

            // Dim the game behind it a little (and catch clicks).
            var dim = UiElement<Image>("TalkPanel", canvas, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(4000f, 4000f));
            dim.color = new Color(0f, 0f, 0f, 0.35f);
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

            // ---- the licence (pink UK photocard)
            var card = UiElement<Image>("Licence", root, new Vector2(0.5f, 0.5f), new Vector2(-330f, 110f), new Vector2(560f, 350f));
            card.sprite = res.standard;
            card.type = Image.Type.Sliced;
            card.color = new Color(0.98f, 0.82f, 0.86f);
            var band = UiElement<Image>("Band", card.transform, new Vector2(0.5f, 1f), new Vector2(0f, -28f), new Vector2(560f, 56f));
            band.color = new Color(0.86f, 0.45f, 0.58f);
            var title = MakeText("Title", card.transform, new Vector2(0f, 147f), new Vector2(520f, 50f), 30, new Color(0.25f, 0.05f, 0.12f), TextAnchor.MiddleLeft);
            title.fontStyle = FontStyle.Bold;

            var photo = UiElement<Image>("Photo", card.transform, new Vector2(0.5f, 0.5f), new Vector2(-190f, -25f), new Vector2(150f, 190f));
            photo.color = new Color(0.82f, 0.86f, 0.9f);
            var body = UiElement<Image>("Body", photo.transform, new Vector2(0.5f, 0f), new Vector2(0f, 30f), new Vector2(120f, 60f));
            var head = UiElement<Image>("Head", photo.transform, new Vector2(0.5f, 0.5f), new Vector2(0f, 10f), new Vector2(70f, 80f));
            head.sprite = res.knob;
            var hair = UiElement<Image>("Hair", photo.transform, new Vector2(0.5f, 0.5f), new Vector2(0f, 45f), new Vector2(76f, 34f));
            hair.sprite = res.knob;

            var hologram = UiElement<Image>("Hologram", card.transform, new Vector2(0.5f, 0.5f), new Vector2(-135f, -95f), new Vector2(60f, 60f));
            hologram.sprite = res.knob;
            hologram.color = new Color(0.75f, 0.95f, 1f, 0.55f);

            var fields = MakeText("Fields", card.transform, new Vector2(85f, -25f), new Vector2(360f, 260f), 19, new Color(0.15f, 0.08f, 0.1f), TextAnchor.UpperLeft);
            fields.lineSpacing = 1.25f;

            MakeText("Hint", root, new Vector2(-330f, -88f), new Vector2(560f, 30f), 17, new Color(1f, 0.9f, 0.8f, 0.8f), TextAnchor.MiddleCenter)
                .text = "Check: date of birth · expiry (4b) · spelling · hologram · does the photo look like them?";

            // ---- notes about them
            var notesBg = UiElement<Image>("NotesBg", root, new Vector2(0.5f, 0.5f), new Vector2(320f, 110f), new Vector2(620f, 350f));
            notesBg.color = new Color(0.1f, 0.07f, 0.05f, 0.95f);
            var notes = MakeText("Notes", notesBg.transform, Vector2.zero, new Vector2(570f, 320f), 22, new Color(1f, 0.93f, 0.8f), TextAnchor.UpperLeft);

            // ---- conversation
            var chatBg = UiElement<Image>("ChatBg", root, new Vector2(0.5f, 0.5f), new Vector2(0f, -210f), new Vector2(1240f, 210f));
            chatBg.color = new Color(0.1f, 0.07f, 0.05f, 0.92f);
            var chat = MakeText("Dialogue", chatBg.transform, Vector2.zero, new Vector2(1190f, 190f), 21, Color.white, TextAnchor.LowerLeft);

            Button MakeButton(string label, float x)
            {
                var go = DefaultControls.CreateButton(res);
                go.name = $"Button_{label}";
                var rt = (RectTransform)go.transform;
                rt.SetParent(root, false);
                rt.anchoredPosition = new Vector2(x, -350f);
                rt.sizeDelta = new Vector2(236f, 48f);
                go.GetComponent<Image>().color = new Color(0.95f, 0.78f, 0.45f);
                var t = go.GetComponentInChildren<Text>();
                t.text = label;
                t.font = font;
                t.fontSize = 20;
                t.color = new Color(0.15f, 0.08f, 0.03f);
                return go.GetComponent<Button>();
            }

            var hows = MakeButton("How's your night?", -500f);
            var opinion = MakeButton("Thoughts on the pub?", -250f);
            var about = MakeButton("About you", 0f);
            var leave = MakeButton("Ask them to leave", 250f);
            var close = MakeButton("Bye  [F / Esc]", 500f);
            leave.GetComponent<Image>().color = new Color(0.9f, 0.5f, 0.4f);

            var panel = canvas.gameObject.AddComponent<CustomerPanel>();
            SetRef(panel, "root", dim.gameObject);
            SetRef(panel, "cardTitle", title);
            SetRef(panel, "cardFields", fields);
            SetRef(panel, "photoBody", body);
            SetRef(panel, "photoHead", head);
            SetRef(panel, "photoHair", hair);
            SetRef(panel, "hologram", hologram);
            SetRef(panel, "notes", notes);
            SetRef(panel, "dialogue", chat);
            SetRef(panel, "howsNightButton", hows);
            SetRef(panel, "opinionButton", opinion);
            SetRef(panel, "aboutButton", about);
            SetRef(panel, "askToLeaveButton", leave);
            SetRef(panel, "closeButton", close);
            dim.gameObject.SetActive(false);
        }
    }
}
