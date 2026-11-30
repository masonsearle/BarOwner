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
        private Toggle _skipTutorial, _tipsToggle, _emptyPub;
        private Button _languageButton;
        private RectTransform _netPill;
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
            // Back: Esc, or Start / B on a pad (B is right-click in build mode, so not there).
            var pad = Gamepad.current;
            bool back = kb != null && kb.escapeKey.wasPressedThisFrame
                        || pad != null && (pad.startButton.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame && !BuildMode.IsActive && AnyOpen);
            if (_controls != null && _controls.IsOpen) back = false; // (the Controls card handles its own Esc)
            if (!inGame && back && slotsPanel.activeSelf) ShowMain("");
            if (inGame && back)
            {
                if (QuickPickPanel.IsOpen) QuickPickPanel.Close();
                else if (FridgePanel.IsOpen) FridgePanel.Close();
                else if (CustomerPanel.IsOpen) CustomerPanel.Close();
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

            AnyOpen = (_creator != null && _creator.IsOpen) || (_controls != null && _controls.IsOpen) || mainPanel.activeSelf || pausePanel.activeSelf || settingsPanel.activeSelf || slotsPanel.activeSelf
                      || CustomerPanel.IsOpen || FridgePanel.IsOpen || QuickPickPanel.IsOpen || LaptopScreen.IsOpen || PhoneScreen.IsOpen || BuildMode.IsActive || BugReporter.IsOpen;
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

            // New pubs start with a small working bar; this starts with an empty room instead.
            _emptyPub = Instantiate(_skipTutorial, _skipTutorial.transform.parent);
            _emptyPub.name = "EmptyPubToggle";
            _emptyPub.onValueChanged.RemoveAllListeners();
            _emptyPub.SetIsOnWithoutNotify(false);
            var ert = (RectTransform)_emptyPub.transform;
            ert.anchoredPosition = srt.anchoredPosition + new Vector2(0f, -32f);
            ert.sizeDelta = new Vector2(380f, 30f);
            _emptyPub.GetComponentInChildren<Text>(true).text = Loc.T("Empty pub: build it all yourself");

            // Settings: turn the guide (objectives, unlock cards, tips) off and on.
            _tipsToggle = Instantiate(fullscreenToggle, fullscreenToggle.transform.parent);
            _tipsToggle.name = "TipsToggle";
            _tipsToggle.onValueChanged.RemoveAllListeners();
            _tipsToggle.GetComponentInChildren<Text>(true).text = Loc.T("Tutorial and tips");
            _tipsToggle.SetIsOnWithoutNotify(GameSettings.Tips);
            _tipsToggle.onValueChanged.AddListener(GameSettings.SetTips);

            AddComfortControls();

            // Language (only once there's a translation to pick): click to step through them; the menu reloads.
            var languages = Loc.Available();
            if (languages.Count > 1)
            {
                _languageButton = Instantiate(settingsBackButton, settingsBackButton.transform.parent);
                _languageButton.name = "LanguageButton";
                _languageButton.onClick.RemoveAllListeners();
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

        /// <summary>One line of the settings card: a caption (and a value readout) over a slider, or a toggle.</summary>
        private sealed class SettingRow
        {
            public Text Label, Value;
            public Slider Slider;
            public Toggle Toggle;
            public Button Button;
            public Func<float, string> Format;
        }

        private readonly System.Collections.Generic.List<SettingRow> _settingsLeft = new(), _settingsRight = new(), _settingsScreen = new();
        private ControlsScreen _controls;

        /// <summary>The caption the builder put above a slider (the sibling just before it).</summary>
        private static Text CaptionOf(Slider s)
        {
            int i = s.transform.GetSiblingIndex();
            return i > 0 ? s.transform.parent.GetChild(i - 1).GetComponent<Text>() : null;
        }

        /// <summary>
        /// Settings (GDD L8): effects / voices / ambience volume, UI size, head bob, camera kicks, next to the builder's
        /// sensitivity, field of view, volume and fullscreen. Placed by <see cref="LayoutSettings"/>.
        /// </summary>
        private void AddComfortControls()
        {
            var card = settingsBackButton.transform.parent;
            var volumeLabel = CaptionOf(volumeSlider);
            if (volumeLabel != null) volumeLabel.text = Loc.T("Master volume");

            SettingRow Existing(Slider s, Func<float, string> format) => new() { Label = CaptionOf(s), Slider = s, Format = format };
            SettingRow NewSlider(string label, float min, float max, float value, UnityEngine.Events.UnityAction<float> set, Func<float, string> format)
            {
                var s = Instantiate(volumeSlider, card);
                s.name = "Slider_" + label;
                s.onValueChanged.RemoveAllListeners();
                s.minValue = min;
                s.maxValue = max;
                s.SetValueWithoutNotify(value);
                s.onValueChanged.AddListener(set);
                Text l = null;
                if (volumeLabel != null) { l = Instantiate(volumeLabel, card); l.text = label; }
                return new SettingRow { Label = l, Slider = s, Format = format };
            }
            SettingRow NewToggle(string label, bool value, UnityEngine.Events.UnityAction<bool> set)
            {
                var t = Instantiate(fullscreenToggle, card);
                t.name = "Toggle_" + label;
                t.onValueChanged.RemoveAllListeners();
                t.GetComponentInChildren<Text>(true).text = label;
                t.SetIsOnWithoutNotify(value);
                t.onValueChanged.AddListener(set);
                return new SettingRow { Toggle = t };
            }
            static string Percent(float v) => $"{v * 100f:0}%";

            _settingsLeft.Add(Existing(sensitivitySlider, v => $"{v:0.0}×"));
            _settingsLeft.Add(Existing(fovSlider, v => $"{v:0}°"));
            _settingsLeft.Add(NewToggle(Loc.T("Head bob"), GameSettings.HeadBob, GameSettings.SetHeadBob));
            _settingsLeft.Add(NewToggle(Loc.T("Camera kicks on big moments"), GameSettings.CameraShake, GameSettings.SetCameraShake));
            _settingsLeft.Add(new SettingRow { Toggle = _tipsToggle });
            // Key rebinding (GDD L8) on its own card.
            var keys = Instantiate(settingsBackButton, card);
            keys.name = "ChangeKeysButton";
            keys.onClick.RemoveAllListeners();
            keys.GetComponentInChildren<Text>(true).text = Loc.T("Change keys…");
            keys.onClick.AddListener(OpenControls);
            _settingsLeft.Add(new SettingRow { Button = keys });

            // Screen: graphics preset (Low / Medium / High), UI size, fullscreen, VSync.
            var graphics = NewSlider(Loc.T("Graphics"), 0f, 2f, GameSettings.Graphics, v => GameSettings.SetGraphics(Mathf.RoundToInt(v)),
                v => Mathf.RoundToInt(v) switch { 0 => Loc.T("Low"), 1 => Loc.T("Medium"), _ => Loc.T("High") });
            graphics.Slider.wholeNumbers = true;
            _settingsScreen.Add(graphics);
            _settingsScreen.Add(NewSlider(Loc.T("UI size"), 0.8f, 1.3f, GameSettings.UiScale, v => { GameSettings.SetUiScale(v); GameSettings.ApplyUiScale(); }, Percent));
            _settingsScreen.Add(new SettingRow { Toggle = fullscreenToggle });
            _settingsScreen.Add(NewToggle(Loc.T("VSync (smooth, no tearing)"), GameSettings.VSync, GameSettings.SetVSync));

            _settingsRight.Add(Existing(volumeSlider, Percent));
            _settingsRight.Add(NewSlider(Loc.T("Effects"), 0f, 1f, GameSettings.EffectsVolume, GameSettings.SetEffectsVolume, Percent));
            _settingsRight.Add(NewSlider(Loc.T("Voices"), 0f, 1f, GameSettings.VoicesVolume, GameSettings.SetVoicesVolume, Percent));
            _settingsRight.Add(NewSlider(Loc.T("Ambience"), 0f, 1f, GameSettings.AmbienceVolume, GameSettings.SetAmbienceVolume, Percent));
        }

        /// <summary>
        /// The settings card, laid out in one go (after the styling): title, two columns ("Controls and screen",
        /// "Sound") with left-aligned captions and a live value on the right of each slider, then Back (and Language)
        /// along the bottom, all inside the frame's stitching.
        /// </summary>
        private void LayoutSettings()
        {
            var card = (RectTransform)settingsBackButton.transform.parent;
            Text title = null;
            foreach (Transform child in card)
                if (child.TryGetComponent(out Text t) && t.text == "SETTINGS") title = t;
            Font body = uiArt != null && uiArt.body != null ? uiArt.body : null;

            const float colW = 360f, gap = 60f, sliderStep = 74f, toggleStep = 44f;
            float inset = HudKit.FrameSprite != null ? HudKit.FrameInset : 36f;
            var placed = new System.Collections.Generic.List<RectTransform>();
            void Place(RectTransform rt, float x, float y, float w, float h, Vector2 pivot)
            {
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = pivot;
                rt.anchoredPosition = new Vector2(x, y);
                rt.sizeDelta = new Vector2(w, h);
                placed.Add(rt);
            }

            // Laid out downwards from y = 0 at the top of the content; centred on the card at the end.
            float y = 0f;
            if (title != null) { Place(title.rectTransform, 0f, y, 600f, 60f, new Vector2(0.5f, 1f)); title.alignment = TextAnchor.MiddleCenter; }
            y -= 76f;

            float Column(System.Collections.Generic.List<SettingRow> rows, string heading, float cx)
            {
                float left = cx - colW / 2f, cy = y;
                var head = PubUi.Label(card, heading, Vector2.zero, Vector2.zero, 17, Gold, TextAnchor.MiddleLeft, FontStyle.Bold);
                if (body != null) head.font = body;
                Place(head.rectTransform, left, cy, colW, 24f, new Vector2(0f, 1f));
                var rule = PubUi.Img(card, "Rule", Vector2.zero, Vector2.zero, new Color(1f, 0.85f, 0.55f, 0.18f), null);
                Place(rule.rectTransform, left, cy - 30f, colW, 2f, new Vector2(0f, 1f));
                cy -= 46f;
                foreach (var row in rows)
                {
                    if (row.Slider != null)
                    {
                        if (row.Label != null)
                        {
                            row.Label.alignment = TextAnchor.MiddleLeft;
                            row.Label.fontSize = 20;
                            Place(row.Label.rectTransform, left, cy, colW - 90f, 28f, new Vector2(0f, 1f));
                            row.Value = Instantiate(row.Label, card);
                            row.Value.name = "Value";
                            row.Value.alignment = TextAnchor.MiddleRight;
                            row.Value.color = new Color(1f, 0.85f, 0.6f, 0.8f);
                            Place(row.Value.rectTransform, left + colW, cy, 90f, 28f, new Vector2(1f, 1f));
                            var r = row;
                            r.Value.text = r.Format(r.Slider.value);
                            r.Slider.onValueChanged.AddListener(v => r.Value.text = r.Format(v));
                        }
                        Place((RectTransform)row.Slider.transform, left, cy - 36f, colW, 22f, new Vector2(0f, 1f));
                        cy -= sliderStep;
                    }
                    else if (row.Toggle != null)
                    {
                        Place((RectTransform)row.Toggle.transform, left, cy, colW, 32f, new Vector2(0f, 1f));
                        cy -= toggleStep;
                    }
                    else if (row.Button != null)
                    {
                        Place((RectTransform)row.Button.transform, left, cy - 4f, colW, 44f, new Vector2(0f, 1f));
                        cy -= 56f;
                    }
                }
                return cy;
            }
            float leftEnd = Column(_settingsLeft, Loc.T("CONTROLS AND VIEW"), -(colW + gap));
            float midEnd = Column(_settingsRight, Loc.T("SOUND"), 0f);
            float rightEnd = Column(_settingsScreen, Loc.T("SCREEN"), colW + gap);
            y = Mathf.Min(leftEnd, Mathf.Min(midEnd, rightEnd)) - 14f;

            // Buttons along the bottom.
            if (_languageButton != null)
            {
                Place((RectTransform)_languageButton.transform, -130f, y, 240f, 48f, new Vector2(0.5f, 1f));
                Place((RectTransform)settingsBackButton.transform, 130f, y, 240f, 48f, new Vector2(0.5f, 1f));
            }
            else Place((RectTransform)settingsBackButton.transform, 0f, y, 240f, 48f, new Vector2(0.5f, 1f));
            y -= 48f;

            float height = -y;
            foreach (var rt in placed) rt.anchoredPosition += new Vector2(0f, height / 2f);
            card.sizeDelta = new Vector2(colW * 3f + gap * 2f + inset * 2f, height + inset * 2f);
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
            if (!SaveSystem.SlotExists(slot)) SaveSystem.CreateSlot(slot, slotNames[slot].text, _skipTutorial != null && _skipTutorial.isOn, _emptyPub != null && _emptyPub.isOn);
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
            foreach (var row in _settingsLeft) if (row.Value != null) row.Value.text = row.Format(row.Slider.value);
            foreach (var row in _settingsRight) if (row.Value != null) row.Value.text = row.Format(row.Slider.value);
            foreach (var row in _settingsScreen) if (row.Value != null) row.Value.text = row.Format(row.Slider.value);
            mainPanel.SetActive(false);
            pausePanel.SetActive(false);
            AnyOpen = true;
        }

        /// <summary>Settings → Change keys: the Controls card over the settings (back returns to them).</summary>
        private void OpenControls()
        {
            if (_controls == null)
                _controls = ControlsScreen.Create(settingsPanel.transform.parent, StyleButton,
                    uiArt != null ? uiArt.body : null, uiArt != null ? uiArt.display : null, () => settingsPanel.SetActive(true));
            settingsPanel.SetActive(false);
            _controls.Open();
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
            GamepadCursor.Create(uiArt != null ? uiArt.cursor : null);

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
                        // The art's wood-and-leather panel with brass corners; the card grows so its content sits
                        // inside the stitching (the settings card sizes itself in LayoutSettings).
                        if (panel == settingsPanel) HudKit.Frame(cardImage);
                        else HudKit.FrameAndGrow(cardImage, panel == slotsPanel ? 30f : 40f);
                        // (The pause card gained Save and a longer note below the builder's last row.)
                        if (panel == pausePanel) cardImage.rectTransform.sizeDelta = new Vector2(cardImage.rectTransform.sizeDelta.x,
                            Mathf.Max(cardImage.rectTransform.sizeDelta.y, 560f + 2f * HudKit.FrameInset));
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
                    if (slider.fillRect != null && slider.fillRect.TryGetComponent(out Image fill))
                    {
                        fill.sprite = PubUi.RoundedSmall; fill.color = Gold;
                        if (uiArt != null && uiArt.sliderFill != null) { fill.sprite = uiArt.sliderFill; fill.type = Image.Type.Sliced; fill.color = Color.white; fill.pixelsPerUnitMultiplier = 2f; }
                    }
                    if (slider.handleRect != null && slider.handleRect.TryGetComponent(out Image handle))
                    {
                        handle.sprite = PubUi.Circle; handle.color = Cream;
                        if (uiArt != null && uiArt.sliderKnob != null) { handle.sprite = uiArt.sliderKnob; handle.type = Image.Type.Simple; handle.preserveAspect = true; handle.color = Color.white; }
                    }
                    var bg = slider.transform.Find("Background");
                    if (bg != null && bg.TryGetComponent(out Image bgi))
                    {
                        bgi.sprite = PubUi.RoundedSmall; bgi.color = new Color(0.07f, 0.05f, 0.04f, 0.9f);
                        if (uiArt != null && uiArt.sliderTrack != null) { bgi.sprite = uiArt.sliderTrack; bgi.type = Image.Type.Sliced; bgi.color = Color.white; bgi.pixelsPerUnitMultiplier = 2f; }
                    }
                }
                foreach (var toggle in panel.GetComponentsInChildren<Toggle>(true)) StyleToggle(toggle, body, uiArt);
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

            // Who's in and the invite code: a small pill bottom left, clear of the clock bar along the top.
            if (netStatus != null)
            {
                if (netStatus.TryGetComponent(out Outline netOutline)) Destroy(netOutline);
                if (body != null) netStatus.font = body;
                netStatus.fontSize = 17;
                netStatus.supportRichText = true;
                var nrt = netStatus.rectTransform;
                nrt.anchorMin = nrt.anchorMax = nrt.pivot = Vector2.zero;
                nrt.anchoredPosition = new Vector2(20f, 16f);
                _netPill = HudKit.Pillify(netStatus, HudKit.PillDark, new Vector2(14f, 6f));
                _netPill.gameObject.SetActive(false);
            }

            var playLabel = playButton.GetComponentInChildren<Text>(true);
            if (playLabel != null) playLabel.text = Loc.T("Play");
            LayoutSettings();

            // Card titles on the art's brass plaque (the slots card's line under its title moves down to clear it).
            foreach (var panel in new[] { slotsPanel, pausePanel, settingsPanel })
                foreach (var t in panel.GetComponentsInChildren<Text>(true))
                {
                    if (t.text == "YOUR PUBS" || t.text == "PAUSED" || t.text == "SETTINGS") HudKit.Ribbon(t);
                    else if (UiArt.Get(a => a.ribbon) != null && t.text.StartsWith("Pick a save slot")) t.rectTransform.anchoredPosition += new Vector2(0f, -14f);
                }
        }

        /// <summary>
        /// A checkbox row: a 26-unit box at the left, the caption beside it. (The default control's caption box was
        /// 27 units high, too short for 22 pt in these fonts, so Unity dropped the line and only the box showed.)
        /// </summary>
        private static void StyleToggle(Toggle toggle, Font body, UiArt art)
        {
            if (toggle.targetGraphic is Image box)
            {
                box.sprite = PubUi.RoundedSmall;
                box.type = Image.Type.Sliced;
                box.color = new Color(0.07f, 0.05f, 0.04f, 0.95f);
                var brt = box.rectTransform;
                brt.anchorMin = brt.anchorMax = brt.pivot = new Vector2(0f, 0.5f);
                brt.anchoredPosition = Vector2.zero;
                brt.sizeDelta = new Vector2(26f, 26f);
                if (!box.TryGetComponent(out Outline ring)) ring = box.gameObject.AddComponent<Outline>();
                ring.effectColor = new Color(1f, 0.85f, 0.55f, 0.35f);
                ring.effectDistance = new Vector2(1f, -1f);
                if (art != null && art.checkBox != null) { box.sprite = art.checkBox; box.color = Color.white; box.pixelsPerUnitMultiplier = 2.4f; ring.enabled = false; }
            }
            if (toggle.graphic is Image tick)
            {
                tick.color = Gold;
                var trt = tick.rectTransform;
                trt.anchorMin = Vector2.zero;
                trt.anchorMax = Vector2.one;
                trt.offsetMin = new Vector2(3f, 3f);
                trt.offsetMax = new Vector2(-3f, -3f);
                if (art != null && art.checkTick != null) { tick.sprite = art.checkTick; tick.type = Image.Type.Simple; tick.preserveAspect = true; tick.color = Color.white; }
            }
            var label = toggle.GetComponentInChildren<Text>(true);
            if (label != null)
            {
                if (body != null) label.font = body;
                label.fontSize = Mathf.Min(label.fontSize, 20);
                label.alignment = TextAnchor.MiddleLeft;
                label.verticalOverflow = VerticalWrapMode.Overflow;
                label.horizontalOverflow = HorizontalWrapMode.Wrap;
                label.color = Cream;
                var lrt = label.rectTransform;
                lrt.anchorMin = Vector2.zero;
                lrt.anchorMax = Vector2.one;
                lrt.offsetMin = new Vector2(38f, 0f);
                lrt.offsetMax = Vector2.zero;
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
                    ? Loc.F("Hosting · {0}/{1} players{2}", nm.ConnectedClientsIds.Count, SessionManager.MaxPlayers, (code != null ? Loc.F(" · invite code <b>{0}</b>", code) : ""))
                    : Loc.T("Connected to a mate's pub");
            }
            if (netStatus.text != text) netStatus.text = text;
            if (_netPill != null && _netPill.gameObject.activeSelf != text.Length > 0) _netPill.gameObject.SetActive(text.Length > 0);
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
