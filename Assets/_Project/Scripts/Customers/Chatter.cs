using System.Collections.Generic;
using BarOwner.Bar;
using BarOwner.Building;
using BarOwner.Events;
using UnityEngine;
using BarOwner.Localization;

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
            (Loc.T("Busy week?"), Loc.T("Don't. Don't even ask.")),
            (Loc.T("Did you see the weather for tomorrow?"), Loc.T("Raining. Course it is.")),
            (Loc.T("How's your mum doing?"), Loc.T("Better, ta. Out of hospital Tuesday.")),
            (Loc.T("Same again after this?"), Loc.T("Go on then. Twist my arm.")),
            (Loc.T("Heard about Gaz?"), Loc.T("No! What's he done now?")),
            (Loc.T("I'm thinking of going to Spain this year."), Loc.T("Lucky sod. I'm going to Skegness.")),
            (Loc.T("This is the life, eh?"), Loc.T("Can't beat a pint after work.")),
            (Loc.T("You still seeing that one from the gym?"), Loc.T("Ask me again in a fortnight.")),
            (Loc.T("They're digging the road up again."), Loc.T("Third time this year!")),
            (Loc.T("Got any plans for the weekend?"), Loc.T("Sofa. Telly. Takeaway. Bliss.")),
        };

        private static readonly Dictionary<CustomerType, (string, string)[]> TypeTalk = new()
        {
            [CustomerType.Student] = new[]
            {
                (Loc.T("I've got a 9am tomorrow."), Loc.T("You're not going, are you?")),
                (Loc.T("My loan comes in Friday."), Loc.T("Drinks are on you then!")),
                (Loc.T("Have you started the essay?"), Loc.T("What essay?!")),
            },
            [CustomerType.OfficeWorker] = new[]
            {
                (Loc.T("Dave's called ANOTHER meeting."), Loc.T("That man loves a meeting.")),
                (Loc.T("I've got 400 unread emails."), Loc.T("Just declare bankruptcy on them.")),
                (Loc.T("Are you in Monday?"), Loc.T("Working from home. Wink wink.")),
            },
            [CustomerType.Pensioner] = new[]
            {
                (Loc.T("This used to be a lovely pub, you know."), Loc.T("Back when a pint was 40p.")),
                (Loc.T("My knee's playing up again."), Loc.T("Rain coming then.")),
                (Loc.T("Our Sandra's having another baby."), Loc.T("That's six now, isn't it?")),
            },
            [CustomerType.Lad] = new[]
            {
                (Loc.T("Leg day tomorrow, lads."), Loc.T("You've said that for three years.")),
                (Loc.T("Shots after this?"), Loc.T("Absolutely not. ...Go on then.")),
                (Loc.T("Did you see what Jonno did Saturday?"), Loc.T("Legend. Absolute legend.")),
            },
            [CustomerType.SportsFan] = new[]
            {
                (Loc.T("That ref was a disgrace Saturday."), Loc.T("Robbed. We were ROBBED.")),
                (Loc.T("We need a new striker."), Loc.T("We need a new everything.")),
                (Loc.T("Fancy the derby?"), Loc.T("3-1 us. Mark my words.")),
            },
            [CustomerType.Local] = new[]
            {
                (Loc.T("Is it me or is the bus always late now?"), Loc.T("It's not you. It's the bus.")),
                (Loc.T("They've closed the bakery on the corner."), Loc.T("End of an era, that.")),
                (Loc.T("You going to the car boot Sunday?"), Loc.T("If it's not chucking it down.")),
            },
        };

        private static readonly (string, string)[] CoupleTalk =
        {
            (Loc.T("Shall we get a takeaway after?"), Loc.T("Chinese? Or Indian?")),
            (Loc.T("Your mum rang again."), Loc.T("Course she did.")),
            (Loc.T("Love you, you know."), Loc.T("...You've had three pints.")),
            (Loc.T("We should do this more often."), Loc.T("Every Friday. Deal.")),
        };

        private static readonly (string, string)[] Arguments =
        {
            (Loc.T("You ALWAYS do this!"), Loc.T("Do WHAT?! I've done nothing!")),
            (Loc.T("It was your round!"), Loc.T("I got the last one, you tight git!")),
            (Loc.T("Say that again. Go on."), Loc.T("I'll say it as many times as I like!")),
            (Loc.T("You're embarrassing me."), Loc.T("Oh, here we go...")),
            (Loc.T("Your team's rubbish."), Loc.T("At least we've won something this century!")),
            (Loc.T("Who were you texting?"), Loc.T("No one! It was my mum!")),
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
            0 => (Loc.T("Alright? Haven't seen you in here before."), Loc.T("First time. Seems alright, this place.")),
            1 => (Loc.T("Is anyone sitting here?"), Loc.T("Go for it, mate.")),
            2 => (Loc.T("Don't I know you from somewhere?"), Loc.T("Ha, you probably do. Everyone knows me.")),
            _ => (Loc.T("What you drinking?"), Loc.T("Whatever's cheapest, honestly.")),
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

            if (c.Troublemakers > 0) bad.Add(Loc.T("Can someone sort that idiot out? Ruining it for everyone."));
            if (!Building.ToiletCubicle.AnyUsable) bad.Add(Loc.T("No toilets?! I've had to go in the alley."));

            if (c.PriceRatio > c.Tolerance * 0.95f) bad.Add(Loc.F("The {0}'s getting a bit steep, if I'm honest.", drink));
            else if (c.PriceRatio < c.Tolerance * 0.75f) good.Add(Loc.F("Cheapest {0} round here. Don't tell anyone.", drink));

            if (c.HasBeenServed)
            {
                if (c.WorstMood < 0.35f) bad.Add(Loc.T("Took forever to get served. You need more staff."));
                else if (c.WorstMood > 0.8f) good.Add(Loc.T("Service is quick, I'll give you that."));
            }

            if (Building.ToiletCubicle.DirtyCount > 0) bad.Add(Loc.T("Have you seen the state of the gents? Someone wants to get a mop in there."));
            if (Bar.Spill.All.Count >= 2) bad.Add(Loc.T("Floor's swimming in beer. My shoes are sticking to it."));
            if (c.Ambience < 0.25f) bad.Add(Loc.T("It's a bit grim in here. Could do with a bit of love."));
            else if (c.Ambience > 0.65f) good.Add(Loc.T("Lovely in here now. Proper cosy."));

            // What their sort of person wishes you had.
            switch (c.Type)
            {
                case CustomerType.SportsFan:
                    if (c.Tonight == ThemeNight.Sports) good.Add(Loc.T("Footy on the telly! This is what I come for."));
                    else bad.Add(Loc.T("You want to put the football on more often."));
                    break;
                case CustomerType.Student:
                    if (c.Tonight == ThemeNight.Karaoke || c.Tonight == ThemeNight.Quiz) good.Add(Loc.T("Love a bit of ") + ThemeNights.Name(c.Tonight).ToLowerInvariant() + "!");
                    else bad.Add(Loc.T("You should do a student night. Cheap cider, loud music."));
                    break;
                case CustomerType.Pensioner:
                    if (c.Tonight == ThemeNight.Karaoke || c.Tonight == ThemeNight.LiveMusic) bad.Add(Loc.T("Bit loud for me tonight, love."));
                    else good.Add(Loc.T("Nice and quiet. Just how I like it."));
                    break;
                case CustomerType.Lad:
                    if (!Building.Placeable.Any(FurnitureType.PoolTable)) bad.Add(Loc.T("Get a pool table in, you'd make a fortune."));
                    else good.Add(Loc.T("Decent pool table, this."));
                    break;
                case CustomerType.OfficeWorker:
                    bad.Add(Loc.T("Shame you don't do food. I'd come for lunch."));
                    break;
                default:
                    if (!Building.Placeable.Any(FurnitureType.PicnicTable)) bad.Add(Loc.T("A beer garden would be nice for the summer."));
                    else good.Add(Loc.T("Love the beer garden."));
                    break;
            }

            string line;
            if (bad.Count == 0 && good.Count == 0) line = Loc.T("Can't complain. It's a pub, isn't it?");
            else if (bad.Count == 0) line = good[Random.Range(0, good.Count)] + (c.IsRegular ? Loc.T(" Best local around.") : "");
            else if (good.Count == 0) line = bad[0] + (bad.Count > 1 ? " " + bad[1] : "");
            else line = good[Random.Range(0, good.Count)] + " But " + LowerFirst(bad[0]);

            return Slur(line, c.Drunk);
        }

        /// <summary>"How's your night?"</summary>
        public static string HowsYourNight(float patience, float drunk, bool troublemaker, int drinksHad)
        {
            string line;
            if (troublemaker) line = Loc.T("What's it to YOU?!");
            else if (drunk > 0.75f) line = Loc.T("Bes' night EVER. I love you. I love this pub.");
            else if (drunk > 0.45f) line = Loc.T("Ahh, I'm merry now. Lovely stuff.");
            else if (patience < 0.3f) line = Loc.T("It'd be better if I could get a drink!");
            else if (drinksHad == 0) line = Loc.T("Just got here. Ask me in an hour.");
            else line = Loc.T("Not bad, not bad. Nice to unwind.");
            return Slur(line, drunk);
        }

        /// <summary>"Tell me about yourself"</summary>
        public static string AboutMe(in Identity id, bool regular, int visits)
        {
            string job = id.Job.StartsWith("Retired") ? $"I'm {id.Job.ToLowerInvariant()}, me."
                : id.Job.StartsWith("Student") ? $"I'm a student. {id.Job.Substring(9).TrimEnd(')')}, if you must know."
                : $"I'm a {id.Job.ToLowerInvariant()}.";
            string from = Loc.F("{0}, from {1}.", id.First, id.Town);
            string drink = Loc.F("{0}'s my drink.", Drinks.StyleName(id.Favourite));
            string loyal = regular ? Loc.F(" Been coming in here {0} times now!", visits) : "";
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
