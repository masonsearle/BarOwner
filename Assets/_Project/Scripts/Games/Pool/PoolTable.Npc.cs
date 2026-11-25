using BarOwner.Customers;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Games.Pool
{
    /// <summary>
    /// Customers at the table: joining games, taking you on, picking their shots (ghost-ball aiming, worse when
    /// drunk), where to stand, and the crowd reacting to pots and fouls.
    /// </summary>
    public partial class PoolTable
    {
        // ---------------------------------------------------------------- joining (server)

        /// <summary>SERVER: a table this customer could play at (idle, or someone's waiting for a game). Nearest first.</summary>
        public static PoolTable ServerFindGame(Customer c)
        {
            PoolTable best = null;
            float bestDistance = 30f;
            foreach (var t in All)
            {
                if (t == null || !t.IsSpawned || !t.InPub) continue;
                bool joinable = t._state.Value == PoolState.Idle
                                || (t._state.Value == PoolState.Waiting && t._custA != c && t._b.Value.IsEmpty);
                if (!joinable) continue;
                float d = Vector3.Distance(t.transform.position, c.transform.position);
                if (d < bestDistance) { bestDistance = d; best = t; }
            }
            return best;
        }

        /// <summary>SERVER: a game worth watching nearby.</summary>
        public static PoolTable ServerFindGameToWatch(Customer c)
        {
            foreach (var t in All)
                if (t != null && t.IsSpawned && t._state.Value == PoolState.Playing && !t.IsPractice
                    && Vector3.Distance(t.transform.position, c.transform.position) < 15f) return t;
            return null;
        }

        /// <summary>SERVER: a customer steps up. They rack up, or take on whoever's waiting.</summary>
        public bool ServerJoin(Customer c)
        {
            if (!IsServer || c == null) return false;
            if (_state.Value == PoolState.Idle || _state.Value == PoolState.Over)
            {
                ServerClearSeats();
                ServerRack();
                _custA = c;
                _a.Value = CustomerSeat(c);
                _state.Value = PoolState.Waiting;
                _waitingSince = Time.time;
                _soughtChallenger = true; // only players get challengers sent over
                ServerSay(Loc.F("{0} racks up. Anyone for a game?", _a.Value.Name));
                return true;
            }
            if (_state.Value == PoolState.Waiting && _b.Value.IsEmpty && _custA != c)
            {
                _custB = c;
                _b.Value = CustomerSeat(c);
                bool vsPlayer = _a.Value.IsPlayer;
                ServerStart(stake: vsPlayer && c.FanciesABet);
                if (vsPlayer) c.ServerGameLine(_stake.Value > 0 ? Loc.T("I'll take you on. Fiver says I win.") : Loc.T("Go on then, I'll give you a game."));
                return true;
            }
            return false;
        }

        /// <summary>SERVER: a customer leaves the game (fed up, going home, needs the loo).</summary>
        public void ServerLeave(Customer c)
        {
            if (!IsServer || c == null) return;
            int side = c == _custA ? 0 : c == _custB ? 1 : -1;
            if (side < 0) return;
            if (_state.Value == PoolState.Waiting) { ServerAbandon(""); return; }
            if (_state.Value == PoolState.Playing)
            {
                if (SeatOf(1 - side).IsEmpty) ServerAbandon("");
                else ServerFinish(1 - side, Loc.F("{0} gives up. {1} wins.", SeatOf(side).Name, SeatOf(1 - side).Name));
            }
        }

        /// <summary>SERVER: you've racked up; is there anyone in who'd fancy a game? Send them over.</summary>
        private void ServerFindChallenger()
        {
            Customer best = null;
            float bestScore = 0f;
            foreach (var c in Customer.All)
            {
                if (c == null || !c.IsSpawned || !c.CanTakeOnAtPool) continue;
                float d = Vector3.Distance(c.transform.position, transform.position);
                if (d > 18f) continue;
                float score = c.PoolKeenness * Random.Range(0.5f, 1f) / (1f + d * 0.1f);
                if (score > bestScore) { bestScore = score; best = c; }
            }
            if (best != null && bestScore > 0.12f) best.ServerStartPool(this);
        }

        public bool ServerInGame(Customer c) => c != null && (c == _custA || c == _custB) && (_state.Value == PoolState.Waiting || _state.Value == PoolState.Playing || _state.Value == PoolState.Over);
        public int ServerSideOf(Customer c) => c == _custA ? 0 : c == _custB ? 1 : -1;
        public bool ServerIsTurnOf(Customer c) => _state.Value == PoolState.Playing && !_moving.Value && ServerSideOf(c) == (IsPractice ? 0 : _turn.Value);

        // ---------------------------------------------------------------- where to stand (server)

        /// <summary>Where the shooter stands: behind the white, along the line of the shot, just off the table edge.</summary>
        public Vector3 ShotStance(Vector2 direction, out Vector3 facing)
        {
            Vector2 cue = LocalOf(balls[PoolRules.Cue].position);
            Vector2 back = -direction.normalized;
            // Walk back from the white until we're off the table (rail half extents 1.25 × 0.7) plus a step.
            float t = 0f;
            for (; t < 3f; t += 0.05f)
            {
                Vector2 p = cue + back * t;
                if (Mathf.Abs(p.x) > 1.25f || Mathf.Abs(p.y) > 0.7f) break;
            }
            Vector2 stand = cue + back * (t + 0.35f);
            facing = WorldDirection(direction);
            return transform.TransformPoint(new Vector3(stand.x, 0f, stand.y));
        }

        /// <summary>Somewhere round the table to wait or watch (spread by a seed so people don't stack up).</summary>
        public Vector3 WatchSpot(int seed, out Vector3 facing)
        {
            float a = (Mathf.Abs(seed) % 360) * Mathf.Deg2Rad;
            Vector2 dir = new(Mathf.Cos(a), Mathf.Sin(a));
            // Push out to an ellipse a little beyond the rails.
            Vector2 p = new(dir.x * 1.95f, dir.y * 1.35f);
            Vector3 world = transform.TransformPoint(new Vector3(p.x, 0f, p.y));
            facing = Centre - world;
            facing.y = 0f;
            return world;
        }

        // ---------------------------------------------------------------- choosing a shot (server)

        /// <summary>
        /// SERVER: plan a customer's shot. Tries every own ball into every pocket (ghost-ball aim, both paths clear,
        /// sensible cut angle), takes the best, then misses by a little (or a lot after a few pints).
        /// </summary>
        public Vector2 ServerPlanShot(Customer c, float skill, float drunk, out float power)
        {
            Vector2 cue = LocalOf(balls[PoolRules.Cue].position);
            int side = ServerSideOf(c);
            if (side < 0) side = 0;
            if (_breakShot.Value)
            {
                power = Mathf.Lerp(0.75f, 1f, skill);
                Vector2 apex = new(PoolRules.FootSpotX, Random.Range(-0.01f, 0.01f));
                return Wobble((apex - cue).normalized, skill, drunk);
            }

            BallGroup g = GroupOf(side);
            bool onBlack = g != BallGroup.Open && Remaining(g) == 0;
            float r2 = PoolRules.BallRadius * 2f;
            float bestScore = 0f;
            Vector2 bestDir = Vector2.zero;
            float bestPower = 0.5f;

            for (int b = 1; b < balls.Length; b++)
            {
                if (IsPocketed(b)) continue;
                bool target = onBlack ? b == PoolRules.Black : b != PoolRules.Black && (g == BallGroup.Open || PoolRules.GroupOf(b) == g);
                if (!target) continue;
                Vector2 ball = LocalOf(balls[b].position);
                for (int k = 0; k < PoolRules.Pockets.Length; k++)
                {
                    Vector2 toPocket = PoolRules.Pockets[k] - ball;
                    float pocketDist = toPocket.magnitude;
                    Vector2 ghost = ball - toPocket / pocketDist * r2;
                    Vector2 aim = ghost - cue;
                    float aimDist = aim.magnitude;
                    if (aimDist < 0.01f) continue;
                    float cut = Vector2.Angle(aim, toPocket);
                    if (cut > 72f) continue;
                    if (!PathClear(cue, ghost, b) || !PathClear(ball, PoolRules.Pockets[k], b)) continue;
                    float score = Mathf.Cos(cut * Mathf.Deg2Rad) / (1f + aimDist * 0.8f + pocketDist * 0.6f);
                    if (score <= bestScore) continue;
                    bestScore = score;
                    bestDir = aim / aimDist;
                    bestPower = Mathf.Clamp(0.22f + (aimDist + pocketDist) * 0.22f / Mathf.Max(0.35f, Mathf.Cos(cut * Mathf.Deg2Rad)), 0.22f, 0.9f);
                }
            }

            if (bestScore <= 0f)
            {
                // No pot on: just hit one of ours (or the black) firmly and hope.
                float nearest = float.MaxValue;
                for (int b = 1; b < balls.Length; b++)
                {
                    if (IsPocketed(b)) continue;
                    bool target = onBlack ? b == PoolRules.Black : b != PoolRules.Black && (g == BallGroup.Open || PoolRules.GroupOf(b) == g);
                    if (!target) continue;
                    Vector2 to = LocalOf(balls[b].position) - cue;
                    if (to.magnitude < nearest) { nearest = to.magnitude; bestDir = to.normalized; }
                }
                bestPower = 0.55f;
                if (bestDir == Vector2.zero) bestDir = Vector2.right;
            }

            power = Mathf.Clamp01(bestPower * Random.Range(0.92f, 1.12f) + drunk * Random.Range(-0.1f, 0.25f));
            return Wobble(bestDir, skill, drunk);
        }

        private static Vector2 Wobble(Vector2 dir, float skill, float drunk)
        {
            float spread = Mathf.Lerp(4.5f, 0.6f, skill) + drunk * 7f;
            float err = (Random.value + Random.value - 1f) * spread; // roughly bell-shaped
            float a = err * Mathf.Deg2Rad;
            return new Vector2(dir.x * Mathf.Cos(a) - dir.y * Mathf.Sin(a), dir.x * Mathf.Sin(a) + dir.y * Mathf.Cos(a));
        }

        /// <summary>No other ball within two radii of the straight line from a to b.</summary>
        private bool PathClear(Vector2 a, Vector2 b, int ignore)
        {
            Vector2 ab = b - a;
            float len = ab.magnitude;
            if (len < 1e-4f) return true;
            Vector2 n = ab / len;
            float r2 = PoolRules.BallRadius * 2f;
            for (int i = 1; i < balls.Length; i++)
            {
                if (i == ignore || IsPocketed(i)) continue;
                Vector2 p = LocalOf(balls[i].position) - a;
                float along = Vector2.Dot(p, n);
                if (along < 0f || along > len) continue;
                if ((p - n * along).sqrMagnitude < r2 * r2) return false;
            }
            return true;
        }

        // ---------------------------------------------------------------- the crowd (server)

        /// <summary>Customers watching nearby react (a cheer and a "Shot!", or a groan).</summary>
        private void ServerCrowdReact(bool cheer, string line)
        {
            bool said = false;
            foreach (var c in Customer.All)
            {
                if (c == null || !c.IsSpawned || c == _custA || c == _custB) continue;
                if (Vector3.Distance(c.transform.position, transform.position) > 4.5f) continue;
                c.ServerCrowdReact(cheer, !said && line != null && Random.value < 0.6f ? line : null);
                if (line != null) said = true;
            }
        }
    }
}
