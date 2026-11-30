using System.Collections.Generic;
using System.Linq;
using BarOwner.Bar;
using BarOwner.Building;
using BarOwner.Kitchen;
using BarOwner.UI;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.EditorTools
{
    /// <summary>Build mode: placeable furniture prefabs, the build manager, the overhead camera, grid and UI.</summary>
    public static partial class GreyboxBarBuilder
    {
        private const string FurnitureDir = PrefabDir + "/Furniture";
        public const int BuildHiddenLayerIndex = 10;
        public const string BuildHiddenLayerName = "BuildHidden";

        private static GameObject[] _furniturePrefabs;
        private static Camera _buildCamera;
        private static Renderer _buildGrid;
        private static Renderer _roomOverlay;
        private static Material _ghostOk, _ghostBad, _ghostPlan;

        // ------------------------------------------------------------------ furniture prefabs

        private static GameObject[] BuildFurniturePrefabs(Palette m, GameObject glassPrefab)
        {
            EnsureFolder(FurnitureDir);
            // Every furniture type gets a prefab, by its number: also pieces the catalogue no longer sells (the old
            // catalogue/upgrades boards), so saves that still have them load. (Sizing this by the catalogue broke once
            // the catalogue got shorter than the highest type number.)
            var types = (FurnitureType[])System.Enum.GetValues(typeof(FurnitureType));
            var result = new GameObject[types.Max(t => (int)t) + 1];
            foreach (var type in types)
            {
                var root = new GameObject(type.ToString());
                var box = root.AddComponent<BoxCollider>();
                var seats = new List<Transform>();
                BoxCollider[] navBlockers = null;

                // Root forward = the way someone sitting on it faces. Kenney models face the other way, hence 180.
                Transform Seat(Vector3 local)
                {
                    var s = new GameObject($"Seat_{seats.Count}").transform;
                    s.SetParent(root.transform, false);
                    s.localPosition = local;
                    seats.Add(s);
                    return s;
                }

                void Fit(string model, Vector3 size, float yaw, Material fallback) =>
                    Prop(root.transform, model, Vector3.zero, yaw, size, fallback, collider: false);

                switch (type)
                {
                    case FurnitureType.Table:
                        if (ArtProp(root.transform, "Prop_Table", Vector3.zero) == null) Fit("tableRound", new Vector3(0.95f, 0.75f, 0.95f), 0f, m.Wood);
                        box.center = new Vector3(0f, 0.375f, 0f); box.size = new Vector3(0.95f, 0.75f, 0.95f);
                        break;
                    case FurnitureType.HighTable:
                        if (ArtProp(root.transform, "Prop_HighTable", Vector3.zero) == null) Fit("tableRound", new Vector3(0.8f, 1.05f, 0.8f), 0f, m.Wood);
                        box.center = new Vector3(0f, 0.525f, 0f); box.size = new Vector3(0.8f, 1.05f, 0.8f);
                        break;
                    case FurnitureType.CoffeeTable:
                        if (ArtProp(root.transform, "Prop_CoffeeTable", Vector3.zero) == null) Fit("tableCoffee", new Vector3(1.0f, 0.4f, 0.55f), 0f, m.WoodDark);
                        box.center = new Vector3(0f, 0.2f, 0f); box.size = new Vector3(1.0f, 0.4f, 0.55f);
                        break;
                    case FurnitureType.Chair:
                        if (ArtProp(root.transform, "Prop_Chair", Vector3.zero) == null)
                            Fit("chairCushion", new Vector3(0.45f, 0.9f, 0.45f), 180f, m.WoodDark);
                        box.center = new Vector3(0f, 0.45f, 0f); box.size = new Vector3(0.45f, 0.9f, 0.45f);
                        Seat(Vector3.zero);
                        break;
                    case FurnitureType.Stool:
                        if (ArtProp(root.transform, "Prop_Stool", Vector3.zero) == null)
                            Fit("stoolBar", new Vector3(0.4f, 0.75f, 0.4f), 0f, m.WoodDark);
                        box.center = new Vector3(0f, 0.375f, 0f); box.size = new Vector3(0.4f, 0.75f, 0.4f);
                        Seat(Vector3.zero);
                        break;
                    case FurnitureType.Sofa:
                        if (ArtProp(root.transform, "Prop_Sofa", Vector3.zero) == null) Fit("loungeSofa", new Vector3(1.8f, 0.8f, 0.85f), 180f, m.Customer);
                        box.center = new Vector3(0f, 0.4f, 0f); box.size = new Vector3(1.8f, 0.8f, 0.85f);
                        Seat(new Vector3(-0.45f, 0f, 0.1f));
                        Seat(new Vector3(0.45f, 0f, 0.1f));
                        break;
                    case FurnitureType.Wall:
                    case FurnitureType.HalfWall:
                    {
                        // Runs along local X, centred on its grid line.
                        float h = type == FurnitureType.Wall ? 3.15f : 1.1f;
                        Primitive(PrimitiveType.Cube, "Wall", root.transform, new Vector3(0f, h / 2f, 0f), new Vector3(1f, h, 0.12f), m.Wallpaper, false);
                        Primitive(PrimitiveType.Cube, "Skirting", root.transform, new Vector3(0f, 0.06f, 0f), new Vector3(1f, 0.12f, 0.15f), m.WoodDark, false);
                        if (type == FurnitureType.HalfWall)
                            Primitive(PrimitiveType.Cube, "Cap", root.transform, new Vector3(0f, h + 0.02f, 0f), new Vector3(1f, 0.04f, 0.2f), m.Wood, false);
                        ArtSkin(root, type == FurnitureType.Wall ? "Prop_Wall" : "Prop_HalfWall");
                        box.center = new Vector3(0f, h / 2f, 0f); box.size = new Vector3(1f, h, 0.12f);
                        break;
                    }
                    case FurnitureType.Doorway:
                    {
                        // Two posts and a header; the opening itself is clear (the root collider is only a
                        // trigger used as the footprint, so people walk through).
                        foreach (float x in new[] { -0.44f, 0.44f })
                            Block("Post", root.transform, new Vector3(x, 1.575f, 0f), new Vector3(0.12f, 3.15f, 0.12f), m.Wallpaper);
                        Block("Header", root.transform, new Vector3(0f, 2.65f, 0f), new Vector3(1f, 1.0f, 0.12f), m.Wallpaper);
                        Primitive(PrimitiveType.Cube, "Frame", root.transform, new Vector3(0f, 2.13f, 0f), new Vector3(0.82f, 0.06f, 0.16f), m.WoodDark, false);
                        ArtSkin(root, "Prop_Doorway");
                        box.center = new Vector3(0f, 1.575f, 0f); box.size = new Vector3(1f, 3.15f, 0.12f);
                        box.isTrigger = true;
                        root.AddComponent<DoorwayJoin>(); // doorways side by side open into one wide arch
                        break;
                    }
                    case FurnitureType.BarCounter:
                        BuildBarCounter(root, m, box);
                        break;
                    case FurnitureType.Window:
                    case FurnitureType.WindowSaloon:
                    case FurnitureType.WindowLounge:
                    {
                        // A 1 m wall piece with a window in it: sill, header, side posts and a pane of glass.
                        const float h = 3.15f, sill = 0.9f, top = 2.3f;
                        Primitive(PrimitiveType.Cube, "Below", root.transform, new Vector3(0f, sill / 2f, 0f), new Vector3(1f, sill, 0.12f), m.Wallpaper, false);
                        Primitive(PrimitiveType.Cube, "Above", root.transform, new Vector3(0f, (top + h) / 2f, 0f), new Vector3(1f, h - top, 0.12f), m.Wallpaper, false);
                        foreach (float x in new[] { -0.45f, 0.45f })
                            Primitive(PrimitiveType.Cube, "Post", root.transform, new Vector3(x, (sill + top) / 2f, 0f), new Vector3(0.1f, top - sill, 0.12f), m.Wallpaper, false);
                        Primitive(PrimitiveType.Cube, "Sill", root.transform, new Vector3(0f, sill + 0.02f, 0f), new Vector3(0.86f, 0.04f, 0.2f), m.WoodDark, false);
                        Primitive(PrimitiveType.Cube, "Pane", root.transform, new Vector3(0f, (sill + top) / 2f, 0f), new Vector3(0.8f, top - sill, 0.02f), m.WindowGlass, false);
                        Primitive(PrimitiveType.Cube, "Skirting", root.transform, new Vector3(0f, 0.06f, 0f), new Vector3(1f, 0.12f, 0.15f), m.WoodDark, false);
                        // Plain, or the pass-4 etched ones (frosted lower glass that glows at night).
                        string windowArt = type == FurnitureType.WindowSaloon ? "Prop_Window_Etched"
                                         : type == FurnitureType.WindowLounge ? "Prop_Window_Etched_Lounge" : "Prop_Window";
                        var windowGo = ArtSkin(root, HasArt(windowArt) ? windowArt : "Prop_Window");
                        if (windowGo != null && type != FurnitureType.Window) AddWindowGlow(root);
                        box.center = new Vector3(0f, h / 2f, 0f); box.size = new Vector3(1f, h, 0.12f);
                        break;
                    }
                    case FurnitureType.FoodHatch:
                    {
                        // A 1 m wall piece with a serving hatch: an open window (no glass) with a deep steel shelf
                        // through it at worktop height, a heat lamp above and a bell. The chef puts plates on the
                        // shelf from the kitchen side; waiters pick them up from the other.
                        root.AddComponent<NetworkObject>();
                        const float h = 3.15f, sill = 1.0f, top = 1.85f;
                        Block("Below", root.transform, new Vector3(0f, sill / 2f, 0f), new Vector3(1f, sill, 0.12f), m.Wallpaper);
                        Block("Above", root.transform, new Vector3(0f, (top + h) / 2f, 0f), new Vector3(1f, h - top, 0.12f), m.Wallpaper);
                        foreach (float x in new[] { -0.45f, 0.45f })
                            Block("Post", root.transform, new Vector3(x, (sill + top) / 2f, 0f), new Vector3(0.1f, top - sill, 0.12f), m.Wallpaper);
                        Block("Shelf", root.transform, new Vector3(0f, sill + 0.02f, 0f), new Vector3(0.86f, 0.04f, 0.5f), m.Metal);
                        Primitive(PrimitiveType.Cube, "HeatLamp", root.transform, new Vector3(0f, top - 0.06f, 0f), new Vector3(0.8f, 0.06f, 0.3f), m.Dark, false);
                        Primitive(PrimitiveType.Cylinder, "Bell", root.transform, new Vector3(0.32f, sill + 0.07f, -0.16f), new Vector3(0.07f, 0.02f, 0.07f), m.Metal, false);
                        Primitive(PrimitiveType.Cube, "Skirting", root.transform, new Vector3(0f, 0.06f, 0f), new Vector3(1f, 0.12f, 0.15f), m.WoodDark, false);
                        ArtSkin(root, "Prop_FoodHatch");
                        box.center = new Vector3(0f, h / 2f, 0f); box.size = new Vector3(1f, h, 0.12f);
                        box.isTrigger = true; // the solid parts are the blocks: plates sit on the shelf through the opening
                        var hatchPlates = Child(root, "PlateSpot", new Vector3(0f, sill + 0.05f, 0f), Quaternion.identity);
                        var front = Child(root, "StandFront", new Vector3(0f, 0f, -0.75f), Quaternion.identity);
                        var back = Child(root, "StandBack", new Vector3(0f, 0f, 0.75f), Quaternion.Euler(0f, 180f, 0f));
                        var hatch = root.AddComponent<KitchenPass>();
                        var hatchTickets = KitLabel(root, 2.45f, 22);
                        hatchTickets.alignment = TextAnchor.LowerCenter;
                        SetRef(hatch, "tickets", hatchTickets);
                        SetRef(hatch, "plateSpot", hatchPlates);
                        SetRef(hatch, "standSpot", front);
                        SetRef(hatch, "standSpotBack", back);
                        var hso = new SerializedObject(hatch);
                        hso.FindProperty("plateSlots").intValue = 3;
                        hso.FindProperty("plateSpacing").floatValue = 0.27f;
                        hso.ApplyModifiedPropertiesWithoutUndo();
                        break;
                    }
                    case FurnitureType.StaffBoard:
                    case FurnitureType.OrderBoard:
                    case FurnitureType.EventsBoard:
                    case FurnitureType.CatalogueBoard:
                    case FurnitureType.UpgradesBoard:
                    case FurnitureType.PriceBoard:
                    case FurnitureType.MenuBoard:
                        BuildWallBoard(type, root, m, box);
                        break;
                    case FurnitureType.KitchenFridge:
                    case FurnitureType.Fryer:
                    case FurnitureType.Grill:
                    case FurnitureType.Oven:
                    case FurnitureType.KitchenPass:
                        BuildKitchenKit(type, root, m, box);
                        break;
                    case FurnitureType.Dartboard:
                        root.AddComponent<NetworkObject>();
                        BuildDartboard(root, m, box);
                        break;
                    case FurnitureType.Fireplace:
                    case FurnitureType.FrameSmall:
                    case FurnitureType.FrameWide:
                    case FurnitureType.BreweryMirror:
                    case FurnitureType.HorseBrasses:
                    case FurnitureType.Radiator:
                    case FurnitureType.CoatHooks:
                    case FurnitureType.Hops:
                        BuildWallDecor(type, root, m, box);
                        break;
                    case FurnitureType.PoolTable:
                    {
                        // Customers stand round it to watch (seats facing the table); the table itself is in the way.
                        Block("Frame", root.transform, new Vector3(0f, 0.72f, 0f), new Vector3(2.5f, 0.16f, 1.4f), m.WoodDark);
                        Primitive(PrimitiveType.Cube, "Felt", root.transform, new Vector3(0f, 0.805f, 0f), new Vector3(2.25f, 0.02f, 1.15f), m.Felt, false);
                        foreach (var (dx, dz) in new[] { (-1.1f, -0.55f), (1.1f, -0.55f), (-1.1f, 0.55f), (1.1f, 0.55f) })
                            Primitive(PrimitiveType.Cube, "Leg", root.transform, new Vector3(dx, 0.32f, dz), new Vector3(0.14f, 0.64f, 0.14f), m.WoodDark, false);
                        foreach (var c in root.GetComponentsInChildren<Collider>()) if (c != box) Object.DestroyImmediate(c);
                        ArtSkin(root, "Prop_PoolTable");
                        box.center = new Vector3(0f, 0.4f, 0f); box.size = new Vector3(2.5f, 0.8f, 1.4f);
                        foreach (var p in new[] { new Vector3(0f, 0f, 1.3f), new Vector3(0f, 0f, -1.3f), new Vector3(1.9f, 0f, 0f), new Vector3(-1.9f, 0f, 0f) })
                            Seat(p).localRotation = Quaternion.LookRotation(-p);
                        navBlockers = new[] { box };
                        BuildPoolGame(root, m); // balls, cushions, cue: the playable game (M14 phase 2)
                        break;
                    }
                    case FurnitureType.PicnicTable:
                    {
                        // Table with a bench each side: two seats per bench, facing the table.
                        if (ArtProp(root.transform, "Prop_PicnicTable", Vector3.zero) == null)
                        {
                            Prop(root.transform, "table", Vector3.zero, 0f, new Vector3(1.8f, 0.75f, 0.8f), m.Wood, collider: false);
                            Prop(root.transform, "bench", new Vector3(0f, 0f, -0.75f), 0f, new Vector3(1.8f, 0.45f, 0.35f), m.Wood, collider: false);
                            Prop(root.transform, "bench", new Vector3(0f, 0f, 0.75f), 180f, new Vector3(1.8f, 0.45f, 0.35f), m.Wood, collider: false);
                        }
                        box.center = new Vector3(0f, 0.375f, 0f); box.size = new Vector3(1.8f, 0.75f, 1.85f);
                        foreach (float x in new[] { -0.5f, 0.5f })
                        {
                            Seat(new Vector3(x, 0f, -0.75f));
                            Seat(new Vector3(x, 0f, 0.75f)).localRotation = Quaternion.Euler(0f, 180f, 0f);
                        }
                        // Only the table top is in people's way (they walk right up to the benches).
                        var tableBlock = new GameObject("TableBlocker");
                        tableBlock.transform.SetParent(root.transform, false);
                        var tb = tableBlock.AddComponent<BoxCollider>();
                        tb.isTrigger = true;
                        tb.center = new Vector3(0f, 0.375f, 0f); tb.size = new Vector3(1.8f, 0.75f, 0.8f);
                        tableBlock.layer = 2; // Ignore Raycast: just a NavMesh shape
                        navBlockers = new[] { tb };
                        break;
                    }
                    case FurnitureType.ToiletCubicle:
                        navBlockers = BuildToiletCubicle(root, m, box);
                        break;
                    case FurnitureType.HandBasin:
                        BuildHandBasin(root, m, box);
                        break;
                    case FurnitureType.OfficeDesk:
                        BuildOfficeDesk(root, m, box);
                        break;
                    case FurnitureType.BackBar:
                        BuildBackBar(root, m, box);
                        break;
                    case FurnitureType.BackBarPlain:
                        BuildBackBar(root, m, box, bottles: false);
                        break;
                    case FurnitureType.BarFridge:
                        BuildBarFridge(root, m, box);
                        break;
                    case FurnitureType.SpiritsBar:
                        BuildSpiritsBar(root, m, box);
                        break;
                    case FurnitureType.RoofChimney:
                    case FurnitureType.RoofHatch:
                    case FurnitureType.RoofVent:
                    {
                        // Roof dressing (art pass 10): set dressing for the deck. Origins on the floor at the centre.
                        Vector3 size = type == FurnitureType.RoofChimney ? new Vector3(0.8f, 1.86f, 0.6f)
                            : type == FurnitureType.RoofHatch ? new Vector3(1f, 0.32f, 1f) : new Vector3(0.45f, 0.62f, 0.45f);
                        string art = type == FurnitureType.RoofChimney ? "Prop_RoofDressing_Chimney" : type == FurnitureType.RoofHatch ? "Prop_RoofDressing_Hatch" : "Prop_RoofDressing_Vent";
                        if (ArtProp(root.transform, art, Vector3.zero) == null)
                            Block("Body", root.transform, new Vector3(0f, size.y * 0.5f, 0f), size, type == FurnitureType.RoofChimney ? m.Brick : m.Metal);
                        box.center = new Vector3(0f, size.y * 0.5f, 0f);
                        box.size = size;
                        break;
                    }
                    case FurnitureType.Staircase:
                    case FurnitureType.StaircaseLeft:
                    case FurnitureType.StaircaseRight:
                        BuildStaircase(root, m, box, type == FurnitureType.StaircaseLeft ? -1 : type == FurnitureType.StaircaseRight ? 1 : 0);
                        break;
                    case FurnitureType.TapLager:
                    case FurnitureType.TapBitter:
                    case FurnitureType.TapCider:
                        root.AddComponent<NetworkObject>();
                        BuildTapFixture(root, m, box, type);
                        break;
                    case FurnitureType.Till:
                    {
                        // The till faces the staff side (+Z on a counter fixture, the way the staff point is), with a
                        // cash drawer underneath that pops out when money's rung up (Bar.TillRegister). The art (pass 3)
                        // faces +Z itself and has its own Drawer child.
                        root.AddComponent<NetworkObject>();
                        Primitive(PrimitiveType.Cube, "Till", root.transform, new Vector3(0f, 0.125f, 0f), new Vector3(0.38f, 0.25f, 0.3f), m.Dark, false);
                        Primitive(PrimitiveType.Cube, "Screen", root.transform, new Vector3(0f, 0.3f, 0.05f), new Vector3(0.24f, 0.14f, 0.03f), m.Hazard, false);
                        var tillArt = ArtSkin(root.transform, "Prop_Till", Vector3.zero, 0f);
                        var drawerGo = Primitive(PrimitiveType.Cube, "Drawer", root.transform, new Vector3(0f, 0.04f, 0.02f), new Vector3(0.34f, 0.07f, 0.28f), m.Metal, false);
                        box.center = new Vector3(0f, 0.18f, 0f); box.size = new Vector3(0.4f, 0.36f, 0.32f);
                        AddFixture(root, BarFixtureKind.Till);
                        var register = root.AddComponent<TillRegister>();
                        var artDrawer = ArtChild(tillArt, "Drawer");
                        SetRef(register, "drawer", artDrawer != null ? artDrawer : drawerGo.transform);
                        break;
                    }
                    case FurnitureType.GlassRack:
                        root.AddComponent<NetworkObject>();
                        BuildRackFixture(root, m, box, glassPrefab);
                        break;
                    case FurnitureType.GlassSink:
                        root.AddComponent<NetworkObject>();
                        BuildSinkFixture(root, m, box);
                        break;
                    case FurnitureType.Glasswasher:
                    {
                        // A stainless box on the bar with a door and a green "running" light.
                        root.AddComponent<NetworkObject>();
                        Primitive(PrimitiveType.Cube, "Body", root.transform, new Vector3(0f, 0.25f, 0f), new Vector3(0.6f, 0.5f, 0.55f), m.Metal, false);
                        Primitive(PrimitiveType.Cube, "Door", root.transform, new Vector3(0f, 0.22f, -0.28f), new Vector3(0.52f, 0.36f, 0.02f), m.Dark, false);
                        Primitive(PrimitiveType.Cube, "Handle", root.transform, new Vector3(0f, 0.43f, -0.3f), new Vector3(0.3f, 0.03f, 0.03f), m.Metal, false);
                        var running = Primitive(PrimitiveType.Cube, "RunningLight", root.transform, new Vector3(0.22f, 0.46f, -0.285f), new Vector3(0.05f, 0.03f, 0.01f), m.HandleCider, false);
                        running.SetActive(false);
                        var gwLabel = WorldCanvas("Label", root.transform, new Vector3(0f, 0.65f, 0f), new Vector2(300f, 60f), 0.0025f);
                        var gwText = UiElement<Text>("Text", gwLabel, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(300f, 60f));
                        gwText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                        gwText.fontSize = 30;
                        gwText.alignment = TextAnchor.MiddleCenter;
                        gwText.color = new Color(0.6f, 1f, 0.6f);
                        // The modelled washer has its own running light; use that one.
                        var washerArt = ArtSkin(root, "Prop_Glasswasher", "Body", "Door", "Handle", "RunningLight");
                        var artLight = ArtChild(washerArt, "RunningLight");
                        if (artLight != null) { Object.DestroyImmediate(running); running = artLight.gameObject; running.SetActive(false); }
                        box.center = new Vector3(0f, 0.25f, 0f); box.size = new Vector3(0.6f, 0.5f, 0.55f);
                        AddFixture(root, BarFixtureKind.Glasswasher);
                        var washer = root.AddComponent<GlasswasherFixture>();
                        SetRef(washer, "runningLight", running);
                        SetRef(washer, "label", gwText);
                        break;
                    }
                    default: // Bench
                        if (ArtProp(root.transform, "Prop_Bench", Vector3.zero) == null) Fit("bench", new Vector3(1.4f, 0.45f, 0.4f), 0f, m.Wood);
                        box.center = new Vector3(0f, 0.225f, 0f); box.size = new Vector3(1.4f, 0.45f, 0.4f);
                        Seat(new Vector3(-0.35f, 0f, 0f));
                        Seat(new Vector3(0.35f, 0f, 0f));
                        break;
                }

                if (root.GetComponent<NetworkObject>() == null) root.AddComponent<NetworkObject>();
                var nt = root.AddComponent<NetworkTransform>();
                nt.AuthorityMode = NetworkTransform.AuthorityModes.Server;
                nt.SyncScaleX = nt.SyncScaleY = nt.SyncScaleZ = false;
                nt.SyncRotAngleX = nt.SyncRotAngleZ = false;
                var placeable = root.AddComponent<Placeable>();
                var so = new SerializedObject(placeable);
                so.FindProperty("furnitureType").intValue = (int)type;
                so.FindProperty("blocksNav").boolValue = type != FurnitureType.Doorway && FurnitureCatalog.Placement(type) != PlacementKind.WallMount;
                so.ApplyModifiedPropertiesWithoutUndo();
                SetRefs(placeable, "seats", seats.Cast<Object>().ToArray());
                if (navBlockers != null) SetRefs(placeable, "navBlockers", navBlockers.Cast<Object>().ToArray());
                if (FurnitureCatalog.IsStructure(type))
                {
                    // The papered/painted parts of a wall piece (every visible renderer slot in the wallpaper material: the
                    // greybox panels, or the art's Prop_Wallpaper faces), and what it can be finished in (by WallFinish).
                    var skins = new List<Object>();
                    var slots = new List<int>();
                    foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                    {
                        if (!r.enabled) continue;
                        var mats = r.sharedMaterials;
                        for (int i = 0; i < mats.Length; i++)
                            if (mats[i] == m.Wallpaper) { skins.Add(r); slots.Add(i); }
                    }
                    SetRefs(placeable, "finishRenderers", skins.ToArray());
                    var slotProp = new SerializedObject(placeable);
                    var arr = slotProp.FindProperty("finishSlots");
                    arr.arraySize = slots.Count;
                    for (int i = 0; i < slots.Count; i++) arr.GetArrayElementAtIndex(i).intValue = slots[i];
                    slotProp.ApplyModifiedPropertiesWithoutUndo();
                    SetRefs(placeable, "finishMaterials", m.Wallpaper, m.PaintCream, m.RedPaper, m.WoodDark, m.Brick, m.Tiles);
                }

                result[(int)type] = PrefabUtility.SaveAsPrefabAsset(root, $"{FurnitureDir}/{type}.prefab");
                Object.DestroyImmediate(root);
            }
            _furniturePrefabs = result;
            return result;
        }

        // ------------------------------------------------------------------ the bar (B3)

        private static void AddFixture(GameObject root, BarFixtureKind kind)
        {
            var fixture = root.AddComponent<BarFixture>();
            var so = new SerializedObject(fixture);
            so.FindProperty("kind").intValue = (int)kind;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static Transform Child(GameObject root, string name, Vector3 local, Quaternion rotation)
        {
            var t = new GameObject(name).transform;
            t.SetParent(root.transform, false);
            t.localPosition = local;
            t.localRotation = rotation;
            return t;
        }

        /// <summary>1 m of bar counter. Customers on the +Z side, staff on -Z; a fixture sits on top.</summary>
        private static void BuildBarCounter(GameObject root, Palette m, BoxCollider box)
        {
            if (ArtProp(root.transform, "Prop_BarCounter", Vector3.zero) == null)
            {
                Primitive(PrimitiveType.Cube, "Counter", root.transform, new Vector3(0f, 0.525f, 0f), new Vector3(1f, 1.05f, 0.6f), m.Wood, false);
                Primitive(PrimitiveType.Cube, "Top", root.transform, new Vector3(0f, 1.08f, 0.05f), new Vector3(1.02f, 0.06f, 0.8f), m.WoodDark, false);
                Primitive(PrimitiveType.Cube, "FootRail", root.transform, new Vector3(0f, 0.15f, 0.36f), new Vector3(1f, 0.05f, 0.05f), m.Brass, false);
            }
            // Brass foot rail along the customer side, bar towel and beer mats on top (pass 4): its origin is the
            // counter's front face (customers are on +Z).
            ArtProp(root.transform, "Prop_BarRail", new Vector3(0f, 0f, 0.3f));
            box.center = new Vector3(0f, 0.555f, 0.05f); box.size = new Vector3(1f, 1.11f, 0.8f);
            var piece = root.AddComponent<BarPiece>();
            var so = new SerializedObject(piece);
            so.FindProperty("kind").intValue = (int)BarPieceKind.Counter;
            so.FindProperty("customerSpot").objectReferenceValue = Child(root, "CustomerSpot", new Vector3(0f, 0f, 0.75f), Quaternion.LookRotation(Vector3.back));
            so.FindProperty("staffPoint").objectReferenceValue = Child(root, "StaffPoint", new Vector3(0f, 0f, -0.75f), Quaternion.identity);
            so.FindProperty("fixtureSlot").objectReferenceValue = Child(root, "FixtureSlot", new Vector3(0f, 1.11f, 0f), Quaternion.identity);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>1 m of back bar (a cabinet against the wall). Staff stand on its +Z side.</summary>
        private static void BuildBackBar(GameObject root, Palette m, BoxCollider box, bool bottles = true)
        {
            if (ArtProp(root.transform, "Prop_BackBar", Vector3.zero) == null)
            {
                Primitive(PrimitiveType.Cube, "Cabinet", root.transform, new Vector3(0f, 0.45f, 0f), new Vector3(1f, 0.9f, 0.45f), m.WoodDark, false);
                Primitive(PrimitiveType.Cube, "Top", root.transform, new Vector3(0f, 0.915f, 0f), new Vector3(1.0f, 0.03f, 0.47f), m.Wood, false);
            }
            // Optics on a brass rail and two shelves of bottles behind the bar (pass 4).
            if (bottles) ArtProp(root.transform, "Prop_BackBarBottles", Vector3.zero);
            box.center = new Vector3(0f, 0.465f, 0f); box.size = new Vector3(1f, 0.93f, 0.45f);
            var piece = root.AddComponent<BarPiece>();
            var so = new SerializedObject(piece);
            so.FindProperty("kind").intValue = (int)BarPieceKind.BackBar;
            so.FindProperty("staffPoint").objectReferenceValue = Child(root, "StaffPoint", new Vector3(0f, 0f, 0.65f), Quaternion.identity);
            so.FindProperty("fixtureSlot").objectReferenceValue = Child(root, "FixtureSlot", new Vector3(0f, 0.93f, 0f), Quaternion.identity);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// A glass-door bar fridge (1 m back-bar unit; art pass 7 swaps in Prop_BarFridge): cabinet, glass doors on the
        /// staff side (+Z) with a cool light inside and two shelves of bottles that fill with the stock.
        /// </summary>
        /// <summary>
        /// The spirits back bar (GDD M27 phase 3; art to come, see the art handover): a plain back bar with four optics
        /// (gin, vodka, rum, whisky) upside down on a brass rail against the wall, the mixer gun on the right of the top
        /// and the ice & garnish tray on the left. Staff stand on its +Z side like any back bar.
        /// </summary>
        /// <summary>
        /// A staircase (GDD M28). Straight: 1.2 m wide, 5.5 m long, climbing 3.3 m towards +Z from the middle of its
        /// footprint. Turning (turn = -1 left, 1 right): two 2.75 m flights of 8 steps with a 1.2 m half landing at
        /// 1.65 m, 3.95 m square overall. People walk on invisible ramps under the steps; the footprint is a trigger
        /// reaching up past the first floor so nothing's built over the stairwell. Art to come; greybox steps until then.
        /// </summary>
        private static void BuildStaircase(GameObject root, Palette m, BoxCollider box, int turn)
        {
            const float W = Staircase.Width, H = UpperFloor.Height;
            box.isTrigger = true;
            var ramps = new List<BoxCollider>();
            string art = turn == 0 ? "Prop_Staircase" : turn < 0 ? "Prop_Staircase_Left" : "Prop_Staircase_Right";
            bool hasArt = ArtProp(root.transform, art, Vector3.zero) != null;

            // One flight: from 'start' (local, at floor height y0) along 'dir' for 'length', rising 'rise', 'steps' steps.
            void FlightOf(Vector3 start, Vector3 dir, float length, float y0, float rise, int steps)
            {
                float run = length / steps, stepRise = rise / steps;
                var rot = Quaternion.LookRotation(dir);
                if (!hasArt)
                    for (int i = 0; i < steps; i++)
                    {
                        float top = y0 + (i + 1) * stepRise;
                        var step = Primitive(PrimitiveType.Cube, "Step", root.transform, start + dir * ((i + 0.5f) * run) + Vector3.up * (top * 0.5f), new Vector3(W, top, run), i % 2 == 0 ? m.Wood : m.WoodDark, false);
                        step.transform.localRotation = rot;
                    }
                var go = new GameObject("Ramp");
                go.transform.SetParent(root.transform, false);
                float angle = Mathf.Atan2(rise, length) * Mathf.Rad2Deg, slopeLen = Mathf.Sqrt(rise * rise + length * length);
                go.transform.localPosition = start + dir * (length * 0.5f) + Vector3.up * (y0 + rise * 0.5f - 0.05f);
                go.transform.localRotation = rot * Quaternion.Euler(-angle, 0f, 0f);
                var ramp = go.AddComponent<BoxCollider>();
                ramp.size = new Vector3(W - 0.1f, 0.1f, slopeLen + 0.15f);
                ramps.Add(ramp);
            }

            if (turn == 0)
            {
                const float L = Staircase.Length;
                box.center = new Vector3(0f, (H + 1.3f) * 0.5f, 0f);
                box.size = new Vector3(W, H + 1.3f, L);
                FlightOf(new Vector3(0f, 0f, -L * 0.5f), Vector3.forward, L, 0f, H, 16);
                if (!hasArt)
                {
                    float slope = Mathf.Atan2(H, L) * Mathf.Rad2Deg, len = Mathf.Sqrt(H * H + L * L);
                    foreach (float side in new[] { -1f, 1f })
                    {
                        var rail = Primitive(PrimitiveType.Cube, "Handrail", root.transform, new Vector3(side * (W * 0.5f - 0.03f), H * 0.5f + 0.95f, 0f), new Vector3(0.05f, 0.06f, len), m.Brass, false);
                        rail.transform.localRotation = Quaternion.Euler(-slope, 0f, 0f);
                    }
                }
            }
            else
            {
                const float S = Staircase.TurnSize, F = Staircase.Flight;
                float half = S * 0.5f, mid = H * 0.5f;
                box.center = new Vector3(0f, (H + 1.3f) * 0.5f, 0f);
                box.size = new Vector3(S, H + 1.3f, S);
                float firstX = -turn * (half - W * 0.5f);
                // First flight up +Z, then the half landing, then the second flight towards the turn.
                FlightOf(new Vector3(firstX, 0f, -half), Vector3.forward, F, 0f, mid, 8);
                var landing = new GameObject("Landing");
                landing.transform.SetParent(root.transform, false);
                landing.transform.localPosition = new Vector3(firstX, mid - 0.05f, half - W * 0.5f);
                var landingBox = landing.AddComponent<BoxCollider>();
                landingBox.size = new Vector3(W, 0.1f, W);
                ramps.Add(landingBox);
                if (!hasArt) Primitive(PrimitiveType.Cube, "LandingBlock", root.transform, new Vector3(firstX, mid * 0.5f, half - W * 0.5f), new Vector3(W, mid, W), m.WoodDark, false);
                FlightOf(new Vector3(-turn * (half - W), 0f, half - W * 0.5f), new Vector3(turn, 0f, 0f), F, mid, mid, 8);
            }
            var stairs = root.AddComponent<Staircase>();
            var so = new SerializedObject(stairs);
            so.FindProperty("turn").intValue = turn;
            var list = so.FindProperty("ramps");
            list.arraySize = ramps.Count;
            for (int i = 0; i < ramps.Count; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = ramps[i];
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void BuildSpiritsBar(GameObject root, Palette m, BoxCollider box)
        {
            BuildBackBar(root, m, box, bottles: false);
            root.AddComponent<SpiritsBar>();
            bool art = ArtProp(root.transform, "Prop_SpiritsRail", Vector3.zero) != null;
            if (!art)
            {
                Primitive(PrimitiveType.Cube, "Rail", root.transform, new Vector3(0f, 1.66f, -0.19f), new Vector3(0.95f, 0.03f, 0.03f), m.Brass, false);
                Primitive(PrimitiveType.Cube, "Backboard", root.transform, new Vector3(0f, 1.4f, -0.215f), new Vector3(1f, 0.95f, 0.02f), m.WoodDark, false);
            }
            var kinds = new[] { SpiritKind.Gin, SpiritKind.Vodka, SpiritKind.Rum, SpiritKind.Whisky };
            for (int i = 0; i < kinds.Length; i++)
            {
                float x = -0.36f + i * 0.24f;
                var optic = new GameObject("Optic_" + kinds[i]);
                optic.transform.SetParent(root.transform, false);
                optic.transform.localPosition = new Vector3(x, 0f, -0.15f);
                Renderer bottle = null;
                if (!art)
                {
                    bottle = Primitive(PrimitiveType.Cylinder, "Bottle", optic.transform, new Vector3(0f, 1.5f, 0f), new Vector3(0.085f, 0.13f, 0.085f), m.SpiritBottle, false).GetComponent<Renderer>();
                    Primitive(PrimitiveType.Cylinder, "Measure", optic.transform, new Vector3(0f, 1.33f, 0f), new Vector3(0.05f, 0.04f, 0.05f), m.Glass, false);
                    Primitive(PrimitiveType.Cube, "Lever", optic.transform, new Vector3(0f, 1.28f, 0.03f), new Vector3(0.03f, 0.03f, 0.06f), m.Brass, false);
                }
                else
                {
                    foreach (var r in root.GetComponentsInChildren<Renderer>())
                        if (r.name.Contains("Bottle_" + kinds[i])) bottle = r;
                }
                var col = optic.AddComponent<BoxCollider>();
                col.center = new Vector3(0f, 1.42f, 0f);
                col.size = new Vector3(0.2f, 0.42f, 0.16f);
                var so = optic.AddComponent<SpiritOptic>();
                var sso = new SerializedObject(so);
                sso.FindProperty("kind").intValue = (int)kinds[i];
                if (bottle != null) sso.FindProperty("bottle").objectReferenceValue = bottle;
                sso.ApplyModifiedPropertiesWithoutUndo();
            }

            // The mixer gun in its holster (right) and the ice & garnish tray (left) on the top.
            var gun = new GameObject("MixerGun");
            gun.transform.SetParent(root.transform, false);
            gun.transform.localPosition = new Vector3(0.36f, 0.93f, 0.08f);
            if (ArtProp(gun.transform, "Prop_MixerGun", Vector3.zero) == null)
            {
                Primitive(PrimitiveType.Cylinder, "Holster", gun.transform, new Vector3(0f, 0.08f, 0f), new Vector3(0.06f, 0.08f, 0.06f), m.Metal, false);
                Primitive(PrimitiveType.Cube, "Gun", gun.transform, new Vector3(0f, 0.19f, 0.02f), new Vector3(0.05f, 0.08f, 0.1f), m.WoodDark, false);
            }
            var gunCol = gun.AddComponent<BoxCollider>();
            gunCol.center = new Vector3(0f, 0.12f, 0f);
            gunCol.size = new Vector3(0.16f, 0.26f, 0.18f);
            gun.AddComponent<MixStation>();

            var tray = new GameObject("GarnishTray");
            tray.transform.SetParent(root.transform, false);
            tray.transform.localPosition = new Vector3(-0.3f, 0.93f, 0.08f);
            if (ArtProp(tray.transform, "Prop_GarnishTray", Vector3.zero) == null)
            {
                Primitive(PrimitiveType.Cube, "Tray", tray.transform, new Vector3(0f, 0.025f, 0f), new Vector3(0.34f, 0.05f, 0.16f), m.Metal, false);
                Material[] bits = { m.Ice, m.Lime, m.Lemon, m.Mint };
                for (int i = 0; i < bits.Length; i++)
                    Primitive(PrimitiveType.Cube, "Bit", tray.transform, new Vector3(-0.12f + i * 0.08f, 0.055f, 0f), new Vector3(0.065f, 0.025f, 0.12f), bits[i], false);
            }
            var trayCol = tray.AddComponent<BoxCollider>();
            trayCol.center = new Vector3(0f, 0.05f, 0f);
            trayCol.size = new Vector3(0.36f, 0.12f, 0.2f);
            var station = tray.AddComponent<MixStation>();
            var tso = new SerializedObject(station);
            tso.FindProperty("garnishTray").boolValue = true;
            tso.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void BuildBarFridge(GameObject root, Palette m, BoxCollider box)
        {
            var bottles = new List<GameObject>();
            var art = ArtProp(root.transform, "Prop_BarFridge", Vector3.zero);
            if (art == null)
            {
                Primitive(PrimitiveType.Cube, "Cabinet", root.transform, new Vector3(0f, 0.45f, -0.02f), new Vector3(1f, 0.9f, 0.43f), m.WoodDark, false);
                Primitive(PrimitiveType.Cube, "Top", root.transform, new Vector3(0f, 0.915f, 0f), new Vector3(1.0f, 0.03f, 0.47f), m.Metal, false);
                Primitive(PrimitiveType.Cube, "Inside", root.transform, new Vector3(0f, 0.47f, 0.18f), new Vector3(0.9f, 0.74f, 0.04f), m.Metal, false);
                Primitive(PrimitiveType.Cube, "Doors", root.transform, new Vector3(0f, 0.47f, 0.215f), new Vector3(0.92f, 0.76f, 0.02f), m.Glass, false);
                Primitive(PrimitiveType.Cube, "Handle", root.transform, new Vector3(0f, 0.8f, 0.232f), new Vector3(0.5f, 0.02f, 0.02f), m.Brass, false);
            }
            // The cool glow spilling out of the glass (the art's strip light is emissive only).
            var glow = Child(root, "FridgeLight", new Vector3(0f, 0.78f, 0.12f), Quaternion.identity);
            var light = glow.gameObject.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(0.75f, 0.88f, 1f);
            light.intensity = 0.6f;
            light.range = 0.9f;
            light.shadows = LightShadows.None;
            // Bottles on two shelves behind the glass (art: children named Bottle_*), shown as the fridge fills.
            if (art != null)
                foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
                    if (t.name.StartsWith("Bottle_")) bottles.Add(t.gameObject);
            if (bottles.Count == 0)
                for (int shelf = 0; shelf < 2; shelf++)
                    for (int i = 0; i < 8; i++)
                    {
                        var b = Primitive(PrimitiveType.Cylinder, $"Bottle_{shelf}_{i}", root.transform,
                            new Vector3(-0.37f + i * 0.105f, 0.22f + shelf * 0.34f, 0.12f), new Vector3(0.06f, 0.11f, 0.06f), shelf == 0 ? m.Brass : m.WoodDark, false);
                        bottles.Add(b);
                    }
            box.center = new Vector3(0f, 0.465f, 0f); box.size = new Vector3(1f, 0.93f, 0.45f);
            var piece = root.AddComponent<BarPiece>();
            var so = new SerializedObject(piece);
            so.FindProperty("kind").intValue = (int)BarPieceKind.BackBar;
            var staffPoint = Child(root, "StaffPoint", new Vector3(0f, 0f, 0.65f), Quaternion.identity);
            so.FindProperty("staffPoint").objectReferenceValue = staffPoint;
            so.FindProperty("fixtureSlot").objectReferenceValue = Child(root, "FixtureSlot", new Vector3(0f, 0.93f, 0f), Quaternion.identity);
            so.ApplyModifiedPropertiesWithoutUndo();

            var fridge = root.AddComponent<BarFridge>();
            var fso = new SerializedObject(fridge);
            fso.FindProperty("staffPoint").objectReferenceValue = staffPoint;
            if (_bottlePrefab != null) fso.FindProperty("bottlePrefab").objectReferenceValue = _bottlePrefab.GetComponent<NetworkObject>();
            var list = fso.FindProperty("shelfBottles");
            list.arraySize = bottles.Count;
            for (int i = 0; i < bottles.Count; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = bottles[i];
            fso.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>A beer tap on a counter: spout and drip tray face the staff side (-Z). Origin = counter top.</summary>
        private static void BuildTapFixture(GameObject root, Palette m, BoxCollider box, FurnitureType type)
        {
            DrinkType drink = type == FurnitureType.TapBitter ? DrinkType.Bitter : type == FurnitureType.TapCider ? DrinkType.Cider : DrinkType.Lager;
            Material handleMat = drink == DrinkType.Bitter ? m.HandleBitter : drink == DrinkType.Cider ? m.HandleCider : m.HandleLager;
            Material streamMat = drink == DrinkType.Bitter ? m.StreamBitter : drink == DrinkType.Cider ? m.StreamCider : m.StreamLager;

            var pivot = Child(root, "HandlePivot", new Vector3(0f, 0.395f, 0f), Quaternion.identity);
            string artName = drink == DrinkType.Bitter ? "Prop_TapBitter" : drink == DrinkType.Cider ? "Prop_TapCider" : "Prop_TapLager";
            var art = ArtProp(root.transform, artName, Vector3.zero);
            Transform artHandle = art != null ? FindChildDeep(art.transform, artName + "_Handle") : null;
            if (art != null && artHandle != null)
            {
                // The handle mesh's origin is its pivot: hang it off HandlePivot so BeerTap can pull it.
                PrefabUtility.UnpackPrefabInstance(art, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                artHandle.SetParent(pivot, true);
                if ((artHandle.localPosition).sqrMagnitude > 0.01f * 0.01f)
                    Debug.LogWarning($"[Art] {artName}_Handle's origin is {artHandle.localPosition} from the tap's HandlePivot (expected 0,0.395,0 on the tap)");
            }
            else
            {
                if (art != null) Object.DestroyImmediate(art);
                Primitive(PrimitiveType.Cube, "Post", root.transform, new Vector3(0f, 0.18f, 0f), new Vector3(0.05f, 0.36f, 0.05f), m.Brass, false);
                Primitive(PrimitiveType.Cube, "Crossbar", root.transform, new Vector3(0f, 0.36f, 0f), new Vector3(0.18f, 0.07f, 0.09f), m.Brass, false);
                Primitive(PrimitiveType.Cube, "DripTray", root.transform, new Vector3(0f, 0.01f, -0.12f), new Vector3(0.3f, 0.02f, 0.2f), m.Dark, false);
                Primitive(PrimitiveType.Cube, "Handle", pivot, new Vector3(0f, 0.09f, 0f), new Vector3(0.035f, 0.16f, 0.035f), handleMat, false);
                Primitive(PrimitiveType.Cube, "SpoutVisual", root.transform, new Vector3(0f, 0.33f, -0.1f), new Vector3(0.03f, 0.08f, 0.03f), m.Brass, false);
            }
            // The pump clip on the customer side of the handle, so it rocks with every pull (pass 4).
            string clip = drink == DrinkType.Bitter ? "Prop_PumpClip_Bitter" : drink == DrinkType.Cider ? "Prop_PumpClip_Cider" : "Prop_PumpClip_Lager";
            ArtProp(pivot, clip, new Vector3(0f, 0.035f, 0.024f));
            var spout = Child(root, "Spout", new Vector3(0f, 0.29f, -0.12f), Quaternion.identity);

            var stream = Primitive(PrimitiveType.Cylinder, "Stream", root.transform, new Vector3(0f, 0.155f, -0.12f), new Vector3(0.012f, 0.135f, 0.012f), streamMat, false);
            stream.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            stream.SetActive(false);

            var trayGlass = Primitive(PrimitiveType.Cylinder, "TrayGlass", root.transform, new Vector3(0f, 0.095f, -0.12f), new Vector3(0.085f, 0.075f, 0.085f), m.Glass, false);
            var trayLiquid = Primitive(PrimitiveType.Cylinder, "Liquid", trayGlass.transform, new Vector3(0f, -0.5f, 0f), new Vector3(0.86f, 0.5f, 0.86f), m.Liquid, false);
            trayLiquid.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trayLiquid.SetActive(false);
            ArtGlassLook(trayGlass, m.Glass);
            trayGlass.SetActive(false);

            // Collider round the post only: the drip tray in front must stay clear, or a glass put down
            // there gets shoved straight back out by the physics.
            box.center = new Vector3(0f, 0.25f, 0.02f); box.size = new Vector3(0.2f, 0.5f, 0.14f);
            AddFixture(root, BarFixtureKind.Tap);
            var beerTap = root.AddComponent<BeerTap>();
            var so = new SerializedObject(beerTap);
            so.FindProperty("drink").intValue = (int)drink;
            so.FindProperty("spout").objectReferenceValue = spout;
            so.FindProperty("handle").objectReferenceValue = pivot;
            so.FindProperty("stream").objectReferenceValue = stream;
            so.FindProperty("trayGlass").objectReferenceValue = trayGlass;
            so.FindProperty("trayLiquid").objectReferenceValue = trayLiquid.transform;
            so.FindProperty("trayLiquidRenderer").objectReferenceValue = trayLiquid.GetComponent<Renderer>();
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>The glass rack (shows the clean glasses; take one / put one back). Origin = bar top.</summary>
        private static void BuildRackFixture(GameObject root, Palette m, BoxCollider box, GameObject glassPrefab)
        {
            Primitive(PrimitiveType.Cube, "Rack", root.transform, new Vector3(0f, 0.05f, 0f), new Vector3(0.62f, 0.1f, 0.36f), m.Metal, false);
            ArtSkin(root, "Prop_GlassRack", "Rack");
            var rackGlasses = new List<GameObject>();
            for (int row = 0; row < 2; row++)
                for (int i = 0; i < 6; i++)
                    rackGlasses.Add(Primitive(PrimitiveType.Cylinder, $"RackGlass_{rackGlasses.Count}", root.transform,
                        new Vector3(-0.25f + i * 0.1f, 0.175f, -0.08f + row * 0.16f), new Vector3(0.085f, 0.075f, 0.085f), m.Glass, false));
            foreach (var g in rackGlasses) ArtGlassLook(g, m.Glass);

            var label = WorldCanvas("Label", root.transform, new Vector3(0f, 0.42f, 0f), new Vector2(300f, 60f), 0.0025f);
            var text = UiElement<Text>("Text", label, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(300f, 60f));
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = 34;
            text.fontStyle = FontStyle.Bold;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = Color.white;
            text.gameObject.AddComponent<Outline>().effectColor = Color.black;

            box.center = new Vector3(0f, 0.12f, 0f); box.size = new Vector3(0.62f, 0.24f, 0.36f);
            AddFixture(root, BarFixtureKind.GlassRack);
            var rack = root.AddComponent<GlassRack>();
            SetRef(rack, "glassPrefab", glassPrefab.GetComponent<NetworkObject>());
            SetRef(rack, "spawnPoint", Child(root, "SpawnPoint", new Vector3(0f, 0.28f, 0f), Quaternion.identity));
            SetRef(rack, "countLabel", text);
            SetRefs(rack, "rackGlasses", rackGlasses.Cast<Object>().ToArray());
        }

        /// <summary>Sink (left half) and drainer (right half). Origin = bar top.</summary>
        private static void BuildSinkFixture(GameObject root, Palette m, BoxCollider box)
        {
            Primitive(PrimitiveType.Cube, "Basin", root.transform, new Vector3(-0.22f, 0.02f, 0f), new Vector3(0.52f, 0.04f, 0.4f), m.Metal, false);
            Primitive(PrimitiveType.Cube, "Water", root.transform, new Vector3(-0.22f, 0.045f, 0f), new Vector3(0.44f, 0.01f, 0.32f), m.Liquid, false);
            Primitive(PrimitiveType.Cylinder, "Tap", root.transform, new Vector3(-0.46f, 0.15f, 0f), new Vector3(0.04f, 0.15f, 0.04f), m.Metal, false);
            Primitive(PrimitiveType.Cube, "Drainer", root.transform, new Vector3(0.27f, 0.01f, 0f), new Vector3(0.45f, 0.02f, 0.4f), m.Metal, false);
            var spray = Primitive(PrimitiveType.Cylinder, "Spray", root.transform, new Vector3(-0.22f, 0.17f, 0f), new Vector3(0.04f, 0.12f, 0.04f), m.Glass, false);
            ArtSkin(root, "Prop_GlassSink", "Basin", "Tap", "Drainer"); // keeps the water and the spray
            spray.SetActive(false);
            var spots = new List<Transform>();
            for (int row = 0; row < 2; row++)
                for (int i = 0; i < 3; i++)
                    spots.Add(Child(root, $"DrainerSpot_{spots.Count}", new Vector3(0.12f + i * 0.15f, 0.095f, -0.09f + row * 0.18f), Quaternion.identity));

            var label = WorldCanvas("Label", root.transform, new Vector3(0f, 0.35f, 0f), new Vector2(300f, 60f), 0.0025f);
            var text = UiElement<Text>("Text", label, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(300f, 60f));
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = 30;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = new Color(1f, 0.85f, 0.6f);
            text.gameObject.AddComponent<Outline>().effectColor = Color.black;

            // Solid round the basin only; the drainer is a thin slab glasses sit on. (A box over the drainer
            // had washed glasses spawn inside it and get fired back out.)
            box.center = new Vector3(-0.23f, 0.06f, 0f); box.size = new Vector3(0.54f, 0.12f, 0.42f);
            var drainerTop = new GameObject("DrainerTop");
            drainerTop.transform.SetParent(root.transform, false);
            var slab = drainerTop.AddComponent<BoxCollider>();
            slab.center = new Vector3(0.27f, 0.01f, 0f); slab.size = new Vector3(0.46f, 0.02f, 0.42f);
            AddFixture(root, BarFixtureKind.Sink);
            var sink = root.AddComponent<SinkFixture>();
            SetRefs(sink, "drainerSpots", spots.Cast<Object>().ToArray());
            SetRef(sink, "sprayVisual", spray);
            SetRef(sink, "label", text);
        }

        // ------------------------------------------------------------------ darts

        /// <summary>
        /// A dartboard on a backboard with the score chalkboard beside it. Root forward = the way the board
        /// faces (into the room); back it against a wall. The oche is marked 2.37 m in front.
        /// </summary>
        private static void BuildDartboard(GameObject root, Palette m, BoxCollider box)
        {
            const float boardHeight = 1.73f;
            Primitive(PrimitiveType.Cube, "Backboard", root.transform, new Vector3(0f, 1.6f, 0.03f), new Vector3(1.9f, 1.1f, 0.04f), m.WoodDark, false);
            Primitive(PrimitiveType.Cube, "Surround", root.transform, new Vector3(0.45f, boardHeight, 0.055f), new Vector3(0.62f, 0.62f, 0.01f), m.Dark, false);

            var boardRoot = new GameObject("Board").transform;
            boardRoot.SetParent(root.transform, false);
            boardRoot.localPosition = new Vector3(0.45f, boardHeight, 0.06f);
            // Concentric discs, biggest first, each a hair further out.
            var discs = new (float radius, Material mat)[]
            {
                (0.225f, m.Dark), (0.170f, m.Customer), (0.162f, m.Ceiling), (0.107f, m.Felt), (0.099f, m.Ceiling), (0.016f, m.Felt), (0.00635f, m.Customer),
            };
            for (int i = 0; i < discs.Length; i++)
            {
                var d = Primitive(PrimitiveType.Cylinder, $"Disc_{i}", boardRoot, new Vector3(0f, 0f, 0.004f * i),
                    new Vector3(discs[i].radius * 2f, 0.004f, discs[i].radius * 2f), discs[i].mat, false);
                d.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            }
            for (int s = 0; s < 10; s++)
            {
                var spoke = Primitive(PrimitiveType.Cube, $"Wire_{s}", boardRoot, new Vector3(0f, 0f, 0.03f), new Vector3(0.003f, 0.34f, 0.002f), m.Metal, false);
                spoke.transform.localRotation = Quaternion.Euler(0f, 0f, 9f + s * 18f);
            }
            var face = Child(boardRoot.gameObject, "Face", Vector3.zero, Quaternion.identity);
            ArtSkin(root, "Prop_Dartboard", "Backboard", "Surround", "Board");

            // Three darts (moved into place by the board when thrown).
            var darts = new Object[3];
            for (int i = 0; i < darts.Length; i++)
            {
                var dart = new GameObject($"Dart_{i}");
                dart.transform.SetParent(root.transform, false);
                Primitive(PrimitiveType.Cylinder, "Barrel", dart.transform, new Vector3(0f, 0f, 0.04f), new Vector3(0.012f, 0.04f, 0.012f), m.Metal, false)
                    .transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                Primitive(PrimitiveType.Cube, "Flight", dart.transform, new Vector3(0f, 0f, 0.1f), new Vector3(0.04f, 0.002f, 0.04f), i == 0 ? m.Customer : i == 1 ? m.Hazard : m.Felt, false);
                ArtSkin(dart.transform, "Prop_Dart", Vector3.zero, 0f);
                dart.SetActive(false);
                darts[i] = dart;
            }

            // A dart that flies in whenever anyone throws, and the thrower's aim marker (M20 minigame).
            var flying = new GameObject("FlyingDart");
            flying.transform.SetParent(root.transform, false);
            Primitive(PrimitiveType.Cylinder, "Barrel", flying.transform, new Vector3(0f, 0f, 0.04f), new Vector3(0.012f, 0.04f, 0.012f), m.Metal, false)
                .transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            Primitive(PrimitiveType.Cube, "Flight", flying.transform, new Vector3(0f, 0f, 0.1f), new Vector3(0.04f, 0.002f, 0.04f), m.Customer, false);
            ArtSkin(flying.transform, "Prop_Dart", Vector3.zero, 0f);
            flying.SetActive(false);
            var reticle = new GameObject("Reticle");
            reticle.transform.SetParent(root.transform, false);
            var dot = Primitive(PrimitiveType.Cylinder, "Dot", reticle.transform, Vector3.zero, new Vector3(0.014f, 0.0005f, 0.014f), UnlitMat("DartReticle", new Color(1f, 0.2f, 0.15f)), false);
            dot.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            var ring = Primitive(PrimitiveType.Cylinder, "Ring", reticle.transform, new Vector3(0f, 0f, 0.0005f), new Vector3(0.04f, 0.0003f, 0.04f), UnlitMat("DartReticleRing", new Color(1f, 1f, 1f, 0.6f)), false);
            ring.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            foreach (var r in reticle.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            reticle.SetActive(false);

            // Score chalkboard beside the board.
            Primitive(PrimitiveType.Cube, "Chalkboard", root.transform, new Vector3(-0.45f, 1.6f, 0.055f), new Vector3(0.85f, 0.6f, 0.01f), m.Dark, false);
            AlignFront(ArtSkin(root, "Prop_DartsChalkboard", "Chalkboard"), root.transform, 0.058f); // the scores are drawn at 0.062
            var canvas = WorldCanvas("DartsScores", root.transform, new Vector3(-0.45f, 1.6f, 0.062f), new Vector2(820f, 560f), 0.001f);
            var bill = canvas.GetComponent<Billboard>();
            if (bill != null) Object.DestroyImmediate(bill);
            canvas.localRotation = Quaternion.Euler(0f, 180f, 0f); // readable from in front
            var text = UiElement<Text>("Text", canvas, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(780f, 540f));
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = 34;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = new Color(0.95f, 0.95f, 0.9f);
            text.supportRichText = true;
            text.text = Loc.Key("DARTS");

            // The oche: a line on the floor 2.37 m out, facing the board.
            var oche = Child(root, "Oche", new Vector3(0.45f, 0f, 2.37f), Quaternion.Euler(0f, 180f, 0f));
            Primitive(PrimitiveType.Cube, "OcheLine", root.transform, new Vector3(0.45f, 0.006f, 2.37f), new Vector3(0.6f, 0.01f, 0.05f), m.Hazard, false);

            box.center = new Vector3(0f, 1.6f, 0.04f); box.size = new Vector3(1.9f, 1.1f, 0.08f);
            var board = root.AddComponent<Games.DartBoard>();
            SetRef(board, "face", face);
            SetRef(board, "oche", oche);
            SetRefs(board, "dartVisuals", darts);
            SetRef(board, "scoreText", text);
            SetRef(board, "reticle", reticle.transform);
            SetRef(board, "flyingDart", flying.transform);
        }

        // ------------------------------------------------------------------ toilets and office (B3)

        /// <summary>
        /// A walk-in toilet cubicle, 1.25 m x 1.5 m. Toilet at the back (+Z), door gap at the front (-Z).
        /// The root collider is a trigger footprint so customers can walk in; the partitions are solid.
        /// </summary>
        private static BoxCollider[] BuildToiletCubicle(GameObject root, Palette m, BoxCollider box)
        {
            const float w = 1.25f, d = 1.5f, h = 2f, t = 0.05f, gap = 0.8f;
            var parts = new List<BoxCollider>
            {
                Block("Side_L", root.transform, new Vector3(-w / 2f + t / 2f, h / 2f, 0f), new Vector3(t, h, d), m.Cubicle).GetComponent<BoxCollider>(),
                Block("Side_R", root.transform, new Vector3(w / 2f - t / 2f, h / 2f, 0f), new Vector3(t, h, d), m.Cubicle).GetComponent<BoxCollider>(),
                Block("Back", root.transform, new Vector3(0f, h / 2f, d / 2f - t / 2f), new Vector3(w, h, t), m.Cubicle).GetComponent<BoxCollider>(),
            };
            float panel = (w - gap) / 2f;
            foreach (float side in new[] { -1f, 1f })
                parts.Add(Block(side < 0 ? "Front_L" : "Front_R", root.transform, new Vector3(side * (w / 2f - panel / 2f), h / 2f, -d / 2f + t / 2f),
                    new Vector3(panel, h, t), m.Cubicle).GetComponent<BoxCollider>());
            // The door hangs open against the right-hand partition (no collider, so nobody snags on it).
            Primitive(PrimitiveType.Cube, "Door", root.transform, new Vector3(gap / 2f + 0.03f, 0.95f, -d / 2f + 0.4f), new Vector3(0.04f, 1.8f, 0.76f), m.Cubicle, false);
            // Kenney models face -Z at yaw 0: the toilet faces out of the door.
            Prop(root.transform, "toilet", new Vector3(0f, 0f, 0.36f), 0f, new Vector3(0.45f, 0.8f, 0.7f), m.Ceiling, collider: false);
            // The modelled cubicle's door is closed at 0: swing it open inwards so customers can walk in.
            var cubicleArt = ArtSkin(root, "Prop_ToiletCubicle");
            var artDoor = ArtChild(cubicleArt, "Door");
            Quaternion doorClosed = Quaternion.identity, doorOpen = Quaternion.identity;
            if (artDoor != null)
            {
                doorClosed = artDoor.localRotation;
                doorOpen = Quaternion.Euler(0f, 90f, 0f) * doorClosed;
                artDoor.localRotation = doorOpen;
            }

            box.center = new Vector3(0f, h / 2f, 0f); box.size = new Vector3(w, h, d);
            box.isTrigger = true;
            // Grime round the bowl once it's dirty (ToiletCubicle shows it).
            var mess = new GameObject("Mess");
            mess.transform.SetParent(root.transform, false);
            Primitive(PrimitiveType.Cylinder, "Puddle", mess.transform, new Vector3(0.05f, 0.006f, 0.05f), new Vector3(0.6f, 0.004f, 0.5f), m.Grime, false);
            Primitive(PrimitiveType.Cube, "Paper", mess.transform, new Vector3(-0.3f, 0.01f, -0.25f), new Vector3(0.15f, 0.01f, 0.1f), m.Ceiling, false);
            mess.SetActive(false);
            root.AddComponent<NetworkObject>(); // before the NetworkBehaviour
            var cubicle = root.AddComponent<ToiletCubicle>();
            SetRef(cubicle, "messVisual", mess);
            if (artDoor != null)
            {
                // It swings shut while someone's in (the greybox door just hangs open).
                SetRef(cubicle, "door", artDoor);
                var cso = new SerializedObject(cubicle);
                cso.FindProperty("doorOpen").quaternionValue = doorOpen;
                cso.FindProperty("doorClosed").quaternionValue = doorClosed;
                cso.ApplyModifiedPropertiesWithoutUndo();
            }
            SetRef(cubicle, "useSpot", Child(root, "UseSpot", new Vector3(0f, 0f, -0.2f), Quaternion.LookRotation(Vector3.back)));
            return parts.ToArray();
        }

        /// <summary>A hand basin with a mirror above; its back (+Z) goes against a wall, customers stand at -Z.</summary>
        private static void BuildHandBasin(GameObject root, Palette m, BoxCollider box)
        {
            Prop(root.transform, "bathroomSink", Vector3.zero, 0f, new Vector3(0.55f, 0.9f, 0.45f), m.Ceiling, collider: false);
            Prop(root.transform, "bathroomMirror", new Vector3(0f, 1.3f, 0.2f), 0f, new Vector3(0.6f, 0.7f, 0.04f), m.Mirror, collider: false);
            ArtSkin(root, "Prop_HandBasin");
            box.center = new Vector3(0f, 0.45f, 0f); box.size = new Vector3(0.55f, 0.9f, 0.45f);
            var basin = root.AddComponent<HandBasin>();
            SetRef(basin, "standSpot", Child(root, "StandSpot", new Vector3(0f, 0f, -0.6f), Quaternion.identity));
        }

        /// <summary>The office desk: monitor, chair, and the laptop (shown once the Laptop upgrade is bought).</summary>
        private static void BuildOfficeDesk(GameObject root, Palette m, BoxCollider box)
        {
            Prop(root.transform, "desk", Vector3.zero, 0f, new Vector3(1.4f, 0.75f, 0.7f), m.WoodDark, collider: false);
            Prop(root.transform, "chairDesk", new Vector3(0f, 0f, -0.6f), 180f, new Vector3(0.55f, 1f, 0.55f), m.Dark, collider: false);
            if (ArtSkin(root, "Prop_OfficeDesk") != null) ArtSkin(root.transform, "Prop_OfficeChair", new Vector3(0f, 0f, -0.6f), 180f, "__nothing__");
            var laptop = Prop(root.transform, "laptop", new Vector3(-0.4f, 0.76f, -0.15f), 0f, new Vector3(0.36f, 0.25f, 0.26f), m.Dark, collider: true);
            laptop.name = "Laptop";
            laptop.AddComponent<LaptopTerminal>();
            box.center = new Vector3(0f, 0.375f, 0f); box.size = new Vector3(1.4f, 0.75f, 0.7f);
            var area = root.AddComponent<ExpansionArea>();
            var so = new SerializedObject(area);
            so.FindProperty("id").intValue = (int)ExpansionId.Laptop;
            so.ApplyModifiedPropertiesWithoutUndo();
            SetRefs(area, "whileLocked", new Object[0]);
            SetRefs(area, "onceUnlocked", laptop);
        }

        /// <summary>Decor items can be moved/sold in build mode too.</summary>
        private static void MakeDecorPlaceable(GameObject root)
        {
            var placeable = root.AddComponent<Placeable>();
            var so = new SerializedObject(placeable);
            so.FindProperty("isDecor").boolValue = true;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ------------------------------------------------------------------ in the scene

        /// <summary>The build manager (server), the overhead camera and the floor grid.</summary>
        private static void BuildBuildSystem(Palette m, IEnumerable<BuildManager.FurnitureSave> defaultLayout,
            IEnumerable<BuildManager.FurnitureSave> classicLayout, IEnumerable<BuildManager.FurnitureSave> starterLayout = null)
        {
            var go = new GameObject("BuildManager");
            go.AddComponent<NetworkObject>();
            var manager = go.AddComponent<BuildManager>();
            SetRefs(manager, "furniturePrefabs", _furniturePrefabs.Select(p => (Object)p.GetComponent<NetworkObject>()).ToArray());
            var so = new SerializedObject(manager);
            void WriteLayout(string field, IEnumerable<BuildManager.FurnitureSave> pieces)
            {
                var list = so.FindProperty(field);
                var layout = pieces.ToArray();
                list.arraySize = layout.Length;
                for (int i = 0; i < layout.Length; i++)
                {
                    var e = list.GetArrayElementAtIndex(i);
                    e.FindPropertyRelative("type").intValue = layout[i].type;
                    e.FindPropertyRelative("position").vector3Value = layout[i].position;
                    e.FindPropertyRelative("yaw").floatValue = layout[i].yaw;
                }
            }
            WriteLayout("defaultLayout", defaultLayout);
            WriteLayout("classicLayout", classicLayout);
            if (starterLayout != null) WriteLayout("starterLayout", starterLayout);
            so.ApplyModifiedPropertiesWithoutUndo();

            var camGo = new GameObject("BuildCamera");
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 50f;
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 120f;
            camGo.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = true;
            cam.enabled = false;
            _buildCamera = cam;

            var grid = GameObject.CreatePrimitive(PrimitiveType.Quad);
            grid.name = "BuildGrid";
            Object.DestroyImmediate(grid.GetComponent<Collider>());
            grid.transform.SetPositionAndRotation(new Vector3(2.5f, 0.012f, 3f), Quaternion.Euler(90f, 0f, 0f));
            grid.transform.localScale = new Vector3(29f, 24f, 1f);
            grid.GetComponent<Renderer>().sharedMaterial = m.Grid;
            grid.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            grid.SetActive(false);
            _buildGrid = grid.GetComponent<Renderer>();

            // Room paint overlay: one texel per half-metre cell over the same area.
            var overlay = GameObject.CreatePrimitive(PrimitiveType.Quad);
            overlay.name = "RoomOverlay";
            Object.DestroyImmediate(overlay.GetComponent<Collider>());
            overlay.transform.SetPositionAndRotation(new Vector3(2.5f, 0.018f, 3f), Quaternion.Euler(90f, 0f, 0f));
            overlay.transform.localScale = new Vector3(29f, 24f, 1f);
            overlay.GetComponent<Renderer>().sharedMaterial = m.RoomOverlay;
            overlay.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            overlay.SetActive(false);
            _roomOverlay = overlay.GetComponent<Renderer>();

            var painter = new GameObject("RoomPainter");
            painter.AddComponent<NetworkObject>();
            var roomPainter = painter.AddComponent<RoomPainter>();
            // Indexed by FloorFinish: None, Carpet, Boards, Tiles, Patio, Decking, Gravel.
            SetRefs(roomPainter, "finishMaterials", null, m.Carpet, m.Floorboards, m.Tiles, m.Patio, m.Decking, m.Gravel);
            _ghostOk = m.GhostOk;
            _ghostBad = m.GhostBad;
            _ghostPlan = m.GhostPlan;
        }

        // ------------------------------------------------------------------ UI

        private static void BuildBuildModeUI(Transform canvas, Font font)
        {
            var res = UiResources();
            var panel = UiElement<Image>("BuildModePanel", canvas, new Vector2(0.5f, 0f), new Vector2(0f, 115f), new Vector2(1900f, 220f));
            panel.color = new Color(0.08f, 0.06f, 0.05f, 0.92f);

            Text MakeText(string name, Vector2 pos, Vector2 size, int fontSize, TextAnchor align)
            {
                var t = UiElement<Text>(name, panel.transform, new Vector2(0.5f, 0.5f), pos, size);
                t.font = font;
                t.fontSize = fontSize;
                t.alignment = align;
                t.color = new Color(1f, 0.93f, 0.8f);
                t.supportRichText = true;
                return t;
            }

            Button MakeButton(string label, Transform parent, Vector2 pos, Vector2 size, int fontSize)
            {
                var go = DefaultControls.CreateButton(res);
                go.name = $"Button_{label}";
                var rt = (RectTransform)go.transform;
                rt.SetParent(parent, false);
                rt.anchoredPosition = pos;
                rt.sizeDelta = size;
                go.GetComponent<Image>().color = new Color(0.95f, 0.78f, 0.45f);
                var t = go.GetComponentInChildren<Text>();
                t.text = label;
                t.font = font;
                t.fontSize = fontSize;
                t.color = new Color(0.12f, 0.07f, 0.03f);
                t.supportRichText = true;
                return go.GetComponent<Button>();
            }

            MakeText("Title", new Vector2(-800f, 80f), new Vector2(280f, 44f), 30, TextAnchor.MiddleLeft).text = Loc.Key("<b>BUILD MODE</b>");
            var furnitureTab = MakeButton(Loc.Key("Furniture"), panel.transform, new Vector2(-615f, 80f), new Vector2(110f, 40f), 20);
            var wallsTab = MakeButton(Loc.Key("Walls"), panel.transform, new Vector2(-500f, 80f), new Vector2(110f, 40f), 20);
            var barTab = MakeButton(Loc.Key("Bar"), panel.transform, new Vector2(-385f, 80f), new Vector2(110f, 40f), 20);
            var fitOutTab = MakeButton(Loc.Key("Fit-out"), panel.transform, new Vector2(-270f, 80f), new Vector2(110f, 40f), 18);
            var decorTab = MakeButton(Loc.Key("Decor"), panel.transform, new Vector2(-155f, 80f), new Vector2(110f, 40f), 20);
            var roomsTab = MakeButton(Loc.Key("Rooms"), panel.transform, new Vector2(-40f, 80f), new Vector2(110f, 40f), 20);
            var floorsTab = MakeButton(Loc.Key("Floors/Walls"), panel.transform, new Vector2(75f, 80f), new Vector2(110f, 40f), 17);
            var kitchenTab = MakeButton(Loc.Key("Kitchen"), panel.transform, new Vector2(190f, 80f), new Vector2(110f, 40f), 20);
            var close = MakeButton(Loc.Key("Done  [B]"), panel.transform, new Vector2(840f, 80f), new Vector2(180f, 40f), 22);
            close.GetComponent<Image>().color = new Color(0.55f, 0.85f, 0.5f);
            MakeText(Loc.Key("Help"), new Vector2(450f, 80f), new Vector2(580f, 40f), 13, TextAnchor.MiddleRight).text =
                Loc.Key("LMB place / pick up · drag walls & rooms · RMB cancel · Q/R rotate · Alt free · X sell · WASD/Scroll · Z/C or MMB turn view");
            var status = MakeText("Status", new Vector2(0f, -88f), new Vector2(1860f, 34f), 20, TextAnchor.MiddleLeft);

            var contentGo = new GameObject("Catalogue", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            var content = (RectTransform)contentGo.transform;
            content.SetParent(panel.transform, false);
            content.anchoredPosition = new Vector2(0f, -8f);
            content.sizeDelta = new Vector2(1860f, 100f);
            var layout = contentGo.GetComponent<HorizontalLayoutGroup>();
            layout.spacing = 10f;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = false;
            layout.childControlHeight = false;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;

            var template = MakeButton("Item", panel.transform, Vector2.zero, new Vector2(170f, 90f), 20);

            var mode = canvas.gameObject.AddComponent<BuildMode>();
            SetRef(mode, "buildCamera", _buildCamera);
            SetRef(mode, "gridRenderer", _buildGrid);
            SetRef(mode, "roomOverlay", _roomOverlay);
            SetRef(mode, "wallsTab", wallsTab);
            SetRef(mode, "barTab", barTab);
            SetRef(mode, "fitOutTab", fitOutTab);
            SetRef(mode, "roomsTab", roomsTab);
            SetRef(mode, "floorsTab", floorsTab);
            SetRef(mode, "kitchenTab", kitchenTab);
            SetRef(mode, "ghostOk", _ghostOk);
            SetRef(mode, "ghostBad", _ghostBad);
            SetRef(mode, "ghostPlan", _ghostPlan);
            SetRef(mode, "panel", panel.gameObject);
            SetRef(mode, "catalogueContent", content);
            SetRef(mode, "buttonTemplate", template);
            SetRef(mode, "furnitureTab", furnitureTab);
            SetRef(mode, "decorTab", decorTab);
            SetRef(mode, "closeButton", close);
            SetRef(mode, "statusText", status);
            var so = new SerializedObject(mode);
            so.FindProperty("hiddenLayer").intValue = BuildHiddenLayerIndex;
            so.ApplyModifiedPropertiesWithoutUndo();
            panel.gameObject.SetActive(false);
        }
    }
}
