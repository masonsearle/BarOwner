using BarOwner.Interaction;
using BarOwner.Player;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Bar
{
    /// <summary>
    /// A keg coupler in the cellar that feeds one tap line. Holds a keg's contents as synced state
    /// (no physics while plugged in). Interact while carrying a keg of the right drink to plug it in;
    /// interact empty-handed to unplug the current one (it pops out as a carryable Keg).
    /// </summary>
    public class KegSocket : NetworkBehaviour, IInteractable
    {
        [SerializeField, Tooltip("Which line this is (Lager = 1, Bitter = 2, Cider = 3: lines are numbered like the starting drinks). Any drink can go on it.")]
        private DrinkType line = DrinkType.Lager;
        [SerializeField] private NetworkObject kegPrefab;
        [SerializeField] private GameObject connectedVisual;
        [SerializeField] private Renderer connectedBand;
        [SerializeField] private Transform popOutPoint;
        [SerializeField] private float connectRange = 3f;
        [SerializeField] private bool startConnectedAndFull = true;

        /// <summary>Every spawned socket (saving/loading).</summary>
        public static readonly System.Collections.Generic.List<KegSocket> All = new();

        private readonly NetworkVariable<bool> _connected = new(false);
        private readonly NetworkVariable<float> _pints = new(0f);
        /// <summary>What's on this line: the keg plugged in, or the last one that was (GDD M27: any drink, any line).</summary>
        private readonly NetworkVariable<DrinkType> _drink = new(DrinkType.None);

        private MaterialPropertyBlock _props;

        /// <summary>The line's number as an id (1–3; the tap with the same number pours from it).</summary>
        public DrinkType Line => line;
        public int LineNumber => (int)line;
        /// <summary>The drink on this line.</summary>
        public DrinkType Drink => _drink.Value != DrinkType.None ? _drink.Value : line;
        public bool IsConnected => _connected.Value;
        public float Pints => _pints.Value;
        public bool HasBeer => _connected.Value && _pints.Value > 0.01f;

        private void Awake() => _props = new MaterialPropertyBlock();

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            _connected.OnValueChanged += OnConnectedChanged;
            _drink.OnValueChanged += OnDrinkChanged;
            if (IsServer && _drink.Value == DrinkType.None) _drink.Value = line;
            if (IsServer && startConnectedAndFull)
            {
                _connected.Value = true;
                _pints.Value = Keg.Capacity;
            }
            Refresh();
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            _connected.OnValueChanged -= OnConnectedChanged;
            _drink.OnValueChanged -= OnDrinkChanged;
        }

        private void OnDrinkChanged(DrinkType previous, DrinkType current) => Refresh();

        /// <summary>SERVER (loading a save): set what's plugged in.</summary>
        public void ServerSetState(bool connected, float pints, DrinkType drink = DrinkType.None)
        {
            if (!IsServer) return;
            if (drink != DrinkType.None) _drink.Value = drink;
            _connected.Value = connected;
            _pints.Value = connected ? Mathf.Clamp(pints, 0f, Keg.Capacity) : 0f;
        }

        private bool _lineRanDry; // SERVER: ran out while open (so plugging a full one in gets a cheer)

        /// <summary>SERVER: take up to <paramref name="amount"/> pints from the keg. Returns what came out.</summary>
        public float ServerDrain(float amount)
        {
            if (!IsServer || !_connected.Value) return 0f;
            float taken = Mathf.Min(amount, _pints.Value);
            _pints.Value -= taken;
            if (_pints.Value <= 0.01f) _lineRanDry = true;
            return taken;
        }

        /// <summary>
        /// SERVER (opening night, tutorial pubs): the lager keg's nearly done, so it runs dry around 21:00 and the
        /// new landlord gets their first keg change while it's busy. Only ever lowers what's left.
        /// </summary>
        public void ServerNearlyEmpty(float pints)
        {
            if (IsServer && _connected.Value && _pints.Value > pints) _pints.Value = pints;
        }

        // ---------------------------------------------------------------- IInteractable (local)

        public string GetPrompt(PlayerInteractor interactor)
        {
            if (!IsSpawned) return null;
            string lineName = Drinks.LineName(line);
            string name = Drinks.Name(Drink);
            var heldKeg = interactor.Held != null ? interactor.Held.GetComponent<Keg>() : null;

            if (_connected.Value)
            {
                string status = HasBeer ? Loc.F("{0}/{1:0} pints", Mathf.FloorToInt(_pints.Value), Keg.Capacity) : Loc.T("EMPTY");
                return interactor.Held == null ? Loc.F("Unplug {0} keg ({1})", name, status) : Loc.F("~{0}: {1}, {2}", lineName, name, status);
            }

            if (heldKeg == null) return Loc.F("~{0}: no keg plugged in", lineName);
            return heldKeg.Drink == Drink ? Loc.F("Plug in {0}", heldKeg.Describe())
                : Loc.F("Plug in {0}: {1} pours it", heldKeg.Describe(), lineName);
        }

        public void Interact(PlayerInteractor interactor)
        {
            var heldKeg = interactor.Held != null ? interactor.Held.GetComponent<Keg>() : null;
            if (_connected.Value && interactor.Held == null) UnplugRpc();
            else if (!_connected.Value && heldKeg != null) PlugInRpc(heldKeg.NetworkObject);
        }

        // ---------------------------------------------------------------- server

        [Rpc(SendTo.Server)]
        private void PlugInRpc(NetworkObjectReference kegRef, RpcParams rpcParams = default)
        {
            if (_connected.Value || !kegRef.TryGet(out NetworkObject kegObject)) return;
            var keg = kegObject.GetComponent<Keg>();
            if (keg == null || keg.Drink == DrinkType.None) return;
            if (keg.Grabbable.HolderId != rpcParams.Receive.SenderClientId) return;
            if (Vector3.Distance(keg.transform.position, transform.position) > connectRange) return;

            bool wasDry = _lineRanDry;
            _pints.Value = keg.Pints;
            _drink.Value = keg.Drink;
            _connected.Value = true;
            kegObject.Despawn();
            _lineRanDry = false;
            // A line coming back after running dry mid-shift: a little cheer (GDD L11 moment).
            if (wasDry && keg.Pints > 0.5f && Day.DayClock.Instance != null && Day.DayClock.Instance.Phase != Day.PubPhase.Closed)
                Day.DayClock.Instance.ServerMoment(Day.Moment.KegBack, transform.position);
        }

        /// <summary>
        /// SERVER (a porter changing the keg): whatever's plugged in pops out at the pop-out point as a loose keg
        /// (returned so they can take the empty to the cage), and the keg they brought is plugged in.
        /// </summary>
        public Keg ServerSwapIn(DrinkType drink, float pints)
        {
            if (!IsServer) return null;
            Keg old = null;
            if (_connected.Value) old = ServerSpawnKeg(Drink, _pints.Value, popOutPoint != null ? popOutPoint.position : transform.position);
            if (drink != DrinkType.None) _drink.Value = drink;
            _pints.Value = Mathf.Clamp(pints, 0f, Keg.Capacity);
            _connected.Value = true;
            return old;
        }

        /// <summary>SERVER: a loose keg of this line's drink (a porter putting one down they were carrying).</summary>
        public Keg ServerSpawnKeg(DrinkType drink, float pints, Vector3 at)
        {
            if (!IsServer || kegPrefab == null) return null;
            NetworkObject kegObject = Instantiate(kegPrefab, at, Quaternion.identity);
            kegObject.DontDestroyWithOwner = true;
            kegObject.Spawn();
            var keg = kegObject.GetComponent<Keg>();
            keg.ServerSetContents(drink, pints);
            return keg;
        }

        [Rpc(SendTo.Server)]
        private void UnplugRpc(RpcParams rpcParams = default)
        {
            if (!_connected.Value || kegPrefab == null) return;
            ulong sender = rpcParams.Receive.SenderClientId;

            Transform at = popOutPoint != null ? popOutPoint : transform;
            NetworkObject kegObject = Instantiate(kegPrefab, at.position, at.rotation);
            kegObject.DontDestroyWithOwner = true;
            kegObject.Spawn();
            kegObject.GetComponent<Keg>().ServerSetContents(Drink, _pints.Value);
            kegObject.GetComponent<Grabbable>().ServerGrantTo(sender); // straight into their arms

            _connected.Value = false;
            _pints.Value = 0f;
        }

        // ---------------------------------------------------------------- visuals

        private void OnConnectedChanged(bool previous, bool current)
        {
            if (current && !previous) Audio.Sfx.At(Audio.Sfx.KegConnect, transform.position + Vector3.up * 0.5f, 0.8f, 0.05f, 16f);
            Refresh();
        }

        private void Refresh()
        {
            if (connectedVisual != null) connectedVisual.SetActive(_connected.Value);
            KegVisuals.Paint(connectedBand, Drink, _props);
        }
    }
}
