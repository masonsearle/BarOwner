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

namespace BarOwner.UI
{
    /// <summary>
    /// The office laptop (an upgrade from the builders' board): run the pub from one screen.
    /// Tabs: Staff (hire, fire, rota), Prices, Orders (kegs, glasses), Theme nights, Accounts.
    /// Every button sends the same server requests as the physical boards, so it's co-op safe.
    /// The scene builder makes the frame (tabs, content area, templates); pages are built here.
    /// </summary>
    public class LaptopScreen : MonoBehaviour
    {
        private enum Tab { Staff, Prices, Orders, Events, Accounts, Reviews }

        private static LaptopScreen _instance;

        [SerializeField] private GameObject root;
        [SerializeField] private RectTransform content;
        [SerializeField] private Text title;
        [SerializeField] private Button[] tabButtons; // same order as Tab
        [SerializeField] private Button closeButton;
        [SerializeField] private Button buttonTemplate;
        [SerializeField] private Text textTemplate;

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

        public static bool IsOpen => _instance != null && _instance.root.activeSelf;

        private void Awake()
        {
            _instance = this;
            root.SetActive(false);
            buttonTemplate.gameObject.SetActive(false);
            textTemplate.gameObject.SetActive(false);
            for (int i = 0; i < tabButtons.Length; i++)
            {
                var tab = (Tab)i;
                tabButtons[i].onClick.AddListener(() => { _tab = tab; _signature = null; });
            }
            closeButton.onClick.AddListener(Close);
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        public static void Open()
        {
            if (_instance == null) return;
            _instance.root.SetActive(true);
            _instance._signature = null;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        public static void Close()
        {
            if (_instance == null || !_instance.root.activeSelf) return;
            _instance.root.SetActive(false);
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private void Update()
        {
            if (!root.activeSelf) return;
            var kb = Keyboard.current;
            if (kb != null && kb.tabKey.wasPressedThisFrame) { Close(); return; }
            if (PlayerMotor.LocalPlayer == null) { Close(); return; }

            if (Time.unscaledTime < _nextCheck) return;
            _nextCheck = Time.unscaledTime + 0.25f;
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
            sb.Append((int)_tab).Append('|');
            sb.Append(BarTill.Instance != null ? BarTill.Instance.Pence : 0).Append('|');
            switch (_tab)
            {
                case Tab.Staff:
                    var m = StaffManager.Instance;
                    if (m == null) break;
                    sb.Append(StaffManager.MaxStaff).Append('|');
                    foreach (var s in m.Hired) sb.Append(s.Id).Append(s.Rota).Append(s.Morale).Append(s.Xp).Append(s.WagePence).Append(s.WantsPence).Append(s.SickDays).Append(',');
                    sb.Append('|');
                    foreach (var a in m.Applicants) sb.Append(a.Id).Append(',');
                    break;
                case Tab.Prices:
                    var ledger = PubLedger.Instance;
                    if (ledger != null)
                        sb.Append(ledger.PricePence(DrinkType.Lager)).Append(ledger.PricePence(DrinkType.Bitter)).Append(ledger.PricePence(DrinkType.Cider));
                    if (Kitchen.Kitchen.Instance != null) foreach (var d in Kitchen.Dishes.All) sb.Append(',').Append(Kitchen.Kitchen.Instance.Price(d));
                    break;
                case Tab.Orders:
                    if (KegSupplier.Instance != null) sb.Append(KegSupplier.Instance.PendingDeliveries).Append('|');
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
                    if (PubLedger.Instance != null) sb.Append(PubLedger.Instance.History.Count).Append('|');
                    if (DayClock.Instance != null) sb.Append(DayClock.Instance.Day);
                    break;
            }
            return sb.ToString();
        }

        // ---------------------------------------------------------------- pages

        private void Rebuild()
        {
            for (int i = content.childCount - 1; i >= 0; i--) Destroy(content.GetChild(i).gameObject);
            for (int i = 0; i < tabButtons.Length; i++)
                tabButtons[i].GetComponent<Image>().color = i == (int)_tab ? TabOn : TabOff;

            string till = BarTill.Instance != null ? Money.Format(BarTill.Instance.Pence) : "-";
            switch (_tab)
            {
                case Tab.Staff: title.text = $"STAFF & ROTA      <size=22>Till: {till}</size>"; BuildStaff(); break;
                case Tab.Prices: title.text = $"PRICES      <size=22>Till: {till}</size>"; BuildPrices(); break;
                case Tab.Orders: title.text = $"ORDERS      <size=22>Till: {till}</size>"; BuildOrders(); break;
                case Tab.Events: title.text = $"THEME NIGHTS      <size=22>Till: {till}</size>"; BuildEvents(); break;
                case Tab.Accounts: title.text = $"ACCOUNTS      <size=22>Till: {till}</size>"; BuildAccounts(); break;
                case Tab.Reviews: title.text = "REVIEWS      <size=22>what people are saying online</size>"; BuildReviews(); break;
            }
        }

        private void BuildStaff()
        {
            var m = StaffManager.Instance;
            if (m == null) return;

            var header = Row(40);
            AddLabel(header, $"<b>Your staff ({m.Hired.Count}/{StaffManager.MaxStaff})</b>   <size=18>click a day to put them on/off the rota · orange = a day they asked to have off</size>", 1200);

            for (int i = 0; i < m.Hired.Count; i++)
            {
                StaffData s = m.Hired[i];
                var traits = StaffPersonalities.Of(s.Kind);
                var row = Row(54);
                string mood = s.Morale >= 75 ? "<color=#7fe07f>happy</color>" : s.Morale >= 50 ? "ok" : s.Morale >= 30 ? "<color=#ffc15a>grumbling</color>" : "<color=#ff6b5a>fed up</color>";
                int toNext = StaffLevels.ShiftsToNext(s.Xp);
                AddLabel(row, $"<b>{s.Name}</b>  <size=17>{StaffNames.RoleName(s.JobRole)} · Lv{s.Level} {StaffLevels.Name(s.Level)}{(toNext > 0 ? $" ({toNext} to go)" : "")} · {traits.Name} · {Money.Format(s.WagePence)} · {mood}{(s.SickDays > 0 ? " · <color=#ff6b5a>off sick</color>" : s.WantsRaise ? " · <color=#ffc15a>wants a raise</color>" : "")}\n" +
                           $"Spd {s.Speed} Chm {s.Charm} Hon {s.Honesty} · wants {traits.MaxShifts} shifts · this week {s.WeekShifts}</size>", 560);
                for (int d = 0; d < 7; d++)
                {
                    int day = d, id = s.Id;
                    Color c = s.WorksOn(d) ? (s.PrefersOff(d) ? DayOnButWantsOff : DayOn) : (s.PrefersOff(d) ? DayOffAsWanted : DayOff);
                    AddButton(row, StaffNames.Weekdays[d], 64, () => m.RequestToggleRotaRpc(id, day), c);
                }
                int fireId = s.Id;
                if (s.WantsRaise) AddButton(row, $"Pay {Money.Format(s.WantsPence)}", 130, () => m.RequestPayRiseRpc(fireId), DayOn);
                AddButton(row, "Fire", 90, () => m.RequestFireRpc(fireId), Danger);
            }

            Row(16);
            var appHeader = Row(40);
            AddLabel(appHeader, "<b>Applicants today</b>", 1200);
            bool full = m.Hired.Count >= StaffManager.MaxStaff;
            for (int i = 0; i < m.Applicants.Count; i++)
            {
                StaffData a = m.Applicants[i];
                var traits = StaffPersonalities.Of(a.Kind);
                string offDays = "";
                for (int d = 0; d < 7; d++) if (a.PrefersOff(d)) offDays += (offDays.Length > 0 ? "/" : "") + StaffNames.Weekdays[d];
                var row = Row(54);
                AddLabel(row, $"<b>{a.Name}</b>  <size=17>{StaffNames.RoleName(a.JobRole)} · Lv{a.Level} {StaffLevels.Name(a.Level)} · {traits.Name} · {Money.Format(a.WagePence)}/shift\n" +
                           $"Spd {a.Speed} Chm {a.Charm} Hon {a.Honesty} · wants {traits.MaxShifts} shifts{(offDays.Length > 0 ? $" · prefers {offDays} off" : "")} · <i>{traits.Blurb}</i></size>", 1000);
                int id = a.Id;
                var hire = AddButton(row, full ? "Full" : "Hire", 120, () => m.RequestHireRpc(id), TabOn);
                hire.interactable = !full;
            }
            if (m.Applicants.Count == 0) AddLabel(Row(40), "<i>No more applicants today. Check back tomorrow.</i>", 1200);
        }

        private void BuildPrices()
        {
            var ledger = PubLedger.Instance;
            if (ledger == null) return;
            AddLabel(Row(50), "Customers compare your prices to the going rate. Too dear and they walk; cheap pints bring tips and regulars.", 1200);
            foreach (var drink in new[] { DrinkType.Lager, DrinkType.Bitter, DrinkType.Cider })
            {
                var row = Row(56);
                int price = ledger.PricePence(drink), standard = Drinks.PricePence(drink);
                int percent = Mathf.RoundToInt((price - standard) * 100f / standard);
                string vs = percent == 0 ? "the going rate" : percent > 0 ? $"<color=#ffc15a>{percent}% over</color> the going rate" : $"<color=#7fe07f>{-percent}% under</color> the going rate";
                AddLabel(row, $"<b>{Drinks.Name(drink)}</b>   {Money.Format(price)}   <size=18>({vs}, {Money.Format(standard)})</size>", 640);
                var d = drink;
                AddButton(row, "-50p", 100, () => ledger.RequestPriceChangeRpc(d, -50));
                AddButton(row, "-10p", 100, () => ledger.RequestPriceChangeRpc(d, -10));
                AddButton(row, "+10p", 100, () => ledger.RequestPriceChangeRpc(d, 10));
                AddButton(row, "+50p", 100, () => ledger.RequestPriceChangeRpc(d, 50));
            }

            var kitchen = Kitchen.Kitchen.Instance;
            if (kitchen == null) return;
            Row(10);
            AddLabel(Row(40), "<b>Food</b>   <size=18>needs a kitchen (fridge + fryer / grill / oven) to sell</size>", 1200);
            foreach (var dish in Kitchen.Dishes.All)
            {
                var row = Row(48);
                int price = kitchen.Price(dish), standard = Kitchen.Dishes.StandardPrice(dish);
                int percent = Mathf.RoundToInt((price - standard) * 100f / standard);
                string vs = percent == 0 ? "the going rate" : percent > 0 ? $"<color=#ffc15a>{percent}% over</color>" : $"<color=#7fe07f>{-percent}% under</color>";
                AddLabel(row, $"<b>{Kitchen.Dishes.Name(dish)}</b>   {Money.Format(price)}   <size=18>({vs}, {Money.Format(standard)})</size>", 640);
                var d = dish;
                AddButton(row, "-50p", 100, () => kitchen.RequestPriceChangeRpc(d, -50));
                AddButton(row, "-10p", 100, () => kitchen.RequestPriceChangeRpc(d, -10));
                AddButton(row, "+10p", 100, () => kitchen.RequestPriceChangeRpc(d, 10));
                AddButton(row, "+50p", 100, () => kitchen.RequestPriceChangeRpc(d, 50));
            }
        }

        private void BuildOrders()
        {
            var supplier = KegSupplier.Instance;
            if (supplier != null)
            {
                AddLabel(Row(44), $"<b>Brewery</b>   <size=18>{supplier.PendingDeliveries} keg(s) on the way · delivered to the back corridor · you can go up to {Money.Format(BarTill.Instance != null ? BarTill.Instance.OverdraftLimitPence : 0)} overdrawn for kegs</size>", 1200);
                foreach (var drink in new[] { DrinkType.Lager, DrinkType.Bitter, DrinkType.Cider })
                {
                    var row = Row(54);
                    AddLabel(row, $"{Drinks.Name(drink)} keg   {Money.Format(KegSupplier.KegPricePence(drink))}", 500);
                    var d = drink;
                    AddButton(row, "Order", 140, () => supplier.RequestOrderRpc(d), TabOn);
                }
            }

            var sink = GlassSink.Instance;
            if (sink != null)
            {
                Row(16);
                AddLabel(Row(44), $"<b>Glassware</b>   <size=18>you own {sink.Owned} · {sink.Clean} clean on the rack · {sink.Dirty} in the sink</size>", 1200);
                var row = Row(54);
                AddLabel(row, $"Box of {sink.GlassBoxSize} pint glasses   {Money.Format(sink.GlassBoxPricePence)}", 500);
                AddButton(row, "Buy", 140, () => sink.RequestBuyGlassesRpc(), TabOn);
            }

            var kitchen = Kitchen.Kitchen.Instance;
            if (kitchen != null)
            {
                Row(12);
                AddLabel(Row(40), $"<b>Cash and carry</b>   <size=18>{kitchen.PendingDeliveries} box(es) on the way · left out front: carry them to the kitchen fridge</size>", 1200);
                foreach (var dish in Kitchen.Dishes.All)
                {
                    var row = Row(48);
                    AddLabel(row, $"Box of {Kitchen.Dishes.BoxSize(dish)} {Kitchen.Dishes.Name(dish).ToLowerInvariant()}   {Money.Format(Kitchen.Dishes.BoxPrice(dish))}   <size=18>({kitchen.Stock(dish)} in the fridge)</size>", 640);
                    var d = dish;
                    AddButton(row, "Order", 140, () => kitchen.RequestOrderRpc(d), TabOn);
                }
            }
        }

        private void BuildEvents()
        {
            var schedule = EventSchedule.Instance;
            if (schedule == null) return;
            int today = DayClock.Instance != null ? StaffNames.WeekdayOf(DayClock.Instance.Day) : -1;
            AddLabel(Row(44), "Click to change a night. Costs are paid on the night; some need equipment (see the furniture catalogue).", 1200);
            for (int d = 0; d < 7; d++)
            {
                var night = schedule.ThemeFor(d);
                var row = Row(50);
                string cost = ThemeNights.CostPence(night) > 0 ? $"  <size=18>({Money.Format(ThemeNights.CostPence(night))})</size>" : "";
                AddLabel(row, $"{(d == today ? "<color=#ffd24d>> " : "")}<b>{StaffNames.Weekdays[d]}</b>{(d == today ? " (today)</color>" : "")}   {ThemeNights.Name(night)}{cost}", 640);
                int day = d;
                AddButton(row, "Change", 140, () => schedule.RequestCycleRpc(day), TabOn);
            }
        }

        private void BuildReviews()
        {
            var ledger = PubLedger.Instance;
            if (ledger == null) return;
            var reviews = ledger.Reviews;
            if (reviews.Count == 0)
            {
                AddLabel(Row(44), "<i>No reviews yet. Give people a night to remember (for the right reasons) and they'll write about it.</i>", 1200);
                return;
            }
            AddLabel(Row(44), $"<b>Average {ledger.AverageStars:0.0} / 5</b> from the last {reviews.Count} reviews.  <size=18>Today's reviews nudge your reputation up or down.</size>", 1200);
            for (int i = reviews.Count - 1, shown = 0; i >= 0 && shown < 12; i--, shown++)
            {
                var r = reviews[i];
                string colour = r.Stars >= 4 ? "#7fe07f" : r.Stars <= 2 ? "#ff8866" : "#ffd24d";
                AddLabel(Row(50), $"<color={colour}><b>{PubLedger.Stars(r.Stars)}</b></color>  <b>{r.Name}</b>  <size=17>day {r.Day}</size>\n<size=19><i>\"{r.Text}\"</i></size>", 1200);
            }
        }

        private void BuildAccounts()
        {
            var ledger = PubLedger.Instance;
            if (ledger == null) return;
            var history = ledger.History;
            if (history.Count == 0)
            {
                AddLabel(Row(44), "<i>No days on the books yet. Finish a day and the figures show up here.</i>", 1200);
                return;
            }

            // Last 7 days at a glance.
            int income = 0, costs = 0, served = 0, walkouts = 0, days = 0;
            for (int i = history.Count - 1; i >= 0 && days < 7; i--, days++)
            {
                income += history[i].Income; costs += history[i].Costs;
                served += history[i].Served; walkouts += history[i].Walkouts;
            }
            AddLabel(Row(44), $"<b>Last {days} days:</b>  income {Money.Format(income)} · costs {Money.Format(costs)} · " +
                           $"profit <b>{ProfitText(income - costs)}</b> · {served} pints · {walkouts} walk-outs", 1200);

            var head = Row(36);
            foreach (var (text, w) in Columns) AddLabel(head, $"<b>{text}</b>", w);
            for (int i = history.Count - 1, shown = 0; i >= 0 && shown < 10; i--, shown++)
            {
                var d = history[i];
                var row = Row(34);
                AddLabel(row, $"Day {d.Day}", Columns[0].width);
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
            go.GetComponent<LayoutElement>().preferredHeight = height;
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
