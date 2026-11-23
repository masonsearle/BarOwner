using BarOwner.Audio;
using UnityEngine;

namespace BarOwner.Decor
{
    /// <summary>
    /// The pub's front door: swings open into the bar when anyone (customer, staff, player) comes near it, and
    /// swings shut behind them with a thud. Visual only (no collider), worked out on every machine from where
    /// people are.
    /// </summary>
    public class FrontDoor : MonoBehaviour
    {
        [SerializeField, Tooltip("The leaf that swings (hinge at its origin).")] private Transform leaf;
        [SerializeField] private float openAngle = 85f;
        [SerializeField, Tooltip("Middle of the doorway (world).")] private Vector3 doorway = new(-5f, 1f, -6f);
        [SerializeField] private float reach = 1.4f;

        private float _angle, _nextCheck;
        private bool _wantOpen, _wasOpen;
        private Quaternion _closed;

        private void Awake()
        {
            if (leaf != null) _closed = leaf.localRotation;
        }

        private void Update()
        {
            if (leaf == null) return;
            if (Time.time >= _nextCheck)
            {
                _nextCheck = Time.time + 0.15f;
                _wantOpen = SomeoneNear();
            }
            float target = _wantOpen ? openAngle : 0f;
            // Opens briskly, closes on a lazy spring.
            _angle = Mathf.MoveTowards(_angle, target, (_wantOpen ? 260f : 140f) * Time.deltaTime);
            leaf.localRotation = _closed * Quaternion.Euler(0f, _angle, 0f);

            bool open = _angle > 5f;
            if (open != _wasOpen)
            {
                _wasOpen = open;
                if (open) Sfx.At(Sfx.DoorOpen, doorway, 0.5f, 0.05f, 16f, 0.3f);
            }
            if (!_wantOpen && _angle <= 0.01f && _shutPending) { _shutPending = false; Sfx.At(Sfx.DoorClose, doorway, 0.55f, 0.05f, 18f, 0.3f); }
            if (_wantOpen) _shutPending = true;
        }

        private bool _shutPending;

        private bool SomeoneNear()
        {
            float r2 = reach * reach;
            foreach (var c in Customers.Customer.All)
                if (c != null && Near(c.transform.position, r2)) return true;
            foreach (var s in Staff.StaffWorker.All)
                if (s != null && Near(s.transform.position, r2)) return true;
            foreach (var p in Player.PlayerAvatar.All)
                if (p != null && Near(p.transform.position, r2)) return true;
            return false;
        }

        private bool Near(Vector3 p, float r2)
        {
            p.y = doorway.y;
            return (p - doorway).sqrMagnitude < r2;
        }
    }
}
