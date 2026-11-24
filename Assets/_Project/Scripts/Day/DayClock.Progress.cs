using Unity.Netcode;

namespace BarOwner.Day
{
    /// <summary>Tutorial milestones: things that happened once, which the guide can't see in the world afterwards.</summary>
    public enum Milestone : byte
    {
        LaptopOpened = 0,
        CellarVisited = 1,
        Opened = 2,
        FirstServe = 3,
        FirstRingUp = 4,
        FirstWash = 5,
    }

    /// <summary>
    /// The pub's progress through the first week, synced with the clock: "everything unlocked" (a pub started with
    /// the tutorial skipped, and older saves) and the tutorial milestones reached (saved with the pub).
    /// </summary>
    public partial class DayClock
    {
        private readonly NetworkVariable<bool> _everythingUnlocked = new(false);
        private readonly NetworkVariable<int> _milestones = new(0);

        public bool EverythingUnlocked => _everythingUnlocked.Value;
        public int MilestoneMask => _milestones.Value;
        public bool Reached(Milestone m) => (_milestones.Value & (1 << (int)m)) != 0;

        /// <summary>SERVER (loading or starting a pub).</summary>
        public void ServerSetProgress(bool everythingUnlocked, int milestones)
        {
            if (!IsServer) return;
            _everythingUnlocked.Value = everythingUnlocked;
            _milestones.Value = milestones;
        }

        /// <summary>SERVER: mark a milestone (cheap to call every time: only the first one counts).</summary>
        public void ServerReach(Milestone m)
        {
            if (!IsServer || Reached(m)) return;
            _milestones.Value |= 1 << (int)m;
        }

        /// <summary>A client noticed a milestone only it can see (opened the laptop, went down the cellar).</summary>
        [Rpc(SendTo.Server)]
        public void RequestReachRpc(Milestone m)
        {
            if (m == Milestone.LaptopOpened || m == Milestone.CellarVisited) ServerReach(m);
        }
    }
}
