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
    /// Hold a clean empty glass and press E to pour a bottle into it: whichever bottle a customer at the bar is
    /// waiting for, otherwise the one you've most of. Staff do the same for bottle orders. The stock is the pub's
    /// (PubLedger), shared across fridges; each fridge adds room for 48 bottles.
    /// </summary>
    public class BarFridge : NetworkBehaviour, IInteractable
    {
        public static readonly List<BarFridge> All = new();

        [SerializeField, Tooltip("Where staff stand to get a bottle out (the staff side).")] private Transform staffPoint;
        [SerializeField, Tooltip("Bottles shown behind the glass (switched on with the stock).")] private GameObject[] shelfBottles;

        public Vector3 StaffPoint => staffPoint != null ? staffPoint.position : transform.position + transform.forward * 0.6f;

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            PubLedger.DrinksChanged += RefreshShelves;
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
            var glass = interactor.Held != null ? interactor.Held.GetComponent<PintGlass>() : null;
            if (glass == null)
            {
                if (total == 0) return Loc.T("~Bar fridge: empty. Order crates of bottled drinks on the laptop (Orders)");
                return Loc.F("~Bar fridge: {0} bottles. Hold a clean glass and press [E] to pour one", total);
            }
            if (glass.IsDirty || !glass.IsEmpty) return Loc.T("~Needs a clean, empty glass");
            var pick = Choose(transform.position);
            if (pick == DrinkType.None) return Loc.T("~No bottles in: order a crate on the laptop");
            return Loc.F("Pour a bottle of {0} ({1} left)", Drinks.Name(pick), Drinks.BottlesOf(pick));
        }

        public void Interact(PlayerInteractor interactor)
        {
            var glass = interactor.Held != null ? interactor.Held.GetComponent<PintGlass>() : null;
            if (glass == null || glass.IsDirty || !glass.IsEmpty) return;
            var pick = Choose(transform.position);
            if (pick == DrinkType.None) return;
            RequestPourRpc(glass.NetworkObject, pick);
        }

        [Rpc(SendTo.Server)]
        private void RequestPourRpc(NetworkObjectReference glassRef, DrinkType drink)
        {
            if (!glassRef.TryGet(out var glassObject) || !glassObject.TryGetComponent(out PintGlass glass)) return;
            if (glass.IsDirty || !glass.IsEmpty || (glass.transform.position - transform.position).sqrMagnitude > 9f) return;
            ServerPour(glass, drink);
        }

        /// <summary>SERVER: one bottle out of stock into a glass. False if there wasn't one.</summary>
        public bool ServerPour(PintGlass glass, DrinkType drink)
        {
            var ledger = PubLedger.Instance;
            if (ledger == null || !Drinks.IsBottled(drink) || !ledger.ServerAddBottles(drink, -1)) return false;
            if (glass != null) glass.ServerAddDrink(drink, 1f);
            return true;
        }

        /// <summary>SERVER: staff take a bottle (their glass is carried, not a PintGlass object).</summary>
        public bool ServerTakeBottle(DrinkType drink) => ServerPour(null, drink);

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
