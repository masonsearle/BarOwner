using System.Collections.Generic;
using BarOwner.Customers;
using BarOwner.Economy;
using BarOwner.Interaction;
using BarOwner.Player;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Bar
{
    /// <summary>
    /// A glass-door bar fridge behind the bar (GDD M27 phase 2): bottled drinks, stocked by the crate from the laptop.
    /// E with empty hands opens it (the door slides open and a screen lists the bottles); click one and it's in your
    /// hand, then serve it like a pint. E with a bottle puts it back. Staff fetch bottles for bottle orders. The stock is the pub's
    /// (PubLedger), shared across fridges; each fridge adds room for 48 bottles.
    /// </summary>
    public class BarFridge : NetworkBehaviour, IInteractable
    {
        public static readonly List<BarFridge> All = new();

        [SerializeField, Tooltip("Where staff stand to get a bottle out (the staff side).")] private Transform staffPoint;
        [SerializeField, Tooltip("The bottle a player takes out (BeerBottle network prefab).")] private NetworkObject bottlePrefab;
        [SerializeField, Tooltip("Bottles shown behind the glass (switched on with the stock).")] private GameObject[] shelfBottles;

        public NetworkObject BottlePrefab => bottlePrefab;
        public Vector3 StaffPoint => staffPoint != null ? staffPoint.position : transform.position + transform.forward * 0.6f;

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            PubLedger.DrinksChanged += RefreshShelves;
            FindDoors();
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            PubLedger.DrinksChanged -= RefreshShelves;
        }

        private float _nextShelfCheck;

        private void Update()
        {
            if (Time.time < _nextShelfCheck) return;
            _nextShelfCheck = Time.time + 1f;
            RefreshShelves();
        }

        /// <summary>Show about as many bottles behind the glass as the fridge has (share of the pub's stock).</summary>
        private void RefreshShelves()
        {
            if (shelfBottles == null || shelfBottles.Length == 0) return;
            var ledger = PubLedger.Instance;
            int total = ledger != null ? ledger.TotalBottles : 0;
            float share = All.Count > 0 ? total / (float)(All.Count * PubLedger.BottlesPerFridge) : 0f;
            int show = Mathf.CeilToInt(Mathf.Clamp01(share) * shelfBottles.Length);
            for (int i = 0; i < shelfBottles.Length; i++)
                if (shelfBottles[i] != null && shelfBottles[i].activeSelf != i < show) shelfBottles[i].SetActive(i < show);
        }

        // ---------------------------------------------------------------- which bottle

        private static readonly List<DrinkType> Buffer = new();

        /// <summary>The bottle to pour: what someone waiting wants (nearest first), else the one with most stock.</summary>
        public static DrinkType Choose(Vector3 near)
        {
            DrinkType best = DrinkType.None;
            float bestDistance = float.MaxValue;
            foreach (var c in Customer.All)
            {
                if (c == null || !c.IsSpawned) continue;
                var want = c.WantsDrink;
                if (want == DrinkType.None || !Drinks.IsBottled(want) || Drinks.BottlesOf(want) <= 0) continue;
                float d = (c.transform.position - near).sqrMagnitude;
                if (d < bestDistance) { best = want; bestDistance = d; }
            }
            if (best != DrinkType.None) return best;
            int most = 0;
            foreach (var r in Drinks.All)
            {
                if (r.Serve != DrinkServe.Bottle) continue;
                int n = Drinks.BottlesOf(r.Type);
                if (n > most) { most = n; best = r.Type; }
            }
            return best;
        }

        // ---------------------------------------------------------------- players

        public string GetPrompt(PlayerInteractor interactor)
        {
            var ledger = PubLedger.Instance;
            int total = ledger != null ? ledger.TotalBottles : 0;
            var heldCrate = interactor.Held != null ? interactor.Held.GetComponent<BottleCrate>() : null;
            if (heldCrate != null && heldCrate.Spirit != SpiritKind.None) return Loc.T("~That goes on the spirits back bar's optics");
            if (heldCrate != null) return Loc.F("Stock the fridge ({0})", heldCrate.Describe());
            if (interactor.Held != null)
                return interactor.Held.GetComponent<BeerBottle>() != null ? Loc.T("Put the bottle back") : Loc.T("~Bar fridge: empty your hands to get a bottle out");
            if (total == 0) return Loc.T("~Bar fridge: empty. Order crates of bottled drinks on the laptop (Orders)");
            return Loc.F("Open the fridge ({0} bottles)", total);
        }

        public void Interact(PlayerInteractor interactor)
        {
            if (Time.frameCount - UI.FridgePanel.LastClosedFrame <= 1) return; // the E that just closed it
            if (interactor.Held != null)
            {
                var bottle = interactor.Held.GetComponent<BeerBottle>();
                if (bottle != null) ReturnBottleRpc(bottle.NetworkObject);
                var crate = interactor.Held.GetComponent<BottleCrate>();
                if (crate != null && crate.Spirit == SpiritKind.None) StockCrateRpc(crate.NetworkObject);
                return;
            }
            UI.FridgePanel.Open(this);
        }

        /// <summary>CLIENT (from the fridge screen): take one of these out.</summary>
        public void ClientTakeBottle(DrinkType drink) => TakeBottleRpc(drink);

        [Rpc(SendTo.Server)]
        private void TakeBottleRpc(DrinkType drink, RpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            if (bottlePrefab == null || !NearEnough(sender)) return;
            var ledger = PubLedger.Instance;
            if (ledger == null || !Drinks.IsBottled(drink) || !ledger.ServerAddBottles(drink, -1)) return;
            Vector3 at = transform.position + transform.forward * 0.35f + Vector3.up * 0.6f;
            NetworkObject bottle = Instantiate(bottlePrefab, at, transform.rotation);
            bottle.DontDestroyWithOwner = true;
            bottle.SpawnWithOwnership(sender);
            bottle.GetComponent<BeerBottle>().ServerSetDrink(drink);
            bottle.GetComponent<Grabbable>().ServerGrantTo(sender);
        }

        [Rpc(SendTo.Server)]
        private void ReturnBottleRpc(NetworkObjectReference bottleRef, RpcParams rpcParams = default)
        {
            if (!bottleRef.TryGet(out var obj) || !obj.TryGetComponent(out BeerBottle bottle)) return;
            if (bottle.Grabbable.HolderId != rpcParams.Receive.SenderClientId || !NearEnough(rpcParams.Receive.SenderClientId)) return;
            var drink = bottle.Drink;
            obj.Despawn();
            PubLedger.Instance?.ServerAddBottles(drink, 1);
        }

        [Rpc(SendTo.Server)]
        private void StockCrateRpc(NetworkObjectReference crateRef, RpcParams rpcParams = default)
        {
            if (!crateRef.TryGet(out var obj) || !obj.TryGetComponent(out BottleCrate crate)) return;
            if (crate.Grabbable.HolderId != rpcParams.Receive.SenderClientId || !NearEnough(rpcParams.Receive.SenderClientId)) return;
            var ledger = PubLedger.Instance;
            if (ledger == null) return;
            int room = ledger.BottleSpace - ledger.TotalBottles;
            if (room < crate.Bottles)
            {
                Day.DayClock.Instance?.ServerAnnounce(Loc.F("No room: the fridges hold {0} bottles. Sell some or put in another fridge.", ledger.BottleSpace), 3f);
                return;
            }
            var drink = crate.Drink;
            int bottles = crate.Bottles;
            obj.Despawn();
            ledger.ServerAddBottles(drink, bottles);
            Day.DayClock.Instance?.ServerAnnounce(Loc.F("Stocked {0} bottles of {1} ({2} in).", bottles, Drinks.Name(drink), Drinks.BottlesOf(drink)), 2f);
        }

        private bool NearEnough(ulong client)
        {
            var nm = NetworkManager;
            if (nm == null || !nm.ConnectedClients.TryGetValue(client, out var c) || c.PlayerObject == null) return false;
            return (c.PlayerObject.transform.position - transform.position).sqrMagnitude < 16f;
        }

        /// <summary>SERVER: staff take a bottle out of stock (they carry their own, not a BeerBottle object).</summary>
        public bool ServerTakeBottle(DrinkType drink)
        {
            var ledger = PubLedger.Instance;
            return ledger != null && Drinks.IsBottled(drink) && ledger.ServerAddBottles(drink, -1);
        }

        // ---------------------------------------------------------------- door

        public const float DoorOpenSeconds = 0.35f;
        private readonly List<(Transform t, Vector3 home, Vector3 open)> _doors = new();
        private bool _doorOpen;
        private float _door;

        /// <summary>CLIENT: swing the door open/shut for everyone (the fridge screen does this).</summary>
        public void ClientSetDoor(bool open)
        {
            if (IsSpawned) DoorRpc(open);
        }

        [Rpc(SendTo.Everyone)]
        private void DoorRpc(bool open)
        {
            if (open != _doorOpen) Audio.Sfx.At(Audio.Sfx.Click, transform.position, 0.5f, 0.1f, 8f);
            _doorOpen = open;
        }

        // Sliding glass doors: any child named *Door* slides across (two doors pass each other; one slides right).
        private void FindDoors()
        {
            _doors.Clear();
            var found = new List<Transform>();
            foreach (var t in GetComponentsInChildren<Transform>(true))
                if (t != transform && t.name.IndexOf("door", System.StringComparison.OrdinalIgnoreCase) >= 0 && !found.Exists(f => t.IsChildOf(f))) found.Add(t);
            foreach (var t in found)
            {
                float side = found.Count == 1 ? 1f : -Mathf.Sign(transform.InverseTransformPoint(t.position).x);
                Vector3 shift = transform.right * side * (found.Count == 1 ? 0.3f : 0.22f) + transform.forward * (side > 0f ? 0.015f : -0.015f);
                Vector3 local = t.parent != null ? t.parent.InverseTransformVector(shift) : shift;
                _doors.Add((t, t.localPosition, t.localPosition + local));
            }
        }

        private void AnimateDoor()
        {
            float target = _doorOpen ? 1f : 0f;
            if (Mathf.Approximately(_door, target)) return;
            _door = Mathf.MoveTowards(_door, target, Time.deltaTime / DoorOpenSeconds);
            float k = Mathf.SmoothStep(0f, 1f, _door);
            foreach (var d in _doors) if (d.t != null) d.t.localPosition = Vector3.Lerp(d.home, d.open, k);
        }

        public static BarFridge Nearest(Vector3 from)
        {
            BarFridge best = null;
            float bestDistance = float.MaxValue;
            foreach (var f in All)
            {
                if (f == null) continue;
                float d = (f.transform.position - from).sqrMagnitude;
                if (d < bestDistance) { best = f; bestDistance = d; }
            }
            return best;
        }
    }
}
