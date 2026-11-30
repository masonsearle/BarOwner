using System.Collections.Generic;
using UnityEngine;

namespace BarOwner.Bar
{
    /// <summary>
    /// Which bar pieces make up each bar. Counters, back bars and fridges close to each other (on the same floor)
    /// are one bar; two bars in different rooms are two. Bars are numbered left to right (Bar 1, Bar 2...).
    /// Worked out on demand and cached until the bar pieces change. Staff use it to stick to their own bar.
    /// </summary>
    public static class BarGroups
    {
        private const float JoinDistance = 2.3f; // a counter and the back bar behind it are ~1.5 m apart
        private static readonly List<List<BarPiece>> Groups = new();
        private static readonly Dictionary<BarPiece, int> GroupIndex = new();
        private static int _builtFrame = -1;
        private static int _builtCount = -1;
        private static Vector3 _builtSum;

        public static int Count { get { Refresh(); return Groups.Count; } }

        public static string Name(int group) => $"Bar {group + 1}";

        public static IReadOnlyList<BarPiece> Pieces(int group)
        {
            Refresh();
            return group >= 0 && group < Groups.Count ? Groups[group] : (IReadOnlyList<BarPiece>)System.Array.Empty<BarPiece>();
        }

        /// <summary>The middle of a bar (for labels).</summary>
        public static Vector3 CentreOf(int group)
        {
            Refresh();
            return group >= 0 && group < Groups.Count ? Centre(Groups[group]) : Vector3.zero;
        }

        public static int GroupOf(BarPiece piece)
        {
            Refresh();
            return piece != null && GroupIndex.TryGetValue(piece, out int g) ? g : -1;
        }

        /// <summary>The bar nearest this point (within range), or -1.</summary>
        public static int GroupAt(Vector3 p, float range = 3f)
        {
            Refresh();
            int best = -1;
            float bestDistance = range * range;
            foreach (var kv in GroupIndex)
            {
                if (kv.Key == null) continue;
                Vector3 d = kv.Key.transform.position - p;
                if (Mathf.Abs(d.y) > 2f) continue; // another floor
                float h = d.x * d.x + d.z * d.z;
                if (h < bestDistance) { bestDistance = h; best = kv.Value; }
            }
            return best;
        }

        private static void Refresh()
        {
            if (_builtFrame == Time.frameCount) return;
            _builtFrame = Time.frameCount;
            // Only rebuild when pieces are added, removed or moved.
            Vector3 sum = Vector3.zero;
            int count = 0;
            foreach (var b in BarPiece.All) if (b != null) { sum += b.transform.position; count++; }
            if (count == _builtCount && (sum - _builtSum).sqrMagnitude < 0.0001f) return;
            _builtCount = count;
            _builtSum = sum;

            Groups.Clear();
            GroupIndex.Clear();
            var pieces = new List<BarPiece>();
            foreach (var b in BarPiece.All) if (b != null) pieces.Add(b);
            var seen = new HashSet<BarPiece>();
            foreach (var start in pieces)
            {
                if (!seen.Add(start)) continue;
                var group = new List<BarPiece> { start };
                for (int i = 0; i < group.Count; i++)
                    foreach (var other in pieces)
                    {
                        if (seen.Contains(other)) continue;
                        Vector3 d = other.transform.position - group[i].transform.position;
                        if (Mathf.Abs(d.y) > 1f || d.x * d.x + d.z * d.z > JoinDistance * JoinDistance) continue;
                        seen.Add(other);
                        group.Add(other);
                    }
                Groups.Add(group);
            }
            // Number them left to right (then front to back) so "Bar 1" stays "Bar 1".
            Groups.Sort((a, b) =>
            {
                Vector3 ca = Centre(a), cb = Centre(b);
                int c = Building.UpperFloor.LevelOf(ca).CompareTo(Building.UpperFloor.LevelOf(cb)); // ground floor first
                if (c == 0) c = Mathf.RoundToInt(ca.x).CompareTo(Mathf.RoundToInt(cb.x));
                return c != 0 ? c : ca.z.CompareTo(cb.z);
            });
            for (int g = 0; g < Groups.Count; g++)
                foreach (var b in Groups[g]) GroupIndex[b] = g;
        }

        private static Vector3 Centre(List<BarPiece> group)
        {
            Vector3 s = Vector3.zero;
            foreach (var b in group) s += b.transform.position;
            return s / Mathf.Max(1, group.Count);
        }
    }
}
