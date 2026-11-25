using System.Collections.Generic;
using System.Text;
using BarOwner.Interaction;
using BarOwner.Player;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.Kitchen
{
    /// <summary>
    /// The pass: a heated shelf with the ticket rail above it. The rail lists every food order waiting (who,
    /// what, how long); the chef leaves finished plates on the shelf for whoever's running food; and burnt or
    /// unwanted food goes in its bin (E while carrying it).
    /// </summary>
    public class KitchenPass : NetworkBehaviour, IInteractable
    {
        public static readonly List<KitchenPass> All = new();

        [SerializeField] private Text tickets;
        [SerializeField] private Transform plateSpot;
        [SerializeField] private Transform standSpot;
        [SerializeField, Tooltip("A food window has a second side (the chef uses whichever side they're on).")] private Transform standSpotBack;
        [SerializeField, Tooltip("How many plates fit side by side, and how far apart.")] private int plateSlots = 4;
        [SerializeField] private float plateSpacing = 0.28f;
        [SerializeField] private float useRange = 2.6f;

        private readonly StringBuilder _sb = new();
        private float _nextRefresh;
        private int _platesPut;

        public Vector3 StandPosition => standSpot != null ? standSpot.position : transform.position - transform.forward * 0.7f;

        /// <summary>SERVER: the chef dings the service bell (everyone hears it).</summary>
        public void ServerRingBell()
        {
            if (IsServer) BellRpc();
        }

        [Rpc(SendTo.Everyone)]
        private void BellRpc() => UI.PubSfx.At(UI.PubSfx.Bell, transform.position + Vector3.up * 1.1f);

        /// <summary>The side to stand on coming from <paramref name="from"/> (a food window has two; the pass has one).</summary>
        public Vector3 StandPositionFor(Vector3 from)
        {
            if (standSpotBack == null) return StandPosition;
            return (standSpotBack.position - from).sqrMagnitude < (StandPosition - from).sqrMagnitude ? standSpotBack.position : StandPosition;
        }

        /// <summary>Where the next plate goes (spread along the shelf).</summary>
        public Vector3 NextPlatePosition()
        {
            Transform t = plateSpot != null ? plateSpot : transform;
            int slots = Mathf.Max(1, plateSlots);
            float x = (_platesPut++ % slots - (slots - 1) * 0.5f) * plateSpacing;
            return t.position + t.right * x + Vector3.up * 0.05f;
        }

        public override void OnNetworkSpawn() => All.Add(this);
        public override void OnNetworkDespawn() => All.Remove(this);

        public string GetPrompt(PlayerInteractor interactor)
        {
            if (!IsSpawned) return null;
            var held = interactor.Held != null ? interactor.Held.GetComponent<FoodItem>() : null;
            if (held == null) return null;
            if (held.Kind == FoodKind.Burnt) return Loc.T("Bin the burnt food");
            if (held.Kind == FoodKind.Plated)
            {
                foreach (var c in Kitchen.WaitingOrders())
                    if (c.WantsFood == held.Dish) return Loc.F("~Take it to {0} (look at them, E)", c.DisplayName);
                return Loc.F("Bin the {0} (nobody's waiting for it)", Dishes.Name(held.Dish).ToLowerInvariant());
            }
            return null;
        }

        public void Interact(PlayerInteractor interactor)
        {
            var held = interactor.Held != null ? interactor.Held.GetComponent<FoodItem>() : null;
            if (held == null) return;
            if (held.Kind == FoodKind.Burnt) BinRpc(held.NetworkObject);
            else if (held.Kind == FoodKind.Plated)
            {
                foreach (var c in Kitchen.WaitingOrders()) if (c.WantsFood == held.Dish) return;
                BinRpc(held.NetworkObject);
            }
        }

        [Rpc(SendTo.Server)]
        private void BinRpc(NetworkObjectReference itemRef, RpcParams rpcParams = default)
        {
            if (!itemRef.TryGet(out NetworkObject obj)) return;
            var food = obj.GetComponent<FoodItem>();
            if (food == null || (food.Kind != FoodKind.Burnt && food.Kind != FoodKind.Plated)) return;
            if (food.Grabbable.HolderId != rpcParams.Receive.SenderClientId) return;
            if (Vector3.Distance(food.transform.position, transform.position) > useRange) return;
            obj.Despawn();
        }

        private void Update()
        {
            if (tickets == null || Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.5f;
            _sb.Clear().Append("<b>ORDERS</b>\n");
            var orders = Kitchen.WaitingOrders();
            if (orders.Count == 0) _sb.Append(Loc.T("<size=24><color=#9a9a9a>no food orders</color></size>"));
            double now = Kitchen.Now;
            int shown = 0;
            foreach (var c in orders)
            {
                if (++shown > 7) { _sb.Append(Loc.F("<size=22>+{0} more</size>", orders.Count - 7)); break; }
                int waited = Mathf.Max(0, (int)(now - c.FoodOrderedAt));
                string colour = waited > 120 ? "#ff6b5e" : waited > 70 ? "#ffcc55" : "#ffffff";
                string first = c.DisplayName.Split(' ')[0];
                _sb.Append($"<size=24><color={colour}>{Dishes.Name(c.WantsFood)} · {first} · {waited / 60}:{waited % 60:00}</color></size>\n");
            }
            string text = _sb.ToString();
            if (tickets.text != text) tickets.text = text;
        }
    }
}
