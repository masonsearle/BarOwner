using UnityEngine;

namespace BarOwner.Player
{
    /// <summary>
    /// A little camera kick for the big moments (GDD L11): a keg bouncing down the cellar stairs, a fake ID caught,
    /// a goal on the telly, someone chucked out. Local only: each player feels what happens near them. It wobbles the
    /// player camera's own rotation (the pivot above it is the motor's), so it never fights the mouse look.
    /// </summary>
    public class CameraShake : MonoBehaviour
    {
        private static CameraShake _instance;

        private Quaternion _rest;
        private float _trauma;
        private float _seed;

        /// <summary>A kick of this strength (0-1) if the local player is within <paramref name="radius"/> of it.</summary>
        public static void Kick(Vector3 at, float strength, float radius = 10f)
        {
            var me = PlayerMotor.LocalPlayer;
            if (me == null) return;
            float d = Vector3.Distance(me.transform.position, at);
            if (d > radius) return;
            Kick(strength * (1f - d / radius));
        }

        /// <summary>A kick right here (UI moments: a fake ID caught, a 180).</summary>
        public static void Kick(float strength)
        {
            if (!UI.GameSettings.CameraShake) return;
            var me = PlayerMotor.LocalPlayer;
            if (me == null || me.CameraPivot == null) return;
            var cam = me.CameraPivot.GetComponentInChildren<Camera>();
            if (cam == null) return;
            if (_instance == null || _instance.transform != cam.transform)
            {
                _instance = cam.GetComponent<CameraShake>();
                if (_instance == null) _instance = cam.gameObject.AddComponent<CameraShake>();
            }
            _instance._trauma = Mathf.Clamp01(_instance._trauma + strength);
        }

        private void Awake()
        {
            _rest = transform.localRotation;
            _seed = Random.value * 100f;
        }

        private void LateUpdate()
        {
            if (_trauma <= 0f) return;
            _trauma = Mathf.Max(0f, _trauma - Time.deltaTime * 1.6f);
            float amount = _trauma * _trauma; // feels better squared: big kicks, quick settle
            float t = Time.time * 22f;
            var wobble = new Vector3(
                (Mathf.PerlinNoise(_seed, t) - 0.5f) * 2f,
                (Mathf.PerlinNoise(_seed + 10f, t) - 0.5f) * 2f,
                (Mathf.PerlinNoise(_seed + 20f, t) - 0.5f) * 2f) * (4f * amount);
            transform.localRotation = _rest * Quaternion.Euler(wobble.x, wobble.y, wobble.z * 0.5f);
            if (_trauma <= 0f) transform.localRotation = _rest;
        }
    }
}
