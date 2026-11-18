using UnityEngine;

namespace BarOwner.Building
{
    /// <summary>That one dodgy bulb every run-down pub has. Purely cosmetic and local to each client.</summary>
    [RequireComponent(typeof(Light))]
    public class FlickeringLight : MonoBehaviour
    {
        [SerializeField] private float minIntensityFactor = 0.25f;
        [SerializeField] private Vector2 calmSeconds = new(2f, 7f);

        private Light _light;
        private float _baseIntensity;
        private float _nextBurstAt;
        private float _burstUntil;

        private void Awake()
        {
            _light = GetComponent<Light>();
            _baseIntensity = _light.intensity;
            _nextBurstAt = Time.time + Random.Range(calmSeconds.x, calmSeconds.y);
        }

        private void Update()
        {
            if (Time.time >= _nextBurstAt)
            {
                _burstUntil = Time.time + Random.Range(0.15f, 0.6f);
                _nextBurstAt = _burstUntil + Random.Range(calmSeconds.x, calmSeconds.y);
            }

            bool flickering = Time.time < _burstUntil;
            _light.intensity = flickering
                ? _baseIntensity * (Random.value < 0.5f ? minIntensityFactor : 1f)
                : _baseIntensity;
        }
    }
}
