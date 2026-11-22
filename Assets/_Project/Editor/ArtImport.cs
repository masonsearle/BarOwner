using UnityEditor;
using UnityEngine;

namespace BarOwner.EditorTools
{
    /// <summary>
    /// Import settings for the Blender exports (see the art handover), applied automatically:
    /// - Art/Characters: Humanoid rig with its own avatar, blend shapes on; the male file's clips loop with root
    ///   rotation / height / position baked into the pose (no root motion: the NavMeshAgent moves them).
    /// - Art/Props: no generated colliders (the prefabs keep their own), no animation.
    /// </summary>
    public class ArtImport : AssetPostprocessor
    {
        public const string CharactersDir = "Assets/_Project/Art/Characters";
        public const string PropsDir = "Assets/_Project/Art/Props";

        /// <summary>Clips that play once (the code holds the pose for about the clip's length). Everything else loops.</summary>
        public static readonly string[] OneShotClips = { "Pool_Shoot", "Darts_Throw", "Shove" };

        private bool IsCharacter => assetPath.StartsWith(CharactersDir + "/") && assetPath.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase);
        private bool IsProp => assetPath.StartsWith(PropsDir + "/") && assetPath.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase);

        private void OnPreprocessModel()
        {
            if (assetImporter is not ModelImporter importer) return;
            if (IsCharacter)
            {
                importer.animationType = ModelImporterAnimationType.Human;
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                importer.optimizeGameObjects = false; // keep Socket_RightHand etc. as real transforms
                importer.importBlendShapes = true;
                importer.addCollider = false;
                importer.importAnimation = true;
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
            // Only set the clip list up the first time, so tweaks made in the Inspector afterwards stick.
            if (importer.clipAnimations != null && importer.clipAnimations.Length > 0) return;
            var clips = importer.defaultClipAnimations;
            if (clips == null || clips.Length == 0) return;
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
                          || (importer.importAnimation && importer.clipAnimations.Length == 0 && importer.defaultClipAnimations.Length > 0)
                        : importer.addCollider || importer.animationType != ModelImporterAnimationType.None
                          || (path.Contains("Player_Hands") && !importer.importBlendShapes);
                    if (wrong) AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                }
            }
        }
    }
}
