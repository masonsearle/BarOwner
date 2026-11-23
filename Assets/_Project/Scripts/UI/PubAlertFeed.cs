using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace BarOwner.UI
{
    /// <summary>
    /// Alerts down the left of the screen, each its own little card (a coloured edge for how bad it is) that slides
    /// in, nudges the others down, then fades out. Newest on top. Warnings and danger get a sound.
    /// </summary>
    public class PubAlertFeed : MonoBehaviour
    {
        [SerializeField, Tooltip("Placed by the builder: its position, width and font are used; the text itself stays empty.")] private Text feedText;
        [SerializeField] private int maxLines = 5;
        [SerializeField] private float showSeconds = 9f;
        [SerializeField] private float fadeSeconds = 1.5f;
        [SerializeField] private AudioSource alertSound;

        private const float RowHeight = 44f, RowGap = 8f, Width = 640f;

        private class Row
        {
            public RectTransform Rect;
            public CanvasGroup Group;
            public Text Label;
            public Image Edge;
            public float At;
            public float Y;
        }

        private readonly List<Row> _rows = new();
        private readonly Stack<Row> _spare = new();
        private RectTransform _root;

        private void OnEnable() => PubAlerts.Raised += OnRaised;
        private void OnDisable() => PubAlerts.Raised -= OnRaised;

        private void Awake()
        {
            if (feedText == null) return;
            feedText.text = "";
            // The cards hang from where the builder put the old text block.
            var go = new GameObject("AlertCards", typeof(RectTransform));
            _root = (RectTransform)go.transform;
            _root.SetParent(feedText.rectTransform.parent, false);
            _root.anchorMin = _root.anchorMax = feedText.rectTransform.anchorMin;
            _root.pivot = new Vector2(0f, 1f);
            _root.anchoredPosition = feedText.rectTransform.anchoredPosition;
            _root.sizeDelta = new Vector2(Width, 300f);
            feedText.enabled = false;
        }

        private void OnRaised(string message, AlertKind kind)
        {
            if (_root == null) return;
            var row = _spare.Count > 0 ? _spare.Pop() : MakeRow();
            row.Rect.gameObject.SetActive(true);
            row.At = Time.unscaledTime;
            row.Y = 0f;
            row.Label.text = message;
            // The art's round badge (i / ! / !!) if it's in, else the coloured edge.
            var badge = kind == AlertKind.Danger ? UiArt.Get(a => a.alertDanger) : kind == AlertKind.Warning ? UiArt.Get(a => a.alertWarning) : UiArt.Get(a => a.alertInfo);
            if (badge != null)
            {
                row.Edge.sprite = badge;
                row.Edge.type = Image.Type.Simple;
                row.Edge.preserveAspect = true;
                row.Edge.color = Color.white;
                var le = row.Edge.GetComponent<LayoutElement>();
                le.preferredWidth = le.preferredHeight = 28f;
            }
            else row.Edge.color = Colour(kind);
            row.Rect.SetAsLastSibling();
            _rows.Insert(0, row);
            while (_rows.Count > maxLines) Recycle(_rows[_rows.Count - 1]);
            if (kind != AlertKind.Info)
            {
                if (alertSound != null) alertSound.Play();
                else Audio.Sfx.Ui(kind == AlertKind.Danger ? Audio.Sfx.Close : Audio.Sfx.Open, kind == AlertKind.Danger ? 0.55f : 0.4f);
            }
        }

        private void Update()
        {
            float now = Time.unscaledTime;
            for (int i = _rows.Count - 1; i >= 0; i--)
                if (now - _rows[i].At > showSeconds) Recycle(_rows[i]);

            float dt = Time.unscaledDeltaTime;
            for (int i = 0; i < _rows.Count; i++)
            {
                var r = _rows[i];
                float age = now - r.At;
                // Slide down to its slot; the newest slides in from the left.
                float targetY = -i * (RowHeight + RowGap);
                r.Y = Mathf.Lerp(r.Y, targetY, 1f - Mathf.Exp(-14f * dt));
                float slide = HudKit.Pop(age / 0.35f);
                r.Rect.anchoredPosition = new Vector2(Mathf.LerpUnclamped(-Width * 0.4f, 0f, slide), r.Y);
                r.Group.alpha = Mathf.Clamp01(age / 0.15f) * Mathf.Clamp01((showSeconds - age) / fadeSeconds);
            }
        }

        private void Recycle(Row r)
        {
            _rows.Remove(r);
            r.Rect.gameObject.SetActive(false);
            _spare.Push(r);
        }

        private Row MakeRow()
        {
            var go = new GameObject("Alert", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(CanvasGroup));
            var rt = (RectTransform)go.transform;
            rt.SetParent(_root, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            var card = go.GetComponent<Image>();
            card.sprite = PubUi.Rounded;
            card.type = Image.Type.Sliced;
            card.pixelsPerUnitMultiplier = 1.6f;
            card.color = HudKit.PillDark;
            card.raycastTarget = false;
            var shadow = go.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.25f);
            shadow.effectDistance = new Vector2(0f, -3f);

            var layout = go.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(10, 18, 8, 8);
            layout.spacing = 12f;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = layout.childForceExpandHeight = false;
            var fit = go.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // The coloured edge: green-blue info, amber warning, red danger.
            var edgeGo = new GameObject("Edge", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            edgeGo.transform.SetParent(rt, false);
            var edge = edgeGo.GetComponent<Image>();
            edge.sprite = PubUi.RoundedSmall;
            edge.type = Image.Type.Sliced;
            edge.raycastTarget = false;
            var ele = edgeGo.AddComponent<LayoutElement>();
            ele.preferredWidth = 6f;
            ele.preferredHeight = 26f;

            var label = PubUi.Label(rt, "", Vector2.zero, new Vector2(10f, 10f), 21, HudKit.Cream);
            if (feedText != null) label.font = feedText.font;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.supportRichText = true;

            return new Row { Rect = rt, Group = go.GetComponent<CanvasGroup>(), Label = label, Edge = edge };
        }

        private static Color Colour(AlertKind kind) => kind switch
        {
            AlertKind.Danger => new Color(1f, 0.38f, 0.32f),
            AlertKind.Warning => new Color(1f, 0.74f, 0.3f),
            _ => new Color(0.45f, 0.8f, 1f),
        };
    }
}
