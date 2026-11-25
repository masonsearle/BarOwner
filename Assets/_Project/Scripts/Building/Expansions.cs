using BarOwner.Localization;
namespace BarOwner.Building
{
    /// <summary>
    /// Upgrades you can buy on the builders' board. Values are save-file bits: never renumber them.
    /// (0-4 were plots of land in earlier versions; the land is all yours now, so they're unused.)
    /// </summary>
    public enum ExpansionId : byte
    {
        LegacyLand0 = 0,
        LegacyLand1 = 1,
        LegacyLand2 = 2,
        LegacyLand3 = 3,
        LegacyLand4 = 4,
        Laptop = 5,
        Trays = 6,
        NightCleaner = 7,
    }

    /// <summary>Price, reputation needed and prerequisites for each upgrade.</summary>
    public static class Expansions
    {
        /// <summary>What's for sale (the laptop's Upgrades app). The office laptop itself now comes with the pub.</summary>
        public static readonly ExpansionId[] All = { ExpansionId.NightCleaner, ExpansionId.Trays };

        /// <summary>What the night cleaner charges each night (once you've taken them on).</summary>
        public const int NightCleanerFeePence = 1200;

        public static string Name(ExpansionId id) => id switch
        {
            ExpansionId.Laptop => Loc.T("Office laptop"),
            ExpansionId.Trays => Loc.T("Glass trays"),
            ExpansionId.NightCleaner => Loc.T("Night cleaner"),
            _ => id.ToString(),
        };

        public static string Blurb(ExpansionId id) => id switch
        {
            ExpansionId.Trays => Loc.T("Staff carry 3 more glasses at a time"),
            ExpansionId.NightCleaner => Loc.T("After closing: washes up, racks every glass, mops spills, cleans the loos. £12 a night"),
            ExpansionId.Laptop => Loc.T("Run the pub from the office: staff, rota, prices, orders, accounts. +2 staff slots"),
            _ => "",
        };

        public static int PricePence(ExpansionId id) => id switch
        {
            ExpansionId.Laptop => 25000,
            ExpansionId.Trays => 8000,
            ExpansionId.NightCleaner => 4000,
            _ => 0,
        };

        public static float ReputationNeeded(ExpansionId id) => id switch
        {
            ExpansionId.Laptop => 1f,
            ExpansionId.Trays => 0.5f,
            _ => 0f,
        };

        public static ExpansionId? Requires(ExpansionId id) => null;

        /// <summary>Ambience from the upgrade itself (none: furniture and decor make the room).</summary>
        public static float Ambience(ExpansionId id) => 0f;
    }
}
