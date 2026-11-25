using System.Collections.Generic;
using System.Text;
using BarOwner.Bar;
using BarOwner.Economy;
using BarOwner.Staff;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.UI
{
    /// <summary>
    /// "Pintr", the hiring app (on the phone and the laptop). One applicant at a time as a profile card: a photo,
    /// name and age, the job they're after, their personality, a line about themselves, their stats, what they
    /// want paying and which days they'd rather not work. Swipe right (or HIRE, or the right arrow) to take them
    /// on, left (NOPE / left arrow) to bin them. A hire pops up "Hired!" with their rota days to tweak.
    /// Filter by job along the top, and pay for a job ad when the job you need isn't coming up (a chef...).
    /// Built in a 400 × 680 design space; the phone shows it as is, the laptop scales it up.
    /// </summary>
    public class HireApp : MonoBehaviour
    {
        public const float Width = 400f, Height = 680f;

        private static readonly (string label, int role)[] Filters =
        {
            ("All", -1), ("Bar", (int)StaffRole.Bartender), ("Chef", (int)StaffRole.Chef), ("Waiter", (int)StaffRole.Waiter),
            ("Porter", (int)StaffRole.Porter), ("Cleaner", (int)StaffRole.Cleaner), ("Door", (int)StaffRole.Bouncer),
        };

        private static readonly Color Ink = new(0.13f, 0.11f, 0.12f);
        private static readonly Color Muted = new(0.45f, 0.42f, 0.42f);
        private static readonly Color Brand = PubUi.Hex("#ff5a5f");
        private static readonly Color Good = PubUi.Hex("#2fbf71");
        private static readonly Color Bad = PubUi.Hex("#ef4b4b");

        private RectTransform _root, _cardSlot, _overlay;
        private Text _footer;
        private Image[] _chips;
        private SwipeCard _card;
        private Image _hireStamp, _nopeStamp;
        private Button _jobAd;
        private int _filter;        // index into Filters
        private int _shownId = -1;  // applicant on the card
        private int _matchId = -1;  // just hired: show the "Hired!" panel
        private string _signature;
        private float _nextCheck;
        private bool _keys = true;

        /// <summary>Build into <paramref name="parent"/> (centred, at <paramref name="scale"/>).</summary>
        public static HireApp Create(Transform parent, float scale, bool arrowKeys)
        {
            var rt = PubUi.Box("Pintr", parent, Vector2.zero, new Vector2(Width, Height));
            rt.localScale = Vector3.one * scale;
            var app = rt.gameObject.AddComponent<HireApp>();
            app._keys = arrowKeys;
            app.Build();
            return app;
        }

        private void Build()
        {
            _root = (RectTransform)transform;
            PubUi.FillImg(_root, "Background", PubUi.Hex("#fff4ef"), PubUi.Rounded);

            // Header.
            var art = UiArt.Current;
            if (art != null && art.pintrLogo != null)
                PubUi.Img(_root, "Logo", new Vector2(-105f, 308f), new Vector2(150f, 47f), Color.white, art.pintrLogo);
            else
            {
                var logo = PubUi.Label(_root, "<color=#ff5a5f>pintr</color>", new Vector2(-110f, 308f), new Vector2(160f, 50f), 34, Ink, TextAnchor.MiddleLeft, FontStyle.Bold);
                logo.font = UiArt.Display;
            }
            PubUi.Label(_root, Loc.T("swipe right to hire"), new Vector2(80f, 306f), new Vector2(200f, 30f), 15, Muted, TextAnchor.MiddleRight, FontStyle.Italic);

            // Job filter chips.
            _chips = new Image[Filters.Length];
            float chipW = 52f, gap = 3.5f, x0 = -(Filters.Length - 1) * (chipW + gap) / 2f;
            for (int i = 0; i < Filters.Length; i++)
            {
                int index = i;
                var b = PubUi.Btn(_root, Filters[i].label, new Vector2(x0 + i * (chipW + gap), 266f), new Vector2(chipW, 28f), Color.white, Ink, 12,
                    () => { _filter = index; _shownId = -1; _signature = null; });
                _chips[i] = b.GetComponent<Image>();
            }

            _cardSlot = PubUi.Box("CardSlot", _root, new Vector2(0f, 20f), new Vector2(360f, 450f));

            // NOPE / HIRE buttons.
            PubUi.Btn(_root, Loc.T("NOPE"), new Vector2(-95f, -246f), new Vector2(120f, 54f), Bad, Color.white, 20, () => _card?.Fling(-1), sprite: PubUi.Rounded);
            PubUi.Btn(_root, Loc.T("HIRE"), new Vector2(95f, -246f), new Vector2(120f, 54f), Good, Color.white, 20, () => _card?.Fling(1), sprite: PubUi.Rounded);

            _footer = PubUi.Label(_root, "", new Vector2(0f, -292f), new Vector2(370f, 24f), 13, Muted, TextAnchor.MiddleCenter);
            _jobAd = PubUi.Btn(_root, Loc.T("Post a job ad"), new Vector2(0f, -320f), new Vector2(330f, 30f), PubUi.Hex("#3b3b47"), Color.white, 13, PostJobAd);

            _overlay = PubUi.Fill("Hired", _root);
            _overlay.gameObject.SetActive(false);
        }

        private void OnEnable() => _signature = null;

        private void Update()
        {
            if (_root == null) return;
            var m = StaffManager.Instance;

            // Arrow keys swipe (only when this app's on screen).
            var kb = Keyboard.current;
            if (_keys && kb != null && _card != null && !_overlay.gameObject.activeSelf)
            {
                if (kb.leftArrowKey.wasPressedThisFrame) _card.Fling(-1);
                if (kb.rightArrowKey.wasPressedThisFrame) _card.Fling(1);
            }

            if (_nopeStamp != null && _card != null)
            {
                float lean = _card.Lean;
                SetAlpha(_hireStamp, Mathf.Clamp01(lean * 1.4f));
                SetAlpha(_nopeStamp, Mathf.Clamp01(-lean * 1.4f));
            }

            if (Time.unscaledTime < _nextCheck || (_card != null && _card.Busy)) return;
            _nextCheck = Time.unscaledTime + 0.25f;
            string sig = Signature(m);
            if (sig == _signature) return;
            _signature = sig;
            Refresh(m);
        }

        private string Signature(StaffManager m)
        {
            var sb = new StringBuilder();
            sb.Append(_filter).Append('|').Append(_matchId).Append('|');
            if (m == null) return sb.ToString();
            sb.Append(m.Hired.Count).Append('/').Append(StaffManager.MaxStaff).Append('|');
            foreach (var a in m.Applicants) sb.Append(a.Id).Append(',');
            if (_matchId >= 0) foreach (var s in m.Hired) if (s.Id == _matchId) sb.Append('R').Append(s.Rota);
            return sb.ToString();
        }

        // ---------------------------------------------------------------- views

        private void Refresh(StaffManager m)
        {
            // Jobs you can't hire for yet (the first week) don't get a chip.
            for (int i = 0; i < _chips.Length; i++)
            {
                bool open = Filters[i].role < 0 || Day.Progression.Has((StaffRole)Filters[i].role);
                if (_chips[i].gameObject.activeSelf != open) _chips[i].gameObject.SetActive(open);
                if (!open && _filter == i) _filter = 0;
            }
            // The chips that are showing sit together, centred (hidden ones used to leave gaps).
            int shown = 0;
            foreach (var chip in _chips) if (chip.gameObject.activeSelf) shown++;
            float chipW = 52f, gap = 3.5f, x = -(shown - 1) * (chipW + gap) / 2f;
            foreach (var chip in _chips)
            {
                if (!chip.gameObject.activeSelf) continue;
                var crt = chip.rectTransform;
                if (!Mathf.Approximately(crt.anchoredPosition.x, x)) crt.anchoredPosition = new Vector2(x, crt.anchoredPosition.y);
                x += chipW + gap;
            }
            for (int i = 0; i < _chips.Length; i++) _chips[i].color = i == _filter ? Brand : Color.white;
            for (int i = 0; i < _chips.Length; i++) _chips[i].GetComponentInChildren<Text>().color = i == _filter ? Color.white : Ink;

            var list = Visible(m);
            int role = Filters[_filter].role;
            string roleName = role < 0 ? "staff" : StaffNames.RoleName((StaffRole)role).ToLowerInvariant();
            _footer.text = m == null ? "" : Loc.F("{0} {1} · your team: {2}", list.Count, (list.Count == 1 ? Loc.T("applicant") : Loc.T("applicants")), m.Hired.Count);
            _jobAd.GetComponentInChildren<Text>().text = Loc.F("Post a job ad for {0}  ({1})", (role < 0 ? Loc.T("bar staff") : roleName), Money.Format(StaffManager.JobAdPence));

            if (_matchId >= 0) { ShowMatch(m); return; }
            _overlay.gameObject.SetActive(false);

            // Keep the same person on the card if they're still there.
            StaffData? next = null;
            foreach (var a in list) if (a.Id == _shownId) next = a;
            if (next == null && list.Count > 0) next = list[0];
            if (next == null) { ShowEmpty(m, roleName); return; }
            if (_card != null && next.Value.Id == _shownId) return;
            ShowCard(next.Value, m != null && m.Hired.Count >= StaffManager.MaxStaff);
        }

        private List<StaffData> Visible(StaffManager m)
        {
            var list = new List<StaffData>();
            if (m == null) return list;
            int role = Filters[_filter].role;
            foreach (var a in m.Applicants) if (role < 0 || a.Role == role) list.Add(a);
            return list;
        }

        private void ShowEmpty(StaffManager m, string roleName)
        {
            PubUi.Clear(_cardSlot);
            _card = null; _hireStamp = _nopeStamp = null; _shownId = -1;
            var bg = PubUi.FillImg(_cardSlot, "Empty", new Color(1f, 1f, 1f, 0.7f), PubUi.Rounded);
            PubUi.Label(bg.transform, Loc.F("<b>No more {0} looking right now.</b>\n\nNew people apply every morning, or post a job ad below and they'll be in by the end of the day... well, straight away.", roleName),
                Vector2.zero, new Vector2(300f, 220f), 17, Ink, TextAnchor.MiddleCenter);
        }

        private void ShowCard(StaffData a, bool teamFull)
        {
            PubUi.Clear(_cardSlot);
            _shownId = a.Id;
            var profile = Profile.Of(a);

            var cardArt = UiArt.Current != null ? UiArt.Current.cardBack : null;
            var cardImg = PubUi.Img(_cardSlot, "Card", Vector2.zero, new Vector2(360f, 450f), Color.white, cardArt != null ? cardArt : PubUi.Rounded, raycast: true);
            if (cardArt != null) cardImg.type = Image.Type.Simple;
            var card = cardImg.rectTransform;
            _card = card.gameObject.AddComponent<SwipeCard>();
            _card.Swiped += dir => OnSwiped(a.Id, dir);

            // Photo panel in the job's colour, with the portrait.
            var photo = PubUi.Img(card, "Photo", new Vector2(0f, 118f), new Vector2(344f, 200f), RoleColour(a.JobRole), PubUi.Rounded);
            Portrait.Draw(photo.transform, a, profile);
            PubUi.Img(photo.transform, "RoleTag", new Vector2(-120f, 80f), new Vector2(92f, 26f), new Color(0f, 0f, 0f, 0.45f), PubUi.RoundedSmall);
            PubUi.Label(photo.transform, StaffNames.RoleName(a.JobRole).ToUpperInvariant(), new Vector2(-120f, 80f), new Vector2(92f, 26f), 12, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            if (a.Level > 1)
            {
                PubUi.Img(photo.transform, "Exp", new Vector2(110f, 80f), new Vector2(110f, 26f), new Color(1f, 0.85f, 0.3f, 0.95f), PubUi.RoundedSmall);
                PubUi.Label(photo.transform, $"{StaffLevels.Name(a.Level)}", new Vector2(110f, 80f), new Vector2(110f, 26f), 12, Ink, TextAnchor.MiddleCenter, FontStyle.Bold);
            }

            var traits = StaffPersonalities.Of(a.Kind);
            PubUi.Label(card, $"<b>{a.Name}</b>, {profile.Age}", new Vector2(0f, 2f), new Vector2(320f, 32f), 22, Ink).font = UiArt.Display;
            PubUi.Label(card, $"<color=#ff5a5f><b>{traits.Name}</b></color>  ·  {profile.Town}", new Vector2(0f, -26f), new Vector2(320f, 22f), 14, Muted);
            PubUi.Label(card, $"<i>\"{profile.Bio}\"</i>", new Vector2(0f, -62f), new Vector2(320f, 46f), 14, Ink);

            // Stats as pips.
            Pips(card, "Speed", a.Speed, -104f);
            Pips(card, "Charm", a.Charm, -126f);
            Pips(card, "Honesty", a.Honesty, -148f);

            string off = "";
            for (int d = 0; d < 7; d++) if (a.PrefersOff(d)) off += (off.Length > 0 ? ", " : "") + StaffNames.Weekdays[d];
            PubUi.Label(card, Loc.F("<b>{0}</b> a shift · up to {1} shifts a week", Money.Format(a.WagePence), traits.MaxShifts), new Vector2(0f, -176f), new Vector2(320f, 20f), 14, Ink);
            PubUi.Label(card, off.Length > 0 ? Loc.F("Rather not work: {0}", off) : Loc.T("Happy to work any day"), new Vector2(0f, -196f), new Vector2(320f, 20f), 13, Muted);
            if (teamFull)
                PubUi.Label(card, Loc.T("<color=#ef4b4b>Your team's full: let someone go first</color>"), new Vector2(0f, -214f), new Vector2(320f, 18f), 12, Bad, TextAnchor.MiddleCenter);

            // Stamps.
            var art = UiArt.Current;
            _hireStamp = Stamp(card, "HIRE", Good, new Vector2(-95f, 160f), 14f, art != null ? art.stampHire : null);
            _nopeStamp = Stamp(card, "NOPE", Bad, new Vector2(95f, 160f), -14f, art != null ? art.stampNope : null);
        }

        private void Pips(Transform card, string label, int value, float y)
        {
            PubUi.Label(card, label, new Vector2(-105f, y), new Vector2(110f, 20f), 13, Muted);
            for (int i = 0; i < 5; i++)
                PubUi.Img(card, "Pip", new Vector2(-20f + i * 26f, y), new Vector2(20f, 12f), i < value ? Brand : new Color(0.88f, 0.86f, 0.86f), PubUi.RoundedSmall);
        }

        private static Image Stamp(Transform card, string word, Color colour, Vector2 pos, float angle, Sprite stampArt)
        {
            if (stampArt != null)
            {
                // The rubber-stamp art (already tilted a little), turned a bit more the way the card's going.
                var inked = PubUi.Img(card, word, pos, new Vector2(150f, 60f), Color.white, stampArt);
                inked.rectTransform.localRotation = Quaternion.Euler(0f, 0f, angle * 0.5f);
                SetAlpha(inked, 0f);
                return inked;
            }
            var border = PubUi.Img(card, word, pos, new Vector2(120f, 46f), colour, PubUi.RoundedSmall);
            border.rectTransform.localRotation = Quaternion.Euler(0f, 0f, angle);
            PubUi.FillImg(border.transform, "Inner", Color.white, PubUi.RoundedSmall, 3f);
            PubUi.Label(border.transform, word, Vector2.zero, new Vector2(120f, 46f), 26, colour, TextAnchor.MiddleCenter, FontStyle.Bold);
            SetAlpha(border, 0f);
            return border;
        }

        private static void SetAlpha(Image stamp, float a)
        {
            if (stamp == null) return;
            foreach (var g in stamp.GetComponentsInChildren<Graphic>(true))
            {
                var c = g.color;
                c.a = a;
                g.color = c;
            }
        }

        private void OnSwiped(int id, int dir)
        {
            var m = StaffManager.Instance;
            _card = null;
            _hireStamp = _nopeStamp = null;
            if (m == null) return;
            if (dir > 0)
            {
                if (m.Hired.Count >= StaffManager.MaxStaff)
                {
                    PlayerHUD.ShowLocalMessage(Loc.F("Your team's full ({0}). Let someone go first.", StaffManager.MaxStaff), 3f);
                    _shownId = -1;
                    _signature = null;
                    return;
                }
                m.RequestHireRpc(id);
                _matchId = id;
                PubSfx.Ui(PubSfx.Hired);
            }
            else m.RequestRejectRpc(id);
            _shownId = -1;
            _signature = null;
            PubUi.Clear(_cardSlot);
        }

        /// <summary>"Hired!": their rota (the days they've been put on), click a day to change it.</summary>
        private void ShowMatch(StaffManager m)
        {
            _overlay.gameObject.SetActive(true);
            PubUi.Clear(_overlay);
            StaffData? hired = null;
            if (m != null) foreach (var s in m.Hired) if (s.Id == _matchId) hired = s;

            PubUi.FillImg(_overlay, "Dim", new Color(0.13f, 0.1f, 0.12f, 0.93f), PubUi.Rounded, raycast: true);
            PubUi.Label(_overlay, Loc.T("<color=#2fbf71>HIRED!</color>"), new Vector2(0f, 200f), new Vector2(360f, 60f), 46, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            if (hired == null)
            {
                PubUi.Label(_overlay, Loc.T("Sending the contract..."), new Vector2(0f, 120f), new Vector2(360f, 30f), 16, Color.white, TextAnchor.MiddleCenter);
                PubUi.Btn(_overlay, Loc.T("Done"), new Vector2(0f, -250f), new Vector2(200f, 46f), Brand, Color.white, 18, CloseMatch, sprite: PubUi.Rounded);
                return;
            }
            var h = hired.Value;
            PubUi.Label(_overlay, Loc.F("<b>{0}</b> starts next shift.", h.Name), new Vector2(0f, 140f), new Vector2(360f, 30f), 18, Color.white, TextAnchor.MiddleCenter);
            PubUi.Label(_overlay, Loc.T("Their rota (tap a day). <color=#ffb347>Orange</color> = a day they'd rather have off."), new Vector2(0f, 90f), new Vector2(340f, 44f), 14, new Color(0.85f, 0.85f, 0.85f), TextAnchor.MiddleCenter);
            for (int d = 0; d < 7; d++)
            {
                int day = d, id = h.Id;
                bool on = h.WorksOn(d), prefOff = h.PrefersOff(d);
                Color c = on ? (prefOff ? PubUi.Hex("#ff9f1c") : Good) : (prefOff ? PubUi.Hex("#3d4a7a") : new Color(0.3f, 0.28f, 0.3f));
                PubUi.Btn(_overlay, StaffNames.Weekdays[d], new Vector2(-150f + d * 50f, 30f), new Vector2(46f, 46f), c, Color.white, 13,
                    () => StaffManager.Instance?.RequestToggleRotaRpc(id, day));
            }
            var traits = StaffPersonalities.Of(h.Kind);
            PubUi.Label(_overlay, Loc.F("On {0} days · they want up to {1} a week", h.RotaCount, traits.MaxShifts), new Vector2(0f, -20f), new Vector2(340f, 24f), 14, new Color(0.85f, 0.85f, 0.85f), TextAnchor.MiddleCenter);
            PubUi.Btn(_overlay, Loc.T("Back to swiping"), new Vector2(0f, -250f), new Vector2(220f, 46f), Brand, Color.white, 18, CloseMatch, sprite: PubUi.Rounded);
        }

        private void CloseMatch()
        {
            _matchId = -1;
            _signature = null;
        }

        private void PostJobAd()
        {
            int role = Filters[_filter].role;
            StaffManager.Instance?.RequestJobAdRpc((byte)(role < 0 ? (int)StaffRole.Bartender : role));
        }

        public static Color RoleColour(StaffRole role) => role switch
        {
            StaffRole.Chef => PubUi.Hex("#f4a259"),
            StaffRole.Waiter => PubUi.Hex("#5bc0be"),
            StaffRole.Porter => PubUi.Hex("#8d6cab"),
            StaffRole.Cleaner => PubUi.Hex("#7fb069"),
            StaffRole.Bouncer => PubUi.Hex("#4a4e69"),
            _ => PubUi.Hex("#e76f51"),
        };

        // ---------------------------------------------------------------- the flavour on a profile

        /// <summary>Age, home town and a line about themselves, made up from their id (the same every time).</summary>
        public readonly struct Profile
        {
            public readonly int Age;
            public readonly string Town, Bio;
            public readonly bool Female;
            public readonly int Look;

            private Profile(int age, string town, string bio, bool female, int look) { Age = age; Town = town; Bio = bio; Female = female; Look = look; }

            private static readonly string[] Towns = { "Walsall", "Dudley", "Wolverhampton", "Bilston", "Tipton", "Wednesbury", Loc.T("Brierley Hill"), "Oldbury", "Smethwick", "Halesowen" };
            private static readonly string[] FemaleNames = { "Sharon", "Tracy", "Bev", "Shaz", "Jo", "Kerry", "Mandy", "Leanne", "Stacey", "Gemma", "Paula", "Priya" };

            public static Profile Of(StaffData a)
            {
                var rng = new System.Random(a.Id * 7331 + 11);
                int age = a.Kind switch
                {
                    StaffPersonality.Student => rng.Next(18, 23),
                    StaffPersonality.OldHand => rng.Next(46, 66),
                    StaffPersonality.PartyAnimal => rng.Next(19, 29),
                    _ => rng.Next(21, 55),
                };
                string first = a.Name.ToString().Split(' ')[0];
                bool female = System.Array.IndexOf(FemaleNames, first) >= 0;
                string bio = Bios(a)[rng.Next(Bios(a).Length)];
                return new Profile(age, Towns[rng.Next(Towns.Length)], bio, female, rng.Next());
            }

            private static string[] Bios(StaffData a)
            {
                switch (a.Kind)
                {
                    case StaffPersonality.Student: return new[] { Loc.T("Doing a degree in something. Need beer money."), Loc.T("Can work around lectures. Mostly."), Loc.T("Fast learner, slow mornings.") };
                    case StaffPersonality.Grafter: return new[] { Loc.T("I'll do any shift going. Seriously, any."), Loc.T("Never missed a day in my life."), Loc.T("Put me on doubles, I love it.") };
                    case StaffPersonality.PartyAnimal: return new[] { Loc.T("Weekends are for going OUT, sorry."), Loc.T("Great with customers, greater at lock-ins."), Loc.T("Life and soul. Ask anyone.") };
                    case StaffPersonality.OldHand: return new[] { Loc.T("Been pulling pints since decimalisation."), Loc.T("Seen it all. Twice."), Loc.T("Not Sundays. Sundays are for the allotment.") };
                    case StaffPersonality.Moody: return new[] { Loc.T("Good at the job. Don't talk to me before noon."), Loc.T("Depends on the day, honestly."), Loc.T("I'm fine. Why?") };
                }
                return a.JobRole switch
                {
                    StaffRole.Chef => new[] { Loc.T("Two years on the fryer at a chippy. I can do a mean pie."), Loc.T("Can cook anything with chips.") },
                    StaffRole.Bouncer => new[] { Loc.T("Nobody gets past me without ID."), Loc.T("Calm, big, and I've done my SIA badge.") },
                    StaffRole.Cleaner => new[] { Loc.T("I've seen worse toilets. Probably."), Loc.T("Spotless or your money back.") },
                    StaffRole.Waiter => new[] { Loc.T("Can carry four plates. Five on a good day."), Loc.T("Friendly face, quick feet.") },
                    StaffRole.Porter => new[] { Loc.T("Strong back, don't mind the cellar."), Loc.T("Kegs, glasses, whatever needs shifting.") },
                    _ => new[] { Loc.T("Turn up, pull pints, go home. Sorted."), Loc.T("Reliable. My mum says so."), Loc.T("Pour a lovely pint, me.") },
                };
            }
        }

        /// <summary>A cheerful cartoon head-and-shoulders made of circles (no model needed for applicants).</summary>
        private static class Portrait
        {
            private static readonly Color[] Skins = { PubUi.Hex("#f6d2b8"), PubUi.Hex("#eab896"), PubUi.Hex("#c98e64"), PubUi.Hex("#a26a45"), PubUi.Hex("#7a4b2e"), PubUi.Hex("#58331e") };
            private static readonly Color[] Hairs = { PubUi.Hex("#2b1d14"), PubUi.Hex("#5a3a22"), PubUi.Hex("#a0622d"), PubUi.Hex("#d8b46a"), PubUi.Hex("#8c8c8c"), PubUi.Hex("#b8352b") };

            public static void Draw(Transform photo, StaffData a, Profile p)
            {
                var rng = new System.Random(p.Look);
                Color skin = Skins[rng.Next(Skins.Length)];
                Color hair = p.Age > 55 && rng.Next(2) == 0 ? PubUi.Hex("#c9c9c9") : Hairs[rng.Next(Hairs.Length)];
                Color top = Color.Lerp(RoleColour(a.JobRole), Color.white, 0.25f) * 0.85f;
                top.a = 1f;
                var c = PubUi.Circle;
                void E(float x, float y, float w, float h, Color k) => PubUi.Img(photo, "P", new Vector2(x, y - 14f), new Vector2(w, h), k, c);

                if (p.Female) E(0f, 4f, 104f, 120f, hair);          // long hair behind
                E(0f, -82f, 170f, 110f, top);                         // shoulders
                E(0f, -40f, 34f, 30f, skin * 0.9f);                   // neck
                E(-38f, 6f, 16f, 22f, skin);                          // ears
                E(38f, 6f, 16f, 22f, skin);
                E(0f, 10f, 76f, 90f, skin);                           // head
                // Hair on top.
                if (!(p.Age > 50 && !p.Female && rng.Next(3) == 0)) E(0f, 44f, 80f, 40f, hair);
                else { E(-34f, 22f, 14f, 30f, hair); E(34f, 22f, 14f, 30f, hair); }
                if (!p.Female && rng.Next(3) == 0) E(0f, -22f, 52f, 26f, hair * 0.9f); // beard
                // Face: eyes, cheeks, a big smile (it's a dating app).
                E(-14f, 14f, 10f, 11f, Ink);
                E(14f, 14f, 10f, 11f, Ink);
                E(-22f, -2f, 14f, 8f, new Color(1f, 0.55f, 0.55f, 0.45f));
                E(22f, -2f, 14f, 8f, new Color(1f, 0.55f, 0.55f, 0.45f));
                E(0f, -14f, 30f, 14f, PubUi.Hex("#7a2b2b"));
                E(0f, -10f, 30f, 8f, skin);                           // turns the mouth into a grin
            }
        }
    }
}
