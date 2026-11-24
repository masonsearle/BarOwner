using BarOwner.Bar;
using BarOwner.Interaction;
using BarOwner.Player;
using UnityEngine;

namespace BarOwner.Decor
{
    /// <summary>One line in the furniture catalogue.</summary>
    public class DecorOrderButton : MonoBehaviour, IInteractable
    {
        [SerializeField] private DecorType type;

        public string GetPrompt(PlayerInteractor interactor)
        {
            if (DecorShop.Instance == null || !DecorShop.Instance.IsSpawned) return null;
            return $"~{DecorCatalog.Name(type)} ({Money.Format(DecorCatalog.PricePence(type))}): buy and place it in build mode [B]";
        }

        // (Display only: decor is bought in build mode.)
        public void Interact(PlayerInteractor interactor) { }
    }
}
