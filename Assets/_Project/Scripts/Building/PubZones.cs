using System;
using UnityEngine;

namespace BarOwner.Building
{
    /// <summary>
    /// Named boxes describing the building: which bits are customer areas (for ambience, glass
    /// collecting, decor) and which belong to an expansion. One per scene; the scene builder fills it.
    /// </summary>
    public class PubZones : MonoBehaviour
    {
        [Serializable]
        public struct Zone
        {
            public string name;
            public Bounds bounds;
            [Tooltip("Customer area (counts for ambience; staff clear glasses here).")] public bool isPublic;
            [Tooltip("Only counts once this expansion is unlocked. -1 = always open.")] public int expansion;
            [Tooltip("Outdoors (no roof).")] public bool outdoors;
        }

        public static PubZones Instance { get; private set; }

        [SerializeField] private Zone[] zones = Array.Empty<Zone>();
        [SerializeField, Tooltip("The staff side of the bar counter (not public even though it's in the bar room).")]
        private Bounds[] behindBar = Array.Empty<Bounds>();
        [SerializeField, Tooltip("The land you own round the building: build walls on it to make new rooms.")]
        private Bounds land = new(new Vector3(8f, 1.5f, 4.5f), new Vector3(18f, 3.2f, 21f));

        private void Awake() => Instance = this;

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>
        /// Is this point in a customer area that's currently open (and not behind the bar)? Floor painted
        /// in build mode (customer area / staff only) overrides the building's defaults.
        /// </summary>
        public static bool IsPublic(Vector3 p)
        {
            if (Instance == null) return false;
            if (IsBehindBar(p)) return false;
            if (RoomPainter.TryGet(p, out var painted) && IsIndoorOpen(p)) return painted == RoomType.Customer;
            return IsPublicByDefault(p);
        }

        /// <summary>On the land you own (whether or not there's a room built there yet).</summary>
        public static bool OnLand(Vector3 p)
        {
            if (Instance == null) return false;
            var b = Instance.land;
            return p.x >= b.min.x && p.x <= b.max.x && p.z >= b.min.z && p.z <= b.max.z;
        }

        /// <summary>Inside the building you started with (its own fixed rooms), ignoring anything built on the land.</summary>
        public static bool InFixedBuilding(Vector3 p)
        {
            if (Instance == null) return false;
            foreach (var z in Instance.zones)
                if (!z.outdoors && IsOpen(z) && z.bounds.Contains(p)) return true;
            return false;
        }

        /// <summary>Customer area according to the building alone (ignoring paint).</summary>
        public static bool IsPublicByDefault(Vector3 p)
        {
            if (Instance == null || IsBehindBar(p)) return false;
            foreach (var z in Instance.zones)
                if (z.isPublic && IsOpen(z) && z.bounds.Contains(p)) return true;
            if (RoomBuilder.IsBuilt(p)) return true; // rooms you've built start as customer area (paint to change)
            if (RoomBuilder.IsRoofTerrace(p)) return true; // the open roof upstairs: a roof terrace
            return RoomPainter.IsOutdoorArea(p);     // patio/decking/gravel laid on open land: outdoor customer area
        }

        /// <summary>The staff side of the bar: behind any counter (or in front of a back bar) you've built.</summary>
        public static bool IsBehindBar(Vector3 p)
        {
            if (Bar.BarPiece.AnyStaffAreaContains(p)) return true;
            if (Instance == null) return false;
            foreach (var b in Instance.behindBar) if (b.Contains(p)) return true;
            return false;
        }

        /// <summary>Indoors and usable: the starting building, or a room you've closed in on your land.</summary>
        public static bool IsIndoorOpen(Vector3 p) => InFixedBuilding(p) || RoomBuilder.IsBuilt(p);

        public static bool IsOpen(Zone z) => z.expansion < 0 || ExpansionManager.IsUnlocked((ExpansionId)z.expansion);

        private void OnDrawGizmosSelected()
        {
            foreach (var z in zones)
            {
                Gizmos.color = z.isPublic ? new Color(0.2f, 0.9f, 0.6f, 0.25f) : new Color(0.7f, 0.4f, 1f, 0.25f);
                Gizmos.DrawCube(z.bounds.center, z.bounds.size);
            }
            Gizmos.color = new Color(0.6f, 0.45f, 0.2f, 0.15f);
            Gizmos.DrawCube(land.center, land.size);
            Gizmos.color = new Color(1f, 0.5f, 0.1f, 0.35f);
            foreach (var b in behindBar) Gizmos.DrawCube(b.center, b.size);
        }
    }
}
