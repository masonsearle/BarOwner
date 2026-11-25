using System.Collections.Generic;
using BarOwner.Building;
using BarOwner.Interaction;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Decor
{
    public enum DecorType : byte
    {
        Plant = 0,
        FloorLamp = 1,
        Rug = 2,
        Jukebox = 3,
        Television = 4,
        MicStand = 5,
        Amplifier = 6,
        FruitMachine = 7,
    }

    /// <summary>Furniture catalogue: price, how much it lifts the room, and what it unlocks.</summary>
    public static class DecorCatalog
    {
        public static readonly DecorType[] All =
        {
            DecorType.Plant, DecorType.FloorLamp, DecorType.Rug, DecorType.Jukebox,
            DecorType.Television, DecorType.MicStand, DecorType.Amplifier, DecorType.FruitMachine,
        };

        public static string Name(DecorType type) => type switch
        {
            DecorType.Plant => Loc.T("Potted plant"),
            DecorType.FloorLamp => Loc.T("Floor lamp"),
            DecorType.Rug => Loc.T("Rug"),
            DecorType.Jukebox => Loc.T("Jukebox"),
            DecorType.Television => Loc.T("Big telly"),
            DecorType.MicStand => Loc.T("Karaoke mic"),
            DecorType.Amplifier => Loc.T("Band amp"),
            DecorType.FruitMachine => Loc.T("Fruit machine"),
            _ => Loc.T("Thing"),
        };

        public static int PricePence(DecorType type) => type switch
        {
            DecorType.Plant => 3000,
            DecorType.FloorLamp => 4500,
            DecorType.Rug => 3500,
            DecorType.Jukebox => 12000,
            DecorType.Television => 15000,
            DecorType.MicStand => 6000,
            DecorType.Amplifier => 8000,
            DecorType.FruitMachine => 25000,
            _ => 0,
        };

        /// <summary>Ambience points while it's in the bar room (the first of each kind counts fully, extras half).</summary>
        public static float Ambience(DecorType type) => type switch
        {
            DecorType.Plant => 2f,
            DecorType.FloorLamp => 3f,
            DecorType.Rug => 2f,
            DecorType.Jukebox => 4f,
            DecorType.Television => 1f,
            DecorType.MicStand => 1f,
            DecorType.Amplifier => 1f,
            DecorType.FruitMachine => 1f,
            _ => 0f,
        };

        public static string Unlocks(DecorType type) => type switch
        {
            DecorType.Television => Loc.T("needed for Sports Night"),
            DecorType.MicStand => Loc.T("needed for Karaoke"),
            DecorType.Amplifier => Loc.T("needed for Live Music"),
            DecorType.FruitMachine => Loc.T("customers play it: the takings are yours"),
            _ => null,
        };
    }

    /// <summary>
    /// A piece of furniture/decor, placed and moved in build mode (it's still a <see cref="Grabbable"/> physics
    /// object underneath, but players can't pick it up by hand). Anything standing in a customer area counts
    /// towards the pub's ambience.
    /// </summary>
    [RequireComponent(typeof(Grabbable))]
    public class DecorItem : NetworkBehaviour
    {
        public static readonly List<DecorItem> All = new();

        [SerializeField] private DecorType type;

        public DecorType Type => type;

        // Decor is moved in build mode now, not carried about by hand.
        private void Awake()
        {
            if (TryGetComponent(out Grabbable grabbable)) grabbable.PlayersCanCarry = false;
        }

        public override void OnNetworkSpawn() => All.Add(this);
        public override void OnNetworkDespawn() => All.Remove(this);

        /// <summary>In an open customer area (not behind the bar, the back rooms or the street).</summary>
        public bool IsInPublicArea => PubZones.IsPublic(transform.position);
    }
}
