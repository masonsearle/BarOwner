using System.Collections.Generic;
using BarOwner.Interaction;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Kitchen
{
    public enum FoodKind : byte
    {
        Box = 0,    // a cash-and-carry box of portions: carry it to the fridge
        Raw = 1,    // one portion out of the fridge: put it on the right station
        Plated = 2, // cooked: take it to whoever ordered it
        Burnt = 3,  // cooked too long: nobody wants this (bin it at the pass)
    }

    /// <summary>
    /// Anything food you can carry: a delivery box, a raw portion, a plated meal or a burnt one. Like glasses
    /// and kegs, handing it to something (fridge, station, customer) despawns it and the receiver keeps the data.
    /// </summary>
    [RequireComponent(typeof(Grabbable))]
    public class FoodItem : NetworkBehaviour, IHeldDescription
    {
        public static readonly List<FoodItem> All = new();

        [SerializeField] private GameObject boxVisual;
        [SerializeField] private Renderer boxLabel;
        [SerializeField] private GameObject rawVisual;
        [SerializeField] private Renderer rawFood;
        [SerializeField] private GameObject plateVisual;
        [SerializeField] private Renderer plateFood;
        [SerializeField, Tooltip("The modelled dishes on the plate (when the art is in).")] private DishVisual plateDish;
        [SerializeField] private float boxMass = 6f;
        [SerializeField] private float plateMass = 0.8f;

        private readonly NetworkVariable<FoodKind> _kind = new(FoodKind.Raw);
        private readonly NetworkVariable<DishType> _dish = new(DishType.None);
        private readonly NetworkVariable<byte> _count = new(1);

        private Grabbable _grabbable;
        private MaterialPropertyBlock _props;

        public FoodKind Kind => _kind.Value;
        public DishType Dish => _dish.Value;
        public int Count => _count.Value;
        public Grabbable Grabbable => _grabbable;
        public bool IsPlated => _kind.Value == FoodKind.Plated;

        private void Awake()
        {
            _grabbable = GetComponent<Grabbable>();
            _props = new MaterialPropertyBlock();
        }

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            _kind.OnValueChanged += (_, _) => Refresh();
            _dish.OnValueChanged += (_, _) => Refresh();
            Refresh();
        }

        public override void OnNetworkDespawn() => All.Remove(this);

        public void ServerSet(FoodKind kind, DishType dish, int count = 1)
        {
            if (!IsServer) return;
            _kind.Value = kind;
            _dish.Value = dish;
            _count.Value = (byte)Mathf.Clamp(count, 1, 255);
        }

        public string Describe() => _kind.Value switch
        {
            FoodKind.Box => Loc.F("Box of {0} {1} (frozen)", _count.Value, Dishes.Name(_dish.Value).ToLowerInvariant()),
            FoodKind.Raw => $"Raw {Dishes.Name(_dish.Value).ToLowerInvariant()}",
            FoodKind.Burnt => $"Burnt {Dishes.Name(_dish.Value).ToLowerInvariant()}",
            _ => $"{Dishes.Name(_dish.Value)} (plated)",
        };

        private void Refresh()
        {
            var kind = _kind.Value;
            if (boxVisual != null) boxVisual.SetActive(kind == FoodKind.Box);
            if (rawVisual != null) rawVisual.SetActive(kind == FoodKind.Raw);
            if (plateVisual != null) plateVisual.SetActive(kind == FoodKind.Plated || kind == FoodKind.Burnt);
            Paint(boxLabel, Dishes.Colour(_dish.Value));
            Paint(rawFood, Dishes.RawColour(_dish.Value));
            Color plated = kind == FoodKind.Burnt ? Dishes.Burnt : Dishes.Colour(_dish.Value);
            if (plateDish != null) plateDish.Show(_dish.Value, plated);
            else Paint(plateFood, plated);
            if (_grabbable != null && _grabbable.Body != null) _grabbable.Body.mass = kind == FoodKind.Box ? boxMass : plateMass;
        }

        // (Art meshes: only the food / label slot is tinted, not the steel tray or cardboard.)
        private void Paint(Renderer r, Color c) => Characters.ArtTint.Tint(r, c, "Food");
    }
}
