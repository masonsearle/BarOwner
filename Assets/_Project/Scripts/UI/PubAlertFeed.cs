using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace BarOwner.UI
{
    /// <summary>The fading list of alerts on the left of the screen.</summary>
    public class PubAlertFeed : MonoBehaviour
    {
        [SerializeField] private Text feedText;
        [SerializeField] private int maxLines = 5;
        [SerializeField] private float showSeconds = 9f;
        [SerializeField] private float fadeSeconds = 1.5f;
        [SerializeField] private AudioSource alertSound;

        private struct Line { public string Text; public AlertKind Kind; public float At; }
        private readonly List<Line> _lines = new();
        private readonly System.Text.StringBuilder _sb = new();

        private void OnEnable() => PubAlerts.Raised += OnRaised;
        private void OnDisable() => PubAlerts.Raised -= OnRaised;

        private void Awake()
        {
            if (feedText != null) { feedText.supportRichText = true; feedText.text = ""; }
        }

        private void OnRaised(string message, AlertKind kind)
        {
            _lines.Insert(0, new Line { Text = message, Kind = kind, At = Time.unscaledTime });
            while (_lines.Count > maxLines) _lines.RemoveAt(_lines.Count - 1);
            if (alertSound != null && kind != AlertKind.Info) alertSound.Play();
        }

        private void Update()
        {
            if (feedText == null) return;
            float now = Time.unscaledTime;
            _lines.RemoveAll(l => now - l.At > showSeconds);
            _sb.Clear();
            foreach (var l in _lines)
            {
                float age = now - l.At;
                float alpha = Mathf.Clamp01((showSeconds - age) / fadeSeconds);
                Color c = l.Kind switch
                {
                    AlertKind.Danger => new Color(1f, 0.4f, 0.35f, alpha),
                    AlertKind.Warning => new Color(1f, 0.8f, 0.35f, alpha),
                    _ => new Color(0.85f, 0.95f, 1f, alpha),
                };
                string icon = l.Kind switch { AlertKind.Danger => "!! ", AlertKind.Warning => "! ", _ => "" };
                _sb.Append("<color=#").Append(ColorUtility.ToHtmlStringRGBA(c)).Append('>')
                   .Append(icon).Append(l.Text).Append("</color>\n");
            }
            feedText.text = _sb.ToString();
        }
    }
}
