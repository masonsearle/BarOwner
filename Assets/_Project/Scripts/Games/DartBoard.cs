using System;
using BarOwner.Bar;
using BarOwner.Building;
using BarOwner.Customers;
using BarOwner.Day;
using BarOwner.Economy;
using BarOwner.Interaction;
using BarOwner.Player;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;
using Random = UnityEngine.Random;
using BarOwner.Localization;

namespace BarOwner.Games
{
    /// <summary>One dart in the board: where it landed (board coordinates, metres from the bull) and what it scored.</summary>
    public struct DartHit : INetworkSerializable, IEquatable<DartHit>
    {
        public Vector2 Position;
        public int Score;
        public FixedString32Bytes Label; // "T20", "D16", "BULL", "Miss"

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref Score);
            serializer.SerializeValue(ref Label);
        }

        public bool Equals(DartHit other) => Position == other.Position && Score == other.Score && Label.Equals(other.Label);
        public override bool Equals(object obj) => obj is DartHit other && Equals(other);
        public override int GetHashCode() => Position.GetHashCode() ^ Score;
    }

    public enum DartsState : byte { Idle = 0, Waiting = 1, Playing = 2, Over = 3 }

    /// <summary>
    /// The dartboard (placed in build mode, one per pub): a game of 301, double out, as a minigame (M20).
    /// Start a game (E), then a mate joins, a customer takes you on (often for a fiver) or you practise; customers
    /// play each other and gather to watch. Three darts a visit; go below zero, leave 1 or finish off a non-double
    /// and it's bust (back to where the visit started). The best visit of the night goes on the chalkboard.
    /// Local cameras and aiming are in DartBoard.Minigame.cs, customers in DartBoard.Npc.cs.
    /// </summary>
    public partial class DartBoard : NetworkBehaviour, IInteractable, ILongReach
    {
        public float Reach => ILongReach.MaxReach;

        public static DartBoard Instance { get; private set; }

        private static readonly int[] Segments = { 20, 1, 18, 4, 13, 6, 10, 15, 2, 17, 3, 19, 7, 16, 8, 11, 14, 9, 12, 5 };

        // Real board dimensions (metres from the centre).
        public const float Bull = 0.00635f, OuterBull = 0.016f, TrebleIn = 0.099f, TrebleOut = 0.107f,
                           DoubleIn = 0.162f, DoubleOut = 0.170f, BoardEdge = 0.225f;
        public const int StartScore = 301;

        [SerializeField, Tooltip("Centre of the board face; forward points out of the board into the room.")] private Transform face;
        [SerializeField, Tooltip("Where you stand to throw (customers walk here).")] private Transform oche;
        [SerializeField] private GameObject[] dartVisuals;
        [SerializeField] private Text scoreText;
        [SerializeField, Tooltip("How far from the board you can be and still play (m).")] private float playRange = 5f;
        [SerializeField, Tooltip("A customer's bet when they take you on.")] private int stakePence = 500;
        [SerializeField] private float overSeconds = 7f;
        [SerializeField, Tooltip("Pause between visits (lets the cameras breathe).")] private float visitGap = 1.6f;

        private NetworkList<DartHit> _hits;
        private readonly NetworkVariable<FixedString32Bytes> _thrower = new();
        private readonly NetworkVariable<int> _best = new();
        private readonly NetworkVariable<FixedString32Bytes> _bestName = new();

        private readonly NetworkVariable<DartsState> _state = new();
        private readonly NetworkVariable<GameSeat> _a = new();
        private readonly NetworkVariable<GameSeat> _b = new();
        private readonly NetworkVariable<int> _leftA = new(StartScore);
        private readonly NetworkVariable<int> _leftB = new(StartScore);
        private readonly NetworkVariable<byte> _turn = new();
        private readonly NetworkVariable<int> _visitStart = new(StartScore);
        private readonly NetworkVariable<double> _nextVisitAt = new();
        private readonly NetworkVariable<byte> _winner = new();
        private readonly NetworkVariable<int> _stake = new();
        private readonly NetworkVariable<FixedString128Bytes> _message = new();

        // SERVER
        private float _waitingSince, _overAt;
        private bool _soughtChallenger;
        private Customer _custA, _custB;
        private int _bestDay = -1;

        public Vector3 OchePosition => oche != null ? oche.position : transform.position + transform.forward * 2.37f;
        public Vector3 FacePosition => face != null ? face.position : transform.position;
        public Vector3 FaceForward => face != null ? face.forward : transform.forward;
        public static bool Available => Instance != null && Instance.IsSpawned && PubZones.IsPublic(Instance.OchePosition + Vector3.up);

        public DartsState State => _state.Value;
        public bool IsPractice => _state.Value == DartsState.Playing && _b.Value.IsEmpty;
        public int Turn => IsPractice ? 0 : _turn.Value;
        public GameSeat SeatOf(int side) => side == 0 ? _a.Value : _b.Value;
        public int Left(int side) => side == 0 ? _leftA.Value : _leftB.Value;
        public int DartsThisVisit => _hits.Count >= 3 || _thrower.Value.ToString() != SeatOf(Turn).Name.ToString() ? 0 : _hits.Count;
        public bool BetweenVisits => Now < _nextVisitAt.Value;
        public string Message => _message.Value.ToString();
        private static double Now => NetworkManager.Singleton != null ? NetworkManager.Singleton.ServerTime.Time : Time.timeAsDouble;

        private void Awake() => _hits = new NetworkList<DartHit>();

        public override void OnNetworkSpawn()
        {
            Instance = this;
            _hits.OnListChanged += OnHitsChanged;
            _best.OnValueChanged += (_, _) => RefreshText();
            _thrower.OnValueChanged += (_, _) => RefreshText();
            _leftA.OnValueChanged += (_, _) => RefreshText();
            _leftB.OnValueChanged += (_, _) => RefreshText();
            _state.OnValueChanged += (_, _) => RefreshText();
            RefreshDarts();
            RefreshText();
        }

        public override void OnNetworkDespawn()
        {
            _hits.OnListChanged -= OnHitsChanged;
            if (Instance == this) Instance = null;
            if (Minigame.IsOwnedBy(this)) LeaveMinigame();
        }

        // ---------------------------------------------------------------- scoring

        /// <summary>Score for a dart at this board position (x = right as you look at it, y = up).</summary>
        public static (int score, string label) Score(Vector2 p)
        {
            float r = p.magnitude;
            if (r <= Bull) return (50, "BULL");
            if (r <= OuterBull) return (25, "25");
            if (r > DoubleOut) return (0, r > BoardEdge ? Loc.T("Miss") : Loc.T("Out"));

            float angle = Mathf.Atan2(p.x, p.y) * Mathf.Rad2Deg; // 0 = straight up (the 20), clockwise positive
            if (angle < 0f) angle += 360f;
            int number = Segments[Mathf.FloorToInt((angle + 9f) / 18f) % 20];

            if (r >= TrebleIn && r <= TrebleOut) return (number * 3, $"T{number}");
            if (r >= DoubleIn) return (number * 2, $"D{number}");
            return (number, number.ToString());
        }

        /// <summary>The middle of a number's bed at a given radius (board coordinates).</summary>
        public static Vector2 SegmentPoint(int number, float radius)
        {
            int index = Array.IndexOf(Segments, number);
            if (index < 0) return Vector2.zero;
            float a = index * 18f * Mathf.Deg2Rad;
            return new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * radius;
        }

        private Vector3 ViewerRight => face != null ? -face.right : Vector3.forward;

        public Vector3 BoardToWorld(Vector2 p, float out_ = 0.03f) => FacePosition + ViewerRight * p.x + Vector3.up * p.y + FaceForward * out_;

        public Vector2 WorldToBoard(Vector3 world)
        {
            Vector3 d = world - FacePosition;
            return new Vector2(Vector3.Dot(d, ViewerRight), Vector3.Dot(d, Vector3.up));
        }

        // ---------------------------------------------------------------- who's who (everyone)

        public int LocalSide
        {
            get
            {
                ulong me = NetworkManager != null ? NetworkManager.LocalClientId : ulong.MaxValue;
                if (_a.Value.IsPlayer && _a.Value.Id == me) return 0;
                if (_b.Value.IsPlayer && _b.Value.Id == me) return 1;
                return -1;
            }
        }

        public bool IsMyTurn => _state.Value == DartsState.Playing && LocalSide >= 0 && (IsPractice || LocalSide == _turn.Value) && !BetweenVisits;

        public string SideName(int side, bool forLocal = true)
        {
            var seat = SeatOf(side);
            if (seat.IsEmpty) return "nobody";
            if (forLocal && side == LocalSide) return Loc.T("You");
            return seat.Name.ToString();
        }

        // ---------------------------------------------------------------- players

        private bool InRange(Vector3 p)
        {
            Vector3 d = p - FacePosition;
            d.y = 0f;
            return d.magnitude <= playRange;
        }

        public string GetPrompt(PlayerInteractor interactor)
        {
            if (!Available || Minigame.IsOwnedBy(this)) return null;
            if (interactor.Held != null) return Loc.T("~Dartboard (put down what you're holding)");
            if (!InRange(interactor.transform.position)) return Loc.T("~Dartboard: get closer to play");
            switch (_state.Value)
            {
                case DartsState.Idle:
                case DartsState.Over:
                    return Loc.T("Start a game of darts (301, double out)");
                case DartsState.Waiting:
                    return LocalSide == 0 ? Loc.T("Throw on your own  (or wait: someone might take you on)") : Loc.F("Take on {0} at darts", SeatOf(0).Name);
                default:
                    if (IsMyTurn) return Loc.T("Step up to the oche");
                    return LocalSide >= 0 ? Loc.F("Watch {0} throw", SideName(Turn)) : Loc.T("Watch the darts");
            }
        }

        public void Interact(PlayerInteractor interactor)
        {
            if (!Available || interactor.Held != null || !InRange(interactor.transform.position)) return;
            switch (_state.Value)
            {
                case DartsState.Idle:
                case DartsState.Over: StartRpc(); break;
                case DartsState.Waiting: if (LocalSide == 0) PracticeRpc(); else JoinRpc(); break;
                default: EnterMinigame(); break;
            }
        }

        private bool SenderInRange(ulong sender) =>
            NetworkManager.ConnectedClients.TryGetValue(sender, out var client) && client.PlayerObject != null && InRange(client.PlayerObject.transform.position);

        private static GameSeat PlayerSeat(ulong clientId) => new()
        {
            Kind = GameSeat.Player, Id = clientId,
            Name = new FixedString32Bytes(clientId == NetworkManager.ServerClientId ? Loc.T("The landlord") : Loc.F("Player {0}", clientId + 1)),
        };

        private static GameSeat CustomerSeat(Customer c) => new()
        {
            Kind = GameSeat.Customer, Id = c.NetworkObjectId, Name = new FixedString32Bytes(c.DisplayName.Split(' ')[0]),
        };

        [Rpc(SendTo.Server)]
        private void StartRpc(RpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            if ((_state.Value != DartsState.Idle && _state.Value != DartsState.Over) || !SenderInRange(sender)) return;
            ServerClearSeats();
            _a.Value = PlayerSeat(sender);
            _state.Value = DartsState.Waiting;
            _waitingSince = Time.time;
            _soughtChallenger = false;
            ServerSay(Loc.F("{0} fancies a game of darts.", _a.Value.Name));
        }

        [Rpc(SendTo.Server)]
        private void JoinRpc(RpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            if (_state.Value != DartsState.Waiting || !SenderInRange(sender) || (_a.Value.IsPlayer && _a.Value.Id == sender)) return;
            _b.Value = PlayerSeat(sender);
            ServerStart(stake: _custA != null && _custA.FanciesABet);
        }

        [Rpc(SendTo.Server)]
        private void PracticeRpc(RpcParams rpcParams = default)
        {
            if (_state.Value != DartsState.Waiting || !_a.Value.IsPlayer || _a.Value.Id != rpcParams.Receive.SenderClientId) return;
            ServerStart(stake: false);
        }

        [Rpc(SendTo.Server)]
        private void ConcedeRpc(RpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            if (_state.Value != DartsState.Playing) return;
            int side = _a.Value.IsPlayer && _a.Value.Id == sender ? 0 : _b.Value.IsPlayer && _b.Value.Id == sender ? 1 : -1;
            if (side < 0) return;
            if (IsPractice) { ServerAbandon(Loc.T("Practice over.")); return; }
            ServerFinish(1 - side, Loc.F("{0} concedes. {1} wins!", SeatOf(side).Name, SeatOf(1 - side).Name));
        }

        /// <summary>A player's dart (board coordinates). Only the player whose throw it is.</summary>
        [Rpc(SendTo.Server)]
        private void ThrowRpc(Vector2 position, RpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            if (_state.Value != DartsState.Playing || BetweenVisits || !SenderInRange(sender)) return;
            var seat = SeatOf(Turn);
            if (!seat.IsPlayer || seat.Id != sender) return;
            ServerThrow(position);
        }

        // ---------------------------------------------------------------- the match (server)

        private void ServerStart(bool stake)
        {
            _state.Value = DartsState.Playing;
            _turn.Value = 0;
            _leftA.Value = _leftB.Value = StartScore;
            _visitStart.Value = StartScore;
            _winner.Value = 0;
            _hits.Clear();
            _thrower.Value = _a.Value.Name;
            _nextVisitAt.Value = Now + 1.0;
            _stake.Value = stake && !_b.Value.IsEmpty && _a.Value.IsPlayer != _b.Value.IsPlayer ? stakePence : 0;
            string vs = IsPractice ? $"{_a.Value.Name} practises" : $"{_a.Value.Name} v {_b.Value.Name}";
            ServerSay(_stake.Value > 0 ? Loc.F("{0}, a fiver on it. 301, double out. {1} to throw.", vs, _a.Value.Name) : Loc.F("{0}. 301, double out. {1} to throw.", vs, _a.Value.Name));
            (_custA ?? _custB)?.ServerGameLine(_stake.Value > 0 ? Loc.T("Fiver on it. Game on.") : Loc.T("Game on."));
        }

        /// <summary>SERVER: a dart lands at board position p for whoever's throwing.</summary>
        private void ServerThrow(Vector2 p)
        {
            int side = Turn;
            string name = SeatOf(side).Name.ToString();

            // Best-of-the-night resets each day.
            int day = DayClock.Instance != null ? DayClock.Instance.Day : 0;
            if (day != _bestDay) { _bestDay = day; _best.Value = 0; _bestName.Value = default; }

            // First dart of a visit clears the board.
            if (_hits.Count >= 3 || _thrower.Value.ToString() != name)
            {
                _hits.Clear();
                _thrower.Value = new FixedString32Bytes(name);
                _visitStart.Value = Left(side);
            }

            var (score, label) = Score(p);
            Vector2 shown = p.magnitude > 0.4f ? p.normalized * 0.4f : p; // bounced off the wall, landed near-ish
            _hits.Add(new DartHit { Position = shown, Score = score, Label = new FixedString32Bytes(label) });

            int left = Left(side) - score;
            bool isDouble = label.StartsWith("D") || label == "BULL";
            int visit = 0;
            foreach (var h in _hits) visit += h.Score;

            byte fx = 0; // 1 bust, 2 checkout, 3 one-eighty, 4 ton+
            if (left < 0 || left == 1 || (left == 0 && !isDouble))
            {
                SetLeft(side, _visitStart.Value);
                ServerSay(Loc.F("BUST! {0} stays on {1}.", name, _visitStart.Value));
                fx = 1;
                ServerEndVisit(side, visit, bust: true);
            }
            else if (left == 0)
            {
                SetLeft(side, 0);
                fx = 2;
                DartFxRpc(shown, score, new FixedString32Bytes(label), fx, (byte)side);
                if (IsPractice) ServerFinish(0, Loc.F("Checked out on {0}! {1} that visit.", label, visit));
                else ServerFinish(side, Loc.F("{0} checks out on {1}! Game shot!", name, label));
                ServerCrowd(true, Random.value < 0.6f ? Loc.T("GAME SHOT!") : Loc.T("Get in!"));
                Celebrate(side);
                return;
            }
            else
            {
                SetLeft(side, left);
                if (_hits.Count >= 3)
                {
                    fx = visit == 180 ? (byte)3 : visit >= 100 ? (byte)4 : (byte)0;
                    ServerSay(visit == 180 ? Loc.F("ONE HUNDRED AND EIGHTYYYY! {0} needs {1}.", name, left) : Loc.F("{0}: {1}. {2} left.", name, visit, left));
                    ServerEndVisit(side, visit, bust: false);
                }
                else ServerSay(Loc.F("{0}: {1}. {2} left{3}.", name, label, left, (left <= 40 && left % 2 == 0 ? Loc.F(" (D{0} to finish)", left / 2) : left == 50 ? Loc.T(" (bull to finish)") : "")));
            }
            DartFxRpc(shown, score, new FixedString32Bytes(label), fx, (byte)side);
            if (fx == 3 || fx == 4) Celebrate(side);
            if (fx == 3) { ServerCrowd(true, Loc.T("ONE HUNDRED AND EIGHTY!")); DayClock.Instance?.ServerMoment(Moment.OneEighty, transform.position); DayClock.Instance?.ServerAnnounce(Loc.F("ONE HUNDRED AND EIGHTYYYY! ({0})", name), 4f); }
            else if (fx == 4 && Random.value < 0.6f) ServerCrowd(true, Random.value < 0.5f ? Loc.T("Ton!") : Loc.T("Lovely darts!"));
            else if (fx == 1 && Random.value < 0.5f) ServerCrowd(false, Loc.T("Bust! Unlucky."));
        }

        /// <summary>SERVER: a customer thrower gives it a fist pump (players do their own celebrating).</summary>
        private void Celebrate(int side)
        {
            var thrower = side == 0 ? _custA : _custB;
            if (thrower != null && thrower.IsSpawned) thrower.ServerDartsCelebrate();
        }

        private void SetLeft(int side, int value)
        {
            if (side == 0) _leftA.Value = value; else _leftB.Value = value;
        }

        private void ServerEndVisit(int side, int visit, bool bust)
        {
            if (!bust && visit > _best.Value) { _best.Value = visit; _bestName.Value = _thrower.Value; }
            if (!IsPractice) _turn.Value = (byte)(1 - side);
            _nextVisitAt.Value = Now + visitGap;
        }

        private void ServerFinish(int winnerSide, string text)
        {
            _state.Value = DartsState.Over;
            _winner.Value = (byte)(winnerSide + 1);
            _overAt = Time.time + overSeconds;
            ServerSay(text);
            if (_stake.Value > 0)
            {
                int pence = SeatOf(winnerSide).IsPlayer ? _stake.Value : -_stake.Value;
                if (pence > 0) BarTill.Instance?.ServerDeposit(pence, FacePosition);
                else BarTill.Instance?.ServerSpend(-pence, FacePosition);
                PubLedger.Instance?.ServerRecordGaming(pence);
            }
            var winC = winnerSide == 0 ? _custA : _custB;
            var loseC = winnerSide == 0 ? _custB : _custA;
            winC?.ServerGameResult(won: true, againstPlayer: SeatOf(1 - winnerSide).IsPlayer);
            loseC?.ServerGameResult(won: false, againstPlayer: SeatOf(winnerSide).IsPlayer);
        }

        private void ServerAbandon(string text)
        {
            if (text.Length > 0) ServerSay(text);
            ServerClearSeats();
            _state.Value = DartsState.Idle;
        }

        private void ServerClearSeats()
        {
            _a.Value = default;
            _b.Value = default;
            _custA = _custB = null;
            _stake.Value = 0;
            _winner.Value = 0;
            _leftA.Value = _leftB.Value = StartScore;
        }

        private void ServerSay(string text)
        {
            if (text.Length > 120) text = text.Substring(0, 117) + "...";
            _message.Value = new FixedString128Bytes(text);
        }

        private void Update()
        {
            MinigameUpdate();
            if (!IsServer || !IsSpawned) return;
            var clock = DayClock.Instance;
            bool closing = clock != null && clock.Phase == PubPhase.ClosingUp;
            switch (_state.Value)
            {
                case DartsState.Waiting:
                    if (closing && !_a.Value.IsPlayer) { ServerAbandon(Loc.T("Time at the bar! No more darts.")); break; }
                    if (_a.Value.IsCustomer && (_custA == null || !_custA.IsSpawned || Time.time - _waitingSince > 40f)) { ServerAbandon(""); break; }
                    if (_a.Value.IsPlayer && !_soughtChallenger && Time.time - _waitingSince > 5f) { _soughtChallenger = true; ServerFindChallenger(); }
                    break;
                case DartsState.Playing:
                    if (closing && (_custA != null || _custB != null)) { ServerAbandon(Loc.T("Time at the bar! Game abandoned.")); break; }
                    for (int side = 0; side < 2; side++)
                    {
                        var seat = SeatOf(side);
                        var c = side == 0 ? _custA : _custB;
                        bool gone = seat.IsCustomer ? c == null || !c.IsSpawned || c.State == CustomerState.Leaving
                                  : seat.IsPlayer && !NetworkManager.ConnectedClients.ContainsKey(seat.Id);
                        if (!gone) continue;
                        if (IsPractice || SeatOf(1 - side).IsEmpty) ServerAbandon(Loc.T("Game abandoned."));
                        else ServerFinish(1 - side, Loc.F("{0}'s walked off. {1} wins.", seat.Name, SeatOf(1 - side).Name));
                        break;
                    }
                    break;
                case DartsState.Over:
                    if (Time.time >= _overAt) { ServerClearSeats(); _state.Value = DartsState.Idle; }
                    break;
            }
        }

        // ---------------------------------------------------------------- board visuals (everyone)

        private void OnHitsChanged(NetworkListEvent<DartHit> change)
        {
            RefreshDarts();
            RefreshText();
        }

        private void RefreshDarts()
        {
            if (dartVisuals == null) return;
            for (int i = 0; i < dartVisuals.Length; i++)
            {
                if (dartVisuals[i] == null) continue;
                // The newest dart stays hidden while it's still flying on this machine.
                bool show = _hits != null && i < _hits.Count && !(i == _hits.Count - 1 && Time.time < _flightEnd);
                dartVisuals[i].SetActive(show);
                if (!show) continue;
                dartVisuals[i].transform.position = BoardToWorld(_hits[i].Position);
                if (face != null) dartVisuals[i].transform.rotation = Quaternion.LookRotation(face.forward);
            }
        }

        private void RefreshText()
        {
            if (scoreText == null || _hits == null) return;
            string darts = "";
            int total = 0;
            foreach (var h in _hits)
            {
                darts += (darts.Length > 0 ? "  " : "") + h.Label;
                total += h.Score;
            }
            string match = _state.Value == DartsState.Playing || _state.Value == DartsState.Over
                ? (IsPractice || _b.Value.IsEmpty ? $"<b>{SideName(0, false)}</b>  {Left(0)}\n" : $"<b>{SideName(0, false)}</b> {Left(0)}   ·   <b>{SideName(1, false)}</b> {Left(1)}\n")
                : Loc.T("301 · DOUBLE OUT\n");
            string turn = _hits.Count == 0 ? (_state.Value == DartsState.Playing ? Loc.T("Game on!") : Loc.T("E to start a game")) : $"{_thrower.Value}: {darts}  =  <b>{total}</b>";
            string best = _best.Value > 0 ? Loc.F("\n<size=26>Best visit tonight: {0} ({1})</size>", _best.Value, _bestName.Value) : "";
            scoreText.text = match + turn + best;
        }
    }
}
