using System.Collections.Generic;
using BarOwner.Bar;
using BarOwner.Building;
using BarOwner.Events;
using UnityEngine;

namespace BarOwner.Customers
{
    /// <summary>
    /// What customers say: small talk between mates, arguments, and their honest opinion of your pub
    /// when you ask. Server-side only (the chosen line is sent to everyone as a speech bubble).
    /// </summary>
    public static class Chatter
    {
        // (opener, reply) pairs.
        private static readonly (string, string)[] SmallTalk =
        {
            ("Busy week?", "Don't. Don't even ask."),
            ("Did you see the weather for tomorrow?", "Raining. Course it is."),
            ("How's your mum doing?", "Better, ta. Out of hospital Tuesday."),
            ("Same again after this?", "Go on then. Twist my arm."),
            ("Heard about Gaz?", "No! What's he done now?"),
            ("I'm thinking of going to Spain this year.", "Lucky sod. I'm going to Skegness."),
            ("This is the life, eh?", "Can't beat a pint after work."),
            ("You still seeing that one from the gym?", "Ask me again in a fortnight."),
            ("They're digging the road up again.", "Third time this year!"),
            ("Got any plans for the weekend?", "Sofa. Telly. Takeaway. Bliss."),
        };

        private static readonly Dictionary<CustomerType, (string, string)[]> TypeTalk = new()
        {
            [CustomerType.Student] = new[]
            {
                ("I've got a 9am tomorrow.", "You're not going, are you?"),
                ("My loan comes in Friday.", "Drinks are on you then!"),
                ("Have you started the essay?", "What essay?!"),
            },
            [CustomerType.OfficeWorker] = new[]
            {
                ("Dave's called ANOTHER meeting.", "That man loves a meeting."),
                ("I've got 400 unread emails.", "Just declare bankruptcy on them."),
                ("Are you in Monday?", "Working from home. Wink wink."),
            },
            [CustomerType.Pensioner] = new[]
            {
                ("This used to be a lovely pub, you know.", "Back when a pint was 40p."),
                ("My knee's playing up again.", "Rain coming then."),
                ("Our Sandra's having another baby.", "That's six now, isn't it?"),
            },
            [CustomerType.Lad] = new[]
            {
                ("Leg day tomorrow, lads.", "You've said that for three years."),
                ("Shots after this?", "Absolutely not. ...Go on then."),
                ("Did you see what Jonno did Saturday?", "Legend. Absolute legend."),
            },
            [CustomerType.SportsFan] = new[]
            {
                ("That ref was a disgrace Saturday.", "Robbed. We were ROBBED."),
                ("We need a new striker.", "We need a new everything."),
                ("Fancy the derby?", "3-1 us. Mark my words."),
            },
            [CustomerType.Local] = new[]
            {
                ("Is it me or is the bus always late now?", "It's not you. It's the bus."),
                ("They've closed the bakery on the corner.", "End of an era, that."),
                ("You going to the car boot Sunday?", "If it's not chucking it down."),
            },
        };

        private static readonly (string, string)[] CoupleTalk =
        {
            ("Shall we get a takeaway after?", "Chinese? Or Indian?"),
            ("Your mum rang again.", "Course she did."),
            ("Love you, you know.", "...You've had three pints."),
            ("We should do this more often.", "Every Friday. Deal."),
        };

        private static readonly (string, string)[] Arguments =
        {
            ("You ALWAYS do this!", "Do WHAT?! I've done nothing!"),
            ("It was your round!", "I got the last one, you tight git!"),
            ("Say that again. Go on.", "I'll say it as many times as I like!"),
            ("You're embarrassing me.", "Oh, here we go..."),
            ("Your team's rubbish.", "At least we've won something this century!"),
            ("Who were you texting?", "No one! It was my mum!"),
        };

        public static (string opener, string reply) PickChat(CustomerType type, bool couple)
        {
            if (couple && Random.value < 0.5f) return CoupleTalk[Random.Range(0, CoupleTalk.Length)];
            if (TypeTalk.TryGetValue(type, out var lines) && Random.value < 0.5f) return lines[Random.Range(0, lines.Length)];
            return SmallTalk[Random.Range(0, SmallTalk.Length)];
        }

        public static (string opener, string reply) PickArgument() => Arguments[Random.Range(0, Arguments.Length)];

        /// <summary>What a stranger says when they wander over to say hello.</summary>
        public static (string opener, string reply) PickIntroduction() => Random.Range(0, 4) switch
        {
            0 => ("Alright? Haven't seen you in here before.", "First time. Seems alright, this place."),
            1 => ("Is anyone sitting here?", "Go for it, mate."),
            2 => ("Don't I know you from somewhere?", "Ha, you probably do. Everyone knows me."),
            _ => ("What you drinking?", "Whatever's cheapest, honestly."),
        };

        // ------------------------------------------------------------------ opinions

        /// <summary>Everything a customer might have an opinion about.</summary>
        public struct OpinionContext
        {
            public CustomerType Type;
            public DrinkType Drink;
            public float PriceRatio;      // price / standard
            public float Tolerance;       // what they'd put up with
            public float WorstMood;       // 0..1 lowest patience when served (1 = never waited)
            public bool HasBeenServed;
            public float Ambience;        // 0..1
            public int Troublemakers;
            public ThemeNight Tonight;
            public float Drunk;           // 0..1
            public bool IsRegular;
        }

        /// <summary>A customer's honest view of the pub, 1-2 sentences, with the most pressing issue first.</summary>
        public static string Opinion(in OpinionContext c)
        {
            var bad = new List<string>();
            var good = new List<string>();
            string drink = Drinks.Name(c.Drink);

            if (c.Troublemakers > 0) bad.Add("Can someone sort that idiot out? Ruining it for everyone.");
            if (!Building.ToiletCubicle.AnyUsable) bad.Add("No toilets?! I've had to go in the alley.");

            if (c.PriceRatio > c.Tolerance * 0.95f) bad.Add($"The {drink}'s getting a bit steep, if I'm honest.");
            else if (c.PriceRatio < c.Tolerance * 0.75f) good.Add($"Cheapest {drink} round here. Don't tell anyone.");

            if (c.HasBeenServed)
            {
                if (c.WorstMood < 0.35f) bad.Add("Took forever to get served. You need more staff.");
                else if (c.WorstMood > 0.8f) good.Add("Service is quick, I'll give you that.");
            }

            if (Building.ToiletCubicle.DirtyCount > 0) bad.Add("Have you seen the state of the gents? Someone wants to get a mop in there.");
            if (Bar.Spill.All.Count >= 2) bad.Add("Floor's swimming in beer. My shoes are sticking to it.");
            if (c.Ambience < 0.25f) bad.Add("It's a bit grim in here. Could do with a bit of love.");
            else if (c.Ambience > 0.65f) good.Add("Lovely in here now. Proper cosy.");

            // What their sort of person wishes you had.
            switch (c.Type)
            {
                case CustomerType.SportsFan:
                    if (c.Tonight == ThemeNight.Sports) good.Add("Footy on the telly! This is what I come for.");
                    else bad.Add("You want to put the football on more often.");
                    break;
                case CustomerType.Student:
                    if (c.Tonight == ThemeNight.Karaoke || c.Tonight == ThemeNight.Quiz) good.Add("Love a bit of " + ThemeNights.Name(c.Tonight).ToLowerInvariant() + "!");
                    else bad.Add("You should do a student night. Cheap cider, loud music.");
                    break;
                case CustomerType.Pensioner:
                    if (c.Tonight == ThemeNight.Karaoke || c.Tonight == ThemeNight.LiveMusic) bad.Add("Bit loud for me tonight, love.");
                    else good.Add("Nice and quiet. Just how I like it.");
                    break;
                case CustomerType.Lad:
                    if (!Building.Placeable.Any(FurnitureType.PoolTable)) bad.Add("Get a pool table in, you'd make a fortune.");
                    else good.Add("Decent pool table, this.");
                    break;
                case CustomerType.OfficeWorker:
                    bad.Add("Shame you don't do food. I'd come for lunch.");
                    break;
                default:
                    if (!Building.Placeable.Any(FurnitureType.PicnicTable)) bad.Add("A beer garden would be nice for the summer.");
                    else good.Add("Love the beer garden.");
                    break;
            }

            string line;
            if (bad.Count == 0 && good.Count == 0) line = "Can't complain. It's a pub, isn't it?";
            else if (bad.Count == 0) line = good[Random.Range(0, good.Count)] + (c.IsRegular ? " Best local around." : "");
            else if (good.Count == 0) line = bad[0] + (bad.Count > 1 ? " " + bad[1] : "");
            else line = good[Random.Range(0, good.Count)] + " But " + LowerFirst(bad[0]);

            return Slur(line, c.Drunk);
        }

        /// <summary>"How's your night?"</summary>
        public static string HowsYourNight(float patience, float drunk, bool troublemaker, int drinksHad)
        {
            string line;
            if (troublemaker) line = "What's it to YOU?!";
            else if (drunk > 0.75f) line = "Bes' night EVER. I love you. I love this pub.";
            else if (drunk > 0.45f) line = "Ahh, I'm merry now. Lovely stuff.";
            else if (patience < 0.3f) line = "It'd be better if I could get a drink!";
            else if (drinksHad == 0) line = "Just got here. Ask me in an hour.";
            else line = "Not bad, not bad. Nice to unwind.";
            return Slur(line, drunk);
        }

        /// <summary>"Tell me about yourself"</summary>
        public static string AboutMe(in Identity id, bool regular, int visits)
        {
            string job = id.Job.StartsWith("Retired") ? $"I'm {id.Job.ToLowerInvariant()}, me."
                : id.Job.StartsWith("Student") ? $"I'm a student. {id.Job.Substring(9).TrimEnd(')')}, if you must know."
                : $"I'm a {id.Job.ToLowerInvariant()}.";
            string from = $"{id.First}, from {id.Town}.";
            string drink = $"{Drinks.Name(id.Favourite)}'s my drink.";
            string loyal = regular ? $" Been coming in here {visits} times now!" : "";
            return $"{from} {job} {drink}{loyal}";
        }

        public static string Slur(string line, float drunk)
        {
            if (drunk < 0.55f) return line;
            line = line.Replace("s ", "sh ").Replace("ing", "in'");
            return drunk > 0.8f ? line + " *hic*" : line;
        }

        private static string LowerFirst(string s) => string.IsNullOrEmpty(s) ? s : char.ToLowerInvariant(s[0]) + s.Substring(1);
    }
}
