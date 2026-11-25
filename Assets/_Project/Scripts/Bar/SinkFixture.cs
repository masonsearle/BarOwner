using System.Collections.Generic;
using BarOwner.Interaction;
using BarOwner.Player;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Bar
{
    /// <summary>
    /// A glass-washing sink + drainer that sits on the bar (placed in build mode). Put dirty glasses in,
    /// hold [E] to spray them clean: they come out on the drainer, then go on the rack. Staff wash up
    /// here too. The glass counts themselves live in the pub's stock (<see cref="GlassSink"/>).
    /// </summary>
    public class SinkFixture : NetworkBehaviour, IHoldInteractable, IHandPose
    {
        // The player's hand squeezes the spray nozzle over the basin.
        public HandAction HandAction => HandAction.Spray;
        public bool TryGetHandPoint(out Vector3 point)
        {
            point = SprayTip + Vector3.up * 0.04f;
            return true;
        }

        public static readonly List<SinkFixture> All = new();

        [SerializeField, Tooltip("Where washed glasses come out to drain.")] private Transform[] drainerSpots;
        [SerializeField] private GameObject sprayVisual;
        [SerializeField] private UnityEngine.UI.Text label;
        [SerializeField, Tooltip("Seconds of spraying per glass.")] private float washSeconds = 1.1f;

        private readonly NetworkVariable<bool> _spraying = new(false);
        private readonly HashSet<ulong> _washers = new();
        private readonly HashSet<Object> _staffWashers = new();
        private float _washProgress;

        public int StaffWashers => _staffWashers.Count;
        public Vector3 StaffPosition => TryGetComponent(out BarFixture f) ? f.StaffPoint : transform.position;

        private Transform _sprayPoint;

        /// <summary>The tip of the spray head (art pass 6's SprayPoint; else just above the water).</summary>
        public Vector3 SprayTip => _sprayPoint != null ? _sprayPoint.position
            : sprayVisual != null ? sprayVisual.transform.position + Vector3.up * 0.12f : transform.position + Vector3.up * 0.3f;

        private void Awake()
        {
            // The modelled tap (art pass 6) marks its nozzle with SprayPoint (local +Y = down the water): run the
            // water from there instead of the greybox spot.
            _sprayPoint = FindDeep(transform, "SprayPoint");
            if (_sprayPoint != null && sprayVisual != null)
            {
                const float length = 0.2f;
                Vector3 down = _sprayPoint.up;
                var st = sprayVisual.transform;
                st.position = _sprayPoint.position + down * (length / 2f);
                st.rotation = Quaternion.FromToRotation(Vector3.up, down);
                Vector3 parent = st.parent != null ? st.parent.lossyScale : Vector3.one;
                st.localScale = new Vector3(0.03f / parent.x, length / 2f / parent.y, 0.03f / parent.z);
            }
        }

        private static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t)
            {
                var found = FindDeep(c, name);
                if (found != null) return found;
            }
            return null;
        }

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            _spraying.OnValueChanged += OnSprayChanged;
            if (sprayVisual != null) sprayVisual.SetActive(_spraying.Value);
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            _spraying.OnValueChanged -= OnSprayChanged;
        }

        /// <summary>The nearest sink to a point (staff pick the closest one), or null if the pub hasn't got one.</summary>
        public static SinkFixture Nearest(Vector3 p)
        {
            SinkFixture best = null;
            float bestDistance = float.MaxValue;
            foreach (var s in All)
            {
                if (s == null || !s.IsSpawned) continue;
                float d = Vector3.Distance(s.transform.position, p);
                if (d < bestDistance) { best = s; bestDistance = d; }
            }
            return best;
        }

        // ---------------------------------------------------------------- staff (server)

        public void ServerSetStaffWashing(Object who, bool washing)
        {
            if (!IsServer || who == null) return;
            if (washing) _staffWashers.Add(who);
            else _staffWashers.Remove(who);
        }

        /// <summary>SERVER: a member of staff washes one glass: onto the drainer if there's room, else straight onto the rack.</summary>
        public bool ServerStaffWashOne()
        {
            var stock = GlassSink.Instance;
            if (!IsServer || stock == null || !stock.ServerTakeDirty()) return false;
            if (!SpawnOnDrainer()) stock.ServerAddClean();
            return true;
        }

        // ---------------------------------------------------------------- players

        public string GetPrompt(PlayerInteractor interactor)
        {
            var stock = GlassSink.Instance;
            if (!IsSpawned || stock == null) return null;
            var held = interactor.Held != null ? interactor.Held.GetComponent<PintGlass>() : null;
            if (held != null) return held.IsEmpty ? Loc.T("Put the glass in the sink") : Loc.T("Tip it out and put it in the sink");
            if (interactor.Held != null) return Loc.T("~Sink (hands full)");
            if (stock.Dirty <= 0) return Loc.T("~Sink: nothing to wash");
            if (!DrainerHasRoom()) return Loc.T("~Drainer's full: put the clean glasses on the rack");
            return Loc.F("Wash glasses ({0} dirty)", stock.Dirty);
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
            GlassSink.Instance?.ServerAddDirty();
        }

        [Rpc(SendTo.Server)]
        private void StartWashRpc(RpcParams rpcParams = default) => _washers.Add(rpcParams.Receive.SenderClientId);

        [Rpc(SendTo.Server)]
        private void StopWashRpc(RpcParams rpcParams = default) => _washers.Remove(rpcParams.Receive.SenderClientId);

        private void Update()
        {
            var stock = GlassSink.Instance;
            if (label != null) label.text = stock != null && stock.Dirty > 0 ? $"{stock.Dirty} dirty" : "";

            if (!IsServer || !IsSpawned || stock == null) return;
            _staffWashers.RemoveWhere(w => w == null);
            bool washing = _washers.Count > 0 && stock.Dirty > 0 && DrainerHasRoom();
            bool spray = washing || _staffWashers.Count > 0;
            if (_spraying.Value != spray) _spraying.Value = spray;
            if (!washing) { _washProgress = 0f; return; }

            _washProgress += Time.deltaTime;
            if (_washProgress < washSeconds) return;
            _washProgress = 0f;
            if (!stock.ServerTakeDirty()) return;
            if (!SpawnOnDrainer()) stock.ServerAddClean();
            Day.DayClock.Instance?.ServerReach(Day.Milestone.FirstWash);
        }

        private static readonly List<PintGlass> OnDrainer = new();

        /// <summary>Is this point on this sink's drainer?</summary>
        public bool IsOnDrainer(Vector3 p)
        {
            Vector3 local = transform.InverseTransformPoint(p);
            return local.x > 0.03f && local.x < 0.52f && Mathf.Abs(local.z) < 0.22f && local.y > -0.05f && local.y < 0.3f;
        }

        /// <summary>On any sink's drainer: a washed glass waiting for the rack, not a customer's empty.</summary>
        public static bool OnAnyDrainer(Vector3 p)
        {
            foreach (var s in All) if (s != null && s.IsSpawned && s.IsOnDrainer(p)) return true;
            return false;
        }

        /// <summary>Glasses sitting on this drainer (not being carried).</summary>
        private void CollectDrainerGlasses()
        {
            OnDrainer.Clear();
            foreach (var g in PintGlass.All)
            {
                if (g == null || !g.IsSpawned || g.Grabbable == null || g.Grabbable.IsHeld) continue;
                if (IsOnDrainer(g.transform.position)) OnDrainer.Add(g);
            }
        }

        private bool DrainerHasRoom()
        {
            if (drainerSpots == null || drainerSpots.Length == 0) return false;
            CollectDrainerGlasses();
            return OnDrainer.Count < drainerSpots.Length;
        }

        /// <summary>
        /// SERVER: a freshly washed glass goes on the drainer next to the sink and the ones already there
        /// shuffle along a spot (glasses a player put down stay where they are; the rest move round them).
        /// </summary>
        private bool SpawnOnDrainer()
        {
            var prefab = GlassSink.Instance != null ? GlassSink.Instance.GlassPrefab : null;
            if (prefab == null || !DrainerHasRoom()) return false;

            int n = drainerSpots.Length;
            var taken = new bool[n];
            var movable = new List<PintGlass>();
            foreach (var g in OnDrainer)
            {
                if (g.NetworkObject.OwnerClientId == NetworkManager.ServerClientId) { movable.Add(g); continue; }
                taken[NearestSpot(g.transform.position)] = true; // someone else's: leave it be
            }
            // Keep their order along the drainer (nearest the sink first), so they all shift up one.
            movable.Sort((x, y) => NearestSpot(x.transform.position).CompareTo(NearestSpot(y.transform.position)));

            int newSpot = -1;
            for (int i = 0; i < n && newSpot < 0; i++) if (!taken[i]) newSpot = i;
            if (newSpot < 0) return false;
            taken[newSpot] = true;
            int next = 0;
            foreach (var g in movable)
            {
                while (next < n && taken[next]) next++;
                if (next >= n) break;
                Teleport(g, drainerSpots[next]);
                taken[next] = true;
            }

            NetworkObject glass = Instantiate(prefab, drainerSpots[newSpot].position, drainerSpots[newSpot].rotation);
            glass.DontDestroyWithOwner = true;
            glass.Spawn();
            return true;
        }

        private int NearestSpot(Vector3 p)
        {
            int best = 0;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < drainerSpots.Length; i++)
            {
                if (drainerSpots[i] == null) continue;
                float d = (drainerSpots[i].position - p).sqrMagnitude;
                if (d < bestDistance) { best = i; bestDistance = d; }
            }
            return best;
        }

        private static void Teleport(PintGlass g, Transform spot)
        {
            var body = g.GetComponent<Rigidbody>();
            if (body != null)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                body.position = spot.position;
                body.rotation = spot.rotation;
            }
            g.transform.SetPositionAndRotation(spot.position, spot.rotation);
        }

        private void OnSprayChanged(bool previous, bool current)
        {
            if (sprayVisual != null) sprayVisual.SetActive(current);
        }
    }
}
