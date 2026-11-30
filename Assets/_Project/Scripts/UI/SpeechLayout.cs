using System.Collections.Generic;
using BarOwner.Customers;
using UnityEngine;

namespace BarOwner.UI
{
    /// <summary>
    /// Keeps the pub's floating text readable (client only): order bubbles always show; chatter shows one line per
    /// group, at most four at once, only nearby, newest brightest; a bubble that would overlap another is lifted
    /// above it or hidden. Regulars' name tags show only while you look at them or stand right by them.
    /// </summary>
    public class SpeechLayout : MonoBehaviour
    {
        private const int MaxChatter = 4;
        private const float ChatterRange = 14f, OrderRange = 26f, NameRange = 2.5f, NameLookRange = 10f;

        private readonly List<Customer> _shown = new();
        private readonly List<Rect> _placed = new();
        private readonly HashSet<int> _groupsTalking = new();
        private readonly Dictionary<Customer, (Vector3 home, float lift, CanvasGroup group)> _state = new();
        private readonly Vector3[] _corners = new Vector3[4];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Create()
        {
            var go = new GameObject("SpeechLayout");
            DontDestroyOnLoad(go);
            go.AddComponent<SpeechLayout>();
        }

        private void LateUpdate()
        {
            var cam = Camera.main;
            if (cam == null) return;
            Vector3 eye = cam.transform.position, look = cam.transform.forward;

            _shown.Clear();
            foreach (var c in Customer.All)
            {
                if (c == null || !c.IsSpawned) continue;
                NameTag(c, eye, look);
                var root = c.SpeechRoot;
                if (root == null) continue;
                var st = State(c, root);
                if (!root.activeSelf) { if (st.lift != 0f) Place(c, root, st, 0f, 1f); continue; }
                _shown.Add(c);
            }

            // Orders first (nearest first), then chatter (newest first).
            _shown.Sort((a, b) =>
            {
                if (a.SpeechIsChatter != b.SpeechIsChatter) return a.SpeechIsChatter ? 1 : -1;
                if (a.SpeechIsChatter) return b.SpeechStartedAt.CompareTo(a.SpeechStartedAt);
                return (a.transform.position - eye).sqrMagnitude.CompareTo((b.transform.position - eye).sqrMagnitude);
            });

            _placed.Clear();
            _groupsTalking.Clear();
            int chatter = 0;
            foreach (var c in _shown)
            {
                var root = c.SpeechRoot;
                var st = _state[c];
                float d = Vector3.Distance(c.transform.position, eye);
                bool isChatter = c.SpeechIsChatter;
                bool allowed = d < (isChatter ? ChatterRange : OrderRange);
                if (allowed && isChatter)
                {
                    if (chatter >= MaxChatter) allowed = false;
                    else if (c.GroupId != 0 && !_groupsTalking.Add(c.GroupId)) allowed = false; // one line per group
                }
                if (!allowed || !ScreenRect(root, st, cam, out Rect rect)) { Place(c, root, st, st.lift, 0f); continue; }

                // Lift it above whatever it overlaps (up to twice), else hide it.
                float liftWorld = 0f, liftPx = 0f;
                bool clear = false;
                for (int attempt = 0; attempt < 3 && !clear; attempt++)
                {
                    var r = new Rect(rect.x, rect.y + liftPx, rect.width, rect.height);
                    clear = true;
                    foreach (var p in _placed) if (p.Overlaps(r)) { clear = false; break; }
                    if (clear) { _placed.Add(r); break; }
                    liftPx += rect.height + 4f;
                    liftWorld += WorldHeight(root);
                }
                if (!clear) { Place(c, root, st, 0f, 0f); continue; }
                if (isChatter) chatter++;
                float alpha = isChatter ? (chatter == 1 ? 1f : 0.8f) * Mathf.Clamp01((ChatterRange - d) / 3f) : 1f;
                Place(c, root, st, liftWorld, alpha);
            }
        }

        private (Vector3 home, float lift, CanvasGroup group) State(Customer c, GameObject root)
        {
            if (_state.TryGetValue(c, out var st) && st.group != null) return st;
            var group = root.GetComponent<CanvasGroup>();
            if (group == null) group = root.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;
            st = (root.transform.localPosition, 0f, group);
            _state[c] = st;
            return st;
        }

        private void Place(Customer c, GameObject root, (Vector3 home, float lift, CanvasGroup group) st, float lift, float alpha)
        {
            if (!Mathf.Approximately(st.lift, lift))
            {
                // Lift in the parent's space, straight up in the world.
                Vector3 up = root.transform.parent != null ? root.transform.parent.InverseTransformVector(Vector3.up * lift) : Vector3.up * lift;
                root.transform.localPosition = st.home + up;
                st.lift = lift;
            }
            st.group.alpha = Mathf.MoveTowards(st.group.alpha, alpha, Time.unscaledDeltaTime * 6f);
            _state[c] = st;
        }

        private bool ScreenRect(GameObject root, (Vector3 home, float lift, CanvasGroup group) st, Camera cam, out Rect rect)
        {
            rect = default;
            if (!(root.transform is RectTransform rt)) return false;
            rt.GetWorldCorners(_corners);
            Vector2 min = new(float.MaxValue, float.MaxValue), max = new(float.MinValue, float.MinValue);
            for (int i = 0; i < 4; i++)
            {
                Vector3 s = cam.WorldToScreenPoint(_corners[i] - Vector3.up * st.lift);
                if (s.z <= 0.05f) return false;
                min = Vector2.Min(min, s);
                max = Vector2.Max(max, s);
            }
            rect = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            return true;
        }

        private float WorldHeight(GameObject root)
        {
            if (!(root.transform is RectTransform rt)) return 0.3f;
            rt.GetWorldCorners(_corners);
            return Mathf.Max(0.15f, (_corners[1] - _corners[0]).magnitude + 0.04f);
        }

        private static void NameTag(Customer c, Vector3 eye, Vector3 look)
        {
            var tag = c.NameTagRoot;
            if (tag == null) return;
            bool show = false;
            if (c.IsRegular)
            {
                Vector3 to = c.transform.position + Vector3.up * 1.6f - eye;
                float d = to.magnitude;
                show = d < NameRange || d < NameLookRange && Vector3.Dot(look, to / Mathf.Max(d, 0.01f)) > 0.995f;
            }
            if (tag.activeSelf != show) tag.SetActive(show);
        }
    }
}
