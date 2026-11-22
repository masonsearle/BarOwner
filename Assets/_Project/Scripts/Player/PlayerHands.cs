using BarOwner.Interaction;
using Unity.Netcode;
using UnityEngine;

namespace BarOwner.Player
{
    /// <summary>
    /// The player's floating hands (no arms). The owner works out where they go every frame: resting low in view
    /// with a walking bob and a lag when you look round; gripping whatever you're carrying (both hands on a heavy
    /// thing like a keg); pulling a tap handle, scrubbing a spill, squeezing the sink sprayer or pressing whatever
    /// you hold [E] on; a quick poke when you use something, a fling when you throw, a wave when you start
    /// a chat. Both hands hang under the camera pivot, so other players see them where you're really using them;
    /// a hand that's doing nothing drops down by your side for them (swinging as you walk). The pose goes to them
    /// about 15 times a second.
    /// </summary>
    [RequireComponent(typeof(PlayerMotor))]
    public class PlayerHands : NetworkBehaviour
    {
        [SerializeField] private Transform pivot;
        [SerializeField] private PlayerHandVisual right;
        [SerializeField] private PlayerHandVisual left;

        [Header("Feel")]
        [SerializeField] private Vector3 restRight = new(0.24f, -0.27f, 0.46f);
        [SerializeField] private float followSharpness = 20f;
        [SerializeField, Tooltip("How far from your eyes a hand can float out to reach something.")] private float maxReach = 0.85f;
        [SerializeField, Tooltip("Mass (kg) from which you carry with both hands.")] private float twoHandMass = 12f;
        [SerializeField] private float sendRate = 15f;
        [SerializeField, Tooltip("Where an idle hand hangs for everyone else (right hand; from your feet).")]
        private Vector3 sideRight = new(0.3f, 0.82f, 0.04f);
        [SerializeField, Tooltip("Seconds a hand has been doing nothing before it drops to your side.")] private float dropAfter = 0.5f;

        public struct HandsState : INetworkSerializable
        {
            public Vector3 RPos, LPos, REuler, LEuler;
            public byte RPose, LPose;
            public byte Idle; // bit 0 right hand, bit 1 left: doing nothing (others see it at your side)
            public bool Visible;

            public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
            {
                s.SerializeValue(ref RPos); s.SerializeValue(ref LPos);
                s.SerializeValue(ref REuler); s.SerializeValue(ref LEuler);
                s.SerializeValue(ref RPose); s.SerializeValue(ref LPose);
                s.SerializeValue(ref Idle);
                s.SerializeValue(ref Visible);
            }
        }

        private readonly NetworkVariable<HandsState> _state = new(default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        private PlayerInteractor _interactor;
        private CharacterController _controller;
        private float _nextSend, _bobPhase, _holdStarted;
        private Vector2 _sway;
        private Vector3 _lastEuler;
        private IHoldInteractable _lastHold;
        private Grabbable _boundsFor;
        private Bounds _heldBounds;
        private Vector3 _heldBoundsOffset;
        // Everyone else's view of this player: how long each hand has been idle, how far it has dropped to the
        // side, and the walk swing.
        private float _rIdleFor, _lIdleFor, _rDrop, _lDrop, _swingPhase, _remoteSpeed;
        private Vector3 _lastRootPos;

        private void Awake()
        {
            _interactor = GetComponent<PlayerInteractor>();
            _controller = GetComponent<CharacterController>();
        }

        public override void OnNetworkSpawn()
        {
            if (pivot != null) _lastEuler = pivot.eulerAngles;
            // Your own hands never cast shadows on your view.
            foreach (var r in GetComponentsInChildren<Renderer>(true))
                if (right != null && r.transform.IsChildOf(right.transform) || left != null && r.transform.IsChildOf(left.transform))
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private void LateUpdate()
        {
            if (!IsSpawned || pivot == null || right == null || left == null) return;
            if (IsOwner) OwnerUpdate();
            else RemoteUpdate();
        }

        // ---------------------------------------------------------------- owner

        private void OwnerUpdate()
        {
            bool visible = !Games.Minigame.Active && !UI.BuildMode.IsActive;
            SetVisible(visible);

            Vector3 restL = new(-restRight.x, restRight.y, restRight.z);
            Vector3 idle = IdleOffset();
            Vector3 camPos = pivot.position, camR = pivot.right, camF = pivot.forward;
            Vector3 flatF = Vector3.ProjectOnPlane(camF, Vector3.up).normalized;
            if (flatF.sqrMagnitude < 0.01f) flatF = Vector3.ProjectOnPlane(pivot.up, Vector3.up).normalized;

            // Defaults: resting low in view, palms turned in a little.
            Vector3 rPos = pivot.TransformPoint(restRight + idle);
            Vector3 lPos = pivot.TransformPoint(restL + new Vector3(-idle.x, idle.y, idle.z));
            Quaternion rRot = pivot.rotation * Quaternion.Euler(-10f, -14f, 8f);
            Quaternion lRot = pivot.rotation * Quaternion.Euler(-10f, 14f, -8f);
            HandPose rPose = HandPose.Relaxed, lPose = HandPose.Relaxed;
            bool rightBusy = false, leftBusy = false;

            // Carrying something: grip it (both hands either side if it's heavy).
            var held = _interactor.Held;
            if (held != null && held.Body != null)
            {
                Vector3 centre = HeldCentre(held, out float halfWidth);
                if (held.Body.mass >= twoHandMass)
                {
                    rPos = centre + camR * (halfWidth + 0.03f);
                    lPos = centre - camR * (halfWidth + 0.03f);
                    rRot = lRot = Quaternion.LookRotation(flatF, Vector3.up);
                    rPose = lPose = HandPose.Grip;
                    rightBusy = leftBusy = true;
                }
                else
                {
                    rPos = centre + camR * (halfWidth + 0.02f);
                    rRot = Quaternion.LookRotation(flatF, Vector3.up);
                    rPose = HandPose.Grip;
                    rightBusy = true;
                }
            }

            // The free hand works whatever you're holding [E] on.
            var hold = _interactor.ActiveHold;
            if (hold != _lastHold) { _lastHold = hold; _holdStarted = Time.time; }
            bool useLeft = rightBusy;
            if (hold != null && !(rightBusy && leftBusy))
            {
                var kind = hold is IHandPose hp ? hp.HandAction : HandAction.Press;
                Vector3 point = hold is IHandPose hp2 && hp2.TryGetHandPoint(out var p) ? p
                    : _interactor.HasLookPoint ? _interactor.LookPoint : camPos + camF * 0.6f;
                float t = Time.time - _holdStarted;
                float side = useLeft ? -1f : 1f;
                Vector3 pos;
                Quaternion rot;
                HandPose pose;
                switch (kind)
                {
                    case HandAction.Pull:
                        // Grab the handle and pull it towards you.
                        float pull = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 0.25f));
                        pos = point - flatF * (0.07f * pull) + Vector3.down * (0.03f * pull);
                        rot = Quaternion.LookRotation(flatF, Vector3.up) * Quaternion.Euler(-25f * pull, 0f, 0f);
                        pose = HandPose.Grip;
                        break;
                    case HandAction.Scrub:
                        // Palm down, round and round.
                        float a = t * Mathf.PI * 2f * 2.2f;
                        Vector3 flatR = Vector3.Cross(Vector3.up, flatF);
                        pos = point + Vector3.up * 0.05f + (flatR * Mathf.Cos(a) + flatF * Mathf.Sin(a)) * 0.07f;
                        rot = Quaternion.LookRotation(flatF, Vector3.up) * Quaternion.Euler(0f, 0f, 90f * side);
                        pose = HandPose.Flat;
                        break;
                    case HandAction.Spray:
                        pos = point + Vector3.up * (Mathf.Sin(t * 30f) * 0.008f);
                        rot = Quaternion.LookRotation(camF, Vector3.up) * Quaternion.Euler(-20f, 0f, 0f);
                        pose = HandPose.Fist;
                        break;
                    default:
                        pos = point - (point - camPos).normalized * (0.04f + Mathf.Sin(t * 9f) * 0.01f);
                        rot = Quaternion.LookRotation(point - camPos, Vector3.up);
                        pose = HandPose.Point;
                        break;
                }
                pos = Reach(camPos, pos);
                if (useLeft) { lPos = pos; lRot = rot; lPose = pose; leftBusy = true; }
                else { rPos = pos; rRot = rot; rPose = pose; rightBusy = true; }
            }
            else
            {
                // A quick poke at whatever you just used.
                float poke = Time.time - _interactor.LastInteractTime;
                if (poke < 0.35f && !(useLeft && leftBusy))
                {
                    float f = Mathf.Sin(Mathf.PI * poke / 0.35f);
                    Vector3 target = Reach(camPos, _interactor.LastInteractPoint);
                    if (useLeft) { lPos = Vector3.Lerp(lPos, target, f * 0.85f); lPose = HandPose.Point; leftBusy = true; }
                    else { rPos = Vector3.Lerp(rPos, target, f * 0.85f); rPose = HandPose.Point; rightBusy = true; }
                }
            }

            // Thrown: the right hand follows through.
            float thrown = Time.time - _interactor.LastThrowTime;
            bool rightActive = rightBusy, leftActive = leftBusy;
            if (thrown < 0.3f)
            {
                rightActive = true;
                float f = Mathf.Sin(Mathf.PI * thrown / 0.3f);
                rPos = pivot.TransformPoint(restRight + new Vector3(-0.06f, 0.08f, 0.24f) * f);
                rPose = HandPose.Flat;
            }

            // Starting a chat: the free hand gives a little wave.
            float talk = Time.time - _interactor.LastTalkTime;
            if (talk < 0.9f && !leftBusy)
            {
                leftActive = true;
                float up = Mathf.Sin(Mathf.PI * Mathf.Clamp01(talk / 0.9f));
                lPos = pivot.TransformPoint(restL + new Vector3(0.04f, 0.2f, -0.02f) * up);
                lRot = pivot.rotation * Quaternion.Euler(-70f * up, 0f, Mathf.Sin(talk * 16f) * 25f * up);
                lPose = HandPose.Flat;
            }

            Move(right.transform, rPos, rRot);
            Move(left.transform, lPos, lRot);
            right.SetPose(rPose);
            left.SetPose(lPose);

            if (Time.unscaledTime >= _nextSend)
            {
                _nextSend = Time.unscaledTime + 1f / sendRate;
                var s = new HandsState
                {
                    RPos = right.transform.localPosition, LPos = left.transform.localPosition,
                    REuler = right.transform.localEulerAngles, LEuler = left.transform.localEulerAngles,
                    RPose = (byte)rPose, LPose = (byte)lPose, Visible = visible,
                    Idle = (byte)((rightActive ? 0 : 1) | (leftActive ? 0 : 2)),
                };
                _state.Value = s;
            }
        }

        private void Move(Transform hand, Vector3 worldPos, Quaternion worldRot)
        {
            float k = 1f - Mathf.Exp(-followSharpness * Time.deltaTime);
            hand.position = Vector3.Lerp(hand.position, worldPos, k);
            hand.rotation = Quaternion.Slerp(hand.rotation, worldRot, k);
        }

        private Vector3 Reach(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from;
            return d.magnitude > maxReach ? from + d.normalized * maxReach : to;
        }

        /// <summary>Walking bob, breathing, and a lag behind your look (camera-local).</summary>
        private Vector3 IdleOffset()
        {
            Vector3 v = _controller != null ? _controller.velocity : Vector3.zero;
            float speed = new Vector2(v.x, v.z).magnitude;
            float walk = Mathf.Clamp01(speed / 4f);
            _bobPhase += Time.deltaTime * (2f + speed * 1.8f);
            Vector3 bob = new(Mathf.Cos(_bobPhase) * 0.008f * walk, Mathf.Abs(Mathf.Sin(_bobPhase)) * 0.011f * walk, 0f);
            Vector3 breathe = new(0f, Mathf.Sin(Time.time * 1.6f) * 0.003f, 0f);

            Vector3 e = pivot.eulerAngles;
            float dYaw = Mathf.DeltaAngle(_lastEuler.y, e.y), dPitch = Mathf.DeltaAngle(_lastEuler.x, e.x);
            _lastEuler = e;
            _sway = Vector2.Lerp(_sway, new Vector2(-dYaw, dPitch) * 0.0018f, 1f - Mathf.Exp(-8f * Time.deltaTime));
            _sway = Vector2.ClampMagnitude(_sway, 0.035f);
            return bob + breathe + new Vector3(_sway.x, _sway.y, 0f);
        }

        /// <summary>Middle of what you're carrying and how wide it is across your view (cached per item).</summary>
        private Vector3 HeldCentre(Grabbable held, out float halfWidth)
        {
            if (_boundsFor != held)
            {
                _boundsFor = held;
                var renderers = held.GetComponentsInChildren<Renderer>();
                bool any = false;
                foreach (var r in renderers)
                {
                    if (!r.enabled) continue;
                    if (!any) { _heldBounds = r.bounds; any = true; }
                    else _heldBounds.Encapsulate(r.bounds);
                }
                if (!any) _heldBounds = new Bounds(held.transform.position, Vector3.one * 0.1f);
                _heldBoundsOffset = held.transform.InverseTransformPoint(_heldBounds.center);
            }
            halfWidth = Mathf.Clamp(Mathf.Max(_heldBounds.extents.x, _heldBounds.extents.z), 0.03f, 0.35f);
            return held.transform.TransformPoint(_heldBoundsOffset);
        }

        // ---------------------------------------------------------------- everyone else

        private void RemoteUpdate()
        {
            var s = _state.Value;
            SetVisible(s.Visible);
            float dt = Time.deltaTime;

            // How fast they're walking (from how far the body moved), for the arm swing.
            Vector3 root = transform.position;
            if (dt > 0f)
            {
                Vector3 moved = root - _lastRootPos;
                float speed = new Vector2(moved.x, moved.z).magnitude / dt;
                _remoteSpeed = Mathf.Lerp(_remoteSpeed, speed > 10f ? 0f : speed, 1f - Mathf.Exp(-8f * dt));
            }
            _lastRootPos = root;
            float walk = Mathf.Clamp01(_remoteSpeed / 3.5f);
            _swingPhase += dt * (2f + _remoteSpeed * 1.8f);

            // A hand that's been doing nothing for a moment drops down by their side and swings as they walk;
            // as soon as it does something it comes back up to where they're really holding it.
            _rIdleFor = (s.Idle & 1) != 0 ? _rIdleFor + dt : 0f;
            _lIdleFor = (s.Idle & 2) != 0 ? _lIdleFor + dt : 0f;
            _rDrop = Mathf.MoveTowards(_rDrop, _rIdleFor > dropAfter ? 1f : 0f, dt * (_rIdleFor > dropAfter ? 2.5f : 6f));
            _lDrop = Mathf.MoveTowards(_lDrop, _lIdleFor > dropAfter ? 1f : 0f, dt * (_lIdleFor > dropAfter ? 2.5f : 6f));
            float swing = Mathf.Sin(_swingPhase) * walk;

            float k = 1f - Mathf.Exp(-15f * dt);
            Place(right.transform, s.RPos, s.REuler, Side(1f, swing), Mathf.SmoothStep(0f, 1f, _rDrop), k);
            Place(left.transform, s.LPos, s.LEuler, Side(-1f, -swing), Mathf.SmoothStep(0f, 1f, _lDrop), k);
            right.SetPose((HandPose)s.RPose);
            left.SetPose((HandPose)s.LPose);
        }

        /// <summary>An idle hand hanging by their side (world), fingers down, palm in, swinging forward and back.</summary>
        private (Vector3 pos, Quaternion rot) Side(float side, float swing)
        {
            Vector3 local = new(sideRight.x * side, sideRight.y + Mathf.Abs(swing) * 0.03f, sideRight.z + swing * 0.12f);
            Vector3 pos = transform.TransformPoint(local);
            Quaternion rot = Quaternion.LookRotation(-transform.up, transform.forward) * Quaternion.Euler(-swing * 25f, 0f, 0f);
            return (pos, rot);
        }

        private void Place(Transform hand, Vector3 netPos, Vector3 netEuler, (Vector3 pos, Quaternion rot) side, float drop, float k)
        {
            Vector3 targetPos = Vector3.Lerp(netPos, pivot.InverseTransformPoint(side.pos), drop);
            Quaternion targetRot = Quaternion.Slerp(Quaternion.Euler(netEuler), Quaternion.Inverse(pivot.rotation) * side.rot, drop);
            hand.localPosition = Vector3.Lerp(hand.localPosition, targetPos, k);
            hand.localRotation = Quaternion.Slerp(hand.localRotation, targetRot, k);
        }

        private void SetVisible(bool on)
        {
            if (right.gameObject.activeSelf != on) right.gameObject.SetActive(on);
            if (left.gameObject.activeSelf != on) left.gameObject.SetActive(on);
        }
    }
}
