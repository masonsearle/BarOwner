using System.Collections.Generic;
using BarOwner.Bar;
using BarOwner.Customers;
using BarOwner.Day;
using BarOwner.Economy;
using BarOwner.Interaction;
using BarOwner.Player;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.Games.Pool
{
    /// <summary>
    /// A game of pub pool on the pool table (on the PoolTable furniture prefab). British rules, simplified:
    /// reds and yellows, first legal pot picks your colour, clear yours then sink the black; potting the white,
    /// hitting the wrong ball first or hitting nothing is a foul (opponent's shot, white back on the spot);
    /// the black early, or the white with the black, loses.
    ///
    /// Players and customers can play (you vs a mate, you vs a customer for a fiver, customer vs customer, or
    /// practice on your own); other customers wander over to watch and react. The server simulates the balls and
    /// referees; the local minigame (cameras, aiming, HUD) is in PoolTable.Minigame.cs.
    /// </summary>
    public partial class PoolTable : NetworkBehaviour, IInteractable
    {
        public static readonly List<PoolTable> All = new();

        [SerializeField, Tooltip("0 = white, 1-7 reds, 8-14 yellows, 15 black.")] private Transform[] balls = new Transform[PoolRules.BallCount];
        [SerializeField] private Text label;
        [SerializeField, Tooltip("What a customer puts in the slot per game.")] private int gamePence = 100;
        [SerializeField, Tooltip("A customer's bet when they take you on.")] private int stakePence = 500;
        [SerializeField] private float overSeconds = 7f;
        [SerializeField] private float useRange = 3.2f;

        private readonly NetworkVariable<PoolState> _state = new();
        private readonly NetworkVariable<GameSeat> _a = new();
        private readonly NetworkVariable<GameSeat> _b = new();
        private readonly NetworkVariable<byte> _turn = new();           // 0 = A, 1 = B
        private readonly NetworkVariable<BallGroup> _groupA = new();    // B has the other one
        private readonly NetworkVariable<bool> _moving = new();
        private readonly NetworkVariable<bool> _breakShot = new();
        private readonly NetworkVariable<byte> _winner = new();         // 0 none, 1 A, 2 B
        private readonly NetworkVariable<int> _stake = new();
        private readonly NetworkVariable<FixedString128Bytes> _message = new();

        // SERVER
        private float _waitingSince, _overAt;
        private bool _soughtChallenger;
        private Customer _custA, _custB;

        public PoolState State => _state.Value;
        public bool IsMoving => _moving.Value;
        public int Turn => _turn.Value;
        public bool IsPractice => _state.Value == PoolState.Playing && _b.Value.IsEmpty;
        public string Message => _message.Value.ToString();
        public int Stake => _stake.Value;
        public GameSeat SeatOf(int side) => side == 0 ? _a.Value : _b.Value;
        public BallGroup GroupOf(int side) => side == 0 ? _groupA.Value : PoolRules.Other(_groupA.Value);
        public Vector3 Centre => transform.TransformPoint(new Vector3(0f, PoolRules.ClothY, 0f));
        public bool InPub => Building.PubZones.IsIndoorOpen(transform.position + Vector3.up) || Building.PubZones.IsPublic(transform.position + Vector3.up);

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            SimSpawn();
            if (IsServer && _state.Value == PoolState.Idle) ServerRack();
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            if (Minigame.IsOwnedBy(this)) LeaveMinigame();
        }

        // ---------------------------------------------------------------- who's who (everyone)

        /// <summary>Which side the local player is (0 = A, 1 = B), or -1 if they're not playing.</summary>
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

        public bool IsMyTurn => _state.Value == PoolState.Playing && !_moving.Value && LocalSide >= 0 && (IsPractice || LocalSide == _turn.Value);

        public string SideName(int side, bool forLocal = true)
        {
            var seat = SeatOf(side);
            if (seat.IsEmpty) return "nobody";
            if (forLocal && side == LocalSide) return Loc.T("You");
            return seat.Name.ToString();
        }

        /// <summary>Balls of a colour still on the table.</summary>
        public int Remaining(BallGroup group)
        {
            int n = 0;
            for (int i = 1; i < PoolRules.Black; i++) if (PoolRules.GroupOf(i) == group && !IsPocketed(i)) n++;
            return n;
        }

        // ---------------------------------------------------------------- players (IInteractable)

        public string GetPrompt(PlayerInteractor interactor)
        {
            if (!IsSpawned || Minigame.IsOwnedBy(this)) return null;
            if (interactor.Held != null) return Loc.T("~Put down what you're holding to play pool");
            switch (_state.Value)
            {
                case PoolState.Idle:
                case PoolState.Over:
                    return Loc.T("Rack up a game of pool");
                case PoolState.Waiting:
                    if (LocalSide == 0) return Loc.T("Play on your own  (or wait: someone might take you on)");
                    return Loc.F("Take on {0}{1}", SeatOf(0).Name, (_a.Value.IsCustomer ? "" : Loc.T(" at pool")));
                default:
                    if (IsMyTurn) return Loc.T("Take your shot");
                    return LocalSide >= 0 ? Loc.F("Watch {0} shoot", SideName(_turn.Value)) : Loc.T("Watch the game");
            }
        }

        public void Interact(PlayerInteractor interactor)
        {
            if (interactor.Held != null) return;
            switch (_state.Value)
            {
                case PoolState.Idle:
                case PoolState.Over:
                    RackRpc();
                    break;
                case PoolState.Waiting:
                    if (LocalSide == 0) PracticeRpc(); else JoinRpc();
                    break;
                default:
                    EnterMinigame();
                    break;
            }
        }

        private bool SenderInRange(ulong sender)
        {
            if (!NetworkManager.ConnectedClients.TryGetValue(sender, out var client) || client.PlayerObject == null) return false;
            return Vector3.Distance(client.PlayerObject.transform.position, transform.position) <= useRange + 1.5f;
        }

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
        private void RackRpc(RpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            if ((_state.Value != PoolState.Idle && _state.Value != PoolState.Over) || !SenderInRange(sender)) return;
            ServerClearSeats();
            ServerRack();
            _a.Value = PlayerSeat(sender);
            _state.Value = PoolState.Waiting;
            _waitingSince = Time.time;
            _soughtChallenger = false;
            ServerSay(Loc.F("{0} racks up. Anyone fancy a game?", _a.Value.Name));
        }

        [Rpc(SendTo.Server)]
        private void JoinRpc(RpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            if (_state.Value != PoolState.Waiting || !SenderInRange(sender)) return;
            if (_a.Value.IsPlayer && _a.Value.Id == sender) return;
            if (_a.Value.IsCustomer)
            {
                // Taking on a customer who racked up: they bet you a fiver.
                _b.Value = PlayerSeat(sender);
                ServerStart(stake: _custA != null && _custA.FanciesABet);
                return;
            }
            _b.Value = PlayerSeat(sender);
            ServerStart(stake: false);
        }

        [Rpc(SendTo.Server)]
        private void PracticeRpc(RpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            if (_state.Value != PoolState.Waiting || !_a.Value.IsPlayer || _a.Value.Id != sender) return;
            ServerStart(stake: false);
        }

        [Rpc(SendTo.Server)]
        private void ConcedeRpc(RpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            if (_state.Value != PoolState.Playing) return;
            int side = _a.Value.IsPlayer && _a.Value.Id == sender ? 0 : _b.Value.IsPlayer && _b.Value.Id == sender ? 1 : -1;
            if (side < 0) return;
            if (IsPractice) { ServerAbandon(Loc.T("Practice over.")); return; }
            ServerFinish(1 - side, Loc.F("{0} concedes. {1} wins!", SeatOf(side).Name, SeatOf(1 - side).Name));
        }

        // ---------------------------------------------------------------- game flow (server)

        private void ServerStart(bool stake)
        {
            _state.Value = PoolState.Playing;
            _turn.Value = 0;
            _groupA.Value = BallGroup.Open;
            _breakShot.Value = true;
            _winner.Value = 0;
            _stake.Value = stake && (_a.Value.IsPlayer != _b.Value.IsPlayer) ? stakePence : 0;
            // Customers pay to play.
            foreach (var c in new[] { _custA, _custB })
            {
                if (c == null) continue;
                BarTill.Instance?.ServerDeposit(gamePence, transform.position + Vector3.up * 1.2f);
                PubLedger.Instance?.ServerRecordGaming(gamePence);
            }
            string vs = IsPractice ? $"{_a.Value.Name} practises" : $"{_a.Value.Name} v {_b.Value.Name}";
            ServerSay(_stake.Value > 0 ? Loc.F("{0}, a fiver on it. {1} to break.", vs, _a.Value.Name) : Loc.F("{0}. {1} to break.", vs, _a.Value.Name));
            _custA?.ServerGameLine(_stake.Value > 0 ? Loc.T("Fiver says I beat you.") : Loc.T("Let's have it."));
        }

        private void ServerFinish(int winnerSide, string text)
        {
            _state.Value = PoolState.Over;
            _winner.Value = (byte)(winnerSide + 1);
            _overAt = Time.time + overSeconds;
            ServerSay(text);

            // Money on it (only you vs a customer): the till wins or pays out.
            if (_stake.Value > 0)
            {
                var winner = SeatOf(winnerSide);
                int pence = winner.IsPlayer ? _stake.Value : -_stake.Value;
                if (pence > 0) BarTill.Instance?.ServerDeposit(pence, transform.position + Vector3.up * 1.2f);
                else BarTill.Instance?.ServerSpend(-pence, transform.position + Vector3.up * 1.2f);
                PubLedger.Instance?.ServerRecordGaming(pence);
            }

            var winC = winnerSide == 0 ? _custA : _custB;
            var loseC = winnerSide == 0 ? _custB : _custA;
            winC?.ServerGameResult(won: true, againstPlayer: SeatOf(1 - winnerSide).IsPlayer);
            loseC?.ServerGameResult(won: false, againstPlayer: SeatOf(winnerSide).IsPlayer);
            ServerCrowdReact(cheer: true, line: null);
        }

        private void ServerAbandon(string text)
        {
            ServerSay(text);
            ServerClearSeats();
            _state.Value = PoolState.Idle;
        }

        private void ServerClearSeats()
        {
            _a.Value = default;
            _b.Value = default;
            _custA = _custB = null;
            _stake.Value = 0;
            _winner.Value = 0;
        }

        private void ServerSay(string text)
        {
            if (text.Length > 120) text = text.Substring(0, 117) + "...";
            _message.Value = new FixedString128Bytes(text);
        }

        private void Update()
        {
            ClientUpdate();
            if (!IsServer || !IsSpawned) return;

            var clock = DayClock.Instance;
            bool closing = clock != null && clock.Phase == PubPhase.ClosingUp;

            switch (_state.Value)
            {
                case PoolState.Waiting:
                    if (closing && !_a.Value.IsPlayer) { ServerAbandon(Loc.T("Time at the bar! No more games.")); break; }
                    if (_a.Value.IsCustomer && (_custA == null || !_custA.IsSpawned)) { ServerAbandon(""); break; }
                    if (_a.Value.IsCustomer && Time.time - _waitingSince > 40f) { _custA?.ServerGameLine(Loc.T("Nobody? Suit yourselves.")); ServerAbandon(""); break; }
                    if (_a.Value.IsPlayer && !_soughtChallenger && Time.time - _waitingSince > 5f)
                    {
                        _soughtChallenger = true;
                        ServerFindChallenger();
                    }
                    break;

                case PoolState.Playing:
                    if (closing && (_custA != null || _custB != null)) { ServerAbandon(Loc.T("Time at the bar! Game abandoned.")); break; }
                    // Someone's walked off (gone home, been thrown out, disconnected): the other side wins.
                    for (int side = 0; side < 2; side++)
                    {
                        var seat = SeatOf(side);
                        bool gone = seat.IsCustomer ? !CustomerStillHere(side == 0 ? _custA : _custB)
                                  : seat.IsPlayer && !NetworkManager.ConnectedClients.ContainsKey(seat.Id);
                        if (!gone) continue;
                        if (IsPractice || SeatOf(1 - side).IsEmpty) ServerAbandon(Loc.T("Game abandoned."));
                        else ServerFinish(1 - side, Loc.F("{0}'s walked off. {1} wins.", seat.Name, SeatOf(1 - side).Name));
                        break;
                    }
                    break;

                case PoolState.Over:
                    if (Time.time >= _overAt) { ServerClearSeats(); _state.Value = PoolState.Idle; }
                    break;
            }
        }

        private static bool CustomerStillHere(Customer c) => c != null && c.IsSpawned && c.State != CustomerState.Leaving;

        // ---------------------------------------------------------------- visuals (everyone)

        private void ClientUpdate()
        {
            SimVisuals();
            MinigameUpdate();
            if (label == null) return;
            string text = _state.Value switch
            {
                PoolState.Idle => Loc.T("<b>POOL</b>\n<size=22>£1 a game · E to rack up</size>"),
                PoolState.Waiting => Loc.F("<b>POOL</b>\n<size=22>{0} wants a game</size>", SideName(0)),
                PoolState.Playing => IsPractice ? Loc.F("<b>POOL</b>\n<size=22>{0} practising</size>", SideName(0))
                    : Loc.F("<b>{0}</b> <size=20>({1})</size>  v  <b>{2}</b> <size=20>({3})</size>{4}", SideName(0), PoolRules.GroupName(GroupOf(0)), SideName(1), PoolRules.GroupName(GroupOf(1)), (_stake.Value > 0 ? Loc.F("\n<size=20>{0} on it</size>", Money.Format(_stake.Value)) : "")),
                _ => $"<b>{(_winner.Value > 0 ? SideName(_winner.Value - 1) : "")}{(_winner.Value > 0 ? (_winner.Value - 1 == LocalSide ? " win!" : " wins!") : "")}</b>",
            };
            if (label.text != text) label.text = text;
        }
    }
}
