using BarOwner.Audio;
using UnityEngine;

namespace BarOwner.Decor
{
    /// <summary>
    /// A real fire: a warm point light that flickers (two noise layers, like flames), the embers and flame meshes
    /// breathing brighter and dimmer with it, and a crackle you hear up close.
    /// </summary>
    public class FireplaceFire : MonoBehaviour
    {
        [SerializeField] private Light fireLight;
        [SerializeField, Tooltip("Renderers with the emissive Prop_Ember / Prop_Flame materials.")] private Renderer[] glowing;
        [SerializeField] private float baseIntensity = 2.4f;

        private MaterialPropertyBlock _block;
        private Color[] _baseEmission;
        private float _seed;
        private AudioSource _crackle;
        private static readonly int Emission = Shader.PropertyToID("_EmissionColor");

        private void Start()
        {
            _seed = Random.value * 100f;
            _block = new MaterialPropertyBlock();
            if (glowing != null)
            {
                _baseEmission = new Color[glowing.Length];
                for (int i = 0; i < glowing.Length; i++)
                {
                    var mat = glowing[i] != null ? glowing[i].sharedMaterial : null;
                    _baseEmission[i] = mat != null && mat.HasProperty(Emission) ? mat.GetColor(Emission) : new Color(1f, 0.45f, 0.1f);
                    if (_baseEmission[i].maxColorComponent < 0.05f) _baseEmission[i] = new Color(1.6f, 0.6f, 0.15f);
                }
            }
            _crackle = Sfx.Loop(Sfx.FireLoop, transform, 0.55f, 9f);
            if (_crackle != null) { _crackle.minDistance = 1.2f; _crackle.Play(); }
        }

        private void Update()
        {
            float t = Time.time + _seed;
            float flicker = 0.75f + 0.18f * Mathf.PerlinNoise(t * 3.1f, 0.3f) + 0.12f * Mathf.PerlinNoise(t * 11f, 1.7f);
            if (fireLight != null)
            {
                fireLight.intensity = baseIntensity * flicker;
                fireLight.transform.localPosition = new Vector3((Mathf.PerlinNoise(t * 2f, 5f) - 0.5f) * 0.06f, fireLight.transform.localPosition.y, fireLight.transform.localPosition.z);
            }
            if (glowing == null || _baseEmission == null) return;
            for (int i = 0; i < glowing.Length; i++)
            {
                if (glowing[i] == null) continue;
                glowing[i].GetPropertyBlock(_block);
                _block.SetColor(Emission, _baseEmission[i] * (0.7f + 0.6f * (flicker - 0.75f) / 0.3f));
                glowing[i].SetPropertyBlock(_block);
            }
        }
    }
}
