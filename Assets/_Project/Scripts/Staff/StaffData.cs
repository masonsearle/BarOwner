using System;
using Unity.Collections;
using Unity.Netcode;
using BarOwner.Localization;

namespace BarOwner.Staff
{
    /// <summary>
    /// One applicant or employee. Stats run 1–5:
    ///  Speed   → walks and pours faster.
    ///  Charm   → more tips.
    ///  Honesty → how much of the takings actually reach the till.
    /// Rota is a 7-bit mask (bit 0 = Monday). Role: bar staff serve and clear; bouncers throw out trouble.
    /// Personality decides how reliable they are, how many shifts a week they want and which days they'd
    /// rather have off (PrefOff mask). Morale (0-100) drops when they're overworked or rota'd on their days
    /// off; unhappy staff skip shifts more and eventually quit.
    /// </summary>
    public struct StaffData : INetworkSerializable, IEquatable<StaffData>
    {
        public int Id;
        public FixedString32Bytes Name;
        public byte Speed;
        public byte Charm;
        public byte Honesty;
        public int WagePence; // per shift
        public byte Rota;
        public byte Role; // StaffRole
        public byte Personality; // StaffPersonality
        public byte PrefOff;     // days they'd rather not work (bit 0 = Monday)
        public byte Morale;      // 0..100
        public byte WeekShifts;  // shifts worked since Monday
        public ushort Xp;        // shifts worked in total (experience)
        public int WantsPence;   // the wage they've asked for (when it's more than they get: a pay rise request)
        public byte SickDays;    // days left off sick
        public byte BarPin;      // bar staff: 0 = go where they're needed, n = always work Bar n

        public bool WantsRaise => WantsPence > WagePence;

        public int Level => StaffLevels.LevelOf(Xp);

        public StaffRole JobRole => (StaffRole)Role;
        public StaffPersonality Kind => (StaffPersonality)Personality;
        public bool PrefersOff(int weekday) => (PrefOff & (1 << weekday)) != 0;
        public int RotaCount
        {
            get { int n = 0; for (int d = 0; d < 7; d++) if (WorksOn(d)) n++; return n; }
        }

        public bool WorksOn(int weekday) => (Rota & (1 << weekday)) != 0;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Id);
            serializer.SerializeValue(ref Name);
            serializer.SerializeValue(ref Speed);
            serializer.SerializeValue(ref Charm);
            serializer.SerializeValue(ref Honesty);
            serializer.SerializeValue(ref WagePence);
            serializer.SerializeValue(ref Rota);
            serializer.SerializeValue(ref Role);
            serializer.SerializeValue(ref Personality);
            serializer.SerializeValue(ref PrefOff);
            serializer.SerializeValue(ref Morale);
            serializer.SerializeValue(ref WeekShifts);
            serializer.SerializeValue(ref Xp);
            serializer.SerializeValue(ref WantsPence);
            serializer.SerializeValue(ref SickDays);
            serializer.SerializeValue(ref BarPin);
        }

        public bool Equals(StaffData other) =>
            Id == other.Id && Name.Equals(other.Name) && Speed == other.Speed && Charm == other.Charm &&
            Honesty == other.Honesty && WagePence == other.WagePence && Rota == other.Rota && Role == other.Role &&
            Personality == other.Personality && PrefOff == other.PrefOff && Morale == other.Morale && WeekShifts == other.WeekShifts && Xp == other.Xp &&
            WantsPence == other.WantsPence && SickDays == other.SickDays && BarPin == other.BarPin;

        public override bool Equals(object obj) => obj is StaffData other && Equals(other);
        public override int GetHashCode() => Id;
    }

    public enum StaffRole : byte
    {
        Bartender = 0,
        Bouncer = 1,
        Porter = 2,  // back of house: changes kegs, washes up, racks (collects empties if no waiter): never serves
        Cleaner = 3, // mops spills and cleans the toilets; helps with glasses when there's nothing to clean
        Waiter = 4,  // table service: takes orders at the tables and brings the drinks over; runs food
        Chef = 5,    // cooks the food orders in the kitchen
    }

    public enum StaffPersonality : byte
    {
        Reliable = 0,
        Student = 1,
        Grafter = 2,
        PartyAnimal = 3,
        OldHand = 4,
        Moody = 5,
    }

    /// <summary>How each personality behaves at work.</summary>
    public readonly struct PersonalityTraits
    {
        public readonly string Name;
        public readonly string Blurb;
        public readonly float NoShow;     // base chance of not turning up
        public readonly float Late;       // chance of turning up late
        public readonly int MaxShifts;    // shifts a week before they get grumpy
        public readonly int WageDelta;    // pence per shift vs. the going rate

        public PersonalityTraits(string name, string blurb, float noShow, float late, int maxShifts, int wageDelta)
        {
            Name = name; Blurb = blurb; NoShow = noShow; Late = late; MaxShifts = maxShifts; WageDelta = wageDelta;
        }
    }

    public static class StaffPersonalities
    {
        private static readonly PersonalityTraits[] Table =
        {
            new("Reliable", Loc.T("Turns up, does the job."), 0.02f, 0.05f, 5, 0),
            new("Student", Loc.T("Cheap, but exams, hangovers and lectures..."), 0.15f, 0.25f, 3, -300),
            new("Grafter", Loc.T("Will work every hour you give them."), 0.01f, 0.02f, 6, 200),
            new(Loc.T("Party animal"), Loc.T("Great fun. Mondays are a gamble."), 0.10f, 0.30f, 4, 0),
            new(Loc.T("Old hand"), Loc.T("Seen it all. Likes Sundays off."), 0.03f, 0.03f, 4, 100),
            new("Moody", Loc.T("Brilliant on a good day."), 0.08f, 0.10f, 4, 0),
        };

        public static PersonalityTraits Of(StaffPersonality p) => Table[(int)p];
    }

    /// <summary>
    /// Experience: every shift worked counts. Higher levels work a bit faster and carry more glasses
    /// at once (trays from the builders' board add more on top).
    /// </summary>
    public static class StaffLevels
    {
        private static readonly int[] Thresholds = { 0, 3, 8, 15, 25 }; // shifts needed for level 1..5
        private static readonly string[] Names = { "Trainee", "Junior", "Regular", "Experienced", "Veteran" };

        public const int MaxLevel = 5;

        public static int LevelOf(int xp)
        {
            int level = 1;
            for (int i = 1; i < Thresholds.Length; i++) if (xp >= Thresholds[i]) level = i + 1;
            return level;
        }

        public static string Name(int level) => Names[UnityEngine.Mathf.Clamp(level, 1, MaxLevel) - 1];

        /// <summary>Shifts until the next level, or 0 at max.</summary>
        public static int ShiftsToNext(int xp)
        {
            int level = LevelOf(xp);
            return level >= MaxLevel ? 0 : Thresholds[level] - xp;
        }

        /// <summary>Glasses carried at once: 1 / 2 / 2 / 3 / 3, plus 3 with trays.</summary>
        public static int GlassCapacity(int level, bool trays) => 1 + UnityEngine.Mathf.Clamp(level, 1, MaxLevel) / 2 + (trays ? 3 : 0);

        /// <summary>Work speed bonus: +4% per level above 1.</summary>
        public static float SpeedFactor(int level) => 1f + 0.04f * (UnityEngine.Mathf.Clamp(level, 1, MaxLevel) - 1);
    }

    public static class StaffNames
    {
        public static string RoleName(StaffRole role) => role switch
        {
            StaffRole.Bouncer => Loc.T("Bouncer"),
            StaffRole.Porter => Loc.T("Porter"),
            StaffRole.Cleaner => Loc.T("Cleaner"),
            StaffRole.Waiter => Loc.T("Waiter"),
            StaffRole.Chef => Loc.T("Chef"),
            _ => Loc.T("Bar staff"),
        };

        public static readonly string[] Weekdays = { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" };

        private static readonly string[] First =
        {
            "Dave", "Sharon", "Kev", "Tracy", "Gaz", "Bev", "Lee", "Shaz", "Dean", "Jo", "Wayne", "Kerry",
            "Ian", "Mandy", "Craig", "Leanne", "Phil", "Stacey", "Rob", "Gemma", "Terry", "Paula", "Mo", "Priya",
        };

        private static readonly string[] Last =
        {
            "Smith", "Jones", "Taylor", "Brown", "Wilson", "Evans", "Walker", "Wright", "Hughes", "Green",
            "Hall", "Wood", "Clarke", "Patel", "Khan", "Murphy", "Doyle", "Baker", "Turner", "Cooper",
        };

        /// <summary>Weekday for a game day (day 1 = Monday).</summary>
        public static int WeekdayOf(int day) => ((day - 1) % 7 + 7) % 7;

        /// <param name="role">A particular job (a job ad), or 255 for any.</param>
        public static StaffData RandomApplicant(Random rng, int id, byte role = 255)
        {
            byte Stat() => (byte)rng.Next(1, 6);
            var data = new StaffData
            {
                Id = id,
                Name = new FixedString32Bytes($"{First[rng.Next(First.Length)]} {Last[rng.Next(Last.Length)]}"),
                Speed = Stat(),
                Charm = Stat(),
                Honesty = Stat(),
                Rota = 0b1111111,
                Role = (byte)(rng.Next(15) switch { 0 or 1 => StaffRole.Bouncer, 2 or 3 => StaffRole.Porter, 4 or 5 => StaffRole.Cleaner, 6 or 7 => StaffRole.Waiter, 8 or 9 => StaffRole.Chef, _ => StaffRole.Bartender }),
                Personality = (byte)rng.Next(6),
                Morale = (byte)rng.Next(60, 86),
            };
            if (role <= (byte)StaffRole.Chef) data.Role = role;

            // Days they'd rather have off.
            data.PrefOff = data.Kind switch
            {
                StaffPersonality.PartyAnimal => (byte)((1 << 4) | (1 << 5)),        // Fri + Sat: they're out themselves
                StaffPersonality.OldHand => (byte)(1 << 6),                         // Sunday
                StaffPersonality.Grafter => 0,
                StaffPersonality.Student => (byte)((1 << rng.Next(0, 4)) | (1 << rng.Next(0, 4))), // a weekday or two (lectures)
                _ => (byte)((1 << rng.Next(7)) | (1 << rng.Next(7))),
            };
            // Better staff cost more: £20 base + £4 per stat point above 1, ± a bit of haggling.
            int points = data.Speed + data.Charm + data.Honesty - 3;
            data.WagePence = 2000 + points * 400 + rng.Next(-2, 3) * 100 + (data.JobRole == StaffRole.Bouncer ? 400 : 0)
                             + StaffPersonalities.Of(data.Kind).WageDelta;
            // Some have worked in pubs before (and want paying for it).
            if (rng.Next(2) == 0) data.Xp = (ushort)rng.Next(1, 22);
            data.WagePence += (data.Level - 1) * 150;
            if (data.JobRole == StaffRole.Porter || data.JobRole == StaffRole.Cleaner) data.WagePence -= 200; // pays a bit less than the bar
            if (data.JobRole == StaffRole.Chef) data.WagePence += 400; // a cook's a skilled job
            data.WagePence = Math.Max(1200, data.WagePence);
            return data;
        }
    }
}
