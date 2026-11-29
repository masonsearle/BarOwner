using BarOwner.Interaction;
using BarOwner.Localization;
using Unity.Netcode;
using UnityEngine;

namespace BarOwner.Bar
{
    /// <summary>
    /// A crate of bottles (GDD M27 phase 2). Ordered on the laptop, dropped out front by the brewery like a keg;
    /// carry it to a bar fridge and press E to stock it (the crate goes, its bottles join the pub's stock).
    /// </summary>
    [RequireComponent(typeof(Grabbable))]
    public class BottleCrate : NetworkBehaviour, IHeldDescription
    {
        private readonly NetworkVariable<DrinkType> _drink = new(DrinkType.None);
        private readonly NetworkVariable<byte> _bottles = new((byte)Drinks.CrateSize);
        private Grabbable _grabbable;

        public DrinkType Drink => _drink.Value;
        public int Bottles => _bottles.Value;
        public Grabbable Grabbable => _grabbable;

        private void Awake() => _grabbable = GetComponent<Grabbable>();

        public void ServerSetContents(DrinkType drink, int bottles)
        {
            if (!IsServer) return;
            _drink.Value = drink;
            _bottles.Value = (byte)Mathf.Clamp(bottles, 0, 255);
        }

        public string Describe() => Loc.F("Crate of {0} ({1} bottles)", Drinks.Name(_drink.Value), _bottles.Value);
    }
}
