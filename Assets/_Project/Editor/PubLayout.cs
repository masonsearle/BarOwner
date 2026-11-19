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
    /// Everyone starts with an empty snug (x -9..-1, z -6..3), the office (x -1..4, z 3..9) and the cellar
    /// stairs (x -3..-1, z 3..9) behind the staff door; the rest is land to buy (see BuildShell's map).
    /// Cellar under the ground to the north (x -3..4, z 9..14, floor y -2.6), down the stairs.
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
            BuildFurniture(room, m);
            BuildBackOfHouse(room, m);
            BuildOutside(room, m);

            var sockets = BuildCellar(room, m, kegPrefab);
            BuildBarStock(glassPrefab);
            BuildLooseProps(m, glassPrefab, kegPrefab);

            BuildManagers(publicLights);
            BuildOfficeBoards(m, decorPrefabs);
            BuildFrontOfHouseFittings(m, publicLights);
            BuildCustomerDirector(customerPrefab, glassPrefab, room);
            BuildStaffManager(staffPrefab);
            BuildZones(m);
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

            // What you've bought: a small pub. The bar room (front door on the street), the office behind it
            // and the cellar stairs behind the staff door. Everything else on the site is your land, grass for
            // now: close an area in with walls (build mode) and it becomes a room with a floor, ceiling and light.
            //
            //   z 9  +-----------+--+
            //        |  office   |st|   land (grass) all the way to x 17, z 15
            //   z 3  +-----------+dr+
            //        |   bar room   ]  <- the east wall (x -1) is placeable wall pieces: cut doorways through it
            //   z -6 +--front door--+
            //       x -9        -3 -1

            // --- Floors (top surface at y = 0) and ceiling. No floor over the cellar stairs (x -3..-1, z 5..9).
            Floor(shell, "Floor_BarRoom", -9f, -1f, -6f, 3f, m.Carpet);
            Floor(shell, "Floor_Office", -9f, -3f, 3f, 9f, m.Floorboards);
            Floor(shell, "Floor_Landing", -3f, -1f, 3f, 5f, m.Lino);
            Ceiling(shell, -9f, -1f, -6f, 9f, m.Nicotine);

            // --- Outside walls (the bar room's east wall is placeable pieces: see BarRoomEastWall).
            WallX(shell, "Wall_South", -6f, -9f, -1f, m.Brick, m.Wallpaper,
                (-5.6f, -4.4f, 0f, DoorHeight),            // front door
                (-8.2f, -6.6f, 0.9f, 2.3f),                // windows
                (-3.4f, -1.8f, 0.9f, 2.3f));
            WallZ(shell, "Wall_West", -9f, -6f, 9f, m.Brick, m.Wallpaper, (-1.2f, 0.6f, 0.9f, 2.3f));
            WallX(shell, "Wall_North", 9f, -9f, -1f, m.Brick, m.WallBack);
            WallZ(shell, "Wall_StairsEast", -1f, 3f, 9f, m.Brick, m.WallBack);
            Windows(shell, m);

            // --- Inside: the bar room's back wall (staff door to the landing), and the office off the landing.
            WallX(shell, "Wall_BarBack", 3f, -9f, -1f, m.WallBack, m.Wallpaper, (-2.9f, -1.9f, 0f, DoorHeight));
            WallZ(shell, "Wall_OfficeEast", -3f, 3f, 9f, m.WallBack, m.WallBack, (3.6f, 4.6f, 0f, DoorHeight));

            // Wood panelling (dado) round the bar room's outside walls: that proper old-pub look.
            Dado(shell, m, new Vector3(-7.3f, 0f, -5.89f), Vector3.right, 3.4f);
            Dado(shell, m, new Vector3(-2.7f, 0f, -5.89f), Vector3.right, 3.4f);
            Dado(shell, m, new Vector3(-8.89f, 0f, -1.5f), Vector3.forward, 9f);

            // --- Lights.
            publicLights.Add(Lamp(shell, "Light_Bar_North", new Vector3(-5f, 2.95f, 1.2f), 2.8f, true, warm: true));
            var flicker = Lamp(shell, "Light_Bar_Front", new Vector3(-5f, 2.95f, -3.6f), 2.4f, false, warm: true);
            flicker.gameObject.AddComponent<FlickeringLight>();
            publicLights.Add(flicker);
            publicLights.Add(Lamp(shell, "Light_Bar_West", new Vector3(-7.6f, 2.95f, -1f), 1.8f, false, warm: true));
            publicLights.Add(Lamp(shell, "Light_Bar_East", new Vector3(-2.4f, 2.95f, -1f), 1.8f, false, warm: true));
            Lamp(shell, "Light_Office", new Vector3(-6f, 2.95f, 6f), 2f, false, warm: true);
            Lamp(shell, "Light_Landing", new Vector3(-2f, 2.95f, 4f), 1.2f, false, warm: true);

            return publicLights;
        }

        private static void Windows(Transform shell, Palette m)
        {
            // Glass panes in the window openings (no collider in the way of light, but solid for players).
            void Pane(Vector3 c, Vector3 size) => Primitive(PrimitiveType.Cube, "WindowPane", shell, c, size, m.WindowGlass, true);
            Pane(new Vector3(-7.4f, 1.6f, -6f), new Vector3(1.6f, 1.4f, 0.04f));
            Pane(new Vector3(-2.6f, 1.6f, -6f), new Vector3(1.6f, 1.4f, 0.04f));
            Pane(new Vector3(-9f, 1.6f, -0.3f), new Vector3(0.04f, 1.4f, 1.8f));
        }

        // ================================================================ tables, chairs, sofas…

        private static void BuildFurniture(Transform room, Palette m)
        {
            var furniture = Group("Furniture", room);

            // A new pub starts empty: just the bar room's east wall (placeable, so you can knock doorways
            // through to rooms you build) and the office desk. The bar, tables, toilets... are up to you.
            var defaults = new List<BuildManager.FurnitureSave>(BarRoomEastWall()) { OfficeDesk() };
            BuildBuildSystem(m, defaults, BarDefaults());

            Prop(furniture, "rugDoormat", new Vector3(-5f, 0.005f, -5.4f), 0f, new Vector3(1.2f, 0.02f, 0.7f), m.Dark, collider: false);
        }

        /// <summary>The bar room's east wall (x -1, z -6..3) as nine 1 m wall pieces.</summary>
        private static IEnumerable<BuildManager.FurnitureSave> BarRoomEastWall()
        {
            for (int i = 0; i < 9; i++)
                yield return new BuildManager.FurnitureSave { type = (int)FurnitureType.Wall, position = new Vector3(-1f, 0f, -5.5f + i), yaw = 90f };
        }

        /// <summary>The office desk (the laptop goes on it once bought).</summary>
        private static BuildManager.FurnitureSave OfficeDesk() =>
            new() { type = (int)FurnitureType.OfficeDesk, position = new Vector3(-6f, 0f, 6f), yaw = 0f };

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

        // ================================================================ back office + cellar stairs (start)

        private static void BuildBackOfHouse(Transform room, Palette m)
        {
            var back = Group("BackOfHouse", room);

            // The office (behind the bar room, off the landing): the desk is placeable; the safe stays put.
            Block("Safe", back, new Vector3(-3.6f, 0.35f, 8.5f), new Vector3(0.6f, 0.7f, 0.6f), m.Metal);

            // Cellar stairs: a ramp from the landing behind the bar (x -3..-1, z 5, y 0) down to the cellar
            // (z 9, y -2.6), walled both sides. Fixed: every pub has its cellar here.
            float run = 4f, drop = -CellarFloor;
            float angle = Mathf.Atan2(drop, run) * Mathf.Rad2Deg;
            Vector3 normal = Quaternion.Euler(angle, 0f, 0f) * Vector3.up;
            var ramp = Block("Ramp", back, new Vector3(-2f, -drop / 2f, 7f) - normal * 0.1f, new Vector3(2f, 0.2f, Mathf.Sqrt(run * run + drop * drop) + 0.1f), m.WoodDark);
            ramp.transform.localRotation = Quaternion.Euler(angle, 0f, 0f);
            Block("Ramp_Wall_W", back, new Vector3(-3f, CellarFloor / 2f, 7f), new Vector3(WallThick, -CellarFloor, 4f), m.Brick);
            Block("Ramp_Wall_E", back, new Vector3(-1f, CellarFloor / 2f, 7f), new Vector3(WallThick, -CellarFloor, 4f), m.Brick);
            Block("Ramp_Rail_W", back, new Vector3(-2.85f, -drop / 2f + 0.9f, 7f), new Vector3(0.05f, 0.05f, 4.2f), m.Brass).transform.localRotation = Quaternion.Euler(angle, 0f, 0f);
            Lamp(back, "Light_Ramp", new Vector3(-2f, 2.4f, 6.5f), 1.1f, false, warm: true);
        }

        // ================================================================ outside: street, garden, yard

        private static void BuildOutside(Transform room, Palette m)
        {
            var outside = Group("Outside", room);
            Floor(outside, "Pavement_South", -12f, 17f, -9f, -6f, m.Pavement);
            Floor(outside, "Road", -12f, 17f, -14f, -9f, m.Asphalt, top: -0.12f);
            Floor(outside, "Pavement_West", -12f, -9f, -6f, 15f, m.Pavement);
            // Your land: grass from the bar room's east wall to the fence (x -1..17, z -6..15). Wall an area in
            // and it becomes a room (RoomBuilder). Behind the building, over the cellar, is concrete.
            Floor(outside, "Land", -1f, 17f, -6f, 15f, m.Grass);
            Floor(outside, "Ground_North", -9f, -1f, 9f, 15f, m.Concrete);

            // Fences round the back and side of the land (the street side is open).
            Block("Fence_East", outside, new Vector3(17f, 0.75f, 4.5f), new Vector3(0.08f, 1.5f, 21f), m.Planks);
            Block("Fence_North", outside, new Vector3(4f, 0.75f, 15f), new Vector3(26f, 1.5f, 0.08f), m.Planks);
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
            // South wall, with the bottom of the stairs (x -3..-1) open.
            Block("Cellar_Wall_S", cellar, new Vector3(1.5f, cy, z0), new Vector3(5f, h, WallThick), m.Brick);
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
            cage.transform.position = new Vector3(3.2f, CellarFloor, 10.2f); // east end, clear of the stairs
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

            // Brewery supplier.
            var supplierGo = new GameObject("KegSupplier");
            supplierGo.AddComponent<NetworkObject>();
            var supplier = supplierGo.AddComponent<KegSupplier>();
            var drop = new GameObject("DeliveryPoint").transform;
            drop.SetParent(supplierGo.transform, false);
            drop.position = new Vector3(-3.2f, 0.4f, -7.3f); // the drayman leaves them on the pavement out front
            SetRef(supplier, "kegPrefab", kegPrefab.GetComponent<NetworkObject>());
            SetRef(supplier, "deliveryPoint", drop);

            return sockets;
        }

        // ================================================================ taps, rack, till, loose props

        /// <summary>
        /// The starting bar, as placeable pieces: five counters with a return at the west end (customers on
        /// the south side), a back bar against the north wall, three taps, the till, a glass rack and a sink.
        /// </summary>
        private static IEnumerable<BuildManager.FurnitureSave> BarDefaults()
        {
            BuildManager.FurnitureSave F(FurnitureType t, Vector3 p, float yaw) => new() { type = (int)t, position = p, yaw = yaw };
            var list = new List<BuildManager.FurnitureSave>();
            foreach (float x in new[] { -6.5f, -5.5f, -4.5f, -3.5f, -2.5f })
                list.Add(F(FurnitureType.BarCounter, new Vector3(x, 0f, 1.2f), 180f));    // customers face north
            list.Add(F(FurnitureType.BarCounter, new Vector3(-7.45f, 0f, 2.1f), 270f));  // the return at the west end
            foreach (float x in new[] { -6.5f, -5.5f, -4.5f, -3.5f })
                list.Add(F(FurnitureType.BackBar, new Vector3(x, 0f, 2.67f), 180f));
            const float counterTop = 1.11f, backTop = 0.93f;
            list.Add(F(FurnitureType.TapLager, new Vector3(-5.5f, counterTop, 1.2f), 180f));
            list.Add(F(FurnitureType.TapBitter, new Vector3(-4.5f, counterTop, 1.2f), 180f));
            list.Add(F(FurnitureType.TapCider, new Vector3(-3.5f, counterTop, 1.2f), 180f));
            list.Add(F(FurnitureType.Till, new Vector3(-2.5f, counterTop, 1.2f), 180f));
            list.Add(F(FurnitureType.GlassRack, new Vector3(-6.5f, backTop, 2.67f), 180f));
            list.Add(F(FurnitureType.GlassSink, new Vector3(-5.5f, backTop, 2.67f), 180f));
            return list;
        }

        /// <summary>The pub's glass stock and till (logic only: what you see is placed in build mode).</summary>
        private static void BuildBarStock(GameObject glassPrefab)
        {
            var stock = new GameObject("GlassStock");
            stock.transform.position = new Vector3(-5.5f, 1f, 2.5f);
            stock.AddComponent<NetworkObject>();
            var glassSink = stock.AddComponent<GlassSink>();
            SetRef(glassSink, "glassPrefab", glassPrefab.GetComponent<NetworkObject>());

            var till = new GameObject("Till");
            till.transform.position = new Vector3(-2.5f, 1.3f, 1.2f);
            till.AddComponent<NetworkObject>();
            till.AddComponent<BarTill>();
        }

        private static void BuildLooseProps(Palette m, GameObject glassPrefab, GameObject kegPrefab)
        {

            DrinkType[] spares = { DrinkType.Lager, DrinkType.Bitter, DrinkType.Cider };
            for (int i = 0; i < spares.Length; i++)
            {
                var keg = (GameObject)PrefabUtility.InstantiatePrefab(kegPrefab);
                keg.transform.position = new Vector3(-0.4f + i * 0.6f, CellarFloor + 0.31f, 10.6f);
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

            // Price chalkboard in the office (east wall, by the door to the landing).
            var priceWall = new WallFrame(new Vector3(-3.11f, 0f, 7f), Vector3.left); // office, east wall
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
            var north = new WallFrame(new Vector3(-6f, 0f, 8.89f), Vector3.back);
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
            var west = new WallFrame(new Vector3(-8.89f, 0f, 6f), Vector3.right);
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
            var east = new WallFrame(new Vector3(-6f, 0f, 3.11f), Vector3.forward); // the office's south wall
            var shopGo = new GameObject("DecorShop");
            shopGo.AddComponent<NetworkObject>();
            var shop = shopGo.AddComponent<DecorShop>();
            var drop = new GameObject("DeliveryPoint").transform;
            drop.SetParent(shopGo.transform, false);
            drop.position = new Vector3(-2.2f, 0.3f, -7.3f); // furniture deliveries: on the pavement too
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
            FrameText(east, builders, "Title", 0.85f, 2.18f, new Vector2(700f, 60f), 34, "UPGRADES", ink, bold: true);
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

            // Bar spots and the queue come from wherever the bar counters are placed now.
            var barSpots = new Transform[0];
            var queueSpots = new Transform[0];

            // Every seat comes from placed furniture now (Placeable seats), so there are no fixed ones.
            var seats = new List<Transform>();
            var seatExpansion = new List<int>();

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

        private static void BuildZones(Palette m)
        {
            var go = new GameObject("PubZones");
            var zones = go.AddComponent<PubZones>();
            var so = new SerializedObject(zones);
            var list = so.FindProperty("zones");
            var defs = new (string name, Bounds b, bool pub, int exp, bool outdoors)[]
            {
                // The building you start with: the bar room (customers), the office and the cellar stairs (staff).
                // Rooms you build on the land are worked out by RoomBuilder.
                ("BarRoom", new Bounds(new Vector3(-5f, 1.5f, -1.5f), new Vector3(8f, 3.2f, 9f)), true, -1, false),
                ("Stairs", new Bounds(new Vector3(-2f, 1.5f, 6f), new Vector3(2f, 3.2f, 6f)), false, -1, false),
                ("Office", new Bounds(new Vector3(-6f, 1.5f, 6f), new Vector3(6f, 3.2f, 6f)), false, -1, false),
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
            // The staff side of the bar comes from the placed bar pieces now (BarPiece.InStaffArea).
            so.FindProperty("behindBar").arraySize = 0;
            so.FindProperty("land").boundsValue = new Bounds(new Vector3(8f, 1.5f, 4.5f), new Vector3(18f, 3.2f, 21f)); // x -1..17, z -6..15
            so.ApplyModifiedPropertiesWithoutUndo();

            // Rooms built on the land: the building's own outside walls next to it count as walls too
            // (its east wall onto the land is placeable pieces, so it's counted from those).
            var builder = new GameObject("RoomBuilder").AddComponent<RoomBuilder>();
            var rb = new SerializedObject(builder);
            var walls = new[]
            {
                new Vector4(-9f, -6f, -1f, -6f), new Vector4(-9f, -6f, -9f, 9f), new Vector4(-9f, 9f, -1f, 9f), new Vector4(-1f, 3f, -1f, 9f),
            };
            var fixedWalls = rb.FindProperty("fixedWalls");
            fixedWalls.arraySize = walls.Length;
            for (int i = 0; i < walls.Length; i++) fixedWalls.GetArrayElementAtIndex(i).vector4Value = walls[i];
            rb.FindProperty("floorMaterial").objectReferenceValue = m.Floorboards;
            rb.FindProperty("ceilingMaterial").objectReferenceValue = m.Nicotine;
            rb.FindProperty("ceilingLayer").intValue = BuildHiddenLayerIndex;
            rb.ApplyModifiedPropertiesWithoutUndo();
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
        private static readonly Vector3 BuildingMiddle = new(-5f, 0f, 1.5f); // the middle of the building you start with (sets which face of a wall is "outside")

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
