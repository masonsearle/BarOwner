using UnityEngine;

namespace BarOwner.Characters
{
    /// <summary>
    /// Per-instance colour for the art's tintable materials. Greybox shapes have one material (tint the lot); art
    /// meshes often have several (a pool ball's colour plus its white stripe, a raw tray's steel plus the food), so
    /// only the slots whose material name contains <c>slot</c> are tinted.
    /// </summary>
    public static class ArtTint
    {
        private static MaterialPropertyBlock _block;

        public static void Tint(Renderer r, Color colour, string slot = null)
        {
            if (r == null) return;
            _block ??= new MaterialPropertyBlock();
            var mats = r.sharedMaterials;
            bool any = false;
            if (!string.IsNullOrEmpty(slot) && mats.Length > 0)
            {
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null || !mats[i].name.Contains(slot)) continue;
                    r.GetPropertyBlock(_block, i);
                    _block.SetColor("_BaseColor", colour);
                    _block.SetColor("_Color", colour);
                    r.SetPropertyBlock(_block, i);
                    any = true;
                }
            }
            if (any) return;
            r.GetPropertyBlock(_block);
            _block.SetColor("_BaseColor", colour);
            _block.SetColor("_Color", colour);
            r.SetPropertyBlock(_block);
        }
    }
}
