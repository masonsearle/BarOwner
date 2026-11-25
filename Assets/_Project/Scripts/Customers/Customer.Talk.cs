using System.Collections.Generic;
using System.Text;
using BarOwner.Bar;
using BarOwner.Decor;
using BarOwner.Economy;
using BarOwner.Events;
using BarOwner.UI;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Customers
{
    /// <summary>
    /// Talking to customers (M10 phase 3). The server runs each player's conversation: it offers three things to
    /// ask (picked for who this person is), answers from <see cref="Conversations"/>, lets their mates (or a nosy
    /// stranger) chip in, and every so often they ask YOU something with three ways to answer. What they say goes
    /// to the talking player's panel and up as a speech bubble for everyone. Good chats lift their mood; being
    /// rude doesn't.
    /// </summary>
    public partial class Customer
    {
        public const ushort OptionReplyBase = 300; // 300..302 = replies to their question

        private class TalkSession
        {
            public readonly HashSet<Ask> Asked = new();
            public readonly HashSet<TheirAsk> TheyAsked = new();
            public readonly List<ushort> Offered = new();
            public readonly List<Ask> FollowUps = new();
            public TheirAsk Pending;
            public Customer PendingFrom;
            public int Turns;
            public bool GaveFreebie;
        }

        private readonly Dictionary<ulong, TalkSession> _talks = new();
        private bool _newsShared;
        private float _chatMoodGiven; // cap on how much nattering alone can lift them

        private static readonly List<(Ask ask, float weight)> CandidateBuffer = new();

        // ---------------------------------------------------------------- client API (the talk panel)

        public void ClientStartTalk() => TalkStartRpc();
        public void ClientPick(ushort option) => TalkPickRpc(option);
        public void ClientEndTalk() => TalkEndRpc();
        public void ClientAskToLeave() => AskToLeaveRpc();

        // ---------------------------------------------------------------- RPCs in (server)

        private bool ServerTalkerInRange(ulong clientId)
        {
            if (_state.Value == CustomerState.Leaving) return false;
            var player = NetworkManager.ConnectedClients.TryGetValue(clientId, out var client) ? client.PlayerObject : null;
            return player != null && Vector3.Distance(player.transform.position, transform.position) <= 4.5f;
        }

        [Rpc(SendTo.Server)]
        private void TalkStartRpc(RpcParams rpcParams = default)
        {
            ulong id = rpcParams.Receive.SenderClientId;
            if (!ServerTalkerInRange(id)) return;
            var session = new TalkSession();
            _talks[id] = session;
            _talkedUntil = Time.time + 15f;
            _pendingAt = 0f;

            var c = BuildTalkContext();
            string hello = Greeting(c);
            Say(id, this, hello, null);

            // Newcomers sometimes get in first with a question.
            if (!c.Troublemaker && !c.Regular && c.Visits == 0 && Random.value < 0.35f) { ServerAskPlayer(id, session, this, TheirAsk.AreYouLandlord); return; }
            SendOptions(id, session, c);
        }

        [Rpc(SendTo.Server)]
        private void TalkPickRpc(ushort option, RpcParams rpcParams = default)
        {
            ulong id = rpcParams.Receive.SenderClientId;
            if (!_talks.TryGetValue(id, out var session) || !session.Offered.Contains(option)) return;
            if (!ServerTalkerInRange(id)) { _talks.Remove(id); return; }
            _talkedUntil = Time.time + 15f;
            session.Turns++;

            if (option >= OptionReplyBase && option < OptionReplyBase + 3) { ServerAnswerTheirQuestion(id, session, option - OptionReplyBase); return; }

            var ask = (Ask)option;
            session.Asked.Add(ask);
            session.FollowUps.Remove(ask);
            var c = BuildTalkContext();

            float mood;
            var follow = new List<Ask>();
            string line;
            switch (ask)
            {
                case Ask.HowsNight: line = HowsNightLine(c); mood = 0.01f; break;
                case Ask.Opinion: line = c.Troublemaker ? Shout(Loc.T("This place is a DUMP, that's what I think!")) : Chatter.Opinion(BuildOpinionContext()); mood = 0.01f; break;
                case Ask.Gossip:
                    line = c.Troublemaker ? Shout(Loc.T("Gossip? I'll give you something to gossip about!"))
                        : Gossip.TryPick(out var news) ? Loc.F("Here, did you hear {0}? Don't say I told you.", news)
                        : c.Type == CustomerType.Pensioner ? Loc.T("Margaret at number twelve's got a new fella. Seventy-eight, he is. Good for her.")
                        : Loc.T("Nothing juicy. It's been dead round here.");
                    mood = 0.02f;
                    break;
                default:
                    line = Conversations.Answer(ask, c, out mood, follow);
                    break;
            }
            if (ask == Ask.News) _newsShared = true;
            if (ask == Ask.OnTheHouse)
            {
                if (session.GaveFreebie) return;
                session.GaveFreebie = true;
                // The pint costs the pub what the brewery charged for it (about a third of the bar price).
                BarTill.Instance?.ServerTrySpend(Mathf.Max(50, c.PintPence / 3), transform.position + Vector3.up * 1.8f, allowOverdraft: true);
            }
            foreach (var f in follow) if (!session.Asked.Contains(f) && !session.FollowUps.Contains(f)) session.FollowUps.Add(f);

            line = Chatter.Slur(line ?? Loc.T("Eh?"), _drunk.Value);
            ServerTalkMood(mood, ask);
            Say(id, this, line, null);

            // A mate (or someone at the next table) chips in now and then.
            if (!c.Troublemaker && Random.value < 0.4f)
            {
                var mate = NearbyMate(3.5f);
                if (mate != null)
                {
                    string chip = Conversations.MateChipIn(ask, c, mate.Identity.First, mate.Type, Group == GroupKind.Couple);
                    if (chip != null) Say(id, mate, Chatter.Slur(chip, mate._drunk.Value), null);
                }
            }

            // Every so often, they (or a mate, or a nosy stranger) ask you something back.
            if (!c.Troublemaker && session.Turns >= 2 && session.TheyAsked.Count < 3 && Random.value < 0.4f)
            {
                Customer asker = this;
                bool stranger = false;
                float r = Random.value;
                var mate = NearbyMate(3.5f);
                if (mate != null && r < 0.35f) asker = mate;
                else if (r > 0.88f)
                {
                    var nosy = NearbyStranger(3f);
                    if (nosy != null) { asker = nosy; stranger = true; }
                }
                var q = Conversations.PickQuestion(asker.BuildTalkContext(), session.TheyAsked);
                if (q != TheirAsk.None)
                {
                    if (stranger) Say(id, asker, Loc.T("Sorry to butt in..."), null);
                    ServerAskPlayer(id, session, asker, q);
                    return;
                }
            }
            SendOptions(id, session, c);
        }

        [Rpc(SendTo.Server)]
        private void TalkEndRpc(RpcParams rpcParams = default)
        {
            ulong id = rpcParams.Receive.SenderClientId;
            if (!_talks.TryGetValue(id, out var session)) return;
            _talks.Remove(id);
            if (_state.Value == CustomerState.Leaving || IsTroublemaker) return;
            // Walking off mid-question is a bit rude.
            if (session.Pending != TheirAsk.None && session.PendingFrom != null) session.PendingFrom.ServerAdjustMood(-0.01f);
            if (session.Turns > 0 && Random.value < 0.6f)
                ReactRpc(Chatter.Slur(Random.Range(0, 4) switch { 0 => Loc.T("See you in a bit!"), 1 => Loc.T("Ta-ra!"), 2 => Loc.T("Cheers, landlord."), _ => Loc.T("Nice chatting!") }, _drunk.Value));
        }

        [Rpc(SendTo.Server)]
        private void AskToLeaveRpc(RpcParams rpcParams = default)
        {
            if (!ServerTalkerInRange(rpcParams.Receive.SenderClientId)) return;
            _talks.Remove(rpcParams.Receive.SenderClientId);
            ServerAskedToLeave();
        }

        // ---------------------------------------------------------------- conversation steps (server)

        private void ServerAskPlayer(ulong id, TalkSession session, Customer asker, TheirAsk q)
        {
            session.TheyAsked.Add(q);
            session.Pending = q;
            session.PendingFrom = asker;
            var ctx = asker.BuildTalkContext();
            string question = Chatter.Slur(Conversations.Question(q, ctx), asker._drunk.Value);
            var replies = Conversations.Replies(q, ctx);
            session.Offered.Clear();
            var opts = new StringBuilder();
            for (int i = 0; i < 3; i++)
            {
                session.Offered.Add((ushort)(OptionReplyBase + i));
                opts.Append(OptionReplyBase + i).Append('\t').Append(replies[i]).Append('\n');
            }
            Say(id, asker, question, opts.ToString());
        }

        private void ServerAnswerTheirQuestion(ulong id, TalkSession session, int reply)
        {
            var asker = session.PendingFrom != null && session.PendingFrom.IsSpawned ? session.PendingFrom : this;
            var q = session.Pending;
            session.Pending = TheirAsk.None;
            session.PendingFrom = null;
            var ctx = asker.BuildTalkContext();
            string line = Conversations.Reaction(q, reply, ctx, out float mood, out int tip);
            asker.ServerAdjustMood(mood, mood >= 0.04f ? Loc.T("a laugh with the landlord") : mood <= -0.04f ? Loc.T("a rude landlord") : null);
            Say(id, asker, Chatter.Slur(line, asker._drunk.Value), null);
            if (tip > 0)
            {
                BarTill.Instance?.ServerDeposit(tip, asker.transform.position + Vector3.up * 1.8f);
                PubLedger.Instance?.ServerRecordTip(tip);
                Say(id, null, Loc.F("<color=#7fe07f>+{0} in the till</color>", Money.Format(tip)), null);
            }
            SendOptions(id, session, BuildTalkContext());
        }

        /// <summary>Three things to ask next: follow-ups first, then weighted picks of what you haven't asked.</summary>
        private void SendOptions(ulong id, TalkSession session, in TalkContext c)
        {
            session.Offered.Clear();
            var picks = new List<Ask>(3);
            foreach (var f in session.FollowUps)
            {
                if (picks.Count >= 2) break;
                if (f == Ask.OnTheHouse && session.GaveFreebie) continue;
                if (!session.Asked.Contains(f)) picks.Add(f);
            }
            Conversations.Candidates(c, CandidateBuffer);
            for (int guard = 0; picks.Count < 3 && guard < 40; guard++)
            {
                float total = 0f;
                foreach (var (a, w) in CandidateBuffer) if (!session.Asked.Contains(a) && !picks.Contains(a)) total += w;
                if (total <= 0f) break;
                float roll = Random.value * total;
                foreach (var (a, w) in CandidateBuffer)
                {
                    if (session.Asked.Contains(a) || picks.Contains(a)) continue;
                    roll -= w;
                    if (roll <= 0f) { picks.Add(a); break; }
                }
            }
            var opts = new StringBuilder();
            foreach (var a in picks)
            {
                session.Offered.Add((ushort)a);
                opts.Append((ushort)a).Append('\t').Append(Conversations.Label(a, c)).Append('\n');
            }
            if (picks.Count == 0) opts.Append("-"); // nothing left to ask
            TalkRpc("", "", 0, opts.ToString(), RpcTarget.Single(id, RpcTargetUse.Temp));
        }

        /// <summary>One line into the talking player's panel (speaker null = a note), and a bubble over the speaker for everyone.</summary>
        private void Say(ulong id, Customer speaker, string line, string options)
        {
            if (speaker != null)
            {
                speaker.ReactRpc(line);
                speaker._talkedUntil = Time.time + 12f;
            }
            byte who = speaker == null ? (byte)3 : speaker == this ? (byte)0 : (byte)1;
            string name = speaker == null ? "" : speaker.Identity.First;
            TalkRpc(name, line, who, options ?? "", RpcTarget.Single(id, RpcTargetUse.Temp));
        }

        /// <summary>A nice natter lifts them a little (up to a point); specific moments (a freebie, banter) can do more or less.</summary>
        private void ServerTalkMood(float mood, Ask ask)
        {
            if (Mathf.Approximately(mood, 0f)) return;
            if (mood > 0f && ask != Ask.OnTheHouse && ask != Ask.Congrats && ask != Ask.Commiserate)
            {
                if (_chatMoodGiven >= 0.12f) return;
                _chatMoodGiven += mood;
            }
            string note = ask == Ask.OnTheHouse ? Loc.T("a drink on the house") : mood >= 0.05f ? Loc.T("a chat with the landlord") : mood <= -0.03f ? Loc.T("the landlord's banter") : null;
            ServerAdjustMood(mood, note);
        }

        // ---------------------------------------------------------------- RPC out (the talking player only)

        [Rpc(SendTo.SpecifiedInParams)]
        private void TalkRpc(string speaker, string line, byte who, string options, RpcParams rpcParams)
        {
            CustomerPanel.OnTalk(this, speaker, line, who, options);
        }

        // ---------------------------------------------------------------- context

        private Customer NearbyMate(float range)
        {
            Customer best = null;
            foreach (var m in Mates())
                if (m._state.Value == CustomerState.Drinking && !m.IsTroublemaker && Vector3.Distance(m.transform.position, transform.position) <= range && (best == null || Random.value < 0.5f))
                    best = m;
            return best;
        }

        private Customer NearbyStranger(float range)
        {
            foreach (var c in All)
            {
                if (c == this || c == null || !c.IsSpawned || c._state.Value != CustomerState.Drinking || c.IsTroublemaker) continue;
                if (_groupId.Value != 0 && c._groupId.Value == _groupId.Value) continue;
                if (Vector3.Distance(c.transform.position, transform.position) <= range) return c;
            }
            return null;
        }

        private string Greeting(in TalkContext c)
        {
            string line;
            if (c.Troublemaker) line = Shout(Loc.T("What do YOU want?!"));
            else if (c.Id.IsFake && Random.value < 0.5f) line = Loc.T("Oh! Er... hi. Is there a problem?");
            else if (c.Regular) line = Random.Range(0, 3) switch { 0 => Loc.T("Alright! Usual spot, usual pint."), 1 => Loc.T("Here he is! Good to see you!"), _ => Loc.F("Evening, landlord! {0}'s going down a treat.", Drinks.Name(Usual)) };
            else if (c.Life == LifeEvent.Birthday && Random.value < 0.4f) line = Loc.T("Hiya! It's my birthday, you know. Just saying.");
            else if (c.Mood < 0.3f) line = Loc.T("Oh. Hi.");
            else line = c.Type switch
            {
                CustomerType.Pensioner => Random.value < 0.5f ? Loc.T("Hello, love.") : Loc.T("Evening."),
                CustomerType.Lad => Random.value < 0.5f ? Loc.T("Alright, mate!") : Loc.T("Wahey, it's the gaffer!"),
                CustomerType.Student => Random.value < 0.5f ? Loc.T("Hiya!") : Loc.T("Oh hey!"),
                CustomerType.OfficeWorker => Random.value < 0.5f ? Loc.T("Hello there.") : Loc.T("Evening! Long day."),
                CustomerType.SportsFan => Random.value < 0.5f ? Loc.T("Alright, pal.") : Loc.T("Now then."),
                _ => Random.value < 0.5f ? Loc.T("Alright?") : Loc.T("Hiya."),
            };
            return Chatter.Slur(line, _drunk.Value);
        }

        private string HowsNightLine(in TalkContext c)
        {
            bool waiting = _state.Value == CustomerState.Ordering || _state.Value == CustomerState.Queueing;
            string line = Chatter.HowsYourNight(waiting ? _patience.Value : 1f, _drunk.Value, IsTroublemaker, _drinksHad);
            if (IsTroublemaker) return line;
            if (_mood.Value < 0.3f && _gripes.Count > 0) return Loc.F("Honestly? Not great. {0}{1}.", char.ToUpperInvariant(_gripes[0][0]), _gripes[0].Substring(1));
            if (_mood.Value > 0.75f && _liked.Count > 0) return Loc.F("{0} Loving {1}, to be fair.", line, _liked[_liked.Count - 1]);
            return line;
        }

        private Chatter.OpinionContext BuildOpinionContext()
        {
            var ledger = PubLedger.Instance;
            DrinkType drink = _wants.Value != DrinkType.None ? _wants.Value : _lastDrink;
            int trouble = 0;
            foreach (var c in All) if (c != this && c.IsTroublemaker) trouble++;
            return new Chatter.OpinionContext
            {
                Type = _type.Value,
                Drink = drink,
                PriceRatio = ledger != null ? ledger.PriceRatio(drink) : 1f,
                Tolerance = EffectiveTolerance(),
                WorstMood = _worstMoodAtServe,
                HasBeenServed = _drinksHad > 0 || _holding.Value != DrinkType.None,
                Ambience = Atmosphere.Instance != null ? Atmosphere.Instance.Normalised : 0f,
                Troublemakers = trouble,
                Tonight = Tonight,
                Drunk = _drunk.Value,
                IsRegular = IsRegular,
            };
        }

        /// <summary>SERVER: everything a conversation might draw on.</summary>
        public TalkContext BuildTalkContext()
        {
            var mates = new List<string>();
            foreach (var m in Mates()) mates.Add(m.Identity.First);
            DrinkType drink = _holding.Value != DrinkType.None ? _holding.Value : _wants.Value != DrinkType.None ? _wants.Value : _lastDrink;
            var ledger = PubLedger.Instance;
            bool telly = false, jukebox = false;
            foreach (var d in DecorItem.All)
            {
                if (d == null || !d.IsSpawned) continue;
                if (d.Type == DecorType.Television) telly = true;
                if (d.Type == DecorType.Jukebox) jukebox = true;
            }
            return new TalkContext
            {
                Id = Identity,
                Type = _type.Value,
                Drunk = _drunk.Value,
                Mood = _mood.Value,
                Troublemaker = IsTroublemaker,
                Regular = IsRegular,
                Sloshed = IsSloshed,
                Visits = _visits.Value,
                DrinksHad = _drinksHad,
                Seed = _seed.Value,
                Group = _groupKind.Value,
                Mates = mates.ToArray(),
                Life = _lifeEvent,
                LifeKnown = _newsShared,
                Tonight = Tonight,
                Drink = drink,
                Gripe = _gripes.Count > 0 ? _gripes[0] : null,
                Liked = _liked.Count > 0 ? _liked[_liked.Count - 1] : null,
                Crowd = All.Count,
                Capacity = Building.PubCapacity.Capacity,
                HasKitchen = Kitchen.Kitchen.HasKitchen,
                HasPool = Games.Pool.PoolTable.All.Count > 0,
                HasDarts = Games.DartBoard.Instance != null,
                HasTelly = telly,
                HasJukebox = jukebox,
                PriceRatio = ledger != null ? ledger.PriceRatio(drink) : 1f,
                PintPence = ledger != null ? ledger.PricePence(drink) : 400,
                WhatsOn = NextThemeNight(),
            };
        }

        /// <summary>"quiz night on Thursday" (the next scheduled theme night in the coming week), or null.</summary>
        private static string NextThemeNight()
        {
            var schedule = EventSchedule.Instance;
            var clock = Day.DayClock.Instance;
            if (schedule == null || clock == null) return null;
            string[] days = { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday" };
            for (int ahead = 1; ahead <= 7; ahead++)
            {
                int weekday = Staff.StaffNames.WeekdayOf(clock.Day + ahead);
                var theme = schedule.ThemeFor(weekday);
                if (theme != ThemeNight.None) return Loc.F("{0} {1}", ThemeNights.Name(theme).ToLowerInvariant(), (ahead == 1 ? Loc.T("tomorrow") : Loc.F("on {0}", days[weekday])));
            }
            return null;
        }
    }
}
