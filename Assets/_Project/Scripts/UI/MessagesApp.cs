using System.Text;
using BarOwner.Staff;
using UnityEngine;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.UI
{
    /// <summary>
    /// The pub phone's texts (phone and laptop): newest at the top, each from a member of staff with when it came
    /// in. Texts that want an answer (can't come in, a day off, a pay rise) have two reply buttons; once answered,
    /// your reply shows as a bubble under theirs. It's the landlord's phone, so in co-op everyone sees the same
    /// texts and anyone can answer. Built in a 400 × 680 design space.
    /// </summary>
    public class MessagesApp : MonoBehaviour
    {
        public const float Width = 400f, Height = 680f;
        private const float CardWidth = 372f;

        /// <summary>The newest text anyone on this machine has looked at (for the unread badge).</summary>
        public static int LastSeenId;

        private static readonly Color Ink = new(0.12f, 0.12f, 0.14f);
        private static readonly Color Muted = new(0.45f, 0.45f, 0.5f);
        private static readonly Color Mine = new(0.2f, 0.55f, 1f);

        private RectTransform _content;
        private ScrollRect _scroll;
        private string _signature;
        private float _nextCheck;

        public static MessagesApp Create(Transform parent, float scale)
        {
            var rt = PubUi.Box("Messages", parent, Vector2.zero, new Vector2(Width, Height));
            rt.localScale = Vector3.one * scale;
            var app = rt.gameObject.AddComponent<MessagesApp>();
            app.Build();
            return app;
        }

        /// <summary>Unread texts plus any still waiting for an answer.</summary>
        public static int Unread()
        {
            var m = StaffManager.Instance;
            if (m == null) return 0;
            int n = 0;
            foreach (var t in m.Texts) if (t.Id > LastSeenId || t.NeedsAnswer) n++;
            return n;
        }

        private void Build()
        {
            var root = (RectTransform)transform;
            PubUi.FillImg(root, "Background", PubUi.Hex("#f2f2f7"), PubUi.Rounded);
            PubUi.Label(root, Loc.T("<b>Messages</b>"), new Vector2(0f, 312f), new Vector2(360f, 40f), 26, Ink);
            PubUi.Label(root, Loc.T("texts from your staff"), new Vector2(0f, 288f), new Vector2(360f, 20f), 13, Muted);

            // Scrolling list.
            var viewport = PubUi.Fill("Viewport", root, 8f, 10f, 8f, 104f);
            viewport.gameObject.AddComponent<RectMask2D>();
            var vpImage = viewport.gameObject.AddComponent<Image>();
            vpImage.color = new Color(1f, 1f, 1f, 0.001f); // catches the scroll wheel / drags
            _content = PubUi.Box("Content", viewport, Vector2.zero, new Vector2(Width - 16f, 10f), new Vector2(0.5f, 1f));
            _content.pivot = new Vector2(0.5f, 1f);
            _content.anchoredPosition = Vector2.zero;
            _scroll = viewport.gameObject.AddComponent<ScrollRect>();
            _scroll.content = _content;
            _scroll.viewport = viewport;
            _scroll.horizontal = false;
            _scroll.movementType = ScrollRect.MovementType.Clamped;
            _scroll.scrollSensitivity = 30f;
        }

        private void OnEnable() => _signature = null;

        private void Update()
        {
            if (_content == null || Time.unscaledTime < _nextCheck) return;
            _nextCheck = Time.unscaledTime + 0.3f;
            var m = StaffManager.Instance;
            var sb = new StringBuilder();
            if (m != null) foreach (var t in m.Texts) sb.Append(t.Id).Append(t.State).Append(',');
            string sig = sb.ToString();
            if (sig == _signature) return;
            _signature = sig;
            Rebuild(m);
        }

        private void Rebuild(StaffManager m)
        {
            PubUi.Clear(_content);
            float y = -6f;
            if (m == null || m.Texts.Count == 0)
            {
                PubUi.Label(_content, Loc.T("<i>No texts yet. Your staff will message here when they're running late, off sick, after a day off or a pay rise.</i>"),
                    new Vector2(0f, -60f), new Vector2(CardWidth - 20f, 100f), 15, Muted, TextAnchor.MiddleCenter, anchor: new Vector2(0.5f, 1f));
                _content.sizeDelta = new Vector2(_content.sizeDelta.x, 140f);
                return;
            }
            for (int i = m.Texts.Count - 1; i >= 0; i--)
            {
                var t = m.Texts[i];
                y -= Card(t, y) + 8f;
                if (t.Id > LastSeenId) LastSeenId = t.Id;
            }
            _content.sizeDelta = new Vector2(_content.sizeDelta.x, -y + 10f);
        }

        /// <summary>One text as a card at <paramref name="top"/>; returns its height.</summary>
        private float Card(PhoneText t, float top)
        {
            var options = PhoneText.Options(t.TextKind);
            bool buttons = t.NeedsAnswer && options.HasValue;
            bool answered = t.Answer.Length > 0;
            float height = 104f + (buttons || answered ? 42f : 0f);

            var card = PubUi.Img(_content, "Text", new Vector2(0f, top - height / 2f), new Vector2(CardWidth, height), Color.white, PubUi.Rounded, new Vector2(0.5f, 1f));
            var tr = card.transform;
            float h2 = height / 2f;

            // Who and when.
            string from = t.From.ToString();
            Color avatar = Color.HSVToRGB((Mathf.Abs(from.GetHashCode()) % 360) / 360f, 0.45f, 0.85f);
            PubUi.Img(tr, "Avatar", new Vector2(-152f, h2 - 28f), new Vector2(38f, 38f), avatar, PubUi.Circle);
            PubUi.Label(tr, from.Length > 0 ? from.Substring(0, 1) : "?", new Vector2(-152f, h2 - 28f), new Vector2(38f, 38f), 18, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            PubUi.Label(tr, $"<b>{from}</b>", new Vector2(10f, h2 - 20f), new Vector2(300f, 22f), 16, Ink);
            PubUi.Label(tr, When(t), new Vector2(10f, h2 - 40f), new Vector2(300f, 18f), 12, Muted);
            if (t.NeedsAnswer) PubUi.Img(tr, "Dot", new Vector2(168f, h2 - 18f), new Vector2(10f, 10f), PubUi.Hex("#ff3b30"), PubUi.Circle);

            // Their message.
            PubUi.Label(tr, t.Body.ToString(), new Vector2(10f, h2 - 76f), new Vector2(320f, 52f), 15, Ink, TextAnchor.UpperLeft);

            if (buttons)
            {
                int id = t.Id;
                PubUi.Btn(tr, options.Value.a, new Vector2(-88f, -h2 + 24f), new Vector2(172f, 34f), PubUi.Hex("#2fbf71"), Color.white, 13,
                    () => StaffManager.Instance?.RequestTextReplyRpc(id, 1));
                PubUi.Btn(tr, options.Value.b, new Vector2(88f, -h2 + 24f), new Vector2(172f, 34f), PubUi.Hex("#8e8e93"), Color.white, 13,
                    () => StaffManager.Instance?.RequestTextReplyRpc(id, 2));
            }
            else if (answered)
            {
                // Your reply, as a blue bubble on the right.
                PubUi.Img(tr, "Mine", new Vector2(70f, -h2 + 24f), new Vector2(220f, 32f), Mine, PubUi.Rounded);
                PubUi.Label(tr, t.Answer.ToString(), new Vector2(70f, -h2 + 24f), new Vector2(210f, 32f), 13, Color.white, TextAnchor.MiddleCenter);
            }
            return height;
        }

        private static string When(PhoneText t)
        {
            int h = t.Minute / 60, mm = t.Minute % 60;
            string day = t.Day > 0 ? Loc.F("{0} (day {1})", StaffNames.Weekdays[StaffNames.WeekdayOf(t.Day)], t.Day) : "";
            return $"{day}  {h:00}:{mm:00}";
        }
    }
}
