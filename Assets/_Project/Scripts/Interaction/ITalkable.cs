using BarOwner.Player;

namespace BarOwner.Interaction
{
    /// <summary>
    /// Someone you can talk to with the Talk key (F) while looking at them: opens a conversation
    /// (customers show their ID and chat). Runs on the LOCAL client.
    /// </summary>
    public interface ITalkable
    {
        /// <summary>"Talk to Sue Taylor". Null = can't talk right now.</summary>
        string GetTalkPrompt(PlayerInteractor interactor);

        void Talk(PlayerInteractor interactor);
    }
}

namespace BarOwner.Interaction
{
    /// <summary>An interactable you can use from further away than arm's length (e.g. the dartboard from the oche).</summary>
    public interface ILongReach
    {
        /// <summary>The longest reach anything uses (the interaction raycast goes this far).</summary>
        public const float MaxReach = 4f;

        float Reach { get; }
    }
}
