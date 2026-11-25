using BarOwner.Customers;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Games
{
    /// <summary>
    /// Customers at the dartboard: starting or joining a game, being sent over to take you on, aiming
    /// (treble 20 to score, then setting up and hitting a double to finish), and the crowd reacting.
    /// </summary>
    public partial class DartBoard
    {
        // ---------------------------------------------------------------- joining (server)

        /// <summary>SERVER: can this customer start or join a game right now?</summary>
        public bool ServerCanJoin(Customer c) =>
            Available && c != null && (_state.Value == DartsState.Idle || (_state.Value == DartsState.Waiting && _custA != c && _b.Value.IsEmpty));

        public bool ServerJoin(Customer c)
        {
            if (!IsServer || !ServerCanJoin(c)) return false;
            if (_state.Value == DartsState.Idle)
            {
                ServerClearSeats();
                _custA = c;
                _a.Value = CustomerSeat(c);
                _state.Value = DartsState.Waiting;
                _waitingSince = Time.time;
                _soughtChallenger = true;
                ServerSay(Loc.F("{0} wants a game of darts. Anyone?", _a.Value.Name));
                return true;
            }
            _custB = c;
            _b.Value = CustomerSeat(c);
            bool vsPlayer = _a.Value.IsPlayer;
            ServerStart(stake: vsPlayer && c.FanciesABet);
            if (vsPlayer) c.ServerGameLine(_stake.Value > 0 ? Loc.T("Darts? Go on. Fiver says I win.") : Loc.T("Go on, I'll give you a game."));
            return true;
        }

        public void ServerLeave(Customer c)
        {
            if (!IsServer || c == null) return;
            int side = c == _custA ? 0 : c == _custB ? 1 : -1;
            if (side < 0) return;
            if (_state.Value == DartsState.Waiting) { ServerAbandon(""); return; }
            if (_state.Value != DartsState.Playing) return;
            if (SeatOf(1 - side).IsEmpty) ServerAbandon("");
            else ServerFinish(1 - side, Loc.F("{0} gives up. {1} wins.", SeatOf(side).Name, SeatOf(1 - side).Name));
        }

        private void ServerFindChallenger()
        {
            Customer best = null;
            float bestScore = 0f;
            foreach (var c in Customer.All)
            {
                if (c == null || !c.IsSpawned || !c.CanTakeOnAtDarts) continue;
                float d = Vector3.Distance(c.transform.position, OchePosition);
                if (d > 18f) continue;
                float score = c.DartsKeenness * Random.Range(0.5f, 1f) / (1f + d * 0.1f);
                if (score > bestScore) { bestScore = score; best = c; }
            }
            if (best != null && bestScore > 0.12f) best.ServerStartDarts(this);
        }

        public bool ServerInGame(Customer c) => c != null && (c == _custA || c == _custB) && _state.Value != DartsState.Idle;
        public int ServerSideOf(Customer c) => c == _custA ? 0 : c == _custB ? 1 : -1;
        public bool ServerIsTurnOf(Customer c) => _state.Value == DartsState.Playing && !BetweenVisits && ServerSideOf(c) == Turn;

        /// <summary>Somewhere near the oche to wait or watch (spread by seed), facing the board.</summary>
        public Vector3 WatchSpot(int seed, out Vector3 facing)
        {
            Vector3 right = Vector3.Cross(Vector3.up, FaceForward).normalized;
            float side = (Mathf.Abs(seed) % 2 == 0 ? 1f : -1f) * (1.1f + (Mathf.Abs(seed) % 7) * 0.12f);
            float back = 0.4f + (Mathf.Abs(seed / 7) % 5) * 0.25f;
            Vector3 p = OchePosition + right * side + FaceForward * back;
            p.y = OchePosition.y;
            facing = FacePosition - p;
            facing.y = 0f;
            return p;
        }

        // ---------------------------------------------------------------- throwing (server)

        /// <summary>
        /// SERVER: a customer's dart. Aims like a pub player: treble 20 while there's lots to get, then sets up a
        /// double, then goes for it. Wobble from skill; a lot more after a few pints.
        /// </summary>
        public (int score, string label) ServerNpcThrow(Customer c, float skill, float drunk)
        {
            int side = ServerSideOf(c);
            if (side < 0 || side != Turn) return (0, "");
            Vector2 aim = NpcTarget(Left(side));
            float spread = Mathf.Lerp(0.07f, 0.018f, Mathf.Clamp01(skill)) + drunk * 0.06f;
            Vector2 p = aim + new Vector2(Gaussian(), Gaussian()) * spread;
            var result = Score(p);
            ServerThrow(p);
            return result;
        }

        private const float SingleRadius = 0.135f, TrebleRadius = (TrebleIn + TrebleOut) * 0.5f, DoubleRadius = (DoubleIn + DoubleOut) * 0.5f;

        private static Vector2 NpcTarget(int left)
        {
            if (left == 50) return Vector2.zero;                                    // bull to finish
            if (left <= 40 && left % 2 == 0) return SegmentPoint(left / 2, DoubleRadius); // the double
            if (left <= 40) return SegmentPoint(1, SingleRadius);                   // odd: a single 1 leaves a double
            if (left <= 60)
            {
                int toD16 = left - 32, toD20 = left - 40;
                if (toD20 >= 1 && toD20 <= 20) return SegmentPoint(toD20, SingleRadius);
                if (toD16 >= 1 && toD16 <= 20) return SegmentPoint(toD16, SingleRadius);
            }
            if (left <= 100 && left > 60)
            {
                // Treble that leaves a 40ish double.
                for (int t = 20; t >= 10; t--)
                {
                    int rest = left - t * 3;
                    if (rest >= 2 && rest <= 40 && rest % 2 == 0) return SegmentPoint(t, TrebleRadius);
                }
            }
            return SegmentPoint(20, TrebleRadius);
        }

        private static float Gaussian()
        {
            float u1 = 1f - Random.value, u2 = Random.value;
            return Mathf.Sqrt(-2f * Mathf.Log(u1)) * Mathf.Sin(2f * Mathf.PI * u2);
        }

        // ---------------------------------------------------------------- the crowd (server)

        private void ServerCrowd(bool cheer, string line)
        {
            bool said = false;
            foreach (var c in Customer.All)
            {
                if (c == null || !c.IsSpawned || c == _custA || c == _custB) continue;
                if (Vector3.Distance(c.transform.position, OchePosition) > 5f) continue;
                c.ServerCrowdReact(cheer, !said && line != null && Random.value < 0.6f ? line : null);
                if (line != null) said = true;
            }
        }
    }
}
