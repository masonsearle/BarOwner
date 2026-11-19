using System.Collections.Generic;
using UnityEngine;

namespace BarOwner.Building
{
    /// <summary>
    /// A toilet cubicle placed in build mode. Customers queue outside its door, use it, then wash
    /// their hands at the nearest <see cref="HandBasin"/>. Only counts once its room is open.
    /// </summary>
    public class ToiletCubicle : MonoBehaviour
    {
        public static readonly List<ToiletCubicle> All = new();

        [SerializeField, Tooltip("Where a customer stands inside; forward = facing out of the door.")] private Transform useSpot;
        [SerializeField, Tooltip("How far outside the door to wait (m).")] private float queueDistance = 1.3f;

        public Transform UseSpot => useSpot != null ? useSpot : transform;

        /// <summary>Just outside the door.</summary>
        public Vector3 QueuePoint => UseSpot.position + UseSpot.forward * queueDistance;

        /// <summary>In an open part of the building (not boarded up).</summary>
        public bool Usable => PubZones.IsIndoorOpen(transform.position + Vector3.up);

        private void OnEnable() => All.Add(this);
        private void OnDisable() => All.Remove(this);

        public static bool AnyUsable
        {
            get
            {
                foreach (var c in All) if (c != null && c.Usable) return true;
                return false;
            }
        }

        public static ToiletCubicle NearestUsable(Vector3 from)
        {
            ToiletCubicle best = null;
            float bestDistance = float.MaxValue;
            foreach (var c in All)
            {
                if (c == null || !c.Usable) continue;
                float d = (c.transform.position - from).sqrMagnitude;
                if (d < bestDistance) { best = c; bestDistance = d; }
            }
            return best;
        }
    }
}
