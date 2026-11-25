using BarOwner.Economy;
using BarOwner.Interaction;
using BarOwner.Player;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Bar
{
    /// <summary>One line on the cellar order board: "Order a Lager keg (£55.00)".</summary>
    public class KegOrderButton : MonoBehaviour, IInteractable
    {
        [SerializeField] private DrinkType drink = DrinkType.Lager;

        public string GetPrompt(PlayerInteractor interactor)
        {
            var supplier = KegSupplier.Instance;
            if (supplier == null || !supplier.IsSpawned) return null;
            string pending = supplier.PendingDeliveries > 0 ? Loc.F("   ({0} on the way)", supplier.PendingDeliveries) : "";
            var d = Drinks.OnLine(drink);
            return Loc.F("~{0} keg {1}: order on the office laptop (Orders){2}", Drinks.Name(d), Money.Format(KegSupplier.KegPricePence(d)), pending);
        }

        // (Display only: deliveries are ordered on the laptop.)
        public void Interact(PlayerInteractor interactor) { }
    }
}
