using System.Collections.Generic;
using BarOwner.Interaction;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Bar
{
    /// <summary>
    /// A pint glass that can hold one drink. Contents are server-authoritative (taps fill it on the
    /// server); every client just renders the liquid level. Lives on the PintGlass prefab together
    /// with Grabbable.
    /// </summary>
    [RequireComponent(typeof(Grabbable))]
    public class PintGlass : NetworkBehaviour, IHeldDescription
    {
        /// <summary>Every spawned glass, for cheap server-side lookups (taps, customers, glass limit).</summary>
        public static readonly List<PintGlass> All = new();

        [SerializeField] private Transform liquid;
        [SerializeField] private Transform head;
        [SerializeField] private float emptyMass = 0.35f;
        [SerializeField] private float fullDrinkMass = 0.57f;
        [SerializeField, Tooltip("The glass itself (tinted when dirty).")] private Renderer glassRenderer;
        [SerializeField, Tooltip("Prop_HighballGlass, shown instead of the pint glass once spirits/mixer/garnish go in.")] private GameObject highball;
        [SerializeField, Tooltip("Hits harder than this (m/s) smash the glass.")] private float smashSpeed = 6.5f;

        private readonly NetworkVariable<float> _fill = new(0f);
        private readonly NetworkVariable<DrinkType> _drink = new(DrinkType.None);
        private readonly NetworkVariable<bool> _dirty = new(false);
        private readonly NetworkVariable<ushort> _mix = new(0); // spirits/mixer/garnish in it (MixSpec), 0 = none
        private bool _smashed;
        private bool _onTray;

        private Grabbable _grabbable;
        private Renderer _liquidRenderer;
        private MaterialPropertyBlock _props;

        /// <summary>0 = empty, 1 = brim full.</summary>
        public float Fill => _fill.Value;
        public DrinkType Drink => _drink.Value;
        public bool IsEmpty => _fill.Value < 0.01f;
        /// <summary>Been drunk out of: needs washing before anyone will drink from it.</summary>
        public bool IsDirty => _dirty.Value;
        public Grabbable Grabbable => _grabbable;
        /// <summary>What's been put in from the spirits back bar.</summary>
        public MixSpec Mix => MixSpec.Unpack(_mix.Value);
        /// <summary>Beer (or cider) in it, not a mixed drink.</summary>
        public bool HasBeer => !IsEmpty && _mix.Value == 0 && _drink.Value != DrinkType.Slops;

        private void Awake()
        {
            _grabbable = GetComponent<Grabbable>();
            if (liquid != null) _liquidRenderer = liquid.GetComponent<Renderer>();
            _props = new MaterialPropertyBlock();
        }

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            _fill.OnValueChanged += OnFillChanged;
            _drink.OnValueChanged += OnDrinkChanged;
            _dirty.OnValueChanged += OnDirtyChanged;
            _mix.OnValueChanged += OnMixChanged;
            Refresh();
            RefreshDirt();
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            _fill.OnValueChanged -= OnFillChanged;
            _drink.OnValueChanged -= OnDrinkChanged;
            _dirty.OnValueChanged -= OnDirtyChanged;
            _mix.OnValueChanged -= OnMixChanged;
        }

        private void OnMixChanged(ushort previous, ushort current) => Refresh();

        // ---------------------------------------------------------------- mixed drinks (GDD M27 phase 3)

        /// <summary>SERVER: a 25 ml shot from an optic. A different spirit, or a shot in a beer, makes slops.</summary>
        public void ServerAddShot(SpiritKind kind)
        {
            if (!IsServer) return;
            var m = Mix;
            if (HasBeer || m.Spirit != SpiritKind.None && m.Spirit != kind) _drink.Value = DrinkType.Slops;
            m.Spirit = kind;
            m.Shots = (byte)Mathf.Min(3, m.Shots + 1);
            _mix.Value = m.Pack();
            _fill.Value = Mathf.Min(1f, _fill.Value + Spirits.ShotFill);
            ResolveMix();
        }

        /// <summary>SERVER: topped up from the mixer gun. A second, different mixer makes slops.</summary>
        public void ServerAddMixer(MixerKind mixer)
        {
            if (!IsServer) return;
            var m = Mix;
            if (HasBeer || m.Mixer != MixerKind.None && m.Mixer != mixer) _drink.Value = DrinkType.Slops;
            m.Mixer = mixer;
            _mix.Value = m.Pack();
            _fill.Value = Mathf.Max(_fill.Value, Spirits.MixerFill);
            ResolveMix();
        }

        /// <summary>SERVER: ice or a garnish. Returns a reason if it can't go in.</summary>
        public string ServerAddGarnish(Garnish g)
        {
            if (!IsServer) return null;
            if (HasBeer) return Loc.T("Not in a pint!");
            var m = Mix;
            if ((m.Garnish & g) != 0) return Loc.F("It's already got {0} in.", Spirits.Name(g).ToLowerInvariant());
            m.Garnish |= g;
            _mix.Value = m.Pack();
            ResolveMix();
            return null;
        }

        // Which of the pub's mixed drinks this now is (or just "a mixed drink"); slops stay slops.
        private void ResolveMix()
        {
            if (_drink.Value == DrinkType.Slops) return;
            var m = Mix;
            _drink.Value = m.Spirit == SpiritKind.None && m.Mixer == MixerKind.None ? DrinkType.None : Drinks.MatchMix(m);
        }

        /// <summary>SERVER: mark as used (a customer's empty) or clean.</summary>
        public void ServerSetDirty(bool dirty)
        {
            if (IsServer) _dirty.Value = dirty;
        }

        // Put a glass down near a tap's drip tray and it clicks into place under the spout, upright,
        // just like the staff do it. (Whoever simulates the glass does the snapping.)
        private void FixedUpdate()
        {
            if (!IsSpawned || !IsOwner || _grabbable == null) return;
            if (_grabbable.IsHeld) { _onTray = false; return; }
            var body = _grabbable.Body;
            if (_onTray || body == null || body.isKinematic || body.linearVelocity.sqrMagnitude > 2.5f) return;

            foreach (var tap in BeerTap.All)
            {
                if (tap == null) continue;
                Vector3 p = tap.TrayPoint;
                Vector3 d = body.position - p;
                if (new Vector2(d.x, d.z).magnitude > 0.22f || Mathf.Abs(d.y) > 0.35f) continue;
                var upright = Quaternion.Euler(0f, body.rotation.eulerAngles.y, 0f);
                body.position = p;
                body.rotation = upright;
                transform.SetPositionAndRotation(p, upright);
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                _onTray = true;
                return;
            }
        }

        // Smash! Whoever simulates the glass (its owner) notices the hit and tells the server.
        private void OnCollisionEnter(Collision collision)
        {
            if (!IsSpawned || !IsOwner || _smashed || _grabbable.IsHeld) return;
            if (collision.relativeVelocity.magnitude < smashSpeed) return;
            _smashed = true;
            SmashRpc();
        }

        [Rpc(SendTo.Server)]
        private void SmashRpc()
        {
            if (!IsSpawned) return;
            GlassSink.Instance?.ServerLoseGlass();
            Day.DayClock.Instance?.ServerAnnounce(Loc.T("*SMASH*  That's a glass gone."), 1.5f);
            SmashFxRpc(transform.position);
            NetworkObject.Despawn();
        }

        [Rpc(SendTo.Everyone)]
        private void SmashFxRpc(Vector3 at) => Audio.Sfx.At(Audio.Sfx.GlassSmash, at, 1f, 0.06f, 30f);

        /// <summary>SERVER: pour some drink in. Returns how much spilled over the top.</summary>
        public float ServerAddDrink(DrinkType type, float amount)
        {
            if (!IsServer || amount <= 0f) return 0f;

            // Ice in an empty glass just gets tipped; beer in a mixed drink is slops.
            if (_mix.Value != 0) { if (IsEmpty) _mix.Value = 0; else _drink.Value = DrinkType.Slops; }
            if (IsEmpty) _drink.Value = type;
            else if (_drink.Value != type) _drink.Value = DrinkType.Slops;

            float newFill = _fill.Value + amount;
            float overflow = Mathf.Max(0f, newFill - 1f);
            _fill.Value = Mathf.Min(1f, newFill);
            return overflow;
        }

        /// <summary>SERVER: tip it all out.</summary>
        public void ServerEmpty()
        {
            if (!IsServer) return;
            _fill.Value = 0f;
            _drink.Value = DrinkType.None;
            _mix.Value = 0;
        }

        public string Describe()
        {
            if (IsEmpty) return _dirty.Value ? Loc.T("Dirty glass (wash it)") : Loc.T("Clean pint glass");
            if (_drink.Value == DrinkType.Slops) return Loc.T("A glass of slops");
            if (_mix.Value != 0)
                return _drink.Value == DrinkType.Mixed || _drink.Value == DrinkType.None
                    ? Loc.F("Glass: {0}", Spirits.Describe(Mix)) : Loc.F("{0} ({1})", Drinks.Name(_drink.Value), Spirits.Describe(Mix));
            int percent = Mathf.RoundToInt(_fill.Value * 100f);
            return percent >= 97 ? Loc.F("Pint of {0}", Drinks.Name(_drink.Value)) : Loc.F("Pint of {0} ({1}% full)", Drinks.Name(_drink.Value), percent);
        }

        private void OnFillChanged(float previous, float current) => Refresh();
        private void OnDrinkChanged(DrinkType previous, DrinkType current) => Refresh();
        private void OnDirtyChanged(bool previous, bool current) => RefreshDirt();

        private void RefreshDirt()
        {
            if (glassRenderer == null) return;
            glassRenderer.GetPropertyBlock(_props);
            if (_dirty.Value) _props.SetColor("_BaseColor", new Color(0.75f, 0.68f, 0.5f, 0.55f));
            else _props.Clear();
            glassRenderer.SetPropertyBlock(_props);
        }

        private void Refresh()
        {
            float fill = _fill.Value;
            DrinkType drink = _drink.Value;

            if (_grabbable != null && _grabbable.Body != null)
                _grabbable.Body.mass = emptyMass + fullDrinkMass * fill;

            // Glass mesh is a unit cylinder: local Y runs -1 (bottom) to +1 (rim).
            bool mixed = _mix.Value != 0;
            bool tall = mixed && highball != null && drink != DrinkType.Slops;
            if (highball != null && highball.activeSelf != tall) highball.SetActive(tall);
            if (glassRenderer != null) glassRenderer.enabled = !tall;
            float headFraction = fill > 0.05f && !mixed ? Drinks.HeadAmount(drink) : 0f;
            float liquidHeight = 2f * Mathf.Max(0f, fill - headFraction) * 0.96f;
            float headHeight = 2f * headFraction * 0.96f;

            if (liquid != null)
            {
                bool show = fill > 0.005f;
                liquid.gameObject.SetActive(show);
                if (show)
                {
                    // The highball is narrower with a thick base (inside radius 0.031 of the pint's 0.0425; base 0.02).
                    float width = tall ? 0.72f : 0.86f, bottom = tall ? -0.72f : -0.98f, h = tall ? liquidHeight * 0.84f : liquidHeight;
                    liquid.localScale = new Vector3(width, Mathf.Max(0.001f, h * 0.5f), width);
                    liquid.localPosition = new Vector3(0f, bottom + h * 0.5f, 0f);
                    if (_liquidRenderer != null)
                    {
                        _liquidRenderer.GetPropertyBlock(_props);
                        _props.SetColor("_BaseColor", mixed && drink != DrinkType.Slops ? Spirits.Colour(Mix) : Drinks.LiquidColour(drink));
                        _liquidRenderer.SetPropertyBlock(_props);
                    }
                }
            }

            if (head != null)
            {
                bool show = headHeight > 0.001f;
                head.gameObject.SetActive(show);
                if (show)
                {
                    head.localScale = new Vector3(0.87f, headHeight * 0.5f, 0.87f);
                    head.localPosition = new Vector3(0f, -0.98f + liquidHeight + headHeight * 0.5f, 0f);
                }
            }
        }
    }
}
