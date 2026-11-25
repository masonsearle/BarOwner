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
                if (r.Id == 0 || r.Id == (byte)DrinkType.Slops || !seen.Add(r.Id)) continue;
                var clean = r;
                var (min, max) = Drinks.AbvRange(clean.Style);
                clean.AbvTenths = (byte)Mathf.Clamp(clean.AbvTenths, min, max);
                clean.PricePence = Mathf.Clamp(clean.PricePence, MinPricePence, MaxPricePence);
                if (clean.Name.Length == 0) clean.Name = Drinks.Default(DrinkType.Lager).Name;
                _drinks.Add(clean);
            }
            foreach (var id in Drinks.LineIds)
                if (!seen.Contains((byte)id)) _drinks.Add(Drinks.Default(id));
        }

        // ---------------------------------------------------------------- brewing (laptop → server)

        /// <summary>
        /// Any client: brew a new drink. Server checks the day's unlocks (more drinks from day 2), the name, the
        /// style's strength range and the menu size, then adds it at the going rate unless a price was given.
        /// </summary>
        [Rpc(SendTo.Server)]
        public void RequestCreateDrinkRpc(FixedString32Bytes name, DrinkStyle style, byte abvTenths, int pricePence)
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

            byte id = 0;
            for (int candidate = 4; candidate < 255; candidate++)
                if (IndexOfDrink((DrinkType)candidate) < 0) { id = (byte)candidate; break; }
            if (id == 0) return;

            var (min, max) = Drinks.AbvRange(style);
            int abv = Mathf.Clamp(abvTenths, min, max);
            int price = pricePence > 0 ? pricePence : Drinks.GoingRatePence(style, abv);
            _drinks.Add(Drinks.Make(id, clean, style, abv, Mathf.Clamp(price, MinPricePence, MaxPricePence)));
            DayClock.Instance?.ServerAnnounce(Loc.F("New on the menu: {0}. Order a keg on the laptop and plug it into a line.", clean), 3.5f);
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
