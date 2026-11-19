using System.Collections.Generic;
using UnityEngine;

namespace BarOwner.Building
{
    /// <summary>
    /// How many people the pub can hold: one per <see cref="AreaPerPerson"/> m² of customer floor (indoor
    /// customer areas plus outdoor ones like a patio). Also what that many people need (seats, toilets,
    /// staff) so the HUD can tell you what you're short of. Worked out every few seconds on every machine.
    /// </summary>
    public static class PubCapacity
    {
        public const float AreaPerPerson = 1.6f;   // m² of customer floor each
        public const int Minimum = 6;
        public const int PeoplePerToilet = 20;
        public const int CustomersPerBarStaff = 15;
        public const float SeatShare = 0.5f;       // about half want a seat; the rest are happy to stand

        private const float Cell = 0.5f;
        private static readonly Vector2 Min = new(-12f, -9f), Max = new(18f, 16f);
        private static readonly List<Vector3> Spots = new();
        private static float _nextAt = -1f;
        private static int _capacity = Minimum;
        private static float _area;

        /// <summary>Most customers allowed in at once.</summary>
        public static int Capacity { get { Refresh(); return _capacity; } }

        /// <summary>Customer floor area in m².</summary>
        public static float Area { get { Refresh(); return _area; } }

        /// <summary>Centres of every half-metre of customer floor (for finding somewhere to stand).</summary>
        public static IReadOnlyList<Vector3> CustomerFloor { get { Refresh(); return Spots; } }

        public static int ToiletsNeeded => Mathf.Max(1, Mathf.CeilToInt(Capacity / (float)PeoplePerToilet));
        public static int SeatsWanted => Mathf.CeilToInt(Capacity * SeatShare);
        public static int BarStaffFor(int customers) => Mathf.Max(0, Mathf.CeilToInt(customers / (float)CustomersPerBarStaff));

        /// <summary>Work it out again now (e.g. straight after building).</summary>
        public static void MarkDirty() => _nextAt = -1f;

        private static void Refresh()
        {
            if (Time.unscaledTime < _nextAt) return;
            _nextAt = Time.unscaledTime + 3f;
            Spots.Clear();
            for (float x = Min.x + Cell * 0.5f; x < Max.x; x += Cell)
                for (float z = Min.y + Cell * 0.5f; z < Max.y; z += Cell)
                {
                    var p = new Vector3(x, 1f, z);
                    if (PubZones.IsPublic(p)) Spots.Add(new Vector3(x, 0f, z));
                }
            _area = Spots.Count * Cell * Cell;
            _capacity = Mathf.Max(Minimum, Mathf.FloorToInt(_area / AreaPerPerson));
        }
    }
}
