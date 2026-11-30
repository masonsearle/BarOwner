using BarOwner.Bar;
using BarOwner.Localization;

namespace BarOwner.Customers
{
    /// <summary>What's wrong with a fake driving licence (if anything). Look closely at the card.</summary>
    public enum FakeTell : byte
    {
        None = 0,
        Expired = 1,        // "valid until" is in the past
        Misspelt = 2,       // "DRIVING LICENSE" / "DRIVNG LICENCE"
        NoHologram = 3,     // genuine cards have the shiny crown hologram
        WrongPhoto = 4,     // the photo doesn't look like them (different hair)
    }

    /// <summary>
    /// Who a customer is: name, age, job, home town, favourite drink and their driving licence.
    /// Generated deterministically from the customer's seed + type, so every client can work it out
    /// without anything extra being synced. Some students are under 18 and carry a fake ID.
    /// </summary>
    public readonly struct Identity
    {
        /// <summary>The in-game "current" year licences are checked against.</summary>
        public const int GameYear = 2026;

        public readonly string First;
        public readonly string Last;
        public readonly int Age;          // real age
        public readonly int CardAge;      // age the licence claims (differs on a fake)
        public readonly int BirthDay, BirthMonth;
        public readonly string Town;
        public readonly string Job;
        /// <summary>The kind of drink they like best (GDD M27: a style, so it works with the landlord's own drinks).</summary>
        public readonly DrinkStyle Favourite;
        public readonly string LicenceNumber;
        public readonly int ExpiryYear;
        public readonly bool IsFake;
        public readonly FakeTell Tell;
        public readonly int HairShade;    // 0..HairColours-1 (photo + real head)
        public readonly int PhotoHairShade;

        public bool IsUnderage => Age < 18;
        public string FullName => $"{First} {Last}";
        public bool IsFemale => Characters.NpcNames.IsFemale(First);
        public int BirthYear => GameYear - CardAge;

        private static readonly string[] FirstNames =
        {
            "Pete", "Dave", "Sue", "Kev", "Maureen", "Barry", "Jan", "Terry", "Lynn", "Gary", "Brenda", "Steve",
            "Pam", "Rob", "Carol", "Mick", "Denise", "Tony", "Shirley", "Raj", "Aisha", "Callum", "Niamh", "Tom",
            "Chloe", "Jake", "Priya", "Liam", "Megan", "Connor", "Sophie", "Kieran", "Jess", "Ryan", "Holly", "Dan",
            "Fatima", "Owen", "Grace", "Mo", "Ellie", "Josh", "Hannah", "Lewis", "Zara", "Ben", "Amy", "Marcus",
        };

        private static readonly string[] LastNames =
        {
            "Smith", "Jones", "Taylor", "Brown", "Williams", "Wilson", "Johnson", "Davies", "Patel", "Robinson",
            "Wright", "Thompson", "Evans", "Walker", "White", "Roberts", "Green", "Hall", "Wood", "Jackson",
            "Clarke", "Khan", "Hughes", "Edwards", "Turner", "Hill", "Moore", "Cooper", "Ward", "Morris",
            "O'Brien", "Murphy", "Begum", "Kelly", "Price", "Bennett", "Shaw", "Fletcher", "Barker", "Pearce",
        };

        private static readonly string[] Towns =
        {
            "Stockport", "Wigan", "Salford", "Oldham", "Bolton", "Bury", "Rochdale", "Leigh", "Stretford", "Sale",
            "Warrington", "Ashton", "Hyde", "Altrincham", "Eccles", "Prestwich", "Denton", "Middleton",
        };

        private static string[] JobsFor(CustomerType type) => type switch
        {
            CustomerType.Student => new[] { Loc.T("Student (History)"), Loc.T("Student (Engineering)"), Loc.T("Student (Nursing)"), Loc.T("Student (Art)"), Loc.T("Student (Law)"), Loc.T("Student (Sports Science)") },
            CustomerType.OfficeWorker => new[] { "Accountant", Loc.T("HR manager"), Loc.T("Estate agent"), Loc.T("Insurance broker"), "Solicitor", Loc.T("Marketing exec"), Loc.T("IT support"), Loc.T("Bank clerk") },
            CustomerType.Pensioner => new[] { Loc.T("Retired miner"), Loc.T("Retired teacher"), Loc.T("Retired nurse"), Loc.T("Retired postman"), Loc.T("Retired bus driver"), "Retired" },
            CustomerType.Lad => new[] { "Scaffolder", "Plasterer", "Warehouse", "Electrician", Loc.T("Gym instructor"), Loc.T("Delivery driver"), "Roofer" },
            CustomerType.SportsFan => new[] { Loc.T("Taxi driver"), "Mechanic", Loc.T("PE teacher"), "Plumber", "Bookie", Loc.T("Season ticket holder") },
            _ => new[] { "Postie", "Nurse", "Hairdresser", Loc.T("Shop manager"), "Chef", "Builder", Loc.T("Care worker"), Loc.T("Painter & decorator"), "Butcher" },
        };

        public const int HairColours = 6;

        private Identity(System.Random rng, CustomerType type, int surnameSeed, bool canBeUnderage)
        {
            First = FirstNames[rng.Next(FirstNames.Length)];
            // Couples sometimes share a surname (married): they pass the other's seed in.
            Last = LastNames[rng.Next(LastNames.Length)];
            if (surnameSeed != 0)
            {
                // Same two draws as the partner's own identity, so the surnames really match.
                var partner = new System.Random(surnameSeed);
                partner.Next(FirstNames.Length);
                Last = LastNames[partner.Next(LastNames.Length)];
            }

            int minAge, maxAge;
            switch (type)
            {
                case CustomerType.Student: minAge = 18; maxAge = 23; break;
                case CustomerType.OfficeWorker: minAge = 23; maxAge = 58; break;
                case CustomerType.Pensioner: minAge = 66; maxAge = 89; break;
                case CustomerType.Lad: minAge = 19; maxAge = 31; break;
                case CustomerType.SportsFan: minAge = 20; maxAge = 62; break;
                default: minAge = 24; maxAge = 72; break;
            }
            Age = minAge + rng.Next(maxAge - minAge + 1);

            // A few "students" are actually 16-17 on a fake licence.
            bool underage = canBeUnderage && type == CustomerType.Student && rng.NextDouble() < 0.15;
            if (underage) Age = 16 + rng.Next(2);
            IsFake = underage;
            CardAge = underage ? 18 + rng.Next(3) : Age;

            BirthDay = 1 + rng.Next(28);
            BirthMonth = 1 + rng.Next(12);
            Town = Towns[rng.Next(Towns.Length)];
            var jobs = JobsFor(type);
            Job = jobs[rng.Next(jobs.Length)];

            var weights = CustomerTypes.Traits(type).DrinkWeights;
            double roll = rng.NextDouble() * (weights[0] + weights[1] + weights[2]);
            // Lager drinkers, ale drinkers (bitter, pale, IPA or stout) and cider drinkers.
            double ale = rng.NextDouble();
            Favourite = roll < weights[0] ? DrinkStyle.Lager
                : roll < weights[0] + weights[1] ? (ale < 0.4 ? DrinkStyle.Bitter : ale < 0.65 ? DrinkStyle.PaleAle : ale < 0.85 ? DrinkStyle.Ipa : DrinkStyle.Stout)
                : DrinkStyle.Cider;

            HairShade = WeightedShade(rng.NextDouble());
            ExpiryYear = GameYear + 1 + rng.Next(9);

            // UK-style licence number: first 5 of surname, birth digits, initials, check digits.
            string surname5 = (Last.Replace("'", "").ToUpperInvariant() + "99999").Substring(0, 5);
            LicenceNumber = $"{surname5}{(GameYear - CardAge) % 100 / 10}{BirthMonth:00}{BirthDay:00}{(GameYear - CardAge) % 10}{First[0]}9{rng.Next(10)}{(char)('A' + rng.Next(26))}{(char)('A' + rng.Next(26))}";

            Tell = FakeTell.None;
            PhotoHairShade = HairShade;
            if (IsFake)
            {
                Tell = (FakeTell)(1 + rng.Next(4));
                if (Tell == FakeTell.Expired) ExpiryYear = GameYear - 1 - rng.Next(4);
                if (Tell == FakeTell.WrongPhoto) PhotoHairShade = (HairShade + 1 + rng.Next(HairColours - 1)) % HairColours;
            }
        }

        /// <summary>The identity for a customer. surnameSeed != 0 = take the surname from that seed (married couples).</summary>
        public static Identity For(int seed, CustomerType type, int surnameSeed = 0, bool canBeUnderage = true) =>
            new(new System.Random(seed), type, surnameSeed, canBeUnderage);

        public string LicenceTitle => Tell switch
        {
            FakeTell.Misspelt => (BirthDay % 2 == 0) ? Loc.T("DRIVING LICENSE") : Loc.T("DRIVNG LICENCE"),
            _ => Loc.T("DRIVING LICENCE"),
        };

        public bool HasHologram => Tell != FakeTell.NoHologram;

        public string DateOfBirth => $"{BirthDay:00}.{BirthMonth:00}.{BirthYear}";

        // How common each shade is (same order as the palette): dark brown, brown, blonde, ginger (rare), grey, black.
        private static readonly float[] ShadeWeights = { 0.30f, 0.26f, 0.14f, 0.04f, 0.08f, 0.18f };

        private static int WeightedShade(double roll)
        {
            float total = 0f;
            foreach (var w in ShadeWeights) total += w;
            float r = (float)roll * total;
            for (int i = 0; i < ShadeWeights.Length; i++) { r -= ShadeWeights[i]; if (r <= 0f) return i; }
            return 0;
        }

        public static readonly UnityEngine.Color[] HairPalette =
        {
            new(0.12f, 0.08f, 0.05f), new(0.35f, 0.2f, 0.1f), new(0.85f, 0.7f, 0.35f),
            new(0.6f, 0.25f, 0.1f), new(0.75f, 0.75f, 0.75f), new(0.05f, 0.05f, 0.05f),
        };
    }
}
