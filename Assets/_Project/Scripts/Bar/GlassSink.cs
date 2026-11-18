using BarOwner.Day;
using BarOwner.Economy;
using BarOwner.Interaction;
using BarOwner.Player;
using Unity.Netcode;
using UnityEngine;

namespace BarOwner.Bar
{
    /// <summary>
    /// The glass-washing sink behind the bar, and the pub's glass stock.
    ///
    /// The pub owns a fixed number of pint glasses. They're either clean on the rack, out in the pub
    /// (in someone's hand, full, or an empty on a table), or dirty in this sink. Customers leave dirty
    /// empties; collect them, drop them in here, hold [E] to spray them clean (they come out on the
    /// drainer), then put them back on the rack. Run out of clean glasses and nobody gets served.
    /// Staff do the same: collect empties into the sink and wash up when it's quiet.
    /// </summary>
    public class GlassSink : NetworkBehaviour, IHoldInteractable
    {
        public static GlassSink Instance { get; private set; }

        [SerializeField] private NetworkObject glassPrefab;
        [SerializeField, Tooltip("Where washed glasses come out to drain.")] private Transform[] drainerSpots;
        [SerializeField, Tooltip("Where staff stand to wash up.")] private Transform staffSpot;
        [SerializeField] private GameObject sprayVisual;
        [SerializeField] private UnityEngine.UI.Text label;
        [SerializeField] private int startingGlasses = 12;
        [SerializeField, Tooltip("Seconds of spraying per glass.")] private float washSeconds = 1.1f;
        [SerializeField] private int glassBoxSize = 6;
        [SerializeField] private int glassBoxPricePence = 900;

        private readonly NetworkVariable<int> _owned = new(0);
        private readonly NetworkVariable<int> _clean = new(0);
        private readonly NetworkVariable<int> _dirty = new(0);
        private readonly NetworkVariable<bool> _spraying = new(false);

        private readonly System.Collections.Generic.HashSet<ulong> _washers = new();
        private readonly System.Collections.Generic.HashSet<Object> _staffWashers = new();

        /// <summary>How many staff are at the sink washing up right now.</summary>
        public int StaffWashers => _staffWashers.Count;

        /// <summary>SERVER: a member of staff starts/stops washing (turns the spray on for everyone to see).</summary>
        public void ServerSetStaffWashing(Object who, bool washing)
        {
            if (!IsServer || who == null) return;
            if (washing) _staffWashers.Add(who);
            else _staffWashers.Remove(who);
        }
        private float _washProgress;

        /// <summary>Clean glasses on the rack.</summary>
        public int Clean => _clean.Value;
        /// <summary>Dirty glasses waiting in the sink.</summary>
        public int Dirty => _dirty.Value;
        /// <summary>Every glass the pub owns, wherever it is.</summary>
        public int Owned => _owned.Value;
        public int GlassBoxSize => glassBoxSize;
        public int GlassBoxPricePence => glassBoxPricePence;
        public Vector3 StaffPosition => staffSpot != null ? staffSpot.position : transform.position;

        public override void OnNetworkSpawn()
        {
            Instance = this;
            if (IsServer)
            {
                _owned.Value = startingGlasses;
                _clean.Value = startingGlasses;
            }
            _spraying.OnValueChanged += OnSprayChanged;
            if (sprayVisual != null) sprayVisual.SetActive(_spraying.Value);
        }

        public override void OnNetworkDespawn()
        {
            _spraying.OnValueChanged -= OnSprayChanged;
            if (Instance == this) Instance = null;
        }

        // ---------------------------------------------------------------- stock (server)

        /// <summary>SERVER: take a clean glass off the rack. False = none left.</summary>
        public bool ServerTakeClean()
        {
            if (!IsServer || _clean.Value <= 0) return false;
            _clean.Value--;
            return true;
        }

        public void ServerAddClean() { if (IsServer) _clean.Value++; }
        public void ServerAddDirty() { if (IsServer) _dirty.Value++; }

        /// <summary>SERVER: a glass got smashed or lost.</summary>
        public void ServerLoseGlass()
        {
            if (IsServer) _owned.Value = Mathf.Max(0, _owned.Value - 1);
        }

        /// <summary>
        /// SERVER: a member of staff washes one glass. It comes out on the drainer like anyone else's
        /// (they rack it next); if the drainer's full it goes straight onto the rack.
        /// </summary>
        public bool ServerStaffWashOne()
        {
            if (!IsServer || _dirty.Value <= 0) return false;
            _dirty.Value--;
            Transform spot = FreeDrainerSpot();
            if (spot != null && glassPrefab != null)
            {
                NetworkObject glass = Instantiate(glassPrefab, spot.position, spot.rotation);
                glass.DontDestroyWithOwner = true;
                glass.Spawn();
            }
            else _clean.Value++;
            return true;
        }

        /// <summary>SERVER (loading a save): everything's clean and racked at the start of the day.</summary>
        public void ServerSetOwned(int owned)
        {
            if (!IsServer || owned <= 0) return;
            _owned.Value = owned;
            _clean.Value = owned;
            _dirty.Value = 0;
        }

        /// <summary>SERVER: overnight, the cleaner racks whatever was left in the sink and lying about.</summary>
        public void ServerOvernightTidy()
        {
            if (!IsServer) return;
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
                DayClock.Instance?.ServerAnnounce($"Can't afford a box of glasses ({Money.Format(glassBoxPricePence)})", 3f);
                return;
            }
            PubLedger.Instance?.ServerRecordDecorPurchase(glassBoxPricePence);
            _owned.Value += glassBoxSize;
            _clean.Value += glassBoxSize;
            DayClock.Instance?.ServerAnnounce($"{glassBoxSize} new glasses on the rack ({_owned.Value} in total)", 2.5f);
        }

        // ---------------------------------------------------------------- players

        public string GetPrompt(PlayerInteractor interactor)
        {
            if (!IsSpawned) return null;
            var held = interactor.Held != null ? interactor.Held.GetComponent<PintGlass>() : null;
            if (held != null) return held.IsEmpty ? "Put the glass in the sink" : "Tip it out and put it in the sink";
            if (interactor.Held != null) return "~Sink (hands full)";
            if (_dirty.Value <= 0) return "~Sink: nothing to wash";
            if (!HasFreeDrainerSpot()) return "~Drainer's full: put the clean glasses on the rack";
            return $"Wash glasses ({_dirty.Value} dirty)";
        }

        public void Interact(PlayerInteractor interactor) { } // hold-to-use: see HoldStart

        public void HoldStart(PlayerInteractor interactor)
        {
            var held = interactor.Held != null ? interactor.Held.GetComponent<PintGlass>() : null;
            if (held != null) PutInRpc(held.NetworkObject);
            else if (interactor.Held == null) StartWashRpc();
        }

        public void HoldEnd(PlayerInteractor interactor) => StopWashRpc();

        [Rpc(SendTo.Server)]
        private void PutInRpc(NetworkObjectReference glassRef, RpcParams rpcParams = default)
        {
            if (!glassRef.TryGet(out NetworkObject obj)) return;
            var glass = obj.GetComponent<PintGlass>();
            if (glass == null || glass.Grabbable.HolderId != rpcParams.Receive.SenderClientId) return;
            if (Vector3.Distance(obj.transform.position, transform.position) > 3f) return;
            obj.Despawn();
            _dirty.Value++;
        }

        [Rpc(SendTo.Server)]
        private void StartWashRpc(RpcParams rpcParams = default) => _washers.Add(rpcParams.Receive.SenderClientId);

        [Rpc(SendTo.Server)]
        private void StopWashRpc(RpcParams rpcParams = default) => _washers.Remove(rpcParams.Receive.SenderClientId);

        private void Update()
        {
            if (label != null)
                label.text = _dirty.Value > 0 ? $"{_dirty.Value} dirty" : "";

            if (!IsServer || !IsSpawned) return;
            _staffWashers.RemoveWhere(w => w == null);
            bool washing = _washers.Count > 0 && _dirty.Value > 0 && HasFreeDrainerSpot();
            bool spray = washing || _staffWashers.Count > 0;
            if (_spraying.Value != spray) _spraying.Value = spray;
            if (!washing) { _washProgress = 0f; return; }

            _washProgress += Time.deltaTime;
            if (_washProgress < washSeconds) return;
            _washProgress = 0f;

            Transform spot = FreeDrainerSpot();
            if (spot == null || glassPrefab == null) return;
            _dirty.Value--;
            NetworkObject glass = Instantiate(glassPrefab, spot.position, spot.rotation);
            glass.DontDestroyWithOwner = true;
            glass.Spawn();
        }

        private bool HasFreeDrainerSpot() => FreeDrainerSpot() != null;

        private Transform FreeDrainerSpot()
        {
            if (drainerSpots == null) return null;
            foreach (var spot in drainerSpots)
            {
                if (spot == null) continue;
                bool taken = false;
                foreach (var g in PintGlass.All)
                    if (g != null && Vector3.Distance(g.transform.position, spot.position) < 0.09f) { taken = true; break; }
                if (!taken) return spot;
            }
            return null;
        }

        private void OnSprayChanged(bool previous, bool current)
        {
            if (sprayVisual != null) sprayVisual.SetActive(current);
        }
    }
}
