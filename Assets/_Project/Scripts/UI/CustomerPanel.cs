using System.Collections.Generic;
using System.Linq;
using System.Text;
using BarOwner.Bar;
using BarOwner.Customers;
using BarOwner.Player;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.UI
{
    /// <summary>
    /// The "talk to a customer" screen (F while looking at someone): their driving licence on the left (check it for
    /// fakes), what you know about them on the right, and the conversation underneath. Pick one of three things to
    /// say (click or 1/2/3); they answer, their mates chip in, and sometimes they ask you something with three ways
    /// to reply. The server runs the conversation (see Customer.Talk.cs). Local to each player; built by the scene builder.
    /// </summary>
    public class CustomerPanel : MonoBehaviour
    {
        private static CustomerPanel _instance;

        [SerializeField] private GameObject root;
        [SerializeField] private LicenceCard licence;

        [Header("Notes & chat")]
        [SerializeField] private Text notes;
        [SerializeField] private Text dialogue;
        [SerializeField] private Button[] optionButtons = new Button[3];
        [SerializeField] private Button askToLeaveButton;
        [SerializeField] private Button closeButton;

        [SerializeField, Tooltip("Walk further than this away and the conversation ends.")] private float maxDistance = 4.5f;
        [SerializeField] private int logLines = 9;

        private Customer _customer;
        private int _openedFrame;
        private float _nextNotesRefresh;
        private readonly List<string> _log = new();
        private readonly ushort[] _optionIds = new ushort[3];
        private readonly string[] _optionLabels = new string[3];
        private int _optionCount;
        private bool _waiting;

        public static bool IsOpen => _instance != null && _instance._customer != null && _instance.root.activeSelf;

        private void Awake()
        {
            _instance = this;
            root.SetActive(false);
            for (int i = 0; i < optionButtons.Length; i++)
            {
                int index = i;
                if (optionButtons[i] != null) optionButtons[i].onClick.AddListener(() => Choose(index));
            }
            askToLeaveButton.onClick.AddListener(AskToLeave);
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
            _instance.Hide(sayBye: true);
        }

        public static void OnCustomerGone(Customer customer)
        {
            if (_instance != null && _instance._customer == customer) _instance.Hide(sayBye: false);
        }

        /// <summary>From the server: a line (who: 0 them, 1 a mate / someone else, 3 a note) and maybe new options.</summary>
        public static void OnTalk(Customer customer, string speaker, string line, byte who, string options)
        {
            if (_instance == null || _instance._customer != customer || !_instance.root.activeSelf) return;
            _instance.Receive(speaker, line, who, options);
        }

        // ---------------------------------------------------------------- panel

        private void Show(Customer customer)
        {
            if (_customer != null && _customer != customer) Hide(sayBye: true);
            _customer = customer;
            _openedFrame = Time.frameCount;
            _log.Clear();
            dialogue.text = "";
            SetOptions(0);
            _waiting = true;
            root.SetActive(true);
            if (licence != null) licence.Show(customer);
            RefreshNotes();
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            customer.ClientStartTalk();
        }

        private void Hide(bool sayBye)
        {
            if (sayBye && _customer != null && _customer.IsSpawned) _customer.ClientEndTalk();
            _customer = null;
            root.SetActive(false);
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private void Update()
        {
            if (_customer == null || !root.activeSelf) return;

            var kb = Keyboard.current;
            if (Time.frameCount > _openedFrame && kb != null)
            {
                // F (or Tab) again closes it.
                if (Player.GameInput.Pressed(Player.GameAction.Talk) || kb.tabKey.wasPressedThisFrame) { Hide(sayBye: true); return; }
                if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame) Choose(0);
                else if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame) Choose(1);
                else if (kb.digit3Key.wasPressedThisFrame || kb.numpad3Key.wasPressedThisFrame) Choose(2);
            }
            // Walking away ends it.
            var me = PlayerMotor.LocalPlayer;
            if (me == null || Vector3.Distance(me.transform.position, _customer.transform.position) > maxDistance) { Hide(sayBye: true); return; }

            if (Time.unscaledTime >= _nextNotesRefresh)
            {
                _nextNotesRefresh = Time.unscaledTime + 0.5f;
                RefreshNotes();
            }
        }

        private void Receive(string speaker, string line, byte who, string options)
        {
            if (!string.IsNullOrEmpty(line))
            {
                switch (who)
                {
                    case 0: AddLine($"<color=#ffe2a8><b>{speaker}:</b></color> {line}"); break;
                    case 1: AddLine($"<color=#9fd3ff><b>{speaker}:</b></color> {line}"); break;
                    default: AddLine($"<i>{line}</i>"); break;
                }
            }
            if (string.IsNullOrEmpty(options)) return;
            _waiting = false;
            if (options == "-")
            {
                SetOptions(0);
                AddLine(Loc.T("<i><color=#bbbbbb>You've run out of things to ask. Say bye, or come back later.</color></i>"));
                return;
            }
            int n = 0;
            foreach (var row in options.Split('\n'))
            {
                if (n >= 3) break;
                int tab = row.IndexOf('\t');
                if (tab <= 0 || !ushort.TryParse(row.Substring(0, tab), out var id)) continue;
                _optionIds[n] = id;
                _optionLabels[n] = row.Substring(tab + 1);
                n++;
            }
            SetOptions(n);
        }

        private void SetOptions(int count)
        {
            _optionCount = count;
            for (int i = 0; i < optionButtons.Length; i++)
            {
                var b = optionButtons[i];
                if (b == null) continue;
                bool on = i < count;
                b.gameObject.SetActive(on);
                if (on) b.GetComponentInChildren<Text>().text = $"<b>{i + 1}.</b>  {_optionLabels[i]}";
                b.interactable = on;
            }
        }

        private void Choose(int index)
        {
            if (_customer == null || _waiting || index < 0 || index >= _optionCount) return;
            AddLine($"<color=#ffd27a><b>You:</b> {_optionLabels[index]}</color>");
            _waiting = true;
            ushort id = _optionIds[index];
            SetOptions(0);
            _customer.ClientPick(id);
        }

        private void AskToLeave()
        {
            if (_customer == null) return;
            AddLine(Loc.F("<color=#ffd27a><b>You:</b> {0}</color>", (_customer.IsTroublemaker ? Loc.T("Right, you. Out. Now.") : Loc.T("I'm going to have to ask you to leave."))));
            _customer.ClientAskToLeave();
            SetOptions(0);
            Invoke(nameof(HideIfOpen), 1.6f);
        }

        private void HideIfOpen()
        {
            if (_customer != null) Hide(sayBye: false);
        }

        private void AddLine(string line)
        {
            _log.Add(line);
            while (_log.Count > logLines) _log.RemoveAt(0);
            dialogue.text = string.Join("\n", _log);
        }

        private void RefreshNotes()
        {
            var c = _customer;
            if (c == null) return;
            var id = c.Identity;

            var sb = new StringBuilder();
            sb.AppendLine($"<size=30><b>{c.DisplayName}</b></size>{(c.IsRegular ? "  <color=#ffd24d>★ REGULAR</color>" : "")}");
            sb.AppendLine($"<size=17><color=#c9b79a>{TypeWord(c.Type)}</color></size>");
            sb.AppendLine();
            sb.AppendLine(Loc.F("<b>Age</b>          {0} <size=17>(going by the licence)</size>", id.CardAge));
            sb.AppendLine($"<b>Does</b>         {id.Job}");
            sb.AppendLine($"<b>From</b>         {id.Town}");
            sb.AppendLine(c.IsRegular
                ? Loc.F("<b>Usual</b>        {0}  <size=17>({1} visits)</size>", Drinks.Name(c.Usual), c.Visits)
                : $"<b>Favourite</b>   {Drinks.StyleName(id.Favourite)}");

            var mates = c.Mates().ToList();
            string with = mates.Count == 0 ? Loc.T("On their own")
                : c.Group == GroupKind.Couple ? $"{mates[0].DisplayName} (partner)"
                : string.Join(", ", mates.Select(m => m.DisplayName.Split(' ')[0])) + " (mates)";
            sb.AppendLine($"<b>With</b>         {with}");
            sb.AppendLine($"<b>State</b>        {StateWord(c)}");
            float mood = c.Mood;
            string moodWord = mood >= 0.8f ? Loc.T("<color=#7fe07f>Having a great night</color>") : mood >= 0.6f ? Loc.T("<color=#b6e07f>Happy</color>")
                : mood >= 0.4f ? Loc.T("Alright") : mood >= 0.25f ? Loc.T("<color=#ffc15a>Fed up</color>") : Loc.T("<color=#ff6b5a>Miserable</color>");
            sb.AppendLine($"<b>Mood</b>         {moodWord}");
            notes.text = sb.ToString();

            askToLeaveButton.GetComponentInChildren<Text>().text = c.IsTroublemaker ? Loc.T("Chuck them out") : Loc.T("Ask them to leave");
        }

        private static string TypeWord(CustomerType t) => t switch
        {
            CustomerType.Local => Loc.T("Local"), CustomerType.Student => Loc.T("Student"), CustomerType.OfficeWorker => Loc.T("Office worker"),
            CustomerType.Pensioner => Loc.T("Pensioner"), CustomerType.Lad => Loc.T("One of the lads"), CustomerType.SportsFan => Loc.T("Sports fan"), _ => "",
        };

        private static string StateWord(Customer c)
        {
            if (c.IsTroublemaker) return Loc.T("<color=#ff6b5a>Kicking off</color>");
            float d = c.Drunkenness;
            return d >= 0.85f ? Loc.T("<color=#ff9a5a>Hammered</color>")
                : d >= 0.7f ? Loc.T("<color=#ffc15a>Sloshed</color>")
                : d >= 0.4f ? Loc.T("Merry")
                : d >= 0.15f ? Loc.T("Had a couple")
                : Loc.T("Sober");
        }
    }
}
