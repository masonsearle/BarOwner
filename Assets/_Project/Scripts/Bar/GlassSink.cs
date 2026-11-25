using BarOwner.Day;
using BarOwner.Economy;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Bar
{
    /// <summary>
    /// The pub's glass stock (one per pub, no visuals). The pub owns a fixed number of pint glasses:
    /// clean on the rack, out in the pub (in a hand, full, or an empty on a table), or dirty in a sink.
    /// The washing itself happens at the sinks you place on the bar (<see cref="SinkFixture"/>);
    /// glasses come off the rack(s) (<see cref="GlassRack"/>). Run out of clean glasses and nobody
    /// gets served.
    /// </summary>
    public class GlassSink : NetworkBehaviour
    {
        public static GlassSink Instance { get; private set; }

        [SerializeField] private NetworkObject glassPrefab;
        [SerializeField] private int startingGlasses = 12;
        [SerializeField] private int glassBoxSize = 6;
        [SerializeField] private int glassBoxPricePence = 900;

        private readonly NetworkVariable<int> _owned = new(0);
        private readonly NetworkVariable<int> _clean = new(0);
        private readonly NetworkVariable<int> _dirty = new(0);

        /// <summary>Clean glasses on the rack.</summary>
        public int Clean => _clean.Value;
        /// <summary>Dirty glasses waiting in the sink(s).</summary>
        public int Dirty => _dirty.Value;
        /// <summary>Every glass the pub owns, wherever it is.</summary>
        public int Owned => _owned.Value;
        public int GlassBoxSize => glassBoxSize;
        public int GlassBoxPricePence => glassBoxPricePence;
        public NetworkObject GlassPrefab => glassPrefab;

        /// <summary>How many staff are washing up right now (at any sink).</summary>
        public int StaffWashers
        {
            get
            {
                int n = 0;
                foreach (var s in SinkFixture.All) if (s != null) n += s.StaffWashers;
                return n;
            }
        }

        public override void OnNetworkSpawn()
        {
            Instance = this;
            if (IsServer)
            {
                _owned.Value = startingGlasses;
                _clean.Value = startingGlasses;
            }
        }

        public override void OnNetworkDespawn()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>SERVER: take a clean glass off the rack. False = none left.</summary>
        public bool ServerTakeClean()
        {
            if (!IsServer || _clean.Value <= 0) return false;
            _clean.Value--;
            return true;
        }

        public void ServerAddClean() { if (IsServer) _clean.Value++; }
        public void ServerAddDirty() { if (IsServer) _dirty.Value++; }

        /// <summary>SERVER: one dirty glass has been washed (the sink puts it on its drainer or the rack).</summary>
        public bool ServerTakeDirty()
        {
            if (!IsServer || _dirty.Value <= 0) return false;
            _dirty.Value--;
            return true;
        }

        /// <summary>SERVER: a glass got smashed or lost.</summary>
        public void ServerLoseGlass()
        {
            if (IsServer) _owned.Value = Mathf.Max(0, _owned.Value - 1);
        }

        /// <summary>SERVER (loading a save): everything's clean and racked at the start of the day.</summary>
        public void ServerSetOwned(int owned)
        {
            if (!IsServer || owned <= 0) return;
            _owned.Value = owned;
            _clean.Value = owned;
            _dirty.Value = 0;
        }

        /// <summary>
        /// SERVER: after closing. With a night cleaner (an upgrade, paid nightly) everything's washed, racked,
        /// mopped and scrubbed by morning; without one, whatever you left is still there tomorrow.
        /// </summary>
        public void ServerOvernightTidy()
        {
            if (!IsServer) return;
            if (!Building.ExpansionManager.IsUnlocked(Building.ExpansionId.NightCleaner)) return;
            BarTill.Instance?.ServerTrySpend(Building.Expansions.NightCleanerFeePence, transform.position, allowOverdraft: true);
            PubLedger.Instance?.ServerRecordBuildingWork(Building.Expansions.NightCleanerFeePence);
            foreach (var spill in Spill.All.ToArray()) if (spill != null && spill.IsSpawned) spill.NetworkObject.Despawn();
            foreach (var toilet in Building.ToiletCubicle.All) if (toilet != null && toilet.IsSpawned) toilet.ServerResetMess();
            int stillHeld = 0;
            foreach (var g in PintGlass.All.ToArray())
            {
                if (g == null || !g.IsSpawned) continue;
                if (g.Grabbable.IsHeld) { stillHeld++; continue; }
                g.NetworkObject.Despawn();
            }
            _dirty.Value = 0;
            _clean.Value = Mathf.Max(0, _owned.Value - stillHeld);
        }

        [Rpc(SendTo.Server)]
        public void RequestBuyGlassesRpc()
        {
            var till = BarTill.Instance;
            if (till == null || !till.ServerTrySpend(glassBoxPricePence, transform.position))
            {
                DayClock.Instance?.ServerAnnounce(Loc.F("Can't afford a box of glasses ({0})", Money.Format(glassBoxPricePence)), 3f);
                return;
            }
            PubLedger.Instance?.ServerRecordDecorPurchase(glassBoxPricePence);
            _owned.Value += glassBoxSize;
            _clean.Value += glassBoxSize;
            DayClock.Instance?.ServerAnnounce(Loc.F("{0} new glasses on the rack ({1} in total)", glassBoxSize, _owned.Value), 2.5f);
        }
    }
}
