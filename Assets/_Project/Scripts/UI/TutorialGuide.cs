using System;
using System.Collections.Generic;
using BarOwner.Bar;
using BarOwner.Building;
using BarOwner.Customers;
using BarOwner.Day;
using BarOwner.Decor;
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
    /// The guide through your first week (per player, on their own screen; everything it checks is synced, so in
    /// co-op it moves on whoever does the job).
    ///  - Day 1, "Opening night": a step-by-step tutorial in a card on the left (build the bar, fit it out, seats,
    ///    the cellar, the laptop, open up, serve, ring up, wash up, see the night out), a marker over whatever the
    ///    step is about, and the build-mode catalogue pointing at the right pieces.
    ///  - Each morning after (days 2-7): a card in the middle with what's opened up today, then the day's goals in
    ///    the left card (optional: nothing waits on them).
    ///  - Any day: one-off tips the first time something happens (a keg running low, a spill, trouble...).
    /// [F1] hides or shows the card; Settings → "Tutorial and tips" turns it all off. Made by PlayerHUD.
    /// </summary>
    public class TutorialGuide : MonoBehaviour
    {
        private static readonly Color Card = new(0.1f, 0.07f, 0.05f, 0.9f);
        private static readonly Color Gold = new(1f, 0.81f, 0.35f);
        private static readonly Color Cream = new(1f, 0.95f, 0.86f);
        private static readonly Color Dim = new(0.79f, 0.73f, 0.63f);
        private static readonly Color Green = new(0.49f, 0.88f, 0.54f);

        private Font _body, _display;
        private RectTransform _canvas;

        // ---------------------------------------------------------------- steps and goals

        private class Check
        {
            public string Label;
            public Func<bool> Done;
            public string Tab;
            public Func<FurnitureType, bool> Items;
        }

        private class Step
        {
            public string Title;
            public Func<string> Body;
            public Func<bool> Done;
            public Func<Vector3?> Target;
            public string Tab;                    // build-mode tab to point at
            public Func<FurnitureType, bool> Items; // build-mode items to point at
            public bool BeforeOpening;            // counts as done once the pub's been opened
            public Check[] Checks;
        }

        private List<Step> _dayOne;
        private Dictionary<int, Check[]> _goals;

        // ---------------------------------------------------------------- UI

        private RectTransform _card, _checkRoot, _pill;
        private Text _header, _title, _bodyText, _footer;
        private Image _progress;
        private readonly List<(Image box, Text label)> _checkRows = new();
        private RectTransform _marker, _arrow;
        private Text _markerText;
        private RectTransform _modal;
        private Text _modalTitle, _modalBody;
        private CanvasGroup _modalGroup;
        private RectTransform _tip;
        private Text _tipTitle, _tipBody;
        private CanvasGroup _tipGroup;

        // ---------------------------------------------------------------- state

        private bool _collapsed;
        private string _shownKey;
        private float _shownAt;
        private Vector3? _target;
        private float _nextTick;
        private int _lastDay = -1;
        private bool _introShown;
        private float _lookRoundUntil = 15f;
        private bool _goalsDoneAnnounced;
        private float _hideCardAt = -1f;
        private readonly Queue<(string title, string body, string button)> _modals = new();
        private bool _modalUp;
        private float _modalAt;
        private readonly Queue<(string title, string body)> _tips = new();
        private float _tipUntil = -1f, _tipAt;
        private float _nextTipCheck;
        private Camera[] _cameras = new Camera[16];

        // Things in the world, found now and then (not every frame).
        private float _nextFind;
        private Transform _rack, _sinkT, _till, _sign, _laptop, _lagerSocket;

        public static void Create(Transform canvas, Font body, Font display)
        {
            var go = new GameObject("TutorialGuide", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(canvas, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            var guide = go.AddComponent<TutorialGuide>();
            guide._canvas = (RectTransform)canvas;
            guide._body = body != null ? body : PubUi.Font;
            guide._display = display != null ? display : guide._body;
            guide.BuildUi();
            guide.BuildSteps();
        }

        // ================================================================ the tutorial

        private static bool BrewedOwn()
        {
            int own = 0;
            foreach (var r in Drinks.All) if (r.Serve != DrinkServe.Mixed) own++;
            return own > Drinks.Lines;
        }

        private void BuildSteps()
        {
            Func<FurnitureType, bool> counters = t => t == FurnitureType.BarCounter;
            Func<FurnitureType, bool> backBar = t => t == FurnitureType.BackBar || t == FurnitureType.BackBarPlain;
            Func<FurnitureType, bool> fittings = t => t == FurnitureType.TapLager || t == FurnitureType.Till || t == FurnitureType.GlassRack || t == FurnitureType.GlassSink;
            Func<FurnitureType, bool> seating = t => t == FurnitureType.Table || t == FurnitureType.Chair || t == FurnitureType.Stool;

            _dayOne = new List<Step>
            {
                new()
                {
                    Title = Loc.T("Have a look round"),
                    Body = () => Placeable.Count(FurnitureType.BarCounter) > 0
                        ? Loc.T("This is your pub. The bar's set up: a <b>lager tap</b>, the <b>till</b>, a <b>glass rack</b> and a <b>sink</b>. Have a wander.")
                        : Loc.T("This is your pub: an empty room for now. Have a wander, then we'll build a bar."),
                    Done = () => Time.time > _lookRoundUntil || Reached(Milestone.CellarVisited),
                    BeforeOpening = true,
                },
                new()
                {
                    Title = Loc.T("Build the bar"),
                    Body = () => BuildMode.IsActive
                        ? Loc.T("Open the <b>Bar</b> tab and pick <b>Bar counter</b>. Click and drag to lay a run of at least <b>3</b>. Customers order at the front; you work behind it. [Q] / [R] turn it.")
                        : Loc.T("Your pub's an empty room. Press [B] to go into build mode (only while you're closed)."),
                    Done = () => Placeable.Count(FurnitureType.BarCounter) >= 3,
                    Tab = "Bar", Items = counters, BeforeOpening = true,
                },
                new()
                {
                    Title = Loc.T("Add a back bar"),
                    Body = () => Loc.T("Every counter or back bar holds <b>one</b> thing on top. You'll need four spaces (tap, till, glass rack, sink), so put a <b>back bar</b> behind the counter, facing it."),
                    Done = () => Placeable.Count(FurnitureType.BarCounter) + Placeable.Count(FurnitureType.BackBar) + Placeable.Count(FurnitureType.BackBarPlain) >= 4,
                    Tab = "Bar", Items = backBar, BeforeOpening = true,
                },
                new()
                {
                    Title = Loc.T("Fit out the bar"),
                    Body = () => Loc.T("Click each one, then click a bar counter or back bar to put it on top."),
                    Done = () => Placeable.Any(FurnitureType.TapLager) && Placeable.Any(FurnitureType.Till)
                                 && Placeable.Any(FurnitureType.GlassRack) && Placeable.Any(FurnitureType.GlassSink),
                    Tab = "Bar", Items = fittings, BeforeOpening = true,
                    Checks = new[]
                    {
                        new Check { Label = Loc.T("Line 1 tap (on a counter)"), Done = () => Placeable.Any(FurnitureType.TapLager) },
                        new Check { Label = Loc.T("Till (on a counter)"), Done = () => Placeable.Any(FurnitureType.Till) },
                        new Check { Label = Loc.T("Glass rack"), Done = () => Placeable.Any(FurnitureType.GlassRack) },
                        new Check { Label = Loc.T("Glass-washing sink"), Done = () => Placeable.Any(FurnitureType.GlassSink) },
                    },
                },
                new()
                {
                    Title = Loc.T("Somewhere to sit"),
                    Body = () => Loc.T("Plenty of people want a seat with their pint. In the <b>Furniture</b> tab put down a <b>table</b> with a couple of <b>chairs</b> or <b>stools</b> facing it."),
                    Done = () => Placeable.Count(FurnitureType.Table) + Placeable.Count(FurnitureType.HighTable) >= 1
                                 && Placeable.Count(FurnitureType.Chair) + Placeable.Count(FurnitureType.Stool) >= 2,
                    Tab = "Furniture", Items = seating, BeforeOpening = true,
                    Checks = new[]
                    {
                        new Check { Label = Loc.T("A table"), Done = () => Placeable.Count(FurnitureType.Table) + Placeable.Count(FurnitureType.HighTable) >= 1 },
                        new Check { Label = Loc.T("Two chairs or stools"), Done = () => Placeable.Count(FurnitureType.Chair) + Placeable.Count(FurnitureType.Stool) >= 2 },
                    },
                },
                new()
                {
                    Title = Loc.T("Check the cellar"),
                    Body = () => Loc.T("Your beer's in the cellar, through the staff door and down the stairs. The kegs are already plugged in: go and have a look at the lager line."),
                    Done = () => Reached(Milestone.CellarVisited),
                    Target = () => Pos(_lagerSocket),
                    BeforeOpening = true,
                },
                new()
                {
                    Title = Loc.T("Open up!"),
                    Body = () => Loc.T("Ready? Flip the sign by the front door [E] to open. Customers start drifting in."),
                    Done = () => Reached(Milestone.Opened) || (DayClock.Instance != null && DayClock.Instance.Phase != PubPhase.Closed),
                    Target = () => Pos(_sign),
                },
                new()
                {
                    Title = Loc.T("Serve your first customer"),
                    Body = ServeBody,
                    Done = () => Reached(Milestone.FirstServe),
                    Target = ServeTarget,
                },
                new()
                {
                    Title = Loc.T("Ring it up"),
                    Body = () => Loc.T("They've paid: the cash is in your hand, not the till. Take it to the till and press [E] to ring it up."),
                    Done = () => Reached(Milestone.FirstRingUp) || TillRegister.All.Count == 0,
                    Target = () => Pos(_till),
                },
                new()
                {
                    Title = Loc.T("Clear the empties"),
                    Body = EmptiesBody,
                    Done = () => Reached(Milestone.FirstWash) || SinkFixture.All.Count == 0,
                    Target = EmptiesTarget,
                },
                new()
                {
                    Title = Loc.T("See out the night"),
                    Body = () => Loc.T("You've got it. Keep everyone served until closing: the bars over their heads show who's getting fed up. ") +
                                 Loc.T("Last orders ring at 22:45; when the last one's gone you'll get the day's figures. [I] shows the pub at a glance."),
                    Done = () => Progression.Day >= 2,
                },
            };

            _goals = new Dictionary<int, Check[]>
            {
                [2] = new[]
                {
                    new Check { Label = Loc.T("Build a toilet cubicle"), Done = () => Placeable.Any(FurnitureType.ToiletCubicle), Tab = "FitOut", Items = t => t == FurnitureType.ToiletCubicle },
                    new Check { Label = Loc.T("And a hand basin"), Done = () => Placeable.Any(FurnitureType.HandBasin), Tab = "FitOut", Items = t => t == FurnitureType.HandBasin },
                    new Check { Label = Loc.T("Add a second tap (line 2 or 3)"), Done = () => Placeable.Any(FurnitureType.TapBitter) || Placeable.Any(FurnitureType.TapCider), Tab = "Bar", Items = t => t == FurnitureType.TapBitter || t == FurnitureType.TapCider },
                    new Check { Label = Loc.T("Make it yours: build mode [B] (while closed)"), Done = () => BuildMode.EverOpened || Placeable.Count(FurnitureType.BarCounter) > 3, Tab = "Bar", Items = t => t == FurnitureType.BarCounter },
                    new Check { Label = Loc.T("More seats: four chairs or stools"), Done = () => Placeable.Count(FurnitureType.Chair) + Placeable.Count(FurnitureType.Stool) >= 4, Tab = "Furniture", Items = t => t == FurnitureType.Chair || t == FurnitureType.Stool },
                    new Check { Label = Loc.T("Open the laptop in the office [E]: orders, prices, staff"), Done = () => Reached(Milestone.LaptopOpened) },
                    new Check { Label = Loc.T("Brew your own drink (laptop: Drinks & prices)"), Done = BrewedOwn },
                    new Check { Label = Loc.T("Make it cosy: a bit of decor"), Done = AnyDecorOut, Tab = "Decor", Items = FurnitureCatalog.IsWallDecor },
                },
                [3] = new[]
                {
                    new Check { Label = Loc.T("Hire someone on pintr (laptop, or phone [P])"), Done = () => HiredAny(null) },
                    new Check { Label = Loc.T("Put a mic stand up (Decor tab)"), Done = () => DecorOut(DecorType.MicStand), Tab = "Decor" },
                    new Check { Label = Loc.T("Book a quiz night (laptop: Theme nights)"), Done = () => Events.EventSchedule.Instance != null && Events.EventSchedule.Instance.Booked(Events.ThemeNight.Quiz) },
                    new Check { Label = Loc.T("A porter too: they change kegs and wash up"), Done = () => HiredAny(StaffRole.Porter) },
                },
                [4] = new[]
                {
                    new Check { Label = Loc.T("Put in a game: dartboard, pool table or fruit machine"), Done = () => Placeable.Any(FurnitureType.Dartboard) || Placeable.Any(FurnitureType.PoolTable) || DecorOut(DecorType.FruitMachine),
                        Tab = "Furniture", Items = t => t == FurnitureType.Dartboard || t == FurnitureType.PoolTable },
                },
                [5] = new[]
                {
                    new Check { Label = Loc.T("Book karaoke, live music or the match (laptop: Theme nights)"), Done = () => Events.EventSchedule.Instance != null
                        && (Events.EventSchedule.Instance.Booked(Events.ThemeNight.Karaoke) || Events.EventSchedule.Instance.Booked(Events.ThemeNight.LiveMusic) || Events.EventSchedule.Instance.Booked(Events.ThemeNight.Sports)) },
                    new Check { Label = Loc.T("Get its kit: an amp for the band, a telly for the match (Decor tab)"), Done = () => DecorOut(DecorType.Television) || DecorOut(DecorType.Amplifier), Tab = "Decor" },
                    new Check { Label = Loc.T("Buy an upgrade (laptop: Upgrades)"), Done = () => ExpansionManager.IsUnlocked(ExpansionId.Trays) || ExpansionManager.IsUnlocked(ExpansionId.NightCleaner) },
                },
                [6] = new[]
                {
                    new Check { Label = Loc.T("A kitchen fridge"), Done = () => Placeable.Any(FurnitureType.KitchenFridge), Tab = "Kitchen", Items = t => t == FurnitureType.KitchenFridge },
                    new Check { Label = Loc.T("Something to cook on: fryer, grill or oven"), Done = () => Placeable.Any(FurnitureType.Fryer) || Placeable.Any(FurnitureType.Grill) || Placeable.Any(FurnitureType.Oven),
                        Tab = "Kitchen", Items = t => t == FurnitureType.Fryer || t == FurnitureType.Grill || t == FurnitureType.Oven },
                    new Check { Label = Loc.T("A kitchen pass for the orders"), Done = () => Placeable.Any(FurnitureType.KitchenPass), Tab = "Kitchen", Items = t => t == FurnitureType.KitchenPass },
                    new Check { Label = Loc.T("Order some food in (laptop: Orders)"), Done = FoodOrdered },
                    new Check { Label = Loc.T("Hire a chef"), Done = () => HiredAny(StaffRole.Chef) },
                },
                [7] = new[]
                {
                    new Check { Label = Loc.T("Close in some of your land with walls: a new room"), Done = RoomBuilder.AnyRoom, Tab = "Walls", Items = t => t == FurnitureType.Wall },
                    new Check { Label = Loc.T("Cut a doorway through to it"), Done = () => Placeable.Any(FurnitureType.Doorway), Tab = "Walls", Items = t => t == FurnitureType.Doorway },
                },
            };
        }

        // ---------------------------------------------------------------- serving: what to do next, by what's in your hand

        private static Customer Waiting()
        {
            Customer best = null;
            float bestPatience = float.MaxValue;
            foreach (var c in Customer.All)
                if (c != null && c.IsSpawned && c.WantsServing && !c.IsWaitingAtTable && c.Patience < bestPatience) { best = c; bestPatience = c.Patience; }
            return best;
        }

        private static PintGlass HeldGlass()
        {
            var held = PlayerInteractor.Local != null ? PlayerInteractor.Local.Held : null;
            return held != null ? held.GetComponent<PintGlass>() : null;
        }

        private string ServeBody()
        {
            var c = Waiting();
            var glass = HeldGlass();
            if (c == null && glass == null)
                return Loc.T("Get behind the bar. Customers queue at the front and wait to be served: the first one won't be long.");
            string who = c != null ? c.DisplayName.Split(' ')[0] : Loc.T("They");
            string drink = c != null ? Drinks.NameInText(c.WantsDrink) : "pint";
            if (glass == null) return Loc.F("{0} wants a {1}. Grab a clean glass from the glass rack [E].", who, drink);
            if (glass.IsDirty) return Loc.T("That glass is dirty. Put it in the sink [E] and take a clean one from the rack.");
            if (glass.Fill < 0.85f) return Loc.F("Hold [E] at the {0} tap to pour. Let go when it's near the top: a short pint gets sent back.", (c != null ? Drinks.NameInText(c.WantsDrink) : Loc.T("lager")));
            return Loc.F("Lovely. Take it to {0} and press [E] to hand it over.", who);
        }

        private Vector3? ServeTarget()
        {
            var c = Waiting();
            var glass = HeldGlass();
            if (glass == null) return c != null ? Pos(_rack) : null;
            if (glass.IsDirty) return Pos(_sinkT);
            if (glass.Fill < 0.85f)
            {
                DrinkType want = c != null ? c.WantsDrink : DrinkType.Lager;
                foreach (var tap in BeerTap.All) if (tap != null && tap.Drink == want) return tap.transform.position + Vector3.up * 0.4f;
                return null;
            }
            return c != null ? c.transform.position + Vector3.up * 2.1f : null;
        }

        private static PintGlass NearestEmpty()
        {
            var me = PlayerMotor.LocalPlayer;
            if (me == null) return null;
            PintGlass best = null;
            float bestD = float.MaxValue;
            foreach (var g in PintGlass.All)
            {
                if (g == null || !g.IsSpawned || !g.IsDirty || g.Grabbable == null || g.Grabbable.IsHeld) continue;
                float d = (g.transform.position - me.transform.position).sqrMagnitude;
                if (d < bestD) { bestD = d; best = g; }
            }
            return best;
        }

        private string EmptiesBody()
        {
            var glass = HeldGlass();
            if (glass != null && glass.IsDirty) return Loc.T("Drop it in the sink [E], then hold [E] at the sink to wash it. Clean glasses go back on the rack by themselves.");
            if (GlassSink.Instance != null && GlassSink.Instance.Dirty > 0) return Loc.T("There's a dirty glass in the sink: hold [E] at the sink to wash it.");
            if (NearestEmpty() != null) return Loc.T("Someone's finished and left their empty. Pick it up [E] and take it to the sink: you've only got so many glasses.");
            return Loc.T("Keep serving. When someone finishes, they leave an empty glass behind: you'll want to wash it, you've only got so many.");
        }

        private Vector3? EmptiesTarget()
        {
            var glass = HeldGlass();
            if ((glass != null && glass.IsDirty) || (GlassSink.Instance != null && GlassSink.Instance.Dirty > 0)) return Pos(_sinkT);
            var empty = NearestEmpty();
            return empty != null ? empty.transform.position + Vector3.up * 0.3f : null;
        }

        // ---------------------------------------------------------------- little checks

        private static bool Reached(Milestone m) => DayClock.Instance != null && DayClock.Instance.Reached(m);

        private static int LocalCash()
        {
            var me = PlayerMotor.LocalPlayer;
            var avatar = me != null ? me.GetComponent<PlayerAvatar>() : null;
            return avatar != null ? avatar.CashInHand : 0;
        }

        private static bool HiredAny(StaffRole? role)
        {
            var m = StaffManager.Instance;
            if (m == null || !m.IsSpawned) return false;
            foreach (var s in m.Hired) if (role == null || s.JobRole == role.Value) return true;
            return false;
        }

        private static bool DecorOut(DecorType type)
        {
            foreach (var d in DecorItem.All) if (d != null && d.IsSpawned && d.Type == type) return true;
            return false;
        }

        private static bool AnyDecorOut()
        {
            if (Placeable.AnyDecor()) return true;
            foreach (var t in FurnitureCatalog.All) if (FurnitureCatalog.IsWallDecor(t) && Placeable.Any(t)) return true;
            return false;
        }

        private static bool FoodOrdered()
        {
            var k = Kitchen.Kitchen.Instance;
            if (k == null || !k.IsSpawned) return false;
            if (k.PendingDeliveries > 0) return true;
            foreach (var d in Kitchen.Dishes.All) if (k.Stock(d) > 0) return true;
            return false;
        }

        private static Vector3? Pos(Transform t) => t != null ? t.position + Vector3.up * 0.5f : null;

        private void FindThings()
        {
            if (Time.unscaledTime < _nextFind) return;
            _nextFind = Time.unscaledTime + 1.5f;
            var rack = FindAnyObjectByType<GlassRack>();
            _rack = rack != null ? rack.transform : null;
            _sinkT = SinkFixture.All.Count > 0 && SinkFixture.All[0] != null ? SinkFixture.All[0].transform : null;
            _till = TillRegister.All.Count > 0 && TillRegister.All[0] != null ? TillRegister.All[0].transform : null;
            var sign = FindAnyObjectByType<OpenSign>();
            _sign = sign != null ? sign.transform : null;
            var laptop = FindAnyObjectByType<LaptopTerminal>();
            _laptop = laptop != null ? laptop.transform : null;
            _lagerSocket = null;
            foreach (var s in KegSocket.All)
                if (s != null && (_lagerSocket == null || s.Line == DrinkType.Lager)) { _lagerSocket = s.transform; if (s.Line == DrinkType.Lager) break; }
        }

        // ================================================================ update

        private void Update()
        {
            var kb = Keyboard.current;
            bool inGame = PlayerMotor.LocalPlayer != null && DayClock.Instance != null && DayClock.Instance.IsSpawned;
            if (!inGame || !GameSettings.Tips)
            {
                SetVisible(false);
                _lastDay = -1;
                return;
            }
            if (Player.GameInput.Pressed(Player.GameAction.Guide)) { _collapsed = !_collapsed; Audio.Sfx.Ui(Audio.Sfx.Click, 0.4f); }

            // Covered by a full-screen thing (laptop, phone, menus, a minigame): stay out of the way.
            bool covered = LaptopScreen.IsOpen || PhoneScreen.IsOpen || (GameMenus.AnyOpen && !BuildMode.IsActive) || Games.Minigame.Active;

            if (Time.unscaledTime >= _nextTick)
            {
                _nextTick = Time.unscaledTime + 0.2f;
                FindThings();
                CheckDay();
                Refresh();
                CheckCellar();
            }
            if (Time.unscaledTime >= _nextTipCheck) { _nextTipCheck = Time.unscaledTime + 1f; CheckTips(); }

            UpdateModal(kb, covered);
            UpdateTip(covered);
            bool cardOn = !covered && !_collapsed && _shownKey != null && !_modalUp && (_hideCardAt < 0f || Time.unscaledTime < _hideCardAt);
            _card.gameObject.SetActive(cardOn);
            _pill.gameObject.SetActive(!covered && _shownKey != null && !cardOn && !_modalUp);
            if (cardOn)
            {
                float t = (Time.unscaledTime - _shownAt) / 0.35f;
                float s = t < 1f ? Mathf.LerpUnclamped(0.94f, 1f, HudKit.Pop(t)) : 1f;
                _card.localScale = new Vector3(s, s, 1f);
            }
            UpdateMarker(!covered && !_modalUp && !_collapsed);
        }

        private void SetVisible(bool on)
        {
            if (_card.gameObject.activeSelf != on) _card.gameObject.SetActive(on);
            if (!on)
            {
                _pill.gameObject.SetActive(false);
                _marker.gameObject.SetActive(false);
                _modal.gameObject.SetActive(false);
                _tip.gameObject.SetActive(false);
                _modalUp = false;
                BuildMode.SetRecommendation(null, null);
            }
        }

        /// <summary>A new morning (or joining a game partway through the first week): queue what's new.</summary>
        private void CheckDay()
        {
            int day = Progression.Day;
            bool firstWeek = !Progression.EverythingUnlocked;
            if (_lastDay < 0)
            {
                // Just arrived in this game.
                _lastDay = day;
                if (firstWeek && day == 1 && !Reached(Milestone.Opened) && !_introShown)
                {
                    _introShown = true;
                    _lookRoundUntil = Time.time + 15f;
                    _modals.Enqueue((Loc.T("Welcome to your pub"),
                        Loc.T("Tonight's your opening night: a bar, a cellar of lager and £2,000 in the till. Each morning this week something new opens up.\n\n") +
                        Loc.T("The guide on the left takes you through it.\n\n") +
                        Loc.T("<size=19><color=#c9b9a0>[F1] hides the guide · Settings turns it off</color></size>"), Loc.T("Let's go")));
                }
                else if (firstWeek && day >= 2 && day <= Progression.LastUnlockDay && !GoalsDone(day))
                    QueueUnlockCard(day, reminder: true);
                return;
            }
            if (day == _lastDay) return;
            int previous = _lastDay;
            _lastDay = day;
            _goalsDoneAnnounced = false;
            _hideCardAt = -1f;
            if (!firstWeek) return;
            if (previous == 1 && day == 2)
                _modals.Enqueue((Loc.T("Opening night: done!"),
                    Loc.T("You built a bar, poured your first pints and saw the night out. Not bad for a first go.\n\n") +
                    Loc.T("From here the guide sets you a few goals each morning; they're optional, so play it your way. Here's what's new today..."), Loc.T("Next")));
            if (day <= Progression.LastUnlockDay) QueueUnlockCard(day, reminder: false);
            else if (day == Progression.LastUnlockDay + 1)
                _modals.Enqueue((Loc.T("The pub's all yours"),
                    Loc.T("That's the whole pub open: every room, every role, every night. From here it's the long game: the guide card now shows your pub goals, five tiers from the Local to Pub of the Year, with a reward from the brewery for each tier you finish.\n\n") +
                    Loc.T("<size=19><color=#c9b9a0>Settings → Tutorial and tips turns those off</color></size>"), Loc.T("Cheers")));
        }

        private void QueueUnlockCard(int day, bool reminder)
        {
            var features = Progression.NewOn(day);
            if (features.Count == 0) return;
            var sb = new System.Text.StringBuilder();
            foreach (var f in features)
            {
                if (f == Feature.Trouble || f == Feature.IdChecks)
                    sb.Append($"<color=#ff9a7a><b>{Progression.Name(f)}</b></color>\n");
                else sb.Append($"<color=#ffcf5a><b>{Progression.Name(f)}</b></color>\n");
                sb.Append(HudKit.KeyCaps(Progression.Blurb(f))).Append("\n\n");
            }
            sb.Append(Loc.F("<size=19><color=#c9b9a0>Today's goals are on the left. {0}</color></size>", (day < Progression.LastUnlockDay ? Loc.T("More opens up tomorrow.") : Loc.T("That's the last of it!"))));
            _modals.Enqueue((Loc.F("Day {0}: {1}", day, (reminder ? Loc.T("today's new bits") : Loc.T("new today"))), sb.ToString(), Loc.T("Got it")));
        }

        private bool GoalsDone(int day)
        {
            if (_goals == null || !_goals.TryGetValue(day, out var goals)) return true;
            foreach (var g in goals) if (!g.Done()) return false;
            return true;
        }

        /// <summary>Work out what the card should say right now.</summary>
        private void Refresh()
        {
            _target = null;
            int day = Progression.Day;
            if (Progression.EverythingUnlocked || day > Progression.LastUnlockDay) { BuildMode.SetRecommendation(null, null); RefreshPubGoals(); return; }
            if (day <= Progression.LastUnlockDay && RefreshKegChange()) return;
            if (day == 1) RefreshDayOne();
            else if (day <= Progression.LastUnlockDay && _goals.TryGetValue(day, out var goals)) RefreshGoals(day, goals);
            else { Show(null); BuildMode.SetRecommendation(null, null); }
        }

        private void RefreshDayOne()
        {
            bool opened = Reached(Milestone.Opened) || (DayClock.Instance != null && DayClock.Instance.Phase != PubPhase.Closed);
            int index = _dayOne.Count - 1;
            for (int i = 0; i < _dayOne.Count; i++)
            {
                var s = _dayOne[i];
                if (s.BeforeOpening && opened) continue;
                if (!s.Done()) { index = i; break; }
            }
            var step = _dayOne[index];
            BuildMode.SetRecommendation(step.Tab, step.Items);
            _target = step.Target?.Invoke();
            string header = Loc.F("OPENING NIGHT  ·  STEP {0} OF {1}", index + 1, _dayOne.Count);
            Show(step.Title, header, HudKit.KeyCaps(step.Body()), step.Checks, (index + 1f) / _dayOne.Count);
        }

        private void RefreshGoals(int day, Check[] goals)
        {
            Check next = null;
            int done = 0;
            foreach (var g in goals)
            {
                if (g.Done()) done++;
                else next ??= g;
            }
            BuildMode.SetRecommendation(next?.Tab, next?.Items);
            var features = Progression.NewOn(day);
            string news = features.Count > 0 ? Progression.Name(features[0]).ToUpperInvariant() : "";
            string header = Loc.F("DAY {0}  ·  NEW: {1}", day, news);
            if (next == null)
            {
                Show(Loc.T("All done for today"), header, Loc.T("That's today's goals ticked off. The rest of the day's yours."), goals, 1f);
                if (!_goalsDoneAnnounced)
                {
                    _goalsDoneAnnounced = true;
                    _hideCardAt = Time.unscaledTime + 8f;
                    Audio.Sfx.Ui(Audio.Sfx.Hired, 0.6f);
                }
                return;
            }
            Show(Loc.T("Today's goals"), header, Loc.T("<size=18><color=#c9b9a0>Optional: do them whenever suits.</color></size>"), goals, done / (float)goals.Length);
        }

        // ---------------------------------------------------------------- a line's run dry (any day of the first week)

        /// <summary>
        /// A tap's keg is empty: walk them through changing it (it's the first week's big physical job, and it can
        /// happen in the middle of anything). Returns true while it's showing.
        /// </summary>
        private bool RefreshKegChange()
        {
            KegSocket dry = null;
            foreach (var s in KegSocket.All)
                if (s != null && s.IsSpawned && !s.HasBeer && Drinks.Pours(s.Drink)) { dry = s; break; }
            if (dry == null) return false;

            string drink = Drinks.NameInText(dry.Drink);
            var held = PlayerInteractor.Local != null ? PlayerInteractor.Local.Held : null;
            var heldKeg = held != null ? held.GetComponent<Keg>() : null;
            string body;
            if (dry.IsConnected)
            {
                body = held == null
                    ? Loc.F("Nobody gets a {0} till it's changed. Go down to the cellar and unplug the empty {1} keg [E].", drink, drink)
                    : Loc.F("Put down what you're carrying, then unplug the empty {0} keg in the cellar [E].", drink);
                _target = Pos(dry.transform);
            }
            else if (heldKeg != null && heldKeg.Drink == dry.Drink && !heldKeg.IsEmpty)
            {
                body = Loc.F("Now plug it into the {0} line [E]. Put the empty in the empties cage: you get the deposit back.", drink);
                _target = Pos(dry.transform);
            }
            else
            {
                Keg spare = null;
                float best = float.MaxValue;
                var me = PlayerMotor.LocalPlayer;
                foreach (var k in Keg.All)
                {
                    if (k == null || !k.IsSpawned || k.Drink != dry.Drink || k.IsEmpty || (k.Grabbable != null && k.Grabbable.IsHeld)) continue;
                    float d = me != null ? (k.transform.position - me.transform.position).sqrMagnitude : 0f;
                    if (d < best) { best = d; spare = k; }
                }
                if (spare != null)
                {
                    body = Loc.F("Grab a full {0} keg [E] (spares live in the cellar, deliveries are left out front). It's heavy: you'll walk slower, and if you drop it on the stairs it'll roll.", drink);
                    _target = spare.transform.position + Vector3.up * 0.7f;
                }
                else
                {
                    body = Loc.F("No spare {0} kegs left. Order one on the office laptop (Orders): it's left out front for you to carry down.", drink);
                    _target = Pos(_laptop);
                }
            }
            BuildMode.SetRecommendation(null, null);
            Show(Loc.T("Change the keg"), Loc.F("THE {0} HAS RUN DRY", drink.ToUpperInvariant()), HudKit.KeyCaps(body));
            return true;
        }

        // ---------------------------------------------------------------- the long game: pub goals

        private void RefreshPubGoals()
        {
            var context = PubGoals.Now();
            var record = context.Record;
            int tier = PubGoals.CurrentTier(record);
            if (tier >= PubGoals.Tiers)
            {
                Show(Loc.T("Pub of the Year"), Loc.T("PUB GOALS  ·  ALL DONE"), Loc.T("Every goal ticked off. There's nothing left to prove: just keep the pints coming."), null, 1f);
                if (_hideCardAt < 0f) _hideCardAt = Time.unscaledTime + 10f;
                return;
            }
            var checks = new List<Check>();
            int done = 0, count = 0;
            for (int i = 0; i < PubGoals.All.Length; i++)
            {
                var g = PubGoals.All[i];
                if (g.Tier != tier) continue;
                count++;
                int index = i;
                bool ok = PubGoals.Done(record, index);
                if (ok) done++;
                string progress = ok ? "" : PubGoals.ProgressText(g, context);
                checks.Add(new Check
                {
                    Label = PubGoals.Label(g) + (progress.Length > 0 ? $"  <size=15><color=#c9b9a0>{progress}</color></size>" : ""),
                    Done = () => PubGoals.Done(PubGoals.Now().Record, index),
                });
            }
            Show(PubGoals.TierName(tier), Loc.F("PUB GOALS  ·  TIER {0} OF {1}", tier + 1, PubGoals.Tiers),
                Loc.F("<size=18><color=#c9b9a0>Ticked off at closing each night. Finish them all and the brewery sends {0}.</color></size>", Money.Format(PubGoals.RewardPence(tier))),
                checks.ToArray(), count > 0 ? done / (float)count : 0f);
        }

        // ---------------------------------------------------------------- the card

        private void Show(string title, string header = null, string body = null, Check[] checks = null, float progress = 0f)
        {
            string key = title == null ? null : title + "|" + header;
            if (key != _shownKey)
            {
                if (_shownKey != null && key != null) Audio.Sfx.Ui(Audio.Sfx.Hired, 0.45f); // the last step's done
                _shownKey = key;
                _shownAt = Time.unscaledTime;
            }
            if (title == null) return;
            _header.text = header;
            _title.text = title;
            _bodyText.text = body;
            _progress.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(progress), 1f);

            int n = checks?.Length ?? 0;
            while (_checkRows.Count < n) _checkRows.Add(MakeCheckRow());
            for (int i = 0; i < _checkRows.Count; i++)
            {
                var (box, label) = _checkRows[i];
                bool on = i < n;
                if (box.transform.parent.gameObject.activeSelf != on) box.transform.parent.gameObject.SetActive(on);
                if (!on) continue;
                bool ok = checks[i].Done();
                box.color = ok ? Green : new Color(1f, 1f, 1f, 0.15f);
                label.text = ok ? $"<color=#9fdca6>{HudKit.KeyCaps(checks[i].Label)}</color>" : HudKit.KeyCaps(checks[i].Label);
            }
            _checkRoot.gameObject.SetActive(n > 0);
        }

        // ---------------------------------------------------------------- marker

        private void UpdateMarker(bool allowed)
        {
            Camera cam = ActiveCamera();
            if (!allowed || !_target.HasValue || cam == null) { _marker.gameObject.SetActive(false); return; }
            Vector3 world = _target.Value;
            Vector3 sp = cam.WorldToScreenPoint(world);
            bool behind = sp.z < 0f;
            if (behind) { sp.x = Screen.width - sp.x; sp.y = Screen.height - sp.y; }
            const float margin = 70f;
            bool off = behind || sp.x < margin || sp.x > Screen.width - margin || sp.y < margin || sp.y > Screen.height - margin;
            Vector2 centre = new(Screen.width * 0.5f, Screen.height * 0.5f);
            Vector2 p = sp;
            if (off)
            {
                Vector2 dir = (p - centre);
                if (behind && dir.sqrMagnitude < 1f) dir = Vector2.down;
                dir.Normalize();
                float sx = (Screen.width * 0.5f - margin) / Mathf.Max(0.0001f, Mathf.Abs(dir.x));
                float sy = (Screen.height * 0.5f - margin) / Mathf.Max(0.0001f, Mathf.Abs(dir.y));
                p = centre + dir * Mathf.Min(sx, sy);
                _arrow.gameObject.SetActive(true);
                _arrow.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f);
            }
            else _arrow.gameObject.SetActive(false);

            RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform, p, null, out var local);
            _marker.gameObject.SetActive(true);
            _marker.anchoredPosition = local;
            float bob = off ? 0f : Mathf.Sin(Time.unscaledTime * 4f) * 6f;
            _marker.GetChild(0).localPosition = new Vector3(0f, bob, 0f);
            var me = PlayerMotor.LocalPlayer;
            float metres = me != null ? Vector3.Distance(me.transform.position, world) : 0f;
            _markerText.text = metres >= 2f ? $"{metres:0} m" : "";
        }

        private Camera ActiveCamera()
        {
            if (Camera.allCamerasCount > _cameras.Length) _cameras = new Camera[Camera.allCamerasCount + 8];
            int n = Camera.GetAllCameras(_cameras);
            Camera best = null;
            for (int i = 0; i < n; i++)
            {
                var c = _cameras[i];
                if (c == null || !c.isActiveAndEnabled || c.targetTexture != null) continue;
                if (best == null || c.depth > best.depth) best = c;
            }
            return best;
        }

        // ---------------------------------------------------------------- the big card in the middle

        private void UpdateModal(Keyboard kb, bool covered)
        {
            if (!_modalUp)
            {
                // Wait for a clear screen (and for the day's report to be read).
                if (_modals.Count == 0 || covered || PlayerHUD.ReportShowing || BuildMode.IsActive) { _modal.gameObject.SetActive(false); return; }
                var (title, body, button) = _modals.Dequeue();
                _modalTitle.text = title;
                _modalBody.text = body;
                _modalButtonText.text = $"[Enter]  {button}";
                _modalUp = true;
                _modalAt = Time.unscaledTime;
                _modal.gameObject.SetActive(true);
                Audio.Sfx.Ui(Audio.Sfx.ServiceBell, 0.5f);
            }
            if (covered) { _modal.gameObject.SetActive(false); return; }
            _modal.gameObject.SetActive(true);
            float t = (Time.unscaledTime - _modalAt) / 0.4f;
            _modalGroup.alpha = Mathf.Clamp01(t * 2f);
            float s = t < 1f ? Mathf.LerpUnclamped(0.9f, 1f, HudKit.Pop(t)) : 1f;
            _modal.localScale = new Vector3(s, s, 1f);
            bool go = kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame);
            if (go && Time.unscaledTime - _modalAt > 0.4f)
            {
                _modalUp = false;
                _modal.gameObject.SetActive(false);
                Audio.Sfx.Ui(Audio.Sfx.Click, 0.5f);
                _shownAt = Time.unscaledTime; // the card pops back in
            }
        }

        // ---------------------------------------------------------------- one-off tips

        private void Tip(string id, string title, string body)
        {
            string key = "bo.tip." + id;
            if (PlayerPrefs.GetInt(key, 0) == 1) return;
            PlayerPrefs.SetInt(key, 1);
            PlayerPrefs.Save();
            _tips.Enqueue((title, HudKit.KeyCaps(body)));
        }

        private void CheckTips()
        {
            var clock = DayClock.Instance;
            bool serving = clock != null && clock.IsServing;
            foreach (var s in KegSocket.All)
            {
                if (s == null || !s.IsSpawned || !s.IsConnected) continue;
                if (s.Pints < 12f && s.Pints > 0.01f)
                    Tip("kegLow", Loc.T("Running low"), Loc.F("The {0} keg's nearly out. Order another on the laptop (Orders): it's left out front. Carry it down to the cellar, unplug the old one [E] and plug the new one in [E]. Empties go in the cage for your deposit back.", Drinks.NameInText(s.Drink)));
                else if (s.Pints <= 0.01f)
                    Tip("kegEmpty", Loc.T("A keg's run dry"), Loc.F("The {0} line's empty: nobody gets one till you change the keg. There's a spare in the cellar; more come from the laptop (Orders).", Drinks.NameInText(s.Drink)));
            }
            var sink = GlassSink.Instance;
            if (serving && sink != null && sink.IsSpawned && sink.Clean == 0 && sink.Owned > 0)
                Tip("noGlasses", Loc.T("Out of clean glasses"), Loc.T("Nothing left on the rack! Collect the empties and wash them at the sink, or buy another box on the laptop (Orders)."));
            if (Spill.All.Count > 0) Tip("spill", Loc.T("Beer on the floor"), Loc.T("Someone's spilt their pint. Look at the puddle and hold [E] to mop it: mess puts people off."));
            if (ToiletCubicle.DirtyCount > 0) Tip("loo", Loc.T("The loos are grim"), Loc.T("Look at a cubicle and hold [E] to give it a clean. A cleaner (staff) or the night cleaner (upgrade) can do it for you."));
            foreach (var c in Customer.All)
                if (c != null && c.IsSpawned && c.IsTroublemaker) { Tip("trouble", Loc.T("Trouble!"), Loc.T("Someone's kicking off. Look at them and press [E] to chuck them out before the room turns on you. Bouncers do it for you later.")); break; }
            if (MessagesApp.Unread() > 0) Tip("text", Loc.T("A text on the pub phone"), Loc.T("One of your staff has texted. Press [P] for your phone (or use Messages on the laptop)."));
            if (serving && Progression.Day >= 2 && Progression.Has(Feature.Toilets))
                foreach (var c in Customer.All)
                    if (c != null && c.IsSpawned && c.State == CustomerState.UsingToilet) { Tip("looQueue", Loc.T("Nature calls"), Loc.T("From today your customers need the loo. Too few toilets and they queue, moan and leave early: about one cubicle for every 20 people.")); break; }
            if (LocalCash() > 0) Tip("cash", Loc.T("Cash in hand"), Loc.T("Customers pay whoever served them. Ring it up at the till [E] when you can: it's banked at closing anyway, but you can't spend it till then."));
        }

        private void UpdateTip(bool covered)
        {
            if (_tipUntil < 0f || Time.unscaledTime > _tipUntil)
            {
                if (_tips.Count > 0 && !covered && !_modalUp)
                {
                    var (title, body) = _tips.Dequeue();
                    _tipTitle.text = title;
                    _tipBody.text = body;
                    _tipAt = Time.unscaledTime;
                    _tipUntil = Time.unscaledTime + 11f;
                    Audio.Sfx.Ui(Audio.Sfx.Text, 0.5f);
                }
                else { _tip.gameObject.SetActive(false); return; }
            }
            _tip.gameObject.SetActive(!covered);
            float age = Time.unscaledTime - _tipAt, left = _tipUntil - Time.unscaledTime;
            float slide = Mathf.Clamp01(Mathf.Min(age / 0.35f, left / 0.35f));
            _tip.anchoredPosition = new Vector2(Mathf.Lerp(460f, -24f, 1f - (1f - slide) * (1f - slide)), -40f);
            _tipGroup.alpha = slide;
        }

        // ---------------------------------------------------------------- noticing things only you can see

        private bool _cellarSent;

        private void CheckCellar()
        {
            if (_cellarSent || Reached(Milestone.CellarVisited) || Progression.EverythingUnlocked) return;
            var me = PlayerMotor.LocalPlayer;
            if (me == null) return;
            foreach (var s in KegSocket.All)
                if (s != null && (s.transform.position - me.transform.position).sqrMagnitude < 9f)
                {
                    _cellarSent = true;
                    DayClock.Instance?.RequestReachRpc(Milestone.CellarVisited);
                    return;
                }
        }

        // ================================================================ building the UI

        private Text _modalButtonText;

        private Text Label(Transform parent, string text, int size, Color colour, FontStyle style = FontStyle.Normal, Font font = null)
        {
            var go = new GameObject("Text", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.font = font != null ? font : _body;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = colour;
            t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            t.text = text;
            HudKit.Soften(t);
            return t;
        }

        private static RectTransform Column(string name, Transform parent, int spacing, RectOffset padding)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            var layout = go.AddComponent<VerticalLayoutGroup>();
            layout.spacing = spacing;
            layout.padding = padding;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            return rt;
        }

        private static Image Panel(RectTransform rt, Color colour)
        {
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = PubUi.Rounded;
            img.type = Image.Type.Sliced;
            img.color = colour;
            img.raycastTarget = false;
            var artPanel = UiArt.Get(a => a.pill);
            if (artPanel != null) { img.sprite = artPanel; img.color = new Color(1f, 1f, 1f, colour.a); img.pixelsPerUnitMultiplier = 1.4f; }
            var sh = rt.gameObject.AddComponent<Shadow>();
            sh.effectColor = new Color(0f, 0f, 0f, 0.35f);
            sh.effectDistance = new Vector2(0f, -5f);
            return img;
        }

        private void BuildUi()
        {
            // The card (left, below the alerts).
            _card = Column("GuideCard", transform, 8, new RectOffset(26, 24, 18, 18));
            _card.anchorMin = _card.anchorMax = new Vector2(0f, 0.5f);
            _card.pivot = new Vector2(0f, 1f);
            _card.anchoredPosition = new Vector2(24f, 70f);
            _card.sizeDelta = new Vector2(450f, 0f);
            var fit = _card.gameObject.AddComponent<ContentSizeFitter>();
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            Panel(_card, Card);
            // A gold strip down the left edge.
            var strip = PubUi.Img(_card, "Accent", new Vector2(9f, 0f), new Vector2(5f, 0f), Gold, PubUi.RoundedSmall, new Vector2(0f, 0.5f));
            strip.rectTransform.anchorMin = new Vector2(0f, 0f);
            strip.rectTransform.anchorMax = new Vector2(0f, 1f);
            strip.rectTransform.offsetMin = new Vector2(8f, 14f);
            strip.rectTransform.offsetMax = new Vector2(13f, -14f);
            strip.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;

            _header = Label(_card, "", 15, Gold, FontStyle.Bold);
            _title = Label(_card, "", 30, Cream, FontStyle.Normal, _display);
            // Progress bar.
            var bar = new GameObject("Progress", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            bar.transform.SetParent(_card, false);
            bar.GetComponent<LayoutElement>().preferredHeight = 6f;
            var barImg = bar.GetComponent<Image>();
            barImg.sprite = PubUi.RoundedSmall;
            barImg.type = Image.Type.Sliced;
            barImg.color = new Color(1f, 1f, 1f, 0.12f);
            _progress = PubUi.Img(bar.transform, "Fill", Vector2.zero, Vector2.zero, Gold, PubUi.RoundedSmall);
            var prt = _progress.rectTransform;
            prt.anchorMin = Vector2.zero;
            prt.anchorMax = new Vector2(0.1f, 1f);
            prt.offsetMin = prt.offsetMax = Vector2.zero;
            prt.pivot = new Vector2(0f, 0.5f);

            _bodyText = Label(_card, "", 20, Cream);
            _bodyText.lineSpacing = 1.05f;
            _checkRoot = Column("Checks", _card, 4, new RectOffset(4, 0, 2, 2));
            _footer = Label(_card, Loc.T("[F1] hide the guide"), 14, Dim);
            _footer.text = HudKit.KeyCaps(Loc.T("[F1] hide the guide"));

            // Collapsed: a little pill.
            var pillText = Label(transform, HudKit.KeyCaps(Loc.T("[F1] Guide")), 16, Cream);
            pillText.rectTransform.anchorMin = pillText.rectTransform.anchorMax = new Vector2(0f, 0.5f);
            pillText.rectTransform.pivot = new Vector2(0f, 1f);
            pillText.rectTransform.anchoredPosition = new Vector2(24f, 70f);
            _pill = HudKit.Pillify(pillText, HudKit.PillDark, new Vector2(16f, 8f));

            // Marker: a gold diamond with the distance under it, and an arrow round the screen edge.
            _marker = PubUi.Box("GuideMarker", transform, Vector2.zero, new Vector2(60f, 80f));
            var markerInner = PubUi.Box("Inner", _marker, Vector2.zero, new Vector2(60f, 80f));
            var ring = PubUi.Img(markerInner, "Ring", new Vector2(0f, 8f), new Vector2(40f, 40f), new Color(0f, 0f, 0f, 0.45f), PubUi.Circle);
            ring.type = Image.Type.Simple;
            var dot = PubUi.Img(markerInner, "Dot", new Vector2(0f, 8f), new Vector2(24f, 24f), Gold, PubUi.RoundedSmall);
            dot.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            var bang = Label(markerInner, "!", 20, new Color(0.3f, 0.18f, 0.03f), FontStyle.Bold, _display);
            bang.alignment = TextAnchor.MiddleCenter;
            bang.rectTransform.sizeDelta = new Vector2(24f, 24f);
            bang.rectTransform.anchoredPosition = new Vector2(0f, 8f);
            _markerText = Label(markerInner, "", 15, Cream, FontStyle.Bold);
            _markerText.alignment = TextAnchor.MiddleCenter;
            _markerText.rectTransform.sizeDelta = new Vector2(90f, 22f);
            _markerText.rectTransform.anchoredPosition = new Vector2(0f, -26f);
            _arrow = PubUi.Box("Arrow", _marker, new Vector2(0f, 8f), new Vector2(60f, 60f));
            var tipA = PubUi.Img(_arrow, "Point", new Vector2(0f, 30f), new Vector2(16f, 16f), Gold, PubUi.RoundedSmall);
            tipA.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            _marker.gameObject.SetActive(false);

            // The big card in the middle.
            // Padding keeps everything inside the frame's stitching (HudKit.FrameInset); plain cards need less.
            int pad = HudKit.FrameSprite != null ? Mathf.CeilToInt(HudKit.FrameInset) : 40;
            _modal = Column("GuideModal", transform, 14, new RectOffset(pad + 4, pad + 4, pad - 6, pad - 10));
            _modal.anchorMin = _modal.anchorMax = new Vector2(0.5f, 0.5f);
            _modal.pivot = new Vector2(0.5f, 0.5f);
            _modal.anchoredPosition = new Vector2(0f, 30f);
            _modal.sizeDelta = new Vector2(680f + pad * 2f, 0f);
            var mfit = _modal.gameObject.AddComponent<ContentSizeFitter>();
            mfit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var modalImg = Panel(_modal, new Color(0.12f, 0.085f, 0.06f, 0.97f));
            HudKit.Frame(modalImg);
            _modalGroup = _modal.gameObject.AddComponent<CanvasGroup>();
            _modalGroup.blocksRaycasts = false;
            _modalTitle = Label(_modal, "", 44, Cream, FontStyle.Normal, _display);
            _modalTitle.alignment = TextAnchor.MiddleCenter;
            _modalBody = Label(_modal, "", 21, Cream);
            _modalBody.lineSpacing = 1.08f;
            _modalButtonText = Label(_modal, "", 22, Gold, FontStyle.Bold);
            _modalButtonText.alignment = TextAnchor.MiddleCenter;
            _modal.gameObject.SetActive(false);

            // Tips (right, sliding in).
            _tip = Column("GuideTip", transform, 6, new RectOffset(22, 22, 16, 16));
            _tip.anchorMin = _tip.anchorMax = new Vector2(1f, 0.5f);
            _tip.pivot = new Vector2(1f, 0.5f);
            _tip.sizeDelta = new Vector2(420f, 0f);
            var tfit = _tip.gameObject.AddComponent<ContentSizeFitter>();
            tfit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            Panel(_tip, Card);
            _tipGroup = _tip.gameObject.AddComponent<CanvasGroup>();
            _tipGroup.blocksRaycasts = false;
            var tipHead = Label(_tip, Loc.T("TIP"), 14, Gold, FontStyle.Bold);
            tipHead.text = Loc.T("TIP");
            _tipTitle = Label(_tip, "", 24, Cream, FontStyle.Normal, _display);
            _tipBody = Label(_tip, "", 18, Cream);
            _tip.gameObject.SetActive(false);

            _card.gameObject.SetActive(false);
            _pill.gameObject.SetActive(false);
        }

        private (Image, Text) MakeCheckRow()
        {
            var row = new GameObject("Check", typeof(RectTransform));
            row.transform.SetParent(_checkRoot, false);
            var layout = row.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 10f;
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            var boxGo = new GameObject("Box", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            boxGo.transform.SetParent(row.transform, false);
            var le = boxGo.GetComponent<LayoutElement>();
            le.preferredWidth = le.preferredHeight = 16f;
            le.minWidth = 16f;
            var box = boxGo.GetComponent<Image>();
            box.sprite = PubUi.RoundedSmall;
            box.type = Image.Type.Sliced;
            box.raycastTarget = false;
            var label = Label(row.transform, "", 18, Cream);
            label.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            return (box, label);
        }
    }
}
