using System;
using System.Text;
using BarOwner.Bar;
using BarOwner.Decor;
using BarOwner.Events;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Economy
{
    /// <summary>
    /// The pub's books (server-authoritative): drink prices you set, reputation (0–5 stars) that
    /// grows or shrinks with how each day went, and today's takings/costs for the end-of-day report.
    /// The till balance itself lives in <see cref="BarTill"/>.
    /// </summary>
    public class PubLedger : NetworkBehaviour
    {
        public static PubLedger Instance { get; private set; }

        /// <summary>End-of-day report text on every client.</summary>
        public static event Action<string> DayReport;

        public const int MinPricePence = 100;
        public const int MaxPricePence = 1500;

        [SerializeField] private float startingReputation = 1f;

        private readonly NetworkVariable<int> _priceLager = new(450);
        private readonly NetworkVariable<int> _priceBitter = new(420);
        private readonly NetworkVariable<int> _priceCider = new(480);
        private readonly NetworkVariable<float> _reputation = new(1f);
        /// <summary>What's still owed on a brewery bail-out loan (pence); paid back from takings.</summary>
        private readonly NetworkVariable<int> _loan = new(0);
        /// <summary>Lifetime numbers and the pub goals done (PubGoals).</summary>
        private readonly NetworkVariable<PubRecord> _record = new(default);
        private int _peakToday;
        private int _nightsAtFloor;

        // Today's numbers (server only; summarised in the report).
        private int _sales, _tips, _deposits, _kegCosts, _wages, _skimmed, _decor, _entertainment, _building, _openingBalance;
        private int _foodSales, _foodCosts, _meals, _foodGaveUp;
        private int _served, _walkouts, _pricedOut, _shortPints;
        private int _refusedAtDoor, _underageAtDoor, _underageServed, _refusedUnderage, _wronglyRefused;
        private int _troubleStarted, _troubleUnresolved, _ejected, _cutOff, _regularsHappy, _newRegulars, _regularsLost;

        public float Reputation => _reputation.Value;
        public int LoanPence => _loan.Value;
        public PubRecord Record => _record.Value;

        /// <summary>SERVER (loading a pub).</summary>
        public void ServerSetRecord(PubRecord record) { if (IsServer) _record.Value = record; }

        /// <summary>SERVER: how many are in right now (for the record of the busiest night).</summary>
        public void ServerNoteCustomers(int count) { if (count > _peakToday) _peakToday = count; }
        public int NightsAtFloor => _nightsAtFloor;

        /// <summary>SERVER (loading a pub).</summary>
        public void ServerSetLoan(int owed, int nightsAtFloor)
        {
            if (!IsServer) return;
            _loan.Value = Mathf.Max(0, owed);
            _nightsAtFloor = Mathf.Max(0, nightsAtFloor);
        }

        /// <summary>The last few weeks' books (newest last), for the laptop's accounts page.</summary>
        public NetworkList<DaySummary> History => _history;
        private NetworkList<DaySummary> _history;
        public const int HistoryDays = 28;

        /// <summary>What customers have written about the pub (newest last).</summary>
        public NetworkList<ReviewEntry> Reviews => _reviews;
        private NetworkList<ReviewEntry> _reviews;
        public const int MaxReviews = 30;
        private int _reviewsToday, _reviewStarsToday;
        private string _bestReview, _worstReview;
        private int _bestStars = -1, _worstStars = 6;

        private void Awake()
        {
            _history = new NetworkList<DaySummary>();
            _reviews = new NetworkList<ReviewEntry>();
        }

        /// <summary>SERVER: a customer's left a review on their way out.</summary>
        public void ServerAddReview(string name, int stars, string text, int day)
        {
            if (!IsServer) return;
            stars = Mathf.Clamp(stars, 1, 5);
            if (_reviews.Count >= MaxReviews) _reviews.RemoveAt(0);
            _reviews.Add(new ReviewEntry { Name = new Unity.Collections.FixedString32Bytes(name), Stars = (byte)stars, Text = Clip(text), Day = day });
            _reviewsToday++;
            _reviewStarsToday += stars;
            if (stars == 5) { var r = _record.Value; r.fiveStarReviews++; _record.Value = r; }
            if (stars > _bestStars) { _bestStars = stars; _bestReview = $"{name}: \"{text}\""; }
            if (stars < _worstStars) { _worstStars = stars; _worstReview = $"{name}: \"{text}\""; }
        }

        /// <summary>
        /// SERVER, end of the night: add tonight to the pub's record, tick off any pub goals now met (and pay the tier
        /// reward when a tier's done), and say so in the report.
        /// </summary>
        private void ServerUpdateGoals(int takings, int profit, ThemeNight tonight, StringBuilder sb)
        {
            var r = _record.Value;
            r.totalPints += _served;
            r.totalMeals += _meals;
            r.bestTakingsPence = Mathf.Max(r.bestTakingsPence, takings);
            if (tonight != ThemeNight.None) r.themeKinds |= 1 << ((int)tonight - 1);
            if (tonight == ThemeNight.Quiz) r.quizNights++;
            r.peakCustomers = Mathf.Max(r.peakCustomers, _peakToday);
            if (Customers.RegularsBook.Instance != null) r.regulars = Customers.RegularsBook.Instance.All.Count;
            r.profitStreak = profit > 0 ? r.profitStreak + 1 : 0;
            r.bestProfitStreak = Mathf.Max(r.bestProfitStreak, r.profitStreak);
            if (_served >= 40 && _walkouts == 0) r.bigCleanNights++;
            _record.Value = r;

            // Only the current tier's goals count (no skipping ahead).
            int tier = PubGoals.CurrentTier(r);
            if (tier >= PubGoals.Tiers) return;
            var context = PubGoals.Now();
            bool any = false;
            for (int i = 0; i < PubGoals.All.Length; i++)
            {
                var g = PubGoals.All[i];
                if (g.Tier != tier || PubGoals.Done(r, i) || g.Progress(context) < g.Target) continue;
                r.goalsDone |= 1 << i;
                if (!any) { sb.AppendLine(); any = true; }
                sb.AppendLine(Loc.F("<color=#ffd166>GOAL\t{0}</color>", PubGoals.Label(g)));
            }
            _record.Value = r;
            if (any && PubGoals.CurrentTier(r) > tier)
            {
                int reward = PubGoals.RewardPence(tier);
                BarTill.Instance?.ServerDeposit(reward, transform.position);
                sb.AppendLine(Loc.F("<color=#ffd166><b>{0}!</b>  Every goal done: the brewery sends {1}.</color>", PubGoals.TierName(tier), Money.Format(reward)));
                Day.DayClock.Instance?.ServerAnnounce(Loc.F("{0}! The pub's moved up a league.", PubGoals.TierName(tier)), 5f);
                Day.DayClock.Instance?.ServerMoment(Day.Moment.TierUp, transform.position);
            }
        }

        private static Unity.Collections.FixedString128Bytes Clip(string text)
        {
            if (text.Length > 110) text = text.Substring(0, 107) + "...";
            return new Unity.Collections.FixedString128Bytes(text);
        }

        public ReviewEntry[] ServerGetReviews()
        {
            var result = new ReviewEntry[_reviews.Count];
            for (int i = 0; i < _reviews.Count; i++) result[i] = _reviews[i];
            return result;
        }

        public void ServerSetReviews(System.Collections.Generic.IEnumerable<ReviewEntry> reviews)
        {
            if (!IsServer) return;
            _reviews.Clear();
            if (reviews == null) return;
            foreach (var r in reviews) if (_reviews.Count < MaxReviews) _reviews.Add(r);
        }

        /// <summary>Average stars of the recent reviews (0 if there aren't any).</summary>
        public float AverageStars
        {
            get
            {
                if (_reviews == null || _reviews.Count == 0) return 0f;
                float total = 0f;
                foreach (var r in _reviews) total += r.Stars;
                return total / _reviews.Count;
            }
        }

        /// <summary>DEBUG (editor / development builds): bump reputation for testing (wraps back to 0 after 5).</summary>
        [Rpc(SendTo.Server)]
        public void RequestDebugReputationRpc(float amount)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            float next = _reputation.Value >= 4.99f ? 0f : Mathf.Min(5f, _reputation.Value + amount);
            _reputation.Value = next;
            Day.DayClock.Instance?.ServerAnnounce(Loc.F("[debug] Reputation {0:0.0}/5", next), 1.5f);
#endif
        }

        public DaySummary[] ServerGetHistory()
        {
            var result = new DaySummary[_history.Count];
            for (int i = 0; i < _history.Count; i++) result[i] = _history[i];
            return result;
        }

        public void ServerSetHistory(DaySummary[] days)
        {
            if (!IsServer) return;
            _history.Clear();
            if (days == null) return;
            foreach (var d in days) _history.Add(d);
        }

        public override void OnNetworkSpawn()
        {
            Instance = this;
            if (IsServer) _reputation.Value = startingReputation;
        }

        public override void OnNetworkDespawn()
        {
            if (Instance == this) Instance = null;
        }

        // ---------------------------------------------------------------- prices

        public int PricePence(DrinkType drink) => drink switch
        {
            DrinkType.Lager => _priceLager.Value,
            DrinkType.Bitter => _priceBitter.Value,
            DrinkType.Cider => _priceCider.Value,
            _ => 0,
        };

        /// <summary>Any client: nudge a price up/down (e.g. ±10p from the price board).</summary>
        [Rpc(SendTo.Server)]
        public void RequestPriceChangeRpc(DrinkType drink, int deltaPence) =>
            ServerSetPrice(drink, PricePence(drink) + deltaPence);

        public void ServerSetPrice(DrinkType drink, int pence)
        {
            if (!IsServer) return;
            pence = Mathf.Clamp(pence, MinPricePence, MaxPricePence);
            switch (drink)
            {
                case DrinkType.Lager: _priceLager.Value = pence; break;
                case DrinkType.Bitter: _priceBitter.Value = pence; break;
                case DrinkType.Cider: _priceCider.Value = pence; break;
            }
        }

        /// <summary>
        /// How expensive this price feels vs. the standard price (1 = normal, 1.3 = 30% dearer).
        /// Customers compare it against their own tolerance; better reputation buys you more tolerance.
        /// </summary>
        public float PriceRatio(DrinkType drink)
        {
            int standard = Drinks.PricePence(drink);
            return standard > 0 ? (float)PricePence(drink) / standard : 1f;
        }

        public void ServerSetReputation(float value)
        {
            if (IsServer) _reputation.Value = Mathf.Clamp(value, 0f, 5f);
        }

        /// <summary>Stars as text: the filled ones take the surrounding colour, the rest are faint.</summary>
        public static string Stars(int stars) => new string('★', Mathf.Clamp(stars, 0, 5)) + "<color=#ffffff33>" + new string('★', 5 - Mathf.Clamp(stars, 0, 5)) + "</color>";

        // ---------------------------------------------------------------- daily books (server)

        public void ServerBeginDay()
        {
            if (!IsServer) return;
            _sales = _tips = _deposits = _kegCosts = _wages = _skimmed = _decor = _entertainment = _building = _gaming = 0;
            _foodSales = _foodCosts = _meals = _foodGaveUp = 0;
            _served = _walkouts = _pricedOut = _shortPints = 0;
            _refusedAtDoor = _underageAtDoor = _underageServed = _refusedUnderage = _wronglyRefused = 0;
            _troubleStarted = _troubleUnresolved = _ejected = _cutOff = _regularsHappy = _newRegulars = _regularsLost = 0;
            _openingBalance = BarTill.Instance != null ? BarTill.Instance.Pence : 0;
            _reviewsToday = _reviewStarsToday = 0;
            _peakToday = 0;
            _bestReview = _worstReview = null;
            _bestStars = -1;
            _worstStars = 6;
        }

        public void ServerRecordSale(int pricePaid, int tip, bool shortPint)
        {
            _sales += pricePaid;
            _tips += tip;
            _served++;
            if (shortPint) _shortPints++;
        }

        public void ServerRecordFoodSale(int pricePaid, int tip) { _foodSales += pricePaid; _tips += tip; _meals++; }
        public void ServerRecordFoodPurchase(int pence) => _foodCosts += pence;
        public void ServerRecordFoodGaveUp() => _foodGaveUp++;
        public void ServerRecordWalkout() => _walkouts++;
        public void ServerRecordPricedOut() => _pricedOut++;
        public void ServerRecordKegPurchase(int pence) => _kegCosts += pence;
        public void ServerRecordDeposit(int pence) => _deposits += pence;
        public void ServerRecordWages(int pence) => _wages += pence;
        public void ServerRecordSkimmed(int pence) => _skimmed += pence;
        public void ServerRecordDecorPurchase(int pence) => _decor += pence;
        public void ServerRecordEntertainment(int pence) => _entertainment += pence;
        public void ServerRecordBuildingWork(int pence) => _building += pence;

        /// <summary>Net money from the fruit machine (customers' losses banked, minus anything you lost playing).</summary>
        public void ServerRecordGaming(int pence) => _gaming += pence;
        public void ServerRecordTip(int pence) => _tips += pence;
        private int _gaming;
        public void ServerRecordTroubleStarted() => _troubleStarted++;
        public void ServerRecordUnresolvedTrouble() => _troubleUnresolved++;
        public void ServerRecordEjected() => _ejected++;
        public void ServerRecordCutOff() => _cutOff++;
        public void ServerRecordRegularHappy() => _regularsHappy++;
        public void ServerRecordNewRegular() => _newRegulars++;
        public void ServerRecordRegularLost() => _regularsLost++;
        public void ServerRecordRefusedAtDoor(bool underage) { _refusedAtDoor++; if (underage) _underageAtDoor++; }
        public void ServerRecordUnderageServed() => _underageServed++;
        public void ServerRecordRefusedUnderage() => _refusedUnderage++;
        public void ServerRecordWronglyRefused() => _wronglyRefused++;

        [SerializeField, Tooltip("Nightly interest on a negative till balance (0.1 = 10%).")] private float overdraftInterest = 0.1f;
        [Header("No game over: the brewery bails you out")]
        [SerializeField, Tooltip("Nights in a row stuck at the overdraft limit before the brewery steps in.")] private int nightsBeforeBailout = 3;
        [SerializeField, Tooltip("How close to the limit counts as stuck at it (pence).")] private int floorSlackPence = 5000;
        [SerializeField, Tooltip("What the brewery puts in the till.")] private int bailoutPence = 150000;
        [SerializeField, Tooltip("Their fee on top (0.1 = owe 10% more than you got).")] private float bailoutFee = 0.1f;
        [SerializeField, Tooltip("Most you can owe them at once.")] private int maxLoanPence = 500000;
        [SerializeField, Tooltip("Share of each night's takings that goes back to the brewery.")] private float repayShare = 0.2f;
        [SerializeField, Tooltip("Reputation knock when word gets round you've been bailed out.")] private float bailoutReputationHit = 0.3f;
        [SerializeField, Tooltip("Fine if licensing catch you serving under-18s.")] private int underageFinePence = 15000;
        [SerializeField, Tooltip("Chance per under-18 served that licensing find out.")] private float licensingCatchChance = 0.3f;

        /// <summary>SERVER: close the books, move reputation, and show everyone the report.</summary>
        public void ServerEndDay(int day)
        {
            if (!IsServer) return;

            int customers = _served + _walkouts + _pricedOut;
            float satisfaction = customers == 0 ? 0f
                : (_served + 0.5f * _meals - 1.5f * _foodGaveUp - 2f * _walkouts - 0.5f * _pricedOut - 0.5f * _shortPints - 1.5f * _troubleUnresolved
                   + 0.5f * _regularsHappy - 1.5f * _wronglyRefused + 0.5f * (_refusedUnderage + _underageAtDoor)) / customers;

            // Licensing: did anyone notice you serving kids?
            int caught = 0;
            for (int i = 0; i < _underageServed; i++) if (UnityEngine.Random.value < licensingCatchChance) caught++;
            int fine = caught > 0 ? underageFinePence * caught : 0;
            if (fine > 0)
            {
                BarTill.Instance?.ServerSpend(Mathf.Min(fine, Mathf.Max(0, BarTill.Instance.Pence)), transform.position);
                satisfaction -= 0.3f * caught;
            }
            // Overdraft: the bank takes 10% of whatever you're in the red, every night.
            int interest = 0;
            if (BarTill.Instance != null && BarTill.Instance.Pence < 0)
            {
                interest = Mathf.CeilToInt(-BarTill.Instance.Pence * overdraftInterest / 10f) * 10;
                BarTill.Instance.ServerSpend(interest, transform.position);
            }

            // The brewery loan: a share of tonight's takings goes back to them, then, if you've been stuck at the
            // overdraft limit for nights on end, they bail you out. You can't go bust; it just gets embarrassing.
            int takings = _sales + _foodSales + _tips + _gaming;
            int repaid = 0;
            var till = BarTill.Instance;
            if (_loan.Value > 0 && till != null && takings > 0)
            {
                repaid = Mathf.Min(_loan.Value, Mathf.Max(0, Mathf.Min(till.Pence, Mathf.CeilToInt(takings * repayShare / 10f) * 10)));
                if (repaid > 0)
                {
                    till.ServerSpend(repaid, transform.position);
                    _loan.Value -= repaid;
                }
            }
            int bailout = 0;
            if (till != null)
            {
                bool stuck = till.Pence <= -till.OverdraftLimitPence + floorSlackPence;
                _nightsAtFloor = stuck ? _nightsAtFloor + 1 : 0;
                if (_nightsAtFloor >= nightsBeforeBailout && _loan.Value + bailoutPence <= maxLoanPence)
                {
                    bailout = bailoutPence;
                    till.ServerDeposit(bailout, transform.position);
                    _loan.Value += Mathf.CeilToInt(bailout * (1f + bailoutFee) / 10f) * 10;
                    _nightsAtFloor = 0;
                    _reputation.Value = Mathf.Max(0f, _reputation.Value - bailoutReputationHit);
                }
            }

            float before = _reputation.Value;
            float ambienceBonus = customers > 0 && Atmosphere.Instance != null ? Atmosphere.Instance.Normalised * 0.15f : 0f;
            // Word gets round: today's reviews pull reputation up or down a little more.
            float reviewAverage = _reviewsToday > 0 ? (float)_reviewStarsToday / _reviewsToday : 0f;
            float reviewEffect = _reviewsToday > 0 ? (reviewAverage - 3f) * 0.06f * Mathf.Min(1f, _reviewsToday / 4f) : 0f;
            float change = Mathf.Clamp(satisfaction * 0.5f + ambienceBonus + reviewEffect, -0.5f, 0.6f);
            _reputation.Value = Mathf.Clamp(before + change, 0f, 5f);

            int income = _sales + _foodSales + _tips + _deposits + _gaming;
            int closing = BarTill.Instance != null ? BarTill.Instance.Pence : 0;

            var sb = new StringBuilder();
            var tonight = EventSchedule.Instance != null ? EventSchedule.Instance.Tonight : ThemeNight.None;
            sb.AppendLine(Loc.F("<size=40><b>DAY {0} REPORT</b></size>{1}", day, (tonight != ThemeNight.None ? $"   <size=26>({ThemeNights.Name(tonight)})</size>" : "")));
            sb.AppendLine();
            sb.AppendLine(Loc.F("Pints sold\t{0}{1}", _served, (_shortPints > 0 ? Loc.F("  ({0} short)", _shortPints) : "")));
            if (_meals > 0 || _foodGaveUp > 0) sb.AppendLine(Loc.F("Meals served\t{0}{1}", _meals, (_foodGaveUp > 0 ? Loc.F("  <color=#ff8866>({0} gave up waiting)</color>", _foodGaveUp) : "")));
            sb.AppendLine($"Walked out\t{_walkouts}");
            sb.AppendLine(Loc.F("Too pricey\t{0}", _pricedOut));
            if (_troubleStarted > 0)
                sb.AppendLine(Loc.F("Trouble\t{0}  (chucked out {1}{2})", _troubleStarted, _ejected, (_troubleUnresolved > 0 ? Loc.F(", <color=#ff8866>{0} never dealt with</color>", _troubleUnresolved) : "")));
            if (_cutOff > 0) sb.AppendLine(Loc.F("Cut off\t{0}", _cutOff));
            if (_refusedAtDoor > 0) sb.AppendLine(Loc.F("Door\t{0} turned away{1}", _refusedAtDoor, (_underageAtDoor > 0 ? Loc.F(" ({0} under 18)", _underageAtDoor) : "")));
            if (_refusedUnderage > 0) sb.AppendLine(Loc.F("Kids spotted\t{0} asked to leave", _refusedUnderage));
            if (_wronglyRefused > 0) sb.AppendLine(Loc.F("<color=#ff8866>Turfed out\t{0} who'd done nothing wrong</color>", _wronglyRefused));
            if (_underageServed > 0)
                sb.AppendLine(fine > 0
                    ? Loc.F("<color=#ff8866>LICENSING\tcaught you serving under-18s: fined {0}</color>", Money.Format(fine))
                    : Loc.F("<color=#ffcc66>Served\t{0} under-18{1}... got away with it this time</color>", _underageServed, (_underageServed > 1 ? "s" : "")));
            if (_regularsHappy > 0 || _newRegulars > 0 || _regularsLost > 0)
                sb.AppendLine(Loc.F("Regulars\t{0} happy · {1} new{2}", _regularsHappy, _newRegulars, (_regularsLost > 0 ? Loc.F(" · {0} lost", _regularsLost) : "")));
            if (_reviewsToday > 0)
            {
                sb.AppendLine(Loc.F("Reviews\t{0} new · average {1:0.0} stars", _reviewsToday, reviewAverage));
                if (_bestReview != null && _bestStars >= 4) sb.AppendLine($"<size=22><color=#7fe07f>{Stars(_bestStars)}</color> <i>{_bestReview}</i></size>");
                if (_worstReview != null && _worstStars <= 2) sb.AppendLine($"<size=22><color=#ff8866>{Stars(_worstStars)}</color> <i>{_worstReview}</i></size>");
            }
            sb.AppendLine();
            sb.AppendLine($"Sales\t{Money.Format(_sales)}");
            if (_foodSales > 0) sb.AppendLine(Loc.F("Food sales\t{0}", Money.Format(_foodSales)));
            sb.AppendLine($"Tips\t{Money.Format(_tips)}");
            if (_deposits > 0) sb.AppendLine(Loc.F("Keg deposits\t{0}", Money.Format(_deposits)));
            if (_kegCosts > 0) sb.AppendLine(Loc.F("Kegs bought\t-{0}", Money.Format(_kegCosts)));
            if (_foodCosts > 0) sb.AppendLine(Loc.F("Food stock\t-{0}", Money.Format(_foodCosts)));
            if (_gaming != 0) sb.AppendLine(Loc.F("Fruit machine\t{0}{1}", (_gaming > 0 ? "+" : "-"), Money.Format(Mathf.Abs(_gaming))));
            if (_wages > 0) sb.AppendLine(Loc.F("Wages\t-{0}", Money.Format(_wages)));
            int noShows = Staff.StaffManager.Instance != null ? Staff.StaffManager.Instance.NoShowsToday : 0;
            if (noShows > 0) sb.AppendLine(Loc.F("<color=#ffcc66>No-shows\t{0} (unpaid)</color>", noShows));
            if (_entertainment > 0) sb.AppendLine(Loc.F("Entertainment\t-{0}", Money.Format(_entertainment)));
            if (_decor > 0) sb.AppendLine(Loc.F("Furniture\t-{0}", Money.Format(_decor)));
            if (_building > 0) sb.AppendLine(Loc.F("Building work\t-{0}", Money.Format(_building)));
            if (fine > 0) sb.AppendLine(Loc.F("Fines\t-{0}", Money.Format(fine)));
            if (interest > 0) sb.AppendLine(Loc.F("<color=#ff8866>Overdraft interest\t-{0}</color>", Money.Format(interest)));
            if (repaid > 0) sb.AppendLine(Loc.F("Brewery loan\t-{0}  ({1})", Money.Format(repaid), (_loan.Value > 0 ? Loc.F("{0} still owed", Money.Format(_loan.Value)) : Loc.T("paid off!"))));
            if (bailout > 0)
                sb.AppendLine(Loc.F("<color=#ffcc66>BAILED OUT\tThe brewery's lent you\t{0} to keep the doors open. You owe them {1}, paid back from your takings. Word's got round...</color>", Money.Format(bailout), Money.Format(_loan.Value)));
            else if (till != null && _nightsAtFloor > 0)
                sb.AppendLine(Loc.F("<color=#ff8866>Maxed out\t{0} night{1} at your overdraft limit. The brewery's watching.</color>", _nightsAtFloor, (_nightsAtFloor == 1 ? "" : "s")));
            // Staff don't confess; the till just comes up short.
            if (_skimmed > 0) sb.AppendLine(Loc.F("<color=#ff8866>Till short\t-{0}  (someone's light-fingered...)</color>", Money.Format(_skimmed)));
            int profit = income - _kegCosts - _foodCosts - _wages - _skimmed - _entertainment - _decor - _building - fine - interest - repaid;
            sb.AppendLine(Loc.F("<b>Profit\t{0}</b>", Money.Format(profit)));
            sb.AppendLine();
            sb.AppendLine(Loc.F("Till\t{0} → {1}", Money.Format(_openingBalance), Money.Format(closing)));
            if (Atmosphere.Instance != null) sb.AppendLine(Loc.F("Ambience\t{0:0}/{1:0}", Atmosphere.Instance.Ambience, Atmosphere.Max));
            sb.AppendLine(Loc.F("Reputation\t{0:0.0} → {1:0.0} / 5  ({2:+0.0;-0.0;+0.0})", before, _reputation.Value, change));
            ServerUpdateGoals(takings, profit, tonight, sb);
            sb.AppendLine();
            sb.Append(Loc.T("<size=20>Game saved. Press Enter to close.</size>"));

            DayReportRpc(sb.ToString());

            int costs = _kegCosts + _foodCosts + _wages + _skimmed + _entertainment + _decor + _building + fine + interest + repaid;
            if (_history.Count >= HistoryDays) _history.RemoveAt(0);
            _history.Add(new DaySummary
            {
                Day = day, Income = income, Costs = costs, Customers = customers,
                Served = _served, Walkouts = _walkouts, Reputation = _reputation.Value, Balance = closing,
            });
        }

        [Rpc(SendTo.Everyone)]
        private void DayReportRpc(string report) => DayReport?.Invoke(report);
    }

    /// <summary>One customer's review of the pub.</summary>
    public struct ReviewEntry : INetworkSerializable, IEquatable<ReviewEntry>
    {
        public Unity.Collections.FixedString32Bytes Name;
        public byte Stars;
        public Unity.Collections.FixedString128Bytes Text;
        public int Day;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Name);
            serializer.SerializeValue(ref Stars);
            serializer.SerializeValue(ref Text);
            serializer.SerializeValue(ref Day);
        }

        public bool Equals(ReviewEntry o) => Name.Equals(o.Name) && Stars == o.Stars && Text.Equals(o.Text) && Day == o.Day;
        public override bool Equals(object obj) => obj is ReviewEntry o && Equals(o);
        public override int GetHashCode() => Day ^ Stars;
    }

    /// <summary>One day's books, kept for the accounts page.</summary>
    [Serializable]
    public struct DaySummary : INetworkSerializable, IEquatable<DaySummary>
    {
        public int Day, Income, Costs, Customers, Served, Walkouts, Balance;
        public float Reputation;

        public int Profit => Income - Costs;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Day);
            serializer.SerializeValue(ref Income);
            serializer.SerializeValue(ref Costs);
            serializer.SerializeValue(ref Customers);
            serializer.SerializeValue(ref Served);
            serializer.SerializeValue(ref Walkouts);
            serializer.SerializeValue(ref Balance);
            serializer.SerializeValue(ref Reputation);
        }

        public bool Equals(DaySummary o) => Day == o.Day && Income == o.Income && Costs == o.Costs && Customers == o.Customers
                                           && Served == o.Served && Walkouts == o.Walkouts && Balance == o.Balance && Reputation.Equals(o.Reputation);
        public override bool Equals(object obj) => obj is DaySummary o && Equals(o);
        public override int GetHashCode() => Day;
    }
}
