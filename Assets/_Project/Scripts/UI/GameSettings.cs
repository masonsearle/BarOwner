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
            Apply();
        }

        public static void SetSensitivity(float v) { Sensitivity = Mathf.Clamp(v, 0.1f, 3f); Save(); }
        public static void SetFieldOfView(float v) { FieldOfView = Mathf.Clamp(v, 55f, 100f); Save(); }
        public static void SetVolume(float v) { Volume = Mathf.Clamp01(v); Save(); }
        public static void SetFullscreen(bool v) { Fullscreen = v; Save(); }
        public static void SetTips(bool v) { Tips = v; Save(); }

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
            PlayerPrefs.Save();
            Apply();
            Changed?.Invoke();
        }

        private static void Apply()
        {
            AudioListener.volume = Volume;
            if (!Application.isEditor) Screen.fullScreenMode = Fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
        }
    }
}
