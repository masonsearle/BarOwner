using System.Collections.Generic;
using BarOwner.Bar;
using BarOwner.Day;
using BarOwner.Economy;
using BarOwner.Interaction;
using BarOwner.Player;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.Games
{
    /// <summary>
    /// A pub fruit machine (bought from the furniture catalogue, placed like any decor). £1 a go,
    /// three reels: three of a kind or two cherries pay out. It returns about 83p in the pound, so the
    /// pub makes money when customers play it: their losses build up in the cash box, which you empty
    /// with [F] (it's also emptied into the till overnight). You can play it too, with the pub's money...
    /// </summary>
    public class FruitMachine : NetworkBehaviour, IInteractable, ITalkable
    {
        public static readonly List<FruitMachine> All = new();

        private static readonly string[] Symbols = { "CHERRY", "LEMON", "BELL", "BAR", "7" };
        private static readonly Color[] SymbolColours =
        {
            new(1f, 0.25f, 0.3f), new(1f, 0.95f, 0.3f), new(1f, 0.75f, 0.2f), new(0.5f, 0.85f, 1f), new(1f, 0.4f, 1f),
        };
        private static readonly int[] Weights = { 5, 4, 3, 2, 1 };          // cherries common, sevens rare
        private static readonly int[] ThreeOfAKind = { 400, 500, 1000, 2000, 5000 }; // pence

        [SerializeField] private Text[] reels;
        [SerializeField] private Text display;
        [SerializeField] private int stakePence = 100;
        [SerializeField] private float spinSeconds = 1.2f;

        private readonly NetworkVariable<int> _cashBox = new();

        // Client-side reel animation.
        private float _spinUntil;
        private int[] _result = { 0, 1, 2 };
        private string _resultText = "";
        private float _nextFlicker;

        // Server: who's using it.
        private object _reservedBy;
        private float _reservedUntil;
        private float _nextSpinAllowed;

        public int CashBox => _cashBox.Value;
        public Vector3 PlayPosition => transform.TransformPoint(new Vector3(0f, 0f, -0.75f));
        public bool IsInPub => Building.PubZones.IsPublic(transform.position);

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            _cashBox.OnValueChanged += (_, _) => RefreshDisplay();
            ShowReels(_result);
            RefreshDisplay();
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            if (IsServer && _cashBox.Value > 0) BankCashBox(); // don't lose the takings if it's moved/removed
        }

        // ---------------------------------------------------------------- players

        public string GetPrompt(PlayerInteractor interactor)
        {
            if (!IsSpawned) return null;
            if (interactor.Held != null) return null;
            return Loc.F("Play the fruit machine ({0} from the till)", Money.Format(stakePence));
        }

        public void Interact(PlayerInteractor interactor) => PlayRpc();

        public string GetTalkPrompt(PlayerInteractor interactor) =>
            IsSpawned && _cashBox.Value > 0 ? Loc.F("Empty the cash box ({0})", Money.Format(_cashBox.Value)) : null;

        public void Talk(PlayerInteractor interactor) => EmptyRpc();

        [Rpc(SendTo.Server)]
        private void PlayRpc()
        {
            if (Time.time < _nextSpinAllowed) return;
            var till = BarTill.Instance;
            if (till == null || !till.ServerTrySpend(stakePence, transform.position)) return;
            int payout = ServerSpin(out string text);
            if (payout > 0) till.ServerDeposit(payout, transform.position + Vector3.up * 1.8f);
            PubLedger.Instance?.ServerRecordGaming(payout - stakePence);
        }

        [Rpc(SendTo.Server)]
        private void EmptyRpc()
        {
            if (_cashBox.Value > 0) BankCashBox();
        }

        private void BankCashBox()
        {
            int cash = _cashBox.Value;
            _cashBox.Value = 0;
            BarTill.Instance?.ServerDeposit(cash, transform.position + Vector3.up * 1.8f);
            PubLedger.Instance?.ServerRecordGaming(cash);
        }

        /// <summary>SERVER: overnight the takings go in the till.</summary>
        public static void ServerBankAll()
        {
            foreach (var m in All) if (m != null && m.IsSpawned && m._cashBox.Value > 0) m.BankCashBox();
        }

        // ---------------------------------------------------------------- customers

        /// <summary>SERVER: a nearby, free machine in the customer area, or null.</summary>
        public static FruitMachine ServerFindFree(Vector3 near, float range, object who)
        {
            FruitMachine best = null;
            float bestDistance = range;
            foreach (var m in All)
            {
                if (m == null || !m.IsSpawned || !m.IsInPub) continue;
                if (m._reservedBy != null && m._reservedBy != who && Time.time < m._reservedUntil) continue;
                float d = Vector3.Distance(near, m.transform.position);
                if (d < bestDistance) { best = m; bestDistance = d; }
            }
            return best;
        }

        public bool ServerTryReserve(object who, float seconds)
        {
            if (_reservedBy != null && _reservedBy != who && Time.time < _reservedUntil) return false;
            _reservedBy = who;
            _reservedUntil = Time.time + seconds;
            return true;
        }

        public void ServerRelease(object who)
        {
            if (_reservedBy == who) _reservedBy = null;
        }

        /// <summary>SERVER: a customer puts a pound in. Their stake goes in the cash box, winnings come out of it.</summary>
        public int ServerCustomerSpin()
        {
            int payout = ServerSpin(out _);
            _cashBox.Value += stakePence - payout;
            return payout;
        }

        // ---------------------------------------------------------------- the reels

        private int ServerSpin(out string text)
        {
            _nextSpinAllowed = Time.time + spinSeconds + 0.2f;
            var r = new[] { Pick(), Pick(), Pick() };
            int payout = 0;
            if (r[0] == r[1] && r[1] == r[2]) payout = ThreeOfAKind[r[0]];
            else
            {
                int cherries = 0;
                foreach (int s in r) if (s == 0) cherries++;
                if (cherries == 2) payout = 200;
            }
            text = payout >= 5000 ? Loc.T("JACKPOT!!!") : payout > 0 ? Loc.F("WIN {0}", Money.Format(payout)) : Loc.T("No luck");
            SpinRpc(r[0], r[1], r[2], text);
            return payout;
        }

        private static int Pick()
        {
            int total = 0;
            foreach (int w in Weights) total += w;
            int roll = Random.Range(0, total);
            for (int i = 0; i < Weights.Length; i++)
            {
                if (roll < Weights[i]) return i;
                roll -= Weights[i];
            }
            return 0;
        }

        [Rpc(SendTo.Everyone)]
        private void SpinRpc(int a, int b, int c, string text)
        {
            _result = new[] { a, b, c };
            _resultText = text;
            _spinUntil = Time.time + spinSeconds;
            if (display != null) display.text = "...";
            Audio.Sfx.At(Audio.Sfx.FruitSpin, transform.position + Vector3.up, 0.7f, 0.02f, 16f);
            if (text.StartsWith("WIN") || text.StartsWith("JACKPOT")) Audio.Sfx.AtDelayed(Audio.Sfx.FruitWin, transform.position + Vector3.up, spinSeconds, text.StartsWith("JACKPOT") ? 1f : 0.7f);
        }

        private void Update()
        {
            if (_spinUntil <= 0f) return;
            if (Time.time >= _spinUntil)
            {
                _spinUntil = 0f;
                ShowReels(_result);
                if (display != null) display.text = _resultText;
                return;
            }
            if (Time.time < _nextFlicker) return;
            _nextFlicker = Time.time + 0.07f;
            ShowReels(new[] { Random.Range(0, Symbols.Length), Random.Range(0, Symbols.Length), Random.Range(0, Symbols.Length) });
        }

        private void ShowReels(int[] symbols)
        {
            if (reels == null) return;
            for (int i = 0; i < reels.Length && i < symbols.Length; i++)
            {
                if (reels[i] == null) continue;
                reels[i].text = Symbols[symbols[i]];
                reels[i].color = SymbolColours[symbols[i]];
            }
        }

        private void RefreshDisplay()
        {
            if (display != null && _spinUntil <= 0f && string.IsNullOrEmpty(_resultText))
                display.text = Loc.T("£1 A GO");
        }
    }
}
