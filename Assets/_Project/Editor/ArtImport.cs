using UnityEditor;
using UnityEngine;

namespace BarOwner.EditorTools
{
    /// <summary>
    /// Import settings for the Blender exports (see the art handover), applied automatically:
    /// - Art/Characters: Humanoid rig with its own avatar, blend shapes on; the male file's clips loop with root
    ///   rotation / height / position baked into the pose (no root motion: the NavMeshAgent moves them).
    /// - Art/Props: no generated colliders (the prefabs keep their own), no animation.
    /// - Everything (look pass): the exported normals are used as they are (smooth shading with hard edges), tangents
    ///   are MikkTSpace, materials come from the FBX with their embedded textures (tiling), and smoothness/metallic are
    ///   set by material name (FBX doesn't carry them reliably).
    /// - Art/UI: PNGs import as UI sprites (full size, no mipmaps).
    /// </summary>
    public class ArtImport : AssetPostprocessor
    {
        /// <summary>
        /// New or changed UI art (a PNG, font or sound under Art/UI) is gathered into UiArt.asset straight away, so the
        /// menus, HUD and laptop pick it up on the next Play without running the pub builder.
        /// </summary>
        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            bool ui = false;
            foreach (var p in imported)
                if (p.StartsWith(UiDir + "/") && !p.EndsWith(".asset") && !p.EndsWith(".txt")) { ui = true; break; }
            if (!ui) return;
            EditorApplication.delayCall -= RefreshUiArtLater;
            EditorApplication.delayCall += RefreshUiArtLater;
        }

        /// <summary>After a code change or editor start: catch UI art that arrived before this hook existed (pass 6).</summary>
        [InitializeOnLoadMethod]
        private static void CheckUiArtOnLoad()
        {
            EditorApplication.delayCall += () =>
            {
                var art = AssetDatabase.LoadAssetAtPath<BarOwner.UI.UiArt>(UiDir + "/UiArt.asset");
                if (art == null) return;
                bool stale = (art.logo == null || !art.logo.name.Contains("PintPullers")) && AssetDatabase.FindAssets("UI_Logo_PintPullers t:Sprite", new[] { UiDir }).Length > 0
                             || art.tab == null && AssetDatabase.FindAssets("UI_Tab t:Sprite", new[] { UiDir }).Length > 0;
                if (stale) RefreshUiArtLater();
            };
        }

        private static void RefreshUiArtLater()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += RefreshUiArtLater;
                return;
            }
            GreyboxBarBuilder.RefreshUiArt();
            Debug.Log("[ArtImport] UI art changed: UiArt.asset refreshed.");
        }

        public const string CharactersDir = "Assets/_Project/Art/Characters";
        public const string PropsDir = "Assets/_Project/Art/Props";
        public const string UiDir = "Assets/_Project/Art/UI";

        /// <summary>Clips that play once (the code holds the pose for about the clip's length). Everything else loops.</summary>
        public static readonly string[] OneShotClips =
        {
            "Pool_Shoot", "Darts_Throw", "Shove", "Take_Cash", "Pay_Cash", "Plate_Up",
            // Art pass 4.
            "Laugh", "Sit_Laugh", "Cheers_Clink", "Sit_Cheers_Clink", "Wave_Bar", "Greet_Handshake", "Greet_Hug", "Pool_Chalk", "Darts_Celebrate",
        };

        private bool IsCharacter => assetPath.StartsWith(CharactersDir + "/") && assetPath.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase);
        private bool IsProp => assetPath.StartsWith(PropsDir + "/") && assetPath.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase);

        private void OnPreprocessModel()
        {
            if (assetImporter is not ModelImporter importer) return;
            if (IsCharacter || IsProp)
            {
                // Look pass: keep the exported smooth/hard-edge normals; textures tile (box-projected UVs).
                importer.importNormals = ModelImporterNormals.Import;
                importer.importTangents = ModelImporterTangents.CalculateMikk;
                importer.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            }
            if (IsCharacter)
            {
                importer.animationType = ModelImporterAnimationType.Human;
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                importer.optimizeGameObjects = false; // keep Socket_RightHand etc. as real transforms
                importer.importBlendShapes = true;
                importer.addCollider = false;
                importer.importAnimation = true;
                ResetAvatarIfNewExport(importer);
            }
            else if (IsProp)
            {
                importer.addCollider = false;
                importer.animationType = ModelImporterAnimationType.None;
                importer.importAnimation = false;
                // (The player's gloves pose with blend shapes; other props don't need them.)
                importer.importBlendShapes = assetPath.Contains("Player_Hands");
            }
        }

        private void OnPreprocessAnimation()
        {
            if (!IsCharacter || assetImporter is not ModelImporter importer) return;
            var clips = importer.defaultClipAnimations;
            if (clips == null || clips.Length == 0) return;
            // Set the clip list up the first time, and again whenever the FBX has gained or lost clips (a new art
            // pass); otherwise leave it, so tweaks made in the Inspector stick.
            if (importer.clipAnimations != null && importer.clipAnimations.Length > 0 && SameClips(importer.clipAnimations, clips)) return;
            foreach (var clip in clips)
            {
                string n = clip.name.Contains("|") ? clip.name.Substring(clip.name.LastIndexOf('|') + 1) : clip.name;
                clip.loopTime = System.Array.IndexOf(OneShotClips, n) < 0;
                clip.lockRootRotation = true;        // Root Transform Rotation: Bake Into Pose
                clip.keepOriginalOrientation = true;
                clip.lockRootHeightY = true;         // Root Transform Position (Y): Bake Into Pose, Based Upon Original
                clip.keepOriginalPositionY = true;
                clip.heightFromFeet = false;
                clip.lockRootPositionXZ = true;      // Root Transform Position (XZ): Bake Into Pose
                clip.keepOriginalPositionXZ = true;
            }
            importer.clipAnimations = clips;
        }

        private static bool SameClips(ModelImporterClipAnimation[] a, ModelImporterClipAnimation[] b)
        {
            if (a.Length != b.Length) return false;
            var names = new System.Collections.Generic.HashSet<string>();
            foreach (var c in a) names.Add(c.name);
            foreach (var c in b) if (!names.Contains(c.name)) return false;
            return true;
        }

        /// <summary>Smoothness and metallic by material name (the look pass's suggested values).</summary>
        /// <summary>Bump to make Unity re-import every model this processes (after a fix to how clips are cleaned up).</summary>
        public override uint GetVersion() => 5;

        /// <summary>
        /// A Humanoid avatar is built from the bone mapping and reference pose saved in the model's import settings,
        /// and Unity keeps that saved copy from the first import even when the FBX is replaced. When the art chat
        /// re-exports a character (a new file), throw the saved copy away so Unity maps the bones and takes the pose
        /// afresh from the new file. The file's fingerprint is kept in the importer's user data, so changes made in
        /// the Rig tab afterwards (Configure → Enforce T-Pose) stick until the next export.
        /// </summary>
        private void ResetAvatarIfNewExport(ModelImporter importer)
        {
            string stamp;
            try
            {
                using var md5 = System.Security.Cryptography.MD5.Create();
                using var stream = System.IO.File.OpenRead(assetPath);
                stamp = "fbx:" + System.BitConverter.ToString(md5.ComputeHash(stream)).Replace("-", "");
            }
            catch (System.Exception) { return; }
            if (importer.userData == stamp) return;
            var description = importer.humanDescription;
            description.human = new HumanBone[0];
            description.skeleton = new SkeletonBone[0];
            importer.humanDescription = description;
            importer.autoGenerateAvatarMappingIfUnspecified = true;
            importer.userData = stamp;
            Debug.Log($"[ArtImport] {assetPath}: new export, rebuilding its avatar from the file's rest pose.");
        }

        /// <summary>
        /// Character clips: keep only the Humanoid muscle curves. Blender keys the rig object itself (NPC_*_Rig, with
        /// its raw export scale of 100) in every action; on a Humanoid that comes through as plain Transform animation
        /// and blows the skeleton up 100× at runtime (people walking about hundreds of metres up: invisible).
        /// </summary>
        private void OnPostprocessAnimation(GameObject root, AnimationClip clip)
        {
            if (!IsCharacter) return;
            foreach (var binding in AnimationUtility.GetCurveBindings(clip))
                if (binding.type == typeof(Transform))
                    AnimationUtility.SetEditorCurve(clip, binding, null);
        }

        private void OnPostprocessMaterial(Material material)
        {
            if (!(IsCharacter || IsProp)) return;
            string n = material.name;
            bool Has(params string[] words) { foreach (var w in words) if (n.IndexOf(w, System.StringComparison.OrdinalIgnoreCase) >= 0) return true; return false; }
            float? metallic = null, smooth = null;
            if (Has("Steel", "Chrome")) { metallic = 1f; smooth = 0.6f; }
            else if (Has("Brass")) { metallic = 1f; smooth = 0.5f; }
            else if (Has("CastIron", "GrillPlate")) { metallic = 0.6f; smooth = 0.3f; }
            else if (Has("Ceramic", "Plate", "PoolBall")) smooth = 0.7f;
            else if (Has("Glass")) smooth = 0.9f;
            else if (Has("Leather", "Tolex")) smooth = 0.35f;
            else if (Has("Wood", "BarTop")) smooth = 0.3f;
            else if (Has("Fabric", "Felt", "Skin", "Hair")) smooth = 0.15f;
            if (metallic.HasValue && material.HasProperty("_Metallic")) material.SetFloat("_Metallic", metallic.Value);
            if (smooth.HasValue && material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", smooth.Value);
        }

        /// <summary>The pub's sounds (Audio/SFX): mono; short ones decompressed for instant playback, loops compressed.</summary>
        private void OnPreprocessAudio()
        {
            if (!assetPath.StartsWith("Assets/_Project/Audio/") || assetImporter is not AudioImporter audio) return;
            audio.forceToMono = true;
            var s = audio.defaultSampleSettings;
            bool loop = assetPath.Contains("_Loop");
            s.loadType = loop ? AudioClipLoadType.CompressedInMemory : AudioClipLoadType.DecompressOnLoad;
            s.compressionFormat = AudioCompressionFormat.Vorbis;
            s.quality = loop ? 0.6f : 0.8f;
            s.preloadAudioData = true;
            audio.defaultSampleSettings = s;
        }

        private void OnPreprocessTexture()
        {
            if (assetImporter is not TextureImporter tex) return;
            if (assetPath.StartsWith(UiDir + "/"))
            {
                tex.textureType = TextureImporterType.Sprite;
                tex.spriteImportMode = SpriteImportMode.Single;
                tex.mipmapEnabled = false;
                tex.alphaIsTransparency = true;
                tex.sRGBTexture = true;
                tex.maxTextureSize = 4096;
                tex.wrapMode = TextureWrapMode.Clamp;
                string file = System.IO.Path.GetFileNameWithoutExtension(assetPath);
                // 9-slices (borders from the pass-4 README): full-rect meshes so the middle stretches cleanly.
                float border = file.StartsWith("UI_Button_") ? 32f : file == "UI_Panel" ? 96f : file == "UI_Pill" ? 30f
                             : file == "UI_KeyCap" ? 28f : file == "UI_SpeechBubble" ? 48f
                             : file == "UI_Check_Box" ? 20f : file == "UI_Tab" || file == "UI_Tab_On" ? 24f : 0f;
                // (left, bottom, right, top): pass 6's slider bars only stretch along their length; the ribbon keeps its tails.
                Vector4 borders = new Vector4(border, border, border, border);
                if (file == "UI_Slider_Track" || file == "UI_Slider_Fill") borders = new Vector4(16f, 0f, 16f, 0f);
                if (file == "UI_Ribbon") borders = new Vector4(240f, 40f, 240f, 40f);
                if (borders.sqrMagnitude > 0f)
                {
                    var settings = new TextureImporterSettings();
                    tex.ReadTextureSettings(settings);
                    settings.spriteMeshType = SpriteMeshType.FullRect;
                    tex.SetTextureSettings(settings);
                    tex.spriteBorder = borders;
                }
                // The mouse pointer is a cursor texture, not a sprite.
                if (file == "UI_Cursor")
                {
                    tex.textureType = TextureImporterType.Cursor;
                    tex.isReadable = true;
                }
            }
            else if (assetPath.StartsWith("Assets/_Project/Art/Characters/") || assetPath.StartsWith("Assets/_Project/Art/Props/")
                     || assetPath.StartsWith("Assets/_Project/Art/Textures/"))
            {
                // The look-pass detail maps tile across the box-projected UVs.
                tex.sRGBTexture = true;
                tex.wrapMode = TextureWrapMode.Repeat;
            }
        }

        /// <summary>Re-import any character/prop file that came in before these settings existed.</summary>
        public static void EnsureImported()
        {
            foreach (string dir in new[] { CharactersDir, PropsDir })
            {
                if (!AssetDatabase.IsValidFolder(dir)) continue;
                foreach (string guid in AssetDatabase.FindAssets("t:Model", new[] { dir }))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    if (AssetImporter.GetAtPath(path) is not ModelImporter importer) continue;
                    bool character = path.StartsWith(CharactersDir + "/");
                    bool wrong = character
                        ? importer.animationType != ModelImporterAnimationType.Human || importer.optimizeGameObjects
                          || (importer.importAnimation && importer.defaultClipAnimations.Length > 0
                              && (importer.clipAnimations.Length == 0 || !SameClips(importer.clipAnimations, importer.defaultClipAnimations)))
                        : importer.addCollider || importer.animationType != ModelImporterAnimationType.None
                          || (path.Contains("Player_Hands") && !importer.importBlendShapes);
                    wrong |= importer.importNormals != ModelImporterNormals.Import;
                    if (wrong) AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                }
            }
        }
    }
}
