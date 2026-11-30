using System.Collections.Generic;
using BarOwner.Bar;
using BarOwner.Day;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Economy
{
    /// <summary>
    /// The pub's own drinks (GDD M27), synced to everyone. The landlord brews a drink on the laptop: a name, a style
    /// and a strength (fixed once brewed: they set the keg's cost and the going rate) and a price (changeable).
    /// Kegs, cellar lines, taps, glasses and customers carry the drink's id; the name comes from here.
    /// </summary>
    public partial class PubLedger
    {
        private NetworkList<DrinkRecipe> _drinks;
        private readonly List<DrinkRecipe> _drinksView = new();

        /// <summary>The drinks list changed (a new drink, a rename, a price): menus and labels refresh.</summary>
        public static event System.Action DrinksChanged;

        public IReadOnlyList<DrinkRecipe> DrinkList => _drinksView;

        private void OnDrinksSpawn()
        {
            if (IsServer && _drinks.Count == 0)
                foreach (var id in Drinks.LineIds) _drinks.Add(Drinks.Default(id));
            if (IsServer) { ServerAddClassics(); while (_spirits.Count <= Spirits.Kinds.Length) _spirits.Add(0); }
            _drinks.OnListChanged += OnDrinksListChanged;
            Drinks.Lookup = id => TryGetDrink(id, out var r) ? (true, r) : (false, default);
            Drinks.ListSource = () => _drinksView;
            RebuildDrinksView();
        }

        private void OnDrinksDespawn()
        {
            _drinks.OnListChanged -= OnDrinksListChanged;
            Drinks.Lookup = null;
            Drinks.ListSource = null;
            Drinks.Invalidate();
        }

        private void OnDrinksListChanged(NetworkListEvent<DrinkRecipe> change) => RebuildDrinksView();

        private void RebuildDrinksView()
        {
            _drinksView.Clear();
            foreach (var r in _drinks) _drinksView.Add(r);
            Drinks.Invalidate();
            DrinksChanged?.Invoke();
        }

        public bool TryGetDrink(DrinkType id, out DrinkRecipe recipe)
        {
            foreach (var r in _drinksView)
                if (r.Id == (byte)id) { recipe = r; return true; }
            recipe = default;
            return false;
        }

        private int IndexOfDrink(DrinkType id)
        {
            for (int i = 0; i < _drinks.Count; i++)
                if (_drinks[i].Id == (byte)id) return i;
            return -1;
        }

        public int ActiveDrinkCount
        {
            get
            {
                int n = 0;
                foreach (var r in _drinksView) if (!r.Retired) n++;
                return n;
            }
        }

        // ---------------------------------------------------------------- saving

        /// <summary>SERVER (loading a pub): replace the list. Missing starting drinks are added back.</summary>
        public void ServerSetDrinks(IEnumerable<DrinkRecipe> recipes)
        {
            if (!IsServer) return;
            _drinks.Clear();
            var seen = new HashSet<byte>();
            foreach (var r in recipes)
            {
                if (r.Id == 0 || r.Id >= (byte)DrinkType.Mixed || !seen.Add(r.Id)) continue;
                var clean = r;
                var (min, max) = Drinks.AbvRange(clean.Style);
                clean.AbvTenths = (byte)Mathf.Clamp(clean.AbvTenths, min, max);
                clean.PricePence = Mathf.Clamp(clean.PricePence, MinPricePence, MaxPricePence);
                if (clean.Name.Length == 0) clean.Name = Drinks.Default(DrinkType.Lager).Name;
                _drinks.Add(clean);
            }
            foreach (var id in Drinks.LineIds)
                if (!seen.Contains((byte)id)) _drinks.Add(Drinks.Default(id));
            ServerAddClassics();
        }

        /// <summary>SERVER: the classic mixed drinks, if this pub has no mixed drinks yet (new pubs and older saves).</summary>
        private void ServerAddClassics()
        {
            foreach (var r in _drinks) if (r.Serve == DrinkServe.Mixed) return;
            foreach (var (name, mix) in Spirits.Classics)
            {
                byte id = FreeDrinkId();
                if (id == 0) return;
                _drinks.Add(Drinks.MakeMixed(id, name, mix, 0));
            }
        }

        private byte FreeDrinkId()
        {
            for (int candidate = 4; candidate < (int)DrinkType.Mixed; candidate++)
                if (IndexOfDrink((DrinkType)candidate) < 0) return (byte)candidate;
            return 0;
        }

        // ---------------------------------------------------------------- spirits on the optics (GDD M27 phase 3)

        /// <summary>Shots left of each spirit, indexed by SpiritKind (pub-wide, like the fridges).</summary>
        private NetworkList<short> _spirits;

        public int ShotsOf(SpiritKind kind) => _spirits != null && (int)kind < _spirits.Count ? _spirits[(int)kind] : 0;

        /// <summary>How many shots of each spirit the pub's spirits bars hold.</summary>
        public int ShotSpace => SpiritsBar.Count * Spirits.ShotsPerBar;

        /// <summary>SERVER: add (or take, negative) shots. Taking more than there is fails.</summary>
        public bool ServerAddShots(SpiritKind kind, int delta)
        {
            if (!IsServer || kind == SpiritKind.None) return delta == 0 || kind == SpiritKind.None;
            while (_spirits.Count <= (int)kind) _spirits.Add(0);
            int now = _spirits[(int)kind] + delta;
            if (now < 0) return false;
            _spirits[(int)kind] = (short)Mathf.Min(now, 9999);
            return true;
        }

        public int[] ServerSpiritShots()
        {
            var a = new int[Spirits.Kinds.Length + 1];
            for (int i = 0; i < a.Length && i < _spirits.Count; i++) a[i] = _spirits[i];
            return a;
        }

        /// <summary>
        /// Any client: a bottle of a spirit (28 shots), paid from the till and dropped out front with the next delivery.
        /// Carry the box to a spirits back bar and press E to put it on the optics.
        /// </summary>
        [Rpc(SendTo.Server)]
        public void RequestOrderSpiritRpc(SpiritKind kind)
        {
            if (kind == SpiritKind.None || BarTill.Instance == null) return;
            if (SpiritsBar.Count == 0) { DayClock.Instance?.ServerAnnounce(Loc.T("Put a spirits back bar behind the bar first (build mode, Bar tab)."), 3f); return; }
            int price = Spirits.BottlePricePence(kind);
            if (!BarTill.Instance.ServerTrySpend(price, BarTill.Instance.transform.position, allowOverdraft: true))
            {
                DayClock.Instance?.ServerAnnounce(Loc.F("Can't afford a bottle of {0} ({1}).", Spirits.Name(kind), Money.Format(price)), 3f);
                return;
            }
            ServerRecordKegPurchase(price);
            var supplier = KegSupplier.Instance;
            if (supplier == null) { ServerAddShots(kind, Spirits.ShotsPerBottle); return; }
            supplier.ServerQueueSpirit(kind, supplier.DeliverySeconds);
            DayClock.Instance?.ServerAnnounce(Loc.F("Ordered a bottle of {0}. Delivery out front in {1:0}s", Spirits.Name(kind), supplier.DeliverySeconds), 2.5f);
        }

        /// <summary>Any client: make up a new mixed drink (name, what's in it, price at the going rate).</summary>
        [Rpc(SendTo.Server)]
        public void RequestCreateMixRpc(FixedString32Bytes name, ushort mix)
        {
            if (!Progression.Has(Feature.MoreDrinks)) { DayClock.Instance?.ServerAnnounce(Progression.LockedText(Feature.MoreDrinks), 2.5f); return; }
            if (ActiveDrinkCount >= Drinks.MaxDrinks) { DayClock.Instance?.ServerAnnounce(Loc.F("That's {0} drinks on the menu already: retire one first.", Drinks.MaxDrinks), 3f); return; }
            var spec = MixSpec.Unpack(mix);
            if (spec.Spirit == SpiritKind.None || spec.Shots < 1) { DayClock.Instance?.ServerAnnounce(Loc.T("A mixed drink needs at least one shot of something."), 2.5f); return; }
            string clean = Drinks.Clean(name.ToString());
            if (clean.Length == 0) return;
            foreach (var r in _drinks)
            {
                if (r.Retired) continue;
                if (string.Equals(r.Name.ToString(), clean, System.StringComparison.OrdinalIgnoreCase)) { DayClock.Instance?.ServerAnnounce(Loc.F("You already sell a {0}.", clean), 2.5f); return; }
                if (r.Serve == DrinkServe.Mixed && r.MixSpec.Equals(spec)) { DayClock.Instance?.ServerAnnounce(Loc.F("That's just a {0}.", r.Name), 2.5f); return; }
            }
            byte id = FreeDrinkId();
            if (id == 0) return;
            _drinks.Add(Drinks.MakeMixed(id, clean, spec, 0));
            DayClock.Instance?.ServerAnnounce(Loc.F("New on the menu: {0} ({1}).", clean, Spirits.Describe(spec)), 3.5f);
        }

        // ---------------------------------------------------------------- brewing (laptop → server)

        /// <summary>
        /// Any client: brew a new drink. Server checks the day's unlocks (more drinks from day 2), the name, the
        /// style's strength range and the menu size, then adds it at the going rate unless a price was given.
        /// </summary>
        [Rpc(SendTo.Server)]
        public void RequestCreateDrinkRpc(FixedString32Bytes name, DrinkStyle style, byte abvTenths, int pricePence, DrinkServe serve)
        {
            if (!Progression.Has(Feature.MoreDrinks))
            {
                DayClock.Instance?.ServerAnnounce(Progression.LockedText(Feature.MoreDrinks), 2.5f);
                return;
            }
            if (ActiveDrinkCount >= Drinks.MaxDrinks)
            {
                DayClock.Instance?.ServerAnnounce(Loc.F("That's {0} drinks on the menu already: retire one first.", Drinks.MaxDrinks), 3f);
                return;
            }
            string clean = Drinks.Clean(name.ToString());
            if (clean.Length == 0) return;
            foreach (var r in _drinks)
                if (!r.Retired && string.Equals(r.Name.ToString(), clean, System.StringComparison.OrdinalIgnoreCase))
                {
                    DayClock.Instance?.ServerAnnounce(Loc.F("You already sell a {0}.", clean), 2.5f);
                    return;
                }

            byte id = FreeDrinkId();
            if (id == 0) return;

            var (min, max) = Drinks.AbvRange(style);
            int abv = Mathf.Clamp(abvTenths, min, max);
            int price = pricePence > 0 ? pricePence : Drinks.GoingRatePence(style, abv, serve);
            _drinks.Add(Drinks.Make(id, clean, style, abv, Mathf.Clamp(price, MinPricePence, MaxPricePence), serve));
            DayClock.Instance?.ServerAnnounce(serve == DrinkServe.Bottle
                ? Loc.F("New in the fridge: {0}. Order a crate on the laptop (you need a bar fridge).", clean)
                : Loc.F("New on the menu: {0}. Order a keg on the laptop and plug it into a line.", clean), 3.5f);
        }

        // ---------------------------------------------------------------- bottles in the fridges

        /// <summary>Bottles of one drink across the pub's fridges.</summary>
        public struct BottleStock : INetworkSerializable, System.IEquatable<BottleStock>
        {
            public byte Id;
            public short Count;
            public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter { s.SerializeValue(ref Id); s.SerializeValue(ref Count); }
            public bool Equals(BottleStock o) => Id == o.Id && Count == o.Count;
        }

        private NetworkList<BottleStock> _bottles;
        public const int BottlesPerFridge = 48;

        public int BottleCount(DrinkType id)
        {
            if (_bottles == null) return 0;
            foreach (var b in _bottles) if (b.Id == (byte)id) return b.Count;
            return 0;
        }

        public int TotalBottles
        {
            get { int n = 0; if (_bottles != null) foreach (var b in _bottles) n += b.Count; return n; }
        }

        public int BottleSpace => BarFridge.All.Count * BottlesPerFridge;

        /// <summary>SERVER: change the stock of a drink (a crate in, a bottle out). Returns false if there wasn't one.</summary>
        public bool ServerAddBottles(DrinkType id, int delta)
        {
            if (!IsServer) return false;
            for (int i = 0; i < _bottles.Count; i++)
            {
                if (_bottles[i].Id != (byte)id) continue;
                var b = _bottles[i];
                if (b.Count + delta < 0) return false;
                b.Count = (short)Mathf.Clamp(b.Count + delta, 0, 9999);
                if (b.Count == 0) _bottles.RemoveAt(i); else _bottles[i] = b;
                return true;
            }
            if (delta <= 0) return false;
            _bottles.Add(new BottleStock { Id = (byte)id, Count = (short)Mathf.Min(delta, 9999) });
            return true;
        }

        public void ServerClearBottles() { if (IsServer) _bottles.Clear(); }

        /// <summary>(drink id, bottles) for every drink in the fridges (saving).</summary>
        public List<(int id, int count)> BottleStocks()
        {
            var list = new List<(int, int)>();
            if (_bottles != null) foreach (var b in _bottles) list.Add((b.Id, b.Count));
            return list;
        }

        /// <summary>
        /// Any client: a crate of 24 of a bottled drink, paid from the till and put straight in the fridges by the
        /// driver (needs at least one fridge, and room in them).
        /// </summary>
        [Rpc(SendTo.Server)]
        public void RequestOrderCrateRpc(DrinkType id)
        {
            if (!Drinks.TryGet(id, out var r) || r.Serve != DrinkServe.Bottle || r.Retired || BarTill.Instance == null) return;
            if (BarFridge.All.Count == 0) { DayClock.Instance?.ServerAnnounce(Loc.T("Put a bar fridge behind the bar first (build mode, Bar tab)."), 3f); return; }
            if (TotalBottles + Drinks.CrateSize > BottleSpace)
            {
                DayClock.Instance?.ServerAnnounce(Loc.F("The fridges are full ({0} bottles): another fridge holds {1} more.", TotalBottles, BottlesPerFridge), 3f);
                return;
            }
            int price = Drinks.CratePricePence(id);
            if (!BarTill.Instance.ServerTrySpend(price, BarFridge.All[0].transform.position, allowOverdraft: true))
            {
                DayClock.Instance?.ServerAnnounce(Loc.F("Can't afford a crate of {0} ({1}).", Drinks.Name(id), Money.Format(price)), 3f);
                return;
            }
            ServerRecordKegPurchase(price);
            var supplier = KegSupplier.Instance;
            if (supplier == null) { ServerAddBottles(id, Drinks.CrateSize); return; }
            supplier.ServerQueueDelivery(id, supplier.DeliverySeconds);
            DayClock.Instance?.ServerAnnounce(Loc.F("Ordered a crate of {0}. Delivery out front in {1:0}s", Drinks.Name(id), supplier.DeliverySeconds), 2.5f);
        }

        /// <summary>Any client: rename a drink (the pump clips, menus and customers follow).</summary>
        [Rpc(SendTo.Server)]
        public void RequestRenameDrinkRpc(DrinkType id, FixedString32Bytes name)
        {
            int i = IndexOfDrink(id);
            string clean = Drinks.Clean(name.ToString());
            if (i < 0 || clean.Length == 0) return;
            var r = _drinks[i];
            r.Name = new FixedString32Bytes(clean);
            _drinks[i] = r;
        }

        /// <summary>Any client: take a drink off the menu, or bring it back.</summary>
        [Rpc(SendTo.Server)]
        public void RequestRetireDrinkRpc(DrinkType id, bool retire)
        {
            int i = IndexOfDrink(id);
            if (i < 0) return;
            if (!retire && ActiveDrinkCount >= Drinks.MaxDrinks) return;
            var r = _drinks[i];
            r.Retired = retire;
            _drinks[i] = r;
        }
    }
}
