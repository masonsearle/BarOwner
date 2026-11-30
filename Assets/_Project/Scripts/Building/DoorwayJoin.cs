using System.Collections.Generic;
using UnityEngine;

namespace BarOwner.Building
{
    /// <summary>
    /// Doorways side by side in the same wall line open up into one wide arch: the posts between them go (and so do
    /// their colliders), and the door frame runs across. Each doorway checks its neighbours now and then on every
    /// machine, so nothing is networked. With art that has separate jambs (Jamb_L / Jamb_R) the art stays; otherwise a
    /// joined doorway shows its greybox pieces until the art is split.
    /// </summary>
    public class DoorwayJoin : MonoBehaviour
    {
        private static readonly List<DoorwayJoin> All = new();

        private GameObject _postL, _postR, _jambL, _jambR;
        private Transform _frame;
        private Vector3 _frameHome, _frameScale;
        private readonly List<Renderer> _greybox = new(), _art = new();
        private bool _joinL, _joinR, _applied;
        private float _next;

        private void Awake()
        {
            foreach (Transform child in transform)
            {
                if (child.name == "Post") { if (child.localPosition.x < 0f) _postL = child.gameObject; else _postR = child.gameObject; }
                else if (child.name == "Frame") _frame = child;
                if (child.name is "Post" or "Header" or "Frame" && child.TryGetComponent(out Renderer r)) _greybox.Add(r);
                if (child.name.StartsWith("Prop_Doorway"))
                {
                    _art.AddRange(child.GetComponentsInChildren<Renderer>(true));
                    _jambL = FindDeep(child, "Jamb_L");
                    _jambR = FindDeep(child, "Jamb_R");
                }
            }
            if (_frame != null) { _frameHome = _frame.localPosition; _frameScale = _frame.localScale; }
        }

        private static GameObject FindDeep(Transform t, string name)
        {
            foreach (var c in t.GetComponentsInChildren<Transform>(true)) if (c.name == name) return c.gameObject;
            return null;
        }

        private void OnEnable() => All.Add(this);
        private void OnDisable() => All.Remove(this);

        private void Update()
        {
            if (Time.time < _next) return;
            _next = Time.time + 0.4f + Random.value * 0.2f;
            bool l = Neighbour(-1f), r = Neighbour(1f);
            if (_applied && l == _joinL && r == _joinR) return;
            Apply(l, r);
        }

        private bool Neighbour(float side)
        {
            Vector3 want = transform.position + transform.right * side; // 1 m pieces, side by side along local X
            float yaw = transform.eulerAngles.y;
            foreach (var d in All)
            {
                if (d == this || d == null) continue;
                if ((d.transform.position - want).sqrMagnitude > 0.01f) continue;
                if (Mathf.Abs(Mathf.DeltaAngle(d.transform.eulerAngles.y % 180f, yaw % 180f)) < 1f) return true;
            }
            return false;
        }

        private void Apply(bool l, bool r)
        {
            _applied = true;
            _joinL = l;
            _joinR = r;
            if (_postL != null) _postL.SetActive(!l);
            if (_postR != null) _postR.SetActive(!r);
            bool splitArt = _jambL != null && _jambR != null;
            if (splitArt)
            {
                _jambL.SetActive(!l);
                _jambR.SetActive(!r);
            }
            else if (_art.Count > 0)
            {
                // Art in one piece: show the greybox while joined (its posts can come out), the art otherwise.
                bool greybox = l || r;
                foreach (var a in _art) if (a != null) a.enabled = !greybox;
                foreach (var g in _greybox) if (g != null) g.enabled = greybox;
            }
            if (_frame != null)
            {
                float left = l ? -0.5f : _frameHome.x - _frameScale.x * 0.5f, right = r ? 0.5f : _frameHome.x + _frameScale.x * 0.5f;
                _frame.localPosition = new Vector3((left + right) * 0.5f, _frameHome.y, _frameHome.z);
                _frame.localScale = new Vector3(right - left, _frameScale.y, _frameScale.z);
            }
        }
    }
}
