using System;
using System.Collections.Generic;
using UnityEngine;

namespace BarOwner.Building
{
    /// <summary>
    /// A staircase from the ground floor up to the first floor (GDD M28). Its origin is the middle of its footprint;
    /// it climbs towards local +Z. A ramp collider under the steps is what people (and the NavMesh) walk on; the
    /// footprint is a trigger. The first floor cuts a stairwell over its upper two thirds.
    /// </summary>
    public class Staircase : MonoBehaviour
    {
        public const float Length = 5.5f, Width = 1.2f;

        public static readonly List<Staircase> All = new();
        /// <summary>A staircase was put in, taken out or moved (the first floor recuts its stairwells).</summary>
        public static event Action Changed;

        [SerializeField, Tooltip("The sloping box people walk on.")] private BoxCollider ramp;

        private Vector3 _lastPos;
        private Quaternion _lastRot;

        public BoxCollider Ramp => ramp;

        /// <summary>The hole in the first floor (world XZ), over the part of the stairs without headroom.</summary>
        public Rect Stairwell
        {
            get
            {
                Vector3 a = transform.TransformPoint(new Vector3(-Width * 0.5f - 0.05f, 0f, -Length / 6f));
                Vector3 b = transform.TransformPoint(new Vector3(Width * 0.5f + 0.05f, 0f, Length * 0.5f + 0.05f));
                return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.z, b.z), Mathf.Max(a.x, b.x), Mathf.Max(a.z, b.z));
            }
        }

        /// <summary>Is this point (XZ) over any staircase's stairwell?</summary>
        public static bool InStairwell(Vector3 p)
        {
            foreach (var s in All)
                if (s != null && s.isActiveAndEnabled && s.Stairwell.Contains(new Vector2(p.x, p.z))) return true;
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
