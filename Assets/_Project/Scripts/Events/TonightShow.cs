using System.Collections.Generic;
using BarOwner.Customers;
using BarOwner.Day;
using Unity.Netcode;
using UnityEngine;

namespace BarOwner.Events
{
    /// <summary>
    /// Base for what actually happens on a theme night (quiz, karaoke, band, match). One component per night lives on
    /// the EventSchedule object; the one matching tonight's theme runs. It says when the crowd should gather at the
    /// stage (the mic stand, the amp or the telly), whether they dance, and what the floating show board says.
    /// </summary>
    public abstract class TonightShow : NetworkBehaviour
    {
        private static readonly List<TonightShow> Shows = new();

        /// <summary>Tonight's show, if there is one (everyone).</summary>
        public static TonightShow Current
        {
            get
            {
                foreach (var s in Shows) if (s != null && s.IsTonight) return s;
                return null;
            }
        }

        protected abstract ThemeNight Theme { get; }

        public bool IsTonight => IsSpawned && EventSchedule.Instance != null && EventSchedule.Instance.Tonight == Theme && EventSchedule.Instance.Anchor != null;

        /// <summary>SERVER: should customers wander over and watch right now?</summary>
        public virtual bool ServerCrowdWanted => false;

        /// <summary>Do the watchers dance (music) or just watch (the match, the quiz)?</summary>
        public virtual bool CrowdDances => false;

        /// <summary>Which customer types are keenest (0..1 chance per look).</summary>
        public virtual float Keenness(CustomerType type) => 0.4f;

        /// <summary>The floating board above the stage (null = hidden).</summary>
        public virtual string BoardText => null;

        /// <summary>What E does at the stage kit tonight (null = nothing; the kit can still be picked up).</summary>
        public virtual string GetStagePrompt(Player.PlayerInteractor interactor) => null;
        public virtual void StageInteract(Player.PlayerInteractor interactor) { }

        public override void OnNetworkSpawn() => Shows.Add(this);
        public override void OnNetworkDespawn() => Shows.Remove(this);

        protected static bool Serving => DayClock.Instance != null && DayClock.Instance.IsServing;
        protected static float Hour => DayClock.Instance != null ? DayClock.Instance.Hour : 0f;
        protected static EventSchedule Schedule => EventSchedule.Instance;
        protected static double Now => NetworkManager.Singleton != null ? NetworkManager.Singleton.ServerTime.Time : Time.timeAsDouble;

        /// <summary>SERVER: everyone near the stage reacts (one of them says the line).</summary>
        protected void ServerCrowd(bool cheer, string line, float radius = 7f)
        {
            if (!IsServer || Schedule == null || Schedule.Anchor == null) return;
            Vector3 stage = Schedule.StagePosition;
            bool said = false;
            foreach (var c in Customer.All)
            {
                if (c == null || !c.IsSpawned || c.IsPerforming) continue;
                if (Vector3.Distance(c.transform.position, stage) > radius) continue;
                c.ServerCrowdReact(cheer, !said && line != null && Random.value < 0.5f ? line : null);
                if (line != null) said = true;
            }
        }

        /// <summary>SERVER: nudge the mood of everyone watching (in range of the stage).</summary>
        protected void ServerCrowdMood(float delta, string note, float radius = 9f)
        {
            if (!IsServer || Schedule == null || Schedule.Anchor == null) return;
            Vector3 stage = Schedule.StagePosition;
            foreach (var c in Customer.All)
                if (c != null && c.IsSpawned && Vector3.Distance(c.transform.position, stage) <= radius) c.ServerAdjustMood(delta, note);
        }
    }
}
