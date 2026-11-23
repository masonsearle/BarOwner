using BarOwner.Bar;
using BarOwner.Economy;
using UnityEngine;

namespace BarOwner.Staff
{
    /// <summary>
    /// Staff and the till: when they serve someone (a pint or food) the customer hands them the money, and before
    /// their next job they step over to the nearest till and ring it up (the drawer pops, the Till_Ring clip plays).
    /// No till built: it goes straight in. Interrupted or going home: it goes in anyway, nothing's lost.
    /// (Light-fingered staff have already skimmed their bit when they took it.)
    /// </summary>
    public partial class StaffWorker
    {
        private int _cashToRing;
        private TillRegister _till;
        private float _ringDoneAt;

        /// <summary>SERVER: a customer's just paid them.</summary>
        public void ServerTakeCash(int pence)
        {
            if (pence <= 0) return;
            _cashToRing += pence;
            OneShotRpc(1); // reaches over and takes it (Take_Cash)
        }

        /// <summary>Cash in hand and a till to put it in? Go and ring it up.</summary>
        private bool TryRingUp()
        {
            if (_cashToRing <= 0) return false;
            var till = TillRegister.Nearest(transform.position);
            if (till == null) { BankCash(); return false; }
            _till = till;
            _ringDoneAt = 0f;
            _task = Task.RingUp;
            MoveTo(till.StaffPoint);
            return true;
        }

        private void UpdateRingUp()
        {
            if (_till == null || !_till.IsSpawned) { BankCash(); _till = null; _task = Task.None; return; }
            if (HorizontalDistance(_till.StaffPoint) > 0.8f && !Arrived(0.4f)) return;
            FaceTowards(_till.transform.position - transform.position);
            if (_ringDoneAt <= 0f) { _ringDoneAt = Time.time + 0.9f / MoraleFactor; return; }
            if (Time.time < _ringDoneAt) return;
            _till.ServerStaffRingUp(_cashToRing);
            _cashToRing = 0;
            _till = null;
            _ringDoneAt = 0f;
            _task = Task.None;
            _nextThinkAt = Time.time;
        }

        /// <summary>Straight into the pub's money (no till, interrupted, going home).</summary>
        private void BankCash()
        {
            if (_cashToRing > 0) BarTill.Instance?.ServerDeposit(_cashToRing, transform.position + Vector3.up * 1.6f);
            _cashToRing = 0;
        }

        /// <summary>At the till with the drawer open (for the Till_Ring clip).</summary>
        private bool RingingUp => _task == Task.RingUp && _ringDoneAt > 0f;
    }
}
