using BarOwner.Bar;
using BarOwner.Day;
using BarOwner.Economy;
using BarOwner.Player;
using BarOwner.Staff;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.UI
{
    /// <summary>
    /// The landlord's phone: P to get it out (or put it away; Esc too). A big, clean handset on the right of the
    /// screen: a lock-screen style home with the time, the till and how many staff are in, and three apps:
    ///  Messages: texts from staff (late, sick, a day off, a pay rise) and your replies;
    ///  pintr: swipe through applicants to hire them;
    ///  Today: who's on today and who isn't.
    /// New texts buzz up a one-line note at the top of the screen even with the phone away, and the Messages icon
    /// carries a red badge. Your hand holds the phone while it's out (PlayerHands), so other players see you on it.
    /// Made at runtime by LaptopScreen on the HUD canvas (no scene setup). UI art (icons, font, wallpaper) can be
    /// swapped in later: see claude/Handover_Art_Pass3.md, section 4.
    /// </summary>
    public class PhoneScreen : MonoBehaviour
    {
        private enum App { Home, Messages, Hire, Today }

        private const float Scale = 1f; // (1.12 reached up over the clock bar and the money)

        private static PhoneScreen _instance;
        public static bool IsOpen => _instance != null && _instance._root != null && _instance._root.gameObject.activeSelf;

        private static readonly Color Ink = new(0.11f, 0.11f, 0.13f);

        private RectTransform _root, _home, _todayView, _back;
        private HireApp _hire;
        private MessagesApp _messages;
        private Text _statusClock, _bigClock, _date, _till, _inToday, _todayText;
        private Image _badgeDot;
        private Text _badge;
        private App _app;
        private int _lastNotifiedId;
        private float _nextTick;
        private float _openT = 1f;               // 0..1 through the pop-up
        private const float RestY = 486f, HiddenY = -480f; // top of the handset ~ 90 units under the top of the screen

        // The notification banner that slides down from the top of the screen when a text comes in.
        private RectTransform _banner;
        private Text _bannerFrom, _bannerBody, _bannerInitial;
        private Image _bannerAvatar;
        private float _bannerShownAt = -100f;
        private const float BannerHold = 4.5f;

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
            // The handset: right of centre, nearly full height, like you've lifted it up to look at it.
            _root = PubUi.Box("Handset", transform, new Vector2(-300f, 540f), new Vector2(440f, 860f), new Vector2(1f, 0f));
            _root.localScale = Vector3.one * Scale;
            var art = UiArt.Current;
            bool artFrame = art != null && art.phoneFrame != null;
            PubUi.Img(_root, "Shadow", new Vector2(6f, -10f), new Vector2(450f, 870f), new Color(0f, 0f, 0f, 0.35f), PubUi.Rounded);
            // (Behind the screen, catching clicks on the bezel; drawn plain unless there's a frame image.)
            PubUi.FillImg(_root, "Frame", artFrame ? new Color(0f, 0f, 0f, 0.01f) : PubUi.Hex("#3a3a40"), PubUi.Rounded, raycast: true);
            if (!artFrame) PubUi.FillImg(_root, "Body", PubUi.Hex("#141417"), PubUi.Rounded, 4f);

            var screen = PubUi.Box("Screen", _root, Vector2.zero, new Vector2(HireApp.Width + 12f, 836f));
            var wall = PubUi.FillImg(screen, "Wallpaper", Color.white);
            var wallArt = UiArt.Wallpaper(0);
            wall.sprite = wallArt != null ? wallArt : PubUi.Gradient(PubUi.Hex("#3d2c5e"), PubUi.Hex("#e0726a"));
            wall.type = Image.Type.Simple;
            screen.gameObject.AddComponent<RectMask2D>();

            // Status bar and the camera notch (the frame art draws its own pill).
            if (!artFrame) PubUi.Img(screen, "Notch", new Vector2(0f, 400f), new Vector2(110f, 26f), Color.black, PubUi.Rounded);
            _statusClock = PubUi.Label(screen, "12:00", new Vector2(-150f, 400f), new Vector2(90f, 24f), 16, Color.white, TextAnchor.MiddleLeft, FontStyle.Bold);
            for (int i = 0; i < 4; i++) PubUi.Img(screen, "Signal", new Vector2(118f + i * 6f, 396f + i * 2f), new Vector2(4f, 6f + i * 4f), Color.white);
            PubUi.Img(screen, "Battery", new Vector2(165f, 400f), new Vector2(28f, 13f), new Color(1f, 1f, 1f, 0.9f), PubUi.RoundedSmall);

            BuildHome(screen);
            var appArea = PubUi.Box("Apps", screen, new Vector2(0f, -10f), new Vector2(HireApp.Width, HireApp.Height));
            _messages = MessagesApp.Create(appArea, 1f);
            _hire = HireApp.Create(appArea, 1f, arrowKeys: true);
            BuildToday(appArea);

            // Back to home: the bar along the bottom, and a "< Home" pill when you're in an app.
            PubUi.Btn(screen, "", new Vector2(0f, -400f), new Vector2(150f, 8f), new Color(1f, 1f, 1f, 0.85f), Color.white, 10, () => Show(App.Home), sprite: PubUi.RoundedSmall);
            var back = PubUi.Btn(screen, Loc.T("<  Home"), new Vector2(-140f, 370f), new Vector2(110f, 30f), new Color(0f, 0f, 0f, 0.35f), Color.white, 14, () => Show(App.Home), sprite: PubUi.Rounded);
            _back = (RectTransform)back.transform;
            PubUi.Label(_root, Loc.F("{0} / Esc to put it away", Player.GameInput.Label(Player.GameAction.Phone)), new Vector2(0f, -452f), new Vector2(300f, 20f), 13, new Color(1f, 1f, 1f, 0.55f), TextAnchor.MiddleCenter);
            // The handset art over the screen's edges (its screen area is see-through).
            if (artFrame) PubUi.FillImg(_root, "FrameArt", Color.white, art.phoneFrame);

            BuildBanner();
            Show(App.Home);
            _root.gameObject.SetActive(false);
            var m = StaffManager.Instance;
            if (m != null && m.Texts.Count > 0) _lastNotifiedId = m.Texts[m.Texts.Count - 1].Id;
        }

        private void BuildHome(Transform screen)
        {
            _home = PubUi.Box("Home", screen, new Vector2(0f, -10f), new Vector2(HireApp.Width, 760f));

            // Big clock and date, lock-screen style.
            _date = PubUi.Label(_home, "", new Vector2(0f, 300f), new Vector2(360f, 26f), 17, new Color(1f, 1f, 1f, 0.85f), TextAnchor.MiddleCenter, FontStyle.Bold);
            _bigClock = PubUi.Label(_home, "12:00", new Vector2(0f, 240f), new Vector2(360f, 96f), 84, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            _bigClock.horizontalOverflow = HorizontalWrapMode.Overflow;
            _bigClock.font = UiArt.Display;
            _bigClock.fontStyle = UiArt.Current != null && UiArt.Current.display != null ? FontStyle.Normal : FontStyle.Bold;
            var shadow = _bigClock.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.35f);
            shadow.effectDistance = new Vector2(0f, -3f);

            // Widget: the till and how many staff are in.
            var widget = PubUi.Img(_home, "Widget", new Vector2(0f, 120f), new Vector2(360f, 96f), new Color(1f, 1f, 1f, 0.18f), PubUi.Rounded);
            PubUi.Label(widget.transform, Loc.T("TILL"), new Vector2(-90f, 22f), new Vector2(150f, 20f), 12, new Color(1f, 1f, 1f, 0.7f), TextAnchor.MiddleCenter, FontStyle.Bold);
            _till = PubUi.Label(widget.transform, "", new Vector2(-90f, -10f), new Vector2(170f, 40f), 26, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            PubUi.Img(widget.transform, "Divider", Vector2.zero, new Vector2(2f, 62f), new Color(1f, 1f, 1f, 0.25f));
            PubUi.Label(widget.transform, Loc.T("STAFF IN"), new Vector2(90f, 22f), new Vector2(150f, 20f), 12, new Color(1f, 1f, 1f, 0.7f), TextAnchor.MiddleCenter, FontStyle.Bold);
            _inToday = PubUi.Label(widget.transform, "", new Vector2(90f, -10f), new Vector2(170f, 40f), 26, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);

            // Apps.
            var art = UiArt.Current;
            Icon(_home, Loc.T("Messages"), "M", PubUi.Hex("#34c759"), new Vector2(-120f, -40f), () => Show(App.Messages), true, art != null ? art.iconMessages : null);
            Icon(_home, "pintr", "p", PubUi.Hex("#ff5a5f"), new Vector2(0f, -40f), () => Show(App.Hire), false, art != null ? art.iconPintr : null);
            Icon(_home, Loc.T("Today"), "T", PubUi.Hex("#0a84ff"), new Vector2(120f, -40f), () => Show(App.Today), false, art != null ? art.iconToday : null);

            // The dock, with a tip.
            var dock = PubUi.Img(_home, "Dock", new Vector2(0f, -300f), new Vector2(370f, 96f), new Color(1f, 1f, 1f, 0.2f), PubUi.Rounded);
            PubUi.Label(dock.transform, Loc.T("Swipe right on <b>pintr</b> to hire  ·  answer texts in <b>Messages</b>"), Vector2.zero, new Vector2(340f, 80f), 14,
                Color.white, TextAnchor.MiddleCenter);
        }

        private void Icon(Transform parent, string name, string glyph, Color colour, Vector2 pos, System.Action open, bool badge, Sprite iconArt)
        {
            var b = PubUi.Btn(parent, "", pos, new Vector2(88f, 88f), iconArt != null ? Color.white : colour, Color.white, 14, open, sprite: iconArt != null ? iconArt : PubUi.Rounded);
            if (iconArt != null) b.GetComponent<Image>().type = Image.Type.Simple;
            else
            {
                // A soft highlight across the top half for a bit of depth.
                PubUi.Img(b.transform, "Sheen", new Vector2(0f, 20f), new Vector2(80f, 40f), new Color(1f, 1f, 1f, 0.16f), PubUi.Rounded);
                PubUi.Label(b.transform, glyph, new Vector2(0f, 2f), new Vector2(88f, 88f), 44, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            }
            b.gameObject.AddComponent<PressScale>();
            PubUi.Label(parent, name, pos + new Vector2(0f, -62f), new Vector2(120f, 22f), 15, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            if (!badge) return;
            _badgeDot = PubUi.Img(b.transform, "Badge", new Vector2(38f, 38f), new Vector2(30f, 30f), PubUi.Hex("#ff3b30"), PubUi.Circle);
            _badge = PubUi.Label(_badgeDot.transform, "", Vector2.zero, new Vector2(30f, 30f), 15, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            _badgeDot.gameObject.SetActive(false);
        }

        private void BuildToday(Transform parent)
        {
            _todayView = PubUi.Box("Today", parent, Vector2.zero, new Vector2(HireApp.Width, HireApp.Height));
            PubUi.FillImg(_todayView, "Background", PubUi.Hex("#f2f2f7"), PubUi.Rounded);
            PubUi.Label(_todayView, Loc.T("<b>Today</b>"), new Vector2(0f, 312f), new Vector2(360f, 40f), 26, Ink);
            _todayText = PubUi.Label(_todayView, "", new Vector2(0f, -20f), new Vector2(360f, 600f), 16, Ink, TextAnchor.UpperLeft);
        }

        private void Show(App app)
        {
            if ((app == App.Hire || app == App.Messages) && !Day.Progression.Has(Day.Feature.Staff))
            {
                PlayerHUD.ShowLocalMessage($"{(app == App.Hire ? "pintr" : "Staff texts")}: {Day.Progression.LockedText(Day.Feature.Staff).ToLowerInvariant()}", 2.5f);
                app = App.Home;
            }
            _app = app;
            _home.gameObject.SetActive(app == App.Home);
            _messages.gameObject.SetActive(app == App.Messages);
            _hire.gameObject.SetActive(app == App.Hire);
            _todayView.gameObject.SetActive(app == App.Today);
            _back.gameObject.SetActive(app != App.Home);
            _back.SetAsLastSibling();
            _nextTick = 0f;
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
            _instance._openT = 0f; // pops up from the bottom with a little bounce
            Audio.Sfx.Ui(Audio.Sfx.Open, 0.7f);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        public static void Close()
        {
            if (!IsOpen) return;
            _instance._root.gameObject.SetActive(false);
            Audio.Sfx.Ui(Audio.Sfx.Close, 0.6f);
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
            if (Player.GameInput.Pressed(Player.GameAction.Phone))
            {
                if (IsOpen) Close();
                else if (!GameMenus.AnyOpen && !Games.Minigame.Active) Open();
            }

            AnimatePhone();
            AnimateBanner();

            if (Time.unscaledTime < _nextTick) return;
            _nextTick = Time.unscaledTime + 0.3f;
            Notify();
            var clock = DayClock.Instance;
            string time = clock != null ? clock.ClockText : "";
            _statusClock.text = time;
            _bigClock.text = time;
            if (clock != null) _date.text = Loc.F("{0} · day {1}", FullDay(StaffNames.WeekdayOf(clock.Day)), clock.Day);
            _till.text = BarTill.Instance != null ? Money.Format(BarTill.Instance.Pence) : "-";
            _inToday.text = StaffInToday();
            int unread = MessagesApp.Unread();
            _badgeDot.gameObject.SetActive(unread > 0);
            _badge.text = unread > 9 ? "9+" : unread.ToString();
            if (IsOpen && _app == App.Today) _todayText.text = TodayText();
        }

        private static readonly string[] Days = { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday" };

        private static string FullDay(int weekday) => Days[Mathf.Clamp(weekday, 0, 6)];

        private static string StaffInToday()
        {
            int n = 0;
            foreach (var w in StaffWorker.All) if (w != null && w.IsSpawned) n++;
            return n.ToString();
        }

        /// <summary>A new text: a one-line buzz at the top of the screen, phone out or not.</summary>
        private void Notify()
        {
            var m = StaffManager.Instance;
            if (m == null || m.Texts.Count == 0) return;
            var last = m.Texts[m.Texts.Count - 1];
            if (last.Id <= _lastNotifiedId) return;
            _lastNotifiedId = last.Id;
            PubSfx.Ui(PubSfx.Text);
            if (IsOpen && _app == App.Messages) return;
            string body = last.Body.ToString();
            if (body.Length > 90) body = body.Substring(0, 87) + "...";
            string from = last.From.ToString();
            _bannerFrom.text = Loc.F("<b>{0}</b>  <size=13><color=#9a9aa3>now · press P</color></size>", from);
            _bannerBody.text = body;
            _bannerInitial.text = from.Length > 0 ? from.Substring(0, 1) : "?";
            _bannerAvatar.color = Color.HSVToRGB((Mathf.Abs(from.GetHashCode()) % 360) / 360f, 0.45f, 0.85f);
            _bannerShownAt = Time.unscaledTime;
        }

        // ---------------------------------------------------------------- animation

        /// <summary>Up from the bottom of the screen, overshooting a touch and settling (an ease-out-back).</summary>
        private void AnimatePhone()
        {
            if (!IsOpen || _openT >= 1f) return;
            _openT = Mathf.Min(1f, _openT + Time.unscaledDeltaTime / 0.38f);
            float t = _openT - 1f;
            const float s = 1.4f;
            float eased = 1f + t * t * ((s + 1f) * t + s);
            _root.anchoredPosition = new Vector2(_root.anchoredPosition.x, Mathf.LerpUnclamped(HiddenY, RestY, eased));
        }

        private void BuildBanner()
        {
            _banner = PubUi.Box("TextBanner", transform, new Vector2(0f, 120f), new Vector2(620f, 92f), new Vector2(0.5f, 1f));
            PubUi.Img(_banner, "Shadow", new Vector2(0f, -4f), new Vector2(626f, 96f), new Color(0f, 0f, 0f, 0.3f), PubUi.Rounded);
            PubUi.FillImg(_banner, "Card", new Color(0.97f, 0.97f, 0.98f, 0.97f), PubUi.Rounded);
            var art = UiArt.Current;
            if (art != null && art.iconMessages != null)
                PubUi.Img(_banner, "App", new Vector2(-282f, 22f), new Vector2(22f, 22f), Color.white, art.iconMessages);
            _bannerAvatar = PubUi.Img(_banner, "Avatar", new Vector2(-262f, -6f), new Vector2(52f, 52f), Color.grey, PubUi.Circle);
            _bannerInitial = PubUi.Label(_bannerAvatar.transform, "", Vector2.zero, new Vector2(52f, 52f), 24, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            _bannerFrom = PubUi.Label(_banner, "", new Vector2(40f, 22f), new Vector2(520f, 26f), 17, Ink);
            _bannerBody = PubUi.Label(_banner, "", new Vector2(40f, -14f), new Vector2(520f, 44f), 15, new Color(0.25f, 0.25f, 0.3f), TextAnchor.UpperLeft);
        }

        /// <summary>The banner slides down from above the screen, sits for a few seconds, then slides back up.</summary>
        private void AnimateBanner()
        {
            float age = Time.unscaledTime - _bannerShownAt;
            float down = age < 0.3f ? age / 0.3f : age < BannerHold ? 1f : 1f - Mathf.Clamp01((age - BannerHold) / 0.3f);
            down = Mathf.SmoothStep(0f, 1f, down);
            _banner.anchoredPosition = new Vector2(0f, Mathf.Lerp(120f, -70f, down));
            bool visible = down > 0.001f;
            if (_banner.gameObject.activeSelf != visible) _banner.gameObject.SetActive(visible);
        }

        private static string TodayText()
        {
            var m = StaffManager.Instance;
            var clock = DayClock.Instance;
            if (m == null || clock == null) return "";
            int weekday = StaffNames.WeekdayOf(clock.Day);
            var sb = new System.Text.StringBuilder();
            sb.Append(Loc.F("<b>{0}, day {1}</b>\n\n", FullDay(weekday), clock.Day));
            foreach (var s in m.Hired)
            {
                string status;
                if (s.SickDays > 0) status = Loc.T("<color=#ef4b4b>off sick</color>");
                else if (!s.WorksOn(weekday)) status = Loc.T("<color=#8e8e93>day off</color>");
                else status = StaffWorker.IsOnShift(s.Name) ? "<color=#2fbf71>in</color>" : Loc.T("<color=#ff9f1c>not in (yet)</color>");
                sb.Append($"<b>{s.Name}</b>  <size=13>{StaffNames.RoleName(s.JobRole)}</size>\n    {status}\n");
            }
            if (m.Hired.Count == 0) sb.Append(Loc.T("<i>No staff yet. Hire some on pintr.</i>"));
            return sb.ToString();
        }
    }
}
