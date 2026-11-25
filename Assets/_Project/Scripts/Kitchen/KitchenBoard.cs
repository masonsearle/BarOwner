using BarOwner.Bar;
using BarOwner.Interaction;
using BarOwner.Player;
using UnityEngine;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.Kitchen
{
    /// <summary>The menu board: each dish's price and stock, kept up to date (buttons are <see cref="KitchenButton"/>).</summary>
    public class KitchenBoard : MonoBehaviour
    {
        [SerializeField] private Text[] labels; // one per Dishes.All

        private float _next;

        private void Update()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.4f;
            var kitchen = Kitchen.Instance;
            for (int i = 0; i < Dishes.All.Length && i < labels.Length; i++)
            {
                if (labels[i] == null) continue;
                var d = Dishes.All[i];
                int price = kitchen != null ? kitchen.Price(d) : Dishes.StandardPrice(d);
                int stock = kitchen != null ? kitchen.Stock(d) : 0;
                string text = Loc.F("{0}  {1}\n<size=20>{2}{3}</size>", Dishes.Name(d).ToUpperInvariant(), Money.Format(price), (stock == 0 ? Loc.T("<color=#ff8a7a>none in</color>") : Loc.F("{0} in the fridge", stock)), (Kitchen.HasStationFor(d) ? "" : Loc.F("  (needs a {0})", Dishes.StationName(Dishes.Station(d)).ToLowerInvariant())));
                if (labels[i].text != text) labels[i].text = text;
            }
        }
    }
}
