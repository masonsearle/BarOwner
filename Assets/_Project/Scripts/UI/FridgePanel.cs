using BarOwner.Bar;
using BarOwner.Economy;
using BarOwner.Localization;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace BarOwner.UI
{
    /// <summary>
    /// What's in the bar fridge (E on a fridge with empty hands): the door swings open, then a card lists the
    /// bottles you've stocked it with. Click one and it's in your hand. Local to each player; builds itself.
    /// </summary>
    public class FridgePanel : MonoBehaviour
    {
        private static readonly Color Cream = new(1f, 0.94f, 0.84f), Muted = new(1f, 0.88f, 0.7f, 0.65f);
        private static FridgePanel _instance;

        private BarFridge _fridge;
        private GameObject _card;
        private Transform _list;
        private Text _title;
        private float _showAt;
        private bool _built;
        private int _openedFrame;

        /// <summary>The frame it last closed (so the E that closed it doesn't open it again).</summary>
        public static int LastClosedFrame { get; private set; } = -10;

        public static bool IsOpen => _instance != null && _instance._fridge != null;

        public static void Open(BarFridge fridge)
        {
            if (fridge == null) return;
            if (_instance == null) Create();
            _instance.Show(fridge);
        }

        public static void Close()
        {
            if (IsOpen) _instance.Hide();
        }

        private static void Create()
        {
            var go = new GameObject("FridgePanel");
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 60;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            go.AddComponent<GraphicRaycaster>();
            if (PubUi.Font == null) PubUi.Font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            _instance = go.AddComponent<FridgePanel>();
            var card = PubUi.Img(go.transform, "Card", Vector2.zero, new Vector2(760f, 560f), new Color(0.1f, 0.13f, 0.16f, 0.97f), PubUi.Rounded, raycast: true);
            _instance._card = card.gameObject;
            _instance._title = PubUi.Label(card.transform, Loc.T("BAR FRIDGE"), new Vector2(0f, 240f), new Vector2(700f, 60f), 38, Cream, TextAnchor.MiddleCenter, FontStyle.Bold);
            PubUi.Label(card.transform, Loc.T("Click a bottle to take it out  ·  [E] / [Esc] to close"), new Vector2(0f, -250f), new Vector2(700f, 34f), 18, Muted, TextAnchor.MiddleCenter);
            _instance._list = PubUi.Box("List", card.transform, new Vector2(0f, -5f), new Vector2(700f, 420f));
            _instance._card.SetActive(false);
        }

        private void OnDestroy()
        {
            ClearIcons();
            if (_instance == this) _instance = null;
        }

        private void Show(BarFridge fridge)
        {
            _fridge = fridge;
            _openedFrame = Time.frameCount;
            _showAt = Time.time + BarFridge.DoorOpenSeconds; // let the door swing open first
            _built = false;
            _card.SetActive(false);
            fridge.ClientSetDoor(true);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private void Hide()
        {
            if (_fridge != null) _fridge.ClientSetDoor(false);
            _fridge = null;
            ClearIcons();
            LastClosedFrame = Time.frameCount;
            _card.SetActive(false);
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private void Build()
        {
            _built = true;
            ClearIcons();
            PubUi.Clear(_list);
            var ledger = PubLedger.Instance;
            int total = ledger != null ? ledger.TotalBottles : 0;
            _title.text = Loc.F("BAR FRIDGE  ·  {0} bottles", total);
            int shown = 0;
            if (ledger != null)
                foreach (var (id, count) in ledger.BottleStocks())
                {
                    if (count <= 0) continue;
                    var drink = (DrinkType)id;
                    int col = shown % 3, row = shown / 3;
                    if (row >= 3) break;
                    var pos = new Vector2(-232f + col * 232f, 135f - row * 132f);
                    var tile = new Color(0.16f, 0.2f, 0.24f, 0.95f);
                    var b = PubUi.Btn(_list, "", pos, new Vector2(220f, 122f), tile, Cream, 20, () => Take(drink));
                    if (!AddBottleIcon(b.transform, new Vector2(-72f, 0f), new Vector2(56f, 112f), drink, tile, shown))
                        PubUi.Img(b.transform, "Band", new Vector2(-98f, 0f), new Vector2(10f, 100f), Drinks.BandColour(drink), PubUi.RoundedSmall);
                    PubUi.Label(b.transform, Drinks.Name(drink), new Vector2(28f, 26f), new Vector2(150f, 50f), 21, Cream, TextAnchor.MiddleLeft, FontStyle.Bold);
                    PubUi.Label(b.transform, Loc.F("{0} · {1:0.0}%", Drinks.StyleName(Drinks.StyleOf(drink)), Drinks.Abv(drink)),
                        new Vector2(28f, -14f), new Vector2(150f, 28f), 16, Muted, TextAnchor.MiddleLeft);
                    PubUi.Label(b.transform, Loc.F("x{0} left", count), new Vector2(28f, -38f), new Vector2(150f, 26f), 16, Muted, TextAnchor.MiddleLeft);
                    shown++;
                }
            if (shown == 0)
                PubUi.Label(_list, Loc.T("Nothing in here. Order crates of bottled drinks on the laptop (Orders) and stock it."),
                    Vector2.zero, new Vector2(600f, 120f), 22, Muted, TextAnchor.MiddleCenter);
        }

        // ---------------------------------------------------------------- bottle pictures

        private const int IconLayer = 31; // nothing else draws on this layer; the icons sit far below the pub
        private readonly System.Collections.Generic.List<Object> _iconJunk = new();
        private readonly System.Collections.Generic.List<Camera> _iconCams = new();
        private int _iconFrames;

        /// <summary>A picture of the fridge's bottle (its own label colour), rendered once by a little camera.</summary>
        private bool AddBottleIcon(Transform parent, Vector2 pos, Vector2 size, DrinkType drink, Color background, int index)
        {
            var src = _fridge != null && _fridge.BottlePrefab != null ? _fridge.BottlePrefab.gameObject : null;
            if (src == null) return false;
            var root = new GameObject("FridgeIcon");
            root.transform.position = new Vector3(index * 3f, -500f, 0f);
            var block = new MaterialPropertyBlock();
            var renderers = new System.Collections.Generic.List<Renderer>();
            foreach (var mr in src.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                var go = new GameObject("Mesh", typeof(MeshFilter), typeof(MeshRenderer)) { layer = IconLayer };
                go.transform.SetParent(root.transform, false);
                go.transform.localPosition = src.transform.InverseTransformPoint(mr.transform.position);
                go.transform.localRotation = Quaternion.Inverse(src.transform.rotation) * mr.transform.rotation;
                go.transform.localScale = mr.transform.lossyScale;
                go.GetComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                var r = go.GetComponent<MeshRenderer>();
                r.sharedMaterials = mr.sharedMaterials;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                for (int i = 0; i < r.sharedMaterials.Length; i++)
                {
                    var mat = r.sharedMaterials[i];
                    if (mat == null || !mat.name.Contains("Label")) continue;
                    block.Clear();
                    block.SetColor("_BaseColor", Drinks.BandColour(drink));
                    r.SetPropertyBlock(block, i);
                }
                renderers.Add(r);
            }
            if (renderers.Count == 0) { Destroy(root); return false; }
            root.transform.rotation = Quaternion.Euler(0f, 30f, 0f);
            var bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);

            var rt = new RenderTexture(128, 256, 16) { name = "FridgeIconRT" };
            var cam = new GameObject("FridgeIconCamera").AddComponent<Camera>();
            cam.transform.position = bounds.center + Vector3.back * 1.5f;
            cam.transform.rotation = Quaternion.identity;
            cam.orthographic = true;
            cam.orthographicSize = bounds.extents.y * 1.12f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 3f;
            cam.cullingMask = 1 << IconLayer;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(background.r, background.g, background.b, 1f);
            cam.targetTexture = rt;
            _iconCams.Add(cam);
            _iconJunk.Add(root); _iconJunk.Add(cam.gameObject); _iconJunk.Add(rt);

            var img = PubUi.Box("Bottle", parent, pos, size).gameObject.AddComponent<RawImage>();
            img.texture = rt;
            img.raycastTarget = false;
            _iconFrames = 0;
            return true;
        }

        private void ClearIcons()
        {
            foreach (var o in _iconJunk)
            {
                if (o == null) continue;
                if (o is RenderTexture rt) { rt.Release(); }
                Destroy(o);
            }
            _iconJunk.Clear();
            _iconCams.Clear();
        }

        private void Take(DrinkType drink)
        {
            var fridge = _fridge;
            Hide();
            if (fridge != null) fridge.ClientTakeBottle(drink);
        }

        private void Update()
        {
            if (_fridge == null) return;
            if (!_fridge.IsSpawned) { Hide(); return; }
            if (!_built && Time.time >= _showAt) { Build(); _card.SetActive(true); }
            // The bottle pictures only need drawing once: switch their cameras off after a few frames.
            if (_iconCams.Count > 0 && ++_iconFrames == 3)
                foreach (var c in _iconCams) if (c != null) c.enabled = false;

            var cam = Camera.main;
            if (cam != null && (cam.transform.position - _fridge.transform.position).sqrMagnitude > 9f) { Hide(); return; }
            if (Time.frameCount > _openedFrame + 1)
            {
                var kb = Keyboard.current;
                if (Player.GameInput.Pressed(Player.GameAction.Interact) || kb != null && kb.tabKey.wasPressedThisFrame) Hide();
            }
            // Keep the cursor free while open (other screens lock it when they close).
            if (Cursor.lockState != CursorLockMode.None) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
        }
    }
}
