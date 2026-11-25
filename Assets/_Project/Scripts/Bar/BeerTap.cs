using BarOwner.Audio;
using BarOwner.Interaction;
using BarOwner.Player;
using BarOwner.Staff;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Bar
{
    /// <summary>
    /// Hold Interact on the tap to pour. The SERVER does the pouring: each frame it fills the target
    /// glass, which is (1) a glass the pouring player is holding near the tap, or (2) a glass sitting
    /// under the spout on the drip tray. Everyone sees the stream and the handle pulled.
    /// </summary>
    public class BeerTap : NetworkBehaviour, IHoldInteractable, IHandPose, IHandSupport
    {
        // The player's hand grips the top of the handle and pulls it.
        public HandAction HandAction => HandAction.Pull;
        public bool TryGetHandPoint(out Vector3 point)
        {
            point = handle != null ? handle.position + handle.up * 0.13f : transform.position + Vector3.up * 0.5f;
            return true;
        }

        // The other hand steadies a glass stood on the drip tray while you pull.
        public bool TryGetSupportPoint(out Vector3 point)
        {
            Vector3 spoutPos = spout != null ? spout.position : transform.position;
            point = default;
            float best = float.MaxValue;
            foreach (var glass in PintGlass.All)
            {
                if (glass == null || !glass.IsSpawned || glass.Grabbable.IsHeld) continue;
                Vector3 offset = glass.transform.position - spoutPos;
                if (new Vector2(offset.x, offset.z).magnitude > trayRadius || offset.y >= 0f || offset.y <= -0.45f) continue;
                if (offset.sqrMagnitude < best) { best = offset.sqrMagnitude; point = glass.transform.position; }
            }
            return best < float.MaxValue;
        }

        private const ulong Nobody = ulong.MaxValue;
        private const ulong StaffPourer = ulong.MaxValue - 1;

        /// <summary>Every spawned tap (staff look up the one for a drink).</summary>
        public static readonly System.Collections.Generic.List<BeerTap> All = new();

        /// <summary>Sitting on a tap's drip tray (waiting to be poured), not a customer's empty.</summary>
        public static bool OnAnyTray(Vector3 p)
        {
            foreach (var t in All)
                if (t != null && (t.TrayPoint - p).sqrMagnitude < 0.12f * 0.12f) return true;
            return false;
        }

        /// <summary>Where a glass stands on the drip tray under the spout (same spot staff use).</summary>
        public Vector3 TrayPoint => trayGlass != null ? trayGlass.transform.position
            : (spout != null ? spout.position : transform.position) + Vector3.down * 0.3f;

        [SerializeField] private DrinkType drink = DrinkType.Lager;
        [SerializeField] private Transform spout;
        [SerializeField] private Transform handle;
        [SerializeField] private GameObject stream;
        [SerializeField, Tooltip("The cellar coupler feeding this tap. Empty = the cellar line for this drink.")]
        private KegSocket socket;

        /// <summary>The cellar line for this tap's drink (taps are placed in build mode, the cellar's fixed).</summary>
        private KegSocket keg
        {
            get
            {
                if (socket == null) socket = KegSocket.All.Find(s => s != null && s.Line == drink);
                return socket;
            }
        }

        /// <summary>Where staff stand to pour at this tap (behind the bar piece it sits on).</summary>
        public Vector3 StaffPoint => TryGetComponent(out BarFixture fixture) ? fixture.StaffPoint : transform.position;

        [Header("Staff pouring (glass stood on the drip tray)")]
        [SerializeField] private GameObject trayGlass;
        [SerializeField] private Transform trayLiquid;
        [SerializeField] private Renderer trayLiquidRenderer;

        [Header("Pouring")]
        [SerializeField, Tooltip("Pints per second.")] private float pourRate = 0.22f;
        [SerializeField, Tooltip("A held glass this close to the spout gets filled.")] private float heldGlassRange = 1.6f;
        [SerializeField, Tooltip("A glass this close to the spout's drip point gets filled.")] private float trayRadius = 0.12f;
        [SerializeField, Tooltip("Safety: stop pouring after this long even if nobody let go.")] private float maxPourSeconds = 20f;

        private readonly NetworkVariable<ulong> _pourer = new(Nobody);
        private readonly NetworkVariable<float> _trayFill = new(0f);
        private MaterialPropertyBlock _props;

        private float _pourStartedAt;
        private StaffWorker _staffPourer;
        private float _spilt; // server-side running total; becomes "waste" in the M5 end-of-day report

        public DrinkType Drink => drink;
        public bool IsPouring => _pourer.Value != Nobody;
        public bool HasBeer => keg == null || keg.HasBeer;

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            _props ??= new MaterialPropertyBlock();
            _pourer.OnValueChanged += OnPourerChanged;
            _trayFill.OnValueChanged += OnTrayFillChanged;
            ApplyVisuals();
            if (IsServer) NetworkManager.OnClientDisconnectCallback += OnClientDisconnected;
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            _pourer.OnValueChanged -= OnPourerChanged;
            _trayFill.OnValueChanged -= OnTrayFillChanged;
            if (IsServer && NetworkManager != null) NetworkManager.OnClientDisconnectCallback -= OnClientDisconnected;
        }

        // ---------------------------------------------------------------- IHoldInteractable (local)

        public string GetPrompt(PlayerInteractor interactor)
        {
            if (!IsSpawned) return null;
            string name = Drinks.Name(drink);
            if (keg != null && !keg.IsConnected) return Loc.F("~{0}: no keg connected. Plug one in down in the cellar", name);
            if (keg != null && !keg.HasBeer) return Loc.F("~{0}: *sputter* The keg's empty. Change it in the cellar", name);
            if (_pourer.Value == StaffPourer) return Loc.F("~{0} (staff are pouring)", name);
            if (IsPouring && _pourer.Value != NetworkManager.LocalClientId) return Loc.F("~{0} (someone's pouring)", name);
            string price = Economy.PubLedger.Instance != null ? Money.Format(Economy.PubLedger.Instance.PricePence(drink)) : "";
            string left = keg != null ? Loc.F("   ({0} · {1} pints left)", price, Mathf.FloorToInt(keg.Pints)) : "";
            return Loc.F("to pour {0}{1}", name, left);
        }

        public void Interact(PlayerInteractor interactor) { } // pouring is hold-only

        public void HoldStart(PlayerInteractor interactor) => StartPourRpc();
        public void HoldEnd(PlayerInteractor interactor) => StopPourRpc();

        // ---------------------------------------------------------------- server

        [Rpc(SendTo.Server)]
        private void StartPourRpc(RpcParams rpcParams = default)
        {
            if (IsPouring || (keg != null && !keg.HasBeer)) return;
            _pourer.Value = rpcParams.Receive.SenderClientId;
            _pourStartedAt = Time.time;
        }

        [Rpc(SendTo.Server)]
        private void StopPourRpc(RpcParams rpcParams = default)
        {
            if (_pourer.Value == rpcParams.Receive.SenderClientId) _pourer.Value = Nobody;
        }

        /// <summary>SERVER: a member of staff pulls this tap into the glass in their hand. False if busy/dry.</summary>
        public bool ServerStartStaffPour(StaffWorker staff)
        {
            if (!IsServer || IsPouring || !HasBeer || staff == null) return false;
            _staffPourer = staff;
            _trayFill.Value = 0f;
            _pourer.Value = StaffPourer;
            _pourStartedAt = Time.time;
            return true;
        }

        public void ServerStopStaffPour(StaffWorker staff)
        {
            if (!IsServer || _staffPourer != staff || _pourer.Value != StaffPourer) return;
            _staffPourer = null;
            _pourer.Value = Nobody;
        }

        public bool IsStaffPouringFor(StaffWorker staff) => _pourer.Value == StaffPourer && _staffPourer == staff;

        private void OnClientDisconnected(ulong clientId)
        {
            if (_pourer.Value == clientId) _pourer.Value = Nobody;
        }

        private void Update()
        {
            if (!IsServer || !IsPouring) return;

            if (Time.time - _pourStartedAt > maxPourSeconds)
            {
                _pourer.Value = Nobody;
                return;
            }

            float amount = pourRate * Time.deltaTime;
            bool staffPour = _pourer.Value == StaffPourer;
            if (staffPour)
            {
                if (_staffPourer == null || !_staffPourer.IsSpawned || _staffPourer.GlassIsFull)
                {
                    _staffPourer = null;
                    _pourer.Value = Nobody;
                    return;
                }
                amount *= _staffPourer.PourRateMultiplier;
            }

            if (keg != null)
            {
                amount = keg.ServerDrain(amount);
                if (amount <= 0f)
                {
                    _staffPourer = null;
                    _pourer.Value = Nobody; // ran dry mid-pour
                    return;
                }
            }

            if (staffPour)
            {
                _staffPourer.ServerAddToGlass(drink, amount);
                _trayFill.Value = _staffPourer.GlassFill;
                return;
            }

            PintGlass target = FindTarget(_pourer.Value);
            if (target != null) _spilt += target.ServerAddDrink(drink, amount);
            else _spilt += amount;
        }

        private PintGlass FindTarget(ulong pourer)
        {
            Vector3 spoutPos = spout != null ? spout.position : transform.position;
            PintGlass best = null;
            float bestDistance = float.MaxValue;

            foreach (var glass in PintGlass.All)
            {
                if (glass == null || !glass.IsSpawned) continue;
                float distance = Vector3.Distance(glass.transform.position, spoutPos);

                // 1) The glass in the pourer's hand wins if it's near enough.
                if (glass.Grabbable.HolderId == pourer && distance <= heldGlassRange) return glass;

                // 2) Otherwise the closest unheld glass on the drip tray, roughly under the spout.
                if (glass.Grabbable.IsHeld) continue;
                Vector3 offset = glass.transform.position - spoutPos;
                bool underSpout = new Vector2(offset.x, offset.z).magnitude <= trayRadius && offset.y < 0f && offset.y > -0.45f;
                if (underSpout && distance < bestDistance)
                {
                    best = glass;
                    bestDistance = distance;
                }
            }

            return best;
        }

        // ---------------------------------------------------------------- visuals (everyone)

        private void OnPourerChanged(ulong previous, ulong current) => ApplyVisuals();
        private void OnTrayFillChanged(float previous, float current) => ApplyVisuals();

        private AudioSource _pourLoop;
        private bool _soundPouring;

        private void ApplyVisuals()
        {
            bool pouring = IsPouring;
            if (stream != null) stream.SetActive(pouring);
            // The handle clunks and the beer runs.
            if (pouring != _soundPouring)
            {
                _soundPouring = pouring;
                Sfx.At(Sfx.TapPull, transform.position + Vector3.up * 0.3f, pouring ? 0.7f : 0.45f, 0.08f, 14f);
                if (_pourLoop == null && pouring) _pourLoop = Sfx.Loop(Sfx.PourLoop, stream != null ? stream.transform : transform, 0.55f, 12f);
            }
            Sfx.SetPlaying(_pourLoop, pouring && HasBeer);
            if (handle != null) handle.localRotation = Quaternion.Euler(pouring ? -35f : 0f, 0f, 0f);

            // Staff stand the glass on the drip tray while it fills.
            bool staffGlass = _pourer.Value == StaffPourer;
            if (trayGlass != null) trayGlass.SetActive(staffGlass);
            if (staffGlass && trayLiquid != null)
            {
                float height = 2f * _trayFill.Value * 0.96f;
                bool show = height > 0.01f;
                trayLiquid.gameObject.SetActive(show);
                if (show)
                {
                    trayLiquid.localScale = new Vector3(0.86f, height * 0.5f, 0.86f);
                    trayLiquid.localPosition = new Vector3(0f, -0.98f + height * 0.5f, 0f);
                    if (trayLiquidRenderer != null)
                    {
                        _props ??= new MaterialPropertyBlock();
                        trayLiquidRenderer.GetPropertyBlock(_props);
                        _props.SetColor("_BaseColor", Drinks.LiquidColour(drink));
                        trayLiquidRenderer.SetPropertyBlock(_props);
                    }
                }
            }
        }
    }
}
