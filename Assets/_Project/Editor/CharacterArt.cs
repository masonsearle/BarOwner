using System.Linq;
using BarOwner.Characters;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace BarOwner.EditorTools
{
    /// <summary>
    /// The Blender art (Art/Characters, Art/Props; see claude/Handover_NPC_Art_Integration.md) plugged into the
    /// generated prefabs. Everything falls back to the old greybox shapes when a file is missing.
    /// </summary>
    public static partial class GreyboxBarBuilder
    {
        private const string MaleModelPath = ArtImport.CharactersDir + "/NPC_Male.fbx";
        private const string FemaleModelPath = ArtImport.CharactersDir + "/NPC_Female.fbx";
        private const string NpcControllerPath = ArtImport.CharactersDir + "/NPC.controller";

        private static RuntimeAnimatorController _npcController;

        /// <summary>Fix import settings and (re)build NPC.controller from the male file's clips.</summary>
        private static void PrepareCharacterArt()
        {
            ArtImport.EnsureImported();
            _npcController = null;
            if (AssetDatabase.LoadAssetAtPath<GameObject>(MaleModelPath) == null) return;

            var clips = AssetDatabase.LoadAllAssetsAtPath(MaleModelPath).OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__")).ToArray();
            AnimationClip Clip(string name) => clips.FirstOrDefault(c => c.name == name)
                                               ?? clips.FirstOrDefault(c => c.name.EndsWith("|" + name) || c.name.EndsWith(name));

            if (AssetDatabase.LoadAssetAtPath<Object>(NpcControllerPath) != null) AssetDatabase.DeleteAsset(NpcControllerPath);
            var controller = AnimatorController.CreateAnimatorControllerAtPath(NpcControllerPath);
            // The handover's parameters (NpcModel also sets them); states are switched by NpcModel with cross-fades.
            controller.AddParameter("Speed", AnimatorControllerParameterType.Float);
            controller.AddParameter(new AnimatorControllerParameter { name = "WalkSpeed", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            controller.AddParameter("Holding", AnimatorControllerParameterType.Bool);
            controller.AddParameter("Seated", AnimatorControllerParameterType.Bool);
            controller.AddParameter("Stool", AnimatorControllerParameterType.Bool);
            controller.AddParameter("Pouring", AnimatorControllerParameterType.Bool);

            var machine = controller.layers[0].stateMachine;
            string[] names =
            {
                NpcModel.StandIdle, NpcModel.StandHoldPint, NpcModel.StandCarryPint, NpcModel.Walk, NpcModel.WalkCarryPint,
                NpcModel.SitIdle, NpcModel.SitDrink, NpcModel.SitStoolIdle, NpcModel.SitStoolDrink, NpcModel.PourLoop,
            };
            for (int i = 0; i < names.Length; i++)
            {
                var clip = Clip(names[i]);
                if (clip == null) { Debug.LogWarning($"[Art] NPC_Male.fbx has no clip called {names[i]}"); continue; }
                var state = machine.AddState(names[i], new Vector3(260f, 60f * i, 0f));
                state.motion = clip;
                if (names[i] == NpcModel.Walk || names[i] == NpcModel.WalkCarryPint)
                {
                    state.speedParameterActive = true;
                    state.speedParameter = "WalkSpeed";
                }
                if (names[i] == NpcModel.StandIdle) machine.defaultState = state;
            }
            // Every other clip in the file becomes a state too (named after the clip), so new animations from the art
            // chat (Pool_Aim, Cheer, Cook_Loop...) are there for NpcModel.SetOverride without touching this code.
            int extra = 0;
            foreach (var clip in clips)
            {
                string stateName = clip.name.Contains("|") ? clip.name.Substring(clip.name.LastIndexOf('|') + 1) : clip.name;
                if (System.Array.IndexOf(names, stateName) >= 0) continue;
                bool exists = false;
                foreach (var s in machine.states) if (s.state.name == stateName) { exists = true; break; }
                if (exists) continue;
                var state = machine.AddState(stateName, new Vector3(560f, 60f * extra++, 0f));
                state.motion = clip;
                // Walking variants play at the speed they're actually moving, like Walk.
                if (stateName.Contains("Walk") || stateName == "Escort")
                {
                    state.speedParameterActive = true;
                    state.speedParameter = "WalkSpeed";
                }
            }
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            _npcController = controller;
        }

        /// <summary>
        /// Both rigged bodies under <paramref name="visual"/> (only one shown at runtime), with the shared controller.
        /// Null when the art isn't in the project.
        /// </summary>
        private static NpcModel AddNpcModel(Transform visual)
        {
            var maleAsset = AssetDatabase.LoadAssetAtPath<GameObject>(MaleModelPath);
            var femaleAsset = AssetDatabase.LoadAssetAtPath<GameObject>(FemaleModelPath);
            if (maleAsset == null && femaleAsset == null) return null;

            GameObject Body(GameObject asset, string modelPath)
            {
                if (asset == null) return null;
                var go = (GameObject)PrefabUtility.InstantiatePrefab(asset);
                go.transform.SetParent(visual, false);
                go.transform.localPosition = Vector3.zero;
                foreach (var c in go.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
                var animator = go.GetComponent<Animator>();
                if (animator == null) animator = go.AddComponent<Animator>();
                if (animator.avatar == null)
                    animator.avatar = AssetDatabase.LoadAllAssetsAtPath(modelPath).OfType<Avatar>().FirstOrDefault();
                animator.runtimeAnimatorController = _npcController;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    smr.updateWhenOffscreen = false;
                    smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                }
                if (animator.avatar == null || !animator.avatar.isHuman)
                    Debug.LogWarning($"[Art] {modelPath} has no valid Humanoid avatar: check its Rig tab (Humanoid, Create From This Model).");
                return go;
            }

            var male = Body(maleAsset, MaleModelPath);
            var female = Body(femaleAsset, FemaleModelPath);
            if (female != null) female.SetActive(false);

            var model = visual.gameObject.AddComponent<NpcModel>();
            SetRef(model, "male", male);
            SetRef(model, "female", female);
            return model;
        }

        /// <summary>
        /// Make a unit-cylinder glass (scale 0.085, 0.075, 0.085: the maths PintGlass uses for its liquid) look like
        /// the modelled nonic glass: hide the cylinder, add Prop_PintGlass at the inverse scale. Returns its renderer.
        /// </summary>
        private static Renderer ArtGlassLook(GameObject cylinderGlass, Material glassMat)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(ArtImport.PropsDir + "/Prop_PintGlass.fbx");
            if (asset == null) return cylinderGlass.GetComponent<Renderer>();
            var root = cylinderGlass.transform;
            var visual = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            visual.name = "GlassVisual";
            visual.transform.SetParent(root, false);
            visual.transform.localPosition = Vector3.zero;
            Vector3 s = root.lossyScale; // undo whatever scale the cylinder ends up with (it may sit on a scaled tray)
            visual.transform.localScale = Vector3.Scale(visual.transform.localScale, new Vector3(1f / s.x, 1f / s.y, 1f / s.z));
            foreach (var c in visual.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
            Renderer first = null;
            foreach (var r in visual.GetComponentsInChildren<Renderer>())
            {
                r.sharedMaterials = Enumerable.Repeat(glassMat, r.sharedMaterials.Length).ToArray();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                first ??= r;
            }
            var own = cylinderGlass.GetComponent<Renderer>();
            if (own != null) own.enabled = false;
            return first != null ? first : own;
        }

        /// <summary>The highball look for a glass (hidden until a mixed drink goes in), or null if the art's missing.</summary>
        private static GameObject ArtHighballLook(GameObject cylinderGlass, Material glassMat)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(ArtImport.PropsDir + "/Prop_HighballGlass.fbx");
            if (asset == null) return null;
            var root = cylinderGlass.transform;
            var visual = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            visual.name = "HighballVisual";
            visual.transform.SetParent(root, false);
            visual.transform.localPosition = Vector3.zero;
            Vector3 s = root.lossyScale;
            visual.transform.localScale = Vector3.Scale(visual.transform.localScale, new Vector3(1f / s.x, 1f / s.y, 1f / s.z));
            foreach (var c in visual.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
            foreach (var r in visual.GetComponentsInChildren<Renderer>())
            {
                r.sharedMaterials = Enumerable.Repeat(glassMat, r.sharedMaterials.Length).ToArray();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            visual.SetActive(false);
            return visual;
        }

        /// <summary>A prop from Art/Props under <paramref name="parent"/> at a local position (its own rotation kept). Null if missing.</summary>
        private static GameObject ArtProp(Transform parent, string name, Vector3 localPosition)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"{ArtImport.PropsDir}/{name}.fbx");
            if (asset == null) return null;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            foreach (var c in go.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
            RemapArtMaterials(go);
            return go;
        }

        private static Transform FindChildDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform child in root)
            {
                var found = FindChildDeep(child, name);
                if (found != null) return found;
            }
            return null;
        }
    }
}
