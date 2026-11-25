using System;
using System.Collections.Generic;
using BarOwner.Bar;
using BarOwner.Customers;
using BarOwner.Day;
using BarOwner.Economy;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Building
{
    /// <summary>
    /// Which parts of the building are open. You start in the snug (plus the cellar, corridor and a
    /// cupboard of an office); everything else is boarded up until you pay for the work from the
    /// builder's board in the office. Unlocking flips each <see cref="ExpansionArea"/> on every
    /// client and makes the server rebuild the NavMesh so customers can use the new space.
    /// </summary>
    public class ExpansionManager : NetworkBehaviour
    {
        public static ExpansionManager Instance { get; private set; }

        /// <summary>Fires on every client when the set of open areas changes.</summary>
        public static event Action Changed;

        private readonly NetworkVariable<int> _unlocked = new(0);

        public int UnlockedMask => _unlocked.Value;

        public override void OnNetworkSpawn()
        {
            Instance = this;
            _unlocked.OnValueChanged += OnUnlockedChanged;
            ApplyAll();
            Changed?.Invoke(); // a joining client gets the land state it's been sent (walls between owned plots down)
        }

        public override void OnNetworkDespawn()
        {
            _unlocked.OnValueChanged -= OnUnlockedChanged;
            if (Instance == this) Instance = null;
        }

        /// <summary>True if this area is open. Works before the network starts too (everything locked).</summary>
        public static bool IsUnlocked(ExpansionId id) =>
            id == ExpansionId.Laptop // the office laptop comes with the pub now (it runs everything)
            || Instance != null && (Instance._unlocked.Value & (1 << (int)id)) != 0;

        /// <summary>Why you can't buy it yet, or null if you can.</summary>
        public string BlockReason(ExpansionId id)
        {
            if (IsUnlocked(id)) return Loc.T("already done");
            if (!Day.Progression.Has(Day.Feature.Upgrades)) return Day.Progression.LockedText(Day.Feature.Upgrades).ToLowerInvariant();
            var needs = Expansions.Requires(id);
            if (needs.HasValue && !IsUnlocked(needs.Value)) return Loc.F("needs the {0} first", Expansions.Name(needs.Value));
            float rep = PubLedger.Instance != null ? PubLedger.Instance.Reputation : 0f;
            if (rep + 0.001f < Expansions.ReputationNeeded(id)) return Loc.F("needs reputation {0:0.0}", Expansions.ReputationNeeded(id));
            return null;
        }

        [Rpc(SendTo.Server)]
        public void RequestBuyRpc(ExpansionId id)
        {
            string reason = BlockReason(id);
            if (reason != null)
            {
                DayClock.Instance?.ServerAnnounce(Loc.F("Can't build the {0}: {1}", Expansions.Name(id), reason), 3f);
                return;
            }

            int price = Expansions.PricePence(id);
            if (BarTill.Instance == null || !BarTill.Instance.ServerTrySpend(price, transform.position))
            {
                DayClock.Instance?.ServerAnnounce(Loc.F("The builders want {0} for the {1}", Money.Format(price), Expansions.Name(id)), 3f);
                return;
            }

            PubLedger.Instance?.ServerRecordBuildingWork(price);
            _unlocked.Value |= 1 << (int)id;
            DayClock.Instance?.ServerAnnounce(Loc.F("The builders have been in: {0} is open!", Expansions.Name(id)), 4f);
        }

        public void ServerSetUnlockedMask(int mask)
        {
            if (IsServer) _unlocked.Value = mask;
        }

        private void OnUnlockedChanged(int previous, int current)
        {
            ApplyAll();
            Changed?.Invoke();
            if (IsServer) CustomerDirector.Instance?.ServerRebuildNavMesh();
        }

        private void ApplyAll()
        {
            foreach (var area in ExpansionArea.All)
                if (area != null) area.Apply(IsUnlocked(area.Id));
        }
    }
}
