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
    /// The kitchen fridge/freezer (placeable). All fridges share the kitchen's stock.
    /// - Carrying a delivery box: E puts it away (+ its portions).
    /// - Empty hands: E takes out a raw portion of whatever the oldest uncooked order needs.
    /// - Carrying a raw portion: E puts it back.
    /// </summary>
    public class KitchenFridge : NetworkBehaviour, IInteractable
    {
        public static readonly List<KitchenFridge> All = new();

        [SerializeField] private Text label;
        [SerializeField] private Transform standSpot;
        [SerializeField] private float useRange = 2.6f;

        private readonly StringBuilder _sb = new();
        private float _nextLabel;

        public Vector3 StandPosition => standSpot != null ? standSpot.position : transform.position - transform.forward * 0.7f;

        public override void OnNetworkSpawn() => All.Add(this);
        public override void OnNetworkDespawn() => All.Remove(this);

        public string GetPrompt(PlayerInteractor interactor)
        {
            var kitchen = Kitchen.Instance;
            if (!IsSpawned || kitchen == null) return null;
            var held = interactor.Held != null ? interactor.Held.GetComponent<FoodItem>() : null;
            if (held != null && held.Kind == FoodKind.Box) return Loc.F("Put away the {0}", held.Describe().ToLowerInvariant());
            if (held != null && held.Kind == FoodKind.Raw) return Loc.F("Put the {0} back", Dishes.Name(held.Dish).ToLowerInvariant());
            if (interactor.Held != null) return null;

            var next = Kitchen.NextDishToCook();
            if (next == DishType.None) return Kitchen.WaitingOrders().Count > 0 ? Loc.T("~Fridge: every order's being cooked") : Loc.T("~Fridge: no food orders yet");
            if (kitchen.Stock(next) <= 0) return Loc.F("~Out of {0}! Order a box from the menu board", Dishes.Name(next).ToLowerInvariant());
            return Loc.F("Take out a {0} for the next order ({1} left)", Dishes.Name(next).ToLowerInvariant(), kitchen.Stock(next));
        }

        public void Interact(PlayerInteractor interactor)
        {
            var held = interactor.Held != null ? interactor.Held.GetComponent<FoodItem>() : null;
            if (held != null && (held.Kind == FoodKind.Box || held.Kind == FoodKind.Raw)) PutAwayRpc(held.NetworkObject);
            else if (interactor.Held == null) TakeRpc();
        }

        [Rpc(SendTo.Server)]
        private void PutAwayRpc(NetworkObjectReference itemRef, RpcParams rpcParams = default)
        {
            if (Kitchen.Instance == null || !itemRef.TryGet(out NetworkObject obj)) return;
            var food = obj.GetComponent<FoodItem>();
            if (food == null || (food.Kind != FoodKind.Box && food.Kind != FoodKind.Raw)) return;
            if (food.Grabbable.HolderId != rpcParams.Receive.SenderClientId) return;
            if (Vector3.Distance(food.transform.position, transform.position) > useRange) return;
            Kitchen.Instance.ServerAddStock(food.Dish, food.Kind == FoodKind.Box ? food.Count : 1);
            obj.Despawn();
        }

        [Rpc(SendTo.Server)]
        private void TakeRpc(RpcParams rpcParams = default)
        {
            var kitchen = Kitchen.Instance;
            if (kitchen == null) return;
            var dish = Kitchen.NextDishToCook();
            if (dish == DishType.None || !kitchen.ServerTakeStock(dish)) return;
            Vector3 at = transform.position + Vector3.up * 1.1f - transform.forward * 0.5f;
            kitchen.ServerSpawnFood(FoodKind.Raw, dish, 1, at, Quaternion.identity, rpcParams.Receive.SenderClientId);
        }

        private void Update()
        {
            if (label == null || Time.unscaledTime < _nextLabel) return;
            _nextLabel = Time.unscaledTime + 0.5f;
            var kitchen = Kitchen.Instance;
            _sb.Clear().Append("FRIDGE\n<size=22>");
            if (kitchen != null)
                foreach (var d in Dishes.All)
                {
                    int n = kitchen.Stock(d);
                    _sb.Append(n == 0 ? "<color=#ff6b5e>" : "").Append(Dishes.Name(d)).Append(' ').Append(n).Append(n == 0 ? "</color>" : "").Append('\n');
                }
            _sb.Append("</size>");
            string text = _sb.ToString();
            if (label.text != text) label.text = text;
        }
    }
}
