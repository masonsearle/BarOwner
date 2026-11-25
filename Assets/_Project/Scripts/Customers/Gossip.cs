using System.Collections.Generic;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Customers
{
    /// <summary>
    /// What people are talking about (SERVER): things that happened in the pub and in the regulars' lives.
    /// Customers bring it up when they chat to each other, and tell you if you ask how their night is.
    /// </summary>
    public static class Gossip
    {
        private static readonly List<string> Recent = new();
        private const int Keep = 12;

        /// <summary>Something worth talking about (a full sentence, e.g. "Dave got thrown out last night").</summary>
        public static void Add(string news)
        {
            if (string.IsNullOrEmpty(news)) return;
            Recent.Remove(news);
            Recent.Add(news);
            if (Recent.Count > Keep) Recent.RemoveAt(0);
        }

        public static void Clear() => Recent.Clear();

        public static bool TryPick(out string news)
        {
            news = null;
            if (Recent.Count == 0) return false;
            // Fresher news gets talked about more.
            int i = Mathf.Clamp(Recent.Count - 1 - (int)(Random.value * Random.value * Recent.Count), 0, Recent.Count - 1);
            news = Recent[i];
            return true;
        }

        private static readonly string[] Openers = { Loc.T("Here, did you hear? "), Loc.T("You'll never guess. "), Loc.T("Apparently "), Loc.T("Don't say I told you, but ") };
        private static readonly string[] Replies = { Loc.T("No way!"), Loc.T("Get away!"), Loc.T("Doesn't surprise me."), Loc.T("Who told you that?"), Loc.T("Ha! Typical."), "Seriously?!", Loc.T("I heard the same.") };

        /// <summary>A bit of gossip as a two-line exchange.</summary>
        public static bool TryChat(out string a, out string b)
        {
            a = b = null;
            if (!TryPick(out var news)) return false;
            a = Openers[Random.Range(0, Openers.Length)] + news;
            b = Replies[Random.Range(0, Replies.Length)];
            return true;
        }
    }

    /// <summary>Big things going on in a regular's life (they tell you, and everyone else, about it).</summary>
    public enum LifeEvent
    {
        None = 0,
        NewJob = 1,
        Birthday = 2,
        BrokeUp = 3,
        Engaged = 4,
        NewBaby = 5,
        LostJob = 6,
        Promotion = 7,
    }

    public static class LifeEvents
    {
        public static bool Celebrating(LifeEvent e) => e is LifeEvent.Birthday or LifeEvent.Engaged or LifeEvent.NewBaby or LifeEvent.Promotion or LifeEvent.NewJob;
        public static bool Down(LifeEvent e) => e is LifeEvent.BrokeUp or LifeEvent.LostJob;

        /// <summary>The news, for gossip: "Sharon's got engaged".</summary>
        public static string News(string firstName, LifeEvent e) => e switch
        {
            LifeEvent.NewJob => Loc.F("{0}'s started a new job", firstName),
            LifeEvent.Birthday => Loc.F("it's {0}'s birthday this week", firstName),
            LifeEvent.BrokeUp => Loc.F("{0}'s been dumped", firstName),
            LifeEvent.Engaged => Loc.F("{0}'s got engaged", firstName),
            LifeEvent.NewBaby => Loc.F("{0}'s just become a parent", firstName),
            LifeEvent.LostJob => Loc.F("{0}'s lost their job", firstName),
            LifeEvent.Promotion => Loc.F("{0}'s been promoted", firstName),
            _ => null,
        };

        /// <summary>What they tell you about it.</summary>
        public static string Line(LifeEvent e) => e switch
        {
            LifeEvent.NewJob => Loc.T("Started a new job this week! Celebrating, aren't I."),
            LifeEvent.Birthday => Loc.T("It's my birthday! You can stand me a pint if you like."),
            LifeEvent.BrokeUp => Loc.T("We split up. I don't want to talk about it. Same again, please."),
            LifeEvent.Engaged => Loc.T("I'm getting MARRIED! Look at the ring!"),
            LifeEvent.NewBaby => Loc.T("Just had a little one! Not slept in a week. This is my night off."),
            LifeEvent.LostJob => Loc.T("Got laid off. Watching the pennies now, so go easy on the prices."),
            LifeEvent.Promotion => Loc.T("Got promoted! Drinks are on me. Well, my drinks are on me."),
            _ => null,
        };

        public static LifeEvent Roll() => (LifeEvent)Random.Range(1, 8);
    }

    /// <summary>Turns how someone's night went into an online review.</summary>
    public static class ReviewWriter
    {
        public static string Write(int stars, List<string> liked, List<string> gripes)
        {
            string Pick(List<string> list) => list[Random.Range(0, list.Count)];
            if (stars >= 4)
            {
                string good = liked.Count > 0 ? Pick(liked) : Loc.T("proper friendly local");
                string extra = liked.Count > 1 ? $" and {Pick(liked)}" : "";
                return stars == 5 ? Loc.F("Brilliant pub. {0}{1}. Will be back!", Capital(good), extra) : Loc.F("Good night. {0}{1}.", Capital(good), extra);
            }
            if (stars == 3)
            {
                string good = liked.Count > 0 ? Pick(liked) : Loc.T("decent enough");
                string bad = gripes.Count > 0 ? Pick(gripes) : Loc.T("nothing special");
                return Loc.F("{0}, but {1}. It's alright.", Capital(good), bad);
            }
            string worst = gripes.Count > 0 ? Pick(gripes) : Loc.T("just a bad night");
            string more = gripes.Count > 1 ? Loc.F(", and {0}", Pick(gripes)) : "";
            return stars == 1 ? Loc.F("Avoid. {0}{1}.", Capital(worst), more) : Loc.F("Disappointing. {0}{1}.", Capital(worst), more);
        }

        private static string Capital(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
    }
}
