using BarOwner.Economy;
using BarOwner.Interaction;
using BarOwner.Player;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Bar
{
    /// <summary>Order board line: buy another box of pint glasses (they go straight onto the rack).</summary>
    public class GlassOrderButton : MonoBehaviour, IInteractable
    {
        public string GetPrompt(PlayerInteractor interactor)
        {
            var sink = GlassSink.Instance;
            if (sink == null || !sink.IsSpawned) return null;
            return Loc.F("~You own {0} pint glasses: buy more on the office laptop (Orders)", sink.Owned);
        }

        // (Display only.)
        public void Interact(PlayerInteractor interactor) { }
    }
}
