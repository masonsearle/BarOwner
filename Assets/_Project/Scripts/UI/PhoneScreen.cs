using BarOwner.Day;
using BarOwner.Player;
using BarOwner.Staff;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace BarOwner.UI
{
    /// <summary>
    /// The landlord's phone: P to get it out (or put it away; Esc too). Home screen with three apps:
    ///  Messages: texts from staff (late, sick, a day off, a pay rise) and your replies;
    ///  Pintr: swipe through applicants to hire them;
    ///  Today: who's on today and who isn't.
    /// New texts buzz up a one-line note at the top of the screen even with the phone away, and the Messages icon
    /// carries a red badge. Your hand holds the phone while it's out (PlayerHands), so other players see you on it.
    /// Made at runtime by LaptopScreen on the HUD canvas (no scene setup).
    /// </summary>
    public class PhoneScreen : MonoBehaviour
    {
        private enum App { Home, Messages, Hire, Today }

        private static PhoneScreen _instance;
        public static bool IsOpen => _instance != null && _instance._root != null && _instance._root.gameObject.activeSelf;

        private RectTransform _root, _screen, _home, _todayView;
        private HireApp _hire;
        private MessagesApp _messages;
        private Text _clock, _badge, _todayText;
        private Image _badgeDot;
        private App _app;
        private int _lastNotifiedId;
        private float _nextTick;

        public static PhoneScreen Create(Transform canvas, Font font)
        {
            if (PubUi.Font == null) PubUi.Font = font;
            var go = new GameObject("Phone", typeof(RectTransform));
            go.transform.SetParent(canvas, false);
            var fill = (RectTransform)go.transform;
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = Vector2.one;
            fill.offsetMin = fill.offsetMax = Vector2.zero;
            var phone = go.AddComponent<PhoneScreen>();
            phone.Build();
            return phone;
        }

        private void Build()
        {
            _instance = this;
            // The phone, bottom right, like you've got it up in front of you.
            _root = PubUi.Box("Handset", transform, new Vector2(-230f, 395f), new Vector2(440f, 860f), new Vector2(1f, 0f));
            _root.localScale = Vector3.one * 0.85f;
            PubUi.FillImg(_root, "Body", PubUi.Hex("#1c1c1e"), PubUi.Rounded, raycast: true);
            PubUi.FillImg(_root, "Bezel", PubUi.Hex("#0b0b0c"), PubUi.Rounded, 8f);
            _screen = PubUi.Box("Screen", _root, new Vector2(0f, -6f), new Vector2(HireApp.Width, HireApp.Height + 70f));
            PubUi.FillImg(_screen, "Wallpaper", PubUi.Hex("#2b2d42"), PubUi.Rounded);

            // Status bar.
            _clock = PubUi.Label(_screen, "12:00", new Vector2(-150f, 357f), new Vector2(100f, 22f), 15, Color.white, TextAnchor.MiddleLeft, FontStyle.Bold);
            PubUi.Label(_screen, "BarOwner 5G", new Vector2(110f, 357f), new Vector2(170f, 22f), 13, Color.white, TextAnchor.MiddleRight);

            var appArea = PubUi.Box("Apps", _screen, new Vector2(0f, -8f), new Vector2(HireApp.Width, HireApp.Height));
            BuildHome(appArea);
            _messages = MessagesApp.Create(appArea, 1f);
            _hire = HireApp.Create(appArea, 1f, arrowKeys: true);
            BuildToday(appArea);

            // Home button.
            PubUi.Btn(_root, "", new Vector2(0f, -405f), new Vector2(120f, 10f), new Color(1f, 1f, 1f, 0.6f), Color.white, 10, () => Show(App.Home), sprite: PubUi.RoundedSmall);
            PubUi.Label(_root, "P / Esc to put away", new Vector2(0f, -388f), new Vector2(300f, 18f), 12, new Color(1f, 1f, 1f, 0.45f), TextAnchor.MiddleCenter);

            Show(App.Home);
            _root.gameObject.SetActive(false);
            var m = StaffManager.Instance;
            if (m != null && m.Texts.Count > 0) _lastNotifiedId = m.Texts[m.Texts.Count - 1].Id;
        }

        private void BuildHome(Transform parent)
        {
            _home = PubUi.Box("Home", parent, Vector2.zero, new Vector2(HireApp.Width, HireApp.Height));
            PubUi.Label(_home, "<b>The Landlord's Phone</b>", new Vector2(0f, 270f), new Vector2(360f, 40f), 22, Color.white, TextAnchor.MiddleCenter);

            Icon(_home, "Messages", PubUi.Hex("#34c759"), new Vector2(-120f, 150f), () => Show(App.Messages), out _badgeDot, out _badge);
            Icon(_home, "pintr", PubUi.Hex("#ff5a5f"), new Vector2(0f, 150f), () => Show(App.Hire), out _, out _);
            Icon(_home, "Today", PubUi.Hex("#0a84ff"), new Vector2(120f, 150f), () => Show(App.Today), out _, out _);

            PubUi.Label(_home, "Swipe right on <color=#ff5a5f>pintr</color> to hire.\nAnswer your staff's texts in Messages.\nToday shows who's in.",
                new Vector2(0f, -40f), new Vector2(340f, 120f), 15, new Color(1f, 1f, 1f, 0.7f), TextAnchor.MiddleCenter);
        }

        private static void Icon(Transform parent, string name, Color colour, Vector2 pos, System.Action open, out Image badgeDot, out Text badge)
        {
            var b = PubUi.Btn(parent, "", pos, new Vector2(84f, 84f), colour, Color.white, 14, open, sprite: PubUi.Rounded);
            PubUi.Label(b.transform, name.Substring(0, 1).ToUpperInvariant(), Vector2.zero, new Vector2(84f, 84f), 40, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            PubUi.Label(parent, name, pos + new Vector2(0f, -58f), new Vector2(110f, 22f), 14, Color.white, TextAnchor.MiddleCenter);
            badgeDot = PubUi.Img(b.transform, "Badge", new Vector2(36f, 36f), new Vector2(28f, 28f), PubUi.Hex("#ff3b30"), PubUi.Circle);
            badge = PubUi.Label(badgeDot.transform, "", Vector2.zero, new Vector2(28f, 28f), 14, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            badgeDot.gameObject.SetActive(false);
        }

        private void BuildToday(Transform parent)
        {
            _todayView = PubUi.Box("Today", parent, Vector2.zero, new Vector2(HireApp.Width, HireApp.Height));
            PubUi.FillImg(_todayView, "Background", PubUi.Hex("#f2f2f7"), PubUi.Rounded);
            PubUi.Label(_todayView, "<b>Today</b>", new Vector2(0f, 312f), new Vector2(360f, 40f), 26, new Color(0.12f, 0.12f, 0.14f));
            _todayText = PubUi.Label(_todayView, "", new Vector2(0f, -20f), new Vector2(360f, 600f), 15, new Color(0.12f, 0.12f, 0.14f), TextAnchor.UpperLeft);
        }

        private void Show(App app)
        {
            _app = app;
            _home.gameObject.SetActive(app == App.Home);
            _messages.gameObject.SetActive(app == App.Messages);
            _hire.gameObject.SetActive(app == App.Hire);
            _todayView.gameObject.SetActive(app == App.Today);
        }

        public static void Toggle()
        {
            if (_instance == null) return;
            if (IsOpen) Close(); else Open();
        }

        public static void Open()
        {
            if (_instance == null) return;
            _instance._root.gameObject.SetActive(true);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        public static void Close()
        {
            if (!IsOpen) return;
            _instance._root.gameObject.SetActive(false);
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        private void Update()
        {
            var kb = Keyboard.current;
            bool inGame = PlayerMotor.LocalPlayer != null;
            if (!inGame) { if (IsOpen) Close(); return; }

            // P: get it out (not over another menu) / put it away.
            if (kb != null && kb.pKey.wasPressedThisFrame)
            {
                if (IsOpen) Close();
                else if (!GameMenus.AnyOpen && !Games.Minigame.Active) Open();
            }

            if (Time.unscaledTime < _nextTick) return;
            _nextTick = Time.unscaledTime + 0.3f;
            Notify();
            var clock = DayClock.Instance;
            if (_clock != null && clock != null) _clock.text = clock.ClockText;
            int unread = MessagesApp.Unread();
            _badgeDot.gameObject.SetActive(unread > 0);
            _badge.text = unread > 9 ? "9+" : unread.ToString();
            if (IsOpen && _app == App.Today) _todayText.text = TodayText();
        }

        /// <summary>A new text: a one-line buzz at the top of the screen, phone out or not.</summary>
        private void Notify()
        {
            var m = StaffManager.Instance;
            if (m == null || m.Texts.Count == 0) return;
            var last = m.Texts[m.Texts.Count - 1];
            if (last.Id <= _lastNotifiedId) return;
            _lastNotifiedId = last.Id;
            if (IsOpen && _app == App.Messages) return;
            string body = last.Body.ToString();
            if (body.Length > 60) body = body.Substring(0, 57) + "...";
            PlayerHUD.ShowLocalMessage($"<b>[P] Text from {last.From}:</b> {body}", 4f);
        }

        private static string TodayText()
        {
            var m = StaffManager.Instance;
            var clock = DayClock.Instance;
            if (m == null || clock == null) return "";
            int weekday = StaffNames.WeekdayOf(clock.Day);
            var sb = new System.Text.StringBuilder();
            sb.Append($"<b>{StaffNames.Weekdays[weekday]}, day {clock.Day}</b>\n\n");
            int on = 0;
            foreach (var s in m.Hired)
            {
                string status;
                if (s.SickDays > 0) status = "<color=#ef4b4b>off sick</color>";
                else if (!s.WorksOn(weekday)) status = "<color=#8e8e93>day off</color>";
                else { status = StaffWorker.IsOnShift(s.Name) ? "<color=#2fbf71>in</color>" : "<color=#ff9f1c>not in (yet)</color>"; on++; }
                sb.Append($"<b>{s.Name}</b>  <size=13>{StaffNames.RoleName(s.JobRole)}</size>\n    {status}\n");
            }
            if (m.Hired.Count == 0) sb.Append("<i>No staff yet. Hire some on pintr.</i>");
            return sb.ToString();
        }
    }
}
