using System.Collections.Generic;
using BarOwner.Bar;
using BarOwner.Customers;
using BarOwner.Day;
using BarOwner.Economy;
using BarOwner.Staff;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Kitchen
{
    /// <summary>
    /// The pub's food business (one per scene, server-owned): the cold store's stock of each dish, menu prices,
    /// cash-and-carry orders (boxes dropped out front like the kegs) and the "what needs cooking next" maths that
    /// the fridge, the ticket rail and the chef all share. Kitchen kit itself is placeable furniture
    /// (fridge, fryer, grill, oven, pass, menu board).
    /// </summary>
    public class Kitchen : NetworkBehaviour
    {
        public static Kitchen Instance { get; private set; }

        [SerializeField] private NetworkObject foodPrefab;
        [SerializeField] private Transform deliveryPoint;
        [SerializeField, Tooltip("Real seconds from ordering to the van turning up.")] private float deliverySeconds = 30f;

        public const int MinPrice = 100, MaxPrice = 3000;

        private NetworkList<int> _stock;
        private NetworkList<int> _prices;
        private readonly NetworkVariable<int> _pendingCount = new();
        private readonly List<(DishType dish, float at)> _pending = new();
        private int _dropIndex;

        public int PendingDeliveries => _pendingCount.Value;

        private void Awake()
        {
            _stock = new NetworkList<int>();
            _prices = new NetworkList<int>();
        }

        public override void OnNetworkSpawn()
        {
            Instance = this;
            if (!IsServer) return;
            if (_stock.Count < Dishes.Count) for (int i = _stock.Count; i < Dishes.Count; i++) _stock.Add(0);
            if (_prices.Count < Dishes.Count) for (int i = _prices.Count; i < Dishes.Count; i++) _prices.Add(Dishes.StandardPrice((DishType)i));
        }

        public override void OnNetworkDespawn()
        {
            if (Instance == this) Instance = null;
        }

        // ---------------------------------------------------------------- stock & prices (everyone reads)

        public int Stock(DishType d) => _stock != null && (int)d < _stock.Count ? _stock[(int)d] : 0;
        public int Price(DishType d) => _prices != null && (int)d < _prices.Count ? _prices[(int)d] : Dishes.StandardPrice(d);
        public float PriceRatio(DishType d) => Dishes.StandardPrice(d) > 0 ? (float)Price(d) / Dishes.StandardPrice(d) : 1f;

        /// <summary>Is there kit to cook it on?</summary>
        public static bool HasStationFor(DishType d)
        {
            var kind = Dishes.Station(d);
            foreach (var s in CookingStation.All) if (s != null && s.IsSpawned && s.Kind == kind) return true;
            return false;
        }

        /// <summary>Do we serve food at all (a fridge and at least one station)?</summary>
        public static bool HasKitchen
        {
            get
            {
                bool fridge = false;
                foreach (var f in KitchenFridge.All) if (f != null && f.IsSpawned) { fridge = true; break; }
                return fridge && CookingStation.All.Count > 0;
            }
        }

        /// <summary>Something a customer can order right now: kit to cook it, and some in the fridge.</summary>
        public bool CanOrder(DishType d) => HasKitchen && HasStationFor(d) && Stock(d) > 0;

        [Rpc(SendTo.Server)]
        public void RequestPriceChangeRpc(DishType d, int deltaPence) => ServerSetPrice(d, Price(d) + deltaPence);

        public void ServerSetPrice(DishType d, int pence)
        {
            if (!IsServer || (int)d <= 0 || (int)d >= _prices.Count) return;
            _prices[(int)d] = Mathf.Clamp(pence, MinPrice, MaxPrice);
        }

        public void ServerSetStock(DishType d, int count)
        {
            if (!IsServer || (int)d <= 0 || (int)d >= _stock.Count) return;
            _stock[(int)d] = Mathf.Max(0, count);
        }

        public void ServerAddStock(DishType d, int count) => ServerSetStock(d, Stock(d) + count);

        /// <summary>SERVER: one portion out of the fridge. False if there's none left.</summary>
        public bool ServerTakeStock(DishType d)
        {
            if (!IsServer || Stock(d) <= 0) return false;
            _stock[(int)d] = Stock(d) - 1;
            if (Stock(d) == 0) DayClock.Instance?.ServerAnnounce(Loc.F("That's the last {0}: order more from the menu board", Dishes.Name(d).ToLowerInvariant()), 3f);
            return true;
        }

        // ---------------------------------------------------------------- what to cook next (everyone, from synced state)

        /// <summary>
        /// The oldest food order that nobody's on yet. Orders count as covered by anything already in the system for
        /// that dish: raw portions out of the fridge, food on a station, plates waiting, staff carrying one.
        /// Only dishes we've a station for count. None = nothing to cook.
        /// </summary>
        public static DishType NextDishToCook()
        {
            var covered = new int[Dishes.Count];
            foreach (var s in CookingStation.All)
            {
                if (s == null || !s.IsSpawned) continue;
                if (s.Dish != DishType.None && !s.IsBurnt) covered[(int)s.Dish]++;
                else if (s.Reserved != DishType.None) covered[(int)s.Reserved]++; // a chef's on the way from the fridge
            }
            foreach (var f in FoodItem.All)
                if (f != null && f.IsSpawned && (f.Kind == FoodKind.Raw || f.Kind == FoodKind.Plated)) covered[(int)f.Dish]++;
            foreach (var w in StaffWorker.All)
                if (w != null && w.IsSpawned && w.CarryingFood != DishType.None) covered[(int)w.CarryingFood]++;

            var waiting = WaitingOrders();
            foreach (var c in waiting)
            {
                int d = (int)c.WantsFood;
                if (covered[d] > 0) { covered[d]--; continue; }
                if (HasStationFor(c.WantsFood)) return c.WantsFood;
            }
            return DishType.None;
        }

        /// <summary>Customers waiting for food, oldest order first.</summary>
        public static List<Customer> WaitingOrders()
        {
            var list = new List<Customer>();
            foreach (var c in Customer.All)
                if (c != null && c.IsSpawned && c.WantsFood != DishType.None) list.Add(c);
            list.Sort((a, b) => a.FoodOrderedAt.CompareTo(b.FoodOrderedAt));
            return list;
        }

        public static double Now => NetworkManager.Singleton != null ? NetworkManager.Singleton.ServerTime.Time : Time.timeAsDouble;

        // ---------------------------------------------------------------- the cash and carry

        [Rpc(SendTo.Server)]
        public void RequestOrderRpc(DishType d)
        {
            int price = Dishes.BoxPrice(d);
            if (price <= 0 || BarTill.Instance == null || !Progression.Has(Feature.Kitchen)) return;
            Vector3 at = deliveryPoint != null ? deliveryPoint.position : transform.position;
            if (!BarTill.Instance.ServerTrySpend(price, at))
            {
                DayClock.Instance?.ServerAnnounce(Loc.F("Can't afford a box of {0} ({1})", Dishes.Name(d).ToLowerInvariant(), Money.Format(price)), 3f);
                return;
            }
            PubLedger.Instance?.ServerRecordFoodPurchase(price);
            ServerQueueDelivery(d, deliverySeconds);
            DayClock.Instance?.ServerAnnounce(Loc.F("Ordered a box of {0} ({1}). The van's {2:0}s away", Dishes.Name(d).ToLowerInvariant(), Dishes.BoxSize(d), deliverySeconds), 2.5f);
        }

        public void ServerQueueDelivery(DishType d, float inSeconds)
        {
            if (!IsServer) return;
            _pending.Add((d, Time.time + inSeconds));
            _pendingCount.Value = _pending.Count;
        }

        public DishType[] ServerPendingDeliveries()
        {
            var result = new DishType[_pending.Count];
            for (int i = 0; i < _pending.Count; i++) result[i] = _pending[i].dish;
            return result;
        }

        private void Update()
        {
            if (!IsServer || _pending.Count == 0) return;
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                if (Time.time < _pending[i].at) continue;
                var d = _pending[i].dish;
                _pending.RemoveAt(i);
                Vector3 basePos = deliveryPoint != null ? deliveryPoint.position : transform.position;
                Vector3 offset = new((_dropIndex % 3 - 1) * 0.5f, 0.1f * (_dropIndex / 3 % 3), 0.5f + (_dropIndex / 3 % 2) * 0.5f);
                _dropIndex++;
                ServerSpawnFood(FoodKind.Box, d, Dishes.BoxSize(d), basePos + offset, Quaternion.identity);
                DayClock.Instance?.ServerAnnounce(Loc.F("Cash and carry! A box of {0} is out front: put it in the kitchen fridge", Dishes.Name(d).ToLowerInvariant()), 3.5f);
            }
            _pendingCount.Value = _pending.Count;
        }

        /// <summary>SERVER: spawn a loose food item; optionally straight into a player's hands.</summary>
        public FoodItem ServerSpawnFood(FoodKind kind, DishType dish, int count, Vector3 position, Quaternion rotation, ulong? grantTo = null)
        {
            if (!IsServer || foodPrefab == null) return null;
            var obj = Instantiate(foodPrefab, position, rotation);
            obj.DontDestroyWithOwner = true;
            obj.Spawn();
            var food = obj.GetComponent<FoodItem>();
            food.ServerSet(kind, dish, count);
            if (grantTo.HasValue) food.Grabbable.ServerGrantTo(grantTo.Value);
            return food;
        }

        // ---------------------------------------------------------------- saving

        public int[] ServerExportStock()
        {
            var a = new int[Dishes.Count];
            for (int i = 0; i < a.Length && i < _stock.Count; i++) a[i] = _stock[i];
            return a;
        }

        public int[] ServerExportPrices()
        {
            var a = new int[Dishes.Count];
            for (int i = 0; i < a.Length && i < _prices.Count; i++) a[i] = _prices[i];
            return a;
        }

        public void ServerImport(int[] stock, int[] prices)
        {
            if (!IsServer) return;
            for (int i = 1; i < Dishes.Count; i++)
            {
                if (stock != null && i < stock.Length) ServerSetStock((DishType)i, stock[i]);
                if (prices != null && i < prices.Length && prices[i] > 0) ServerSetPrice((DishType)i, prices[i]);
            }
        }
    }
}
