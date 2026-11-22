using System.Collections.Generic;
using BarOwner.Bar;
using BarOwner.Customers;
using BarOwner.Day;
using BarOwner.Economy;
using Unity.Netcode;
using UnityEngine;

namespace BarOwner.Staff
{
    /// <summary>
    /// Hiring, firing, the weekly rota and wages (server-authoritative; the lists sync to everyone
    /// for the staff noticeboard). When a day starts, everyone rostered for that weekday turns up
    /// as a <see cref="StaffWorker"/>; at the end of the day they're paid and go home.
    /// </summary>
    public class StaffManager : NetworkBehaviour
    {
        public static StaffManager Instance { get; private set; }

        /// <summary>Rows on the physical noticeboard (more staff are managed from the laptop).</summary>
        public const int BoardRows = 3;

        /// <summary>How many staff you can employ: 3, or 5 once you've got the office laptop.</summary>
        public static int MaxStaff => BoardRows + (Building.ExpansionManager.IsUnlocked(Building.ExpansionId.Laptop) ? 2 : 0);
        public const int ApplicantsPerDay = 3;

        [SerializeField] private NetworkObject workerPrefab;
        [SerializeField] private Transform arrivalPoint;
        [SerializeField, Tooltip("Where staff wait behind the bar when there's nothing to do.")] private Transform[] idleSpots;
        [SerializeField, Tooltip("Where staff drop collected glasses (near the glass rack).")] private Transform glassReturnPoint;
        [SerializeField, Tooltip("Where a bouncer stands when nobody's kicking off (by the front door).")] private Transform securitySpot;
        [SerializeField, Tooltip("Where arriving customers stand to show the bouncer their ID.")] private Transform doorCheckSpot;
        [SerializeField, Tooltip("Z of the walkway behind the bar where staff stand to serve.")] private float staffLaneZ = 3.55f;

        private NetworkList<StaffData> _applicants;
        private NetworkList<StaffData> _hired;

        private readonly List<StaffWorker> _workers = new();
        private readonly HashSet<Customer> _claimedCustomers = new();
        private readonly HashSet<PintGlass> _claimedGlasses = new();
        private readonly List<StaffData> _workedToday = new();
        private readonly List<(StaffData data, int slot, float at)> _lateArrivals = new();
        private int _todayWeekday;
        private int _nextId = 1;

        private static readonly string[] NoShowExcuses =
        {
            "\"Got a migraine, sorry x\"", "\"Car won't start!!\"", "\"Food poisoning. Don't ask.\"",
            "\"Can't find anyone to watch the kids\"", "\"Nan's not well\"", "(no reply...)",
        };
        private static readonly string[] StudentExcuses =
        {
            "\"Exam tomorrow, can't do it sorry!!\"", "\"Deadline at midnight :(\"", "\"Still hanging from last night tbh\"",
        };

        /// <summary>How many staff were meant to work but didn't show up today (for the day report).</summary>
        public int NoShowsToday { get; private set; }

        public NetworkList<StaffData> Applicants => _applicants;
        public NetworkList<StaffData> Hired => _hired;
        public float StaffLaneZ => staffLaneZ;
        public Vector3 SecurityPosition => securitySpot != null ? securitySpot.position : transform.position;
        public Vector3 DoorCheckPosition => doorCheckSpot != null ? doorCheckSpot.position : SecurityPosition + Vector3.left;

        /// <summary>SERVER: is a porter working right now? (Bar staff then leave the glass-collecting to them.)</summary>
        public bool ServerHasWaiterOnShift()
        {
            foreach (var w in _workers)
                if (w != null && w.IsSpawned && w.Role == StaffRole.Waiter) return true;
            return false;
        }

        public bool ServerHasPorterOnShift()
        {
            foreach (var w in _workers)
                if (w != null && w.IsSpawned && w.Role == StaffRole.Porter) return true;
            return false;
        }

        /// <summary>SERVER: is a waiter working right now? (Seated customers then order from their table.)</summary>
        public bool ServerHasWaiterOnShift()
        {
            foreach (var w in _workers)
                if (w != null && w.IsSpawned && w.Role == StaffRole.Waiter) return true;
            return false;
        }

        /// <summary>SERVER: a bouncer free to check IDs at the door, or null (customers walk straight in).</summary>
        public StaffWorker ServerFindDoorman()
        {
            foreach (var w in _workers)
                if (w != null && w.IsSpawned && w.IsOnDoor) return w;
            return null;
        }
        /// <summary>Where staff take glasses back to: the nearest glass rack on the bar (else the old marker).</summary>
        public Vector3 GlassReturnPositionNear(Vector3 from)
        {
            Vector3 best = glassReturnPoint != null ? glassReturnPoint.position : transform.position;
            float bestDistance = float.MaxValue;
            foreach (var f in BarFixture.All)
            {
                if (f == null || f.Kind != BarFixtureKind.GlassRack) continue;
                float d = Vector3.Distance(f.transform.position, from);
                if (d < bestDistance) { best = f.StaffPoint; bestDistance = d; }
            }
            return best;
        }

        private void Awake()
        {
            _applicants = new NetworkList<StaffData>();
            _hired = new NetworkList<StaffData>();
        }

        public override void OnNetworkSpawn()
        {
            Instance = this;
            if (IsServer) ServerRollApplicants(DayClock.Instance != null ? DayClock.Instance.Day : 1);
        }

        public override void OnNetworkDespawn()
        {
            if (Instance == this) Instance = null;
        }

        // ---------------------------------------------------------------- noticeboard requests (any client)

        [Rpc(SendTo.Server)]
        public void RequestHireRpc(int applicantId)
        {
            if (_hired.Count >= MaxStaff)
            {
                DayClock.Instance?.ServerAnnounce(MaxStaff == BoardRows
                    ? $"No room for more staff ({MaxStaff}/{MaxStaff}). An office laptop would let you manage more."
                    : $"You've got as many staff as you can manage ({MaxStaff}).", 3.5f);
                return;
            }
            int index = IndexOf(_applicants, applicantId);
            if (index < 0) return;

            StaffData data = _applicants[index];
            _applicants.RemoveAt(index);
            data.Rota = DefaultRota(data);
            _hired.Add(data);
            DayClock.Instance?.ServerAnnounce($"Hired {data.Name}! They start next shift.", 3f);
        }

        /// <summary>Give someone the pay rise they asked for.</summary>
        [Rpc(SendTo.Server)]
        public void RequestPayRiseRpc(int staffId)
        {
            int index = IndexOf(_hired, staffId);
            if (index < 0) return;
            StaffData data = _hired[index];
            if (!data.WantsRaise) return;
            data.WagePence = data.WantsPence;
            data.WantsPence = 0;
            data.Morale = (byte)Mathf.Min(100, data.Morale + 12);
            _hired[index] = data;
            DayClock.Instance?.ServerAnnounce($"{data.Name}: \"Cheers boss!\" Now on {Money.Format(data.WagePence)} a shift.", 3f);
        }

        /// <summary>Personalities that rub each other up the wrong way when they're on together.</summary>
        private static bool Clash(StaffPersonality a, StaffPersonality b) =>
            (a == StaffPersonality.Moody && b == StaffPersonality.PartyAnimal) || (b == StaffPersonality.Moody && a == StaffPersonality.PartyAnimal)
            || (a == StaffPersonality.OldHand && b == StaffPersonality.Student) || (b == StaffPersonality.OldHand && a == StaffPersonality.Student)
            || (a == StaffPersonality.Grafter && b == StaffPersonality.PartyAnimal) || (b == StaffPersonality.Grafter && a == StaffPersonality.PartyAnimal);

        [Rpc(SendTo.Server)]
        public void RequestFireRpc(int staffId)
        {
            int index = IndexOf(_hired, staffId);
            if (index < 0) return;
            StaffData data = _hired[index];
            _hired.RemoveAt(index);
            foreach (var worker in _workers.ToArray())
                if (worker != null && worker.Data.Id == staffId) worker.ServerGoHome("Fine, I'm off then!");
            DayClock.Instance?.ServerAnnounce($"{data.Name} has been let go.", 3f);
        }

        [Rpc(SendTo.Server)]
        public void RequestToggleRotaRpc(int staffId, int weekday)
        {
            int index = IndexOf(_hired, staffId);
            if (index < 0 || weekday < 0 || weekday > 6) return;
            StaffData data = _hired[index];
            data.Rota ^= (byte)(1 << weekday);
            _hired[index] = data;
        }

        // ---------------------------------------------------------------- day hooks (server, called by DayClock)

        /// <summary>A new starter's rota: every day they don't mind working, up to the shifts they want.</summary>
        private static byte DefaultRota(StaffData data)
        {
            int max = StaffPersonalities.Of(data.Kind).MaxShifts;
            byte rota = 0;
            int n = 0;
            // Busiest days first (Fri, Sat, Thu, Sun...), skipping the days they'd rather have off.
            foreach (int d in new[] { 4, 5, 3, 6, 2, 1, 0 })
            {
                if (n >= max || data.PrefersOff(d)) continue;
                rota |= (byte)(1 << d);
                n++;
            }
            return rota;
        }

        public void ServerOnDayStarted(int day)
        {
            if (!IsServer) return;
            _workedToday.Clear();
            _lateArrivals.Clear();
            NoShowsToday = 0;
            int weekday = StaffNames.WeekdayOf(day);
            _todayWeekday = weekday;
            int onShift = 0;

            for (int i = 0; i < _hired.Count; i++)
            {
                StaffData data = _hired[i];
                if (weekday == 0) data.WeekShifts = 0; // new week

                // Off sick (counts down whether or not they were due in).
                if (data.SickDays > 0)
                {
                    data.SickDays--;
                    _hired[i] = data;
                    if (data.WorksOn(weekday)) NoShowsToday++;
                    continue;
                }
                if (!data.WorksOn(weekday)) { _hired[i] = data; continue; }

                var traits = StaffPersonalities.Of(data.Kind);
                // Proper illness now and then: off for a few days (party animals pick up everything going).
                float sick = data.Kind == StaffPersonality.PartyAnimal ? 0.03f : data.Kind == StaffPersonality.Grafter ? 0.008f : 0.015f;
                if (Random.value < sick)
                {
                    data.SickDays = (byte)Random.Range(1, 3); // today plus 1-2 more
                    string[] bugs = { "flu", "a stomach bug", "a bad back", "tonsillitis", "food poisoning" };
                    DayClock.Instance?.ServerAnnounce($"{data.Name} is off sick with {bugs[Random.Range(0, bugs.Length)]}: {data.SickDays + 1} days.", 4f);
                    NoShowsToday++;
                    _hired[i] = data;
                    continue;
                }
                // Unhappy staff are far more likely to "be ill".
                float noShow = traits.NoShow * Mathf.Lerp(3f, 0.5f, data.Morale / 100f);
                if (data.Kind == StaffPersonality.PartyAnimal && (weekday == 0 || weekday == 6)) noShow *= 2f;
                if (data.PrefersOff(weekday)) noShow *= 1.5f;
                if (Random.value < noShow)
                {
                    NoShowsToday++;
                    var excuses = data.Kind == StaffPersonality.Student && Random.value < 0.6f ? StudentExcuses : NoShowExcuses;
                    DayClock.Instance?.ServerAnnounce($"{data.Name} isn't coming in: {excuses[Random.Range(0, excuses.Length)]}", 4f);
                    _hired[i] = data;
                    continue;
                }

                data.WeekShifts++;
                int levelBefore = data.Level;
                if (data.Xp < ushort.MaxValue) data.Xp++;
                if (data.Level > levelBefore)
                {
                    // Better at the job: they'll want paying for it.
                    data.WantsPence = Mathf.Max(data.WantsPence, data.WagePence + 100 + 50 * data.Level);
                    DayClock.Instance?.ServerAnnounce($"{data.Name} is now {StaffLevels.Name(data.Level)} (level {data.Level}) and wants a pay rise to {Money.Format(data.WantsPence)} a shift.", 4f);
                }
                _hired[i] = data;
                _workedToday.Add(data);
                onShift++;
                if (Random.value < traits.Late * Mathf.Lerp(2f, 0.6f, data.Morale / 100f))
                {
                    float late = Random.Range(30f, 120f);
                    _lateArrivals.Add((data, i, Time.time + late));
                    DayClock.Instance?.ServerAnnounce($"{data.Name} is running late...", 3f);
                }
                else SpawnWorker(data, i);
            }
            if (onShift > 0) DayClock.Instance?.ServerAnnounce($"{onShift} staff on shift today", 2.5f);

            // Anyone on together who can't stand each other?
            for (int a = 0; a < _workedToday.Count; a++)
                for (int b = a + 1; b < _workedToday.Count; b++)
                    if (Clash(_workedToday[a].Kind, _workedToday[b].Kind))
                    {
                        DayClock.Instance?.ServerAnnounce($"{_workedToday[a].Name} and {_workedToday[b].Name} are on together. They don't get on...", 3.5f);
                        a = _workedToday.Count; // one warning's enough
                        break;
                    }
        }

        private void Update()
        {
            if (!IsServer || _lateArrivals.Count == 0) return;
            for (int i = _lateArrivals.Count - 1; i >= 0; i--)
            {
                if (Time.time < _lateArrivals[i].at) continue;
                var (data, slot, _) = _lateArrivals[i];
                _lateArrivals.RemoveAt(i);
                if (IndexOf(_hired, data.Id) < 0) continue; // fired in the meantime
                SpawnWorker(data, slot);
                DayClock.Instance?.ServerAnnounce($"{data.Name} finally turns up. \"Traffic was MENTAL.\"", 3f);
            }
        }

        /// <summary>SERVER: how everyone feels after today. Overwork and lost days off hurt; rest helps. Very unhappy staff quit.</summary>
        private void ServerUpdateMorale()
        {
            for (int i = _hired.Count - 1; i >= 0; i--)
            {
                StaffData data = _hired[i];
                var traits = StaffPersonalities.Of(data.Kind);
                bool worked = _workedToday.Exists(w => w.Id == data.Id);
                int change;
                if (worked)
                {
                    change = 1;
                    if (data.PrefersOff(_todayWeekday)) change -= 12;
                    if (data.WeekShifts > traits.MaxShifts) change -= 8 * (data.WeekShifts - traits.MaxShifts);
                }
                else change = data.WorksOn(_todayWeekday) ? 0 : 6; // a no-show doesn't get the rest bonus
                if (data.Kind == StaffPersonality.Moody) change += Random.Range(-6, 7);
                if (worked && data.WantsRaise) change -= 3; // still waiting on that pay rise
                if (worked)
                    foreach (var other in _workedToday)
                        if (other.Id != data.Id && Clash(data.Kind, other.Kind)) change -= 4; // a shift with someone they can't stand

                int before = data.Morale;
                data.Morale = (byte)Mathf.Clamp(data.Morale + change, 0, 100);

                if (data.Morale <= 10)
                {
                    _hired.RemoveAt(i);
                    DayClock.Instance?.ServerAnnounce($"{data.Name} has QUIT. \"You're working me into the ground!\"", 4.5f);
                    Gossip.Add($"one of the bar staff walked out on the job, worked to the bone apparently");
                    continue;
                }
                if (before >= 30 && data.Morale < 30)
                    DayClock.Instance?.ServerAnnounce($"{data.Name} is fed up. Check their rota.", 3.5f);
                _hired[i] = data;
            }
        }

        /// <summary>SERVER: what a member of staff says if you ask how they're doing.</summary>
        public string ServerMoodLine(int staffId)
        {
            int index = IndexOf(_hired, staffId);
            if (index < 0) return "Is this my last shift or what?";
            StaffData data = _hired[index];
            var traits = StaffPersonalities.Of(data.Kind);

            if (data.Morale < 30)
            {
                if (data.WeekShifts > traits.MaxShifts) return $"I've done {data.WeekShifts} shifts this week. I'm dead.";
                for (int d = 0; d < 7; d++)
                    if (data.PrefersOff(d) && data.WorksOn(d)) return $"I asked for {StaffNames.Weekdays[d]}s off. Again.";
                return "Honestly? I'm not enjoying it here.";
            }
            if (data.RotaCount > traits.MaxShifts) return $"Bit much, {data.RotaCount} shifts a week. {traits.MaxShifts} suits me.";
            for (int d = 0; d < 7; d++)
                if (data.PrefersOff(d) && data.WorksOn(d)) return $"Any chance of {StaffNames.Weekdays[d]}s off?";
            if (data.Morale > 75) return data.Kind == StaffPersonality.Grafter ? "Loving it. Give me more shifts!" : "Yeah, really good, ta!";
            return "Not bad. Keeps me busy.";
        }

        /// <summary>Pay everyone who worked, send them home. Call before the ledger closes the day.</summary>
        public void ServerOnDayEnded()
        {
            if (!IsServer) return;
            ServerUpdateMorale();
            _lateArrivals.Clear();
            int wages = 0;
            foreach (var data in _workedToday) wages += data.WagePence;
            if (wages > 0)
            {
                BarTill.Instance?.ServerSpend(wages, transform.position);
                PubLedger.Instance?.ServerRecordWages(wages);
            }
            _workedToday.Clear();

            foreach (var worker in _workers.ToArray())
                if (worker != null && worker.IsSpawned) worker.NetworkObject.Despawn();
            _workers.Clear();
            _claimedCustomers.Clear();
            _claimedGlasses.Clear();
        }

        /// <summary>New faces on the noticeboard each day (deterministic per day).</summary>
        public void ServerRollApplicants(int day)
        {
            if (!IsServer) return;
            _applicants.Clear();
            var rng = new System.Random(day * 7919 + 17);
            for (int i = 0; i < ApplicantsPerDay; i++)
                _applicants.Add(StaffNames.RandomApplicant(rng, _nextId++));
        }

        // ---------------------------------------------------------------- saving

        public StaffData[] ServerGetHired()
        {
            var result = new StaffData[_hired.Count];
            for (int i = 0; i < _hired.Count; i++) result[i] = _hired[i];
            return result;
        }

        public void ServerSetHired(IEnumerable<StaffData> staff)
        {
            if (!IsServer) return;
            _hired.Clear();
            foreach (var s in staff)
            {
                _hired.Add(s);
                _nextId = Mathf.Max(_nextId, s.Id + 1);
            }
            // Make sure applicant ids don't collide with staff ids.
            ServerRollApplicants(DayClock.Instance != null ? DayClock.Instance.Day : 1);
        }

        // ---------------------------------------------------------------- worker coordination (server)

        /// <summary>Where staff wait between jobs: behind the bar counters (wherever you've built them).</summary>
        public Vector3 IdlePosition(int slot)
        {
            var counters = new List<BarPiece>();
            foreach (var b in BarPiece.All) if (b != null && b.IsCounter) counters.Add(b);
            if (counters.Count > 0)
            {
                counters.Sort((a, b) => a.transform.position.x.CompareTo(b.transform.position.x));
                return counters[Mathf.Abs(slot * 2 + 1) % counters.Count].StaffPosition;
            }
            return idleSpots != null && idleSpots.Length > 0 ? idleSpots[Mathf.Abs(slot) % idleSpots.Length].position : transform.position;
        }

        public bool TryClaimCustomer(Customer c) => c != null && _claimedCustomers.Add(c);
        public void ReleaseCustomer(Customer c) { if (c != null) _claimedCustomers.Remove(c); }
        public bool TryClaimGlass(PintGlass g) => g != null && _claimedGlasses.Add(g);
        public void ReleaseGlass(PintGlass g) { if (g != null) _claimedGlasses.Remove(g); }
        public bool IsGlassClaimed(PintGlass g) => _claimedGlasses.Contains(g);
        public bool IsCustomerClaimed(Customer c) => _claimedCustomers.Contains(c);

        public void ServerOnWorkerGone(StaffWorker worker) => _workers.Remove(worker);

        private void SpawnWorker(StaffData data, int slot)
        {
            if (workerPrefab == null) return;
            Vector3 at = arrivalPoint != null ? arrivalPoint.position : transform.position;
            NetworkObject obj = Instantiate(workerPrefab, at, Quaternion.identity);
            obj.Spawn();
            var worker = obj.GetComponent<StaffWorker>();
            _workers.Add(worker);
            worker.ServerInit(this, data, slot);
        }

        private static int IndexOf(NetworkList<StaffData> list, int id)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i].Id == id) return i;
            return -1;
        }
    }
}
