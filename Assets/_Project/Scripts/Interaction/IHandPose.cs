using UnityEngine;

namespace BarOwner.Interaction
{
    /// <summary>What the player's floating hands do while holding [E] on something.</summary>
    public enum HandAction : byte { None, Press, Pull, Scrub, Spray }

    /// <summary>
    /// Optional, on a hold-to-use interactable: how the player's hands work it (pull a tap handle, scrub a spill,
    /// squeeze a sprayer) and where the hand goes. Without it the hand presses the spot you're looking at.
    /// </summary>
    public interface IHandPose
    {
        HandAction HandAction { get; }
        /// <summary>Where the working hand goes (world space); false = the spot you're looking at.</summary>
        bool TryGetHandPoint(out Vector3 point);
    }

    /// <summary>
    /// Optional, on a hold-to-use interactable: something for the other hand to hold while the working hand does
    /// the job (the glass stood on a tap's drip tray). Its centre, world space; false = nothing there.
    /// </summary>
    public interface IHandSupport
    {
        bool TryGetSupportPoint(out Vector3 point);
    }
}
