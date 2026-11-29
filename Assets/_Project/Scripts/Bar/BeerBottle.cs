using BarOwner.Interaction;
using BarOwner.Localization;
using Unity.Netcode;
using UnityEngine;

namespace BarOwner.Bar
{
    /// <summary>
    /// A bottle taken out of a bar fridge (GDD M27 phase 2). Carry it to whoever ordered it and press E on them.
    /// Spawned by the server (BarFridge) straight into the taker's hand; serving despawns it. Not a glass: it
    /// never counts as glass stock, and customers don't leave an empty glass after a bottle.
    /// </summary>
    [RequireComponent(typeof(Grabbable))]
    public class BeerBottle : NetworkBehaviour, IHeldDescription
    {
        [SerializeField, Tooltip("The renderer with the label material (tinted by drink style). Optional.")] private Renderer labelRenderer;

        private readonly NetworkVariable<DrinkType> _drink = new(DrinkType.None);
        private Grabbable _grabbable;

        public DrinkType Drink => _drink.Value;
        public Grabbable Grabbable => _grabbable;

        private void Awake() => _grabbable = GetComponent<Grabbable>();

        public override void OnNetworkSpawn()
        {
            _drink.OnValueChanged += OnDrinkChanged;
            Tint();
        }

        public override void OnNetworkDespawn() => _drink.OnValueChanged -= OnDrinkChanged;

        /// <summary>SERVER: what's in it (set straight after spawning).</summary>
        public void ServerSetDrink(DrinkType drink)
        {
            if (IsServer) _drink.Value = drink;
        }

        public string Describe() => Loc.F("Bottle of {0}", Drinks.Name(_drink.Value));

        private void OnDrinkChanged(DrinkType _, DrinkType __) => Tint();

        private void Tint()
        {
            if (labelRenderer == null) return;
            var mats = labelRenderer.sharedMaterials;
            var block = new MaterialPropertyBlock();
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null || !mats[i].name.Contains("Label")) continue;
                labelRenderer.GetPropertyBlock(block, i);
                block.SetColor("_BaseColor", Drinks.BandColour(_drink.Value));
                labelRenderer.SetPropertyBlock(block, i);
            }
        }
    }
}
