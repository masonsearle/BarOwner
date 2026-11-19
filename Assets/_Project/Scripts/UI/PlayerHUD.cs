using BarOwner.Bar;
using BarOwner.Day;
using BarOwner.Decor;
using BarOwner.Events;
using BarOwner.Economy;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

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
        [SerializeField, Tooltip("Debug: +0.5 reputation (editor / development builds only). F10 does the same.")] private Button debugReputationButton;

        private float _gainVisibleUntil;
        private float _announcementUntil;
        private float _reportUntil;
        private string _lastClock;

        private void Awake()
        {
            _instance = this;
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
            PubLedger.DayReport += OnDayReport;
            if (BarTill.Instance != null && BarTill.Instance.IsSpawned) OnBalanceChanged(BarTill.Instance.Pence);
        }

        private void OnDisable()
        {
            BarTill.BalanceChanged -= OnBalanceChanged;
            BarTill.MoneyReceived -= OnMoneyReceived;
            DayClock.Announcement -= OnAnnouncement;
            PubLedger.DayReport -= OnDayReport;
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        private void Update()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (debugMoneyButton != null)
            {
                bool inGame = Player.PlayerMotor.LocalPlayer != null;
                if (debugMoneyButton.gameObject.activeSelf != inGame) debugMoneyButton.gameObject.SetActive(inGame);
                if (inGame && Keyboard.current != null && Keyboard.current.f9Key.wasPressedThisFrame) AddDebugMoney();
            }
            if (debugReputationButton != null)
            {
                bool inGame = Player.PlayerMotor.LocalPlayer != null;
                if (debugReputationButton.gameObject.activeSelf != inGame) debugReputationButton.gameObject.SetActive(inGame);
                if (inGame && Keyboard.current != null && Keyboard.current.f10Key.wasPressedThisFrame) AddDebugReputation();
            }
#endif
            UpdateClock();
            UpdateAnnouncement();
            UpdateReport();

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
        }

        private void UpdateClock()
        {
            if (clockText == null) return;
            var clock = DayClock.Instance;
            string text = "";
            if (clock != null && clock.IsSpawned)
            {
                string phase = clock.Phase switch
                {
                    PubPhase.Closed => "CLOSED · flip the sign by the door to open",
                    PubPhase.Open => "OPEN",
                    PubPhase.LastOrders => "LAST ORDERS",
                    _ => "CLOSING",
                };
                string day = $"{Staff.StaffNames.Weekdays[Staff.StaffNames.WeekdayOf(clock.Day)]} · Day {clock.Day}";
                text = clock.Phase == PubPhase.Closed ? $"{day}  ·  {phase}" : $"{day}  ·  {clock.ClockText}  ·  {phase}";
                if (EventSchedule.Instance != null && EventSchedule.Instance.Tonight != ThemeNight.None)
                    text += $"  ·  {ThemeNights.Name(EventSchedule.Instance.Tonight).ToUpperInvariant()}";
                if (PubLedger.Instance != null && PubLedger.Instance.IsSpawned)
                    text += $"  ·  Reputation {PubLedger.Instance.Reputation:0.0}/5";
                if (Atmosphere.Instance != null && Atmosphere.Instance.IsSpawned)
                    text += $"  ·  Ambience {Atmosphere.Instance.Ambience:0}/{Atmosphere.Max:0}";
            }
            if (text != _lastClock)
            {
                _lastClock = text;
                clockText.text = text;
            }
        }

        private void UpdateAnnouncement()
        {
            if (announcementText == null || _announcementUntil <= 0f) return;
            float remaining = _announcementUntil - Time.time;
            if (remaining <= 0f)
            {
                announcementText.text = "";
                _announcementUntil = 0f;
                return;
            }
            var c = announcementText.color;
            announcementText.color = new Color(c.r, c.g, c.b, Mathf.Clamp01(remaining * 2f));
        }

        private void UpdateReport()
        {
            if (reportPanel == null || !reportPanel.activeSelf) return;
            var keyboard = Keyboard.current;
            bool dismissed = keyboard != null && (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame);
            if (dismissed || Time.time >= _reportUntil) reportPanel.SetActive(false);
        }

        private void OnDayReport(string report)
        {
            if (reportPanel == null || reportText == null) return;
            reportText.text = report;
            reportPanel.SetActive(true);
            _reportUntil = Time.time + reportSeconds;
        }

        private void OnAnnouncement(string text, float seconds)
        {
            if (announcementText == null) return;
            announcementText.text = text;
            _announcementUntil = Time.time + seconds;
        }

        /// <summary>A centre-screen message just for this player.</summary>
        public static void ShowLocalMessage(string text, float seconds)
        {
            if (_instance != null) _instance.OnAnnouncement(text, seconds);
        }

        public static void SetPrompt(string text)
        {
            if (_instance == null || _instance.promptText == null) return;
            bool show = !string.IsNullOrEmpty(text);
            if (_instance.promptText.text != text) _instance.promptText.text = text ?? string.Empty;
            _instance.promptText.enabled = show;
            if (_instance.crosshair != null)
                _instance.crosshair.color = show ? new Color(1f, 0.85f, 0.4f, 1f) : new Color(1f, 1f, 1f, 0.7f);
        }

        private void OnBalanceChanged(int pence)
        {
            if (moneyText != null) moneyText.text = Money.Format(pence);
        }

        private void OnMoneyReceived(int pence, Vector3 where)
        {
            if (moneyGainText == null) return;
            moneyGainText.text = pence >= 0 ? $"+{Money.Format(pence)}" : Money.Format(pence);
            moneyGainText.color = pence >= 0 ? new Color(1f, 0.9f, 0.4f) : new Color(1f, 0.45f, 0.4f);
            _gainVisibleUntil = Time.time + 2f;
        }
    }
}
