using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Kitchen
{
    /// <summary>What's on the menu. Byte-sized so it's cheap to sync.</summary>
    public enum DishType : byte
    {
        None = 0,
        Chips = 1,
        FishAndChips = 2,
        Burger = 3,
        PieAndMash = 4,
    }

    /// <summary>Which bit of kit cooks it.</summary>
    public enum StationKind : byte { Fryer = 0, Grill = 1, Oven = 2 }

    /// <summary>The menu: names, which station, cooking time, prices and the cash-and-carry box each comes in.</summary>
    public static class Dishes
    {
        public static readonly DishType[] All = { DishType.Chips, DishType.FishAndChips, DishType.Burger, DishType.PieAndMash };
        public const int Count = 5; // index by (int)DishType

        /// <summary>Past this much of its cooking time again, it's burnt (1.5 = half its cooking time over).</summary>
        public const float BurnAt = 1.5f;

        public static string Name(DishType d) => d switch
        {
            DishType.Chips => Loc.T("Chips"),
            DishType.FishAndChips => Loc.T("Fish & chips"),
            DishType.Burger => Loc.T("Burger"),
            DishType.PieAndMash => Loc.T("Pie & mash"),
            _ => Loc.T("Nothing"),
        };

        public static StationKind Station(DishType d) => d switch
        {
            DishType.Burger => StationKind.Grill,
            DishType.PieAndMash => StationKind.Oven,
            _ => StationKind.Fryer,
        };

        public static string StationName(StationKind k) => k switch
        {
            StationKind.Grill => Loc.T("Grill"),
            StationKind.Oven => Loc.T("Oven"),
            _ => Loc.T("Fryer"),
        };

        /// <summary>Real seconds to cook.</summary>
        public static float CookSeconds(DishType d) => d switch
        {
            DishType.Chips => 22f,
            DishType.FishAndChips => 38f,
            DishType.Burger => 32f,
            DishType.PieAndMash => 45f,
            _ => 30f,
        };

        /// <summary>The going rate in pence (what customers compare your price to).</summary>
        public static int StandardPrice(DishType d) => d switch
        {
            DishType.Chips => 350,
            DishType.FishAndChips => 1150,
            DishType.Burger => 1050,
            DishType.PieAndMash => 950,
            _ => 0,
        };

        /// <summary>Portions in a box from the cash and carry.</summary>
        public static int BoxSize(DishType d) => d == DishType.Chips ? 15 : 8;

        /// <summary>What a box costs (roughly a third of what its portions sell for).</summary>
        public static int BoxPrice(DishType d) => d switch
        {
            DishType.Chips => 1500,
            DishType.FishAndChips => 3200,
            DishType.Burger => 2800,
            DishType.PieAndMash => 2600,
            _ => 0,
        };

        /// <summary>The food on the plate (and on the box label).</summary>
        public static Color Colour(DishType d) => d switch
        {
            DishType.Chips => new Color(0.98f, 0.82f, 0.35f),
            DishType.FishAndChips => new Color(0.9f, 0.62f, 0.25f),
            DishType.Burger => new Color(0.55f, 0.3f, 0.15f),
            DishType.PieAndMash => new Color(0.75f, 0.5f, 0.25f),
            _ => Color.grey,
        };

        public static Color RawColour(DishType d) => d switch
        {
            DishType.Chips => new Color(0.95f, 0.92f, 0.75f),
            DishType.FishAndChips => new Color(0.92f, 0.88f, 0.82f),
            DishType.Burger => new Color(0.85f, 0.35f, 0.35f),
            DishType.PieAndMash => new Color(0.9f, 0.8f, 0.6f),
            _ => Color.grey,
        };

        public static readonly Color Burnt = new(0.1f, 0.08f, 0.06f);
    }
}
