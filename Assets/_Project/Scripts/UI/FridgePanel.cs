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
            LastClosedFrame = Time.frameCount;
            _card.SetActive(false);
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private void Build()
        {
            _built = true;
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
                    if (row >= 4) break;
                    var pos = new Vector2(-232f + col * 232f, 160f - row * 105f);
                    var b = PubUi.Btn(_list, "", pos, new Vector2(220f, 95f), new Color(0.16f, 0.2f, 0.24f, 0.95f), Cream, 20, () => Take(drink));
                    PubUi.Img(b.transform, "Band", new Vector2(-98f, 0f), new Vector2(10f, 80f), Drinks.BandColour(drink), PubUi.RoundedSmall);
                    PubUi.Label(b.transform, Drinks.Name(drink), new Vector2(8f, 18f), new Vector2(190f, 34f), 22, Cream, TextAnchor.MiddleLeft, FontStyle.Bold);
                    PubUi.Label(b.transform, Loc.F("{0} · {1:0.0}%  ·  x{2}", Drinks.StyleName(Drinks.StyleOf(drink)), Drinks.Abv(drink), count),
                        new Vector2(8f, -20f), new Vector2(190f, 30f), 16, Muted, TextAnchor.MiddleLeft);
                    shown++;
                }
            if (shown == 0)
                PubUi.Label(_list, Loc.T("Nothing in here. Order crates of bottled drinks on the laptop (Orders) and stock it."),
                    Vector2.zero, new Vector2(600f, 120f), 22, Muted, TextAnchor.MiddleCenter);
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
