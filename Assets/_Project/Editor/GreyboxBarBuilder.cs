using System.IO;
using System.Linq;
using BarOwner.Bar;
using BarOwner.Customers;
using BarOwner.Day;
using BarOwner.Decor;
using BarOwner.Events;
using BarOwner.Economy;
using BarOwner.Games;
using BarOwner.Interaction;
using BarOwner.Networking;
using BarOwner.Player;
using BarOwner.Saving;
using BarOwner.Staff;
using BarOwner.UI;
using Unity.Netcode;
using Unity.Netcode.Components;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.EditorTools
{
    /// <summary>
    /// Menu: BarOwner > Build Pub Scene.
    /// Generates every networked prefab (player, glass, customer, keg, staff, decor) and the corner-pub
    /// level (see PubLayout.cs). Safe to re-run: it overwrites the generated scene, prefabs and materials.
    /// </summary>
    public static partial class GreyboxBarBuilder
    {
        private const string Root = "Assets/_Project";
        private const string PrefabDir = Root + "/Prefabs";
        private const string SceneDir = Root + "/Scenes";
        private const string MaterialDir = Root + "/Materials/Greybox";
        private const string SettingsDir = Root + "/Settings";
        private const string ScenePath = SceneDir + "/Pub_Corner.unity";
        private const string PlayerPrefabPath = PrefabDir + "/Player.prefab";
        private const string GlassPrefabPath = PrefabDir + "/PintGlass.prefab";
        private const string CustomerPrefabPath = PrefabDir + "/Customer.prefab";
        private const string KegPrefabPath = PrefabDir + "/Keg.prefab";
        private const string StaffPrefabPath = PrefabDir + "/StaffWorker.prefab";

        [MenuItem("BarOwner/Build Pub Scene", priority = 0)]
        public static void Build()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (File.Exists(ScenePath) && !EditorUtility.DisplayDialog("Rebuild the pub?",
                    $"This overwrites {ScenePath}, the generated prefabs and materials. Manual edits to them will be lost.",
                    "Rebuild", "Cancel"))
                return;

            EnsureLayers();
            EnsureFolder(PrefabDir);
            EnsureFolder(SceneDir);
            EnsureFolder(MaterialDir);
            EnsureFolder(SettingsDir);

            var mats = new Palette();
            PrepareCharacterArt();
            PrepareArtMaterials(mats);
            GameObject playerPrefab = BuildPlayerPrefab(mats);
            GameObject glassPrefab = BuildGlassPrefab(mats);
            _bottlePrefab = BuildBottlePrefab(mats);
            _cratePrefab = BuildCratePrefab(mats);
            _spiritBoxPrefab = BuildSpiritBoxPrefab(mats);
            GameObject customerPrefab = BuildCustomerPrefab(mats);
            GameObject kegPrefab = BuildKegPrefab(mats);
            GameObject staffPrefab = BuildStaffPrefab(mats);
            GameObject foodPrefab = BuildFoodPrefab(mats);
            GameObject[] decorPrefabs = BuildDecorPrefabs(mats);
            GameObject[] furniturePrefabs = BuildFurniturePrefabs(mats, glassPrefab);
            _spillPrefab = BuildSpillPrefab(mats);
            _performerPrefab = BuildPerformerPrefab(mats);
            NetworkPrefabsList prefabList = GetOrCreatePrefabList();
            foreach (var prefab in new[] { playerPrefab, glassPrefab, _bottlePrefab, _cratePrefab, _spiritBoxPrefab, customerPrefab, kegPrefab, staffPrefab, _spillPrefab, foodPrefab, _performerPrefab }.Concat(decorPrefabs).Concat(furniturePrefabs))
            {
                if (prefab == null || prefabList.Contains(prefab)) continue;
                prefabList.Add(new NetworkPrefab { Prefab = prefab });
                EditorUtility.SetDirty(prefabList);
            }

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            GameObject lobbyCamera = BuildPub(mats, glassPrefab, kegPrefab, customerPrefab, staffPrefab, decorPrefabs);
            BuildKitchenManager();
            BuildMinigameCamera();
            BuildNetworkManager(playerPrefab, prefabList);
            BuildHud(lobbyCamera);

            EditorSceneManager.SaveScene(scene, ScenePath);

            // In-scene NetworkObjects get their GlobalObjectIdHash from the *saved* scene, so reopen
            // and re-save once to make sure every hash is generated and stored.
            scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            foreach (var no in Object.FindObjectsByType<NetworkObject>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                EditorUtility.SetDirty(no);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);

            AddSceneToBuildSettings(ScenePath);
            AssetDatabase.SaveAssets();
            ThumbnailBuilder.BuildAll(); // build-mode pictures of every placeable

            Debug.Log("[BarOwner] Pub built. Press Play and use the main menu.");
        }

        // ------------------------------------------------------------------ spills

        private static GameObject _spillPrefab;

        /// <summary>A beer puddle on the floor: hold [E] to mop it up.</summary>
        private static GameObject BuildSpillPrefab(Palette m)
        {
            var root = new GameObject("Spill");
            root.AddComponent<NetworkObject>();
            var puddle = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            puddle.name = "Puddle";
            Object.DestroyImmediate(puddle.GetComponent<Collider>());
            puddle.transform.SetParent(root.transform, false);
            puddle.transform.localPosition = new Vector3(0f, 0.004f, 0f);
            puddle.transform.localScale = new Vector3(0.8f, 0.003f, 0.6f);
            puddle.GetComponent<Renderer>().sharedMaterial = m.Spilt;
            var blob = Object.Instantiate(puddle, root.transform);
            blob.name = "Splash";
            blob.transform.localPosition = new Vector3(0.3f, 0.004f, 0.2f);
            blob.transform.localScale = new Vector3(0.3f, 0.003f, 0.25f);
            // Thin and low enough to walk over; there so you can look at it and hold [E].
            var box = root.AddComponent<BoxCollider>();
            box.center = new Vector3(0.05f, 0.01f, 0f);
            box.size = new Vector3(0.85f, 0.02f, 0.65f);
            root.AddComponent<Spill>();
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, $"{PrefabDir}/Spill.prefab");
            Object.DestroyImmediate(root);
            return prefab;
        }

        // ------------------------------------------------------------------ player

        private static GameObject BuildPlayerPrefab(Palette mats)
        {
            var root = new GameObject("Player");

            var controller = root.AddComponent<CharacterController>();
            controller.height = 1.8f;
            controller.radius = 0.35f;
            controller.center = new Vector3(0f, 0.9f, 0f);
            controller.stepOffset = 0.35f;
            controller.skinWidth = 0.04f;

            root.AddComponent<NetworkObject>();
            ConfigureNetworkTransform(root.AddComponent<NetworkTransform>(), syncPitchRoll: false);

            var input = root.AddComponent<PlayerInputReader>();
            input.enabled = false; // PlayerMotor enables it for the owner only
            var motor = root.AddComponent<PlayerMotor>();
            var interactor = root.AddComponent<PlayerInteractor>();

            // Body (hidden from your own camera, visible to everyone else).
            var body = Primitive(PrimitiveType.Capsule, "Body", root.transform, new Vector3(0f, 0.9f, 0f),
                new Vector3(0.7f, 0.9f, 0.7f), mats.Player, keepCollider: false);

            var pivot = new GameObject("CameraPivot").transform;
            pivot.SetParent(root.transform, false);
            pivot.localPosition = new Vector3(0f, 1.6f, 0f);

            var visor = Primitive(PrimitiveType.Cube, "Visor", pivot, new Vector3(0f, 0f, 0.3f),
                new Vector3(0.45f, 0.12f, 0.12f), mats.Dark, keepCollider: false);

            var camGo = new GameObject("PlayerCamera");
            camGo.tag = "MainCamera";
            camGo.transform.SetParent(pivot, false);
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 70f;
            cam.nearClipPlane = 0.05f;
            camGo.AddComponent<AudioListener>();
            camGo.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>().renderPostProcessing = true;

            var holdPoint = new GameObject("HoldPoint").transform;
            holdPoint.SetParent(camGo.transform, false);
            holdPoint.localPosition = new Vector3(0f, 0f, 1.2f);

            SetRef(motor, "cameraPivot", pivot);
            SetRefs(motor, "ownerHiddenRenderers", body.GetComponent<Renderer>(), visor.GetComponent<Renderer>());
            SetRef(interactor, "cameraTransform", camGo.transform);
            SetRef(interactor, "holdPoint", holdPoint);

            BuildPlayerLook(root, pivot, body, visor, mats);

            SetLayerRecursive(root, GameLayers.PlayerIndex);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        // ------------------------------------------------------------------ room

        // ------------------------------------------------------------------ M2: pint glass, taps, rack, till, customer

        private const string BottlePrefabPath = PrefabDir + "/BeerBottle.prefab";
        private static GameObject _bottlePrefab;

        /// <summary>A bottle out of the bar fridge (Prop_Bottle art, origin at its centre; a block if the art's missing).</summary>
        private static GameObject BuildBottlePrefab(Palette m)
        {
            var root = new GameObject("BeerBottle");
            Renderer label = null;
            var art = ArtProp(root.transform, "Prop_Bottle", Vector3.zero);
            if (art != null)
            {
                foreach (var r in art.GetComponentsInChildren<Renderer>())
                    foreach (var mat in r.sharedMaterials)
                        if (label == null && mat != null && mat.name.Contains("Label")) label = r;
            }
            else
            {
                var body = Primitive(PrimitiveType.Cylinder, "Bottle", root.transform, Vector3.zero, new Vector3(0.06f, 0.11f, 0.06f), m.Brass, false);
                Primitive(PrimitiveType.Cylinder, "Neck", root.transform, new Vector3(0f, 0.14f, 0f), new Vector3(0.025f, 0.03f, 0.025f), m.Brass, false);
                label = body.GetComponent<Renderer>();
            }
            var capsule = root.AddComponent<CapsuleCollider>();
            capsule.direction = 1;
            capsule.radius = 0.032f;
            capsule.height = 0.22f;
            AddNetworkPhysics(root, 0.45f, "Bottle");
            var bottle = root.AddComponent<BeerBottle>();
            if (label != null) SetRef(bottle, "labelRenderer", label);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, BottlePrefabPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private const string CratePrefabPath = PrefabDir + "/BottleCrate.prefab";
        private static GameObject _cratePrefab;

        /// <summary>A crate of 24 bottles (Prop_BottleCrate, origin on the floor; a block if the art's missing).</summary>
        private static GameObject BuildCratePrefab(Palette m)
        {
            var root = new GameObject("BottleCrate");
            if (ArtProp(root.transform, "Prop_BottleCrate", Vector3.zero) == null)
                Primitive(PrimitiveType.Cube, "Crate", root.transform, new Vector3(0f, 0.135f, 0f), new Vector3(0.4f, 0.27f, 0.3f), m.Wood, false);
            var box = root.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 0.135f, 0f);
            box.size = new Vector3(0.4f, 0.27f, 0.3f);
            AddNetworkPhysics(root, 9f, "Crate of bottles");
            root.AddComponent<BottleCrate>();
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, CratePrefabPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private const string SpiritBoxPrefabPath = PrefabDir + "/SpiritBox.prefab";
        private static GameObject _spiritBoxPrefab;

        /// <summary>A delivered box with one bottle of a spirit (Prop_SpiritBox, origin on the floor).</summary>
        private static GameObject BuildSpiritBoxPrefab(Palette m)
        {
            var root = new GameObject("SpiritBox");
            if (ArtProp(root.transform, "Prop_SpiritBox", Vector3.zero) == null)
                Primitive(PrimitiveType.Cube, "Box", root.transform, new Vector3(0f, 0.16f, 0f), new Vector3(0.12f, 0.32f, 0.12f), m.Wood, false);
            var box = root.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 0.16f, 0f);
            box.size = new Vector3(0.12f, 0.32f, 0.12f);
            AddNetworkPhysics(root, 1.6f, "Box of spirits");
            root.AddComponent<BottleCrate>();
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, SpiritBoxPrefabPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static GameObject BuildGlassPrefab(Palette m)
        {
            var root = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            root.name = "PintGlass";
            root.transform.localScale = new Vector3(0.085f, 0.075f, 0.085f);
            root.GetComponent<Renderer>().sharedMaterial = m.Glass;
            Object.DestroyImmediate(root.GetComponent<Collider>());
            var mc = root.AddComponent<MeshCollider>();
            mc.sharedMesh = root.GetComponent<MeshFilter>().sharedMesh;
            mc.convex = true;

            var liquid = Primitive(PrimitiveType.Cylinder, "Liquid", root.transform, new Vector3(0f, -0.5f, 0f),
                new Vector3(0.86f, 0.5f, 0.86f), m.Liquid, keepCollider: false);
            var head = Primitive(PrimitiveType.Cylinder, "Head", root.transform, new Vector3(0f, 0.5f, 0f),
                new Vector3(0.87f, 0.05f, 0.87f), m.Foam, keepCollider: false);
            foreach (var r in new[] { liquid.GetComponent<Renderer>(), head.GetComponent<Renderer>() })
                r.shadowCastingMode = ShadowCastingMode.Off;
            liquid.SetActive(false);
            head.SetActive(false);

            AddNetworkPhysics(root, 0.35f, "Pint Glass");
            var glass = root.AddComponent<PintGlass>();
            SetRef(glass, "liquid", liquid.transform);
            SetRef(glass, "head", head.transform);
            SetRef(glass, "glassRenderer", ArtGlassLook(root, m.Glass));
            var highball = ArtHighballLook(root, m.Glass);
            if (highball != null) SetRef(glass, "highball", highball);

            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, GlassPrefabPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        // ------------------------------------------------------------------ M7: decor + theme nights

        private static GameObject[] BuildDecorPrefabs(Palette m)
        {
            EnsureFolder(PrefabDir + "/Decor");
            var result = new GameObject[DecorCatalog.All.Max(d => (int)d) + 1]; // (indexed by type number, like furniture)
            foreach (var type in DecorCatalog.All)
            {
                var root = new GameObject(type.ToString());
                var box = root.AddComponent<BoxCollider>();
                float mass;
                switch (type)
                {
                    case DecorType.Plant:
                        box.center = new Vector3(0f, 0.5f, 0f); box.size = new Vector3(0.5f, 1f, 0.5f); mass = 8f;
                        if (!KenneyVisual(root, "pottedPlant", new Vector3(0.5f, 1f, 0.5f)))
                        {
                            Primitive(PrimitiveType.Cylinder, "Pot", root.transform, new Vector3(0f, 0.2f, 0f), new Vector3(0.4f, 0.2f, 0.4f), m.Crate, false);
                            Primitive(PrimitiveType.Sphere, "Leaves", root.transform, new Vector3(0f, 0.72f, 0f), new Vector3(0.65f, 0.6f, 0.65f), m.Leaves, false);
                        }
                        break;
                    case DecorType.FloorLamp:
                        box.center = new Vector3(0f, 0.85f, 0f); box.size = new Vector3(0.35f, 1.7f, 0.35f); mass = 5f;
                        if (!KenneyVisual(root, "lampRoundFloor", new Vector3(0.4f, 1.7f, 0.4f)))
                        {
                            Primitive(PrimitiveType.Cylinder, "Base", root.transform, new Vector3(0f, 0.03f, 0f), new Vector3(0.35f, 0.03f, 0.35f), m.Dark, false);
                            Primitive(PrimitiveType.Cylinder, "Pole", root.transform, new Vector3(0f, 0.8f, 0f), new Vector3(0.04f, 0.78f, 0.04f), m.Metal, false);
                            Primitive(PrimitiveType.Cylinder, "Shade", root.transform, new Vector3(0f, 1.58f, 0f), new Vector3(0.42f, 0.13f, 0.42f), m.Foam, false);
                        }
                        var lamp = PointLight(root.transform, "Bulb", new Vector3(0f, 1.45f, 0f), 1.2f, false);
                        lamp.range = 3.5f;
                        break;
                    case DecorType.Rug:
                        box.center = new Vector3(0f, 0.015f, 0f); box.size = new Vector3(1.8f, 0.03f, 1.2f); mass = 4f;
                        if (!KenneyVisual(root, "rugRectangle", new Vector3(1.8f, 0.03f, 1.2f)))
                        {
                            Primitive(PrimitiveType.Cube, "Rug", root.transform, new Vector3(0f, 0.015f, 0f), new Vector3(1.8f, 0.03f, 1.2f), m.Customer, false);
                            Primitive(PrimitiveType.Cube, "Border", root.transform, new Vector3(0f, 0.016f, 0f), new Vector3(1.5f, 0.03f, 0.9f), m.Hazard, false);
                        }
                        break;
                    case DecorType.Jukebox:
                        box.center = new Vector3(0f, 0.7f, 0f); box.size = new Vector3(0.7f, 1.4f, 0.5f); mass = 40f;
                        Primitive(PrimitiveType.Cube, "Cabinet", root.transform, new Vector3(0f, 0.6f, 0f), new Vector3(0.7f, 1.2f, 0.5f), m.WoodDark, false);
                        Primitive(PrimitiveType.Cylinder, "Top", root.transform, new Vector3(0f, 1.2f, 0f), new Vector3(0.7f, 0.25f, 0.5f), m.Customer, false)
                            .transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                        Primitive(PrimitiveType.Cube, "Panel", root.transform, new Vector3(0f, 0.75f, -0.255f), new Vector3(0.5f, 0.5f, 0.02f), m.Hazard, false);
                        break;
                    case DecorType.Television:
                        box.center = new Vector3(0f, 0.65f, 0f); box.size = new Vector3(1.1f, 1.3f, 0.45f); mass = 20f;
                        if (!KenneyVisual(root, "cabinetTelevision", new Vector3(0.9f, 0.6f, 0.42f)))
                            Primitive(PrimitiveType.Cube, "Stand", root.transform, new Vector3(0f, 0.35f, 0f), new Vector3(0.7f, 0.7f, 0.42f), m.WoodDark, false);
                        if (!KenneyVisual(root, "televisionModern", new Vector3(1.1f, 0.68f, 0.12f), 0.62f))
                            Primitive(PrimitiveType.Cube, "Screen", root.transform, new Vector3(0f, 1.0f, 0f), new Vector3(1.1f, 0.62f, 0.06f), m.Dark, false);
                        Primitive(PrimitiveType.Cube, "Picture", root.transform, new Vector3(0f, 0.97f, -0.07f), new Vector3(0.95f, 0.5f, 0.01f), m.Pitch, false);
                        break;
                    case DecorType.MicStand:
                        box.center = new Vector3(0f, 0.8f, 0f); box.size = new Vector3(0.3f, 1.6f, 0.3f); mass = 4f;
                        Primitive(PrimitiveType.Cylinder, "Base", root.transform, new Vector3(0f, 0.02f, 0f), new Vector3(0.3f, 0.02f, 0.3f), m.Dark, false);
                        Primitive(PrimitiveType.Cylinder, "Pole", root.transform, new Vector3(0f, 0.78f, 0f), new Vector3(0.03f, 0.75f, 0.03f), m.Metal, false);
                        Primitive(PrimitiveType.Sphere, "Mic", root.transform, new Vector3(0f, 1.55f, -0.05f), new Vector3(0.09f, 0.09f, 0.09f), m.Dark, false);
                        break;
                    case DecorType.FruitMachine:
                        box.center = new Vector3(0f, 0.9f, 0f); box.size = new Vector3(0.75f, 1.8f, 0.6f); mass = 90f;
                        Primitive(PrimitiveType.Cube, "Cabinet", root.transform, new Vector3(0f, 0.9f, 0f), new Vector3(0.75f, 1.8f, 0.6f), m.Customer, false);
                        Primitive(PrimitiveType.Cube, "Glass", root.transform, new Vector3(0f, 1.2f, -0.305f), new Vector3(0.6f, 0.36f, 0.01f), m.Dark, false);
                        Primitive(PrimitiveType.Cube, "Topper", root.transform, new Vector3(0f, 1.72f, -0.305f), new Vector3(0.65f, 0.12f, 0.01f), m.Hazard, false);
                        Primitive(PrimitiveType.Cube, "Tray", root.transform, new Vector3(0f, 0.35f, -0.32f), new Vector3(0.45f, 0.08f, 0.06f), m.Metal, false);
                        break;
                    default: // Amplifier
                        box.center = new Vector3(0f, 0.3f, 0f); box.size = new Vector3(0.7f, 0.6f, 0.4f); mass = 25f;
                        if (!KenneyVisual(root, "speaker", new Vector3(0.7f, 0.6f, 0.4f)))
                        {
                            Primitive(PrimitiveType.Cube, "Body", root.transform, new Vector3(0f, 0.3f, 0f), new Vector3(0.7f, 0.6f, 0.4f), m.Dark, false);
                            Primitive(PrimitiveType.Cube, "Grille", root.transform, new Vector3(0f, 0.27f, -0.205f), new Vector3(0.6f, 0.45f, 0.01f), m.Metal, false);
                        }
                        break;
                }

                // Art pass 2: the modelled piece over the greybox / Kenney one.
                string artName = type switch
                {
                    DecorType.Plant => "Prop_Plant", DecorType.FloorLamp => "Prop_FloorLamp", DecorType.Rug => "Prop_Rug",
                    DecorType.Jukebox => "Prop_Jukebox", DecorType.Television => "Prop_Television", DecorType.MicStand => "Prop_MicStand",
                    DecorType.FruitMachine => "Prop_FruitMachine", _ => "Prop_Amplifier",
                };
                if (ArtSkin(root, artName) != null && type == DecorType.Television)
                {
                    // The match goes on the modelled screen (its face is at z -0.031).
                    var picture = root.transform.Find("Picture");
                    if (picture != null)
                    {
                        picture.GetComponent<Renderer>().enabled = true;
                        picture.localPosition = new Vector3(0f, 1.0f, -0.035f);
                        picture.localScale = new Vector3(0.94f, 0.52f, 0.004f);
                    }
                }

                AddNetworkPhysics(root, mass, DecorCatalog.Name(type));
                if (type == DecorType.FruitMachine) BuildFruitMachineFace(root);
                // Tonight's stage kit: E runs the quiz / karaoke / band / match when it's the night for it.
                if (type is DecorType.MicStand or DecorType.Amplifier or DecorType.Television) root.AddComponent<ShowStage>();
                MakeDecorPlaceable(root);
                var item = root.AddComponent<DecorItem>();
                var so = new SerializedObject(item);
                so.FindProperty("type").intValue = (int)type;
                so.ApplyModifiedPropertiesWithoutUndo();

                result[(int)type] = PrefabUtility.SaveAsPrefabAsset(root, $"{PrefabDir}/Decor/{type}.prefab");
                Object.DestroyImmediate(root);
            }
            return result;
        }

        /// <summary>The reels and display on the fruit machine's front (front = -Z, like the Kenney models).</summary>
        private static void BuildFruitMachineFace(GameObject root)
        {
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            // (Behind the modelled machine's glass, in front of its dark backing; in front of the greybox glass.)
            float z = HasArt("Prop_FruitMachine") ? -0.25f : -0.315f;
            var canvas = WorldCanvas("Screen", root.transform, new Vector3(0f, 1.2f, z), new Vector2(600f, 360f), 0.001f);
            Object.DestroyImmediate(canvas.GetComponent<Billboard>());
            var reels = new Text[3];
            for (int i = 0; i < 3; i++)
            {
                var t = UiElement<Text>($"Reel_{i}", canvas, new Vector2(0.5f, 0.5f), new Vector2(-190f + i * 190f, 30f), new Vector2(180f, 160f));
                t.font = font;
                t.fontSize = 46;
                t.fontStyle = FontStyle.Bold;
                t.alignment = TextAnchor.MiddleCenter;
                t.resizeTextForBestFit = true;
                t.resizeTextMinSize = 20;
                t.resizeTextMaxSize = 52;
                t.gameObject.AddComponent<Outline>().effectColor = Color.black;
                reels[i] = t;
            }
            var display = UiElement<Text>("Display", canvas, new Vector2(0.5f, 0.5f), new Vector2(0f, -130f), new Vector2(580f, 70f));
            display.font = font;
            display.fontSize = 44;
            display.fontStyle = FontStyle.Bold;
            display.alignment = TextAnchor.MiddleCenter;
            display.color = new Color(1f, 0.85f, 0.3f);
            display.text = Loc.Key("£1 A GO");

            var machine = root.AddComponent<FruitMachine>();
            SetRefs(machine, "reels", reels);
            SetRef(machine, "display", display);
        }

        // ------------------------------------------------------------------ M6: staff + rota

        private static GameObject BuildStaffPrefab(Palette m)
        {
            var root = new GameObject("StaffWorker");
            var capsule = root.AddComponent<CapsuleCollider>();
            capsule.center = new Vector3(0f, 0.85f, 0f);
            capsule.radius = 0.28f;
            capsule.height = 1.7f;
            root.AddComponent<Rigidbody>().isKinematic = true;

            var agent = root.AddComponent<NavMeshAgent>();
            agent.radius = 0.25f;
            agent.height = 1.8f;
            agent.speed = 2f;
            agent.angularSpeed = 480f;
            agent.acceleration = 10f;
            agent.stoppingDistance = 0.05f;
            agent.enabled = false;
            // NPCs walk through each other rather than jamming up (behind the bar especially).
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;

            root.AddComponent<NetworkObject>();
            var nt = root.AddComponent<NetworkTransform>();
            ConfigureNetworkTransform(nt, syncPitchRoll: false);
            nt.AuthorityMode = NetworkTransform.AuthorityModes.Server;

            var staffVisual = new GameObject("Visual").transform;
            staffVisual.SetParent(root.transform, false);
            var staffModel = AddNpcModel(staffVisual);
            if (staffModel == null)
            {
                Primitive(PrimitiveType.Capsule, "Body", root.transform, new Vector3(0f, 0.85f, 0f), new Vector3(0.56f, 0.85f, 0.56f), m.Dark, keepCollider: false);
                Primitive(PrimitiveType.Cube, "Apron", root.transform, new Vector3(0f, 0.75f, 0.25f), new Vector3(0.42f, 0.7f, 0.06f), m.Ceiling, keepCollider: false);
                Primitive(PrimitiveType.Sphere, "Head", root.transform, new Vector3(0f, 1.78f, 0f), new Vector3(0.32f, 0.32f, 0.32f), m.Skin, keepCollider: false);
                Primitive(PrimitiveType.Cube, "Eyes", root.transform, new Vector3(0f, 1.82f, 0.15f), new Vector3(0.18f, 0.04f, 0.04f), m.Dark, keepCollider: false);
            }
            var glass = Primitive(PrimitiveType.Cylinder, "CarriedGlass", root.transform, new Vector3(0.32f, 1.05f, 0.2f),
                new Vector3(0.085f, 0.075f, 0.085f), m.Glass, keepCollider: false);
            var liquid = Primitive(PrimitiveType.Cylinder, "Liquid", glass.transform, new Vector3(0f, -0.5f, 0f),
                new Vector3(0.86f, 0.5f, 0.86f), m.Liquid, keepCollider: false);
            liquid.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            liquid.SetActive(false);
            if (staffModel != null) ArtGlassLook(glass, m.Glass);
            glass.SetActive(false);

            // A tray held out in front, for carrying several glasses (up to 6 shown).
            var tray = Primitive(PrimitiveType.Cylinder, "CarriedTray", root.transform, new Vector3(0f, 1.0f, 0.42f),
                new Vector3(0.42f, 0.01f, 0.42f), m.Metal, keepCollider: false);
            var trayGlasses = new GameObject[6];
            for (int i = 0; i < trayGlasses.Length; i++)
            {
                float angle = i * Mathf.PI * 2f / 5f;
                Vector3 local = i == 5 ? Vector3.zero : new Vector3(Mathf.Cos(angle) * 0.12f, 0f, Mathf.Sin(angle) * 0.12f);
                var g = Primitive(PrimitiveType.Cylinder, $"TrayGlass_{i}", root.transform, new Vector3(0f, 1.085f, 0.42f) + local,
                    new Vector3(0.085f, 0.075f, 0.085f), m.Glass, keepCollider: false);
                g.transform.SetParent(tray.transform, true);
                if (staffModel != null) ArtGlassLook(g, m.Glass);
                g.SetActive(false);
                trayGlasses[i] = g;
            }
            tray.SetActive(false);

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var nameCanvas = WorldCanvas("NameTag", root.transform, new Vector3(0f, 2.12f, 0f), new Vector2(400f, 50f), 0.004f);
            var nameTag = UiElement<Text>("Text", nameCanvas, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(400f, 50f));
            nameTag.font = font;
            nameTag.fontSize = 32;
            nameTag.fontStyle = FontStyle.Bold;
            nameTag.alignment = TextAnchor.MiddleCenter;
            nameTag.color = new Color(0.6f, 0.9f, 1f);
            nameTag.gameObject.AddComponent<Outline>().effectColor = Color.black;

            var statusCanvas = WorldCanvas("Status", root.transform, new Vector3(0f, 2.32f, 0f), new Vector2(600f, 50f), 0.0035f);
            var status = UiElement<Text>("Text", statusCanvas, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(600f, 50f));
            status.font = font;
            status.fontSize = 30;
            status.alignment = TextAnchor.MiddleCenter;
            status.color = Color.white;
            status.horizontalOverflow = HorizontalWrapMode.Overflow;
            status.gameObject.AddComponent<Outline>().effectColor = Color.black;

            // A plate (or raw portion) for kitchen work.
            var carriedPlate = new GameObject("CarriedPlate");
            carriedPlate.transform.SetParent(root.transform, false);
            carriedPlate.transform.localPosition = new Vector3(0.3f, 1.05f, 0.25f);
            Primitive(PrimitiveType.Cylinder, "Plate", carriedPlate.transform, Vector3.zero, new Vector3(0.26f, 0.012f, 0.26f), m.Foam, keepCollider: false);
            var plateFood = Primitive(PrimitiveType.Sphere, "Food", carriedPlate.transform, new Vector3(0f, 0.03f, 0f), new Vector3(0.17f, 0.06f, 0.13f), m.Ceiling, keepCollider: false);
            var carriedDish = BuildDishVisual(carriedPlate.transform, carriedPlate.transform.Find("Plate").gameObject, plateFood.GetComponent<Renderer>());
            carriedPlate.SetActive(false);
            // A mop for cleaning (grip at the origin, handle along +Y).
            GameObject heldMop = null;
            {
                var holder = new GameObject("HeldMop");
                holder.transform.SetParent(root.transform, false);
                if (ArtSkin(holder.transform, "Prop_Mop", Vector3.zero, 0f) != null) { heldMop = holder; holder.SetActive(false); }
                else Object.DestroyImmediate(holder);
            }

            // Art pass 3 hand props (grip at the origin, along +Z; NpcModel puts them in the right hand).
            GameObject StaffHeld(string prop)
            {
                var holder = new GameObject(prop.Replace("Prop_", "Held"));
                holder.transform.SetParent(root.transform, false);
                if (ArtSkin(holder.transform, prop, Vector3.zero, 0f) == null) { Object.DestroyImmediate(holder); return null; }
                foreach (var r in holder.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = ShadowCastingMode.Off;
                holder.SetActive(false);
                return holder;
            }
            var heldCigarette = StaffHeld("Prop_Cigarette");
            var heldSpatula = StaffHeld("Prop_Spatula");
            var heldFryBasket = StaffHeld("Prop_FryBasket");
            var staffCashNote = StaffHeld("Prop_CashNote");
            var staffBottle = StaffHeld("Prop_Bottle");
            var staffHighball = StaffHeld("Prop_HighballGlass");
            var polishGlass = StaffHeld("Prop_PintGlass"); // in the left hand while polishing (Staff_PolishGlass)

            var worker = root.AddComponent<StaffWorker>();
            if (staffModel != null) SetRef(worker, "model", staffModel);
            if (heldCigarette != null) SetRef(worker, "heldCigarette", heldCigarette);
            if (heldSpatula != null) SetRef(worker, "heldSpatula", heldSpatula);
            if (heldFryBasket != null) SetRef(worker, "heldFryBasket", heldFryBasket);
            if (staffCashNote != null) SetRef(worker, "heldCashNote", staffCashNote);
            if (staffBottle != null) SetRef(worker, "heldBottle", staffBottle);
            if (staffHighball != null) SetRef(worker, "heldHighball", staffHighball);
            if (polishGlass != null) SetRef(worker, "heldPolishGlass", polishGlass);
            SetRef(worker, "carriedPlate", carriedPlate);
            SetRef(worker, "carriedPlateFood", plateFood.GetComponent<Renderer>());
            if (carriedDish != null) SetRef(worker, "carriedDish", carriedDish);
            if (heldMop != null) SetRef(worker, "heldMop", heldMop);
            SetRef(worker, "nameTag", nameTag);
            SetRef(worker, "statusText", status);
            SetRef(worker, "carriedGlass", glass);
            SetRef(worker, "carriedLiquid", liquid.transform);
            SetRef(worker, "carriedLiquidRenderer", liquid.GetComponent<Renderer>());
            SetRef(worker, "carriedTray", tray);
            SetRefs(worker, "trayGlasses", trayGlasses);

            SetLayerRecursive(root, GameLayers.NpcIndex);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, StaffPrefabPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        // ------------------------------------------------------------------ M4: kegs + cellar

        private static GameObject BuildKegPrefab(Palette m)
        {
            var root = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            root.name = "Keg";
            root.transform.localScale = new Vector3(0.4f, 0.3f, 0.4f);
            root.GetComponent<Renderer>().sharedMaterial = m.Metal;
            Object.DestroyImmediate(root.GetComponent<Collider>());
            var mc = root.AddComponent<MeshCollider>();
            mc.sharedMesh = root.GetComponent<MeshFilter>().sharedMesh;
            mc.convex = true;

            var band = KegBand(root.transform, m);
            // Modelled keg (the coloured drink band stays: it says what's in it).
            if (ArtSkin(root.transform, "Prop_Keg", Vector3.zero, 0f, "__nothing__") != null) root.GetComponent<Renderer>().enabled = false;
            AddNetworkPhysics(root, 30f, "Keg");
            var keg = root.AddComponent<Keg>();
            SetRef(keg, "band", band);

            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, KegPrefabPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static Renderer KegBand(Transform keg, Palette m)
        {
            Primitive(PrimitiveType.Cylinder, "RimTop", keg, new Vector3(0f, 0.92f, 0f), new Vector3(1.04f, 0.06f, 1.04f), m.Dark, keepCollider: false);
            var band = Primitive(PrimitiveType.Cylinder, "Band", keg, new Vector3(0f, 0.35f, 0f), new Vector3(1.03f, 0.14f, 1.03f), m.Liquid, keepCollider: false);
            return band.GetComponent<Renderer>();
        }

        // ------------------------------------------------------------------ M3: customers + day

        private static GameObject BuildCustomerPrefab(Palette m)
        {
            var root = new GameObject("Customer");

            var capsule = root.AddComponent<CapsuleCollider>();
            capsule.center = new Vector3(0f, 0.85f, 0f);
            capsule.radius = 0.3f;
            capsule.height = 1.7f;
            var rb = root.AddComponent<Rigidbody>();
            rb.isKinematic = true; // moved by the NavMeshAgent; still shoves loose glasses about

            var agent = root.AddComponent<NavMeshAgent>();
            agent.radius = 0.3f;
            agent.height = 1.8f;
            agent.speed = 1.5f;
            agent.angularSpeed = 360f;
            agent.acceleration = 8f;
            agent.stoppingDistance = 0.1f;
            agent.enabled = false; // the server enables it
            // NPCs walk through each other rather than jamming up (behind the bar especially).
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;

            root.AddComponent<NetworkObject>();
            var nt = root.AddComponent<NetworkTransform>();
            ConfigureNetworkTransform(nt, syncPitchRoll: false);
            nt.AuthorityMode = NetworkTransform.AuthorityModes.Server;

            // Everything visible hangs off a pivot at the feet so it can sway when they're drunk.
            var visual = new GameObject("Visual").transform;
            visual.SetParent(root.transform, false);
            var npcModel = AddNpcModel(visual); // the rigged character, when the art is in the project
            GameObject body = null, hair = null, pint;
            Renderer pintRenderer;
            if (npcModel == null)
            {
                body = Primitive(PrimitiveType.Capsule, "Body", visual, new Vector3(0f, 0.85f, 0f),
                    new Vector3(0.6f, 0.85f, 0.6f), m.Customer, keepCollider: false);
                Primitive(PrimitiveType.Sphere, "Head", visual, new Vector3(0f, 1.78f, 0f),
                    new Vector3(0.32f, 0.32f, 0.32f), m.Skin, keepCollider: false);
                hair = Primitive(PrimitiveType.Sphere, "Hair", visual, new Vector3(0f, 1.86f, -0.02f),
                    new Vector3(0.34f, 0.2f, 0.34f), m.Dark, keepCollider: false);
                Primitive(PrimitiveType.Cube, "Eyes", visual, new Vector3(0f, 1.82f, 0.15f),
                    new Vector3(0.18f, 0.04f, 0.04f), m.Dark, keepCollider: false);
                pint = Primitive(PrimitiveType.Cylinder, "HeldPint", visual, new Vector3(0.33f, 1.1f, 0.18f),
                    new Vector3(0.085f, 0.075f, 0.085f), m.Liquid, keepCollider: false);
                pintRenderer = pint.GetComponent<Renderer>();
            }
            else
            {
                // A real glass with the drink in it; NpcModel puts it in the right hand at runtime.
                pint = Primitive(PrimitiveType.Cylinder, "HeldPint", visual, new Vector3(0.33f, 1.1f, 0.18f),
                    new Vector3(0.085f, 0.075f, 0.085f), m.Glass, keepCollider: false);
                var drink = Primitive(PrimitiveType.Cylinder, "Liquid", pint.transform, new Vector3(0f, -0.2f, 0f),
                    new Vector3(0.86f, 0.76f, 0.86f), m.Liquid, keepCollider: false);
                drink.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                ArtGlassLook(pint, m.Glass);
                pintRenderer = drink.GetComponent<Renderer>();
            }
            pint.SetActive(false);

            // Their meal on the table while they eat (placed in the world by the customer).
            var meal = new GameObject("Meal");
            meal.transform.SetParent(root.transform, false);
            var mealPlate = Primitive(PrimitiveType.Cylinder, "Plate", meal.transform, Vector3.zero, new Vector3(0.26f, 0.012f, 0.26f), m.Foam, keepCollider: false);
            var mealFood = Primitive(PrimitiveType.Sphere, "Food", meal.transform, new Vector3(0f, 0.03f, 0f), new Vector3(0.17f, 0.06f, 0.13f), m.Ceiling, keepCollider: false);
            var mealDish = BuildDishVisual(meal.transform, mealPlate, mealFood.GetComponent<Renderer>());
            meal.SetActive(false);

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            // Speech bubble.
            var speechCanvas = WorldCanvas("SpeechBubble", root.transform, new Vector3(0f, 2.35f, 0f), new Vector2(560f, 90f), 0.004f);
            var bg = UiElement<Image>("Background", speechCanvas, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(560f, 90f));
            bg.color = new Color(0f, 0f, 0f, 0.6f);
            var text = UiElement<Text>("Text", speechCanvas, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(540f, 80f));
            text.font = font;
            text.fontSize = 34;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = Color.white;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            speechCanvas.gameObject.SetActive(false);

            // Patience bar.
            var patienceCanvas = WorldCanvas("PatienceBar", root.transform, new Vector3(0f, 2.08f, 0f), new Vector2(200f, 18f), 0.004f);
            var barBg = UiElement<Image>("Background", patienceCanvas, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(200f, 18f));
            barBg.color = new Color(0f, 0f, 0f, 0.7f);
            var fill = UiElement<Image>("Fill", patienceCanvas, new Vector2(0f, 0.5f), new Vector2(2f, 0f), new Vector2(196f, 14f));
            fill.rectTransform.pivot = new Vector2(0f, 0.5f);
            fill.color = Color.green;
            patienceCanvas.gameObject.SetActive(false);

            // Gold name tag for regulars.
            var tagCanvas = WorldCanvas("NameTag", root.transform, new Vector3(0f, 2.62f, 0f), new Vector2(400f, 50f), 0.004f);
            var tagText = UiElement<Text>("Text", tagCanvas, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(400f, 50f));
            tagText.font = font;
            tagText.fontSize = 32;
            tagText.fontStyle = FontStyle.Bold;
            tagText.alignment = TextAnchor.MiddleCenter;
            tagText.color = new Color(1f, 0.82f, 0.3f);
            tagText.gameObject.AddComponent<Outline>().effectColor = Color.black;
            tagCanvas.gameObject.SetActive(false);

            var customer = root.AddComponent<Customer>();
            if (npcModel != null) SetRef(customer, "model", npcModel);
            if (body != null) SetRef(customer, "bodyRenderer", body.GetComponent<Renderer>());
            SetRef(customer, "visualRoot", visual);
            if (hair != null) SetRef(customer, "hairRenderer", hair.GetComponent<Renderer>());
            SetRef(customer, "nameTagRoot", tagCanvas.gameObject);
            SetRef(customer, "nameTag", tagText);
            SetRef(customer, "speechRoot", speechCanvas.gameObject);
            SetRef(customer, "speech", text);
            SetRef(customer, "patienceRoot", patienceCanvas.gameObject);
            SetRef(customer, "patienceFill", fill.rectTransform);
            SetRef(customer, "patienceImage", fill);
            SetRef(customer, "heldPint", pint);
            SetRef(customer, "heldPintRenderer", pintRenderer);
            SetRef(customer, "mealVisual", meal);
            // A pool cue in the hand while they play (grip at the origin, up along Y).
            var heldCue = new GameObject("HeldCue");
            heldCue.transform.SetParent(visual, false);
            heldCue.transform.localPosition = new Vector3(0.3f, 1.0f, 0.15f);
            Primitive(PrimitiveType.Cylinder, "Shaft", heldCue.transform, new Vector3(0f, 0.375f, 0f), new Vector3(0.022f, 0.725f, 0.022f), m.Wood, keepCollider: false);
            ArtSkin(heldCue.transform, "Prop_CueHeld", Vector3.zero, 0f);
            heldCue.SetActive(false);
            SetRef(customer, "heldCue", heldCue);
            if (mealDish != null) SetRef(customer, "mealDish", mealDish);
            // Held props from art pass 2 (grip at the origin; NpcModel puts them in the hands at runtime).
            GameObject Held(string prop)
            {
                var holder = new GameObject(prop.Replace("Prop_", "Held"));
                holder.transform.SetParent(visual, false);
                if (ArtSkin(holder.transform, prop, Vector3.zero, 0f) == null) { Object.DestroyImmediate(holder); return null; }
                foreach (var r in holder.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = ShadowCastingMode.Off;
                holder.SetActive(false);
                return holder;
            }
            var heldDart = Held("Prop_DartHeld");
            var heldKnife = Held("Prop_Knife");
            var heldFork = Held("Prop_Fork");
            if (heldDart != null) SetRef(customer, "heldDart", heldDart);
            if (heldKnife != null) SetRef(customer, "heldKnife", heldKnife);
            if (heldFork != null) SetRef(customer, "heldFork", heldFork);
            var heldBottle = Held("Prop_Bottle");
            if (heldBottle != null) SetRef(customer, "heldBottle", heldBottle);
            var heldHighball = Held("Prop_HighballGlass");
            if (heldHighball != null)
            {
                var drinkIn = Primitive(PrimitiveType.Cylinder, "Liquid", heldHighball.transform, new Vector3(0f, -0.01f, 0f), new Vector3(0.058f, 0.05f, 0.058f), m.Liquid, false);
                drinkIn.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                SetRef(customer, "heldHighball", heldHighball);
            }
            var heldCashNote = Held("Prop_CashNote");
            if (heldCashNote != null) SetRef(customer, "heldCashNote", heldCashNote);
            var heldPhone = Held("Prop_Phone");
            if (heldPhone != null) SetRef(customer, "heldPhone", heldPhone);
            var heldCueLeft = Held("Prop_CueHeld");
            if (heldCueLeft != null) SetRef(customer, "heldCueLeft", heldCueLeft);
            SetRef(customer, "mealFood", mealFood.GetComponent<Renderer>());

            SetLayerRecursive(root, GameLayers.NpcIndex);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, CustomerPrefabPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        /// <summary>Make sure the Player and NPC layers exist (Project Settings → Tags and Layers).</summary>
        private static void EnsureLayers()
        {
            var tagManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var layers = tagManager.FindProperty("layers");
            void Ensure(int index, string name)
            {
                var layer = layers.GetArrayElementAtIndex(index);
                if (layer.stringValue == name) return;
                if (!string.IsNullOrEmpty(layer.stringValue))
                    Debug.LogWarning($"[BarOwner] Layer {index} was '{layer.stringValue}', now '{name}'.");
                layer.stringValue = name;
            }
            Ensure(GameLayers.PlayerIndex, GameLayers.PlayerName);
            Ensure(GameLayers.NpcIndex, GameLayers.NpcName);
            Ensure(BuildHiddenLayerIndex, BuildHiddenLayerName);
            Ensure(GameLayers.OwnBodyIndex, GameLayers.OwnBodyName);
            tagManager.ApplyModifiedPropertiesWithoutUndo();
            GameLayers.Apply();
        }

        private static void SetLayerRecursive(GameObject go, int layer)
        {
            if (layer < 0) return;
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
        }

        private static RectTransform WorldCanvas(string name, Transform parent, Vector3 localPos, Vector2 size, float scale)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(Billboard));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.localPosition = localPos;
            rt.sizeDelta = size;
            rt.localScale = Vector3.one * scale;
            go.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            return rt;
        }

        private static void BuildNetworkManager(GameObject playerPrefab, NetworkPrefabsList prefabList)
        {
            var go = new GameObject("NetworkManager");
            var nm = go.AddComponent<NetworkManager>();
            var transport = go.AddComponent<UnityTransport>();
            go.AddComponent<SessionManager>();

            nm.NetworkConfig ??= new NetworkConfig();
            nm.NetworkConfig.NetworkTransport = transport;
            nm.NetworkConfig.PlayerPrefab = playerPrefab;
            nm.NetworkConfig.Prefabs ??= new NetworkPrefabs();
            if (!nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Contains(prefabList))
                nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Add(prefabList);
        }

        private static void BuildHud(GameObject lobbyCamera)
        {
            var canvasGo = new GameObject("HUD", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // The UI art's body font when it's in (Art/UI), else Unity's built-in one.
            var uiArt = BuildUiArt();
            Font font = uiArt != null && uiArt.body != null ? uiArt.body : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            var crosshair = UiElement<Image>("Crosshair", canvasGo.transform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(6f, 6f));

            var prompt = UiElement<Text>("Prompt", canvasGo.transform, new Vector2(0.5f, 0.5f), new Vector2(0f, -70f), new Vector2(1000f, 100f));
            prompt.font = font;
            prompt.fontSize = 26;
            prompt.alignment = TextAnchor.UpperCenter;
            prompt.color = Color.white;
            prompt.gameObject.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.8f);

            var status = UiElement<Text>("NetStatus", canvasGo.transform, new Vector2(0f, 1f), new Vector2(24f, -20f), new Vector2(1100f, 100f));
            status.rectTransform.pivot = new Vector2(0f, 1f);
            status.font = font;
            status.fontSize = 22;
            status.alignment = TextAnchor.UpperLeft;
            status.color = new Color(1f, 0.9f, 0.7f);
            status.gameObject.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.8f);

            var money = UiElement<Text>("Money", canvasGo.transform, new Vector2(1f, 1f), new Vector2(-24f, -20f), new Vector2(400f, 60f));
            money.rectTransform.pivot = new Vector2(1f, 1f);
            money.font = font;
            money.fontSize = 40;
            money.fontStyle = FontStyle.Bold;
            money.alignment = TextAnchor.UpperRight;
            money.color = new Color(0.55f, 1f, 0.55f);
            money.gameObject.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.8f);

            var moneyGain = UiElement<Text>("MoneyGain", canvasGo.transform, new Vector2(1f, 1f), new Vector2(-24f, -72f), new Vector2(400f, 50f));
            moneyGain.rectTransform.pivot = new Vector2(1f, 1f);
            moneyGain.font = font;
            moneyGain.fontSize = 30;
            moneyGain.alignment = TextAnchor.UpperRight;
            moneyGain.color = new Color(1f, 0.9f, 0.4f);
            moneyGain.gameObject.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.8f);

            var clockText = UiElement<Text>("Clock", canvasGo.transform, new Vector2(0.5f, 1f), new Vector2(0f, -22f), new Vector2(1200f, 44f));
            clockText.rectTransform.pivot = new Vector2(0.5f, 1f);
            clockText.font = font;
            clockText.fontSize = 28;
            clockText.alignment = TextAnchor.UpperCenter;
            clockText.color = Color.white;
            clockText.gameObject.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.8f);

            var announcement = UiElement<Text>("Announcement", canvasGo.transform, new Vector2(0.5f, 0.5f), new Vector2(0f, 230f), new Vector2(1600f, 160f));
            announcement.font = font;
            announcement.fontSize = 46;
            announcement.fontStyle = FontStyle.Bold;
            announcement.alignment = TextAnchor.MiddleCenter;
            announcement.color = new Color(1f, 0.92f, 0.6f);
            announcement.gameObject.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.9f);

            var reportPanel = UiElement<Image>("DayReport", canvasGo.transform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(720f, 640f));
            reportPanel.color = new Color(0.05f, 0.04f, 0.03f, 0.88f);
            var reportText = UiElement<Text>("Text", reportPanel.transform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(640f, 580f));
            reportText.font = font;
            reportText.fontSize = 26;
            reportText.alignment = TextAnchor.UpperLeft;
            reportText.color = new Color(1f, 0.95f, 0.85f);
            reportPanel.gameObject.SetActive(false);

            var hud = canvasGo.AddComponent<PlayerHUD>();
            SetRef(hud, "reportPanel", reportPanel.gameObject);
            SetRef(hud, "reportText", reportText);
            SetRef(hud, "clockText", clockText);
            SetRef(hud, "announcementText", announcement);
            SetRef(hud, "promptText", prompt);
            SetRef(hud, "crosshair", crosshair);
            SetRef(hud, "moneyText", money);
            SetRef(hud, "moneyGainText", moneyGain);
            SetRef(hud, "uiArt", uiArt);

            BuildStatusAndAlerts(canvasGo.transform, font);
            BuildMinigameHud(canvasGo.transform, font);
            BuildKaraokeLanes(canvasGo.transform, font);
            BuildTalkPanel(canvasGo.transform, font);
            BuildLaptopScreen(canvasGo.transform, font);
            BuildBuildModeUI(canvasGo.transform, font);
            BuildMenus(canvasGo, lobbyCamera, status, font);

            // Debug cash button under the money (editor / development builds). Built last so it sits on top of
            // the menus and can be clicked whenever the cursor is free (Esc). F9 does the same in-game.
            var debugGo = DefaultControls.CreateButton(UiResources());
            debugGo.name = "DebugMoneyButton";
            var debugRt = (RectTransform)debugGo.transform;
            debugRt.SetParent(canvasGo.transform, false);
            debugRt.anchorMin = debugRt.anchorMax = debugRt.pivot = new Vector2(1f, 1f);
            debugRt.anchoredPosition = new Vector2(-24f, -125f);
            debugRt.sizeDelta = new Vector2(230f, 40f);
            debugGo.GetComponent<Image>().color = new Color(0.55f, 1f, 0.55f, 0.85f);
            var debugText = debugGo.GetComponentInChildren<Text>();
            debugText.text = Loc.Key("+£500 (debug, F9)");
            debugText.font = font;
            debugText.fontSize = 20;
            SetRef(hud, "debugMoneyButton", debugGo.GetComponent<Button>());
            debugGo.SetActive(false);

            var repGo = Object.Instantiate(debugGo, canvasGo.transform);
            repGo.name = "DebugReputationButton";
            var repRt = (RectTransform)repGo.transform;
            repRt.anchoredPosition = new Vector2(-24f, -170f);
            repGo.GetComponent<Image>().color = new Color(1f, 0.85f, 0.4f, 0.85f);
            repGo.GetComponentInChildren<Text>().text = Loc.Key("+0.5 rep (debug, F10)");
            SetRef(hud, "debugReputationButton", repGo.GetComponent<Button>());
        }

        /// <summary>The pub status panel (right, under the money) and the alert feed (left, under the net status).</summary>
        private static void BuildStatusAndAlerts(Transform canvas, Font font)
        {
            var panel = UiElement<Image>("PubStatus", canvas, new Vector2(1f, 1f), new Vector2(-24f, -222f), new Vector2(430f, 520f));
            panel.rectTransform.pivot = new Vector2(1f, 1f);
            panel.color = new Color(0.06f, 0.045f, 0.03f, 0.62f);
            var body = UiElement<Text>("Body", panel.transform, new Vector2(0f, 1f), new Vector2(16f, -14f), new Vector2(400f, 480f));
            body.rectTransform.pivot = new Vector2(0f, 1f);
            body.font = font;
            body.fontSize = 19;
            body.lineSpacing = 1.05f;
            body.alignment = TextAnchor.UpperLeft;
            body.horizontalOverflow = HorizontalWrapMode.Wrap;
            body.verticalOverflow = VerticalWrapMode.Overflow;
            body.color = new Color(1f, 0.95f, 0.85f);
            body.supportRichText = true;
            var status = canvas.gameObject.AddComponent<PubStatusPanel>();
            SetRef(status, "panel", panel.gameObject);
            SetRef(status, "bodyText", body);

            var feed = UiElement<Text>("AlertFeed", canvas, new Vector2(0f, 1f), new Vector2(24f, -130f), new Vector2(760f, 260f));
            feed.rectTransform.pivot = new Vector2(0f, 1f);
            feed.font = font;
            feed.fontSize = 25;
            feed.fontStyle = FontStyle.Bold;
            feed.alignment = TextAnchor.UpperLeft;
            feed.supportRichText = true;
            feed.color = Color.white;
            feed.gameObject.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.85f);
            var alerts = canvas.gameObject.AddComponent<PubAlertFeed>();
            SetRef(alerts, "feedText", feed);
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Rigidbody + NetworkObject + owner-authority NetworkTransform + NetworkRigidbody + Grabbable.</summary>
        /// <summary>Use a Kenney model as (part of) a decor item's visuals, if the kit is imported. False = use the fallback shapes.</summary>
        private static bool KenneyVisual(GameObject root, string model, Vector3 size, float baseHeight = 0f)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>($"{KenneyDir}/{model}.fbx") == null) return false;
            var prop = Prop(root.transform, model, root.transform.position + Vector3.up * baseHeight, 0f, size, null, collider: false);
            prop.transform.SetParent(root.transform, true);
            return true;
        }

        // ------------------------------------------------------------------ menus

        private static DefaultControls.Resources UiResources() => new()
        {
            standard = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd"),
            background = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Background.psd"),
            inputField = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/InputFieldBackground.psd"),
            knob = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd"),
            checkmark = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Checkmark.psd"),
            dropdown = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/DropdownArrow.psd"),
            mask = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UIMask.psd"),
        };

        /// <summary>Main menu, pause menu and settings (uGUI), wired up by <see cref="GameMenus"/>.</summary>
        private static void BuildMenus(GameObject canvasGo, GameObject lobbyCamera, Text netStatus, Font font)
        {
            var res = UiResources();
            var root = canvasGo.transform;

            var es = new GameObject("EventSystem", typeof(UnityEngine.EventSystems.EventSystem),
                typeof(UnityEngine.InputSystem.UI.InputSystemUIInputModule));

            RectTransform MenuScreen(string name)
            {
                var dim = UiElement<Image>(name, root, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(4000f, 4000f));
                dim.color = new Color(0f, 0f, 0f, 0.55f);
                dim.raycastTarget = true;
                return dim.rectTransform;
            }

            RectTransform Card(Transform parent, Vector2 size)
            {
                var card = UiElement<Image>("Card", parent, new Vector2(0.5f, 0.5f), Vector2.zero, size);
                card.color = new Color(0.1f, 0.07f, 0.05f, 0.95f);
                card.raycastTarget = true;
                return card.rectTransform;
            }

            Text Label(Transform parent, string text, float y, int size, bool bold = false, float width = 480f, float height = 60f)
            {
                var t = UiElement<Text>("Label", parent, new Vector2(0.5f, 0.5f), new Vector2(0f, y), new Vector2(width, height));
                t.font = font;
                t.fontSize = size;
                t.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
                t.alignment = TextAnchor.MiddleCenter;
                t.color = new Color(1f, 0.93f, 0.8f);
                t.text = text;
                return t;
            }

            Button MenuButton(Transform parent, string text, float y, float width = 360f, float x = 0f)
            {
                var go = DefaultControls.CreateButton(res);
                go.name = $"Button_{text}";
                var rt = (RectTransform)go.transform;
                rt.SetParent(parent, false);
                rt.anchoredPosition = new Vector2(x, y);
                rt.sizeDelta = new Vector2(width, 48f);
                go.GetComponent<Image>().color = new Color(0.95f, 0.78f, 0.45f);
                var t = go.GetComponentInChildren<Text>();
                t.text = text;
                t.font = font;
                t.fontSize = 24;
                t.color = new Color(0.15f, 0.08f, 0.03f);
                return go.GetComponent<Button>();
            }

            InputField MenuInput(Transform parent, string placeholder, float y, float width, float x)
            {
                var go = DefaultControls.CreateInputField(res);
                go.name = "JoinField";
                var rt = (RectTransform)go.transform;
                rt.SetParent(parent, false);
                rt.anchoredPosition = new Vector2(x, y);
                rt.sizeDelta = new Vector2(width, 48f);
                var field = go.GetComponent<InputField>();
                field.textComponent.font = font;
                field.textComponent.fontSize = 24;
                var ph = (Text)field.placeholder;
                ph.font = font;
                ph.fontSize = 22;
                ph.text = placeholder;
                field.characterLimit = 40;
                return field;
            }

            Toggle MenuToggle(Transform parent, string text, float y)
            {
                var go = DefaultControls.CreateToggle(res);
                go.name = $"Toggle_{text}";
                var rt = (RectTransform)go.transform;
                rt.SetParent(parent, false);
                rt.anchoredPosition = new Vector2(40f, y);
                rt.sizeDelta = new Vector2(360f, 30f);
                var t = go.GetComponentInChildren<Text>();
                t.text = text;
                t.font = font;
                t.fontSize = 22;
                t.color = new Color(1f, 0.93f, 0.8f);
                var toggle = go.GetComponent<Toggle>();
                toggle.isOn = false;
                return toggle;
            }

            Slider MenuSlider(Transform parent, string text, float y, float min, float max)
            {
                Label(parent, text, y + 26f, 22, width: 400f, height: 30f);
                var go = DefaultControls.CreateSlider(res);
                go.name = $"Slider_{text}";
                var rt = (RectTransform)go.transform;
                rt.SetParent(parent, false);
                rt.anchoredPosition = new Vector2(0f, y - 6f);
                rt.sizeDelta = new Vector2(380f, 24f);
                var slider = go.GetComponent<Slider>();
                slider.minValue = min;
                slider.maxValue = max;
                return slider;
            }

            // --- Main menu.
            var main = MenuScreen("MainMenu");
            var mainCard = Card(main, new Vector2(560f, 660f));
            Label(mainCard, Loc.Key("PINT PULLERS"), 270f, 60, bold: true, height: 80f);
            Label(mainCard, Loc.Key("Your own run-down local. Make it legendary."), 215f, 20);
            var playButton = MenuButton(mainCard, Loc.Key("Play (choose a save)"), 120f, 420f);
            var joinField = MenuInput(mainCard, Loc.Key("Join code"), 10f, 270f, -75f);
            var joinButton = MenuButton(mainCard, Loc.Key("Join"), 10f, 140f, 140f);
            var lanToggle = MenuToggle(mainCard, Loc.Key("LAN / direct IP (no online services)"), -50f);
            var mainSettings = MenuButton(mainCard, Loc.Key("Settings"), -115f, 420f);
            var quit = MenuButton(mainCard, Loc.Key("Quit"), -175f, 420f);
            var mainStatus = Label(mainCard, "", -262f, 20, width: 500f, height: 100f);

            // --- Save slots.
            var slots = MenuScreen("SlotsMenu");
            var slotsCard = Card(slots, new Vector2(1060f, 640f));
            Label(slotsCard, Loc.Key("YOUR PUBS"), 265f, 46, bold: true);
            Label(slotsCard, Loc.Key("Pick a save slot. Click a name to rename it. Each pub is completely separate."), 220f, 20, width: 900f);
            var slotNames = new InputField[SaveSystem.SlotCount];
            var slotInfos = new Text[SaveSystem.SlotCount];
            var slotPlays = new Button[SaveSystem.SlotCount];
            var slotDeletes = new Button[SaveSystem.SlotCount];
            for (int i = 0; i < SaveSystem.SlotCount; i++)
            {
                float y = 130f - i * 125f;
                var rowBg = UiElement<Image>($"Slot_{i}", slotsCard, new Vector2(0.5f, 0.5f), new Vector2(0f, y), new Vector2(1000f, 110f));
                rowBg.color = new Color(0.18f, 0.13f, 0.09f, 1f);
                // [number] [name field] [day · money · rep / played · last played] [Play] [Delete]
                var big = Label(slotsCard, $"{i + 1}", y, 56, bold: true, width: 50f, height: 100f);
                big.rectTransform.anchoredPosition = new Vector2(-470f, y);
                big.color = new Color(1f, 0.85f, 0.5f, 0.4f);
                slotNames[i] = MenuInput(slotsCard, $"Pub {i + 1}", y, 300f, -290f);
                slotNames[i].name = $"SlotName_{i}";
                slotNames[i].characterLimit = 28;
                var info = Label(slotsCard, "", y, 19, width: 360f, height: 96f);
                info.rectTransform.anchoredPosition = new Vector2(50f, y);
                info.alignment = TextAnchor.MiddleLeft;
                slotInfos[i] = info;
                slotPlays[i] = MenuButton(slotsCard, "Play", y, 150f, 325f);
                slotDeletes[i] = MenuButton(slotsCard, "Delete", y, 90f, 450f);
                slotDeletes[i].GetComponent<Image>().color = new Color(0.9f, 0.45f, 0.4f);
                slotDeletes[i].GetComponentInChildren<Text>().fontSize = 20;
            }
            var slotsBack = MenuButton(slotsCard, Loc.Key("Back"), -265f, 240f);
            var slotsStatus = Label(slotsCard, "", -215f, 20, width: 940f, height: 40f);
            slots.gameObject.SetActive(false);

            // --- Pause menu.
            var pause = MenuScreen("PauseMenu");
            var pauseCard = Card(pause, new Vector2(480f, 560f));
            Label(pauseCard, Loc.Key("PAUSED"), 225f, 44, bold: true);
            var invite = Label(pauseCard, "", 165f, 26);
            var copyCode = MenuButton(pauseCard, Loc.Key("Copy invite code"), 110f);
            var resume = MenuButton(pauseCard, Loc.Key("Resume"), 40f);
            var pauseSettings = MenuButton(pauseCard, Loc.Key("Settings"), -20f);
            var leave = MenuButton(pauseCard, Loc.Key("Leave to main menu"), -80f);
            var pauseQuit = MenuButton(pauseCard, Loc.Key("Quit game"), -140f);
            Label(pauseCard, Loc.Key("The pub saves itself when each day ends."), -215f, 18);
            pause.gameObject.SetActive(false);

            // --- Settings.
            var settings = MenuScreen("SettingsMenu");
            var settingsCard = Card(settings, new Vector2(480f, 520f));
            Label(settingsCard, Loc.Key("SETTINGS"), 210f, 44, bold: true);
            var sensitivity = MenuSlider(settingsCard, Loc.Key("Mouse sensitivity"), 120f, 0.1f, 3f);
            var fov = MenuSlider(settingsCard, Loc.Key("Field of view"), 45f, 55f, 100f);
            var volume = MenuSlider(settingsCard, Loc.Key("Volume"), -30f, 0f, 1f);
            var fullscreen = MenuToggle(settingsCard, Loc.Key("Fullscreen"), -100f);
            var back = MenuButton(settingsCard, Loc.Key("Back"), -180f);
            settings.gameObject.SetActive(false);

            var menus = canvasGo.AddComponent<GameMenus>();
            var so = new SerializedObject(menus);
            void Set(string field, Object value) => so.FindProperty(field).objectReferenceValue = value;
            Set("mainPanel", main.gameObject);
            Set("pausePanel", pause.gameObject);
            Set("settingsPanel", settings.gameObject);
            Set("lobbyCamera", lobbyCamera);
            Set("uiArt", BuildUiArt());
            var menuOnly = GameObject.Find("MenuOnly");
            if (menuOnly != null) Set("menuOnly", menuOnly);
            Set("playButton", playButton);
            Set("slotsPanel", slots.gameObject);
            Set("slotsBackButton", slotsBack);
            Set("slotsStatus", slotsStatus);
            Set("joinField", joinField);
            Set("joinButton", joinButton);
            Set("lanToggle", lanToggle);
            Set("mainSettingsButton", mainSettings);
            Set("quitButton", quit);
            Set("mainStatus", mainStatus);
            Set("inviteText", invite);
            Set("copyCodeButton", copyCode);
            Set("resumeButton", resume);
            Set("pauseSettingsButton", pauseSettings);
            Set("leaveButton", leave);
            Set("pauseQuitButton", pauseQuit);
            Set("sensitivitySlider", sensitivity);
            Set("fovSlider", fov);
            Set("volumeSlider", volume);
            Set("fullscreenToggle", fullscreen);
            Set("settingsBackButton", back);
            Set("netStatus", netStatus);
            so.ApplyModifiedPropertiesWithoutUndo();
            SetRefs(menus, "slotNames", slotNames);
            SetRefs(menus, "slotInfos", slotInfos);
            SetRefs(menus, "slotPlayButtons", slotPlays);
            SetRefs(menus, "slotDeleteButtons", slotDeletes);
        }

        private static void AddNetworkPhysics(GameObject go, float mass, string displayName)
        {
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = mass;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            rb.linearDamping = 0.05f;
            rb.angularDamping = 0.3f;

            var no = go.AddComponent<NetworkObject>();
            no.DontDestroyWithOwner = true;
            ConfigureNetworkTransform(go.AddComponent<NetworkTransform>(), syncPitchRoll: true);
            go.AddComponent<NetworkRigidbody>();

            var g = go.AddComponent<Grabbable>();
            var so = new SerializedObject(g);
            so.FindProperty("displayName").stringValue = displayName;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void ConfigureNetworkTransform(NetworkTransform nt, bool syncPitchRoll)
        {
            nt.AuthorityMode = NetworkTransform.AuthorityModes.Owner;
            nt.SyncScaleX = nt.SyncScaleY = nt.SyncScaleZ = false;
            nt.SyncRotAngleX = syncPitchRoll;
            nt.SyncRotAngleZ = syncPitchRoll;
        }

        private static GameObject Block(string name, Transform parent, Vector3 localPos, Vector3 size, Material mat) =>
            Primitive(PrimitiveType.Cube, name, parent, localPos, size, mat, keepCollider: true);

        private static GameObject Primitive(PrimitiveType type, string name, Transform parent, Vector3 localPos,
            Vector3 scale, Material mat, bool keepCollider)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            if (!keepCollider) Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }

        private static Light PointLight(Transform parent, string name, Vector3 pos, float intensity, bool shadows)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.76f, 0.5f);
            light.intensity = intensity;
            light.range = 9f;
            light.shadows = shadows ? LightShadows.Soft : LightShadows.None;
            return light;
        }

        private static T UiElement<T>(string name, Transform parent, Vector2 anchor, Vector2 position, Vector2 size) where T : Graphic
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(T));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = anchor;
            rt.anchoredPosition = position;
            rt.sizeDelta = size;
            var graphic = go.GetComponent<T>();
            graphic.raycastTarget = false;
            return graphic;
        }

        private static void SetRef(Object target, string field, Object value)
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(field);
            if (prop == null) { Debug.LogError($"[BarOwner] {target.GetType().Name} has no field '{field}'"); return; }
            prop.objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void SetRefs(Object target, string field, params Object[] values)
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(field);
            if (prop == null || !prop.isArray) { Debug.LogError($"[BarOwner] {target.GetType().Name} has no array '{field}'"); return; }
            prop.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) prop.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static NetworkPrefabsList GetOrCreatePrefabList()
        {
            string guid = AssetDatabase.FindAssets("t:NetworkPrefabsList").FirstOrDefault();
            if (guid != null) return AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(AssetDatabase.GUIDToAssetPath(guid));

            var list = ScriptableObject.CreateInstance<NetworkPrefabsList>();
            AssetDatabase.CreateAsset(list, PrefabDir + "/NetworkPrefabs.asset");
            return list;
        }

        private static void AddSceneToBuildSettings(string path)
        {
            var scenes = EditorBuildSettings.scenes
                .Where(s => s.path != path && File.Exists(s.path))
                .Select(s => new EditorBuildSettingsScene(s.path, false)) // older scenes stay listed but off
                .ToList();
            scenes.Insert(0, new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        /// <summary>Flat-colour URP materials, saved as assets so the scene can reference them.</summary>
        private class Palette
        {
            public readonly Material Floor = Make("Floor", new Color(0.36f, 0.27f, 0.2f));
            public readonly Material Wall = Make("Wall", new Color(0.55f, 0.24f, 0.2f));
            public readonly Material Ceiling = Make("Ceiling", new Color(0.85f, 0.8f, 0.7f));
            public readonly Material Wood = Make("Wood", new Color(0.55f, 0.36f, 0.2f));
            public readonly Material WoodDark = Make("WoodDark", new Color(0.3f, 0.19f, 0.11f));
            public readonly Material Lime = Make("Lime", new Color(0.45f, 0.75f, 0.2f));
            public readonly Material Lemon = Make("Lemon", new Color(0.98f, 0.88f, 0.25f));
            public readonly Material Mint = Make("Mint", new Color(0.18f, 0.5f, 0.22f));
            public readonly Material Ice = MakeTransparent("Ice", new Color(0.9f, 0.96f, 1f, 0.55f));
            public readonly Material SpiritBottle = MakeTransparent("SpiritBottle", new Color(1f, 1f, 1f, 0.75f));
            public readonly Material Metal = Make("Metal", new Color(0.7f, 0.72f, 0.75f), smoothness: 0.7f, metallic: 0.8f);
            public readonly Material Dark = Make("Dark", new Color(0.12f, 0.12f, 0.14f));
            public readonly Material Hazard = Make("Hazard", new Color(0.9f, 0.7f, 0.1f));
            public readonly Material Crate = Make("Crate", new Color(0.75f, 0.58f, 0.32f));
            public readonly Material BottleGreen = Make("BottleGreen", new Color(0.15f, 0.45f, 0.2f), smoothness: 0.8f);
            public readonly Material BottleBrown = Make("BottleBrown", new Color(0.4f, 0.2f, 0.08f), smoothness: 0.8f);
            public readonly Material Glass = MakeTransparent("Glass", new Color(0.85f, 0.93f, 1f, 0.28f));
            public readonly Material Liquid = Make("Liquid", Color.white, smoothness: 0.6f);
            public readonly Material Foam = Make("Foam", new Color(0.98f, 0.95f, 0.85f));
            public readonly Material HandleLager = Make("Handle_Lager", new Color(0.95f, 0.75f, 0.15f));
            public readonly Material HandleBitter = Make("Handle_Bitter", new Color(0.45f, 0.2f, 0.08f));
            public readonly Material HandleCider = Make("Handle_Cider", new Color(0.35f, 0.65f, 0.2f));
            public readonly Material StreamLager = Make("Stream_Lager", Drinks.LiquidColour(DrinkType.Lager), smoothness: 0.8f);
            public readonly Material StreamBitter = Make("Stream_Bitter", Drinks.LiquidColour(DrinkType.Bitter), smoothness: 0.8f);
            public readonly Material StreamCider = Make("Stream_Cider", Drinks.LiquidColour(DrinkType.Cider), smoothness: 0.8f);
            public readonly Material Customer = Make("Customer", new Color(0.75f, 0.3f, 0.25f));
            public readonly Material Skin = Make("Skin", new Color(0.93f, 0.75f, 0.6f));
            public readonly Material WallBack = Make("WallBack", new Color(0.62f, 0.6f, 0.52f));
            public readonly Material Concrete = Make("Concrete", new Color(0.45f, 0.45f, 0.47f));
            public readonly Material Brick = Make("Brick", new Color(0.5f, 0.28f, 0.22f));
            public readonly Material RoofFelt = Make("RoofFelt", new Color(0.19f, 0.2f, 0.22f), smoothness: 0.15f);
            public readonly Material RoofSlate = Make("RoofSlate", new Color(0.26f, 0.28f, 0.32f), smoothness: 0.3f);
            public readonly Material Leaves = Make("Leaves", new Color(0.2f, 0.5f, 0.2f));
            public readonly Material Pitch = Make("Pitch", new Color(0.2f, 0.65f, 0.25f), smoothness: 0.8f);
            // Corner pub (run-down to start with).
            public readonly Material Wallpaper = Make("Wallpaper", new Color(0.42f, 0.44f, 0.3f));
            public readonly Material Carpet = Make("Carpet", new Color(0.36f, 0.11f, 0.12f), smoothness: 0.05f);
            public readonly Material Floorboards = Make("Floorboards", new Color(0.42f, 0.29f, 0.18f), smoothness: 0.35f);
            public readonly Material Tiles = Make("Tiles", new Color(0.78f, 0.8f, 0.78f), smoothness: 0.6f);
            public readonly Material Lino = Make("Lino", new Color(0.52f, 0.47f, 0.36f), smoothness: 0.4f);
            public readonly Material Nicotine = Make("NicotineCeiling", new Color(0.8f, 0.73f, 0.55f));
            public readonly Material Planks = Make("Planks", new Color(0.55f, 0.43f, 0.3f));
            public readonly Material Mirror = Make("Mirror", new Color(0.75f, 0.8f, 0.85f), smoothness: 0.95f, metallic: 1f);
            public readonly Material Brass = Make("Brass", new Color(0.8f, 0.62f, 0.3f), smoothness: 0.75f, metallic: 0.9f);
            public readonly Material Cubicle = Make("Cubicle", new Color(0.35f, 0.45f, 0.55f));
            public readonly Material Felt = Make("Felt", new Color(0.1f, 0.42f, 0.2f), smoothness: 0.05f);
            public readonly Material Pavement = Make("Pavement", new Color(0.5f, 0.5f, 0.52f));
            public readonly Material Asphalt = Make("Asphalt", new Color(0.16f, 0.16f, 0.18f));
            public readonly Material Grass = Make("Grass", new Color(0.24f, 0.42f, 0.18f));
            public readonly Material Patio = Make("Patio", new Color(0.66f, 0.62f, 0.55f));
            public readonly Material Grime = Make("Grime", new Color(0.45f, 0.36f, 0.12f), smoothness: 0.7f);
            public readonly Material Spilt = Make("SpiltBeer", new Color(0.75f, 0.52f, 0.12f), smoothness: 0.9f);
            public readonly Material PaintCream = Make("PaintCream", new Color(0.86f, 0.8f, 0.66f));
            public readonly Material RedPaper = Make("RedFlock", new Color(0.45f, 0.1f, 0.1f), smoothness: 0.1f);
            public readonly Material Decking = Make("Decking", new Color(0.5f, 0.36f, 0.22f), smoothness: 0.25f);
            public readonly Material Gravel = Make("Gravel", new Color(0.6f, 0.58f, 0.54f), smoothness: 0.05f);
            public readonly Material WindowGlass = MakeTransparent("WindowGlass", new Color(0.55f, 0.65f, 0.75f, 0.25f));
            public readonly Material GhostOk = MakeTransparent("GhostOk", new Color(0.35f, 1f, 0.45f, 0.45f));
            public readonly Material GhostBad = MakeTransparent("GhostBad", new Color(1f, 0.3f, 0.25f, 0.45f));
            public readonly Material GhostPlan = MakeTransparent("GhostPlan", new Color(0.3f, 0.6f, 1f, 0.5f));
            public readonly Material Grid = MakeTransparent("BuildGrid", new Color(1f, 1f, 1f, 1f));
            public readonly Material RoomOverlay = MakeTransparent("RoomOverlay", new Color(1f, 1f, 1f, 1f));
            public readonly Material Player = Make("Player", new Color(0.25f, 0.5f, 0.85f));
            public readonly Material Glove = Make("PlayerGlove", Color.white, smoothness: 0.35f);
            public readonly Material Towel = Make("BarTowel", new Color(0.92f, 0.9f, 0.84f), smoothness: 0.05f);

            private static Material Make(string name, Color color, float smoothness = 0.2f, float metallic = 0f)
            {
                string path = $"{MaterialDir}/{name}.mat";
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null)
                {
                    Material template = GraphicsSettings.currentRenderPipeline != null
                        ? GraphicsSettings.currentRenderPipeline.defaultMaterial
                        : null;
                    mat = template != null ? new Material(template) : new Material(Shader.Find("Universal Render Pipeline/Lit"));
                    AssetDatabase.CreateAsset(mat, path);
                }

                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
                mat.color = color;
                if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
                if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
                EditorUtility.SetDirty(mat);
                return mat;
            }

            /// <summary>URP Lit set to Transparent / Alpha blend.</summary>
            private static Material MakeTransparent(string name, Color color)
            {
                var mat = Make(name, color, smoothness: 0.95f);
                mat.SetFloat("_Surface", 1f); // Transparent
                mat.SetFloat("_Blend", 0f);   // Alpha
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_SrcBlendAlpha", (int)BlendMode.One);
                mat.SetInt("_DstBlendAlpha", (int)BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.DisableKeyword("_ALPHATEST_ON");
                mat.renderQueue = (int)RenderQueue.Transparent;
                EditorUtility.SetDirty(mat);
                return mat;
            }
        }
    }
}
