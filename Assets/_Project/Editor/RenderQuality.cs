using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace BarOwner.EditorTools
{
    /// <summary>
    /// Render settings tuned for a pub interior (run by Build Pub Scene, or on its own from the menu):
    /// - sun shadows only as far as you can see out of the windows (25 m, 2 cascades, medium soft shadows)
    ///   instead of the template's open-world 50 m / 4 cascades / high;
    /// - Screen Space Ambient Occlusion on the renderer, so furniture, bar fittings and people sit in the room
    ///   instead of floating (the low-poly look needs the contact shadows).
    /// Both go on the render pipeline asset the PC quality level uses.
    /// </summary>
    public static class RenderQuality
    {
        [MenuItem("BarOwner/Apply Render Quality Settings", priority = 20)]
        public static void Apply()
        {
            var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset
                        ?? GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
            if (asset == null)
            {
                Debug.LogWarning("[RenderQuality] No URP asset in use; skipped.");
                return;
            }

            // Shadows: an interior doesn't need open-world shadow distances.
            var so = new SerializedObject(asset);
            SetFloat(so, "m_ShadowDistance", 25f);
            SetInt(so, "m_ShadowCascadeCount", 2);
            SetInt(so, "m_SoftShadowQuality", 2); // Medium
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);

            // SSAO on every renderer the asset uses.
            var list = so.FindProperty("m_RendererDataList");
            if (list != null)
                for (int i = 0; i < list.arraySize; i++)
                    if (list.GetArrayElementAtIndex(i).objectReferenceValue is ScriptableRendererData data)
                        AddAmbientOcclusion(data);

            AssetDatabase.SaveAssets();
            Debug.Log($"[RenderQuality] Applied to {asset.name}: shadows 25 m / 2 cascades, SSAO on.");
        }

        private static void AddAmbientOcclusion(ScriptableRendererData data)
        {
            var feature = data.rendererFeatures.FirstOrDefault(f => f != null && f.GetType().Name == "ScreenSpaceAmbientOcclusion");
            if (feature == null)
            {
                // The SSAO feature's class isn't public, so find it by name (it's in the URP runtime assembly).
                Type type = TypeCache.GetTypesDerivedFrom<ScriptableRendererFeature>().FirstOrDefault(t => t.Name == "ScreenSpaceAmbientOcclusion");
                if (type == null)
                {
                    Debug.LogWarning($"[RenderQuality] Couldn't find URP's SSAO feature. Add it by hand: select {data.name}, Add Renderer Feature → Screen Space Ambient Occlusion.");
                    return;
                }
                feature = (ScriptableRendererFeature)ScriptableObject.CreateInstance(type);
                feature.name = "ScreenSpaceAmbientOcclusion";
                AssetDatabase.AddObjectToAsset(feature, data);
                AssetDatabase.SaveAssets();

                // Register it the way the renderer's inspector does: the feature list plus its local file id.
                var dso = new SerializedObject(data);
                var features = dso.FindProperty("m_RendererFeatures");
                var map = dso.FindProperty("m_RendererFeatureMap");
                if (features == null || map == null || !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long localId))
                {
                    Debug.LogWarning($"[RenderQuality] Couldn't register SSAO on {data.name}. Add it by hand: Add Renderer Feature → Screen Space Ambient Occlusion.");
                    UnityEngine.Object.DestroyImmediate(feature, true);
                    return;
                }
                features.arraySize++;
                features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = feature;
                map.arraySize++;
                map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
                dso.ApplyModifiedPropertiesWithoutUndo();
            }

            // Soft, warm-room AO: noticeable in corners and under furniture without going grubby.
            var fso = new SerializedObject(feature);
            SetFloat(fso, "m_Settings.Intensity", 1.1f);
            SetFloat(fso, "m_Settings.Radius", 0.35f);
            SetFloat(fso, "m_Settings.DirectLightingStrength", 0.2f);
            SetFloat(fso, "m_Settings.Falloff", 25f);
            SetBool(fso, "m_Settings.Downsample", false);
            SetBool(fso, "m_Settings.AfterOpaque", false);
            fso.ApplyModifiedPropertiesWithoutUndo();
            feature.SetActive(true);
            EditorUtility.SetDirty(feature);
            EditorUtility.SetDirty(data);
        }

        private static void SetFloat(SerializedObject so, string path, float v) { var p = so.FindProperty(path); if (p != null) p.floatValue = v; }
        private static void SetInt(SerializedObject so, string path, int v)
        {
            var p = so.FindProperty(path);
            if (p == null) return;
            if (p.propertyType == SerializedPropertyType.Enum) p.enumValueIndex = Mathf.Clamp(v, 0, p.enumNames.Length - 1);
            else p.intValue = v;
        }
        private static void SetBool(SerializedObject so, string path, bool v) { var p = so.FindProperty(path); if (p != null) p.boolValue = v; }
    }
}
