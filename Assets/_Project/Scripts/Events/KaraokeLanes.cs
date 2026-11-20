using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace BarOwner.Events
{
    /// <summary>
    /// The karaoke rhythm display: four lanes, notes falling to a hit line, key labels, and a flash on each hit.
    /// Builds its own lanes and a pool of note blocks at start (inside the RectTransform the builder made).
    /// </summary>
    public class KaraokeLanes : MonoBehaviour
    {
        public static KaraokeLanes Instance { get; private set; }

        [SerializeField] private Font font;
        [SerializeField] private float laneWidth = 110f;
        [SerializeField] private float laneHeight = 520f;
        [SerializeField, Tooltip("Seconds of notes visible above the hit line.")] private float lookAhead = 1.6f;

        public static readonly string[] Keys = { "D", "F", "J", "K" };
        private static readonly Color[] LaneColours =
        {
            new(1f, 0.35f, 0.45f), new(1f, 0.8f, 0.3f), new(0.4f, 0.85f, 1f), new(0.6f, 1f, 0.5f),
        };

        private RectTransform _root;
        private readonly Image[] _flash = new Image[4];
        private readonly List<Image> _notes = new();
        private float[] _flashUntil = new float[4];
        private Text _feedback;
        private float _feedbackUntil;

        private void Awake()
        {
            Instance = this;
            _root = (RectTransform)transform;
            float total = laneWidth * 4f;
            for (int i = 0; i < 4; i++)
            {
                float x = -total / 2f + laneWidth * (i + 0.5f);
                var lane = Make<Image>($"Lane{i}", _root, new Vector2(x, 0f), new Vector2(laneWidth - 8f, laneHeight));
                lane.color = new Color(0f, 0f, 0f, 0.45f);
                _flash[i] = Make<Image>($"Flash{i}", _root, new Vector2(x, -laneHeight / 2f + 30f), new Vector2(laneWidth - 8f, 50f));
                _flash[i].color = new Color(LaneColours[i].r, LaneColours[i].g, LaneColours[i].b, 0f);
                var key = Make<Text>($"Key{i}", _root, new Vector2(x, -laneHeight / 2f - 26f), new Vector2(laneWidth, 40f));
                key.font = font;
                key.fontSize = 28;
                key.alignment = TextAnchor.MiddleCenter;
                key.text = Keys[i];
                key.color = LaneColours[i];
            }
            var line = Make<Image>("HitLine", _root, new Vector2(0f, -laneHeight / 2f + 30f), new Vector2(total, 6f));
            line.color = new Color(1f, 1f, 1f, 0.85f);
            _feedback = Make<Text>("Feedback", _root, new Vector2(0f, laneHeight / 2f + 30f), new Vector2(total + 200f, 50f));
            _feedback.font = font;
            _feedback.fontSize = 34;
            _feedback.fontStyle = FontStyle.Bold;
            _feedback.alignment = TextAnchor.MiddleCenter;
            gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private static T Make<T>(string name, Transform parent, Vector2 pos, Vector2 size) where T : Graphic
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var g = go.AddComponent<T>();
            g.raycastTarget = false;
            return g;
        }

        public void Show(bool on)
        {
            if (gameObject.activeSelf != on) gameObject.SetActive(on);
        }

        /// <summary>Draw the notes still to play (time, lane) at this song time.</summary>
        public void Render(float songTime, IReadOnlyList<(float time, int lane)> notes, IReadOnlyList<bool> done)
        {
            int used = 0;
            float total = laneWidth * 4f;
            float hitY = -laneHeight / 2f + 30f;
            for (int i = 0; i < notes.Count; i++)
            {
                if (done[i]) continue;
                float dt = notes[i].time - songTime;
                if (dt < -0.2f || dt > lookAhead) continue;
                if (used >= _notes.Count)
                {
                    var img = Make<Image>("Note", _root, Vector2.zero, new Vector2(laneWidth - 20f, 26f));
                    _notes.Add(img);
                }
                var n = _notes[used++];
                n.gameObject.SetActive(true);
                n.color = LaneColours[notes[i].lane];
                n.rectTransform.anchoredPosition = new Vector2(-total / 2f + laneWidth * (notes[i].lane + 0.5f), hitY + dt / lookAhead * (laneHeight - 60f));
            }
            for (int i = used; i < _notes.Count; i++) _notes[i].gameObject.SetActive(false);

            for (int l = 0; l < 4; l++)
            {
                var c = _flash[l].color;
                c.a = Mathf.Clamp01((_flashUntil[l] - Time.unscaledTime) / 0.15f) * 0.8f;
                _flash[l].color = c;
            }
            if (_feedback.text.Length > 0 && Time.unscaledTime > _feedbackUntil) _feedback.text = "";
        }

        public void Hit(int lane, string word, Color colour)
        {
            if (lane >= 0 && lane < 4) _flashUntil[lane] = Time.unscaledTime + 0.15f;
            _feedback.text = word;
            _feedback.color = colour;
            _feedbackUntil = Time.unscaledTime + 0.5f;
        }
    }
}
