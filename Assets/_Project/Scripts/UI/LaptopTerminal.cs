using BarOwner.Interaction;
using BarOwner.Player;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.UI
{
    /// <summary>The laptop on the office desk: look at it and press E to open the <see cref="LaptopScreen"/>.</summary>
    public class LaptopTerminal : MonoBehaviour, IInteractable
    {
        public string GetPrompt(PlayerInteractor interactor) => Loc.T("Use the laptop (staff, hiring, texts, prices, orders, accounts)");

        public void Interact(PlayerInteractor interactor) => LaptopScreen.Open();
    }
}
