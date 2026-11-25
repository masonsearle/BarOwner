using System;
using System.Linq;
using BarOwner.Bar;
using BarOwner.Building;
using BarOwner.Localization;
using BarOwner.Staff;
using Unity.Netcode;

namespace BarOwner.Economy
{
    /// <summary>
    /// The pub's running record (lifetime numbers the goals need), kept by the ledger, synced to everyone and saved.
    /// </summary>
    [Serializable]
    public struct PubRecord : INetworkSerializable, IEquatable<PubRecord>
    {
        public int totalPints;
        public int totalMeals;
        public int bestTakingsPence;
        public int fiveStarReviews;
        public int themeKinds;      // bit per ThemeNight held (1 quiz, 2 karaoke, 3 live music, 4 sports)
        public int quizNights;
        public int peakCustomers;
        public int regulars;
        public int profitStreak;    // nights in a row that made a profit
        public int bestProfitStreak;
        public int bigCleanNights;  // nights with 40+ served and nobody walking out
        public int goalsDone;       // bit per PubGoals.All index

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref totalPints); s.SerializeValue(ref totalMeals); s.SerializeValue(ref bestTakingsPence);
            s.SerializeValue(ref fiveStarReviews); s.SerializeValue(ref themeKinds); s.SerializeValue(ref quizNights);
            s.SerializeValue(ref peakCustomers); s.SerializeValue(ref regulars); s.SerializeValue(ref profitStreak);
            s.SerializeValue(ref bestProfitStreak); s.SerializeValue(ref bigCleanNights); s.SerializeValue(ref goalsDone);
        }

        public bool Equals(PubRecord o) =>
            totalPints == o.totalPints && totalMeals == o.totalMeals && bestTakingsPence == o.bestTakingsPence
            && fiveStarReviews == o.fiveStarReviews && themeKinds == o.themeKinds && quizNights == o.quizNights
            && peakCustomers == o.peakCustomers && regulars == o.regulars && profitStreak == o.profitStreak
            && bestProfitStreak == o.bestProfitStreak && bigCleanNights == o.bigCleanNights && goalsDone == o.goalsDone;

        public override bool Equals(object obj) => obj is PubRecord o && Equals(o);
        public override int GetHashCode() => HashCode.Combine(totalPints, totalMeals, bestTakingsPence, goalsDone, peakCustomers);
    }

    /// <summary>
    /// The long game after the first week (GDD L5): five tiers of goals, from the Local to Pub of the Year. Each
    /// tier's goals all done pays a reward into the till and opens the next tier. Goals are checked at the end of
    /// each night (server); the guide card shows the current tier with progress on every machine.
    /// </summary>
    public static class PubGoals
    {
        public class Goal
        {
            public int Tier;
            public string Text;                       // "Serve {0} pints"
            public int Target;
            public Func<Context, int> Progress;
            public bool Money;                        // target and progress are pence
        }

        /// <summary>The numbers goals look at: the synced record plus live things anyone can see.</summary>
        public struct Context
        {
            public PubRecord Record;
            public float Reputation;
            public int Staff;
            public int Seats;
        }

        public const int Tiers = 5;

        public static string TierName(int tier) => tier switch
        {
            0 => Loc.T("The Local"),
            1 => Loc.T("Regulars' Favourite"),
            2 => Loc.T("Talk of the Town"),
            3 => Loc.T("Destination Pub"),
            _ => Loc.T("Pub of the Year"),
        };

        /// <summary>Paid into the till when a tier's goals are all done.</summary>
        public static int RewardPence(int tier) => tier switch { 0 => 30000, 1 => 60000, 2 => 100000, 3 => 200000, _ => 500000 };

        private static int Rep(float stars) => (int)Math.Round(stars * 10f); // reputation goals in tenths of a star

        public static readonly Goal[] All =
        {
            // The Local
            new() { Tier = 0, Text = Loc.Key("Serve {0} pints"), Target = 100, Progress = c => c.Record.totalPints },
            new() { Tier = 0, Text = Loc.Key("Reach {0} stars"), Target = Rep(1.5f), Progress = c => Rep(c.Reputation) },
            new() { Tier = 0, Text = Loc.Key("Take {0} in one night"), Target = 30000, Money = true, Progress = c => c.Record.bestTakingsPence },
            new() { Tier = 0, Text = Loc.Key("Have {0} staff on the books"), Target = 3, Progress = c => c.Staff },
            new() { Tier = 0, Text = Loc.Key("Get a five-star review"), Target = 1, Progress = c => c.Record.fiveStarReviews },
            // Regulars' Favourite
            new() { Tier = 1, Text = Loc.Key("Serve {0} pints"), Target = 500, Progress = c => c.Record.totalPints },
            new() { Tier = 1, Text = Loc.Key("Reach {0} stars"), Target = Rep(2.5f), Progress = c => Rep(c.Reputation) },
            new() { Tier = 1, Text = Loc.Key("Hold {0} quiz nights"), Target = 3, Progress = c => c.Record.quizNights },
            new() { Tier = 1, Text = Loc.Key("Have {0} regulars"), Target = 5, Progress = c => c.Record.regulars },
            new() { Tier = 1, Text = Loc.Key("A night with 40+ served and nobody walking out"), Target = 1, Progress = c => c.Record.bigCleanNights },
            // Talk of the Town
            new() { Tier = 2, Text = Loc.Key("Serve {0} meals"), Target = 100, Progress = c => c.Record.totalMeals },
            new() { Tier = 2, Text = Loc.Key("Take {0} in one night"), Target = 80000, Money = true, Progress = c => c.Record.bestTakingsPence },
            new() { Tier = 2, Text = Loc.Key("Reach {0} stars"), Target = Rep(3.5f), Progress = c => Rep(c.Reputation) },
            new() { Tier = 2, Text = Loc.Key("Hold every kind of theme night"), Target = 4, Progress = c => Bits(c.Record.themeKinds) },
            new() { Tier = 2, Text = Loc.Key("Seat {0} people"), Target = 40, Progress = c => c.Seats },
            // Destination Pub
            new() { Tier = 3, Text = Loc.Key("Serve {0} pints"), Target = 2000, Progress = c => c.Record.totalPints },
            new() { Tier = 3, Text = Loc.Key("Reach {0} stars"), Target = Rep(4.5f), Progress = c => Rep(c.Reputation) },
            new() { Tier = 3, Text = Loc.Key("Take {0} in one night"), Target = 150000, Money = true, Progress = c => c.Record.bestTakingsPence },
            new() { Tier = 3, Text = Loc.Key("Have {0} staff on the books"), Target = 10, Progress = c => c.Staff },
            new() { Tier = 3, Text = Loc.Key("Have {0} customers in at once"), Target = 60, Progress = c => c.Record.peakCustomers },
            // Pub of the Year
            new() { Tier = 4, Text = Loc.Key("Reach {0} stars"), Target = Rep(5f), Progress = c => Rep(c.Reputation) },
            new() { Tier = 4, Text = Loc.Key("Serve {0} pints"), Target = 5000, Progress = c => c.Record.totalPints },
            new() { Tier = 4, Text = Loc.Key("Take {0} in one night"), Target = 250000, Money = true, Progress = c => c.Record.bestTakingsPence },
            new() { Tier = 4, Text = Loc.Key("Make a profit {0} nights in a row"), Target = 7, Progress = c => c.Record.bestProfitStreak },
            new() { Tier = 4, Text = Loc.Key("Have {0} regulars"), Target = 12, Progress = c => c.Record.regulars },
        };

        private static int Bits(int mask)
        {
            int n = 0;
            for (; mask != 0; mask &= mask - 1) n++;
            return n;
        }

        /// <summary>The goal's line, with its target filled in.</summary>
        public static string Label(Goal g)
        {
            object target = g.Money ? Money.Format(g.Target)
                : g.Text.Contains("stars") ? (g.Target / 10f).ToString("0.#")
                : (object)g.Target;
            return Loc.F(g.Text, target);
        }

        /// <summary>"312 / 500", "£180 / £300", "2.1 / 2.5".</summary>
        public static string ProgressText(Goal g, Context c)
        {
            int now = Math.Min(g.Progress(c), g.Target);
            if (g.Target <= 1) return "";
            if (g.Money) return $"{Money.Format(now)} / {Money.Format(g.Target)}";
            if (g.Text.Contains("stars")) return $"{now / 10f:0.0} / {g.Target / 10f:0.0}";
            return $"{now} / {g.Target}";
        }

        public static bool Done(PubRecord r, int index) => (r.goalsDone & (1 << index)) != 0;

        /// <summary>The tier you're on: the first with a goal not done (Tiers when everything's done).</summary>
        public static int CurrentTier(PubRecord r)
        {
            for (int t = 0; t < Tiers; t++)
                for (int i = 0; i < All.Length; i++)
                    if (All[i].Tier == t && !Done(r, i)) return t;
            return Tiers;
        }

        /// <summary>The live numbers (server or client).</summary>
        public static Context Now()
        {
            var ledger = PubLedger.Instance;
            var staff = StaffManager.Instance;
            return new Context
            {
                Record = ledger != null ? ledger.Record : default,
                Reputation = ledger != null ? ledger.Reputation : 0f,
                Staff = staff != null && staff.IsSpawned ? staff.Hired.Count : 0,
                Seats = Placeable.AllSeats().Count(),
            };
        }
    }
}
