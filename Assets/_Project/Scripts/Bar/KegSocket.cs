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
        [SerializeField, Tooltip("The drink this line is plumbed for.")] private DrinkType line = DrinkType.Lager;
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

        private MaterialPropertyBlock _props;

        public DrinkType Line => line;
        public bool IsConnected => _connected.Value;
        public float Pints => _pints.Value;
        public bool HasBeer => _connected.Value && _pints.Value > 0.01f;

        private void Awake() => _props = new MaterialPropertyBlock();

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            _connected.OnValueChanged += OnConnectedChanged;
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
        }

        /// <summary>SERVER (loading a save): set what's plugged in.</summary>
        public void ServerSetState(bool connected, float pints)
        {
            if (!IsServer) return;
            _connected.Value = connected;
            _pints.Value = connected ? Mathf.Clamp(pints, 0f, Keg.Capacity) : 0f;
        }

        /// <summary>SERVER: take up to <paramref name="amount"/> pints from the keg. Returns what came out.</summary>
        public float ServerDrain(float amount)
        {
            if (!IsServer || !_connected.Value) return 0f;
            float taken = Mathf.Min(amount, _pints.Value);
            _pints.Value -= taken;
            return taken;
        }

        // ---------------------------------------------------------------- IInteractable (local)

        public string GetPrompt(PlayerInteractor interactor)
        {
            if (!IsSpawned) return null;
            string name = Drinks.Name(line);
            var heldKeg = interactor.Held != null ? interactor.Held.GetComponent<Keg>() : null;

            if (_connected.Value)
            {
                string status = HasBeer ? Loc.F("{0}/{1:0} pints", Mathf.FloorToInt(_pints.Value), Keg.Capacity) : Loc.T("EMPTY");
                return interactor.Held == null ? Loc.F("Unplug {0} keg ({1})", name, status) : Loc.F("~{0} line: {1}", name, status);
            }

            if (heldKeg == null) return Loc.F("~{0} line: no keg plugged in", name);
            if (heldKeg.Drink != line) return Loc.F("~This line is for {0}, not {1}", name, Drinks.Name(heldKeg.Drink));
            return Loc.F("Plug in {0}", heldKeg.Describe());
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
            if (keg == null || keg.Drink != line) return;
            if (keg.Grabbable.HolderId != rpcParams.Receive.SenderClientId) return;
            if (Vector3.Distance(keg.transform.position, transform.position) > connectRange) return;

            _pints.Value = keg.Pints;
            _connected.Value = true;
            kegObject.Despawn();
        }

        /// <summary>
        /// SERVER (a porter changing the keg): whatever's plugged in pops out at the pop-out point as a loose keg
        /// (returned so they can take the empty to the cage), and the keg they brought is plugged in.
        /// </summary>
        public Keg ServerSwapIn(float pints)
        {
            if (!IsServer) return null;
            Keg old = null;
            if (_connected.Value) old = ServerSpawnKeg(line, _pints.Value, popOutPoint != null ? popOutPoint.position : transform.position);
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
            kegObject.GetComponent<Keg>().ServerSetContents(line, _pints.Value);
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
            KegVisuals.Paint(connectedBand, line, _props);
        }
    }
}
