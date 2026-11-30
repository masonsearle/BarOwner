using System.IO;
using UnityEditor;
using UnityEngine;

namespace BarOwner.EditorTools
{
    /// <summary>
    /// Renders a picture of every placeable (furniture and decor prefabs) on a transparent background into
    /// Art/UI/Thumbs (Furniture_&lt;Type&gt;.png, Decor_&lt;Type&gt;.png) for the build-mode cards. Runs at the end of
    /// Build Pub Scene, or on its own from the menu; new placeables get a picture the next time it runs.
    /// </summary>
    public static class ThumbnailBuilder
    {
        public const string ThumbDir = "Assets/_Project/Art/UI/Thumbs";
        private const int Size = 256, Layer = 31;

        [MenuItem("BarOwner/Build Thumbnails", priority = 20)]
        public static void BuildAll()
        {
            if (!AssetDatabase.IsValidFolder(ThumbDir)) AssetDatabase.CreateFolder("Assets/_Project/Art/UI", "Thumbs");
            var rt = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            var camGo = new GameObject("ThumbCamera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            cam.cullingMask = 1 << Layer;
            cam.fieldOfView = 24f;
            cam.targetTexture = rt;
            cam.allowHDR = false;
            var lightGo = new GameObject("ThumbLight") { hideFlags = HideFlags.HideAndDontSave };
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.3f;
            light.color = new Color(1f, 0.95f, 0.88f);
            light.cullingMask = 1 << Layer;
            lightGo.transform.rotation = Quaternion.Euler(40f, 30f, 0f);
            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
            var written = new System.Collections.Generic.List<string>();
            try
            {
                foreach (var (folder, prefix) in new[] { ("Assets/_Project/Prefabs/Furniture", "Furniture_"), ("Assets/_Project/Prefabs/Decor", "Decor_") })
                {
                    if (!AssetDatabase.IsValidFolder(folder)) continue;
                    foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { folder }))
                    {
                        string path = AssetDatabase.GUIDToAssetPath(guid);
                        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                        if (prefab == null) continue;
                        string outPath = $"{ThumbDir}/{prefix}{prefab.name}.png";
                        if (Render(prefab, cam, rt, tex)) { File.WriteAllBytes(outPath, tex.EncodeToPNG()); written.Add(outPath); }
                    }
                }
            }
            finally
            {
                cam.targetTexture = null;
                Object.DestroyImmediate(camGo);
                Object.DestroyImmediate(lightGo);
                Object.DestroyImmediate(tex);
                rt.Release();
                Object.DestroyImmediate(rt);
            }

            AssetDatabase.Refresh();
            foreach (string path in written)
            {
                if (!(AssetImporter.GetAtPath(path) is TextureImporter ti)) continue;
                if (ti.textureType == TextureImporterType.Sprite && ti.alphaIsTransparency && !ti.mipmapEnabled) continue;
                ti.textureType = TextureImporterType.Sprite;
                ti.spriteImportMode = SpriteImportMode.Single;
                ti.alphaIsTransparency = true;
                ti.mipmapEnabled = false;
                ti.SaveAndReimport();
            }
            GreyboxBarBuilder.RefreshUiArt();
            Debug.Log($"[BarOwner] {written.Count} build-mode thumbnails rendered to {ThumbDir}.");
        }

        private static bool Render(GameObject prefab, Camera cam, RenderTexture rt, Texture2D tex)
        {
            var go = Object.Instantiate(prefab);
            go.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                go.transform.SetPositionAndRotation(new Vector3(0f, -1000f, 0f), Quaternion.identity);
                Bounds? bounds = null;
                foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Layer;
                foreach (var r in go.GetComponentsInChildren<Renderer>())
                {
                    if (!r.enabled || r is ParticleSystemRenderer) continue;
                    if (bounds == null) bounds = r.bounds; else { var b = bounds.Value; b.Encapsulate(r.bounds); bounds = b; }
                }
                if (bounds == null) return false;
                var bb = bounds.Value;
                float radius = Mathf.Max(0.05f, bb.extents.magnitude);
                float distance = radius / Mathf.Sin(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.02f;
                // Three-quarter view from the front (-Z), a little above.
                Vector3 dir = Quaternion.Euler(24f, -32f, 0f) * Vector3.back;
                cam.transform.position = bb.center + dir * distance;
                cam.transform.LookAt(bb.center);
                cam.nearClipPlane = Mathf.Max(0.01f, distance - radius * 2f);
                cam.farClipPlane = distance + radius * 2f;
                cam.Render();
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                return true;
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
