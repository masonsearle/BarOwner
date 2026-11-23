using UnityEngine;
using UnityEngine.Rendering;

namespace BarOwner.Day
{
    /// <summary>
    /// Sun, sky, ambient light and fog follow the pub clock, so you can tell the time by looking out the window:
    /// bright midday when you open, a long golden afternoon, sunset about half eight, then night (moonlight and the
    /// street lamp on) for the busy end of the evening. While the pub is shut between days it's the morning before
    /// opening, and the night runs on into that morning with a quick dawn rather than a jump.
    /// Runs on every machine from the synced clock; nothing here is networked. One directional light plays the sun
    /// by day and the moon by night, swapping over when it's dark enough that you can't see it change.
    /// </summary>
    public class DayNightCycle : MonoBehaviour
    {
        [SerializeField, Tooltip("The one directional light: sun by day, moon by night.")] private Light sunMoon;
        [SerializeField, Tooltip("Procedural sky material (a copy is made at runtime).")] private Material sky;
        [SerializeField, Tooltip("Lights that come on at dusk (street lamp).")] private Light[] nightLights;

        [Header("Sun")]
        [SerializeField, Tooltip("Time of day shown behind the main menu.")] private float menuHour = 20.2f;
        [SerializeField] private float sunrise = 6f;
        [SerializeField] private float sunset = 20.5f;
        [SerializeField] private float maxElevation = 55f;
        [SerializeField] private float sunIntensity = 1.4f;
        [SerializeField] private Color sunNoon = new(1f, 0.96f, 0.88f);
        [SerializeField] private Color sunLow = new(1f, 0.55f, 0.3f);

        [Header("Moon")]
        [SerializeField] private float moonIntensity = 0.25f;
        [SerializeField] private Color moonColour = new(0.55f, 0.65f, 0.9f);
        [SerializeField] private Vector3 moonEuler = new(50f, -30f, 0f);

        [Header("Ambient and fog")]
        [SerializeField] private Color ambientDay = new(0.32f, 0.33f, 0.37f);
        [SerializeField] private Color ambientDusk = new(0.3f, 0.21f, 0.2f);
        [SerializeField] private Color ambientNight = new(0.11f, 0.1f, 0.13f);
        [SerializeField, Tooltip("Light bounced up off the floor and furniture (the ground part of the ambient).")] private Color warmBounce = new(0.22f, 0.15f, 0.1f);
        [SerializeField] private Color fogDay = new(0.62f, 0.7f, 0.8f);
        [SerializeField] private Color fogDusk = new(0.55f, 0.38f, 0.3f);
        [SerializeField] private Color fogNight = new(0.05f, 0.06f, 0.09f);
        [SerializeField] private Vector2 fogDayRange = new(30f, 110f);
        [SerializeField] private Vector2 fogNightRange = new(18f, 45f);

        [Header("Time")]
        [SerializeField, Tooltip("The hour shown while the pub is shut between days.")] private float closedHour = 10.5f;
        [SerializeField, Tooltip("Game hours per real second when the clock jumps (night into the next morning).")] private float catchUpRate = 4f;

        private Material _sky;
        private float _shownHour = -1f;
        private float[] _nightLightIntensity;

        /// <summary>0 at night, 1 in full daylight (for anything else that wants to know).</summary>
        public static float Daylight { get; private set; } = 1f;

        private void Awake()
        {
            if (sky != null)
            {
                _sky = new Material(sky); // never edit the asset itself
                RenderSettings.skybox = _sky;
            }
            if (sunMoon != null) RenderSettings.sun = sunMoon;
            if (nightLights != null)
            {
                _nightLightIntensity = new float[nightLights.Length];
                for (int i = 0; i < nightLights.Length; i++) _nightLightIntensity[i] = nightLights[i] != null ? nightLights[i].intensity : 0f;
            }
        }

        private void OnDestroy()
        {
            if (_sky != null) Destroy(_sky);
        }

        private void Update()
        {
            float target = TargetHour();
            if (_shownHour < 0f) _shownHour = target;
            else
            {
                // Always forwards: from 23:00 to the next morning goes on through the night, quickly.
                // (A small gap is just the clock ticking; going backwards, e.g. loading a save, snaps.)
                float ahead = Mathf.Repeat(target - _shownHour, 24f);
                if (ahead <= 0.25f || ahead > 12f) _shownHour = target;
                else _shownHour = Mathf.Repeat(_shownHour + Mathf.Min(ahead, catchUpRate * Time.deltaTime), 24f);
            }
            Apply(_shownHour);
        }

        private float TargetHour()
        {
            var clock = DayClock.Instance;
            if (clock == null || !clock.IsSpawned) return menuHour; // the main menu: dusk, lamps coming on
            return clock.Phase == PubPhase.Closed ? closedHour : Mathf.Repeat(clock.Hour, 24f);
        }

        private void Apply(float hour)
        {
            // Sun position: rises in the east, highest at the middle of the day, sets in the west.
            float dayLength = sunset - sunrise;
            float t = (hour - sunrise) / dayLength;                     // 0 sunrise .. 1 sunset
            float elevation = Mathf.Sin(t * Mathf.PI) * maxElevation;   // negative at night
            if (t < 0f || t > 1f)
            {
                // Below the horizon: how far into the night (deepest at the middle of it).
                float nightT = Mathf.Repeat(hour - sunset, 24f) / (24f - dayLength);
                elevation = -Mathf.Sin(nightT * Mathf.PI) * 40f;
            }
            float azimuth = Mathf.Lerp(90f, 270f, Mathf.Clamp01(t));    // east → south → west

            float sunK = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-3f, 8f, elevation));
            float moonK = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-10f, -3f, elevation));
            float dayK = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-8f, 10f, elevation));
            float lowK = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(2f, 25f, elevation)); // golden hour
            float duskK = dayK * (1f - dayK) * 4f;                                                 // peaks at twilight
            Daylight = dayK;

            if (sunMoon != null)
            {
                if (elevation > -3f)
                {
                    Vector3 toSun = Quaternion.Euler(-elevation, azimuth, 0f) * Vector3.forward;
                    sunMoon.transform.rotation = Quaternion.LookRotation(-toSun, Vector3.up);
                    sunMoon.color = Color.Lerp(sunNoon, sunLow, lowK);
                    sunMoon.intensity = sunIntensity * sunK;
                }
                else
                {
                    sunMoon.transform.rotation = Quaternion.Euler(moonEuler);
                    sunMoon.color = moonColour;
                    sunMoon.intensity = moonIntensity * moonK;
                }
                sunMoon.enabled = sunMoon.intensity > 0.001f;
            }

            Color ambient = Color.Lerp(ambientNight, ambientDay, dayK);
            ambient = Color.Lerp(ambient, ambientDusk, Mathf.Max(duskK, lowK * dayK) * 0.6f);
            // Three-tone ambient: the sky's colour from above, a warm bounce off the floor and furniture from below,
            // so the pub's shadows read as wood-and-lamplight rather than one flat blue-grey.
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = ambient;
            RenderSettings.ambientEquatorColor = Color.Lerp(ambient, warmBounce, 0.45f);
            RenderSettings.ambientGroundColor = warmBounce * Mathf.Lerp(0.55f, 1f, dayK);
            Color fog = Color.Lerp(fogNight, fogDay, dayK);
            RenderSettings.fogColor = Color.Lerp(fog, fogDusk, Mathf.Max(duskK, lowK * dayK) * 0.6f);
            RenderSettings.fogStartDistance = Mathf.Lerp(fogNightRange.x, fogDayRange.x, dayK);
            RenderSettings.fogEndDistance = Mathf.Lerp(fogNightRange.y, fogDayRange.y, dayK);

            if (_sky != null)
            {
                // The procedural sky follows RenderSettings.sun, which is the moon at night: keep it dark then.
                if (_sky.HasProperty("_Exposure")) _sky.SetFloat("_Exposure", Mathf.Lerp(0.08f, 1.25f, dayK));
                if (_sky.HasProperty("_SunSize")) _sky.SetFloat("_SunSize", elevation > -3f ? 0.05f : 0.025f);
                if (_sky.HasProperty("_AtmosphereThickness")) _sky.SetFloat("_AtmosphereThickness", Mathf.Lerp(1f, 1.6f, lowK));
                if (_sky.HasProperty("_GroundColor")) _sky.SetColor("_GroundColor", Color.Lerp(new Color(0.08f, 0.08f, 0.1f), new Color(0.37f, 0.35f, 0.34f), dayK));
            }

            if (nightLights != null)
                for (int i = 0; i < nightLights.Length; i++)
                {
                    var l = nightLights[i];
                    if (l == null) continue;
                    float on = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 6f, elevation));
                    l.intensity = _nightLightIntensity[i] * on;
                    l.enabled = on > 0.01f;
                }
        }
    }
}
