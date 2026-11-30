using System.Collections.Generic;
using BarOwner.Customers;
using BarOwner.Kitchen;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Staff
{
    /// <summary>
    /// Kitchen work (M15). Chefs: take the next order's portion out of the fridge, put it on the right station,
    /// keep an eye on everything they've got cooking (several at once), take it out when it's ready and either
    /// leave it on the pass for the waiter or run it out themselves. Waiters: run plates from wherever they're
    /// sitting to whoever ordered them.
    /// </summary>
    public partial class StaffWorker
    {
        [Header("Kitchen")]
        [SerializeField, Tooltip("A plate (or raw portion) in the hand.")] private GameObject carriedPlate;
        [SerializeField] private Renderer carriedPlateFood;
        [SerializeField, Tooltip("The modelled dishes on that plate (when the art is in).")] private DishVisual carriedDish;

        private readonly NetworkVariable<DishType> _carryFood = new();
        private readonly NetworkVariable<FoodKind> _carryFoodKind = new();

        /// <summary>Food in their hands (the kitchen counts it as on its way).</summary>
        public DishType CarryingFood => _carryFood.Value;

        private CookingStation _station;
        private KitchenFridge _fridge;
        private KitchenPass _pass;
        private FoodItem _plateTarget;
        private Customer _foodCustomer;
        private DishType _foodDish;

        private static readonly HashSet<Customer> FoodClaims = new();
        private static readonly HashSet<FoodItem> PlateClaims = new();

        private bool IsChef => _data.JobRole == StaffRole.Chef;

        // ---------------------------------------------------------------- chefs

        private void ThinkChef()
        {
            var kitchen = Kitchen.Kitchen.Instance;
            if (kitchen == null || !Kitchen.Kitchen.HasKitchen)
            {
                SetStatus(Loc.T("No kitchen to cook in! (fridge + a fryer/grill/oven)"));
                GoIdle();
                return;
            }

            // 1) Anything ready (theirs, or left by someone else)? Take it out before it burns.
            CookingStation ready = null;
            float best = float.MaxValue;
            foreach (var s in CookingStation.All)
            {
                if (s == null || !s.IsSpawned || !s.IsReady || (s.Cook != null && s.Cook != this)) continue;
                float d = HorizontalDistance(s.StandPosition);
                if (d < best) { best = d; ready = s; }
            }
            if (ready != null)
            {
                _station = ready;
                _task = Task.ChefTakeOut;
                SetStatus(ready.IsBurnt ? Loc.T("Oh no. Oh no no no.") : $"{Dishes.Name(ready.Dish)} up!");
                MoveTo(ready.StandPosition);
                return;
            }

            // 2) Start the next order on a free station.
            var dish = Kitchen.Kitchen.NextDishToCook();
            if (dish != DishType.None)
            {
                if (kitchen.Stock(dish) <= 0) SetStatus(Loc.F("We're out of {0}! Order some in", Dishes.Name(dish).ToLowerInvariant()));
                else
                {
                    var station = NearestFreeStation(Dishes.Station(dish));
                    var fridge = NearestFridge();
                    if (station != null && fridge != null && station.ServerReserve(this, dish))
                    {
                        _station = station;
                        _fridge = fridge;
                        _foodDish = dish;
                        _task = Task.ChefFetch;
                        SetStatus(Loc.F("One {0} coming up", Dishes.Name(dish).ToLowerInvariant()));
                        MoveTo(fridge.StandPosition);
                        return;
                    }
                }
            }

            // 3) Keep an eye on whatever's cooking (or hang about by the kit).
            CookingStation watch = null;
            float bestProgress = -1f;
            foreach (var s in CookingStation.All)
                if (s != null && s.IsSpawned && s.Cook == this && s.Dish != DishType.None && s.Progress > bestProgress) { bestProgress = s.Progress; watch = s; }
            if (watch != null)
            {
                SetStatus($"{Dishes.Name(watch.Dish)} {Mathf.FloorToInt(watch.Progress * 100f)}%");
                MoveTo(watch.StandPosition);
            }
            else
            {
                if (dish == DishType.None) SetStatus("");
                var any = CookingStation.All.Count > 0 ? CookingStation.All[0] : null;
                if (any != null) MoveTo(any.StandPosition);
            }
            _task = Task.None;
        }

        /// <summary>The cooking clip for a station (fryer: shaking the basket; grill: flipping; oven: the door and tray).</summary>
        private static WorkAnim CookAnim(CookingStation station) => station == null ? WorkAnim.Cook : station.Kind switch
        {
            StationKind.Fryer => WorkAnim.CookFryer,
            StationKind.Grill => WorkAnim.CookGrill,
            _ => WorkAnim.CookOven,
        };

        /// <summary>A chef stood at a station with their food on it: tending it (not just standing there).</summary>
        private WorkAnim ChefWatchAnim()
        {
            var s = TendingStation();
            return s != null ? CookAnim(s) : WorkAnim.None;
        }

        /// <summary>The station this chef is stood at with their food on it, if any.</summary>
        private CookingStation TendingStation()
        {
            foreach (var s in CookingStation.All)
                if (s != null && s.IsSpawned && s.Cook == this && s.Dish != DishType.None && HorizontalDistance(s.StandPosition) < 1.0f)
                    return s;
            return null;
        }

        /// <summary>SERVER, every frame: a chef working a station faces it square on (the clips are made facing the counter).</summary>
        private void FaceStationWhileCooking()
        {
            if (_role.Value != StaffRole.Chef) return;
            var s = _task is Task.ChefToStation or Task.ChefTakeOut ? _station : _task == Task.None ? TendingStation() : null;
            if (s == null || HorizontalDistance(s.StandPosition) > 1.0f) return;
            Vector3 dir = s.transform.position - s.StandPosition;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.001f) dir = s.transform.position - transform.position;
            // Stood at it: stop the agent steering (it would turn them back along their path) and square up.
            if (_agent != null && _agent.enabled && _agent.isOnNavMesh && _agent.hasPath && _agent.remainingDistance < 0.5f) _agent.ResetPath();
            FaceTowards(dir);
        }

        private CookingStation NearestFreeStation(StationKind kind)
        {
            CookingStation found = null;
            float best = float.MaxValue;
            foreach (var s in CookingStation.All)
            {
                if (s == null || !s.IsSpawned || s.Kind != kind || !s.IsFree) continue;
                float d = HorizontalDistance(s.StandPosition);
                if (d < best) { best = d; found = s; }
            }
            return found;
        }

        private KitchenFridge NearestFridge()
        {
            KitchenFridge found = null;
            float best = float.MaxValue;
            foreach (var f in KitchenFridge.All)
            {
                if (f == null || !f.IsSpawned) continue;
                float d = HorizontalDistance(f.StandPosition);
                if (d < best) { best = d; found = f; }
            }
            return found;
        }

        private KitchenPass NearestPass()
        {
            KitchenPass found = null;
            float best = float.MaxValue;
            foreach (var p in KitchenPass.All)
            {
                if (p == null || !p.IsSpawned) continue;
                float d = HorizontalDistance(p.StandPosition);
                if (d < best) { best = d; found = p; }
            }
            return found;
        }

        /// <summary>
        /// Plated up: onto the pass or the food window for the waiters (or the bar staff) to run; the chef stays in
        /// the kitchen. Only with no pass or window at all do they run it out themselves.
        /// </summary>
        private void HeadOffWithPlate()
        {
            _pass = NearestPass();
            if (_pass != null)
            {
                _task = Task.ToPass;
                SetStatus("Service!");
                MoveTo(_pass.StandPositionFor(transform.position));
                return;
            }
            if (TryClaimFoodCustomer(_foodDish))
            {
                _task = Task.DeliverFood;
                SetStatus($"{Dishes.Name(_foodDish)} for {_foodCustomer.DisplayName.Split(' ')[0]}!");
                MoveTo(_foodCustomer.transform.position);
                return;
            }
            if (_pass != null)
            {
                _task = Task.ToPass;
                MoveTo(_pass.StandPositionFor(transform.position));
                return;
            }
            PutPlateDown();
        }

        private bool TryClaimFoodCustomer(DishType dish)
        {
            foreach (var c in Kitchen.Kitchen.WaitingOrders())
            {
                if (c.WantsFood != dish || FoodClaims.Contains(c)) continue;
                FoodClaims.Add(c);
                _foodCustomer = c;
                return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- waiters

        /// <summary>Waiters: is there a plate waiting for someone? Go and get it.</summary>
        private bool TryRunFood()
        {
            FoodItem best = null;
            float bestDistance = float.MaxValue;
            foreach (var f in FoodItem.All)
            {
                if (f == null || !f.IsSpawned || f.Kind != FoodKind.Plated || f.Grabbable.IsHeld || PlateClaims.Contains(f)) continue;
                bool wanted = false;
                foreach (var c in Kitchen.Kitchen.WaitingOrders())
                    if (c.WantsFood == f.Dish && !FoodClaims.Contains(c)) { wanted = true; break; }
                if (!wanted) continue;
                float d = HorizontalDistance(f.transform.position);
                if (d < bestDistance) { bestDistance = d; best = f; }
            }
            if (best == null || !TryClaimFoodCustomer(best.Dish)) return false;
            PlateClaims.Add(best);
            _plateTarget = best;
            _foodDish = best.Dish;
            _task = Task.FetchPlate;
            SetStatus(Loc.T("Running food"));
            MoveTo(best.transform.position);
            return true;
        }

        // ---------------------------------------------------------------- task updates (server)

        private void UpdateKitchenTask()
        {
            var kitchen = Kitchen.Kitchen.Instance;
            if (kitchen == null) { DropTask(); return; }
            switch (_task)
            {
                case Task.ChefFetch:
                    if (_station == null || !_station.IsSpawned || _fridge == null || !_fridge.IsSpawned) { DropTask(); return; }
                    if (HorizontalDistance(_fridge.StandPosition) < 0.9f || Arrived(0.4f))
                    {
                        FaceTowards(_fridge.transform.position - transform.position);
                        if (!kitchen.ServerTakeStock(_foodDish))
                        {
                            SetStatus(Loc.F("We're out of {0}!", Dishes.Name(_foodDish).ToLowerInvariant()));
                            DropTask();
                            return;
                        }
                        CarryFood(_foodDish, FoodKind.Raw);
                        _task = Task.ChefToStation;
                        MoveTo(_station.StandPosition);
                    }
                    break;

                case Task.ChefToStation:
                    if (_station == null || !_station.IsSpawned || _station.Dish != DishType.None) { DropTask(); return; }
                    if (HorizontalDistance(_station.StandPosition) < 0.9f || Arrived(0.4f))
                    {
                        FaceTowards(_station.transform.position - transform.position);
                        _station.ServerStart(_foodDish, this);
                        ClearFood();
                        SetStatus($"{Dishes.Name(_foodDish)} on");
                        _station = null;
                        _task = Task.None;
                        _nextThinkAt = Time.time + 0.3f;
                    }
                    break;

                case Task.ChefTakeOut:
                    if (_station == null || !_station.IsSpawned || !_station.IsReady) { _station = null; _task = Task.None; return; }
                    if (HorizontalDistance(_station.StandPosition) < 0.9f || Arrived(0.4f))
                    {
                        FaceTowards(_station.transform.position - transform.position);
                        bool burnt = _station.IsBurnt;
                        var dish = _station.ServerTakeOut();
                        _station = null;
                        if (burnt) { SetStatus(Loc.T("Burnt it! In the bin, start again")); _task = Task.None; _nextThinkAt = Time.time + 1f; return; }
                        _foodDish = dish;
                        CarryFood(dish, FoodKind.Plated);
                        HeadOffWithPlate();
                    }
                    break;

                case Task.ToPass:
                    if (_pass == null || !_pass.IsSpawned) { PutPlateDown(); return; }
                    if (HorizontalDistance(_pass.StandPositionFor(transform.position)) < 0.9f || Arrived(0.4f))
                    {
                        kitchen.ServerSpawnFood(FoodKind.Plated, _foodDish, 1, _pass.NextPlatePosition(), Quaternion.identity);
                        OneShotRpc(2); // plate down, ding the bell (Plate_Up)
                        _pass.ServerRingBell();
                        ClearFood();
                        _pass = null;
                        _task = Task.None;
                        _nextThinkAt = Time.time + 0.3f;
                    }
                    break;

                case Task.FetchPlate:
                    if (_plateTarget == null || !_plateTarget.IsSpawned || _plateTarget.Grabbable.IsHeld) { DropTask(); return; }
                    if (HorizontalDistance(_plateTarget.transform.position) < 1.1f)
                    {
                        PlateClaims.Remove(_plateTarget);
                        _foodDish = _plateTarget.Dish;
                        _plateTarget.NetworkObject.Despawn();
                        _plateTarget = null;
                        CarryFood(_foodDish, FoodKind.Plated);
                        _task = Task.DeliverFood;
                        if (_foodCustomer != null) MoveTo(_foodCustomer.transform.position);
                    }
                    else if (Arrived(0.3f)) MoveTo(_plateTarget.transform.position);
                    break;

                case Task.DeliverFood:
                    if (_foodCustomer == null || !_foodCustomer.IsSpawned || _foodCustomer.WantsFood != _foodDish)
                    {
                        // They gave up or left: anyone else want it? Otherwise back to the pass.
                        if (_foodCustomer != null) FoodClaims.Remove(_foodCustomer);
                        _foodCustomer = null;
                        if (!TryClaimFoodCustomer(_foodDish))
                        {
                            _pass = NearestPass();
                            if (_pass != null) { _task = Task.ToPass; MoveTo(_pass.StandPositionFor(transform.position)); }
                            else PutPlateDown();
                        }
                        return;
                    }
                    if (HorizontalDistance(_foodCustomer.transform.position) < 1.4f)
                    {
                        FaceTowards(_foodCustomer.transform.position - transform.position);
                        if (_foodCustomer.ServerServeFoodByStaff(_foodDish, this)) ClearFood();
                        FoodClaims.Remove(_foodCustomer);
                        _foodCustomer = null;
                        SetStatus("");
                        _task = Task.None;
                        _nextThinkAt = Time.time + 0.3f;
                    }
                    else if (Time.time >= _nextRepath)
                    {
                        _nextRepath = Time.time + 0.5f;
                        MoveTo(_foodCustomer.transform.position);
                    }
                    break;
            }
        }

        // ---------------------------------------------------------------- hands

        private void CarryFood(DishType dish, FoodKind kind)
        {
            _carryFoodKind.Value = kind;
            _carryFood.Value = dish;
        }

        private void ClearFood() => _carryFood.Value = DishType.None;

        /// <summary>Nowhere to take it: put the plate down where they're stood (someone can pick it up).</summary>
        private void PutPlateDown()
        {
            if (_carryFood.Value != DishType.None && _carryFoodKind.Value == FoodKind.Plated)
                Kitchen.Kitchen.Instance?.ServerSpawnFood(FoodKind.Plated, _carryFood.Value, 1, transform.position + transform.forward * 0.4f + Vector3.up * 0.9f, Quaternion.identity);
            ClearFood();
            _task = Task.None;
        }

        /// <summary>SERVER: whatever kitchen job they were on is off (going home, dropped task).</summary>
        private void DropKitchen(bool canSpawn)
        {
            if (_task == Task.ChefFetch && _station != null && _station.IsSpawned) _station.ServerReleaseReservation();
            if (_carryFood.Value != DishType.None)
            {
                if (_carryFoodKind.Value == FoodKind.Raw) Kitchen.Kitchen.Instance?.ServerAddStock(_carryFood.Value, 1); // back in the fridge
                else if (canSpawn) PutPlateDown();
                ClearFood();
            }
            if (_foodCustomer != null) FoodClaims.Remove(_foodCustomer);
            if (_plateTarget != null) PlateClaims.Remove(_plateTarget);
            _foodCustomer = null;
            _plateTarget = null;
            _station = null;
            _fridge = null;
            _pass = null;
        }

        private void RefreshFoodVisual()
        {
            if (carriedPlate == null) return;
            bool show = _carryFood.Value != DishType.None;
            carriedPlate.SetActive(show);
            if (!show) return;
            bool raw = _carryFoodKind.Value == FoodKind.Raw;
            if (carriedDish != null) { carriedDish.Show(_carryFood.Value, raw ? Dishes.RawColour(_carryFood.Value) : Dishes.Colour(_carryFood.Value), cooked: !raw); return; }
            if (carriedPlateFood == null) return;
            carriedPlateFood.GetPropertyBlock(_props);
            _props.SetColor("_BaseColor", _carryFoodKind.Value == FoodKind.Raw ? Dishes.RawColour(_carryFood.Value) : Dishes.Colour(_carryFood.Value));
            carriedPlateFood.SetPropertyBlock(_props);
        }
    }
}
