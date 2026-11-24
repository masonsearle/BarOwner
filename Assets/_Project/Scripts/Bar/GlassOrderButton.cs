using BarOwner.Economy;
using BarOwner.Interaction;
using BarOwner.Player;
using UnityEngine;

namespace BarOwner.Bar
{
    /// <summary>Order board line: buy another box of pint glasses (they go straight onto the rack).</summary>
    public class GlassOrderButton : MonoBehaviour, IInteractable
    {
        public string GetPrompt(PlayerInteractor interactor)
        {
            var sink = GlassSink.Instance;
            if (sink == null || !sink.IsSpawned) return null;
            return $"~You own {sink.Owned} pint glasses: buy more on the office laptop (Orders)";
        }

        // (Display only.)
        public void Interact(PlayerInteractor interactor) { }
    }
}
