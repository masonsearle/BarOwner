using BarOwner.Bar;
using BarOwner.Interaction;
using BarOwner.Player;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Economy
{
    /// <summary>A − or + button on the price board. Changes the drink's price by <see cref="deltaPence"/>.</summary>
    public class PriceButton : MonoBehaviour, IInteractable
    {
        [SerializeField] private DrinkType drink = DrinkType.Lager;
        [SerializeField] private int deltaPence = 10;

        public string GetPrompt(PlayerInteractor interactor)
        {
            var ledger = PubLedger.Instance;
            if (ledger == null || !ledger.IsSpawned) return null;
            return Loc.F("~{0} {1} (going rate {2}): change prices on the office laptop", Drinks.Name(drink), Money.Format(ledger.PricePence(drink)), Money.Format(Drinks.PricePence(drink)));
        }

        // (Display only: the price list shows what you charge; the laptop sets it.)
        public void Interact(PlayerInteractor interactor) { }
    }
}
