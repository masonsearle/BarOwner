using BarOwner.Bar;
using BarOwner.Interaction;
using BarOwner.Player;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Decor
{
    /// <summary>One line in the furniture catalogue.</summary>
    public class DecorOrderButton : MonoBehaviour, IInteractable
    {
        [SerializeField] private DecorType type;

        public string GetPrompt(PlayerInteractor interactor)
        {
            if (DecorShop.Instance == null || !DecorShop.Instance.IsSpawned) return null;
            return Loc.F("~{0} ({1}): buy and place it in build mode [B]", DecorCatalog.Name(type), Money.Format(DecorCatalog.PricePence(type)));
        }

        // (Display only: decor is bought in build mode.)
        public void Interact(PlayerInteractor interactor) { }
    }
}
