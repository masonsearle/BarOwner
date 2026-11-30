using System.Collections.Generic;
using BarOwner.Characters;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.Player
{
    /// <summary>
    /// How a player looks: your colour on the gloves, outline and badge; and, to everyone else, an armless body in
    /// the landlord's kit (tee, apron, bar towel over the shoulder, name badge) with your floating hands round it,
    /// head tilting with where you look. Uses the NPC rig and clips, so walking and idling come for free. Your own
    /// body only casts a shadow for you.
    /// </summary>
    [RequireComponent(typeof(PlayerMotor))]
    public class PlayerAvatar : NetworkBehaviour
    {
        /// <summary>Every player in the game (for things that react to people nearby, like the front door).</summary>
        public static readonly System.Collections.Generic.List<PlayerAvatar> All = new();

        [SerializeField, Tooltip("The rigged body (empty = greybox capsule).")] private NpcModel model;
        [SerializeField] private Transform pivot;
        [SerializeField] private PlayerHandVisual rightHand;
        [SerializeField] private PlayerHandVisual leftHand;
        [SerializeField, Tooltip("Greybox body pieces, hidden once the rigged body is in.")] private GameObject[] greybox;
        [SerializeField, Tooltip("Tinted the player's colour (greybox body, badge, towel stripe).")] private Renderer[] colourParts;
        [SerializeField, Tooltip("Bar towel and badge: hung off the chest bone of the rigged body.")] private Transform[] chestKit;
        [SerializeField] private Material outlineMaterial;
        [SerializeField] private float handOutline = 0.006f;
        [SerializeField] private float bodyOutline = 0.012f;

        private Transform _head, _chest;
        private Text _badgeText;
        public Color Colour { get; private set; } = Color.white;

        /// <summary>Your name from the settings menu, on your badge for everyone else.</summary>
        private readonly NetworkVariable<FixedString32Bytes> _playerName = new(default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
        public string PlayerName => _playerName.Value.ToString();

        /// <summary>Your character from the main menu's character screen, the same on every machine.</summary>
        private readonly NetworkVariable<CharacterLook> _look = new(default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
        public CharacterLook Look => _look.Value;
        private GameObject _badgeCanvas;

        // ---------------------------------------------------------------- cash in hand (server writes)

        /// <summary>
        /// Money customers have handed you that isn't in the till yet: ring it up at the till (Bar.TillRegister).
        /// Banked automatically at closing (and if you leave), so it's never lost, but it isn't in the till to spend
        /// until it's rung up.
        /// </summary>
        private readonly NetworkVariable<int> _cashInHand = new();
        public int CashInHand => _cashInHand.Value;
        private int _cashShown;

        public void ServerAddCash(int pence)
        {
            if (IsServer && pence > 0) _cashInHand.Value += pence;
        }

        /// <summary>SERVER: hand it all over (to the till); returns how much.</summary>
        public int ServerTakeCash()
        {
            if (!IsServer) return 0;
            int cash = _cashInHand.Value;
            _cashInHand.Value = 0;
            return cash;
        }

        private void Update()
        {
            // Your own screen: a nudge when someone's just handed you money.
            if (!IsOwner || !IsSpawned) return;
            int cash = _cashInHand.Value;
            if (cash > _cashShown)
                UI.PlayerHUD.ShowLocalMessage(Loc.F("{0} in your hand: ring it up at the till (E)", Bar.Money.Format(cash)), 3f);
            _cashShown = cash;
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            _playerName.OnValueChanged -= OnNameChanged;
            _look.OnValueChanged -= OnLookChanged;
            // Leaving with money in your hand: it goes in the till.
            if (IsServer && _cashInHand.Value > 0) Economy.BarTill.Instance?.ServerDeposit(_cashInHand.Value, transform.position + Vector3.up * 1.5f);
        }

        private void OnNameChanged(FixedString32Bytes previous, FixedString32Bytes current)
        {
            if (_badgeText != null) _badgeText.text = current.ToString();
        }

        public override void OnNetworkSpawn()
        {
            if (!All.Contains(this)) All.Add(this);
            if (model != null) model.Footsteps = !IsOwner;
            if (IsOwner)
            {
                string name = UI.GameSettings.PlayerName;
                if (string.IsNullOrWhiteSpace(name)) name = "Landlord";
                if (name.Length > 24) name = name.Substring(0, 24);
                _playerName.Value = new FixedString32Bytes(name);
                _look.Value = CharacterLook.Mine;
            }
            _playerName.OnValueChanged += OnNameChanged;
            _look.OnValueChanged += OnLookChanged;

            Colour = PlayerColours.For(OwnerClientId);
            var dark = PlayerColours.Dark(Colour);
            if (rightHand != null) rightHand.SetColour(Colour, dark);
            if (leftHand != null) leftHand.SetColour(Colour, dark);
            if (colourParts != null) foreach (var r in colourParts) ArtTint.Tint(r, Colour);

            bool rigged = model != null && model.HasModel;
            if (rigged)
            {
                ApplyLook();
                if (greybox != null) foreach (var g in greybox) if (g != null) g.SetActive(false);
            }

            // Outlines: your hands for you; your hands and body for everyone else.
            var hands = new List<Renderer>();
            if (rightHand != null) hands.AddRange(rightHand.GetComponentsInChildren<Renderer>(true));
            if (leftHand != null) hands.AddRange(leftHand.GetComponentsInChildren<Renderer>(true));
            PlayerOutline.AddTo(hands, outlineMaterial, Color.Lerp(Colour, Color.white, 0.35f), handOutline);
            var body = new List<Renderer>();
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                if (hands.Contains(r) || r.transform.IsChildOf(pivot)) continue;
                body.Add(r);
            }
            PlayerOutline.AddTo(body, outlineMaterial, Colour, bodyOutline);
            if (IsOwner && outlineMaterial != null)
                gameObject.AddComponent<OrderHighlight>().Init(GetComponent<PlayerInteractor>(), outlineMaterial, Colour);
            if (IsOwner)
            {
                // Your own body goes on the OwnBody layer: your camera doesn't draw it (you see your hands, not the
                // inside of your head), but a mirror does.
                int own = LayerMask.NameToLayer(GameLayers.OwnBodyName);
                if (own < 0) own = GameLayers.OwnBodyIndex;
                foreach (var r in GetComponentsInChildren<Renderer>(true))
                {
                    if (r.transform.IsChildOf(pivot)) continue;
                    r.gameObject.layer = own;
                    r.shadowCastingMode = ShadowCastingMode.On;
                }
                // (A world-space canvas draws on its own layer, so the badge's canvas moves too: otherwise your
                // name floats in front of your eyes.)
                if (_badgeText != null)
                    foreach (var t in _badgeText.canvas.rootCanvas.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = own;
                var cam = GetComponent<PlayerMotor>().Camera;
                if (cam != null) cam.cullingMask &= ~(1 << own);
            }
        }

        /// <summary>
        /// Dress the body in this player's character (their pick from the character screen; a fixed random one for
        /// anyone who joined with an old build that doesn't send one), find the head and chest, put the name badge on.
        /// </summary>
        /// <summary>
        /// Re-dressing swaps body parts (another player's real look arrives a moment after they spawn on your
        /// screen, replacing the stand-in), so the outline shells made for the old parts go and new ones are made for
        /// what's showing now. (Stale shells were hiding the joining player's head on the host's screen.)
        /// </summary>
        private void RebuildBodyOutline()
        {
            if (model == null || IsOwner) return;
            foreach (var t in model.GetComponentsInChildren<Transform>(true))
                if (t.name == "Outline") { t.name = "OutlineOld"; t.gameObject.SetActive(false); Destroy(t.gameObject); }
            var parts = new List<Renderer>();
            foreach (var r in model.GetComponentsInChildren<Renderer>(false))
                if (r.enabled && r.name != "Outline" && r.name != "OutlineOld") parts.Add(r);
            PlayerOutline.AddTo(parts, outlineMaterial, Colour, bodyOutline);
        }

        private void ApplyLook()
        {
            var look = _look.Value;
            if (!look.set) look = CharacterLook.Random(new System.Random((int)OwnerClientId * 7919 + 17));
            model.DressLook(look);
            model.SetArmless(true);
            model.SetState(holding: false, seated: false, stool: false, pouring: false, sips: false);

            _head = _chest = null;
            var anim = model.GetComponentInChildren<Animator>();
            if (anim != null && anim.isHuman)
            {
                _head = anim.GetBoneTransform(HumanBodyBones.Head);
                _chest = anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest);
            }
            if (_badgeCanvas != null) { Destroy(_badgeCanvas); _badgeCanvas = null; _badgeText = null; }
            // Greybox towel and badge until the Kit_ parts come with the player art.
            bool modelledKit = HasKitArt();
            if (modelledKit) BuildBadgeName();
            if (chestKit != null)
                foreach (var k in chestKit)
                {
                    if (k == null) continue;
                    if (modelledKit || _chest == null) k.gameObject.SetActive(false);
                    else { k.gameObject.SetActive(true); k.SetParent(_chest, true); }
                }
        }

        private void OnLookChanged(CharacterLook previous, CharacterLook current)
        {
            if (model == null || !model.HasModel || previous.Equals(current)) return;
            ApplyLook();
            RebuildBodyOutline();
            if (IsOwner && _badgeText != null)
            {
                int own = LayerMask.NameToLayer(GameLayers.OwnBodyName);
                if (own < 0) own = GameLayers.OwnBodyIndex;
                foreach (var t in _badgeText.canvas.rootCanvas.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = own;
            }
        }

        /// <summary>Your name written on the modelled badge (the art leaves the front face blank for it).</summary>
        private void BuildBadgeName()
        {
            SkinnedMeshRenderer badge = null;
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                if (smr.name.StartsWith("Kit_") && smr.name.EndsWith("_Badge")) { badge = smr; break; }
            if (badge == null || _chest == null) return;

            // Where the badge is right now (baked), and its front: the most forward point along the body's facing.
            var mesh = new Mesh();
            badge.BakeMesh(mesh); // (unscaled: TransformPoint applies the scale)
            var verts = mesh.vertices;
            Object.Destroy(mesh);
            if (verts.Length == 0) return;
            Vector3 centre = Vector3.zero;
            float front = float.MinValue;
            Vector3 fwd = transform.forward;
            foreach (var v in verts)
            {
                Vector3 w = badge.transform.TransformPoint(v);
                centre += w;
                front = Mathf.Max(front, Vector3.Dot(w, fwd));
            }
            centre /= verts.Length;
            centre += fwd * (front - Vector3.Dot(centre, fwd) + 0.002f);

            var go = new GameObject("BadgeName", typeof(RectTransform));
            _badgeCanvas = go;
            go.layer = gameObject.layer;
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = new Vector2(150f, 60f);
            rt.position = centre;
            rt.rotation = Quaternion.LookRotation(-fwd, transform.up); // readable from in front of them
            rt.localScale = Vector3.one * 0.0005f;                    // 150 x 60 units = 0.075 x 0.03 m
            rt.SetParent(_chest, true);

            var textGo = new GameObject("Text", typeof(RectTransform));
            textGo.transform.SetParent(go.transform, false);
            var trt = (RectTransform)textGo.transform;
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = trt.offsetMax = Vector2.zero;
            _badgeText = textGo.AddComponent<Text>();
            _badgeText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _badgeText.alignment = TextAnchor.MiddleCenter;
            _badgeText.resizeTextForBestFit = true;
            _badgeText.resizeTextMinSize = 10;
            _badgeText.resizeTextMaxSize = 44;
            _badgeText.fontStyle = FontStyle.Bold;
            _badgeText.color = new Color(0.08f, 0.06f, 0.05f);
            _badgeText.text = PlayerName;
        }

        private bool HasKitArt()
        {
            foreach (var t in model.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("Kit_")) return true;
            return false;
        }

        private void LateUpdate()
        {
            // Look up and down with the head (after the clip has posed it).
            if (_head == null || pivot == null) return;
            float pitch = Mathf.DeltaAngle(0f, pivot.localEulerAngles.x);
            // If the animator didn't pose the head this frame (culled, e.g. your own hidden body), it still holds last
            // frame's result: tilt from the pose we tilted last time, not on top of it, or it keeps turning.
            Quaternion pose = _headTilted && _head.localRotation == _headLastTilt ? _headPose : _head.localRotation;
            _headPose = pose;
            _head.localRotation = pose * Quaternion.Euler(Mathf.Clamp(pitch, -60f, 60f) * 0.6f, 0f, 0f);
            _headLastTilt = _head.localRotation;
            _headTilted = true;
        }

        private Quaternion _headPose, _headLastTilt;
        private bool _headTilted;
    }
}
