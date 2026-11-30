using System.Collections.Generic;
using BarOwner.Day;
using BarOwner.Economy;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Bar
{
    /// <summary>
    /// The brewery. Order kegs from the board in the cellar (paid from the till up front); the dray
    /// drops them outside the front door after a short wait, so someone has to lug them through
    /// the pub. Returning empties to the cage gets the deposit back.
    /// </summary>
    public class KegSupplier : NetworkBehaviour
    {
        public static KegSupplier Instance { get; private set; }

        [SerializeField] private NetworkObject kegPrefab;
        [SerializeField, Tooltip("A crate of bottles (BottleCrate network prefab); bottled drinks come in these.")] private NetworkObject cratePrefab;
        [SerializeField, Tooltip("A box with one bottle of a spirit (BottleCrate network prefab, Prop_SpiritBox).")] private NetworkObject spiritBoxPrefab;
        [SerializeField] private Transform deliveryPoint;
        [SerializeField, Tooltip("Real seconds from order to delivery.")] private float deliverySeconds = 30f;
        [SerializeField] private int emptyKegDepositPence = 500;

        private readonly List<(DrinkType drink, float arrivesAt)> _pending = new();
        private readonly NetworkVariable<int> _pendingCount = new(0);
        private int _dropIndex;

        public int PendingDeliveries => _pendingCount.Value;
        public int EmptyKegDepositPence => emptyKegDepositPence;
        public float DeliverySeconds => deliverySeconds;

        /// <summary>Price of a full keg in pence: set by the drink's style and strength (Drinks.KegPricePence).</summary>
        public static int KegPricePence(DrinkType drink) => Drinks.KegPricePence(drink);

        public override void OnNetworkSpawn() => Instance = this;

        public override void OnNetworkDespawn()
        {
            if (Instance == this) Instance = null;
        }

        [Rpc(SendTo.Server)]
        public void RequestOrderRpc(DrinkType drink)
        {
            int price = KegPricePence(drink);
            if (price <= 0 || BarTill.Instance == null) return;
            if (Drinks.IsBottled(drink)) return; // bottles come by the crate (PubLedger.RequestOrderCrateRpc)
            if (!Drinks.TryGet(drink, out var recipe) || recipe.Retired)
            {
                DayClock.Instance?.ServerAnnounce(Loc.F("{0} is off the menu: bring it back on the laptop to order it.", Drinks.Name(drink)), 3f);
                return;
            }
            if (!Day.Progression.Has(drink))
            {
                DayClock.Instance?.ServerAnnounce($"{Drinks.Name(drink)}: {Day.Progression.LockedText(Day.Progression.For(drink)).ToLowerInvariant()}", 2.5f);
                return;
            }

            if (!BarTill.Instance.ServerTrySpend(price, deliveryPoint != null ? deliveryPoint.position : transform.position, allowOverdraft: true))
            {
                DayClock.Instance?.ServerAnnounce(Loc.F("Can't afford a {0} keg ({1}): overdraft limit is {2}", Drinks.Name(drink), Money.Format(price), Money.Format(BarTill.Instance.OverdraftLimitPence)), 3.5f);
                return;
            }

            PubLedger.Instance?.ServerRecordKegPurchase(price);
            ServerQueueDelivery(drink, deliverySeconds);
            DayClock.Instance?.ServerAnnounce(Loc.F("Ordered a {0} keg. Delivery in {1:0}s", Drinks.Name(drink), deliverySeconds), 2.5f);
        }

        /// <summary>SERVER: a keg (or, for a bottled drink, a crate) is on its way (already paid for).</summary>
        public void ServerQueueDelivery(DrinkType drink, float inSeconds)
        {
            if (!IsServer) return;
            _pending.Add((drink, Time.time + inSeconds));
            _pendingCount.Value = _pending.Count;
        }

        /// <summary>SERVER: drinks of every keg still on its way (for saving).</summary>
        public DrinkType[] ServerPendingDrinks()
        {
            var drinks = new DrinkType[_pending.Count];
            for (int i = 0; i < _pending.Count; i++) drinks[i] = _pending[i].drink;
            return drinks;
        }

        /// <summary>SERVER: spawn a loose keg (deliveries, loading a save).</summary>
        public Keg ServerSpawnKeg(DrinkType drink, float pints, Vector3 position, Quaternion rotation)
        {
            if (!IsServer || kegPrefab == null) return null;
            NetworkObject kegObject = Instantiate(kegPrefab, position, rotation);
            kegObject.DontDestroyWithOwner = true;
            kegObject.Spawn();
            var keg = kegObject.GetComponent<Keg>();
            keg.ServerSetContents(drink, pints);
            return keg;
        }

        /// <summary>SERVER: spawn a loose crate of bottles (deliveries).</summary>
        public BottleCrate ServerSpawnCrate(DrinkType drink, int bottles, Vector3 position, Quaternion rotation)
        {
            if (!IsServer || cratePrefab == null) return null;
            NetworkObject crateObject = Instantiate(cratePrefab, position, rotation);
            crateObject.DontDestroyWithOwner = true;
            crateObject.Spawn();
            var crate = crateObject.GetComponent<BottleCrate>();
            crate.ServerSetContents(drink, bottles);
            return crate;
        }

        // Bottles of spirits on their way (a small box each; not saved: they arrive within the minute).
        private readonly List<(SpiritKind kind, float arrivesAt)> _spiritPending = new();

        /// <summary>SERVER: a bottle of a spirit is on its way (already paid for).</summary>
        public void ServerQueueSpirit(SpiritKind kind, float inSeconds)
        {
            if (IsServer) _spiritPending.Add((kind, Time.time + inSeconds));
        }

        private void Update()
        {
            if (!IsServer) return;
            for (int i = _spiritPending.Count - 1; i >= 0; i--)
            {
                if (Time.time < _spiritPending[i].arrivesAt) continue;
                var kind = _spiritPending[i].kind;
                _spiritPending.RemoveAt(i);
                Vector3 at = (deliveryPoint != null ? deliveryPoint.position : transform.position) + new Vector3(Random.Range(-0.6f, 0.6f), 0.3f, Random.Range(-0.6f, 0.6f));
                var prefab = spiritBoxPrefab != null ? spiritBoxPrefab : cratePrefab;
                if (prefab != null)
                {
                    NetworkObject boxObject = Instantiate(prefab, at, Quaternion.identity);
                    boxObject.DontDestroyWithOwner = true;
                    boxObject.Spawn();
                    var box = boxObject.GetComponent<BottleCrate>();
                    box.ServerSetContents(DrinkType.None, 0);
                    box.ServerSetSpirit(kind);
                }
                DayClock.Instance?.ServerAnnounce(Loc.F("Delivery! A bottle of {0} is out front: take it to the spirits back bar.", Spirits.Name(kind)), 3f);
            }
            if (_pending.Count == 0) return;

            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                if (Time.time < _pending[i].arrivesAt) continue;
                Deliver(_pending[i].drink);
                _pending.RemoveAt(i);
            }
            _pendingCount.Value = _pending.Count;
        }

        private void Deliver(DrinkType drink)
        {
            Vector3 basePos = deliveryPoint != null ? deliveryPoint.position : transform.position;
            // Spread drops out a little so kegs don't spawn inside each other.
            Vector3 offset = new((_dropIndex % 3 - 1) * 0.55f, 0.1f * (_dropIndex / 3 % 3), (_dropIndex / 3 % 2) * 0.55f);
            _dropIndex++;

            if (Drinks.IsBottled(drink))
            {
                ServerSpawnCrate(drink, Drinks.CrateSize, basePos + offset, Quaternion.identity);
                DayClock.Instance?.ServerAnnounce(Loc.F("Brewery delivery! A crate of {0} is out front: carry it to a bar fridge.", Drinks.Name(drink)), 3f);
                return;
            }
            ServerSpawnKeg(drink, Keg.Capacity, basePos + offset, Quaternion.identity);
            DayClock.Instance?.ServerAnnounce(Loc.F("Brewery delivery! A {0} keg is out front.", Drinks.Name(drink)), 3f);
        }
    }
}
