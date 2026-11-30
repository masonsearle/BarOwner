using UnityEngine;

namespace BarOwner.Building
{
    /// <summary>Marks a roof surface (pitched or flat): roof items go on these, and they never block placing things.</summary>
    public class RoofSurface : MonoBehaviour
    {
        /// <summary>Is there a roof (or the roof deck) right under this point?</summary>
        public static bool Under(Vector3 p, float tolerance = 0.35f)
        {
            var hits = Physics.RaycastAll(p + Vector3.up * 2f, Vector3.down, 2f + tolerance + 0.5f, ~0, QueryTriggerInteraction.Ignore);
            foreach (var h in hits)
                if ((h.collider.GetComponentInParent<RoofSurface>() != null || h.collider.GetComponentInParent<UpperFloor>() != null)
                    && Mathf.Abs(h.point.y - p.y) < tolerance) return true;
            return false;
        }

        public static bool IsRoof(Collider c) => c != null && (c.GetComponentInParent<RoofSurface>() != null || c.GetComponentInParent<UpperFloor>() != null);
    }
}
