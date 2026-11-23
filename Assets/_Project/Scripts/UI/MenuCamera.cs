using UnityEngine;

namespace BarOwner.UI
{
    /// <summary>
    /// The main menu's view of the pub: a slow, gentle drift across the front at dusk (lamps on), always looking at
    /// the door. Only runs while the lobby camera is active.
    /// </summary>
    public class MenuCamera : MonoBehaviour
    {
        [SerializeField] private Vector3 lookAt = new(-5.2f, 1.9f, -6f);
        [SerializeField, Tooltip("Drift between these two points and back.")] private Vector3 from = new(0.6f, 1.55f, -12.6f);
        [SerializeField] private Vector3 to = new(-3.0f, 1.75f, -13.3f);
        [SerializeField] private float secondsEachWay = 28f;

        private float _t;

        private void OnEnable() => _t = 0f;

        private void LateUpdate()
        {
            _t += Time.unscaledDeltaTime / secondsEachWay;
            float k = 0.5f - 0.5f * Mathf.Cos(_t * Mathf.PI); // eases at each end, then back
            Vector3 p = Vector3.Lerp(from, to, k);
            p.y += Mathf.Sin(_t * 1.7f) * 0.05f; // a hint of handheld
            transform.position = p;
            transform.rotation = Quaternion.LookRotation(lookAt - p, Vector3.up);
        }
    }
}
