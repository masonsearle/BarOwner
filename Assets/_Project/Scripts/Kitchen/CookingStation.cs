using System.Collections.Generic;
using BarOwner.Interaction;
using BarOwner.Player;
using BarOwner.Staff;
using BarOwner.UI;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.Kitchen
{
    /// <summary>
    /// A fryer, grill or oven (placeable kitchen kit). Put a raw portion of the right dish in (E), it cooks on its
    /// own, take it out (E) when it's ready: it comes out plated. Leave it too long and it burns.
    /// Cooking runs off the server clock, so every machine shows the same progress without per-frame syncing.
    /// </summary>
    public class CookingStation : NetworkBehaviour, IInteractable
    {
        public static readonly List<CookingStation> All = new();

        [SerializeField] private StationKind kind = StationKind.Fryer;
        [SerializeField, Tooltip("Where a cook stands to use it (in front).")] private Transform standSpot;
        [SerializeField, Tooltip("Shown while something's in it.")] private GameObject foodVisual;
        [SerializeField] private Renderer foodRenderer;
        [SerializeField, Tooltip("Modelled food while it cooks, by DishType (Prop_Cooking_*; empty = the plain block above).")]
        private GameObject[] dishVisuals;
        [SerializeField, Tooltip("Shown when it's burning.")] private GameObject smoke;
        [SerializeField] private Text label;
        [SerializeField] private float useRange = 2.6f;

        private readonly NetworkVariable<DishType> _dish = new();
        private readonly NetworkVariable<double> _startedAt = new();
        private readonly NetworkVariable<DishType> _reserved = new(); // a chef's fetching this from the fridge

        private StaffWorker _cook; // SERVER: the chef looking after it (null = players')
        private MaterialPropertyBlock _props;
        private int _lastStage = -1;

        public StationKind Kind => kind;
        public DishType Dish => _dish.Value;
        public DishType Reserved => _reserved.Value;
        public Vector3 StandPosition => standSpot != null ? standSpot.position : transform.position - transform.forward * 0.6f;
        public StaffWorker Cook => _cook;

        /// <summary>0 = just in, 1 = cooked, <see cref="Dishes.BurnAt"/> = burnt.</summary>
        public float Progress => _dish.Value == DishType.None ? 0f
            : (float)((Kitchen.Now - _startedAt.Value) / Dishes.CookSeconds(_dish.Value));
        public bool IsReady => _dish.Value != DishType.None && Progress >= 1f;
        public bool IsBurnt => _dish.Value != DishType.None && Progress >= Dishes.BurnAt;
        public bool IsFree => _dish.Value == DishType.None && _reserved.Value == DishType.None;

        private void Awake() => _props = new MaterialPropertyBlock();

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            _dish.OnValueChanged += (_, _) => { _lastStage = -1; Refresh(); };
            Refresh();
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            if (IsServer) ServerReleaseReservation();
        }

        // ---------------------------------------------------------------- players

        public string GetPrompt(PlayerInteractor interactor)
        {
            if (!IsSpawned) return null;
            string name = Dishes.StationName(kind);
            var held = interactor.Held != null ? interactor.Held.GetComponent<FoodItem>() : null;

            if (_dish.Value != DishType.None)
            {
                string dish = Dishes.Name(_dish.Value);
                if (held != null || interactor.Held != null) return $"~{name}: {dish} {Status()}";
                if (IsBurnt) return Loc.F("Take out the burnt {0}", dish.ToLowerInvariant());
                if (IsReady) return Loc.F("Take out the {0} (ready!)", dish.ToLowerInvariant());
                return Loc.F("~{0}: {1} cooking ({2}%)", name, dish, Mathf.FloorToInt(Progress * 100f));
            }

            if (held == null) return interactor.Held == null ? Loc.F("~{0}: empty (cooks {1})", name, DishesFor(kind)) : null;
            if (held.Kind != FoodKind.Raw) return Loc.F("~{0}: put raw food in here", name);
            if (Dishes.Station(held.Dish) != kind) return Loc.F("~{0} goes on the {1}", Dishes.Name(held.Dish), Dishes.StationName(Dishes.Station(held.Dish)).ToLowerInvariant());
            if (_reserved.Value != DishType.None) return Loc.F("~The chef's using the {0}", name.ToLowerInvariant());
            return Loc.F("Cook the {0}", Dishes.Name(held.Dish).ToLowerInvariant());
        }

        public void Interact(PlayerInteractor interactor)
        {
            var held = interactor.Held != null ? interactor.Held.GetComponent<FoodItem>() : null;
            if (_dish.Value == DishType.None && held != null && held.Kind == FoodKind.Raw) PutInRpc(held.NetworkObject);
            else if (_dish.Value != DishType.None && interactor.Held == null && IsReady) TakeOutRpc();
        }

        private string Status() => IsBurnt ? Loc.T("BURNT") : IsReady ? Loc.T("ready") : $"{Mathf.FloorToInt(Progress * 100f)}%";

        private static string DishesFor(StationKind k)
        {
            var names = new List<string>();
            foreach (var d in Dishes.All) if (Dishes.Station(d) == k) names.Add(Dishes.Name(d).ToLowerInvariant());
            return string.Join(", ", names);
        }

        [Rpc(SendTo.Server)]
        private void PutInRpc(NetworkObjectReference itemRef, RpcParams rpcParams = default)
        {
            if (_dish.Value != DishType.None || _reserved.Value != DishType.None || !itemRef.TryGet(out NetworkObject obj)) return;
            var food = obj.GetComponent<FoodItem>();
            if (food == null || food.Kind != FoodKind.Raw || Dishes.Station(food.Dish) != kind) return;
            if (food.Grabbable.HolderId != rpcParams.Receive.SenderClientId) return;
            if (Vector3.Distance(food.transform.position, transform.position) > useRange) return;
            var dish = food.Dish;
            obj.Despawn();
            ServerStart(dish, null);
        }

        [Rpc(SendTo.Server)]
        private void TakeOutRpc(RpcParams rpcParams = default)
        {
            if (!IsReady || Kitchen.Instance == null) return;
            bool burnt = IsBurnt;
            var dish = ServerTakeOut();
            Vector3 at = transform.position + Vector3.up * 1.1f - transform.forward * 0.3f;
            Kitchen.Instance.ServerSpawnFood(burnt ? FoodKind.Burnt : FoodKind.Plated, dish, 1, at, Quaternion.identity, rpcParams.Receive.SenderClientId);
        }

        // ---------------------------------------------------------------- server (chef)

        /// <summary>SERVER: a chef's claimed this to cook a dish (they're fetching it from the fridge).</summary>
        public bool ServerReserve(StaffWorker chef, DishType dish)
        {
            if (!IsServer || !IsFree || Dishes.Station(dish) != kind) return false;
            _reserved.Value = dish;
            _cook = chef;
            return true;
        }

        public void ServerReleaseReservation()
        {
            if (!IsServer) return;
            _reserved.Value = DishType.None;
            if (_dish.Value == DishType.None) _cook = null;
        }

        /// <summary>SERVER: something goes in to cook (a chef, or a player's raw portion).</summary>
        public void ServerStart(DishType dish, StaffWorker cook)
        {
            if (!IsServer) return;
            _reserved.Value = DishType.None;
            _cook = cook;
            _startedAt.Value = Kitchen.Now;
            _dish.Value = dish;
        }

        /// <summary>SERVER: take whatever's in it out. Returns the dish (check IsBurnt first).</summary>
        public DishType ServerTakeOut()
        {
            if (!IsServer) return DishType.None;
            var dish = _dish.Value;
            _dish.Value = DishType.None;
            _cook = null;
            return dish;
        }

        // ---------------------------------------------------------------- visuals + alerts (everyone)

        private float _nextTint;

        /// <summary>The cooking food goes from raw to golden as it cooks, then black if it's left (only the food: a tray keeps its steel).</summary>
        private void TintModel(GameObject model)
        {
            if (model == null) return;
            Color c = IsBurnt ? Dishes.Burnt : Color.Lerp(Dishes.RawColour(_dish.Value), Dishes.Colour(_dish.Value), Mathf.Clamp01(Progress));
            foreach (var r in model.GetComponentsInChildren<Renderer>()) Characters.ArtTint.Tint(r, c, "Food");
        }

        private AudioSource _cookLoop;

        private void Update()
        {
            if (!IsSpawned) return;
            // The fryer bubbles, the grill sizzles, the oven hums while something's in (and keeps going if it burns).
            bool cooking = _dish.Value != DishType.None;
            if (cooking && _cookLoop == null)
                _cookLoop = Audio.Sfx.Loop(kind == StationKind.Fryer ? Audio.Sfx.FryerLoop : kind == StationKind.Grill ? Audio.Sfx.SizzleLoop : Audio.Sfx.OvenLoop,
                                           transform, kind == StationKind.Oven ? 0.5f : 0.6f, 12f);
            Audio.Sfx.SetPlaying(_cookLoop, cooking);
            if (_dish.Value != DishType.None && dishVisuals != null && Time.time >= _nextTint)
            {
                _nextTint = Time.time + 0.25f;
                int d = (int)_dish.Value;
                if (d < dishVisuals.Length) TintModel(dishVisuals[d]);
            }
            int stage = _dish.Value == DishType.None ? 0 : IsBurnt ? 4 : Progress >= 1.3f ? 3 : IsReady ? 2 : 1;
            if (stage != _lastStage)
            {
                // Only shout about changes we saw happen (not what was going on when we joined).
                if (_lastStage >= 1)
                {
                    string dish = Dishes.Name(_dish.Value);
                    if (stage == 2) PubAlerts.Raise(Loc.F("{0} ready on the {1}!", dish, Dishes.StationName(kind).ToLowerInvariant()), AlertKind.Info);
                    else if (stage == 3) PubAlerts.Raise(Loc.F("{0} about to burn on the {1}!", dish, Dishes.StationName(kind).ToLowerInvariant()), AlertKind.Warning);
                    else if (stage == 4) PubAlerts.Raise(Loc.F("The {0} has burnt! Bin it at the pass", dish.ToLowerInvariant()), AlertKind.Danger);
                }
                _lastStage = stage;
                Refresh();
            }
            if (label != null)
            {
                string text = _dish.Value == DishType.None
                    ? (_reserved.Value != DishType.None ? Loc.F("{0}\n<size=24>waiting for {1}</size>", Dishes.StationName(kind).ToUpperInvariant(), Dishes.Name(_reserved.Value).ToLowerInvariant()) : Dishes.StationName(kind).ToUpperInvariant())
                    : Loc.F("{0}\n<size=26>{1}</size>", Dishes.Name(_dish.Value).ToUpperInvariant(), (IsBurnt ? Loc.T("<color=#ff5a4a>BURNT!</color>") : IsReady ? (stage == 3 ? Loc.T("<color=#ffb347>READY - TAKE IT OUT!</color>") : Loc.T("<color=#7fe07f>READY</color>")) : $"{Mathf.FloorToInt(Progress * 100f)}%"));
                if (label.text != text) label.text = text;
            }
        }

        private void Refresh()
        {
            bool cooking = _dish.Value != DishType.None;
            // The modelled food for this dish if there is one (chips in the basket, a patty on the grill, a pie in
            // the oven), else the plain block.
            int d = (int)_dish.Value;
            GameObject model = cooking && dishVisuals != null && d < dishVisuals.Length ? dishVisuals[d] : null;
            if (dishVisuals != null)
                for (int i = 0; i < dishVisuals.Length; i++)
                    if (dishVisuals[i] != null && dishVisuals[i].activeSelf != (dishVisuals[i] == model)) dishVisuals[i].SetActive(dishVisuals[i] == model);
            TintModel(model);
            if (foodVisual != null) foodVisual.SetActive(cooking && model == null);
            if (smoke != null) smoke.SetActive(cooking && IsBurnt);
            if (foodRenderer != null && cooking)
            {
                Color c = IsBurnt ? Dishes.Burnt : IsReady ? Dishes.Colour(_dish.Value) : Dishes.RawColour(_dish.Value);
                foodRenderer.GetPropertyBlock(_props);
                _props.SetColor("_BaseColor", c);
                foodRenderer.SetPropertyBlock(_props);
            }
        }
    }
}
