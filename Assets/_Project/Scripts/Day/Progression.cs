using System.Collections.Generic;
using BarOwner.Bar;
using BarOwner.Building;
using BarOwner.Decor;
using BarOwner.Staff;
using BarOwner.Localization;

namespace BarOwner.Day
{
    /// <summary>Things the pub grows into over the first week (see <see cref="Progression"/>).</summary>
    public enum Feature : byte
    {
        Basics,        // day 1: the bar, lager, somewhere to sit
        MoreDrinks,    // lines 2 and 3 (bitter and cider to start), and brewing your own drinks
        Toilets,       // cubicles, hand basins; customers start needing the loo
        Decor,         // decor, wall decor, comfier seating, floor and wall finishes, display boards
        Trouble,       // rowdy drunks who kick off
        Staff,         // pintr, staff texts, the rota (bar staff and porters)
        QuizNight,     // the theme nights app (quizzes only) and the mic stand
        IdChecks,      // under-18s with fake IDs turn up
        Games,         // darts, pool, the fruit machine
        ThemeNights,   // karaoke, live music and the match; the telly and amp
        MoreStaff,     // bouncers, cleaners, waiters
        Upgrades,      // night cleaner, glass trays, the glasswasher
        Kitchen,       // the kitchen, food, chefs
        Building,      // walls and rooms on your land, beer gardens
    }

    /// <summary>
    /// The first week: a new pub starts small (day 1 is the bar, lager and a few seats) and opens up a bit more each
    /// morning, so nobody's buried under every system at once. Everything follows from the day on the synced clock
    /// (the same on every machine, saved with the pub); a pub started with "skip the tutorial" (and every pub saved
    /// before this existed) has everything from the start.
    /// </summary>
    public static class Progression
    {
        public const int LastUnlockDay = 7;

        public static int UnlockDay(Feature f) => f switch
        {
            Feature.Basics => 1,
            // (Days 1-3 are the demo: they carry the pub's big moments, chucking out, a keg change, a quiz, fake IDs.)
            Feature.MoreDrinks or Feature.Toilets or Feature.Decor or Feature.Trouble => 2,
            Feature.Staff or Feature.QuizNight or Feature.IdChecks => 3,
            Feature.Games => 4,
            Feature.ThemeNights or Feature.MoreStaff or Feature.Upgrades => 5,
            Feature.Kitchen => 6,
            _ => 7,
        };

        public static int Day => DayClock.Instance != null ? DayClock.Instance.Day : 1;
        public static bool EverythingUnlocked => DayClock.Instance == null || DayClock.Instance.EverythingUnlocked;

        /// <summary>Is this part of the game open yet?</summary>
        public static bool Has(Feature f) => EverythingUnlocked || Day >= UnlockDay(f);

        /// <summary>Still learning the ropes (day-by-day unlocks in play): the guide and day goals show.</summary>
        public static bool InFirstWeek => !EverythingUnlocked && Day <= LastUnlockDay;

        // ---------------------------------------------------------------- what needs what

        public static Feature For(FurnitureType t) => t switch
        {
            FurnitureType.BarCounter or FurnitureType.BackBar or FurnitureType.BackBarPlain or FurnitureType.TapLager or FurnitureType.Till
                or FurnitureType.GlassRack or FurnitureType.GlassSink or FurnitureType.Table or FurnitureType.Chair
                or FurnitureType.Stool or FurnitureType.HighTable or FurnitureType.OfficeDesk => Feature.Basics,
            FurnitureType.TapBitter or FurnitureType.TapCider or FurnitureType.BarFridge or FurnitureType.SpiritsBar => Feature.MoreDrinks,
            FurnitureType.ToiletCubicle or FurnitureType.HandBasin => Feature.Toilets,
            FurnitureType.Sofa or FurnitureType.Bench or FurnitureType.CoffeeTable => Feature.Decor,
            FurnitureType.StaffBoard or FurnitureType.OrderBoard or FurnitureType.EventsBoard or FurnitureType.PriceBoard
                or FurnitureType.CatalogueBoard or FurnitureType.UpgradesBoard => Feature.Decor,
            FurnitureType.Dartboard or FurnitureType.PoolTable => Feature.Games,
            FurnitureType.Glasswasher => Feature.Upgrades,
            _ when FurnitureCatalog.IsKitchen(t) => Feature.Kitchen,
            FurnitureType.Wall or FurnitureType.Doorway or FurnitureType.Window or FurnitureType.HalfWall
                or FurnitureType.WindowSaloon or FurnitureType.WindowLounge or FurnitureType.PicnicTable => Feature.Building,
            _ when FurnitureCatalog.IsWallDecor(t) => Feature.Decor,
            _ => Feature.Basics,
        };

        public static Feature For(DecorType t) => t switch
        {
            DecorType.FruitMachine => Feature.Games,
            DecorType.MicStand => Feature.QuizNight,
            DecorType.Television or DecorType.Amplifier => Feature.ThemeNights,
            _ => Feature.Decor,
        };

        public static Feature For(DrinkType d) => d == DrinkType.Lager ? Feature.Basics : Feature.MoreDrinks;

        public static Feature For(StaffRole r) => r switch
        {
            StaffRole.Bartender or StaffRole.Porter => Feature.Staff,
            StaffRole.Chef => Feature.Kitchen,
            _ => Feature.MoreStaff,
        };

        public static bool Has(FurnitureType t) => Has(For(t));
        public static bool Has(DecorType t) => Has(For(t));
        public static bool Has(DrinkType d) => Has(For(d));
        public static bool Has(StaffRole r) => Has(For(r)) && Has(Feature.Staff);

        /// <summary>"Unlocks on day 3" for a locked thing.</summary>
        public static string LockedText(Feature f) => Loc.F("Unlocks on day {0}", UnlockDay(f));

        /// <summary>A short name for the feature (the unlock card, locked pages).</summary>
        public static string Name(Feature f) => f switch
        {
            Feature.Basics => Loc.T("The bar"),
            Feature.MoreDrinks => Loc.T("More drinks, and your own"),
            Feature.Toilets => Loc.T("Toilets"),
            Feature.Decor => Loc.T("Decor and comfy seats"),
            Feature.Staff => Loc.T("Staff"),
            Feature.Trouble => Loc.T("Trouble"),
            Feature.Games => Loc.T("Pub games"),
            Feature.IdChecks => Loc.T("ID checks"),
            Feature.QuizNight => Loc.T("Quiz night"),
            Feature.ThemeNights => Loc.T("More theme nights"),
            Feature.MoreStaff => Loc.T("More staff roles"),
            Feature.Upgrades => Loc.T("Upgrades"),
            Feature.Kitchen => Loc.T("The kitchen"),
            _ => Loc.T("Building on your land"),
        };

        /// <summary>What it means for you (the morning's unlock card).</summary>
        public static string Blurb(Feature f) => f switch
        {
            Feature.MoreDrinks => Loc.T("Taps for lines 2 and 3 in build mode (Bar tab): bitter and cider to start. And brew your own on the laptop (Drinks & prices): name it, pick a style and strength, order a keg and plug it into any line. Customers only order what's on tap."),
            Feature.Toilets => Loc.T("From today your punters need the loo. Build a toilet cubicle and a hand basin (Fit-out tab) or they'll moan and leave early."),
            Feature.Decor => Loc.T("Decor, wall decor, sofas and benches, floor and wall finishes, and display boards: a nicer room keeps people longer."),
            Feature.Staff => Loc.T("Hire bar staff and porters on pintr (laptop, or your phone [P]). Set their days on Staff & rota; they text the pub phone."),
            Feature.Trouble => Loc.T("Some drinkers kick off when they've had a few. Look at them and press [E] to chuck them out before the room turns."),
            Feature.Games => Loc.T("Dartboard and pool table (Furniture tab) and a fruit machine (Decor). Customers play, bet and watch; so can you."),
            Feature.IdChecks => Loc.T("Under-18s start trying it on with fake IDs. Look at someone and press [F] to check their licence. Serving kids costs fines."),
            Feature.QuizNight => Loc.T("Book a quiz for any night on the laptop (Theme nights). Put a mic stand up (Decor tab), then host it yourself from the mic or let it run itself."),
            Feature.ThemeNights => Loc.T("Karaoke, live music and the match on the telly join the quiz. Each needs its kit: the mic stand, an amp or a telly (Decor tab)."),
            Feature.MoreStaff => Loc.T("Bouncers (keep the peace, check IDs), cleaners (spills, loos) and waiters (table service)."),
            Feature.Upgrades => Loc.T("The laptop's Upgrades app: a night cleaner and glass trays. The glasswasher is in the Bar tab."),
            Feature.Kitchen => Loc.T("Build a kitchen: fridge, fryer / grill / oven and a pass (Kitchen tab). Order food on the laptop, then hire a chef."),
            Feature.Building => Loc.T("Build walls on your land to make new rooms, cut doorways and windows, and lay a beer garden. The whole site's yours."),
            _ => "",
        };

        /// <summary>The features that open on a given morning, in the order the card lists them.</summary>
        public static List<Feature> NewOn(int day)
        {
            var list = new List<Feature>();
            for (var f = Feature.MoreDrinks; f <= Feature.Building; f++)
                if (UnlockDay(f) == day) list.Add(f);
            return list;
        }
    }
}
