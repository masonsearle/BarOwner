using UnityEngine;

namespace BarOwner.Games
{
    /// <summary>
    /// The camera minigames use (one in the scene, off until a minigame takes over). Owners give it a shot each
    /// frame (where to be, what to look at, field of view); it eases there, so cuts between shots are smooth moves
    /// unless told to snap.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class MinigameCamera : MonoBehaviour
    {
        public static MinigameCamera Instance { get; private set; }

        [SerializeField, Tooltip("How quickly it catches up with the shot (higher = snappier).")] private float follow = 6f;

        private Camera _camera;
        private Vector3 _position, _lookAt;
        private float _fov = 50f;
        private float _followNow;

        public Camera Camera => _camera;

        private void Awake()
        {
            Instance = this;
            _camera = GetComponent<Camera>();
            _camera.enabled = false;
            var listener = GetComponent<AudioListener>();
            if (listener != null) listener.enabled = false;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            Minigame.ForceExit();
        }

        public void SetActive(bool on) => _camera.enabled = on;

        /// <summary>Where to be and what to look at. <paramref name="speed"/> overrides how fast it gets there (0 = default).</summary>
        public void Shot(Vector3 position, Vector3 lookAt, float fov, float speed = 0f)
        {
            _position = position;
            _lookAt = lookAt;
            _fov = fov;
            _followNow = speed > 0f ? speed : follow;
        }

        public void Snap(Vector3 position, Vector3 lookAt, float fov)
        {
            Shot(position, lookAt, fov);
            transform.SetPositionAndRotation(position, Quaternion.LookRotation((lookAt - position).normalized, Vector3.up));
            if (_camera != null) _camera.fieldOfView = fov;
        }

        private void LateUpdate()
        {
            if (_camera == null || !_camera.enabled) return;
            float t = 1f - Mathf.Exp(-_followNow * Time.unscaledDeltaTime);
            transform.position = Vector3.Lerp(transform.position, _position, t);
            Vector3 dir = _lookAt - transform.position;
            if (dir.sqrMagnitude > 0.0001f)
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir.normalized, Vector3.up), t);
            _camera.fieldOfView = Mathf.Lerp(_camera.fieldOfView, _fov, t);
        }
    }
}
