using BarOwner.Bar;
using BarOwner.Customers;
using BarOwner.Player;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Events
{
    /// <summary>
    /// Sports night: the big match on the telly. Kick-off at 7.45, half-time, full time around 9.45 (game time; one
    /// match minute is a game minute or so). Fans gather round the screen; goals get a roar or a groan depending
    /// on which side they're on, the regulars run a £1 sweepstake on the first scorer (into the till), and how
    /// the night ends depends on whether the home side won. E at the telly turns it up (once a match).
    /// </summary>
    public class SportsNight : TonightShow
    {
        private enum Phase : byte { Waiting, FirstHalf, HalfTime, SecondHalf, FullTime }

        [SerializeField] private float kickOffHour = 19.75f;
        [SerializeField, Tooltip("Game hours per half.")] private float halfLength = 0.75f;
        [SerializeField] private float halfTimeLength = 0.25f;
        [SerializeField, Tooltip("Chance of a goal per match minute (each side).")] private float goalChance = 0.018f;

        private static readonly string[] Teams =
        {
            "Rovers", "United", "Athletic", "Town", "City", "Wanderers", "Albion", "County", "Rangers", "Villa",
        };
        private static readonly string[] Places =
        {
            "Mudford", "Grimbleton", Loc.T("Upper Snoring"), "Kettlebridge", "Sheepwash", Loc.T("Old Thornley"), "Bramsby", "Dunmore",
        };

        private readonly NetworkVariable<Phase> _phase = new();
        private readonly NetworkVariable<FixedString64Bytes> _home = new(), _away = new();
        private readonly NetworkVariable<byte> _homeGoals = new(), _awayGoals = new();
        private readonly NetworkVariable<byte> _minute = new();
        private readonly NetworkVariable<FixedString64Bytes> _event = new();
        private readonly NetworkVariable<bool> _turnedUp = new();

        protected override ThemeNight Theme => ThemeNight.Sports;

        // SERVER
        private int _lastMinute;
        private bool _sweepstakeDone;
        private float _nextChantAt;

        private bool InPlay => _phase.Value == Phase.FirstHalf || _phase.Value == Phase.SecondHalf;
        public override bool ServerCrowdWanted => IsTonight && _phase.Value != Phase.Waiting && _phase.Value != Phase.FullTime;
        public override bool CrowdDances => false;
        public override float Keenness(CustomerType type) => type switch
        {
            CustomerType.SportsFan => 0.9f, CustomerType.Lad => 0.7f, CustomerType.Local => 0.5f,
            CustomerType.OfficeWorker => 0.3f, _ => 0.15f,
        };

        private string Score => $"{_home.Value} {_homeGoals.Value} - {_awayGoals.Value} {_away.Value}";

        public override string BoardText => !IsTonight ? null : _phase.Value switch
        {
            Phase.Waiting => Loc.F("<b>LIVE: THE BIG MATCH</b>\n<size=24>{0} v {1}</size>\n<size=20>Kick-off {2}</size>", _home.Value, _away.Value, Clock(kickOffHour)),
            Phase.HalfTime => Loc.F("<b>HALF TIME</b>\n<size=26>{0}</size>", Score),
            Phase.FullTime => Loc.F("<b>FULL TIME</b>\n<size=26>{0}</size>", Score),
            _ => $"<b>{Score}</b>\n<size=22>{_minute.Value}'  {_event.Value}</size>",
        };

        private static string Clock(float hour)
        {
            int h = Mathf.FloorToInt(hour), m = Mathf.RoundToInt((hour - h) * 60f);
            return Loc.F("{0}{1}pm", (h > 12 ? h - 12 : h), (m > 0 ? $".{m:00}" : ""));
        }

        // ---------------------------------------------------------------- the telly

        public override string GetStagePrompt(PlayerInteractor interactor)
        {
            if (!IsTonight || !Serving) return null;
            if (InPlay && !_turnedUp.Value) return Loc.T("Turn the match up");
            return Loc.F("~{0}", (_phase.Value == Phase.Waiting ? $"{_home.Value} v {_away.Value}, {Clock(kickOffHour)}" : Score));
        }

        public override void StageInteract(PlayerInteractor interactor)
        {
            if (IsTonight && InPlay && !_turnedUp.Value) TurnUpRpc();
        }

        [Rpc(SendTo.Server)]
        private void TurnUpRpc()
        {
            if (_turnedUp.Value || !InPlay) return;
            _turnedUp.Value = true;
            ServerCrowd(true, Loc.T("Turn it UP!"), 9f);
            ServerCrowdMood(0.02f, Loc.T("the match turned up"), 10f);
        }

        // ---------------------------------------------------------------- the match (server)

        private void Update()
        {
            if (!IsServer || !IsSpawned) return;
            if (!IsTonight)
            {
                if (_phase.Value != Phase.Waiting || _home.Value.Length > 0) ServerReset();
                return;
            }
            if (_home.Value.Length == 0) ServerPickTeams();

            float hour = Hour;
            float t = hour - kickOffHour;
            Phase want = !Serving && _phase.Value == Phase.Waiting ? Phase.Waiting
                : t < 0f ? Phase.Waiting
                : t < halfLength ? Phase.FirstHalf
                : t < halfLength + halfTimeLength ? Phase.HalfTime
                : t < halfLength * 2f + halfTimeLength ? Phase.SecondHalf
                : Phase.FullTime;
            if (!Serving && _phase.Value != Phase.Waiting) want = Phase.FullTime;
            if (want < _phase.Value) want = _phase.Value; // never go backwards
            if (want != _phase.Value) ServerEnter(want);

            if (!InPlay) return;
            float into = _phase.Value == Phase.FirstHalf ? t : t - halfLength - halfTimeLength;
            int minute = Mathf.Clamp((_phase.Value == Phase.FirstHalf ? 0 : 45) + Mathf.FloorToInt(into / halfLength * 45f) + 1, 1, 90);
            _minute.Value = (byte)minute;
            while (_lastMinute < minute)
            {
                _lastMinute++;
                ServerMinute(_lastMinute);
            }
            if (Time.time >= _nextChantAt)
            {
                _nextChantAt = Time.time + Random.Range(20f, 35f);
                if (Random.value < 0.5f) ServerCrowd(true, Random.value < 0.5f ? Loc.T("Come on!") : Loc.T("Get IN there!"), 9f);
            }
        }

        private void ServerPickTeams()
        {
            int day = Day.DayClock.Instance != null ? Day.DayClock.Instance.Day : 0;
            var rng = new System.Random(day * 131 + 17);
            string home = $"{Places[rng.Next(Places.Length)]} {Teams[rng.Next(Teams.Length)]}";
            string away;
            do away = $"{Places[rng.Next(Places.Length)]} {Teams[rng.Next(Teams.Length)]}"; while (away.Split(' ')[0] == home.Split(' ')[0]);
            _home.Value = new FixedString64Bytes(home);
            _away.Value = new FixedString64Bytes(away);
        }

        private void ServerReset()
        {
            _phase.Value = Phase.Waiting;
            _home.Value = default;
            _away.Value = default;
            _homeGoals.Value = 0;
            _awayGoals.Value = 0;
            _minute.Value = 0;
            _event.Value = default;
            _turnedUp.Value = false;
            _lastMinute = 0;
            _sweepstakeDone = false;
        }

        private void ServerEnter(Phase phase)
        {
            _phase.Value = phase;
            switch (phase)
            {
                case Phase.FirstHalf:
                    _event.Value = new FixedString64Bytes("Kick-off!");
                    Day.DayClock.Instance?.ServerAnnounce(Loc.F("KICK-OFF: {0} v {1}!", _home.Value, _away.Value), 3f);
                    ServerSweepstake();
                    ServerCrowd(true, Loc.T("COME ON!"), 9f);
                    break;
                case Phase.HalfTime:
                    Day.DayClock.Instance?.ServerAnnounce(Loc.F("Half time: {0}. Rush to the bar!", Score), 3f);
                    break;
                case Phase.SecondHalf:
                    _event.Value = new FixedString64Bytes(Loc.T("Second half under way"));
                    break;
                case Phase.FullTime:
                    ServerFullTime();
                    break;
            }
        }

        /// <summary>The regulars put £1 each on a first goalscorer; the pub keeps the kitty.</summary>
        private void ServerSweepstake()
        {
            if (_sweepstakeDone) return;
            _sweepstakeDone = true;
            int fans = 0;
            foreach (var c in Customer.All)
                if (c != null && c.IsSpawned && c.State == CustomerState.Drinking && (c.Type == CustomerType.SportsFan || c.Type == CustomerType.Lad || c.Type == CustomerType.Local)) fans++;
            if (fans == 0) return;
            int pence = fans * 100;
            Economy.BarTill.Instance?.ServerDeposit(pence, Schedule.StagePosition + Vector3.up * 2f);
            Economy.PubLedger.Instance?.ServerRecordGaming(pence);
            Day.DayClock.Instance?.ServerAnnounce(Loc.F("Sweepstake: {0} in at £1. {1} to the kitty!", fans, Money.Format(pence)), 3f);
        }

        private void ServerMinute(int minute)
        {
            // The home side are a touch better (it's their pub).
            if (Random.value < goalChance * 1.15f) ServerGoal(home: true, minute);
            else if (Random.value < goalChance) ServerGoal(home: false, minute);
            else if (Random.value < 0.02f) { _event.Value = new FixedString64Bytes(Loc.T("So close! Off the post!")); ServerCrowd(false, "OHHHH!", 9f); }
            else if (Random.value < 0.012f) { _event.Value = new FixedString64Bytes(Loc.T("Yellow card!")); ServerCrowd(false, Loc.T("Ref! Are you blind?!"), 9f); }
        }

        private void ServerGoal(bool home, int minute)
        {
            if (home) _homeGoals.Value++;
            else _awayGoals.Value++;
            string team = (home ? _home.Value : _away.Value).ToString();
            _event.Value = new FixedString64Bytes(Loc.F("GOAL! {0} ({1}')", team, minute));
            Day.DayClock.Instance?.ServerAnnounce(Loc.F("GOAL! {0}", Score), 3f);
            // The pub's behind the home side.
            ServerCrowd(home, home ? Loc.T("GOOOAAAL!") : Loc.T("Oh, NO!"), 10f);
            if (home) Day.DayClock.Instance?.ServerMoment(Day.Moment.Goal, transform.position);
            ServerCrowdMood(home ? 0.04f : -0.02f, home ? Loc.T("a home goal") : Loc.T("an away goal"), 10f);
        }

        private void ServerFullTime()
        {
            int h = _homeGoals.Value, a = _awayGoals.Value;
            _event.Value = new FixedString64Bytes(Loc.T("Full time"));
            string verdict = h > a ? Loc.T("Get in! A home win!") : h < a ? Loc.T("Gutted. An away win.") : Loc.T("Honours even.");
            Day.DayClock.Instance?.ServerAnnounce(Loc.F("FULL TIME: {0}. {1}", Score, verdict), 4f);
            ServerCrowd(h >= a, h > a ? Loc.T("CHAMPIONS!") : h < a ? Loc.T("Rubbish...") : Loc.T("Could've been worse."), 10f);
            // A win keeps them drinking; a loss takes the edge off (but they still had a night out).
            ServerCrowdMood(h > a ? 0.08f : h < a ? -0.03f : 0.02f, h > a ? Loc.T("a home win") : h < a ? Loc.T("losing the match") : Loc.T("a draw"), 12f);
        }
    }
}
