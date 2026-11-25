using System;
using System.Collections.Generic;
using BarOwner.Characters;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.UI
{
    /// <summary>
    /// The character screen on the main menu ("Your landlord"): name, body, skin, hair, facial hair, glasses, hat,
    /// tee colour and build, with your landlord turning on a little stage beside the options (drag to spin them).
    /// What you make is kept on this computer (<see cref="CharacterLook.Mine"/>, name in <see cref="GameSettings"/>)
    /// and is how everyone sees you in your own game and in anyone else's.
    /// Built in code by <see cref="GameMenus"/> the first time it opens; the preview only exists while it's open.
    /// </summary>
    public class CharacterCreator : MonoBehaviour
    {
        private static readonly Color Cream = new(1f, 0.94f, 0.84f), Muted = new(1f, 0.88f, 0.7f, 0.6f);
        private static readonly Color RowBack = new(0.07f, 0.05f, 0.04f, 0.55f), Gold = new(0.98f, 0.76f, 0.36f);

        private Action _onClose;
        private Action<Button> _style;
        private Font _body, _display;
        private InputField _nameField;
        private Slider _build;
        private CharacterLook _look;
        private CharacterPreview _preview;
        private readonly List<Action> _refresh = new();
        private RectTransform _list;
        private GameObject _facialRow;

        /// <summary>Make the screen (once) under <paramref name="parent"/>, using the menu's own controls as templates.</summary>
        public static CharacterCreator Create(Transform parent, Action<Button> style, Font body, Font display,
            InputField fieldTemplate, Slider sliderTemplate, Sprite cardSprite, Action onClose)
        {
            var root = PubUi.Fill("CharacterMenu", parent);
            var creator = root.gameObject.AddComponent<CharacterCreator>();
            creator._style = style;
            creator._body = body != null ? body : PubUi.Font;
            creator._display = display != null ? display : creator._body;
            creator._onClose = onClose;
            creator.Build(fieldTemplate, sliderTemplate, cardSprite);
            root.gameObject.SetActive(false);
            return creator;
        }

        public bool IsOpen => gameObject.activeSelf;

        public void Open()
        {
            _look = CharacterLook.Mine;
            _nameField.SetTextWithoutNotify(GameSettings.PlayerName == "Landlord" && !CharacterLook.HasMadeOne ? "" : GameSettings.PlayerName);
            gameObject.SetActive(true);
            if (_preview == null) _preview = CharacterPreview.Create(_previewImage);
            RefreshAll();
        }

        /// <summary>Keep everything and go back.</summary>
        public void Close()
        {
            CharacterLook.SaveMine(_look);
            GameSettings.SetPlayerName(_nameField.text);
            if (_preview != null) { Destroy(_preview.gameObject); _preview = null; }
            gameObject.SetActive(false);
            _onClose?.Invoke();
        }

        private void OnDisable()
        {
            if (_preview != null) { Destroy(_preview.gameObject); _preview = null; }
        }

        private void Update()
        {
            var pad = UnityEngine.InputSystem.Gamepad.current;
            if ((UnityEngine.InputSystem.Keyboard.current != null && UnityEngine.InputSystem.Keyboard.current.escapeKey.wasPressedThisFrame
                 || pad != null && pad.buttonEast.wasPressedThisFrame) && !_nameField.isFocused)
                Close();
        }

        // ---------------------------------------------------------------- layout

        private RawImage _previewImage;

        private void Build(InputField fieldTemplate, Slider sliderTemplate, Sprite cardSprite)
        {
            var dim = gameObject.AddComponent<Image>();
            dim.color = new Color(0.05f, 0.03f, 0.02f, 0.55f);

            // The stage on the right: a soft warm spotlight with the preview on it.
            var stage = PubUi.Box("Stage", transform, new Vector2(-380f, 0f), new Vector2(700f, 900f), new Vector2(1f, 0.5f));
            var glow = PubUi.Img(stage, "Glow", new Vector2(0f, -40f), new Vector2(640f, 640f), new Color(1f, 0.75f, 0.45f, 0.22f), PubUi.SoftCircle);
            glow.type = Image.Type.Simple;
            var floor = PubUi.Img(stage, "Floor", new Vector2(0f, -360f), new Vector2(460f, 80f), new Color(0f, 0f, 0f, 0.55f), PubUi.SoftCircle);
            floor.type = Image.Type.Simple;
            var previewRt = PubUi.Box("Preview", stage, Vector2.zero, new Vector2(660f, 880f));
            _previewImage = previewRt.gameObject.AddComponent<RawImage>();
            _previewImage.color = Color.white;
            previewRt.gameObject.AddComponent<SpinDrag>().Creator = this;
            var hint = PubUi.Label(stage, Loc.T("Drag to turn"), new Vector2(0f, -425f), new Vector2(400f, 30f), 18, Muted, TextAnchor.MiddleCenter);
            hint.font = _body;

            // The card on the left.
            var card = PubUi.Img(transform, "Card", new Vector2(80f + 330f, 0f), new Vector2(cardSprite != null ? 760f : 660f, cardSprite != null ? 1000f : 900f), new Color(0.12f, 0.085f, 0.06f, 0.97f),
                cardSprite != null ? cardSprite : PubUi.Rounded, new Vector2(0f, 0.5f), raycast: true);
            if (cardSprite != null && !HudKit.Frame(card)) card.color = Color.white;
            card.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(0f, -8f);
            card.gameObject.AddComponent<PopIn>().From = 0.94f;

            var title = PubUi.Label(card.transform, Loc.T("YOUR LANDLORD"), new Vector2(0f, 395f), new Vector2(580f, 64f), 46, Cream, TextAnchor.MiddleCenter);
            title.font = _display;
            var sub = PubUi.Label(card.transform, Loc.T("This is how you look in your pub and in your mates' pubs."), new Vector2(0f, 352f),
                new Vector2(580f, 28f), 18, Muted, TextAnchor.MiddleCenter);
            sub.font = _body;

            // Name.
            Caption(card.transform, Loc.T("Name"), 300f);
            _nameField = Instantiate(fieldTemplate, card.transform);
            _nameField.name = "NameField";
            _nameField.onEndEdit.RemoveAllListeners();
            _nameField.onValueChanged.RemoveAllListeners();
            _nameField.characterLimit = 24;
            var nrt = (RectTransform)_nameField.transform;
            nrt.anchorMin = nrt.anchorMax = nrt.pivot = new Vector2(0.5f, 0.5f);
            nrt.anchoredPosition = new Vector2(70f, 300f);
            nrt.sizeDelta = new Vector2(400f, 46f);
            if (_nameField.placeholder is Text ph) ph.text = Loc.T("What do the regulars call you?");

            // Options.
            _list = PubUi.Box("Options", card.transform, new Vector2(0f, -10f), new Vector2(600f, 560f));
            float y = 250f;
            const float step = 56f;
            ChoiceRow(Loc.T("Body"), y, () => _look.female ? Loc.T("Woman") : Loc.T("Man"), d =>
            {
                _look.female = !_look.female;
                _look.hair = 0;
                _look = _look.Clamped();
            });
            y -= step;
            SwatchRow(Loc.T("Skin"), y, NpcModel.SkinTones, () => _look.skin, i => _look.skin = (byte)i);
            y -= step;
            ChoiceRow(Loc.T("Hair"), y, () => CharacterLook.Label(_look.HairStyle), d =>
                _look.hair = (byte)Cycle(_look.hair, d, CharacterLook.HairStyles(_look.female).Length));
            y -= step;
            SwatchRow(Loc.T("Hair colour"), y, CharacterLook.HairColours, () => _look.hairColour, i => _look.hairColour = (byte)i);
            y -= step;
            _facialRow = ChoiceRow(Loc.T("Facial hair"), y, () => CharacterLook.Label(_look.FacialStyle), d =>
                _look.facial = (byte)Cycle(_look.facial, d, CharacterLook.FacialStyles.Length));
            y -= step;
            ChoiceRow(Loc.T("Glasses"), y, () => CharacterLook.Label(_look.GlassesStyle), d =>
                _look.glasses = (byte)Cycle(_look.glasses, d, CharacterLook.GlassesStyles.Length));
            y -= step;
            ChoiceRow(Loc.T("Hat"), y, () => CharacterLook.Label(_look.HatStyle), d =>
                _look.hat = (byte)Cycle(_look.hat, d, CharacterLook.HatStyles.Length));
            y -= step;
            SwatchRow(Loc.T("Tee & hat"), y, CharacterLook.ShirtColours, () => _look.shirt, i => { _look.shirt = (byte)i; _look.hatColour = (byte)i; });
            y -= step;

            // Build.
            Row(Loc.T("Build"), y, out var buildArea);
            _build = Instantiate(sliderTemplate, buildArea);
            _build.name = "BuildSlider";
            _build.onValueChanged.RemoveAllListeners();
            _build.minValue = 0f;
            _build.maxValue = 100f;
            _build.wholeNumbers = true;
            var brt = (RectTransform)_build.transform;
            brt.anchorMin = brt.anchorMax = brt.pivot = new Vector2(0.5f, 0.5f);
            brt.anchoredPosition = Vector2.zero;
            brt.sizeDelta = new Vector2(330f, 22f);
            _build.onValueChanged.AddListener(v => { _look.build = (byte)v; Changed(); });
            _refresh.Add(() => _build.SetValueWithoutNotify(_look.build));

            // Buttons.
            MakeButton(card.transform, Loc.T("Surprise me"), new Vector2(-150f, -385f), new Vector2(250f, 64f), () =>
            {
                _look = CharacterLook.Random(new System.Random());
                RefreshAll();
            }, "RandomButton");
            MakeButton(card.transform, Loc.T("Done"), new Vector2(150f, -385f), new Vector2(250f, 64f), Close, "DoneButton");
        }

        private void Caption(Transform parent, string text, float y)
        {
            var t = PubUi.Label(parent, text, new Vector2(-205f, y), new Vector2(160f, 40f), 21, Cream, TextAnchor.MiddleLeft, FontStyle.Bold);
            t.font = _body;
        }

        private GameObject Row(string label, float y, out RectTransform area)
        {
            var bg = PubUi.Img(_list, $"Row_{label}", new Vector2(0f, y), new Vector2(600f, 48f), RowBack, PubUi.RoundedSmall);
            var t = PubUi.Label(bg.transform, label, new Vector2(-205f, 0f), new Vector2(160f, 40f), 20, Cream, TextAnchor.MiddleLeft, FontStyle.Bold);
            t.font = _body;
            area = PubUi.Box("Area", bg.transform, new Vector2(85f, 0f), new Vector2(400f, 44f));
            return bg.gameObject;
        }

        private GameObject ChoiceRow(string label, float y, Func<string> value, Action<int> change)
        {
            var row = Row(label, y, out var area);
            var text = PubUi.Label(area, "", Vector2.zero, new Vector2(260f, 40f), 21, Cream, TextAnchor.MiddleCenter);
            text.font = _body;
            ArrowButton(area, "<", new Vector2(-180f, 0f), () => { change(-1); Changed(); });
            ArrowButton(area, ">", new Vector2(180f, 0f), () => { change(1); Changed(); });
            _refresh.Add(() => text.text = value());
            return row;
        }

        private void SwatchRow(string label, float y, Color[] colours, Func<int> selected, Action<int> pick)
        {
            Row(label, y, out var area);
            float size = 30f, gap = 8f;
            float width = colours.Length * size + (colours.Length - 1) * gap;
            var rings = new List<Image>();
            for (int i = 0; i < colours.Length; i++)
            {
                int index = i;
                var pos = new Vector2(-width / 2f + size / 2f + i * (size + gap), 0f);
                var ring = PubUi.Img(area, "Ring", pos, new Vector2(size + 8f, size + 8f), Gold, PubUi.Circle);
                ring.type = Image.Type.Simple;
                rings.Add(ring);
                var swatch = PubUi.Img(area, $"Swatch_{i}", pos, new Vector2(size, size), colours[i], PubUi.Circle, raycast: true);
                swatch.type = Image.Type.Simple;
                var b = swatch.gameObject.AddComponent<Button>();
                b.targetGraphic = swatch;
                var c = b.colors;
                c.highlightedColor = new Color(1.15f, 1.15f, 1.15f);
                c.pressedColor = new Color(0.8f, 0.8f, 0.8f);
                b.colors = c;
                swatch.gameObject.AddComponent<PressScale>();
                b.onClick.AddListener(() => { Audio.Sfx.Ui(Audio.Sfx.Click, 0.5f); pick(index); Changed(); });
            }
            _refresh.Add(() =>
            {
                int s = selected();
                for (int i = 0; i < rings.Count; i++) rings[i].enabled = i == s;
            });
        }

        private void ArrowButton(Transform parent, string text, Vector2 pos, Action onClick)
        {
            var b = MakeButton(parent, text, pos, new Vector2(52f, 40f), onClick);
            var t = b.GetComponentInChildren<Text>(true);
            if (t != null) t.fontSize = 24;
        }

        private Button MakeButton(Transform parent, string text, Vector2 pos, Vector2 size, Action onClick, string name = null)
        {
            var b = PubUi.Btn(parent, text, pos, size, new Color(0.16f, 0.11f, 0.08f, 0.92f), Cream, 22, null);
            if (name != null) b.name = name;
            foreach (var t in b.GetComponentsInChildren<Text>(true)) { t.font = _body; t.rectTransform.sizeDelta = size; }
            // (PubUi.Btn already clicks; the menu style adds its own click, so drop one of them.)
            b.onClick.RemoveAllListeners();
            b.onClick.AddListener(() => onClick());
            _style?.Invoke(b);
            return b;
        }

        private static int Cycle(int value, int delta, int count) => ((value + delta) % count + count) % count;

        private void Changed()
        {
            _look = _look.Clamped();
            RefreshAll();
        }

        private void RefreshAll()
        {
            if (_facialRow != null) _facialRow.SetActive(!_look.female);
            foreach (var r in _refresh) r();
            if (_preview != null) _preview.Show(_look);
        }

        internal void Spin(float degrees)
        {
            if (_preview != null) _preview.Spin(degrees);
        }

        /// <summary>Drag on the preview to turn the character.</summary>
        private class SpinDrag : MonoBehaviour, IDragHandler
        {
            public CharacterCreator Creator;
            public void OnDrag(PointerEventData e) => Creator?.Spin(-e.delta.x * 0.5f);
        }
    }

    /// <summary>
    /// The character screen's little stage: a copy of the player's body (from the player prefab) standing far off in
    /// the sky with its own lights, filmed by its own camera into the texture the screen shows.
    /// </summary>
    public class CharacterPreview : MonoBehaviour
    {
        private static readonly Vector3 StagePosition = new(0f, 900f, 4000f);

        private NpcModel _model;
        private Camera _camera;
        private RenderTexture _texture;
        private float _yaw = 180f, _targetYaw = 180f;

        public static CharacterPreview Create(RawImage target)
        {
            var go = new GameObject("CharacterPreview");
            go.transform.position = StagePosition;
            var preview = go.AddComponent<CharacterPreview>();
            preview.Setup(target);
            return preview;
        }

        private void Setup(RawImage target)
        {
            // The body: the player prefab's model (both bodies and every part).
            var prefab = NetworkManager.Singleton != null ? NetworkManager.Singleton.NetworkConfig.PlayerPrefab : null;
            var source = prefab != null ? prefab.GetComponentInChildren<NpcModel>(true) : null;
            if (source != null)
            {
                var copy = Instantiate(source.gameObject, transform);
                copy.name = "Model";
                copy.transform.localPosition = Vector3.zero;
                copy.transform.localRotation = Quaternion.Euler(0f, _yaw, 0f);
                copy.transform.localScale = Vector3.one;
                copy.SetActive(true);
                _model = copy.GetComponent<NpcModel>();
                if (_model != null) _model.Footsteps = false;
            }

            int layer = LayerMask.NameToLayer("NPC");
            if (layer < 0) layer = 0;
            foreach (var t in GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;

            // Lights: warm key, cool rim, soft fill (short range: nothing else up here).
            AddLight(new Vector3(-1.2f, 2.2f, -2.2f), new Color(1f, 0.85f, 0.68f), 3.2f);
            AddLight(new Vector3(1.4f, 2.0f, 1.6f), new Color(0.6f, 0.75f, 1f), 2.4f);
            AddLight(new Vector3(1.6f, 1.0f, -2.0f), new Color(1f, 0.9f, 0.8f), 1.2f);

            _texture = new RenderTexture(900, 1200, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4, name = "CharacterPreview" };
            var camGo = new GameObject("Camera");
            camGo.transform.SetParent(transform, false);
            camGo.transform.localPosition = new Vector3(0f, 1.05f, -4.4f);
            camGo.transform.localRotation = Quaternion.Euler(4f, 0f, 0f);
            _camera = camGo.AddComponent<Camera>();
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = new Color(0f, 0f, 0f, 0f);
            _camera.fieldOfView = 28f;
            _camera.nearClipPlane = 0.1f;
            _camera.farClipPlane = 20f;
            _camera.cullingMask = 1 << layer;
            _camera.targetTexture = _texture;
            _camera.depth = -50f;
            var data = _camera.GetUniversalAdditionalCameraData();
            if (data != null) { data.renderPostProcessing = false; data.renderShadows = true; }

            if (target != null) target.texture = _texture;
        }

        private void AddLight(Vector3 local, Color colour, float intensity)
        {
            var go = new GameObject("Light");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = local;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = colour;
            l.intensity = intensity;
            l.range = 7f;
            l.shadows = LightShadows.None;
        }

        public void Show(CharacterLook look)
        {
            if (_model == null) return;
            _model.DressLook(look);
            // (Freshly shown bodies come in on their own layer: keep the camera seeing them.)
            int layer = _camera != null ? Mathf.RoundToInt(Mathf.Log(_camera.cullingMask, 2f)) : 0;
            foreach (var t in _model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
        }

        public void Spin(float degrees) => _targetYaw += degrees;

        private void Update()
        {
            if (_model == null) return;
            _yaw = Mathf.Lerp(_yaw, _targetYaw, 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime));
            _model.transform.localRotation = Quaternion.Euler(0f, _yaw, 0f);
            _model.SetState(holding: false, seated: false, stool: false, pouring: false, sips: false);
        }

        private void OnDestroy()
        {
            if (_camera != null) _camera.targetTexture = null;
            if (_texture != null) { _texture.Release(); Destroy(_texture); }
        }
    }
}
