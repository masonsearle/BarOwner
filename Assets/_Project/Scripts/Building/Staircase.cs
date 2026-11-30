using System;
using System.Collections.Generic;
using UnityEngine;

namespace BarOwner.Building
{
    /// <summary>
    /// A staircase from the ground floor up to the first floor (GDD M28): straight, or turning left or right at a
    /// half landing (build mode: [T] while placing or moving it changes the shape, like The Sims). Its origin is the
    /// middle of its footprint; it starts climbing towards local +Z. Ramp colliders under the steps are what people
    /// (and the NavMesh) walk on; the footprint is a trigger. The deck cuts a stairwell wherever there's no headroom.
    /// </summary>
    public class Staircase : MonoBehaviour
    {
        public const float Length = 4.6f, Width = 1.2f;
        /// <summary>A turning staircase: two 2.3 m flights and a 1.2 m half landing; 3.5 m square overall.</summary>
        public const float Flight = 2.3f, TurnSize = Width + Flight;

        public static readonly List<Staircase> All = new();
        /// <summary>A staircase was put in, taken out or moved (the deck recuts its stairwells).</summary>
        public static event Action Changed;

        [SerializeField, Tooltip("0 = straight, -1 = turns left at the landing, 1 = turns right.")] private int turn;
        [SerializeField, Tooltip("The sloping boxes (and the landing) people walk on.")] private BoxCollider[] ramps;
        [SerializeField, HideInInspector] private BoxCollider ramp; // (older prefabs: one straight ramp)

        private Vector3 _lastPos;
        private Quaternion _lastRot;

        public int Turn => turn;
        public IEnumerable<BoxCollider> Ramps
        {
            get
            {
                if (ramps != null) foreach (var r in ramps) if (r != null) yield return r;
                if (ramp != null) yield return ramp;
            }
        }

        /// <summary>Where you step off at the top (local), at floor level.</summary>
        public Vector3 ExitLocal => turn == 0 ? new Vector3(0f, 0f, Length * 0.5f - 0.3f)
            : new Vector3(turn * (TurnSize * 0.5f - 0.3f), 0f, TurnSize * 0.5f - Width * 0.5f);

        /// <summary>The holes in the deck (local XZ rects) over the parts of the stairs without headroom.</summary>
        public static IEnumerable<Rect> WellsLocal(int turn, float pad = 0.05f)
        {
            if (turn == 0)
            {
                // From about 30% up (where your head would reach the ceiling) to the top.
                yield return Rect.MinMaxRect(-Width * 0.5f - pad, -Length * 0.5f + Length * 0.3f, Width * 0.5f + pad, Length * 0.5f + pad);
                yield break;
            }
            float h = TurnSize * 0.5f;
            // The first flight's top third and the landing (x on the far side from the turn), then the second flight.
            float fx0 = -turn * h, fx1 = -turn * (h - Width);
            yield return Rect.MinMaxRect(Mathf.Min(fx0, fx1) - pad, -h + Flight * 0.5f, Mathf.Max(fx0, fx1) + pad, h + pad);
            float sx0 = -turn * (h - Width), sx1 = turn * h;
            yield return Rect.MinMaxRect(Mathf.Min(sx0, sx1) - pad, h - Width - pad, Mathf.Max(sx0, sx1) + pad, h + pad);
        }

        /// <summary>The stairwells in world XZ (a touch wider than the stairs).</summary>
        public IEnumerable<Rect> Wells => WellsWorld(0.05f);

        /// <summary>The stairwells in world XZ, exactly the stairs' width.</summary>
        public IEnumerable<Rect> ExactWells => WellsWorld(0f);

        private IEnumerable<Rect> WellsWorld(float pad)
        {
            {
                foreach (var r in WellsLocal(turn, pad))
                {
                    Vector3 a = transform.TransformPoint(new Vector3(r.xMin, 0f, r.yMin));
                    Vector3 b = transform.TransformPoint(new Vector3(r.xMax, 0f, r.yMax));
                    yield return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.z, b.z), Mathf.Max(a.x, b.x), Mathf.Max(a.z, b.z));
                }
            }
        }

        /// <summary>Is this point (XZ) over any staircase's stairwell?</summary>
        public static bool InStairwell(Vector3 p)
        {
            var q = new Vector2(p.x, p.z);
            foreach (var s in All)
            {
                if (s == null || !s.isActiveAndEnabled) continue;
                foreach (var r in s.Wells) if (r.Contains(q)) return true;
            }
            return false;
        }

        private void OnEnable()
        {
            All.Add(this);
            _lastPos = transform.position;
            _lastRot = transform.rotation;
            Changed?.Invoke();
        }

        private void OnDisable()
        {
            All.Remove(this);
            Changed?.Invoke();
        }

        private void LateUpdate()
        {
            if ((transform.position - _lastPos).sqrMagnitude < 0.0001f && Quaternion.Angle(transform.rotation, _lastRot) < 0.5f) return;
            _lastPos = transform.position;
            _lastRot = transform.rotation;
            Changed?.Invoke();
        }
    }
}
