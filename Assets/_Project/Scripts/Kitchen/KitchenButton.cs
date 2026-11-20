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
                return $"Order a box of {Dishes.BoxSize(dish)} {name} ({Money.Format(Dishes.BoxPrice(dish))}){pending}";
            }
            int now = kitchen.Price(dish), standard = Dishes.StandardPrice(dish);
            return $"{(priceDelta > 0 ? "Raise" : "Lower")} {name} price {(priceDelta > 0 ? "+" : "-")}{Money.Format(Mathf.Abs(priceDelta))} (now {Money.Format(now)}, going rate {Money.Format(standard)})";
        }

        public void Interact(PlayerInteractor interactor)
        {
            var kitchen = Kitchen.Instance;
            if (kitchen == null) return;
            if (priceDelta == 0) kitchen.RequestOrderRpc(dish);
            else kitchen.RequestPriceChangeRpc(dish, priceDelta);
        }
    }
}
