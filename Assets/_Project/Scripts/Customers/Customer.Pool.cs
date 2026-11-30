using BarOwner.Bar;
using BarOwner.Games.Pool;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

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
        public const byte PoseWashHands = 11; // at the hand basin after the loo
        public const byte PosePay = 12;       // handing a note over the bar (pulse)
        public const byte PoseArgue = 13;     // in a row (held while it lasts)
        public const byte PoseConfer = 14;    // whispering an answer to the quiz team (pulse)
        private byte _poseAfter;              // what a pay/confer pulse goes back to (writing quiz answers)
        // Art pass 4: a pub that looks social.
        public const byte PoseLaugh = 15;     // laughing at something a mate said (seated or standing)
        public const byte PoseClink = 16;     // "Cheers!" glasses together when a round lands
        public const byte PoseWave = 17;      // trying to catch the bar staff's eye
        public const byte PoseChalk = 18;     // chalking the cue between shots
        public const byte PoseDartsWin = 19;  // fist pump after a ton, a 180 or the checkout
        private float _nextLaughAt, _nextWaveAt, _nextChalkAt, _clinkAt;
        private readonly NetworkVariable<byte> _pose = new();

        /// <summary>Where they've put their pint down to play (zero = still in their hand).</summary>
        private readonly NetworkVariable<Vector3> _glassDown = new(Vector3.zero);
        private GameObject _glassDownVisual;
        private bool GlassPutDown => _glassDown.Value != Vector3.zero;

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
            if (Random.value < 0.2f)
            {
                var watch = PoolTable.ServerFindGameToWatch(this);
                // A few round the table, not half the pub: about one in eight of whoever's in (at least two).
                int watching = 0, inPub = 0;
                foreach (var c in All)
                {
                    if (c == null || !c.IsSpawned) continue;
                    inPub++;
                    if (c._activity == Activity.WatchPool && c._pool == watch) watching++;
                }
                if (watch != null && watching < Mathf.Max(2, inPub / 8))
                {
                    _activity = Activity.WatchPool;
                    _pool = watch;
                    _watchUntil = Time.time + Random.Range(20f, 45f);
                    MoveTo(watch.WatchSpot(_seed.Value + 137, out _poolFacing));
                    if (Random.value < 0.3f) ReactRpc(Random.value < 0.5f ? Loc.T("Ooh, a game on. Let's watch.") : Loc.T("This'll be good."));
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
                ServerAdjustMood(0.08f, againstPlayer ? Loc.T("beat the landlord at pool") : Loc.T("won at pool"));
                ReactRpc(Chatter.Slur(againstPlayer ? (Random.value < 0.5f ? Loc.T("Get in! Pay up, landlord!") : Loc.T("Too easy. Same again next week?")) : (Random.value < 0.5f ? Loc.T("Get IN!") : Loc.T("Never in doubt.")), _drunk.Value));
            }
            else
            {
                ServerAdjustMood(againstPlayer ? 0.02f : -0.02f, againstPlayer ? Loc.T("had a good game of pool") : null);
                ReactRpc(Chatter.Slur(againstPlayer ? (Random.value < 0.5f ? Loc.T("Good game. You hustled me!") : Loc.T("Rematch. Next time.")) : (Random.value < 0.5f ? Loc.T("Jammy git.") : Loc.T("I'll get you next time.")), _drunk.Value));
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

        private string Clip(string clip, string fallback) => model != null && model.HasClip(clip) ? clip : fallback;

        /// <summary>Dancers don't all do the same moves: each picks one of the dances (the same one all night).</summary>
        private string DanceClip()
        {
            int pick = (_seed.Value & 0x7fffffff) % 3;
            string clip = pick == 1 ? "Dance_2" : pick == 2 ? "Dance_3" : "Dance";
            return Clip(clip, "Dance");
        }

        /// <summary>SERVER: a cheer/groan pulse finished while they're not playing.</summary>
        private void ServerPoseTick()
        {
            // Pulses (a strike, a throw, a cheer) end on their own; held poses are ended by whatever set them.
            bool pulse = _pose.Value == PoseCheer || _pose.Value == PoseGroan || _pose.Value == 7 || (_pose.Value == PoseShoot && _activity != Activity.Pool)
                         || _pose.Value == PosePay || _pose.Value == PoseConfer
                         || _pose.Value == PoseLaugh || _pose.Value == PoseClink || _pose.Value == PoseWave || _pose.Value == PoseChalk || _pose.Value == PoseDartsWin;
            if (pulse && Time.time > _poseUntil)
            {
                _pose.Value = _activity == Activity.Pool ? PoseCue : _poseAfter;
                _poseAfter = PoseNone;
            }
            ServerSocialPulses();
            // A row: jabbing fingers while it lasts (standing only; seated they just shout).
            if (_pose.Value == PoseNone && IsArguing && !IsSeatedAtTable && _seatKind.Value == 0) _pose.Value = PoseArgue;
            else if (_pose.Value == PoseArgue && !IsArguing) _pose.Value = PoseNone;
        }

        /// <summary>SERVER: a short clip (paying, conferring) over whatever they were doing, then back to it.</summary>
        private void ServerPulsePose(byte pose, float seconds)
        {
            if (_activity != Activity.None) return; // playing a game: leave them be
            byte now = _pose.Value;
            if (now != PoseNone && now != PoseQuizWrite && now != PoseArgue) return;
            _poseAfter = now == PoseArgue ? PoseNone : now;
            _pose.Value = pose;
            _poseUntil = Time.time + seconds;
        }

        /// <summary>
        /// SERVER: the little things people do in a pub. Out with mates: a laugh every so often, and glasses together
        /// when a round lands. Stuck at the bar: a wave to get served. Waiting to play pool: chalking the cue.
        /// </summary>
        private void ServerSocialPulses()
        {
            float now = Time.time;
            bool drinkingWithMates = GroupId != 0 && _state.Value == CustomerState.Drinking && _activity == Activity.None;

            if (_clinkAt > 0f && now >= _clinkAt)
            {
                _clinkAt = 0f;
                if (drinkingWithMates && _pose.Value == PoseNone && _holding.Value != DrinkType.None)
                {
                    ServerPulsePose(PoseClink, 1.2f);
                    // A mate close by with a drink joins in.
                    foreach (var mate in All)
                        if (mate != null && mate != this && mate.GroupId == GroupId && mate._holding.Value != DrinkType.None
                            && mate._pose.Value == PoseNone && (mate.transform.position - transform.position).sqrMagnitude < 2.5f * 2.5f)
                        {
                            mate.ServerPulsePose(PoseClink, 1.2f);
                            break;
                        }
                }
            }

            if (drinkingWithMates && _pose.Value == PoseNone && now >= _nextLaughAt)
            {
                bool first = _nextLaughAt == 0f;
                _nextLaughAt = now + Random.Range(10f, 28f);
                if (!first && Random.value < 0.45f) ServerPulsePose(PoseLaugh, 1.5f);
            }

            // Waiting a while at the bar: an arm up (more often the less patient they are).
            if (_state.Value == CustomerState.Ordering && _patience.Value < 0.6f && _pose.Value == PoseNone && now >= _nextWaveAt)
            {
                _nextWaveAt = now + Random.Range(7f, 15f);
                if (Random.value < 0.7f - _patience.Value * 0.5f) ServerPulsePose(PoseWave, 1.1f);
            }

            // Waiting for their shot at pool: a chalk of the cue now and then.
            if (_activity == Activity.Pool && _pose.Value == PoseCue && now >= _nextChalkAt)
            {
                bool first = _nextChalkAt == 0f;
                _nextChalkAt = now + Random.Range(12f, 26f);
                if (!first && Random.value < 0.55f)
                {
                    _pose.Value = PoseChalk;
                    _poseUntil = now + 1.5f;
                }
            }
        }

        /// <summary>SERVER: a round just landed in their hand: glasses together in a moment (if they're with mates).</summary>
        private void ServerMaybeClink()
        {
            if (GroupId != 0 && Random.value < 0.55f) _clinkAt = Time.time + Random.Range(1.5f, 3f);
        }

        /// <summary>SERVER (DartBoard): a big visit or the checkout: a fist pump.</summary>
        public void ServerDartsCelebrate()
        {
            _pose.Value = PoseDartsWin;
            _poseUntil = Time.time + 1.1f;
            _poseAfter = PoseNone;
        }

        /// <summary>SERVER (QuizNight): they've just floated a guess to their team.</summary>
        public void ServerQuizConfer()
        {
            if (IsSeatedAtTable) ServerPulsePose(PoseConfer, 2.1f);
        }

        // ---------------------------------------------------------------- the pint while they play (server)

        /// <summary>
        /// Playing pool or darts: once they've got to the table/oche they put the pint down (a table or shelf
        /// nearby, else the floor by the wall) and don't touch it until the game's over, when they pick it back up.
        /// (The pint waits: UpdatePool/UpdateDarts hold the drinking timer.)
        /// </summary>
        private void ServerGlassDownTick()
        {
            bool playing = _activity == Activity.Pool || _activity == Activity.DartsGame;
            if (_holding.Value == DrinkType.None || !playing)
            {
                if (GlassPutDown) _glassDown.Value = Vector3.zero;
                return;
            }
            if (!GlassPutDown && Arrived()) _glassDown.Value = FindGlassDownSpot();
        }

        private Vector3 FindGlassDownSpot()
        {
            Vector3 feet = transform.position;
            for (float r = 0.5f; r <= 1.4f; r += 0.3f)
                for (int i = 0; i < 8; i++)
                {
                    float a = i * Mathf.PI / 4f + (_seed.Value % 8) * 0.3f;
                    Vector3 probe = feet + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r + Vector3.up * 1.6f;
                    if (!Physics.Raycast(probe, Vector3.down, out var hit, 1.55f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    float height = hit.point.y - feet.y;
                    if (height < 0.45f || height > 1.3f || Vector3.Dot(hit.normal, Vector3.up) < 0.9f) continue;
                    var col = hit.collider;
                    int layer = col.gameObject.layer;
                    if (layer == Player.GameLayers.Npc || layer == Player.GameLayers.Player) continue;
                    if (col.GetComponentInParent<PoolTable>() != null || col.GetComponentInParent<Games.DartBoard>() != null) continue;
                    if (col.attachedRigidbody != null && !col.attachedRigidbody.isKinematic) continue; // not on a loose glass
                    return hit.point + Vector3.up * 0.08f;
                }
            // Nothing to put it on: the floor, a step back and to the side (towards a wall if there's one close).
            Vector3 side = -transform.right;
            if (Physics.Raycast(feet + Vector3.up * 0.3f, transform.right, 1.2f, ~0, QueryTriggerInteraction.Ignore)) side = transform.right;
            Vector3 floor = feet + side * 0.4f - transform.forward * 0.2f;
            return new Vector3(floor.x, feet.y + 0.08f, floor.z);
        }

        private void EndPool()
        {
            if (_activity == Activity.Pool) _pool?.ServerLeave(this);
            _pool = null;
            _pose.Value = PoseNone;
        }

        // ---------------------------------------------------------------- visuals (everyone)

        /// <summary>A copy of the pint in their hand (same drink colour), stood upright where they put it down.</summary>
        private GameObject MakeGlassDownVisual()
        {
            var copy = Instantiate(HandDrink, transform);
            copy.name = "PintPutDown";
            Vector3 lossy = HandDrink.transform.lossyScale, parent = transform.lossyScale;
            copy.transform.localScale = new Vector3(lossy.x / parent.x, lossy.y / parent.y, lossy.z / parent.z);
            var from = HandDrink.GetComponentsInChildren<Renderer>(true);
            var to = copy.GetComponentsInChildren<Renderer>(true);
            var block = new MaterialPropertyBlock();
            for (int i = 0; i < from.Length && i < to.Length; i++)
            {
                from[i].GetPropertyBlock(block);
                to[i].SetPropertyBlock(block);
                to[i].gameObject.layer = gameObject.layer;
            }
            return copy;
        }

        private void ClientPoolVisuals()
        {
            // Their pint, put down while they play.
            bool down = GlassPutDown && _holding.Value != DrinkType.None;
            if (down && _glassDownVisual == null && heldPint != null) _glassDownVisual = MakeGlassDownVisual();
            if (!down && _glassDownVisual != null) { Destroy(_glassDownVisual); _glassDownVisual = null; } // next one may be a bottle
            if (_glassDownVisual != null)
            {
                if (_glassDownVisual.activeSelf != down) _glassDownVisual.SetActive(down);
                if (down) _glassDownVisual.transform.SetPositionAndRotation(_glassDown.Value, Quaternion.Euler(0f, _seed.Value % 360, 0f));
            }
            // (The pint / bottle in the hand itself is switched in Customer's visuals.)

            // The cue's in their hand while they wait; lining up and striking, the table's cue lies along the shot
            // instead (PoolTable.UpdateNpcCue), so it's on the line whatever the clip does with the hands.
            bool cueInHand = _pose.Value == PoseCue;
            if (heldCue != null && heldCue.activeSelf != cueInHand) heldCue.SetActive(cueInHand);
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
                PoseDance => DanceClip(),
                PoseSing => "Sing",
                PoseQuizWrite => "Quiz_Write",
                PoseWashHands => model.HasClip("Wash_Hands") ? "Wash_Hands" : "Wash_Glass",
                PosePay => "Pay_Cash",
                PoseArgue => "Argue",
                PoseConfer => "Quiz_Confer",
                // Art pass 4 (each falls back to something close until the clip's in).
                PoseLaugh => _seatKind.Value != 0 ? Clip("Sit_Laugh", null) : Clip("Laugh", "Cheer"),
                PoseClink => _seatKind.Value != 0 ? Clip("Sit_Cheers_Clink", null) : Clip("Cheers_Clink", null),
                PoseWave => Clip("Wave_Bar", null),
                PoseChalk => Clip("Pool_Chalk", "Pool_Wait"),
                PoseDartsWin => Clip("Darts_Celebrate", "Cheer"),
                _ => null,
            });
            // Chalking: the cue's upright in the left hand (the art's chalk clip), not the right.
            bool chalking = _pose.Value == PoseChalk && model.HasClip("Pool_Chalk");
            if (heldCueLeft != null && heldCueLeft.activeSelf != chalking) heldCueLeft.SetActive(chalking);
            if (chalking && heldCue != null && heldCue.activeSelf) heldCue.SetActive(false);
        }
    }
}
