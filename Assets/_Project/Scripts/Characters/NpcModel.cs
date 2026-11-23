using System.Collections.Generic;
using UnityEngine;

namespace BarOwner.Characters
{
    public enum NpcOutfit : byte { Customer, BarStaff, Bouncer, Chef, Band, Player }

    /// <summary>
    /// The rigged character (Art/Characters/NPC_Male / NPC_Female) under a customer or member of staff.
    /// Holds both models and shows one; dresses it from the swappable parts (Slot_Sex_Style meshes);
    /// picks the animation from simple state the owner hands it each frame (holding / seated / stool / pouring,
    /// speed measured from how far it moved, so it works the same on every machine); attaches held things to
    /// the right-hand socket; and drives the face blend shapes (blink, sleepy, smile, frown, talking).
    /// Purely visual: nothing here is networked.
    /// </summary>
    public class NpcModel : MonoBehaviour
    {
        [SerializeField] private GameObject male;
        [SerializeField] private GameObject female;
        [SerializeField, Tooltip("The speed the walk cycle was keyed at (m/s).")] private float walkClipSpeed = 1.1f;
        [SerializeField, Tooltip("Rotation of a held glass inside the hand socket (socket Y = up of the glass).")]
        private Vector3 heldLocalEuler = Vector3.zero;
        [SerializeField] private float crossFade = 0.25f;

        // Animator states (named after the clips in NPC.controller).
        public const string StandIdle = "Stand_Idle", StandHoldPint = "Stand_HoldPint", StandCarryPint = "Stand_CarryPint",
            Walk = "Walk", WalkCarryPint = "Walk_CarryPint", SitIdle = "Sit_Idle", SitDrink = "Sit_Drink",
            SitStoolIdle = "SitStool_Idle", SitStoolDrink = "SitStool_Drink", PourLoop = "Pour_Loop",
            WalkCue = "Walk_Cue"; // (art pass 5: walking with a pool cue)

        private static readonly int SpeedId = Animator.StringToHash("Speed");
        private static readonly int WalkSpeedId = Animator.StringToHash("WalkSpeed");
        private static readonly int HoldingId = Animator.StringToHash("Holding");
        private static readonly int SeatedId = Animator.StringToHash("Seated");
        private static readonly int StoolId = Animator.StringToHash("Stool");
        private static readonly int PouringId = Animator.StringToHash("Pouring");

        private GameObject _active;
        private Animator _animator;
        private SkinnedMeshRenderer _body;
        private Transform _rightHand, _leftHand;
        private readonly List<Transform> _heldLeft = new();
        private readonly Dictionary<Transform, Vector3> _heldOffset = new();
        private string _walkStyle, _standStyle, _sitStyle;
        private float _bulk;
        private bool _isFemale;
        private readonly Dictionary<string, SkinnedMeshRenderer> _parts = new();
        private readonly List<Transform> _held = new();
        private readonly Dictionary<Transform, Vector3> _heldWorldScale = new();
        private readonly List<(Transform item, Vector3 offset)> _followers = new();
        private MaterialPropertyBlock _block;

        // State from the owner.
        private bool _holding, _seated, _stool, _pouring, _sips = true;
        private string _override;
        private string _current;
        private Vector3 _lastPosition;
        private float _strideLeft;

        /// <summary>Off for your own body (your footsteps come from the first-person movement).</summary>
        [System.NonSerialized] public bool Footsteps = true;
        private float _speed;
        private bool _walking;

        // Face.
        public float Mood { get; set; } = 0.6f;    // 0..1
        public float Drunk { get; set; }          // 0..1
        public bool Talking { get; set; }
        private int _blink = -1, _sleepy = -1, _smile = -1, _frown = -1, _open = -1;
        private float _nextBlinkAt, _blinkStart = -1f, _mouthFlipAt;
        private bool _mouthOpen;

        public bool HasModel => male != null || female != null;

        // What Dress picked (the licence photo draws the same face).
        public bool Dressed { get; private set; }
        public string HairStyle { get; private set; }   // Crop, Quiff, Mop, Horseshoe, Bob, Long, Ponytail, Bun; null = bald
        public string FacialStyle { get; private set; } // Beard, Tache, Goatee; null = clean-shaven
        public string GlassesStyle { get; private set; } // Round, Square; null = none
        public string HatStyle { get; private set; }     // Beanie, Cap, FlatCap; null = none
        public Color SkinColour { get; private set; }
        public Color HairColour { get; private set; }
        public Color TopColour { get; private set; }
        public bool IsFemale => _isFemale;
        public Transform RightHand => _rightHand;

        private void Awake()
        {
            _block = new MaterialPropertyBlock();
            Show(male != null ? false : true);
        }

        private void OnEnable() { _lastPosition = transform.position; _current = null; }

        // ---------------------------------------------------------------- which body

        /// <summary>Use the female or male model (falls back to whichever exists). Held things move hands with it.</summary>
        public void Show(bool isFemale)
        {
            GameObject want = isFemale && female != null ? female : male != null ? male : female;
            if (want == null) return;
            if (_active == want && _animator != null) return;
            _isFemale = want == female;
            if (male != null) male.SetActive(want == male);
            if (female != null) female.SetActive(want == female);
            _active = want;
            _animator = want.GetComponentInChildren<Animator>(true);
            if (_animator != null) { _animator.applyRootMotion = false; _animator.keepAnimatorStateOnDisable = false; }
            _rightHand = FindDeep(want.transform, "Socket_RightHand") ?? FindDeep(want.transform, "RightHand");
            _leftHand = FindDeep(want.transform, "Socket_LeftHand") ?? FindDeep(want.transform, "LeftHand");

            // The rig root's imported scale: some exports animate it (Blender keys the armature object), which would
            // blow the skeleton up; LateUpdate puts it back every frame before the mesh is skinned.
            _rigRoot = null;
            foreach (Transform child in want.transform)
                if (child.name.EndsWith("_Rig")) { _rigRoot = child; _rigScale = child.localScale; break; }

            _parts.Clear();
            _body = null;
            foreach (var smr in want.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                FitBounds(smr, want.transform);
                // (The player art's armless body is a part, never the default body.)
                if (smr.sharedMesh != null && smr.sharedMesh.blendShapeCount > 0 && !smr.gameObject.name.Contains("Armless")
                    && (_body == null || smr.sharedMesh.blendShapeCount > _body.sharedMesh.blendShapeCount))
                    _body = smr;
                _parts[smr.gameObject.name] = smr;
            }
            if (_body != null) _parts.Remove(_body.gameObject.name);
            CacheBlendShapes();

            foreach (var t in _held) if (t != null) PutInHand(t);
            foreach (var t in _heldLeft) if (t != null) PutInHand(t, left: true);
            ApplyBulk();
            _current = null;
        }

        /// <summary>
        /// Give every skinned part a generous box round the whole person (in its root bone's space). If an export's
        /// bounds come in wrong, Unity thinks the mesh is off-screen and never draws it (people working away but
        /// invisible); this keeps them drawn wherever they are, at no per-frame cost.
        /// </summary>
        private static void FitBounds(SkinnedMeshRenderer smr, Transform character)
        {
            var bone = smr.rootBone != null ? smr.rootBone : smr.transform;
            Vector3 middle = character.position + Vector3.up * 0.95f;
            Vector3 scale = bone.lossyScale;
            if (Mathf.Abs(scale.x) < 1e-5f || Mathf.Abs(scale.y) < 1e-5f || Mathf.Abs(scale.z) < 1e-5f) return;
            Vector3 size = new(2.4f / Mathf.Abs(scale.x), 2.4f / Mathf.Abs(scale.y), 2.4f / Mathf.Abs(scale.z));
            smr.localBounds = new Bounds(bone.InverseTransformPoint(middle), size);
            smr.updateWhenOffscreen = false;
        }

        // ---------------------------------------------------------------- dressing

        private static readonly string[] MaleHair = { "Crop", "Quiff", "Mop", "Horseshoe" };
        private static readonly string[] FemaleHair = { "Bob", "Long", "Ponytail", "Bun" };
        private static readonly string[] Facial = { "Beard", "Tache", "Goatee" };
        private static readonly string[] Tops = { "TShirt", "Jumper", "Vest" };

        /// <summary>
        /// The hair, facial hair and skin <see cref="Dress"/> would pick from this random (same draws, same order), for
        /// when there's no rigged model to ask (the licence photo still matches the greybox customer's seed).
        /// </summary>
        public static (string hair, string facial, Color skin) PredictLook(System.Random rng, bool female, bool older)
        {
            string hair = null, facial = null;
            if (female) hair = FemaleHair[rng.Next(FemaleHair.Length)];
            else
            {
                int bald = older ? 3 : 1;
                if (rng.Next(10) >= bald) hair = older && rng.Next(2) == 0 ? "Horseshoe" : MaleHair[rng.Next(MaleHair.Length)];
                else if (older) hair = "Horseshoe";
                if (rng.Next(10) < 4) facial = Facial[rng.Next(Facial.Length)];
            }
            return (hair, facial, SkinTones[rng.Next(SkinTones.Length)]);
        }

        public static readonly Color[] SkinTones =
        {
            new(0.98f, 0.84f, 0.72f), new(0.94f, 0.76f, 0.62f), new(0.86f, 0.66f, 0.5f),
            new(0.72f, 0.52f, 0.36f), new(0.55f, 0.38f, 0.25f), new(0.4f, 0.27f, 0.18f),
        };
        private static readonly Color[] Bottoms =
        {
            new(0.22f, 0.32f, 0.52f), new(0.16f, 0.24f, 0.4f), new(0.1f, 0.1f, 0.11f), new(0.55f, 0.5f, 0.36f), new(0.3f, 0.3f, 0.32f),
        };
        private static readonly Color[] ShoeColours =
        {
            new(0.08f, 0.08f, 0.08f), new(0.25f, 0.17f, 0.1f), new(0.85f, 0.85f, 0.85f), new(0.15f, 0.15f, 0.2f),
        };

        /// <summary>
        /// Pick hair, facial hair and clothes from the seeded random (the same on every machine) and tint them.
        /// Uniformed staff get their role's fixed pieces; hair/face stay personal.
        /// </summary>
        public void Dress(System.Random rng, NpcOutfit outfit, Color hairColour, Color topColour, bool older, bool shorts,
            string hat = null, Color? hatColour = null, string glasses = null, bool skirt = false)
        {
            if (_active == null) return;
            string sex = _isFemale ? "F" : "M";
            foreach (var p in _parts.Values) p.gameObject.SetActive(false);
            HairStyle = null;
            FacialStyle = null;
            HairColour = hairColour;
            TopColour = topColour;

            // Hair (older blokes thin on top), facial hair (men, ~40%).
            if (_isFemale) { HairStyle = FemaleHair[rng.Next(FemaleHair.Length)]; Wear($"Hair_F_{HairStyle}", hairColour); }
            else
            {
                int bald = older ? 3 : 1; // out of 10
                if (rng.Next(10) >= bald) HairStyle = older && rng.Next(2) == 0 ? "Horseshoe" : MaleHair[rng.Next(MaleHair.Length)];
                else if (older) HairStyle = "Horseshoe";
                if (HairStyle != null) Wear($"Hair_M_{HairStyle}", hairColour);
                if (rng.Next(10) < 4) { FacialStyle = Facial[rng.Next(Facial.Length)]; Wear($"Facial_M_{FacialStyle}", hairColour); }
            }

            Color skin = SkinTones[rng.Next(SkinTones.Length)];
            SkinColour = skin;
            Dressed = true;
            Color bottom = Bottoms[rng.Next(Bottoms.Length)];
            Color shoes = ShoeColours[rng.Next(ShoeColours.Length)];
            switch (outfit)
            {
                case NpcOutfit.BarStaff:
                    Wear($"Staff_{sex}_Polo", null); Wear($"Staff_{sex}_PoloCollar", null);
                    Wear($"Staff_{sex}_Apron", null); Wear($"Staff_{sex}_ApronTie", null);
                    Wear($"Bottom_{sex}_Trousers", new Color(0.067f, 0.067f, 0.067f));
                    Wear($"Shoes_{sex}_Trainers", new Color(0.02f, 0.02f, 0.02f));
                    break;
                case NpcOutfit.Bouncer:
                    Wear($"Bouncer_{sex}_Jacket", null); Wear($"Bouncer_{sex}_Collar", null); Wear($"Bouncer_{sex}_Armband", null);
                    Wear($"Bottom_{sex}_Trousers", new Color(0.04f, 0.04f, 0.04f));
                    Wear($"Shoes_{sex}_Boots", new Color(0.03f, 0.03f, 0.03f));
                    break;
                case NpcOutfit.Chef:
                    // Whites (falls back to the bar uniform if the chef parts aren't in the file).
                    if (_parts.ContainsKey($"Chef_{sex}_Jacket"))
                    {
                        Wear($"Chef_{sex}_Jacket", null); Wear($"Chef_{sex}_JacketCollar", null); Wear($"Chef_{sex}_Buttons", null); Wear($"Chef_{sex}_Hat", null);
                    }
                    else { Wear($"Staff_{sex}_Polo", null); Wear($"Staff_{sex}_PoloCollar", null); Wear($"Staff_{sex}_Apron", null); Wear($"Staff_{sex}_ApronTie", null); }
                    Wear($"Bottom_{sex}_Trousers", new Color(0.12f, 0.12f, 0.14f));
                    Wear($"Shoes_{sex}_Trainers", new Color(0.02f, 0.02f, 0.02f));
                    break;
                case NpcOutfit.Player:
                    // The landlord's kit: tee in the player's colour, apron, bar towel, badge (Kit_ parts from the
                    // player art; until then a coloured T-shirt and the staff apron).
                    if (_parts.ContainsKey($"Kit_{sex}_Tee"))
                    {
                        Wear($"Kit_{sex}_Tee", topColour);
                        Wear($"Kit_{sex}_Apron", null); Wear($"Kit_{sex}_ApronTie", null);
                        Wear($"Kit_{sex}_Towel", null);
                        Wear($"Kit_{sex}_Badge", topColour);
                    }
                    else
                    {
                        Wear($"Top_{sex}_TShirt", topColour);
                        Wear($"Staff_{sex}_Apron", null); Wear($"Staff_{sex}_ApronTie", null);
                    }
                    Wear($"Bottom_{sex}_Trousers", new Color(0.1f, 0.1f, 0.13f));
                    Wear($"Shoes_{sex}_Trainers", new Color(0.05f, 0.05f, 0.05f));
                    break;
                case NpcOutfit.Band:
                    Wear($"Band_{sex}_Tee", null); Wear($"Band_{sex}_TeePrint", null);
                    if (rng.Next(3) != 0) { Wear($"Band_{sex}_Jacket", null); Wear($"Band_{sex}_JacketCollar", null); }
                    Wear($"Bottom_{sex}_Trousers", new Color(0.08f, 0.09f, 0.14f));
                    Wear($"Shoes_{sex}_Boots", new Color(0.03f, 0.03f, 0.03f));
                    break;
                default:
                    Wear($"Top_{sex}_{Tops[rng.Next(Tops.Length)]}", topColour);
                    if (skirt && _isFemale && _parts.ContainsKey("Bottom_F_Skirt")) Wear("Bottom_F_Skirt", bottom);
                    else Wear($"Bottom_{sex}_{(shorts ? "Shorts" : "Trousers")}", bottom);
                    Wear($"Shoes_{sex}_{(rng.Next(3) == 0 ? "Boots" : "Trainers")}", shoes);
                    break;
            }
            // Hats and glasses (the caller decides who wears what; uniforms keep their own hats).
            HatStyle = null;
            GlassesStyle = null;
            if (!string.IsNullOrEmpty(hat) && outfit != NpcOutfit.Chef && _parts.ContainsKey($"Hat_{sex}_{hat}"))
            {
                HatStyle = hat;
                Wear($"Hat_{sex}_{hat}", hatColour ?? new Color(0.2f, 0.2f, 0.22f));
            }
            if (!string.IsNullOrEmpty(glasses) && _parts.ContainsKey($"Glasses_{sex}_{glasses}"))
            {
                GlassesStyle = glasses;
                Wear($"Glasses_{sex}_{glasses}", null); // frame and lens keep their own materials
            }
            TintSkin(skin);
            ApplyBulk();
        }

        /// <summary>Is this clothing / hair part in the art (for the character screen's option lists)?</summary>
        public bool HasPart(string part) => _parts.ContainsKey(part);

        /// <summary>
        /// A player's own look (the character screen): the chosen hair, face, glasses, hat, skin and build, in the
        /// landlord's kit with the tee in their chosen colour. Shows the right body first.
        /// </summary>
        public void DressLook(CharacterLook look)
        {
            look = look.Clamped();
            Show(look.female);
            if (_active == null) return;
            string sex = _isFemale ? "F" : "M";
            foreach (var p in _parts.Values) p.gameObject.SetActive(false);
            if (_body != null) { _body.gameObject.SetActive(true); _body.enabled = true; }

            HairColour = look.HairColour;
            TopColour = look.ShirtColour;
            SkinColour = look.SkinColour;
            HairStyle = look.HairStyle;
            FacialStyle = look.FacialStyle;
            if (HairStyle != null && !_parts.ContainsKey($"Hair_{sex}_{HairStyle}")) HairStyle = null;
            if (HairStyle != null) Wear($"Hair_{sex}_{HairStyle}", HairColour);
            if (!_isFemale && FacialStyle != null) Wear($"Facial_M_{FacialStyle}", HairColour);

            if (_parts.ContainsKey($"Kit_{sex}_Tee"))
            {
                Wear($"Kit_{sex}_Tee", TopColour);
                Wear($"Kit_{sex}_Apron", null); Wear($"Kit_{sex}_ApronTie", null);
                Wear($"Kit_{sex}_Towel", null);
                Wear($"Kit_{sex}_Badge", TopColour);
            }
            else
            {
                Wear($"Top_{sex}_TShirt", TopColour);
                Wear($"Staff_{sex}_Apron", null); Wear($"Staff_{sex}_ApronTie", null);
            }
            Wear($"Bottom_{sex}_Trousers", new Color(0.1f, 0.1f, 0.13f));
            Wear($"Shoes_{sex}_Trainers", new Color(0.05f, 0.05f, 0.05f));

            HatStyle = null;
            GlassesStyle = null;
            if (look.HatStyle != null && _parts.ContainsKey($"Hat_{sex}_{look.HatStyle}"))
            {
                HatStyle = look.HatStyle;
                Wear($"Hat_{sex}_{HatStyle}", look.HatColour);
            }
            if (look.GlassesStyle != null && _parts.ContainsKey($"Glasses_{sex}_{look.GlassesStyle}"))
            {
                GlassesStyle = look.GlassesStyle;
                Wear($"Glasses_{sex}_{GlassesStyle}", null);
            }
            Dressed = true;
            TintSkin(SkinColour);
            _bulk = look.build * 0.7f; // the top of the slider is a big lad, not a bouncer
            ApplyBulk();
            if (_armless) SetArmless(true);
        }

        // ---------------------------------------------------------------- armless (players: their hands float)

        private bool _armless;
        private Transform _armL, _armR;

        /// <summary>
        /// No arms (the player avatar): the armless body (Body_X_Armless) from the player art when it's there,
        /// otherwise the upper arms are shrunk to nothing every frame so the normal body's arms (and sleeves) vanish.
        /// </summary>
        public void SetArmless(bool on)
        {
            _armless = on;
            if (_active == null) return;
            string sex = _isFemale ? "F" : "M";
            bool armlessBody = on && _parts.ContainsKey($"Body_{sex}_Armless");
            if (armlessBody)
            {
                var part = _parts[$"Body_{sex}_Armless"];
                part.gameObject.SetActive(true);
                if (_body != null && _body.transform != part) _body.enabled = false;
                var smr = part.GetComponent<SkinnedMeshRenderer>();
                if (smr != null) { _body = smr; CacheBlendShapes(); }
                TintSkin(SkinColour);
                _armL = _armR = null;
            }
            else if (on && _animator != null && _animator.isHuman)
            {
                _armL = _animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                _armR = _animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            }
        }

        private void CollapseArms()
        {
            if (!_armless) return;
            if (_armL != null) _armL.localScale = Vector3.one * 0.0001f;
            if (_armR != null) _armR.localScale = Vector3.one * 0.0001f;
        }

        // ---------------------------------------------------------------- build (the Bulk blend shape: bouncers, big lads)

        /// <summary>0..100 on the body and every clothing part that has a "Bulk" shape (clothes grow with the body).</summary>
        public void SetBulk(float weight)
        {
            _bulk = Mathf.Clamp(weight, 0f, 100f);
            ApplyBulk();
        }

        private void ApplyBulk()
        {
            if (_active == null) return;
            // (Every clothing part has its own Bulk since art pass 3, so a bulked-up body stays covered.)
            float bulk = _bulk;
            foreach (var smr in _active.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh;
                if (mesh == null || mesh.blendShapeCount == 0) continue;
                int i = BulkIndex(mesh);
                if (i >= 0) smr.SetBlendShapeWeight(i, bulk);
            }
        }

        private static int BulkIndex(Mesh mesh)
        {
            int i = mesh.GetBlendShapeIndex("Bulk");
            if (i < 0)
                for (int k = 0; k < mesh.blendShapeCount; k++)
                    if (mesh.GetBlendShapeName(k).EndsWith("Bulk")) return k;
            return i;
        }

        private void Wear(string part, Color? tint)
        {
            if (!_parts.TryGetValue(part, out var smr)) return;
            smr.gameObject.SetActive(true);
            if (!tint.HasValue) { smr.SetPropertyBlock(null); return; }
            _block.Clear();
            _block.SetColor("_BaseColor", tint.Value);
            _block.SetColor("_Color", tint.Value);
            smr.SetPropertyBlock(_block);
        }

        private void TintSkin(Color skin)
        {
            if (_body == null) return;
            var mats = _body.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null || !mats[i].name.Contains("Skin")) continue;
                _block.Clear();
                _block.SetColor("_BaseColor", skin);
                _block.SetColor("_Color", skin);
                _body.SetPropertyBlock(_block, i);
            }
        }

        // ---------------------------------------------------------------- hands

        /// <summary>Carry this in the right hand (it follows to whichever body is shown).</summary>
        public void Attach(Transform item)
        {
            if (item == null) return;
            if (!_held.Contains(item)) { _held.Add(item); _heldWorldScale[item] = item.lossyScale; }
            PutInHand(item);
        }

        /// <summary>In the left hand (a fork).</summary>
        public void AttachLeft(Transform item)
        {
            if (item == null) return;
            if (!_heldLeft.Contains(item)) { _heldLeft.Add(item); _heldWorldScale[item] = item.lossyScale; }
            PutInHand(item, left: true);
        }

        /// <summary>Shift a held item inside the hand (socket space): the cue slides down so its butt rests on the floor in Pool_Wait.</summary>
        public void SetHeldOffset(Transform item, Vector3 offset)
        {
            if (item == null) return;
            _heldOffset[item] = offset;
            if (item.parent != null && (item.parent == _rightHand || item.parent == _leftHand)) item.localPosition = InHand(item.parent, offset);
        }

        /// <summary>A metres offset in the socket's axes, whatever scale the rig's bones imported with.</summary>
        private static Vector3 InHand(Transform hand, Vector3 metres)
        {
            Vector3 s = hand.lossyScale;
            return new Vector3(metres.x / Mathf.Max(s.x, 1e-5f), metres.y / Mathf.Max(s.y, 1e-5f), metres.z / Mathf.Max(s.z, 1e-5f));
        }

        /// <summary>Keep this level, at the hand's position plus an offset in the character's space (a tray).</summary>
        public void FollowHand(Transform item, Vector3 offset)
        {
            if (item != null) _followers.Add((item, offset));
        }

        private void PutInHand(Transform item, bool left = false)
        {
            var hand = left ? _leftHand : _rightHand;
            if (hand == null) return;
            item.SetParent(hand, false);
            item.localPosition = _heldOffset.TryGetValue(item, out var offset) ? InHand(hand, offset) : Vector3.zero;
            item.localRotation = Quaternion.Euler(heldLocalEuler);
            // Keep its real size whatever scale the rig's bones import with.
            if (_heldWorldScale.TryGetValue(item, out var world))
            {
                Vector3 parent = hand.lossyScale;
                item.localScale = new Vector3(world.x / Mathf.Max(parent.x, 1e-5f), world.y / Mathf.Max(parent.y, 1e-5f), world.z / Mathf.Max(parent.z, 1e-5f));
            }
        }

        // ---------------------------------------------------------------- animation

        /// <summary>Call every frame from the owner with what the character is doing.</summary>
        public void SetState(bool holding, bool seated, bool stool, bool pouring, bool sips)
        {
            _holding = holding;
            _seated = seated;
            _stool = stool;
            _pouring = pouring;
            _sips = sips;
        }

        /// <summary>
        /// Play this state instead of the usual pick (pool shots, cheering, cooking...). Null clears it. Ignored if the
        /// controller has no such clip yet, so code can ask for animations before the art exists.
        /// </summary>
        public void SetOverride(string state) => _override = string.IsNullOrEmpty(state) ? null : state;

        /// <summary>Clip to use instead of Walk while moving (Drunk_Walk, Walk_Tray, Escort). Null = normal.</summary>
        public void SetWalkStyle(string state) => _walkStyle = string.IsNullOrEmpty(state) ? null : state;
        /// <summary>Clip to use when standing still (Bouncer_Stance, Toilet_Wait, Stand_Tray, Mop, Wash_Glass, Cook_Loop). Null = normal.</summary>
        public void SetStandStyle(string state) => _standStyle = string.IsNullOrEmpty(state) ? null : state;
        /// <summary>Clip to use when seated (Sit_Eat). Null = normal.</summary>
        public void SetSitStyle(string state) => _sitStyle = string.IsNullOrEmpty(state) ? null : state;

        /// <summary>Is there a clip (Animator state) by this name?</summary>
        public bool HasClip(string state) => _animator != null && Has(state);

        private bool Has(string state) => state != null && _animator.HasState(0, Animator.StringToHash(state));

        // ---------------------------------------------------------------- diagnostics (temporary)

        private static bool _reported;
        private float _reportAt = -1f;

        /// <summary>
        /// TEMPORARY: the first NPC to be dressed writes what its renderers are doing to Logs/npc_debug.txt (in the
        /// project folder) a few seconds in, to track down people being invisible. Remove once fixed.
        /// </summary>
        private void MaybeReport()
        {
            if (_reported || _active == null) return;
            // Players' own bodies are meant to be hidden from their own camera: report a customer or staff instead.
            if (GetComponentInParent<Player.PlayerAvatar>() != null) return;
            if (_reportAt < 0f) { _reportAt = Time.time + 3f; return; }
            if (Time.time < _reportAt) return;
            _reported = true;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"NPC debug {System.DateTime.Now}  object={name}  active={_active.name}  pos={transform.position}  layer={LayerMask.LayerToName(gameObject.layer)}");
            sb.AppendLine($"lossyScale root={transform.lossyScale} active={_active.transform.lossyScale}  activeInHierarchy={_active.activeInHierarchy}");
            var cam = Camera.main;
            sb.AppendLine($"camera={(cam != null ? cam.name : "none")} mask={(cam != null ? cam.cullingMask : 0)} pos={(cam != null ? cam.transform.position : Vector3.zero)}");
            if (_animator != null) sb.AppendLine($"animator avatar={(_animator.avatar != null ? _animator.avatar.name : "none")} valid={(_animator.avatar != null && _animator.avatar.isValid)} human={_animator.isHuman} controller={(_animator.runtimeAnimatorController != null ? _animator.runtimeAnimatorController.name : "none")}");
            sb.AppendLine($"  rig root {(_rigRoot != null ? _rigRoot.name : "none")} imported scale={_rigScale} now={(_rigRoot != null ? _rigRoot.localScale : Vector3.zero)}");
            foreach (Transform child in _active.transform)
                if (child.name.EndsWith("_Rig")) sb.AppendLine($"  child {child.name}: localScale={child.localScale} lossyScale={child.lossyScale} localPos={child.localPosition}");
            if (_animator != null)
            {
                var info = _animator.GetCurrentAnimatorClipInfo(0);
                sb.AppendLine($"  playing: {(info.Length > 0 && info[0].clip != null ? info[0].clip.name : "nothing")}");
            }
            foreach (var r in _active.GetComponentsInChildren<Renderer>(true))
            {
                var smr = r as SkinnedMeshRenderer;
                string mats = "";
                foreach (var m in r.sharedMaterials) mats += m == null ? "null," : $"{m.name}[{(m.shader != null ? m.shader.name : "no shader")} surf={(m.HasProperty("_Surface") ? m.GetFloat("_Surface") : -1)} a={(m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor").a : -1)}],";
                if (!r.gameObject.activeInHierarchy) continue;
                sb.AppendLine($"  {r.name}: enabled={r.enabled} visible={r.isVisible} layer={LayerMask.LayerToName(r.gameObject.layer)} bounds={r.bounds.center}/{r.bounds.size}"
                              + (smr != null ? $" mesh={(smr.sharedMesh != null ? smr.sharedMesh.name + " v" + smr.sharedMesh.vertexCount : "NULL")} root={(smr.rootBone != null ? smr.rootBone.name + " " + smr.rootBone.position : "none")} bones={smr.bones.Length}" : "")
                              + $" shadows={r.shadowCastingMode} mats={mats}");
            }
            try
            {
                string path = System.IO.Path.Combine(Application.dataPath, "..", "Logs", "npc_debug_npc.txt");
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                System.IO.File.WriteAllText(path, sb.ToString());
                Debug.Log($"[NPC debug] written to {path}");
            }
            catch (System.Exception e) { Debug.LogWarning($"[NPC debug] couldn't write: {e.Message}"); }
        }

        private void Update()
        {
            MaybeReport();
            Vector3 p = transform.position;
            Vector3 delta = p - _lastPosition;
            delta.y = 0f;
            _lastPosition = p;
            float dt = Mathf.Max(Time.deltaTime, 0.0001f);
            float instant = delta.magnitude / dt;
            if (instant > 6f) instant = 0f; // a teleport (snapping onto a seat), not a sprint
            _speed = Mathf.Lerp(_speed, instant, 1f - Mathf.Exp(-10f * dt));
            if (_walking ? _speed < 0.12f : _speed > 0.3f) _walking = !_walking;
            // Footsteps, one per stride.
            if (_walking && !_seated && Footsteps)
            {
                _strideLeft -= delta.magnitude;
                if (_strideLeft <= 0f)
                {
                    _strideLeft = 0.72f;
                    Audio.Sfx.Step(p, 0.22f);
                }
            }

            if (_animator == null || !_animator.isActiveAndEnabled || _animator.runtimeAnimatorController == null) return;

            string want;
            if (_pouring) want = PourLoop;
            else if (_seated) want = _stool ? (_holding ? SitStoolDrink : SitStoolIdle) : (_holding ? SitDrink : SitIdle);
            else if (_walking) want = _holding ? WalkCarryPint : Walk;
            else want = _holding ? (_sips ? StandHoldPint : StandCarryPint) : StandIdle;
            // Styles: how they walk / stand / sit right now (drunk, carrying a tray, on the door, eating...).
            string style = _pouring ? null : _seated ? _sitStyle : _walking ? _walkStyle : _standStyle;
            if (Has(style)) want = style;
            // Saying something (a speech bubble is up): gesture while talking, once the clips exist.
            else if (Talking && !_walking && !_pouring)
            {
                string talk = _seated ? (_stool ? "SitStool_Talk" : "Sit_Talk") : "Talk_Gesture";
                if (Has(talk)) want = talk;
            }
            if (_override != null && _animator.HasState(0, Animator.StringToHash(_override)))
            {
                // A pose that's held while standing (cue in hand between shots, waiting at the oche...) gives way to
                // walking while they move, so their legs go instead of gliding; with a cue, the cue-carrying walk
                // once the art has it.
                if (_walking && !_seated && !_override.Contains("Walk"))
                    want = _override.StartsWith("Pool_") && Has(WalkCue) ? WalkCue : want;
                else want = _override;
            }

            _animator.SetFloat(SpeedId, _speed);
            _animator.SetFloat(WalkSpeedId, Mathf.Clamp(_speed / walkClipSpeed, 0.6f, 2f));
            _animator.SetBool(HoldingId, _holding);
            _animator.SetBool(SeatedId, _seated);
            _animator.SetBool(StoolId, _stool);
            _animator.SetBool(PouringId, _pouring);

            if (want == _current) return;
            int hash = Animator.StringToHash(want);
            if (!_animator.HasState(0, hash)) return;
            // First pose: start part-way through so a room full of people doesn't breathe in step.
            if (_current == null) _animator.Play(hash, 0, Random.value);
            else _animator.CrossFadeInFixedTime(hash, crossFade);
            _current = want;
        }

        // ---------------------------------------------------------------- face (after the Animator has written its curves)

        private void CacheBlendShapes()
        {
            _blink = _sleepy = _smile = _frown = _open = -1;
            if (_body == null) return;
            var mesh = _body.sharedMesh;
            int Find(string n)
            {
                int i = mesh.GetBlendShapeIndex(n);
                if (i >= 0) return i;
                for (int k = 0; k < mesh.blendShapeCount; k++)
                    if (mesh.GetBlendShapeName(k).EndsWith(n)) return k;
                return -1;
            }
            for (int k = 0; k < _faceWeights.Length; k++) _faceWeights[k] = -1f; // new body: write everything once
            _blink = Find("Blink"); _sleepy = Find("Sleepy"); _smile = Find("Smile"); _frown = Find("Frown"); _open = Find("Open");
        }

        private Transform _rigRoot;
        private Vector3 _rigScale = Vector3.one;

        private void LateUpdate()
        {
            CollapseArms();
            foreach (var (item, offset) in _followers)
            {
                if (item == null || !item.gameObject.activeSelf) continue;
                Vector3 hand = _rightHand != null ? _rightHand.position : transform.position + Vector3.up;
                Quaternion yaw = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
                item.SetPositionAndRotation(hand + yaw * offset, yaw);
            }

            if (_body == null || !_body.gameObject.activeInHierarchy) return;
            float now = Time.time;
            // Faces only matter up close and on screen: skip the blend shapes for everyone else (a full pub is
            // 40+ faces). They pick up where they left off when you look back.
            if (!_body.isVisible) return;
            var cam = Camera.main;
            if (cam != null && (cam.transform.position - _body.transform.position).sqrMagnitude > FaceDistance * FaceDistance) return;

            // Blink: a quick 0 → 100 → 0 every few seconds.
            float blink = 0f;
            if (_blinkStart < 0f && now >= _nextBlinkAt) _blinkStart = now;
            if (_blinkStart >= 0f)
            {
                float t = (now - _blinkStart) / 0.14f;
                if (t >= 1f) { _blinkStart = -1f; _nextBlinkAt = now + Random.Range(2f, 6f); }
                else blink = Mathf.Sin(t * Mathf.PI) * 100f;
            }

            // Mouth flaps while they're talking.
            if (Talking && now >= _mouthFlipAt) { _mouthOpen = !_mouthOpen; _mouthFlipAt = now + Random.Range(0.08f, 0.18f); }
            if (!Talking) _mouthOpen = false;

            Set(_blink, blink);
            Set(_sleepy, Mathf.Clamp01(Drunk) * 80f);
            Set(_smile, Mathf.Clamp01((Mood - 0.55f) * 3f) * 100f);
            Set(_frown, Mathf.Clamp01((0.42f - Mood) * 3f) * 100f);
            Set(_open, _mouthOpen ? 60f : 0f);
        }

        private const float FaceDistance = 14f;
        private readonly float[] _faceWeights = { -1f, -1f, -1f, -1f, -1f, -1f, -1f, -1f };

        private void Set(int index, float weight)
        {
            if (index < 0) return;
            // Only touch the mesh when the weight actually moves (each write re-skins the blend shapes).
            int slot = index < _faceWeights.Length ? index : -1;
            if (slot >= 0)
            {
                if (Mathf.Abs(_faceWeights[slot] - weight) < 0.5f) return;
                _faceWeights[slot] = weight;
            }
            _body.SetBlendShapeWeight(index, weight);
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform child in root)
            {
                var found = FindDeep(child, name);
                if (found != null) return found;
            }
            return null;
        }
    }

    /// <summary>Which first names are women's (customers' and staff names), for picking the model.</summary>
    public static class NpcNames
    {
        private static readonly HashSet<string> Female = new()
        {
            "Sue", "Maureen", "Jan", "Lynn", "Brenda", "Pam", "Carol", "Denise", "Shirley", "Aisha", "Niamh", "Chloe",
            "Priya", "Megan", "Sophie", "Jess", "Holly", "Fatima", "Grace", "Ellie", "Hannah", "Zara", "Amy",
            "Sharon", "Tracy", "Bev", "Shaz", "Jo", "Kerry", "Mandy", "Leanne", "Stacey", "Gemma", "Paula",
            "Karen", "Julie", "Debbie", "Lisa", "Sarah", "Emma", "Laura", "Rachel", "Nicola", "Kelly", "Lauren", "Jade",
        };

        /// <summary>True if the first word of the name is a woman's name.</summary>
        public static bool IsFemale(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            int space = name.IndexOf(' ');
            return Female.Contains(space > 0 ? name.Substring(0, space) : name);
        }

        /// <summary>A stable hash (the same on every machine, unlike string.GetHashCode).</summary>
        public static int StableHash(string s)
        {
            unchecked
            {
                int h = (int)2166136261;
                foreach (char c in s ?? "") h = (h ^ c) * 16777619;
                return h;
            }
        }
    }
}
