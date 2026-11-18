using System;
using System.Threading.Tasks;
using BarOwner.Networking;
using BarOwner.Player;
using BarOwner.Saving;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace BarOwner.UI
{
    /// <summary>
    /// Main menu (before you're in a game), pause menu (Esc in game) and settings.
    /// Built by the scene builder as uGUI; this script only wires the buttons and shows/hides panels.
    /// </summary>
    public class GameMenus : MonoBehaviour
    {
        /// <summary>True while any menu is on screen (gameplay input and cursor capture are paused).</summary>
        public static bool AnyOpen { get; private set; } = true;

        [Header("Panels")]
        [SerializeField] private GameObject mainPanel;
        [SerializeField] private GameObject pausePanel;
        [SerializeField] private GameObject settingsPanel;
        [SerializeField] private GameObject lobbyCamera;

        [Header("Main menu")]
        [SerializeField] private Button continueButton;
        [SerializeField] private Text continueLabel;
        [SerializeField] private Button newGameButton;
        [SerializeField] private InputField joinField;
        [SerializeField] private Button joinButton;
        [SerializeField] private Toggle lanToggle;
        [SerializeField] private Button mainSettingsButton;
        [SerializeField] private Button quitButton;
        [SerializeField] private Text mainStatus;

        [Header("Pause menu")]
        [SerializeField] private Text inviteText;
        [SerializeField] private Button copyCodeButton;
        [SerializeField] private Button resumeButton;
        [SerializeField] private Button pauseSettingsButton;
        [SerializeField] private Button leaveButton;
        [SerializeField] private Button pauseQuitButton;

        [Header("Settings")]
        [SerializeField] private Slider sensitivitySlider;
        [SerializeField] private Slider fovSlider;
        [SerializeField] private Slider volumeSlider;
        [SerializeField] private Toggle fullscreenToggle;
        [SerializeField] private Button settingsBackButton;

        [Header("In-game")]
        [SerializeField] private Text netStatus;

        private bool _settingsFromPause;
        private bool _leaving;
        private float _nextSaveCheck;

        private void Awake()
        {
            continueButton.onClick.AddListener(() => _ = StartGame(newGame: false));
            newGameButton.onClick.AddListener(() => _ = StartGame(newGame: true));
            joinButton.onClick.AddListener(() => _ = Join());
            mainSettingsButton.onClick.AddListener(() => OpenSettings(fromPause: false));
            quitButton.onClick.AddListener(Quit);

            copyCodeButton.onClick.AddListener(() =>
            {
                if (!string.IsNullOrEmpty(SessionManager.Instance?.JoinCode)) GUIUtility.systemCopyBuffer = SessionManager.Instance.JoinCode;
            });
            resumeButton.onClick.AddListener(Resume);
            pauseSettingsButton.onClick.AddListener(() => OpenSettings(fromPause: true));
            leaveButton.onClick.AddListener(() => _ = Leave());
            pauseQuitButton.onClick.AddListener(Quit);

            sensitivitySlider.SetValueWithoutNotify(GameSettings.Sensitivity);
            fovSlider.SetValueWithoutNotify(GameSettings.FieldOfView);
            volumeSlider.SetValueWithoutNotify(GameSettings.Volume);
            fullscreenToggle.SetIsOnWithoutNotify(GameSettings.Fullscreen);
            sensitivitySlider.onValueChanged.AddListener(GameSettings.SetSensitivity);
            fovSlider.onValueChanged.AddListener(GameSettings.SetFieldOfView);
            volumeSlider.onValueChanged.AddListener(GameSettings.SetVolume);
            fullscreenToggle.onValueChanged.AddListener(GameSettings.SetFullscreen);
            settingsBackButton.onClick.AddListener(CloseSettings);

            ShowMain("");
        }

        private void Start()
        {
            if (NetworkManager.Singleton != null) NetworkManager.Singleton.OnClientStopped += OnClientStopped;
        }

        private void OnDestroy()
        {
            if (NetworkManager.Singleton != null) NetworkManager.Singleton.OnClientStopped -= OnClientStopped;
        }

        private void Update()
        {
            var nm = NetworkManager.Singleton;
            bool inGame = PlayerMotor.LocalPlayer != null;

            if (lobbyCamera != null && lobbyCamera.activeSelf == inGame) lobbyCamera.SetActive(!inGame);

            // Esc: pause / back out of settings.
            var kb = Keyboard.current;
            if (inGame && kb != null && kb.escapeKey.wasPressedThisFrame)
            {
                if (CustomerPanel.IsOpen) CustomerPanel.Close();
                else if (LaptopScreen.IsOpen) LaptopScreen.Close();
                else if (settingsPanel.activeSelf) CloseSettings();
                else if (pausePanel.activeSelf) Resume();
                else OpenPause();
            }

            if (mainPanel.activeSelf) RefreshMain(nm);
            RefreshStatus(nm, inGame);

            // Joined the game while the main menu was up: hide it.
            if (inGame && mainPanel.activeSelf) HideAll();

            AnyOpen = mainPanel.activeSelf || pausePanel.activeSelf || settingsPanel.activeSelf || CustomerPanel.IsOpen || LaptopScreen.IsOpen;
        }

        // ---------------------------------------------------------------- main menu

        private async Task StartGame(bool newGame)
        {
            if (newGame) SaveSystem.DeleteSave();
            SetMainStatus(lanToggle.isOn ? "Starting..." : "Creating an online game...");
            try
            {
                if (lanToggle.isOn) SessionManager.Instance.HostLan();
                else await SessionManager.Instance.HostOnlineAsync();
            }
            catch (Exception e)
            {
                SetMainStatus($"Couldn't start: {Friendly(e)}\nTip: tick \"LAN / direct IP\" to play without online services.");
            }
        }

        private async Task Join()
        {
            string target = joinField.text;
            SetMainStatus(lanToggle.isOn ? $"Connecting to {target}..." : "Joining...");
            try
            {
                if (lanToggle.isOn) SessionManager.Instance.JoinLan(target);
                else await SessionManager.Instance.JoinOnlineAsync(target);
            }
            catch (Exception e)
            {
                SetMainStatus($"Couldn't join: {Friendly(e)}");
            }
        }

        private void RefreshMain(NetworkManager nm)
        {
            bool busy = SessionManager.Instance != null && SessionManager.Instance.Busy || (nm != null && nm.IsListening);
            newGameButton.interactable = continueButton.interactable = joinButton.interactable = !busy;

            if (Time.unscaledTime < _nextSaveCheck) return;
            _nextSaveCheck = Time.unscaledTime + 1f;
            string save = SaveSystem.PeekSummary();
            continueButton.gameObject.SetActive(save != null);
            if (continueLabel != null && save != null) continueLabel.text = $"Continue  <size=18>({save})</size>";
            joinField.placeholder.GetComponent<Text>().text = lanToggle.isOn ? "Host's IP (e.g. 192.168.1.20)" : "Join code";
        }

        private void ShowMain(string message)
        {
            mainPanel.SetActive(true);
            pausePanel.SetActive(false);
            settingsPanel.SetActive(false);
            SetMainStatus(message);
            UnlockCursor();
            AnyOpen = true;
        }

        private void SetMainStatus(string text)
        {
            if (mainStatus != null) mainStatus.text = text;
        }

        // ---------------------------------------------------------------- pause menu

        private void OpenPause()
        {
            pausePanel.SetActive(true);
            settingsPanel.SetActive(false);
            string code = SessionManager.Instance != null ? SessionManager.Instance.JoinCode : null;
            inviteText.text = code != null
                ? $"Invite code: <b>{code}</b>"
                : NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer ? "Hosting on LAN" : "Connected";
            copyCodeButton.gameObject.SetActive(code != null);
            UnlockCursor();
            AnyOpen = true;
        }

        private void Resume()
        {
            HideAll();
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private async Task Leave()
        {
            _leaving = true;
            await SessionManager.Instance.LeaveAsync();
            _leaving = false;
            ShowMain("");
        }

        private void OnClientStopped(bool wasHost)
        {
            if (_leaving) return;
            _ = SessionManager.Instance?.LeaveAsync(); // tidy up the session if the host went away
            ShowMain(wasHost ? "" : "Disconnected from the game.");
        }

        // ---------------------------------------------------------------- settings

        private void OpenSettings(bool fromPause)
        {
            _settingsFromPause = fromPause;
            settingsPanel.SetActive(true);
            mainPanel.SetActive(false);
            pausePanel.SetActive(false);
            AnyOpen = true;
        }

        private void CloseSettings()
        {
            settingsPanel.SetActive(false);
            if (_settingsFromPause) OpenPause();
            else ShowMain("");
        }

        // ---------------------------------------------------------------- helpers

        private void RefreshStatus(NetworkManager nm, bool inGame)
        {
            if (netStatus == null) return;
            string text = "";
            if (inGame && nm != null)
            {
                string code = SessionManager.Instance != null ? SessionManager.Instance.JoinCode : null;
                text = nm.IsServer
                    ? $"Hosting · {nm.ConnectedClientsIds.Count}/{SessionManager.MaxPlayers}{(code != null ? $" · Invite code {code}" : "")} · Esc: menu"
                    : "Connected · Esc: menu";
            }
            if (netStatus.text != text) netStatus.text = text;
        }

        private void HideAll()
        {
            mainPanel.SetActive(false);
            pausePanel.SetActive(false);
            settingsPanel.SetActive(false);
            AnyOpen = false;
        }

        private static void UnlockCursor()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private static string Friendly(Exception e)
        {
            string msg = e.Message;
            if (msg.Contains("project") && msg.Contains("link", StringComparison.OrdinalIgnoreCase))
                return "this project isn't linked to Unity Cloud yet (Edit > Project Settings > Services).";
            return msg.Length > 160 ? msg.Substring(0, 160) + "..." : msg;
        }

        private static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
