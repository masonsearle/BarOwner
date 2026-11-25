using System.Collections.Generic;
using BarOwner.Economy;
using BarOwner.Interaction;
using BarOwner.Player;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Bar
{
    /// <summary>
    /// The till on the bar, and where the money actually goes in. Serve someone and they hand you the cash (it's
    /// in your hand: PlayerAvatar.CashInHand); press E at a till to ring it up and it goes in the pub's money,
    /// with the drawer popping open. Staff do the same: after serving they step over to the nearest till and ring
    /// it up (the Till_Ring clip). With no till built, money goes straight in as before. Anything still in hand at
    /// closing is banked.
    /// </summary>
    public class TillRegister : NetworkBehaviour, IInteractable
    {
        public static readonly List<TillRegister> All = new();

        [SerializeField, Tooltip("Slides out when the till's rung up (optional).")] private Transform drawer;
        [SerializeField] private float useRange = 2.5f;

        private Vector3 _drawerHome, _drawerOpen;
        private float _drawerOpenUntil;
        private BarFixture _fixture;

        /// <summary>Where a member of staff stands to use it (behind the counter).</summary>
        public Vector3 StaffPoint => _fixture != null ? _fixture.StaffPoint : transform.position - transform.forward * 0.6f;

        /// <summary>Is there a till anyone can ring money up at?</summary>
        public static bool Any
        {
            get { foreach (var t in All) if (t != null && t.IsSpawned) return true; return false; }
        }

        public static TillRegister Nearest(Vector3 from)
        {
            TillRegister best = null;
            float bestDistance = float.MaxValue;
            foreach (var t in All)
            {
                if (t == null || !t.IsSpawned) continue;
                float d = (t.transform.position - from).sqrMagnitude;
                if (d < bestDistance) { bestDistance = d; best = t; }
            }
            return best;
        }

        private void Awake()
        {
            _fixture = GetComponent<BarFixture>();
            if (drawer != null)
            {
                _drawerHome = drawer.localPosition;
                // 14 cm out towards the staff side (the till's +Z), whatever axes the drawer's parent has.
                Vector3 outward = transform.forward * 0.14f;
                _drawerOpen = _drawerHome + (drawer.parent != null ? drawer.parent.InverseTransformVector(outward) : outward);
            }
        }

        public override void OnNetworkSpawn() => All.Add(this);
        public override void OnNetworkDespawn() => All.Remove(this);

        public string GetPrompt(PlayerInteractor interactor)
        {
            if (!IsSpawned) return null;
            var avatar = interactor.GetComponent<PlayerAvatar>();
            int cash = avatar != null ? avatar.CashInHand : 0;
            return cash > 0 ? Loc.F("Ring up {0}", Money.Format(cash)) : Loc.T("~Till: ring up the cash customers hand you here");
        }

        public void Interact(PlayerInteractor interactor) => RingUpRpc();

        [Rpc(SendTo.Server)]
        private void RingUpRpc(RpcParams rpcParams = default)
        {
            var nm = NetworkManager;
            if (nm == null || !nm.ConnectedClients.TryGetValue(rpcParams.Receive.SenderClientId, out var client) || client.PlayerObject == null) return;
            var avatar = client.PlayerObject.GetComponent<PlayerAvatar>();
            if (avatar == null || Vector3.Distance(client.PlayerObject.transform.position, transform.position) > useRange) return;
            int cash = avatar.ServerTakeCash();
            if (cash <= 0) return;
            BarTill.Instance?.ServerDeposit(cash, transform.position + Vector3.up * 0.6f);
            Day.DayClock.Instance?.ServerReach(Day.Milestone.FirstRingUp);
            DrawerRpc();
        }

        /// <summary>SERVER: a member of staff rings up what they took.</summary>
        public void ServerStaffRingUp(int pence)
        {
            if (!IsServer || pence <= 0) return;
            BarTill.Instance?.ServerDeposit(pence, transform.position + Vector3.up * 0.6f);
            DrawerRpc();
        }

        /// <summary>SERVER: closing time: whatever players are still holding goes in the till.</summary>
        public static void ServerBankEveryonesCash()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer) return;
            foreach (var client in nm.ConnectedClientsList)
            {
                if (client.PlayerObject == null) continue;
                var avatar = client.PlayerObject.GetComponent<PlayerAvatar>();
                if (avatar == null) continue;
                int cash = avatar.ServerTakeCash();
                if (cash > 0) BarTill.Instance?.ServerDeposit(cash, client.PlayerObject.transform.position + Vector3.up * 1.5f);
            }
        }

        [Rpc(SendTo.Everyone)]
        private void DrawerRpc()
        {
            _drawerOpenUntil = Time.time + 0.9f;
            UI.PubSfx.At(UI.PubSfx.TillRing, transform.position);
        }

        private void Update()
        {
            if (drawer == null) return;
            bool open = Time.time < _drawerOpenUntil;
            Vector3 target = open ? _drawerOpen : _drawerHome;
            drawer.localPosition = Vector3.Lerp(drawer.localPosition, target, 1f - Mathf.Exp(-18f * Time.deltaTime));
        }
    }
}
