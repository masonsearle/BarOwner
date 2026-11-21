using BarOwner.Events;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace BarOwner.EditorTools
{
    /// <summary>
    /// Theme nights (M7 phase 2): the band member prefab, the four shows on the EventSchedule object, the floating
    /// show board, and the karaoke lanes in the HUD. Greybox; see claude/Handover_Code_to_Art.md for the art.
    /// </summary>
    public static partial class GreyboxBarBuilder
    {
        private static GameObject _performerPrefab;

        /// <summary>A band member: the rigged character (or a capsule) plus a greybox mic, guitar, bass and drum kit.</summary>
        private static GameObject BuildPerformerPrefab(Palette m)
        {
            var root = new GameObject("Performer");
            var capsule = root.AddComponent<CapsuleCollider>();
            capsule.center = new Vector3(0f, 0.85f, 0f);
            capsule.radius = 0.28f;
            capsule.height = 1.7f;
            root.AddComponent<NetworkObject>();

            var visual = new GameObject("Visual").transform;
            visual.SetParent(root.transform, false);
            var model = AddNpcModel(visual);
            var placeholder = new GameObject("Placeholder");
            placeholder.transform.SetParent(root.transform, false);
            Primitive(PrimitiveType.Capsule, "Body", placeholder.transform, new Vector3(0f, 0.85f, 0f), new Vector3(0.56f, 0.85f, 0.56f), m.Dark, keepCollider: false);
            Primitive(PrimitiveType.Sphere, "Head", placeholder.transform, new Vector3(0f, 1.78f, 0f), new Vector3(0.32f, 0.32f, 0.32f), m.Skin, keepCollider: false);

            // Characters face +Z (towards the audience when spawned looking at them).
            var mic = new GameObject("Mic");
            mic.transform.SetParent(root.transform, false);
            Primitive(PrimitiveType.Cylinder, "Base", mic.transform, new Vector3(0f, 0.02f, 0.4f), new Vector3(0.3f, 0.02f, 0.3f), m.Dark, false);
            Primitive(PrimitiveType.Cylinder, "Pole", mic.transform, new Vector3(0f, 0.78f, 0.4f), new Vector3(0.03f, 0.75f, 0.03f), m.Metal, false);
            Primitive(PrimitiveType.Sphere, "Head", mic.transform, new Vector3(0f, 1.55f, 0.33f), new Vector3(0.09f, 0.09f, 0.09f), m.Dark, false);

            GameObject Guitar(string name, Material body, float length)
            {
                var g = new GameObject(name);
                g.transform.SetParent(root.transform, false);
                g.transform.localPosition = new Vector3(0f, 1.0f, 0.22f);
                g.transform.localRotation = Quaternion.Euler(0f, 0f, 60f);
                Primitive(PrimitiveType.Cube, "Body", g.transform, new Vector3(-0.1f, 0f, 0f), new Vector3(0.38f, 0.3f, 0.06f), body, false);
                Primitive(PrimitiveType.Cube, "Neck", g.transform, new Vector3(length * 0.5f, 0f, 0f), new Vector3(length, 0.05f, 0.03f), m.WoodDark, false);
                return g;
            }
            var guitar = Guitar("Guitar", m.Hazard, 0.55f);
            var bass = Guitar("Bass", m.Customer, 0.7f);

            var drums = new GameObject("DrumKit");
            drums.transform.SetParent(root.transform, false);
            Primitive(PrimitiveType.Cylinder, "Stool", drums.transform, new Vector3(0f, 0.25f, -0.15f), new Vector3(0.35f, 0.25f, 0.35f), m.Dark, false);
            Primitive(PrimitiveType.Cylinder, "Kick", drums.transform, new Vector3(0f, 0.3f, 0.6f), new Vector3(0.55f, 0.18f, 0.55f), m.Foam, false)
                .transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            Primitive(PrimitiveType.Cylinder, "Snare", drums.transform, new Vector3(-0.3f, 0.6f, 0.35f), new Vector3(0.35f, 0.08f, 0.35f), m.Metal, false);
            Primitive(PrimitiveType.Cylinder, "Tom", drums.transform, new Vector3(0.15f, 0.75f, 0.5f), new Vector3(0.28f, 0.1f, 0.28f), m.Metal, false);
            Primitive(PrimitiveType.Cylinder, "Cymbal", drums.transform, new Vector3(0.5f, 1.05f, 0.4f), new Vector3(0.45f, 0.005f, 0.45f), m.Brass, false);
            Primitive(PrimitiveType.Cylinder, "CymbalStand", drums.transform, new Vector3(0.5f, 0.52f, 0.4f), new Vector3(0.02f, 0.52f, 0.02f), m.Metal, false);

            // Art pass 2: the modelled kit, placed where the clips expect it.
            // Mic: 0.45 m in front of the singer, turned round so the mic points back at them (stands face -Z).
            ArtSkin(mic.transform, "Prop_MicStand", new Vector3(0f, 0f, 0.45f), 180f);
            // Guitar / bass: modelled in the worn pose; origin at performer (0, 1.0, 0.20), no tilt.
            foreach (var (holder, prop) in new[] { (guitar, "Prop_Guitar"), (bass, "Prop_Bass") })
            {
                if (!HasArt(prop)) continue;
                holder.transform.localPosition = new Vector3(0f, 1.0f, 0.20f);
                holder.transform.localRotation = Quaternion.identity;
                for (int i = holder.transform.childCount - 1; i >= 0; i--) Object.DestroyImmediate(holder.transform.GetChild(i).gameObject);
                ArtSkin(holder.transform, prop, Vector3.zero, 0f);
            }
            // Drum kit: its stool is at its origin, which is the drummer's root.
            if (HasArt("Prop_DrumKit"))
            {
                for (int i = drums.transform.childCount - 1; i >= 0; i--) Object.DestroyImmediate(drums.transform.GetChild(i).gameObject);
                ArtSkin(drums.transform, "Prop_DrumKit", Vector3.zero, 0f);
            }

            var performer = root.AddComponent<Performer>();
            SetRef(performer, "model", model);
            SetRef(performer, "mic", mic);
            SetRef(performer, "guitar", guitar);
            SetRef(performer, "bass", bass);
            SetRef(performer, "drumKit", drums);
            SetRef(performer, "placeholderBody", placeholder);

            var prefab = PrefabUtility.SaveAsPrefabAsset(root, $"{PrefabDir}/Performer.prefab");
            Object.DestroyImmediate(root);
            return prefab;
        }

        /// <summary>The four shows on the EventSchedule object, and the floating board over tonight's stage.</summary>
        private static void BuildShows(GameObject scheduler, EventSchedule schedule)
        {
            scheduler.AddComponent<QuizNight>();
            scheduler.AddComponent<KaraokeNight>();
            var band = scheduler.AddComponent<LiveMusicNight>();
            SetRef(band, "performerPrefab", _performerPrefab);
            scheduler.AddComponent<SportsNight>();

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var board = WorldCanvas("ShowBoard", scheduler.transform, Vector3.zero, new Vector2(1000f, 300f), 0.0035f);
            var bg = UiElement<Image>("Background", board, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1000f, 300f));
            bg.color = new Color(0.03f, 0.03f, 0.05f, 0.78f);
            var text = UiElement<Text>("Text", board, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(960f, 280f));
            text.font = font;
            text.fontSize = 40;
            text.alignment = TextAnchor.MiddleCenter;
            text.supportRichText = true;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.color = new Color(1f, 0.93f, 0.7f);
            text.gameObject.AddComponent<Outline>().effectColor = Color.black;
            board.gameObject.SetActive(false);
            SetRef(schedule, "showBoard", board.gameObject);
            SetRef(schedule, "showBoardText", text);
        }

        /// <summary>The karaoke note lanes, centred on the HUD canvas (they build themselves and hide at start).</summary>
        private static void BuildKaraokeLanes(Transform canvas, Font font)
        {
            var go = new GameObject("KaraokeLanes", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(canvas, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(0f, -20f);
            rt.sizeDelta = new Vector2(440f, 520f);
            var lanes = go.AddComponent<KaraokeLanes>();
            SetRef(lanes, "font", font);
        }
    }
}
