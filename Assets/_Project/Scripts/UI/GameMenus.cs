using System;
using System.Collections;
using System.Threading.Tasks;
using BarOwner.Bar;
using BarOwner.Networking;
using BarOwner.Player;
using BarOwner.Saving;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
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
        [SerializeField] private GameObject slotsPanel;
        [SerializeField] private GameObject lobbyCamera;

        [Header("Main menu")]
        [SerializeField] private Button playButton;
        [SerializeField] private InputField joinField;
        [SerializeField] private Button joinButton;
        [SerializeField] private Toggle lanToggle;
        [SerializeField] private Button mainSettingsButton;
        [SerializeField] private Button quitButton;
        [SerializeField] private Text mainStatus;

        [Header("Save slots")]
        [SerializeField] private InputField[] slotNames;
        [SerializeField] private Text[] slotInfos;
        [SerializeField] private Button[] slotPlayButtons;
        [SerializeField] private Button[] slotDeleteButtons;
        [SerializeField] private Button slotsBackButton;
        [SerializeField] private Text slotsStatus;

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
        private float[] _deleteArmedUntil;

        /// <summary>Message to show on the main menu after the scene reloads (e.g. "Disconnected").</summary>
        private static string _pendingMessage = "";

        private void Awake()
        {
            playButton.onClick.AddListener(OpenSlots);
            _deleteArmedUntil = new float[SaveSystem.SlotCount];
            for (int i = 0; i < SaveSystem.SlotCount && i < slotPlayButtons.Length; i++)
            {
                int slot = i;
                slotPlayButtons[i].onClick.AddListener(() => _ = PlaySlot(slot));
                slotDeleteButtons[i].onClick.AddListener(() => DeleteSlot(slot));
                slotNames[i].onEndEdit.AddListener(text => { if (SaveSystem.SlotExists(slot)) SaveSystem.RenameSlot(slot, text); RefreshSlots(); });
            }
            slotsBackButton.onClick.AddListener(() => ShowMain(""));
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

            ShowMain(_pendingMessage);
            _pendingMessage = "";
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
            if (!inGame && kb != null && kb.escapeKey.wasPressedThisFrame && slotsPanel.activeSelf) ShowMain("");
            if (inGame && kb != null && kb.escapeKey.wasPressedThisFrame)
            {
                if (CustomerPanel.IsOpen) CustomerPanel.Close();
                else if (PhoneScreen.IsOpen) PhoneScreen.Close();
                else if (LaptopScreen.IsOpen) LaptopScreen.Close();
                else if (BuildMode.IsActive) BuildMode.ExitIfActive();
                else if (settingsPanel.activeSelf) CloseSettings();
                else if (pausePanel.activeSelf) Resume();
                else OpenPause();
            }

            if (mainPanel.activeSelf || slotsPanel.activeSelf) RefreshMain(nm);
            RefreshStatus(nm, inGame);

            // Joined the game while the main menu was up: hide it.
            if (inGame && (mainPanel.activeSelf || slotsPanel.activeSelf)) HideAll();

            AnyOpen = mainPanel.activeSelf || pausePanel.activeSelf || settingsPanel.activeSelf || slotsPanel.activeSelf
                      || CustomerPanel.IsOpen || LaptopScreen.IsOpen || PhoneScreen.IsOpen || BuildMode.IsActive;
        }

        // ---------------------------------------------------------------- main menu

        // ---------------------------------------------------------------- save slots

        private void OpenSlots()
        {
            mainPanel.SetActive(false);
            slotsPanel.SetActive(true);
            SetSlotsStatus("");
            RefreshSlots();
        }

        private void RefreshSlots()
        {
            for (int i = 0; i < SaveSystem.SlotCount && i < slotInfos.Length; i++)
            {
                var info = SaveSystem.PeekSlot(i);
                if (!slotNames[i].isFocused) slotNames[i].SetTextWithoutNotify(info.Exists ? info.Name : "");
                slotNames[i].placeholder.GetComponent<Text>().text = info.Exists ? info.Name : $"Name your pub (Pub {i + 1})";

                if (!info.Exists) slotInfos[i].text = "<i>Empty slot</i>";
                else if (!info.Readable) slotInfos[i].text = "<color=#ff8866>Unreadable save</color>";
                else
                {
                    string last = info.LastPlayed.HasValue ? info.LastPlayed.Value.ToLocalTime().ToString("d MMM yyyy, HH:mm") : "never";
                    slotInfos[i].text = info.Fresh
                        ? $"Day 1 · brand new\n<size=17>Last played {last}</size>"
                        : $"Day {info.Day} · {Money.Format(info.TillPence)} · rep {info.Reputation:0.0}/5\n" +
                          $"<size=17>Played {FormatPlayTime(info.PlaySeconds)} · last played {last}</size>";
                }

                slotPlayButtons[i].GetComponentInChildren<Text>().text = info.Exists ? "Play" : "New pub";
                bool armed = Time.unscaledTime < _deleteArmedUntil[i];
                slotDeleteButtons[i].gameObject.SetActive(info.Exists);
                slotDeleteButtons[i].GetComponentInChildren<Text>().text = armed ? "Sure?" : "Delete";
            }
        }

        private void DeleteSlot(int slot)
        {
            if (Time.unscaledTime < _deleteArmedUntil[slot])
            {
                SaveSystem.DeleteSlot(slot);
                _deleteArmedUntil[slot] = 0f;
                SetSlotsStatus($"Slot {slot + 1} deleted.");
            }
            else
            {
                _deleteArmedUntil[slot] = Time.unscaledTime + 3f;
                SetSlotsStatus("Click Delete again to confirm (this can't be undone).");
            }
            RefreshSlots();
        }

        private async Task PlaySlot(int slot)
        {
            SaveSystem.CurrentSlot = slot;
            if (!SaveSystem.SlotExists(slot)) SaveSystem.CreateSlot(slot, slotNames[slot].text);
            RefreshSlots();
            await StartGame();
        }

        private static string FormatPlayTime(double seconds)
        {
            var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
            return t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes}m" : $"{t.Minutes}m";
        }

        private void SetSlotsStatus(string text)
        {
            if (slotsStatus != null) slotsStatus.text = text;
        }

        // ---------------------------------------------------------------- starting / joining

        private async Task StartGame()
        {
            SetSlotsStatus(lanToggle.isOn ? "Starting..." : "Creating an online game...");
            try
            {
                if (lanToggle.isOn) SessionManager.Instance.HostLan();
                else await SessionManager.Instance.HostOnlineAsync();
            }
            catch (Exception e)
            {
                SetSlotsStatus($"Couldn't start: {Friendly(e)}\nTip: tick \"LAN / direct IP\" on the main menu to play without online services.");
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
            playButton.interactable = joinButton.interactable = !busy;
            foreach (var b in slotPlayButtons) b.interactable = !busy;
            foreach (var b in slotDeleteButtons) b.interactable = !busy;
            joinField.placeholder.GetComponent<Text>().text = lanToggle.isOn ? "Host's IP (e.g. 192.168.1.20)" : "Join code";

            // Re-draw delete buttons when a "Sure?" times out.
            if (slotsPanel.activeSelf)
                for (int i = 0; i < _deleteArmedUntil.Length; i++)
                    if (_deleteArmedUntil[i] > 0f && Time.unscaledTime >= _deleteArmedUntil[i]) { _deleteArmedUntil[i] = 0f; RefreshSlots(); }
        }

        private void ShowMain(string message)
        {
            mainPanel.SetActive(true);
            slotsPanel.SetActive(false);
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
            SaveSystem.Instance?.ServerRecordPlaytime(); // host: remember time played
            await SessionManager.Instance.LeaveAsync();
            StartCoroutine(ReloadForMenu(""));
        }

        private void OnClientStopped(bool wasHost)
        {
            if (_leaving) return;
            _leaving = true;
            _ = SessionManager.Instance?.LeaveAsync(); // tidy up the session if the host went away
            StartCoroutine(ReloadForMenu(wasHost ? "" : "Disconnected from the game."));
        }

        /// <summary>
        /// Back to the main menu with a completely fresh pub: reload the scene so nothing from the last
        /// game (staff, day, kegs, decor...) carries over into the next one.
        /// </summary>
        private IEnumerator ReloadForMenu(string message)
        {
            var nm = NetworkManager.Singleton;
            while (nm != null && (nm.IsListening || nm.ShutdownInProgress)) yield return null;

            // If the NetworkManager moved itself to DontDestroyOnLoad, drop it: the reloaded scene has its own.
            if (nm != null && nm.gameObject.scene.buildIndex == -1) Destroy(nm.gameObject);
            yield return null;

            _pendingMessage = message;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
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
            slotsPanel.SetActive(false);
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
