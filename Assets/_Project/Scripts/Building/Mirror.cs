using BarOwner.Player;
using UnityEngine;

namespace BarOwner.Building
{
    /// <summary>
    /// A full-length mirror: a camera behind the glass looks out of it and its picture is shown flipped left to
    /// right, so you can see yourself (it also sees your own body, which your first-person camera doesn't draw).
    /// Only renders while you're close enough to see it. Local to each player.
    /// </summary>
    public class Mirror : MonoBehaviour
    {
        [SerializeField] private Camera mirrorCamera;
        [SerializeField] private Renderer glass;
        [SerializeField] private Vector2Int resolution = new(384, 640);
        [SerializeField] private float activeRange = 12f;

        private RenderTexture _texture;
        private Material _material;

        private void Awake()
        {
            _texture = new RenderTexture(resolution.x, resolution.y, 24) { name = "MirrorTexture" };
            mirrorCamera.targetTexture = _texture;
            mirrorCamera.enabled = false;
            // Sees everything, your own body included.
            mirrorCamera.cullingMask = ~0;

            _material = new Material(glass.sharedMaterial);
            _material.mainTexture = _texture;
            if (_material.HasProperty("_BaseMap"))
            {
                _material.SetTexture("_BaseMap", _texture);
                _material.SetTextureScale("_BaseMap", new Vector2(-1f, 1f)); // a mirror flips left and right
                _material.SetTextureOffset("_BaseMap", new Vector2(1f, 0f));
            }
            _material.mainTextureScale = new Vector2(-1f, 1f);
            _material.mainTextureOffset = new Vector2(1f, 0f);
            glass.sharedMaterial = _material;
        }

        private void OnDestroy()
        {
            if (_texture != null) { _texture.Release(); Destroy(_texture); }
            if (_material != null) Destroy(_material);
        }

        private void LateUpdate()
        {
            var me = PlayerMotor.LocalPlayer;
            bool near = me != null && (me.transform.position - transform.position).sqrMagnitude < activeRange * activeRange;
            if (mirrorCamera.enabled != near) mirrorCamera.enabled = near;
            if (!near) return;

            // Aim the camera at where your reflection would be, so the view shifts as you move like a real mirror.
            Vector3 normal = transform.forward;
            Vector3 eye = me.Camera != null ? me.Camera.transform.position : me.transform.position + Vector3.up * 1.6f;
            Vector3 toEye = eye - mirrorCamera.transform.position;
            Vector3 reflected = Vector3.Reflect(-toEye, normal);
            Vector3 look = Vector3.Slerp(normal, reflected.normalized, 0.8f);
            if (Vector3.Dot(look, normal) < 0.2f) look = normal;
            mirrorCamera.transform.rotation = Quaternion.LookRotation(look, Vector3.up);
        }
    }
}
