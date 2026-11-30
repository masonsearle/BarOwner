using BarOwner.Audio;
using BarOwner.Localization;
using BarOwner.Player;
using BarOwner.UI;
using Unity.Netcode;
using UnityEngine;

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

    /// <summary>The big, clip-worthy beats (GDD L11): each gets a sound, a camera kick and a word on screen.</summary>
    public enum Moment : byte
    {
        ChuckedOut,
        FakeIdBust,
        Goal,
        OneEighty,
        TierUp,
        KegBack,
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

        private bool _openingKegDone;

        /// <summary>
        /// SERVER, every frame while open: on a tutorial pub's opening night, the lager keg gets low at about 20:40
        /// so it runs dry around 21:00 (a guided keg change on night 1; the spare's in the cellar).
        /// </summary>
        private void ServerOpeningNightKeg()
        {
            if (_openingKegDone || EverythingUnlocked || Progression.Day != 1 || Hour < 20.65f) return;
            _openingKegDone = true;
            foreach (var s in Bar.KegSocket.All)
                if (s != null && s.IsSpawned && s.Line == Bar.DrinkType.Lager && s.HasBeer) { s.ServerNearlyEmpty(4f); break; }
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
    
        // ---------------------------------------------------------------- moments

        /// <summary>SERVER: play a moment for everyone (each player feels it by how close they are).</summary>
        public void ServerMoment(Moment moment, Vector3 at)
        {
            if (IsServer) MomentRpc(moment, at);
        }

        [Rpc(SendTo.Everyone)]
        private void MomentRpc(Moment moment, Vector3 at)
        {
            var me = PlayerMotor.LocalPlayer;
            bool near = me != null && (me.transform.position - at).sqrMagnitude < 14f * 14f;
            switch (moment)
            {
                case Moment.ChuckedOut:
                    Sfx.At(Sfx.CrowdCheer, at, 0.75f);
                    CameraShake.Kick(at, 0.35f, 10f);
                    if (near) PlayerHUD.ShowLocalMessage(Loc.T("Chucked out!"), 1.6f);
                    break;
                case Moment.FakeIdBust:
                    Sfx.At(Sfx.Thud, at, 1f);
                    Sfx.At(Sfx.CrowdCheer, at, 0.45f);
                    CameraShake.Kick(at, 0.5f, 10f);
                    if (near) PlayerHUD.ShowLocalMessage(Loc.T("BUSTED: fake ID!"), 2f);
                    break;
                case Moment.Goal:
                    CameraShake.Kick(at, 0.45f, 25f);
                    break;
                case Moment.OneEighty:
                    CameraShake.Kick(at, 0.5f, 18f);
                    break;
                case Moment.KegBack:
                    Sfx.At(Sfx.CrowdCheer, at, 0.5f);
                    CameraShake.Kick(at, 0.25f, 12f);
                    if (near) PlayerHUD.ShowLocalMessage(Loc.T("Back on!"), 1.4f);
                    break;
                case Moment.TierUp:
                    Sfx.Ui(Sfx.Hired, 0.8f);
                    CameraShake.Kick(0.3f);
                    break;
            }
        }
    }
}
