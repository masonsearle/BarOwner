using System.Collections.Generic;
using Unity.Collections;
using BarOwner.Bar;
using BarOwner.Customers;
using BarOwner.Day;
using BarOwner.Economy;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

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
        /// <summary>No real limit on staff (the noticeboard shows the first few; the laptop and phone show everyone).</summary>
        public static int MaxStaff => 99;
        public const int ApplicantsPerDay = 6;
        /// <summary>A job ad on the hiring app: this many more applicants, all for the role you asked for.</summary>
        public const int JobAdPence = 2500, JobAdApplicants = 3;
        private const int MaxTexts = 40;

        [SerializeField] private NetworkObject workerPrefab;
        [SerializeField] private Transform arrivalPoint;
        [SerializeField, Tooltip("Where staff wait behind the bar when there's nothing to do.")] private Transform[] idleSpots;
        [SerializeField, Tooltip("Where staff drop collected glasses (near the glass rack).")] private Transform glassReturnPoint;
        [SerializeField, Tooltip("Where a bouncer stands when nobody's kicking off (by the front door).")] private Transform securitySpot;
        [SerializeField, Tooltip("Where arriving customers stand to show the bouncer their ID.")] private Transform doorCheckSpot;
        [SerializeField, Tooltip("Z of the walkway behind the bar where staff stand to serve.")] private float staffLaneZ = 3.55f;

        private NetworkList<StaffData> _applicants;
        private NetworkList<StaffData> _hired;
        private NetworkList<PhoneText> _texts;
        private int _nextTextId = 1;
        /// <summary>Days off you've agreed to by text: (staff id, game day).</summary>
        private readonly HashSet<(int staffId, int day)> _agreedDaysOff = new();

        private readonly List<StaffWorker> _workers = new();
        private readonly HashSet<Customer> _claimedCustomers = new();
        private readonly HashSet<PintGlass> _claimedGlasses = new();
        private readonly List<StaffData> _workedToday = new();
        private readonly List<(StaffData data, int slot, float at)> _lateArrivals = new();
        private int _todayWeekday;
        private int _nextId = 1;

        private static readonly string[] NoShowExcuses =
        {
            Loc.T("\"Got a migraine, sorry x\""), Loc.T("\"Car won't start!!\""), Loc.T("\"Food poisoning. Don't ask.\""),
            Loc.T("\"Can't find anyone to watch the kids\""), Loc.T("\"Nan's not well\""), Loc.T("(no reply...)"),
        };
        private static readonly string[] StudentExcuses =
        {
            Loc.T("\"Exam tomorrow, can't do it sorry!!\""), Loc.T("\"Deadline at midnight :(\""), Loc.T("\"Still hanging from last night tbh\""),
        };

        /// <summary>How many staff were meant to work but didn't show up today (for the day report).</summary>
        public int NoShowsToday { get; private set; }

        public NetworkList<StaffData> Applicants => _applicants;
        public NetworkList<StaffData> Hired => _hired;
        /// <summary>The pub phone's texts, oldest first (the last <see cref="MaxTexts"/>).</summary>
        public NetworkList<PhoneText> Texts => _texts;
        public float StaffLaneZ => staffLaneZ;
        public Vector3 SecurityPosition => securitySpot != null ? securitySpot.position : transform.position;
        public Vector3 DoorCheckPosition => doorCheckSpot != null ? doorCheckSpot.position : SecurityPosition + Vector3.left;

        /// <summary>SERVER: is a porter working right now? (Bar staff then leave the glass-collecting to them.)</summary>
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
            _texts = new NetworkList<PhoneText>();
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
            if (!Progression.Has(Feature.Staff)) return;
            if (_hired.Count >= MaxStaff)
            {
                DayClock.Instance?.ServerAnnounce(Loc.F("You've got as many staff as you can manage ({0}).", MaxStaff), 3.5f);
                return;
            }
            int index = IndexOf(_applicants, applicantId);
            if (index < 0) return;

            StaffData data = _applicants[index];
            if (!Progression.Has(data.JobRole))
            {
                DayClock.Instance?.ServerAnnounce($"{StaffNames.RoleName(data.JobRole)}s: {Progression.LockedText(Progression.For(data.JobRole)).ToLowerInvariant()}", 3f);
                return;
            }
            _applicants.RemoveAt(index);
            data.Rota = DefaultRota(data);
            _hired.Add(data);
            DayClock.Instance?.ServerAnnounce(Loc.F("Hired {0}! They start next shift.", data.Name), 3f);
        }

        /// <summary>Give someone the pay rise they asked for.</summary>
        [Rpc(SendTo.Server)]
        public void RequestPayRiseRpc(int staffId) => ServerPayRise(staffId);

        private void ServerPayRise(int staffId)
        {
            int index = IndexOf(_hired, staffId);
            if (index < 0) return;
            StaffData data = _hired[index];
            if (!data.WantsRaise) return;
            data.WagePence = data.WantsPence;
            data.WantsPence = 0;
            data.Morale = (byte)Mathf.Min(100, data.Morale + 12);
            _hired[index] = data;
            DayClock.Instance?.ServerAnnounce(Loc.F("{0}: \"Cheers boss!\" Now on {1} a shift.", data.Name, Money.Format(data.WagePence)), 3f);
        }

        /// <summary>Personalities that rub each other up the wrong way when they're on together.</summary>
        private static bool Clash(StaffPersonality a, StaffPersonality b) =>
            (a == StaffPersonality.Moody && b == StaffPersonality.PartyAnimal) || (b == StaffPersonality.Moody && a == StaffPersonality.PartyAnimal)
            || (a == StaffPersonality.OldHand && b == StaffPersonality.Student) || (b == StaffPersonality.OldHand && a == StaffPersonality.Student)
            || (a == StaffPersonality.Grafter && b == StaffPersonality.PartyAnimal) || (b == StaffPersonality.Grafter && a == StaffPersonality.PartyAnimal);

        // ---------------------------------------------------------------- which bar the bar staff work

        private float _nextBarAssign;

        /// <summary>
        /// SERVER: share the bar staff out between the bars. Pinned staff work their bar; the rest go where they're
        /// needed: every bar gets someone first, then the busiest bars (most people waiting per worker) get more.
        /// They stick where they are unless another bar needs them more.
        /// </summary>
        private void AssignBars()
        {
            int bars = BarGroups.Count;
            var staffed = new int[Mathf.Max(1, bars)];
            var free = new List<StaffWorker>();
            foreach (var w in _workers)
            {
                if (w == null || !w.IsSpawned || w.Role != StaffRole.Bartender) continue;
                if (bars <= 1) { w.ServerSetBar(bars == 1 ? 0 : -1); continue; }
                int i = IndexOf(_hired, w.Data.Id);
                int pin = i >= 0 ? _hired[i].BarPin - 1 : -1;
                if (pin >= 0 && pin < bars) { w.ServerSetBar(pin); staffed[pin]++; }
                else free.Add(w);
            }
            if (bars <= 1 || free.Count == 0) return;

            var waiting = new float[bars];
            foreach (var c in Customer.All)
            {
                if (c == null || !c.IsSpawned || c.State != CustomerState.Ordering) continue;
                int g = BarGroups.GroupAt(c.transform.position);
                if (g >= 0) waiting[g] += 1f;
            }
            free.Sort((a, b) => a.Slot.CompareTo(b.Slot));
            foreach (var w in free)
            {
                int best = 0;
                float bestScore = float.MinValue;
                for (int g = 0; g < bars; g++)
                {
                    float score = (waiting[g] + 1f) / (staffed[g] + 1f) + (staffed[g] == 0 ? 100f : 0f) + (w.WorkBar == g ? 0.6f : 0f);
                    if (score > bestScore) { bestScore = score; best = g; }
                }
                staffed[best]++;
                w.ServerSetBar(best);
            }
        }

        /// <summary>Any client: cycle a bar worker between "wherever they're needed" and each bar.</summary>
        [Rpc(SendTo.Server)]
        public void RequestCycleBarRpc(int staffId)
        {
            int index = IndexOf(_hired, staffId);
            if (index < 0) return;
            StaffData data = _hired[index];
            data.BarPin = (byte)((data.BarPin + 1) % (BarGroups.Count + 1));
            _hired[index] = data;
            _nextBarAssign = 0f;
        }

        [Rpc(SendTo.Server)]
        public void RequestFireRpc(int staffId)
        {
            int index = IndexOf(_hired, staffId);
            if (index < 0) return;
            StaffData data = _hired[index];
            _hired.RemoveAt(index);
            foreach (var worker in _workers.ToArray())
                if (worker != null && worker.Data.Id == staffId) worker.ServerGoHome(Loc.T("Fine, I'm off then!"));
            DayClock.Instance?.ServerAnnounce(Loc.F("{0} has been let go.", data.Name), 3f);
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
                if (_agreedDaysOff.Remove((data.Id, day))) { _hired[i] = data; continue; } // you said they could have it off

                var traits = StaffPersonalities.Of(data.Kind);
                // Proper illness now and then: off for a few days (party animals pick up everything going).
                float sick = data.Kind == StaffPersonality.PartyAnimal ? 0.03f : data.Kind == StaffPersonality.Grafter ? 0.008f : 0.015f;
                if (Random.value < sick)
                {
                    data.SickDays = (byte)Random.Range(1, 3); // today plus 1-2 more
                    string[] bugs = { "flu", Loc.T("a stomach bug"), Loc.T("a bad back"), "tonsillitis", Loc.T("food poisoning") };
                    ServerText(data.Id, data.Name.ToString(), TextKind.CantCome,
                        Loc.F("Really sorry boss, I've got {0}. Can't come in for {1} days :(", bugs[Random.Range(0, bugs.Length)], data.SickDays + 1), weekday);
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
                    string excuse = excuses[Random.Range(0, excuses.Length)].Trim('"');
                    ServerText(data.Id, data.Name.ToString(), TextKind.CantCome, Loc.F("Can't make it in today. {0}", excuse), weekday);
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
                    ServerText(data.Id, data.Name.ToString(), TextKind.Raise,
                        Loc.F("Been here a while now and I'm {0}... any chance of {1} a shift?", StaffLevels.Name(data.Level).ToLowerInvariant(), Money.Format(data.WantsPence)));
                }
                _hired[i] = data;
                _workedToday.Add(data);
                onShift++;
                if (Random.value < traits.Late * Mathf.Lerp(2f, 0.6f, data.Morale / 100f))
                {
                    float late = Random.Range(30f, 120f);
                    _lateArrivals.Add((data, i, Time.time + late));
                    int mins = Mathf.Max(5, Mathf.RoundToInt(late * 0.9f / 5f) * 5); // ~0.9 game minutes per real second
                    ServerText(data.Id, data.Name.ToString(), TextKind.Late,
                        string.Format(StaffTextLines.Late[Random.Range(0, StaffTextLines.Late.Length)], mins));
                }
                else SpawnWorker(data, i);
            }
            if (onShift > 0) DayClock.Instance?.ServerAnnounce(Loc.F("{0} staff on shift today", onShift), 2.5f);
            ServerMaybeAskForDaysOff(day);

            // Anyone on together who can't stand each other?
            for (int a = 0; a < _workedToday.Count; a++)
                for (int b = a + 1; b < _workedToday.Count; b++)
                    if (Clash(_workedToday[a].Kind, _workedToday[b].Kind))
                    {
                        DayClock.Instance?.ServerAnnounce(Loc.F("{0} and {1} are on together. They don't get on...", _workedToday[a].Name, _workedToday[b].Name), 3.5f);
                        a = _workedToday.Count; // one warning's enough
                        break;
                    }
        }

        private void Update()
        {
            if (IsServer && Time.time >= _nextBarAssign) { _nextBarAssign = Time.time + 3f; AssignBars(); }
            if (!IsServer || _lateArrivals.Count == 0) return;
            for (int i = _lateArrivals.Count - 1; i >= 0; i--)
            {
                if (Time.time < _lateArrivals[i].at) continue;
                var (data, slot, _) = _lateArrivals[i];
                _lateArrivals.RemoveAt(i);
                if (IndexOf(_hired, data.Id) < 0) continue; // fired in the meantime
                SpawnWorker(data, slot);
                DayClock.Instance?.ServerAnnounce(Loc.F("{0} finally turns up. \"Traffic was MENTAL.\"", data.Name), 3f);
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
                    DayClock.Instance?.ServerAnnounce(Loc.F("{0} has QUIT. \"You're working me into the ground!\"", data.Name), 4.5f);
                    ServerText(data.Id, data.Name.ToString(), TextKind.Info, Loc.T("I quit. You're working me into the ground. Don't call me."));
                    Gossip.Add(Loc.T("one of the bar staff walked out on the job, worked to the bone apparently"));
                    continue;
                }
                if (before >= 30 && data.Morale < 30)
                    DayClock.Instance?.ServerAnnounce(Loc.F("{0} is fed up. Check their rota.", data.Name), 3.5f);
                _hired[i] = data;
            }
        }

        /// <summary>SERVER: what a member of staff says if you ask how they're doing.</summary>
        public string ServerMoodLine(int staffId)
        {
            int index = IndexOf(_hired, staffId);
            if (index < 0) return Loc.T("Is this my last shift or what?");
            StaffData data = _hired[index];
            var traits = StaffPersonalities.Of(data.Kind);

            if (data.Morale < 30)
            {
                if (data.WeekShifts > traits.MaxShifts) return Loc.F("I've done {0} shifts this week. I'm dead.", data.WeekShifts);
                for (int d = 0; d < 7; d++)
                    if (data.PrefersOff(d) && data.WorksOn(d)) return Loc.F("I asked for {0}s off. Again.", StaffNames.Weekdays[d]);
                return Loc.T("Honestly? I'm not enjoying it here.");
            }
            if (data.RotaCount > traits.MaxShifts) return Loc.F("Bit much, {0} shifts a week. {1} suits me.", data.RotaCount, traits.MaxShifts);
            for (int d = 0; d < 7; d++)
                if (data.PrefersOff(d) && data.WorksOn(d)) return Loc.F("Any chance of {0}s off?", StaffNames.Weekdays[d]);
            if (data.Morale > 75) return data.Kind == StaffPersonality.Grafter ? Loc.T("Loving it. Give me more shifts!") : Loc.T("Yeah, really good, ta!");
            return Loc.T("Not bad. Keeps me busy.");
        }

        /// <summary>Pay everyone who worked, send them home. Call before the ledger closes the day.</summary>
        public void ServerOnDayEnded()
        {
            if (!IsServer) return;
            TillRegister.ServerBankEveryonesCash(); // anything players are still holding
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

        // ---------------------------------------------------------------- hiring app (any client)

        /// <summary>Swiped left: they're off the list.</summary>
        [Rpc(SendTo.Server)]
        public void RequestRejectRpc(int applicantId)
        {
            int index = IndexOf(_applicants, applicantId);
            if (index >= 0) _applicants.RemoveAt(index);
        }

        /// <summary>Pay for a job ad: a few more applicants, all for the role you're after (a chef at last!).</summary>
        [Rpc(SendTo.Server)]
        public void RequestJobAdRpc(byte role)
        {
            var till = BarTill.Instance;
            if (till == null || role > (byte)StaffRole.Chef) return;
            if (!Progression.Has((StaffRole)role)) return;
            if (till.Pence - JobAdPence < -till.OverdraftLimitPence) { DayClock.Instance?.ServerAnnounce(Loc.T("Can't afford a job ad right now."), 3f); return; }
            till.ServerSpend(JobAdPence, transform.position);
            var rng = new System.Random(Random.Range(int.MinValue, int.MaxValue));
            for (int i = 0; i < JobAdApplicants; i++)
                _applicants.Add(StaffNames.RandomApplicant(rng, _nextId++, role));
            DayClock.Instance?.ServerAnnounce(Loc.F("Job ad posted: {0} new {1} applicants.", JobAdApplicants, StaffNames.RoleName((StaffRole)role).ToLowerInvariant()), 3f);
        }

        // ---------------------------------------------------------------- the pub phone (server writes, anyone answers)

        /// <summary>SERVER: a text arrives on the pub phone.</summary>
        public void ServerText(int staffId, string from, TextKind kind, string body, int weekday = -1)
        {
            if (!IsServer) return;
            var clock = DayClock.Instance;
            var text = new PhoneText
            {
                Id = _nextTextId++,
                StaffId = staffId,
                From = new FixedString32Bytes(Clip(from, 29)),
                Body = new FixedString128Bytes(Clip(body, 125)),
                Kind = (byte)kind,
                State = PhoneText.Options(kind).HasValue ? (byte)0 : (byte)3,
                Day = clock != null ? clock.Day : 0,
                Minute = (ushort)(clock != null ? Mathf.Clamp(Mathf.RoundToInt(clock.Hour * 60f), 0, 1439) : 0),
                Weekday = (byte)Mathf.Clamp(weekday, 0, 6),
            };
            _texts.Add(text);
            while (_texts.Count > MaxTexts) _texts.RemoveAt(0);
        }

        /// <summary>Cut a string down to fit a FixedString of <paramref name="maxBytes"/> UTF-8 bytes (with "..." if cut).</summary>
        private static string Clip(string s, int maxBytes)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var utf8 = System.Text.Encoding.UTF8;
            if (utf8.GetByteCount(s) <= maxBytes) return s;
            while (s.Length > 0 && utf8.GetByteCount(s) + 3 > maxBytes) s = s.Substring(0, s.Length - 1);
            return s + "...";
        }

        [Rpc(SendTo.Server)]
        public void RequestTextReplyRpc(int textId, byte choice)
        {
            int index = -1;
            for (int i = 0; i < _texts.Count; i++) if (_texts[i].Id == textId) { index = i; break; }
            if (index < 0 || choice < 1 || choice > 2) return;
            PhoneText text = _texts[index];
            var options = PhoneText.Options(text.TextKind);
            if (text.State != 0 || !options.HasValue) return;
            text.State = choice;
            text.Answer = new FixedString64Bytes(Clip(choice == 1 ? options.Value.a : options.Value.b, 61));
            _texts[index] = text;

            int staff = IndexOf(_hired, text.StaffId);
            switch (text.TextKind)
            {
                case TextKind.CantCome:
                    if (choice == 1) ServerFindCover(text.StaffId);
                    break;

                case TextKind.DayOff:
                {
                    if (staff < 0) break;
                    StaffData data = _hired[staff];
                    if (choice == 1)
                    {
                        _agreedDaysOff.Add((data.Id, NextGameDayOn(text.Weekday)));
                        data.Morale = (byte)Mathf.Min(100, data.Morale + 6);
                        ServerText(data.Id, data.Name.ToString(), TextKind.Info, Loc.T("Ah thank you!! You're the best x"));
                    }
                    else
                    {
                        data.Morale = (byte)Mathf.Max(0, data.Morale - 8);
                        ServerText(data.Id, data.Name.ToString(), TextKind.Info, Random.value < 0.5f ? Loc.T("Fine.") : Loc.T("Wow. OK then."));
                    }
                    _hired[staff] = data;
                    break;
                }

                case TextKind.Raise:
                    if (staff < 0) break;
                    if (choice == 1) ServerPayRise(text.StaffId);
                    else
                    {
                        StaffData data = _hired[staff];
                        data.Morale = (byte)Mathf.Max(0, data.Morale - 5);
                        _hired[staff] = data;
                        ServerText(data.Id, data.Name.ToString(), TextKind.Info, Loc.T("Right. I'll keep asking."));
                    }
                    break;
            }
        }

        /// <summary>
        /// SERVER: someone can't come in, so text round the others who aren't working today (the same job first).
        /// Whether they say yes depends on who they are and how they feel; a yes comes in late and gets a shift's pay.
        /// </summary>
        private void ServerFindCover(int absentId)
        {
            var clock = DayClock.Instance;
            if (clock == null || !clock.IsServing) { ServerText(0, "Phone", TextKind.Info, Loc.T("Too late to get cover for today.")); return; }
            int absent = IndexOf(_hired, absentId);
            StaffRole role = absent >= 0 ? _hired[absent].JobRole : StaffRole.Bartender;

            var candidates = new List<int>();
            for (int i = 0; i < _hired.Count; i++)
            {
                StaffData d = _hired[i];
                if (d.Id == absentId || d.SickDays > 0 || _workedToday.Exists(w => w.Id == d.Id)) continue;
                bool comingLate = false;
                foreach (var l in _lateArrivals) if (l.data.Id == d.Id) comingLate = true;
                if (!comingLate) candidates.Add(i);
            }
            if (candidates.Count == 0) { ServerText(0, "Phone", TextKind.Info, Loc.T("Nobody else is free to cover today.")); return; }
            // Same job first, then whoever's happiest.
            candidates.Sort((a, b) =>
            {
                int ra = _hired[a].JobRole == role ? 0 : 1, rb = _hired[b].JobRole == role ? 0 : 1;
                return ra != rb ? ra.CompareTo(rb) : _hired[b].Morale.CompareTo(_hired[a].Morale);
            });

            for (int k = 0; k < candidates.Count && k < 3; k++)
            {
                int i = candidates[k];
                StaffData d = _hired[i];
                float yes = 0.35f + d.Morale / 200f + d.Kind switch
                {
                    StaffPersonality.Grafter => 0.3f, StaffPersonality.Reliable => 0.15f, StaffPersonality.OldHand => 0.1f,
                    StaffPersonality.Student => -0.1f, StaffPersonality.PartyAnimal => -0.05f, _ => -0.15f,
                };
                if (d.PrefersOff(_todayWeekday)) yes -= 0.25f;
                if (Random.value < yes)
                {
                    ServerText(d.Id, d.Name.ToString(), TextKind.Cover, StaffTextLines.CoverYes[Random.Range(0, StaffTextLines.CoverYes.Length)]);
                    d.Morale = (byte)Mathf.Max(0, d.Morale - (d.PrefersOff(_todayWeekday) ? 8 : 3));
                    d.WeekShifts++;
                    if (d.Xp < ushort.MaxValue) d.Xp++;
                    _hired[i] = d;
                    _workedToday.Add(d);
                    _lateArrivals.Add((d, i, Time.time + Random.Range(40f, 100f)));
                    return;
                }
                ServerText(d.Id, d.Name.ToString(), TextKind.Cover, StaffTextLines.CoverNo[Random.Range(0, StaffTextLines.CoverNo.Length)]);
            }
        }

        /// <summary>SERVER: now and then someone texts asking for one of their shifts in the next few days off.</summary>
        private void ServerMaybeAskForDaysOff(int today)
        {
            for (int i = 0; i < _hired.Count; i++)
            {
                StaffData d = _hired[i];
                float chance = d.Kind switch { StaffPersonality.Student => 0.1f, StaffPersonality.PartyAnimal => 0.1f, StaffPersonality.Grafter => 0.02f, _ => 0.05f };
                if (Random.value >= chance) continue;
                for (int ahead = 2; ahead <= 5; ahead++)
                {
                    int weekday = StaffNames.WeekdayOf(today + ahead);
                    if (!d.WorksOn(weekday)) continue;
                    string reason = StaffTextLines.DayOffReasons[Random.Range(0, StaffTextLines.DayOffReasons.Length)];
                    ServerText(d.Id, d.Name.ToString(), TextKind.DayOff, Loc.F("Any chance I can have {0} off? {1}", StaffNames.Weekdays[weekday], reason), weekday);
                    break;
                }
            }
        }

        /// <summary>The next game day (after today) that falls on this weekday.</summary>
        private static int NextGameDayOn(int weekday)
        {
            int today = DayClock.Instance != null ? DayClock.Instance.Day : 1;
            for (int d = today + 1; d <= today + 7; d++)
                if (StaffNames.WeekdayOf(d) == weekday) return d;
            return today + 7;
        }

        /// <summary>New faces on the noticeboard each day (deterministic per day).</summary>
        public void ServerRollApplicants(int day)
        {
            if (!IsServer) return;
            _applicants.Clear();
            var rng = new System.Random(day * 7919 + 17);
            for (int i = 0; i < ApplicantsPerDay; i++)
            {
                var a = StaffNames.RandomApplicant(rng, _nextId++);
                // Only jobs you can hire for yet (the first week opens them up a few at a time).
                if (!Progression.Has(a.JobRole))
                    a = StaffNames.RandomApplicant(rng, a.Id, (byte)(rng.Next(3) == 0 ? StaffRole.Porter : StaffRole.Bartender));
                _applicants.Add(a);
            }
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
        public Vector3 IdlePosition(int slot, int bar = -1)
        {
            var counters = new List<BarPiece>();
            foreach (var b in BarPiece.All) if (b != null && b.IsCounter && (bar < 0 || BarGroups.GroupOf(b) == bar)) counters.Add(b);
            if (counters.Count == 0 && bar >= 0) foreach (var b in BarPiece.All) if (b != null && b.IsCounter) counters.Add(b);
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
