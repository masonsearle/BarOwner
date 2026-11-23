using System.Linq;
using BarOwner.Building;
using BarOwner.Kitchen;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace BarOwner.EditorTools
{
    /// <summary>
    /// Food &amp; kitchen (M15): the carried food item, the kitchen kit (fridge, fryer, grill, oven, pass: placeable
    /// facilities whose front and stand spot are on -Z) and the menu board, plus the scene's Kitchen manager.
    /// Greybox shapes for now; see claude/Handover_Code_to_Art.md for the art requests.
    /// </summary>
    public static partial class GreyboxBarBuilder
    {
        private const string FoodPrefabPath = PrefabDir + "/FoodItem.prefab";
        private static GameObject _foodPrefab;

        // ------------------------------------------------------------------ the carried food item

        private static GameObject BuildFoodPrefab(Palette m)
        {
            var root = new GameObject("FoodItem");

            // Delivery box (cardboard, with a coloured label for the dish).
            var box = Block("Box", root.transform, new Vector3(0f, 0f, 0f), new Vector3(0.42f, 0.24f, 0.32f), m.Crate);
            var label = Primitive(PrimitiveType.Cube, "Label", box.transform, new Vector3(0f, 0f, -0.51f), new Vector3(0.7f, 0.5f, 0.02f), m.Ceiling, false);

            // Raw portion: a steel tray with the food on it.
            var raw = new GameObject("Raw");
            raw.transform.SetParent(root.transform, false);
            var tray = Block("Tray", raw.transform, Vector3.zero, new Vector3(0.24f, 0.03f, 0.18f), m.Metal);
            var rawFood = Primitive(PrimitiveType.Cube, "Food", raw.transform, new Vector3(0f, 0.035f, 0f), new Vector3(0.17f, 0.04f, 0.12f), m.Ceiling, false);

            // Plated: a plate with a heap of food (burnt = blackened).
            var plate = new GameObject("Plate");
            plate.transform.SetParent(root.transform, false);
            var dish = Primitive(PrimitiveType.Cylinder, "Dish", plate.transform, Vector3.zero, new Vector3(0.26f, 0.012f, 0.26f), m.Foam, false);
            var dishCol = dish.AddComponent<BoxCollider>();
            dishCol.size = new Vector3(1f, 2f, 1f);
            var food = Primitive(PrimitiveType.Sphere, "Food", plate.transform, new Vector3(0f, 0.03f, 0f), new Vector3(0.17f, 0.06f, 0.13f), m.Ceiling, false);
            foreach (var r in new[] { label, rawFood, food }) r.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;

            // The modelled box, raw tray and plated dishes (the box keeps its coloured dish label).
            if (ArtSkin(box.transform, "Prop_FoodBox", new Vector3(0f, -0.12f, 0f), 0f, "Box") != null)
                label.GetComponent<Renderer>().enabled = true; // (it's a child of the box, so it was hidden with it)
            var rawArt = ArtSkin(raw.transform, "Prop_RawTray", new Vector3(0f, -0.015f, 0f), 0f);
            Renderer rawFoodRenderer = rawArt != null ? rawArt.GetComponentInChildren<Renderer>() : rawFood.GetComponent<Renderer>();
            var plateDish = BuildDishVisual(plate.transform, dish, food.GetComponent<Renderer>());
            raw.SetActive(false);
            plate.SetActive(false);
            box.SetActive(false);

            AddNetworkPhysics(root, 1f, "Food");
            var item = root.AddComponent<FoodItem>();
            SetRef(item, "boxVisual", box);
            SetRef(item, "boxLabel", label.GetComponent<Renderer>());
            SetRef(item, "rawVisual", raw);
            SetRef(item, "rawFood", rawFoodRenderer);
            if (plateDish != null) SetRef(item, "plateDish", plateDish);
            SetRef(item, "plateVisual", plate);
            SetRef(item, "plateFood", food.GetComponent<Renderer>());

            var prefab = PrefabUtility.SaveAsPrefabAsset(root, FoodPrefabPath);
            Object.DestroyImmediate(root);
            _foodPrefab = prefab;
            return prefab;
        }

        /// <summary>The scene's Kitchen manager (stock, prices, cash-and-carry deliveries out front by the kegs).</summary>
        private static void BuildKitchenManager()
        {
            if (_foodPrefab == null) return;
            var go = new GameObject("Kitchen");
            go.AddComponent<NetworkObject>();
            var kitchen = go.AddComponent<Kitchen.Kitchen>();
            var drop = new GameObject("DeliveryPoint").transform;
            drop.SetParent(go.transform, false);
            drop.position = new Vector3(-5.2f, 0.4f, -7.3f); // on the pavement out front, beside where the kegs land
            SetRef(kitchen, "foodPrefab", _foodPrefab.GetComponent<NetworkObject>());
            SetRef(kitchen, "deliveryPoint", drop);
        }

        // ------------------------------------------------------------------ kitchen kit (furniture)

        private static Text KitLabel(GameObject root, float height, int fontSize = 30)
        {
            var canvas = WorldCanvas("Label", root.transform, new Vector3(0f, height, 0f), new Vector2(380f, 160f), 0.0025f);
            var text = UiElement<Text>("Text", canvas, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(380f, 160f));
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = fontSize;
            text.alignment = TextAnchor.LowerCenter;
            text.color = Color.white;
            text.supportRichText = true;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.gameObject.AddComponent<Outline>().effectColor = Color.black;
            return text;
        }

        /// <summary>Kitchen kit. Returns nav blockers (none: the root box is solid).</summary>
        private static void BuildKitchenKit(FurnitureType type, GameObject root, Palette m, BoxCollider box)
        {
            if (root.GetComponent<NetworkObject>() == null) root.AddComponent<NetworkObject>();
            var stand = Child(root, "StandSpot", new Vector3(0f, 0f, -0.75f), Quaternion.identity);
            switch (type)
            {
                case FurnitureType.KitchenFridge:
                {
                    Primitive(PrimitiveType.Cube, "Body", root.transform, new Vector3(0f, 0.95f, 0f), new Vector3(0.75f, 1.9f, 0.7f), m.Metal, false);
                    Primitive(PrimitiveType.Cube, "DoorLine", root.transform, new Vector3(0f, 1.25f, -0.352f), new Vector3(0.74f, 0.015f, 0.01f), m.Dark, false);
                    Primitive(PrimitiveType.Cube, "Handle", root.transform, new Vector3(0.3f, 1.0f, -0.37f), new Vector3(0.03f, 0.5f, 0.03f), m.Dark, false);
                    ArtSkin(root, "Prop_KitchenFridge");
                    box.center = new Vector3(0f, 0.95f, 0f); box.size = new Vector3(0.75f, 1.9f, 0.7f);
                    var fridge = root.AddComponent<KitchenFridge>();
                    SetRef(fridge, "label", KitLabel(root, 2.25f, 28));
                    SetRef(fridge, "standSpot", stand);
                    break;
                }
                case FurnitureType.Fryer:
                case FurnitureType.Grill:
                case FurnitureType.Oven:
                {
                    var kind = type == FurnitureType.Grill ? StationKind.Grill : type == FurnitureType.Oven ? StationKind.Oven : StationKind.Fryer;
                    Primitive(PrimitiveType.Cube, "Body", root.transform, new Vector3(0f, 0.45f, 0f), new Vector3(0.8f, 0.9f, 0.7f), m.Metal, false);
                    GameObject foodGo;
                    if (kind == StationKind.Oven)
                    {
                        Primitive(PrimitiveType.Cube, "Door", root.transform, new Vector3(0f, 0.45f, -0.352f), new Vector3(0.6f, 0.45f, 0.01f), m.Dark, false);
                        Primitive(PrimitiveType.Cube, "Window", root.transform, new Vector3(0f, 0.5f, -0.36f), new Vector3(0.4f, 0.2f, 0.01f), m.WindowGlass, false);
                        foodGo = Primitive(PrimitiveType.Cube, "Food", root.transform, new Vector3(0f, 0.45f, -0.25f), new Vector3(0.3f, 0.08f, 0.2f), m.Ceiling, false);
                    }
                    else if (kind == StationKind.Grill)
                    {
                        Primitive(PrimitiveType.Cube, "Plate", root.transform, new Vector3(0f, 0.905f, 0f), new Vector3(0.7f, 0.02f, 0.6f), m.Dark, false);
                        foodGo = Primitive(PrimitiveType.Cylinder, "Food", root.transform, new Vector3(0f, 0.93f, 0f), new Vector3(0.14f, 0.02f, 0.14f), m.Ceiling, false);
                    }
                    else
                    {
                        Primitive(PrimitiveType.Cube, "Oil", root.transform, new Vector3(0f, 0.86f, 0f), new Vector3(0.6f, 0.02f, 0.5f), m.Liquid, false);
                        Primitive(PrimitiveType.Cube, "Basket", root.transform, new Vector3(0f, 0.95f, -0.1f), new Vector3(0.3f, 0.12f, 0.22f), m.Metal, false);
                        foodGo = Primitive(PrimitiveType.Cube, "Food", root.transform, new Vector3(0f, 1.0f, -0.1f), new Vector3(0.26f, 0.05f, 0.18f), m.Ceiling, false);
                    }
                    foodGo.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                    // Modelled station (the food shape stays: the code shows it in the basket / on the plate / in the oven).
                    ArtSkin(root, kind == StationKind.Grill ? "Prop_Grill" : kind == StationKind.Oven ? "Prop_Oven" : "Prop_Fryer", "Body", "Door", "Window", "Plate", "Oil", "Basket");
                    foodGo.SetActive(false);
                    var smoke = new GameObject("Smoke");
                    smoke.transform.SetParent(root.transform, false);
                    for (int i = 0; i < 3; i++)
                        Primitive(PrimitiveType.Sphere, $"Puff_{i}", smoke.transform, new Vector3(0.08f * (i - 1), 1.15f + 0.18f * i, 0f), Vector3.one * (0.22f + 0.08f * i), m.Dark, false)
                            .GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                    smoke.SetActive(false);
                    box.center = new Vector3(0f, 0.45f, 0f); box.size = new Vector3(0.8f, 0.9f, 0.7f);
                    var station = root.AddComponent<CookingStation>();
                    var so = new SerializedObject(station);
                    so.FindProperty("kind").intValue = (int)kind;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    SetRef(station, "standSpot", stand);
                    SetRef(station, "foodVisual", foodGo);
                    SetRef(station, "foodRenderer", foodGo.GetComponent<Renderer>());
                    SetRef(station, "smoke", smoke);
                    SetRef(station, "label", KitLabel(root, 1.55f));
                    // Modelled food while it cooks (art pass 3), one per dish this station does, where the food sits.
                    var dishVisuals = new Object[5];
                    Vector3 foodAt = kind == StationKind.Oven ? new Vector3(0f, 0.45f, -0.25f) : kind == StationKind.Grill ? new Vector3(0f, 0.93f, 0f) : new Vector3(0f, 0.95f, -0.1f);
                    foreach (var dish in new[] { DishType.Chips, DishType.FishAndChips, DishType.Burger, DishType.PieAndMash })
                    {
                        if (Dishes.Station(dish) != kind) continue;
                        string prop = dish switch
                        {
                            DishType.Chips => "Prop_Cooking_Chips", DishType.FishAndChips => "Prop_Cooking_Fish",
                            DishType.Burger => "Prop_Cooking_Burger", _ => "Prop_Cooking_Pie",
                        };
                        var holder = new GameObject(prop.Replace("Prop_", ""));
                        holder.transform.SetParent(root.transform, false);
                        holder.transform.localPosition = foodAt;
                        if (ArtSkin(holder.transform, prop, Vector3.zero, 0f) == null) { Object.DestroyImmediate(holder); continue; }
                        foreach (var r in holder.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = ShadowCastingMode.Off;
                        holder.SetActive(false);
                        dishVisuals[(int)dish] = holder;
                    }
                    SetRefs(station, "dishVisuals", dishVisuals);
                    break;
                }
                case FurnitureType.KitchenPass:
                {
                    // A steel counter with a heat lamp gantry and the ticket rail along the front.
                    Primitive(PrimitiveType.Cube, "Counter", root.transform, new Vector3(0f, 0.475f, 0f), new Vector3(1.4f, 0.95f, 0.6f), m.Metal, false);
                    foreach (float x in new[] { -0.65f, 0.65f })
                        Primitive(PrimitiveType.Cube, "Post", root.transform, new Vector3(x, 1.35f, 0.2f), new Vector3(0.04f, 0.8f, 0.04f), m.Metal, false);
                    Primitive(PrimitiveType.Cube, "HeatLamp", root.transform, new Vector3(0f, 1.73f, 0.05f), new Vector3(1.4f, 0.06f, 0.35f), m.Dark, false);
                    Primitive(PrimitiveType.Cube, "Rail", root.transform, new Vector3(0f, 1.62f, -0.12f), new Vector3(1.3f, 0.02f, 0.02f), m.Metal, false);
                    ArtSkin(root, "Prop_KitchenPass");
                    var plateSpot = Child(root, "PlateSpot", new Vector3(0f, 0.97f, -0.05f), Quaternion.identity);
                    box.center = new Vector3(0f, 0.475f, 0f); box.size = new Vector3(1.4f, 0.95f, 0.6f);
                    var pass = root.AddComponent<KitchenPass>();
                    var tickets = KitLabel(root, 2.0f, 26);
                    tickets.alignment = TextAnchor.LowerCenter;
                    SetRef(pass, "tickets", tickets);
                    SetRef(pass, "plateSpot", plateSpot);
                    SetRef(pass, "standSpot", stand);
                    break;
                }
            }
        }

        /// <summary>The menu board: prices (−/+) and "order a box" for each dish. Hangs on a wall like the other boards.</summary>
        private static void BuildMenuBoardOn(WallFrame f, Transform board, Palette m)
        {
            var chalk = new Color(0.95f, 0.95f, 0.9f);
            FramePanel(f, board, "Chalkboard", 0f, 1.6f, 1.5f, 1.25f, m.Dark, 0.01f);
            BoardArt(board, "Prop_MenuBoard", "Chalkboard");
            FrameText(f, board, "Title", 0f, 2.12f, new Vector2(600f, 60f), 40, "MENU", chalk, bold: true);
            var labels = new Text[Dishes.All.Length];
            for (int i = 0; i < Dishes.All.Length; i++)
            {
                var d = Dishes.All[i];
                float v = 1.9f - i * 0.25f;
                labels[i] = FrameText(f, board, $"Label_{d}", -0.22f, v, new Vector2(380f, 90f), 28, "", chalk, align: TextAnchor.MiddleLeft);
                foreach (var (du, delta, symbol) in new[] { (0.24f, -50, "-"), (0.36f, 50, "+") })
                {
                    var button = FrameButton(f, board, $"{(delta < 0 ? "Minus" : "Plus")}_{d}", du, v, 0.09f, 0.09f, m.Ceiling);
                    var so = new SerializedObject(button.AddComponent<KitchenButton>());
                    so.FindProperty("dish").intValue = (int)d;
                    so.FindProperty("priceDelta").intValue = delta;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    FrameText(f, board, "Symbol", du, v, new Vector2(40f, 40f), 36, symbol, Color.black, offset: 0.05f);
                }
                var order = FrameButton(f, board, $"Order_{d}", 0.58f, v, 0.26f, 0.12f, m.Hazard);
                var os = new SerializedObject(order.AddComponent<KitchenButton>());
                os.FindProperty("dish").intValue = (int)d;
                os.FindProperty("priceDelta").intValue = 0;
                os.ApplyModifiedPropertiesWithoutUndo();
                FrameText(f, board, "OrderText", 0.58f, v, new Vector2(120f, 40f), 22, "ORDER", Color.black, bold: true, offset: 0.05f);
            }
            SetRefs(board.gameObject.AddComponent<KitchenBoard>(), "labels", labels.Cast<Object>().ToArray());
        }
    }
}
