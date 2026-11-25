using System.Collections.Generic;
using BarOwner.Bar;
using BarOwner.Events;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Customers
{
    /// <summary>Things you can ask a customer (the talk panel offers three at a time).</summary>
    public enum Ask : byte
    {
        None = 0, HowsNight, Opinion, Job, Town, Drink, WithWho, Weekend, Regular, Gossip, News, Theme, Team,
        Uni, Work, OldDays, Gym, Recommend, Joke, Dob, StarSign, Congrats, Commiserate, OnTheHouse, TeamBanter,
        TeamCheer, Holiday, Family, Telly, Music, LastOrders, Kids,
    }

    /// <summary>Things customers (or their mates) ask YOU. Each has three replies.</summary>
    public enum TheirAsk : byte
    {
        None = 0, HowLong, Trouble, BestPint, Food, WhatsOn, Busy, Hiring, BuyYouOne, PricesSteep, AreYouLandlord,
        SeeingAnyone, TextEx, Football, Advice, Wifi, Recommend, Ghost,
    }

    /// <summary>Everything about a customer (and the pub) that a conversation can use. Built on the server.</summary>
    public struct TalkContext
    {
        public Identity Id;
        public CustomerType Type;
        public float Drunk, Mood;
        public bool Troublemaker, Regular, Sloshed;
        public int Visits, DrinksHad, Seed;
        public GroupKind Group;
        public string[] Mates;           // first names of mates still here
        public LifeEvent Life;
        public bool LifeKnown;           // they've told you their news this visit
        public ThemeNight Tonight;
        public DrinkType Drink;          // what they're drinking / last had
        public string Gripe, Liked;      // their worst complaint / best bit of the night so far (may be null)
        public int Crowd, Capacity;
        public bool HasKitchen, HasPool, HasDarts, HasTelly, HasJukebox;
        public float PriceRatio;
        public string WhatsOn;           // "quiz night on Thursday", or null
        public int PintPence;            // what their drink costs here

        public string First => Id.First;
        public string Partner => Group == GroupKind.Couple && Mates != null && Mates.Length > 0 ? Mates[0] : null;
        public bool Young => Id.CardAge < 25;
        public bool Retired => Id.Job.StartsWith("Retired");
        public bool Student => Id.Job.StartsWith("Student");
        public string Subject => Student ? Id.Job.Substring(9).TrimEnd(')') : null;
        public string Team => Conversations.TeamFor(Seed);
    }

    /// <summary>
    /// What customers say when you talk to them: answers that depend on who they are (type, job, town, age, drink,
    /// who they're with, their news, how drunk and how happy), questions they ask you back, and what their mates
    /// chip in with. Server-side only; lines go to the talking player (and as a speech bubble to everyone).
    /// </summary>
    public static class Conversations
    {
        private static T Pick<T>(IReadOnlyList<T> list) => list[Random.Range(0, list.Count)];
        private static bool Chance(float p) => Random.value < p;

        public static string TeamFor(int seed)
        {
            string[] places = { "Stockport", "Wigan", "Salford", "Oldham", "Bolton", "Bury", "Rochdale", "Warrington" };
            string[] kinds = { "County", "Athletic", "City", "Wanderers", "Rovers", "Town", "United", "Borough" };
            var rng = new System.Random(seed * 7 + 3);
            return $"{places[rng.Next(places.Length)]} {kinds[rng.Next(kinds.Length)]}";
        }

        private static string StarSign(int day, int month)
        {
            int[] cut = { 20, 19, 21, 20, 21, 21, 23, 23, 23, 23, 22, 22 };
            string[] signs = { "Capricorn", "Aquarius", "Pisces", "Aries", "Taurus", "Gemini", "Cancer", "Leo", "Virgo", "Libra", "Scorpio", "Sagittarius", "Capricorn" };
            return day < cut[month - 1] ? signs[month - 1] : signs[month];
        }

        private static readonly string[] MonthNames = { "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December" };

        // ================================================================ what you can ask

        /// <summary>What's worth asking this person right now (higher = more likely to be offered).</summary>
        public static void Candidates(in TalkContext c, List<(Ask ask, float weight)> into)
        {
            into.Clear();
            void Add(Ask a, float w) => into.Add((a, w));
            Add(Ask.HowsNight, 1.4f);
            Add(Ask.Opinion, 1.2f);
            Add(Ask.Job, 1.1f);
            Add(Ask.Town, 0.9f);
            Add(Ask.Drink, 0.8f);
            if (c.Mates != null && c.Mates.Length > 0) Add(Ask.WithWho, 1.0f);
            Add(Ask.Weekend, 0.7f);
            Add(Ask.Regular, c.Regular ? 1.3f : 0.8f);
            Add(Ask.Gossip, c.Regular || c.Type == CustomerType.Local || c.Type == CustomerType.Pensioner ? 1.0f : 0.5f);
            if (!c.LifeKnown) Add(Ask.News, c.Life != LifeEvent.None ? 1.2f : 0.6f);
            if (c.Tonight != ThemeNight.None) Add(Ask.Theme, 1.3f);
            if (c.Type is CustomerType.SportsFan or CustomerType.Lad || Chance(0.25f)) Add(Ask.Team, c.Type == CustomerType.SportsFan ? 1.4f : 0.7f);
            if (c.Student) Add(Ask.Uni, 1.2f);
            if (c.Type == CustomerType.OfficeWorker) Add(Ask.Work, 1.2f);
            if (c.Type == CustomerType.Pensioner) Add(Ask.OldDays, 1.3f);
            if (c.Type == CustomerType.Lad) Add(Ask.Gym, 1.0f);
            Add(Ask.Recommend, 0.8f);
            Add(Ask.Joke, 0.6f);
            Add(Ask.Holiday, 0.5f);
            if (c.Id.Age > 28 && c.Type != CustomerType.Student) Add(Ask.Family, 0.6f);
            if (c.HasTelly) Add(Ask.Telly, 0.4f);
            if (c.Type is CustomerType.Student or CustomerType.Lad or CustomerType.Local) Add(Ask.Music, 0.5f);
            // Checking someone who looks young.
            if (c.Young) { Add(Ask.Dob, 1.1f); Add(Ask.StarSign, 0.8f); }
            else Add(Ask.Dob, 0.15f);
        }

        /// <summary>What you say (the button).</summary>
        public static string Label(Ask a, in TalkContext c) => a switch
        {
            Ask.HowsNight => Loc.T("How's your night going?"),
            Ask.Opinion => Loc.T("What do you make of the place?"),
            Ask.Job => c.Student ? Loc.T("What are you studying?") : c.Retired ? Loc.T("What did you do before you retired?") : Loc.T("What do you do for a living?"),
            Ask.Town => Loc.T("Where are you from?"),
            Ask.Drink => Loc.F("How's the {0}?", Drinks.NameInText(c.Drink)),
            Ask.WithWho => c.Group == GroupKind.Couple ? Loc.T("Is this your other half?") : Loc.T("Who are you in with tonight?"),
            Ask.Weekend => Loc.T("Got anything planned this weekend?"),
            Ask.Regular => c.Regular ? Loc.T("Good to see you again! How've you been?") : Loc.T("First time in here?"),
            Ask.Gossip => Loc.T("Heard any good gossip?"),
            Ask.News => Loc.T("Anything new with you?"),
            Ask.Theme => c.Tonight switch
            {
                ThemeNight.Quiz => Loc.T("Are you doing the quiz tonight?"),
                ThemeNight.Karaoke => Loc.T("Going to give us a song tonight?"),
                ThemeNight.LiveMusic => Loc.T("Here for the band?"),
                ThemeNight.Sports => Loc.T("Here for the match?"),
                _ => Loc.F("Enjoying {0}?", ThemeNights.Name(c.Tonight).ToLowerInvariant()),
            },
            Ask.Team => Loc.T("Who do you support?"),
            Ask.Uni => Loc.T("How's uni treating you?"),
            Ask.Work => Loc.T("Good day at the office?"),
            Ask.OldDays => Loc.T("Been drinking round here long?"),
            Ask.Gym => Loc.T("Been to the gym today?"),
            Ask.Recommend => Loc.T("What would make this place better?"),
            Ask.Joke => Loc.T("Want to hear a joke?"),
            Ask.Dob => Loc.T("Remind me, what's your date of birth?"),
            Ask.StarSign => Loc.T("What star sign are you?"),
            Ask.Congrats => c.Life switch
            {
                LifeEvent.Birthday => Loc.T("Happy birthday!"),
                LifeEvent.Engaged => Loc.T("Congratulations! Who's the lucky one?"),
                LifeEvent.NewBaby => Loc.T("Congratulations! Boy or girl?"),
                _ => Loc.T("Well done you, that's brilliant!"),
            },
            Ask.Commiserate => c.Life == LifeEvent.BrokeUp ? Loc.T("Sorry to hear that. Their loss.") : Loc.T("That's rough. Something'll turn up."),
            Ask.OnTheHouse => Loc.T("This one's on the house."),
            Ask.TeamBanter => Loc.F("{0}? They're rubbish!", c.Team),
            Ask.TeamCheer => $"Up the {c.Team.Split(' ')[1]}!",
            Ask.Holiday => Loc.T("Been anywhere nice this year?"),
            Ask.Family => Loc.T("Got any family round here?"),
            Ask.Telly => Loc.T("Watching anything good on telly at the moment?"),
            Ask.Music => Loc.T("What kind of music are you into?"),
            Ask.Kids => Loc.T("How are the kids?"),
            _ => "...",
        };

        // ================================================================ what they answer

        /// <summary>Their answer, plus how it went (mood change) and anything you can follow up with.</summary>
        public static string Answer(Ask a, in TalkContext c, out float mood, List<Ask> followUps)
        {
            mood = 0.01f; // a natter with the landlord is nice
            followUps?.Clear();
            if (c.Troublemaker) { mood = 0f; return Pick(Hostile); }
            string line = a switch
            {
                Ask.Job => JobLine(c),
                Ask.Town => TownLine(c),
                Ask.Drink => DrinkLine(c),
                Ask.WithWho => WithWhoLine(c),
                Ask.Weekend => Pick(Weekend(c)),
                Ask.Regular => RegularLine(c),
                Ask.News => NewsLine(c, followUps),
                Ask.Theme => ThemeLine(c),
                Ask.Team => TeamLine(c, followUps),
                Ask.Uni => Pick(UniLines).Replace("{subject}", c.Subject ?? "my course"),
                Ask.Work => Pick(WorkLines),
                Ask.OldDays => Pick(OldDaysLines),
                Ask.Gym => Pick(GymLines),
                Ask.Recommend => RecommendLine(c),
                Ask.Joke => JokeLine(c, ref mood),
                Ask.Dob => DobLine(c),
                Ask.StarSign => StarSignLine(c),
                Ask.Congrats => CongratsLine(c, ref mood, followUps),
                Ask.Commiserate => CommiserateLine(c, ref mood, followUps),
                Ask.OnTheHouse => OnTheHouseLine(c, ref mood),
                Ask.TeamBanter => BanterLine(c, ref mood),
                Ask.TeamCheer => CheerLine(c, ref mood),
                Ask.Holiday => Pick(HolidayLines(c)),
                Ask.Family => FamilyLine(c, followUps),
                Ask.Kids => Pick(KidsLines),
                Ask.Telly => Pick(TellyLines(c)),
                Ask.Music => Pick(MusicLines(c)),
                Ask.Gossip => null, // the customer handles these (they need the pub's state)
                _ => Loc.T("Eh?"),
            };
            return line == null ? null : Fill(line, c);
        }

        private static string Fill(string line, in TalkContext c) => line
            .Replace("{first}", c.First).Replace("{town}", c.Id.Town).Replace("{job}", c.Id.Job.ToLowerInvariant())
            .Replace("{drink}", Drinks.NameInText(c.Drink)).Replace("{fav}", Drinks.StyleName(c.Id.Favourite).ToLowerInvariant())
            .Replace("{team}", c.Team).Replace("{partner}", c.Partner ?? "the other half")
            .Replace("{mate}", c.Mates != null && c.Mates.Length > 0 ? c.Mates[0] : "my mate");

        private static readonly string[] Hostile =
        {
            Loc.T("What's it got to do with YOU?"), Loc.T("Leave it, landlord."), Loc.T("Do I look like I want a chat?"), Loc.T("Go and pour something."),
        };

        private static readonly Dictionary<string, string[]> JobLines = new()
        {
            ["Postie"] = new[] { "I'm a postie. Twelve miles a day and every dog in {town} hates me.", "Royal Mail. Up at four, done by one, in here by five." },
            ["Nurse"] = new[] { "Nurse, A&E. You don't want to know what I saw today.", "Nursing. Three twelve-hour shifts and this pint's earned." },
            ["Hairdresser"] = new[] { "Hairdresser. I could sort that fringe of yours out, you know.", "I do hair. Everyone tells me everything. EVERYTHING." },
            ["Shop manager"] = new[] { "I manage the Co-op on the high street. Living the dream.", "Shop manager. If one more person asks for a manager, I'll scream. I AM the manager." },
            ["Chef"] = new[] { "I'm a chef. Don't ask me to look at your kitchen, I'm off duty.", "Chef. Fourteen hours on my feet. Pint, please, and no food chat." },
            ["Builder"] = new[] { "Builder. If you ever want that wall knocking through, I'm your man.", "Building trade. I've been staring at your ceiling. Who did that?" },
            ["Care worker"] = new[] { "Care worker. Best and worst job in the world, all at once.", "I look after old folk. They're funnier than you'd think." },
            ["Painter & decorator"] = new[] { "Painter and decorator. Your skirting boards need a coat, by the way.", "I paint houses. Magnolia, mostly. So much magnolia." },
            ["Butcher"] = new[] { "Butcher. Best sausages in {town}, ask anyone.", "I'm a butcher. Third generation. Me granddad had the shop." },
            ["Accountant"] = new[] { "Accountant. Yes, it's as exciting as it sounds.", "I'm an accountant. I've already worked out your margins on this pint. Don't worry." },
            ["HR manager"] = new[] { "HR. I can't talk about it. Literally, there's an NDA.", "Human resources. Basically a professional babysitter." },
            ["Estate agent"] = new[] { "Estate agent. I know, I know. Somebody's got to do it.", "I sell houses. This place would go for a fortune as flats, you know. Just saying." },
            ["Insurance broker"] = new[] { "Insurance. Have you got public liability for that dartboard? Just asking.", "I'm in insurance. I see risk everywhere. Like that keg by the stairs." },
            ["Solicitor"] = new[] { "Solicitor. Conveyancing, mostly. Very glamorous.", "I'm a solicitor. If anyone slips on a spill, have my card. Joking. Mostly." },
            ["Marketing exec"] = new[] { "Marketing. You need an Instagram for this place. Seriously.", "I do marketing. I'd call this place 'authentic'. That's a compliment." },
            ["IT support"] = new[] { "IT support. Have you tried turning it off and on again? Sorry. Habit.", "I fix computers. Mostly I tell people to restart them." },
            ["Bank clerk"] = new[] { "I work at the bank. What's left of it. They keep shutting branches.", "Bank clerk. Counting other people's money all day." },
            ["Retired miner"] = new[] { "Down the pit thirty-one years, me. Hardest work there is.", "I was a miner. Lungs aren't what they were, but the thirst is." },
            ["Retired teacher"] = new[] { "Taught maths for forty years. Still mark the menu boards in my head.", "Teacher. I taught half the people in this pub. Some of them should've listened." },
            ["Retired nurse"] = new[] { "Nursing, forty years. I've seen it all, love. Twice.", "I was a midwife. Delivered half of {town}." },
            ["Retired postman"] = new[] { "Postman for thirty years. Knew every house in {town}.", "I did the post. Back when you got proper letters." },
            ["Retired bus driver"] = new[] { "Drove the 42 for twenty-six years. Never once on time.", "Bus driver. I could do the route blindfolded. Nearly did, some nights." },
            ["Retired"] = new[] { "Oh, a bit of everything. Factory, shops, the council. Retired now, thank God.", "Worked all my life. Now I do the crossword and come in here." },
            ["Scaffolder"] = new[] { "Scaffolder. Up a pole in the rain all day. Pint's well earned.", "Scaffolding. I'm not scared of heights, I'm scared of the gaffer." },
            ["Plasterer"] = new[] { "Plasterer. Look at my hands. That's a day's work, that.", "I'm a spread. Plasterer. Your ceiling's got a crack, by the way." },
            ["Warehouse"] = new[] { "Warehouse. Picking orders for twelve hours. My feet are destroyed.", "I work at the big distribution place on the ring road. Robots are coming for my job." },
            ["Electrician"] = new[] { "Sparky. Your tap lights are wired wrong, I noticed.", "Electrician. Don't ask me to look at anything, I'm off the clock." },
            ["Gym instructor"] = new[] { "Personal trainer. This is my cheat day. Don't tell my clients.", "I work at the gym. Protein shake for breakfast, pint for tea. Balance." },
            ["Delivery driver"] = new[] { "Delivery driver. Two hundred drops today. Every single one a flat.", "I drive a van. If you've had a parcel left in your bin, sorry, that was me." },
            ["Roofer"] = new[] { "Roofer. Your guttering's hanging off round the side, by the way.", "I do roofs. Lovely views, terrible pay." },
            ["Taxi driver"] = new[] { "Taxi driver. I'll be driving half this lot home later.", "I drive a cab. The stories I could tell you. Won't, mind." },
            ["Mechanic"] = new[] { "Mechanic. Got my own garage on the industrial estate.", "I fix cars. That noise your car makes? Yeah, it's serious." },
            ["PE teacher"] = new[] { "PE teacher. Thirty kids and one football. Every day.", "I teach PE. I'm the reason half of {town} hates cross-country." },
            ["Plumber"] = new[] { "Plumber. Your gents' cistern runs, I heard it.", "Plumbing. People pay me a fortune to unblock things. Don't knock it." },
            ["Bookie"] = new[] { "I work at the bookies. The house always wins, mate.", "Bookmaker. I'll give you odds on anything. Even this conversation." },
            ["Season ticket holder"] = new[] { "Work? I live for the weekend. Season ticket at {team}, twenty years.", "I do a bit of this and that. Mainly I watch {team}." },
        };

        private static string JobLine(in TalkContext c)
        {
            if (c.Student) return Pick(StudentJobLines).Replace("{subject}", c.Subject);
            return JobLines.TryGetValue(c.Id.Job, out var lines) ? Pick(lines) : "I'm a {job}. Pays the bills. Just about.";
        }

        private static readonly string[] StudentJobLines =
        {
            Loc.T("{subject}. Don't ask me what I'll do with it."), Loc.T("I'm doing {subject}. Second year. Allegedly."),
            Loc.T("{subject} at the uni. My mum thinks I'm in the library right now."), Loc.T("{subject}. I've got a deadline Friday and I've written the title."),
        };

        private static readonly Dictionary<string, string> TownQuirks = new()
        {
            ["Stockport"] = "the viaduct and the hat museum. Don't laugh, it's good.",
            ["Wigan"] = "pies. Best pies in the world. Fight me.",
            ["Salford"] = "the Quays. All posh flats now.",
            ["Oldham"] = "hills. Everywhere's uphill in Oldham, both ways.",
            ["Bolton"] = "the Wanderers. Suffering since 1874.",
            ["Bury"] = "black pudding. Proper stuff, from the market.",
            ["Rochdale"] = "the town hall. Gorgeous building, shame about the rest.",
            ["Leigh"] = "rugby league. Don't mention football round there.",
            ["Stretford"] = "the Mall. And being next to Old Trafford.",
            ["Sale"] = "the water park. Lovely walk on a Sunday.",
            ["Warrington"] = "IKEA. That's it. That's Warrington.",
            ["Ashton"] = "the market. Biggest outdoor market round here.",
            ["Hyde"] = "nothing. Nothing ever happens in Hyde.",
            ["Altrincham"] = "being posh. We've got a market hall that sells forty-quid cheese.",
            ["Eccles"] = "cakes! The Eccles cake. Very proud.",
            ["Prestwich"] = "the clough. Nice for a walk. And the Metrolink.",
            ["Denton"] = "hats. Used to be the hat capital of the world.",
            ["Middleton"] = "the old church. And not much else, if I'm honest.",
        };

        private static string TownLine(in TalkContext c)
        {
            string quirk = TownQuirks.TryGetValue(c.Id.Town, out var q) ? q : "not a lot.";
            return Random.Range(0, 3) switch
            {
                0 => Loc.F("{0}, born and bred. It's famous for {1}", c.Id.Town, quirk),
                1 => Loc.F("{0}. You know what it's known for? {1}{2}", c.Id.Town, char.ToUpperInvariant(quirk[0]), quirk.Substring(1)),
                _ => c.Type == CustomerType.Pensioner ? Loc.F("{0}. Lived there all my life, same street. It's known for {1}", c.Id.Town, quirk)
                    : $"I'm from {c.Id.Town}. Moved here for work, went back for the {(c.Id.Town == "Wigan" ? "pies" : "family")}.",
            };
        }

        private static string DrinkLine(in TalkContext c)
        {
            bool favourite = Drinks.StyleOf(c.Drink) == c.Id.Favourite;
            if (c.DrinksHad == 0) return Loc.T("Haven't got one yet! That's sort of your department.");
            if (c.PriceRatio > 1.3f) return Pick(new[] { Loc.T("It's good. For what I paid, it should be liquid gold."), Loc.T("Nice pint. Pricey, mind.") });
            if (c.Sloshed) return Loc.T("Bes' {drink} I've ever had. Probably. I can't feel my face.");
            return favourite
                ? Pick(new[] { Loc.T("Lovely. {drink}'s my drink, always has been."), Loc.T("Spot on. You keep a good cellar."), Loc.T("Cracking. Could drink this all night. Might do.") })
                : Pick(new[] { Loc.T("Not bad. I'm more of a {fav} person, really."), Loc.T("It's alright. Wanted a {fav}, but this'll do."), Loc.T("Good, yeah. Bit of a change for me.") });
        }

        private static string WithWhoLine(in TalkContext c)
        {
            if (c.Mates == null || c.Mates.Length == 0) return Loc.T("Just me tonight. Bit of peace.");
            if (c.Group == GroupKind.Couple)
                return Pick(new[] { Loc.T("This is {partner}. We've been together eleven years. Feels like twenty."), Loc.T("Yeah, that's {partner}. Date night. Very romantic, a pub on a weeknight."), Loc.T("{partner}, yeah. They chose here, so if it's rubbish, blame them.") });
            string names = c.Mates.Length == 1 ? c.Mates[0] : string.Join(", ", c.Mates, 0, c.Mates.Length - 1) + " and " + c.Mates[c.Mates.Length - 1];
            return c.Type switch
            {
                CustomerType.Lad => Loc.F("The lads! {0}. We've known each other since primary.", names),
                CustomerType.Student => Loc.F("{0}. We live together. Send help.", names),
                CustomerType.OfficeWorker => Loc.F("Work lot. {0}. Leaving do, sort of. Nobody's actually leaving.", names),
                CustomerType.Pensioner => Loc.F("{0}. We've been coming in together forty years.", names),
                CustomerType.SportsFan => Loc.F("{0}. Same seats at the match for fifteen years.", names),
                _ => Loc.F("{0}. Usual crowd.", names),
            };
        }

        private static string[] Weekend(in TalkContext c) => c.Type switch
        {
            CustomerType.Student => new[] { Loc.T("Weekend? It's always the weekend."), Loc.T("House party Saturday. You should come. Actually, don't.") },
            CustomerType.Lad => new[] { Loc.T("Five-a-side Sunday, then a roast, then sleep."), Loc.T("Stag do in Newcastle. Pray for me.") },
            CustomerType.OfficeWorker => new[] { Loc.T("Absolutely nothing. That's the plan. Nothing."), Loc.T("Kids' birthday party. Thirty six-year-olds and a bouncy castle.") },
            CustomerType.Pensioner => new[] { Loc.T("Grandkids are coming round. I'll need a lie down after."), Loc.T("Car boot Sunday. I'll find something I don't need.") },
            CustomerType.SportsFan => new[] { Loc.T("Away day. Coach leaves at seven. In the morning!"), Loc.T("Match, pub, match on telly, pub. Perfect.") },
            _ => new[] { Loc.T("Garden centre. Living on the edge."), Loc.T("Decorating the back bedroom. Third weekend in a row."), Loc.T("Car boot Sunday morning. Then here.") },
        };

        private static string RegularLine(in TalkContext c)
        {
            if (c.Regular)
                return c.Visits switch
                {
                    > 15 => Loc.T("Same as always! This is my second living room, this."),
                    > 6 => Loc.T("Not bad, ta. Can't keep away, can I?"),
                    _ => Loc.T("Good, ta! Told a few people about this place, you know."),
                };
            return c.Visits > 0 ? Loc.T("Been in once or twice. It's grown on me.") : Pick(new[] { Loc.T("First time! Walked past loads, thought I'd try it."), Loc.T("First time, yeah. A mate said it's alright."), Loc.T("First time. Had to get out of the house.") });
        }

        private static string NewsLine(in TalkContext c, List<Ask> followUps)
        {
            switch (c.Life)
            {
                case LifeEvent.Birthday: followUps?.Add(Ask.Congrats); followUps?.Add(Ask.OnTheHouse); return "It's my birthday this week! {age} and still going.".Replace("{age}", c.Id.Age.ToString());
                case LifeEvent.Engaged: followUps?.Add(Ask.Congrats); followUps?.Add(Ask.OnTheHouse); return Loc.T("I've only gone and got engaged!");
                case LifeEvent.NewBaby: followUps?.Add(Ask.Congrats); return Loc.T("I'm a parent! Haven't slept in a week. This pint is medicinal.");
                case LifeEvent.Promotion: followUps?.Add(Ask.Congrats); return Loc.T("Got promoted! More money, more meetings.");
                case LifeEvent.NewJob: followUps?.Add(Ask.Congrats); return Loc.T("Started a new job Monday. So far so good.");
                case LifeEvent.BrokeUp: followUps?.Add(Ask.Commiserate); followUps?.Add(Ask.OnTheHouse); return Loc.T("Got dumped. Over text. Who does that?");
                case LifeEvent.LostJob: followUps?.Add(Ask.Commiserate); followUps?.Add(Ask.OnTheHouse); return Loc.T("Lost my job. They 'restructured'. That's what they call it.");
                default:
                    return Pick(new[] { Loc.T("Not really. Same old, same old."), Loc.T("Nothing much. Boiler packed in. That's my news."), Loc.T("Not a lot. Got a new phone. Can't work it."), Loc.T("Nah. Quiet life, me.") });
            }
        }

        private static string ThemeLine(in TalkContext c)
        {
            bool keen = c.Type switch
            {
                CustomerType.Student or CustomerType.Lad => c.Tonight != ThemeNight.Quiz || Chance(0.5f),
                CustomerType.Pensioner => c.Tonight == ThemeNight.Quiz,
                CustomerType.SportsFan => c.Tonight == ThemeNight.Sports || Chance(0.4f),
                CustomerType.OfficeWorker => c.Tonight == ThemeNight.Quiz || Chance(0.4f),
                _ => Chance(0.6f),
            };
            return c.Tonight switch
            {
                ThemeNight.Quiz => keen ? Loc.T("Course! We're going to win. We always say that.") : Loc.T("Me? I don't know anything. I'm here for the beer."),
                ThemeNight.Karaoke => keen ? (c.Drunk > 0.4f ? Loc.T("Two more pints and I'm doing Bohemian Rhapsody. All of it.") : Loc.T("Maybe. Need some Dutch courage first.")) : Loc.T("Absolutely not. Nobody needs to hear that."),
                ThemeNight.LiveMusic => keen ? Loc.T("Yeah! Heard they're good. I'll be at the front.") : Loc.T("Bit loud for me, but go on, it's nice to have it."),
                ThemeNight.Sports => keen ? Loc.T("Wouldn't miss it. Big one tonight.") : Loc.T("Not really my thing. They've got the telly on loud, haven't they?"),
                _ => keen ? Loc.T("Yeah, it's a laugh!") : Loc.T("It's alright. Bit much for me."),
            };
        }

        private static string TeamLine(in TalkContext c, List<Ask> followUps)
        {
            if (c.Type is CustomerType.SportsFan or CustomerType.Lad || Chance(0.4f))
            {
                followUps?.Add(Ask.TeamBanter);
                followUps?.Add(Ask.TeamCheer);
                return c.Type == CustomerType.SportsFan
                    ? Pick(new[] { Loc.T("{team}. Through thick and thin. Mostly thin."), Loc.T("{team}, till I die. Which might be soon, the way they're playing."), Loc.T("{team}. Season ticket, same seat, twenty years.") })
                    : Pick(new[] { Loc.T("{team}, obviously."), Loc.T("{team}. Don't start."), Loc.T("{team}. We're due a good season. We've been due one since I was born.") });
            }
            return Pick(new[] { Loc.T("I don't really follow football. Is that allowed in here?"), Loc.T("Nobody. I like the cricket, if that counts."), Loc.T("My husband's {team}. I support whoever's beating them.") });
        }

        private static string BanterLine(in TalkContext c, ref float mood)
        {
            bool takesIt = c.Type == CustomerType.Lad || c.Drunk > 0.4f || Chance(0.4f);
            mood = takesIt ? 0.02f : -0.04f;
            return takesIt ? Pick(new[] { Loc.T("Ha! Says you. Who do YOU support? Thought so."), Loc.T("Cheeky. You're barred from my Christmas card list."), Loc.T("Oi! I'll remember that next time I'm buying.") })
                : Pick(new[] { Loc.T("Steady on. That's personal, that."), Loc.T("Wow. Some things you don't joke about."), Loc.T("Right. I'm drinking up, then.") });
        }

        private static string CheerLine(in TalkContext c, ref float mood)
        {
            mood = 0.05f;
            return Pick(new[] { Loc.T("YES! Finally, a landlord with taste!"), Loc.T("Up the {team}! Get this man a pint! Oh wait."), Loc.T("That's why I drink here. Proper pub, this.") });
        }

        private static readonly string[] UniLines =
        {
            Loc.T("{subject}'s fine. It's the 9ams that'll kill me."), Loc.T("Loving it. Not the work, obviously. The rest of it."),
            Loc.T("Got my results back. Let's just say this pint's a commiseration."), Loc.T("Skint. Absolutely skint. My loan's gone on rent and this."),
            Loc.T("Good! I've joined four societies and been to none of them."),
        };

        private static readonly string[] WorkLines =
        {
            Loc.T("Seven meetings. Seven. Could've all been emails."), Loc.T("My boss called me 'a team player'. I think that was an insult."),
            Loc.T("Spent the afternoon fixing the printer. I'm in finance."), Loc.T("Good actually! Closed a big deal. These are on expenses. Kidding. Probably."),
            Loc.T("Someone microwaved fish in the office again. War has been declared."),
        };

        private static readonly string[] OldDaysLines =
        {
            Loc.T("Since before you were born, love. This was a Boddingtons pub back then."), Loc.T("Forty years. I met my wife at that bar. Different carpet."),
            Loc.T("Used to be five pubs on this street. You're the last one. Don't you dare close."), Loc.T("Long enough to remember when you could smoke in here. Horrible, really. Miss it."),
            Loc.T("My dad brought me in for my first pint. Sat right over there."),
        };

        private static readonly string[] GymLines =
        {
            Loc.T("Leg day. I can't feel anything below the waist. Pint's for recovery."), Loc.T("Course. Pint's basically a protein shake, isn't it?"),
            Loc.T("Was going to. Came here instead. Tomorrow. Definitely tomorrow."), Loc.T("Every day, mate. Look at these. Go on, look."),
        };

        private static string RecommendLine(in TalkContext c)
        {
            var ideas = new List<string>();
            if (!c.HasKitchen) ideas.Add(Loc.T("Food. A bit of food. Chips, even. I'd stay longer."));
            if (!c.HasPool && c.Type is CustomerType.Lad or CustomerType.Student) ideas.Add(Loc.T("Get a pool table in. Lads'd be in every night."));
            if (!c.HasDarts && c.Type is CustomerType.Local or CustomerType.Pensioner or CustomerType.SportsFan) ideas.Add(Loc.T("A dartboard. Every proper pub has a dartboard."));
            if (!c.HasTelly && c.Type == CustomerType.SportsFan) ideas.Add(Loc.T("A big telly for the football. That's all I ask."));
            if (!c.HasJukebox && c.Type is CustomerType.Student or CustomerType.Local) ideas.Add(Loc.T("A jukebox! Let us pick the music."));
            if (c.PriceRatio > 1.25f) ideas.Add(Loc.T("Knock a bit off the pints and you'd be packed out."));
            if (c.Crowd >= c.Capacity - 1) ideas.Add(Loc.T("More room! You can't move in here."));
            if (c.Tonight == ThemeNight.None && c.WhatsOn == null) ideas.Add(Loc.T("Put a quiz on. Everyone loves a quiz night."));
            if (c.Gripe != null) ideas.Add($"Honestly? Sort out the {c.Gripe.Replace("I ", "")} and you're golden.");
            if (ideas.Count == 0) ideas.Add(Loc.T("Nothing! Don't change a thing. I mean it."));
            return Pick(ideas);
        }

        private static readonly (string joke, string laugh, string groan)[] Jokes =
        {
            (Loc.T("A horse walks into a bar. I say, why the long face?"), Loc.T("HA! Never heard that one!"), Loc.T("...I've heard that one. Every pub, every landlord.")),
            (Loc.T("I used to be addicted to the hokey cokey. But I turned myself around."), Loc.T("Ha! That's terrible! Brilliant!"), Loc.T("Oh no. No, no, no.")),
            (Loc.T("A skeleton walks into a pub. Orders a pint and a mop."), Loc.T("Pfft! A MOP! Love it."), Loc.T("Took me a minute. Still not funny.")),
            (Loc.T("Two aerials got married. Ceremony was rubbish, but the reception was brilliant."), Loc.T("Ha! Reception! I'm stealing that."), Loc.T("Did you get that off a cracker?")),
            (Loc.T("What do you call a fish with no eyes? A fsh."), Loc.T("A FSH! *wheezes*"), Loc.T("That's a children's joke.")),
        };

        private static string JokeLine(in TalkContext c, ref float mood)
        {
            var j = Pick(Jokes);
            bool laughs = c.Drunk > 0.35f || c.Type is CustomerType.Lad or CustomerType.Pensioner || Chance(0.45f);
            mood = laughs ? 0.04f : -0.01f;
            return laughs ? Loc.F("<i>You: \"{0}\"</i>\n{1}", j.joke, j.laugh) : Loc.F("<i>You: \"{0}\"</i>\n{1}", j.joke, j.groan);
        }

        /// <summary>A fake licence holder might not know their own (card's) birthday.</summary>
        private static string DobLine(in TalkContext c)
        {
            string real = $"{c.Id.BirthDay} {MonthNames[c.Id.BirthMonth - 1]} {c.Id.BirthYear}";
            if (!c.Id.IsFake)
                return Pick(new[] { Loc.F("{0}. Why, are you getting me a card?", real), Loc.F("{0}. It's on the licence, look.", real), c.Id.CardAge > 40 ? Loc.F("{0}. Thanks for thinking I look young enough to ask!", real) : $"{real}." });
            // They've learnt the card... or not.
            if (Chance(0.55f))
            {
                int wrongYear = c.Id.BirthYear + (Chance(0.5f) ? 1 : 2);
                return Pick(new[] { Loc.F("Er... {0} {1}... {2}. No! {3}. Sorry, long day.", c.Id.BirthDay, MonthNames[c.Id.BirthMonth - 1], wrongYear, c.Id.BirthYear), Loc.F("It's, um... the {0}th. Of... {1}. Yeah.", c.Id.BirthDay, MonthNames[(c.Id.BirthMonth + 2) % 12]), Loc.T("Why do you need to know that? It's on the card. Just read the card.") });
            }
            return Loc.F("{0}. *too quickly*", real);
        }

        private static string StarSignLine(in TalkContext c)
        {
            string sign = StarSign(c.Id.BirthDay, c.Id.BirthMonth);
            if (c.Id.IsFake && Chance(0.6f)) return Pick(new[] { Loc.T("Star sign? Er... Leo? Is that one?"), Loc.T("I don't really do star signs. Next question."), Loc.F("{0}. I think.", StarSign(c.Id.BirthDay, (c.Id.BirthMonth % 12) + 1)) });
            return c.Type == CustomerType.Student || Chance(0.4f) ? Loc.F("{0}! Which explains a LOT about me.", sign) : Loc.F("{0}, apparently. Don't believe in it, mind.", sign);
        }

        private static string CongratsLine(in TalkContext c, ref float mood, List<Ask> followUps)
        {
            mood = 0.06f;
            if (c.Life == LifeEvent.Birthday) followUps?.Add(Ask.OnTheHouse);
            return c.Life switch
            {
                LifeEvent.Birthday => Loc.T("Thank you! Don't tell anyone, they'll make me do a shot."),
                LifeEvent.Engaged => c.Partner != null ? Loc.T("{partner}! Right there! Look at them pretending not to listen.") : Loc.T("Thank you! Wedding's next summer. You're invited. Maybe."),
                LifeEvent.NewBaby => Pick(new[] { Loc.T("A girl! Seven pounds two. Want to see four hundred photos?"), Loc.T("A little boy! Looks just like my dad. Bald and shouty.") }),
                LifeEvent.Promotion => Loc.T("Ta! First thing I did was book a holiday."),
                _ => Loc.T("Thanks! Means a lot, that."),
            };
        }

        private static string CommiserateLine(in TalkContext c, ref float mood, List<Ask> followUps)
        {
            mood = 0.07f;
            followUps?.Add(Ask.OnTheHouse);
            return c.Life == LifeEvent.BrokeUp
                ? Pick(new[] { Loc.T("Thanks. Yeah. Their loss. Their massive loss."), Loc.T("Cheers. I'm fine. Totally fine. Can I have another?") })
                : Pick(new[] { Loc.T("Ta. Something'll come up. It always does round here."), Loc.T("Thanks. Bit of a shock. Pint helps.") });
        }

        private static string OnTheHouseLine(in TalkContext c, ref float mood)
        {
            mood = 0.14f;
            return c.Life switch
            {
                LifeEvent.Birthday => Loc.T("Aw, you're a star! Best landlord in {town}, that."),
                LifeEvent.BrokeUp or LifeEvent.LostJob => Loc.T("You didn't have to do that. Thank you. Really."),
                _ => Loc.T("Get in! Cheers, landlord!"),
            };
        }

        private static string[] HolidayLines(in TalkContext c) => c.Type switch
        {
            CustomerType.Pensioner => new[] { Loc.T("Llandudno. Same caravan every year since 1974."), Loc.T("Cruise round the Med with the wife. Ate my body weight.") },
            CustomerType.Student => new[] { Loc.T("Interrailing. Saw eleven countries. Remember three."), Loc.T("Holiday? On my loan? Blackpool for a night.") },
            CustomerType.Lad => new[] { Loc.T("Magaluf with the lads. What happens there stays there."), Loc.T("Ibiza. Came back needing a holiday.") },
            CustomerType.OfficeWorker => new[] { Loc.T("Two weeks in Portugal. Checked my emails every day. Hate myself."), Loc.T("Lake District. It rained. It's always raining.") },
            _ => new[] { Loc.T("Tenerife. Lovely. Burnt to a crisp on day one."), Loc.T("Skegness. Don't knock it."), Loc.T("Nowhere. Spent it painting the fence.") },
        };

        private static string FamilyLine(in TalkContext c, List<Ask> followUps)
        {
            bool kids = c.Id.Age > 30 && c.Type != CustomerType.Lad && (c.Seed & 3) != 0;
            if (kids) followUps?.Add(Ask.Kids);
            if (c.Type == CustomerType.Pensioner) return Loc.T("Two kids, five grandkids, one great-grandkid on the way. Christmas is chaos.");
            return kids ? Pick(new[] { Loc.T("Two kids. Teenagers. That's why I'm in here."), Loc.T("A little one at home. Grandma's babysitting. Freedom!") })
                : Pick(new[] { Loc.T("Mum and dad are in {town} still. I ring on a Sunday."), Loc.T("Big family. Six of us. Our mam's a saint.") });
        }

        private static readonly string[] KidsLines =
        {
            Loc.T("Expensive. Loud. Brilliant. In that order."), Loc.T("Eldest wants a phone. She's seven."), Loc.T("Driving me round the bend. Love 'em, mind."),
        };

        private static string[] TellyLines(in TalkContext c) => c.Type switch
        {
            CustomerType.Pensioner => new[] { Loc.T("Countdown. Always Countdown."), Loc.T("Those detective things on a Sunday night. I always guess it.") },
            CustomerType.Student => new[] { Loc.T("Telly? I watch everything on my phone."), Loc.T("Some dating show. It's awful. I've watched the whole series.") },
            _ => new[] { Loc.T("Bake Off. Don't judge me."), Loc.T("Nothing. There's never anything on. Two hundred channels."), Loc.T("Whatever the missus puts on.") },
        };

        private static string[] MusicLines(in TalkContext c) => c.Type switch
        {
            CustomerType.Student => new[] { Loc.T("Bit of everything. Except whatever you've got on."), Loc.T("Indie. Manchester bands, obviously.") },
            CustomerType.Lad => new[] { Loc.T("Proper anthems. Oasis, Stone Roses."), Loc.T("Dance music. Gets you going.") },
            _ => new[] { Loc.T("Northern Soul. Wigan Casino, all-nighters. Them were the days."), Loc.T("Eighties. Nothing good since the eighties.") },
        };

        // ================================================================ what their mates chip in with

        public static string MateChipIn(Ask a, in TalkContext main, string mateFirst, CustomerType mateType, bool partner)
        {
            string them = main.First;
            string line = a switch
            {
                Ask.Job => Pick(new[] { Loc.F("Don't let {0} fool you, they're rubbish at it.", them), Loc.F("Best {0} in {1}, to be fair.", main.Id.Job.ToLowerInvariant(), main.Id.Town), Loc.F("Ask {0} about the time they got locked in at work.", them) }),
                Ask.Town => Pick(new[] { Loc.F("Don't get {0} started on {1}.", them, main.Id.Town), Loc.F("{0}? Couldn't pay me to live there.", main.Id.Town) }),
                Ask.WithWho => partner ? Pick(new[] { Loc.T("Eleven years! Feels like twenty for me too."), Loc.F("Hiya! Ignore {0}, they're in a mood.", them) }) : Pick(new[] { Loc.F("Alright! Yeah, we're stuck with {0}.", them), Loc.T("That's me! The good-looking one.") }),
                Ask.Team => Pick(new[] { Loc.F("Don't listen to {0}. Glory hunter.", them), Loc.T("Here we go. Twenty minutes on football incoming.") }),
                Ask.Theme => Pick(new[] { Loc.F("{0}'s been talking about it all week.", them), Loc.T("I'm only here for the beer, me.") }),
                Ask.News => main.Life != LifeEvent.None ? Pick(new[] { Loc.T("Tell them! Tell them properly!"), Loc.T("We're celebrating. Well, commiserating. Both.") }) : Pick(new[] { Loc.F("{0}'s never got any news.", them), Loc.T("Boring, isn't it, our {them}?") }),
                Ask.Joke => Pick(new[] { Loc.T("Oh no. Not another one."), Loc.T("That's actually quite good, that."), Loc.T("I'm telling that to my nan.") }),
                Ask.Weekend => Pick(new[] { Loc.F("Liar. {0}'ll be in here.", them), Loc.T("And I'm coming, apparently.") }),
                Ask.Opinion => Pick(new[] { Loc.T("It's alright, this. Better than the one by the station."), Loc.T("Toilets could be cleaner. Just saying.") }),
                Ask.OnTheHouse => Pick(new[] { Loc.T("Hang on, where's mine?!"), Loc.T("Oi! I'm next, right?") }),
                Ask.Dob => main.Id.IsFake ? Pick(new[] { Loc.F("*nudges {0}*", them), Loc.T("Ha... yeah... what they said.") }) : Loc.T("Showing their age, that."),
                _ => null,
            };
            if (line == null) return null;
            return Chatter.Slur(line, 0f);
        }

        // ================================================================ what they ask you

        public static TheirAsk PickQuestion(in TalkContext c, HashSet<TheirAsk> used)
        {
            var pool = new List<(TheirAsk q, float w)>
            {
                (TheirAsk.HowLong, 1f), (TheirAsk.BestPint, 1f), (TheirAsk.Trouble, 0.6f), (TheirAsk.Busy, 0.7f),
                (TheirAsk.Food, c.HasKitchen ? 0.6f : 0.9f), (TheirAsk.Hiring, c.Type is CustomerType.Student ? 1.2f : 0.3f),
                (TheirAsk.BuyYouOne, c.Drunk > 0.3f || c.Mood > 0.7f ? 1.0f : 0.3f), (TheirAsk.Football, c.Type == CustomerType.SportsFan ? 1.2f : 0.2f),
                (TheirAsk.Wifi, c.Type is CustomerType.Student or CustomerType.OfficeWorker ? 0.7f : 0.1f), (TheirAsk.Ghost, c.Type == CustomerType.Pensioner ? 0.8f : 0.2f),
                (TheirAsk.Recommend, 0.5f),
            };
            if (c.WhatsOn != null) pool.Add((TheirAsk.WhatsOn, 1.1f));
            if (c.PriceRatio > 1.2f) pool.Add((TheirAsk.PricesSteep, 1.5f));
            if (!c.Regular && c.Visits == 0) pool.Add((TheirAsk.AreYouLandlord, 1.3f));
            if (c.Drunk > 0.5f && c.Group != GroupKind.Couple) pool.Add((TheirAsk.SeeingAnyone, 0.8f));
            if (c.Life == LifeEvent.BrokeUp) pool.Add((TheirAsk.TextEx, 2f));
            if (c.Life is LifeEvent.LostJob or LifeEvent.NewJob or LifeEvent.Engaged) pool.Add((TheirAsk.Advice, 1.2f));

            float total = 0f;
            foreach (var (q, w) in pool) if (!used.Contains(q)) total += w;
            if (total <= 0f) return TheirAsk.None;
            float roll = Random.value * total;
            foreach (var (q, w) in pool)
            {
                if (used.Contains(q)) continue;
                roll -= w;
                if (roll <= 0f) return q;
            }
            return TheirAsk.None;
        }

        public static string Question(TheirAsk q, in TalkContext c) => q switch
        {
            TheirAsk.HowLong => Loc.T("How long have you had this place, then?"),
            TheirAsk.Trouble => Loc.T("Get much trouble in here?"),
            TheirAsk.BestPint => Loc.T("What's the best thing you've got on?"),
            TheirAsk.Food => Loc.T("Do you do food?"),
            TheirAsk.WhatsOn => Loc.T("Got anything on this week?"),
            TheirAsk.Busy => c.Crowd >= c.Capacity * 0.7f ? Loc.T("Is it always this rammed?") : Loc.T("Is it always this quiet?"),
            TheirAsk.Hiring => Loc.T("Are you hiring, by any chance?"),
            TheirAsk.BuyYouOne => Loc.T("Can I get you one, landlord?"),
            TheirAsk.PricesSteep => Loc.F("Bit steep, isn't it, {0} a pint?", Money.Format(c.PintPence)),
            TheirAsk.AreYouLandlord => Loc.T("Are you the landlord?"),
            TheirAsk.SeeingAnyone => Loc.T("So... are you seeing anyone?"),
            TheirAsk.TextEx => Loc.T("Should I text them? My ex? Be honest."),
            TheirAsk.Football => Loc.T("Can you put the football on later?"),
            TheirAsk.Advice => c.Life switch
            {
                LifeEvent.LostJob => Loc.T("Know anyone who's hiring? I'll do anything."),
                LifeEvent.Engaged => Loc.T("Would you do the wedding do? Here, I mean?"),
                _ => Loc.T("New job's got a works do Friday. Should I go?"),
            },
            TheirAsk.Wifi => Loc.T("What's the wifi password?"),
            TheirAsk.Ghost => Loc.T("Is it true this place is haunted?"),
            TheirAsk.Recommend => Loc.T("What would you have, if you were me?"),
            _ => "...",
        };

        /// <summary>Three replies: [0] warm, [1] joking, [2] blunt.</summary>
        public static string[] Replies(TheirAsk q, in TalkContext c) => q switch
        {
            TheirAsk.HowLong => new[] { Loc.T("Not long. Still finding my feet, honestly."), Loc.T("Since the dinosaurs. I was the barman."), Loc.T("Long enough.") },
            TheirAsk.Trouble => new[] { Loc.T("Not really. It's a friendly crowd."), Loc.T("Only on quiz night. People take it seriously."), Loc.T("Not with me behind the bar.") },
            TheirAsk.BestPint => new[] { Loc.F("The {0}'s lovely at the minute.", Drinks.Name(c.Drink != DrinkType.None ? c.Drink : DrinkType.Lager)), Loc.T("Whatever's most expensive."), Loc.T("It's all the same, mate. It's beer.") },
            TheirAsk.Food => c.HasKitchen ? new[] { Loc.T("We do! Fish and chips is the one."), Loc.T("Crisps count, right? ...And a proper menu."), Loc.T("Menu's on the board.") } : new[] { Loc.T("Not yet, but it's coming. Promise."), Loc.T("Pork scratchings. Five-star cuisine."), "No." },
            TheirAsk.WhatsOn => new[] { Loc.F("We've got {0}. You should come!", c.WhatsOn), Loc.T("Me, behind the bar, every night. Unmissable."), Loc.T("It's on the board.") },
            TheirAsk.Busy => new[] { Loc.T("Depends on the night. Fridays are mad."), Loc.T("Only when you're in."), Loc.T("Can't you tell?") },
            TheirAsk.Hiring => new[] { Loc.T("Might be! Leave your number behind the bar."), Loc.T("Can you pull a pint and take abuse?"), "No." },
            TheirAsk.BuyYouOne => new[] { Loc.T("Go on then, I'll have a half. Cheers!"), Loc.T("Make it a double!"), Loc.T("Not while I'm working, ta.") },
            TheirAsk.PricesSteep => new[] { Loc.T("I know. Brewery keeps putting it up on me."), Loc.T("That's the price of quality, my friend."), Loc.T("Drink somewhere else, then.") },
            TheirAsk.AreYouLandlord => new[] { Loc.T("That's me! Welcome in."), Loc.T("Depends who's asking. Are you the taxman?"), Loc.T("Who's asking?") },
            TheirAsk.SeeingAnyone => new[] { Loc.T("I'm married to this pub, sadly."), Loc.T("Why, are you offering?"), Loc.T("Drink your drink.") },
            TheirAsk.TextEx => new[] { Loc.T("Sleep on it. Text them tomorrow if you still want to."), Loc.T("Text them a picture of this pint. Show them what they're missing."), Loc.T("Don't you dare.") },
            TheirAsk.Football => new[] { Loc.T("If it's a big one, course."), Loc.T("Only if your lot are losing."), Loc.T("We'll see.") },
            TheirAsk.Advice => c.Life switch
            {
                LifeEvent.LostJob => new[] { Loc.T("I'll keep an ear out for you. People talk in here."), Loc.T("I'm hiring someone to drink all the beer. Interested?"), Loc.T("Try the job centre.") },
                LifeEvent.Engaged => new[] { Loc.T("We'd love to! Let's talk numbers."), Loc.T("Only if I get the first dance."), Loc.T("Ask me when you've set a date.") },
                _ => new[] { Loc.T("Go! Best way to get to know people."), Loc.T("Go, drink the free bar dry, leave early."), Loc.T("Up to you.") },
            },
            TheirAsk.Wifi => new[] { Loc.T("It's on the card by the till."), Loc.T("TalkToEachOther. All one word."), Loc.T("There isn't one.") },
            TheirAsk.Ghost => new[] { Loc.T("So they say. An old landlord, apparently. Friendly."), Loc.T("Only the barmaid on a Monday morning."), "No." },
            TheirAsk.Recommend => new[] { Loc.F("A {0}. You look like a {1} person.", Drinks.StyleName(c.Id.Favourite).ToLowerInvariant(), Drinks.StyleName(c.Id.Favourite).ToLowerInvariant()), Loc.T("A taxi, by the look of you."), Loc.T("Whatever you're paying for.") },
            _ => new[] { "Yeah.", "Ha!", "No." },
        };

        /// <summary>How they take your reply: their response, the mood change, and any tip for the till.</summary>
        public static string Reaction(TheirAsk q, int reply, in TalkContext c, out float mood, out int tipPence)
        {
            tipPence = 0;
            bool jokeLands = c.Drunk > 0.35f || c.Type is CustomerType.Lad or CustomerType.Student || Chance(0.4f);
            switch (reply)
            {
                case 0: mood = 0.04f; break;
                case 1: mood = jokeLands ? 0.05f : -0.01f; break;
                default: mood = -0.04f; break;
            }
            string line;
            switch (q)
            {
                case TheirAsk.BuyYouOne:
                    if (reply == 0) { tipPence = Mathf.Max(100, c.PintPence / 2); line = Loc.T("Have it on me. Cheers, landlord!"); mood = 0.05f; }
                    else if (reply == 1) { tipPence = jokeLands ? c.PintPence : 0; line = jokeLands ? Loc.T("Ha! Go on then, a double! You've earned it.") : Loc.T("Er... I said one. Not a double."); }
                    else { mood = 0f; line = Loc.T("Fair enough. Very professional."); }
                    break;
                case TheirAsk.PricesSteep:
                    line = reply switch { 0 => Loc.T("Yeah, it's the same everywhere now. Not your fault."), 1 => jokeLands ? Loc.T("Ha! Quality. Fair play.") : Loc.T("Quality, he says."), _ => Loc.T("Charming. Might just do that.") };
                    if (reply == 2) mood = -0.1f;
                    break;
                case TheirAsk.WhatsOn:
                    line = reply == 0 ? Loc.T("Ooh, might see you then!") : reply == 1 ? (jokeLands ? Loc.T("Ha! Can't miss that.") : Loc.T("Right...")) : Loc.T("Right. I'll go and squint at the board.");
                    if (reply == 0) mood = 0.06f;
                    break;
                case TheirAsk.TextEx:
                    line = reply switch { 0 => Loc.T("You're right. You're right. Tomorrow. Maybe."), 1 => jokeLands ? Loc.T("HA! Doing it. Doing it right now.") : Loc.T("That's... actually evil. I like it."), _ => Loc.T("Okay. OKAY. Phone's going in my pocket.") };
                    mood = reply == 1 ? 0.03f : 0.05f;
                    break;
                case TheirAsk.SeeingAnyone:
                    line = reply switch { 0 => Loc.T("Aww. The pub's a lucky lady."), 1 => jokeLands ? Loc.T("Ha! Maybe I am!") : Loc.T("...I'll get my coat."), _ => Loc.T("Fair. Fair. I'll drink my drink.") };
                    break;
                case TheirAsk.AreYouLandlord:
                    line = reply switch { 0 => Loc.T("Nice one! Lovely place you've got."), 1 => jokeLands ? Loc.T("Ha! Not the taxman, promise.") : Loc.T("I'm... not the taxman."), _ => Loc.T("Just asking. Blimey.") };
                    break;
                case TheirAsk.Hiring:
                    line = reply switch { 0 => Loc.T("Brilliant! I'll write it on a beer mat."), 1 => jokeLands ? Loc.T("Abuse? I'm a student, I live on it.") : Loc.T("Is that a no?"), _ => Loc.T("Okay. Worth asking.") };
                    break;
                default:
                    line = reply switch
                    {
                        0 => Pick(new[] { Loc.T("Nice one."), Loc.T("Good to know!"), Loc.T("Fair enough. Cheers!"), Loc.T("Ah, lovely.") }),
                        1 => jokeLands ? Pick(new[] { Loc.T("Ha! You're a laugh, you."), Loc.T("HA! Love it."), Loc.T("*snorts into pint*") }) : Pick(new[] { "...Right.", Loc.T("Was that a joke?"), Loc.T("Okay then.") }),
                        _ => Pick(new[] { Loc.T("Alright, alright. Only asking."), Loc.T("Someone's grumpy."), Loc.T("Blimey. Sorry I spoke.") }),
                    };
                    break;
            }
            return line;
        }
    }
}
