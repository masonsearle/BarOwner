using System.Linq;
using BarOwner.Games;
using BarOwner.Games.Pool;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.EditorTools
{
    /// <summary>
    /// Pool (M14 phase 2): the playable table on the PoolTable furniture (balls, cushions, pockets, cue, guide lines,
    /// label), the shared minigame camera and the pool HUD. Greybox; see claude/Handover_Code_to_Art.md for the art.
    /// </summary>
    public static partial class GreyboxBarBuilder
    {
        private static PhysicsMaterial PhysicsMat(string name, float bounce, PhysicsMaterialCombine bounceCombine)
        {
            string path = $"{MaterialDir}/{name}.asset";
            var mat = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(path);
            if (mat == null)
            {
                mat = new PhysicsMaterial(name);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.bounciness = bounce;
            mat.dynamicFriction = 0f;
            mat.staticFriction = 0f;
            mat.frictionCombine = PhysicsMaterialCombine.Minimum;
            mat.bounceCombine = bounceCombine;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material UnlitMat(string name, Color colour)
        {
            string path = $"{MaterialDir}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Unlit");
                mat = new Material(shader != null ? shader : Shader.Find("Sprites/Default"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", colour);
            mat.color = colour;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>The game on top of the pool table (its frame, cloth and footprint are already built).</summary>
        private static void BuildPoolGame(GameObject root, Palette m)
        {
            if (root.GetComponent<NetworkObject>() == null) root.AddComponent<NetworkObject>();
            var ballMat = PhysicsMat("PoolBallPhysics", 0.95f, PhysicsMaterialCombine.Average);
            var cushionMat = PhysicsMat("PoolCushionPhysics", 0.6f, PhysicsMaterialCombine.Average);
            var shiny = UnlitlessBall();

            // Cushions: six segments with gaps at the pockets.
            float hl = PoolRules.HalfLength, hw = PoolRules.HalfWidth, y = PoolRules.ClothY + 0.03f;
            void Cushion(string name, Vector3 centre, Vector3 size)
            {
                var c = Block(name, root.transform, centre, size, m.Felt);
                c.GetComponent<Collider>().sharedMaterial = cushionMat;
            }
            const float corner = 0.09f, middle = 0.07f;
            float longLen = hl - corner - middle;
            foreach (float zs in new[] { -1f, 1f })
                foreach (float xs in new[] { -1f, 1f })
                    Cushion($"Cushion_{(zs < 0 ? "S" : "N")}{(xs < 0 ? "W" : "E")}", new Vector3(xs * (middle + longLen / 2f), y, zs * (hw + 0.03f)), new Vector3(longLen, 0.06f, 0.06f));
            foreach (float xs in new[] { -1f, 1f })
                Cushion($"Cushion_{(xs < 0 ? "W" : "E")}", new Vector3(xs * (hl + 0.03f), y, 0f), new Vector3(0.06f, 0.06f, 2f * (hw - corner)));

            // Pockets (just the black holes; the server pots by distance).
            for (int k = 0; k < PoolRules.Pockets.Length; k++)
            {
                var p = PoolRules.Pockets[k];
                float r = PoolRules.PocketRadius(k) + 0.01f;
                Primitive(PrimitiveType.Cylinder, $"Pocket_{k}", root.transform, new Vector3(p.x, PoolRules.ClothY + 0.001f, p.y), new Vector3(r * 2f, 0.002f, r * 2f), m.Dark, false);
            }

            // The modelled table has its own cushions and pockets (the physics ones above stay, unseen).
            bool artTable = HasArt("Prop_PoolTable");
            if (artTable) HideGreybox(root.transform, "Cushion_*", "Pocket_*");

            // Balls (racked; the server re-racks on spawn).
            var rack = PoolRules.RackPositions();
            var ballsRoot = new GameObject("Balls").transform;
            ballsRoot.SetParent(root.transform, false);
            var balls = new Transform[PoolRules.BallCount];
            for (int i = 0; i < balls.Length; i++)
            {
                var b = Primitive(PrimitiveType.Sphere, i == 0 ? "Ball_Cue" : i == PoolRules.Black ? "Ball_Black" : $"Ball_{i}", ballsRoot,
                    new Vector3(rack[i].x, PoolRules.BallY, rack[i].y), Vector3.one * PoolRules.BallRadius * 2f, shiny, keepCollider: true);
                b.GetComponent<Collider>().sharedMaterial = ballMat;
                var rb = b.AddComponent<Rigidbody>();
                rb.mass = 0.16f;
                rb.useGravity = false;
                rb.linearDamping = 0f;
                rb.angularDamping = 0f;
                rb.constraints = RigidbodyConstraints.FreezePositionY | RigidbodyConstraints.FreezeRotation;
                rb.isKinematic = true; // the server turns physics on for its copy
                // Modelled ball (tinted per ball in code; the white spot on the cue ball).
                ArtSkin(b.transform, i == 0 ? "Prop_PoolBallSpot" : "Prop_PoolBall", Vector3.zero, 0f);
                balls[i] = b.transform;
            }

            // The cue: tip at the origin, pointing along +Z.
            var cue = new GameObject("Cue").transform;
            cue.SetParent(root.transform, false);
            var shaft = Primitive(PrimitiveType.Cylinder, "Shaft", cue, new Vector3(0f, 0f, -0.725f), new Vector3(0.022f, 0.725f, 0.022f), m.Wood, false);
            shaft.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            var butt = Primitive(PrimitiveType.Cylinder, "Butt", cue, new Vector3(0f, 0f, -1.3f), new Vector3(0.032f, 0.15f, 0.032f), m.WoodDark, false);
            butt.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            // Prop_Cue's tip is its origin with the body along +Z; ours points the tip along +Z, so turn it round.
            ArtSkin(cue, "Prop_Cue", Vector3.zero, 180f);
            foreach (var r in cue.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = ShadowCastingMode.Off;
            // A cube of chalk on the rail.
            if (artTable) ArtSkin(root.transform, "Prop_Chalk", new Vector3(PoolRules.HalfLength + 0.02f, 0.886f, PoolRules.HalfWidth + 0.03f), 20f, "__nothing__");
            cue.gameObject.SetActive(false);

            LineRenderer Line(string name, Color colour)
            {
                var go = new GameObject(name);
                go.transform.SetParent(root.transform, false);
                var line = go.AddComponent<LineRenderer>();
                line.useWorldSpace = true;
                line.positionCount = 2;
                line.startWidth = line.endWidth = 0.006f;
                line.sharedMaterial = UnlitMat(name + "Mat", colour);
                line.shadowCastingMode = ShadowCastingMode.Off;
                line.receiveShadows = false;
                line.enabled = false;
                return line;
            }
            var aim = Line("AimLine", new Color(1f, 1f, 1f, 0.8f));
            var target = Line("TargetLine", new Color(1f, 0.85f, 0.3f, 0.8f));

            var labelCanvas = WorldCanvas("Label", root.transform, new Vector3(0f, 1.95f, 0f), new Vector2(700f, 140f), 0.0025f);
            var label = UiElement<Text>("Text", labelCanvas, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(700f, 140f));
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.fontSize = 34;
            label.alignment = TextAnchor.LowerCenter;
            label.color = Color.white;
            label.supportRichText = true;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.gameObject.AddComponent<Outline>().effectColor = Color.black;

            var table = root.AddComponent<PoolTable>();
            SetRefs(table, "balls", balls.Cast<Object>().ToArray());
            SetRef(table, "label", label);
            SetRef(table, "cueStick", cue);
            SetRef(table, "aimLine", aim);
            SetRef(table, "targetLine", target);
            SetRef(balls[PoolRules.Cue].gameObject.AddComponent<PoolBallContact>(), "table", table);
        }

        /// <summary>A plain, glossy white the balls are tinted from (per ball, in code).</summary>
        private static Material UnlitlessBall()
        {
            string path = $"{MaterialDir}/PoolBall.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            var template = GraphicsSettings.currentRenderPipeline != null ? GraphicsSettings.currentRenderPipeline.defaultMaterial : null;
            mat = template != null ? new Material(template) : new Material(Shader.Find("Universal Render Pipeline/Lit"));
            mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.85f);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        // ------------------------------------------------------------------ minigame camera + pool HUD (scene)

        private static void BuildMinigameCamera()
        {
            var go = new GameObject("MinigameCamera");
            var cam = go.AddComponent<Camera>();
            cam.nearClipPlane = 0.02f;
            cam.fieldOfView = 50f;
            cam.depth = 5f;
            cam.enabled = false;
            cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            go.AddComponent<MinigameCamera>();
        }

        private static void BuildMinigameHud(Transform canvas, Font font)
        {
            var root = new GameObject("MinigameHud", typeof(RectTransform));
            var rt = (RectTransform)root.transform;
            rt.SetParent(canvas, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;

            var band = UiElement<Image>("TopBand", root.transform, new Vector2(0.5f, 1f), new Vector2(0f, -70f), new Vector2(1500f, 130f));
            band.color = new Color(0.04f, 0.06f, 0.04f, 0.65f);
            Text MakeText(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, int fontSize, TextAnchor align)
            {
                var t = UiElement<Text>(name, parent, anchor, pos, size);
                t.font = font;
                t.fontSize = fontSize;
                t.alignment = align;
                t.color = Color.white;
                t.supportRichText = true;
                t.horizontalOverflow = HorizontalWrapMode.Overflow;
                t.verticalOverflow = VerticalWrapMode.Overflow;
                t.gameObject.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.85f);
                return t;
            }
            var header = MakeText("Header", band.transform, new Vector2(0.5f, 0.5f), new Vector2(0f, 12f), new Vector2(1460f, 100f), 32, TextAnchor.MiddleCenter);
            var message = MakeText("Message", root.transform, new Vector2(0.5f, 1f), new Vector2(0f, -160f), new Vector2(1400f, 40f), 26, TextAnchor.MiddleCenter);
            message.color = new Color(1f, 0.92f, 0.65f);
            var hint = MakeText("Hint", root.transform, new Vector2(0.5f, 0f), new Vector2(0f, 40f), new Vector2(1700f, 40f), 20, TextAnchor.MiddleCenter);
            hint.color = new Color(0.85f, 0.85f, 0.85f);
            var toast = MakeText("Toast", root.transform, new Vector2(0.5f, 0.5f), new Vector2(0f, 180f), new Vector2(1000f, 80f), 48, TextAnchor.MiddleCenter);
            toast.fontStyle = FontStyle.Bold;
            toast.color = new Color(1f, 0.9f, 0.5f);

            var powerBg = UiElement<Image>("Power", root.transform, new Vector2(0.5f, 0f), new Vector2(0f, 95f), new Vector2(520f, 26f));
            powerBg.color = new Color(0f, 0f, 0f, 0.7f);
            var fill = UiElement<Image>("Fill", powerBg.transform, new Vector2(0f, 0.5f), new Vector2(3f, 0f), new Vector2(514f, 20f));
            fill.rectTransform.pivot = new Vector2(0f, 0.5f);
            fill.color = new Color(0.4f, 0.9f, 0.4f);
            var meterLabel = MakeText("PowerLabel", powerBg.transform, new Vector2(0.5f, 0.5f), new Vector2(0f, 28f), new Vector2(300f, 30f), 20, TextAnchor.MiddleCenter);
            meterLabel.text = Loc.Key("POWER");
            powerBg.gameObject.SetActive(false);

            var hud = canvas.gameObject.AddComponent<MinigameHud>();
            SetRef(hud, "root", root);
            SetRef(hud, "header", header);
            SetRef(hud, "message", message);
            SetRef(hud, "hint", hint);
            SetRef(hud, "toast", toast);
            SetRef(hud, "powerRoot", powerBg.gameObject);
            SetRef(hud, "powerFill", fill.rectTransform);
            SetRef(hud, "powerImage", fill);
            SetRef(hud, "meterLabel", meterLabel);
            root.SetActive(false);
        }
    }
}
