using System.Linq;
using System.Text;
using BarOwner.Bar;
using BarOwner.Customers;
using BarOwner.Player;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace BarOwner.UI
{
    /// <summary>
    /// The "talk to a customer" screen (F while looking at someone): their driving licence on the left
    /// (check it for fakes: date of birth, expiry, spelling, hologram, photo), what you know about them
    /// on the right, and things to say underneath. Their answers come back as speech from the server.
    /// Local to each player; built by the scene builder.
    /// </summary>
    public class CustomerPanel : MonoBehaviour
    {
        private static CustomerPanel _instance;

        [SerializeField] private GameObject root;

        [Header("Licence")]
        [SerializeField] private Text cardTitle;
        [SerializeField] private Text cardFields;
        [SerializeField] private Image photoBody;
        [SerializeField] private Image photoHead;
        [SerializeField] private Image photoHair;
        [SerializeField] private Image hologram;

        [Header("Notes & chat")]
        [SerializeField] private Text notes;
        [SerializeField] private Text dialogue;
        [SerializeField] private Button howsNightButton;
        [SerializeField] private Button opinionButton;
        [SerializeField] private Button aboutButton;
        [SerializeField] private Button askToLeaveButton;
        [SerializeField] private Button closeButton;

        [SerializeField, Tooltip("Walk further than this away and the conversation ends.")] private float maxDistance = 4.5f;

        private Customer _customer;
        private int _openedFrame;
        private float _nextNotesRefresh;
        private readonly StringBuilder _log = new();

        public static bool IsOpen => _instance != null && _instance._customer != null && _instance.root.activeSelf;

        private void Awake()
        {
            _instance = this;
            root.SetActive(false);
            howsNightButton.onClick.AddListener(() => Ask(TalkTopic.HowsYourNight, "How's your night going?"));
            opinionButton.onClick.AddListener(() => Ask(TalkTopic.Opinion, "What do you think of the place?"));
            aboutButton.onClick.AddListener(() => Ask(TalkTopic.AboutYou, "Tell me about yourself."));
            askToLeaveButton.onClick.AddListener(() => { Ask(TalkTopic.AskToLeave, "I'm going to have to ask you to leave."); CloseSoon(); });
            closeButton.onClick.AddListener(Close);
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        // ---------------------------------------------------------------- static API

        public static void Open(Customer customer)
        {
            if (_instance == null || customer == null) return;
            _instance.Show(customer);
        }

        public static void Close()
        {
            if (_instance == null || _instance._customer == null) return;
            _instance.Hide();
        }

        public static void OnCustomerGone(Customer customer)
        {
            if (_instance != null && _instance._customer == customer) _instance.Hide();
        }

        public static void OnCustomerSaid(Customer customer, string line)
        {
            if (_instance == null || _instance._customer != customer || !_instance.root.activeSelf) return;
            _instance.AddLine($"<b>{customer.DisplayName}:</b> {line}");
        }

        // ---------------------------------------------------------------- panel

        private void Show(Customer customer)
        {
            _customer = customer;
            _openedFrame = Time.frameCount;
            _log.Clear();
            dialogue.text = "";
            FillLicence(customer);
            RefreshNotes();
            root.SetActive(true);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            customer.ClientAsk(TalkTopic.Greet);
        }

        private void Hide()
        {
            _customer = null;
            root.SetActive(false);
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private void CloseSoon() => Invoke(nameof(HideIfOpen), 1.5f);

        private void HideIfOpen()
        {
            if (_customer != null) Hide();
        }

        private void Update()
        {
            if (_customer == null || !root.activeSelf) return;

            // F (or Tab) again closes it; walking away ends it.
            var kb = Keyboard.current;
            if (Time.frameCount > _openedFrame && kb != null && (kb.fKey.wasPressedThisFrame || kb.tabKey.wasPressedThisFrame)) { Hide(); return; }
            var me = PlayerMotor.LocalPlayer;
            if (me == null || Vector3.Distance(me.transform.position, _customer.transform.position) > maxDistance) { Hide(); return; }

            if (Time.unscaledTime >= _nextNotesRefresh)
            {
                _nextNotesRefresh = Time.unscaledTime + 0.5f;
                RefreshNotes();
            }
        }

        private void Ask(TalkTopic topic, string youSay)
        {
            if (_customer == null) return;
            AddLine($"<color=#ffd27a><b>You:</b> {youSay}</color>");
            _customer.ClientAsk(topic);
        }

        private void AddLine(string line)
        {
            _log.AppendLine(line);
            // Keep the last few lines.
            var lines = _log.ToString().Split('\n').Where(l => l.Length > 0).ToArray();
            if (lines.Length > 6)
            {
                _log.Clear();
                foreach (var l in lines.Skip(lines.Length - 6)) _log.AppendLine(l.TrimEnd('\r'));
            }
            dialogue.text = _log.ToString();
        }

        private void FillLicence(Customer c)
        {
            var id = c.Identity;
            cardTitle.text = $"{id.LicenceTitle}            <size=18>UK</size>";
            cardFields.text =
                $"<size=15>1.</size> <b>{id.Last.ToUpperInvariant()}</b>\n" +
                $"<size=15>2.</size> <b>{id.First.ToUpperInvariant()}</b>\n" +
                $"<size=15>3.</size> {id.DateOfBirth}  UNITED KINGDOM\n" +
                $"<size=15>4a.</size> {id.BirthDay:00}.{id.BirthMonth:00}.{id.ExpiryYear - 10}   <size=15>4b.</size> {id.BirthDay:00}.{id.BirthMonth:00}.{id.ExpiryYear}\n" +
                $"<size=15>5.</size> {id.LicenceNumber}\n" +
                $"<size=15>8.</size> {HouseNumber(c.Seed)} High Street, {id.Town.ToUpperInvariant()}";

            var traits = CustomerTypes.Traits(c.Type);
            photoBody.color = traits.Outfits[new System.Random(c.Seed).Next(traits.Outfits.Length)];
            photoHead.color = new Color(0.93f, 0.78f, 0.65f);
            photoHair.color = Customer.HairColour(c.Type, id.PhotoHairShade);
            hologram.gameObject.SetActive(id.HasHologram);
        }

        private static int HouseNumber(int seed) => new System.Random(seed ^ 0x5bd1e995).Next(1, 199);

        private void RefreshNotes()
        {
            var c = _customer;
            if (c == null) return;
            var id = c.Identity;
            int claimedAge = id.CardAge;

            var sb = new StringBuilder();
            sb.AppendLine($"<size=30><b>{c.DisplayName}</b></size>{(c.IsRegular ? "  <color=#ffd24d>★ REGULAR</color>" : "")}");
            sb.AppendLine();
            sb.AppendLine($"<b>Age</b>          {claimedAge} <size=18>(going by the licence)</size>");
            sb.AppendLine($"<b>Does</b>         {id.Job}");
            sb.AppendLine($"<b>From</b>         {id.Town}");
            sb.AppendLine(c.IsRegular
                ? $"<b>Usual</b>        {Drinks.Name(c.Usual)}  <size=18>({c.Visits} visits)</size>"
                : $"<b>Favourite</b>   {Drinks.Name(id.Favourite)}");

            var mates = c.Mates().ToList();
            string with = mates.Count == 0 ? "On their own"
                : c.Group == GroupKind.Couple ? $"{mates[0].DisplayName} (partner)"
                : string.Join(", ", mates.Select(m => m.DisplayName.Split(' ')[0])) + " (mates)";
            sb.AppendLine($"<b>With</b>         {with}");
            sb.AppendLine($"<b>State</b>        {StateWord(c)}");
            float mood = c.Mood;
            string moodWord = mood >= 0.8f ? "<color=#7fe07f>Having a great night</color>" : mood >= 0.6f ? "<color=#b6e07f>Happy</color>"
                : mood >= 0.4f ? "Alright" : mood >= 0.25f ? "<color=#ffc15a>Fed up</color>" : "<color=#ff6b5a>Miserable</color>";
            sb.AppendLine($"<b>Mood</b>         {moodWord}");
            notes.text = sb.ToString();

            // Asking someone to leave is for troublemakers, kids and the hammered.
            askToLeaveButton.GetComponentInChildren<Text>().text = c.IsTroublemaker ? "Chuck them out" : "Ask them to leave";
        }

        private static string StateWord(Customer c)
        {
            if (c.IsTroublemaker) return "<color=#ff6b5a>Kicking off</color>";
            float d = c.Drunkenness;
            return d >= 0.85f ? "<color=#ff9a5a>Hammered</color>"
                : d >= 0.7f ? "<color=#ffc15a>Sloshed</color>"
                : d >= 0.4f ? "Merry"
                : d >= 0.15f ? "Had a couple"
                : "Sober";
        }
    }
}
