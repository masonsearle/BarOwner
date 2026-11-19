using System.Collections.Generic;
using System.Linq;
using BarOwner.Bar;
using BarOwner.Building;
using BarOwner.Customers;
using BarOwner.Day;
using BarOwner.Decor;
using BarOwner.Economy;
using BarOwner.Events;
using BarOwner.Games;
using BarOwner.Interaction;
using BarOwner.Networking;
using BarOwner.Player;
using BarOwner.Saving;
using BarOwner.Staff;
using BarOwner.UI;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace BarOwner.EditorTools
{
    /// <summary>
    /// The corner pub. World axes: +X east, +Z north, ground floor at y = 0, street to the south.
    ///
    ///  z 9 ┌──────────┬────────────┬──────┬──────────┬──────────┐
    ///      │ TOILETS  │  KITCHEN   │ RAMP │  OFFICE  │  STORE   │   YARD (deliveries)
    ///  z 5 │ (exp)    ├────────────┴──────┴──────────┴──────────┤
    ///      │          │            BACK CORRIDOR                 ╞══ back door
    ///  z 3 ├──door────┴──────staff door──┬────────────┬──────────┤
    ///      │ SNUG (start)  [bar counter] │  LOUNGE    │  GAMES   │══ door ══ BEER GARDEN (exp)
    ///      │                             │  (exp)     │  (exp)   │
    /// z -6 └────────front door───────────┴────────────┴──────────┘
    ///     x -9                          x -1         x 4        x 9
    /// Cellar under the yard (x -3..4, z 9..14, floor y -2.6), down the ramp.
    /// </summary>
    public static partial class GreyboxBarBuilder
    {
        private const float WallHeight = 3.2f;
        private const float WallThick = 0.2f;
        private const float DoorHeight = 2.3f;
        private const float CellarFloor = -2.6f;
        private const string KenneyDir = Root + "/Art/Kenney/FurnitureKit";

        // Built as we go, then turned into ExpansionArea components at the end.
        private static Dictionary<ExpansionId, (List<GameObject> locked, List<GameObject> unlocked)> _expansions;

        private static GameObject BuildPub(Palette m, GameObject glassPrefab, GameObject kegPrefab, GameObject customerPrefab,
            GameObject staffPrefab, GameObject[] decorPrefabs)
        {
            _expansions = Expansions.All.ToDictionary(id => id, _ => (new List<GameObject>(), new List<GameObject>()));

            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.11f, 0.1f, 0.13f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.05f, 0.06f, 0.09f);
            RenderSettings.fogStartDistance = 18f;
            RenderSettings.fogEndDistance = 45f;

            var room = new GameObject("Room").transform; // everything walkable/solid: the NavMesh is built from this
            List<Light> publicLights = BuildShell(room, m);
            BuildSnugBar(room, m);
            BuildFurniture(room, m);
            BuildBackOfHouse(room, m);
            BuildOutside(room, m);

            var sockets = BuildCellar(room, m, kegPrefab);
            BuildTaps(m, sockets);
            BuildGlassRackAndTill(m, glassPrefab);
            BuildLooseProps(m, glassPrefab, kegPrefab);

            BuildManagers(publicLights);
            BuildOfficeBoards(m, decorPrefabs);
            BuildFrontOfHouseFittings(m, publicLights);
            BuildCustomerDirector(customerPrefab, glassPrefab, room);
            BuildStaffManager(staffPrefab);
            BuildZones();
            BuildExpansionAreas();
            BuildPostProcessing();
            BuildSpawnPoints();
            return BuildLobbyCamera();
        }

        // ================================================================ shell: floors, walls, ceilings, lights

        private static List<Light> BuildShell(Transform room, Palette m)
        {
            var shell = Group("Shell", room);
            var publicLights = new List<Light>();

            // --- Floors (top surface at y = 0) and ceilings.
            Floor(shell, "Floor_Snug", -9f, -1f, -6f, 3f, m.Carpet);
            Floor(shell, "Floor_Lounge", -1f, 4f, -6f, 3f, m.Carpet);
            Floor(shell, "Floor_Games", 4f, 9f, -6f, 3f, m.Floorboards);
            Floor(shell, "Floor_Toilets", -9f, -6f, 3f, 9f, m.Tiles);
            Floor(shell, "Floor_Corridor", -6f, 9f, 3f, 5f, m.Lino);
            Floor(shell, "Floor_Kitchen", -6f, -1f, 5f, 9f, m.Tiles);
            Floor(shell, "Floor_Office", 1f, 5f, 5f, 9f, m.Floorboards);
            Floor(shell, "Floor_Store", 5f, 9f, 5f, 9f, m.Concrete);
            Ceiling(shell, -9f, 9f, -6f, 9f, m.Nicotine);

            // --- Outer walls.
            WallX(shell, "Wall_South", -6f, -9f, 9f, m.Brick, m.Wallpaper,
                (-5.6f, -4.4f, 0f, DoorHeight),            // front door
                (-8.2f, -6.6f, 0.9f, 2.3f),                // snug window
                (-3.4f, -1.8f, 0.9f, 2.3f),                // snug window
                (0.6f, 2.4f, 0.9f, 2.3f),                  // lounge window
                (5.6f, 7.4f, 0.9f, 2.3f));                 // games window
            WallZ(shell, "Wall_West", -9f, -6f, 9f, m.Brick, m.Wallpaper, (-1.2f, 0.6f, 0.9f, 2.3f));
            WallX(shell, "Wall_North", 9f, -9f, 9f, m.Brick, m.WallBack);
            WallZ(shell, "Wall_East", 9f, -6f, 9f, m.Brick, m.WallBack,
                (0f, 1.2f, 0f, DoorHeight),                // games room → beer garden
                (3.5f, 4.5f, 0f, DoorHeight));             // back door → yard
            Windows(shell, m);

            // --- Inside walls.
            WallX(shell, "Wall_BarBack", 3f, -9f, 9f, m.WallBack, m.Wallpaper,
                (-8.3f, -7.3f, 0f, DoorHeight),            // toilets door (boarded until bought)
                (-2.9f, -1.9f, 0f, DoorHeight));           // staff door behind the bar
            WallX(shell, "Wall_CorridorNorth", 5f, -6f, 9f, m.WallBack, m.WallBack,
                (-4.2f, -3.2f, 0f, DoorHeight),            // kitchen door
                (-1f, 1f, 0f, WallHeight),                 // top of the cellar ramp
                (2.5f, 3.5f, 0f, DoorHeight),              // office door
                (6.5f, 7.5f, 0f, DoorHeight));             // store door
            WallZ(shell, "Wall_ToiletsEast", -6f, 3f, 9f, m.Tiles, m.WallBack);
            WallZ(shell, "Wall_KitchenEast", -1f, 5f, 9f, m.WallBack, m.WallBack);
            WallZ(shell, "Wall_OfficeWest", 1f, 5f, 9f, m.WallBack, m.WallBack);
            WallZ(shell, "Wall_OfficeEast", 5f, 5f, 9f, m.WallBack, m.WallBack);
            WallZ(shell, "Wall_LoungeGames", 4f, -6f, 3f, m.Wallpaper, m.Wallpaper, (-3f, -1.2f, 0f, DoorHeight));

            // Snug/lounge partition: the whole wall is the "knock through" job.
            var partition = Block("Partition_Lounge", shell, new Vector3(-1f, WallHeight / 2f, -1.5f), new Vector3(WallThick, WallHeight, 9f), m.Wallpaper);
            Locked(ExpansionId.Lounge, partition, ComingSoon(shell, "KNOCK THROUGH: COMING SOON", new Vector3(-1.11f, 2.2f, -1.5f), Vector3.left));
            Locked(ExpansionId.Lounge, ComingSoon(shell, "BUILDERS IN", new Vector3(-0.89f, 2.2f, -1.5f), Vector3.right));

            // Boarded-up doorways.
            Locked(ExpansionId.Toilets, Boards(shell, "Boards_Toilets", new Vector3(-7.8f, 0f, 3f), Vector3.forward, 1f, m));
            Locked(ExpansionId.GamesRoom, Boards(shell, "Boards_Games", new Vector3(4f, 0f, -2.1f), Vector3.right, 1.8f, m));
            Locked(ExpansionId.BeerGarden, Boards(shell, "Boards_Garden", new Vector3(9f, 0f, 0.6f), Vector3.right, 1.2f, m));
            Locked(ExpansionId.Kitchen, Boards(shell, "Boards_Kitchen", new Vector3(-3.7f, 0f, 5f), Vector3.forward, 1f, m));

            // Wood panelling (dado) round the snug and lounge: that proper old-pub look.
            Dado(shell, m, new Vector3(-7.3f, 0f, -5.89f), Vector3.right, 3.4f);
            Dado(shell, m, new Vector3(-2.7f, 0f, -5.89f), Vector3.right, 3.4f);
            Dado(shell, m, new Vector3(-8.89f, 0f, -1.5f), Vector3.forward, 9f);
            Dado(shell, m, new Vector3(1.5f, 0f, -5.89f), Vector3.right, 5f);

            // Boarded-up fireplace on the snug's west wall (a decor upgrade later).
            Block("Fireplace_Surround", shell, new Vector3(-8.75f, 0.65f, -2.4f), new Vector3(0.3f, 1.3f, 1.6f), m.Brick);
            Primitive(PrimitiveType.Cube, "Fireplace_Boarded", shell, new Vector3(-8.59f, 0.45f, -2.4f), new Vector3(0.04f, 0.8f, 1.0f), m.Planks, false);
            Block("Mantel", shell, new Vector3(-8.7f, 1.32f, -2.4f), new Vector3(0.45f, 0.08f, 1.9f), m.WoodDark);

            // --- Lights.
            publicLights.Add(Lamp(shell, "Light_Snug_Bar", new Vector3(-4.5f, 2.95f, 1.6f), 2.8f, true, warm: true));
            var flicker = Lamp(shell, "Light_Snug_Front", new Vector3(-5f, 2.95f, -3.6f), 2.4f, false, warm: true);
            flicker.gameObject.AddComponent<FlickeringLight>();
            publicLights.Add(flicker);
            publicLights.Add(Lamp(shell, "Light_Snug_West", new Vector3(-7.6f, 2.95f, -1f), 1.8f, false, warm: true));

            var loungeLight = Lamp(shell, "Light_Lounge", new Vector3(1.5f, 2.95f, -1.5f), 2.6f, false, warm: true);
            Unlocked(ExpansionId.Lounge, loungeLight.gameObject);
            publicLights.Add(loungeLight);
            var gamesLight = Lamp(shell, "Light_Games", new Vector3(6.5f, 2.95f, 0.8f), 2.2f, false, warm: true);
            var poolLight = Lamp(shell, "Light_PoolTable", new Vector3(6.5f, 2.3f, -3.5f), 2.4f, true, warm: false);
            poolLight.color = new Color(1f, 0.95f, 0.8f);
            poolLight.range = 4f;
            Unlocked(ExpansionId.GamesRoom, gamesLight.gameObject, poolLight.gameObject);
            publicLights.Add(gamesLight);
            publicLights.Add(poolLight);
            Unlocked(ExpansionId.Toilets, Lamp(shell, "Light_Toilets", new Vector3(-7.5f, 2.95f, 6f), 1.6f, false, warm: false).gameObject);
            Unlocked(ExpansionId.Kitchen, Lamp(shell, "Light_Kitchen", new Vector3(-3.5f, 2.95f, 7f), 2f, false, warm: false).gameObject);
            Lamp(shell, "Light_Corridor", new Vector3(1.5f, 2.95f, 4f), 1.4f, false, warm: true);
            Lamp(shell, "Light_Office", new Vector3(3f, 2.95f, 7f), 1.8f, false, warm: true);
            Lamp(shell, "Light_Store", new Vector3(7f, 2.95f, 7f), 0.9f, false, warm: true);

            // Signs.
            Sign(shell, "TOILETS", new Vector3(-7.8f, 2.55f, 2.89f), Vector3.back);
            Sign(shell, "STAFF ONLY", new Vector3(-2.4f, 2.55f, 2.89f), Vector3.back);
            Sign(shell, "OFFICE", new Vector3(3f, 2.55f, 4.89f), Vector3.back);
            Sign(shell, "CELLAR", new Vector3(0f, 2.75f, 4.95f), Vector3.back);
            Sign(shell, "STORE", new Vector3(7f, 2.55f, 4.89f), Vector3.back);
            Sign(shell, "KITCHEN", new Vector3(-3.7f, 2.55f, 4.89f), Vector3.back);
            Sign(shell, "DELIVERIES", new Vector3(8.89f, 2.55f, 4f), Vector3.left);
            Sign(shell, "GAMES ROOM", new Vector3(3.89f, 2.55f, -2.1f), Vector3.left);
            Sign(shell, "BEER GARDEN", new Vector3(8.89f, 2.55f, 0.6f), Vector3.left);

            return publicLights;
        }

        private static void Windows(Transform shell, Palette m)
        {
            // Glass panes in the window openings (no collider in the way of light, but solid for players).
            void Pane(Vector3 c, Vector3 size) => Primitive(PrimitiveType.Cube, "WindowPane", shell, c, size, m.WindowGlass, true);
            Pane(new Vector3(-7.4f, 1.6f, -6f), new Vector3(1.6f, 1.4f, 0.04f));
            Pane(new Vector3(-2.6f, 1.6f, -6f), new Vector3(1.6f, 1.4f, 0.04f));
            Pane(new Vector3(1.5f, 1.6f, -6f), new Vector3(1.8f, 1.4f, 0.04f));
            Pane(new Vector3(6.5f, 1.6f, -6f), new Vector3(1.8f, 1.4f, 0.04f));
            Pane(new Vector3(-9f, 1.6f, -0.3f), new Vector3(0.04f, 1.4f, 1.8f));
        }

        // ================================================================ the bar itself (snug)

        private static void BuildSnugBar(Transform room, Palette m)
        {
            var bar = Group("Bar", room);

            // Counter along the north of the snug, x -7..-2; staff get in via the gap at the east end.
            Block("Counter", bar, new Vector3(-4.5f, 0.525f, 1.2f), new Vector3(5f, 1.05f, 0.6f), m.Wood);
            Block("CounterTop", bar, new Vector3(-4.45f, 1.08f, 1.17f), new Vector3(5.2f, 0.06f, 0.8f), m.WoodDark);
            Block("CounterReturn", bar, new Vector3(-7.15f, 0.525f, 1.95f), new Vector3(0.3f, 1.05f, 2.1f), m.Wood);
            Block("CounterReturnTop", bar, new Vector3(-7.15f, 1.08f, 1.95f), new Vector3(0.45f, 0.06f, 2.2f), m.WoodDark);
            Block("FootRail", bar, new Vector3(-4.5f, 0.15f, 0.8f), new Vector3(5f, 0.05f, 0.05f), m.Brass);

            // Back fittings: cabinet + shelves of bottles + mirror.
            Block("BackCabinet", bar, new Vector3(-5.5f, 0.45f, 2.67f), new Vector3(3.4f, 0.9f, 0.45f), m.WoodDark);
            Block("Shelf_Low", bar, new Vector3(-5.5f, 1.35f, 2.78f), new Vector3(3.4f, 0.05f, 0.24f), m.Wood);
            Block("Shelf_High", bar, new Vector3(-5.5f, 1.85f, 2.78f), new Vector3(3.4f, 0.05f, 0.24f), m.Wood);
            Primitive(PrimitiveType.Cube, "BackMirror", bar, new Vector3(-5.5f, 1.6f, 2.885f), new Vector3(3.2f, 0.9f, 0.02f), m.Mirror, false);
            for (int i = 0; i < 12; i++)
            {
                float x = -7.0f + i * 0.27f;
                var bottle = Primitive(PrimitiveType.Cylinder, "Bottle", bar, new Vector3(x, i % 2 == 0 ? 1.52f : 2.02f, 2.78f),
                    new Vector3(0.07f, 0.13f, 0.07f), i % 3 == 0 ? m.BottleGreen : m.BottleBrown, false);
                bottle.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            }

            // Bar stools along the front (decorative: customers stand between them).
            foreach (float x in new[] { -5.7f, -4.5f, -3.3f })
                Prop(bar, "stoolBar", new Vector3(x, 0f, 0.55f), 0f, new Vector3(0.42f, 0.75f, 0.42f), m.WoodDark, collider: false);

            Prop(bar, "radio", new Vector3(-3.7f, 0.9f, 2.7f), 180f, new Vector3(0.35f, 0.22f, 0.15f), m.Dark, collider: false);
        }

        // ================================================================ tables, chairs, sofas…

        private static readonly Vector3[] SnugTables = { new(-7.6f, 0f, -0.8f), new(-7.6f, 0f, -4.2f), new(-2.6f, 0f, -1.4f), new(-2.6f, 0f, -4.3f) };
        private static readonly Vector3[] LoungeTables = { new(0.4f, 0f, -1.2f), new(0.4f, 0f, -4.2f), new(2.6f, 0f, -2.7f) };
        private static readonly Vector3 GamesTable = new(5.2f, 0f, 1.1f);
        private static readonly Vector3 PoolTable = new(6.5f, 0f, -3.5f);
        private static readonly Vector3[] GardenTables = { new(11f, 0f, -4f), new(14f, 0f, -4f), new(11f, 0f, -0.5f), new(14f, 0f, -0.5f) };

        private static void BuildFurniture(Transform room, Palette m)
        {
            var furniture = Group("Furniture", room);

            // The snug's tables and chairs are placeable furniture (build mode): this is just where they start.
            var defaults = new List<BuildManager.FurnitureSave>();
            foreach (var t in SnugTables)
            {
                defaults.Add(new BuildManager.FurnitureSave { type = (int)FurnitureType.Table, position = t, yaw = 0f });
                foreach (var dir in new[] { Vector3.left, Vector3.right, Vector3.forward, Vector3.back })
                    defaults.Add(new BuildManager.FurnitureSave
                    {
                        type = (int)FurnitureType.Chair, position = t + dir * 0.72f, yaw = Quaternion.LookRotation(-dir).eulerAngles.y,
                    });
            }
            BuildBuildSystem(m, defaults);
            foreach (var t in LoungeTables) PubTable(furniture, t, m, ExpansionId.Lounge);

            Prop(furniture, "coatRackStanding", new Vector3(-3.9f, 0f, -5.6f), 0f, new Vector3(0.45f, 1.8f, 0.45f), m.WoodDark, collider: true);
            Prop(furniture, "rugDoormat", new Vector3(-5f, 0.005f, -5.4f), 0f, new Vector3(1.2f, 0.02f, 0.7f), m.Dark, collider: false);
            Prop(furniture, "bookcaseOpenLow", new Vector3(-8.7f, 0f, 1.9f), 90f, new Vector3(1.1f, 1f, 0.35f), m.WoodDark, collider: true);
            Prop(furniture, "trashcan", new Vector3(-1.6f, 0f, -5.6f), 0f, new Vector3(0.35f, 0.5f, 0.35f), m.Metal, collider: true);

            // Lounge extras (appear when the wall comes down).
            Unlocked(ExpansionId.Lounge,
                Prop(furniture, "loungeSofa", new Vector3(2.6f, 0f, 2.3f), 180f, new Vector3(2.0f, 0.8f, 0.85f), m.Customer, collider: true),
                Prop(furniture, "tableCoffee", new Vector3(2.6f, 0f, 1.3f), 0f, new Vector3(1.0f, 0.4f, 0.55f), m.WoodDark, collider: true),
                Prop(furniture, "ceilingFan", new Vector3(1.5f, 2.6f, -1.5f), 0f, new Vector3(1.2f, 0.5f, 1.2f), m.Dark, collider: false));

            // Games room: pool table, darts, a high table.
            var pool = Group("PoolTable", furniture);
            Block("Frame", pool, PoolTable + new Vector3(0f, 0.72f, 0f), new Vector3(2.5f, 0.16f, 1.4f), m.WoodDark);
            Primitive(PrimitiveType.Cube, "Felt", pool, PoolTable + new Vector3(0f, 0.805f, 0f), new Vector3(2.25f, 0.02f, 1.15f), m.Felt, false);
            foreach (var (dx, dz) in new[] { (-1.1f, -0.55f), (1.1f, -0.55f), (-1.1f, 0.55f), (1.1f, 0.55f) })
                Block("Leg", pool, PoolTable + new Vector3(dx, 0.32f, dz), new Vector3(0.14f, 0.64f, 0.14f), m.WoodDark);
            var dartboard = BuildDarts(m);
            Primitive(PrimitiveType.Cube, "Oche", furniture, new Vector3(6.6f, 0.01f, -0.6f), new Vector3(0.05f, 0.01f, 0.6f), m.Hazard, false);
            var games = new List<GameObject> { pool.gameObject };
            games.AddRange(dartboard);
            games.Add(PubTable(furniture, GamesTable, m, ExpansionId.GamesRoom, high: true));
            Unlocked(ExpansionId.GamesRoom, games.ToArray());
        }

        /// <summary>
        /// The dartboard (a networked <see cref="DartBoard"/> that's always spawned) on the games room's east
        /// wall. Returns the visible parts, which only appear once the games room is open.
        /// </summary>
        private static GameObject[] BuildDarts(Palette m)
        {
            var visible = new List<GameObject>();
            var root = new GameObject("DartBoard");
            root.transform.SetPositionAndRotation(new Vector3(8.84f, 1.73f, -0.6f), Quaternion.LookRotation(Vector3.left));
            var box = root.AddComponent<BoxCollider>();
            box.size = new Vector3(0.48f, 0.48f, 0.06f);

            // Concentric discs, biggest first, each a hair further out from the wall.
            var rings = new GameObject("Rings");
            rings.transform.SetParent(root.transform, false);
            visible.Add(rings);
            var discs = new (float radius, Material mat)[]
            {
                (0.225f, m.Dark), (0.170f, m.Customer), (0.162f, m.Ceiling), (0.107f, m.Felt), (0.099f, m.Ceiling), (0.016f, m.Felt), (0.00635f, m.Customer),
            };
            for (int i = 0; i < discs.Length; i++)
            {
                var d = Primitive(PrimitiveType.Cylinder, $"Disc_{i}", rings.transform, new Vector3(0f, 0f, 0.004f * i),
                    new Vector3(discs[i].radius * 2f, 0.004f, discs[i].radius * 2f), discs[i].mat, false);
                d.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            }
            // The 20 wire lines (thin dark spokes) so you can see the segments.
            for (int s = 0; s < 10; s++)
            {
                var spoke = Primitive(PrimitiveType.Cube, $"Wire_{s}", rings.transform, new Vector3(0f, 0f, 0.03f),
                    new Vector3(0.003f, 0.34f, 0.002f), m.Metal, false);
                spoke.transform.localRotation = Quaternion.Euler(0f, 0f, 9f + s * 18f);
            }

            // Three darts (moved into place by the board when thrown).
            var darts = new GameObject[3];
            for (int i = 0; i < darts.Length; i++)
            {
                var dart = new GameObject($"Dart_{i}");
                dart.transform.SetParent(root.transform, false);
                Primitive(PrimitiveType.Cylinder, "Barrel", dart.transform, new Vector3(0f, 0f, 0.04f), new Vector3(0.012f, 0.04f, 0.012f), m.Metal, false)
                    .transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                Primitive(PrimitiveType.Cube, "Flight", dart.transform, new Vector3(0f, 0f, 0.1f), new Vector3(0.04f, 0.002f, 0.04f), i == 0 ? m.Customer : i == 1 ? m.Hazard : m.Felt, false);
                dart.SetActive(false);
                darts[i] = dart;
            }

            // Chalkboard with the score, to the right of the board as you face it (the garden door is to the left).
            var chalk = FramePanelWorld("DartsChalkboard", new Vector3(8.92f, 1.75f, -1.55f), Quaternion.LookRotation(Vector3.left), new Vector2(0.9f, 0.6f), m.Dark);
            visible.Add(chalk);
            var canvas = WorldCanvas("DartsScores", null, new Vector3(8.89f, 1.75f, -1.55f), new Vector2(820f, 520f), 0.001f);
            Object.DestroyImmediate(canvas.GetComponent<Billboard>());
            canvas.rotation = Quaternion.LookRotation(Vector3.right); // readable from the room (looking east)
            visible.Add(canvas.gameObject);
            var text = UiElement<Text>("Text", canvas, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(780f, 500f));
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = 34;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = new Color(0.95f, 0.95f, 0.9f);
            text.supportRichText = true;
            text.text = "DARTS";

            var face = new GameObject("Face").transform;
            face.SetParent(root.transform, false);
            var oche = new GameObject("DartsOche").transform;
            oche.SetPositionAndRotation(new Vector3(6.45f, 0f, -0.6f), Quaternion.LookRotation(Vector3.right));

            root.AddComponent<NetworkObject>();
            var board = root.AddComponent<DartBoard>();
            SetRef(board, "face", face);
            SetRef(board, "oche", oche);
            SetRefs(board, "dartVisuals", darts);
            SetRef(board, "scoreText", text);
            return visible.ToArray();
        }

        /// <summary>A flat board on a wall, as its own scene object (not tied to a WallFrame).</summary>
        private static GameObject FramePanelWorld(string name, Vector3 position, Quaternion rotation, Vector2 size, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetPositionAndRotation(position, rotation);
            go.transform.localScale = new Vector3(size.x, size.y, 0.02f);
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        /// <summary>A cubicle door, swung open into the room (no collider, so nobody gets stuck on it).</summary>
        private static GameObject CubicleDoor(Transform parent, string name, float hingeX, Palette m)
        {
            var door = Block(name, parent, new Vector3(hingeX - 0.02f, 0.95f, 7.3f - 0.38f), new Vector3(0.04f, 1.8f, 0.76f), m.Cubicle);
            Object.DestroyImmediate(door.GetComponent<Collider>());
            return door;
        }

        /// <summary>A round pub table with four chairs (or high table + stools). Returns the group.</summary>
        private static GameObject PubTable(Transform parent, Vector3 centre, Palette m, ExpansionId? expansion, bool high = false)
        {
            var g = Group(high ? "HighTable" : "Table", parent);
            g.position = centre;
            Prop(g, high ? "tableRound" : "tableRound", centre, 0f, new Vector3(0.95f, high ? 1.05f : 0.75f, 0.95f), m.Wood, collider: true);
            foreach (var dir in new[] { Vector3.left, Vector3.right, Vector3.forward, Vector3.back })
            {
                // Kenney's chair model faces +Z backwards relative to our "facing" convention, hence the extra 180.
                float yaw = Quaternion.LookRotation(-dir).eulerAngles.y + (high ? 0f : 180f);
                Prop(g, high ? "stoolBar" : "chairCushion", centre + dir * 0.72f, yaw,
                    high ? new Vector3(0.4f, 0.75f, 0.4f) : new Vector3(0.45f, 0.9f, 0.45f), m.WoodDark, collider: false);
            }
            if (expansion.HasValue) Unlocked(expansion.Value, g.gameObject);
            return g.gameObject;
        }

        // ================================================================ toilets, kitchen, corridor, office, store, ramp

        private static void BuildBackOfHouse(Transform room, Palette m)
        {
            var back = Group("BackOfHouse", room);

            // Toilets: two cubicles (toilets against the back wall, facing out) + sinks and mirror on the west wall.
            // Kenney models face -Z at yaw 0 (see PubTable), so "facing direction d" = LookRotation(d) + 180.
            var toilets = new List<GameObject>
            {
                Prop(back, "toilet", new Vector3(-8.3f, 0f, 8.5f), 0f, new Vector3(0.45f, 0.8f, 0.7f), m.Ceiling, collider: true),
                Prop(back, "toilet", new Vector3(-6.8f, 0f, 8.5f), 0f, new Vector3(0.45f, 0.8f, 0.7f), m.Ceiling, collider: true),
                Block("Cubicle_Wall", back, new Vector3(-7.6f, 1f, 8.15f), new Vector3(0.05f, 2f, 1.7f), m.Cubicle),
                // Cubicle fronts at z 7.3, with a doorway into each.
                Block("Cubicle_Front_0", back, new Vector3(-8.85f, 1f, 7.3f), new Vector3(0.3f, 2f, 0.05f), m.Cubicle),
                Block("Cubicle_Front_1", back, new Vector3(-7.75f, 1f, 7.3f), new Vector3(0.3f, 2f, 0.05f), m.Cubicle),
                Block("Cubicle_Front_2", back, new Vector3(-7.425f, 1f, 7.3f), new Vector3(0.35f, 2f, 0.05f), m.Cubicle),
                Block("Cubicle_Front_3", back, new Vector3(-6.225f, 1f, 7.3f), new Vector3(0.45f, 2f, 0.05f), m.Cubicle),
                CubicleDoor(back, "Cubicle_Door_0", -7.9f, m),
                CubicleDoor(back, "Cubicle_Door_1", -6.45f, m),
                Prop(back, "bathroomSink", new Vector3(-8.7f, 0f, 5.6f), 270f, new Vector3(0.55f, 0.9f, 0.45f), m.Ceiling, collider: true),
                Prop(back, "bathroomSink", new Vector3(-8.7f, 0f, 4.6f), 270f, new Vector3(0.55f, 0.9f, 0.45f), m.Ceiling, collider: true),
                Prop(back, "bathroomMirror", new Vector3(-8.94f, 1.35f, 5.1f), 270f, new Vector3(1.4f, 0.7f, 0.06f), m.Mirror, collider: false),
            };
            Unlocked(ExpansionId.Toilets, toilets.ToArray());

            // Kitchen units (ready for food later).
            var kitchen = new List<GameObject>();
            for (int i = 0; i < 4; i++)
                kitchen.Add(Prop(back, i == 1 ? "kitchenStove" : i == 2 ? "kitchenSink" : "kitchenCabinet",
                    new Vector3(-5.4f + i * 0.62f, 0f, 8.6f), 0f, new Vector3(0.6f, 0.9f, 0.6f), m.Ceiling, collider: true));
            kitchen.Add(Prop(back, "kitchenFridgeLarge", new Vector3(-1.6f, 0f, 8.5f), 0f, new Vector3(0.8f, 1.9f, 0.7f), m.Metal, collider: true));
            kitchen.Add(Prop(back, "hoodLarge", new Vector3(-4.78f, 1.9f, 8.7f), 0f, new Vector3(0.7f, 0.5f, 0.45f), m.Metal, collider: false));
            kitchen.Add(Block("PrepTable", back, new Vector3(-3.6f, 0.45f, 6.6f), new Vector3(1.6f, 0.9f, 0.8f), m.Metal));
            Unlocked(ExpansionId.Kitchen, kitchen.ToArray());

            // Office (starts tiny and cluttered).
            Prop(back, "desk", new Vector3(3f, 0f, 6.7f), 0f, new Vector3(1.4f, 0.75f, 0.7f), m.WoodDark, collider: true);
            Prop(back, "chairDesk", new Vector3(3f, 0f, 6.1f), 180f, new Vector3(0.55f, 1f, 0.55f), m.Dark, collider: false);
            Prop(back, "computerScreen", new Vector3(3f, 0.75f, 6.9f), 0f, new Vector3(0.5f, 0.4f, 0.15f), m.Dark, collider: false);
            // The office laptop (an upgrade): run the pub from here.
            var laptop = Prop(back, "laptop", new Vector3(2.6f, 0.76f, 6.55f), 0f, new Vector3(0.36f, 0.25f, 0.26f), m.Dark, collider: true);
            laptop.name = "Laptop";
            laptop.AddComponent<LaptopTerminal>();
            Unlocked(ExpansionId.Laptop, laptop);
            Block("Safe", back, new Vector3(4.5f, 0.35f, 8.5f), new Vector3(0.6f, 0.7f, 0.6f), m.Metal);

            // Store room: boxes and shelving.
            Prop(back, "bookcaseOpen", new Vector3(8.65f, 0f, 7f), 270f, new Vector3(1.6f, 1.9f, 0.45f), m.Wood, collider: true);
            for (int i = 0; i < 5; i++)
                Prop(back, i % 2 == 0 ? "cardboardBoxClosed" : "cardboardBoxOpen", new Vector3(5.6f + (i % 3) * 0.55f, (i / 3) * 0.42f, 8.4f),
                    i * 23f, new Vector3(0.5f, 0.4f, 0.5f), m.Crate, collider: true);

            // Cellar ramp from the corridor (z 5, y 0) down to the cellar (z 9, y -2.6), walled both sides.
            float run = 4f, drop = -CellarFloor;
            float angle = Mathf.Atan2(drop, run) * Mathf.Rad2Deg;
            Vector3 normal = Quaternion.Euler(angle, 0f, 0f) * Vector3.up;
            var ramp = Block("Ramp", back, new Vector3(0f, -drop / 2f, 7f) - normal * 0.1f, new Vector3(2f, 0.2f, Mathf.Sqrt(run * run + drop * drop) + 0.1f), m.WoodDark);
            ramp.transform.localRotation = Quaternion.Euler(angle, 0f, 0f);
            // Below ground only: above floor level the kitchen and office walls enclose the ramp.
            Block("Ramp_Wall_W", back, new Vector3(-1f, CellarFloor / 2f, 7f), new Vector3(WallThick, -CellarFloor, 4f), m.Brick);
            Block("Ramp_Wall_E", back, new Vector3(1f, CellarFloor / 2f, 7f), new Vector3(WallThick, -CellarFloor, 4f), m.Brick);
            Block("Ramp_Rail_W", back, new Vector3(-0.85f, -drop / 2f + 0.9f, 7f), new Vector3(0.05f, 0.05f, 4.2f), m.Brass).transform.localRotation = Quaternion.Euler(angle, 0f, 0f);
            Lamp(back, "Light_Ramp", new Vector3(0f, 2.4f, 6.5f), 1.1f, false, warm: true);
        }

        // ================================================================ outside: street, garden, yard

        private static void BuildOutside(Transform room, Palette m)
        {
            var outside = Group("Outside", room);
            Floor(outside, "Pavement_South", -12f, 17f, -9f, -6f, m.Pavement);
            Floor(outside, "Road", -12f, 17f, -14f, -9f, m.Asphalt, top: -0.12f);
            Floor(outside, "Pavement_West", -12f, -9f, -6f, 15f, m.Pavement);
            Floor(outside, "Garden_Lawn", 9f, 17f, -6f, 3f, m.Grass);
            Floor(outside, "Yard", 9f, 17f, 3f, 15f, m.Concrete);
            Floor(outside, "Ground_North", -9f, 9f, 9f, 15f, m.Concrete); // over the cellar

            // Fences round the garden and yard.
            Block("Fence_GardenSouth", outside, new Vector3(13f, 0.75f, -6f), new Vector3(8f, 1.5f, 0.08f), m.Planks);
            Block("Fence_East", outside, new Vector3(17f, 0.75f, 4.5f), new Vector3(0.08f, 1.5f, 21f), m.Planks);
            Block("Fence_GardenYard", outside, new Vector3(13f, 0.75f, 3f), new Vector3(8f, 1.5f, 0.08f), m.Planks);
            Block("Fence_YardNorth", outside, new Vector3(3f, 0.75f, 15f), new Vector3(28f, 1.5f, 0.08f), m.Planks);
            Block("Wall_YardWest", outside, new Vector3(-9f, 0.75f, 12f), new Vector3(0.2f, 1.5f, 6f), m.Brick);

            // Street lamp and a pub sign.
            Block("StreetLamp_Post", outside, new Vector3(-10.5f, 2f, -7.5f), new Vector3(0.12f, 4f, 0.12f), m.Dark);
            var streetLight = Lamp(outside, "StreetLamp", new Vector3(-10.5f, 3.9f, -7.5f), 3f, true, warm: true);
            streetLight.color = new Color(1f, 0.7f, 0.35f);
            streetLight.range = 12f;
            Block("PubSign_Bracket", outside, new Vector3(-9.4f, 3f, -6.4f), new Vector3(0.8f, 0.06f, 0.06f), m.Dark);
            Primitive(PrimitiveType.Cube, "PubSign", outside, new Vector3(-9.6f, 2.55f, -6.4f), new Vector3(0.05f, 0.8f, 0.6f), m.WoodDark, false);

            var moon = new GameObject("Moonlight").AddComponent<Light>();
            moon.type = LightType.Directional;
            moon.color = new Color(0.55f, 0.65f, 0.9f);
            moon.intensity = 0.25f;
            moon.shadows = LightShadows.Soft;
            moon.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            // Garden when it's open: picnic benches and festoon lights. Before: rubbish and weeds.
            var garden = new List<GameObject>();
            foreach (var t in GardenTables)
            {
                var g = Group("PicnicTable", outside);
                Prop(g, "table", t, 0f, new Vector3(1.8f, 0.75f, 0.8f), m.Wood, collider: true);
                Prop(g, "bench", t + new Vector3(0f, 0f, -0.75f), 0f, new Vector3(1.8f, 0.45f, 0.35f), m.Wood, collider: false);
                Prop(g, "bench", t + new Vector3(0f, 0f, 0.75f), 180f, new Vector3(1.8f, 0.45f, 0.35f), m.Wood, collider: false);
                garden.Add(g.gameObject);
            }
            for (int i = 0; i < 6; i++)
            {
                var bulb = Lamp(outside, "Festoon", new Vector3(10f + i * 1.3f, 2.6f - (i % 2) * 0.15f, -2.2f), 0.6f, false, warm: true);
                bulb.range = 3.5f;
                garden.Add(bulb.gameObject);
            }
            Unlocked(ExpansionId.BeerGarden, garden.ToArray());
            Locked(ExpansionId.BeerGarden,
                Prop(outside, "cardboardBoxOpen", new Vector3(11.5f, 0f, -2f), 30f, new Vector3(0.6f, 0.45f, 0.6f), m.Crate, collider: true),
                Prop(outside, "trashcan", new Vector3(13.4f, 0f, -4.6f), 0f, new Vector3(0.6f, 1f, 0.6f), m.Metal, collider: true),
                Prop(outside, "plantSmall2", new Vector3(14.6f, 0f, -1.2f), 0f, new Vector3(0.8f, 0.6f, 0.8f), m.Leaves, collider: false));
        }

        // ================================================================ cellar

        private static Dictionary<DrinkType, KegSocket> BuildCellar(Transform room, Palette m, GameObject kegPrefab)
        {
            var cellar = Group("Cellar", room);
            const float x0 = -3f, x1 = 4f, z0 = 9f, z1 = 14f, top = -0.2f;
            Floor(cellar, "Cellar_Floor", x0, x1, z0, z1, m.Concrete, top: CellarFloor);
            Block("Cellar_Ceiling", cellar, new Vector3((x0 + x1) / 2f, top + 0.05f, (z0 + z1) / 2f), new Vector3(x1 - x0 + 0.4f, 0.1f, z1 - z0 + 0.4f), m.Ceiling);
            float h = top - CellarFloor, cy = (top + CellarFloor) / 2f;
            Block("Cellar_Wall_W", cellar, new Vector3(x0, cy, (z0 + z1) / 2f), new Vector3(WallThick, h, z1 - z0), m.Brick);
            Block("Cellar_Wall_E", cellar, new Vector3(x1, cy, (z0 + z1) / 2f), new Vector3(WallThick, h, z1 - z0), m.Brick);
            Block("Cellar_Wall_N", cellar, new Vector3((x0 + x1) / 2f, cy, z1), new Vector3(x1 - x0 + 0.2f, h, WallThick), m.Brick);
            Block("Cellar_Wall_S_W", cellar, new Vector3(-2f, cy, z0), new Vector3(2f, h, WallThick), m.Brick);
            Block("Cellar_Wall_S_E", cellar, new Vector3(2.5f, cy, z0), new Vector3(3f, h, WallThick), m.Brick);
            var a = Lamp(cellar, "Light_Cellar_A", new Vector3(-1.5f, top - 0.3f, 11.5f), 1.6f, true, warm: false);
            var b = Lamp(cellar, "Light_Cellar_B", new Vector3(2.5f, top - 0.3f, 12f), 1.4f, false, warm: false);
            a.color = b.color = new Color(0.85f, 0.9f, 1f);

            var sockets = new Dictionary<DrinkType, KegSocket>();
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            DrinkType[] lines = { DrinkType.Lager, DrinkType.Bitter, DrinkType.Cider };
            for (int i = 0; i < lines.Length; i++)
            {
                float x = -1.6f + i * 1.6f;
                var root = new GameObject($"KegSocket_{lines[i]}");
                root.transform.position = new Vector3(x, CellarFloor, 13.5f);
                var plate = root.AddComponent<BoxCollider>();
                plate.center = new Vector3(0f, 0.04f, 0f);
                plate.size = new Vector3(0.55f, 0.08f, 0.55f);
                Primitive(PrimitiveType.Cube, "Plate", root.transform, new Vector3(0f, 0.04f, 0f), new Vector3(0.55f, 0.08f, 0.55f), m.Dark, false);
                Primitive(PrimitiveType.Cube, "Pipe", root.transform, new Vector3(0f, 1.3f, 0.35f), new Vector3(0.04f, 2.4f, 0.04f), m.Metal, false);

                var connected = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                connected.name = "ConnectedKeg";
                connected.transform.SetParent(root.transform, false);
                connected.transform.localPosition = new Vector3(0f, 0.38f, 0f);
                connected.transform.localScale = new Vector3(0.4f, 0.3f, 0.4f);
                connected.GetComponent<Renderer>().sharedMaterial = m.Metal;
                var band = KegBand(connected.transform, m);
                Primitive(PrimitiveType.Cube, "Coupler", connected.transform, new Vector3(0f, 1.05f, 0f), new Vector3(0.3f, 0.15f, 0.3f), m.Dark, false);

                var popOut = new GameObject("PopOutPoint").transform;
                popOut.SetParent(root.transform, false);
                popOut.localPosition = new Vector3(0f, 0.45f, -0.7f);

                var wall = new WallFrame(new Vector3(x, CellarFloor, 13.89f), Vector3.back);
                FrameText(wall, root.transform, "Label", 0f, 1.45f, new Vector2(300f, 70f), 44, Drinks.Name(lines[i]).ToUpperInvariant(), Color.white, bold: true);

                root.AddComponent<NetworkObject>();
                var socket = root.AddComponent<KegSocket>();
                var so = new SerializedObject(socket);
                so.FindProperty("line").intValue = (int)lines[i];
                so.FindProperty("kegPrefab").objectReferenceValue = kegPrefab.GetComponent<NetworkObject>();
                so.FindProperty("connectedVisual").objectReferenceValue = connected;
                so.FindProperty("connectedBand").objectReferenceValue = band;
                so.FindProperty("popOutPoint").objectReferenceValue = popOut;
                so.ApplyModifiedPropertiesWithoutUndo();
                sockets[lines[i]] = socket;
            }

            // Empties cage, west of the bottom of the ramp.
            var cage = new GameObject("EmptiesCage");
            cage.transform.position = new Vector3(-2.2f, CellarFloor, 10.2f);
            var trigger = cage.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.center = new Vector3(0f, 0.5f, 0f);
            trigger.size = new Vector3(1f, 1f, 1f);
            cage.AddComponent<EmptiesCage>();
            Primitive(PrimitiveType.Cube, "Floor", cage.transform, new Vector3(0f, 0.005f, 0f), new Vector3(1f, 0.01f, 1f), m.Hazard, false);
            foreach (var (pos, size) in new[]
                     {
                         (new Vector3(0f, 0.5f, 0.5f), new Vector3(1f, 0.04f, 0.04f)), (new Vector3(0f, 0.5f, -0.5f), new Vector3(1f, 0.04f, 0.04f)),
                         (new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.04f, 0.04f, 1f)),
                     })
                Primitive(PrimitiveType.Cube, "Rail", cage.transform, pos, size, m.Metal, false);
            var cageLabel = WorldCanvas("Label", cage.transform, new Vector3(0f, 1.05f, 0f), new Vector2(420f, 60f), 0.0025f);
            var cageText = UiElement<Text>("Text", cageLabel, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(420f, 60f));
            cageText.font = font;
            cageText.fontSize = 36;
            cageText.alignment = TextAnchor.MiddleCenter;
            cageText.text = "EMPTY KEGS (£5 back)";

            // Brewery supplier: drops land inside the back door.
            var supplierGo = new GameObject("KegSupplier");
            supplierGo.AddComponent<NetworkObject>();
            var supplier = supplierGo.AddComponent<KegSupplier>();
            var drop = new GameObject("DeliveryPoint").transform;
            drop.SetParent(supplierGo.transform, false);
            drop.position = new Vector3(8.2f, 0.4f, 4.0f);
            SetRef(supplier, "kegPrefab", kegPrefab.GetComponent<NetworkObject>());
            SetRef(supplier, "deliveryPoint", drop);

            return sockets;
        }

        // ================================================================ taps, rack, till, loose props

        private static void BuildTaps(Palette m, Dictionary<DrinkType, KegSocket> sockets)
        {
            const float z = 1.2f, y = 1.47f; // tap root sits at the crossbar; spouts face the staff (+Z)
            var font = new GameObject("TapFont").transform;
            Primitive(PrimitiveType.Cube, "Post_L", font, new Vector3(-5.65f, 1.29f, z), new Vector3(0.05f, 0.36f, 0.05f), m.Brass, true);
            Primitive(PrimitiveType.Cube, "Post_R", font, new Vector3(-3.55f, 1.29f, z), new Vector3(0.05f, 0.36f, 0.05f), m.Brass, true);
            Primitive(PrimitiveType.Cube, "Crossbar", font, new Vector3(-4.6f, y, z), new Vector3(2.15f, 0.07f, 0.09f), m.Brass, false);
            Primitive(PrimitiveType.Cube, "DripTray", font, new Vector3(-4.6f, 1.12f, z + 0.12f), new Vector3(2.0f, 0.02f, 0.2f), m.Dark, true);

            (DrinkType drink, float x, Material handle, Material stream)[] taps =
            {
                (DrinkType.Lager, -5.2f, m.HandleLager, m.StreamLager),
                (DrinkType.Bitter, -4.6f, m.HandleBitter, m.StreamBitter),
                (DrinkType.Cider, -4.0f, m.HandleCider, m.StreamCider),
            };
            foreach (var t in taps)
            {
                var tap = new GameObject($"Tap_{t.drink}");
                tap.transform.position = new Vector3(t.x, y, z);
                var box = tap.AddComponent<BoxCollider>();
                box.center = new Vector3(0f, 0.04f, 0.06f);
                box.size = new Vector3(0.14f, 0.3f, 0.2f);

                var pivot = new GameObject("HandlePivot").transform;
                pivot.SetParent(tap.transform, false);
                pivot.localPosition = new Vector3(0f, 0.035f, 0f);
                Primitive(PrimitiveType.Cube, "Handle", pivot, new Vector3(0f, 0.09f, 0f), new Vector3(0.035f, 0.16f, 0.035f), t.handle, false);
                Primitive(PrimitiveType.Cube, "SpoutVisual", tap.transform, new Vector3(0f, -0.03f, 0.1f), new Vector3(0.03f, 0.08f, 0.03f), m.Brass, false);
                var spout = new GameObject("Spout").transform;
                spout.SetParent(tap.transform, false);
                spout.localPosition = new Vector3(0f, -0.07f, 0.12f);

                var stream = Primitive(PrimitiveType.Cylinder, "Stream", tap.transform, new Vector3(0f, -0.205f, 0.12f), new Vector3(0.012f, 0.135f, 0.012f), t.stream, false);
                stream.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                stream.SetActive(false);

                var trayGlass = Primitive(PrimitiveType.Cylinder, "TrayGlass", tap.transform, new Vector3(0f, -0.265f, 0.12f), new Vector3(0.085f, 0.075f, 0.085f), m.Glass, false);
                var trayLiquid = Primitive(PrimitiveType.Cylinder, "Liquid", trayGlass.transform, new Vector3(0f, -0.5f, 0f), new Vector3(0.86f, 0.5f, 0.86f), m.Liquid, false);
                trayLiquid.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                trayLiquid.SetActive(false);
                trayGlass.SetActive(false);

                tap.AddComponent<NetworkObject>();
                var beerTap = tap.AddComponent<BeerTap>();
                var so = new SerializedObject(beerTap);
                so.FindProperty("drink").intValue = (int)t.drink;
                so.FindProperty("spout").objectReferenceValue = spout;
                so.FindProperty("handle").objectReferenceValue = pivot;
                so.FindProperty("stream").objectReferenceValue = stream;
                so.FindProperty("trayGlass").objectReferenceValue = trayGlass;
                so.FindProperty("trayLiquid").objectReferenceValue = trayLiquid.transform;
                so.FindProperty("trayLiquidRenderer").objectReferenceValue = trayLiquid.GetComponent<Renderer>();
                so.FindProperty("keg").objectReferenceValue = sockets.TryGetValue(t.drink, out var socket) ? socket : null;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static void BuildGlassRackAndTill(Palette m, GameObject glassPrefab)
        {
            // Glass rack on the back cabinet (west end).
            var rack = GameObject.CreatePrimitive(PrimitiveType.Cube);
            rack.name = "GlassRack";
            rack.transform.position = new Vector3(-6.6f, 0.95f, 2.7f);
            rack.transform.localScale = new Vector3(0.6f, 0.1f, 0.35f);
            rack.GetComponent<Renderer>().sharedMaterial = m.Metal;
            // The clean glasses on the rack (shown up to the clean count).
            var rackGlassGroup = new GameObject("RackGlasses").transform;
            var rackGlasses = new List<GameObject>();
            for (int row = 0; row < 2; row++)
                for (int i = 0; i < 6; i++)
                {
                    var g = Primitive(PrimitiveType.Cylinder, $"RackGlass_{rackGlasses.Count}", rackGlassGroup,
                        new Vector3(-6.85f + i * 0.1f, 1.075f, 2.62f + row * 0.16f), new Vector3(0.085f, 0.075f, 0.085f), m.Glass, false);
                    rackGlasses.Add(g);
                }
            var rackLabel = WorldCanvas("RackLabel", null, new Vector3(-6.6f, 1.3f, 2.5f), new Vector2(300f, 60f), 0.0025f);
            var rackText = UiElement<Text>("Text", rackLabel, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(300f, 60f));
            rackText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            rackText.fontSize = 34;
            rackText.fontStyle = FontStyle.Bold;
            rackText.alignment = TextAnchor.MiddleCenter;
            rackText.color = Color.white;
            rackText.gameObject.AddComponent<Outline>().effectColor = Color.black;
            var spawn = new GameObject("SpawnPoint").transform;
            spawn.SetParent(rack.transform, false);
            spawn.position = new Vector3(-6.6f, 1.15f, 2.45f);
            rack.AddComponent<NetworkObject>();
            var glassRack = rack.AddComponent<GlassRack>();
            SetRef(glassRack, "glassPrefab", glassPrefab.GetComponent<NetworkObject>());
            SetRef(glassRack, "spawnPoint", spawn);
            SetRef(glassRack, "countLabel", rackText);
            SetRefs(glassRack, "rackGlasses", rackGlasses.Cast<Object>().ToArray());

            // Glass-washing sink + drainer on the back cabinet.
            var sink = Block("GlassSink", null, new Vector3(-5.3f, 0.92f, 2.62f), new Vector3(0.6f, 0.05f, 0.4f), m.Metal);
            Primitive(PrimitiveType.Cube, "Water", sink.transform, new Vector3(0f, 0.6f, 0f), new Vector3(0.8f, 0.2f, 0.75f), m.Liquid, false);
            Primitive(PrimitiveType.Cylinder, "Tap", sink.transform, new Vector3(0f, 6f, 0.35f), new Vector3(0.05f, 6f, 0.1f), m.Metal, false);
            var spray = Primitive(PrimitiveType.Cylinder, "Spray", null, new Vector3(-5.3f, 1.08f, 2.7f), new Vector3(0.04f, 0.12f, 0.04f), m.Glass, false);
            spray.transform.SetParent(sink.transform, true);
            Block("Drainer", null, new Vector3(-4.72f, 0.91f, 2.62f), new Vector3(0.5f, 0.02f, 0.4f), m.Metal);
            var drainerSpots = new List<Transform>();
            for (int row = 0; row < 2; row++)
                for (int i = 0; i < 3; i++)
                {
                    var spot = new GameObject($"DrainerSpot_{drainerSpots.Count}").transform;
                    spot.position = new Vector3(-4.88f + i * 0.16f, 1.0f, 2.54f + row * 0.17f);
                    spot.SetParent(sink.transform, true);
                    drainerSpots.Add(spot);
                }
            var staffSpot = new GameObject("StaffWashSpot").transform;
            staffSpot.position = new Vector3(-5.3f, 0f, 2.05f);
            staffSpot.SetParent(sink.transform, true);
            var sinkLabel = WorldCanvas("SinkLabel", null, new Vector3(-5.3f, 1.25f, 2.5f), new Vector2(300f, 60f), 0.0025f);
            var sinkText = UiElement<Text>("Text", sinkLabel, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(300f, 60f));
            sinkText.font = rackText.font;
            sinkText.fontSize = 30;
            sinkText.alignment = TextAnchor.MiddleCenter;
            sinkText.color = new Color(1f, 0.85f, 0.6f);
            sinkText.gameObject.AddComponent<Outline>().effectColor = Color.black;
            sink.AddComponent<NetworkObject>();
            var glassSink = sink.AddComponent<GlassSink>();
            SetRef(glassSink, "glassPrefab", glassPrefab.GetComponent<NetworkObject>());
            SetRefs(glassSink, "drainerSpots", drainerSpots.Cast<Object>().ToArray());
            SetRef(glassSink, "staffSpot", staffSpot);
            SetRef(glassSink, "sprayVisual", spray);
            SetRef(glassSink, "label", sinkText);
            spray.SetActive(false);

            // Till at the east end of the counter.
            var till = GameObject.CreatePrimitive(PrimitiveType.Cube);
            till.name = "Till";
            till.transform.position = new Vector3(-2.55f, 1.24f, 1.3f);
            till.transform.localScale = new Vector3(0.38f, 0.25f, 0.3f);
            till.GetComponent<Renderer>().sharedMaterial = m.Dark;
            Primitive(PrimitiveType.Cube, "Screen", till.transform, new Vector3(0f, 0.75f, 0.2f), new Vector3(0.6f, 0.5f, 0.1f), m.Hazard, false);
            till.AddComponent<NetworkObject>();
            till.AddComponent<BarTill>();
        }

        private static void BuildLooseProps(Palette m, GameObject glassPrefab, GameObject kegPrefab)
        {

            DrinkType[] spares = { DrinkType.Lager, DrinkType.Bitter, DrinkType.Cider };
            for (int i = 0; i < spares.Length; i++)
            {
                var keg = (GameObject)PrefabUtility.InstantiatePrefab(kegPrefab);
                keg.transform.position = new Vector3(2.0f + i * 0.6f, CellarFloor + 0.31f, 10.6f);
                var so = new SerializedObject(keg.GetComponent<Keg>());
                so.FindProperty("startingDrink").intValue = (int)spares[i];
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        // ================================================================ managers, boards, signs

        private static void BuildManagers(List<Light> publicLights)
        {
            foreach (var (name, type) in new (string, System.Type)[]
                     {
                         ("DayClock", typeof(DayClock)), ("PubLedger", typeof(PubLedger)), ("SaveSystem", typeof(SaveSystem)),
                         ("ExpansionManager", typeof(ExpansionManager)),
                     })
            {
                var go = new GameObject(name);
                go.AddComponent<NetworkObject>();
                go.AddComponent(type);
            }

            var lights = publicLights.Cast<Object>().ToArray();
            var atmosphere = new GameObject("Atmosphere");
            atmosphere.AddComponent<NetworkObject>();
            SetRefs(atmosphere.AddComponent<Atmosphere>(), "barLights", lights);
            var scheduler = new GameObject("EventSchedule");
            scheduler.AddComponent<NetworkObject>();
            SetRefs(scheduler.AddComponent<EventSchedule>(), "barLights", lights);
        }

        private static void BuildFrontOfHouseFittings(Palette m, List<Light> publicLights)
        {
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            // Price chalkboard on the west wall behind the bar, above the low bookcase (clear of the toilets door).
            var priceWall = new WallFrame(new Vector3(-8.89f, 0f, 1.9f), Vector3.right);
            var board = new GameObject("PriceBoard").transform;
            FramePanel(priceWall, board, "Chalkboard", 0f, 1.62f, 1.0f, 0.8f, m.Dark, 0.01f);
            FrameText(priceWall, board, "Title", 0f, 1.93f, new Vector2(400f, 60f), 40, "PRICES", new Color(0.95f, 0.95f, 0.9f), bold: true);
            DrinkType[] drinks = { DrinkType.Lager, DrinkType.Bitter, DrinkType.Cider };
            var labels = new Text[drinks.Length];
            for (int i = 0; i < drinks.Length; i++)
            {
                float v = 1.74f - i * 0.2f;
                labels[i] = FrameText(priceWall, board, $"Label_{drinks[i]}", -0.16f, v, new Vector2(270f, 60f), 30, "", new Color(0.95f, 0.95f, 0.9f), align: TextAnchor.MiddleLeft);
                foreach (var (du, delta, symbol) in new[] { (0.26f, -10, "-"), (0.38f, 10, "+") })
                {
                    var button = FrameButton(priceWall, board, $"{(delta < 0 ? "Minus" : "Plus")}_{drinks[i]}", du, v, 0.09f, 0.09f, m.Ceiling);
                    var pb = button.AddComponent<PriceButton>();
                    var so = new SerializedObject(pb);
                    so.FindProperty("drink").intValue = (int)drinks[i];
                    so.FindProperty("deltaPence").intValue = delta;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    FrameText(priceWall, board, "Symbol", du, v, new Vector2(40f, 40f), 36, symbol, Color.black, offset: 0.05f);
                }
            }
            SetRefs(board.gameObject.AddComponent<PriceBoard>(), "labels", labels.Cast<Object>().ToArray());

            // OPEN/CLOSED sign and the light switch, on the front wall by the door.
            var frontWall = new WallFrame(new Vector3(-6.3f, 0f, -5.89f), Vector3.forward);
            var signBoard = FrameButton(frontWall, null, "OpenSign", 0f, 1.6f, 0.55f, 0.26f, m.Ceiling);
            var signLabel = FrameText(frontWall, signBoard.transform, "Label", 0f, 1.6f, new Vector2(260f, 120f), 70, "CLOSED", Color.white, bold: true, offset: 0.05f);
            var sign = signBoard.AddComponent<OpenSign>();
            SetRef(sign, "label", signLabel);
            SetRef(sign, "board", signBoard.GetComponent<Renderer>());

            var switchPlate = FrameButton(frontWall, null, "LightSwitch", -0.55f, 1.3f, 0.12f, 0.18f, m.Ceiling);
            var toggle = Primitive(PrimitiveType.Cube, "Toggle", switchPlate.transform, new Vector3(0f, 0f, -0.6f), new Vector3(0.3f, 0.4f, 0.8f), m.Dark, false);
            switchPlate.AddComponent<NetworkObject>();
            var lightSwitch = switchPlate.AddComponent<LightSwitch>();
            SetRefs(lightSwitch, "lights", publicLights.Cast<Object>().ToArray());
            SetRef(lightSwitch, "toggleVisual", toggle.transform);
        }

        private static void BuildOfficeBoards(Palette m, GameObject[] decorPrefabs)
        {
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var ink = new Color(0.12f, 0.08f, 0.05f);

            // ---- North wall: staff noticeboard.
            var north = new WallFrame(new Vector3(3f, 0f, 8.89f), Vector3.back);
            var staffBoard = new GameObject("StaffBoard").transform;
            FramePanel(north, staffBoard, "Cork", 0f, 1.68f, 3.6f, 1.45f, m.Crate, 0.01f);
            FrameText(north, staffBoard, "Title", 0f, 2.27f, new Vector2(1200f, 60f), 44, "STAFF NOTICEBOARD", ink, bold: true);
            FrameText(north, staffBoard, "ApplicantsHeader", -0.95f, 2.12f, new Vector2(700f, 40f), 28, "WANTED: BAR STAFF (applicants today)", ink, align: TextAnchor.MiddleLeft);
            FrameText(north, staffBoard, "StaffHeader", 0.75f, 2.12f, new Vector2(560f, 40f), 28, "YOUR STAFF & ROTA", ink, align: TextAnchor.MiddleLeft);

            var applicantTexts = new Text[StaffManager.ApplicantsPerDay];
            var hireButtons = new GameObject[StaffManager.ApplicantsPerDay];
            var staffTexts = new Text[StaffManager.BoardRows];
            var fireButtons = new GameObject[StaffManager.BoardRows];
            var rota = new Renderer[StaffManager.BoardRows * 7];
            var headers = new Text[7];
            for (int i = 0; i < StaffManager.ApplicantsPerDay; i++)
            {
                float v = 1.88f - i * 0.38f;
                applicantTexts[i] = FrameText(north, staffBoard, $"Applicant_{i}", -1.12f, v, new Vector2(320f, 180f), 22, "", ink, align: TextAnchor.MiddleLeft);
                applicantTexts[i].horizontalOverflow = HorizontalWrapMode.Wrap;
                hireButtons[i] = FrameButton(north, staffBoard, $"Hire_{i}", -0.5f, v, 0.24f, 0.12f, m.HandleCider);
                StaffButtonSetup(hireButtons[i], StaffButton.Kind.Hire, i, 0);
                FrameText(north, hireButtons[i].transform, "Label", -0.5f, v, new Vector2(120f, 50f), 30, "HIRE", Color.black, bold: true, offset: 0.05f);
            }
            for (int d = 0; d < 7; d++)
                headers[d] = FrameText(north, staffBoard, $"Day_{d}", 0.55f + d * 0.09f, 2.0f, new Vector2(60f, 40f), 24, "", ink);
            for (int r = 0; r < StaffManager.BoardRows; r++)
            {
                float v = 1.85f - r * 0.38f;
                staffTexts[r] = FrameText(north, staffBoard, $"Staff_{r}", 0.07f, v, new Vector2(370f, 180f), 21, "", ink, align: TextAnchor.MiddleLeft);
                staffTexts[r].horizontalOverflow = HorizontalWrapMode.Wrap;
                for (int d = 0; d < 7; d++)
                {
                    var b = FrameButton(north, staffBoard, $"Rota_{r}_{d}", 0.55f + d * 0.09f, v, 0.075f, 0.08f, m.Liquid);
                    StaffButtonSetup(b, StaffButton.Kind.Rota, r, d);
                    rota[r * 7 + d] = b.GetComponent<Renderer>();
                }
                fireButtons[r] = FrameButton(north, staffBoard, $"Fire_{r}", 1.42f, v, 0.2f, 0.1f, m.Customer);
                StaffButtonSetup(fireButtons[r], StaffButton.Kind.Fire, r, 0);
                FrameText(north, fireButtons[r].transform, "Label", 1.42f, v, new Vector2(120f, 50f), 30, "FIRE", Color.black, bold: true, offset: 0.05f);
            }
            var sb = staffBoard.gameObject.AddComponent<StaffBoard>();
            SetRefs(sb, "applicantTexts", applicantTexts.Cast<Object>().ToArray());
            SetRefs(sb, "hireButtons", hireButtons.Cast<Object>().ToArray());
            SetRefs(sb, "staffTexts", staffTexts.Cast<Object>().ToArray());
            SetRefs(sb, "fireButtons", fireButtons.Cast<Object>().ToArray());
            SetRefs(sb, "rotaButtons", rota.Cast<Object>().ToArray());
            SetRefs(sb, "weekdayHeaders", headers.Cast<Object>().ToArray());

            // ---- West wall: brewery orders + theme nights.
            var west = new WallFrame(new Vector3(1.11f, 0f, 7f), Vector3.right);
            var orders = new GameObject("OrderBoard").transform;
            FramePanel(west, orders, "Backing", -1.1f, 1.33f, 1.0f, 1.25f, m.WoodDark, 0.01f);
            FrameText(west, orders, "Title", -1.1f, 1.85f, new Vector2(400f, 60f), 38, "BREWERY ORDERS", Color.white, bold: true);
            DrinkType[] drinks = { DrinkType.Lager, DrinkType.Bitter, DrinkType.Cider };
            for (int i = 0; i < drinks.Length; i++)
            {
                float v = 1.62f - i * 0.25f;
                var button = FrameButton(west, orders, $"Order_{drinks[i]}", -1.1f, v, 0.85f, 0.2f, m.Ceiling);
                var so = new SerializedObject(button.AddComponent<KegOrderButton>());
                so.FindProperty("drink").intValue = (int)drinks[i];
                so.ApplyModifiedPropertiesWithoutUndo();
                FrameText(west, orders, "Label", -1.1f, v, new Vector2(380f, 80f), 34,
                    $"{Drinks.Name(drinks[i])} keg  {Money.Format(KegSupplier.KegPricePence(drinks[i]))}", ink, offset: 0.05f);
            }

            {
                var button = FrameButton(west, orders, "Order_Glasses", -1.1f, 0.85f, 0.85f, 0.2f, m.Ceiling);
                button.AddComponent<GlassOrderButton>();
                FrameText(west, orders, "Label", -1.1f, 0.85f, new Vector2(380f, 80f), 30, "Box of 6 glasses  £9.00", ink, offset: 0.05f);
            }

            var events = new GameObject("EventsBoard").transform;
            FramePanel(west, events, "Backing", 0.8f, 1.55f, 1.6f, 1.45f, m.Dark, 0.01f);
            FrameText(west, events, "Title", 0.8f, 2.15f, new Vector2(700f, 60f), 36, "THEME NIGHTS (weekly)", Color.white, bold: true);
            for (int d = 0; d < 7; d++)
            {
                float v = 1.98f - d * 0.15f;
                var button = FrameButton(west, events, $"Day_{d}", 0.8f, v, 1.45f, 0.12f, m.WoodDark);
                var label = FrameText(west, events, $"Label_{d}", 0.8f, v, new Vector2(700f, 55f), 28, "", Color.white, align: TextAnchor.MiddleLeft, offset: 0.05f);
                var so = new SerializedObject(button.AddComponent<EventBoardButton>());
                so.FindProperty("weekday").intValue = d;
                so.FindProperty("label").objectReferenceValue = label;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            // ---- East wall: furniture catalogue + the builders.
            var east = new WallFrame(new Vector3(4.89f, 0f, 7f), Vector3.left);
            var shopGo = new GameObject("DecorShop");
            shopGo.AddComponent<NetworkObject>();
            var shop = shopGo.AddComponent<DecorShop>();
            var drop = new GameObject("DeliveryPoint").transform;
            drop.SetParent(shopGo.transform, false);
            drop.position = new Vector3(7.2f, 0.3f, 4.0f);
            SetRefs(shop, "prefabs", decorPrefabs.Select(p => (Object)p.GetComponent<NetworkObject>()).ToArray());
            SetRef(shop, "deliveryPoint", drop);

            var catalogue = new GameObject("FurnitureCatalogue").transform;
            FramePanel(east, catalogue, "Backing", -0.95f, 1.5f, 1.25f, 1.55f, m.Ceiling, 0.01f);
            FrameText(east, catalogue, "Title", -0.95f, 2.18f, new Vector2(520f, 60f), 36, "FURNITURE CATALOGUE", ink, bold: true);
            for (int i = 0; i < DecorCatalog.All.Length; i++)
            {
                var type = DecorCatalog.All[i];
                float v = 2.0f - i * 0.17f;
                var button = FrameButton(east, catalogue, $"Buy_{type}", -0.95f, v, 1.1f, 0.14f, m.Wood);
                var so = new SerializedObject(button.AddComponent<DecorOrderButton>());
                so.FindProperty("type").intValue = (int)type;
                so.ApplyModifiedPropertiesWithoutUndo();
                FrameText(east, catalogue, $"Label_{type}", -0.95f, v, new Vector2(500f, 60f), 28,
                    $"{DecorCatalog.Name(type)}   {Money.Format(DecorCatalog.PricePence(type))}", ink, offset: 0.05f);
            }

            var builders = new GameObject("BuildersBoard").transform;
            FramePanel(builders, east, "Backing", 0.85f, 1.5f, 1.55f, 1.55f, m.Hazard, 0.01f);
            FrameText(east, builders, "Title", 0.85f, 2.18f, new Vector2(700f, 60f), 34, "BUILDERS: EXPAND THE PUB", ink, bold: true);
            for (int i = 0; i < Expansions.All.Length; i++)
            {
                var id = Expansions.All[i];
                float v = 1.99f - i * 0.19f;
                var swatch = FrameButton(east, builders, $"Job_{id}", 0.85f, v, 1.45f, 0.17f, m.Ceiling);
                var label = FrameText(east, builders, $"Label_{id}", 0.85f, v, new Vector2(700f, 100f), 26, "", ink, align: TextAnchor.MiddleLeft, offset: 0.05f);
                var so = new SerializedObject(swatch.AddComponent<ExpansionButton>());
                so.FindProperty("id").intValue = (int)id;
                so.FindProperty("label").objectReferenceValue = label;
                so.FindProperty("swatch").objectReferenceValue = swatch.GetComponent<Renderer>();
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static void StaffButtonSetup(GameObject b, StaffButton.Kind kind, int row, int weekday)
        {
            var so = new SerializedObject(b.AddComponent<StaffButton>());
            so.FindProperty("kind").intValue = (int)kind;
            so.FindProperty("row").intValue = row;
            so.FindProperty("weekday").intValue = weekday;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ================================================================ AI: customers + staff

        private static void BuildCustomerDirector(GameObject customerPrefab, GameObject glassPrefab, Transform room)
        {
            new GameObject("RegularsBook").AddComponent<RegularsBook>();

            var go = new GameObject("CustomerDirector");
            go.AddComponent<NetworkObject>();
            var director = go.AddComponent<CustomerDirector>();

            Transform Marker(string name, Vector3 pos, Quaternion rot)
            {
                var t = new GameObject(name).transform;
                t.SetParent(go.transform, false);
                t.SetPositionAndRotation(pos, rot);
                return t;
            }

            var entrance = Marker("Entrance", new Vector3(-5f, 0f, -8f), Quaternion.identity);
            var exit = Marker("Exit", new Vector3(-6.5f, 0f, -8.3f), Quaternion.Euler(0f, 180f, 0f));
            var standing = Marker("StandingArea", new Vector3(-1.6f, 0f, -2.9f), Quaternion.identity);

            float[] barX = { -6.3f, -5.1f, -3.9f, -2.7f };
            var barSpots = barX.Select((x, i) => Marker($"BarSpot_{i}", new Vector3(x, 0f, 0.45f), Quaternion.identity)).ToArray();
            Vector3[] queue = { new(-5f, 0f, -0.5f), new(-5f, 0f, -1.3f), new(-5f, 0f, -2.1f), new(-5f, 0f, -2.9f), new(-5f, 0f, -3.7f) };
            var queueSpots = queue.Select((p, i) => Marker($"Queue_{i}", p, Quaternion.identity)).ToArray();

            var seats = new List<Transform>();
            var seatExpansion = new List<int>();
            void TableSeats(Vector3 table, int expansion, float distance = 1.05f)
            {
                foreach (var side in new[] { Vector3.left, Vector3.right, Vector3.forward, Vector3.back })
                {
                    seats.Add(Marker($"Seat_{seats.Count}", table + side * distance, Quaternion.LookRotation(-side)));
                    seatExpansion.Add(expansion);
                }
            }

            foreach (var t in LoungeTables) TableSeats(t, (int)ExpansionId.Lounge);
            TableSeats(GamesTable, (int)ExpansionId.GamesRoom);
            foreach (var p in new[] { new Vector3(6.5f, 0f, -2.2f), new Vector3(6.5f, 0f, -4.8f), new Vector3(4.6f, 0f, -3.5f), new Vector3(8.3f, 0f, -3.5f) })
            {
                seats.Add(Marker($"Seat_{seats.Count}_Pool", p, Quaternion.LookRotation(PoolTable - p)));
                seatExpansion.Add((int)ExpansionId.GamesRoom);
            }
            foreach (var t in GardenTables)
                foreach (var (dx, dz) in new[] { (-0.5f, -1.0f), (0.5f, -1.0f), (-0.5f, 1.0f), (0.5f, 1.0f) })
                {
                    var p = t + new Vector3(dx, 0f, dz);
                    seats.Add(Marker($"Seat_{seats.Count}_Garden", p, Quaternion.LookRotation(new Vector3(0f, 0f, -dz))));
                    seatExpansion.Add((int)ExpansionId.BeerGarden);
                }

            var so = new SerializedObject(director);
            so.FindProperty("customerPrefab").objectReferenceValue = customerPrefab.GetComponent<NetworkObject>();
            so.FindProperty("glassPrefab").objectReferenceValue = glassPrefab.GetComponent<NetworkObject>();
            so.FindProperty("navMeshRoot").objectReferenceValue = room;
            so.FindProperty("entrance").objectReferenceValue = entrance;
            so.FindProperty("exit").objectReferenceValue = exit;
            so.FindProperty("standingArea").objectReferenceValue = standing;
            so.FindProperty("navBounds").boundsValue = new Bounds(new Vector3(2.5f, 0f, 1f), new Vector3(32f, 14f, 32f));
            var seatExp = so.FindProperty("seatExpansion");
            seatExp.arraySize = seatExpansion.Count;
            for (int i = 0; i < seatExpansion.Count; i++) seatExp.GetArrayElementAtIndex(i).intValue = seatExpansion[i];
            so.ApplyModifiedPropertiesWithoutUndo();
            SetRefs(director, "barSpots", barSpots.Cast<Object>().ToArray());
            SetRefs(director, "queueSpots", queueSpots.Cast<Object>().ToArray());
            SetRefs(director, "seats", seats.Cast<Object>().ToArray());
            SetRefs(director, "toilets",
                Marker("Toilet_0", new Vector3(-8.3f, 0f, 7.75f), Quaternion.Euler(0f, 180f, 0f)),
                Marker("Toilet_1", new Vector3(-6.8f, 0f, 7.75f), Quaternion.Euler(0f, 180f, 0f)));
            SetRef(director, "toiletQueue", Marker("ToiletQueue", new Vector3(-7.0f, 0f, 4.2f), Quaternion.identity));
            SetRefs(director, "handSinks",
                Marker("HandSink_0", new Vector3(-8.1f, 0f, 5.6f), Quaternion.Euler(0f, 270f, 0f)),
                Marker("HandSink_1", new Vector3(-8.1f, 0f, 4.6f), Quaternion.Euler(0f, 270f, 0f)));
        }

        private static void BuildStaffManager(GameObject staffPrefab)
        {
            var go = new GameObject("StaffManager");
            go.AddComponent<NetworkObject>();
            var manager = go.AddComponent<StaffManager>();

            Transform Marker(string name, Vector3 pos)
            {
                var t = new GameObject(name).transform;
                t.SetParent(go.transform, false);
                t.position = pos;
                return t;
            }

            SetRef(manager, "workerPrefab", staffPrefab.GetComponent<NetworkObject>());
            SetRef(manager, "arrivalPoint", Marker("Arrival", new Vector3(-5f, 0f, -8f)));
            SetRefs(manager, "idleSpots", Marker("Idle_0", new Vector3(-3.0f, 0f, 2.0f)), Marker("Idle_1", new Vector3(-4.4f, 0f, 2.0f)), Marker("Idle_2", new Vector3(-5.8f, 0f, 2.0f)));
            SetRef(manager, "glassReturnPoint", Marker("GlassReturn", new Vector3(-6.6f, 0f, 2.0f)));
            SetRef(manager, "securitySpot", Marker("Bouncer", new Vector3(-3.6f, 0f, -5.1f)));
            SetRef(manager, "doorCheckSpot", Marker("DoorCheck", new Vector3(-5.0f, 0f, -5.1f)));
            var so = new SerializedObject(manager);
            so.FindProperty("staffLaneZ").floatValue = 1.95f;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ================================================================ zones, expansions, look

        private static void BuildZones()
        {
            var go = new GameObject("PubZones");
            var zones = go.AddComponent<PubZones>();
            var so = new SerializedObject(zones);
            var list = so.FindProperty("zones");
            var defs = new (string name, Bounds b, bool pub, int exp, bool outdoors)[]
            {
                ("Snug", new Bounds(new Vector3(-5f, 1.5f, -1.5f), new Vector3(8f, 3.2f, 9f)), true, -1, false),
                ("Lounge", new Bounds(new Vector3(1.5f, 1.5f, -1.5f), new Vector3(5f, 3.2f, 9f)), true, (int)ExpansionId.Lounge, false),
                ("GamesRoom", new Bounds(new Vector3(6.5f, 1.5f, -1.5f), new Vector3(5f, 3.2f, 9f)), true, (int)ExpansionId.GamesRoom, false),
                ("BeerGarden", new Bounds(new Vector3(13f, 1.5f, -1.5f), new Vector3(8f, 3.2f, 9f)), true, (int)ExpansionId.BeerGarden, true),
                ("Toilets", new Bounds(new Vector3(-7.5f, 1.5f, 6f), new Vector3(3f, 3.2f, 6f)), true, (int)ExpansionId.Toilets, false),
                ("BackOfHouse", new Bounds(new Vector3(1.5f, 1.5f, 6f), new Vector3(15f, 3.2f, 6f)), false, -1, false),
                ("Cellar", new Bounds(new Vector3(0.5f, -1.4f, 11.5f), new Vector3(7f, 2.6f, 5f)), false, -1, false),
            };
            list.arraySize = defs.Length;
            for (int i = 0; i < defs.Length; i++)
            {
                var e = list.GetArrayElementAtIndex(i);
                e.FindPropertyRelative("name").stringValue = defs[i].name;
                e.FindPropertyRelative("bounds").boundsValue = defs[i].b;
                e.FindPropertyRelative("isPublic").boolValue = defs[i].pub;
                e.FindPropertyRelative("expansion").intValue = defs[i].exp;
                e.FindPropertyRelative("outdoors").boolValue = defs[i].outdoors;
            }
            var behind = so.FindProperty("behindBar");
            behind.arraySize = 1;
            behind.GetArrayElementAtIndex(0).boundsValue = new Bounds(new Vector3(-4.15f, 1.5f, 2.25f), new Vector3(6.3f, 3.2f, 1.5f));
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void BuildExpansionAreas()
        {
            var root = new GameObject("Expansions").transform;
            foreach (var kv in _expansions)
            {
                var go = new GameObject($"Expansion_{kv.Key}");
                go.transform.SetParent(root, false);
                var area = go.AddComponent<ExpansionArea>();
                var so = new SerializedObject(area);
                so.FindProperty("id").intValue = (int)kv.Key;
                so.ApplyModifiedPropertiesWithoutUndo();
                SetRefs(area, "whileLocked", kv.Value.locked.Cast<Object>().ToArray());
                SetRefs(area, "onceUnlocked", kv.Value.unlocked.Cast<Object>().ToArray());
                // Show the scene in its starting (locked) state.
                foreach (var g in kv.Value.locked) g.SetActive(true);
                foreach (var g in kv.Value.unlocked) g.SetActive(false);
            }
        }

        private static void BuildPostProcessing()
        {
            string path = SettingsDir + "/PubVolumeProfile.asset";
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, path);
            }

            T Get<T>() where T : VolumeComponent
            {
                if (!profile.TryGet(out T c)) c = profile.Add<T>(true);
                c.active = true;
                return c;
            }

            var tone = Get<Tonemapping>();
            tone.mode.Override(TonemappingMode.ACES);
            var bloom = Get<Bloom>();
            bloom.threshold.Override(0.95f);
            bloom.intensity.Override(0.6f);
            bloom.scatter.Override(0.65f);
            var vignette = Get<Vignette>();
            vignette.intensity.Override(0.28f);
            vignette.smoothness.Override(0.4f);
            var colour = Get<ColorAdjustments>();
            colour.postExposure.Override(0.45f);
            colour.contrast.Override(12f);
            colour.saturation.Override(8f);
            colour.colorFilter.Override(new Color(1f, 0.95f, 0.88f));
            var grain = Get<FilmGrain>();
            grain.intensity.Override(0.15f);
            EditorUtility.SetDirty(profile);

            var go = new GameObject("PostProcessing");
            var volume = go.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = profile;
        }

        private static void BuildSpawnPoints()
        {
            var parent = new GameObject("SpawnPoints").transform;
            Vector3[] spots = { new(-5.6f, 0.05f, -5f), new(-4.4f, 0.05f, -5f), new(-5.6f, 0.05f, -4.3f), new(-4.4f, 0.05f, -4.3f) };
            for (int i = 0; i < spots.Length; i++)
            {
                var go = new GameObject($"Spawn_{i}");
                go.transform.SetParent(parent, false);
                go.transform.SetPositionAndRotation(spots[i], Quaternion.identity);
                var so = new SerializedObject(go.AddComponent<PlayerSpawnPoint>());
                so.FindProperty("order").intValue = i;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static GameObject BuildLobbyCamera()
        {
            var go = new GameObject("LobbyCamera") { tag = "MainCamera" };
            go.transform.position = new Vector3(-1.7f, 2.4f, -5.4f);
            go.transform.LookAt(new Vector3(-5.5f, 0.9f, 1.6f));
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = 62f;
            go.AddComponent<AudioListener>();
            go.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = true;
            return go;
        }

        // ================================================================ building blocks

        private static Transform Group(string name, Transform parent)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }

        private static void Locked(ExpansionId id, params GameObject[] objects) => _expansions[id].locked.AddRange(objects.Where(o => o != null));
        private static void Unlocked(ExpansionId id, params GameObject[] objects) => _expansions[id].unlocked.AddRange(objects.Where(o => o != null));

        private static void Floor(Transform parent, string name, float x0, float x1, float z0, float z1, Material mat, float top = 0f) =>
            Block(name, parent, new Vector3((x0 + x1) / 2f, top - 0.05f, (z0 + z1) / 2f), new Vector3(x1 - x0, 0.1f, z1 - z0), mat);

        private static void Ceiling(Transform parent, float x0, float x1, float z0, float z1, Material mat) =>
            Block("Ceiling", parent, new Vector3((x0 + x1) / 2f, WallHeight + 0.05f, (z0 + z1) / 2f), new Vector3(x1 - x0 + 0.4f, 0.1f, z1 - z0 + 0.4f), mat)
                .layer = BuildHiddenLayerIndex; // the build-mode camera looks straight through it

        /// <summary>
        /// Wall running along X at <paramref name="z"/>, from x0 to x1, with openings (from, to, bottom, top).
        /// Outer and inner faces can use different materials (brick outside, wallpaper inside).
        /// </summary>
        private static readonly Vector3 BuildingMiddle = new(0f, 0f, 1.5f);

        private static void WallX(Transform parent, string name, float z, float x0, float x1, Material outer, Material inner,
            params (float from, float to, float bottom, float top)[] openings) =>
            WallAlong(parent, name, x0, x1, openings, outer, inner, new Vector3(0f, 0f, Mathf.Sign(z - BuildingMiddle.z)),
                (a, b, y0, y1) => new Vector3((a + b) / 2f, (y0 + y1) / 2f, z), (len, h) => new Vector3(len, h, WallThick));

        private static void WallZ(Transform parent, string name, float x, float z0, float z1, Material outer, Material inner,
            params (float from, float to, float bottom, float top)[] openings) =>
            WallAlong(parent, name, z0, z1, openings, outer, inner, new Vector3(Mathf.Sign(x - BuildingMiddle.x), 0f, 0f),
                (a, b, y0, y1) => new Vector3(x, (y0 + y1) / 2f, (a + b) / 2f), (len, h) => new Vector3(WallThick, h, len));

        private static void WallAlong(Transform parent, string name, float start, float end,
            (float from, float to, float bottom, float top)[] openings, Material outer, Material inner, Vector3 outward,
            System.Func<float, float, float, float, Vector3> centre, System.Func<float, float, Vector3> size)
        {
            var sorted = openings.OrderBy(o => o.from).ToArray();
            float cursor = start;
            int n = 0;
            void Piece(float a, float b, float y0, float y1)
            {
                if (b - a < 0.01f || y1 - y0 < 0.01f) return;
                Vector3 c = centre(a, b, y0, y1), sz = size(b - a, y1 - y0);
                Block($"{name}_{n++}", parent, c, sz, inner);
                if (outer == inner) return;
                // Thin skin on the outer face in the other material (brick outside, wallpaper inside).
                Vector3 skinSize = new(outward.x != 0f ? 0.02f : sz.x, sz.y, outward.z != 0f ? 0.02f : sz.z);
                Primitive(PrimitiveType.Cube, $"{name}_Skin", parent, c + outward * (WallThick / 2f + 0.011f), skinSize, outer, false);
            }
            foreach (var o in sorted)
            {
                Piece(cursor, o.from, 0f, WallHeight);
                Piece(o.from, o.to, o.top, WallHeight);   // above the opening
                Piece(o.from, o.to, 0f, o.bottom);        // below (window sill)
                cursor = o.to;
            }
            Piece(cursor, end, 0f, WallHeight);
        }

        private static void Dado(Transform parent, Palette m, Vector3 centreOnWall, Vector3 along, float length)
        {
            Vector3 size = along == Vector3.right ? new Vector3(length, 1f, 0.03f) : new Vector3(0.03f, 1f, length);
            Primitive(PrimitiveType.Cube, "Dado", parent, centreOnWall + Vector3.up * 0.5f, size, m.WoodDark, false);
            Vector3 rail = along == Vector3.right ? new Vector3(length, 0.05f, 0.05f) : new Vector3(0.05f, 0.05f, length);
            Primitive(PrimitiveType.Cube, "DadoRail", parent, centreOnWall + Vector3.up * 1.0f, rail, m.Wood, false);
        }

        /// <summary>Planks nailed across a doorway (solid, so it blocks people and the NavMesh).</summary>
        private static GameObject Boards(Transform parent, string name, Vector3 doorCentreAtFloor, Vector3 wallNormal, float width, Palette m)
        {
            var g = new GameObject(name);
            g.transform.SetParent(parent, false);
            g.transform.position = doorCentreAtFloor;
            g.transform.rotation = Quaternion.LookRotation(wallNormal);
            var col = g.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, DoorHeight / 2f, 0f);
            col.size = new Vector3(width, DoorHeight, 0.25f);
            for (int i = 0; i < 5; i++)
            {
                var plank = Primitive(PrimitiveType.Cube, "Plank", g.transform, new Vector3(0f, 0.3f + i * 0.45f, 0f), new Vector3(width + 0.2f, 0.18f, 0.05f), m.Planks, false);
                plank.transform.localRotation = Quaternion.Euler(0f, 0f, (i % 2 == 0 ? 4f : -5f));
            }
            return g;
        }

        private static GameObject ComingSoon(Transform parent, string text, Vector3 position, Vector3 facing)
        {
            var frame = new WallFrame(position - Vector3.up * position.y, facing);
            var t = FrameText(frame, parent, $"Sign_{text}", 0f, position.y, new Vector2(700f, 70f), 48, text, new Color(1f, 0.85f, 0.2f), bold: true, offset: 0f);
            return t.canvas.gameObject;
        }

        private static void Sign(Transform parent, string text, Vector3 position, Vector3 facing)
        {
            var frame = new WallFrame(position - Vector3.up * position.y, facing);
            var canvas = WorldCanvas($"Sign_{text}", parent, Vector3.zero, new Vector2(400f, 70f), 0.003f);
            Object.DestroyImmediate(canvas.GetComponent<Billboard>());
            canvas.position = position;
            canvas.rotation = frame.Rotation;
            var bg = UiElement<Image>("Background", canvas, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(400f, 70f));
            bg.color = new Color(0.1f, 0.25f, 0.15f, 0.95f);
            var t = UiElement<Text>("Text", canvas, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(400f, 70f));
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = 46;
            t.fontStyle = FontStyle.Bold;
            t.alignment = TextAnchor.MiddleCenter;
            t.color = Color.white;
            t.text = text;
        }

        private static Light Lamp(Transform parent, string name, Vector3 pos, float intensity, bool shadows, bool warm)
        {
            var light = PointLight(parent, name, pos, intensity, shadows);
            light.color = warm ? new Color(1f, 0.74f, 0.45f) : new Color(0.9f, 0.95f, 1f);
            light.range = 8f;
            return light;
        }

        /// <summary>
        /// Place a Kenney Furniture Kit model, fitted to <paramref name="size"/> (width, height, depth before
        /// rotation) with its base centred on <paramref name="position"/>. Falls back to a plain block if the
        /// model isn't in the project. Optional box collider fitted to the result.
        /// </summary>
        private static GameObject Prop(Transform parent, string model, Vector3 position, float yaw, Vector3 size, Material fallback, bool collider)
        {
            var root = new GameObject($"Prop_{model}");
            root.transform.SetParent(parent, true);
            root.transform.position = position;

            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"{KenneyDir}/{model}.fbx");
            if (asset != null)
            {
                // Scale through an axis-aligned wrapper so models imported with a built-in rotation still fit.
                var fit = new GameObject("Fit").transform;
                fit.SetParent(root.transform, false);
                var visual = (GameObject)PrefabUtility.InstantiatePrefab(asset);
                visual.transform.SetParent(fit, false);
                foreach (var c in visual.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);

                Bounds b = RendererBounds(visual);
                if (b.size.x > 0.0001f && b.size.y > 0.0001f && b.size.z > 0.0001f)
                {
                    fit.localScale = new Vector3(size.x / b.size.x, size.y / b.size.y, size.z / b.size.z);
                    b = RendererBounds(visual);
                    fit.position += position - new Vector3(b.center.x, b.min.y, b.center.z);
                }
            }
            else
            {
                Primitive(PrimitiveType.Cube, "Placeholder", root.transform, new Vector3(0f, size.y / 2f, 0f), size, fallback, false);
            }

            if (collider)
            {
                var box = root.AddComponent<BoxCollider>();
                box.center = new Vector3(0f, size.y / 2f, 0f);
                box.size = size;
            }

            root.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            return root;
        }

        private static Bounds RendererBounds(GameObject go)
        {
            var renderers = go.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
            Bounds b = renderers[0].bounds;
            foreach (var r in renderers.Skip(1)) b.Encapsulate(r.bounds);
            return b;
        }

        // ---- things fixed to walls (boards, signs, buttons): everything is placed relative to a wall face.

        /// <summary>A wall face: a point on it at floor level, and the direction pointing into the room.</summary>
        private readonly struct WallFrame
        {
            public readonly Vector3 Origin;
            public readonly Vector3 Normal;
            public readonly Vector3 Right; // the viewer's right when facing the wall

            public WallFrame(Vector3 originAtFloor, Vector3 normalIntoRoom)
            {
                Origin = originAtFloor;
                Normal = normalIntoRoom.normalized;
                Right = Vector3.Cross(Vector3.up, -Normal).normalized;
            }

            public Quaternion Rotation => Quaternion.LookRotation(-Normal, Vector3.up);
            public Vector3 At(float u, float v, float offset) => Origin + Right * u + Vector3.up * v + Normal * offset;
        }

        private static void FramePanel(WallFrame f, Transform parent, string name, float u, float v, float width, float height, Material mat, float offset)
        {
            var p = GameObject.CreatePrimitive(PrimitiveType.Cube);
            p.name = name;
            Object.DestroyImmediate(p.GetComponent<Collider>());
            p.transform.SetParent(parent, true);
            p.transform.SetPositionAndRotation(f.At(u, v, offset), f.Rotation);
            p.transform.localScale = new Vector3(width, height, 0.02f);
            p.GetComponent<Renderer>().sharedMaterial = mat;
        }

        // Overload so a panel can be parented to a board group created after the frame.
        private static void FramePanel(Transform parent, WallFrame f, string name, float u, float v, float width, float height, Material mat, float offset) =>
            FramePanel(f, parent, name, u, v, width, height, mat, offset);

        private static GameObject FrameButton(WallFrame f, Transform parent, string name, float u, float v, float width, float height, Material mat)
        {
            var b = GameObject.CreatePrimitive(PrimitiveType.Cube);
            b.name = name;
            if (parent != null) b.transform.SetParent(parent, true);
            b.transform.SetPositionAndRotation(f.At(u, v, 0.03f), f.Rotation);
            b.transform.localScale = new Vector3(width, height, 0.03f);
            b.GetComponent<Renderer>().sharedMaterial = mat;
            return b;
        }

        private static Text FrameText(WallFrame f, Transform parent, string name, float u, float v, Vector2 size, int fontSize, string text,
            Color colour, bool bold = false, TextAnchor align = TextAnchor.MiddleCenter, float offset = 0.025f)
        {
            var canvas = WorldCanvas(name, null, Vector3.zero, size, 0.002f);
            Object.DestroyImmediate(canvas.GetComponent<Billboard>());
            canvas.SetPositionAndRotation(f.At(u, v, offset), f.Rotation);
            if (parent != null) canvas.SetParent(parent, true);
            var t = UiElement<Text>("Text", canvas, new Vector2(0.5f, 0.5f), Vector2.zero, size);
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = fontSize;
            t.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            t.alignment = align;
            t.color = colour;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.text = text;
            return t;
        }
    }
}
