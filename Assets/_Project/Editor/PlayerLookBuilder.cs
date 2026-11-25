using BarOwner.Player;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace BarOwner.EditorTools
{
    /// <summary>
    /// The player's look (M22): floating gloved hands under the camera pivot (Player_Hands.fbx when it's in
    /// Art/Props, otherwise chunky greybox mittens), an armless rigged body in the landlord's kit for other players
    /// to see (the NPC rig; a greybox capsule without the art), a bar towel and badge, and the outline material.
    /// The art spec for all of it is in claude/Handover_Player_Art.md.
    /// </summary>
    public static partial class GreyboxBarBuilder
    {
        private const string OutlineMaterialPath = MaterialDir + "/PlayerOutline.mat";

        private static Material PlayerOutlineMaterial()
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(OutlineMaterialPath);
            if (mat != null) return mat;
            var shader = Shader.Find("BarOwner/PlayerOutline");
            if (shader == null) { Debug.LogWarning("[BarOwner] BarOwner/PlayerOutline shader not found: players won't have outlines until it compiles. Run the build again."); return null; }
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, OutlineMaterialPath);
            return mat;
        }

        /// <summary>A full-length mirror (Building.Mirror): frame, glass showing a flipped camera picture, the camera behind it.</summary>
        private static void BuildMirror(Transform parent, Vector3 position, float yaw, Palette m)
        {
            var root = new GameObject("Mirror");
            root.transform.SetParent(parent, false);
            root.transform.localPosition = position;
            root.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            // Frame (front faces +Z, the way the mirror looks).
            Block("Frame_Back", root.transform, new Vector3(0f, 1.1f, -0.03f), new Vector3(0.86f, 1.9f, 0.05f), m.WoodDark);
            foreach (float x in new[] { -0.4f, 0.4f })
                Block("Frame_Side", root.transform, new Vector3(x, 1.1f, 0.01f), new Vector3(0.06f, 1.9f, 0.06f), m.Brass);
            foreach (float y in new[] { 0.18f, 2.02f })
                Block("Frame_End", root.transform, new Vector3(0f, y, 0.01f), new Vector3(0.86f, 0.06f, 0.06f), m.Brass);
            Block("Foot", root.transform, new Vector3(0f, 0.03f, 0.05f), new Vector3(0.9f, 0.06f, 0.3f), m.WoodDark);

            var glass = GameObject.CreatePrimitive(PrimitiveType.Quad);
            glass.name = "Glass";
            Object.DestroyImmediate(glass.GetComponent<Collider>());
            glass.transform.SetParent(root.transform, false);
            glass.transform.localPosition = new Vector3(0f, 1.1f, 0.0f);
            glass.transform.localRotation = Quaternion.Euler(0f, 180f, 0f); // a quad faces -Z; turn it to face out
            glass.transform.localScale = new Vector3(0.74f, 1.78f, 1f);
            var glassRenderer = glass.GetComponent<Renderer>();
            glassRenderer.sharedMaterial = UnlitMat("MirrorGlass", Color.white);
            glassRenderer.shadowCastingMode = ShadowCastingMode.Off;

            var camGo = new GameObject("MirrorCamera");
            camGo.transform.SetParent(root.transform, false);
            camGo.transform.localPosition = new Vector3(0f, 1.25f, 0.02f);
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 62f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 60f;
            cam.enabled = false;
            camGo.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();

            var mirror = root.AddComponent<Building.Mirror>();
            SetRef(mirror, "mirrorCamera", cam);
            SetRef(mirror, "glass", glassRenderer);
        }

        private static void BuildPlayerLook(GameObject root, Transform pivot, GameObject body, GameObject visor, Palette m)
        {
            // ---- hands
            var art = ArtAsset("Player_Hands");
            PlayerHandVisual Hand(string name, bool isRight)
            {
                float side = isRight ? 1f : -1f;
                var hand = new GameObject(name);
                hand.transform.SetParent(pivot, false);
                hand.transform.localPosition = new Vector3(0.24f * side, -0.27f, 0.46f);
                var visual = hand.AddComponent<PlayerHandVisual>();

                SkinnedMeshRenderer artMesh = null;
                Renderer artAny = null;
                if (art != null)
                {
                    var source = FindChildDeep(art.transform, isRight ? "PlayerHand_R" : "PlayerHand_L");
                    if (source != null)
                    {
                        var instance = Object.Instantiate(art); // (a plain copy, so a piece can be moved out of it)
                        var piece = FindChildDeep(instance.transform, source.name);
                        piece.SetParent(hand.transform, false);
                        piece.localPosition = Vector3.zero;
                        piece.localRotation = Quaternion.identity;
                        Object.DestroyImmediate(instance);
                        artMesh = piece.GetComponentInChildren<SkinnedMeshRenderer>();
                        artAny = piece.GetComponentInChildren<Renderer>();
                        foreach (var r in piece.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = ShadowCastingMode.Off;
                    }
                }
                // The modelled glove replaces the greybox mitten entirely (posed by blend shapes when they imported;
                // a plain mesh still gets tinted, it just can't change shape).
                if (artAny != null)
                {
                    if (artMesh != null) SetRef(visual, "art", artMesh);
                    SetRefs(visual, "gloveRenderers", artAny);
                    return visual;
                }

                // Greybox: a chunky mitten (palm, finger block, thumb) with a cuff. Fingers along +Z, palm facing in.
                var palm = Primitive(PrimitiveType.Sphere, "Palm", hand.transform, Vector3.zero, new Vector3(0.075f, 0.1f, 0.11f), m.Glove, false);
                var fingers = Primitive(PrimitiveType.Cube, "Fingers", hand.transform, new Vector3(0f, 0.005f, 0.07f), new Vector3(0.065f, 0.085f, 0.075f), m.Glove, false);
                var thumb = Primitive(PrimitiveType.Capsule, "Thumb", hand.transform, new Vector3(-0.04f * side, 0.035f, 0.02f), new Vector3(0.03f, 0.035f, 0.03f), m.Glove, false);
                thumb.transform.localRotation = Quaternion.Euler(50f, 0f, 30f * side);
                var cuff = Primitive(PrimitiveType.Cylinder, "Cuff", hand.transform, new Vector3(0f, 0f, -0.07f), new Vector3(0.095f, 0.025f, 0.095f), m.Glove, false);
                cuff.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                foreach (var g in new[] { palm, fingers, thumb, cuff }) g.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                SetRef(visual, "greyFingers", fingers.transform);
                SetRefs(visual, "gloveRenderers", palm.GetComponent<Renderer>(), fingers.GetComponent<Renderer>(), thumb.GetComponent<Renderer>());
                SetRefs(visual, "cuffRenderers", cuff.GetComponent<Renderer>());
                return visual;
            }
            var right = Hand("RightHand", true);
            var left = Hand("LeftHand", false);

            var hands = root.AddComponent<PlayerHands>();
            SetRef(hands, "pivot", pivot);
            SetRef(hands, "right", right);
            SetRef(hands, "left", left);
            var phoneArt = ArtAsset("Prop_Phone");
            if (phoneArt != null) SetRef(hands, "phonePrefab", phoneArt);
            var noteArt = ArtAsset("Prop_CashNote");
            if (noteArt != null) SetRef(hands, "cashNotePrefab", noteArt);
            var glassArt = ArtAsset("Prop_PintGlass");
            if (glassArt != null) SetRef(hands, "glassPrefab", glassArt);
            var glassMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Materials/Greybox/Glass.mat");
            if (glassMat != null) SetRef(hands, "glassMaterial", glassMat);

            // ---- body for everyone else: the NPC rig (armless at runtime), or the greybox capsule
            var visualRoot = new GameObject("Avatar").transform;
            visualRoot.SetParent(root.transform, false);
            var model = AddNpcModel(visualRoot);

            // Bar towel over the left shoulder and a name badge (greybox until the Kit_ parts arrive).
            var towel = Primitive(PrimitiveType.Cube, "Towel", root.transform, new Vector3(-0.17f, 1.42f, 0.02f), new Vector3(0.1f, 0.42f, 0.2f), m.Towel, false);
            towel.transform.localRotation = Quaternion.Euler(0f, 0f, 8f);
            var stripe = Primitive(PrimitiveType.Cube, "Stripe", towel.transform, new Vector3(0f, -0.3f, 0f), new Vector3(1.02f, 0.12f, 1.02f), m.Glove, false);
            var badge = Primitive(PrimitiveType.Cube, "Badge", root.transform, new Vector3(0.11f, 1.38f, 0.15f), new Vector3(0.07f, 0.04f, 0.01f), m.Glove, false);

            var avatar = root.AddComponent<PlayerAvatar>();
            if (model != null) SetRef(avatar, "model", model);
            SetRef(avatar, "pivot", pivot);
            SetRef(avatar, "rightHand", right);
            SetRef(avatar, "leftHand", left);
            SetRefs(avatar, "greybox", body, visor);
            SetRefs(avatar, "colourParts", body.GetComponent<Renderer>(), stripe.GetComponent<Renderer>(), badge.GetComponent<Renderer>());
            SetRefs(avatar, "chestKit", towel.transform, badge.transform);
            var outline = PlayerOutlineMaterial();
            if (outline != null) SetRef(avatar, "outlineMaterial", outline);
        }
    }
}
