using BarOwner.Games;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Customers
{
    /// <summary>
    /// Darts (M20): customers start a game of 301, play each other, take you on (often for a fiver), or wander over
    /// to watch. At the oche they line up (Darts_Aim) and throw (Darts_Throw); the board does the aiming maths.
    /// </summary>
    public partial class Customer
    {
        public const byte PoseDartsAim = 6, PoseDartsThrow = 7;

        private DartBoard _board;
        private int _dartsStep;
        private float _dartsNext;

        /// <summary>At the oche lining up a dart (the spectator camera goes over their shoulder).</summary>
        public bool IsLiningUpDart => _pose.Value == PoseDartsAim;

        public float DartsKeenness => (_type.Value switch
        {
            CustomerType.Lad => 0.45f, CustomerType.SportsFan => 0.4f, CustomerType.Student => 0.3f,
            CustomerType.Local => 0.3f, CustomerType.OfficeWorker => 0.15f, CustomerType.Pensioner => 0.15f, _ => 0.1f,
        }) * (1f - _drunk.Value * 0.2f);

        public bool CanTakeOnAtDarts => _state.Value == CustomerState.Drinking && _activity == Activity.None && _mingleTarget == null
                                        && !FoodKeepsThemHere && !IsTroublemaker && DartsKeenness > 0.1f;

        private float DartsSkill => Mathf.Clamp01(0.25f + 0.5f * (Mathf.Abs((_seed.Value / 7) % 991) / 991f)
                                                  + (_type.Value is CustomerType.Lad or CustomerType.SportsFan or CustomerType.Pensioner ? 0.12f : 0f));

        // ---------------------------------------------------------------- starting (server)

        private bool TryStartDarts()
        {
            var board = DartBoard.Instance;
            if (board == null || !DartBoard.Available) return false;
            if (Random.value < DartsKeenness * 0.7f && board.ServerJoin(this)) { BeginDarts(board); return true; }
            if (board.State == DartsState.Playing && !board.IsPractice && Random.value < 0.3f
                && Vector3.Distance(board.OchePosition, transform.position) < 15f)
            {
                _activity = Activity.WatchDarts;
                _board = board;
                _watchUntil = Time.time + Random.Range(25f, 60f);
                MoveTo(board.WatchSpot(_seed.Value + 71, out _poolFacing));
                if (Random.value < 0.3f) ReactRpc(Random.value < 0.5f ? Loc.T("Darts! Let's have a look.") : Loc.T("Go on, treble twenty..."));
                return true;
            }
            return false;
        }

        /// <summary>SERVER: the board's sent them over to take you on.</summary>
        public void ServerStartDarts(DartBoard board)
        {
            if (!IsServer || !CanTakeOnAtDarts || board == null) return;
            if (board.ServerJoin(this)) BeginDarts(board);
        }

        private void BeginDarts(DartBoard board)
        {
            _activity = Activity.DartsGame;
            _board = board;
            _dartsStep = 10;
            MoveTo(board.WatchSpot(_seed.Value, out _poolFacing));
        }

        // ---------------------------------------------------------------- playing (server)

        private void UpdateDarts()
        {
            _drinkUntil = Mathf.Max(_drinkUntil, Time.time + 1f);
            if ((_pose.Value == PoseDartsThrow || _pose.Value >= PoseCheer && _pose.Value <= PoseGroan) && Time.time > _poseUntil) _pose.Value = PoseNone;

            if (_activity == Activity.WatchDarts)
            {
                if (_board == null || !_board.IsSpawned || _board.State != DartsState.Playing || Time.time > _watchUntil) { EndActivity(goBackToSeat: true); return; }
                if (Arrived()) FaceTowards(_board.FacePosition - transform.position);
                return;
            }

            if (_board == null || !_board.IsSpawned || !_board.ServerInGame(this)) { EndActivity(goBackToSeat: true); return; }
            if (_board.State != DartsState.Playing)
            {
                if (Arrived()) FaceTowards(_board.FacePosition - transform.position);
                return;
            }

            if (_board.ServerIsTurnOf(this))
            {
                if (_dartsStep >= 10) _dartsStep = 0;
                switch (_dartsStep)
                {
                    case 0:
                        Vector3 right = Vector3.Cross(Vector3.up, _board.FaceForward).normalized;
                        MoveTo(_board.OchePosition + right * Random.Range(-0.1f, 0.1f));
                        _dartsStep = 1;
                        break;
                    case 1:
                        if (!Arrived()) break;
                        FaceTowards(_board.FacePosition - transform.position);
                        _pose.Value = PoseDartsAim;
                        _dartsNext = Time.time + Random.Range(0.9f, 1.8f) * (1f + _drunk.Value);
                        _dartsStep = 2;
                        break;
                    case 2:
                        FaceTowards(_board.FacePosition - transform.position);
                        if (Time.time < _dartsNext) break;
                        _pose.Value = PoseDartsThrow;
                        _poseUntil = Time.time + 0.6f;
                        _board.ServerNpcThrow(this, DartsSkill, _drunk.Value);
                        _dartsNext = Time.time + 0.9f;
                        _dartsStep = 3;
                        break;
                    case 3:
                        if (Time.time >= _dartsNext) _dartsStep = 1; // next dart (if it's still their visit)
                        break;
                }
                return;
            }

            // Not their visit: step back and watch.
            if (_dartsStep != 10 && Time.time > _poseUntil)
            {
                _dartsStep = 10;
                _pose.Value = PoseNone;
                MoveTo(_board.WatchSpot(_seed.Value, out _poolFacing));
            }
            if (_dartsStep == 10 && Arrived()) FaceTowards(_board.FacePosition - transform.position);
        }

        private void EndDarts()
        {
            if (_activity == Activity.DartsGame) _board?.ServerLeave(this);
            _board = null;
            if (_pose.Value == PoseDartsAim || _pose.Value == PoseDartsThrow) _pose.Value = PoseNone;
        }
    }
}
