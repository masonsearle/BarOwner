using BarOwner.Bar;
using BarOwner.Interaction;
using BarOwner.Player;
using UnityEngine;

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
                string pending = kitchen.PendingDeliveries > 0 ? $"   ({kitchen.PendingDeliveries} on the way)" : "";
                return $"~{kitchen.Stock(dish)} {name} in the fridge: order food on the office laptop (Orders){pending}";
            }
            int now = kitchen.Price(dish), standard = Dishes.StandardPrice(dish);
            return $"~{Dishes.Name(dish)} {Money.Format(now)} (going rate {Money.Format(standard)}): change prices on the office laptop";
        }

        // (Display only: the menu board shows the menu; the laptop runs it.)
        public void Interact(PlayerInteractor interactor) { }
    }
}
