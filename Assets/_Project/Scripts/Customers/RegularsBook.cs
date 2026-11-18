using System;
using System.Collections.Generic;
using System.Linq;
using BarOwner.Bar;
using BarOwner.Day;
using UnityEngine;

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
        }

        public enum VisitOutcome { Happy, Meh, WalkedOut, PricedOut, CutOff, Ejected }

        private static readonly string[] FirstNames =
        {
            "Pete", "Dave", "Sue", "Kev", "Maureen", "Barry", "Jan", "Terry", "Lynn", "Gary", "Brenda", "Steve",
            "Pam", "Rob", "Carol", "Mick", "Denise", "Tony", "Shirley", "Raj", "Aisha", "Callum", "Niamh", "Tom",
        };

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
            var weights = candidates.Select(r => r.loyalty * CustomerTypes.ArrivalWeight((CustomerType)r.type, hour, night)).ToList();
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
                _ => 0f,
            };
            r.loyalty = Mathf.Clamp01(r.loyalty);
            if (r.loyalty <= 0.001f)
            {
                _regulars.Remove(r);
                Economy.PubLedger.Instance?.ServerRecordRegularLost();
                DayClock.Instance?.ServerAnnounce($"{r.name} says they won't be coming back...", 3.5f);
            }
        }

        /// <summary>A first-timer had a great time: maybe they'll become a regular. Returns the new name, or null.</summary>
        public string MaybeRecruit(CustomerType type, DrinkType favourite, float chance)
        {
            if (_regulars.Count >= MaxRegulars || UnityEngine.Random.value > chance) return null;
            string first = FirstNames[UnityEngine.Random.Range(0, FirstNames.Length)];
            string name = type == CustomerType.Pensioner ? $"Old {first}"
                : type == CustomerType.Lad ? $"Big {first}"
                : $"{first} {(char)('A' + UnityEngine.Random.Range(0, 26))}.";
            if (_regulars.Any(r => r.name == name)) return null;

            _regulars.Add(new Regular { id = _nextId++, name = name, type = (int)type, favourite = (int)favourite, loyalty = 0.4f });
            Economy.PubLedger.Instance?.ServerRecordNewRegular();
            DayClock.Instance?.ServerAnnounce($"{name} has become a regular!", 3.5f);
            return name;
        }

        public void ServerOnDayEnded() => _inPub.Clear();

        // ---------------------------------------------------------------- saving

        public Regular[] Export() => _regulars.ToArray();

        public void Import(IEnumerable<Regular> regulars)
        {
            _regulars.Clear();
            _inPub.Clear();
            foreach (var r in regulars ?? Enumerable.Empty<Regular>())
            {
                _regulars.Add(r);
                _nextId = Mathf.Max(_nextId, r.id + 1);
            }
        }
    }
}
