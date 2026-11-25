using BarOwner.Bar;
using BarOwner.Interaction;
using BarOwner.Player;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Kitchen
{
    /// <summary>A button on the menu board: change a dish's price, or order a box of it.</summary>
    public class KitchenButton : MonoBehaviour, IInteractable
    {
        [SerializeField] private DishType dish = DishType.Chips;
        [SerializeField, Tooltip("0 = order a box; otherwise change the price by this much.")] private int priceDelta;

        public string GetPrompt(PlayerInteractor interactor)
        {
            var kitchen = Kitchen.Instance;
            if (kitchen == null || !kitchen.IsSpawned) return null;
            string name = Dishes.Name(dish).ToLowerInvariant();
            if (priceDelta == 0)
            {
                string pending = kitchen.PendingDeliveries > 0 ? Loc.F("   ({0} on the way)", kitchen.PendingDeliveries) : "";
                return Loc.F("~{0} {1} in the fridge: order food on the office laptop (Orders){2}", kitchen.Stock(dish), name, pending);
            }
            int now = kitchen.Price(dish), standard = Dishes.StandardPrice(dish);
            return Loc.F("~{0} {1} (going rate {2}): change prices on the office laptop", Dishes.Name(dish), Money.Format(now), Money.Format(standard));
        }

        // (Display only: the menu board shows the menu; the laptop runs it.)
        public void Interact(PlayerInteractor interactor) { }
    }
}
