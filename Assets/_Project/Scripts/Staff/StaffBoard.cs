using BarOwner.Bar;
using BarOwner.Day;
using UnityEngine;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.Staff
{
    /// <summary>
    /// The staff noticeboard: today's applicants on the left, your staff and their weekly rota on
    /// the right. Purely visual; the buttons on it are <see cref="StaffButton"/>s.
    /// </summary>
    public class StaffBoard : MonoBehaviour
    {
        [SerializeField] private Text[] applicantTexts;
        [SerializeField] private GameObject[] hireButtons;
        [SerializeField] private Text[] staffTexts;
        [SerializeField] private GameObject[] fireButtons;
        [SerializeField, Tooltip("Row-major: staff row * 7 + weekday.")] private Renderer[] rotaButtons;
        [SerializeField] private Text[] weekdayHeaders;

        private static readonly Color On = new(0.25f, 0.75f, 0.3f);
        private static readonly Color Off = new(0.25f, 0.22f, 0.2f);
        private static readonly Color OnButWantsOff = new(0.9f, 0.55f, 0.15f); // working a day they asked to have off
        private static readonly Color OffAsWanted = new(0.2f, 0.25f, 0.45f);
        private MaterialPropertyBlock _props;
        private float _nextRefresh;

        private void Awake() => _props = new MaterialPropertyBlock();

        private void Update()
        {
            if (Time.time < _nextRefresh) return;
            _nextRefresh = Time.time + 0.2f;

            var m = StaffManager.Instance;
            bool live = m != null && m.IsSpawned;

            for (int i = 0; i < applicantTexts.Length; i++)
            {
                bool has = live && i < m.Applicants.Count;
                if (applicantTexts[i] != null) applicantTexts[i].text = has ? Describe(m.Applicants[i], true) : (i == 0 && live ? Loc.T("No more applicants today") : "");
                if (i < hireButtons.Length && hireButtons[i] != null && hireButtons[i].activeSelf != has) hireButtons[i].SetActive(has);
            }

            for (int r = 0; r < staffTexts.Length; r++)
            {
                bool has = live && r < m.Hired.Count;
                if (staffTexts[r] != null)
                {
                    string text = has ? Describe(m.Hired[r], false) : (r == 0 && live && m.Hired.Count == 0 ? Loc.T("No staff yet: hire someone!") : "");
                    if (has && r == staffTexts.Length - 1 && m.Hired.Count > staffTexts.Length)
                        text += Loc.F("\n<size=18><b>+{0} more: see the office laptop</b></size>", m.Hired.Count - staffTexts.Length);
                    staffTexts[r].text = text;
                }
                if (r < fireButtons.Length && fireButtons[r] != null && fireButtons[r].activeSelf != has) fireButtons[r].SetActive(has);

                for (int d = 0; d < 7; d++)
                {
                    int index = r * 7 + d;
                    if (index >= rotaButtons.Length || rotaButtons[index] == null) continue;
                    var go = rotaButtons[index].gameObject;
                    if (go.activeSelf != has) go.SetActive(has);
                    if (!has) continue;
                    rotaButtons[index].GetPropertyBlock(_props);
                    var s = m.Hired[r];
                    _props.SetColor("_BaseColor", s.WorksOn(d) ? (s.PrefersOff(d) ? OnButWantsOff : On) : (s.PrefersOff(d) ? OffAsWanted : Off));
                    rotaButtons[index].SetPropertyBlock(_props);
                }
            }

            // Highlight today's column.
            int today = DayClock.Instance != null && DayClock.Instance.IsSpawned ? StaffNames.WeekdayOf(DayClock.Instance.Day) : -1;
            for (int d = 0; d < weekdayHeaders.Length && d < 7; d++)
            {
                if (weekdayHeaders[d] == null) continue;
                weekdayHeaders[d].text = StaffNames.Weekdays[d].Substring(0, 2);
                weekdayHeaders[d].color = d == today ? new Color(1f, 0.85f, 0.3f) : Color.white;
            }
        }

        private static string Describe(StaffData s, bool applicant)
        {
            string role = StaffNames.RoleName(s.JobRole).ToUpperInvariant();
            var traits = StaffPersonalities.Of(s.Kind);
            string stats = Loc.F("Speed {0} · Charm {1} · Honesty {2}", s.Speed, s.Charm, s.Honesty);
            string offDays = "";
            for (int d = 0; d < 7; d++) if (s.PrefersOff(d)) offDays += (offDays.Length > 0 ? "/" : "") + StaffNames.Weekdays[d];
            string prefs = Loc.F("{0} · wants {1} shifts{2}", traits.Name, traits.MaxShifts, (offDays.Length > 0 ? Loc.F(" · {0} off", offDays) : ""));
            string level = $"Lv{s.Level} {StaffLevels.Name(s.Level)}";
            if (applicant)
                return Loc.F("<b>{0}</b> ({1}, {2})  {3}/shift\n<size=20>{4}</size>\n<size=18><i>{5}. {6}</i></size>", s.Name, role, level, Money.Format(s.WagePence), stats, prefs, traits.Blurb);

            string mood = s.Morale >= 75 ? "<color=#7fe07f>happy</color>" : s.Morale >= 50 ? "ok" : s.Morale >= 30 ? "<color=#ffc15a>grumbling</color>" : Loc.T("<color=#ff6b5a>fed up</color>");
            string asks = s.SickDays > 0 ? Loc.T("  <color=#ff6b5a>OFF SICK</color>") : s.WantsRaise ? Loc.F("  <color=#ffc15a>wants {0} (PAY)</color>", Money.Format(s.WantsPence)) : "";
            return Loc.F("<b>{0}</b> <size=18>{1} · {2}</size>  {3}{4}  <size=18>Mood: {5}</size>\n", s.Name, role, level, Money.Format(s.WagePence), asks, mood) +
                   Loc.F("<size=18>Spd {0} · Chm {1} · Hon {2} · {3} · {4} on rota</size>", s.Speed, s.Charm, s.Honesty, prefs, s.RotaCount);
        }
    }
}
