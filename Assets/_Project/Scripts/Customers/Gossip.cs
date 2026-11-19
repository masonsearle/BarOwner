using System.Collections.Generic;
using UnityEngine;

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

        private static readonly string[] Openers = { "Here, did you hear? ", "You'll never guess. ", "Apparently ", "Don't say I told you, but " };
        private static readonly string[] Replies = { "No way!", "Get away!", "Doesn't surprise me.", "Who told you that?", "Ha! Typical.", "Seriously?!", "I heard the same." };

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
            LifeEvent.NewJob => $"{firstName}'s started a new job",
            LifeEvent.Birthday => $"it's {firstName}'s birthday this week",
            LifeEvent.BrokeUp => $"{firstName}'s been dumped",
            LifeEvent.Engaged => $"{firstName}'s got engaged",
            LifeEvent.NewBaby => $"{firstName}'s just become a parent",
            LifeEvent.LostJob => $"{firstName}'s lost their job",
            LifeEvent.Promotion => $"{firstName}'s been promoted",
            _ => null,
        };

        /// <summary>What they tell you about it.</summary>
        public static string Line(LifeEvent e) => e switch
        {
            LifeEvent.NewJob => "Started a new job this week! Celebrating, aren't I.",
            LifeEvent.Birthday => "It's my birthday! You can stand me a pint if you like.",
            LifeEvent.BrokeUp => "We split up. I don't want to talk about it. Same again, please.",
            LifeEvent.Engaged => "I'm getting MARRIED! Look at the ring!",
            LifeEvent.NewBaby => "Just had a little one! Not slept in a week. This is my night off.",
            LifeEvent.LostJob => "Got laid off. Watching the pennies now, so go easy on the prices.",
            LifeEvent.Promotion => "Got promoted! Drinks are on me. Well, my drinks are on me.",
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
                string good = liked.Count > 0 ? Pick(liked) : "proper friendly local";
                string extra = liked.Count > 1 ? $" and {Pick(liked)}" : "";
                return stars == 5 ? $"Brilliant pub. {Capital(good)}{extra}. Will be back!" : $"Good night. {Capital(good)}{extra}.";
            }
            if (stars == 3)
            {
                string good = liked.Count > 0 ? Pick(liked) : "decent enough";
                string bad = gripes.Count > 0 ? Pick(gripes) : "nothing special";
                return $"{Capital(good)}, but {bad}. It's alright.";
            }
            string worst = gripes.Count > 0 ? Pick(gripes) : "just a bad night";
            string more = gripes.Count > 1 ? $", and {Pick(gripes)}" : "";
            return stars == 1 ? $"Avoid. {Capital(worst)}{more}." : $"Disappointing. {Capital(worst)}{more}.";
        }

        private static string Capital(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
    }
}
