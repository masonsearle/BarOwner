namespace BarOwner.Building
{
    /// <summary>The pub's areas you can unlock by paying for building work.</summary>
    public enum ExpansionId : byte
    {
        Toilets = 0,
        Lounge = 1,
        GamesRoom = 2,
        BeerGarden = 3,
        Kitchen = 4,
        Laptop = 5,
        Trays = 6,
    }

    /// <summary>Price, reputation needed and prerequisites for each expansion.</summary>
    public static class Expansions
    {
        public static readonly ExpansionId[] All =
        {
            ExpansionId.Toilets, ExpansionId.Trays, ExpansionId.Laptop, ExpansionId.Lounge, ExpansionId.GamesRoom, ExpansionId.BeerGarden, ExpansionId.Kitchen,
        };

        public static string Name(ExpansionId id) => id switch
        {
            ExpansionId.Toilets => "Toilets",
            ExpansionId.Lounge => "Knock through to the lounge",
            ExpansionId.GamesRoom => "Games room",
            ExpansionId.BeerGarden => "Beer garden",
            ExpansionId.Kitchen => "Kitchen",
            ExpansionId.Laptop => "Office laptop",
            ExpansionId.Trays => "Glass trays",
            _ => id.ToString(),
        };

        public static string Blurb(ExpansionId id) => id switch
        {
            ExpansionId.Toilets => "No more complaints (no-toilet ambience penalty gone)",
            ExpansionId.Lounge => "Wall comes down: more room and more tables",
            ExpansionId.GamesRoom => "Pool and darts: big ambience boost, more tables",
            ExpansionId.BeerGarden => "Lots of outdoor seating",
            ExpansionId.Kitchen => "Ready for food (coming soon)",
            ExpansionId.Trays => "Staff carry 3 more glasses at a time",
            ExpansionId.Laptop => "Run the pub from the office: staff, rota, prices, orders, accounts. +2 staff slots",
            _ => "",
        };

        public static int PricePence(ExpansionId id) => id switch
        {
            ExpansionId.Toilets => 15000,
            ExpansionId.Lounge => 40000,
            ExpansionId.GamesRoom => 60000,
            ExpansionId.BeerGarden => 90000,
            ExpansionId.Kitchen => 120000,
            ExpansionId.Laptop => 25000,
            ExpansionId.Trays => 8000,
            _ => 0,
        };

        public static float ReputationNeeded(ExpansionId id) => id switch
        {
            ExpansionId.Toilets => 0.5f,
            ExpansionId.Lounge => 1.5f,
            ExpansionId.GamesRoom => 2f,
            ExpansionId.BeerGarden => 2.5f,
            ExpansionId.Kitchen => 3f,
            ExpansionId.Laptop => 1f,
            ExpansionId.Trays => 0.5f,
            _ => 0f,
        };

        /// <summary>Must already own this one (you can only reach the games room through the lounge, etc.).</summary>
        public static ExpansionId? Requires(ExpansionId id) => id switch
        {
            ExpansionId.GamesRoom => ExpansionId.Lounge,
            ExpansionId.BeerGarden => ExpansionId.GamesRoom,
            _ => null,
        };

        /// <summary>Permanent ambience from the room itself once it's open.</summary>
        public static float Ambience(ExpansionId id) => id switch
        {
            ExpansionId.Lounge => 1f,
            ExpansionId.GamesRoom => 4f,
            ExpansionId.BeerGarden => 3f,
            _ => 0f,
        };
    }
}
