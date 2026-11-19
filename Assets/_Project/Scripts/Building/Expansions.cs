namespace BarOwner.Building
{
    /// <summary>
    /// What you can pay the builders for: plots of land next to the starting box room (empty until you
    /// build on them) and a couple of upgrades. Values are save-file bits: never renumber them.
    /// </summary>
    public enum ExpansionId : byte
    {
        LandBackWest = 0,  // the back room behind the bar (was "Toilets")
        LandNextDoor = 1,  // the unit next door (was "Lounge")
        LandCorner = 2,    // the corner unit, with the dartboard (was "Games room")
        BeerGarden = 3,
        LandBackEast = 4,  // the back store with the yard door (was "Kitchen")
        Laptop = 5,
        Trays = 6,
    }

    /// <summary>Price, reputation needed and prerequisites for each expansion.</summary>
    public static class Expansions
    {
        public static readonly ExpansionId[] All =
        {
            ExpansionId.LandBackWest, ExpansionId.LandNextDoor, ExpansionId.LandBackEast, ExpansionId.LandCorner, ExpansionId.BeerGarden,
            ExpansionId.Trays, ExpansionId.Laptop,
        };

        /// <summary>Plots of land (shown on the build-mode Land tab) rather than upgrades.</summary>
        public static readonly ExpansionId[] Land =
        {
            ExpansionId.LandBackWest, ExpansionId.LandNextDoor, ExpansionId.LandBackEast, ExpansionId.LandCorner, ExpansionId.BeerGarden,
        };

        public static bool IsLand(ExpansionId id) => id <= ExpansionId.LandBackEast;

        public static string Name(ExpansionId id) => id switch
        {
            ExpansionId.LandBackWest => "Back room (behind the bar)",
            ExpansionId.LandNextDoor => "Unit next door",
            ExpansionId.LandCorner => "Corner unit",
            ExpansionId.BeerGarden => "Beer garden",
            ExpansionId.LandBackEast => "Back store + yard door",
            ExpansionId.Laptop => "Office laptop",
            ExpansionId.Trays => "Glass trays",
            _ => id.ToString(),
        };

        public static string Blurb(ExpansionId id) => id switch
        {
            ExpansionId.LandBackWest => "6 x 6 m behind the bar, with the old toilets still in it",
            ExpansionId.LandNextDoor => "5 x 9 m on the street: knock through and double the bar room",
            ExpansionId.LandCorner => "5 x 9 m corner unit with a dartboard and the garden door. Needs next door",
            ExpansionId.BeerGarden => "Outdoor seating out the side. Needs the corner unit",
            ExpansionId.LandBackEast => "5 x 6 m off the office, with the back door to the yard",
            ExpansionId.Trays => "Staff carry 3 more glasses at a time",
            ExpansionId.Laptop => "Run the pub from the office: staff, rota, prices, orders, accounts. +2 staff slots",
            _ => "",
        };

        public static int PricePence(ExpansionId id) => id switch
        {
            ExpansionId.LandBackWest => 30000,
            ExpansionId.LandNextDoor => 50000,
            ExpansionId.LandCorner => 70000,
            ExpansionId.BeerGarden => 90000,
            ExpansionId.LandBackEast => 40000,
            ExpansionId.Laptop => 25000,
            ExpansionId.Trays => 8000,
            _ => 0,
        };

        public static float ReputationNeeded(ExpansionId id) => id switch
        {
            ExpansionId.LandBackWest => 0.5f,
            ExpansionId.LandNextDoor => 1f,
            ExpansionId.LandCorner => 2f,
            ExpansionId.BeerGarden => 2.5f,
            ExpansionId.LandBackEast => 1.5f,
            ExpansionId.Laptop => 1f,
            ExpansionId.Trays => 0.5f,
            _ => 0f,
        };

        /// <summary>Must already own this one (the corner unit is through next door, the garden through the corner).</summary>
        public static ExpansionId? Requires(ExpansionId id) => id switch
        {
            ExpansionId.LandCorner => ExpansionId.LandNextDoor,
            ExpansionId.BeerGarden => ExpansionId.LandCorner,
            _ => null,
        };

        /// <summary>Permanent ambience from the space itself once it's open (furniture and decor add the rest).</summary>
        public static float Ambience(ExpansionId id) => id switch
        {
            ExpansionId.LandNextDoor => 0.5f,
            ExpansionId.LandCorner => 1.5f,
            ExpansionId.BeerGarden => 2f,
            _ => 0f,
        };
    }
}
