using BarOwner.Characters;
using UnityEngine;

namespace BarOwner.Player
{
    /// <summary>How a player's floating hand is shaped.</summary>
    public enum HandPose : byte { Relaxed, Grip, Fist, Point, Flat, Thumbs, Count }

    /// <summary>
    /// One of a player's floating gloved hands. With the art (Player_Hands.fbx) the shape comes from blend shapes
    /// Grip / Fist / Point / Flat (Relaxed = all zero), eased so poses blend. The greybox hand squashes and stretches
    /// its finger block instead. Tints the glove and cuff in the player's colour.
    /// </summary>
    public class PlayerHandVisual : MonoBehaviour
    {
        [SerializeField, Tooltip("The modelled glove (blend shapes Grip, Fist, Point, Flat). Empty = greybox.")] private SkinnedMeshRenderer art;
        [SerializeField, Tooltip("Greybox: the finger block that curls.")] private Transform greyFingers;
        [SerializeField] private Renderer[] gloveRenderers;
        [SerializeField] private Renderer[] cuffRenderers;
        [SerializeField] private float blendSpeed = 14f;

        // Art pass 4 added Hand_Thumbs (thumb out of a fist: scrolling the phone) and Hand_Count (fingers fanned
        // round a few notes). Missing ones fall back to Grip.
        private static readonly string[] Shapes = { "Grip", "Fist", "Point", "Flat", "Hand_Thumbs", "Hand_Count" };
        private readonly int[] _index = { -1, -1, -1, -1, -1, -1 };
        private readonly float[] _weight = new float[6];
        private HandPose _pose;
        private Vector3 _fingerScale = Vector3.one;

        public HandPose Pose => _pose;

        private void Awake()
        {
            if (art != null && art.sharedMesh != null)
                for (int i = 0; i < Shapes.Length; i++)
                {
                    _index[i] = art.sharedMesh.GetBlendShapeIndex(Shapes[i]);
                    if (_index[i] < 0)
                        for (int k = 0; k < art.sharedMesh.blendShapeCount; k++)
                            if (art.sharedMesh.GetBlendShapeName(k).EndsWith(Shapes[i])) { _index[i] = k; break; }
                }
            if (greyFingers != null) _fingerScale = greyFingers.localScale;
        }

        public void SetPose(HandPose pose) => _pose = pose;

        public void SetColour(Color glove, Color cuff)
        {
            // The art's glove and cuff are slots on one mesh; the greybox ones are separate renderers.
            if (art != null) { ArtTint.Tint(art, glove, "Glove"); ArtTint.Tint(art, cuff, "Cuff"); }
            if (gloveRenderers != null)
                foreach (var r in gloveRenderers)
                {
                    if (r == null || r == art) continue;
                    // A modelled glove as a plain mesh: glove and cuff slots by name.
                    if (r.sharedMaterials.Length > 1) { ArtTint.Tint(r, glove, "Glove"); ArtTint.Tint(r, cuff, "Cuff"); }
                    else ArtTint.Tint(r, glove);
                }
            if (cuffRenderers != null) foreach (var r in cuffRenderers) ArtTint.Tint(r, cuff);
        }

        private void LateUpdate()
        {
            float k = 1f - Mathf.Exp(-blendSpeed * Time.deltaTime);
            int pose = (int)_pose;
            if (pose >= 5 && _index[pose - 1] < 0 && art != null) pose = (int)HandPose.Grip;
            for (int i = 0; i < Shapes.Length; i++)
            {
                float want = pose == i + 1 ? 100f : 0f;
                _weight[i] = Mathf.Lerp(_weight[i], want, k);
                if (art != null && _index[i] >= 0) art.SetBlendShapeWeight(_index[i], _weight[i]);
            }
            if (greyFingers != null)
            {
                // Greybox: curl = shorter, fatter finger block; point/flat = longer.
                float curl = (_weight[0] * 0.45f + _weight[1] * 0.6f) / 100f;
                float stretch = (_weight[2] * 0.2f + _weight[3] * 0.15f) / 100f;
                greyFingers.localScale = Vector3.Scale(_fingerScale, new Vector3(1f, 1f + curl * 0.4f, 1f - curl + stretch));
            }
        }
    }
}
