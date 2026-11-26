using System.Collections.Generic;
using System.Text;
using BarOwner.Bar;
using BarOwner.Building;
using BarOwner.Customers;
using BarOwner.Day;
using BarOwner.Economy;
using BarOwner.Staff;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.UI
{
    /// <summary>
    /// The at-a-glance pub panel (top right, [I] to hide): pints left on each line and spare kegs, how full the pub
    /// is against its capacity, how happy people are, glasses, staff, toilets and spills, plus "you need more X"
    /// warnings worked out from <see cref="PubCapacity"/>. It also raises the alerts nothing else knows about
    /// (keg low/dry, out of glasses, pub full, mood falling). Reads synced state only, so it works on every machine.
    /// </summary>
    public class PubStatusPanel : MonoBehaviour
    {
        [SerializeField] private GameObject panel;
        [SerializeField] private Text bodyText;
        [SerializeField] private float refreshSeconds = 0.5f;
        [SerializeField] private float lowKegPints = 5f;

        private bool _hidden;
        private float _nextRefresh;
        private readonly StringBuilder _sb = new();

        // Alert edge-detection (null = not seen yet, so joining never spams alerts).
        private readonly Dictionary<KegSocket, float> _lastPints = new();
        private bool? _outOfGlasses, _full, _grumpy;
        private readonly Dictionary<Kitchen.DishType, bool> _outOf = new();

        private const string Good = "#8fe388", Warn = "#ffcc55", Bad = "#ff6b5e", Dim = "#bfb4a0";

        private void Awake()
        {
            if (bodyText != null) bodyText.supportRichText = true;
            if (panel != null)
            {
                panel.SetActive(false);
                // Same rounded, warm-dark card as the rest of the HUD.
                if (panel.TryGetComponent(out Image card))
                {
                    card.sprite = PubUi.Rounded;
                    card.type = Image.Type.Sliced;
                    card.color = HudKit.PillDark;
                    var shadow = panel.AddComponent<Shadow>();
                    shadow.effectColor = new Color(0f, 0f, 0f, 0.25f);
                    shadow.effectDistance = new Vector2(0f, -4f);
                }
            }
        }

        private void Update()
        {
            var kb = Keyboard.current;
            if (Player.GameInput.Pressed(Player.GameAction.StatusPanel) && Cursor.lockState == CursorLockMode.Locked) _hidden = !_hidden;

            bool live = PubLedger.Instance != null && PubLedger.Instance.IsSpawned;
            if (panel != null) panel.SetActive(live && !_hidden && Cursor.lockState == CursorLockMode.Locked && !Games.Minigame.Active);
            if (!live || Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + refreshSeconds;

            bool open = DayClock.Instance != null && DayClock.Instance.Phase != PubPhase.Closed;
            string text = Build(open);
            if (bodyText != null && panel != null && panel.activeSelf)
            {
                bodyText.text = text;
                var rt = (RectTransform)panel.transform;
                rt.sizeDelta = new Vector2(rt.sizeDelta.x, bodyText.preferredHeight + 28f);
            }
        }

        private static string C(string colour, string s) => $"<color={colour}>{s}</color>";

        private string Build(bool open)
        {
            _sb.Clear();

            // ---- Beer
            _sb.Append(Loc.T("<b>ON TAP</b>\n"));
            bool anyLine = false;
            foreach (var s in KegSocket.All)
            {
                if (s == null || !s.IsSpawned) continue;
                anyLine = true;
                float pints = s.IsConnected ? s.Pints : 0f;
                string colour = pints <= 0.05f ? Bad : pints <= lowKegPints ? Warn : Good;
                string amount = !s.IsConnected ? Loc.T("no keg") : pints <= 0.05f ? Loc.T("EMPTY") : Loc.F("{0} pints", Mathf.FloorToInt(pints));
                // "1 · Landlord's Revenge: 14 pints ●●●○○" (line number, then what's on it).
                _sb.Append($"  {C(Dim, s.LineNumber.ToString())} {Drinks.Name(s.Drink)}: {C(colour, amount)}  {Meter(pints / Keg.Capacity, colour)}\n");
                CheckKeg(s, pints);
            }
            if (!anyLine) _sb.Append(C(Dim, Loc.T("  no beer lines yet\n")));

            var spares = new Dictionary<DrinkType, int>();
            foreach (var k in Keg.All)
                if (k != null && k.IsSpawned && !k.IsEmpty) spares[k.Drink] = spares.TryGetValue(k.Drink, out int n) ? n + 1 : 1;
            if (BarFridge.All.Count > 0 && PubLedger.Instance != null)
            {
                int bottles = PubLedger.Instance.TotalBottles;
                _sb.Append(Loc.F("  Bottles: {0}\n", C(bottles == 0 ? Bad : bottles < 12 ? Warn : Good, bottles.ToString())));
            }
            _sb.Append(Loc.T("  Spare kegs: "));
            if (spares.Count == 0) _sb.Append(C(Warn, Loc.T("none: order more on the laptop")));
            else
            {
                bool first = true;
                foreach (var kv in spares) { _sb.Append(first ? "" : ", ").Append($"{kv.Value} {Drinks.NameInText(kv.Key)}"); first = false; }
            }
            _sb.Append('\n');

            // ---- Customers
            int capacity = PubCapacity.Capacity;
            int inside = 0, unhappy = 0;
            float moodSum = 0f;
            foreach (var c in Customer.All)
            {
                if (c == null || !c.IsSpawned) continue;
                inside++;
                moodSum += c.Mood;
                if (c.Mood < 0.35f) unhappy++;
            }
            _sb.Append("\n<b>PUNTERS</b>\n");
            string fullColour = inside >= capacity ? Bad : inside >= capacity * 0.85f ? Warn : Good;
            _sb.Append(Loc.F("  In: {0}  {1}\n", C(fullColour, $"{inside} / {capacity}"), C(Dim, Loc.F("({0:0} m² of floor)", PubCapacity.Area))));
            if (inside > 0)
            {
                float mood = moodSum / inside;
                string word = mood >= 0.7f ? Loc.T("Loving it") : mood >= 0.5f ? Loc.T("Content") : mood >= 0.35f ? Loc.T("Grumbling") : Loc.T("Fed up");
                _sb.Append($"  Mood: {C(mood >= 0.5f ? Good : mood >= 0.35f ? Warn : Bad, word)}  {Meter(mood)}");
                if (unhappy > 0) _sb.Append(C(Bad, $"  {unhappy} unhappy"));
                _sb.Append('\n');
                Edge(ref _grumpy, open && mood < 0.4f, Loc.T("The mood's turning sour: check queues, glasses, toilets and prices"), AlertKind.Warning);
            }
            float rep = PubLedger.Instance.Reputation;
            _sb.Append(Loc.F("  Reputation: {0} {1}\n", C(Warn, Stars(rep)), C(Dim, $"({rep:0.0})")));
            Edge(ref _full, open && inside >= capacity, Loc.F("The pub's full ({0}): new punters are being turned away. Build more room!", capacity), AlertKind.Info);

            // ---- Behind the bar
            _sb.Append("\n<b>BAR</b>\n");
            if (GlassSink.Instance != null && GlassSink.Instance.IsSpawned)
            {
                int clean = GlassSink.Instance.Clean, dirty = GlassSink.Instance.Dirty;
                _sb.Append(Loc.F("  Glasses: {0}, {1}\n", C(clean == 0 ? Bad : clean < 4 ? Warn : Good, $"{clean} clean"), C(dirty > 6 ? Warn : Dim, $"{dirty} dirty")));
                Edge(ref _outOfGlasses, open && clean == 0, Loc.T("Out of clean glasses: wash up or buy a box"), AlertKind.Danger);
            }
            int bartenders = 0, otherStaff = 0;
            foreach (var w in StaffWorker.All)
            {
                if (w == null) continue;
                if (w.Role == StaffRole.Bartender) bartenders++; else otherStaff++;
            }
            _sb.Append(Loc.F("  Staff on: {0} behind the bar, {1} on the floor\n", bartenders, otherStaff));
            int spills = 0;
            foreach (var s in Spill.All) if (s != null) spills++;
            int dirtyLoos = ToiletCubicle.DirtyCount;
            if (spills > 0 || dirtyLoos > 0)
                _sb.Append("  ").Append(C(Warn, Loc.F("{0} spill{1}, {2} dirty loo{3}", spills, (spills == 1 ? "" : "s"), dirtyLoos, (dirtyLoos == 1 ? "" : "s")))).Append('\n');

            // ---- Kitchen
            var kitchen = Kitchen.Kitchen.Instance;
            if (kitchen != null && Kitchen.Kitchen.HasKitchen)
            {
                var orders = Kitchen.Kitchen.WaitingOrders();
                int plates = 0, cooking = 0, burning = 0;
                foreach (var f in Kitchen.FoodItem.All) if (f != null && f.IsSpawned && f.IsPlated && !f.Grabbable.IsHeld) plates++;
                foreach (var s in Kitchen.CookingStation.All)
                {
                    if (s == null || s.Dish == Kitchen.DishType.None) continue;
                    if (s.IsBurnt || s.Progress >= 1.3f) burning++; else cooking++;
                }
                int late = 0;
                foreach (var c in orders) if (c.FoodPatienceLeft < 0.4f) late++;
                _sb.Append("\n<b>KITCHEN</b>\n");
                _sb.Append(Loc.F("  Orders: {0}{1}  ·  cooking {2}{3}  ·  {4}\n", C(orders.Count == 0 ? Dim : late > 0 ? Bad : Good, orders.Count.ToString()), (late > 0 ? C(Bad, Loc.F(" ({0} waiting ages)", late)) : ""), cooking, (burning > 0 ? C(Bad, Loc.F(" · {0} burning!", burning)) : ""), (plates > 0 ? C(Warn, Loc.F("{0} plate{1} to take out", plates, (plates == 1 ? "" : "s"))) : C(Dim, Loc.T("no plates waiting")))));
                _sb.Append(Loc.T("  Fridge: "));
                bool firstDish = true;
                foreach (var d in Kitchen.Dishes.All)
                {
                    int n = kitchen.Stock(d);
                    _sb.Append(firstDish ? "" : ", ").Append(C(n == 0 ? Bad : n <= 3 ? Warn : Dim, $"{Kitchen.Dishes.Name(d).ToLowerInvariant()} {n}"));
                    firstDish = false;
                    bool outNow = n == 0;
                    bool? was = _outOf.TryGetValue(d, out bool w) ? w : null;
                    if (was.HasValue && !was.Value && outNow) PubAlerts.Raise(Loc.F("Out of {0}! Order a box (menu board)", Kitchen.Dishes.Name(d).ToLowerInvariant()), AlertKind.Warning);
                    _outOf[d] = outNow;
                }
                _sb.Append('\n');
            }

            // ---- What a pub this size needs
            int seats = 0;
            foreach (var _ in Placeable.AllSeats()) seats++;
            int toilets = 0;
            foreach (var t in ToiletCubicle.All) if (t != null && t.Usable) toilets++;
            int seatsWanted = PubCapacity.SeatsWanted, toiletsNeeded = PubCapacity.ToiletsNeeded;
            int barNeeded = PubCapacity.BarStaffFor(Mathf.Max(inside, open ? 0 : capacity));
            _sb.Append(Loc.F("\n<b>FOR {0} PEOPLE</b>\n", capacity));
            _sb.Append(Loc.F("  Seats: {0}  {1}\n", C(seats >= seatsWanted ? Good : Warn, $"{seats} / {seatsWanted}"), C(Dim, Loc.T("the rest stand"))));
            if (Progression.Has(Feature.Toilets)) _sb.Append(Loc.F("  Toilets: {0}\n", C(toilets >= toiletsNeeded ? Good : Bad, $"{toilets} / {toiletsNeeded}")));
            if (Progression.Has(Feature.Staff)) _sb.Append(Loc.F("  Bar staff: {0}\n", C(bartenders + 1 >= barNeeded ? Good : Warn, Loc.F("{0} + you / {1}", bartenders, barNeeded))));


            _sb.Append(C(Dim, "\n" + Loc.F("[{0}] hide", Player.GameInput.Label(Player.GameAction.StatusPanel))));
            return _sb.ToString();
        }

        private void CheckKeg(KegSocket s, float pints)
        {
            bool seen = _lastPints.TryGetValue(s, out float before);
            _lastPints[s] = pints;
            if (!seen || !s.IsConnected) return;
            string name = Drinks.Name(s.Drink);
            if (before > 0.05f && pints <= 0.05f) PubAlerts.Raise(Loc.F("The {0} has run dry: change the keg in the cellar", Drinks.NameInText(s.Drink)), AlertKind.Danger);
            else if (before > lowKegPints && pints <= lowKegPints) PubAlerts.Raise(Loc.F("{0} running low: {1} pints left", name, Mathf.FloorToInt(pints)), AlertKind.Warning);
        }

        /// <summary>Raise once when a condition becomes true (not on the first look, so joining doesn't spam).</summary>
        private static void Edge(ref bool? state, bool now, string message, AlertKind kind)
        {
            if (state.HasValue && !state.Value && now) PubAlerts.Raise(message, kind);
            state = now;
        }

        /// <summary>Five dots, lit to the level (the old "[||||||....]" read as code, not a gauge).</summary>
        private static string Meter(float t, string colour = Dim)
        {
            int filled = Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(t) * 5f), 0, 5);
            return $"<size=14>{C(colour, new string('●', filled))}<color=#ffffff22>{new string('●', 5 - filled)}</color></size>";
        }

        private static string Stars(float rep)
        {
            int full = Mathf.Clamp(Mathf.RoundToInt(rep), 0, 5);
            return new string('★', full) + "<color=#ffffff33>" + new string('★', 5 - full) + "</color>";
        }
    }
}
