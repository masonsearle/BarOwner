using System;
using System.Text;
using BarOwner.Bar;
using BarOwner.Decor;
using BarOwner.Events;
using Unity.Netcode;
using UnityEngine;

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

        // Today's numbers (server only; summarised in the report).
        private int _sales, _tips, _deposits, _kegCosts, _wages, _skimmed, _decor, _entertainment, _building, _openingBalance;
        private int _served, _walkouts, _pricedOut, _shortPints;
        private int _refusedAtDoor, _underageAtDoor, _underageServed, _refusedUnderage, _wronglyRefused;
        private int _troubleStarted, _troubleUnresolved, _ejected, _cutOff, _regularsHappy, _newRegulars, _regularsLost;

        public float Reputation => _reputation.Value;

        /// <summary>The last few weeks' books (newest last), for the laptop's accounts page.</summary>
        public NetworkList<DaySummary> History => _history;
        private NetworkList<DaySummary> _history;
        public const int HistoryDays = 28;

        private void Awake() => _history = new NetworkList<DaySummary>();

        /// <summary>DEBUG (editor / development builds): bump reputation for testing (wraps back to 0 after 5).</summary>
        [Rpc(SendTo.Server)]
        public void RequestDebugReputationRpc(float amount)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            float next = _reputation.Value >= 4.99f ? 0f : Mathf.Min(5f, _reputation.Value + amount);
            _reputation.Value = next;
            Day.DayClock.Instance?.ServerAnnounce($"[debug] Reputation {next:0.0}/5", 1.5f);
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

        // ---------------------------------------------------------------- daily books (server)

        public void ServerBeginDay()
        {
            if (!IsServer) return;
            _sales = _tips = _deposits = _kegCosts = _wages = _skimmed = _decor = _entertainment = _building = _gaming = 0;
            _served = _walkouts = _pricedOut = _shortPints = 0;
            _refusedAtDoor = _underageAtDoor = _underageServed = _refusedUnderage = _wronglyRefused = 0;
            _troubleStarted = _troubleUnresolved = _ejected = _cutOff = _regularsHappy = _newRegulars = _regularsLost = 0;
            _openingBalance = BarTill.Instance != null ? BarTill.Instance.Pence : 0;
        }

        public void ServerRecordSale(int pricePaid, int tip, bool shortPint)
        {
            _sales += pricePaid;
            _tips += tip;
            _served++;
            if (shortPint) _shortPints++;
        }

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
        [SerializeField, Tooltip("Fine if licensing catch you serving under-18s.")] private int underageFinePence = 15000;
        [SerializeField, Tooltip("Chance per under-18 served that licensing find out.")] private float licensingCatchChance = 0.3f;

        /// <summary>SERVER: close the books, move reputation, and show everyone the report.</summary>
        public void ServerEndDay(int day)
        {
            if (!IsServer) return;

            int customers = _served + _walkouts + _pricedOut;
            float satisfaction = customers == 0 ? 0f
                : (_served - 2f * _walkouts - 0.5f * _pricedOut - 0.5f * _shortPints - 1.5f * _troubleUnresolved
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

            float before = _reputation.Value;
            float ambienceBonus = customers > 0 && Atmosphere.Instance != null ? Atmosphere.Instance.Normalised * 0.15f : 0f;
            float change = Mathf.Clamp(satisfaction * 0.5f + ambienceBonus, -0.5f, 0.6f);
            _reputation.Value = Mathf.Clamp(before + change, 0f, 5f);

            int income = _sales + _tips + _deposits + _gaming;
            int closing = BarTill.Instance != null ? BarTill.Instance.Pence : 0;

            var sb = new StringBuilder();
            var tonight = EventSchedule.Instance != null ? EventSchedule.Instance.Tonight : ThemeNight.None;
            sb.AppendLine($"<size=40><b>DAY {day} REPORT</b></size>{(tonight != ThemeNight.None ? $"   <size=26>({ThemeNights.Name(tonight)})</size>" : "")}");
            sb.AppendLine();
            sb.AppendLine($"Pints sold   {_served}{(_shortPints > 0 ? $"  ({_shortPints} short)" : "")}");
            sb.AppendLine($"Walked out   {_walkouts}");
            sb.AppendLine($"Too pricey   {_pricedOut}");
            if (_troubleStarted > 0)
                sb.AppendLine($"Trouble      {_troubleStarted}  (chucked out {_ejected}{(_troubleUnresolved > 0 ? $", <color=#ff8866>{_troubleUnresolved} never dealt with</color>" : "")})");
            if (_cutOff > 0) sb.AppendLine($"Cut off      {_cutOff}");
            if (_refusedAtDoor > 0) sb.AppendLine($"Door         {_refusedAtDoor} turned away{(_underageAtDoor > 0 ? $" ({_underageAtDoor} under 18)" : "")}");
            if (_refusedUnderage > 0) sb.AppendLine($"Kids spotted {_refusedUnderage} asked to leave");
            if (_wronglyRefused > 0) sb.AppendLine($"<color=#ff8866>Turfed out   {_wronglyRefused} who'd done nothing wrong</color>");
            if (_underageServed > 0)
                sb.AppendLine(fine > 0
                    ? $"<color=#ff8866>LICENSING    caught you serving under-18s: fined {Money.Format(fine)}</color>"
                    : $"<color=#ffcc66>Served {_underageServed} under-18{(_underageServed > 1 ? "s" : "")}... got away with it this time</color>");
            if (_regularsHappy > 0 || _newRegulars > 0 || _regularsLost > 0)
                sb.AppendLine($"Regulars     {_regularsHappy} happy · {_newRegulars} new{(_regularsLost > 0 ? $" · {_regularsLost} lost" : "")}");
            sb.AppendLine();
            sb.AppendLine($"Sales        {Money.Format(_sales)}");
            sb.AppendLine($"Tips         {Money.Format(_tips)}");
            if (_deposits > 0) sb.AppendLine($"Keg deposits {Money.Format(_deposits)}");
            sb.AppendLine($"Kegs bought  -{Money.Format(_kegCosts)}");
            if (_gaming != 0) sb.AppendLine($"Fruit machine {(_gaming > 0 ? "+" : "-")}{Money.Format(Mathf.Abs(_gaming))}");
            if (_wages > 0) sb.AppendLine($"Wages        -{Money.Format(_wages)}");
            int noShows = Staff.StaffManager.Instance != null ? Staff.StaffManager.Instance.NoShowsToday : 0;
            if (noShows > 0) sb.AppendLine($"<color=#ffcc66>No-shows     {noShows} (unpaid)</color>");
            if (_entertainment > 0) sb.AppendLine($"Entertainment -{Money.Format(_entertainment)}");
            if (_decor > 0) sb.AppendLine($"Furniture    -{Money.Format(_decor)}");
            if (_building > 0) sb.AppendLine($"Building work -{Money.Format(_building)}");
            if (fine > 0) sb.AppendLine($"Fines        -{Money.Format(fine)}");
            if (interest > 0) sb.AppendLine($"<color=#ff8866>Overdraft interest -{Money.Format(interest)}</color>");
            // Staff don't confess; the till just comes up short.
            if (_skimmed > 0) sb.AppendLine($"<color=#ff8866>Till short   -{Money.Format(_skimmed)}  (someone's light-fingered...)</color>");
            sb.AppendLine($"<b>Profit       {Money.Format(income - _kegCosts - _wages - _skimmed - _entertainment - _decor - _building - fine - interest)}</b>");
            sb.AppendLine();
            sb.AppendLine($"Till         {Money.Format(_openingBalance)} -> {Money.Format(closing)}");
            if (Atmosphere.Instance != null) sb.AppendLine($"Ambience     {Atmosphere.Instance.Ambience:0}/{Atmosphere.Max:0}");
            sb.AppendLine($"Reputation   {before:0.0} -> {_reputation.Value:0.0} / 5  ({change:+0.0;-0.0;+0.0})");
            sb.AppendLine();
            sb.Append("<size=20>Game saved. Press Enter to close.</size>");

            DayReportRpc(sb.ToString());

            int costs = _kegCosts + _wages + _skimmed + _entertainment + _decor + _building + fine + interest;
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
