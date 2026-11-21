using BarOwner.Games.Pool;
using Unity.Netcode;
using UnityEngine;

namespace BarOwner.Customers
{
    /// <summary>
    /// Pool (M14 phase 2): customers rack up and play each other, take you on (often for a fiver), or wander over to
    /// watch a game and cheer or groan. Their pose (holding a cue, lining up, striking, cheering, groaning) is synced
    /// so every machine plays the matching animation (see NpcModel overrides; falls back to normal clips).
    /// </summary>
    public partial class Customer
    {
        [Header("Pool")]
        [SerializeField, Tooltip("A cue in the hand while they play.")] private GameObject heldCue;
        [SerializeField, Tooltip("A dart in the hand while they line up (Prop_DartHeld).")] private GameObject heldDart;

        public const byte PoseNone = 0, PoseCue = 1, PoseAim = 2, PoseShoot = 3, PoseCheer = 4, PoseGroan = 5;
        private readonly NetworkVariable<byte> _pose = new();

        private PoolTable _pool;
        private int _poolStep;
        private float _poolNextAction, _poseUntil, _watchUntil;
        private Vector2 _poolAim;
        private float _poolPower;
        private Vector3 _poolFacing;

        /// <summary>Bent over the table lining up a shot (the spectator camera goes over their shoulder).</summary>
        public bool IsLiningUpPoolShot => _pose.Value == PoseAim;
        private bool PoolPosing => _pose.Value >= PoseCue && _pose.Value <= PoseShoot;
        private bool HandsBusy => PoolPosing || _pose.Value == 6 || _pose.Value == 7; // pool, or darts (Customer.Darts)

        /// <summary>How much they fancy a game (lads and sports fans love it).</summary>
        public float PoolKeenness => (_type.Value switch
        {
            CustomerType.Lad => 0.5f, CustomerType.SportsFan => 0.45f, CustomerType.Student => 0.4f,
            CustomerType.Local => 0.25f, CustomerType.OfficeWorker => 0.2f, _ => 0.08f,
        }) * (1f - _drunk.Value * 0.3f);

        /// <summary>The betting sort put money on it when they play you.</summary>
        public bool FanciesABet => _type.Value is CustomerType.Lad or CustomerType.SportsFan or CustomerType.Local && Random.value < 0.75f;

        /// <summary>Free to be sent over to take you on.</summary>
        public bool CanTakeOnAtPool => _state.Value == CustomerState.Drinking && _activity == Activity.None && _mingleTarget == null
                                       && !FoodKeepsThemHere && !IsTroublemaker && PoolKeenness > 0.1f;

        private float PoolSkill => Mathf.Clamp01(0.3f + 0.45f * (Mathf.Abs(_seed.Value % 997) / 997f)
                                                 + (_type.Value is CustomerType.Lad or CustomerType.SportsFan ? 0.15f : 0f));

        // ---------------------------------------------------------------- starting (server)

        /// <summary>From MaybeStartActivity: rack up / join a game, or go and watch one.</summary>
        private bool TryStartPool()
        {
            if (Random.value < PoolKeenness * 0.7f)
            {
                var table = PoolTable.ServerFindGame(this);
                if (table != null && table.ServerJoin(this)) { BeginPool(table); return true; }
            }
            if (Random.value < 0.35f)
            {
                var watch = PoolTable.ServerFindGameToWatch(this);
                if (watch != null)
                {
                    _activity = Activity.WatchPool;
                    _pool = watch;
                    _watchUntil = Time.time + Random.Range(25f, 60f);
                    MoveTo(watch.WatchSpot(_seed.Value + 137, out _poolFacing));
                    if (Random.value < 0.3f) ReactRpc(Random.value < 0.5f ? "Ooh, a game on. Let's watch." : "This'll be good.");
                    return true;
                }
            }
            return false;
        }

        /// <summary>SERVER: the table's sent them over to take you on.</summary>
        public void ServerStartPool(PoolTable table)
        {
            if (!IsServer || !CanTakeOnAtPool || table == null) return;
            if (table.ServerJoin(this)) BeginPool(table);
        }

        private void BeginPool(PoolTable table)
        {
            _activity = Activity.Pool;
            _pool = table;
            _poolStep = 10;
            _pose.Value = PoseCue;
            MoveTo(table.WatchSpot(_seed.Value, out _poolFacing));
        }

        // ---------------------------------------------------------------- playing (server, each Drinking tick)

        private void UpdatePool()
        {
            // Not finishing the pint mid-game.
            _drinkUntil = Mathf.Max(_drinkUntil, Time.time + 1f);
            if (_pose.Value >= PoseShoot && Time.time > _poseUntil) _pose.Value = _activity == Activity.Pool ? PoseCue : PoseNone;

            if (_activity == Activity.WatchPool)
            {
                if (_pool == null || !_pool.IsSpawned || _pool.State != PoolState.Playing || Time.time > _watchUntil) { EndActivity(goBackToSeat: true); return; }
                if (Arrived()) FaceTowards(_pool.Centre - transform.position);
                return;
            }

            if (_pool == null || !_pool.IsSpawned || !_pool.ServerInGame(this)) { EndActivity(goBackToSeat: true); return; }
            if (_pool.State == PoolState.Over)
            {
                if (Arrived()) FaceTowards(_pool.Centre - transform.position);
                return; // the table ends it (we leave when it goes back to idle)
            }

            if (_pool.ServerIsTurnOf(this))
            {
                if (_poolStep >= 3) _poolStep = 0;
                switch (_poolStep)
                {
                    case 0:
                        _poolAim = _pool.ServerPlanShot(this, PoolSkill, _drunk.Value, out _poolPower);
                        MoveTo(_pool.ShotStance(_poolAim, out _poolFacing));
                        _poolStep = 1;
                        break;
                    case 1:
                        if (!Arrived()) break;
                        FaceTowards(_poolFacing);
                        _pose.Value = PoseAim;
                        _poolNextAction = Time.time + Random.Range(1.5f, 3.2f) * (1f + _drunk.Value);
                        _poolStep = 2;
                        break;
                    case 2:
                        FaceTowards(_poolFacing);
                        if (Time.time < _poolNextAction) break;
                        _pose.Value = PoseShoot;
                        _poseUntil = Time.time + 0.8f;
                        _pool.ServerShoot(_poolAim, _poolPower);
                        _poolStep = 3;
                        break;
                }
                return;
            }

            // Their opponent's shot, or the balls are running: step back and watch.
            if (_poolStep != 10 && (_poolStep != 3 || Time.time > _poseUntil))
            {
                _poolStep = 10;
                MoveTo(_pool.WatchSpot(_seed.Value, out _poolFacing));
            }
            if (_poolStep == 10 && Arrived()) FaceTowards(_pool.Centre - transform.position);
        }

        // ---------------------------------------------------------------- reactions (server, called by the table)

        public void ServerGameLine(string line) => ReactRpc(Chatter.Slur(line, _drunk.Value));

        public void ServerGameResult(bool won, bool againstPlayer)
        {
            _pose.Value = won ? PoseCheer : PoseGroan;
            _poseUntil = Time.time + 2.5f;
            if (won)
            {
                ServerAdjustMood(0.08f, againstPlayer ? "beat the landlord at pool" : "won at pool");
                ReactRpc(Chatter.Slur(againstPlayer ? (Random.value < 0.5f ? "Get in! Pay up, landlord!" : "Too easy. Same again next week?") : (Random.value < 0.5f ? "Get IN!" : "Never in doubt."), _drunk.Value));
            }
            else
            {
                ServerAdjustMood(againstPlayer ? 0.02f : -0.02f, againstPlayer ? "had a good game of pool" : null);
                ReactRpc(Chatter.Slur(againstPlayer ? (Random.value < 0.5f ? "Good game. You hustled me!" : "Rematch. Next time.") : (Random.value < 0.5f ? "Jammy git." : "I'll get you next time."), _drunk.Value));
            }
        }

        /// <summary>Watching a game: cheer a pot or groan at a foul.</summary>
        public void ServerCrowdReact(bool cheer, string line)
        {
            if (_activity == Activity.Pool || _activity == Activity.Perform) return;
            if (line != null) ReactRpc(Chatter.Slur(line, _drunk.Value));
            if (_pose.Value == PoseNone && !_snapped)
            {
                _pose.Value = cheer ? PoseCheer : PoseGroan;
                _poseUntil = Time.time + 1.8f;
            }
        }

        /// <summary>SERVER: a cheer/groan pulse finished while they're not playing.</summary>
        private void ServerPoseTick()
        {
            // Pulses (a strike, a throw, a cheer) end on their own; held poses are ended by whatever set them.
            bool pulse = _pose.Value == PoseCheer || _pose.Value == PoseGroan || _pose.Value == 7 || (_pose.Value == PoseShoot && _activity != Activity.Pool);
            if (pulse && Time.time > _poseUntil) _pose.Value = _activity == Activity.Pool ? PoseCue : PoseNone;
        }

        private void EndPool()
        {
            if (_activity == Activity.Pool) _pool?.ServerLeave(this);
            _pool = null;
            _pose.Value = PoseNone;
        }

        // ---------------------------------------------------------------- visuals (everyone)

        private void ClientPoolVisuals()
        {
            bool posing = PoolPosing;
            if (heldCue != null && heldCue.activeSelf != posing) heldCue.SetActive(posing);
            // Pool_Wait holds the cue upright with its butt on the floor: slide it down the hand.
            if (model != null && heldCue != null) model.SetHeldOffset(heldCue.transform, _pose.Value == PoseCue ? new Vector3(0f, -0.70f, 0f) : Vector3.zero);
            // The dart's in the hand while lining up; it leaves on the throw.
            bool dart = _pose.Value == 6;
            if (heldDart != null && heldDart.activeSelf != dart) heldDart.SetActive(dart);
            if (model == null) return;
            model.SetOverride(_pose.Value switch
            {
                PoseCue => "Pool_Wait",
                PoseAim => "Pool_Aim",
                PoseShoot => "Pool_Shoot",
                PoseCheer => "Cheer",
                PoseGroan => "Groan",
                6 => "Darts_Aim",
                7 => "Darts_Throw",
                PoseDance => "Dance",
                PoseSing => "Sing",
                PoseQuizWrite => "Quiz_Write",
                _ => null,
            });
        }
    }
}
