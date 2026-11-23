using BarOwner.Day;
using UnityEngine;

namespace BarOwner.Decor
{
    /// <summary>
    /// Frosted window glass glows warm after dark, as if lit from inside (so the pub looks open and inviting from the
    /// street at night). Finds this window's Prop_GlassFrosted panes and gives them their own emissive material.
    /// </summary>
    public class WindowGlow : MonoBehaviour
    {
        [SerializeField] private Color glow = new(1f, 0.72f, 0.38f);
        [SerializeField] private float strength = 1.4f;
        [SerializeField, Tooltip("Materials whose name starts with this glow.")] private string materialPrefix = "Prop_GlassFrosted";

        private Material[] _mats;
        private float _shown = -1f;
        private static readonly int Emission = Shader.PropertyToID("_EmissionColor");

        private void Start()
        {
            var list = new System.Collections.Generic.List<Material>();
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                var shared = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < shared.Length; i++)
                {
                    if (shared[i] == null || !shared[i].name.StartsWith(materialPrefix)) continue;
                    var m = new Material(shared[i]);
                    m.EnableKeyword("_EMISSION");
                    m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                    shared[i] = m;
                    list.Add(m);
                    changed = true;
                }
                if (changed) r.sharedMaterials = shared;
            }
            _mats = list.ToArray();
            if (_mats.Length == 0) enabled = false;
        }

        private void Update()
        {
            float night = 1f - DayNightCycle.Daylight;
            if (Mathf.Abs(night - _shown) < 0.02f) return;
            _shown = night;
            var c = glow * (strength * Mathf.SmoothStep(0f, 1f, night));
            foreach (var m in _mats) m.SetColor(Emission, c);
        }

        private void OnDestroy()
        {
            if (_mats == null) return;
            foreach (var m in _mats) if (m != null) Destroy(m);
        }
    }
}
