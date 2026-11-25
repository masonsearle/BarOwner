using System.Collections.Generic;
using BarOwner.Characters;
using BarOwner.Customers;
using UnityEngine;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.UI
{
    /// <summary>
    /// A UK-style photocard driving licence, drawn at runtime inside its RectTransform: pink-to-lilac card with
    /// guilloche lines, numbered fields, a portrait drawn to match the customer (same hair, facial hair, skin and top
    /// as their 3D model), a faint ghost photo, a signature, and a shimmering hologram. Fakes show their tell: a
    /// misspelt title, an expired 4b, no hologram, or a photo with the wrong hair.
    /// </summary>
    public class LicenceCard : MonoBehaviour
    {
        [SerializeField] private Font font;

        private const float W = 560f, H = 350f;

        private RectTransform _root;
        private Text _title, _fields, _signature, _number;
        private RectTransform _photo, _ghost, _sheen;
        private Image _hologram;
        private readonly List<Image> _photoParts = new();
        private readonly List<Image> _ghostParts = new();
        private float _shownAt = -10f;

        private static Sprite _circle, _card, _holo, _square;

        // ---------------------------------------------------------------- building

        private void Awake()
        {
            _root = (RectTransform)transform;
            MakeSprites();
            var bg = Img("Card", _root, Vector2.zero, new Vector2(W, H), _card, Color.white);
            bg.type = Image.Type.Simple;

            // "UK" identifier and the title.
            var uk = Img("UK", _root, new Vector2(-232f, 136f), new Vector2(60f, 44f), _square, new Color(0.12f, 0.24f, 0.55f));
            var ukText = Txt("Text", uk.rectTransform, Vector2.zero, new Vector2(60f, 44f), 24, Color.white, TextAnchor.MiddleCenter);
            ukText.fontStyle = FontStyle.Bold;
            ukText.text = Loc.T("UK");
            _title = Txt("Title", _root, new Vector2(30f, 142f), new Vector2(440f, 40f), 30, new Color(0.42f, 0.07f, 0.24f), TextAnchor.MiddleLeft);
            _title.fontStyle = FontStyle.Bold;
            Txt("Country", _root, new Vector2(30f, 116f), new Vector2(440f, 20f), 14, new Color(0.42f, 0.07f, 0.24f, 0.8f), TextAnchor.MiddleLeft).text = Loc.T("UNITED KINGDOM");

            // Photo (with a white border) and the ghost image.
            var frame = Img("PhotoFrame", _root, new Vector2(-178f, -14f), new Vector2(148f, 184f), _square, new Color(1f, 1f, 1f, 0.9f));
            _photo = Img("Photo", frame.rectTransform, Vector2.zero, new Vector2(138f, 174f), _square, new Color(0.78f, 0.82f, 0.86f)).rectTransform;
            _photo.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            _ghost = new GameObject("Ghost", typeof(RectTransform)).GetComponent<RectTransform>();
            _ghost.SetParent(_root, false);
            _ghost.anchoredPosition = new Vector2(232f, -96f);
            _ghost.sizeDelta = new Vector2(138f, 174f);
            _ghost.localScale = Vector3.one * 0.42f;

            _fields = Txt("Fields", _root, new Vector2(92f, 4f), new Vector2(330f, 200f), 17, new Color(0.14f, 0.08f, 0.12f), TextAnchor.UpperLeft);
            _fields.lineSpacing = 1.15f;
            _number = Txt("Number", _root, new Vector2(92f, -104f), new Vector2(330f, 24f), 17, new Color(0.14f, 0.08f, 0.12f), TextAnchor.MiddleLeft);
            Txt("SigLabel", _root, new Vector2(-50f, -136f), new Vector2(40f, 20f), 12, new Color(0.3f, 0.15f, 0.2f), TextAnchor.MiddleLeft).text = "7.";
            _signature = Txt("Signature", _root, new Vector2(60f, -138f), new Vector2(220f, 34f), 26, new Color(0.1f, 0.12f, 0.35f), TextAnchor.MiddleLeft);
            _signature.fontStyle = FontStyle.Italic;
            Txt("Categories", _root, new Vector2(170f, -158f), new Vector2(200f, 18f), 12, new Color(0.3f, 0.15f, 0.2f), TextAnchor.MiddleRight).text = Loc.T("9. AM/A/B1/B/f/k/l/n/p/q");

            _hologram = Img("Hologram", _root, new Vector2(-122f, -110f), new Vector2(70f, 70f), _holo, Color.white);

            // A shine that sweeps across when the card comes out.
            // (Masked by the card's own rounded shape, so it works while the card tilts.)
            bg.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            _sheen = Img("Sheen", bg.rectTransform, new Vector2(-W, 0f), new Vector2(90f, H * 1.6f), _square, new Color(1f, 1f, 1f, 0.22f)).rectTransform;
            _sheen.localRotation = Quaternion.Euler(0f, 0f, -20f);
        }

        private Image Img(string name, RectTransform parent, Vector2 pos, Vector2 size, Sprite sprite, Color colour)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.color = colour;
            img.raycastTarget = false;
            return img;
        }

        private Text Txt(string name, RectTransform parent, Vector2 pos, Vector2 size, int fontSize, Color colour, TextAnchor align)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var t = go.GetComponent<Text>();
            t.font = font;
            t.fontSize = fontSize;
            t.color = colour;
            t.alignment = align;
            t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            return t;
        }

        // ---------------------------------------------------------------- generated sprites

        private static void MakeSprites()
        {
            if (_circle != null) return;
            _circle = MakeSprite(64, 64, (x, y) =>
            {
                float dx = (x + 0.5f) / 32f - 1f, dy = (y + 0.5f) / 32f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                return new Color(1f, 1f, 1f, Mathf.Clamp01((1f - d) * 32f));
            });
            _square = MakeSprite(4, 4, (x, y) => Color.white);

            // The card: rounded corners, pink to lilac, fine wavy security lines and a faint rosette.
            const int cw = 560, ch = 350, radius = 22;
            _card = MakeSprite(cw, ch, (x, y) =>
            {
                float u = x / (float)cw, v = y / (float)ch;
                Color a = new(0.97f, 0.80f, 0.86f), b = new(0.86f, 0.80f, 0.94f), cc = new(0.96f, 0.90f, 0.80f);
                Color col = Color.Lerp(Color.Lerp(a, b, u), cc, Mathf.Clamp01((0.45f - v) * 1.2f));
                float wave = Mathf.Sin(x * 0.045f + Mathf.Sin(y * 0.03f) * 3f + y * 0.09f);
                float lines = Mathf.Abs(Mathf.Sin(y * 0.5f + wave * 2.2f));
                col = Color.Lerp(col, Color.white, (1f - Mathf.SmoothStep(0f, 0.12f, lines)) * 0.22f);
                float rx = x - cw * 0.62f, ry = y - ch * 0.42f;
                float rr = Mathf.Sqrt(rx * rx + ry * ry);
                float rosette = Mathf.Abs(Mathf.Sin(rr * 0.22f + Mathf.Sin(Mathf.Atan2(ry, rx) * 12f) * 1.4f));
                if (rr < 150f) col = Color.Lerp(col, new Color(0.8f, 0.55f, 0.75f), (1f - Mathf.SmoothStep(0f, 0.1f, rosette)) * 0.18f * (1f - rr / 150f));
                // Rounded corners and a thin darker edge.
                float qx = Mathf.Max(radius - x, x - (cw - 1 - radius), 0f), qy = Mathf.Max(radius - y, y - (ch - 1 - radius), 0f);
                float corner = Mathf.Sqrt(qx * qx + qy * qy);
                float alpha = Mathf.Clamp01(radius + 0.5f - corner);
                float edge = Mathf.Min(Mathf.Min(x, cw - 1 - x), Mathf.Min(y, ch - 1 - y));
                if (corner > radius - 2f || edge < 2f) col *= 0.88f;
                col.a = alpha;
                return col;
            });

            // Hologram: rings and a star-ish emblem, white (tinted rainbow at runtime).
            _holo = MakeSprite(96, 96, (x, y) =>
            {
                float dx = (x + 0.5f) / 48f - 1f, dy = (y + 0.5f) / 48f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                if (d > 1f) return Color.clear;
                float ang = Mathf.Atan2(dy, dx);
                float rings = Mathf.Abs(Mathf.Sin(d * 28f));
                float star = Mathf.Abs(Mathf.Cos(ang * 5f)) * 0.35f + 0.25f;
                float a = d < star ? 0.75f : (1f - Mathf.SmoothStep(0f, 0.4f, rings)) * 0.55f;
                a *= Mathf.Clamp01((1f - d) * 12f);
                return new Color(1f, 1f, 1f, a);
            });
        }

        private static Sprite MakeSprite(int w, int h, System.Func<int, int, Color> pixel)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    px[y * w + x] = pixel(x, y);
            tex.SetPixels(px);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
        }

        // ---------------------------------------------------------------- filling in

        public void Show(Customer c)
        {
            var id = c.Identity;
            _title.text = id.LicenceTitle;
            int houseNumber = new System.Random(c.Seed ^ 0x5bd1e995).Next(1, 199);
            string issued = $"{id.BirthDay:00}.{id.BirthMonth:00}.{id.ExpiryYear - 10}";
            _fields.text =
                $"<size=12>1.</size> <b>{id.Last.ToUpperInvariant()}</b>\n" +
                $"<size=12>2.</size> <b>{id.First.ToUpperInvariant()}</b>\n" +
                Loc.F("<size=12>3.</size> {0}  UNITED KINGDOM\n", id.DateOfBirth) +
                Loc.F("<size=12>4a.</size> {0}   <size=12>4c.</size> DVLA\n", issued) +
                $"<size=12>4b.</size> {id.BirthDay:00}.{id.BirthMonth:00}.{id.ExpiryYear}\n" +
                Loc.F("<size=12>8.</size> {0} HIGH STREET, {1}", houseNumber, id.Town.ToUpperInvariant());
            _number.text = $"<size=12>5.</size> <b>{id.LicenceNumber}</b>";
            _signature.text = Signature(id);
            _hologram.gameObject.SetActive(id.HasHologram);

            DrawPortrait(c);
            _shownAt = Time.unscaledTime;
            _root.localScale = Vector3.one * 0.85f;
        }

        private static string Signature(in Identity id)
        {
            // A loopy scrawl of their name.
            string s = $"{id.First[0]}. {id.Last}";
            return id.Last.Length > 6 ? $"{id.First[0]}{id.Last.Substring(0, 4).ToLowerInvariant()}~" : s;
        }

        private void DrawPortrait(Customer c)
        {
            foreach (var p in _photoParts) if (p != null) Destroy(p.gameObject);
            foreach (var p in _ghostParts) if (p != null) Destroy(p.gameObject);
            _photoParts.Clear();
            _ghostParts.Clear();

            var id = c.Identity;
            bool female = id.IsFemale;
            string hair, facial;
            Color skin;
            var model = c.Model;
            if (model != null && model.Dressed) { hair = model.HairStyle; facial = model.FacialStyle; skin = model.SkinColour; }
            else (hair, facial, skin) = NpcModel.PredictLook(c.LookRandom(), female, c.LooksOlder);

            Color hairColour = Customer.HairColour(c.Type, id.PhotoHairShade);
            // A wrong photo: someone else's hair (colour from the ID, style swapped too, so it's spottable).
            if (id.Tell == FakeTell.WrongPhoto)
                hair = female ? (hair == "Long" ? "Bob" : "Long") : (hair == "Crop" ? "Mop" : hair == null ? "Quiff" : "Crop");

            Color top = c.TopColour;
            string glasses = model != null && model.Dressed ? model.GlassesStyle : null; // (no hats on a licence photo)
            Build(_photo, _photoParts, hair, facial, skin, hairColour, top, 1f, glasses);
            Build(_ghost, _ghostParts, hair, facial, skin, hairColour, top, 0f, glasses);
        }

        private void Build(RectTransform parent, List<Image> into, string hair, string facial, Color skin, Color hairColour, Color top, float colour, string glasses = null)
        {
            // Licence photos are a bit washed out; the ghost is a faint grey copy.
            Color Wash(Color k)
            {
                float g = k.grayscale;
                Color grey = new(g, g, g);
                Color c = Color.Lerp(grey, k, colour < 0.5f ? 0f : 0.8f);
                c.a = colour < 0.5f ? 0.28f : 1f;
                return c;
            }
            void E(Vector2 pos, Vector2 size, Color k) => into.Add(Img("Part", parent, pos, size, _circle, Wash(k)));
            void R(Vector2 pos, Vector2 size, Color k) => into.Add(Img("Part", parent, pos, size, _square, Wash(k)));

            Color skinShade = skin * 0.85f; skinShade.a = 1f;

            // Back hair (behind the head).
            switch (hair)
            {
                case "Long": E(new Vector2(0f, -14f), new Vector2(80f, 116f), hairColour); break;
                case "Bob": E(new Vector2(0f, 2f), new Vector2(82f, 84f), hairColour); break;
                case "Mop": E(new Vector2(0f, 16f), new Vector2(76f, 72f), hairColour); break;
                case "Ponytail": E(new Vector2(38f, -2f), new Vector2(18f, 46f), hairColour); break;
            }
            // Shoulders, neck, ears, head.
            E(new Vector2(0f, -82f), new Vector2(138f, 86f), top);
            R(new Vector2(0f, -42f), new Vector2(28f, 30f), skinShade);
            E(new Vector2(-32f, 4f), new Vector2(13f, 20f), skin);
            E(new Vector2(32f, 4f), new Vector2(13f, 20f), skin);
            E(new Vector2(0f, 8f), new Vector2(60f, 76f), skin);

            // Facial hair.
            switch (facial)
            {
                case "Beard": E(new Vector2(0f, -14f), new Vector2(58f, 42f), hairColour); E(new Vector2(0f, -8f), new Vector2(26f, 10f), skin); break;
                case "Goatee": E(new Vector2(0f, -25f), new Vector2(16f, 16f), hairColour); break;
            }

            // Face: brows, eyes, nose, mouth (no smiling on a licence photo).
            R(new Vector2(-12f, 19f), new Vector2(14f, 3f), hairColour * 0.9f);
            R(new Vector2(12f, 19f), new Vector2(14f, 3f), hairColour * 0.9f);
            // Glasses: a dark frame with a pale lens behind each eye, and a bridge.
            if (glasses != null)
            {
                Color frame = new(0.12f, 0.1f, 0.1f), lens = new(0.85f, 0.9f, 0.95f);
                foreach (float x in new[] { -12f, 12f })
                {
                    if (glasses == "Round") { E(new Vector2(x, 11f), new Vector2(18f, 15f), frame); E(new Vector2(x, 11f), new Vector2(14f, 11f), lens); }
                    else { R(new Vector2(x, 11f), new Vector2(18f, 13f), frame); R(new Vector2(x, 11f), new Vector2(14f, 9f), lens); }
                }
                R(new Vector2(0f, 12f), new Vector2(7f, 2f), frame);
            }
            E(new Vector2(-12f, 11f), new Vector2(8f, 6f), Color.white);
            E(new Vector2(12f, 11f), new Vector2(8f, 6f), Color.white);
            E(new Vector2(-12f, 11f), new Vector2(4.5f, 4.5f), new Color(0.15f, 0.12f, 0.1f));
            E(new Vector2(12f, 11f), new Vector2(4.5f, 4.5f), new Color(0.15f, 0.12f, 0.1f));
            E(new Vector2(0f, 0f), new Vector2(9f, 13f), skinShade);
            R(new Vector2(0f, -14f), new Vector2(18f, 3f), new Color(0.55f, 0.28f, 0.28f));
            if (facial == "Tache") E(new Vector2(0f, -9f), new Vector2(28f, 7f), hairColour);

            // Top hair.
            switch (hair)
            {
                case "Crop": E(new Vector2(0f, 36f), new Vector2(62f, 30f), hairColour); break;
                case "Quiff": E(new Vector2(0f, 36f), new Vector2(62f, 30f), hairColour); E(new Vector2(6f, 48f), new Vector2(42f, 22f), hairColour); break;
                case "Mop": E(new Vector2(0f, 34f), new Vector2(72f, 40f), hairColour); E(new Vector2(-10f, 24f), new Vector2(40f, 16f), hairColour); break;
                case "Horseshoe": E(new Vector2(-30f, 14f), new Vector2(12f, 30f), hairColour); E(new Vector2(30f, 14f), new Vector2(12f, 30f), hairColour); break;
                case "Bob": E(new Vector2(0f, 34f), new Vector2(68f, 36f), hairColour); break;
                case "Long": E(new Vector2(0f, 36f), new Vector2(66f, 34f), hairColour); break;
                case "Ponytail": E(new Vector2(0f, 36f), new Vector2(64f, 32f), hairColour); break;
                case "Bun": E(new Vector2(0f, 36f), new Vector2(64f, 32f), hairColour); E(new Vector2(0f, 56f), new Vector2(28f, 26f), hairColour); break;
            }
        }

        // ---------------------------------------------------------------- animation

        private void Update()
        {
            float t = Time.unscaledTime - _shownAt;
            // Pops out of the wallet.
            float pop = Mathf.Clamp01(t / 0.25f);
            float s = Mathf.Lerp(0.85f, 1f, 1f - (1f - pop) * (1f - pop));
            _root.localScale = Vector3.one * s;
            _root.localRotation = Quaternion.Euler(0f, 0f, Mathf.Lerp(-5f, 0f, pop) + Mathf.Sin(Time.unscaledTime * 0.7f) * 0.4f);
            // The shine sweeps across once.
            if (_sheen != null) _sheen.anchoredPosition = new Vector2(Mathf.Lerp(-W, W, Mathf.Clamp01((t - 0.15f) / 0.7f)), 0f);
            // The hologram shifts through the rainbow.
            if (_hologram != null && _hologram.gameObject.activeSelf)
            {
                Color c = Color.HSVToRGB(Mathf.Repeat(Time.unscaledTime * 0.25f, 1f), 0.35f, 1f);
                c.a = 0.55f + Mathf.Sin(Time.unscaledTime * 3f) * 0.15f;
                _hologram.color = c;
            }
        }
    }
}
