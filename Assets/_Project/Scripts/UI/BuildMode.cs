using System;
using System.Collections.Generic;
using BarOwner.Bar;
using BarOwner.Building;
using BarOwner.Day;
using BarOwner.Decor;
using BarOwner.Player;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.UI
{
    /// <summary>
    /// Build mode (press B while the pub is closed): the camera lifts to an overhead view with a grid.
    ///   Furniture / Decor: LMB place · click something to move it · Q/R rotate · Alt free placement · X sell
    ///   Walls: click, or drag to build a run of wall (walls sit on half-metre grid lines)
    ///   Rooms: drag a rectangle to paint floor as customer area / staff only (or clear it)
    ///   WASD pan · Scroll zoom · RMB cancel · B / Esc leave
    /// A green ghost shows where it'll go; red means it overlaps something or isn't allowed there.
    /// The server re-checks every request. Local to each player (co-op friendly).
    /// </summary>
    public class BuildMode : MonoBehaviour
    {
        private enum Tab { Furniture, Walls, Bar, FitOut, Decor, Rooms, Floors, Kitchen, Roof }

        private static BuildMode _instance;

        [Header("Scene")]
        [SerializeField] private Camera buildCamera;
        [SerializeField] private Renderer gridRenderer;
        [SerializeField] private Renderer roomOverlay;
        [SerializeField] private Material ghostOk;
        [SerializeField] private Material ghostBad;
        [SerializeField, Tooltip("Blue: the planned run of wall while dragging.")] private Material ghostPlan;
        [SerializeField, Tooltip("Ceilings etc. hidden from the build camera.")] private int hiddenLayer = 10;

        [Header("UI")]
        [SerializeField] private GameObject panel;
        [SerializeField] private RectTransform catalogueContent;
        [SerializeField] private Button buttonTemplate;
        [SerializeField] private Button furnitureTab;
        [SerializeField] private Button wallsTab;
        [SerializeField] private Button barTab;
        [SerializeField, Tooltip("Toilets and office.")] private Button fitOutTab;
        [SerializeField] private Button decorTab;
        [SerializeField] private Button roomsTab;
        [SerializeField, Tooltip("Floor finishes and outdoor surfaces.")] private Button floorsTab;
        [SerializeField, Tooltip("Kitchen kit: fridge, fryer, grill, oven, pass, menu board.")] private Button kitchenTab;
        [SerializeField] private Button closeButton;
        [SerializeField] private Text statusText;

        [Header("Camera")]
        [SerializeField] private float minHeight = 5f;
        [SerializeField] private float maxHeight = 24f;
        [SerializeField] private float panSpeed = 9f;
        [SerializeField] private Vector2 siteMin = new(-12f, -9f);
        [SerializeField] private Vector2 siteMax = new(17f, 15f);

        public static bool IsActive => _instance != null && _instance._active;
        /// <summary>Has this player been in build mode this session (the day 2 "make it yours" goal)?</summary>
        public static bool EverOpened { get; private set; }
        /// <summary>The camera build mode looks through (null when not building).</summary>
        public static Camera ActiveCamera => IsActive ? _instance.buildCamera : null;

        /// <summary>The tutorial's pointers: catalogue items to point out (gold) and the tab they're on (pulses).</summary>
        public static Func<FurnitureType, bool> Recommend { get; private set; }
        public static string RecommendTab { get; private set; } // "Bar", "Furniture", "FitOut", "Decor", "Kitchen", "Walls"
        private static int _recommendVersion;

        /// <summary>Point the catalogue at something (null, null to stop). Pass the same delegate each time.</summary>
        public static void SetRecommendation(string tab, Func<FurnitureType, bool> items)
        {
            if (tab == RecommendTab && items == Recommend) return;
            RecommendTab = tab;
            Recommend = items;
            _recommendVersion++;
        }

        /// <summary>What a tab needs unlocked first (the first week), or null.</summary>
        private static Feature? TabNeeds(Tab t) => t switch
        {
            Tab.Decor or Tab.Floors => Feature.Decor,
            Tab.Kitchen => Feature.Kitchen,
            Tab.Walls or Tab.Rooms or Tab.Roof => Feature.Building,
            _ => null,
        };

        private Button TabButton(Tab t) => t switch
        {
            Tab.Furniture => furnitureTab, Tab.Walls => wallsTab, Tab.Bar => barTab, Tab.FitOut => fitOutTab,
            Tab.Decor => decorTab, Tab.Rooms => roomsTab, Tab.Floors => floorsTab, Tab.Roof => _roofTab, _ => kitchenTab,
        };

        private static readonly Color Locked = new(0.3f, 0.28f, 0.26f);
        private static readonly Color Suggested = new(1f, 0.82f, 0.38f);
        private string _recommendSeen;

        private static readonly Color TabOn = new(0.95f, 0.78f, 0.45f);
        private static readonly Color TabOff = new(0.45f, 0.4f, 0.35f);

        private bool _active;
        private Camera _playerCamera;
        private Vector3 _focus;
        private float _height = 12f;
        private Tab _tab = Tab.Furniture;

        // What's in hand: a new purchase, or something being moved.
        private GameObject _ghost;
        private readonly List<Renderer> _ghostRenderers = new();
        private BoxCollider _footprint;
        private FurnitureType? _buyingFurniture;
        private DecorType? _buyingDecor;
        private Placeable _moving;
        private bool _structure;                          // snaps to half-metre lines, turns in 90° steps
        private PlacementKind _placement = PlacementKind.Furniture;
        private float _yaw;
        private bool _ghostValid;
        private bool _ghostShowsValid = true;
        private Vector3? _dragStart;
        private readonly List<GameObject> _runGhosts = new();
        private float _camYaw;          // build camera heading (Z / C or middle-drag to turn it)
        private float _camYawTarget;

        // Rooms tab.
        private RoomType? _paintType;
        private FloorFinish _floorFinish = FloorFinish.Patio;
        private WallFinish? _wallFinish;            // set = papering walls instead of laying floor
        private readonly HashSet<ulong> _papered = new(); // wall pieces done this drag
        private GameObject _paintRect;
        private Texture2D _overlayTexture;
        private float _nextOverlayRefresh;
        private bool _overlayDirty = true;

        private void Awake()
        {
            _instance = this;
            panel.SetActive(false);
            buttonTemplate.gameObject.SetActive(false);
            PictureCards();
            if (gridRenderer != null) _gridBaseY = gridRenderer.transform.position.y;
            if (roomOverlay != null) _overlayBaseY = roomOverlay.transform.position.y;
            MakeResponsive();
            RefreshKeyHints();
            GameInput.Changed += RefreshKeyHints;
            if (buildCamera != null) buildCamera.enabled = false;
            if (gridRenderer != null)
            {
                gridRenderer.gameObject.SetActive(false);
                gridRenderer.material.mainTexture = MakeGridTexture();
                Vector3 size = gridRenderer.transform.lossyScale;
                gridRenderer.material.mainTextureScale = new Vector2(size.x, size.y); // one tile per metre
            }
            if (roomOverlay != null) roomOverlay.gameObject.SetActive(false);
            furnitureTab.onClick.AddListener(() => SetTab(Tab.Furniture));
            wallsTab.onClick.AddListener(() => SetTab(Tab.Walls));
            barTab.onClick.AddListener(() => SetTab(Tab.Bar));
            fitOutTab.onClick.AddListener(() => SetTab(Tab.FitOut));
            decorTab.onClick.AddListener(() => SetTab(Tab.Decor));
            roomsTab.onClick.AddListener(() => SetTab(Tab.Rooms));
            floorsTab.onClick.AddListener(() => SetTab(Tab.Floors));
            if (kitchenTab != null) kitchenTab.onClick.AddListener(() => SetTab(Tab.Kitchen));
            closeButton.onClick.AddListener(Exit);
            MakeFloorButton();
            MakeRoofTab();
            RoomPainter.Changed += MarkOverlayDirty;
            RoomBuilder.Changed += MarkOverlayDirty;
            Placeable.SeatsChanged += MarkCatalogueDirty;
        }

        /// <summary>
        /// The builder made the bar a fixed 1900 units wide around the middle; with a bigger UI size (or a squarer
        /// screen) the canvas is narrower than that and both ends were cut off. Stretch it to the screen instead:
        /// title and tabs pinned left, Done and the key help pinned right, the item row and status line stretch.
        /// </summary>
        private void MakeResponsive()
        {
            var prt = (RectTransform)panel.transform;
            if (prt.anchorMin.x != prt.anchorMax.x) return; // done already
            float half = prt.sizeDelta.x / 2f;
            prt.anchorMin = new Vector2(0f, prt.anchorMin.y);
            prt.anchorMax = new Vector2(1f, prt.anchorMax.y);
            prt.sizeDelta = new Vector2(-16f, prt.sizeDelta.y);
            prt.anchoredPosition = new Vector2(0f, prt.anchoredPosition.y);
            Text help = null;
            foreach (Transform child in panel.transform)
            {
                var rt = (RectTransform)child;
                if (rt.anchorMin != rt.anchorMax || child == buttonTemplate.transform) continue;
                Vector2 p = rt.anchoredPosition;
                if (child == catalogueContent || child == statusText.transform)
                {
                    float margin = half - rt.sizeDelta.x / 2f;
                    rt.anchorMin = new Vector2(0f, 0.5f);
                    rt.anchorMax = new Vector2(1f, 0.5f);
                    rt.sizeDelta = new Vector2(-2f * margin, rt.sizeDelta.y);
                    rt.anchoredPosition = new Vector2(0f, p.y);
                }
                else if (child == closeButton.transform)
                {
                    rt.anchorMin = rt.anchorMax = new Vector2(1f, 0.5f);
                    rt.anchoredPosition = new Vector2(p.x - half, p.y);
                }
                else if (child.name == "Help" && child.TryGetComponent(out help)) { }
                else
                {
                    rt.anchorMin = rt.anchorMax = new Vector2(0f, 0.5f);
                    rt.anchoredPosition = new Vector2(p.x + half, p.y);
                    // Tab captions shrink to fit ("Floors/Walls" ran out of its button).
                    if (child.GetComponent<Button>() != null && child.GetComponentInChildren<Text>() is { } caption)
                    {
                        caption.resizeTextForBestFit = true;
                        caption.resizeTextMinSize = 12;
                        caption.resizeTextMaxSize = caption.fontSize;
                    }
                }
            }
            // The key help moves down to the status line, on the right, so it can't run into the tabs.
            if (help != null)
            {
                var hrt = help.rectTransform;
                hrt.anchorMin = hrt.anchorMax = hrt.pivot = new Vector2(1f, 0.5f);
                hrt.sizeDelta = new Vector2(720f, 34f);
                hrt.anchoredPosition = new Vector2(-20f, ((RectTransform)statusText.transform).anchoredPosition.y);
                help.fontSize = 14;
                _help = help;
                help.color = new Color(1f, 0.9f, 0.76f, 0.6f);
                var srt = (RectTransform)statusText.transform;
                srt.offsetMax = new Vector2(srt.offsetMax.x - 740f, srt.offsetMax.y);
            }
        }

        private Text _help;
        private float _fixtureTurn;

        /// <summary>The key help and the Done button in the player's own keys (they can be rebound, GDD L8).</summary>
        private void RefreshKeyHints()
        {
            string K(GameAction a) => GameInput.Label(a);
            if (_help != null)
                _help.text = Loc.F("LMB place / pick up · drag walls & rooms · RMB cancel · {0}/{1} rotate · Alt free · {2} sell · {3}{4}{5}{6}/Scroll move · {7}/{8} or MMB turn view",
                    K(GameAction.RotateLeft), K(GameAction.RotateRight), K(GameAction.Sell),
                    K(GameAction.MoveForward), K(GameAction.MoveLeft), K(GameAction.MoveBack), K(GameAction.MoveRight),
                    K(GameAction.TurnViewLeft), K(GameAction.TurnViewRight));
            var done = closeButton != null ? closeButton.GetComponentInChildren<Text>() : null;
            if (done != null) done.text = Loc.F("Done  [{0}]", K(GameAction.Build));
        }

        private void OnDestroy()
        {
            GameInput.Changed -= RefreshKeyHints;
            RoomPainter.Changed -= MarkOverlayDirty;
            RoomBuilder.Changed -= MarkOverlayDirty;
            Placeable.SeatsChanged -= MarkCatalogueDirty;
            if (_instance == this) _instance = null;
        }

        public static void ExitIfActive()
        {
            if (IsActive) _instance.Exit();
        }

        private void MarkOverlayDirty() => _overlayDirty = true;

        // Prices can change as things are placed (the first of each board is free): redraw the list when idle.
        private bool _catalogueDirty;
        private void MarkCatalogueDirty() => _catalogueDirty = true;

        // ---------------------------------------------------------------- enter / leave

        private void Update()
        {
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            if (kb == null || mouse == null) return;

            if (!_active)
            {
                if (GameInput.Pressed(GameAction.Build) && PlayerMotor.LocalPlayer != null && !GameMenus.AnyOpen && !Games.Minigame.Active) TryEnter();
                return;
            }

            if (PlayerMotor.LocalPlayer == null || !BuildManager.BuildingAllowed)
            {
                if (PlayerMotor.LocalPlayer != null) PlayerHUD.ShowLocalMessage(Loc.T("The pub's open: build mode closed"), 2.5f);
                Exit();
                return;
            }
            if (GameInput.Pressed(GameAction.Build)) { Exit(); return; }

            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            if (kb.pageUpKey.wasPressedThisFrame) SetLevel(StepLevel(+1));
            if (kb.pageDownKey.wasPressedThisFrame) SetLevel(StepLevel(-1));
            RefreshLevelVisibility(false);
            MoveCamera(kb, mouse, overUi);
            RefreshOverlay();

            PulseTabs();
            if (_tab == Tab.Roof && _ghost == null) UpdateRoofing(mouse, overUi);
            else if (_tab == Tab.Rooms || _tab == Tab.Floors) UpdatePainting(mouse, overUi);
            else if (_ghost != null) UpdateGhost(kb, mouse, overUi);
            else
            {
                if (_catalogueDirty) { _catalogueDirty = false; SetTab(_tab); }
                SetStatus(Loc.T("Pick something from the catalogue, or click something to move it."));
                if (!overUi && mouse.leftButton.wasPressedThisFrame) TryPickUp(mouse);
            }
        }

        private void TryEnter()
        {
            if (!BuildManager.BuildingAllowed)
            {
                PlayerHUD.ShowLocalMessage(Loc.T("Build mode is only while the pub is closed"), 2.5f);
                return;
            }
            if (BuildManager.Instance == null || buildCamera == null) return;

            _active = true;
            EverOpened = true;
            _playerCamera = PlayerMotor.LocalPlayer.GetComponentInChildren<Camera>();
            if (_playerCamera != null) _playerCamera.enabled = false;
            buildCamera.cullingMask &= ~(1 << hiddenLayer);
            buildCamera.enabled = true;
            if (_level == RoofLevel) _level = 0;
            Vector3 p = PlayerMotor.LocalPlayer.transform.position;
            _level = HasUpstairs ? UpperFloor.LevelOf(p) : 0;
            _focus = new Vector3(p.x, LevelY, p.z);
            PlaceLevelPlanes();
            RefreshLevelVisibility(true);
            PlaceCamera();

            if (gridRenderer != null) gridRenderer.gameObject.SetActive(true);
            if (roomOverlay != null) roomOverlay.gameObject.SetActive(true);
            _overlayDirty = true;
            panel.SetActive(true);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            PlayerHUD.SetPrompt(null);
            SetTab(_tab);
        }

        private void Exit()
        {
            if (!_active) return;
            CancelGhost();
            CancelPaint();
            _active = false;
            ClearRoofPreview();
            ShowUpstairs(true);
            if (buildCamera != null) buildCamera.enabled = false;
            if (_playerCamera != null) _playerCamera.enabled = true;
            if (gridRenderer != null) gridRenderer.gameObject.SetActive(false);
            if (roomOverlay != null) roomOverlay.gameObject.SetActive(false);
            panel.SetActive(false);
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        // ---------------------------------------------------------------- camera

        private void MoveCamera(Keyboard kb, Mouse mouse, bool overUi)
        {
            // Turn the view: Z / C swing it round 45°, or hold the middle mouse button and drag.
            if (GameInput.Pressed(GameAction.TurnViewLeft)) _camYawTarget -= 45f;
            if (GameInput.Pressed(GameAction.TurnViewRight)) _camYawTarget += 45f;
            if (mouse.middleButton.isPressed) _camYawTarget += mouse.delta.ReadValue().x * 0.3f;
            _camYaw = Mathf.LerpAngle(_camYaw, _camYawTarget, 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime));

            // Your walk keys (or the left stick) pan the camera.
            Vector2 walk = GameInput.Move;
            Vector3 move = new(walk.x, 0f, walk.y);
            move = Quaternion.Euler(0f, _camYaw, 0f) * move; // pan relative to where the camera's facing
            float speed = panSpeed * Mathf.Lerp(0.6f, 1.6f, Mathf.InverseLerp(minHeight, maxHeight, _height));
            _focus += move.normalized * speed * Time.unscaledDeltaTime;
            if (!overUi)
            {
                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f) _height = Mathf.Clamp(_height - Mathf.Sign(scroll) * 1.2f, minHeight, maxHeight);
            }
            _focus.x = Mathf.Clamp(_focus.x, siteMin.x, siteMax.x);
            _focus.z = Mathf.Clamp(_focus.z, siteMin.y, siteMax.y);
            PlaceCamera();
        }

        private void PlaceCamera()
        {
            buildCamera.transform.position = _focus + Quaternion.Euler(0f, _camYaw, 0f) * new Vector3(0f, _height, -_height * 0.45f);
            buildCamera.transform.rotation = Quaternion.LookRotation(_focus - buildCamera.transform.position);
        }

        private bool MouseOnFloor(Mouse mouse, out Vector3 point)
        {
            Ray ray = buildCamera.ScreenPointToRay(mouse.position.ReadValue());
            point = default;
            if (_level == RoofLevel)
            {
                // The roof view: the point on whichever roof is under the mouse.
                float nearest = float.MaxValue;
                foreach (var h in Physics.RaycastAll(ray, 120f, ~0, QueryTriggerInteraction.Ignore))
                    if (RoofSurface.IsRoof(h.collider) && h.distance < nearest) { nearest = h.distance; point = h.point; }
                if (nearest < float.MaxValue) return true;
            }
            var floor = new Plane(Vector3.up, new Vector3(0f, LevelY, 0f));
            if (!floor.Raycast(ray, out float enter)) return false;
            point = ray.GetPoint(enter);
            point.y = LevelY;
            return true;
        }

        // ---------------------------------------------------------------- floors (GDD M28)

        private int _level;
        private float _gridBaseY, _overlayBaseY;
        private Button _floorButton;
        private readonly List<Renderer> _upstairsRenderers = new();
        private bool _upstairsHidden;
        private float _nextLevelRefresh;

        private static bool HasUpstairs => UpperFloor.Open;
        /// <summary>The roof view is always the top "floor" (above the first floor, or the ground floor before that's bought).</summary>
        private const int RoofLevel = 2;
        private int _floorBeforeRoof;
        private float LevelY => Mathf.Min(_level, 1) * UpperFloor.Height;

        private int StepLevel(int dir)
        {
            int l = _level + dir;
            if (l == 1 && !HasUpstairs) l += dir;
            return Mathf.Clamp(l, 0, RoofLevel);
        }

        /// <summary>The floor switch next to Done (shown once the first floor's bought). Page Up / Page Down too.</summary>
        private void MakeFloorButton()
        {
            _floorButton = Instantiate(closeButton, closeButton.transform.parent);
            _floorButton.name = "Button_Floor";
            _floorButton.onClick.RemoveAllListeners();
            _floorButton.onClick.AddListener(() => SetLevel(_level == RoofLevel ? 0 : StepLevel(+1)));
            var rt = (RectTransform)_floorButton.transform;
            rt.anchoredPosition += new Vector2(-(rt.sizeDelta.x + 12f), 0f);
            _floorButton.GetComponent<Image>().color = new Color(0.95f, 0.78f, 0.45f);
            _floorButton.gameObject.SetActive(false);
        }

        private void SetLevel(int level)
        {
            level = Mathf.Clamp(level, 0, RoofLevel);
            if (level == 1 && !HasUpstairs) level = 0;
            if (level == _level) return;
            CancelGhost();
            CancelPaint();
            ClearRoofPreview();
            if (level == RoofLevel) _floorBeforeRoof = _level;
            _level = level;
            // The roof view shows the roofs (hidden otherwise, so you can see into the rooms) and only roof things.
            if (buildCamera != null)
            {
                if (_level == RoofLevel) buildCamera.cullingMask |= 1 << hiddenLayer;
                else buildCamera.cullingMask &= ~(1 << hiddenLayer);
            }
            if (_level == RoofLevel) SetTab(Tab.Roof);
            else if (_tab == Tab.Roof) SetTab(Tab.Furniture);
            _focus.y = LevelY;
            RefreshLevelVisibility(true);
            PlaceLevelPlanes();
            PlaceCamera();
            SetStatus(_level == 0 ? Loc.T("Ground floor") : _level == 1 ? Loc.T("First floor") : Loc.T("Roof"));
        }

        /// <summary>The grid and the room overlay sit on the floor you're working on.</summary>
        private void PlaceLevelPlanes()
        {
            if (gridRenderer != null) { var gp = gridRenderer.transform.position; gridRenderer.transform.position = new Vector3(gp.x, _gridBaseY + LevelY, gp.z); }
            if (roomOverlay != null) { var op = roomOverlay.transform.position; roomOverlay.transform.position = new Vector3(op.x, _overlayBaseY + LevelY, op.z); }
            _overlayDirty = true;
        }

        /// <summary>On the ground floor the upstairs (floor, walls and everything on it) is hidden from the build camera.</summary>
        private void RefreshLevelVisibility(bool now)
        {
            if (_floorButton != null)
            {
                if (!_floorButton.gameObject.activeSelf) _floorButton.gameObject.SetActive(true);
                var label = _floorButton.GetComponentInChildren<Text>();
                string text = _level == 0 ? Loc.T("Ground floor  [PgUp]") : _level == 1 ? Loc.T("First floor  [PgUp/Dn]") : Loc.T("Roof  [PgDn]");
                if (label != null && label.text != text) label.text = text;
            }
            if (!now && Time.unscaledTime < _nextLevelRefresh) return;
            _nextLevelRefresh = Time.unscaledTime + 0.5f;
            ShowUpstairs(true);
            if (!_active || _level > 0 || !HasUpstairs) return;
            _upstairsRenderers.Clear();
            UpperFloor.Instance.CollectRenderers(_upstairsRenderers);
            foreach (var p in Placeable.All)
                if (p != null && p.IsSpawned && UpperFloor.LevelOf(p.transform.position) > 0) _upstairsRenderers.AddRange(p.GetComponentsInChildren<Renderer>());
            foreach (var r in _upstairsRenderers) if (r != null) r.forceRenderingOff = true;
            _upstairsHidden = true;
        }

        private void ShowUpstairs(bool show)
        {
            if (!show || !_upstairsHidden) return;
            foreach (var r in _upstairsRenderers) if (r != null) r.forceRenderingOff = false;
            _upstairsRenderers.Clear();
            _upstairsHidden = false;
        }

        /// <summary>A build-camera ray that only hits things on the floor you're working on.</summary>
        private bool LevelRaycast(Ray ray, int mask, QueryTriggerInteraction triggers, out RaycastHit best)
        {
            best = default;
            var hits = Physics.RaycastAll(ray, 80f, mask, triggers);
            float nearest = float.MaxValue;
            bool found = false;
            foreach (var h in hits)
            {
                if (h.collider.GetComponentInParent<UpperFloor>() != null) continue;
                var owner = h.collider.GetComponentInParent<Placeable>();
                float y = owner != null ? owner.transform.position.y : h.point.y;
                if (HasUpstairs && UpperFloor.LevelOf(new Vector3(0f, y + 0.01f, 0f)) != _level) continue;
                if (h.distance < nearest) { nearest = h.distance; best = h; found = true; }
            }
            return found;
        }

        // ---------------------------------------------------------------- catalogue

        /// <summary>Locked tabs greyed; the tutorial's tab pulses gold; the list redraws when its pointers change.</summary>
        private void PulseTabs()
        {
            string key = _recommendVersion + "|" + Progression.Day + "|" + Progression.EverythingUnlocked;
            if (key != _recommendSeen && _ghost == null) { _recommendSeen = key; SetTab(_tab); return; }
            float wave = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 5f);
            foreach (Tab t in Enum.GetValues(typeof(Tab)))
            {
                var b = TabButton(t);
                if (b == null) continue;
                var img = b.GetComponent<Image>();
                bool locked = TabNeeds(t) is { } f && !Progression.Has(f);
                Color c = t == _tab ? TabOn : locked ? Locked : TabOff;
                if (t != _tab && !locked && RecommendTab == t.ToString()) c = Color.Lerp(TabOff, Suggested, wave);
                // Pass 6 art: leather plates, the open tab in gold enamel (the art carries the colour; tint only
                // darkens locked ones and warms the tab the guide's pointing at).
                var art = UiArt.Current;
                bool plates = art != null && art.tab != null && art.tabOn != null;
                if (plates)
                {
                    var want = t == _tab ? art.tabOn : art.tab;
                    if (img.sprite != want) { img.sprite = want; img.type = Image.Type.Sliced; img.pixelsPerUnitMultiplier = 2f; }
                    c = t == _tab ? Color.white : locked ? new Color(0.62f, 0.6f, 0.58f) : Color.white;
                    if (t != _tab && !locked && RecommendTab == t.ToString()) c = Color.Lerp(Color.white, Suggested, wave);
                }
                img.color = c;
                // Locked tabs read as off: faded caption and a padlock.
                var caption = b.GetComponentInChildren<Text>();
                if (caption != null)
                {
                    Color ink = plates && t != _tab ? new Color(1f, 0.93f, 0.8f) : new Color(0.12f, 0.07f, 0.03f);
                    float a = locked && t != _tab ? 0.4f : 1f;
                    var want = new Color(ink.r, ink.g, ink.b, a);
                    if (caption.color != want) caption.color = want;
                }
                HudKit.LockBadge((RectTransform)b.transform, locked && t != _tab, 18f);
            }
        }

        private void SetTab(Tab tab)
        {
            // The Roof tab is the roof view (the top "floor"); any other tab is for a floor.
            if (_active && tab == Tab.Roof && _level != RoofLevel) { SetLevel(RoofLevel); return; }
            if (_active && tab != Tab.Roof && _level == RoofLevel) { _tab = tab; SetLevel(_floorBeforeRoof); }
            if (TabNeeds(tab) is { } needs && !Progression.Has(needs))
            {
                PlayerHUD.ShowLocalMessage($"{Progression.Name(needs)}: {Progression.LockedText(needs).ToLowerInvariant()}", 2.5f);
                if (_tab == tab) tab = Tab.Furniture; else return;
            }
            _tab = tab;
            CancelGhost();
            CancelPaint();
            _overlayDirty = true;
            furnitureTab.GetComponent<Image>().color = tab == Tab.Furniture ? TabOn : TabOff;
            wallsTab.GetComponent<Image>().color = tab == Tab.Walls ? TabOn : TabOff;
            barTab.GetComponent<Image>().color = tab == Tab.Bar ? TabOn : TabOff;
            fitOutTab.GetComponent<Image>().color = tab == Tab.FitOut ? TabOn : TabOff;
            decorTab.GetComponent<Image>().color = tab == Tab.Decor ? TabOn : TabOff;
            roomsTab.GetComponent<Image>().color = tab == Tab.Rooms ? TabOn : TabOff;
            floorsTab.GetComponent<Image>().color = tab == Tab.Floors ? TabOn : TabOff;
            if (kitchenTab != null) kitchenTab.GetComponent<Image>().color = tab == Tab.Kitchen ? TabOn : TabOff;
            if (_roofTab != null) _roofTab.GetComponent<Image>().color = tab == Tab.Roof ? TabOn : TabOff;


            for (int i = catalogueContent.childCount - 1; i >= 0; i--)
            {
                var old = catalogueContent.GetChild(i).gameObject;
                old.SetActive(false); // Destroy happens at the end of the frame; don't count it when sizing the new row
                Destroy(old);
            }
            switch (tab)
            {
                case Tab.Furniture:
                case Tab.Walls:
                case Tab.Bar:
                case Tab.FitOut:
                case Tab.Kitchen:
                    foreach (var type in FurnitureCatalog.All)
                    {
                        var kind = FurnitureCatalog.Placement(type);
                        bool listed = tab == Tab.Kitchen ? FurnitureCatalog.IsKitchen(type)
                            : FurnitureCatalog.IsKitchen(type) ? false
                            : tab == Tab.Walls ? kind == PlacementKind.Structure
                            : tab == Tab.Bar ? FurnitureCatalog.IsBarItem(type)
                            : FurnitureCatalog.IsWallDecor(type) ? false // listed under Decor
                            : tab == Tab.FitOut ? kind == PlacementKind.Facility || (kind == PlacementKind.WallMount && type != FurnitureType.Dartboard)
                            : kind == PlacementKind.Furniture || type == FurnitureType.Dartboard;
                        if (!listed) continue;
                        AddFurniture(type);
                    }
                    break;
                case Tab.Decor:
                    foreach (var type in DecorCatalog.All)
                    {
                        var t = type;
                        if (!Progression.Has(t))
                        {
                            var f = Progression.For(t);
                            AddItem($"{DecorCatalog.Name(t)}\n<size=17>{Progression.LockedText(f)}</size>",
                                () => PlayerHUD.ShowLocalMessage($"{DecorCatalog.Name(t)}: {Progression.LockedText(f).ToLowerInvariant()}", 2f), Locked);
                            continue;
                        }
                        float decorAmbience = DecorCatalog.Ambience(t);
                        AddItem($"{DecorCatalog.Name(t)}\n<size=17>{Money.Format(DecorCatalog.PricePence(t))}{(decorAmbience > 0f ? $"  · +{decorAmbience:0} ambience" : "")}</size>",
                            () => StartBuying(null, t), null, UiArt.Thumb(t));
                    }
                    // Wall decor (fireplace, frames, mirror, brasses, hooks, hops, radiator).
                    foreach (var type in FurnitureCatalog.All)
                        if (FurnitureCatalog.IsWallDecor(type)) AddFurniture(type);
                    break;
                case Tab.Roof:
                    foreach (var style in new[] { RoofStyle.Gable, RoofStyle.GableTurned, RoofStyle.Hipped, RoofStyle.LeanTo, RoofStyle.LeanToTurned, RoofStyle.Flat })
                    {
                        var st = style;
                        AddItem($"<b>{RoofName(st)}</b>\n<size=17>{RoofBlurb(st)}</size>", () => { CancelGhost(); _roofStyle = st; _roofRemove = false; SetTab(Tab.Roof); },
                            !_roofRemove && _roofStyle == st ? Suggested : null);
                    }
                    AddItem(Loc.T("<b>Take a roof off</b>\n<size=17>click a roof you've built</size>"), () => { CancelGhost(); _roofRemove = true; SetTab(Tab.Roof); }, _roofRemove ? Suggested : null);
                    foreach (var type in FurnitureCatalog.All)
                        if (FurnitureCatalog.Placement(type) == PlacementKind.Roof) AddFurniture(type);
                    break;
                case Tab.Rooms:
                    AddItem(Loc.T("<color=#1d6b3a><b>Customer area</b></color>\n<size=17>seats, decor, glasses</size>"), () => _paintType = RoomType.Customer);
                    AddItem(Loc.T("<color=#5b3a9c><b>Staff only</b></color>\n<size=17>customers keep out</size>"), () => _paintType = RoomType.Staff);
                    AddItem(Loc.T("Clear paint\n<size=17>back to default</size>"), () => _paintType = RoomType.Default);
                    _paintType = RoomType.Customer;
                    break;
                case Tab.Floors:
                    foreach (var f in FloorFinishes.All)
                    {
                        var finish = f;
                        if (FloorFinishes.IsOutdoor(finish) && !Progression.Has(Feature.Building))
                        {
                            AddItem(Loc.F("<b>{0}</b>\n<size=17>outdoors · {1}</size>", FloorFinishes.Name(finish), Progression.LockedText(Feature.Building)),
                                () => PlayerHUD.ShowLocalMessage(Loc.F("Building on your land: {0}", Progression.LockedText(Feature.Building).ToLowerInvariant()), 2f), Locked);
                            continue;
                        }
                        string where = FloorFinishes.IsOutdoor(finish) ? Loc.T("outdoors: makes a customer area") : Loc.T("inside");
                        AddItem($"<b>{FloorFinishes.Name(finish)}</b>\n<size=17>{Money.Format(FloorFinishes.PricePerCell(finish) * 4)}/m² · {where}</size>", () => { _floorFinish = finish; _wallFinish = null; });
                    }
                    AddItem(Loc.T("Take up floor\n<size=17>back to bare (no refund)</size>"), () => { _floorFinish = FloorFinish.None; _wallFinish = null; });
                    foreach (var w in WallFinishes.All)
                    {
                        var wallFinish = w;
                        AddItem(Loc.F("<b>{0}</b>\n<size=17>walls · {1}/m</size>", WallFinishes.Name(wallFinish), Money.Format(WallFinishes.PricePerPiece)), () => _wallFinish = wallFinish);
                    }
                    _floorFinish = Progression.Has(Feature.Building) ? FloorFinish.Patio : FloorFinishes.All[0];
                    _wallFinish = null;
                    break;
            }
        }

        /// <summary>A catalogue item: price (or "free"), greyed with its unlock day if not open yet, gold if the guide's pointing at it.</summary>
        private void AddFurniture(FurnitureType type)
        {
            var t = type;
            if (!Progression.Has(t))
            {
                var f = Progression.For(t);
                AddItem($"{FurnitureCatalog.Name(t)}\n<size=17>{Progression.LockedText(f)}</size>",
                    () => PlayerHUD.ShowLocalMessage($"{FurnitureCatalog.Name(t)}: {Progression.LockedText(f).ToLowerInvariant()}", 2f), Locked, UiArt.Thumb(t));
                return;
            }
            int price = BuildManager.CurrentPrice(t);
            string cost = price == 0 ? Loc.T("<color=#1d6b3a><b>FREE</b> (your first)</color>") : Money.Format(price);
            bool suggested = Recommend != null && Recommend(t);
            float ambience = FurnitureCatalog.Ambience(t);
            AddItem($"{(suggested ? "<b>> </b>" : "")}{FurnitureCatalog.Name(t)}\n<size=17>{cost}{(ambience > 0f ? $"  · +{ambience:0} ambience" : "")}</size>",
                () => StartBuying(t, null), suggested ? Suggested : null, UiArt.Thumb(t));
        }

        private const float CardHeight = 126f, ThumbSize = 74f;

        /// <summary>Taller catalogue cards with room for a picture on top, and icons on the tabs (if the art's in).</summary>
        private void PictureCards()
        {
            var t = (RectTransform)buttonTemplate.transform;
            t.sizeDelta = new Vector2(t.sizeDelta.x, CardHeight);
            catalogueContent.sizeDelta = new Vector2(catalogueContent.sizeDelta.x, CardHeight + 4f);
            catalogueContent.anchoredPosition = new Vector2(catalogueContent.anchoredPosition.x, catalogueContent.anchoredPosition.y + 6f);
            var tabs = new[] { furnitureTab, wallsTab, barTab, fitOutTab, decorTab, roomsTab, floorsTab, kitchenTab };
            for (int i = 0; i < tabs.Length; i++)
            {
                var icon = UiArt.TabIcon(i);
                if (tabs[i] == null || icon == null) continue;
                var img = new GameObject("Icon", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                var irt = img.rectTransform;
                irt.SetParent(tabs[i].transform, false);
                irt.anchorMin = irt.anchorMax = irt.pivot = new Vector2(0f, 0.5f);
                irt.anchoredPosition = new Vector2(6f, 0f);
                irt.sizeDelta = new Vector2(26f, 26f);
                img.sprite = icon;
                img.preserveAspect = true;
                img.raycastTarget = false;
                img.color = new Color(0.12f, 0.07f, 0.03f);
                var label = tabs[i].GetComponentInChildren<Text>().rectTransform;
                label.offsetMin = new Vector2(label.offsetMin.x + 28f, label.offsetMin.y);
            }
        }

        private void AddItem(string label, Action onClick, Color? tint = null, Sprite thumb = null)
        {
            var b = Instantiate(buttonTemplate, catalogueContent);
            b.gameObject.SetActive(true);
            var text = b.GetComponentInChildren<Text>();
            text.text = label;
            if (thumb != null)
            {
                // The picture on top, the name and price underneath.
                var thumbImg = new GameObject("Thumb", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                var irt = thumbImg.rectTransform;
                irt.SetParent(b.transform, false);
                irt.anchorMin = irt.anchorMax = irt.pivot = new Vector2(0.5f, 1f);
                irt.anchoredPosition = new Vector2(0f, -3f);
                irt.sizeDelta = new Vector2(ThumbSize, ThumbSize);
                thumbImg.sprite = thumb;
                thumbImg.preserveAspect = true;
                thumbImg.raycastTarget = false;
                if (tint == Locked) thumbImg.color = new Color(1f, 1f, 1f, 0.45f);
                var trt = text.rectTransform;
                trt.anchorMin = new Vector2(0f, 0f);
                trt.anchorMax = new Vector2(1f, 0f);
                trt.pivot = new Vector2(0.5f, 0f);
                trt.anchoredPosition = new Vector2(0f, 3f);
                trt.sizeDelta = new Vector2(-8f, CardHeight - ThumbSize - 8f);
                text.resizeTextForBestFit = true;
                text.resizeTextMinSize = 11;
                text.resizeTextMaxSize = 18;
                text.lineSpacing = 0.9f;
            }
            b.onClick.AddListener(() => onClick());
            if (tint.HasValue && b.TryGetComponent(out Image img)) img.color = tint.Value;
            if (tint == Locked) b.GetComponentInChildren<Text>().color = new Color(0.75f, 0.72f, 0.68f);
            HudKit.LockBadge((RectTransform)b.transform, tint == Locked, 22f);
            FitItems();
        }

        /// <summary>The row doesn't scroll: squeeze the buttons narrower when a tab has more than fit.</summary>
        private void FitItems()
        {
            int n = 0;
            foreach (Transform child in catalogueContent) if (child.gameObject.activeSelf) n++;
            if (n == 0) return;
            float spacing = catalogueContent.GetComponent<HorizontalOrVerticalLayoutGroup>() is { } g ? g.spacing : 10f;
            float full = ((RectTransform)buttonTemplate.transform).sizeDelta.x;
            float width = Mathf.Min(full, (catalogueContent.rect.width - spacing * (n - 1)) / n);
            foreach (Transform child in catalogueContent)
            {
                var rt = (RectTransform)child;
                rt.sizeDelta = new Vector2(width, rt.sizeDelta.y);
            }
        }

        // ---------------------------------------------------------------- holding something

        private void StartBuying(FurnitureType? furniture, DecorType? decor)
        {
            CancelGhost();
            GameObject prefab = furniture.HasValue
                ? BuildManager.Instance?.FurniturePrefab(furniture.Value)?.gameObject
                : DecorShop.Instance?.PrefabFor(decor.Value)?.gameObject;
            if (prefab == null) return;
            _buyingFurniture = furniture;
            _buyingDecor = decor;
            _placement = furniture.HasValue ? FurnitureCatalog.Placement(furniture.Value) : PlacementKind.Furniture;
            _structure = _placement == PlacementKind.Structure || _placement == PlacementKind.BarPiece;
            _footprint = prefab.GetComponent<BoxCollider>();
            _yaw = 0f;
            MakeGhost(prefab);
        }

        /// <summary>Boards and the dartboard are thin and flat on a wall: hard to click from above, so pick the one nearest the mouse.</summary>
        private static Placeable WallMountNear(Vector3 floorPoint, float range)
        {
            Placeable best = null;
            float bestDistance = range * range;
            foreach (var p in Placeable.All)
            {
                if (p == null || !p.IsSpawned || p.IsDecor || p.Placement != PlacementKind.WallMount) continue;
                Vector3 d = p.transform.position - floorPoint;
                d.y = 0f;
                if (d.sqrMagnitude < bestDistance) { bestDistance = d.sqrMagnitude; best = p; }
            }
            return best;
        }

        private void TryPickUp(Mouse mouse)
        {
            Ray ray = buildCamera.ScreenPointToRay(mouse.position.ReadValue());
            int mask = buildCamera.cullingMask & ~((1 << GameLayers.PlayerIndex) | (1 << GameLayers.NpcIndex));
            Placeable placeable = MouseOnFloor(mouse, out Vector3 floorPoint) ? WallMountNear(floorPoint, 0.6f) : null;
            if (placeable == null)
            {
                if (!LevelRaycast(ray, mask, QueryTriggerInteraction.Ignore, out var hit)) return;
                placeable = hit.collider.GetComponentInParent<Placeable>();
            }
            if (placeable == null || !placeable.IsSpawned) return;
            var grab = placeable.GetComponent<Interaction.Grabbable>();
            if (grab != null && grab.IsHeld) { SetStatus(Loc.T("Someone's carrying that")); return; }

            _moving = placeable;
            _placement = placeable.Placement;
            _structure = _placement == PlacementKind.Structure || _placement == PlacementKind.BarPiece;
            if (!placeable.IsDecor && FurnitureCatalog.CutsIntoWall(placeable.Furniture))
                PlayerHUD.ShowLocalMessage(Loc.T("Doorways and windows stay put: press X to brick it back up into a wall"), 2.5f);
            _footprint = placeable.Footprint;
            _yaw = placeable.transform.eulerAngles.y;
            MakeGhost(placeable.gameObject);
        }

        private FurnitureType? _reshapeTo; // moving stairs: the shape they'll be when put down

        // ---------------------------------------------------------------- roofs (one layer over the top of every room)

        private Button _roofTab;
        private RoofStyle _roofStyle = RoofStyle.Gable;

        private static string RoofName(RoofStyle s) => s switch
        {
            RoofStyle.Gable => Loc.T("Pitched roof"),
            RoofStyle.GableTurned => Loc.T("Pitched (turned)"),
            RoofStyle.Hipped => Loc.T("Hipped roof"),
            RoofStyle.LeanTo => Loc.T("Lean-to"),
            RoofStyle.LeanToTurned => Loc.T("Lean-to (turned)"),
            _ => Loc.T("Flat roof"),
        };

        private static string RoofBlurb(RoofStyle s) => s switch
        {
            RoofStyle.Gable => Loc.T("slate, gable ends"),
            RoofStyle.GableTurned => Loc.T("ridge the other way"),
            RoofStyle.Hipped => Loc.T("slopes on all sides"),
            RoofStyle.LeanTo => Loc.T("one slope, high at the back"),
            RoofStyle.LeanToTurned => Loc.T("one slope, the other way"),
            _ => Loc.T("a flat slab (a canopy)"),
        };

        /// <summary>The Roof tab: a button after Kitchen (made here, like the floor switch).</summary>
        private void MakeRoofTab()
        {
            var from = kitchenTab != null ? kitchenTab : floorsTab;
            _roofTab = Instantiate(from, from.transform.parent);
            _roofTab.name = "Button_Roof";
            _roofTab.onClick.RemoveAllListeners();
            _roofTab.onClick.AddListener(() => SetLevel(RoofLevel));
            var rt = (RectTransform)_roofTab.transform;
            rt.anchoredPosition += new Vector2(rt.sizeDelta.x + 5f, 0f);
            var label = _roofTab.GetComponentInChildren<Text>();
            if (label != null) label.text = Loc.T("Roof");
            foreach (var img in _roofTab.GetComponentsInChildren<Image>()) if (img.gameObject.name == "Icon") Destroy(img.gameObject);
        }

        private GameObject _roofGhost;
        private Mesh _roofGhostMesh;
        private bool _roofRemove;
        private Vector3? _roofDragStart;

        /// <summary>
        /// The Roof view: drag out a rectangle to lay a roof of the chosen shape (shown in blue while you drag; it sits
        /// on the highest room under it), click a roof to give it the chosen shape, or take it off.
        /// </summary>
        private void UpdateRoofing(Mouse mouse, bool overUi)
        {
            SetStatus(_roofRemove ? Loc.T("Click a roof you've built to take it off.")
                : Loc.F("{0}: drag out a rectangle to lay it, or click a roof to change it to this shape. Rooms without one get a flat roof (over the ground floor, the roof deck).", RoofName(_roofStyle)));
            Ray ray = buildCamera.ScreenPointToRay(mouse.position.ReadValue());
            float planeY = _floorBeforeRoof * UpperFloor.Height + 3.15f;
            if (!new Plane(Vector3.up, new Vector3(0f, planeY, 0f)).Raycast(ray, out float enter)) return;
            Vector3 point = ray.GetPoint(enter);
            // Snap to the half-metre grid.
            point = new Vector3(Mathf.Floor(point.x / RoomPainter.Cell) * RoomPainter.Cell + 0.25f, point.y, Mathf.Floor(point.z / RoomPainter.Cell) * RoomPainter.Cell + 0.25f);

            if (!overUi && mouse.leftButton.wasPressedThisFrame) _roofDragStart = point;
            if (_roofDragStart.HasValue && !_roofRemove)
            {
                if (_roofGhost == null)
                {
                    _roofGhost = new GameObject("RoofGhost", typeof(MeshFilter), typeof(MeshRenderer));
                    _roofGhostMesh = new Mesh { name = "RoofGhost" };
                    _roofGhost.GetComponent<MeshFilter>().sharedMesh = _roofGhostMesh;
                    _roofGhost.GetComponent<MeshRenderer>().sharedMaterial = ghostOk;
                }
                _roofGhost.SetActive(true);
                RoomBuilder.Instance?.RoofPreview(_roofDragStart.Value, point, _roofStyle, _roofGhostMesh);
            }
            if (_roofDragStart.HasValue && mouse.leftButton.wasReleasedThisFrame)
            {
                Vector3 start = _roofDragStart.Value;
                _roofDragStart = null;
                ClearRoofPreview();
                var build = BuildManager.Instance;
                if (build == null) return;
                bool click = (point - start).sqrMagnitude < 0.01f;
                if (_roofRemove || click) build.RequestRoofEditRpc(point, _roofStyle, _roofRemove);
                else build.RequestAddRoofRpc(start, point, _roofStyle);
            }
        }

        private void ClearRoofPreview()
        {
            if (_roofGhost != null) _roofGhost.SetActive(false);
            _roofDragStart = null;
        }

        private static bool IsStairs(FurnitureType t) => t == FurnitureType.Staircase || t == FurnitureType.StaircaseLeft || t == FurnitureType.StaircaseRight;

        private static FurnitureType NextStairs(FurnitureType t) => t switch
        {
            FurnitureType.Staircase => FurnitureType.StaircaseLeft,
            FurnitureType.StaircaseLeft => FurnitureType.StaircaseRight,
            _ => FurnitureType.Staircase,
        };

        private void UpdateGhost(Keyboard kb, Mouse mouse, bool overUi)
        {
            if (_moving != null && !_moving.IsSpawned) { CancelGhost(); return; }

            // Stairs: [T] changes the shape (straight, turn left, turn right), like The Sims.
            if (kb.tKey.wasPressedThisFrame)
            {
                var current = _buyingFurniture ?? _reshapeTo ?? (_moving != null && !_moving.IsDecor ? _moving.Furniture : (FurnitureType?)null);
                if (current.HasValue && IsStairs(current.Value))
                {
                    var next = NextStairs(current.Value);
                    if (_moving != null)
                    {
                        // Moving placed stairs: the blue ghost changes shape; it's only rebuilt when you put it down.
                        var prefab = BuildManager.Instance?.FurniturePrefab(next)?.gameObject;
                        if (prefab == null) return;
                        _reshapeTo = next;
                        if (_ghost != null) Destroy(_ghost);
                        _ghostRenderers.Clear();
                        MakeGhost(prefab);
                        _footprint = prefab.GetComponent<BoxCollider>();
                        _ghostShowsValid = !_ghostShowsValid; SetGhostValid(!_ghostShowsValid); // repaint the new ghost
                        SetStatus(FurnitureCatalog.Name(next));
                        return;
                    }
                    float keepYaw = _yaw;
                    StartBuying(next, null);
                    _yaw = keepYaw;
                    SetStatus(FurnitureCatalog.Name(next));
                }
            }

            bool free = kb.leftAltKey.isPressed || kb.rightAltKey.isPressed;
            float step = _structure ? 90f : free ? 5f : 45f;
            if (GameInput.Pressed(GameAction.RotateLeft)) { _yaw -= step; _fixtureTurn -= 90f; }
            if (GameInput.Pressed(GameAction.RotateRight)) { _yaw += step; _fixtureTurn += 90f; }
            _fixtureTurn = Mathf.Repeat(_fixtureTurn, 360f);
            _yaw = Mathf.Repeat(_yaw, 360f);

            if (mouse.rightButton.wasPressedThisFrame) { CancelGhost(); return; }
            if (_moving != null && GameInput.Pressed(GameAction.Sell))
            {
                BuildManager.Instance?.RequestSellRpc(_moving.NetworkObject);
                CancelGhost();
                return;
            }

            if (!MouseOnFloor(mouse, out Vector3 point)) return;
            if (_structure) point = BuildRules.SnapStructure(point);
            else if (!free) point = BuildRules.Snap(point);

            // Dragging a run of wall: the ghost turns to follow the line; the run is built on release.
            float yaw = _yaw;
            if (_structure && _buyingFurniture.HasValue && _dragStart.HasValue)
            {
                Vector3 d = point - _dragStart.Value;
                if (d.magnitude >= 0.5f) yaw = Mathf.Abs(d.x) >= Mathf.Abs(d.z) ? 0f : 90f;
            }
            var rotation = Quaternion.Euler(0f, yaw, 0f);
            _ghost.transform.SetPositionAndRotation(point, rotation);

            string reason;
            bool doorway = (_buyingFurniture.HasValue && FurnitureCatalog.CutsIntoWall(_buyingFurniture.Value))
                           || (_moving != null && !_moving.IsDecor && FurnitureCatalog.CutsIntoWall(_moving.Furniture));
            if (_placement == PlacementKind.Fixture)
            {
                // Taps, till, rack and sink snap onto the bar piece under the mouse.
                var type = _moving != null ? _moving.Furniture : _buyingFurniture ?? FurnitureType.TapLager;
                var host = BuildRules.CanMount(FurnitureCatalog.FixtureKind(type), point, _moving != null ? _moving.gameObject : null, out reason);
                if (host != null)
                {
                    point = host.SlotPosition;
                    // The till turns (Q/R, 90° steps) to face whichever way your bar needs; other fixtures follow the bar.
                    float turn = type == FurnitureType.Till ? _fixtureTurn : 0f;
                    rotation = host.transform.rotation * Quaternion.Euler(0f, turn, 0f);
                    yaw = _yaw = rotation.eulerAngles.y;
                    _ghost.transform.SetPositionAndRotation(point, rotation);
                }
                _ghostValid = host != null;
            }
            else if (_placement == PlacementKind.WallMount)
            {
                // Noticeboards, the price board and the dartboard hang flat on the nearest wall, facing out.
                var movingGo = _moving != null ? _moving.gameObject : null;
                if (BuildRules.FindWallMount(point, movingGo, free, out Vector3 onWall, out Quaternion facing))
                {
                    point = onWall;
                    rotation = facing;
                    yaw = _yaw = facing.eulerAngles.y;
                    _ghost.transform.SetPositionAndRotation(point, rotation);
                    _ghostValid = BuildRules.CanPlace(_footprint, point, rotation, movingGo, out reason, _placement);
                }
                else
                {
                    _ghostValid = false;
                    reason = Loc.T("Move it up to a wall to hang it");
                }
            }
            else if (doorway)
            {
                // A doorway or window is cut into a wall piece: snap onto the nearest one.
                var wall = BuildRules.FindWallAt(point, 0.6f);
                if (wall != null)
                {
                    point = wall.transform.position;
                    yaw = _yaw = wall.transform.eulerAngles.y;
                    rotation = Quaternion.Euler(0f, yaw, 0f);
                    _ghost.transform.SetPositionAndRotation(point, rotation);
                }
                _ghostValid = _moving == null && wall != null;
                reason = _moving != null ? Loc.T("Doorways and windows stay put: [X] to brick it back up") : Loc.T("This goes into a wall: point at a wall piece");
            }
            else _ghostValid = BuildRules.CanPlace(_footprint, point, rotation, _moving != null ? _moving.gameObject : null, out reason, _placement);
            SetGhostValid(_ghostValid);

            string what = _moving != null ? Loc.F("Moving the {0}  ·  [X] sell for {1}", _moving.DisplayName.ToLowerInvariant(), Money.Format(_moving.PricePence / 2))
                : _buyingFurniture.HasValue ? $"{FurnitureCatalog.Name(_buyingFurniture.Value)}  {(BuildManager.CurrentPrice(_buyingFurniture.Value) == 0 ? "FREE" : Money.Format(BuildManager.CurrentPrice(_buyingFurniture.Value)))}  ·  {FurnitureCatalog.Hint(_buyingFurniture.Value)}"
                : $"{DecorCatalog.Name(_buyingDecor.Value)}  {Money.Format(DecorCatalog.PricePence(_buyingDecor.Value))}";
            if (_dragStart.HasValue) what = Loc.F("{0} m of wall  ·  ", RunLength(_dragStart.Value, point)) + what;
            SetStatus(_ghostValid || _dragStart.HasValue ? what : $"<color=#ff8866>{reason}</color>  ·  {what}");

            var build = BuildManager.Instance;
            if (build == null) return;

            // Walls: press to start a run, release to build it (a blue plan shows the whole run while you drag).
            if (_structure && _buyingFurniture.HasValue && !doorway) // walls and bar pieces: drag for a run
            {
                if (!overUi && mouse.leftButton.wasPressedThisFrame) _dragStart = point;
                if (_dragStart.HasValue) ShowRunPlan(_dragStart.Value, point);
                if (_dragStart.HasValue && mouse.leftButton.wasReleasedThisFrame)
                {
                    PlaceWallRun(build, _buyingFurniture.Value, _dragStart.Value, point);
                    _dragStart = null;
                    ClearRunPlan();
                }
                return;
            }

            if (overUi || !mouse.leftButton.wasPressedThisFrame || !_ghostValid) return;
            if (_moving != null)
            {
                if (_reshapeTo.HasValue) build.RequestReshapeStairsRpc(_moving.NetworkObject, _reshapeTo.Value, point, _yaw);
                else build.RequestMoveRpc(_moving.NetworkObject, point, _yaw);
                CancelGhost();
            }
            else if (_buyingFurniture.HasValue) build.RequestBuyFurnitureRpc(_buyingFurniture.Value, point, _yaw); // keep placing more
            else if (_buyingDecor.HasValue) build.RequestBuyDecorRpc(_buyingDecor.Value, point, _yaw);
        }

        /// <summary>One blue placeholder per wall piece in the run (red where a piece can't go).</summary>
        private void ShowRunPlan(Vector3 a, Vector3 b)
        {
            var pieces = RunPieces(a, b, out float yaw);
            var rotation = Quaternion.Euler(0f, yaw, 0f);
            while (_runGhosts.Count < pieces.Count) _runGhosts.Add(Instantiate(_ghost));
            for (int i = 0; i < _runGhosts.Count; i++)
            {
                bool used = i < pieces.Count;
                _runGhosts[i].SetActive(used);
                if (!used) continue;
                _runGhosts[i].transform.SetPositionAndRotation(pieces[i], rotation);
                bool ok = BuildRules.CanPlace(_footprint, pieces[i], rotation, null, out _, _placement);
                var mat = ok ? ghostPlan : ghostBad;
                foreach (var r in _runGhosts[i].GetComponentsInChildren<MeshRenderer>())
                {
                    var mats = r.sharedMaterials;
                    for (int m = 0; m < mats.Length; m++) mats[m] = mat;
                    r.sharedMaterials = mats;
                }
            }
            _ghost.SetActive(false); // the plan shows it instead
            int cost = 0;
            foreach (var p in pieces) if (BuildRules.CanPlace(_footprint, p, rotation, null, out _, _placement)) cost += FurnitureCatalog.PricePence(_buyingFurniture ?? FurnitureType.Wall);
            SetStatus(Loc.F("{0} m of {1}  ·  {2}  ·  release to build, RMB to cancel", pieces.Count, FurnitureCatalog.Name(_buyingFurniture ?? FurnitureType.Wall).ToLowerInvariant(), Money.Format(cost)));
        }

        private void ClearRunPlan()
        {
            foreach (var g in _runGhosts) if (g != null) Destroy(g);
            _runGhosts.Clear();
            if (_ghost != null) _ghost.SetActive(true);
        }

        /// <summary>The centres of the 1 m pieces in a straight run from a to b.</summary>
        private List<Vector3> RunPieces(Vector3 a, Vector3 b, out float yaw)
        {
            var result = new List<Vector3>();
            Vector3 d = b - a;
            yaw = _yaw;
            if (Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.z)) < 0.5f) { result.Add(a); return result; }
            bool alongX = Mathf.Abs(d.x) >= Mathf.Abs(d.z);
            // Keep which way it faces (matters for bar counters) if that already lines up with the run.
            bool yawAlongX = Mathf.Abs(Mathf.DeltaAngle(_yaw, 0f)) < 1f || Mathf.Abs(Mathf.DeltaAngle(_yaw, 180f)) < 1f;
            yaw = alongX ? (yawAlongX ? _yaw : 0f) : (!yawAlongX ? _yaw : 90f);
            Vector3 dir = alongX ? new Vector3(Mathf.Sign(d.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(d.z));
            int count = Mathf.Min(RunLength(a, b), 40);
            for (int i = 0; i < count; i++) result.Add(a + dir * i);
            return result;
        }

        private static int RunLength(Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            return Mathf.RoundToInt(Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.z))) + 1;
        }

        /// <summary>A straight run of 1 m wall pieces from a to b (along whichever axis you dragged further).</summary>
        private void PlaceWallRun(BuildManager build, FurnitureType type, Vector3 a, Vector3 b)
        {
            var pieces = RunPieces(a, b, out float yaw);
            var rotation = Quaternion.Euler(0f, yaw, 0f);
            foreach (var p in pieces)
                if (BuildRules.CanPlace(_footprint, p, rotation, null, out _, _placement)) build.RequestBuyFurnitureRpc(type, p, yaw);
        }

        private void CancelGhost()
        {
            ClearRunPlan();
            if (_ghost != null) Destroy(_ghost);
            _ghost = null;
            _ghostRenderers.Clear();
            _moving = null;
            _reshapeTo = null;
            _buyingFurniture = null;
            _buyingDecor = null;
            _footprint = null;
            _structure = false;
            _placement = PlacementKind.Furniture;
            _dragStart = null;
        }

        // ---------------------------------------------------------------- rooms (painting)

        private void UpdatePainting(Mouse mouse, bool overUi)
        {
            bool floors = _tab == Tab.Floors;
            if (floors && _wallFinish.HasValue) { UpdateWallPapering(mouse, overUi); return; }
            string name = _paintType switch
            {
                RoomType.Customer => Loc.T("customer area"),
                RoomType.Staff => Loc.T("staff only"),
                _ => Loc.T("clear paint"),
            };
            if (floors)
            {
                string what = _floorFinish == FloorFinish.None ? Loc.T("take the floor up (back to bare)") : Loc.F("lay <b>{0}</b>", FloorFinishes.Name(_floorFinish).ToLowerInvariant());
                string rule = _floorFinish == FloorFinish.None ? "" : FloorFinishes.IsOutdoor(_floorFinish)
                    ? Loc.T(" Outdoor surfaces go on open land (outside your rooms) and turn it into an outdoor customer area: picnic tables, a beer garden...")
                    : Loc.T(" Indoor finishes go inside the pub or rooms you've built.");
                string cost = "";
                if (_dragStart.HasValue && MouseOnFloor(mouse, out Vector3 now))
                {
                    Vector3 s = SnapCellCorner(now), d = _dragStart.Value;
                    int cells = Mathf.RoundToInt(Mathf.Abs(s.x - d.x) / RoomPainter.Cell) * Mathf.RoundToInt(Mathf.Abs(s.z - d.z) / RoomPainter.Cell);
                    cost = Loc.F("  ·  up to {0}", Money.Format(cells * FloorFinishes.PricePerCell(_floorFinish)));
                }
                SetStatus(Loc.F("Drag a rectangle to {0}.{1}{2}", what, rule, cost));
            }
            else SetStatus(Loc.F("Drag a rectangle on the floor to paint it <b>{0}</b>. Green = customers, purple = staff, orange = behind the bar.", name));

            if (mouse.rightButton.wasPressedThisFrame) { CancelPaint(); return; }
            if (!MouseOnFloor(mouse, out Vector3 point)) return;
            point = SnapCellCorner(point);

            if (!overUi && mouse.leftButton.wasPressedThisFrame) _dragStart = point;
            if (!_dragStart.HasValue) return;

            Vector3 a = _dragStart.Value, b = point;
            ShowPaintRect(a, b);
            if (mouse.leftButton.wasReleasedThisFrame)
            {
                // Paint every cell the rectangle covers (nudged in a hair so the edges don't spill over).
                Vector3 min = Vector3.Min(a, b) + new Vector3(0.01f, 0f, 0.01f);
                Vector3 max = Vector3.Max(a, b) - new Vector3(0.01f, 0f, 0.01f);
                if (max.x < min.x) max.x = min.x;
                if (max.z < min.z) max.z = min.z;
                if (floors) BuildManager.Instance?.RequestFloorRpc(min, max, _floorFinish);
                else BuildManager.Instance?.RequestPaintRpc(min, max, _paintType ?? RoomType.Customer);
                CancelPaint();
            }
        }

        /// <summary>Click (or drag across) wall pieces to paper/paint them.</summary>
        private void UpdateWallPapering(Mouse mouse, bool overUi)
        {
            SetStatus(Loc.F("Click or drag across walls to finish them in <b>{0}</b> ({1} a metre). Works on the walls you've built, doorways and windows.", WallFinishes.Name(_wallFinish.Value).ToLowerInvariant(), Money.Format(WallFinishes.PricePerPiece)));
            if (mouse.rightButton.wasPressedThisFrame) { _wallFinish = null; return; }
            if (!mouse.leftButton.isPressed) { _papered.Clear(); return; }
            if (overUi) return;
            Ray ray = buildCamera.ScreenPointToRay(mouse.position.ReadValue());
            int mask = buildCamera.cullingMask & ~((1 << GameLayers.PlayerIndex) | (1 << GameLayers.NpcIndex));
            if (!LevelRaycast(ray, mask, QueryTriggerInteraction.Collide, out var hit)) return;
            var piece = hit.collider.GetComponentInParent<Placeable>();
            if (piece == null || !piece.IsSpawned || !piece.TakesFinish || piece.Finish == _wallFinish.Value) return;
            if (!_papered.Add(piece.NetworkObjectId)) return;
            BuildManager.Instance?.RequestWallFinishRpc(piece.NetworkObject, _wallFinish.Value);
        }

        private static Vector3 SnapCellCorner(Vector3 p) =>
            new(Mathf.Round(p.x / RoomPainter.Cell) * RoomPainter.Cell, 0f, Mathf.Round(p.z / RoomPainter.Cell) * RoomPainter.Cell);

        private void ShowPaintRect(Vector3 a, Vector3 b)
        {
            if (_paintRect == null)
            {
                _paintRect = GameObject.CreatePrimitive(PrimitiveType.Quad);
                _paintRect.name = "PaintRect";
                Destroy(_paintRect.GetComponent<Collider>());
                _paintRect.GetComponent<Renderer>().sharedMaterial = ghostOk;
                _paintRect.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            }
            Vector3 min = Vector3.Min(a, b), max = Vector3.Max(a, b);
            _paintRect.transform.position = (min + max) * 0.5f + Vector3.up * 0.05f;
            _paintRect.transform.localScale = new Vector3(Mathf.Max(0.1f, max.x - min.x), Mathf.Max(0.1f, max.z - min.z), 1f);
        }

        private void CancelPaint()
        {
            if (_paintRect != null) Destroy(_paintRect);
            _paintRect = null;
            if (_tab == Tab.Rooms || _tab == Tab.Floors) _dragStart = null;
        }

        /// <summary>Colours every half-metre cell by what it is: customer area, staff only, or behind the bar.</summary>
        private void RefreshOverlay()
        {
            if (roomOverlay == null) return;
            if (!_overlayDirty && Time.unscaledTime < _nextOverlayRefresh) return;
            _overlayDirty = false;
            _nextOverlayRefresh = Time.unscaledTime + 2f;

            int x0 = RoomPainter.CellX(siteMin.x), z0 = RoomPainter.CellZ(siteMin.y);
            int w = RoomPainter.CellX(siteMax.x) - x0, h = RoomPainter.CellZ(siteMax.y) - z0;
            if (_overlayTexture == null || _overlayTexture.width != w || _overlayTexture.height != h)
            {
                _overlayTexture = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                roomOverlay.material.mainTexture = _overlayTexture;
                roomOverlay.material.mainTextureScale = Vector2.one;
            }

            bool rooms = _tab == Tab.Rooms;
            var pixels = new Color32[w * h];
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    Vector3 c = RoomPainter.CellCentre(x0 + i, z0 + j, _level) + Vector3.up * 0.5f;
                    Color32 colour = default;
                    if (PubZones.IsBehindBar(c)) colour = new Color32(255, 150, 50, (byte)(rooms ? 110 : 40));
                    else if (PubZones.IsIndoorOpen(c) || PubZones.IsPublic(c))
                    {
                        bool painted = RoomPainter.TryGet(c, out _);
                        byte a = (byte)(rooms ? (painted ? 120 : 60) : (painted ? 45 : 0));
                        colour = PubZones.IsPublic(c) ? new Color32(60, 220, 120, a) : new Color32(150, 100, 255, a);
                    }
                    else if (_level > 0 ? RoomBuilder.IsDeck(c, true) : PubZones.OnLand(c)) colour = new Color32(240, 200, 120, (byte)(_tab == Tab.Walls ? 70 : 30)); // land (or deck upstairs): wall it in to make a room
                    pixels[j * w + i] = colour;
                }
            _overlayTexture.SetPixels32(pixels);
            _overlayTexture.Apply(false);
        }

        // ---------------------------------------------------------------- the ghost

        /// <summary>A see-through copy of something's meshes (no colliders, scripts or lights).</summary>
        private void MakeGhost(GameObject source)
        {
            _ghost = new GameObject("BuildGhost");
            _ghostRenderers.Clear();
            Matrix4x4 toLocal = source.transform.worldToLocalMatrix;
            foreach (var filter in source.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!IsActiveUnder(filter.transform, source.transform)) continue;
                var sourceRenderer = filter.GetComponent<MeshRenderer>();
                if (sourceRenderer == null || filter.sharedMesh == null) continue;

                var part = new GameObject(filter.name, typeof(MeshFilter), typeof(MeshRenderer));
                part.transform.SetParent(_ghost.transform, false);
                Matrix4x4 m = toLocal * filter.transform.localToWorldMatrix;
                part.transform.localPosition = m.GetColumn(3);
                part.transform.localRotation = m.rotation;
                part.transform.localScale = m.lossyScale;
                part.GetComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                var r = part.GetComponent<MeshRenderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _ghostRenderers.Add(r);
            }
            _ghostShowsValid = false; // force a material refresh
            SetGhostValid(true);
        }

        private static bool IsActiveUnder(Transform t, Transform root)
        {
            for (var x = t; x != null; x = x.parent)
            {
                if (!x.gameObject.activeSelf) return false;
                if (x == root) return true;
            }
            return true;
        }

        private void SetGhostValid(bool valid)
        {
            if (valid == _ghostShowsValid) return;
            _ghostShowsValid = valid;
            var mat = valid ? ghostOk : ghostBad;
            foreach (var r in _ghostRenderers)
            {
                var mats = new Material[Mathf.Max(1, r.GetComponent<MeshFilter>().sharedMesh.subMeshCount)];
                for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                r.sharedMaterials = mats;
            }
        }

        private void SetStatus(string text)
        {
            if (statusText != null && statusText.text != text) statusText.text = text;
        }

        /// <summary>A 1 m grid tile: faint quarter-metre lines, a stronger line every metre.</summary>
        private static Texture2D MakeGridTexture()
        {
            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    bool major = x < 2 || y < 2;
                    bool minor = x % 32 == 0 || y % 32 == 0;
                    byte a = major ? (byte)140 : minor ? (byte)55 : (byte)0;
                    pixels[y * size + x] = new Color32(255, 255, 255, a);
                }
            tex.SetPixels32(pixels);
            tex.Apply(true);
            return tex;
        }
    }
}
