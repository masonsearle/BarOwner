using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Games.Pool
{
    /// <summary>
    /// The balls. The server runs real physics on them (sliding spheres held on the cloth, elastic collisions,
    /// cushions, rolling friction, pockets by distance) and referees each shot when everything's stopped.
    /// Clients get a 20 Hz stream of positions while balls move (unreliable) and the resting layout reliably.
    /// </summary>
    public partial class PoolTable
    {
        private readonly NetworkVariable<ushort> _pocketed = new();
        private readonly NetworkVariable<int> _restSeq = new();
        private NetworkList<Vector2> _rest;

        private Rigidbody[] _bodies;
        private Renderer[] _renderers;
        private readonly Vector2[] _target = new Vector2[PoolRules.BallCount];
        private int _lastSeq = -1;

        // SERVER: this shot
        private int _firstContact = -1;
        private readonly List<int> _potted = new();
        private float _stillFor, _nextStream;
        private int _seq;
        private BallGroup _groupAtShot;
        private int _ownLeftAtShot;
        private int _shooterAtShot;

        public bool IsPocketed(int ball) => (_pocketed.Value & (1 << ball)) != 0;
        public Transform Ball(int i) => balls[i];
        public Vector3 BallWorld(int i) => balls[i].position;

        private void Awake() => _rest = new NetworkList<Vector2>();

        private void SimSpawn()
        {
            _bodies = new Rigidbody[balls.Length];
            _renderers = new Renderer[balls.Length];
            for (int i = 0; i < balls.Length; i++)
            {
                if (balls[i] == null) continue;
                _bodies[i] = balls[i].GetComponent<Rigidbody>();
                // The visible one: the modelled ball (greybox sphere's renderer is off when the art's in).
                _renderers[i] = null;
                foreach (var r in balls[i].GetComponentsInChildren<Renderer>()) if (r.enabled) { _renderers[i] = r; break; }
                Characters.ArtTint.Tint(_renderers[i], PoolRules.BallColour(i), "PoolBall");
                var rb = _bodies[i];
                if (rb == null) continue;
                rb.isKinematic = !IsServer;
                rb.useGravity = false;
                rb.constraints = RigidbodyConstraints.FreezePositionY | RigidbodyConstraints.FreezeRotation;
                rb.collisionDetectionMode = IsServer ? CollisionDetectionMode.ContinuousDynamic : CollisionDetectionMode.ContinuousSpeculative;
                rb.interpolation = RigidbodyInterpolation.None;
            }
            // Slow pool collisions still need to bounce (PhysX treats anything under this as a dead stop). Only
            // things with a bouncy physics material are affected, which is just the balls and cushions.
            if (IsServer) Physics.bounceThreshold = Mathf.Min(Physics.bounceThreshold, 0.05f);

            _rest.OnListChanged += _ => OnRestChanged();
            _pocketed.OnValueChanged += (_, _) => ApplyPocketed();
            OnRestChanged();
            ApplyPocketed();
        }

        private Vector2 LocalOf(Vector3 world)
        {
            Vector3 l = transform.InverseTransformPoint(world);
            return new Vector2(l.x, l.z);
        }

        private Vector3 WorldOf(Vector2 local) => transform.TransformPoint(new Vector3(local.x, PoolRules.BallY, local.y));
        public Vector3 WorldDirection(Vector2 local) => transform.TransformDirection(new Vector3(local.x, 0f, local.y));
        public Vector2 LocalDirection(Vector3 world)
        {
            Vector3 l = transform.InverseTransformDirection(world);
            return new Vector2(l.x, l.z).normalized;
        }

        // ---------------------------------------------------------------- server

        private void ServerRack()
        {
            var rack = PoolRules.RackPositions();
            for (int i = 0; i < balls.Length; i++) ServerPlace(i, rack[i]);
            _pocketed.Value = 0;
            _moving.Value = false;
            ServerPublishRest();
        }

        private void ServerPlace(int i, Vector2 local)
        {
            if (balls[i] == null) return;
            balls[i].gameObject.SetActive(true);
            balls[i].position = WorldOf(local);
            if (_bodies[i] != null)
            {
                _bodies[i].position = balls[i].position;
                _bodies[i].linearVelocity = Vector3.zero;
            }
        }

        private void ServerPublishRest()
        {
            _restSeq.Value = ++_seq;
            while (_rest.Count < PoolRules.BallCount) _rest.Add(Vector2.zero);
            for (int i = 0; i < PoolRules.BallCount; i++)
            {
                Vector2 p = balls[i] != null ? LocalOf(balls[i].position) : Vector2.zero;
                if ((_rest[i] - p).sqrMagnitude > 1e-8f) _rest[i] = p;
            }
        }

        [Rpc(SendTo.Server)]
        private void ShootRpc(Vector2 direction, float power, RpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            if (_state.Value != PoolState.Playing || _moving.Value) return;
            int side = IsPractice ? 0 : _turn.Value;
            var seat = SeatOf(side);
            if (!seat.IsPlayer || seat.Id != sender) return;
            ServerShoot(direction, power);
        }

        /// <summary>SERVER: strike the white. <paramref name="direction"/> is in table space (x along the length).</summary>
        public void ServerShoot(Vector2 direction, float power)
        {
            if (_state.Value != PoolState.Playing || _moving.Value || direction.sqrMagnitude < 1e-6f) return;
            direction.Normalize();
            power = Mathf.Clamp01(power);
            _shooterAtShot = IsPractice ? 0 : _turn.Value;
            _groupAtShot = GroupOf(_shooterAtShot);
            _ownLeftAtShot = _groupAtShot == BallGroup.Open ? 7 : Remaining(_groupAtShot);
            _firstContact = -1;
            _potted.Clear();
            _stillFor = 0f;
            float speed = Mathf.Lerp(PoolRules.MinShotSpeed, PoolRules.MaxShotSpeed, power);
            _bodies[PoolRules.Cue].linearVelocity = WorldDirection(direction) * speed;
            _moving.Value = true;
            ShotFxRpc(direction, power, (byte)_shooterAtShot);
        }

        /// <summary>SERVER: the white touched another ball (from <see cref="PoolBallContact"/>).</summary>
        public void ServerCueTouched(Transform other)
        {
            if (!IsServer || !_moving.Value || _firstContact >= 0) return;
            for (int i = 1; i < balls.Length; i++)
                if (balls[i] == other) { _firstContact = i; return; }
        }

        private void FixedUpdate()
        {
            if (!IsServer || !IsSpawned || !_moving.Value || _bodies == null) return;
            float dt = Time.fixedDeltaTime;
            bool anyMoving = false;
            for (int i = 0; i < balls.Length; i++)
            {
                if (IsPocketed(i) || _bodies[i] == null) continue;
                var rb = _bodies[i];
                Vector3 v = rb.linearVelocity;
                v.y = 0f;
                float speed = v.magnitude;
                if (speed > 0f)
                {
                    float next = speed - PoolRules.Deceleration * dt - speed * 0.12f * dt; // rolling friction + a touch of drag
                    if (next < PoolRules.StopSpeed) rb.linearVelocity = Vector3.zero;
                    else { rb.linearVelocity = v / speed * next; anyMoving = true; }
                }

                Vector2 p = LocalOf(balls[i].position);
                bool potted = false;
                for (int k = 0; k < PoolRules.Pockets.Length && !potted; k++)
                    if ((p - PoolRules.Pockets[k]).sqrMagnitude < PoolRules.PocketRadius(k) * PoolRules.PocketRadius(k)) potted = true;
                if (!potted && (Mathf.Abs(p.x) > PoolRules.HalfLength + 0.12f || Mathf.Abs(p.y) > PoolRules.HalfWidth + 0.12f)) potted = true; // off the table
                if (potted) ServerPot(i);
            }

            if (Time.time >= _nextStream)
            {
                _nextStream = Time.time + 0.05f;
                var positions = new Vector2[PoolRules.BallCount];
                for (int i = 0; i < positions.Length; i++) positions[i] = balls[i] != null ? LocalOf(balls[i].position) : Vector2.zero;
                StreamRpc(positions, ++_seq);
            }

            if (anyMoving) { _stillFor = 0f; return; }
            _stillFor += dt;
            if (_stillFor < 0.3f) return;
            _moving.Value = false;
            ServerEndShot();
        }

        private void ServerPot(int i)
        {
            _pocketed.Value = (ushort)(_pocketed.Value | (1 << i));
            if (_bodies[i] != null) _bodies[i].linearVelocity = Vector3.zero;
            balls[i].gameObject.SetActive(false);
            _potted.Add(i);
            PotFxRpc((byte)i);
        }

        /// <summary>SERVER: everything's stopped. Apply the rules, decide whose shot it is.</summary>
        private void ServerEndShot()
        {
            if (_state.Value != PoolState.Playing) { ServerPublishRest(); return; }
            int shooter = _shooterAtShot;
            int other = 1 - shooter;
            string name = SeatOf(shooter).Name.ToString();
            string otherName = IsPractice ? name : SeatOf(other).Name.ToString();
            BallGroup g = _groupAtShot;
            bool cueIn = _potted.Contains(PoolRules.Cue);
            bool blackIn = _potted.Contains(PoolRules.Black);
            bool breakShot = _breakShot.Value;
            _breakShot.Value = false;

            string foul = null;
            if (_firstContact < 0) foul = Loc.T("missed everything");
            else if (g == BallGroup.Open) { if (_firstContact == PoolRules.Black && !breakShot) foul = Loc.T("hit the black first"); }
            else if (_firstContact == PoolRules.Black ? _ownLeftAtShot > 0 : PoolRules.GroupOf(_firstContact) != g) foul = Loc.T("hit the wrong ball first");
            if (cueIn) foul = foul == null ? Loc.T("potted the white") : foul + Loc.T(" and potted the white");

            // The black decides the game.
            if (blackIn)
            {
                bool potOwnToo = false;
                foreach (int b in _potted) if (b != PoolRules.Black && b != PoolRules.Cue && PoolRules.GroupOf(b) == g) potOwnToo = true;
                bool legal = g != BallGroup.Open && _ownLeftAtShot == 0 && foul == null && !potOwnToo;
                if (IsPractice) { ServerFinish(0, legal ? Loc.T("Black's down. Practice game won!") : Loc.T("Black down early. Rack 'em up again.")); ServerPublishRest(); return; }
                if (legal) ServerFinish(shooter, Loc.F("{0} sinks the black. {1} wins!", name, name));
                else ServerFinish(other, Loc.F("{0} {1} the black early! {2} wins.", name, (foul != null ? Loc.T("fouls on") : Loc.T("pots")), otherName));
                ServerPublishRest();
                return;
            }

            // Open table: the first legal pot picks your colour.
            if (foul == null && g == BallGroup.Open && !breakShot)
                foreach (int b in _potted)
                {
                    var bg = PoolRules.GroupOf(b);
                    if (bg == BallGroup.Open) continue;
                    g = bg;
                    _groupA.Value = shooter == 0 ? bg : PoolRules.Other(bg);
                    break;
                }

            bool pottedOwn = false;
            int pots = 0;
            foreach (int b in _potted)
            {
                if (b == PoolRules.Cue) continue;
                pots++;
                if (g == BallGroup.Open || PoolRules.GroupOf(b) == g) pottedOwn = true;
            }

            if (cueIn) ServerRespotCue();

            if (foul != null)
            {
                ServerSay(IsPractice ? Loc.F("Foul: {0}.", foul) : Loc.F("Foul! {0} {1}. {2}'s shot.", name, foul, otherName));
                if (!IsPractice) _turn.Value = (byte)other;
                ServerCrowdReact(cheer: false, line: Random.value < 0.5f ? Loc.T("Ooh, foul!") : Loc.T("Unlucky!"));
            }
            else if (pottedOwn)
            {
                string colour = g == BallGroup.Open ? "" : $" ({PoolRules.GroupName(g)})";
                ServerSay(Loc.F("{0} pots {1}{2} and stays on.", name, (pots > 1 ? pots + " balls" : Loc.T("one")), colour));
                if (pots > 1 || Random.value < 0.35f) ServerCrowdReact(cheer: true, line: pots > 1 ? Loc.T("Two in! Shot!") : Loc.T("Shot!"));
            }
            else
            {
                ServerSay(IsPractice ? (breakShot ? Loc.T("Nice break.") : Loc.T("No luck.")) : Loc.F("{0}{1}'s shot.", (pots > 0 ? Loc.F("{0} pots the wrong colour. ", name) : ""), otherName));
                if (!IsPractice) _turn.Value = (byte)other;
            }
            ServerPublishRest();
        }

        /// <summary>White back on the head spot (or the nearest clear spot behind it).</summary>
        private void ServerRespotCue()
        {
            _pocketed.Value = (ushort)(_pocketed.Value & ~1);
            Vector2 spot = new(PoolRules.HeadSpotX, 0f);
            for (int tries = 0; tries < 12; tries++)
            {
                bool clear = true;
                for (int i = 1; i < balls.Length; i++)
                    if (!IsPocketed(i) && (LocalOf(balls[i].position) - spot).sqrMagnitude < (PoolRules.BallRadius * 2.2f) * (PoolRules.BallRadius * 2.2f)) { clear = false; break; }
                if (clear) break;
                spot.x -= PoolRules.BallRadius * 2.2f;
            }
            ServerPlace(PoolRules.Cue, spot);
        }

        // ---------------------------------------------------------------- clients

        [Rpc(SendTo.NotServer, Delivery = RpcDelivery.Unreliable)]
        private void StreamRpc(Vector2[] positions, int seq)
        {
            if (seq <= _lastSeq || positions == null || positions.Length != PoolRules.BallCount) return;
            _lastSeq = seq;
            for (int i = 0; i < positions.Length; i++) _target[i] = positions[i];
        }

        private void OnRestChanged()
        {
            if (_rest == null || _rest.Count < PoolRules.BallCount) return;
            for (int i = 0; i < PoolRules.BallCount; i++) _target[i] = _rest[i];
            _lastSeq = Mathf.Max(_lastSeq, _restSeq.Value);
        }

        private void ApplyPocketed()
        {
            if (IsServer || balls == null) return;
            for (int i = 0; i < balls.Length; i++)
                if (balls[i] != null) balls[i].gameObject.SetActive(!IsPocketed(i));
        }

        /// <summary>Clients: ease each ball to where the server says it is.</summary>
        private void SimVisuals()
        {
            if (IsServer || !IsSpawned || balls == null) return;
            float t = 1f - Mathf.Exp(-25f * Time.deltaTime);
            for (int i = 0; i < balls.Length; i++)
            {
                if (balls[i] == null || !balls[i].gameObject.activeSelf) continue;
                Vector3 want = WorldOf(_target[i]);
                balls[i].position = (balls[i].position - want).sqrMagnitude > 0.25f ? want : Vector3.Lerp(balls[i].position, want, t);
            }
        }
    }
}
