using BarOwner.Bar;
using BarOwner.Day;
using BarOwner.Decor;
using BarOwner.Events;
using BarOwner.Economy;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.UI
{
    /// <summary>Crosshair, interaction prompt and the pub's money for the local player. One per scene.</summary>
    public class PlayerHUD : MonoBehaviour
    {
        private static PlayerHUD _instance;

        [SerializeField] private Text promptText;
        [SerializeField] private Graphic crosshair;
        [SerializeField] private Text moneyText;
        [SerializeField] private Text moneyGainText;
        [SerializeField] private Text clockText;
        [SerializeField] private Text announcementText;
        [SerializeField] private GameObject reportPanel;
        [SerializeField] private Text reportText;
        [SerializeField] private float reportSeconds = 30f;
        [SerializeField, Tooltip("Debug: +£500 (editor / development builds only). F9 does the same.")] private Button debugMoneyButton;
        [SerializeField] private int debugMoneyPence = 50000;
        [SerializeField, Tooltip("Fonts for the HUD (Art/UI/UiArt.asset). Optional.")] private UiArt uiArt;

        // The styled bits (made in Awake: the rounded sprites only exist at runtime).
        private RectTransform _clockPill, _promptPill, _moneyPill, _announcePill;
        private CanvasGroup _announceGroup, _reportGroup;
        private RectTransform _gainRect;
        private Vector2 _gainHome;
        private float _shownPence, _targetPence;
        private bool _moneyKnown;
        private float _moneyPunchAt = -10f, _announceAt = -10f, _reportAt = -10f;
        private float _crosshairScale = 1f;
        private bool _targeting;
        [SerializeField, Tooltip("Debug: +0.5 reputation (editor / development builds only). F10 does the same.")] private Button debugReputationButton;

        private float _gainVisibleUntil;
        private float _announcementUntil;
        private float _reportUntil;
        private string _lastClock;
        // The top bar: separate pills (day & time, open/closed, tonight's theme, reputation, ambience).
        private RectTransform _topRow;
        private Text _phaseText, _themeText, _repText, _ambienceText;
        private RectTransform _phasePill, _themePill, _repPill, _ambiencePill;
        private Image _phaseDot;

        private void Awake()
        {
            _instance = this;
            Restyle();
            SetPrompt(null);
            if (moneyText != null) moneyText.text = "";
            if (moneyGainText != null) moneyGainText.text = "";
            if (clockText != null) clockText.text = "";
            if (announcementText != null) announcementText.text = "";
            if (reportPanel != null) reportPanel.SetActive(false);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (debugMoneyButton != null) debugMoneyButton.onClick.AddListener(AddDebugMoney);
            if (debugReputationButton != null) debugReputationButton.onClick.AddListener(AddDebugReputation);
#else
            if (debugMoneyButton != null) debugMoneyButton.gameObject.SetActive(false);
            if (debugReputationButton != null) debugReputationButton.gameObject.SetActive(false);
#endif
        }

        private static bool _showCheats;

        private void AddDebugReputation()
        {
            if (PubLedger.Instance != null && PubLedger.Instance.IsSpawned) PubLedger.Instance.RequestDebugReputationRpc(0.5f);
        }

        private void AddDebugMoney()
        {
            if (BarTill.Instance != null && BarTill.Instance.IsSpawned) BarTill.Instance.RequestDebugMoneyRpc(debugMoneyPence);
        }

        private void OnEnable()
        {
            BarTill.BalanceChanged += OnBalanceChanged;
            BarTill.MoneyReceived += OnMoneyReceived;
            DayClock.Announcement += OnAnnouncement;
            DayClock.SmallAnnouncement += OnSmallAnnouncement;
            PubLedger.DayReport += OnDayReport;
            if (BarTill.Instance != null && BarTill.Instance.IsSpawned) OnBalanceChanged(BarTill.Instance.Pence);
        }

        private void OnDisable()
        {
            BarTill.BalanceChanged -= OnBalanceChanged;
            BarTill.MoneyReceived -= OnMoneyReceived;
            DayClock.Announcement -= OnAnnouncement;
            DayClock.SmallAnnouncement -= OnSmallAnnouncement;
            PubLedger.DayReport -= OnDayReport;
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        private void Update()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            // Cheats: F9 / F10 always work in the editor and dev builds; the buttons only show after F11, so they
            // stay out of screenshots and playtest videos.
            bool inGame = Player.PlayerMotor.LocalPlayer != null;
            var kb = Keyboard.current;
            if (inGame && kb != null && kb.f11Key.wasPressedThisFrame) _showCheats = !_showCheats;
            if (debugMoneyButton != null)
            {
                bool show = inGame && _showCheats;
                if (debugMoneyButton.gameObject.activeSelf != show) debugMoneyButton.gameObject.SetActive(show);
                if (inGame && kb != null && kb.f9Key.wasPressedThisFrame) AddDebugMoney();
            }
            if (debugReputationButton != null)
            {
                bool show = inGame && _showCheats;
                if (debugReputationButton.gameObject.activeSelf != show) debugReputationButton.gameObject.SetActive(show);
                if (inGame && kb != null && kb.f10Key.wasPressedThisFrame) AddDebugReputation();
            }
#endif
            UpdateClock();
            UpdateAnnouncement();
            UpdateSmallAnnouncement();
            UpdateReport();
            UpdateCrosshair();
            UpdateMoney();

            if (moneyGainText == null || _gainVisibleUntil <= 0f) return;
            float remaining = _gainVisibleUntil - Time.time;
            if (remaining <= 0f)
            {
                moneyGainText.text = "";
                _gainVisibleUntil = 0f;
                return;
            }
            var c = moneyGainText.color;
            moneyGainText.color = new Color(c.r, c.g, c.b, Mathf.Clamp01(remaining));
            // The gain drifts up into the balance as it fades.
            if (_gainRect != null) _gainRect.anchoredPosition = _gainHome + new Vector2(0f, Mathf.Lerp(18f, 0f, Mathf.Clamp01(remaining / 2f)) - 18f);
        }

        // ---------------------------------------------------------------- style

        private void Restyle()
        {
            UiArt.Publish(uiArt);
            Font body = uiArt != null && uiArt.body != null ? uiArt.body : null;
            Font display = uiArt != null && uiArt.display != null ? uiArt.display : body;
            if (body != null && PubUi.Font == null) PubUi.Font = body;

            if (clockText != null)
            {
                if (display != null) clockText.font = display;
                clockText.fontSize = 24;
                clockText.supportRichText = true;
                _clockPill = HudKit.Pillify(clockText, HudKit.PillDark, new Vector2(22f, 8f));
                HudKit.Icon(_clockPill, UiArt.Get(a => a.hudClock), HudKit.Cream, 24f);
                BuildTopRow(display);
            }
            if (promptText != null)
            {
                if (body != null) promptText.font = body;
                promptText.fontSize = 24;
                promptText.supportRichText = true;
                promptText.alignment = TextAnchor.MiddleCenter;
                _promptPill = HudKit.Pillify(promptText, HudKit.PillDark, new Vector2(20f, 9f));
            }
            if (moneyText != null)
            {
                if (display != null) moneyText.font = display;
                moneyText.fontSize = 36;
                moneyText.fontStyle = display != null ? FontStyle.Normal : FontStyle.Bold;
                moneyText.color = new Color(0.62f, 1f, 0.6f);
                moneyText.alignment = TextAnchor.MiddleRight;
                _moneyPill = HudKit.Pillify(moneyText, HudKit.PillDark, new Vector2(18f, 6f));
                // A gold £ coin in front of the balance (the art's coin glyph if it's in).
                var coinArt = UiArt.Get(a => a.hudCoin);
                if (coinArt != null) HudKit.Icon(_moneyPill, coinArt, HudKit.Gold, 34f);
                else
                {
                var coin = new GameObject("Coin", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                var crt = (RectTransform)coin.transform;
                crt.SetParent(_moneyPill, false);
                crt.SetAsFirstSibling();
                var cimg = coin.GetComponent<Image>();
                cimg.sprite = PubUi.Circle;
                cimg.color = HudKit.Gold;
                cimg.raycastTarget = false;
                var le = coin.AddComponent<LayoutElement>();
                le.preferredWidth = le.preferredHeight = 34f;
                var pound = PubUi.Label(crt, "£", Vector2.zero, new Vector2(34f, 34f), 22, new Color(0.45f, 0.3f, 0.05f), TextAnchor.MiddleCenter, FontStyle.Bold);
                pound.font = display != null ? display : moneyText.font;
                }
            }
            if (moneyGainText != null)
            {
                if (display != null) moneyGainText.font = display;
                HudKit.Soften(moneyGainText);
                _gainRect = moneyGainText.rectTransform;
                _gainHome = _gainRect.anchoredPosition;
            }
            if (announcementText != null)
            {
                if (display != null) announcementText.font = display;
                announcementText.fontSize = 40;
                announcementText.fontStyle = display != null ? FontStyle.Normal : FontStyle.Bold;
                announcementText.color = HudKit.Cream;
                _announcePill = HudKit.Pillify(announcementText, new Color(0.12f, 0.07f, 0.04f, 0.85f), new Vector2(34f, 14f));
                _announceGroup = _announcePill.gameObject.AddComponent<CanvasGroup>();
                _announceGroup.alpha = 0f;
                _announceGroup.blocksRaycasts = false;
            }
            if (crosshair is Image dot)
            {
                dot.sprite = PubUi.Circle;
                dot.rectTransform.sizeDelta = new Vector2(7f, 7f);
                if (UiArt.Get(a => a.crosshair) != null)
                {
                    dot.sprite = UiArt.Current.crosshair;
                    dot.rectTransform.sizeDelta = new Vector2(30f, 30f);
                }
                var s = dot.gameObject.AddComponent<Shadow>();
                s.effectColor = new Color(0f, 0f, 0f, 0.5f);
                s.effectDistance = new Vector2(0f, -1f);
            }
            FpsCounter.Create(transform, body != null ? body : moneyText != null ? moneyText.font : null);
            var canvas = GetComponentInParent<Canvas>();
            TutorialGuide.Create(canvas != null ? canvas.transform : transform, body != null ? body : moneyText != null ? moneyText.font : null, display);

            if (reportPanel != null && reportPanel.TryGetComponent(out Image card))
            {
                card.sprite = PubUi.Rounded;
                card.type = Image.Type.Sliced;
                card.color = new Color(0.1f, 0.07f, 0.05f, 0.94f);
                HudKit.Frame(card);
                var outline = reportPanel.AddComponent<Shadow>();
                outline.effectColor = new Color(0f, 0f, 0f, 0.4f);
                outline.effectDistance = new Vector2(0f, -6f);
                if (reportText != null && body != null) reportText.font = body;
                _reportBody = body != null ? body : reportText != null ? reportText.font : null;
                _reportDisplay = display;
                _reportGroup = reportPanel.AddComponent<CanvasGroup>();
            }
        }

        private void UpdateCrosshair()
        {
            if (crosshair == null) return;
            // The dot swells a little when it's on something you can use.
            float target = _targeting ? (UiArt.Get(a => a.crosshairUse) != null ? 1.12f : 1.7f) : 1f;
            _crosshairScale = Mathf.Lerp(_crosshairScale, target, 1f - Mathf.Exp(-18f * Time.unscaledDeltaTime));
            crosshair.rectTransform.localScale = new Vector3(_crosshairScale, _crosshairScale, 1f);
        }

        private void UpdateMoney()
        {
            if (_moneyPill != null && _moneyPill.gameObject.activeSelf != _moneyKnown) _moneyPill.gameObject.SetActive(_moneyKnown);
            if (moneyText == null || !_moneyKnown) return;
            // The balance counts up (or down) to the new figure instead of jumping.
            if (!Mathf.Approximately(_shownPence, _targetPence))
            {
                float step = Mathf.Max(Mathf.Abs(_targetPence - _shownPence) * 8f, 120f) * Time.unscaledDeltaTime;
                _shownPence = Mathf.MoveTowards(_shownPence, _targetPence, step);
                moneyText.text = Money.Format(Mathf.RoundToInt(_shownPence));
            }
            if (_moneyPill != null)
            {
                float t = (Time.unscaledTime - _moneyPunchAt) / 0.35f;
                float s = t < 1f ? 1f + 0.12f * Mathf.Sin(t * Mathf.PI) : 1f;
                _moneyPill.localScale = new Vector3(s, s, 1f);
            }
        }

        /// <summary>The top bar as a row of pills, each with its icon, laid out left to right where the clock was.</summary>
        private void BuildTopRow(Font display)
        {
            var go = new GameObject("TopBar", typeof(RectTransform));
            _topRow = (RectTransform)go.transform;
            _topRow.SetParent(_clockPill.parent, false);
            _topRow.SetSiblingIndex(_clockPill.GetSiblingIndex());
            _topRow.anchorMin = _clockPill.anchorMin;
            _topRow.anchorMax = _clockPill.anchorMax;
            _topRow.pivot = _clockPill.pivot;
            _topRow.anchoredPosition = _clockPill.anchoredPosition;
            var row = go.AddComponent<HorizontalLayoutGroup>();
            row.spacing = 10f;
            row.childAlignment = _clockPill.pivot.x < 0.4f ? TextAnchor.UpperLeft : _clockPill.pivot.x > 0.6f ? TextAnchor.UpperRight : TextAnchor.UpperCenter;
            row.childControlWidth = row.childControlHeight = true;
            row.childForceExpandWidth = row.childForceExpandHeight = false;
            var fit = go.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _clockPill.SetParent(_topRow, false);

            Text Make(string name, out RectTransform pill, Sprite icon)
            {
                var t = new GameObject(name, typeof(RectTransform), typeof(Text)).GetComponent<Text>();
                t.transform.SetParent(_topRow, false);
                t.font = display != null ? display : clockText.font;
                t.fontSize = 24;
                t.supportRichText = true;
                t.color = HudKit.Cream;
                t.alignment = TextAnchor.MiddleCenter;
                t.raycastTarget = false;
                pill = HudKit.Pillify(t, HudKit.PillDark, new Vector2(18f, 8f));
                if (icon != null) HudKit.Icon(pill, icon, HudKit.Cream, 24f);
                return t;
            }
            _phaseText = Make("Phase", out _phasePill, null);
            _phaseDot = HudKit.Icon(_phasePill, PubUi.Rounded, HudKit.Cream, 14f);
            _themeText = Make("Theme", out _themePill, UiArt.Get(a => a.hudPeople));
            _repText = Make("Reputation", out _repPill, UiArt.Get(a => a.hudStar));
            _ambienceText = Make("Ambience", out _ambiencePill, UiArt.Get(a => a.hudAmbience));
        }

        private static void SetPill(RectTransform pill, Text text, string value)
        {
            bool show = !string.IsNullOrEmpty(value);
            if (pill != null && pill.gameObject.activeSelf != show) pill.gameObject.SetActive(show);
            if (show && text != null && text.text != value) text.text = value;
        }

        private void UpdateClock()
        {
            if (clockText == null) return;
            var clock = DayClock.Instance;
            string text = "";
            if (_topRow != null)
            {
                bool live = clock != null && clock.IsSpawned;
                if (_topRow.gameObject.activeSelf != live) _topRow.gameObject.SetActive(live);
                if (!live) return;
                string day = Loc.F("<color={0}>{1} · Day {2}</color>", HudKit.DimHex, Staff.StaffNames.Weekdays[Staff.StaffNames.WeekdayOf(clock.Day)], clock.Day);
                text = clock.Phase == PubPhase.Closed ? day : $"{day}   <size=28>{clock.ClockText}</size>";
                if (text != _lastClock) { _lastClock = text; clockText.text = text; }
                (string label, Color colour) phase = clock.Phase switch
                {
                    PubPhase.Closed => (Loc.T("CLOSED"), new Color(0.93f, 0.36f, 0.32f)),
                    PubPhase.Open => (Loc.T("OPEN"), new Color(0.45f, 0.88f, 0.5f)),
                    PubPhase.LastOrders => (Loc.T("LAST ORDERS"), new Color(1f, 0.72f, 0.28f)),
                    _ => (Loc.T("CLOSING"), new Color(0.93f, 0.36f, 0.32f)),
                };
                SetPill(_phasePill, _phaseText, phase.label);
                if (_phaseText.color != phase.colour) _phaseText.color = phase.colour;
                if (_phaseDot != null && _phaseDot.color != phase.colour) _phaseDot.color = phase.colour;
                var tonight = EventSchedule.Instance != null ? EventSchedule.Instance.Tonight : ThemeNight.None;
                SetPill(_themePill, _themeText, tonight != ThemeNight.None ? $"<color={HudKit.GoldHex}>{ThemeNights.Name(tonight).ToUpperInvariant()}</color>" : null);
                SetPill(_repPill, _repText, PubLedger.Instance != null && PubLedger.Instance.IsSpawned ? PubLedger.Instance.Reputation.ToString("0.0") : null);
                SetPill(_ambiencePill, _ambienceText, Atmosphere.Instance != null && Atmosphere.Instance.IsSpawned
                    ? Loc.F("{0:0}<color={1}>/{2:0}</color>", Atmosphere.Instance.Ambience, HudKit.DimHex, Atmosphere.Max) : null);
                return;
            }
            if (clock != null && clock.IsSpawned)
            {
                // Chips: the day (dim), the time (big), whether you're open (coloured), tonight's theme, reputation, ambience.
                string phase = clock.Phase switch
                {
                    PubPhase.Closed => Loc.F("<color={0}>● CLOSED</color>  <size=18><color={1}>flip the sign by the door to open</color></size>", HudKit.DimHex, HudKit.DimHex),
                    PubPhase.Open => Loc.F("<color={0}>● OPEN</color>", HudKit.GreenHex),
                    PubPhase.LastOrders => Loc.F("<color={0}>● LAST ORDERS</color>", HudKit.AmberHex),
                    _ => Loc.F("<color={0}>● CLOSING</color>", HudKit.RedHex),
                };
                const string gap = "   <color=#6b5a48>|</color>   ";
                string day = Loc.F("<color={0}>{1} · Day {2}</color>", HudKit.DimHex, Staff.StaffNames.Weekdays[Staff.StaffNames.WeekdayOf(clock.Day)], clock.Day);
                text = clock.Phase == PubPhase.Closed ? $"{day}{gap}{phase}" : $"{day}{gap}<size=28>{clock.ClockText}</size>{gap}{phase}";
                if (EventSchedule.Instance != null && EventSchedule.Instance.Tonight != ThemeNight.None)
                    text += $"{gap}<color={HudKit.GoldHex}>{ThemeNights.Name(EventSchedule.Instance.Tonight).ToUpperInvariant()}</color>";
                if (PubLedger.Instance != null && PubLedger.Instance.IsSpawned)
                    text += $"{gap}<color={HudKit.GoldHex}>★</color> {PubLedger.Instance.Reputation:0.0}";
                if (Atmosphere.Instance != null && Atmosphere.Instance.IsSpawned)
                    text += Loc.F("{0}<color={1}>Ambience</color> {2:0}<color={3}>/{4:0}</color>", gap, HudKit.DimHex, Atmosphere.Instance.Ambience, HudKit.DimHex, Atmosphere.Max);
            }
            if (text != _lastClock)
            {
                _lastClock = text;
                clockText.text = text;
            }
            bool show = text.Length > 0;
            if (_clockPill != null && _clockPill.gameObject.activeSelf != show) _clockPill.gameObject.SetActive(show);
        }

        private void UpdateAnnouncement()
        {
            if (announcementText == null || _announcementUntil <= 0f) return;
            float remaining = _announcementUntil - Time.time;
            if (remaining <= 0f)
            {
                announcementText.text = "";
                _announcementUntil = 0f;
                if (_announceGroup != null) _announceGroup.alpha = 0f;
                return;
            }
            if (_announceGroup != null)
            {
                // Pops in with a little overshoot, fades out at the end.
                _announceGroup.alpha = Mathf.Clamp01(remaining * 2f) * Mathf.Clamp01((Time.unscaledTime - _announceAt) / 0.12f);
                float s = Mathf.LerpUnclamped(0.85f, 1f, HudKit.Pop((Time.unscaledTime - _announceAt) / 0.35f));
                _announcePill.localScale = new Vector3(s, s, 1f);
            }
            else
            {
                var c = announcementText.color;
                announcementText.color = new Color(c.r, c.g, c.b, Mathf.Clamp01(remaining * 2f));
            }
        }

        private void UpdateReport()
        {
            if (reportPanel == null || !reportPanel.activeSelf) return;
            var keyboard = Keyboard.current;
            bool dismissed = keyboard != null && (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame);
            if (dismissed || Time.time >= _reportUntil) reportPanel.SetActive(false);
            if (_reportGroup != null)
            {
                float t = (Time.unscaledTime - _reportAt) / 0.4f;
                _reportGroup.alpha = Mathf.Clamp01(t * 1.5f);
                float s = Mathf.LerpUnclamped(0.92f, 1f, HudKit.Pop(t));
                reportPanel.transform.localScale = new Vector3(s, s, 1f);
            }
        }

        private void OnDayReport(string report)
        {
            if (reportPanel == null || reportText == null) return;
            reportText.text = report;
            LayOutReport(report);
            reportPanel.SetActive(true);
            _reportUntil = Time.time + reportSeconds;
            _reportAt = Time.unscaledTime;
            Audio.Sfx.Ui(Audio.Sfx.Open, 0.7f);
        }

        // ---------------------------------------------------------------- the lower-third line (minor news)

        private Text _smallText;
        private RectTransform _smallPill;
        private CanvasGroup _smallGroup;
        private float _smallUntil, _smallAt;

        private void OnSmallAnnouncement(string text, float seconds)
        {
            if (_smallText == null)
            {
                if (announcementText == null) return;
                var t = new GameObject("SmallAnnouncement", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
                var rt = t.rectTransform;
                rt.SetParent(_announcePill != null ? _announcePill.parent : announcementText.transform.parent, false);
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0f);
                rt.anchoredPosition = new Vector2(0f, 190f);
                t.font = announcementText.font;
                t.fontSize = 24;
                t.color = HudKit.Cream;
                t.alignment = TextAnchor.MiddleCenter;
                t.supportRichText = true;
                t.raycastTarget = false;
                _smallPill = HudKit.Pillify(t, HudKit.PillDark, new Vector2(20f, 8f));
                _smallGroup = _smallPill.gameObject.AddComponent<CanvasGroup>();
                _smallGroup.blocksRaycasts = false;
                _smallText = t;
            }
            _smallText.text = text;
            _smallUntil = Time.time + seconds;
            _smallAt = Time.unscaledTime;
        }

        private void UpdateSmallAnnouncement()
        {
            if (_smallGroup == null) return;
            float remaining = _smallUntil - Time.time;
            _smallGroup.alpha = remaining <= 0f ? 0f : Mathf.Clamp01(remaining * 2.5f) * Mathf.Clamp01((Time.unscaledTime - _smallAt) / 0.12f);
        }

        private void OnAnnouncement(string text, float seconds)
        {
            if (announcementText == null) return;
            announcementText.text = text;
            _announcementUntil = Time.time + seconds;
            _announceAt = Time.unscaledTime;
            if (_announceGroup != null) { var c = announcementText.color; announcementText.color = new Color(c.r, c.g, c.b, 1f); }
        }

        private Font _reportBody, _reportDisplay;
        private RectTransform _reportRows;

        /// <summary>
        /// The report as rows: "Label\tvalue" lines line up in two columns (the server used to pad with spaces, which
        /// can't line up in a proportional font), the first line is the heading, the last the footer. The card grows to fit.
        /// </summary>
        private void LayOutReport(string report)
        {
            const float width = 620f, labelWidth = 200f;
            if (_reportRows == null)
            {
                var go = new GameObject("Rows", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
                _reportRows = (RectTransform)go.transform;
                _reportRows.SetParent(reportPanel.transform, false);
                _reportRows.anchorMin = _reportRows.anchorMax = _reportRows.pivot = new Vector2(0.5f, 0.5f);
                _reportRows.sizeDelta = new Vector2(width, 0f);
                var v = go.GetComponent<VerticalLayoutGroup>();
                v.spacing = 3f;
                v.childControlWidth = v.childControlHeight = true;
                v.childForceExpandWidth = true;
                v.childForceExpandHeight = false;
                go.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            }
            reportText.gameObject.SetActive(false);
            for (int i = _reportRows.childCount - 1; i >= 0; i--) Destroy(_reportRows.GetChild(i).gameObject);

            Text Line(Transform parent, string text, int size, TextAnchor align, Font font = null)
            {
                var t = PubUi.Label(parent, text, Vector2.zero, new Vector2(width, 24f), size, HudKit.Cream, align);
                t.font = font != null ? font : _reportBody != null ? _reportBody : reportText.font;
                t.supportRichText = true;
                t.horizontalOverflow = HorizontalWrapMode.Wrap;
                t.verticalOverflow = VerticalWrapMode.Overflow;
                t.lineSpacing = 1.05f;
                return t;
            }

            Text heading = null;
            var lines = report.Replace("\r", "").Split('\n');
            int last = lines.Length - 1;
            while (last > 0 && lines[last].Trim().Length == 0) last--;
            for (int i = 0; i <= last; i++)
            {
                string line = lines[i];
                if (line.Trim().Length == 0)
                {
                    var gap = new GameObject("Gap", typeof(RectTransform), typeof(LayoutElement));
                    gap.transform.SetParent(_reportRows, false);
                    gap.GetComponent<LayoutElement>().preferredHeight = 12f;
                    continue;
                }
                if (i == 0)
                {
                    // "DAY n REPORT" in the display font, without the server's size tag.
                    var head = Line(_reportRows, System.Text.RegularExpressions.Regex.Replace(line, "</?size[^>]*>", ""), 40, TextAnchor.MiddleCenter, _reportDisplay);
                    head.color = HudKit.Cream;
                    heading = head;
                    continue;
                }
                if (i == last && lines.Length > 2)
                {
                    var foot = Line(_reportRows, System.Text.RegularExpressions.Regex.Replace(line, "</?size[^>]*>", ""), 17, TextAnchor.MiddleCenter);
                    foot.color = new Color(1f, 0.92f, 0.8f, 0.55f);
                    continue;
                }
                int tab = line.IndexOf('\t');
                if (tab < 0) { Line(_reportRows, line, 20, TextAnchor.MiddleLeft); continue; }

                // Tags opened before the label (a colour, bold) wrap both halves.
                var open = System.Text.RegularExpressions.Regex.Match(line, "^(<[^/>][^>]*>)*").Value;
                string close = "";
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(open, "<(\\w+)"))
                    close = $"</{m.Groups[1].Value}>" + close;
                string label = line.Substring(open.Length, tab - open.Length);
                string value = line.Substring(tab + 1);
                if (close.Length > 0 && value.EndsWith(close)) value = value.Substring(0, value.Length - close.Length);

                var row = new GameObject("Row", typeof(RectTransform), typeof(HorizontalLayoutGroup));
                row.transform.SetParent(_reportRows, false);
                var h = row.GetComponent<HorizontalLayoutGroup>();
                h.spacing = 12f;
                h.childControlWidth = h.childControlHeight = true;
                h.childForceExpandWidth = false;
                h.childForceExpandHeight = false;
                var l = Line(row.transform, open + label + close, 20, TextAnchor.UpperLeft);
                l.color = new Color(1f, 0.9f, 0.76f, 0.75f);
                var le = l.gameObject.AddComponent<LayoutElement>();
                le.preferredWidth = le.minWidth = labelWidth;
                var r = Line(row.transform, open + value + close, 20, TextAnchor.UpperLeft);
                r.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(_reportRows);
            if (heading != null)
            {
                // The heading on the brass plaque: a little extra height so it isn't crowded by the first row.
                heading.gameObject.AddComponent<LayoutElement>().minHeight = 74f;
                LayoutRebuilder.ForceRebuildLayoutImmediate(_reportRows);
                HudKit.Ribbon(heading);
            }
            float inset = HudKit.FrameSprite != null ? HudKit.FrameInset : 30f;
            float h2 = Mathf.Min(_reportRows.rect.height, 900f);
            ((RectTransform)reportPanel.transform).sizeDelta = new Vector2(width + inset * 2f, h2 + inset * 2f);
        }

        /// <summary>Is the end-of-day report up (the guide waits for it before showing what's new)?</summary>
        public static bool ReportShowing => _instance != null && _instance.reportPanel != null && _instance.reportPanel.activeSelf;

        /// <summary>A centre-screen message just for this player.</summary>
        public static void ShowLocalMessage(string text, float seconds)
        {
            if (_instance != null) _instance.OnAnnouncement(text, seconds);
        }

        public static void SetPrompt(string text)
        {
            if (_instance == null || _instance.promptText == null) return;
            bool show = !string.IsNullOrEmpty(text);
            if (_instance._lastPrompt != text)
            {
                _instance._lastPrompt = text;
                // With the key-cap art, keys become little caps in a row ([E] Pour → [E-cap] Pour); else gold text.
                if (UiArt.Get(a => a.keyCap) != null && _instance._promptPill != null) _instance.BuildPromptRow(text);
                else _instance.promptText.text = HudKit.KeyCaps(text) ?? string.Empty;
            }
            if (_instance._promptPill != null)
            {
                if (_instance._promptPill.gameObject.activeSelf != show) _instance._promptPill.gameObject.SetActive(show);
            }
            else _instance.promptText.enabled = show;
            _instance._targeting = show;
            if (_instance.crosshair != null)
            {
                var ring = UiArt.Get(a => a.crosshairUse);
                if (ring != null && _instance.crosshair is Image cross)
                {
                    // The art's dot, and its gold ring when you're on something usable (no extra tint or swell).
                    cross.sprite = show ? ring : UiArt.Current.crosshair;
                    cross.color = show ? Color.white : new Color(1f, 1f, 1f, 0.8f);
                }
                else _instance.crosshair.color = show ? HudKit.Gold : new Color(1f, 1f, 1f, 0.75f);
            }
        }

        private string _lastPrompt;
        private readonly System.Collections.Generic.List<GameObject> _promptBits = new();

        /// <summary>The prompt as a row of words and key caps inside the prompt pill.</summary>
        private void BuildPromptRow(string text)
        {
            foreach (var bit in _promptBits) if (bit != null) Destroy(bit);
            _promptBits.Clear();
            promptText.text = "";
            promptText.gameObject.SetActive(false);
            if (string.IsNullOrEmpty(text)) return;
            int i = 0;
            while (i < text.Length)
            {
                int open = text.IndexOf('[', i);
                int close = open >= 0 ? text.IndexOf(']', open + 1) : -1;
                if (open < 0 || close < 0 || close - open > 14)
                {
                    AddWords(text.Substring(i));
                    break;
                }
                if (open > i) AddWords(text.Substring(i, open - i));
                AddKey(text.Substring(open + 1, close - open - 1));
                i = close + 1;
            }
        }

        private void AddWords(string words)
        {
            words = words.Trim();
            if (words.Length == 0) return;
            var label = PubUi.Label(_promptPill, words, Vector2.zero, new Vector2(10f, 30f), promptText.fontSize, HudKit.Cream);
            label.font = promptText.font;
            label.supportRichText = true;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            HudKit.Soften(label);
            _promptBits.Add(label.gameObject);
        }

        private void AddKey(string key)
        {
            var go = new GameObject("Key_" + key, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(_promptPill, false);
            var img = go.GetComponent<Image>();
            img.sprite = UiArt.Current.keyCap;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 2.4f; // 28 px borders on a ~36 px cap
            img.raycastTarget = false;
            var le = go.AddComponent<LayoutElement>();
            le.preferredHeight = 36f;
            le.preferredWidth = Mathf.Max(36f, 14f * key.Length + 18f);
            var letter = PubUi.Label(go.transform, key, new Vector2(0f, 2f), new Vector2(le.preferredWidth, 32f), key.Length > 2 ? 15 : 20,
                                     new Color(0.17f, 0.11f, 0.07f), TextAnchor.MiddleCenter, FontStyle.Bold);
            letter.font = promptText.font;
            _promptBits.Add(go);
        }

        private void OnBalanceChanged(int pence)
        {
            if (moneyText == null) return;
            _targetPence = pence;
            if (!_moneyKnown) { _moneyKnown = true; _shownPence = pence; moneyText.text = Money.Format(pence); }
        }

        private void OnMoneyReceived(int pence, Vector3 where)
        {
            if (moneyGainText == null) return;
            moneyGainText.text = pence >= 0 ? $"+{Money.Format(pence)}" : Money.Format(pence);
            moneyGainText.color = pence >= 0 ? new Color(1f, 0.9f, 0.4f) : new Color(1f, 0.45f, 0.4f);
            _gainVisibleUntil = Time.time + 2f;
            if (pence > 0) _moneyPunchAt = Time.unscaledTime;
        }
    }
}
