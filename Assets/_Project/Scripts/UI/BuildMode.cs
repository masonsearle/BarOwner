using System;
using System.Collections.Generic;
using BarOwner.Bar;
using BarOwner.Building;
using BarOwner.Decor;
using BarOwner.Player;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace BarOwner.UI
{
    /// <summary>
    /// Build mode (press B while the pub is closed): the camera lifts to an overhead view with a grid,
    /// and you buy, place, move, rotate and sell furniture and decor with the mouse.
    ///   LMB: place / pick something up to move it / put it down      RMB: cancel
    ///   Q / R: rotate (45°, hold Alt for 5°)    Alt: free placement (no grid)    X / Delete: sell
    ///   WASD: pan    Scroll: zoom    B / Esc: leave build mode
    /// A green ghost shows where it'll go; red means it overlaps something or is outside the
    /// customer area. The server re-checks every request. Local to each player (co-op friendly).
    /// </summary>
    public class BuildMode : MonoBehaviour
    {
        private static BuildMode _instance;

        [Header("Scene")]
        [SerializeField] private Camera buildCamera;
        [SerializeField] private Renderer gridRenderer;
        [SerializeField] private Material ghostOk;
        [SerializeField] private Material ghostBad;
        [SerializeField, Tooltip("Ceilings etc. hidden from the build camera.")] private int hiddenLayer = 10;

        [Header("UI")]
        [SerializeField] private GameObject panel;
        [SerializeField] private RectTransform catalogueContent;
        [SerializeField] private Button buttonTemplate;
        [SerializeField] private Button furnitureTab;
        [SerializeField] private Button decorTab;
        [SerializeField] private Button closeButton;
        [SerializeField] private Text statusText;

        [Header("Camera")]
        [SerializeField] private float minHeight = 5f;
        [SerializeField] private float maxHeight = 24f;
        [SerializeField] private float panSpeed = 9f;
        [SerializeField] private Vector2 siteMin = new(-12f, -9f);
        [SerializeField] private Vector2 siteMax = new(17f, 15f);

        public static bool IsActive => _instance != null && _instance._active;

        private bool _active;
        private Camera _playerCamera;
        private Vector3 _focus;
        private float _height = 12f;
        private bool _decorTab;

        // What's in hand: a new purchase, or something being moved.
        private GameObject _ghost;
        private readonly List<Renderer> _ghostRenderers = new();
        private BoxCollider _footprint;
        private FurnitureType? _buyingFurniture;
        private DecorType? _buyingDecor;
        private Placeable _moving;
        private float _yaw;
        private bool _ghostValid;
        private bool _ghostShowsValid = true;

        private void Awake()
        {
            _instance = this;
            panel.SetActive(false);
            buttonTemplate.gameObject.SetActive(false);
            if (buildCamera != null) buildCamera.enabled = false;
            if (gridRenderer != null)
            {
                gridRenderer.gameObject.SetActive(false);
                gridRenderer.material.mainTexture = MakeGridTexture();
                Vector3 size = gridRenderer.transform.lossyScale;
                gridRenderer.material.mainTextureScale = new Vector2(size.x, size.y); // one tile per metre
            }
            furnitureTab.onClick.AddListener(() => { _decorTab = false; RebuildCatalogue(); });
            decorTab.onClick.AddListener(() => { _decorTab = true; RebuildCatalogue(); });
            closeButton.onClick.AddListener(Exit);
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        public static void ExitIfActive()
        {
            if (IsActive) _instance.Exit();
        }

        // ---------------------------------------------------------------- enter / leave

        private void Update()
        {
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            if (kb == null || mouse == null) return;

            if (!_active)
            {
                if (kb.bKey.wasPressedThisFrame && PlayerMotor.LocalPlayer != null && !GameMenus.AnyOpen) TryEnter();
                return;
            }

            if (PlayerMotor.LocalPlayer == null || !BuildManager.BuildingAllowed)
            {
                if (PlayerMotor.LocalPlayer != null) PlayerHUD.ShowLocalMessage("The pub's open: build mode closed", 2.5f);
                Exit();
                return;
            }
            if (kb.bKey.wasPressedThisFrame) { Exit(); return; }

            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            MoveCamera(kb, mouse, overUi);

            if (_ghost != null) UpdateGhost(kb, mouse, overUi);
            else
            {
                SetStatus("Pick something from the catalogue, or click furniture to move it.");
                if (!overUi && mouse.leftButton.wasPressedThisFrame) TryPickUp(mouse);
            }
        }

        private void TryEnter()
        {
            if (!BuildManager.BuildingAllowed)
            {
                PlayerHUD.ShowLocalMessage("Build mode is only while the pub is closed", 2.5f);
                return;
            }
            if (BuildManager.Instance == null || buildCamera == null) return;

            _active = true;
            _playerCamera = PlayerMotor.LocalPlayer.GetComponentInChildren<Camera>();
            if (_playerCamera != null) _playerCamera.enabled = false;
            buildCamera.cullingMask &= ~(1 << hiddenLayer);
            buildCamera.enabled = true;
            Vector3 p = PlayerMotor.LocalPlayer.transform.position;
            _focus = new Vector3(p.x, 0f, p.z);
            PlaceCamera();

            if (gridRenderer != null) gridRenderer.gameObject.SetActive(true);
            panel.SetActive(true);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            PlayerHUD.SetPrompt(null);
            RebuildCatalogue();
        }

        private void Exit()
        {
            if (!_active) return;
            CancelGhost();
            _active = false;
            if (buildCamera != null) buildCamera.enabled = false;
            if (_playerCamera != null) _playerCamera.enabled = true;
            if (gridRenderer != null) gridRenderer.gameObject.SetActive(false);
            panel.SetActive(false);
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        // ---------------------------------------------------------------- camera

        private void MoveCamera(Keyboard kb, Mouse mouse, bool overUi)
        {
            Vector3 move = Vector3.zero;
            if (kb.wKey.isPressed) move.z += 1f;
            if (kb.sKey.isPressed) move.z -= 1f;
            if (kb.dKey.isPressed) move.x += 1f;
            if (kb.aKey.isPressed) move.x -= 1f;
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
            buildCamera.transform.position = _focus + new Vector3(0f, _height, -_height * 0.45f);
            buildCamera.transform.rotation = Quaternion.LookRotation(_focus - buildCamera.transform.position);
        }

        private bool MouseOnFloor(Mouse mouse, out Vector3 point)
        {
            Ray ray = buildCamera.ScreenPointToRay(mouse.position.ReadValue());
            var floor = new Plane(Vector3.up, Vector3.zero);
            point = default;
            if (!floor.Raycast(ray, out float enter)) return false;
            point = ray.GetPoint(enter);
            return true;
        }

        // ---------------------------------------------------------------- catalogue

        private void RebuildCatalogue()
        {
            for (int i = catalogueContent.childCount - 1; i >= 0; i--) Destroy(catalogueContent.GetChild(i).gameObject);
            furnitureTab.GetComponent<Image>().color = _decorTab ? new Color(0.45f, 0.4f, 0.35f) : new Color(0.95f, 0.78f, 0.45f);
            decorTab.GetComponent<Image>().color = _decorTab ? new Color(0.95f, 0.78f, 0.45f) : new Color(0.45f, 0.4f, 0.35f);

            if (!_decorTab)
                foreach (var type in FurnitureCatalog.All)
                {
                    var t = type;
                    AddItem($"{FurnitureCatalog.Name(t)}\n<size=17>{Money.Format(FurnitureCatalog.PricePence(t))}</size>", () => StartBuying(t, null));
                }
            else
                foreach (var type in DecorCatalog.All)
                {
                    var t = type;
                    AddItem($"{DecorCatalog.Name(t)}\n<size=17>{Money.Format(DecorCatalog.PricePence(t))}</size>", () => StartBuying(null, t));
                }
        }

        private void AddItem(string label, Action onClick)
        {
            var b = Instantiate(buttonTemplate, catalogueContent);
            b.gameObject.SetActive(true);
            b.GetComponentInChildren<Text>().text = label;
            b.onClick.AddListener(() => onClick());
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
            _footprint = prefab.GetComponent<BoxCollider>();
            _yaw = 0f;
            MakeGhost(prefab);
        }

        private void TryPickUp(Mouse mouse)
        {
            Ray ray = buildCamera.ScreenPointToRay(mouse.position.ReadValue());
            int mask = buildCamera.cullingMask & ~((1 << GameLayers.PlayerIndex) | (1 << GameLayers.NpcIndex));
            if (!Physics.Raycast(ray, out var hit, 80f, mask, QueryTriggerInteraction.Ignore)) return;
            var placeable = hit.collider.GetComponentInParent<Placeable>();
            if (placeable == null || !placeable.IsSpawned) return;
            var grab = placeable.GetComponent<Interaction.Grabbable>();
            if (grab != null && grab.IsHeld) { SetStatus("Someone's carrying that"); return; }

            _moving = placeable;
            _footprint = placeable.Footprint;
            _yaw = placeable.transform.eulerAngles.y;
            MakeGhost(placeable.gameObject);
        }

        private void UpdateGhost(Keyboard kb, Mouse mouse, bool overUi)
        {
            if (_moving != null && !_moving.IsSpawned) { CancelGhost(); return; }

            bool free = kb.leftAltKey.isPressed || kb.rightAltKey.isPressed;
            float step = free ? 5f : 45f;
            if (kb.qKey.wasPressedThisFrame) _yaw -= step;
            if (kb.rKey.wasPressedThisFrame) _yaw += step;
            _yaw = Mathf.Repeat(_yaw, 360f);

            if (mouse.rightButton.wasPressedThisFrame) { CancelGhost(); return; }
            if (_moving != null && (kb.xKey.wasPressedThisFrame || kb.deleteKey.wasPressedThisFrame))
            {
                BuildManager.Instance?.RequestSellRpc(_moving.NetworkObject);
                CancelGhost();
                return;
            }

            if (!MouseOnFloor(mouse, out Vector3 point)) return;
            if (!free) point = BuildRules.Snap(point);
            point.y = 0f;
            var rotation = Quaternion.Euler(0f, _yaw, 0f);
            _ghost.transform.SetPositionAndRotation(point, rotation);

            _ghostValid = BuildRules.CanPlace(_footprint, point, rotation, _moving != null ? _moving.gameObject : null, out string reason);
            SetGhostValid(_ghostValid);

            string what = _moving != null ? $"Moving the {_moving.DisplayName.ToLowerInvariant()}  ·  [X] sell for {Money.Format(_moving.PricePence / 2)}"
                : _buyingFurniture.HasValue ? $"{FurnitureCatalog.Name(_buyingFurniture.Value)}  {Money.Format(FurnitureCatalog.PricePence(_buyingFurniture.Value))}  ·  {FurnitureCatalog.Hint(_buyingFurniture.Value)}"
                : $"{DecorCatalog.Name(_buyingDecor.Value)}  {Money.Format(DecorCatalog.PricePence(_buyingDecor.Value))}";
            SetStatus(_ghostValid ? what : $"<color=#ff8866>{reason}</color>  ·  {what}");

            if (overUi || !mouse.leftButton.wasPressedThisFrame || !_ghostValid) return;
            var build = BuildManager.Instance;
            if (build == null) return;
            if (_moving != null)
            {
                build.RequestMoveRpc(_moving.NetworkObject, point, _yaw);
                CancelGhost();
            }
            else if (_buyingFurniture.HasValue) build.RequestBuyFurnitureRpc(_buyingFurniture.Value, point, _yaw); // keep placing more
            else if (_buyingDecor.HasValue) build.RequestBuyDecorRpc(_buyingDecor.Value, point, _yaw);
        }

        private void CancelGhost()
        {
            if (_ghost != null) Destroy(_ghost);
            _ghost = null;
            _ghostRenderers.Clear();
            _moving = null;
            _buyingFurniture = null;
            _buyingDecor = null;
            _footprint = null;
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
                var source_renderer = filter.GetComponent<MeshRenderer>();
                if (source_renderer == null || filter.sharedMesh == null) continue;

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
