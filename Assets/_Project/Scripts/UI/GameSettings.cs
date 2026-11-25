using System;
using UnityEngine;

namespace BarOwner.UI
{
    /// <summary>Player preferences (stored in PlayerPrefs, local to this machine).</summary>
    public static class GameSettings
    {
        public static event Action Changed;

        private const string SensitivityKey = "bo.sensitivity";
        private const string FovKey = "bo.fov";
        private const string VolumeKey = "bo.volume";
        private const string FullscreenKey = "bo.fullscreen";
        private const string NameKey = "bo.playerName";

        /// <summary>Multiplier on mouse look (1 = default).</summary>
        public static float Sensitivity { get; private set; } = 1f;
        public static float FieldOfView { get; private set; } = 70f;
        public static float Volume { get; private set; } = 0.8f;
        public static bool Fullscreen { get; private set; } = true;
        public static string PlayerName { get; private set; } = "Landlord";
        /// <summary>The guide: the first-week objectives, unlock cards and tips (off = none of it).</summary>
        public static bool Tips { get; private set; } = true;
        /// <summary>Camera kicks for the big moments (off for anyone who gets motion-sick).</summary>
        public static bool CameraShake { get; private set; } = true;
        /// <summary>The camera's walking bob.</summary>
        public static bool HeadBob { get; private set; } = true;
        /// <summary>Volume groups (on top of the master volume).</summary>
        public static float EffectsVolume { get; private set; } = 1f;
        public static float VoicesVolume { get; private set; } = 1f;
        public static float AmbienceVolume { get; private set; } = 1f;
        /// <summary>Size of the HUD and menus (0.8-1.3).</summary>
        public static float UiScale { get; private set; } = 1f;
        private const string ShakeKey = "bo.cameraShake";
        private const string TipsKey = "bo.tips";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Load()
        {
            Sensitivity = PlayerPrefs.GetFloat(SensitivityKey, 1f);
            FieldOfView = PlayerPrefs.GetFloat(FovKey, 70f);
            Volume = PlayerPrefs.GetFloat(VolumeKey, 0.8f);
            Fullscreen = PlayerPrefs.GetInt(FullscreenKey, 1) == 1;
            PlayerName = PlayerPrefs.GetString(NameKey, "Landlord");
            Tips = PlayerPrefs.GetInt(TipsKey, 1) == 1;
            CameraShake = PlayerPrefs.GetInt(ShakeKey, 1) == 1;
            HeadBob = PlayerPrefs.GetInt("bo.headBob", 1) == 1;
            EffectsVolume = PlayerPrefs.GetFloat("bo.volEffects", 1f);
            VoicesVolume = PlayerPrefs.GetFloat("bo.volVoices", 1f);
            AmbienceVolume = PlayerPrefs.GetFloat("bo.volAmbience", 1f);
            UiScale = Mathf.Clamp(PlayerPrefs.GetFloat("bo.uiScale", 1f), 0.8f, 1.3f);
            Apply();
        }

        public static void SetSensitivity(float v) { Sensitivity = Mathf.Clamp(v, 0.1f, 3f); Save(); }
        public static void SetFieldOfView(float v) { FieldOfView = Mathf.Clamp(v, 55f, 100f); Save(); }
        public static void SetVolume(float v) { Volume = Mathf.Clamp01(v); Save(); }
        public static void SetFullscreen(bool v) { Fullscreen = v; Save(); }
        public static void SetTips(bool v) { Tips = v; Save(); }
        public static void SetCameraShake(bool v) { CameraShake = v; Save(); }
        public static void SetHeadBob(bool v) { HeadBob = v; Save(); }
        public static void SetEffectsVolume(float v) { EffectsVolume = Mathf.Clamp01(v); Save(); }
        public static void SetVoicesVolume(float v) { VoicesVolume = Mathf.Clamp01(v); Save(); }
        public static void SetAmbienceVolume(float v) { AmbienceVolume = Mathf.Clamp01(v); Save(); }
        public static void SetUiScale(float v) { UiScale = Mathf.Clamp(v, 0.8f, 1.3f); Save(); }

        /// <summary>The name other players see on your badge (set in the character screen).</summary>
        public static void SetPlayerName(string v)
        {
            v = (v ?? "").Trim();
            if (v.Length == 0) v = "Landlord";
            PlayerName = v.Length > 24 ? v.Substring(0, 24) : v;
            Save();
        }

        private static void Save()
        {
            PlayerPrefs.SetFloat(SensitivityKey, Sensitivity);
            PlayerPrefs.SetFloat(FovKey, FieldOfView);
            PlayerPrefs.SetFloat(VolumeKey, Volume);
            PlayerPrefs.SetInt(FullscreenKey, Fullscreen ? 1 : 0);
            PlayerPrefs.SetString(NameKey, PlayerName);
            PlayerPrefs.SetInt(TipsKey, Tips ? 1 : 0);
            PlayerPrefs.SetInt(ShakeKey, CameraShake ? 1 : 0);
            PlayerPrefs.SetInt("bo.headBob", HeadBob ? 1 : 0);
            PlayerPrefs.SetFloat("bo.volEffects", EffectsVolume);
            PlayerPrefs.SetFloat("bo.volVoices", VoicesVolume);
            PlayerPrefs.SetFloat("bo.volAmbience", AmbienceVolume);
            PlayerPrefs.SetFloat("bo.uiScale", UiScale);
            PlayerPrefs.Save();
            Apply();
            Changed?.Invoke();
        }

        private static void Apply()
        {
            AudioListener.volume = Volume;
            ApplyUiScale();
            if (!Application.isEditor) Screen.fullScreenMode = Fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
        }

        private static readonly System.Collections.Generic.Dictionary<UnityEngine.UI.CanvasScaler, Vector2> BaseResolution = new();

        /// <summary>Bigger or smaller HUD and menus: every screen canvas that scales with the screen.</summary>
        public static void ApplyUiScale()
        {
            foreach (var cs in UnityEngine.Object.FindObjectsByType<UnityEngine.UI.CanvasScaler>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (cs == null || cs.uiScaleMode != UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize) continue;
                if (!BaseResolution.TryGetValue(cs, out var baseRes)) BaseResolution[cs] = baseRes = cs.referenceResolution;
                cs.referenceResolution = baseRes / UiScale;
            }
        }
    }
}
