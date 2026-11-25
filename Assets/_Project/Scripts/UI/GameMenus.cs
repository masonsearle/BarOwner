using System;
using System.Collections;
using System.Threading.Tasks;
using BarOwner.Bar;
using BarOwner.Economy;
using BarOwner.Networking;
using BarOwner.Player;
using BarOwner.Saving;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using BarOwner.Localization;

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
        [SerializeField, Tooltip("Scenery only for the menu (the stand-in east wall); hidden as soon as a game starts.")] private GameObject menuOnly;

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

        [Header("Look")]
        [SerializeField, Tooltip("Fonts (Art/UI/UiArt.asset). Optional.")] private UiArt uiArt;

        private bool _settingsFromPause;
        private bool _leaving;
        private Button _characterButton, _saveButton;
        private Toggle _skipTutorial, _tipsToggle;
        private Button _languageButton;
        private CharacterCreator _creator;
        private Text _pauseNote;
        private float[] _deleteArmedUntil;

        /// <summary>Message to show on the main menu after the scene reloads (e.g. "Disconnected").</summary>
        private static string _pendingMessage = "";

        private void Awake()
        {
            AddButtons();
            Restyle();
            BugReporter.Create(mainPanel.transform.parent, uiArt != null ? uiArt.body : null);
            GameSettings.ApplyUiScale();
            // The build number, bottom left of the main menu (goes on every bug report too).
            var version = PubUi.Label(mainPanel.transform, $"{Application.productName} {Application.version}", Vector2.zero, new Vector2(400f, 26f), 15,
                new Color(1f, 0.92f, 0.8f, 0.45f), TextAnchor.LowerLeft);
            version.rectTransform.anchorMin = version.rectTransform.anchorMax = version.rectTransform.pivot = Vector2.zero;
            version.rectTransform.anchoredPosition = new Vector2(18f, 12f);
            if (uiArt != null && uiArt.body != null) version.font = uiArt.body;
            // Everything the scene builder baked in English (menus, HUD, boards, signs) into the player's language.
            foreach (var root in gameObject.scene.GetRootGameObjects()) Loc.TranslateTree(root.transform);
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
            pauseQuitButton.onClick.AddListener(() => { SaveIfHost(); Quit(); });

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
            // Gone before the pub's own layout loads (hosting or joining), so it never doubles up with real walls.
            bool menuScenery = !inGame && (nm == null || !nm.IsListening);
            if (menuOnly != null && menuOnly.activeSelf != menuScenery) menuOnly.SetActive(menuScenery);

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

            if (pausePanel.activeSelf && _saveButton != null)
                _saveButton.gameObject.SetActive(NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer);

            AnyOpen = (_creator != null && _creator.IsOpen) || mainPanel.activeSelf || pausePanel.activeSelf || settingsPanel.activeSelf || slotsPanel.activeSelf
                      || CustomerPanel.IsOpen || LaptopScreen.IsOpen || PhoneScreen.IsOpen || BuildMode.IsActive || BugReporter.IsOpen;
        }

        // ---------------------------------------------------------------- main menu

        /// <summary>
        /// Buttons added after the scene builder's layout (copies of its own buttons, so they get the same look):
        /// "Your landlord" (the character screen) on the main menu; "Save game" on the pause menu. The rows below
        /// them move down to make room.
        /// </summary>
        private void AddButtons()
        {
            _characterButton = CloneBelow(mainSettingsButton, Loc.T("Your landlord"), "CharacterButton",
                new Component[] { mainSettingsButton, quitButton, mainStatus });
            _characterButton.onClick.AddListener(OpenCharacter);

            _saveButton = CloneBelow(leaveButton, Loc.T("Save game"), "SaveButton", new Component[] { leaveButton, pauseQuitButton });
            _saveButton.onClick.AddListener(() =>
            {
                string said = SaveSystem.Instance != null ? SaveSystem.Instance.ServerSaveNow() : "";
                if (_pauseNote != null && said.Length > 0) _pauseNote.text = said;
            });
            leaveButton.GetComponentInChildren<Text>(true).text = Loc.T("Save & leave");

            // New pubs: skip the first-week tutorial (everything open from day 1) for people who know the ropes.
            _skipTutorial = Instantiate(lanToggle, slotsPanel.transform.Find("Card") ?? slotsPanel.transform);
            _skipTutorial.name = "SkipTutorialToggle";
            _skipTutorial.onValueChanged.RemoveAllListeners();
            _skipTutorial.SetIsOnWithoutNotify(false);
            var srt = (RectTransform)_skipTutorial.transform;
            srt.anchoredPosition = new Vector2(-300f, -265f);
            srt.sizeDelta = new Vector2(330f, 30f);
            var skipLabel = _skipTutorial.GetComponentInChildren<Text>(true);
            skipLabel.text = Loc.T("New pub: skip the tutorial");
            skipLabel.fontSize = 19;

            // Settings: turn the guide (objectives, unlock cards, tips) off and on.
            _tipsToggle = Instantiate(fullscreenToggle, fullscreenToggle.transform.parent);
            _tipsToggle.name = "TipsToggle";
            _tipsToggle.onValueChanged.RemoveAllListeners();
            _tipsToggle.GetComponentInChildren<Text>(true).text = Loc.T("Tutorial and tips");
            ((RectTransform)_tipsToggle.transform).anchoredPosition += new Vector2(0f, -42f);
            ((RectTransform)settingsBackButton.transform).anchoredPosition += new Vector2(0f, -30f);
            _tipsToggle.SetIsOnWithoutNotify(GameSettings.Tips);
            _tipsToggle.onValueChanged.AddListener(GameSettings.SetTips);

            AddComfortColumn();

            // Language (only once there's a translation to pick): click to step through them; the menu reloads.
            var languages = Loc.Available();
            if (languages.Count > 1)
            {
                var card = (RectTransform)settingsBackButton.transform.parent;
                card.sizeDelta += new Vector2(0f, 70f);
                ((RectTransform)settingsBackButton.transform).anchoredPosition += new Vector2(0f, -50f);
                _languageButton = Instantiate(settingsBackButton, card);
                _languageButton.name = "LanguageButton";
                _languageButton.onClick.RemoveAllListeners();
                ((RectTransform)_languageButton.transform).anchoredPosition += new Vector2(0f, 62f);
                int current = Mathf.Max(0, languages.FindIndex(l => l.code == Loc.Language));
                _languageButton.GetComponentInChildren<Text>(true).text = Loc.F("Language: {0}", languages[current].name);
                _languageButton.onClick.AddListener(() =>
                {
                    if (Player.PlayerMotor.LocalPlayer != null) { PlayerHUD.ShowLocalMessage(Loc.T("Change the language from the main menu."), 2.5f); return; }
                    var next = languages[(current + 1) % languages.Count];
                    Loc.SetLanguage(next.code);
                    UnityEngine.SceneManagement.SceneManager.LoadScene(gameObject.scene.buildIndex);
                });
            }
            foreach (var t in pausePanel.GetComponentsInChildren<Text>(true))
                if (t.text.StartsWith("The pub saves itself"))
                {
                    _pauseNote = t;
                    t.rectTransform.anchoredPosition += new Vector2(0f, -45f);
                    t.rectTransform.sizeDelta = new Vector2(440f, 50f);
                }
        }

        /// <summary>
        /// Settings, second column (GDD L8): effects / voices / ambience volume, UI size, head bob, camera kicks.
        /// The card widens and the builder's first column moves left to make room.
        /// </summary>
        private void AddComfortColumn()
        {
            var card = (RectTransform)settingsBackButton.transform.parent;
            card.sizeDelta = new Vector2(980f, card.sizeDelta.y + 60f);
            ((RectTransform)settingsBackButton.transform).anchoredPosition += new Vector2(0f, -40f);
            Text volumeLabel = null, title = null;
            foreach (Transform child in card)
            {
                var text = child.GetComponent<Text>();
                if (text != null && text.text == "SETTINGS") { title = text; continue; }
                if (child == settingsBackButton.transform) continue;
                if (text != null && text.text == "Volume") volumeLabel = text;
                ((RectTransform)child).anchoredPosition += new Vector2(-245f, 0f);
            }
            if (volumeLabel != null) volumeLabel.text = Loc.T("Master volume");

            const float x = 245f;
            float y = 120f;
            void SliderRow(string label, float min, float max, float value, UnityEngine.Events.UnityAction<float> set)
            {
                if (volumeLabel != null)
                {
                    var l = Instantiate(volumeLabel, card);
                    l.text = label;
                    l.rectTransform.anchoredPosition = new Vector2(x, y + 26f);
                }
                var s = Instantiate(volumeSlider, card);
                s.onValueChanged.RemoveAllListeners();
                s.minValue = min;
                s.maxValue = max;
                s.SetValueWithoutNotify(value);
                s.onValueChanged.AddListener(set);
                ((RectTransform)s.transform).anchoredPosition = new Vector2(x + (((RectTransform)volumeSlider.transform).anchoredPosition.x + 245f), y);
                y -= 72f;
            }
            void ToggleRow(string label, bool value, UnityEngine.Events.UnityAction<bool> set)
            {
                var t = Instantiate(fullscreenToggle, card);
                t.onValueChanged.RemoveAllListeners();
                t.GetComponentInChildren<Text>(true).text = label;
                t.SetIsOnWithoutNotify(value);
                t.onValueChanged.AddListener(set);
                ((RectTransform)t.transform).anchoredPosition = new Vector2(x + (((RectTransform)fullscreenToggle.transform).anchoredPosition.x + 245f), y);
                y -= 40f;
            }
            SliderRow(Loc.T("Effects"), 0f, 1f, GameSettings.EffectsVolume, GameSettings.SetEffectsVolume);
            SliderRow(Loc.T("Voices"), 0f, 1f, GameSettings.VoicesVolume, GameSettings.SetVoicesVolume);
            SliderRow(Loc.T("Ambience"), 0f, 1f, GameSettings.AmbienceVolume, GameSettings.SetAmbienceVolume);
            SliderRow(Loc.T("UI size"), 0.8f, 1.3f, GameSettings.UiScale, v => { GameSettings.SetUiScale(v); GameSettings.ApplyUiScale(); });
            y += 10f;
            ToggleRow(Loc.T("Head bob"), GameSettings.HeadBob, GameSettings.SetHeadBob);
            ToggleRow(Loc.T("Camera kicks on big moments"), GameSettings.CameraShake, GameSettings.SetCameraShake);
        }

        /// <summary>A copy of <paramref name="template"/> in its place; <paramref name="shift"/> move down a row.</summary>
        private static Button CloneBelow(Button template, string label, string name, Component[] shift)
        {
            var copy = Instantiate(template, template.transform.parent);
            copy.name = name;
            copy.onClick.RemoveAllListeners();
            copy.GetComponentInChildren<Text>(true).text = label;
            copy.transform.SetSiblingIndex(template.transform.GetSiblingIndex());
            foreach (var c in shift)
                if (c != null) ((RectTransform)c.transform).anchoredPosition += new Vector2(0f, -60f);
            return copy;
        }

        private void OpenCharacter()
        {
            if (_creator == null)
            {
                var canvas = mainPanel.transform.parent;
                _creator = CharacterCreator.Create(canvas, StyleButton,
                    uiArt != null ? uiArt.body : null, uiArt != null ? uiArt.display : null,
                    joinField, sensitivitySlider, uiArt != null ? uiArt.panel : null, () => ShowMain(""));
            }
            mainPanel.SetActive(false);
            _creator.transform.SetAsLastSibling();
            _creator.Open();
        }

        private static void SaveIfHost()
        {
            var nm = NetworkManager.Singleton;
            if (nm != null && nm.IsServer) SaveSystem.Instance?.ServerSaveNow();
        }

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
                slotNames[i].placeholder.GetComponent<Text>().text = info.Exists ? info.Name : Loc.F("Name your pub (Pub {0})", i + 1);

                if (!info.Exists) slotInfos[i].text = Loc.T("<i>Empty slot</i>");
                else if (!info.Readable) slotInfos[i].text = Loc.T("<color=#ff8866>Unreadable save</color>");
                else
                {
                    string last = info.LastPlayed.HasValue ? info.LastPlayed.Value.ToLocalTime().ToString("d MMM yyyy, HH:mm") : Loc.T("never");
                    slotInfos[i].text = info.Fresh
                        ? Loc.F("Day 1 · brand new\n<size=17>Last played {0}</size>", last)
                        : Loc.F("Day {0} · {1} · rep {2:0.0}/5 · {3}\n", info.Day, Money.Format(info.TillPence), info.Reputation,
                            info.Tier >= PubGoals.Tiers ? PubGoals.TierName(PubGoals.Tiers) : PubGoals.TierName(info.Tier)) +
                          Loc.F("<size=17>Played {0} · last played {1}</size>", FormatPlayTime(info.PlaySeconds), last);
                }

                slotPlayButtons[i].GetComponentInChildren<Text>().text = info.Exists ? Loc.T("Play") : Loc.T("New pub");
                bool armed = Time.unscaledTime < _deleteArmedUntil[i];
                slotDeleteButtons[i].gameObject.SetActive(info.Exists);
                slotDeleteButtons[i].GetComponentInChildren<Text>().text = armed ? Loc.T("Sure?") : Loc.T("Delete");
            }
        }

        private void DeleteSlot(int slot)
        {
            if (Time.unscaledTime < _deleteArmedUntil[slot])
            {
                SaveSystem.DeleteSlot(slot);
                _deleteArmedUntil[slot] = 0f;
                SetSlotsStatus(Loc.F("Slot {0} deleted.", slot + 1));
            }
            else
            {
                _deleteArmedUntil[slot] = Time.unscaledTime + 3f;
                SetSlotsStatus(Loc.T("Click Delete again to confirm (this can't be undone)."));
            }
            RefreshSlots();
        }

        private async Task PlaySlot(int slot)
        {
            SaveSystem.CurrentSlot = slot;
            if (!SaveSystem.SlotExists(slot)) SaveSystem.CreateSlot(slot, slotNames[slot].text, _skipTutorial != null && _skipTutorial.isOn);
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
            SetSlotsStatus(lanToggle.isOn ? Loc.T("Starting...") : Loc.T("Creating an online game..."));
            try
            {
                if (lanToggle.isOn) SessionManager.Instance.HostLan();
                else await SessionManager.Instance.HostOnlineAsync();
            }
            catch (Exception e)
            {
                SetSlotsStatus(Loc.F("Couldn't start: {0}\nTip: tick \"LAN / direct IP\" on the main menu to play without online services.", Friendly(e)));
            }
        }

        private async Task Join()
        {
            string target = joinField.text;
            SetMainStatus(lanToggle.isOn ? Loc.F("Connecting to {0}...", target) : Loc.T("Joining..."));
            try
            {
                if (lanToggle.isOn) SessionManager.Instance.JoinLan(target);
                else await SessionManager.Instance.JoinOnlineAsync(target);
            }
            catch (Exception e)
            {
                SetMainStatus(Loc.F("Couldn't join: {0}", Friendly(e)));
            }
        }

        private void RefreshMain(NetworkManager nm)
        {
            bool busy = SessionManager.Instance != null && SessionManager.Instance.Busy || (nm != null && nm.IsListening);
            playButton.interactable = joinButton.interactable = !busy;
            foreach (var b in slotPlayButtons) b.interactable = !busy;
            foreach (var b in slotDeleteButtons) b.interactable = !busy;
            joinField.placeholder.GetComponent<Text>().text = lanToggle.isOn ? Loc.T("Host's IP (e.g. 192.168.1.20)") : Loc.T("Join code");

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
            if (_pauseNote != null)
                _pauseNote.text = NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer
                    ? Day.DayClock.Instance != null && Day.DayClock.Instance.Phase != Day.PubPhase.Closed
                        ? Loc.T("Mid-shift: saving keeps the pub as it was when you opened today.")
                        : Loc.T("Saves everything, building included. The pub also saves itself when each day ends.")
                    : Loc.T("Only the host can save the pub.");
            settingsPanel.SetActive(false);
            string code = SessionManager.Instance != null ? SessionManager.Instance.JoinCode : null;
            inviteText.text = code != null
                ? Loc.F("Invite code: <b>{0}</b>", code)
                : NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer ? Loc.T("Hosting on LAN") : Loc.T("Connected");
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
            SaveIfHost(); // host: save (between shifts: everything; mid-shift: as of this morning)
            await SessionManager.Instance.LeaveAsync();
            StartCoroutine(ReloadForMenu(""));
        }

        private void OnClientStopped(bool wasHost)
        {
            if (_leaving) return;
            _leaving = true;
            _ = SessionManager.Instance?.LeaveAsync(); // tidy up the session if the host went away
            StartCoroutine(ReloadForMenu(wasHost ? "" : Loc.T("Disconnected from the game.")));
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

        // ---------------------------------------------------------------- look

        private static readonly Color Gold = new(0.98f, 0.76f, 0.36f), GoldHover = new(1f, 0.85f, 0.5f);
        private static readonly Color Warm = new(0.16f, 0.11f, 0.08f, 0.92f), WarmHover = new(0.26f, 0.18f, 0.12f, 0.95f);
        private static readonly Color Cream = new(1f, 0.94f, 0.84f), InkDark = new(0.17f, 0.09f, 0.03f);

        /// <summary>
        /// The menus' look (runtime: the rounded sprites are generated). Main menu: the pub at dusk behind, a soft dark
        /// gradient on the left with the title and a column of chunky buttons. Other screens: rounded warm cards that
        /// pop in. Gold primary buttons, warm dark secondary ones, every button squashes and clicks.
        /// </summary>
        private void Restyle()
        {
            UiArt.Publish(uiArt);
            Font display = uiArt != null && uiArt.display != null ? uiArt.display : null;
            Font body = uiArt != null && uiArt.body != null ? uiArt.body : null;
            // The glove pointer (hotspot at the index fingertip).
            if (uiArt != null && uiArt.cursor != null) Cursor.SetCursor(uiArt.cursor, new Vector2(20f, 4f), CursorMode.Auto);

            // Each screen fills the window exactly (the builder made them oversized squares centred on screen,
            // so anything anchored to their edges would end up off-screen).
            foreach (var panel in new[] { mainPanel, slotsPanel, pausePanel, settingsPanel })
            {
                if (panel == null) continue;
                var prt = (RectTransform)panel.transform;
                prt.anchorMin = Vector2.zero;
                prt.anchorMax = Vector2.one;
                prt.pivot = new Vector2(0.5f, 0.5f);
                prt.offsetMin = prt.offsetMax = Vector2.zero;
            }

            // Main menu: no card, no full-screen dim; a gradient down the left and the column on top of it.
            var mainImage = mainPanel.GetComponent<Image>();
            if (mainImage != null) mainImage.color = new Color(0f, 0f, 0f, 0.001f);
            var shade = new GameObject("LeftShade", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            var srt = (RectTransform)shade.transform;
            srt.SetParent(mainPanel.transform, false);
            srt.SetAsFirstSibling();
            srt.anchorMin = new Vector2(0f, 0f);
            srt.anchorMax = new Vector2(0f, 1f);
            srt.pivot = new Vector2(0f, 0.5f);
            srt.sizeDelta = new Vector2(1150f, 0f);
            srt.anchoredPosition = Vector2.zero;
            var raw = shade.GetComponent<RawImage>();
            raw.texture = SideGradient();
            raw.raycastTarget = false;
            var mainCard = mainPanel.transform.Find("Card") as RectTransform;
            if (mainCard != null)
            {
                mainCard.anchorMin = mainCard.anchorMax = mainCard.pivot = new Vector2(0f, 0.5f);
                mainCard.anchoredPosition = new Vector2(120f, -10f);
                var img = mainCard.GetComponent<Image>();
                if (img != null) img.color = new Color(0f, 0f, 0f, 0f);
            }

            // Every menu screen.
            foreach (var panel in new[] { mainPanel, slotsPanel, pausePanel, settingsPanel })
            {
                if (panel == null) continue;
                if (panel != mainPanel)
                {
                    var dim = panel.GetComponent<Image>();
                    if (dim != null) dim.color = new Color(0.05f, 0.03f, 0.02f, 0.6f);
                    var card = panel.transform.Find("Card");
                    if (card != null && card.TryGetComponent(out Image cardImage))
                    {
                        cardImage.sprite = PubUi.Rounded;
                        cardImage.type = Image.Type.Sliced;
                        cardImage.color = new Color(0.12f, 0.085f, 0.06f, 0.97f);
                        // The art's wood-and-leather panel with brass corners.
                        if (uiArt != null && uiArt.panel != null) { cardImage.sprite = uiArt.panel; cardImage.color = Color.white; }
                        var sh = card.gameObject.AddComponent<Shadow>();
                        sh.effectColor = new Color(0f, 0f, 0f, 0.45f);
                        sh.effectDistance = new Vector2(0f, -8f);
                        card.gameObject.AddComponent<PopIn>().From = 0.92f;
                    }
                }

                foreach (var text in panel.GetComponentsInChildren<Text>(true))
                {
                    if (body != null) text.font = body;
                    // Headings (the big labels) in the display font.
                    if (text.fontSize >= 40 && display != null) { text.font = display; text.fontStyle = FontStyle.Normal; }
                }
                foreach (var slotRow in panel.GetComponentsInChildren<Image>(true))
                    if (slotRow.name.StartsWith("Slot_"))
                    {
                        slotRow.sprite = PubUi.Rounded;
                        slotRow.type = Image.Type.Sliced;
                        slotRow.color = new Color(0.2f, 0.14f, 0.1f, 1f);
                    }
                foreach (var field in panel.GetComponentsInChildren<InputField>(true))
                {
                    var img = field.GetComponent<Image>();
                    img.sprite = PubUi.RoundedSmall;
                    img.type = Image.Type.Sliced;
                    img.color = new Color(0.07f, 0.05f, 0.04f, 0.9f);
                    field.textComponent.color = Cream;
                    if (field.placeholder is Text ph) ph.color = new Color(1f, 0.9f, 0.75f, 0.4f);
                    field.selectionColor = new Color(1f, 0.76f, 0.36f, 0.4f);
                    field.caretColor = Gold;
                }
                foreach (var slider in panel.GetComponentsInChildren<Slider>(true))
                {
                    if (slider.fillRect != null && slider.fillRect.TryGetComponent(out Image fill)) { fill.sprite = PubUi.RoundedSmall; fill.color = Gold; }
                    if (slider.handleRect != null && slider.handleRect.TryGetComponent(out Image handle)) { handle.sprite = PubUi.Circle; handle.color = Cream; }
                    var bg = slider.transform.Find("Background");
                    if (bg != null && bg.TryGetComponent(out Image bgi)) { bgi.sprite = PubUi.RoundedSmall; bgi.color = new Color(0.07f, 0.05f, 0.04f, 0.9f); }
                }
                foreach (var toggle in panel.GetComponentsInChildren<Toggle>(true))
                {
                    if (toggle.targetGraphic is Image box) { box.sprite = PubUi.RoundedSmall; box.color = new Color(0.07f, 0.05f, 0.04f, 0.9f); }
                    if (toggle.graphic is Image tick) tick.color = Gold;
                }
                foreach (var button in panel.GetComponentsInChildren<Button>(true)) StyleButton(button);
            }

            // The title: big, warm, in the display font.
            if (mainCard != null)
                foreach (var text in mainCard.GetComponentsInChildren<Text>(true))
                {
                    bool title = text.text == "BAROWNER" || text.text == "PINT PULLERS";
                    // (Only the Pint Pullers logo: an older scene can still carry the BarOwner one.)
                    if (title && uiArt != null && uiArt.logo != null && uiArt.logo.name.Contains("PintPullers"))
                    {
                        // The wordmark (its O is a foaming pint) in place of the typed title.
                        var logoGo = new GameObject("Logo", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                        var lrt = (RectTransform)logoGo.transform;
                        lrt.SetParent(text.transform.parent, false);
                        lrt.anchorMin = lrt.anchorMax = lrt.pivot = new Vector2(0.5f, 0.5f);
                        lrt.anchoredPosition = text.rectTransform.anchoredPosition + new Vector2(0f, 20f);
                        lrt.sizeDelta = new Vector2(540f, 189f);
                        var logo = logoGo.GetComponent<Image>();
                        logo.sprite = uiArt.logo;
                        logo.preserveAspect = true;
                        logo.raycastTarget = false;
                        logoGo.AddComponent<PopIn>().From = 0.85f;
                        text.gameObject.SetActive(false);
                    }
                    else if (title)
                    {
                        text.text = Loc.T("Pint Pullers");
                        text.fontSize = 92;
                        text.color = Cream;
                        text.horizontalOverflow = HorizontalWrapMode.Overflow;
                        text.rectTransform.sizeDelta = new Vector2(640f, 120f);
                        var sh = text.gameObject.AddComponent<Shadow>();
                        sh.effectColor = new Color(0f, 0f, 0f, 0.55f);
                        sh.effectDistance = new Vector2(0f, -5f);
                    }
                    else if (text.text.StartsWith("Your own run-down local"))
                    {
                        text.color = new Color(1f, 0.85f, 0.6f, 0.85f);
                        text.fontSize = 22;
                    }
                }
        }

        private void StyleButton(Button b)
        {
            bool primary = b == playButton || b == resumeButton || b == joinButton || b.name == "DoneButton"
                           || System.Array.IndexOf(slotPlayButtons, b) >= 0;
            bool danger = System.Array.IndexOf(slotDeleteButtons, b) >= 0;
            var img = b.GetComponent<Image>();
            if (img != null)
            {
                img.sprite = PubUi.RoundedSmall;
                img.type = Image.Type.Sliced;
                img.color = Color.white; // the ColorBlock below does the colouring
            }
            Sprite art = uiArt == null ? null : primary ? uiArt.buttonGold : danger ? uiArt.buttonRed : uiArt.buttonDark;
            Sprite artPressed = uiArt == null ? null : primary ? uiArt.buttonGoldPressed : danger ? uiArt.buttonRedPressed : uiArt.buttonDarkPressed;
            var colours = b.colors;
            if (art != null && img != null)
            {
                // The enamel-sign buttons: the art carries the colour; tint only for hover and disabled.
                img.sprite = art;
                img.pixelsPerUnitMultiplier = 2f; // 32 px borders on 48 px buttons
                colours.normalColor = new Color(0.94f, 0.94f, 0.94f);
                colours.highlightedColor = Color.white;
                colours.selectedColor = colours.normalColor;
                colours.pressedColor = Color.white;
                colours.disabledColor = new Color(0.55f, 0.55f, 0.55f, 0.7f);
                colours.colorMultiplier = 1f;
                colours.fadeDuration = 0.08f;
                b.colors = colours;
                var t = b.GetComponentInChildren<Text>(true);
                if (t != null) { t.color = primary ? InkDark : Cream; t.fontStyle = FontStyle.Bold; t.rectTransform.anchoredPosition = new Vector2(0f, 2f); }
                if (!b.TryGetComponent(out PressScale press)) press = b.gameObject.AddComponent<PressScale>();
                press.Hover = 1.03f; press.Pressed = 0.97f; press.PressedSprite = artPressed;
                b.onClick.AddListener(() => Audio.Sfx.Ui(Audio.Sfx.Click, 0.6f));
                return;
            }
            colours.normalColor = primary ? Gold : danger ? new Color(0.55f, 0.2f, 0.17f, 0.95f) : Warm;
            colours.highlightedColor = primary ? GoldHover : danger ? new Color(0.75f, 0.28f, 0.22f, 1f) : WarmHover;
            colours.selectedColor = colours.normalColor;
            colours.pressedColor = colours.normalColor * 0.85f;
            colours.disabledColor = new Color(0.3f, 0.25f, 0.22f, 0.6f);
            colours.colorMultiplier = 1f;
            colours.fadeDuration = 0.08f;
            b.colors = colours;
            var label = b.GetComponentInChildren<Text>(true);
            if (label != null)
            {
                label.color = primary ? InkDark : Cream;
                label.fontStyle = FontStyle.Bold;
            }
            if (b.GetComponent<PressScale>() == null) { var ps = b.gameObject.AddComponent<PressScale>(); ps.Hover = 1.03f; ps.Pressed = 0.95f; }
            b.onClick.AddListener(() => Audio.Sfx.Ui(Audio.Sfx.Click, 0.6f));
        }

        /// <summary>Warm near-black on the left fading to nothing by the middle of the screen.</summary>
        private static Texture2D SideGradient()
        {
            var tex = new Texture2D(256, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            for (int x = 0; x < 256; x++)
            {
                float k = x / 255f;
                float a = Mathf.Lerp(0.88f, 0f, Mathf.SmoothStep(0f, 1f, k));
                tex.SetPixel(x, 0, new Color(0.06f, 0.035f, 0.02f, a));
            }
            tex.Apply();
            return tex;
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
                    ? Loc.F("Hosting · {0}/{1}{2} · Esc: menu", nm.ConnectedClientsIds.Count, SessionManager.MaxPlayers, (code != null ? Loc.F(" · Invite code {0}", code) : ""))
                    : Loc.T("Connected · Esc: menu");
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
                return Loc.T("this project isn't linked to Unity Cloud yet (Edit > Project Settings > Services).");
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
