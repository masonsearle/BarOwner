using BarOwner.Bar;
using BarOwner.Day;
using BarOwner.Decor;
using BarOwner.Economy;
using BarOwner.Interaction;
using BarOwner.Staff;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Events
{
    /// <summary>
    /// Weekly theme-night schedule (set on the events board in the office) and tonight's event.
    /// When the pub opens, the scheduled night goes ahead if its kit is in the bar room (telly,
    /// mic, amp) and its cost can be paid; otherwise it's a normal night. The bar lights change
    /// colour to suit.
    /// </summary>
    public class EventSchedule : NetworkBehaviour
    {
        public static EventSchedule Instance { get; private set; }

        [SerializeField] private Light[] barLights;
        [SerializeField, Tooltip("The floating board above tonight's stage (question, now singing, the score...).")] private GameObject showBoard;
        [SerializeField] private UnityEngine.UI.Text showBoardText;

        // 7 weekdays × 3 bits each, packed into one int so it syncs and saves trivially.
        private readonly NetworkVariable<int> _schedule = new(0);
        private readonly NetworkVariable<ThemeNight> _tonight = new(ThemeNight.None);
        private readonly NetworkVariable<NetworkObjectReference> _anchor = new();

        private Color[] _originalColours;

        public ThemeNight Tonight => _tonight.Value;
        public int PackedSchedule => _schedule.Value;

        public override void OnNetworkSpawn()
        {
            Instance = this;
            if (barLights != null)
            {
                _originalColours = new Color[barLights.Length];
                for (int i = 0; i < barLights.Length; i++)
                    if (barLights[i] != null) _originalColours[i] = barLights[i].color;
            }
            _tonight.OnValueChanged += OnTonightChanged;
            ApplyLighting(_tonight.Value);
        }

        public override void OnNetworkDespawn()
        {
            _tonight.OnValueChanged -= OnTonightChanged;
            if (Instance == this) Instance = null;
        }

        public ThemeNight ThemeFor(int weekday) => (ThemeNight)((_schedule.Value >> (weekday * 3)) & 0b111);

        /// <summary>Can this night be booked yet (the first week: quizzes from day 3, the rest from day 5)?</summary>
        public static bool Allowed(ThemeNight night) =>
            night == ThemeNight.None || (night == ThemeNight.Quiz ? Progression.Has(Feature.QuizNight) : Progression.Has(Feature.ThemeNights));

        /// <summary>Is this kind of night booked on any day this week?</summary>
        public bool Booked(ThemeNight night)
        {
            for (int d = 0; d < 7; d++) if (ThemeFor(d) == night) return true;
            return false;
        }

        [Rpc(SendTo.Server)]
        public void RequestCycleRpc(int weekday)
        {
            if (weekday < 0 || weekday > 6 || !Progression.Has(Feature.QuizNight)) return;
            var next = ThemeFor(weekday);
            for (int i = 0; i < ThemeNights.Count; i++)
            {
                next = (ThemeNight)(((int)next + 1) % ThemeNights.Count);
                if (Allowed(next)) break; // (skip the ones you can't book yet)
            }
            int mask = ~(0b111 << (weekday * 3));
            _schedule.Value = (_schedule.Value & mask) | ((int)next << (weekday * 3));
        }

        public void ServerSetPackedSchedule(int packed)
        {
            if (IsServer) _schedule.Value = packed;
        }

        // ---------------------------------------------------------------- day hooks (server)

        public void ServerOnDayStarted(int day)
        {
            if (!IsServer) return;
            ThemeNight planned = ThemeFor(StaffNames.WeekdayOf(day));
            if (planned == ThemeNight.None || !Allowed(planned)) { _tonight.Value = ThemeNight.None; return; }

            DecorType? needs = ThemeNights.Requires(planned);
            if (needs.HasValue && !HasInBarRoom(needs.Value))
            {
                _tonight.Value = ThemeNight.None;
                DayClock.Instance?.ServerAnnounce(Loc.F("{0} cancelled: no {1} out in the pub!", ThemeNights.Name(planned), DecorCatalog.Name(needs.Value)), 4f);
                return;
            }

            int cost = ThemeNights.CostPence(planned);
            if (cost > 0 && (BarTill.Instance == null || !BarTill.Instance.ServerTrySpend(cost, transform.position)))
            {
                _tonight.Value = ThemeNight.None;
                DayClock.Instance?.ServerAnnounce(Loc.F("{0} cancelled: can't afford {1}", ThemeNights.Name(planned), Money.Format(cost)), 4f);
                return;
            }

            if (cost > 0) PubLedger.Instance?.ServerRecordEntertainment(cost);
            _anchor.Value = needs.HasValue ? new NetworkObjectReference(FindInBarRoom(needs.Value).NetworkObject) : default;
            _tonight.Value = planned;
            DayClock.Instance?.ServerAnnounce(Loc.F("Tonight: {0}!", ThemeNights.Name(planned)), 3.5f);
        }

        public void ServerOnDayEnded()
        {
            if (IsServer) { _tonight.Value = ThemeNight.None; _anchor.Value = default; }
        }

        private static bool HasInBarRoom(DecorType type) => FindInBarRoom(type) != null;

        private static DecorItem FindInBarRoom(DecorType type)
        {
            foreach (var item in DecorItem.All)
                if (item != null && item.IsSpawned && item.Type == type && item.IsInPublicArea &&
                    !item.GetComponent<Grabbable>().IsHeld)
                    return item;
            return null;
        }

        // ---------------------------------------------------------------- tonight's stage (everyone)

        /// <summary>The kit tonight's show happens at (mic stand, amp, telly). Null on a normal night.</summary>
        public DecorItem Anchor => _anchor.Value.TryGet(out NetworkObject obj) && obj != null ? obj.GetComponent<DecorItem>() : null;

        /// <summary>The stage, on the floor.</summary>
        public Vector3 StagePosition
        {
            get
            {
                var a = Anchor;
                if (a == null) return transform.position;
                return a.transform.position; // decor roots sit on the floor
            }
        }

        /// <summary>Which way the audience is from the stage (the kit faces -Z).</summary>
        public Vector3 AudienceDirection
        {
            get
            {
                var a = Anchor;
                Vector3 f = a != null ? -a.transform.forward : Vector3.forward;
                f.y = 0f;
                return f.sqrMagnitude > 0.001f ? f.normalized : Vector3.forward;
            }
        }

        /// <summary>A spot in the crowd in front of the stage (spread by seed), facing it.</summary>
        public Vector3 CrowdSpot(int seed, out Vector3 facing, float minRadius = 1.7f, float maxRadius = 3.8f)
        {
            int s = Mathf.Abs(seed);
            float angle = ((s % 13) / 12f - 0.5f) * 120f;
            float radius = Mathf.Lerp(minRadius, maxRadius, ((s / 13) % 7) / 6f);
            Vector3 dir = Quaternion.AngleAxis(angle, Vector3.up) * AudienceDirection;
            Vector3 p = StagePosition + dir * radius;
            facing = StagePosition - p;
            facing.y = 0f;
            return p;
        }

        private void Update()
        {
            if (showBoard == null) return;
            var show = TonightShow.Current;
            string text = show != null ? show.BoardText : null;
            bool on = !string.IsNullOrEmpty(text) && Anchor != null;
            if (showBoard.activeSelf != on) showBoard.SetActive(on);
            if (!on) return;
            showBoard.transform.position = Anchor.transform.position + Vector3.up * 2.35f;
            if (showBoardText != null && showBoardText.text != text) showBoardText.text = text;
        }

        // ---------------------------------------------------------------- lighting (everyone)

        private void OnTonightChanged(ThemeNight previous, ThemeNight current) => ApplyLighting(current);

        private void ApplyLighting(ThemeNight night)
        {
            if (barLights == null || _originalColours == null) return;
            for (int i = 0; i < barLights.Length; i++)
            {
                if (barLights[i] == null) continue;
                barLights[i].color = night switch
                {
                    ThemeNight.Karaoke => i % 2 == 0 ? new Color(1f, 0.4f, 0.8f) : new Color(0.5f, 0.4f, 1f),
                    ThemeNight.LiveMusic => i % 2 == 0 ? new Color(1f, 0.5f, 0.3f) : new Color(0.4f, 0.6f, 1f),
                    ThemeNight.Sports => new Color(0.9f, 0.95f, 1f),
                    _ => _originalColours[i],
                };
            }
        }
    }
}
