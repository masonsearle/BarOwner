using System;
using System.Text;
using BarOwner.Bar;
using BarOwner.Day;
using BarOwner.Economy;
using BarOwner.Events;
using BarOwner.Player;
using BarOwner.Staff;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.UI
{
    /// <summary>
    /// The office laptop (an upgrade from the builders' board): "PubOS", a little desktop to run the pub from.
    /// A menu bar along the top (clock, till), a dock of apps down the left, and the open app in a window:
    /// Staff & rota, pintr (the swipe-to-hire app, same as on the phone), Messages (staff texts, same as the
    /// phone), Prices, Orders (kegs, glasses, food), Theme nights, Accounts and Reviews.
    /// Every button sends the same server requests as the physical boards, so it's co-op safe.
    /// The scene builder makes the frame (tabs, content area, templates); the restyle and pages are built here.
    /// Also makes the phone (PhoneScreen) on the same canvas.
    /// </summary>
    public class LaptopScreen : MonoBehaviour
    {
        private enum Tab { Staff, Prices, Orders, Events, Accounts, Reviews, Hire, Messages, Upgrades }

        /// <summary>Dock order (top to bottom).</summary>
        private static readonly Tab[] DockOrder = { Tab.Staff, Tab.Hire, Tab.Messages, Tab.Prices, Tab.Orders, Tab.Events, Tab.Upgrades, Tab.Accounts, Tab.Reviews };

        /// <summary>What an app needs unlocked first (the first week), or null if it's always there.</summary>
        private static Feature? Needs(Tab t) => t switch
        {
            Tab.Staff or Tab.Hire or Tab.Messages => Feature.Staff,
            Tab.Events => Feature.QuizNight,
            Tab.Upgrades => Feature.Upgrades,
            _ => null,
        };

        private static bool Locked(Tab t) => Needs(t) is { } f && !Progression.Has(f);

        private static LaptopScreen _instance;

        [SerializeField] private GameObject root;
        [SerializeField] private RectTransform content;
        [SerializeField] private Text title;
        [SerializeField] private Button[] tabButtons; // same order as Tab
        [SerializeField] private Button closeButton;
        [SerializeField] private Button buttonTemplate;
        [SerializeField] private Text textTemplate;
        [SerializeField, Tooltip("Phone/laptop UI art (Art/UI/UiArt.asset, filled by the scene builder). Optional.")] private UiArt uiArt;

        private static readonly Color TabOn = new(0.95f, 0.78f, 0.45f);
        private static readonly Color TabOff = new(0.45f, 0.4f, 0.35f);
        private static readonly Color DayOn = new(0.3f, 0.8f, 0.35f);
        private static readonly Color DayOff = new(0.3f, 0.28f, 0.26f);
        private static readonly Color DayOnButWantsOff = new(0.95f, 0.6f, 0.2f);
        private static readonly Color DayOffAsWanted = new(0.25f, 0.32f, 0.6f);
        private static readonly Color Danger = new(0.9f, 0.45f, 0.4f);

        private Tab _tab = Tab.Staff;
        private string _signature;
        private float _nextCheck;
        private readonly System.Collections.Generic.List<Button> _tabs = new();
        private RectTransform _hireHost, _messagesHost;
        private Text _barClock, _barTill, _messagesBadge;

        public static bool IsOpen => _instance != null && _instance.root.activeSelf;

        private void Awake()
        {
            _instance = this;
            root.SetActive(false);
            buttonTemplate.gameObject.SetActive(false);
            textTemplate.gameObject.SetActive(false);
            _tabs.AddRange(tabButtons);
            _tabs.Add(CloneTab(Loc.T("pintr (hiring)")));
            _tabs.Add(CloneTab(Loc.T("Messages")));
            _tabs.Add(CloneTab("Upgrades"));
            for (int i = 0; i < _tabs.Count; i++)
            {
                var tab = (Tab)i;
                _tabs[i].onClick.AddListener(() => { _tab = tab; _signature = null; });
            }
            closeButton.onClick.AddListener(Close);

            // The UI art (fonts, icons, frames, wallpapers, sounds) if it's in: everything else falls back to plain.
            UiArt.Current = uiArt;
            PubUi.Font = uiArt != null && uiArt.body != null ? uiArt.body : textTemplate.font;
            foreach (var t in GetComponentsInChildren<Text>(true))
                if (t.transform.IsChildOf(content.parent)) t.font = PubUi.Font;
            textTemplate.font = PubUi.Font;
            title.font = UiArt.Display;
            var pricesLabel = _tabs[(int)Tab.Prices].GetComponentInChildren<Text>();
            if (pricesLabel != null) pricesLabel.text = Loc.T("Drinks & prices");
            Restyle();
            // After the restyle: it lays the menu bar, dock and window out around content.parent (the screen) and
            // sets the content's final margins, which the scrolling viewport then takes over.
            MakeScrollable();
            PhoneScreen.Create(transform, PubUi.Font);
        }

        private Button CloneTab(string label)
        {
            var b = Instantiate(buttonTemplate, buttonTemplate.transform.parent);
            b.gameObject.SetActive(true);
            b.GetComponentInChildren<Text>().text = label;
            b.onClick.RemoveAllListeners();
            return b;
        }

        /// <summary>
        /// Turn the builder's plain frame into PubOS: wallpaper, a menu bar, the dock of apps down the left and a
        /// window behind the page. Done at runtime so old scenes get it too.
        /// </summary>
        private void Restyle()
        {
            var screen = (RectTransform)content.parent;
            var wallpaper = screen.GetComponent<Image>();
            if (wallpaper != null)
            {
                if (uiArt != null && uiArt.laptopWallpaper != null)
                {
                    wallpaper.sprite = uiArt.laptopWallpaper;
                    wallpaper.type = Image.Type.Simple;
                    wallpaper.color = Color.white;
                }
                else wallpaper.color = PubUi.Hex("#1b2a41");
            }
            // The laptop's own frame (bezel, stickers, coffee ring) over the edge of the screen.
            if (uiArt != null && uiArt.laptopFrame != null)
            {
                var frame = PubUi.Img(screen.parent, "LaptopFrame", screen.anchoredPosition, screen.rect.size * new Vector2(3080f / 2960f, 1800f / 1680f), Color.white, uiArt.laptopFrame);
                frame.rectTransform.anchorMin = screen.anchorMin;
                frame.rectTransform.anchorMax = screen.anchorMax;
                frame.rectTransform.anchoredPosition = screen.anchoredPosition;
                frame.transform.SetSiblingIndex(screen.GetSiblingIndex() + 1);
            }

            // Window behind the page (under everything else on the screen).
            var window = PubUi.Fill("Window", screen, 238f, 14f, 18f, 58f);
            var windowImg = window.gameObject.AddComponent<Image>();
            windowImg.sprite = PubUi.Rounded;
            windowImg.type = Image.Type.Sliced;
            windowImg.color = new Color(0.06f, 0.08f, 0.11f, 0.96f);
            windowImg.raycastTarget = false;
            window.SetAsFirstSibling();
            var titleBar = PubUi.Box("TitleBar", window, new Vector2(0f, -26f), new Vector2(0f, 52f), new Vector2(0.5f, 1f));
            titleBar.anchorMin = new Vector2(0f, 1f);
            titleBar.anchorMax = new Vector2(1f, 1f);
            titleBar.sizeDelta = new Vector2(0f, 52f);
            var tb = titleBar.gameObject.AddComponent<Image>();
            tb.color = new Color(1f, 1f, 1f, 0.05f);
            tb.raycastTarget = false;

            // Dock.
            var dock = PubUi.Img(screen, "Dock", new Vector2(118f, -446f), new Vector2(212f, 772f), new Color(1f, 1f, 1f, 0.06f), PubUi.Rounded, new Vector2(0f, 1f));
            dock.transform.SetAsFirstSibling();
            for (int k = 0; k < DockOrder.Length; k++)
            {
                var rt = (RectTransform)_tabs[(int)DockOrder[k]].transform;
                rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.anchoredPosition = new Vector2(118f, -100f - k * 64f);
                rt.sizeDelta = new Vector2(192f, 54f);
                var t = rt.GetComponentInChildren<Text>();
                t.alignment = TextAnchor.MiddleLeft;
                t.rectTransform.offsetMin = new Vector2(46f, 0f);
                var iconArt = DockIcon(DockOrder[k]);
                if (iconArt != null)
                    PubUi.Img(rt, "Icon", new Vector2(24f, 0f), new Vector2(36f, 36f), Color.white, iconArt, new Vector2(0f, 0.5f));
                else
                {
                    var icon = PubUi.Img(rt, "Icon", new Vector2(24f, 0f), new Vector2(30f, 30f), DockColour(DockOrder[k]), PubUi.RoundedSmall, new Vector2(0f, 0.5f));
                    PubUi.Label(icon.transform, DockLetter(DockOrder[k]), Vector2.zero, new Vector2(30f, 30f), 16, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
                }
                rt.gameObject.AddComponent<PressScale>();
                if (DockOrder[k] == Tab.Messages)
                {
                    var dot = PubUi.Img(rt, "Badge", new Vector2(-16f, 14f), new Vector2(24f, 24f), PubUi.Hex("#ff3b30"), PubUi.Circle, new Vector2(1f, 0.5f));
                    _messagesBadge = PubUi.Label(dot.transform, "", Vector2.zero, new Vector2(24f, 24f), 13, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
                }
            }

            // Menu bar: name, clock and till.
            var bar = PubUi.Img(screen, "MenuBar", new Vector2(0f, -22f), new Vector2(0f, 44f), new Color(0f, 0f, 0f, 0.45f), null, new Vector2(0.5f, 1f));
            bar.rectTransform.anchorMin = new Vector2(0f, 1f);
            bar.rectTransform.anchorMax = new Vector2(1f, 1f);
            bar.rectTransform.sizeDelta = new Vector2(0f, 44f);
            bar.transform.SetAsFirstSibling();
            PubUi.Label(bar.transform, Loc.T("<b>PubOS</b>  <size=15>the landlord's laptop</size>"), new Vector2(150f, 0f), new Vector2(280f, 40f), 20, Color.white, TextAnchor.MiddleLeft, anchor: new Vector2(0f, 0.5f));
            _barTill = PubUi.Label(bar.transform, "", new Vector2(-480f, 0f), new Vector2(260f, 40f), 18, PubUi.Hex("#ffd166"), TextAnchor.MiddleRight, FontStyle.Bold, new Vector2(1f, 0.5f));
            _barClock = PubUi.Label(bar.transform, "", new Vector2(-300f, 0f), new Vector2(120f, 40f), 18, Color.white, TextAnchor.MiddleRight, FontStyle.Bold, new Vector2(1f, 0.5f));

            var close = (RectTransform)closeButton.transform;
            close.anchorMin = close.anchorMax = new Vector2(1f, 1f);
            close.anchoredPosition = new Vector2(-112f, -22f);
            close.sizeDelta = new Vector2(196f, 34f);
            close.GetComponentInChildren<Text>().text = Loc.T("Close  [Tab]");

            // Title in the window's title bar; the page underneath.
            var titleRt = title.rectTransform;
            titleRt.anchorMin = titleRt.anchorMax = new Vector2(0.5f, 1f);
            titleRt.anchoredPosition = new Vector2(124f, -84f);
            titleRt.sizeDelta = new Vector2(1180f, 48f);
            title.fontSize = 28;
            content.offsetMin = new Vector2(256f, 24f);
            content.offsetMax = new Vector2(-34f, -122f);

            // The two apps shared with the phone live in their own hosts over the page area.
            _hireHost = PubUi.Box("PintrHost", screen, new Vector2(124f, -40f), new Vector2(1180f, 690f));
            PubUi.Label(_hireHost, Loc.T("<b>How hiring works</b>\n\nSwipe right (or press →) to hire, left (←) to pass.\n\nNew people apply every morning. Filter by job along the top of the app; if nobody's after the job you need, post a job ad.\n\nThey start on the days they don't mind working: change their rota on the card that pops up, or on Staff & rota."),
                new Vector2(-400f, 60f), new Vector2(330f, 420f), 18, new Color(0.85f, 0.86f, 0.9f), TextAnchor.UpperLeft);
            var hire = HireApp.Create(_hireHost, 0.98f, arrowKeys: true);
            ((RectTransform)hire.transform).anchoredPosition = new Vector2(80f, 0f);
            _messagesHost = PubUi.Box("MessagesHost", screen, new Vector2(124f, -40f), new Vector2(1180f, 690f));
            PubUi.Label(_messagesHost, Loc.T("<b>The pub phone</b>\n\nYour staff text here when they're running late, off sick, after a day off or wanting a pay rise. The same texts are on your phone (P).\n\nIf someone can't come in, \"Find someone to cover\" texts round whoever's free today."),
                new Vector2(-400f, 60f), new Vector2(330f, 420f), 18, new Color(0.85f, 0.86f, 0.9f), TextAnchor.UpperLeft);
            var messages = MessagesApp.Create(_messagesHost, 1f);
            ((RectTransform)messages.transform).anchoredPosition = new Vector2(80f, 0f);
            _hireHost.gameObject.SetActive(false);
            _messagesHost.gameObject.SetActive(false);
        }

        private static Color DockColour(Tab t) => t switch
        {
            Tab.Staff => PubUi.Hex("#5e60ce"), Tab.Hire => PubUi.Hex("#ff5a5f"), Tab.Messages => PubUi.Hex("#34c759"),
            Tab.Prices => PubUi.Hex("#f4a259"), Tab.Orders => PubUi.Hex("#8d6cab"), Tab.Events => PubUi.Hex("#e76f51"),
            Tab.Accounts => PubUi.Hex("#2a9d8f"), Tab.Upgrades => PubUi.Hex("#3a86ff"), _ => PubUi.Hex("#ffd166"),
        };

        private Sprite DockIcon(Tab t)
        {
            if (uiArt == null) return null;
            return t switch
            {
                Tab.Staff => uiArt.iconStaff, Tab.Hire => uiArt.iconPintr, Tab.Messages => uiArt.iconMessages, Tab.Prices => uiArt.iconPrices,
                Tab.Orders => uiArt.iconOrders, Tab.Events => uiArt.iconThemeNights, Tab.Accounts => uiArt.iconAccounts,
                Tab.Upgrades => null, _ => uiArt.iconReviews,
            };
        }

        private static string DockLetter(Tab t) => t switch
        {
            Tab.Staff => "S", Tab.Hire => "p", Tab.Messages => "M", Tab.Prices => "£", Tab.Orders => "O",
            Tab.Events => "T", Tab.Accounts => "A", Tab.Upgrades => "U", _ => "R",
        };

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        public static void Open()
        {
            if (_instance == null) return;
            _instance.root.SetActive(true);
            Audio.Sfx.Ui(Audio.Sfx.Open, 0.7f);
            _instance._signature = null;
            DayClock.Instance?.RequestReachRpc(Milestone.LaptopOpened);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        public static void Close()
        {
            if (_instance == null || !_instance.root.activeSelf) return;
            _instance.root.SetActive(false);
            Audio.Sfx.Ui(Audio.Sfx.Close, 0.6f);
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private void Update()
        {
            if (!root.activeSelf) return;
            var kb = Keyboard.current;
            if (kb != null && kb.tabKey.wasPressedThisFrame && !Typing()) { Close(); return; }
            if (PlayerMotor.LocalPlayer == null) { Close(); return; }

            if (Time.unscaledTime < _nextCheck) return;
            _nextCheck = Time.unscaledTime + 0.25f;
            UpdateBar();
            string signature = Signature();
            if (signature == _signature) return;
            _signature = signature;
            Rebuild();
        }

        // ---------------------------------------------------------------- change detection

        /// <summary>A cheap fingerprint of everything the current page shows: rebuild only when it changes.</summary>
        private string Signature()
        {
            var sb = new StringBuilder();
            sb.Append((int)_tab).Append('|').Append(Progression.Day).Append(Progression.EverythingUnlocked).Append('|');
            // (The till's in the menu bar, updated on its own: a page doesn't rebuild every time someone pays.)
            switch (_tab)
            {
                case Tab.Staff:
                    var m = StaffManager.Instance;
                    if (m == null) break;
                    sb.Append(StaffManager.MaxStaff).Append('|');
                    foreach (var s in m.Hired) sb.Append(s.Id).Append(s.Rota).Append(s.Morale).Append(s.Xp).Append(s.WagePence).Append(s.WantsPence).Append(s.SickDays).Append('b').Append(s.BarPin).Append(',');
                    sb.Append(BarOwner.Bar.BarGroups.Count).Append('|');
                    sb.Append('|');
                    foreach (var a in m.Applicants) sb.Append(a.Id).Append(',');
                    sb.Append('|').Append(MessagesApp.Unread());
                    break;
                case Tab.Prices:
                    var ledger = PubLedger.Instance;
                    if (ledger != null)
                        foreach (var r in ledger.DrinkList) sb.Append(r.Id).Append(r.Name.ToString()).Append(r.PricePence).Append(r.Retired ? 'r' : '-').Append(',');
                    foreach (var socket in KegSocket.All)
                        if (socket != null) sb.Append((int)socket.Drink).Append(socket.IsConnected ? 'c' : '-').Append(Mathf.FloorToInt(socket.Pints)).Append(';');
                    sb.Append('|').Append((int)_renaming).Append(_editStyle).Append(_editAbv).Append(_editServe).Append(Progression.Has(Feature.MoreDrinks))
                        .Append('m').Append(_editSpirit).Append(_editShots).Append(_editMixer).Append((int)_editGarnish);
                    if (ledger != null) sb.Append('|').Append(ledger.TotalBottles);
                    if (Kitchen.Kitchen.Instance != null) foreach (var d in Kitchen.Dishes.All) sb.Append(',').Append(Kitchen.Kitchen.Instance.Price(d));
                    break;
                case Tab.Orders:
                    if (KegSupplier.Instance != null) sb.Append(KegSupplier.Instance.PendingDeliveries).Append('|');
                    if (PubLedger.Instance != null) foreach (var r in PubLedger.Instance.DrinkList) sb.Append(r.Id).Append(r.Name.ToString()).Append(r.Retired ? 'r' : '-').Append(Drinks.BottlesOf(r.Type));
                    foreach (var k in Spirits.Kinds) sb.Append('s').Append(Drinks.ShotsOf(k));
                    sb.Append(SpiritsBar.Count);
                    sb.Append('|').Append(BarFridge.All.Count);
                    var sink = GlassSink.Instance;
                    if (sink != null) sb.Append(sink.Owned).Append(sink.Clean).Append(sink.Dirty);
                    var kitchenSig = Kitchen.Kitchen.Instance;
                    if (kitchenSig != null)
                    {
                        sb.Append('|').Append(kitchenSig.PendingDeliveries);
                        foreach (var d in Kitchen.Dishes.All) sb.Append(',').Append(kitchenSig.Stock(d));
                    }
                    break;
                case Tab.Events:
                    if (EventSchedule.Instance != null) sb.Append(EventSchedule.Instance.PackedSchedule);
                    if (DayClock.Instance != null) sb.Append('|').Append(DayClock.Instance.Day);
                    break;
                case Tab.Reviews:
                    if (PubLedger.Instance != null) sb.Append(PubLedger.Instance.Reviews.Count).Append('|');
                    if (DayClock.Instance != null) sb.Append(DayClock.Instance.Day);
                    break;
                case Tab.Accounts:
                    if (PubLedger.Instance != null) sb.Append(PubLedger.Instance.History.Count).Append('|').Append(PubLedger.Instance.LoanPence).Append('|');
                    if (DayClock.Instance != null) sb.Append(DayClock.Instance.Day);
                    break;
                case Tab.Upgrades:
                    if (Building.ExpansionManager.Instance != null) sb.Append(Building.ExpansionManager.Instance.UnlockedMask);
                    if (PubLedger.Instance != null) sb.Append('|').Append(PubLedger.Instance.Reputation.ToString("0.0"));
                    break;
            }
            return sb.ToString();
        }

        // ---------------------------------------------------------------- pages

        private Tab _builtTab = (Tab)(-1);

        /// <summary>
        /// The page scrolls (a pub can have two dozen drinks): the content sits in a masked viewport, grows to fit
        /// its rows, and the wheel (or a pad's triggers) scrolls it. Back to the top when you switch app.
        /// </summary>
        private void MakeScrollable()
        {
            if (content.parent != null && content.parent.GetComponent<ScrollRect>() != null) return;
            var viewport = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D), typeof(Image), typeof(ScrollRect));
            var vrt = (RectTransform)viewport.transform;
            vrt.SetParent(content.parent, false);
            vrt.SetSiblingIndex(content.GetSiblingIndex());
            vrt.anchorMin = content.anchorMin;
            vrt.anchorMax = content.anchorMax;
            vrt.offsetMin = content.offsetMin;
            vrt.offsetMax = content.offsetMax;
            viewport.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0f); // catches the wheel
            content.SetParent(vrt, false);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = content.offsetMax = Vector2.zero;
            if (!content.TryGetComponent(out ContentSizeFitter fitter)) fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            var scroll = viewport.GetComponent<ScrollRect>();
            scroll.content = content;
            scroll.viewport = vrt;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 45f;
            scroll.inertia = false;
        }

        private void Rebuild()
        {
            for (int i = content.childCount - 1; i >= 0; i--) Destroy(content.GetChild(i).gameObject);
            if (_builtTab != _tab) { _builtTab = _tab; content.anchoredPosition = Vector2.zero; }
            for (int i = 0; i < _tabs.Count; i++)
            {
                bool on = i == (int)_tab;
                bool locked = Locked((Tab)i);
                _tabs[i].GetComponent<Image>().color = on ? new Color(1f, 1f, 1f, 0.16f) : new Color(1f, 1f, 1f, 0f);
                _tabs[i].GetComponentInChildren<Text>().color = on ? Color.white : locked ? new Color(0.55f, 0.57f, 0.6f) : new Color(0.8f, 0.82f, 0.86f);
                HudKit.LockBadge((RectTransform)_tabs[i].transform, locked, 18f);
                var icon = _tabs[i].transform.Find("Icon");
                if (icon != null && icon.TryGetComponent(out Image iconImage)) iconImage.color = new Color(1f, 1f, 1f, locked ? 0.35f : 1f) * (iconImage.sprite != null && iconImage.sprite != PubUi.RoundedSmall ? Color.white : DockColour((Tab)i));
            }
            bool tabLocked = Locked(_tab);
            _hireHost.gameObject.SetActive(_tab == Tab.Hire && !tabLocked);
            _messagesHost.gameObject.SetActive(_tab == Tab.Messages && !tabLocked);
            if (tabLocked)
            {
                var f = Needs(_tab).Value;
                title.text = Progression.Name(f);
                BuildLocked(f);
                return;
            }

            switch (_tab)
            {
                case Tab.Staff: title.text = Loc.T("Staff & rota"); BuildStaff(); break;
                case Tab.Prices: title.text = Loc.T("Drinks & prices      <size=20>brew your own, name them, price them</size>"); BuildPrices(); break;
                case Tab.Orders: title.text = Loc.T("Orders"); BuildOrders(); break;
                case Tab.Events: title.text = Loc.T("Theme nights"); BuildEvents(); break;
                case Tab.Accounts: title.text = Loc.T("Accounts"); BuildAccounts(); break;
                case Tab.Reviews: title.text = Loc.T("Reviews      <size=20>what people are saying online</size>"); BuildReviews(); break;
                case Tab.Hire: title.text = Loc.T("pintr      <size=20>swipe right to hire</size>"); break;
                case Tab.Messages: title.text = Loc.T("Messages      <size=20>texts from your staff</size>"); break;
                case Tab.Upgrades: title.text = Loc.T("Upgrades      <size=20>get the builders and the help in</size>"); BuildUpgrades(); break;
            }
        }

        /// <summary>An app you can't use yet: when it opens and what it's for.</summary>
        private void BuildLocked(Feature f)
        {
            Row(60);
            AddLabel(Row(60), $"<size=34><b>{Progression.LockedText(f)}</b></size>", 1200).alignment = TextAnchor.MiddleCenter;
            AddLabel(Row(90), $"<color=#c8ccd4>{Progression.Blurb(f)}</color>", 1200).alignment = TextAnchor.MiddleCenter;
            int left = Progression.UnlockDay(f) - Progression.Day;
            AddLabel(Row(50), Loc.F("<size=19><color=#8a90a0>{0}. Your first week opens the pub up a bit at a time.</color></size>", (left == 1 ? Loc.T("Tomorrow") : Loc.F("In {0} days", left))), 1200).alignment = TextAnchor.MiddleCenter;
        }

        private void BuildUpgrades()
        {
            var m = Building.ExpansionManager.Instance;
            if (m == null) return;
            AddLabel(Row(44), Loc.T("One-off jobs that make the place run smoother. Paid from the till."), 1200);
            foreach (var id in Building.Expansions.All)
            {
                var row = Row(64);
                bool done = Building.ExpansionManager.IsUnlocked(id);
                string reason = done ? null : m.BlockReason(id);
                AddLabel(row, $"<b>{Building.Expansions.Name(id)}</b>   {Money.Format(Building.Expansions.PricePence(id))}\n<size=18>{Building.Expansions.Blurb(id)}</size>", 860);
                var expansion = id;
                if (done) AddLabel(row, Loc.T("<color=#7fe07f><b>Done</b></color>"), 200);
                else if (reason != null) AddLabel(row, $"<color=#ffc15a>{reason}</color>", 300);
                else AddButton(row, Loc.T("Buy"), 160, () => m.RequestBuyRpc(expansion), TabOn);
            }
        }

        /// <summary>The menu bar's clock and till, and the unread badge on Messages.</summary>
        private void UpdateBar()
        {
            if (_barTill != null) _barTill.text = BarTill.Instance != null ? Loc.F("Till {0}", Money.Format(BarTill.Instance.Pence)) : "";
            if (_barClock != null) _barClock.text = DayClock.Instance != null ? DayClock.Instance.ClockText : "";
            if (_messagesBadge != null)
            {
                int unread = MessagesApp.Unread();
                _messagesBadge.transform.parent.gameObject.SetActive(unread > 0);
                _messagesBadge.text = unread > 9 ? "9+" : unread.ToString();
            }
        }

        private void BuildStaff()
        {
            var m = StaffManager.Instance;
            if (m == null) return;

            var header = Row(40);
            AddLabel(header, Loc.F("<b>Your staff ({0})</b>   <size=18>click a day to put them on/off the rota · orange = a day they asked to have off</size>", m.Hired.Count), 1200);

            for (int i = 0; i < m.Hired.Count; i++)
            {
                StaffData s = m.Hired[i];
                var traits = StaffPersonalities.Of(s.Kind);
                var row = Row(54);
                string mood = s.Morale >= 75 ? "<color=#7fe07f>happy</color>" : s.Morale >= 50 ? "ok" : s.Morale >= 30 ? "<color=#ffc15a>grumbling</color>" : Loc.T("<color=#ff6b5a>fed up</color>");
                int toNext = StaffLevels.ShiftsToNext(s.Xp);
                AddLabel(row, Loc.F("<b>{0}</b>  <size=17>{1} · Lv{2} {3}{4} · {5} · {6} · {7}{8}\n", s.Name, StaffNames.RoleName(s.JobRole), s.Level, StaffLevels.Name(s.Level), (toNext > 0 ? Loc.F(" ({0} to go)", toNext) : ""), traits.Name, Money.Format(s.WagePence), mood, (s.SickDays > 0 ? Loc.T(" · <color=#ff6b5a>off sick</color>") : s.WantsRaise ? Loc.T(" · <color=#ffc15a>wants a raise</color>") : "")) +
                           Loc.F("Spd {0} Chm {1} Hon {2} · wants {3} shifts · this week {4}</size>", s.Speed, s.Charm, s.Honesty, traits.MaxShifts, s.WeekShifts), 560);
                for (int d = 0; d < 7; d++)
                {
                    int day = d, id = s.Id;
                    Color c = s.WorksOn(d) ? (s.PrefersOff(d) ? DayOnButWantsOff : DayOn) : (s.PrefersOff(d) ? DayOffAsWanted : DayOff);
                    AddButton(row, StaffNames.Weekdays[d], 64, () => m.RequestToggleRotaRpc(id, day), c);
                }
                int fireId = s.Id;
                if (s.JobRole == StaffRole.Bartender && BarOwner.Bar.BarGroups.Count > 1)
                {
                    string where = s.BarPin == 0 ? Loc.T("Bar: auto") : Loc.F("Bar: {0}", s.BarPin);
                    AddButton(row, where, 110, () => m.RequestCycleBarRpc(fireId), s.BarPin == 0 ? DayOff : DayOn);
                }
                if (s.WantsRaise) AddButton(row, Loc.F("Pay {0}", Money.Format(s.WantsPence)), 130, () => m.RequestPayRiseRpc(fireId), DayOn);
                AddButton(row, Loc.T("Fire"), 90, () => m.RequestFireRpc(fireId), Danger);
            }

            // Hiring and texts have their own apps now.
            Row(16);
            var apps = Row(54);
            AddLabel(apps, Loc.F("<b>{0}</b> people looking for work today", m.Applicants.Count), 420);
            AddButton(apps, Loc.T("Open pintr"), 200, () => { _tab = Tab.Hire; _signature = null; }, PubUi.Hex("#ff5a5f"));
            int waiting = MessagesApp.Unread();
            AddLabel(apps, waiting > 0 ? Loc.F("   <b>{0}</b> text{1} to read", waiting, (waiting == 1 ? "" : "s")) : Loc.T("   No new texts"), 300);
            AddButton(apps, Loc.T("Messages"), 200, () => { _tab = Tab.Messages; _signature = null; }, PubUi.Hex("#34c759"));
        }

        private void BuildPrices()
        {
            var ledger = PubLedger.Instance;
            if (ledger == null) return;
            BuildDrinks(ledger);

            var kitchen = Kitchen.Kitchen.Instance;
            if (kitchen == null || !Progression.Has(Feature.Kitchen)) return;
            Row(10);
            AddLabel(Row(40), Loc.T("<b>Food</b>   <size=18>needs a kitchen (fridge + fryer / grill / oven) to sell</size>"), 1200);
            foreach (var dish in Kitchen.Dishes.All)
            {
                var row = Row(60);
                int price = kitchen.Price(dish), standard = Kitchen.Dishes.StandardPrice(dish);
                int percent = Mathf.RoundToInt((price - standard) * 100f / standard);
                string vs = percent == 0 ? Loc.T("At the going rate") : percent > 0 ? Loc.F("<color=#ffc15a>{0}% over</color>", percent) : Loc.F("<color=#7fe07f>{0}% under</color>", -percent);
                PriceLabel(row, Kitchen.Dishes.Name(dish), price, vs, standard);
                var d = dish;
                PriceButtons(row, delta => kitchen.RequestPriceChangeRpc(d, delta));
            }
        }

        // ---------------------------------------------------------------- your drinks (GDD M27)

        private string _editName = "";
        private DrinkStyle _editStyle = DrinkStyle.PaleAle;
        private int _editAbv = 42;
        private DrinkType _renaming = DrinkType.None;
        private DrinkServe _editServe = DrinkServe.Draught;
        private SpiritKind _editSpirit = SpiritKind.Gin;
        private int _editShots = 1;
        private MixerKind _editMixer = MixerKind.Tonic;
        private Garnish _editGarnish = Garnish.Ice;

        /// <summary>
        /// The drinks: what's on each cellar line, every drink on the menu (style, strength, keg cost, price against
        /// its going rate, ±p, rename, retire), drinks off the menu (bring back), and the brewing form: a name, a
        /// style and a strength, with what the keg will cost and what punters will expect to pay.
        /// </summary>
        private void BuildDrinks(PubLedger ledger)
        {
            AddLabel(Row(46), Loc.T("<size=19>Each drink's going rate comes from its style and strength. Too dear and they walk; cheap brings tips and regulars. Put a drink on a line by plugging its keg into that line in the cellar.</size>"), 1200);

            var lines = new StringBuilder("<size=18><color=#aab0bc>");
            foreach (var socket in KegSocket.All)
            {
                if (socket == null || !socket.IsSpawned) continue;
                string state = !socket.IsConnected ? Loc.T("no keg") : socket.HasBeer ? Loc.F("{0} pints", Mathf.FloorToInt(socket.Pints)) : Loc.T("empty");
                lines.Append(Loc.F("Line {0}: <b><color=#e8ecf2>{1}</color></b> ({2})", socket.LineNumber, Drinks.Name(socket.Drink), state)).Append("      ");
            }
            lines.Append("</color></size>");
            AddLabel(Row(34), lines.ToString(), 1200);

            int active = ledger.ActiveDrinkCount;
            var retired = new System.Collections.Generic.List<DrinkRecipe>();
            foreach (var r in ledger.DrinkList)
            {
                if (r.Retired) { retired.Add(r); continue; }
                var drink = r.Type;
                if (!Progression.Has(drink) && !Progression.Has(Feature.MoreDrinks)) continue;
                var row = Row(64);
                int price = r.PricePence, standard = Drinks.GoingRatePence(drink);
                int percent = standard > 0 ? Mathf.RoundToInt((price - standard) * 100f / standard) : 0;
                string vs = percent == 0 ? Loc.T("at the going rate") : percent > 0 ? Loc.F("<color=#ffc15a>{0}% over</color>", percent) : Loc.F("<color=#7fe07f>{0}% under</color>", -percent);
                string details = r.Serve == DrinkServe.Mixed
                    ? Loc.F("{0} · costs {1} · {2}", Spirits.Describe(r.MixSpec), Money.Format(Spirits.CostPence(r.MixSpec)), vs)
                    : r.Serve == DrinkServe.Bottle
                    ? Loc.F("bottled {0} {1:0.0}% · crate {2} · {3} in the fridge · {4}", Drinks.StyleName(r.Style).ToLowerInvariant(), r.Abv, Money.Format(Drinks.CratePricePence(drink)), Drinks.BottlesOf(drink), vs)
                    : Loc.F("{0} {1:0.0}% · keg {2} · {3}", Drinks.StyleName(r.Style), r.Abv, Money.Format(Drinks.KegPricePence(drink)), vs);
                PriceLabel(row, Drinks.Name(drink), price, details, standard);
                PriceButtons(row, delta => ledger.RequestPriceChangeRpc(drink, delta));
                if (Progression.Has(Feature.MoreDrinks))
                {
                    AddButton(row, Loc.T("Rename"), 110, () => { _renaming = drink; _editName = Drinks.Name(drink); _signature = null; });
                    bool onLine = false;
                    foreach (var socket in KegSocket.All) if (socket != null && socket.Drink == drink && socket.IsConnected) onLine = true;
                    if (active > 1 && !onLine) AddButton(row, Loc.T("Retire"), 100, () => ledger.RequestRetireDrinkRpc(drink, true));
                    else AddLabel(row, onLine ? Loc.T("<size=16><color=#8a90a0>on a line</color></size>") : "", 100);
                }
            }

            if (retired.Count > 0)
            {
                AddLabel(Row(34), Loc.T("<size=18><color=#8a90a0>Off the menu (no kegs can be ordered; customers stop asking):</color></size>"), 1200);
                var row = Row(46);
                int shown = 0;
                foreach (var r in retired)
                {
                    if (shown++ >= 6) break;
                    var drink = r.Type;
                    AddButton(row, Loc.F("Bring back {0}", Drinks.Name(drink)), 260, () => ledger.RequestRetireDrinkRpc(drink, false));
                }
            }

            Row(12);
            if (!Progression.Has(Feature.MoreDrinks))
            {
                AddLabel(Row(40), Loc.F("<color=#8a90a0>Brewing your own drinks: {0}.</color>", Progression.LockedText(Feature.MoreDrinks).ToLowerInvariant()), 1200);
                return;
            }

            if (_renaming != DrinkType.None)
            {
                AddLabel(Row(40), Loc.F("<b>Rename {0}</b>   <size=18>the pump clip, the menu and the customers all follow</size>", Drinks.Name(_renaming)), 1200);
                var row = Row(52);
                AddField(row, _editName, 420, v => _editName = v);
                var target = _renaming;
                AddButton(row, Loc.T("Save"), 140, () =>
                {
                    string clean = Drinks.Clean(_editName);
                    if (clean.Length > 0) ledger.RequestRenameDrinkRpc(target, new Unity.Collections.FixedString32Bytes(clean));
                    _renaming = DrinkType.None;
                    _editName = "";
                    _signature = null;
                }, TabOn);
                AddButton(row, Loc.T("Cancel"), 140, () => { _renaming = DrinkType.None; _editName = ""; _signature = null; });
                return;
            }

            AddLabel(Row(40), Loc.T("<b>Brew a new drink</b>   <size=18>name it, pick a style and a strength: they set what a keg costs and what punters will pay</size>"), 1200);
            var nameRow = Row(52);
            AddLabel(nameRow, Loc.T("Name"), 110);
            AddField(nameRow, _editName, 420, v => _editName = v);
            AddButton(nameRow, Loc.T("Think of one"), 170, () => { _editName = Drinks.RandomName(_editStyle); _signature = null; });

            var styleRow = Row(52);
            AddButton(styleRow, _editServe == DrinkServe.Bottle ? Loc.T("Bottled") : _editServe == DrinkServe.Mixed ? Loc.T("Mixed") : Loc.T("Draught"), 110,
                () => { _editServe = (DrinkServe)(((int)_editServe + 1) % 3); _signature = null; });
            if (_editServe == DrinkServe.Mixed) { BuildMixEditor(styleRow, ledger, active); return; }
            AddButton(styleRow, "<", 48, () => CycleStyle(-1));
            AddLabel(styleRow, $"<b>{Drinks.StyleName(_editStyle)}</b>", 150).alignment = TextAnchor.MiddleCenter;
            AddButton(styleRow, ">", 48, () => CycleStyle(1));
            AddLabel(styleRow, "", 40);
            AddLabel(styleRow, Loc.T("Strength"), 120);
            foreach (int step in new[] { -5, -1 }) { int d = step; AddButton(styleRow, d == -5 ? "-0.5" : "-0.1", 70, () => NudgeAbv(d)); }
            AddLabel(styleRow, $"<b>{_editAbv / 10f:0.0}%</b>", 90).alignment = TextAnchor.MiddleCenter;
            foreach (int step in new[] { 1, 5 }) { int d = step; AddButton(styleRow, d == 5 ? "+0.5" : "+0.1", 70, () => NudgeAbv(d)); }

            var (min, max) = Drinks.AbvRange(_editStyle);
            int rate = Drinks.GoingRatePence(_editStyle, _editAbv, _editServe);
            if (_editServe == DrinkServe.Bottle)
                AddLabel(Row(40), Loc.F("<size=19><color=#aab0bc>{0} from {1:0.0}% to {2:0.0}% · a crate of {3} costs <b><color=#e8ecf2>{4}</color></b> ({5} a bottle) · punters expect about <b><color=#e8ecf2>{6}</color></b> a bottle · needs a bar fridge</color></size>",
                    Drinks.StyleName(_editStyle), min / 10f, max / 10f, Drinks.CrateSize, Money.Format(Drinks.CratePricePence(_editStyle, _editAbv)), Money.Format(Drinks.BottleCostPence(_editStyle, _editAbv)), Money.Format(rate)), 1200);
            else
                AddLabel(Row(40), Loc.F("<size=19><color=#aab0bc>{0} from {1:0.0}% to {2:0.0}% · a keg costs <b><color=#e8ecf2>{3}</color></b> ({4} a pint) · punters expect about <b><color=#e8ecf2>{5}</color></b> a pint · stronger gets them drunk quicker</color></size>",
                    Drinks.StyleName(_editStyle), min / 10f, max / 10f, Money.Format(Drinks.KegPricePence(_editStyle, _editAbv)), Money.Format(Drinks.PintCostPence(_editStyle, _editAbv)), Money.Format(rate)), 1200);

            var brewRow = Row(56);
            AddButton(brewRow, Loc.T("Brew it"), 200, () =>
            {
                string clean = Drinks.Clean(_editName);
                if (clean.Length == 0) { PlayerHUD.ShowLocalMessage(Loc.T("Give it a name first."), 2f); return; }
                ledger.RequestCreateDrinkRpc(new Unity.Collections.FixedString32Bytes(clean), _editStyle, (byte)_editAbv, 0, _editServe);
                _editName = "";
                _signature = null;
            }, TabOn);
            AddLabel(brewRow, Loc.F("<size=18><color=#8a90a0>{0} of {1} drinks on the menu</color></size>", active, Drinks.MaxDrinks), 300);
        }

        /// <summary>Making up a mixed drink: spirit, shots, mixer, ice & garnish, then add it to the menu.</summary>
        private void BuildMixEditor(RectTransform row, PubLedger ledger, int active)
        {
            AddButton(row, "<", 48, () => { _editSpirit = Cycle(Spirits.Kinds, _editSpirit, -1); _signature = null; });
            AddLabel(row, $"<b>{Spirits.Name(_editSpirit)}</b>", 120).alignment = TextAnchor.MiddleCenter;
            AddButton(row, ">", 48, () => { _editSpirit = Cycle(Spirits.Kinds, _editSpirit, 1); _signature = null; });
            AddLabel(row, "", 20);
            for (int n = 1; n <= 3; n++)
            {
                int shots = n;
                AddButton(row, n == 1 ? Loc.T("Single") : n == 2 ? Loc.T("Double") : Loc.T("Triple"), 100, () => { _editShots = shots; _signature = null; }, _editShots == n ? TabOn : (Color?)null);
            }

            var mixRow = Row(52);
            AddLabel(mixRow, Loc.T("Mixer"), 90);
            var mixers = new MixerKind[Spirits.Mixers.Length + 1];
            mixers[0] = MixerKind.None;
            Array.Copy(Spirits.Mixers, 0, mixers, 1, Spirits.Mixers.Length);
            AddButton(mixRow, "<", 48, () => { _editMixer = Cycle(mixers, _editMixer, -1); _signature = null; });
            AddLabel(mixRow, $"<b>{Spirits.Name(_editMixer)}</b>", 140).alignment = TextAnchor.MiddleCenter;
            AddButton(mixRow, ">", 48, () => { _editMixer = Cycle(mixers, _editMixer, 1); _signature = null; });
            AddLabel(mixRow, "", 20);
            foreach (var g in Spirits.Garnishes)
            {
                var garnish = g;
                bool on = (_editGarnish & g) != 0;
                AddButton(mixRow, Spirits.Name(g), 90, () => { _editGarnish ^= garnish; _signature = null; }, on ? TabOn : (Color?)null);
            }

            var spec = new MixSpec(_editSpirit, _editShots, _editMixer, _editGarnish);
            AddLabel(Row(40), Loc.F("<size=19><color=#aab0bc>{0} · costs the pub <b><color=#e8ecf2>{1}</color></b> · punters expect about <b><color=#e8ecf2>{2}</color></b> · made at a spirits back bar (optics, mixer gun, garnish tray)</color></size>",
                Spirits.Describe(spec), Money.Format(Spirits.CostPence(spec)), Money.Format(Spirits.GoingRatePence(spec))), 1200);

            var addRow = Row(56);
            AddButton(addRow, Loc.T("Add to the menu"), 220, () =>
            {
                string clean = Drinks.Clean(_editName);
                if (clean.Length == 0) { PlayerHUD.ShowLocalMessage(Loc.T("Give it a name first."), 2f); return; }
                ledger.RequestCreateMixRpc(new Unity.Collections.FixedString32Bytes(clean), spec.Pack());
                _editName = "";
                _signature = null;
            }, TabOn);
            AddLabel(addRow, Loc.F("<size=18><color=#8a90a0>{0} of {1} drinks on the menu</color></size>", active, Drinks.MaxDrinks), 300);
        }

        private static T Cycle<T>(T[] values, T current, int dir)
        {
            int i = Array.IndexOf(values, current);
            int n = values.Length;
            return values[((i + dir) % n + n) % n];
        }

        private void CycleStyle(int dir)
        {
            int n = Drinks.Styles.Length;
            int i = Array.IndexOf(Drinks.Styles, _editStyle);
            _editStyle = Drinks.Styles[((i + dir) % n + n) % n];
            _editAbv = Drinks.TypicalAbv(_editStyle);
            _signature = null;
        }

        private void NudgeAbv(int tenths)
        {
            var (min, max) = Drinks.AbvRange(_editStyle);
            _editAbv = Mathf.Clamp(_editAbv + tenths, min, max);
            _signature = null;
        }

        /// <summary>A text box on a row (the laptop's look: light field, dark text).</summary>
        private InputField AddField(RectTransform row, string text, float width, Action<string> changed)
        {
            var go = DefaultControls.CreateInputField(new DefaultControls.Resources());
            go.transform.SetParent(row, false);
            var img = go.GetComponent<Image>();
            img.sprite = PubUi.RoundedSmall;
            img.type = Image.Type.Sliced;
            img.color = new Color(0.95f, 0.96f, 0.98f, 1f);
            var field = go.GetComponent<InputField>();
            foreach (var t in go.GetComponentsInChildren<Text>(true))
            {
                t.font = PubUi.Font;
                t.fontSize = 22;
                t.alignment = TextAnchor.MiddleLeft;
                t.color = new Color(0.12f, 0.12f, 0.15f);
            }
            if (field.placeholder is Text placeholder)
            {
                placeholder.text = Loc.T("Name your drink…");
                placeholder.color = new Color(0.12f, 0.12f, 0.15f, 0.45f);
                placeholder.fontStyle = FontStyle.Italic;
            }
            field.characterLimit = Drinks.MaxNameLength;
            field.SetTextWithoutNotify(text);
            field.onValueChanged.AddListener(v => changed(v));
            var le = go.AddComponent<LayoutElement>();
            le.preferredWidth = width;
            le.flexibleWidth = 0f;
            return field;
        }

        /// <summary>Is someone typing in a box on the laptop (so its keys don't close it)?</summary>
        private static bool Typing()
        {
            var selected = UnityEngine.EventSystems.EventSystem.current != null ? UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject : null;
            return selected != null && selected.TryGetComponent(out InputField f) && f.isFocused;
        }

        /// <summary>Name and price large, how it compares underneath; takes whatever width the buttons leave.</summary>
        private void PriceLabel(RectTransform row, string name, int price, string vs, int standard)
        {
            var t = AddLabel(row, $"<b>{name}</b>   <size=26>{Money.Format(price)}</size>\n<size=17><color=#aab0bc>{(price == standard ? vs : Loc.F("{0} · going rate {1}", vs, Money.Format(standard)))}</color></size>", 300);
            t.GetComponent<LayoutElement>().flexibleWidth = 1f;
        }

        /// <summary>-50p -10p +10p +50p, a compact block on the right of a price row.</summary>
        private void PriceButtons(RectTransform row, Action<int> change)
        {
            foreach (int delta in new[] { -50, -10, 10, 50 })
            {
                int d = delta;
                var b = AddButton(row, d > 0 ? $"+{d}p" : $"{d}p", 84, () => change(d));
                var le = b.GetComponent<LayoutElement>();
                le.minWidth = 84f;
                le.preferredHeight = 44f;
                le.flexibleHeight = 0f;
            }
        }

        private void BuildOrders()
        {
            var supplier = KegSupplier.Instance;
            if (supplier != null)
            {
                AddLabel(Row(44), Loc.F("<b>Brewery</b>   <size=18>{0} keg(s) on the way · delivered to the back corridor · you can go up to {1} overdrawn for kegs</size>", supplier.PendingDeliveries, Money.Format(BarTill.Instance != null ? BarTill.Instance.OverdraftLimitPence : 0)), 1200);
                foreach (var r in Drinks.All)
                {
                    if (r.Retired) continue;
                    if (r.Serve == DrinkServe.Mixed) continue; // made from the spirits below
                    var drink = r.Type;
                    var row = Row(54);
                    if (r.Serve == DrinkServe.Bottle)
                    {
                        AddLabel(row, Loc.F("{0} crate ({1})   {2}   <size=18><color=#aab0bc>{3} in the fridge</color></size>", Drinks.Name(drink), Drinks.CrateSize, Money.Format(Drinks.CratePricePence(drink)), Drinks.BottlesOf(drink)), 620);
                        if (BarFridge.All.Count == 0) AddLabel(row, Loc.T("<color=#8a90a0>needs a bar fridge</color>"), 300);
                        else AddButton(row, Loc.T("Order"), 140, () => PubLedger.Instance?.RequestOrderCrateRpc(drink), TabOn);
                        continue;
                    }
                    AddLabel(row, Loc.F("{0} keg   {1}   <size=18><color=#aab0bc>{2} {3:0.0}%</color></size>", Drinks.Name(drink), Money.Format(KegSupplier.KegPricePence(drink)), Drinks.StyleName(r.Style), r.Abv), 620);
                    if (Progression.Has(drink)) AddButton(row, Loc.T("Order"), 140, () => supplier.RequestOrderRpc(drink), TabOn);
                    else AddLabel(row, $"<color=#8a90a0>{Progression.LockedText(Progression.For(drink))}</color>", 300);
                }

                // Spirits for the optics (mixed drinks): a bottle at a time, carried in to a spirits back bar.
                if (Progression.Has(Feature.MoreDrinks))
                {
                    AddLabel(Row(40), Loc.T("<b>Spirits</b>   <size=18>a 70 cl bottle is 28 shots · delivered out front · carry it to a spirits back bar and press E</size>"), 1200);
                    foreach (var k in Spirits.Kinds)
                    {
                        var kind = k;
                        var row = Row(54);
                        AddLabel(row, Loc.F("Bottle of {0}   {1}   <size=18><color=#aab0bc>{2} shots on the optics</color></size>", Spirits.Name(kind), Money.Format(Spirits.BottlePricePence(kind)), Drinks.ShotsOf(kind)), 620);
                        if (SpiritsBar.Count == 0) AddLabel(row, Loc.T("<color=#8a90a0>needs a spirits back bar</color>"), 300);
                        else AddButton(row, Loc.T("Order"), 140, () => PubLedger.Instance?.RequestOrderSpiritRpc(kind), TabOn);
                    }
                }
            }

            var sink = GlassSink.Instance;
            if (sink != null)
            {
                Row(16);
                AddLabel(Row(44), Loc.F("<b>Glassware</b>   <size=18>you own {0} · {1} clean on the rack · {2} in the sink</size>", sink.Owned, sink.Clean, sink.Dirty), 1200);
                var row = Row(54);
                AddLabel(row, Loc.F("Box of {0} pint glasses   {1}", sink.GlassBoxSize, Money.Format(sink.GlassBoxPricePence)), 500);
                AddButton(row, Loc.T("Buy"), 140, () => sink.RequestBuyGlassesRpc(), TabOn);
            }

            var kitchen = Kitchen.Kitchen.Instance;
            if (kitchen != null && Progression.Has(Feature.Kitchen))
            {
                Row(12);
                AddLabel(Row(40), Loc.F("<b>Cash and carry</b>   <size=18>{0} box(es) on the way · left out front: carry them to the kitchen fridge</size>", kitchen.PendingDeliveries), 1200);
                foreach (var dish in Kitchen.Dishes.All)
                {
                    var row = Row(48);
                    AddLabel(row, Loc.F("Box of {0} {1}   {2}   <size=18>({3} in the fridge)</size>", Kitchen.Dishes.BoxSize(dish), Kitchen.Dishes.Name(dish).ToLowerInvariant(), Money.Format(Kitchen.Dishes.BoxPrice(dish)), kitchen.Stock(dish)), 640);
                    var d = dish;
                    AddButton(row, Loc.T("Order"), 140, () => kitchen.RequestOrderRpc(d), TabOn);
                }
            }
        }

        private void BuildEvents()
        {
            var schedule = EventSchedule.Instance;
            if (schedule == null) return;
            int today = DayClock.Instance != null ? StaffNames.WeekdayOf(DayClock.Instance.Day) : -1;
            AddLabel(Row(44), Loc.T("Click to change a night. Costs are paid on the night; some need equipment (see the furniture catalogue)."), 1200);
            for (int d = 0; d < 7; d++)
            {
                var night = schedule.ThemeFor(d);
                var row = Row(50);
                string cost = ThemeNights.CostPence(night) > 0 ? $"  <size=18>({Money.Format(ThemeNights.CostPence(night))})</size>" : "";
                AddLabel(row, $"{(d == today ? "<color=#ffd24d>> " : "")}<b>{StaffNames.Weekdays[d]}</b>{(d == today ? " (today)</color>" : "")}   {ThemeNights.Name(night)}{cost}", 640);
                int day = d;
                AddButton(row, Loc.T("Change"), 140, () => schedule.RequestCycleRpc(day), TabOn);
            }
        }

        private void BuildReviews()
        {
            var ledger = PubLedger.Instance;
            if (ledger == null) return;
            var reviews = ledger.Reviews;
            if (reviews.Count == 0)
            {
                AddLabel(Row(44), Loc.T("<i>No reviews yet. Give people a night to remember (for the right reasons) and they'll write about it.</i>"), 1200);
                return;
            }
            AddLabel(Row(44), Loc.F("<b>Average {0:0.0} / 5</b> from the last {1} reviews.  <size=18>Today's reviews nudge your reputation up or down.</size>", ledger.AverageStars, reviews.Count), 1200);
            for (int i = reviews.Count - 1, shown = 0; i >= 0 && shown < 12; i--, shown++)
            {
                var r = reviews[i];
                string colour = r.Stars >= 4 ? "#7fe07f" : r.Stars <= 2 ? "#ff8866" : "#ffd24d";
                AddLabel(Row(50), Loc.F("<color={0}><b>{1}</b></color>  <b>{2}</b>  <size=17>day {3}</size>\n<size=19><i>\"{4}\"</i></size>", colour, PubLedger.Stars(r.Stars), r.Name, r.Day, r.Text), 1200);
            }
        }

        private void BuildAccounts()
        {
            var ledger = PubLedger.Instance;
            if (ledger == null) return;
            var history = ledger.History;
            if (ledger.LoanPence > 0)
                AddLabel(Row(44), Loc.F("<color=#ffc15a><b>Brewery loan</b>   {0} still owed · a fifth of each night's takings goes back to them</color>", Money.Format(ledger.LoanPence)), 1200);
            if (history.Count == 0)
            {
                AddLabel(Row(44), Loc.T("<i>No days on the books yet. Finish a day and the figures show up here.</i>"), 1200);
                return;
            }

            // Last 7 days at a glance.
            int income = 0, costs = 0, served = 0, walkouts = 0, days = 0;
            for (int i = history.Count - 1; i >= 0 && days < 7; i--, days++)
            {
                income += history[i].Income; costs += history[i].Costs;
                served += history[i].Served; walkouts += history[i].Walkouts;
            }
            AddLabel(Row(44), Loc.F("<b>Last {0} days:</b>  income {1} · costs {2} · ", days, Money.Format(income), Money.Format(costs)) +
                           Loc.F("profit <b>{0}</b> · {1} pints · {2} walk-outs", ProfitText(income - costs), served, walkouts), 1200);

            var head = Row(36);
            foreach (var (text, w) in Columns) AddLabel(head, $"<b>{text}</b>", w);
            for (int i = history.Count - 1, shown = 0; i >= 0 && shown < 10; i--, shown++)
            {
                var d = history[i];
                var row = Row(34);
                AddLabel(row, Loc.F("Day {0}", d.Day), Columns[0].width);
                AddLabel(row, d.Customers.ToString(), Columns[1].width);
                AddLabel(row, d.Served.ToString(), Columns[2].width);
                AddLabel(row, d.Walkouts.ToString(), Columns[3].width);
                AddLabel(row, Money.Format(d.Income), Columns[4].width);
                AddLabel(row, Money.Format(d.Costs), Columns[5].width);
                AddLabel(row, ProfitText(d.Profit), Columns[6].width);
                AddLabel(row, Money.Format(d.Balance), Columns[7].width);
                AddLabel(row, $"{d.Reputation:0.0}", Columns[8].width);
            }
        }

        private static readonly (string text, float width)[] Columns =
        {
            ("Day", 110), ("Punters", 110), ("Pints", 90), ("Walked", 100), ("Income", 140), ("Costs", 140), ("Profit", 150), ("Till", 150), ("Rep", 80),
        };

        private static string ProfitText(int pence) =>
            pence >= 0 ? $"<color=#7fe07f>{Money.Format(pence)}</color>" : $"<color=#ff6b5a>-{Money.Format(-pence)}</color>";

        // ---------------------------------------------------------------- tiny layout helpers

        private RectTransform Row(float height)
        {
            var go = new GameObject("Row", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            var rt = (RectTransform)go.transform;
            rt.SetParent(content, false);
            var layout = go.GetComponent<HorizontalLayoutGroup>();
            layout.spacing = 8f;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = true;
            var le = go.GetComponent<LayoutElement>();
            le.preferredHeight = height;
            // (A row that force-expands its children's height reports itself as flexible too, so the page stretched
            // a short list of rows to fill the screen: the prices page's buttons came out 230 units tall.)
            le.flexibleHeight = 0f;
            return rt;
        }

        private Text AddLabel(RectTransform row, string text, float width)
        {
            var t = Instantiate(textTemplate, row);
            t.gameObject.SetActive(true);
            t.text = text;
            var le = t.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = width;
            le.flexibleWidth = 0f;
            return t;
        }

        private Button AddButton(RectTransform row, string text, float width, Action onClick, Color? colour = null)
        {
            var b = Instantiate(buttonTemplate, row);
            b.gameObject.SetActive(true);
            b.GetComponentInChildren<Text>().text = text;
            if (colour.HasValue) b.GetComponent<Image>().color = colour.Value;
            b.onClick.RemoveAllListeners();
            b.onClick.AddListener(() => onClick());
            var le = b.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = width;
            le.flexibleWidth = 0f;
            return b;
        }
    }
}
