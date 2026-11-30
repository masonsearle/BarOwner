using System.Collections.Generic;
using BarOwner.Bar;
using BarOwner.Localization;
using BarOwner.Staff;
using UnityEngine;
using UnityEngine.UI;

namespace BarOwner.UI
{
    /// <summary>
    /// In build mode, with more than one bar: a "BAR 1 · 2 staff" tag floats over each bar so you can tell which
    /// is which (the names match the laptop's staff page). Builds itself; nothing to wire up.
    /// </summary>
    public class BarLabels : MonoBehaviour
    {
        private readonly List<Text> _labels = new();
        private RectTransform _canvasRect;
        private Canvas _canvas;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Create()
        {
            var go = new GameObject("BarLabels");
            DontDestroyOnLoad(go);
            go.AddComponent<BarLabels>();
        }

        private void Awake()
        {
            _canvas = gameObject.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 5;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            _canvasRect = (RectTransform)transform;
        }

        private void LateUpdate()
        {
            int bars = BuildMode.IsActive ? BarGroups.Count : 0;
            var cam = BuildMode.ActiveCamera != null ? BuildMode.ActiveCamera : Camera.main;
            if (bars < 2 || cam == null) { for (int i = 0; i < _labels.Count; i++) _labels[i].transform.parent.gameObject.SetActive(false); return; }

            while (_labels.Count < bars) _labels.Add(MakeLabel());
            var staff = new int[bars];
            foreach (var w in StaffWorker.All)
                if (w != null && w.IsSpawned && w.WorkBar >= 0 && w.WorkBar < bars) staff[w.WorkBar]++;

            for (int i = 0; i < _labels.Count; i++)
            {
                var label = _labels[i];
                var box = (RectTransform)label.transform.parent;
                if (i >= bars) { box.gameObject.SetActive(false); continue; }
                Vector3 world = BarGroups.CentreOf(i) + Vector3.up * 1.9f;
                Vector3 screen = cam.WorldToScreenPoint(world);
                bool show = screen.z > 0.1f;
                box.gameObject.SetActive(show);
                if (!show) continue;
                RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, screen, null, out Vector2 local);
                box.anchoredPosition = local;
                label.text = staff[i] > 0 ? Loc.F("{0}  ·  {1} staff", BarGroups.Name(i).ToUpperInvariant(), staff[i]) : BarGroups.Name(i).ToUpperInvariant();
            }
        }

        private Text MakeLabel()
        {
            var bg = new GameObject("BarLabel", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            bg.transform.SetParent(transform, false);
            bg.color = new Color(0.1f, 0.13f, 0.16f, 0.85f);
            if (PubUi.RoundedSmall != null) { bg.sprite = PubUi.RoundedSmall; bg.type = Image.Type.Sliced; }
            bg.raycastTarget = false;
            var rt = bg.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(220f, 44f);
            var text = new GameObject("Text", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            text.transform.SetParent(bg.transform, false);
            var trt = text.rectTransform;
            trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one; trt.offsetMin = trt.offsetMax = Vector2.zero;
            text.font = PubUi.Font != null ? PubUi.Font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = 22;
            text.fontStyle = FontStyle.Bold;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = new Color(1f, 0.85f, 0.45f);
            text.raycastTarget = false;
            return text;
        }
    }
}
