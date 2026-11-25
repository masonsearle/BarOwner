using System.Collections.Generic;
using BarOwner.Bar;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Staff
{
    /// <summary>
    /// Porters change the kegs. When a line runs dry (or has nothing plugged in) and there's a full keg of that
    /// drink lying about (the cellar, or a delivery on the pavement), the porter walks over, picks it up (the keg
    /// object goes; they carry its contents), takes it to the line's coupler and plugs it in. The empty pops out
    /// and they take it to the empties cage for the deposit. If they're interrupted the keg is put down where they
    /// stand, so nothing's ever lost. Following the network rule for carried things: the server despawns what's
    /// picked up and spawns what's put down, rather than moving an owner-authoritative object around.
    /// </summary>
    public partial class StaffWorker
    {
        private const float KegGiveUpSeconds = 45f;

        private static readonly HashSet<KegSocket> ClaimedSockets = new();
        private static readonly HashSet<Keg> ClaimedKegs = new();

        private Keg _kegTarget;
        private KegSocket _kegSocket;
        private EmptiesCage _kegCage;
        private DrinkType _kegDrink;
        private float _kegPints;
        private bool _carryingKeg;
        private float _kegTaskStarted;

        /// <summary>A dry line and a spare keg for it? Go and change it.</summary>
        private bool TryChangeKeg()
        {
            foreach (var socket in KegSocket.All)
            {
                if (socket == null || !socket.IsSpawned || socket.HasBeer || ClaimedSockets.Contains(socket)) continue;
                Keg best = null;
                float bestDistance = float.MaxValue;
                foreach (var keg in Keg.All)
                {
                    if (keg == null || !keg.IsSpawned || keg.IsEmpty || keg.Drink != socket.Drink || keg.Grabbable.IsHeld || ClaimedKegs.Contains(keg)) continue;
                    float d = HorizontalDistance(keg.transform.position);
                    if (d < bestDistance) { best = keg; bestDistance = d; }
                }
                if (best == null) continue;

                ClaimedSockets.Add(socket);
                ClaimedKegs.Add(best);
                _kegSocket = socket;
                _kegTarget = best;
                _task = Task.KegFetch;
                _kegTaskStarted = Time.time;
                SetStatus(Loc.F("The {0}'s run dry: changing the keg", Drinks.Name(socket.Drink)));
                MoveTo(best.transform.position);
                return true;
            }
            return false;
        }

        /// <summary>An empty keg lying about (not on a line)? Take it to the cage for the deposit.</summary>
        private bool TryReturnEmptyKeg()
        {
            var cage = NearestCage();
            if (cage == null) return false;
            foreach (var keg in Keg.All)
            {
                if (keg == null || !keg.IsSpawned || !keg.IsEmpty || keg.Grabbable.IsHeld || ClaimedKegs.Contains(keg)) continue;
                ClaimedKegs.Add(keg);
                _kegTarget = keg;
                _kegSocket = null;
                _kegCage = cage;
                _task = Task.KegFetch;
                _kegTaskStarted = Time.time;
                SetStatus(Loc.T("Taking an empty keg back"));
                MoveTo(keg.transform.position);
                return true;
            }
            return false;
        }

        private void UpdateKegTask()
        {
            if (Time.time - _kegTaskStarted > KegGiveUpSeconds) { SetStatus(Loc.T("Can't get there with this keg...")); DropTask(); return; }

            switch (_task)
            {
                case Task.KegFetch:
                    if (_kegTarget == null || !_kegTarget.IsSpawned || _kegTarget.Grabbable.IsHeld) { DropTask(); return; }
                    if (HorizontalDistance(_kegTarget.transform.position) > 1.3f && !Arrived(0.4f)) return;
                    // Pick it up: the keg object goes, we carry what was in it.
                    _kegDrink = _kegTarget.Drink;
                    _kegPints = _kegTarget.Pints;
                    ClaimedKegs.Remove(_kegTarget);
                    _kegTarget.NetworkObject.Despawn();
                    _kegTarget = null;
                    _carryingKeg = true;
                    _kegTaskStarted = Time.time;
                    if (_kegSocket != null)
                    {
                        _task = Task.KegToSocket;
                        SetStatus(Loc.F("Carrying a {0} keg", Drinks.Name(_kegDrink)));
                        MoveTo(_kegSocket.transform.position);
                    }
                    else
                    {
                        _task = Task.KegToCage;
                        SetStatus(Loc.T("Carrying an empty keg"));
                        MoveTo(_kegCage.transform.position);
                    }
                    return;

                case Task.KegToSocket:
                    if (_kegSocket == null || !_kegSocket.IsSpawned) { DropTask(); return; }
                    if (HorizontalDistance(_kegSocket.transform.position) > 1.6f && !Arrived(0.5f)) return;
                    FaceTowards(_kegSocket.transform.position - transform.position);
                    var old = _kegSocket.ServerSwapIn(_kegDrink, _kegPints);
                    _carryingKeg = false;
                    ClaimedSockets.Remove(_kegSocket);
                    SetStatus(Loc.F("{0} back on!", Drinks.Name(_kegDrink)));
                    var cage = NearestCage();
                    _kegSocket = null;
                    // The empty that popped out: straight to the cage with it.
                    if (old != null && old.IsEmpty && cage != null)
                    {
                        ClaimedKegs.Add(old);
                        _kegTarget = old;
                        _kegCage = cage;
                        _task = Task.KegFetch;
                        _kegTaskStarted = Time.time;
                        MoveTo(old.transform.position);
                        return;
                    }
                    _task = Task.None;
                    _nextThinkAt = Time.time + 0.5f;
                    return;

                case Task.KegToCage:
                    if (_kegCage == null) { DropTask(); return; }
                    if (HorizontalDistance(_kegCage.transform.position) > 1.6f && !Arrived(0.5f)) return;
                    _kegCage.ServerTakeEmpty();
                    _carryingKeg = false;
                    _kegCage = null;
                    SetStatus("");
                    _task = Task.None;
                    _nextThinkAt = Time.time + 0.5f;
                    return;
            }
        }

        /// <summary>Interrupted (or going home): put down whatever keg we're carrying and let go of our claims.</summary>
        private void DropKeg()
        {
            if (_carryingKeg)
            {
                _carryingKeg = false;
                var spawner = _kegSocket != null ? _kegSocket : AnySocket();
                if (spawner != null) spawner.ServerSpawnKeg(_kegDrink, _kegPints, transform.position + transform.forward * 0.6f + Vector3.up * 0.4f);
            }
            if (_kegSocket != null) ClaimedSockets.Remove(_kegSocket);
            if (_kegTarget != null) ClaimedKegs.Remove(_kegTarget);
            _kegSocket = null;
            _kegTarget = null;
            _kegCage = null;
        }

        private EmptiesCage NearestCage()
        {
            EmptiesCage best = null;
            float bestDistance = float.MaxValue;
            foreach (var c in EmptiesCage.All)
            {
                if (c == null) continue;
                float d = HorizontalDistance(c.transform.position);
                if (d < bestDistance) { best = c; bestDistance = d; }
            }
            return best;
        }

        private static KegSocket AnySocket()
        {
            foreach (var s in KegSocket.All) if (s != null && s.IsSpawned) return s;
            return null;
        }
    }
}
