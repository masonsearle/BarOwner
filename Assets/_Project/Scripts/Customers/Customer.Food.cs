using BarOwner.Bar;
using BarOwner.Day;
using BarOwner.Economy;
using BarOwner.Kitchen;
using BarOwner.Player;
using BarOwner.Staff;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Customers
{
    /// <summary>
    /// Food (M15): someone who's got a seat may order a meal with their drink. They wait at the table (the order's on
    /// the kitchen's ticket rail), get a plate brought over, pay for it and eat it before they finish up. Slow food,
    /// burnt food and dear food all count against the night.
    /// </summary>
    public partial class Customer
    {
        [Header("Food")]
        [SerializeField, Tooltip("A plate on the table while they eat.")] private GameObject mealVisual;
        [SerializeField, Tooltip("The modelled dishes on that plate (when the art is in).")] private DishVisual mealDish;
        [SerializeField, Tooltip("Knife (right hand) and fork (left hand) while eating.")] private GameObject heldKnife;
        [SerializeField] private GameObject heldFork;
        [SerializeField, Tooltip("A folded note in the left hand while paying (Prop_CashNote).")] private GameObject heldCashNote;
        [SerializeField, Tooltip("A phone in the left hand while they scroll on their own (Prop_Phone).")] private GameObject heldPhone;
        [SerializeField, Tooltip("A cue upright in the left hand while chalking it (Prop_CueHeld).")] private GameObject heldCueLeft;
        [SerializeField] private Renderer mealFood;
        [SerializeField, Tooltip("Seconds they'll wait for food before giving up (scaled by patience).")] private float foodPatienceSeconds = 160f;
        [SerializeField] private Vector2 eatSeconds = new(40f, 70f);

        private readonly NetworkVariable<DishType> _food = new();          // what they're waiting for
        private readonly NetworkVariable<double> _foodSince = new();       // server time they ordered it
        private readonly NetworkVariable<DishType> _eating = new();        // on the plate in front of them
        private readonly NetworkVariable<Vector3> _mealSpot = new();

        private float _eatUntil;
        private bool _hadFood, _foodNagged;

        public DishType WantsFood => _food.Value;
        public double FoodOrderedAt => _foodSince.Value;
        public bool IsEating => _eating.Value != DishType.None;
        private float FoodPatience => foodPatienceSeconds * Mathf.Lerp(0.7f, 1.3f, Traits.Patience * 0.5f);
        /// <summary>0..1 of their food patience left (1 = just ordered).</summary>
        public float FoodPatienceLeft => _food.Value == DishType.None ? 1f
            : Mathf.Clamp01(1f - (float)(Kitchen.Kitchen.Now - _foodSince.Value) / FoodPatience);

        /// <summary>Waiting for food or eating it: they're not going anywhere yet.</summary>
        private bool FoodKeepsThemHere => _food.Value != DishType.None || _eating.Value != DishType.None;

        // ---------------------------------------------------------------- ordering (server)

        /// <summary>SERVER: just got a seat with a drink. Hungry? Order something the kitchen can make.</summary>
        private void ServerMaybeOrderFood()
        {
            var kitchen = Kitchen.Kitchen.Instance;
            var clock = DayClock.Instance;
            if (!_seated || _hadFood || _food.Value != DishType.None || kitchen == null || clock == null || !clock.IsServing) return;
            if (clock.Phase == PubPhase.LastOrders) return; // kitchen's closed by then

            float hunger = _type.Value switch
            {
                CustomerType.Pensioner => 0.4f, CustomerType.OfficeWorker => 0.35f, CustomerType.Local => 0.3f,
                CustomerType.SportsFan => 0.3f, CustomerType.Lad => 0.25f, _ => 0.2f,
            };
            float hour = clock.Hour;
            hunger *= hour >= 12f && hour < 14.5f ? 1.7f : hour >= 17f && hour < 20.5f ? 1.4f : hour >= 21.5f ? 0.4f : 0.8f;
            if (_drinksHad > 0) hunger *= 0.6f; // most eat with their first drink
            if (Random.value >= hunger) return;

            // Pick something on the menu we can actually cook (and they think is worth the money).
            DishType pick = DishType.None;
            int seen = 0;
            foreach (var d in Dishes.All)
            {
                if (!kitchen.CanOrder(d) || kitchen.PriceRatio(d) > EffectiveTolerance()) continue;
                if (Random.Range(0, ++seen) == 0) pick = d; // reservoir pick: each equally likely
            }
            if (pick == DishType.None) return;

            _hadFood = true;
            _foodNagged = false;
            _foodSince.Value = Kitchen.Kitchen.Now;
            _food.Value = pick;
            SayLater(Random.value < 0.5f ? Loc.F("...and the {0}, please. We're at that table.", Dishes.Name(pick).ToLowerInvariant()) : Loc.F("Can I get the {0} as well?", Dishes.Name(pick).ToLowerInvariant()), 2.2f);
        }

        /// <summary>SERVER (each Drinking tick): nag about slow food, give up, finish eating.</summary>
        private void ServerFoodTick()
        {
            if (_food.Value != DishType.None)
            {
                float left = FoodPatienceLeft;
                if (!_foodNagged && left < 0.4f)
                {
                    _foodNagged = true;
                    ServerAdjustMood(-0.05f, null, Loc.F("How long's that {0}?", Dishes.Name(_food.Value).ToLowerInvariant()));
                }
                if (left <= 0f)
                {
                    ServerAdjustMood(-0.2f, Loc.T("food never came"), Loc.T("Forget the food. I'm starving and it's not coming."));
                    PubLedger.Instance?.ServerRecordFoodGaveUp();
                    _food.Value = DishType.None;
                }
            }
            if (_eating.Value != DishType.None && Time.time >= _eatUntil)
            {
                _eating.Value = DishType.None;
                if (_drinkUntil < Time.time + 5f) _drinkUntil = Time.time + Random.Range(5f, 15f); // finish the pint after
            }
        }

        /// <summary>SERVER: stop waiting for or eating food (they're leaving).</summary>
        private void ServerCancelFood()
        {
            _food.Value = DishType.None;
            _eating.Value = DishType.None;
        }

        // ---------------------------------------------------------------- serving (players + staff)

        private bool PromptFood(PlayerInteractor interactor, out string prompt)
        {
            prompt = null;
            var food = interactor.Held != null ? interactor.Held.GetComponent<FoodItem>() : null;
            if (food == null || _food.Value == DishType.None) return false;
            if (food.Kind == FoodKind.Plated || food.Kind == FoodKind.Burnt) prompt = Loc.F("Serve the {0}", food.Describe().ToLowerInvariant());
            return prompt != null;
        }

        private bool InteractFood(PlayerInteractor interactor)
        {
            var food = interactor.Held != null ? interactor.Held.GetComponent<FoodItem>() : null;
            if (food == null || _food.Value == DishType.None) return false;
            ServeFoodRpc(food.NetworkObject);
            return true;
        }

        [Rpc(SendTo.Server)]
        private void ServeFoodRpc(NetworkObjectReference itemRef, RpcParams rpcParams = default)
        {
            if (_food.Value == DishType.None || !itemRef.TryGet(out NetworkObject obj)) return;
            var food = obj.GetComponent<FoodItem>();
            if (food == null || food.Grabbable.HolderId != rpcParams.Receive.SenderClientId) return;
            if (Vector3.Distance(food.transform.position, transform.position) > serveRange) return;

            string refusal = food.Kind == FoodKind.Burnt ? Loc.T("It's BURNT! I'm not eating that.")
                : food.Kind != FoodKind.Plated ? Loc.T("It's not even cooked!")
                : food.Dish != _food.Value ? Loc.F("I ordered the {0}!", Dishes.Name(_food.Value).ToLowerInvariant())
                : null;
            if (refusal != null)
            {
                ServerAdjustMood(food.Kind == FoodKind.Burnt ? -0.1f : -0.03f, food.Kind == FoodKind.Burnt ? Loc.T("they tried to serve me burnt food") : null);
                ReactRpc(refusal);
                return;
            }
            obj.Despawn();
            ServerCompleteFood(null, rpcParams.Receive.SenderClientId);
        }

        /// <summary>SERVER: a chef or waiter brings the food over.</summary>
        public bool ServerServeFoodByStaff(DishType dish, StaffWorker staff)
        {
            if (!IsServer || _food.Value == DishType.None || dish != _food.Value) return false;
            ServerCompleteFood(staff);
            return true;
        }

        private void ServerCompleteFood(StaffWorker staff, ulong servedBy = ulong.MaxValue)
        {
            var dish = _food.Value;
            var kitchen = Kitchen.Kitchen.Instance;
            int price = kitchen != null ? kitchen.Price(dish) : Dishes.StandardPrice(dish);
            float waited = (float)(Kitchen.Kitchen.Now - _foodSince.Value);
            bool cheap = kitchen == null || kitchen.PriceRatio(dish) <= EffectiveTolerance() * 0.85f;
            int tip = 0;
            if (cheap && waited < FoodPatience * 0.5f && Random.value < (0.2f + 0.4f * _mood.Value) * Traits.Tips)
                tip = Mathf.Max(20, Mathf.RoundToInt(price * 0.1f / 10f) * 10);
            int skimmed = staff != null ? staff.ServerMaybeSkim(price + tip) : 0;
            ServerPay(price + tip - skimmed, staff, servedBy);
            PubLedger.Instance?.ServerRecordFoodSale(price, tip);
            if (skimmed > 0) PubLedger.Instance?.ServerRecordSkimmed(skimmed);

            if (waited < FoodPatience * 0.35f) ServerAdjustMood(0.1f, Loc.T("the food came quick"));
            else if (waited > FoodPatience * 0.75f) ServerAdjustMood(-0.04f, Loc.T("waited ages for food"));
            else ServerAdjustMood(0.05f, Loc.T("decent pub grub"));
            if (!cheap) ServerAdjustMood(-0.04f, Loc.T("pricey food"));

            _food.Value = DishType.None;
            _mealSpot.Value = _glassDropPoint + Vector3.down * 0.07f;
            _eating.Value = dish;
            _eatUntil = Time.time + Random.Range(eatSeconds.x, eatSeconds.y);
            if (_drinkUntil < _eatUntil) _drinkUntil = _eatUntil + Random.Range(5f, 15f);
            ReactRpc($"{(tip > 0 ? "Smells lovely! Keep the change." : "Lovely, ta.")}  (+{Money.Format(price + tip)})");
        }

        // ---------------------------------------------------------------- visuals (everyone)

        private void ClientFoodVisuals()
        {
            if (mealVisual == null) return;
            bool show = _eating.Value != DishType.None;
            if (mealVisual.activeSelf != show)
            {
                mealVisual.SetActive(show);
                if (show && mealDish != null) mealDish.Show(_eating.Value, Dishes.Colour(_eating.Value));
                else if (show && mealFood != null)
                {
                    mealFood.GetPropertyBlock(_props);
                    _props.SetColor("_BaseColor", Dishes.Colour(_eating.Value));
                    mealFood.SetPropertyBlock(_props);
                }
            }
            if (show) mealVisual.transform.SetPositionAndRotation(_mealSpot.Value, Quaternion.identity);
        }
    }
}
