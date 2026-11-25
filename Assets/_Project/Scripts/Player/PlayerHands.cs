using BarOwner.Interaction;
using Unity.Netcode;
using UnityEngine;

namespace BarOwner.Player
{
    /// <summary>
    /// The player's floating hands (no arms). The owner works out where they go every frame: hanging by your side
    /// (out of view) when they're doing nothing, swinging as you walk; gripping whatever you're carrying with one
    /// hand (both hands on a heavy thing like a keg; the left hand while the right pulls a pint); pulling a tap
    /// handle, scrubbing a spill, squeezing the sink sprayer or pressing whatever you hold [E] on; a quick poke
    /// when you use something, a fling when you throw, a wave when you start a chat. Both hands hang under the camera pivot and everyone sees them exactly where you have them. The pose
    /// goes to them about 15 times a second.
    /// </summary>
    [RequireComponent(typeof(PlayerMotor))]
    public class PlayerHands : NetworkBehaviour
    {
        [SerializeField] private Transform pivot;
        [SerializeField] private PlayerHandVisual right;
        [SerializeField] private PlayerHandVisual left;
        [SerializeField, Tooltip("Prop_Phone (origin at the palm centre, screen +X): held while the phone's out. None = a greybox slab.")]
        private GameObject phonePrefab;
        [SerializeField, Tooltip("Prop_CashNote: in your left hand while you've money to ring up at the till.")]
        private GameObject cashNotePrefab;
        [SerializeField, Tooltip("Prop_PintGlass: the glass in your left hand while you wash up at a sink (art pass 6).")]
        private GameObject glassPrefab;
        [SerializeField, Tooltip("The see-through glass material for it (Materials/Greybox/Glass).")]
        private Material glassMaterial;

        [Header("Feel")]
        [SerializeField] private Vector3 restRight = new(0.24f, -0.27f, 0.46f);
        [SerializeField] private float followSharpness = 20f;
        [SerializeField, Tooltip("How far from your eyes a hand can float out to reach something.")] private float maxReach = 0.85f;
        [SerializeField, Tooltip("Mass (kg) from which you carry with both hands.")] private float twoHandMass = 12f;
        [SerializeField] private float sendRate = 15f;
        [SerializeField, Tooltip("Half the width the gripping glove wraps (a pint is Ø 0.085).")] private float gripRadius = 0.0425f;
        [SerializeField, Tooltip("Where an idle hand hangs for everyone else (right hand; from your feet).")]
        private Vector3 sideRight = new(0.3f, 0.82f, 0.04f);

        public struct HandsState : INetworkSerializable
        {
            public Vector3 RPos, LPos, REuler, LEuler;
            public byte RPose, LPose;
            public byte Idle; // bit 0 right hand, bit 1 left: doing nothing (hanging at your side); bit 2: phone out; bit 3: washing up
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

            // Carrying something: grip it (both hands either side if it's heavy). The glove's origin is its grip
            // point (a pint's centre sits right there), so the hand goes in to the item's edge less a glass radius.
            // Something light goes in the right hand, or the left while the right works a tap or the like, so you
            // hold the glass with one hand and pull the pint with the other.
            var held = _interactor.Held;
            var hold = _interactor.ActiveHold;
            if (hold != _lastHold) { _lastHold = hold; _holdStarted = Time.time; }
            if (held != null && held.Body != null)
            {
                Vector3 centre = HeldCentre(held, out float halfWidth);
                float inset = Mathf.Max(0f, halfWidth - gripRadius);
                Quaternion grip = Quaternion.LookRotation(flatF, Vector3.up);
                if (held.Body.mass >= twoHandMass)
                {
                    rPos = centre + camR * inset;
                    lPos = centre - camR * inset;
                    rRot = lRot = grip;
                    rPose = lPose = HandPose.Grip;
                    rightBusy = leftBusy = true;
                }
                else if (hold != null)
                {
                    lPos = centre - camR * inset;
                    lRot = grip;
                    lPose = HandPose.Grip;
                    leftBusy = true;
                }
                else
                {
                    rPos = centre + camR * inset;
                    rRot = grip;
                    rPose = HandPose.Grip;
                    rightBusy = true;
                }
            }

            // Washing up at a sink with nothing in your hands: the art chat's clip (art pass 6). The right hand holds the
            // spray head and squeezes; the left dips a glass, pushes it up under the spray with a twist, flicks it and
            // swings it over the drainer, once per glass (1.1 s). Anchored on the real spray tip, facing the way you face.
            var sinkNow = hold as Bar.SinkFixture;
            bool washing = sinkNow != null && !rightBusy && !leftBusy;
            if (washing)
            {
                var f = PlayerWashClip.Sample(Time.time - _holdStarted);
                Quaternion yaw = Quaternion.LookRotation(flatF, Vector3.up);
                Vector3 view = sinkNow.SprayTip - yaw * PlayerWashClip.SprayTip;
                rPos = view + yaw * f.RightPos; rRot = yaw * f.RightRot; rPose = HandPose.Fist;
                lPos = view + yaw * f.LeftPos; lRot = yaw * f.LeftRot; lPose = HandPose.Grip;
                rightBusy = leftBusy = true;
            }
            ShowWashGlass(washing, Time.time - _holdStarted);

            // The free hand works whatever you're holding [E] on.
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

                // The other hand holds the glass on the drip tray (or whatever the thing offers) while you work.
                if (!useLeft && !leftBusy && hold is IHandSupport support && support.TryGetSupportPoint(out var steady)
                    && Vector3.Distance(camPos, steady) <= maxReach + 0.3f)
                {
                    lPos = steady;
                    lRot = Quaternion.LookRotation(flatF, Vector3.up);
                    lPose = HandPose.Grip;
                    leftBusy = true;
                }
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

            // On the phone (P): the left hand holds it up, the right taps away at it.
            bool phone = UI.PhoneScreen.IsOpen;
            if (phone && !leftBusy)
            {
                leftActive = true;
                lPos = pivot.TransformPoint(new Vector3(-0.06f, -0.1f, 0.34f));
                lRot = pivot.rotation * Quaternion.Euler(-35f, 20f, 0f);
                lPose = HandPose.Thumbs; // thumb free to scroll (Grip if the glove hasn't got the shape)
                if (!rightBusy)
                {
                    rightActive = true;
                    float tap = Mathf.Abs(Mathf.Sin(Time.time * 7f)) * 0.012f;
                    rPos = pivot.TransformPoint(new Vector3(0.04f, -0.07f, 0.31f - tap));
                    rRot = pivot.rotation * Quaternion.Euler(-25f, -25f, 0f);
                    rPose = HandPose.Point;
                }
            }
            ShowPhone(phone && !leftBusy);
            ShowCashNote(phone && !leftBusy);
            // Takings in the left hand: fingers fanned round the notes.
            if (!leftActive && !(phone && !leftBusy) && _avatar != null && _avatar.CashInHand > 0) lPose = HandPose.Count;

            // A hand that isn't doing anything hangs down by your side (out of view unless you look down), swinging
            // as you walk; it only comes up into view to do something. Everyone sees the same.
            Vector3 vel = _controller != null ? _controller.velocity : Vector3.zero;
            float swing = Mathf.Sin(_bobPhase * 0.5f) * Mathf.Clamp01(new Vector2(vel.x, vel.z).magnitude / 3.5f);
            if (!rightActive) { var side = Side(1f, swing); rPos = side.pos; rRot = side.rot; }
            if (!leftActive) { var side = Side(-1f, -swing); lPos = side.pos; lRot = side.rot; }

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
                    Idle = (byte)((rightActive ? 0 : 1) | (leftActive ? 0 : 2) | (phone && !leftBusy ? 4 : 0) | (washing ? 8 : 0)),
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
            float k = 1f - Mathf.Exp(-15f * Time.deltaTime);
            right.transform.localPosition = Vector3.Lerp(right.transform.localPosition, s.RPos, k);
            left.transform.localPosition = Vector3.Lerp(left.transform.localPosition, s.LPos, k);
            right.transform.localRotation = Quaternion.Slerp(right.transform.localRotation, Quaternion.Euler(s.REuler), k);
            left.transform.localRotation = Quaternion.Slerp(left.transform.localRotation, Quaternion.Euler(s.LEuler), k);
            right.SetPose((HandPose)s.RPose);
            left.SetPose((HandPose)s.LPose);
            ShowPhone((s.Idle & 4) != 0);
            ShowCashNote((s.Idle & 4) != 0);
            bool washingNow = (s.Idle & 8) != 0;
            if (washingNow && !_remoteWashing) _remoteWashStart = Time.time;
            _remoteWashing = washingNow;
            ShowWashGlass(washingNow, Time.time - _remoteWashStart);
        }

        private bool _remoteWashing;
        private float _remoteWashStart;
        private GameObject _washGlass;

        /// <summary>
        /// The glass being washed, in the left glove where the clip puts it (relative to the hand, so it follows the
        /// synced hand for everyone else too). Mouth up, tilted towards the spray, as the art chat authored it.
        /// </summary>
        private void ShowWashGlass(bool on, float t)
        {
            if (!on && _washGlass == null) return;
            if (_washGlass == null)
            {
                if (glassPrefab == null) return;
                _washGlass = Instantiate(glassPrefab, left.transform, false);
                _washGlass.name = "WashGlass";
                foreach (var c in _washGlass.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var r in _washGlass.GetComponentsInChildren<Renderer>(true))
                {
                    r.gameObject.layer = left.gameObject.layer;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    if (glassMaterial != null) r.sharedMaterials = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Repeat(glassMaterial, r.sharedMaterials.Length));
                }
            }
            if (_washGlass.activeSelf != on) _washGlass.SetActive(on);
            if (!on) return;
            var f = PlayerWashClip.Sample(t);
            var inv = Quaternion.Inverse(f.LeftRot);
            _washGlass.transform.localPosition = inv * (f.GlassPos - f.LeftPos);
            _washGlass.transform.localRotation = inv * f.GlassRot;
        }

        private GameObject _phone;

        /// <summary>A phone in the left hand (made the first time it's needed): a dark slab with a lit screen.</summary>
        private void ShowPhone(bool on)
        {
            if (!on && _phone == null) return;
            if (_phone == null && phonePrefab != null)
            {
                // The modelled phone: origin at the palm centre (the glove's grip point), screen out of the palm.
                _phone = Instantiate(phonePrefab, left.transform, false);
                _phone.name = "Phone";
                _phone.transform.localPosition = new Vector3(0.01f, 0f, 0.01f);
                foreach (var c in _phone.GetComponentsInChildren<Collider>(true)) Destroy(c);
                var screenT = FindChild(_phone.transform, "Screen");
                if (screenT != null && screenT.TryGetComponent(out Renderer screenR))
                {
                    var lit = new MaterialPropertyBlock();
                    lit.SetColor("_BaseColor", new Color(0.55f, 0.75f, 1f));
                    lit.SetColor("_EmissionColor", new Color(0.3f, 0.45f, 0.7f));
                    screenR.SetPropertyBlock(lit);
                }
                foreach (var r in _phone.GetComponentsInChildren<Renderer>(true))
                {
                    r.gameObject.layer = left.gameObject.layer;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }
            if (_phone == null)
            {
                _phone = GameObject.CreatePrimitive(PrimitiveType.Cube);
                _phone.name = "Phone";
                Destroy(_phone.GetComponent<Collider>());
                _phone.transform.SetParent(left.transform, false);
                // The glove's origin is its grip point and the left palm faces +X: the phone sits in the palm,
                // long side along the fingers, screen facing out of the palm.
                _phone.transform.localPosition = new Vector3(0.012f, 0.02f, 0.03f);
                _phone.transform.localScale = new Vector3(0.012f, 0.075f, 0.15f);
                var screen = GameObject.CreatePrimitive(PrimitiveType.Cube);
                screen.name = "Screen";
                Destroy(screen.GetComponent<Collider>());
                screen.transform.SetParent(_phone.transform, false);
                screen.transform.localPosition = new Vector3(0.55f, 0f, 0f);
                screen.transform.localScale = new Vector3(0.1f, 0.88f, 0.9f);
                var block = new MaterialPropertyBlock();
                block.SetColor("_BaseColor", new Color(0.08f, 0.08f, 0.09f));
                _phone.GetComponent<Renderer>().SetPropertyBlock(block);
                var lit = new MaterialPropertyBlock();
                lit.SetColor("_BaseColor", new Color(0.55f, 0.75f, 1f));
                lit.SetColor("_EmissionColor", new Color(0.3f, 0.45f, 0.7f));
                screen.GetComponent<Renderer>().SetPropertyBlock(lit);
                foreach (var r in _phone.GetComponentsInChildren<Renderer>(true))
                {
                    r.gameObject.layer = left.gameObject.layer;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }
            if (_phone.activeSelf != on) _phone.SetActive(on);
        }

        private static Transform FindChild(Transform t, string name)
        {
            if (t.name == name) return t;
            for (int i = 0; i < t.childCount; i++)
            {
                var found = FindChild(t.GetChild(i), name);
                if (found != null) return found;
            }
            return null;
        }

        private GameObject _note;
        private PlayerAvatar _avatar;

        /// <summary>A folded note in the left hand while you've money to ring up (everyone sees it).</summary>
        private void ShowCashNote(bool phoneOut)
        {
            if (_avatar == null) _avatar = GetComponent<PlayerAvatar>();
            bool on = !phoneOut && _avatar != null && _avatar.CashInHand > 0;
            if (!on && _note == null) return;
            if (_note == null)
            {
                if (cashNotePrefab == null) return;
                _note = Instantiate(cashNotePrefab, left.transform, false);
                _note.name = "CashNote";
                _note.transform.localPosition = new Vector3(0.015f, 0.01f, 0.02f);
                foreach (var c in _note.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var r in _note.GetComponentsInChildren<Renderer>(true))
                {
                    r.gameObject.layer = left.gameObject.layer;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }
            if (_note.activeSelf != on) _note.SetActive(on);
        }

        /// <summary>An idle hand hanging by your side (world), fingers down, palm in, swinging forward and back.</summary>
        private (Vector3 pos, Quaternion rot) Side(float side, float swing)
        {
            Vector3 local = new(sideRight.x * side, sideRight.y + Mathf.Abs(swing) * 0.03f, sideRight.z + swing * 0.12f);
            Vector3 pos = transform.TransformPoint(local);
            Quaternion rot = Quaternion.LookRotation(-transform.up, transform.forward) * Quaternion.Euler(-swing * 25f, 0f, 0f);
            return (pos, rot);
        }


        private void SetVisible(bool on)
        {
            if (right.gameObject.activeSelf != on) right.gameObject.SetActive(on);
            if (left.gameObject.activeSelf != on) left.gameObject.SetActive(on);
        }
    }
}
