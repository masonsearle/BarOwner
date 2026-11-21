using System.Collections.Generic;
using System.Linq;
using BarOwner.Kitchen;
using UnityEditor;
using UnityEngine;

namespace BarOwner.EditorTools
{
    /// <summary>
    /// Art pass 2 (claude/Handover_Art_Pass2_Delivery.md): swapping the greybox looks for the Blender props. The
    /// greybox stays in the prefab with its renderers turned off (colliders and anything code moves keep working),
    /// and the art goes on top. Every swap falls back to the greybox when the FBX isn't in Art/Props.
    /// </summary>
    public static partial class GreyboxBarBuilder
    {
        private static Dictionary<string, Material> _artMaterials;

        /// <summary>Art materials swapped for the project's own: glass for glass, the wall finish for wallpaper.</summary>
        private static void PrepareArtMaterials(Palette m)
        {
            _artMaterials = new Dictionary<string, Material>
            {
                ["Prop_Glass"] = m.WindowGlass,
                ["Prop_Wallpaper"] = m.Wallpaper,
            };
        }

        private static GameObject ArtAsset(string name) => AssetDatabase.LoadAssetAtPath<GameObject>($"{ArtImport.PropsDir}/{name}.fbx");

        private static bool HasArt(string name) => ArtAsset(name) != null;

        private static void RemapArtMaterials(GameObject art)
        {
            if (_artMaterials == null) return;
            foreach (var r in art.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null) continue;
                    string n = mats[i].name;
                    foreach (var kv in _artMaterials)
                        if (n == kv.Key || n.StartsWith(kv.Key + ".") || n.StartsWith(kv.Key + " "))
                        {
                            if (kv.Value != null) { mats[i] = kv.Value; changed = true; }
                            break;
                        }
                }
                if (changed) r.sharedMaterials = mats;
                if (r.sharedMaterials.Any(x => x == _artMaterials["Prop_Glass"])) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        /// <summary>
        /// Turn off the greybox renderers under <paramref name="root"/>: all of them, or only those on (or under)
        /// children with one of these names. Line and particle renderers are left alone.
        /// </summary>
        private static void HideGreybox(Transform root, params string[] names)
        {
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r is LineRenderer || r is ParticleSystemRenderer) continue;
                if (names.Length == 0) { r.enabled = false; continue; }
                for (var t = r.transform; t != null; t = t.parent)
                {
                    if (names.Contains(t.name) || names.Any(n => n.EndsWith("*") && t.name.StartsWith(n.TrimEnd('*')))) { r.enabled = false; break; }
                    if (t == root) break;
                }
            }
        }

        /// <summary>
        /// Put the art prop <paramref name="prop"/> under <paramref name="parent"/> (position in real metres, whatever
        /// the parent's scale), after hiding the named greybox children (all of them if none are named). Returns the
        /// prop, or null (and hides nothing) when the art isn't in the project.
        /// </summary>
        private static GameObject ArtSkin(Transform parent, string prop, Vector3 position, float yaw, params string[] hide)
        {
            var asset = ArtAsset(prop);
            if (asset == null) return null;
            HideGreybox(parent, hide);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            go.name = prop;
            go.transform.SetParent(parent, false);
            Vector3 s = parent.lossyScale;
            go.transform.localPosition = new Vector3(position.x / s.x, position.y / s.y, position.z / s.z);
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            go.transform.localScale = Vector3.Scale(go.transform.localScale, new Vector3(1f / s.x, 1f / s.y, 1f / s.z));
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            RemapArtMaterials(go);
            return go;
        }

        private static GameObject ArtSkin(GameObject root, string prop, params string[] hide) => ArtSkin(root.transform, prop, Vector3.zero, 0f, hide);

        /// <summary>
        /// Slide a wall-mounted prop along Z so its front-most point sits at <paramref name="frontZ"/> in the root's
        /// space: the code draws text and buttons just in front of where the greybox board was.
        /// </summary>
        private static void AlignFront(GameObject art, Transform root, float frontZ)
        {
            if (art == null) return;
            var renderers = art.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return;
            float max = float.MinValue;
            foreach (var r in renderers)
            {
                var b = r.bounds;
                foreach (var corner in new[] { b.min, b.max, new Vector3(b.min.x, b.min.y, b.max.z), new Vector3(b.max.x, b.max.y, b.min.z) })
                    max = Mathf.Max(max, root.InverseTransformPoint(corner).z);
            }
            if (max == float.MinValue) return;
            art.transform.localPosition += new Vector3(0f, 0f, frontZ - max);
        }

        private static Transform ArtChild(GameObject art, string name) => art == null ? null : FindChildDeep(art.transform, name);

        /// <summary>
        /// A plate of food: Prop_Plate plus the four modelled dishes (one shown at a time) on <paramref name="plate"/>,
        /// hiding the greybox dish; the greybox heap stays as the fallback (raw portions, missing models).
        /// </summary>
        private static DishVisual BuildDishVisual(Transform plate, GameObject greyDish, Renderer greyFood)
        {
            if (ArtSkin(plate, "Prop_Plate", new Vector3(0f, -0.006f, 0f), 0f, greyDish.name) == null) return null;
            var dishes = new GameObject[System.Enum.GetValues(typeof(DishType)).Length];
            foreach (DishType dish in System.Enum.GetValues(typeof(DishType)))
            {
                if (dish == DishType.None) continue;
                var go = ArtSkin(plate, $"Prop_Food_{dish}", new Vector3(0f, -0.006f, 0f), 0f, "__nothing__");
                if (go == null) continue;
                foreach (var r in go.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                go.SetActive(false);
                dishes[(int)dish] = go;
            }
            var visual = plate.gameObject.AddComponent<DishVisual>();
            SetRefs(visual, "dishes", dishes.Cast<Object>().ToArray());
            SetRef(visual, "fallback", greyFood);
            return visual;
        }
    }
}
