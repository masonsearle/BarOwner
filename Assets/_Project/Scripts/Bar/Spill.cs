using System.Collections.Generic;
using BarOwner.Interaction;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Bar
{
    /// <summary>
    /// A puddle of beer on the floor (drunk customers spill their pints). Hold [E] to mop it up; a
    /// cleaner does it too. Spills make the place feel grotty and customers notice.
    /// </summary>
    public class Spill : HoldToClean
    {
        public static readonly List<Spill> All = new();

        public override bool NeedsCleaning => true;
        protected override string CleanPrompt => Loc.T("Mop up the spill");

        protected override void OnEnable()
        {
            base.OnEnable();
            All.Add(this);
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            All.Remove(this);
        }

        protected override void ServerCleaned() => NetworkObject.Despawn();

        public override void OnNetworkSpawn() => UI.PubAlerts.Raise(Loc.T("Spillage! Someone's dropped their pint: grab a mop (hold E)"), UI.AlertKind.Warning);
    }
}
