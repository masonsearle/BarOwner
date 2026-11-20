using BarOwner.Bar;
using BarOwner.Interaction;
using BarOwner.Player;
using UnityEngine;
using UnityEngine.UI;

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
                string text = $"{Dishes.Name(d).ToUpperInvariant()}  {Money.Format(price)}\n<size=20>{(stock == 0 ? "<color=#ff8a7a>none in</color>" : $"{stock} in the fridge")}{(Kitchen.HasStationFor(d) ? "" : $"  (needs a {Dishes.StationName(Dishes.Station(d)).ToLowerInvariant()})")}</size>";
                if (labels[i].text != text) labels[i].text = text;
            }
        }
    }
}
