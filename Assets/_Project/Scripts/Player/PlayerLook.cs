using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace BarOwner.Player
{
    /// <summary>Each player's colour (gloves, outline, badge): by client id, so it's the same on every machine.</summary>
    public static class PlayerColours
    {
        private static readonly Color[] Palette =
        {
            new(1.00f, 0.55f, 0.15f), // orange (the host)
            new(0.15f, 0.75f, 0.85f), // teal
            new(0.62f, 0.38f, 0.92f), // purple
            new(0.55f, 0.85f, 0.20f), // lime
            new(0.95f, 0.35f, 0.60f), // pink
            new(1.00f, 0.85f, 0.20f), // yellow
        };

        public static Color For(ulong clientId) => Palette[(int)(clientId % (ulong)Palette.Length)];

        /// <summary>A darker shade of the colour (cuffs, trim).</summary>
        public static Color Dark(Color c) => Color.Lerp(c, Color.black, 0.45f);
    }

    /// <summary>
    /// The player outline: an extra copy of each renderer drawn with the BarOwner/PlayerOutline material (pushed out
    /// along its normals, front faces culled). Copies live under the renderer they outline, so they switch on and off
    /// with it (NpcModel's clothing parts) and skinned copies follow the same bones.
    /// </summary>
    public static class PlayerOutline
    {
        private static MaterialPropertyBlock _block;

        public static void AddTo(IEnumerable<Renderer> renderers, Material outline, Color colour, float width)
        {
            if (outline == null) return;
            _block ??= new MaterialPropertyBlock();
            foreach (var r in new List<Renderer>(renderers))
            {
                if (r == null || !r.enabled || r.name == "Outline" || r.transform.Find("Outline") != null) continue;
                GameObject go = new("Outline");
                go.layer = r.gameObject.layer;
                go.transform.SetParent(r.transform, false);
                Renderer copy;
                int submeshes;
                if (r is SkinnedMeshRenderer skinned)
                {
                    if (skinned.sharedMesh == null) { Object.Destroy(go); continue; }
                    var s = go.AddComponent<SkinnedMeshRenderer>();
                    s.sharedMesh = skinned.sharedMesh;
                    s.bones = skinned.bones;
                    s.rootBone = skinned.rootBone;
                    s.localBounds = skinned.localBounds;
                    s.updateWhenOffscreen = skinned.updateWhenOffscreen;
                    submeshes = skinned.sharedMesh.subMeshCount;
                    copy = s;
                }
                else if (r is MeshRenderer && r.TryGetComponent(out MeshFilter filter) && filter.sharedMesh != null)
                {
                    go.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                    copy = go.AddComponent<MeshRenderer>();
                    submeshes = filter.sharedMesh.subMeshCount;
                }
                else { Object.Destroy(go); continue; }

                var mats = new Material[Mathf.Max(1, submeshes)];
                for (int i = 0; i < mats.Length; i++) mats[i] = outline;
                copy.sharedMaterials = mats;
                copy.shadowCastingMode = ShadowCastingMode.Off;
                copy.receiveShadows = false;
                _block.Clear();
                _block.SetColor("_OutlineColor", colour);
                _block.SetFloat("_Width", width);
                copy.SetPropertyBlock(_block);
            }
        }
    }
}
