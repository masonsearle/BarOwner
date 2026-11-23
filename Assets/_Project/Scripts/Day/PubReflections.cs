using UnityEngine;
using UnityEngine.Rendering;

namespace BarOwner.Day
{
    /// <summary>
    /// A realtime reflection probe over the pub, so glasses, brass, taps, the bar top and the mirror reflect the room
    /// (warm lamps, wood) instead of the outdoor sky. It re-renders now and then, one face per frame, so it follows
    /// the time of day, the lights going off and whatever was built, without a hitch.
    /// </summary>
    [RequireComponent(typeof(ReflectionProbe))]
    public class PubReflections : MonoBehaviour
    {
        [SerializeField, Tooltip("Seconds between refreshes.")] private float refreshEvery = 20f;

        private ReflectionProbe _probe;
        private float _nextAt;
        private int _renderId = -1;

        private void Awake()
        {
            _probe = GetComponent<ReflectionProbe>();
            _probe.mode = ReflectionProbeMode.Realtime;
            _probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            _probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
        }

        private void Start() => _nextAt = Time.unscaledTime + 1f; // once the scene's loaded and the lights are set

        private void Update()
        {
            if (Time.unscaledTime < _nextAt) return;
            if (_renderId >= 0 && !_probe.IsFinishedRendering(_renderId)) return;
            _renderId = _probe.RenderProbe();
            _nextAt = Time.unscaledTime + refreshEvery;
        }

        /// <summary>Re-render soon (after building, or the lights being switched).</summary>
        public void RefreshSoon() => _nextAt = Mathf.Min(_nextAt, Time.unscaledTime + 0.5f);
    }
}
