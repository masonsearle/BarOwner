using System;
using System.Collections.Generic;
using System.Linq;
using BarOwner.Bar;
using BarOwner.Day;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Customers
{
    /// <summary>
    /// The pub's regulars (server only; saved with the game). Happy first-timers sometimes become
    /// regulars; regulars come back more often, order "the usual", tip better and are more patient.
    /// Each visit moves their loyalty up or down; drop to zero and they stop coming.
    /// </summary>
    public class RegularsBook : MonoBehaviour
    {
        public static RegularsBook Instance { get; private set; }

        public const int MaxRegulars = 15;

        [Serializable]
        public class Regular
        {
            public int id;
            public string name;
            public int type;
            public int favourite;
            public float loyalty = 0.5f;
            public int visits;
            public int seed;                       // their identity (face, licence) stays the same every visit
            public List<int> friends = new();      // other regulars they know
            public int lifeEvent;                  // LifeEvent going on in their life (0 = nothing much)
            public int eventUntilDay;              // ...until this day
        }

        public enum VisitOutcome { Happy, Meh, WalkedOut, PricedOut, CutOff, Ejected, Refused }


        private readonly List<Regular> _regulars = new();
        private readonly HashSet<int> _inPub = new();
        private int _nextId = 1;

        public IReadOnlyList<Regular> All => _regulars;

        private void Awake() => Instance = this;

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>Maybe one of the regulars fancies a pint now. Null = a stranger walks in instead.</summary>
        public Regular PickVisitor(float hour, Events.ThemeNight night)
        {
            var candidates = _regulars.Where(r => !_inPub.Contains(r.id)).ToList();
            if (candidates.Count == 0) return null;

            // The more (and more loyal) regulars you have, the more of your trade they are.
            float share = Mathf.Clamp(candidates.Sum(r => r.loyalty) * 0.07f, 0f, 0.6f);
            if (UnityEngine.Random.value > share) return null;

            float total = 0f;
            // Something to celebrate (or drown)? They're more likely to be in.
            var weights = candidates.Select(r => r.loyalty * CustomerTypes.ArrivalWeight((CustomerType)r.type, hour, night)
                                                 * (r.lifeEvent != 0 ? 3f : 1f)).ToList();
            total = weights.Sum();
            if (total <= 0f) return null;
            float roll = UnityEngine.Random.value * total;
            for (int i = 0; i < candidates.Count; i++)
            {
                roll -= weights[i];
                if (roll <= 0f) return Arrive(candidates[i]);
            }
            return Arrive(candidates[candidates.Count - 1]);
        }

        private Regular Arrive(Regular r)
        {
            _inPub.Add(r.id);
            r.visits++;
            return r;
        }

        public Regular Get(int id) => _regulars.FirstOrDefault(r => r.id == id);

        /// <summary>A regular's visit is over: adjust loyalty (and maybe lose them).</summary>
        public void OnVisitEnded(int id, VisitOutcome outcome)
        {
            _inPub.Remove(id);
            var r = Get(id);
            if (r == null) return;

            r.loyalty += outcome switch
            {
                VisitOutcome.Happy => 0.1f,
                VisitOutcome.Meh => 0f,
                VisitOutcome.CutOff => -0.05f,
                VisitOutcome.PricedOut => -0.15f,
                VisitOutcome.WalkedOut => -0.2f,
                VisitOutcome.Ejected => -0.35f,
                VisitOutcome.Refused => -0.25f,
                _ => 0f,
            };
            r.loyalty = Mathf.Clamp01(r.loyalty);
            if (r.loyalty <= 0.001f)
            {
                _regulars.Remove(r);
                Economy.PubLedger.Instance?.ServerRecordRegularLost();
                DayClock.Instance?.ServerAnnounce(Loc.F("{0} says they won't be coming back...", r.name), 3.5f);
            }
        }

        /// <summary>A first-timer had a great time: maybe they'll become a regular. Returns them, or null.</summary>
        public Regular MaybeRecruit(CustomerType type, DrinkType favourite, int seed, string fullName, float chance)
        {
            if (_regulars.Count >= MaxRegulars || UnityEngine.Random.value > chance) return null;
            if (_regulars.Any(r => r.seed == seed || r.name == fullName)) return null;

            var regular = new Regular { id = _nextId++, name = fullName, type = (int)type, favourite = (int)favourite, loyalty = 0.4f, seed = seed };
            _regulars.Add(regular);
            _inPub.Add(regular.id); // they're still here (on their way out)
            Economy.PubLedger.Instance?.ServerRecordNewRegular();
            DayClock.Instance?.ServerAnnounce(Loc.F("{0} has become a regular!", fullName), 3.5f);
            return regular;
        }

        /// <summary>Two regulars came in together or got chatting: they're friends now.</summary>
        public void ServerNoteFriends(int a, int b)
        {
            if (a == b) return;
            var ra = Get(a);
            var rb = Get(b);
            if (ra == null || rb == null) return;
            ra.friends ??= new List<int>();
            rb.friends ??= new List<int>();
            if (!ra.friends.Contains(b)) ra.friends.Add(b);
            if (!rb.friends.Contains(a)) rb.friends.Add(a);
        }

        /// <summary>A regular is coming in: maybe they bring a friend (another regular who isn't here yet).</summary>
        public Regular PickFriendOf(Regular r, float chance)
        {
            if (r?.friends == null || r.friends.Count == 0 || UnityEngine.Random.value > chance) return null;
            var free = r.friends.Where(id => !_inPub.Contains(id)).Select(Get).Where(f => f != null).ToList();
            return free.Count == 0 ? null : Arrive(free[UnityEngine.Random.Range(0, free.Count)]);
        }

        public void ServerOnDayEnded()
        {
            _inPub.Clear();
            // Life goes on: now and then something happens to one of the regulars (and everyone hears about it).
            int today = DayClock.Instance != null ? DayClock.Instance.Day : 0;
            foreach (var r in _regulars)
            {
                if (r.lifeEvent != 0 && r.eventUntilDay < today) r.lifeEvent = 0;
                if (r.lifeEvent != 0 || UnityEngine.Random.value > 0.05f) continue;
                var e = LifeEvents.Roll();
                r.lifeEvent = (int)e;
                r.eventUntilDay = today + (e == LifeEvent.Birthday ? 2 : 5);
                Gossip.Add(LifeEvents.News(r.name.Split(' ')[0], e));
            }
        }

        // ---------------------------------------------------------------- saving

        public Regular[] Export() => _regulars.ToArray();

        public void Import(IEnumerable<Regular> regulars)
        {
            _regulars.Clear();
            _inPub.Clear();
            foreach (var r in regulars ?? Enumerable.Empty<Regular>())
            {
                if (r.seed == 0) r.seed = r.id * 7919 + 17; // saves from before identities: give them a fixed face
                r.friends ??= new List<int>();
                _regulars.Add(r);
                _nextId = Mathf.Max(_nextId, r.id + 1);
            }
        }
    }
}
