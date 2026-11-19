using System.Collections.Generic;
using System.Linq;
using BarOwner.Building;
using BarOwner.UI;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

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

        private static GameObject[] BuildFurniturePrefabs(Palette m)
        {
            EnsureFolder(FurnitureDir);
            var result = new GameObject[FurnitureCatalog.All.Length];
            foreach (var type in FurnitureCatalog.All)
            {
                var root = new GameObject(type.ToString());
                var box = root.AddComponent<BoxCollider>();
                var seats = new List<Transform>();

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
                        Fit("tableRound", new Vector3(0.95f, 0.75f, 0.95f), 0f, m.Wood);
                        box.center = new Vector3(0f, 0.375f, 0f); box.size = new Vector3(0.95f, 0.75f, 0.95f);
                        break;
                    case FurnitureType.HighTable:
                        Fit("tableRound", new Vector3(0.8f, 1.05f, 0.8f), 0f, m.Wood);
                        box.center = new Vector3(0f, 0.525f, 0f); box.size = new Vector3(0.8f, 1.05f, 0.8f);
                        break;
                    case FurnitureType.CoffeeTable:
                        Fit("tableCoffee", new Vector3(1.0f, 0.4f, 0.55f), 0f, m.WoodDark);
                        box.center = new Vector3(0f, 0.2f, 0f); box.size = new Vector3(1.0f, 0.4f, 0.55f);
                        break;
                    case FurnitureType.Chair:
                        Fit("chairCushion", new Vector3(0.45f, 0.9f, 0.45f), 180f, m.WoodDark);
                        box.center = new Vector3(0f, 0.45f, 0f); box.size = new Vector3(0.45f, 0.9f, 0.45f);
                        Seat(Vector3.zero);
                        break;
                    case FurnitureType.Stool:
                        Fit("stoolBar", new Vector3(0.4f, 0.75f, 0.4f), 0f, m.WoodDark);
                        box.center = new Vector3(0f, 0.375f, 0f); box.size = new Vector3(0.4f, 0.75f, 0.4f);
                        Seat(Vector3.zero);
                        break;
                    case FurnitureType.Sofa:
                        Fit("loungeSofa", new Vector3(1.8f, 0.8f, 0.85f), 180f, m.Customer);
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
                        box.center = new Vector3(0f, 1.575f, 0f); box.size = new Vector3(1f, 3.15f, 0.12f);
                        box.isTrigger = true;
                        break;
                    }
                    default: // Bench
                        Fit("bench", new Vector3(1.4f, 0.45f, 0.4f), 0f, m.Wood);
                        box.center = new Vector3(0f, 0.225f, 0f); box.size = new Vector3(1.4f, 0.45f, 0.4f);
                        Seat(new Vector3(-0.35f, 0f, 0f));
                        Seat(new Vector3(0.35f, 0f, 0f));
                        break;
                }

                root.AddComponent<NetworkObject>();
                var nt = root.AddComponent<NetworkTransform>();
                nt.AuthorityMode = NetworkTransform.AuthorityModes.Server;
                nt.SyncScaleX = nt.SyncScaleY = nt.SyncScaleZ = false;
                nt.SyncRotAngleX = nt.SyncRotAngleZ = false;
                var placeable = root.AddComponent<Placeable>();
                var so = new SerializedObject(placeable);
                so.FindProperty("furnitureType").intValue = (int)type;
                so.FindProperty("blocksNav").boolValue = type != FurnitureType.Doorway;
                so.ApplyModifiedPropertiesWithoutUndo();
                SetRefs(placeable, "seats", seats.Cast<Object>().ToArray());

                result[(int)type] = PrefabUtility.SaveAsPrefabAsset(root, $"{FurnitureDir}/{type}.prefab");
                Object.DestroyImmediate(root);
            }
            _furniturePrefabs = result;
            return result;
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
        private static void BuildBuildSystem(Palette m, IEnumerable<BuildManager.FurnitureSave> defaultLayout)
        {
            var go = new GameObject("BuildManager");
            go.AddComponent<NetworkObject>();
            var manager = go.AddComponent<BuildManager>();
            SetRefs(manager, "furniturePrefabs", _furniturePrefabs.Select(p => (Object)p.GetComponent<NetworkObject>()).ToArray());
            var so = new SerializedObject(manager);
            var list = so.FindProperty("defaultLayout");
            var layout = defaultLayout.ToArray();
            list.arraySize = layout.Length;
            for (int i = 0; i < layout.Length; i++)
            {
                var e = list.GetArrayElementAtIndex(i);
                e.FindPropertyRelative("type").intValue = layout[i].type;
                e.FindPropertyRelative("position").vector3Value = layout[i].position;
                e.FindPropertyRelative("yaw").floatValue = layout[i].yaw;
            }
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
            painter.AddComponent<RoomPainter>();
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

            MakeText("Title", new Vector2(-800f, 80f), new Vector2(280f, 44f), 30, TextAnchor.MiddleLeft).text = "<b>BUILD MODE</b>";
            var furnitureTab = MakeButton("Furniture", panel.transform, new Vector2(-580f, 80f), new Vector2(140f, 40f), 22);
            var wallsTab = MakeButton("Walls", panel.transform, new Vector2(-430f, 80f), new Vector2(140f, 40f), 22);
            var decorTab = MakeButton("Decor", panel.transform, new Vector2(-280f, 80f), new Vector2(140f, 40f), 22);
            var roomsTab = MakeButton("Rooms", panel.transform, new Vector2(-130f, 80f), new Vector2(140f, 40f), 22);
            var close = MakeButton("Done  [B]", panel.transform, new Vector2(840f, 80f), new Vector2(180f, 40f), 22);
            close.GetComponent<Image>().color = new Color(0.55f, 0.85f, 0.5f);
            MakeText("Help", new Vector2(360f, 80f), new Vector2(740f, 40f), 16, TextAnchor.MiddleRight).text =
                "LMB place / pick up · drag walls & rooms · RMB cancel · Q/R rotate · Alt free · X sell · WASD/Scroll · Z/C or MMB turn view";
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
            SetRef(mode, "roomsTab", roomsTab);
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
