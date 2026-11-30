using BarOwner.Building;
using BarOwner.Decor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace BarOwner.EditorTools
{
    /// <summary>
    /// Art pass 4 (claude/Handover_Art_Pass4.md): the pub's street front (frontage, door, baskets, A-board, sign,
    /// roof, street dressing), ceiling beams, and the wall decor build-mode pieces (fireplace, frames, mirror,
    /// brasses, radiator, coat hooks, hops). Everything is skipped quietly if its art isn't in the project.
    /// </summary>
    public static partial class GreyboxBarBuilder
    {
        /// <summary>An art prop at a world position and yaw (no greybox hidden). Null if the art's missing.</summary>
        private static GameObject ArtAt(Transform parent, string name, Vector3 worldPosition, float yaw)
        {
            var go = ArtProp(parent, name, Vector3.zero);
            if (go == null) return null;
            go.name = name;
            go.transform.position = worldPosition;
            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            return go;
        }

        // ================================================================ the street front

        /// <summary>
        /// Dress the front of the pub (the Wall_South brick, x −9..−1, z −6, street towards −Z). The frontage, roof
        /// and dressing were modelled in world orientation; things modelled facing +Z = street turn 180°.
        /// </summary>
        private static void BuildStreetFront(Transform outside)
        {
            var front = Group("StreetFront", outside);

            // Pilasters, stall risers, sills, the cornice and the door surround, over the brick.
            ArtAt(front, "Prop_PubFront", new Vector3(-5f, 0f, -6.1f), 0f);
            // The slate roof with its chimneys, gutters and downpipes. Hidden from the build-mode camera (like the
            // ceilings), so you can see into the pub while you build.
            var roof = ArtAt(front, "Prop_Roof", new Vector3(-5f, 3.2f, -6.2f), 0f);
            if (roof != null) foreach (var t in roof.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = BuildHiddenLayerIndex;
            // With the first floor bought, the roof sits a storey higher (GDD M28).
            var roofUp = ArtAt(front, "Prop_Roof", new Vector3(-5f, 3.2f + UpperFloor.Height, -6.2f), 0f);
            if (roofUp != null)
            {
                foreach (var t in roofUp.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = BuildHiddenLayerIndex;
                Locked(ExpansionId.FirstFloor, roof);
                Unlocked(ExpansionId.FirstFloor, roofUp);
            }

            // The front door: hinge at x −4.4, the leaf swinging into the bar (its street face is the model's +Z).
            var door = ArtAt(front, "Prop_FrontDoor", new Vector3(-4.4f, 0f, -6f), 180f);
            if (door != null)
            {
                var leaf = ArtChild(door, "Door");
                var swing = door.AddComponent<FrontDoor>();
                SetRef(swing, "leaf", leaf);
                AddWindowGlow(door);
            }

            // Hanging baskets on the pilasters either side of the door and at the corners (hook 0.45 off the wall).
            foreach (float x in new[] { -8.65f, -6.1f, -3.9f, -1.35f })
                ArtAt(front, "Prop_HangingBasket", new Vector3(x, 2.3f, -6.55f), 180f);

            // The A-board out on the pavement, angled to catch people coming up the street.
            var aboard = ArtAt(front, "Prop_ABoard", new Vector3(-2.9f, 0f, -7.3f), 160f);
            if (aboard != null) BuildABoardText(aboard);

            // Street dressing.
            ArtAt(front, "Prop_StreetBin", new Vector3(0.3f, 0f, -8.45f), 0f);
            foreach (float x in new[] { -11.3f, 1.6f, 4.2f })
                ArtAt(front, "Prop_Bollard", new Vector3(x, 0f, -8.75f), 0f);
            ArtAt(front, "Prop_DrainCover", new Vector3(-6.6f, -0.12f, -9.35f), 0f);
        }

        /// <summary>Tonight's theme night chalked on the A-board's front leaf (tilted back 14°).</summary>
        private static void BuildABoardText(GameObject aboard)
        {
            var chalk = ArtChild(aboard, "Chalk_Front");
            Vector3 centre = aboard.transform.position + Vector3.up * 0.55f;
            if (chalk != null && chalk.TryGetComponent(out Renderer r)) centre = r.bounds.center;
            var canvas = WorldCanvas("ABoard_Text", aboard.transform, Vector3.zero, new Vector2(460f, 640f), 0.001f);
            Object.DestroyImmediate(canvas.GetComponent<UI.Billboard>());
            // Readable from the front (+Z of the board): the canvas faces away from the reader, its top leaning back.
            canvas.rotation = aboard.transform.rotation * Quaternion.Euler(14f, 180f, 0f);
            canvas.position = centre + aboard.transform.forward * 0.012f;
            var art = BuildUiArt();
            var text = UiElement<Text>("Text", canvas, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(440f, 620f));
            text.font = art != null && art.sign != null ? art.sign : art != null && art.display != null ? art.display : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = 56;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = new Color(0.96f, 0.95f, 0.9f, 0.92f); // chalk
            text.supportRichText = true;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            var board = aboard.AddComponent<ABoard>();
            SetRef(board, "text", text);
        }

        /// <summary>The art pub sign on its wrought-iron bracket off the west wall at the corner, swinging gently.</summary>
        private static bool BuildArtPubSign(Transform outside)
        {
            // The bracket runs along the model's +Z from the wall: turn it to stick out west (−X).
            var sign = ArtAt(outside, "Prop_PubSign", new Vector3(-9.1f, 3.05f, -5.75f), -90f);
            if (sign == null) return false;
            var swing = sign.AddComponent<PubSignSwing>();
            SetRef(swing, "board", ArtChild(sign, "Board"));
            return true;
        }

        /// <summary>Frosted glass in this object glows warm after dark (WindowGlow), if it has any.</summary>
        private static void AddWindowGlow(GameObject go)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                foreach (var mat in r.sharedMaterials)
                    if (mat != null && mat.name.StartsWith("Prop_GlassFrosted"))
                    {
                        go.AddComponent<WindowGlow>();
                        return;
                    }
        }

        // ================================================================ inside the bar room

        /// <summary>Dark oak beams across the bar room ceiling (rows along X, kept clear of the lamps).</summary>
        private static void BuildBeams(Transform shell)
        {
            if (!HasArt("Prop_Beams")) return;
            var beams = Group("Beams", shell);
            foreach (float z in new[] { -4.8f, -2.3f, 0f, 2.3f })
                for (float x = -8.5f; x <= -1.5f; x += 1f)
                {
                    var b = ArtAt(beams, "Prop_Beams", new Vector3(x, WallHeight, z), 0f);
                    if (b != null) b.layer = BuildHiddenLayerIndex; // the build camera looks through the ceiling
                }
        }

        // ================================================================ wall decor (build mode)

        /// <summary>
        /// A piece of wall decor: hung on (or stood against) a wall. The root sits on the floor at the wall face
        /// facing out (+Z into the room), so each prop goes in at its height. Greybox stand-ins if the art's missing.
        /// </summary>
        private static void BuildWallDecor(FurnitureType type, GameObject root, Palette m, BoxCollider box)
        {
            string art; float y; Vector3 size; Material fallback;
            switch (type)
            {
                case FurnitureType.Fireplace: art = "Prop_Fireplace"; y = 0f; size = new Vector3(1.6f, 1.3f, 0.5f); fallback = m.Brick; break;
                case FurnitureType.FrameSmall: art = "Prop_WallFrames_Small"; y = 1.55f; size = new Vector3(0.45f, 0.55f, 0.05f); fallback = m.WoodDark; break;
                case FurnitureType.FrameWide: art = "Prop_WallFrames_Wide"; y = 1.55f; size = new Vector3(0.9f, 0.5f, 0.05f); fallback = m.WoodDark; break;
                case FurnitureType.BreweryMirror: art = "Prop_WallFrames_Mirror"; y = 1.5f; size = new Vector3(0.8f, 1.0f, 0.06f); fallback = m.WoodDark; break;
                case FurnitureType.HorseBrasses: art = "Prop_WallFrames_Brasses"; y = 1.95f; size = new Vector3(0.95f, 0.15f, 0.04f); fallback = m.Brass; break;
                case FurnitureType.Radiator: art = "Prop_Radiator"; y = 0f; size = new Vector3(1.0f, 0.65f, 0.12f); fallback = m.Metal; break;
                case FurnitureType.CoatHooks: art = "Prop_CoatHooks"; y = 1.7f; size = new Vector3(0.8f, 0.9f, 0.25f); fallback = m.WoodDark; break;
                default: art = "Prop_Hops"; y = 2.75f; size = new Vector3(1.1f, 0.3f, 0.15f); fallback = m.Wood; break;
            }

            // Floor pieces stand on the floor; hung ones are centred on their height.
            bool standing = type == FurnitureType.Fireplace || type == FurnitureType.Radiator;
            Vector3 centre = standing ? new Vector3(0f, size.y / 2f, size.z / 2f) : new Vector3(0f, y, size.z / 2f);
            if (ArtProp(root.transform, art, new Vector3(0f, y, 0f)) is GameObject prop)
            {
                prop.name = art;
                if (type == FurnitureType.Fireplace) WireFireplace(prop);
            }
            else Primitive(PrimitiveType.Cube, "Greybox", root.transform, centre, size, fallback, false);

            box.center = centre;
            box.size = size;
            // Only the fireplace and radiator are in the way; hung things are a footprint for build mode.
            box.isTrigger = !standing;
        }

        /// <summary>The fire: a flickering warm light in the grate, the coals and flames breathing, and a crackle.</summary>
        private static void WireFireplace(GameObject prop)
        {
            var fire = ArtChild(prop, "Fire");
            var lightGo = new GameObject("FireLight");
            lightGo.transform.SetParent(prop.transform, false);
            lightGo.transform.localPosition = fire != null ? prop.transform.InverseTransformPoint(fire.position) + new Vector3(0f, 0.2f, 0.25f) : new Vector3(0f, 0.45f, 0.35f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.55f, 0.22f);
            light.range = 4.5f;
            light.intensity = 2.4f;
            light.shadows = LightShadows.None;
            var flames = new System.Collections.Generic.List<Renderer>();
            if (fire != null)
                foreach (var r in fire.GetComponentsInChildren<Renderer>(true))
                    foreach (var mat in r.sharedMaterials)
                        if (mat != null && (mat.name.StartsWith("Prop_Ember") || mat.name.StartsWith("Prop_Flame"))) { flames.Add(r); break; }
            var comp = prop.AddComponent<FireplaceFire>();
            SetRef(comp, "fireLight", light);
            SetRefs(comp, "glowing", flames.ToArray());
        }
    }
}
