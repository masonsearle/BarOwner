using System.Collections.Generic;
using UnityEngine;

namespace BarOwner.Building
{
    /// <summary>A hand basin (with mirror) placed in build mode: customers wash up here after the loo.</summary>
    public class HandBasin : MonoBehaviour
    {
        public static readonly List<HandBasin> All = new();

        [SerializeField, Tooltip("Where a customer stands to wash; forward = facing the basin.")] private Transform standSpot;

        public Transform StandSpot => standSpot != null ? standSpot : transform;

        private void OnEnable() => All.Add(this);
        private void OnDisable() => All.Remove(this);

        public static HandBasin NearestUsable(Vector3 from)
        {
            HandBasin best = null;
            float bestDistance = float.MaxValue;
            foreach (var b in All)
            {
                if (b == null || !PubZones.IsIndoorOpen(b.transform.position + Vector3.up)) continue;
                float d = (b.transform.position - from).sqrMagnitude;
                if (d < bestDistance) { best = b; bestDistance = d; }
            }
            return best;
        }
    }
}
