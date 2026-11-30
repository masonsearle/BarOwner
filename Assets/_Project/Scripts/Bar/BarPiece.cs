using System.Collections.Generic;
using UnityEngine;

namespace BarOwner.Bar
{
    public enum BarPieceKind : byte
    {
        Counter = 0,   // the bar itself: customers order at the front, staff work behind
        BackBar = 1,   // a cabinet behind the bar (against a wall) for the glass rack and sink
    }

    /// <summary>
    /// A 1 m section of bar, placed in build mode. Customers stand at its customer spot to order (counters
    /// only); staff stand at its staff point to work it; one fixture (tap, till, rack, sink) can sit on top.
    /// The strip behind a counter (and in front of a back bar) is the staff side of the bar.
    /// Local layout: counters face their customers along +Z, so staff work on the -Z side; back bars
    /// face the staff along +Z.
    /// </summary>
    public class BarPiece : MonoBehaviour
    {
        public static readonly List<BarPiece> All = new();

        [SerializeField] private BarPieceKind kind;
        [SerializeField, Tooltip("Where a customer stands to order; forward = facing the bar. Counters only.")] private Transform customerSpot;
        [SerializeField, Tooltip("Where staff stand to work this piece.")] private Transform staffPoint;
        [SerializeField, Tooltip("Where a fixture sits on top.")] private Transform fixtureSlot;

        public BarPieceKind Kind => kind;
        public bool IsCounter => kind == BarPieceKind.Counter;
        public Transform CustomerSpot => customerSpot;
        public Vector3 StaffPosition => staffPoint != null ? staffPoint.position : transform.position;
        public Vector3 SlotPosition => fixtureSlot != null ? fixtureSlot.position : transform.position + Vector3.up * 1.1f;

        private void OnEnable() => All.Add(this);
        private void OnDisable() => All.Remove(this);

        /// <summary>The fixture sitting on this piece, if any.</summary>
        public BarFixture Fixture
        {
            get
            {
                foreach (var f in BarFixture.All)
                    if (f != null && Horizontal(f.transform.position - transform.position) < 0.2f && Mathf.Abs(f.transform.position.y - transform.position.y) < 2f) return f;
                return null;
            }
        }

        /// <summary>The bar piece at (or nearest to) this point, within range.</summary>
        public static BarPiece At(Vector3 p, float range)
        {
            BarPiece best = null;
            float bestDistance = range;
            foreach (var b in All)
            {
                if (b == null || Mathf.Abs(b.transform.position.y - p.y) > 2f) continue; // (same floor)
                float d = Horizontal(b.transform.position - p);
                if (d < bestDistance) { best = b; bestDistance = d; }
            }
            return best;
        }

        /// <summary>The nearest spot behind the bar for staff to stand (or the point itself if there's no bar).</summary>
        public static Vector3 NearestStaffPoint(Vector3 p)
        {
            Vector3 best = p;
            float bestDistance = float.MaxValue;
            foreach (var b in All)
            {
                if (b == null) continue;
                float d = Horizontal(b.StaffPosition - p);
                if (d < bestDistance) { best = b.StaffPosition; bestDistance = d; }
            }
            return best;
        }

        /// <summary>Is this point in the staff strip of this piece (behind a counter / in front of a back bar)?</summary>
        public bool InStaffArea(Vector3 p)
        {
            Vector3 local = transform.InverseTransformPoint(p);
            if (Mathf.Abs(local.x) > 0.55f || local.y < -0.5f || local.y > 3.5f) return false;
            return kind == BarPieceKind.Counter ? local.z < -0.28f && local.z > -1.45f : local.z > 0.2f && local.z < 1.45f;
        }

        public static bool AnyStaffAreaContains(Vector3 p)
        {
            foreach (var b in All) if (b != null && b.InStaffArea(p)) return true;
            return false;
        }

        private static float Horizontal(Vector3 d) => new Vector2(d.x, d.z).magnitude;
    }
}
