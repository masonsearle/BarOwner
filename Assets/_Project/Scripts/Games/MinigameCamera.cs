using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Games
{
    /// <summary>
    /// The camera minigames use (one in the scene, off until a minigame takes over). Owners give it a shot each
    /// frame (where to be, what to look at, field of view); it eases there, so cuts between shots are smooth moves
    /// unless told to snap. A shot that would put it behind a wall (a pool table in a corner) is pulled in to this
    /// side of the wall.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class MinigameCamera : MonoBehaviour
    {
        public static MinigameCamera Instance { get; private set; }

        [SerializeField, Tooltip("How quickly it catches up with the shot (higher = snappier).")] private float follow = 6f;
        [SerializeField, Tooltip("How far the camera keeps off a wall it's been pulled in front of (m).")] private float wallMargin = 0.2f;

        private static readonly RaycastHit[] Hits = new RaycastHit[16];
        private int _blockMask;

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
            // Walls, furniture and the building: not people, held things or anything players walk through.
            _blockMask = ~0;
            foreach (string layer in new[] { "Player", "NPC", "OwnBody", Loc.T("Ignore Raycast"), "BuildHidden", "UI" })
            {
                int l = LayerMask.NameToLayer(layer);
                if (l >= 0) _blockMask &= ~(1 << l);
            }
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
            position = Unblocked(lookAt, position);
            transform.SetPositionAndRotation(position, Quaternion.LookRotation((lookAt - position).normalized, Vector3.up));
            if (_camera != null) _camera.fieldOfView = fov;
        }

        private void LateUpdate()
        {
            if (_camera == null || !_camera.enabled) return;
            float t = 1f - Mathf.Exp(-_followNow * Time.unscaledDeltaTime);
            Vector3 target = Unblocked(_lookAt, _position);
            transform.position = Vector3.Lerp(transform.position, target, t);
            // Already behind something (the shot jumped)? Don't drift through the wall: hop to this side of it.
            if (Blocked(_lookAt, transform.position)) transform.position = target;
            Vector3 dir = _lookAt - transform.position;
            if (dir.sqrMagnitude > 0.0001f)
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir.normalized, Vector3.up), t);
            _camera.fieldOfView = Mathf.Lerp(_camera.fieldOfView, _fov, t);
        }

        /// <summary>
        /// The wanted position, or the nearest point this side of whatever's in the way between it and what it's
        /// looking at. The check starts 0.4 m above the subject, so the table it's looking at doesn't count.
        /// Loose physics objects (balls, glasses) don't count either.
        /// </summary>
        private Vector3 Unblocked(Vector3 subject, Vector3 wanted)
        {
            Vector3 from = subject + Vector3.up * 0.4f;
            Vector3 d = wanted - from;
            float length = d.magnitude;
            if (length < 0.01f) return wanted;
            Vector3 dir = d / length;
            float nearest = NearestBlock(from, dir, length);
            if (nearest >= length) return wanted;
            return from + dir * Mathf.Max(0.3f, nearest - wallMargin);
        }

        private bool Blocked(Vector3 subject, Vector3 at)
        {
            Vector3 from = subject + Vector3.up * 0.4f;
            Vector3 d = at - from;
            float length = d.magnitude;
            return length > 0.01f && NearestBlock(from, d / length, length) < length - 0.05f;
        }

        private float NearestBlock(Vector3 from, Vector3 dir, float length)
        {
            int n = Physics.SphereCastNonAlloc(from, 0.1f, dir, Hits, length, _blockMask, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var h = Hits[i];
                if (h.distance <= 0f) continue; // started inside it
                var body = h.rigidbody;
                if (body != null && !body.isKinematic) continue;
                if (h.distance < nearest) nearest = h.distance;
            }
            return nearest;
        }
    }
}
