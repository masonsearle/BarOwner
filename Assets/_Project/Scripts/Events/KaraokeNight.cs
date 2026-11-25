using System.Collections.Generic;
using BarOwner.Bar;
using BarOwner.Customers;
using BarOwner.Games;
using BarOwner.Player;
using BarOwner.UI;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using BarOwner.Localization;

namespace BarOwner.Events
{
    /// <summary>
    /// Karaoke: from early evening, one song after another at the mic stand. Customers get up and have a go
    /// (the drunker, the braver, not the better) while the crowd gathers, dances, cheers or winces. Put your own
    /// name down (E at the mic) and when it's your turn it's a rhythm minigame: notes fall down four lanes
    /// (D F J K); hit them on the beat. The crowd reacts as you go, and a good turn gets a whip-round for the till.
    /// </summary>
    public class KaraokeNight : TonightShow
    {
        private enum Phase : byte { Idle, WalkingUp, Countdown, Singing, Applause }

        [SerializeField] private float fromHour = 18.5f;
        [SerializeField] private float songSeconds = 32f;
        [SerializeField] private Vector2 gapSeconds = new(10f, 22f);

        private const ulong Nobody = ulong.MaxValue;

        // Made-up songs (title, beats per minute).
        private static readonly (string title, float bpm)[] Songs =
        {
            (Loc.T("Last Bus Home"), 104f), (Loc.T("Neon Heartbreak"), 118f), (Loc.T("Pint of You"), 96f), (Loc.T("Saturday Shoes"), 124f),
            (Loc.T("Kebab Shop Lights"), 110f), (Loc.T("Rain on the Ring Road"), 100f), (Loc.T("Dancing on the Bar"), 128f),
            (Loc.T("You Left Your Coat"), 92f), (Loc.T("Chip Shop Romance"), 116f), (Loc.T("One More, Then Home"), 108f),
        };

        private readonly NetworkVariable<Phase> _phase = new();
        private readonly NetworkVariable<GameSeat> _singer = new();
        private readonly NetworkVariable<byte> _song = new();
        private readonly NetworkVariable<double> _songStart = new();
        private readonly NetworkVariable<float> _quality = new(0.5f);
        private readonly NetworkVariable<ulong> _queued = new(Nobody);

        protected override ThemeNight Theme => ThemeNight.Karaoke;

        // SERVER
        private Customer _npc;
        private float _nextSongAt, _phaseUntil, _nextReactAt;
        private bool _playerReported;

        public override bool ServerCrowdWanted => IsTonight && _phase.Value != Phase.Idle;
        public override bool CrowdDances => _phase.Value == Phase.Singing;
        public override float Keenness(CustomerType type) => type is CustomerType.Lad or CustomerType.Student ? 0.6f : type == CustomerType.Pensioner ? 0.15f : 0.4f;

        private ulong LocalId => NetworkManager != null ? NetworkManager.LocalClientId : Nobody;
        private bool LocalIsSinger => _singer.Value.IsPlayer && _singer.Value.Id == LocalId;
        private float SongTime => (float)(Now - _songStart.Value);
        private (string title, float bpm) Song => Songs[_song.Value % Songs.Length];

        // ---------------------------------------------------------------- the mic

        public override string GetStagePrompt(PlayerInteractor interactor)
        {
            if (!IsTonight || !Serving || Minigame.IsOwnedBy(this)) return null;
            if (Hour < fromHour) return Loc.F("~Karaoke starts at {0}.30", Mathf.FloorToInt(fromHour));
            if (LocalIsSinger) return Loc.T("Sing!");
            if (_queued.Value == LocalId) return Loc.T("~You're up next");
            if (_queued.Value == Nobody) return Loc.T("Put your name down to sing next");
            return _phase.Value == Phase.Singing ? Loc.T("Watch the singer") : Loc.T("~Someone's already down to sing next");
        }

        public override void StageInteract(PlayerInteractor interactor)
        {
            if (!IsTonight || !Serving || Hour < fromHour) return;
            if (LocalIsSinger || _phase.Value == Phase.Singing) { EnterMinigame(); return; }
            if (_queued.Value == Nobody) QueueRpc();
        }

        [Rpc(SendTo.Server)]
        private void QueueRpc(RpcParams rpcParams = default)
        {
            if (_queued.Value != Nobody) return;
            _queued.Value = rpcParams.Receive.SenderClientId;
            DayClock()?.ServerAnnounce(Loc.T("Next up on the karaoke: the landlord's lot!"), 2.5f);
            if (_phase.Value == Phase.Idle) _nextSongAt = Mathf.Min(_nextSongAt, Time.time + 3f);
        }

        [Rpc(SendTo.Server)]
        private void ProgressRpc(float accuracy, bool done, RpcParams rpcParams = default)
        {
            if (!_singer.Value.IsPlayer || _singer.Value.Id != rpcParams.Receive.SenderClientId) return;
            _quality.Value = Mathf.Clamp01(accuracy);
            if (done && !_playerReported) { _playerReported = true; ServerFinishSong(); }
        }

        private static Day.DayClock DayClock() => Day.DayClock.Instance;

        // ---------------------------------------------------------------- running it (server)

        private void Update()
        {
            MinigameUpdate();
            if (!IsServer || !IsSpawned) return;
            if (!IsTonight || !Serving || Hour < fromHour)
            {
                if (_phase.Value != Phase.Idle) ServerEndSong(silent: true);
                return;
            }
            switch (_phase.Value)
            {
                case Phase.Idle:
                    if (Time.time >= _nextSongAt) ServerNextSinger();
                    break;
                case Phase.WalkingUp:
                    if (_npc == null || !_npc.IsSpawned || !_npc.IsPerforming) { ServerEndSong(silent: true); break; }
                    if (_npc.AtMic) ServerStartSong();
                    else if (Time.time > _phaseUntil) { _npc.ServerStopPerform(); ServerEndSong(silent: true); }
                    break;
                case Phase.Countdown:
                    if (Now >= _songStart.Value) _phase.Value = Phase.Singing;
                    break;
                case Phase.Singing:
                    if (_npc != null) _npc.ServerSing(true);
                    if (Time.time >= _nextReactAt)
                    {
                        _nextReactAt = Time.time + Random.Range(6f, 9f);
                        float q = _quality.Value;
                        if (q > 0.65f) ServerCrowd(true, Random.value < 0.5f ? Loc.T("Go on!") : Loc.T("What a voice!"));
                        else if (q < 0.35f) ServerCrowd(false, Random.value < 0.5f ? Loc.T("My ears!") : Loc.T("Somebody stop them!"));
                        else if (Random.value < 0.4f) ServerCrowd(true, "Wa-hey!");
                    }
                    if (_singer.Value.IsPlayer && !NetworkManager.ConnectedClients.ContainsKey(_singer.Value.Id)) { ServerEndSong(silent: true); break; }
                    // Players report when they're done; a backstop if they don't.
                    if (SongTime > songSeconds + (_singer.Value.IsPlayer ? 4f : 0f)) ServerFinishSong();
                    break;
                case Phase.Applause:
                    if (Time.time >= _phaseUntil) ServerEndSong(silent: true);
                    break;
            }
        }

        private void ServerNextSinger()
        {
            _song.Value = (byte)Random.Range(0, Songs.Length);
            _quality.Value = 0.5f;
            _playerReported = false;
            if (_queued.Value != Nobody && NetworkManager.ConnectedClients.ContainsKey(_queued.Value))
            {
                ulong id = _queued.Value;
                _queued.Value = Nobody;
                _singer.Value = new GameSeat { Kind = GameSeat.Player, Id = id, Name = new FixedString32Bytes(id == NetworkManager.ServerClientId ? Loc.T("The landlord") : Loc.F("Player {0}", id + 1)) };
                _npc = null;
                ServerStartSong();
                return;
            }
            _queued.Value = Nobody;

            // Who's brave enough? The drunk, the lads, the students.
            Customer best = null;
            float bestScore = 0f;
            foreach (var c in Customer.All)
            {
                if (c == null || !c.IsSpawned || !c.CanPerform) continue;
                float brave = c.Drunkenness + (c.Type is CustomerType.Lad or CustomerType.Student ? 0.3f : c.Type == CustomerType.Local ? 0.15f : 0f) + Random.value * 0.4f;
                if (brave > bestScore) { bestScore = brave; best = c; }
            }
            if (best == null || bestScore < 0.35f) { _nextSongAt = Time.time + 8f; return; }
            _npc = best;
            _singer.Value = new GameSeat { Kind = GameSeat.Customer, Id = best.NetworkObjectId, Name = new FixedString32Bytes(best.DisplayName.Split(' ')[0]) };
            var schedule = Schedule;
            // Sing faces the room *through* the stand: stand 0.45 m behind the mic (stage side). If that's
            // inside a wall, the front will do.
            Vector3 spot = schedule.StagePosition - schedule.AudienceDirection * 0.45f;
            if (!UnityEngine.AI.NavMesh.SamplePosition(spot, out var onFloor, 0.25f, UnityEngine.AI.NavMesh.AllAreas))
                spot = schedule.StagePosition + schedule.AudienceDirection * 0.45f;
            else spot = onFloor.position;
            best.ServerStartPerform(spot, schedule.AudienceDirection, songSeconds + 12f); // + the count-in and applause
            _phase.Value = Phase.WalkingUp;
            _phaseUntil = Time.time + 15f;
            // How it'll go: some talent, a lot of Dutch courage.
            float talent = Mathf.Abs(best.NetworkObjectId.GetHashCode() % 100) / 100f;
            _quality.Value = Mathf.Clamp01(talent * 0.7f + 0.15f - best.Drunkenness * 0.25f + Random.Range(-0.1f, 0.1f));
        }

        private void ServerStartSong()
        {
            _songStart.Value = Now + 3.0; // three-second count-in
            _phase.Value = Phase.Countdown;
            _nextReactAt = Time.time + 8f;
            DayClock()?.ServerAnnounce(Loc.F("Now singing: {0} with \"{1}\"", _singer.Value.Name, Song.title), 3f);
        }

        private void ServerFinishSong()
        {
            if (_phase.Value != Phase.Singing && _phase.Value != Phase.Countdown) return;
            float q = _quality.Value;
            _phase.Value = Phase.Applause;
            _phaseUntil = Time.time + 4f;
            if (_npc != null) { _npc.ServerSing(false); _npc.ServerAdjustMood(0.1f, Loc.T("sang karaoke")); }
            if (q > 0.6f) ServerCrowd(true, "ENCORE!");
            else if (q < 0.3f) ServerCrowd(false, Loc.T("Never again. Brilliant."));
            else ServerCrowd(true, Loc.T("Not bad!"));
            // Bad karaoke is still a laugh; good karaoke is a great night.
            ServerCrowdMood(q > 0.6f ? 0.06f : q > 0.3f ? 0.03f : 0.01f, q > 0.6f ? Loc.T("brilliant karaoke") : Loc.T("a laugh at the karaoke"));

            if (_singer.Value.IsPlayer)
            {
                // A whip-round for the landlord: more people, better singing, more money.
                int watchers = 0;
                foreach (var c in Customer.All) if (c != null && c.IsSpawned && Vector3.Distance(c.transform.position, Schedule.StagePosition) < 9f) watchers++;
                int pence = Mathf.RoundToInt(watchers * 40f * q / 10f) * 10;
                if (pence > 0)
                {
                    Economy.BarTill.Instance?.ServerDeposit(pence, Schedule.StagePosition + Vector3.up * 2f);
                    Economy.PubLedger.Instance?.ServerRecordGaming(pence);
                    DayClock()?.ServerAnnounce(Loc.F("{0}% on the karaoke! Whip-round: {1}", Mathf.RoundToInt(q * 100f), Money.Format(pence)), 3.5f);
                }
            }
        }

        private void ServerEndSong(bool silent)
        {
            if (_npc != null) { _npc.ServerSing(false); _npc.ServerStopPerform(); }
            _npc = null;
            _singer.Value = default;
            _phase.Value = Phase.Idle;
            _nextSongAt = Time.time + Random.Range(gapSeconds.x, gapSeconds.y);
        }

        public override string BoardText => !IsTonight ? null : _phase.Value switch
        {
            Phase.Idle => Hour >= fromHour ? Loc.T("<b>KARAOKE</b>\n<size=24>Put your name down at the mic!</size>") : null,
            Phase.WalkingUp => Loc.F("<b>KARAOKE</b>\n<size=24>Up next: {0}</size>", _singer.Value.Name),
            Phase.Countdown => $"<b>\"{Song.title}\"</b>\n<size=26>{_singer.Value.Name} · {Mathf.CeilToInt((float)(_songStart.Value - Now))}...</size>",
            Phase.Singing => $"<b>\"{Song.title}\"</b>\n<size=24>{_singer.Value.Name} {Stars(_quality.Value)}</size>",
            _ => Loc.F("<b>Big hand for {0}!</b>\n<size=24>{1}</size>", _singer.Value.Name, Stars(_quality.Value)),
        };

        private static string Stars(float q)
        {
            int n = Mathf.Clamp(Mathf.RoundToInt(q * 5f), 0, 5);
            return new string('*', n) + new string('-', 5 - n);
        }

        // ---------------------------------------------------------------- the rhythm minigame (the singer's machine)

        private static readonly Key[] LaneKeys = { Key.D, Key.F, Key.J, Key.K };
        private readonly List<(float time, int lane)> _chart = new();
        private readonly List<bool> _done = new();
        private int _chartSong = -1;
        private double _chartStart;
        private int _hits, _judged;
        private float _score;
        private float _nextReport;

        private void BuildChart()
        {
            _chart.Clear();
            _done.Clear();
            var song = Song;
            var rng = new System.Random(_song.Value * 7919 + (int)(_songStart.Value * 10) % 1000);
            float beat = 60f / song.bpm;
            int lane = rng.Next(4);
            for (float t = beat * 2f; t < songSeconds - 0.5f; t += beat)
            {
                if (rng.NextDouble() < 0.18) continue;                 // a rest
                lane = rng.NextDouble() < 0.6 ? (lane + rng.Next(1, 3)) % 4 : rng.Next(4);
                _chart.Add((t, lane));
                if (rng.NextDouble() < 0.22) _chart.Add((t + beat * 0.5f, (lane + 2) % 4)); // an off-beat
            }
            for (int i = 0; i < _chart.Count; i++) _done.Add(false);
            _chartSong = _song.Value;
            _chartStart = _songStart.Value;
            _hits = _judged = 0;
            _score = 0f;
        }

        private void EnterMinigame()
        {
            if (Minigame.IsOwnedBy(this) || !Minigame.Enter(this)) return;
            if (MinigameHud.Instance != null) MinigameHud.Instance.Show(true);
        }

        private void LeaveMinigame()
        {
            Minigame.Exit(this);
            if (MinigameHud.Instance != null) MinigameHud.Instance.Show(false);
            if (KaraokeLanes.Instance != null) KaraokeLanes.Instance.Show(false);
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();
            if (Minigame.IsOwnedBy(this)) LeaveMinigame();
        }

        private void MinigameUpdate()
        {
            // Your turn's come up: straight to the mic.
            if (LocalIsSinger && (_phase.Value == Phase.Countdown || _phase.Value == Phase.Singing) && !Minigame.IsOwnedBy(this) && !Minigame.Active) EnterMinigame();
            if (!Minigame.IsOwnedBy(this)) return;
            if (!IsTonight || (_phase.Value == Phase.Idle && !LocalIsSinger)) { LeaveMinigame(); return; }

            var kb = Keyboard.current;
            bool input = kb != null && !GameMenus.AnyOpen;
            if (input && kb.tabKey.wasPressedThisFrame && !LocalIsSinger) { LeaveMinigame(); return; }

            var schedule = Schedule;
            Vector3 stage = schedule.StagePosition, out_ = schedule.AudienceDirection;
            var lanes = KaraokeLanes.Instance;
            var hud = MinigameHud.Instance;

            if (LocalIsSinger)
            {
                // From the mic, looking out at your public.
                MinigameCamera.Instance.Shot(stage + Vector3.up * 1.6f + out_ * 0.2f, stage + out_ * 5f + Vector3.up * 1.1f, 60f, 3f);
                if (_chartSong != _song.Value || _chartStart != _songStart.Value) BuildChart();
                float t = SongTime;
                if (lanes != null) { lanes.Show(true); lanes.Render(t, _chart, _done); }

                if (input && t > -0.3f)
                {
                    for (int l = 0; l < 4; l++)
                        if (kb[LaneKeys[l]].wasPressedThisFrame) Judge(l, t, lanes);
                }
                // Notes that slipped past.
                for (int i = 0; i < _chart.Count; i++)
                    if (!_done[i] && t - _chart[i].time > 0.15f) { _done[i] = true; _judged++; lanes?.Hit(-1, "miss", new Color(1f, 0.4f, 0.4f)); }

                float accuracy = _judged == 0 ? 0.5f : _score / _judged;
                bool finished = t > songSeconds;
                if (Time.unscaledTime >= _nextReport || finished)
                {
                    _nextReport = Time.unscaledTime + 1.5f;
                    ProgressRpc(accuracy, finished);
                }
                hud?.Set(Loc.F("<b>\"{0}\"</b>  <size=22>{1}% · {2} hits</size>", Song.title, Mathf.RoundToInt(accuracy * 100f), _hits),
                    t < 0f ? $"<size=40>{Mathf.CeilToInt(-t)}...</size>" : _phase.Value == Phase.Applause ? Loc.T("Take a bow!") : "",
                    Loc.T("Hit D F J K as the notes reach the line"), Mathf.Clamp01(t / songSeconds), "SONG");
                if (_phase.Value == Phase.Applause || finished) lanes?.Show(t < songSeconds + 3f);
            }
            else
            {
                lanes?.Show(false);
                // In the crowd: watching whoever's up.
                MinigameCamera.Instance.Shot(stage + out_ * 3.5f + Vector3.up * 1.5f + Vector3.Cross(Vector3.up, out_) * 1f, stage + Vector3.up * 1.4f, 45f, 3f);
                hud?.Set(Loc.T("<b>KARAOKE</b>"), BoardText ?? "", Loc.T("Tab: back to the pub"), -1f);
            }
        }

        private void Judge(int lane, float t, KaraokeLanes lanes)
        {
            int best = -1;
            float bestErr = 0.16f;
            for (int i = 0; i < _chart.Count; i++)
            {
                if (_done[i] || _chart[i].lane != lane) continue;
                float err = Mathf.Abs(_chart[i].time - t);
                if (err < bestErr) { bestErr = err; best = i; }
            }
            if (best < 0) { _score -= 0.1f; return; } // a wrong note
            _done[best] = true;
            _judged++;
            _hits++;
            if (bestErr < 0.06f) { _score += 1f; lanes?.Hit(lane, "PERFECT", new Color(0.5f, 1f, 0.5f)); }
            else { _score += 0.6f; lanes?.Hit(lane, "good", new Color(1f, 0.9f, 0.4f)); }
            _score = Mathf.Max(0f, _score);
        }
    }
}
