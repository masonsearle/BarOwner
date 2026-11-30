using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Building
{
    /// <summary>Furniture you can buy and place in build mode.</summary>
    public enum FurnitureType : byte
    {
        Table = 0,
        Chair = 1,
        Stool = 2,
        HighTable = 3,
        Sofa = 4,
        Bench = 5,
        CoffeeTable = 6,
        Wall = 7,
        Doorway = 8,
        HalfWall = 9,
        BarCounter = 10,
        BackBar = 11,
        TapLager = 12,
        TapBitter = 13,
        TapCider = 14,
        Till = 15,
        GlassRack = 16,
        GlassSink = 17,
        ToiletCubicle = 18,
        HandBasin = 19,
        OfficeDesk = 20,
        PoolTable = 21,
        PicnicTable = 22,
        Dartboard = 23,
        Window = 24,
        StaffBoard = 25,
        OrderBoard = 26,
        EventsBoard = 27,
        CatalogueBoard = 28,
        UpgradesBoard = 29,
        PriceBoard = 30,
        Glasswasher = 31,
        KitchenFridge = 32,
        Fryer = 33,
        Grill = 34,
        Oven = 35,
        KitchenPass = 36,
        MenuBoard = 37,
        FoodHatch = 38,   // a serving hatch cut into the kitchen wall: the chef puts plates on it, waiters take them
        // Art pass 4: proper old-pub decor (hung on walls / against a wall) and etched windows.
        Fireplace = 39,
        FrameSmall = 40,
        FrameWide = 41,
        BreweryMirror = 42,
        HorseBrasses = 43,
        Radiator = 44,
        CoatHooks = 45,
        Hops = 46,
        WindowSaloon = 47,
        WindowLounge = 48,
        BackBarPlain = 49, // a back bar with no bottle shelf (low: doesn't block the view)
        BarFridge = 50,    // glass-door bottle fridge, a back-bar unit
        SpiritsBar = 51,   // back bar with spirit optics, a mixer gun and the garnish tray (mixed drinks)
        Staircase = 52,    // ground floor to the first floor (needs the First floor upgrade, GDD M28)
        StaircaseLeft = 53,  // the same, turning left at a half landing ([T] in build mode cycles the shapes)
        StaircaseRight = 54, // ... turning right
        RoofChimney = 55,  // roof dressing for the deck (art pass 10)
        RoofHatch = 56,
        RoofVent = 57,
    }

    /// <summary>Where something may go.</summary>
    public enum PlacementKind : byte
    {
        Furniture = 0,  // customer areas only
        Structure = 1,  // walls: indoors, not behind the bar
        BarPiece = 2,   // bar counters / back bars: anywhere indoors
        Fixture = 3,    // taps, till, rack, sink: on top of a bar piece
        Facility = 4,   // toilets, basins, office desk: anywhere indoors except behind the bar
        WallMount = 5,  // noticeboards, price board, dartboard: hung on a wall inside
        Roof = 6,       // chimneys, hatches, vents: on a roof (build mode's Roof view)
    }

    /// <summary>How a wall piece is finished (build mode's Floors &amp; walls tab).</summary>
    public enum WallFinish : byte
    {
        Wallpaper = 0,   // the green pub wallpaper it comes in
        Cream = 1,
        RedPaper = 2,
        Panelling = 3,
        Brick = 4,
        Tiles = 5,
    }

    public static class WallFinishes
    {
        public static readonly WallFinish[] All =
            { WallFinish.Wallpaper, WallFinish.Cream, WallFinish.RedPaper, WallFinish.Panelling, WallFinish.Brick, WallFinish.Tiles };

        public static string Name(WallFinish f) => f switch
        {
            WallFinish.Cream => Loc.T("Cream paint"),
            WallFinish.RedPaper => Loc.T("Red flock wallpaper"),
            WallFinish.Panelling => Loc.T("Wood panelling"),
            WallFinish.Brick => Loc.T("Bare brick"),
            WallFinish.Tiles => Loc.T("White tiles"),
            _ => Loc.T("Pub wallpaper"),
        };

        public const int PricePerPiece = 1000; // per 1 m wall piece
    }

    public static class FurnitureCatalog
    {
        public static readonly FurnitureType[] All =
        {
            FurnitureType.Table, FurnitureType.Chair, FurnitureType.Stool, FurnitureType.HighTable,
            FurnitureType.Sofa, FurnitureType.Bench, FurnitureType.CoffeeTable, FurnitureType.PicnicTable, FurnitureType.PoolTable, FurnitureType.Dartboard,
            FurnitureType.Wall, FurnitureType.Doorway, FurnitureType.Window, FurnitureType.HalfWall,
            FurnitureType.BarCounter, FurnitureType.BackBar, FurnitureType.BackBarPlain, FurnitureType.BarFridge, FurnitureType.SpiritsBar, FurnitureType.TapLager, FurnitureType.TapBitter,
            FurnitureType.TapCider, FurnitureType.Till, FurnitureType.GlassRack, FurnitureType.GlassSink, FurnitureType.Glasswasher,
            FurnitureType.ToiletCubicle, FurnitureType.HandBasin, FurnitureType.OfficeDesk, FurnitureType.Staircase,
            // (Display boards: the laptop runs the pub. The old catalogue and upgrades boards aren't sold any more.)
            FurnitureType.StaffBoard, FurnitureType.OrderBoard, FurnitureType.EventsBoard, FurnitureType.PriceBoard,
            FurnitureType.KitchenFridge, FurnitureType.Fryer, FurnitureType.Grill, FurnitureType.Oven, FurnitureType.KitchenPass, FurnitureType.MenuBoard,
            FurnitureType.FoodHatch,
            FurnitureType.WindowSaloon, FurnitureType.WindowLounge,
            FurnitureType.Fireplace, FurnitureType.FrameSmall, FurnitureType.FrameWide, FurnitureType.BreweryMirror,
            FurnitureType.HorseBrasses, FurnitureType.Radiator, FurnitureType.CoatHooks, FurnitureType.Hops,
            FurnitureType.RoofChimney, FurnitureType.RoofHatch, FurnitureType.RoofVent,
        };

        /// <summary>Decor that's furniture (hung on or stood against a wall): listed in the Decor tab and adds ambience.</summary>
        public static bool IsWallDecor(FurnitureType type) => type >= FurnitureType.Fireplace && type <= FurnitureType.Hops;

        /// <summary>Plain or etched: all windows cut into a wall piece the same way.</summary>
        public static bool IsWindow(FurnitureType type) => type == FurnitureType.Window || type == FurnitureType.WindowSaloon || type == FurnitureType.WindowLounge;

        /// <summary>How much a piece of wall decor lifts the room (like the decor catalogue's ambience).</summary>
        public static float Ambience(FurnitureType type) => type switch
        {
            FurnitureType.Fireplace => 6f,
            FurnitureType.BreweryMirror => 2.5f,
            FurnitureType.Hops => 2f,
            FurnitureType.FrameWide => 2f,
            FurnitureType.FrameSmall => 1.5f,
            FurnitureType.HorseBrasses => 1.5f,
            FurnitureType.CoatHooks => 1f,
            FurnitureType.Radiator => 0.5f,
            FurnitureType.WindowSaloon or FurnitureType.WindowLounge => 1f,
            _ => 0f,
        };

        /// <summary>Kitchen kit (M15).</summary>
        public static bool IsKitchen(FurnitureType type) => (type >= FurnitureType.KitchenFridge && type <= FurnitureType.MenuBoard) || type == FurnitureType.FoodHatch;

        public static PlacementKind Placement(FurnitureType type) => type switch
        {
            FurnitureType.Wall or FurnitureType.Doorway or FurnitureType.Window or FurnitureType.HalfWall or FurnitureType.FoodHatch
                or FurnitureType.WindowSaloon or FurnitureType.WindowLounge => PlacementKind.Structure,
            _ when IsWallDecor(type) => PlacementKind.WallMount,
            FurnitureType.BarCounter or FurnitureType.BackBar or FurnitureType.BackBarPlain or FurnitureType.BarFridge or FurnitureType.SpiritsBar => PlacementKind.BarPiece,
            FurnitureType.TapLager or FurnitureType.TapBitter or FurnitureType.TapCider or FurnitureType.Till
                or FurnitureType.GlassRack or FurnitureType.GlassSink or FurnitureType.Glasswasher => PlacementKind.Fixture,
            FurnitureType.ToiletCubicle or FurnitureType.HandBasin or FurnitureType.OfficeDesk or FurnitureType.Staircase
                or FurnitureType.StaircaseLeft or FurnitureType.StaircaseRight => PlacementKind.Facility,
            FurnitureType.KitchenFridge or FurnitureType.Fryer or FurnitureType.Grill or FurnitureType.Oven or FurnitureType.KitchenPass => PlacementKind.Facility,
            FurnitureType.Dartboard or FurnitureType.MenuBoard => PlacementKind.WallMount,
            FurnitureType.RoofChimney or FurnitureType.RoofHatch or FurnitureType.RoofVent => PlacementKind.Roof,
            _ when IsBoard(type) => PlacementKind.WallMount,
            _ => PlacementKind.Furniture,
        };

        /// <summary>Which build-mode tab it's listed under.</summary>
        public static bool IsBarItem(FurnitureType type) =>
            Placement(type) == PlacementKind.BarPiece || Placement(type) == PlacementKind.Fixture;

        public static Bar.BarFixtureKind FixtureKind(FurnitureType type) => type switch
        {
            FurnitureType.Till => Bar.BarFixtureKind.Till,
            FurnitureType.GlassRack => Bar.BarFixtureKind.GlassRack,
            FurnitureType.GlassSink => Bar.BarFixtureKind.Sink,
            FurnitureType.Glasswasher => Bar.BarFixtureKind.Glasswasher,
            _ => Bar.BarFixtureKind.Tap,
        };

        /// <summary>The noticeboards you run the pub from: you can move them, but always keep one of each.</summary>
        public static bool IsBoard(FurnitureType type) => type >= FurnitureType.StaffBoard && type <= FurnitureType.PriceBoard;

        /// <summary>Doorways and windows are cut into a wall piece (and bricked back up when sold).</summary>
        public static bool CutsIntoWall(FurnitureType type) => type == FurnitureType.Doorway || IsWindow(type) || type == FurnitureType.FoodHatch;

        /// <summary>Counts as a wall for closing in a room (half walls don't).</summary>
        public static bool EnclosesRoom(FurnitureType type) => type == FurnitureType.Wall || CutsIntoWall(type);

        /// <summary>Walls and doorways: placed on grid lines anywhere indoors (not just customer areas).</summary>
        public static bool IsStructure(FurnitureType type) => Placement(type) == PlacementKind.Structure;

        public static string Name(FurnitureType type) => type switch
        {
            FurnitureType.Table => Loc.T("Pub table"),
            FurnitureType.Chair => Loc.T("Chair"),
            FurnitureType.Stool => Loc.T("Bar stool"),
            FurnitureType.HighTable => Loc.T("High table"),
            FurnitureType.Sofa => Loc.T("Sofa"),
            FurnitureType.Bench => Loc.T("Bench"),
            FurnitureType.CoffeeTable => Loc.T("Coffee table"),
            FurnitureType.Wall => Loc.T("Wall (1 m)"),
            FurnitureType.Doorway => Loc.T("Doorway"),
            FurnitureType.HalfWall => Loc.T("Half wall (1 m)"),
            FurnitureType.BarCounter => Loc.T("Bar counter (1 m)"),
            FurnitureType.BackBar => Loc.T("Back bar with bottles (1 m)"),
            FurnitureType.BackBarPlain => Loc.T("Back bar, plain (1 m)"),
            FurnitureType.BarFridge => Loc.T("Bar fridge (1 m)"),
            FurnitureType.SpiritsBar => Loc.T("Spirits back bar (1 m)"),
            // A tap pours whatever's on its cellar line (GDD M27); the three look different.
            FurnitureType.TapLager => Loc.T("Line 1 tap (lager font)"),
            FurnitureType.TapBitter => Loc.T("Line 2 tap (hand pull)"),
            FurnitureType.TapCider => Loc.T("Line 3 tap (cider font)"),
            FurnitureType.Till => Loc.T("Till"),
            FurnitureType.GlassRack => Loc.T("Glass rack"),
            FurnitureType.GlassSink => Loc.T("Glass-washing sink"),
            FurnitureType.ToiletCubicle => Loc.T("Toilet cubicle"),
            FurnitureType.Staircase => Loc.T("Staircase"),
            FurnitureType.RoofChimney => Loc.T("Chimney stack"),
            FurnitureType.RoofHatch => Loc.T("Roof hatch"),
            FurnitureType.RoofVent => Loc.T("Roof vent"),
            FurnitureType.StaircaseLeft => Loc.T("Staircase (turns left)"),
            FurnitureType.StaircaseRight => Loc.T("Staircase (turns right)"),
            FurnitureType.HandBasin => Loc.T("Hand basin + mirror"),
            FurnitureType.OfficeDesk => Loc.T("Office desk"),
            FurnitureType.PoolTable => Loc.T("Pool table"),
            FurnitureType.PicnicTable => Loc.T("Picnic table"),
            FurnitureType.Dartboard => Loc.T("Dartboard"),
            FurnitureType.Window => Loc.T("Window"),
            FurnitureType.Glasswasher => Loc.T("Glasswasher"),
            FurnitureType.StaffBoard => Loc.T("Rota board"),
            FurnitureType.OrderBoard => Loc.T("Deliveries board"),
            FurnitureType.EventsBoard => Loc.T("What's On board"),
            FurnitureType.CatalogueBoard => Loc.T("Furniture catalogue"),
            FurnitureType.UpgradesBoard => Loc.T("Upgrades board"),
            FurnitureType.PriceBoard => Loc.T("Price list"),
            FurnitureType.KitchenFridge => Loc.T("Kitchen fridge"),
            FurnitureType.Fryer => Loc.T("Deep fryer"),
            FurnitureType.Grill => Loc.T("Grill"),
            FurnitureType.Oven => Loc.T("Oven"),
            FurnitureType.KitchenPass => Loc.T("Kitchen pass"),
            FurnitureType.MenuBoard => Loc.T("Menu board"),
            FurnitureType.FoodHatch => Loc.T("Food window"),
            FurnitureType.Fireplace => Loc.T("Fireplace"),
            FurnitureType.FrameSmall => Loc.T("Old photo"),
            FurnitureType.FrameWide => Loc.T("Old photo (wide)"),
            FurnitureType.BreweryMirror => Loc.T("Brewery mirror"),
            FurnitureType.HorseBrasses => Loc.T("Horse brasses"),
            FurnitureType.Radiator => Loc.T("Radiator"),
            FurnitureType.CoatHooks => Loc.T("Coat hooks"),
            FurnitureType.Hops => Loc.T("Hops garland"),
            FurnitureType.WindowSaloon => Loc.T("Etched window (Saloon)"),
            FurnitureType.WindowLounge => Loc.T("Etched window (Lounge)"),
            _ => Loc.T("Furniture"),
        };

        public static int PricePence(FurnitureType type) => type switch
        {
            FurnitureType.Table => 4000,
            FurnitureType.Chair => 1500,
            FurnitureType.Stool => 1200,
            FurnitureType.HighTable => 4500,
            FurnitureType.Sofa => 9000,
            FurnitureType.Bench => 3500,
            FurnitureType.CoffeeTable => 3000,
            FurnitureType.Wall => 2500,
            FurnitureType.Doorway => 1000,
            FurnitureType.HalfWall => 1500,
            FurnitureType.BarCounter => 12000,
            FurnitureType.BackBar => 8000,
            FurnitureType.BackBarPlain => 7000,
            FurnitureType.BarFridge => 35000,
            FurnitureType.SpiritsBar => 60000,
            FurnitureType.TapLager or FurnitureType.TapBitter or FurnitureType.TapCider => 15000,
            FurnitureType.Till => 6000,
            FurnitureType.GlassRack => 4000,
            FurnitureType.GlassSink => 10000,
            FurnitureType.ToiletCubicle => 25000,
            FurnitureType.Staircase or FurnitureType.StaircaseLeft or FurnitureType.StaircaseRight => 90000,
            FurnitureType.RoofChimney => 12000,
            FurnitureType.RoofHatch => 6000,
            FurnitureType.RoofVent => 5000,
            FurnitureType.HandBasin => 8000,
            FurnitureType.OfficeDesk => 12000,
            FurnitureType.PoolTable => 50000,
            FurnitureType.PicnicTable => 9000,
            FurnitureType.Dartboard => 12000,
            FurnitureType.Window => 6000,
            FurnitureType.Glasswasher => 40000,
            FurnitureType.StaffBoard => 4000,
            FurnitureType.OrderBoard => 3000,
            FurnitureType.EventsBoard => 3000,
            FurnitureType.CatalogueBoard => 3000,
            FurnitureType.UpgradesBoard => 3000,
            FurnitureType.PriceBoard => 2000,
            FurnitureType.KitchenFridge => 30000,
            FurnitureType.Fryer => 35000,
            FurnitureType.Grill => 30000,
            FurnitureType.Oven => 40000,
            FurnitureType.KitchenPass => 15000,
            FurnitureType.MenuBoard => 3000,
            FurnitureType.FoodHatch => 12000,
            FurnitureType.Fireplace => 45000,
            FurnitureType.FrameSmall => 2500,
            FurnitureType.FrameWide => 4000,
            FurnitureType.BreweryMirror => 9000,
            FurnitureType.HorseBrasses => 3500,
            FurnitureType.Radiator => 6000,
            FurnitureType.CoatHooks => 2000,
            FurnitureType.Hops => 4500,
            FurnitureType.WindowSaloon or FurnitureType.WindowLounge => 9000,
            _ => 0,
        };

        public static string Hint(FurnitureType type) => type switch
        {
            FurnitureType.Chair => Loc.T("1 seat: face it at a table so they've somewhere for their pint"),
            FurnitureType.Stool => Loc.T("1 seat: great along the bar or a high table"),
            FurnitureType.Sofa => Loc.T("2 seats"),
            FurnitureType.Bench => Loc.T("2 seats"),
            FurnitureType.Wall => Loc.T("drag to build a run; close in an area of your land and it becomes a room (floor, ceiling and light go in)"),
            FurnitureType.Doorway => Loc.T("cut into a wall piece (X on a doorway bricks it back up); still counts as wall for the room"),
            FurnitureType.Window => Loc.T("cut into a wall piece (X bricks it back up); still counts as wall for the room"),
            FurnitureType.HalfWall => Loc.T("a waist-high partition: splits a room but you can see over it"),
            FurnitureType.BarCounter => Loc.T("customers order at the front, staff work behind it; holds a tap or the till"),
            FurnitureType.BackBar => Loc.T("a cabinet behind the bar for the glass rack and sink, with optics and shelves of bottles"),
            FurnitureType.BackBarPlain => Loc.T("the same cabinet without the bottle shelf: low, so it doesn't block the view"),
            FurnitureType.BarFridge => Loc.T("glass-door fridge for bottled drinks (48 bottles): open it (E) and take a bottle out"),
            FurnitureType.SpiritsBar => Loc.T("gin, vodka, rum and whisky optics, a mixer gun and ice & garnish: build G&Ts, rum & cokes and cocktails in a glass"),
            FurnitureType.TapLager or FurnitureType.TapBitter or FurnitureType.TapCider => Loc.T("goes on a bar counter; fed from the cellar line"),
            FurnitureType.Till => Loc.T("goes on a bar counter"),
            FurnitureType.GlassRack or FurnitureType.GlassSink => Loc.T("goes on a bar counter or back bar"),
            FurnitureType.ToiletCubicle => Loc.T("customers queue outside the door; back it against a wall"),
            FurnitureType.RoofChimney or FurnitureType.RoofHatch or FurnitureType.RoofVent => Loc.T("roof dressing for the roof terrace upstairs"),
            FurnitureType.Staircase or FurnitureType.StaircaseLeft or FurnitureType.StaircaseRight =>
                Loc.T("up to the first floor (needs the First floor upgrade): on the ground floor, climbing away from you. [T] changes the shape: straight, turn left, turn right"),
            FurnitureType.HandBasin => Loc.T("where customers wash their hands after the loo; back it against a wall"),
            FurnitureType.OfficeDesk => Loc.T("the laptop lives here once you've bought it"),
            FurnitureType.PoolTable => Loc.T("4 spots round it to stand and watch; the lads love one"),
            FurnitureType.PicnicTable => Loc.T("4 seats: made for a beer garden"),
            FurnitureType.Glasswasher => Loc.T("washes whatever's in the sink, 4 glasses every 12 s, straight onto the rack"),
            FurnitureType.Dartboard => Loc.T("hangs on a wall; keep 2.4 m clear in front for the oche (one per pub)"),
            FurnitureType.StaffBoard => Loc.T("hangs on a wall: the week's rota at a glance (run it on the laptop)"),
            FurnitureType.OrderBoard => Loc.T("hangs on a wall: kegs and glasses at a glance (order on the laptop)"),
            FurnitureType.EventsBoard => Loc.T("hangs on a wall: this week's theme nights for your punters"),
            FurnitureType.PriceBoard => Loc.T("hangs on a wall: your prices up for everyone to see"),
            FurnitureType.CatalogueBoard or FurnitureType.UpgradesBoard => Loc.T("an old board: everything on it is on the laptop or in build mode now"),
            FurnitureType.KitchenFridge => Loc.T("holds the food stock: put delivery boxes in, take portions out for orders (E)"),
            FurnitureType.Fryer => Loc.T("cooks chips and fish & chips"),
            FurnitureType.Grill => Loc.T("cooks burgers"),
            FurnitureType.Oven => Loc.T("cooks pie & mash"),
            FurnitureType.KitchenPass => Loc.T("ticket rail of food orders; plates wait here for the waiter; bin for burnt food"),
            FurnitureType.MenuBoard => Loc.T("hangs on a wall: food prices and ordering boxes from the cash and carry"),
            FurnitureType.FoodHatch => Loc.T("cut into the kitchen wall: the chef puts finished plates here and waiters run them out"),
            FurnitureType.Fireplace => Loc.T("stands against a wall: a real fire, warm light and a crackle (big ambience)"),
            FurnitureType.FrameSmall or FurnitureType.FrameWide or FurnitureType.BreweryMirror or FurnitureType.HorseBrasses
                => Loc.T("hangs on a wall inside: proper old-pub character (ambience)"),
            FurnitureType.Radiator => Loc.T("stands against a wall: keeps the place cosy"),
            FurnitureType.CoatHooks => Loc.T("hangs on a wall inside: somewhere for coats"),
            FurnitureType.Hops => Loc.T("hangs high on a wall (over the bar looks best)"),
            FurnitureType.WindowSaloon or FurnitureType.WindowLounge => Loc.T("cut into a wall piece like a window: frosted, etched glass that glows at night"),
            _ => Loc.T("a surface for drinks"),
        };
    }

    /// <summary>
    /// Anything that can be placed, moved and sold in build mode: furniture (with seats customers
    /// use) and decor. The server moves it; its BoxCollider is its footprint for overlap checks.
    /// </summary>
    public class Placeable : NetworkBehaviour
    {
        public static readonly List<Placeable> All = new();

        /// <summary>Raised whenever seats appear, move or disappear (the customer director re-reads them).</summary>
        public static event Action SeatsChanged;

        [SerializeField] private bool isDecor;
        [SerializeField] private FurnitureType furnitureType;
        [SerializeField, Tooltip("Where customers sit; forward = the way they face.")] private Transform[] seats;
        [SerializeField, Tooltip("Customers and staff path round it (off for doorways).")] private bool blocksNav = true;
        [SerializeField, Tooltip("Solid parts people path round when the footprint itself is walk-in (toilet cubicle partitions).")]
        private BoxCollider[] navBlockers;
        [SerializeField, Tooltip("Renderers that take the wall finish (paint/wallpaper), for walls.")] private Renderer[] finishRenderers;
        [SerializeField, Tooltip("Wall finish materials, indexed by WallFinish.")] private Material[] finishMaterials;
        [SerializeField, Tooltip("Which material slot of each finish renderer is the wallpaper (same order as finishRenderers).")] private int[] finishSlots;

        private readonly NetworkVariable<byte> _finish = new(0);

        public bool IsDecor => isDecor;
        public bool TakesFinish => finishRenderers != null && finishRenderers.Length > 0;
        public WallFinish Finish => (WallFinish)_finish.Value;

        /// <summary>SERVER: paper/paint this wall piece.</summary>
        public void ServerSetFinish(WallFinish finish)
        {
            if (IsServer && TakesFinish) _finish.Value = (byte)finish;
        }

        private void ApplyFinish(byte previous, byte current)
        {
            if (finishRenderers == null || finishMaterials == null || current >= finishMaterials.Length || finishMaterials[current] == null) return;
            for (int i = 0; i < finishRenderers.Length; i++)
            {
                var r = finishRenderers[i];
                if (r == null) continue;
                int slot = finishSlots != null && i < finishSlots.Length ? finishSlots[i] : 0;
                var mats = r.sharedMaterials;
                if (slot < 0 || slot >= mats.Length) continue;
                mats[slot] = finishMaterials[current];
                r.sharedMaterials = mats;
            }
        }
        public bool HasSeats => seats != null && seats.Length > 0;
        public bool BlocksNav => blocksNav;
        public BoxCollider[] NavBlockers => navBlockers;
        public bool IsStructure => !isDecor && FurnitureCatalog.IsStructure(furnitureType);
        public PlacementKind Placement => isDecor ? PlacementKind.Furniture : FurnitureCatalog.Placement(furnitureType);
        public FurnitureType Furniture => furnitureType;
        public BoxCollider Footprint { get; private set; }

        public int PricePence => isDecor
            ? Decor.DecorCatalog.PricePence(GetComponent<Decor.DecorItem>() != null ? GetComponent<Decor.DecorItem>().Type : 0)
            : FurnitureCatalog.PricePence(furnitureType);

        public string DisplayName => isDecor
            ? Decor.DecorCatalog.Name(GetComponent<Decor.DecorItem>() != null ? GetComponent<Decor.DecorItem>().Type : 0)
            : FurnitureCatalog.Name(furnitureType);

        public static void RaiseSeatsChanged() => SeatsChanged?.Invoke();

        /// <summary>Is there at least one of these placed?</summary>
        public static bool Any(FurnitureType type)
        {
            foreach (var p in All)
                if (p != null && p.IsSpawned && !p.isDecor && p.furnitureType == type) return true;
            return false;
        }

        /// <summary>How many of these are placed.</summary>
        public static int Count(FurnitureType type)
        {
            int n = 0;
            foreach (var p in All)
                if (p != null && p.IsSpawned && !p.isDecor && p.furnitureType == type) n++;
            return n;
        }

        /// <summary>Any decor of this kind out (decor shop items).</summary>
        public static bool AnyDecor()
        {
            foreach (var p in All)
                if (p != null && p.IsSpawned && p.isDecor) return true;
            return false;
        }

        /// <summary>Any beer tap at all (placed, or an old save's built-in bar).</summary>
        public static bool AnyTap() => Bar.BeerTap.All.Count > 0;

        public static IEnumerable<Transform> AllSeats()
        {
            foreach (var p in All)
                if (p != null && p.IsSpawned && p.seats != null)
                    foreach (var s in p.seats)
                        if (s != null) yield return s;
        }

        private void Awake() => Footprint = GetComponent<BoxCollider>();

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            Localization.Loc.TranslateTree(transform); // (boards, signs: text baked into the prefab)
            // Stage kit and big decor stand firm: nobody knocks the jukebox or the mic stand over (build mode still
            // moves them). Plants and rugs stay physical.
            if (isDecor && TryGetComponent(out Decor.DecorItem item) && item.Type != Decor.DecorType.Plant && item.Type != Decor.DecorType.Rug)
            {
                if (TryGetComponent(out Rigidbody body)) { if (!body.isKinematic) { body.linearVelocity = Vector3.zero; body.angularVelocity = Vector3.zero; } body.isKinematic = true; }
                if (TryGetComponent(out Interaction.Grabbable grab)) grab.enabled = false;
            }
            _finish.OnValueChanged += ApplyFinish;
            ApplyFinish(0, _finish.Value);
            SeatsChanged?.Invoke();
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            _finish.OnValueChanged -= ApplyFinish;
            SeatsChanged?.Invoke();
        }

        /// <summary>SERVER: put it here (decor gets its physics settled; ownership comes back to the server).</summary>
        public void ServerMoveTo(Vector3 position, Quaternion rotation)
        {
            if (!IsServer) return;
            if (NetworkObject.OwnerClientId != NetworkManager.ServerClientId) NetworkObject.RemoveOwnership();
            var body = GetComponent<Rigidbody>();
            if (body != null)
            {
                body.position = position;
                body.rotation = rotation;
                if (!body.isKinematic)
                {
                    body.linearVelocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                }
            }
            transform.SetPositionAndRotation(position, rotation);
            Physics.SyncTransforms();
            SeatsChanged?.Invoke();
        }
    }

    /// <summary>The rules for where things can go in build mode (shared by the ghost preview and the server).</summary>
    public static class BuildRules
    {
        private static readonly Collider[] Hits = new Collider[32];

        /// <summary>Grid cell size (m). Hold Alt in build mode for free placement.</summary>
        public const float Grid = 0.25f;

        /// <summary>
        /// Can something with this footprint (BoxCollider in its local space) stand here?
        /// Must be on the customer side of an open area, and not overlap walls, the bar or other furniture.
        /// </summary>
        public static bool CanPlace(BoxCollider footprint, Vector3 position, Quaternion rotation, GameObject ignore, out string reason, bool structure = false) =>
            CanPlace(footprint, position, rotation, ignore, out reason, structure ? PlacementKind.Structure : PlacementKind.Furniture);

        public static bool CanPlace(BoxCollider footprint, Vector3 position, Quaternion rotation, GameObject ignore, out string reason, PlacementKind kind)
        {
            reason = null;
            Vector3 probe = position + Vector3.up;
            if (footprint != null && footprint.GetComponentInParent<Staircase>() != null)
            {
                if (!ExpansionManager.IsUnlocked(ExpansionId.FirstFloor)) { reason = Loc.T("Buy the First floor upgrade on the laptop first"); return false; }
                Vector3 top = position + rotation * (footprint.GetComponentInParent<Staircase>().ExitLocal + Vector3.up * (UpperFloor.Height + 1f));
                if (position.y > 1f || !PubZones.IsIndoorOpen(probe) || !RoomBuilder.IsDeck(top))
                {
                    reason = Loc.T("Stairs go on the ground floor, inside the building, with the top end under the first floor");
                    return false;
                }
            }
            bool structure = kind == PlacementKind.Structure || kind == PlacementKind.BarPiece;
            switch (kind)
            {
                case PlacementKind.Structure:
                    // Upstairs, walls go anywhere on the deck (the roofs of the building and your rooms).
                    // (A wall can stand on the deck's edge, over the parapet: either side being deck will do.)
                    Vector3 across = rotation * Vector3.forward * 0.26f;
                    if (UpperFloor.LevelOf(position) > 0 ? !(RoomBuilder.IsDeck(probe + across, true) || RoomBuilder.IsDeck(probe - across, true)) || PubZones.IsBehindBar(probe)
                        : (!PubZones.IsIndoorOpen(probe) && !PubZones.OnLand(probe)) || PubZones.IsBehindBar(probe))
                    {
                        reason = Loc.T("Walls go on your land or inside the pub (not behind the bar)");
                        return false;
                    }
                    break;
                case PlacementKind.BarPiece:
                    if (!PubZones.IsIndoorOpen(probe))
                    {
                        reason = Loc.T("The bar goes inside the pub");
                        return false;
                    }
                    break;
                case PlacementKind.Facility:
                    if (!PubZones.IsIndoorOpen(probe) || PubZones.IsBehindBar(probe))
                    {
                        reason = Loc.T("Goes inside the pub (not behind the bar)");
                        return false;
                    }
                    break;
                case PlacementKind.Fixture:
                    return true; // checked against its bar piece instead (see CanMount)
                case PlacementKind.Roof:
                    if (!RoofSurface.Under(position))
                    {
                        reason = Loc.T("Goes on a roof (build mode: the Roof view)");
                        return false;
                    }
                    break;
                case PlacementKind.WallMount:
                    if (!PubZones.IsIndoorOpen(position + rotation * Vector3.forward * 0.35f + Vector3.up * 1.5f))
                    {
                        reason = Loc.T("Hangs on a wall inside the pub");
                        return false;
                    }
                    if (!AgainstWall(position, rotation, ignore))
                    {
                        reason = Loc.T("Point at a wall to hang it on");
                        return false;
                    }
                    break;
                default:
                    if (!PubZones.IsPublic(probe))
                    {
                        reason = Loc.T("Only in the customer areas of the pub");
                        return false;
                    }
                    break;
            }
            if (footprint == null) return true;

            Vector3 size = Vector3.Scale(footprint.size, footprint.transform.lossyScale);
            if (size.y < 0.1f) return true; // flat things (rugs) go under anything

            // Shrink a touch so things can sit snugly side by side, and lift it off the floor. Walls get their
            // ends trimmed more so they can butt up against the building's own walls.
            float endTrim = structure ? 0.14f : 0.02f;
            Vector3 half = new(Mathf.Max(0.01f, size.x * 0.5f - endTrim), Mathf.Max(0.01f, size.y * 0.5f - 0.06f), Mathf.Max(0.01f, size.z * 0.5f - 0.02f));
            Vector3 center = position + rotation * Vector3.Scale(footprint.center, footprint.transform.lossyScale) + Vector3.up * 0.04f;
            int mask = ~((1 << Player.GameLayers.PlayerIndex) | (1 << Player.GameLayers.NpcIndex) | (1 << 2)); // not people, not Ignore Raycast
            // Triggers count only when they're a walk-in footprint (toilet cubicles), so nothing gets built inside one.
            int count = Physics.OverlapBoxNonAlloc(center, half, Hits, rotation, mask, QueryTriggerInteraction.Collide);
            for (int i = 0; i < count; i++)
            {
                var hit = Hits[i];
                if (ignore != null && hit.transform.IsChildOf(ignore.transform)) continue;
                var other = hit.GetComponentInParent<Placeable>();
                if (hit.isTrigger && (other == null || other.Footprint != hit)) continue;
                if (hit.GetComponentInParent<Bar.Spill>() != null) continue; // a puddle doesn't stop you building
                if (RoofSurface.IsRoof(hit)) continue; // the stairs go up through the deck; roof items sit on roofs
                // Flat things (rugs) don't block.
                if (other != null && other.Footprint != null && other.Footprint.size.y * other.transform.lossyScale.y < 0.1f) continue;
                // Walls can meet and cross other walls (corners, T-junctions), just not sit exactly on one.
                if (kind == PlacementKind.Structure && other != null && other.IsStructure)
                {
                    bool sameSpot = (other.transform.position - position).sqrMagnitude < 0.01f
                                    && Mathf.Abs(Mathf.DeltaAngle(other.transform.eulerAngles.y % 180f, rotation.eulerAngles.y % 180f)) < 1f;
                    if (!sameSpot) continue;
                    reason = Loc.T("There's already a wall there");
                    return false;
                }
                reason = other != null ? Loc.F("In the way of the {0}", other.DisplayName.ToLowerInvariant()) : Loc.T("Something's in the way");
                return false;
            }
            return true;
        }

        private static readonly RaycastHit[] RayHits = new RaycastHit[16];
        private static int SolidMask => ~((1 << Player.GameLayers.PlayerIndex) | (1 << Player.GameLayers.NpcIndex) | (1 << 2));

        /// <summary>Would this hit count as a wall to hang things on (building walls and wall pieces, not furniture or glasses)?</summary>
        private static bool IsWallHit(RaycastHit hit, GameObject ignore)
        {
            if (hit.collider == null || hit.collider.isTrigger) return false;
            if (ignore != null && hit.transform.IsChildOf(ignore.transform)) return false;
            if (Mathf.Abs(hit.normal.y) > 0.3f) return false;
            var placeable = hit.collider.GetComponentInParent<Placeable>();
            if (placeable != null && !placeable.IsStructure) return false;
            if (hit.collider.GetComponentInParent<Interaction.Grabbable>() != null) return false;
            return true;
        }

        /// <summary>Is there a wall right behind a wall-mounted piece here (its back to it, facing out)?</summary>
        public static bool AgainstWall(Vector3 position, Quaternion rotation, GameObject ignore)
        {
            Vector3 forward = rotation * Vector3.forward;
            Vector3 origin = position + Vector3.up * 1.5f + forward * 0.3f;
            int n = Physics.RaycastNonAlloc(origin, -forward, RayHits, 0.45f, SolidMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (IsWallHit(RayHits[i], ignore)) return true;
            return false;
        }

        /// <summary>
        /// The nearest wall face to this floor point (within a metre): where a wall-mounted piece would hang,
        /// flat against it and facing out. Snaps along the wall to the grid unless <paramref name="free"/>.
        /// </summary>
        public static bool FindWallMount(Vector3 floorPoint, GameObject ignore, bool free, out Vector3 position, out Quaternion rotation)
        {
            position = floorPoint;
            rotation = Quaternion.identity;
            Vector3 origin = new(floorPoint.x, 1.5f, floorPoint.z);
            float best = 1f;
            bool found = false;
            Vector3 point = default, normal = default;
            for (int d = 0; d < 16; d++)
            {
                Vector3 dir = Quaternion.Euler(0f, d * 22.5f, 0f) * Vector3.forward;
                int n = Physics.RaycastNonAlloc(origin, dir, RayHits, best, SolidMask, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                {
                    var hit = RayHits[i];
                    if (hit.distance >= best || !IsWallHit(hit, ignore)) continue;
                    best = hit.distance;
                    point = hit.point;
                    normal = hit.normal;
                    found = true;
                }
            }
            if (!found) return false;
            Vector3 n2 = new Vector3(normal.x, 0f, normal.z).normalized;
            // Square it up to the nearest 90 degrees (walls are on the grid) unless placing freely.
            if (!free)
            {
                float yaw = Mathf.Round(Quaternion.LookRotation(n2).eulerAngles.y / 90f) * 90f;
                n2 = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            }
            rotation = Quaternion.LookRotation(n2);
            Vector3 p = new(point.x, 0f, point.z);
            if (!free)
            {
                Vector3 along = Vector3.Cross(Vector3.up, n2);
                float t = Vector3.Dot(p, along);
                p += along * (Mathf.Round(t / Grid) * Grid - t);
            }
            position = p + n2 * 0.005f;
            return true;
        }

        public static Vector3 Snap(Vector3 position) =>
            new(Mathf.Round(position.x / Grid) * Grid, position.y, Mathf.Round(position.z / Grid) * Grid);

        /// <summary>
        /// Can a fixture of this kind go on the bar piece nearest this point? Returns the piece to snap to.
        /// (<paramref name="moving"/> = the fixture being moved, which doesn't count as occupying its own spot.)
        /// </summary>
        public static Bar.BarPiece CanMount(Bar.BarFixtureKind kind, Vector3 point, GameObject moving, out string reason)
        {
            reason = null;
            var host = Bar.BarPiece.At(point, 0.8f);
            if (host == null) { reason = Loc.T("Put it on a bar counter or back bar"); return null; }
            if (!Bar.BarFixture.Fits(kind, host)) { reason = Loc.T("Taps and the till go on a bar counter (not the back bar)"); return null; }
            var existing = host.Fixture;
            if (existing != null && (moving == null || existing.gameObject != moving)) { reason = Loc.T("There's already something on that bit of bar"); return null; }
            return host;
        }

        /// <summary>A wall piece players have built near this point (doorways and windows are cut into these).</summary>
        public static Placeable FindWallAt(Vector3 point, float range)
        {
            Placeable best = null;
            float bestDistance = range;
            foreach (var p in Placeable.All)
            {
                if (p == null || !p.IsSpawned || p.IsDecor || p.Furniture != FurnitureType.Wall) continue;
                Vector3 d = p.transform.position - point;
                d.y = 0f;
                if (d.magnitude < bestDistance) { best = p; bestDistance = d.magnitude; }
            }
            return best;
        }

        /// <summary>Walls sit on half-metre grid lines.</summary>
        public static Vector3 SnapStructure(Vector3 position) =>
            new(Mathf.Round(position.x * 2f) / 2f, position.y, Mathf.Round(position.z * 2f) / 2f);
    }
}
