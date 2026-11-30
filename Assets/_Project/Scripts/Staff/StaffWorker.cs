using System.Collections.Generic;
using BarOwner.Audio;
using BarOwner.Bar;
using BarOwner.Building;
using BarOwner.Customers;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.Staff
{
    /// <summary>
    /// A member of staff on shift. Works the bar the way a player would, so you can watch them do it:
    ///  serve: grab a clean glass from the rack → walk to the right tap → pull it (handle + stream
    ///         show for everyone, the glass in their hand fills, the keg drains) → carry it over
    ///         → hand it across the bar.
    ///  clear: walk out to an empty glass on the customer side, pick it up, take it back to the rack.
    ///  idle:  wait behind the bar; after a while, chat to a colleague or a customer, or go out for a smoke
    ///         (StaffWorker.Downtime).
    /// Staff can't change kegs: a dry tap stops them and they shout for a player.
    /// SERVER runs the brain; clients see movement, name tag, status and the glass in hand.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public partial class StaffWorker : NetworkBehaviour, BarOwner.Interaction.ITalkable
    {
        private enum Task { None, FetchGlass, WalkToTap, Pouring, CarryToCustomer, WalkToEmpty, ReturnEmpty, Escorting, Washing, WalkToClean, CarryToRack, GoingHome, Cleaning, TakeOrder,
            ChefFetch, ChefToStation, ChefTakeOut, ToPass, FetchPlate, DeliverFood, Downtime,
            KegFetch, KegToSocket, KegToCage, CalmDown, RingUp, WalkToFridge, WalkToOptics }

        private Bar.BarFridge _barFridge;
        private Bar.SpiritsBar _spiritsBar;
        private const float MakeDrinkSeconds = 2.3f;
        private float _bottleTakenAt;

        [SerializeField, Tooltip("The rigged character (both sexes); dressed in the role's uniform.")] private Characters.NpcModel model;
        [SerializeField, Tooltip("Where Pour_Loop wants them: this far behind the tap, facing it.")] private float pourStandBack = 0.45f;
        [SerializeField] private Text nameTag;
        [SerializeField] private Text statusText;
        [SerializeField] private GameObject carriedGlass;
        [SerializeField] private Transform carriedLiquid;
        [SerializeField] private Renderer carriedLiquidRenderer;
        [SerializeField, Tooltip("Tray shown when carrying several glasses.")] private GameObject carriedTray;
        [SerializeField] private GameObject[] trayGlasses;
        [SerializeField] private float handOverReach = 2.4f;
        [SerializeField, Tooltip("Mop in the hand while cleaning (Prop_Mop, grip at the origin).")] private GameObject heldMop;
        [SerializeField, Tooltip("Art pass 3 hand props (grip at the origin): a fag on a smoke break, the spatula at the grill, the fryer basket, a note when taking money.")]
        private GameObject heldCigarette, heldSpatula, heldFryBasket, heldCashNote;
        [SerializeField, Tooltip("Prop_Bottle in the right hand while they pour one from the bar fridge (Pour_Bottle).")] private GameObject heldBottle;
        [SerializeField, Tooltip("Prop_HighballGlass in the right hand while making or carrying a mixed drink (Make_Drink).")] private GameObject heldHighball;
        [SerializeField, Tooltip("A pint glass in the left hand while polishing (art pass 4).")] private GameObject heldPolishGlass;
        [SerializeField, Tooltip("Seconds a finished pint waits for someone to want it before going down the sink.")]
        private float pintShelfLife = 12f;

        private readonly NetworkVariable<FixedString32Bytes> _name = new();
        private readonly NetworkVariable<FixedString64Bytes> _status = new();
        private readonly NetworkVariable<bool> _carrying = new();
        private readonly NetworkVariable<float> _glassFill = new();
        private readonly NetworkVariable<DrinkType> _glassDrink = new();
        private readonly NetworkVariable<byte> _carryCount = new(); // glasses on the tray (2+)
        private readonly NetworkVariable<bool> _pouring = new();
        private readonly NetworkVariable<StaffRole> _role = new();
        private readonly NetworkVariable<byte> _work = new(); // what the hands are doing, for the clips (WorkAnim)
        private float _shoveUntil;

        private enum WorkAnim : byte { None, Wash, Mop, Cook, Door, Talk, Smoke, Till, CookFryer, CookGrill, CookOven, CalmDown, WipeBar, PolishGlass }
        private float _pourBlend; // SERVER: 0 = where the agent stopped, 1 = in pouring position at the tap
        private Vector3 _pourSpot;

        // Server-only.
        private NavMeshAgent _agent;
        private StaffManager _manager;
        private StaffData _data;
        private int _slot;
        private Task _task;
        private Customer _customer;
        private DrinkType _order;
        private BeerTap _tap;
        private PintGlass _empty;
        private float _nextThinkAt;
        private float _pintReadyAt;
        private float _nextRepath;
        private bool _hasStockBottle; // a bottle out of the fridge (back in stock if the order falls through)
        private bool _hasStockGlass;  // a clean glass from the rack (it goes back to stock if the order falls through)
        private int _dirtyCount;      // empties collected from the pub, on their way to the sink
        private int _cleanCount;      // washed glasses from the drainer, on their way to the rack
        private float _washDoneAt;
        private SinkFixture _sinkFixture;
        private MaterialPropertyBlock _props;

        public StaffData Data => _data;

        /// <summary>Is this member of staff here working right now? (By name: that's what clients have.)</summary>
        public static bool IsOnShift(FixedString32Bytes name)
        {
            foreach (var w in All) if (w != null && w.IsSpawned && w._name.Value.Equals(name)) return true;
            return false;
        }
        public bool GlassIsFull => _glassFill.Value >= 0.99f;
        public float GlassFill => _glassFill.Value;
        /// <summary>Fed-up staff drag their feet (0.85x at rock bottom, 1.05x when they love it).</summary>
        private float MoraleFactor => Mathf.Lerp(0.85f, 1.05f, _data.Morale / 100f) * StaffLevels.SpeedFactor(_data.Level);

        /// <summary>How many glasses they can carry at once (experience + trays).</summary>
        private int GlassCapacity => StaffLevels.GlassCapacity(_data.Level, Building.ExpansionManager.IsUnlocked(Building.ExpansionId.Trays));
        private bool IsPorter => _data.JobRole == StaffRole.Porter;
        private bool IsWaiter => _data.JobRole == StaffRole.Waiter;
        public StaffRole Role => _data.JobRole;
        public int Slot => _slot;
        /// <summary>Bar staff: which bar they're working (BarGroups index), -1 = any. Set by the StaffManager.</summary>
        public int WorkBar => _bar.Value;
        private readonly NetworkVariable<sbyte> _bar = new(-1);

        public void ServerSetBar(int group)
        {
            if (IsServer && _bar.Value != group) _bar.Value = (sbyte)group;
        }

        /// <summary>Is this customer at our bar (or do we work any bar)?</summary>
        private bool AtMyBar(Customer c)
        {
            if (_bar.Value < 0) return true;
            int g = BarGroups.GroupAt(c.transform.position);
            return g < 0 || g == _bar.Value;
        }
        public float PourRateMultiplier => Mathf.Lerp(0.75f, 1.4f, (_data.Speed - 1) / 4f) * MoraleFactor;
        public float CharmTipBonus => 0.08f * (_data.Charm - 3) - (_data.Morale < 35 ? 0.08f : 0f);

        private void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            _agent.enabled = false;
            _props = new MaterialPropertyBlock();
            // The tray stays level, held out in front at hand height.
            if (model != null && model.HasModel && carriedTray != null) model.FollowHand(carriedTray.transform, new Vector3(-0.13f, 0.01f, 0f)); // Stand_Tray/Walk_Tray: palms under the middle, hands ±0.13
        }

        /// <summary>Staff working right now (every machine: the HUD counts them).</summary>
        public static readonly List<StaffWorker> All = new();

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            _name.OnValueChanged += (_, v) => { if (nameTag != null) nameTag.text = v.ToString(); ApplyLook(); };
            _role.OnValueChanged += (_, _) => ApplyLook();
            ApplyLook();
            _status.OnValueChanged += (_, v) => { if (statusText != null) statusText.text = v.ToString(); };
            _carrying.OnValueChanged += (_, _) => RefreshGlass();
            _carryFood.OnValueChanged += (_, _) => RefreshFoodVisual();
            _carryFoodKind.OnValueChanged += (_, _) => RefreshFoodVisual();
            RefreshFoodVisual();
            _glassFill.OnValueChanged += (_, _) => RefreshGlass();
            _glassDrink.OnValueChanged += (_, _) => RefreshGlass();
            _carryCount.OnValueChanged += (previous, current) =>
            {
                // Another empty collected: it clinks against the ones they've got.
                if (current > previous && current >= 2) Sfx.At(Sfx.GlassPickup, transform.position + Vector3.up * 1.1f, 0.5f, 0.1f, 14f);
                RefreshGlass();
            };
            if (nameTag != null) nameTag.text = _name.Value.ToString();
            if (statusText != null) statusText.text = _status.Value.ToString();
            RefreshGlass();

            if (IsServer)
            {
                _agent.enabled = true;
                _agent.Warp(transform.position);
            }
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            if (IsServer) { ReturnGlassToStock(); StopWashing(); DropKitchen(canSpawn: false); BankCash(); }
            if (IsServer && _manager != null)
            {
                DropTask();
                _manager.ServerOnWorkerGone(this);
            }
        }

        public void ServerInit(StaffManager manager, StaffData data, int slot)
        {
            _manager = manager;
            _data = data;
            _slot = slot;
            _name.Value = data.Name;
            _role.Value = data.JobRole;
            _agent.speed = (1.3f + 0.25f * data.Speed) * MoraleFactor;
            SetStatus(data.JobRole == StaffRole.Bouncer ? Loc.T("Bouncer on the door") : Loc.T("Arriving for shift"));
            if (data.JobRole == StaffRole.Bouncer) MoveTo(manager.SecurityPosition);
            else GoIdle();
        }

        // ---------------------------------------------------------------- talking (F)

        public string GetTalkPrompt(BarOwner.Player.PlayerInteractor interactor) =>
            IsSpawned ? Loc.F("Ask {0} how they're doing", _name.Value) : null;

        public void Talk(BarOwner.Player.PlayerInteractor interactor) => AskMoodRpc();

        [Rpc(SendTo.Server)]
        private void AskMoodRpc()
        {
            if (_manager != null) SetStatus(_manager.ServerMoodLine(_data.Id));
        }

        public void ServerGoHome(string line)
        {
            DropTask();
            EmptyHands();
            SetStatus(line);
            _task = Task.GoingHome;
            var director = CustomerDirector.Instance;
            MoveTo(director != null ? director.ExitPosition : transform.position);
        }

        /// <summary>SERVER (called by the tap while pouring): beer into the glass in our hand.</summary>
        public void ServerAddToGlass(DrinkType drink, float amount)
        {
            _glassDrink.Value = drink;
            _glassFill.Value = Mathf.Min(1f, _glassFill.Value + amount);
        }

        /// <summary>SERVER: maybe pocket some of the money (dishonest staff). Returns pence stolen.</summary>
        public int ServerMaybeSkim(int amount)
        {
            float chance = (5 - _data.Honesty) * 0.07f; // honesty 5 = never, honesty 1 = 28% of sales
            return Random.value < chance ? Mathf.RoundToInt(amount * 0.5f / 10f) * 10 : 0;
        }

        // ================================================================ brain

        private void Update()
        {
            ClientWorkVisuals();
            if (IsServer && IsSpawned)
            {
                var work = _task switch
                {
                    Task.Washing => WorkAnim.Wash,
                    Task.Cleaning => WorkAnim.Mop,
                    Task.ChefToStation or Task.ChefTakeOut => CookAnim(_station),
                    Task.None when _role.Value == StaffRole.Chef => ChefWatchAnim(),
                    Task.CalmDown when _customer != null && HorizontalDistance(_customer.transform.position) < 2.5f => WorkAnim.CalmDown,
                    Task.None when _role.Value == StaffRole.Bouncer => WorkAnim.Door,
                    Task.Downtime => DowntimeAnim,
                    Task.RingUp when RingingUp => WorkAnim.Till,
                    // Nothing on behind the bar: wipe it down or polish a glass (art pass 4), swapping every so often.
                    Task.None when _role.Value == StaffRole.Bartender && Arrived(0.3f) => BarIdleAnim(),
                    _ => WorkAnim.None,
                };
                if (_work.Value != (byte)work) _work.Value = (byte)work;
                FaceStationWhileCooking();
            }
            if (!IsServer || !IsSpawned || _manager == null) return;
            ServerPourPosition();

            switch (_task)
            {
                case Task.None:
                    if (Time.time >= _nextThinkAt) { Think(); ServerIdleTick(); }
                    break;

                case Task.Downtime:
                    UpdateDowntime();
                    break;

                case Task.FetchGlass:
                    if (!CustomerStillWaiting()) { DropTask(); break; }
                    if (Arrived(0.35f))
                    {
                        if (GlassSink.Instance == null || !GlassSink.Instance.ServerTakeClean())
                        {
                            SetStatus(Loc.T("We're out of clean glasses!"));
                            DropTask();
                            _nextThinkAt = Time.time + 1.5f;
                            break;
                        }
                        _hasStockGlass = true;
                        _carrying.Value = true;
                        _glassFill.Value = 0f;
                        _glassDrink.Value = DrinkType.None;
                        // A mixed drink: to the spirits back bar for the optics, mixer and garnish.
                        if (Drinks.IsMixed(_order))
                        {
                            _spiritsBar = Bar.SpiritsBar.Nearest(transform.position, _bar.Value);
                            if (_spiritsBar == null) { SetStatus(Loc.T("We haven't got a spirits bar!")); DropTask(); break; }
                            _bottleTakenAt = 0f;
                            _task = Task.WalkToOptics;
                            SetStatus(Loc.F("Making a {0}", Drinks.Name(_order)));
                            MoveTo(_spiritsBar.StaffPoint);
                            break;
                        }
                        _tap = TapFor(_order);
                        if (_tap == null) { SetStatus(Loc.T("Where's the tap for that?!")); DropTask(); break; }
                        _task = Task.WalkToTap;
                        SetStatus(Loc.F("Pulling a pint of {0}", Drinks.Name(_order)));
                        MoveTo(_tap.StaffPoint);
                    }
                    break;

                case Task.WalkToOptics:
                    if (_bottleTakenAt > 0f)
                    {
                        // Optic, gun, garnish (Make_Drink 2.3 s, or Pour_Bottle 1.8 s), then off with the glass.
                        FaceTowards(_spiritsBar != null ? _spiritsBar.transform.position - _spiritsBar.StaffPoint : transform.forward);
                        if (Time.time - _bottleTakenAt < (model != null && model.HasClip("Make_Drink") ? MakeDrinkSeconds : 1.8f)) break;
                        _bottleTakenAt = 0f;
                        _glassFill.Value = 1f;
                        _pintReadyAt = Time.time;
                        if (CustomerStillWaiting()) HeadToCustomerWithPint();
                        else LookForAnotherTaker();
                        break;
                    }
                    if (Arrived(0.3f))
                    {
                        var mix = Drinks.MixOf(_order);
                        var ledger = Economy.PubLedger.Instance;
                        if (_spiritsBar == null || ledger == null || !ledger.ServerAddShots(mix.Spirit, -mix.Shots)) { SetStatus(Loc.F("We're out of {0}!", Spirits.Name(mix.Spirit).ToLowerInvariant())); DropTask(); break; }
                        _glassDrink.Value = _order;
                        if (model != null && model.HasClip("Make_Drink")) { _bottleTakenAt = Time.time; OneShotRpc(4); break; }
                        if (model != null && model.HasClip("Pour_Bottle")) { _bottleTakenAt = Time.time; OneShotRpc(3); break; }
                        _glassFill.Value = 1f;
                        _pintReadyAt = Time.time;
                        if (CustomerStillWaiting()) HeadToCustomerWithPint();
                        else LookForAnotherTaker();
                    }
                    break;

                case Task.WalkToFridge:
                    if (_bottleTakenAt > 0f)
                    {
                        // Crouch, grab, pour (Pour_Bottle, 1.8 s), then off with the glass.
                        FaceTowards(_barFridge != null ? _barFridge.transform.position - transform.position : transform.forward);
                        if (Time.time - _bottleTakenAt < 1.8f) break;
                        _bottleTakenAt = 0f;
                        _glassFill.Value = 1f;
                        _carrying.Value = true;
                        _pintReadyAt = Time.time;
                        if (CustomerStillWaiting()) HeadToCustomerWithPint();
                        else LookForAnotherTaker();
                        break;
                    }
                    if (Arrived(0.3f))
                    {
                        if (_barFridge == null || !_barFridge.ServerTakeBottle(_order)) { SetStatus(Loc.F("We're out of {0}!", Drinks.Name(_order))); DropTask(); break; }
                        _glassDrink.Value = _order;
                        _hasStockBottle = true;
                        if (model != null && model.HasClip("Pour_Bottle")) { _bottleTakenAt = Time.time; OneShotRpc(3); break; }
                        _glassFill.Value = 1f;
                        _carrying.Value = true;
                        _pintReadyAt = Time.time;
                        if (CustomerStillWaiting()) HeadToCustomerWithPint();
                        else LookForAnotherTaker();
                    }
                    break;

                case Task.WalkToTap:
                    if (Arrived(0.3f))
                    {
                        if (!_tap.HasBeer) { ShoutDryKeg(_order); DropTask(); break; }
                        if (_tap.IsPouring) break; // wait for whoever's using it
                        if (_tap.ServerStartStaffPour(this))
                        {
                            _task = Task.Pouring;
                            _carrying.Value = false; // glass goes down on the drip tray under the spout
                        }
                    }
                    break;

                case Task.Pouring:
                    FaceTowards(_tap.transform.position - transform.position);
                    if (_tap.IsStaffPouringFor(this)) break;
                    // Tap stopped: glass full, or the keg ran dry part way.
                    if (_glassFill.Value < 0.6f)
                    {
                        ShoutDryKeg(_order);
                        DropTask();
                        break;
                    }
                    _pintReadyAt = Time.time;
                    _carrying.Value = true; // pick the full pint back up off the tray
                    if (CustomerStillWaiting()) HeadToCustomerWithPint();
                    else LookForAnotherTaker();
                    break;

                case Task.CarryToCustomer:
                    if (!CustomerStillWaiting()) { LookForAnotherTaker(); break; }
                    if (Arrived(0.35f) || HorizontalDistance(_customer.transform.position) <= handOverReach * 0.7f)
                    {
                        FaceTowards(_customer.transform.position - transform.position);
                        HandOver();
                    }
                    break;

                case Task.WalkToEmpty:
                    if (_empty == null || !_empty.IsSpawned || _empty.Grabbable.IsHeld || !_empty.IsEmpty)
                    {
                        if (_dirtyCount > 0) HeadToSinkWithEmpties(); else DropTask();
                        break;
                    }
                    if (HorizontalDistance(_empty.transform.position) < 1.2f) PickUpEmpty();
                    else if (Arrived(0.3f)) { if (_dirtyCount > 0) HeadToSinkWithEmpties(); else DropTask(); } // couldn't reach it
                    break;

                case Task.ReturnEmpty:
                    if (Arrived(0.4f))
                    {
                        for (int i = 0; i < _dirtyCount; i++) GlassSink.Instance?.ServerAddDirty();
                        _dirtyCount = 0;
                        EmptyHands();
                        SetStatus("");
                        _task = Task.None;
                    }
                    break;

                case Task.Washing:
                {
                    var stock = GlassSink.Instance;
                    var sink = _sinkFixture;
                    if (stock == null || sink == null || !sink.IsSpawned || stock.Dirty <= 0) { StopWashing(); SetStatus(""); _task = Task.None; break; }
                    if (!Arrived(0.4f)) break;
                    FaceTowards(sink.transform.position - transform.position);
                    if (_washDoneAt <= 0f)
                    {
                        _washDoneAt = Time.time + 1.8f / MoraleFactor;
                        sink.ServerSetStaffWashing(this, true);
                        break;
                    }
                    if (Time.time < _washDoneAt) break;
                    sink.ServerStaffWashOne();
                    _washDoneAt = 0f;
                    // Keep going while it's quiet; break off if someone's waiting and there are glasses to serve with.
                    if (stock.Dirty > 0 && !(stock.Clean > 0 && AnyoneWaiting())) break;
                    StopWashing();
                    _task = Task.None;
                    _nextThinkAt = Time.time;
                    break;
                }

                case Task.WalkToClean:
                    if (_empty == null || !_empty.IsSpawned || _empty.Grabbable.IsHeld || _empty.IsDirty || !_empty.IsEmpty)
                    {
                        if (_cleanCount > 0) HeadToRackWithClean(); else DropTask();
                        break;
                    }
                    if (HorizontalDistance(_empty.transform.position) < 1.0f)
                    {
                        _manager.ReleaseGlass(_empty);
                        _empty.NetworkObject.Despawn(); // in hand now
                        _empty = null;
                        _cleanCount++;
                        ShowCarried(_cleanCount);
                        // Room for more? Grab the next one off the drainer on the way.
                        if (_cleanCount >= GlassCapacity || !TryRackCleanGlass()) HeadToRackWithClean();
                    }
                    else if (Arrived(0.3f)) { if (_cleanCount > 0) HeadToRackWithClean(); else DropTask(); }
                    break;

                case Task.CarryToRack:
                    if (Arrived(0.4f))
                    {
                        for (int i = 0; i < _cleanCount; i++) GlassSink.Instance?.ServerAddClean();
                        _cleanCount = 0;
                        EmptyHands();
                        SetStatus("");
                        _task = Task.None;
                        _nextThinkAt = Time.time;
                    }
                    break;

                case Task.Escorting:
                    if (_customer == null || !_customer.IsSpawned || !_customer.IsTroublemaker) { SetStatus(""); DropTask(); break; }
                    if (HorizontalDistance(_customer.transform.position) < 1.6f)
                    {
                        ShoveRpc();
                        _customer.ServerEject(byBouncer: true);
                        SetStatus(Loc.T("Out you go, sunshine."));
                        DropTask();
                        break;
                    }
                    if (Time.time >= _nextRepath)
                    {
                        _nextRepath = Time.time + 0.5f; // they wander, so keep chasing
                        MoveTo(_customer.transform.position);
                    }
                    break;

                case Task.GoingHome:
                    if (Arrived(0.5f)) NetworkObject.Despawn();
                    break;

                case Task.CalmDown:
                    if (_customer == null || !_customer.IsSpawned) { SetStatus(""); DropTask(); break; }
                    if (_customer.IsTroublemaker) { _task = Task.Escorting; SetStatus(Loc.T("Right, that's it. Out.")); break; } // too late
                    if (!_customer.IsArguing) { SetStatus(""); DropTask(); break; } // sorted itself out
                    if (HorizontalDistance(_customer.transform.position) < 1.7f)
                    {
                        FaceTowards(_customer.transform.position - transform.position);
                        string[] lines = { Loc.T("Calm it down, you two. Last warning."), Loc.T("Pack it in or you're out."), Loc.T("Not in here, lads. Sort it out."), Loc.T("Oi. Behave.") };
                        SetStatus(lines[Random.Range(0, lines.Length)]);
                        _customer.ServerCalmedDown();
                        DropTask();
                        break;
                    }
                    if (Time.time >= _nextRepath)
                    {
                        _nextRepath = Time.time + 0.5f;
                        MoveTo(_customer.transform.position);
                    }
                    break;

                case Task.TakeOrder:
                    if (!CustomerStillWaiting()) { DropTask(); break; }
                    if (HorizontalDistance(_customer.transform.position) < 1.4f || Arrived(0.4f))
                    {
                        FaceTowards(_customer.transform.position - transform.position);
                        _customer.ServerOrderTaken();
                        _order = _customer.WantsDrink;
                        BeginFetch(Loc.F("One {0} for table service", Drinks.Name(_order)));
                    }
                    break;

                case Task.RingUp:
                    UpdateRingUp();
                    break;

                case Task.KegFetch:
                case Task.KegToSocket:
                case Task.KegToCage:
                    UpdateKegTask();
                    break;

                case Task.ChefFetch:
                case Task.ChefToStation:
                case Task.ChefTakeOut:
                case Task.ToPass:
                case Task.FetchPlate:
                case Task.DeliverFood:
                    UpdateKitchenTask();
                    break;

                case Task.Cleaning:
                    if (_cleanTarget == null || !_cleanTarget.IsSpawned || !_cleanTarget.NeedsCleaning) { FinishCleaning(); break; }
                    if (HorizontalDistance(_cleanTarget.CleanPosition) > 1.1f && !Arrived(0.3f)) break;
                    FaceTowards(_cleanTarget.transform.position - transform.position);
                    if (_cleanTarget.ServerCleanStep(Time.deltaTime * MoraleFactor)) FinishCleaning();
                    break;
            }
        }

        private void Think()
        {
            _nextThinkAt = Time.time + 0.5f;
            if (_data.JobRole == StaffRole.Bouncer) { ThinkBouncer(); return; }
            if (TryRingUp()) return; // money from the last customer goes in the till first
            if (IsPorter) { ThinkPorter(); return; }
            if (_data.JobRole == StaffRole.Cleaner) { ThinkCleaner(); return; }
            if (IsWaiter) { ThinkWaiter(); return; }
            if (_data.JobRole == StaffRole.Chef) { ThinkChef(); return; }

            var sink = GlassSink.Instance;
            bool haveGlasses = sink == null || sink.Clean > 0;

            // 0) Rack's nearly empty and nobody's washing? Wash up first, or there'll be nothing to serve in.
            if (sink != null && sink.Clean <= 2 && sink.Dirty > 0 && sink.StaffWashers == 0 && StartWashing(sink)) return;
            if (!haveGlasses && TryRackCleanGlass()) return;

            // 1) Someone waiting at the bar whose drink we can pour?
            Customer best = null;
            float bestDistance = float.MaxValue;
            DrinkType dry = DrinkType.None;
            foreach (var c in Customer.All)
            {
                if (!IsWaiting(c) || _manager.IsCustomerClaimed(c) || !AtMyBar(c)) continue;
                if (Drinks.IsBottled(c.WantsDrink) && Drinks.BottlesOf(c.WantsDrink) <= 0) continue;
                if (Drinks.IsMixed(c.WantsDrink) && !Drinks.CanMix(c.WantsDrink)) continue;
                var tap = TapFor(c.WantsDrink);
                if (tap != null && !tap.HasBeer) { dry = c.WantsDrink; continue; }
                float d = HorizontalDistance(c.transform.position);
                if (d < bestDistance) { best = c; bestDistance = d; }
            }

            if (best != null && (haveGlasses || Drinks.IsBottled(best.WantsDrink)) && _manager.TryClaimCustomer(best))
            {
                _customer = best;
                _order = best.WantsDrink;
                BeginFetch(Loc.T("Coming, love!"));
                return;
            }

            if (dry != DrinkType.None) ShoutDryKeg(dry);
            if (best != null && !haveGlasses) SetStatus(Loc.T("No clean glasses! Washing up..."));

            // 1b) A plate of food sat on the side (the pass, a table, the bar) and nobody to run it: take it over.
            if (!_manager.ServerHasWaiterOnShift() && TryRunFood()) return;

            // 2) Clean glasses waiting on the drainer: put them on the rack.
            if (TryRackCleanGlass()) return;

            // 3) Empties on the customer side? (Leave them to the porter if there is one, unless they're piling up.)
            if ((!_manager.ServerHasPorterOnShift() || CountPublicEmpties() > 6) && TryCollectEmpty()) return;

            // 4) Wash up (porters do it if they're here and the rack's not desperate).
            if (sink != null && sink.Dirty > 0 && (!_manager.ServerHasPorterOnShift() || sink.Clean <= 2) && StartWashing(sink)) return;

            // 5) Nothing to do.
            GoIdle();
        }

        // ---------------------------------------------------------------- waiters

        /// <summary>
        /// Waiters: front of house. Run the food, take orders at the tables, pour them and bring them over, and clear
        /// the empties off the tables between (they leave them by the sink; they don't wash up or rack).
        /// </summary>
        private void ThinkWaiter()
        {
            if (TryRunFood()) return; // hot food first
            var sink = GlassSink.Instance;
            bool haveGlasses = sink == null || sink.Clean > 0;
            Customer best = null;
            float bestDistance = float.MaxValue;
            foreach (var c in Customer.All)
            {
                if (c == null || !c.IsSpawned || !c.IsWaitingAtTable || _manager.IsCustomerClaimed(c)) continue;
                if (Drinks.IsBottled(c.WantsDrink)) { if (Drinks.BottlesOf(c.WantsDrink) <= 0) continue; }
                else
                {
                    var tap = TapFor(c.WantsDrink);
                    if (tap == null || !tap.HasBeer) continue;
                }
                float d = HorizontalDistance(c.transform.position);
                if (d < bestDistance) { best = c; bestDistance = d; }
            }
            if (best != null && haveGlasses && _manager.TryClaimCustomer(best))
            {
                _customer = best;
                _order = best.WantsDrink;
                _task = Task.TakeOrder;
                SetStatus(Loc.T("Coming over to take an order"));
                MoveTo(best.transform.position);
                return;
            }
            // Front of house only: clear the tables. Washing up and racking are the porter's (or the bar's) job.
            if (TryCollectEmpty()) return;
            GoIdle();
        }

        // ---------------------------------------------------------------- cleaners

        private Interaction.HoldToClean _cleanTarget;
        private static readonly HashSet<Interaction.HoldToClean> ClaimedMess = new();

        /// <summary>Cleaners: spills first (people slip and moan), then grubby toilets, then help with the glasses.</summary>
        private void ThinkCleaner()
        {
            if (TryStartCleaning()) return;
            if (TryRackCleanGlass()) return;
            if (TryCollectEmpty()) return;
            GoIdle();
        }

        private bool TryStartCleaning()
        {
            Interaction.HoldToClean best = null;
            float bestScore = float.MaxValue;
            foreach (var mess in Interaction.HoldToClean.AllCleanable)
            {
                if (mess == null || !mess.IsSpawned || !mess.NeedsCleaning || ClaimedMess.Contains(mess)) continue;
                // A toilet only once it's properly dirty; spills always.
                if (mess is Building.ToiletCubicle toilet && (!toilet.Usable || toilet.Mess < 0.35f)) continue;
                float score = HorizontalDistance(mess.CleanPosition) + (mess is Spill ? 0f : 6f);
                if (score < bestScore) { best = mess; bestScore = score; }
            }
            if (best == null) return false;
            ClaimedMess.Add(best);
            _cleanTarget = best;
            _task = Task.Cleaning;
            SetStatus(best is Spill ? Loc.T("Mopping up a spill") : Loc.T("Cleaning the toilets"));
            MoveTo(best.CleanPosition);
            return true;
        }

        private void FinishCleaning()
        {
            if (_cleanTarget != null) ClaimedMess.Remove(_cleanTarget);
            ClaimedMess.RemoveWhere(m => m == null);
            _cleanTarget = null;
            SetStatus("");
            _task = Task.None;
            _nextThinkAt = Time.time + 0.3f;
        }

        /// <summary>
        /// Porters: back of house. Change a keg as soon as a line runs dry (fetch a spare from the cellar or the
        /// pavement, plug it in, take the empty to the cage for the deposit), keep the rack full (wash up, rack),
        /// and only go round collecting empties when there's no waiter or they're piling up.
        /// </summary>
        private void ThinkPorter()
        {
            var sink = GlassSink.Instance;
            if (TryChangeKeg()) return;
            if (sink != null && sink.Clean <= 2 && sink.Dirty > 0 && sink.StaffWashers == 0 && StartWashing(sink)) return;
            if (TryRackCleanGlass()) return;
            if (sink != null && sink.Dirty > 0 && StartWashing(sink)) return;
            if ((!_manager.ServerHasWaiterOnShift() || CountPublicEmpties() > 4) && TryCollectEmpty()) return;
            if (TryReturnEmptyKeg()) return;
            GoIdle();
        }

        /// <summary>Nearest empty on the customer side: go and get it.</summary>
        private bool TryCollectEmpty()
        {
            PintGlass best = null;
            float bestDistance = float.MaxValue;
            foreach (var g in PintGlass.All)
            {
                if (g == null || !g.IsSpawned || !g.IsEmpty || g.Grabbable.IsHeld) continue;
                if (!IsCustomerEmpty(g.transform.position)) continue; // only the customer side
                if (_manager.IsGlassClaimed(g)) continue;
                float d = HorizontalDistance(g.transform.position);
                if (d < bestDistance) { best = g; bestDistance = d; }
            }
            if (best == null || !_manager.TryClaimGlass(best)) return false;
            _empty = best;
            _task = Task.WalkToEmpty;
            SetStatus(_dirtyCount > 0 ? Loc.F("Collecting glasses ({0}/{1})", _dirtyCount, GlassCapacity) : Loc.T("Collecting glasses"));
            MoveTo(best.transform.position);
            return true;
        }

        private static int CountPublicEmpties()
        {
            int n = 0;
            foreach (var g in PintGlass.All)
                if (g != null && g.IsSpawned && g.IsEmpty && !g.Grabbable.IsHeld && IsCustomerEmpty(g.transform.position)) n++;
            return n;
        }

        /// <summary>
        /// An empty out on the customer side, to collect and wash. Not glasses on a drainer (washed, waiting for
        /// the rack) or a drip tray (waiting to be poured): the bar top they sit on counts as customer area.
        /// </summary>
        private static bool IsCustomerEmpty(Vector3 p) =>
            PubZones.IsPublic(p) && !SinkFixture.OnAnyDrainer(p) && !BeerTap.OnAnyTray(p);

        private void HeadToSinkWithEmpties()
        {
            _task = Task.ReturnEmpty;
            SetStatus(_dirtyCount > 1 ? Loc.F("Taking {0} glasses to be washed", _dirtyCount) : Loc.T("Taking it to be washed"));
            MoveTo(_manager.GlassReturnPositionNear(transform.position));
        }

        private void HeadToRackWithClean()
        {
            _task = Task.CarryToRack;
            SetStatus(_cleanCount > 1 ? Loc.F("Racking {0} glasses", _cleanCount) : Loc.T("Racking glasses"));
            MoveTo(_manager.GlassReturnPositionNear(transform.position));
        }

        /// <summary>One glass in hand, or several on a tray.</summary>
        private void ShowCarried(int count)
        {
            _carrying.Value = count > 0;
            _glassFill.Value = 0f;
            _glassDrink.Value = DrinkType.None;
            _carryCount.Value = (byte)Mathf.Clamp(count, 0, 255);
        }

        /// <summary>Go and wash up at the nearest sink. False if the pub hasn't got a sink on the bar.</summary>
        private bool StartWashing(GlassSink stock)
        {
            _sinkFixture = SinkFixture.Nearest(transform.position);
            if (_sinkFixture == null)
            {
                SetStatus(Loc.T("We need a sink behind the bar!"));
                return false;
            }
            _task = Task.Washing;
            _washDoneAt = 0f;
            SetStatus(Loc.T("Washing up"));
            MoveTo(_sinkFixture.StaffPosition);
            return true;
        }

        private void StopWashing()
        {
            if (_sinkFixture != null) _sinkFixture.ServerSetStaffWashing(this, false);
        }

        /// <summary>A clean, empty glass behind the bar (the drainer)? Go and put it on the rack.</summary>
        private bool TryRackCleanGlass()
        {
            foreach (var g in PintGlass.All)
            {
                if (g == null || !g.IsSpawned || !g.IsEmpty || g.IsDirty || g.Grabbable.IsHeld) continue;
                Vector3 p = g.transform.position;
                if (BeerTap.OnAnyTray(p)) continue; // someone's about to pour into it
                // Customer side = collect as an empty instead. (A drainer counts as behind the bar even though
                // the bar top it sits on is in the customer area.)
                if (PubZones.IsPublic(p) && !SinkFixture.OnAnyDrainer(p)) continue;
                if (_manager.IsGlassClaimed(g) || !_manager.TryClaimGlass(g)) continue;
                _empty = g;
                _task = Task.WalkToClean;
                SetStatus(_cleanCount > 0 ? Loc.F("Racking glasses ({0}/{1})", _cleanCount, GlassCapacity) : Loc.T("Racking glasses"));
                MoveTo(BarPiece.NearestStaffPoint(g.transform.position));
                return true;
            }
            return false;
        }

        private static bool AnyoneWaiting()
        {
            foreach (var c in Customer.All) if (IsWaiting(c)) return true;
            return false;
        }

        /// <summary>Bouncers stand by the door and deal with anyone kicking off.</summary>
        private void ThinkBouncer()
        {
            Customer target = null;
            float best = float.MaxValue;
            foreach (var c in Customer.All)
            {
                if (c == null || !c.IsSpawned || !c.IsTroublemaker || _manager.IsCustomerClaimed(c)) continue;
                float d = HorizontalDistance(c.transform.position);
                if (d < best) { best = d; target = c; }
            }

            if (target != null && _manager.TryClaimCustomer(target))
            {
                _customer = target;
                _task = Task.Escorting;
                _nextRepath = 0f;
                SetStatus(Loc.T("Right, you. Out."));
                return;
            }

            // A row brewing somewhere? Go over and calm it down before it turns into trouble.
            Customer row = null;
            best = float.MaxValue;
            foreach (var c in Customer.All)
            {
                if (c == null || !c.IsSpawned || !c.IsArguing || _manager.IsCustomerClaimed(c)) continue;
                float d = HorizontalDistance(c.transform.position);
                if (d < best) { best = d; row = c; }
            }
            if (row != null && _manager.TryClaimCustomer(row))
            {
                _customer = row;
                _task = Task.CalmDown;
                _nextRepath = 0f;
                SetStatus(Loc.T("Oi! What's going on here?"));
                return;
            }

            _task = Task.None;
            MoveTo(_manager.SecurityPosition);
            if (Arrived(0.5f))
            {
                Vector3 toDoor = _manager.DoorCheckPosition - transform.position;
                toDoor.y = 0f;
                if (toDoor.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(toDoor);
            }
        }

        /// <summary>A bouncer standing at their post with nothing else on (free to check IDs).</summary>
        public bool IsOnDoor => _data.JobRole == StaffRole.Bouncer && _task == Task.None && _manager != null
                                && HorizontalDistance(_manager.SecurityPosition) < 1.2f;

        /// <summary>SERVER: say something (shown above their head).</summary>
        public void ServerSay(string line) => SetStatus(line);

        /// <summary>
        /// SERVER: look at someone's licence. Genuine IDs pass; a fake is spotted more often by a
        /// sharper (faster) bouncer, and some tells are easier to catch than others.
        /// </summary>
        public bool ServerJudgeId(in Identity id)
        {
            if (!id.IsFake) return true;
            float sharp = 0.35f + 0.12f * _data.Speed; // Speed 1..5 → 47%..95%
            float tellBonus = id.Tell switch
            {
                FakeTell.Expired => 0.1f,
                FakeTell.Misspelt => 0.05f,
                FakeTell.WrongPhoto => 0f,
                _ => -0.1f, // missing hologram is easy to miss in a dark doorway
            };
            return Random.value > sharp + tellBonus;
        }

        private void HeadToCustomerWithPint()
        {
            _task = Task.CarryToCustomer;
            SetStatus(Loc.F("One {0}, coming up", Drinks.Name(_order)));
            // Table service: walk it over to them; at the bar: across the counter.
            MoveTo(_customer.IsWaitingAtTable ? _customer.transform.position : BarPiece.NearestStaffPoint(_customer.transform.position));
        }

        /// <summary>Our customer got served elsewhere or walked out: give the pint to someone else who wants one.</summary>
        private void LookForAnotherTaker()
        {
            _manager.ReleaseCustomer(_customer);
            _customer = null;

            if (Time.time - _pintReadyAt <= pintShelfLife)
            {
                foreach (var c in Customer.All)
                {
                    if (!(IsWaiting(c) || (IsWaiter && IsTableOrder(c))) || c.WantsDrink != _order || _manager.IsCustomerClaimed(c)) continue;
                    if (!_manager.TryClaimCustomer(c)) continue;
                    _customer = c;
                    HeadToCustomerWithPint();
                    return;
                }
                _task = Task.CarryToCustomer; // hold on to it a moment longer
                SetStatus(Loc.F("Anyone for a {0}?", Drinks.Name(_order)));
                return;
            }

            SetStatus(Loc.T("Oh well, down the sink"));
            EmptyHands();
            DropTask();
        }

        private void HandOver()
        {
            if (_customer.ServerServeByStaff(_order, _glassFill.Value, this)) { _hasStockGlass = false; _hasStockBottle = false; } // the glass is theirs now
            EmptyHands();
            SetStatus("");
            DropTask();
        }

        private void PickUpEmpty()
        {
            _manager.ReleaseGlass(_empty);
            _empty.NetworkObject.Despawn(); // it's now "in hand"
            _empty = null;
            _dirtyCount++;
            ShowCarried(_dirtyCount);
            // Room for more? Pick up the next nearest one on the way back.
            if (_dirtyCount < GlassCapacity && TryCollectEmpty()) return;
            HeadToSinkWithEmpties();
        }

        private void ShoutDryKeg(DrinkType drink) => SetStatus(Loc.F("{0}'s off! Change the keg!", Drinks.Name(drink)));

        /// <summary>Idle behind the bar: about 20 s of wiping, then 20 s of polishing, out of step with the others.</summary>
        private WorkAnim BarIdleAnim()
        {
            float t = Time.time + _slot * 7.3f;
            return Mathf.FloorToInt(t / 20f) % 2 == 0 ? WorkAnim.WipeBar : WorkAnim.PolishGlass;
        }

        private void GoIdle()
        {
            _task = Task.None;
            MoveTo(_manager.IdlePosition(_slot, _bar.Value));
        }

        /// <summary>Start an order: bottled drinks straight to the fridge (no glass), everything else a glass first.</summary>
        private void BeginFetch(string status)
        {
            if (Drinks.IsBottled(_order))
            {
                _barFridge = BarOwner.Bar.BarFridge.Nearest(transform.position);
                if (_barFridge == null || Drinks.BottlesOf(_order) <= 0) { SetStatus(Loc.F("We're out of {0}!", Drinks.Name(_order))); DropTask(); return; }
                _bottleTakenAt = 0f;
                _carrying.Value = false;
                _glassFill.Value = 0f;
                _task = Task.WalkToFridge;
                SetStatus(Loc.F("Getting a bottle of {0}", Drinks.Name(_order)));
                MoveTo(_barFridge.StaffPoint);
                return;
            }
            _task = Task.FetchGlass;
            SetStatus(status);
            MoveTo(_manager.GlassReturnPositionNear(transform.position));
        }

        /// <summary>Whatever glass we're holding goes back into the stock (poured-in = needs washing).</summary>
        private void ReturnGlassToStock()
        {
            var sink = GlassSink.Instance;
            if (_hasStockGlass)
            {
                if (_glassFill.Value > 0.01f) sink?.ServerAddDirty();
                else sink?.ServerAddClean();
            }
            if (_hasStockBottle) Economy.PubLedger.Instance?.ServerAddBottles(_glassDrink.Value, 1); // back in the fridge
            _hasStockBottle = false;
            for (int i = 0; i < _dirtyCount; i++) sink?.ServerAddDirty();
            for (int i = 0; i < _cleanCount; i++) sink?.ServerAddClean();
            _hasStockGlass = false;
            _dirtyCount = _cleanCount = 0;
        }

        private void DropTask()
        {
            if (_task == Task.Downtime)
            {
                var mate = _chatMate;
                ClearDowntime();
                if (mate != null && mate._chatMate == this) { mate.ClearDowntime(); mate._task = Task.None; }
            }
            DropKitchen(canSpawn: true);
            DropKeg();
            if (_task == Task.RingUp) { BankCash(); _till = null; }
            if (_tap != null) _tap.ServerStopStaffPour(this);
            if (_task == Task.Washing) StopWashing();
            if (_task == Task.Cleaning && _cleanTarget != null) { ClaimedMess.Remove(_cleanTarget); _cleanTarget = null; }
            ReturnGlassToStock();
            if (_manager != null)
            {
                _manager.ReleaseCustomer(_customer);
                _manager.ReleaseGlass(_empty);
            }
            if (_task == Task.FetchGlass || _task == Task.WalkToTap || _task == Task.Pouring || _task == Task.CarryToCustomer)
                EmptyHands();
            _customer = null;
            _empty = null;
            _tap = null;
            if (_task != Task.GoingHome) _task = Task.None;
            _nextThinkAt = Time.time + 0.3f;
        }

        private void EmptyHands()
        {
            _carryCount.Value = 0;
            _carrying.Value = false;
            _glassFill.Value = 0f;
            _glassDrink.Value = DrinkType.None;
        }

        // ================================================================ helpers

        private static bool IsWaiting(Customer c) =>
            c != null && c.IsSpawned && c.State == CustomerState.Ordering && c.WantsDrink != DrinkType.None;

        private static bool IsTableOrder(Customer c) => c != null && c.IsSpawned && c.IsWaitingAtTable;

        private bool CustomerStillWaiting() => IsWaiting(_customer) || IsTableOrder(_customer);

        /// <summary>A tap for this drink: on our own bar if there is one there, else anywhere.</summary>
        private BeerTap TapFor(DrinkType drink)
        {
            BeerTap any = null;
            foreach (var t in BeerTap.All)
            {
                if (t == null || t.Drink != drink) continue;
                if (_bar.Value < 0 || BarGroups.GroupAt(t.transform.position, 1.2f) == _bar.Value) { if (t.HasBeer || any == null) any = t; if (t.HasBeer) return t; continue; }
                if (any == null) any = t;
            }
            return any;
        }



        private void MoveTo(Vector3 position)
        {
            if (_agent.enabled && _agent.isOnNavMesh) _agent.SetDestination(position);
        }

        private bool Arrived(float tolerance)
        {
            if (!_agent.enabled || !_agent.isOnNavMesh) return true;
            if (_agent.pathPending) return false;
            return _agent.remainingDistance <= _agent.stoppingDistance + tolerance;
        }

        private float HorizontalDistance(Vector3 p)
        {
            Vector3 d = p - transform.position;
            d.y = 0f;
            return d.magnitude;
        }

        private void FaceTowards(Vector3 direction)
        {
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.001f) return;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(direction), 8f * Time.deltaTime);
        }

        private void SetStatus(string text)
        {
            if (text.Length > 60) text = text.Substring(0, 60); // FixedString64Bytes holds ~61 UTF-8 bytes
            _status.Value = new FixedString64Bytes(text);
        }

        /// <summary>
        /// SERVER: Pour_Loop wants them right up at the tap (0.45 m behind it, facing it), closer than the bar's
        /// staff point the agent can reach. Ease the body in while pouring and back to the agent afterwards.
        /// </summary>
        private void ServerPourPosition()
        {
            if (!_agent.enabled) return;
            bool pouring = _task == Task.Pouring && _tap != null;
            _pouring.Value = pouring;
            _pourBlend = Mathf.MoveTowards(_pourBlend, pouring ? 1f : 0f, Time.deltaTime * 3f);
            if (_pourBlend <= 0f)
            {
                if (!_agent.updatePosition) _agent.updatePosition = true;
                return;
            }
            _agent.updatePosition = false;
            if (pouring)
            {
                Vector3 forward = _tap.transform.forward; // towards the customers
                forward.y = 0f;
                forward = forward.sqrMagnitude > 0.001f ? forward.normalized : Vector3.forward;
                _pourSpot = _tap.transform.position - forward * pourStandBack;
            }
            Vector3 from = _agent.nextPosition;
            Vector3 spot = new(_pourSpot.x, from.y, _pourSpot.z);
            transform.position = Vector3.Lerp(from, spot, Mathf.SmoothStep(0f, 1f, _pourBlend));
        }

        // ================================================================ visuals (everyone)

        private void ApplyLook()
        {
            if (model == null || !model.HasModel) return;
            string name = _name.Value.ToString();
            int seed = Characters.NpcNames.StableHash(name);
            model.Show(Characters.NpcNames.IsFemale(name));
            var outfit = _role.Value switch
            {
                StaffRole.Bouncer => Characters.NpcOutfit.Bouncer,
                StaffRole.Chef => Characters.NpcOutfit.Chef,
                _ => Characters.NpcOutfit.BarStaff,
            };
            var rng = new System.Random(seed);
            model.Dress(rng, outfit, Customer.HairColour(CustomerType.Local, rng.Next(Identity.HairColours)), Color.black, older: false, shorts: false);
            // Bouncers are built for the door.
            bool bouncer = _role.Value == StaffRole.Bouncer;
            model.SetBulk(bouncer ? 100f : 0f);
            model.transform.localScale = Vector3.one * (bouncer ? 1.05f : 1f);
            if (carriedGlass != null) model.Attach(carriedGlass.transform);
            if (carriedPlate != null) model.Attach(carriedPlate.transform);
            if (heldMop != null) model.Attach(heldMop.transform);
            foreach (var held in new[] { heldCigarette, heldSpatula, heldFryBasket, heldCashNote, heldBottle, heldHighball })
                if (held != null) model.Attach(held.transform);
            if (heldPolishGlass != null) model.AttachLeft(heldPolishGlass.transform);
        }

        /// <summary>The clip for what they're doing (washing up, mopping, cooking, on the door, a tray), the mop, and a shove.</summary>
        private void ClientWorkVisuals()
        {
            var work = (WorkAnim)_work.Value;
            bool mopping = work == WorkAnim.Mop;
            if (heldMop != null && heldMop.activeSelf != mopping) heldMop.SetActive(mopping);
            bool takingCash = Time.time < _oneShotUntil && _oneShot == "Take_Cash";
            Show(heldCigarette, work == WorkAnim.Smoke);
            Show(heldSpatula, work == WorkAnim.CookGrill);
            Show(heldFryBasket, work == WorkAnim.CookFryer);
            Show(heldCashNote, takingCash);
            Show(heldBottle, Time.time < _oneShotUntil && _oneShot == "Pour_Bottle" && Time.time > _oneShotUntil - 1.4f
                             || _carrying.Value && _carryCount.Value < 2 && Drinks.IsBottled(_glassDrink.Value));
            Show(heldHighball, Time.time < _oneShotUntil && _oneShot == "Make_Drink"
                               || _carrying.Value && _carryCount.Value < 2 && Drinks.IsMixed(_glassDrink.Value));
            Show(heldPolishGlass, work == WorkAnim.PolishGlass && model != null && model.HasClip("Staff_PolishGlass"));
            if (model == null) return;
            bool tray = _carryCount.Value >= 2;
            model.SetState(_carrying.Value || _carryFood.Value != Kitchen.DishType.None, false, false, _pouring.Value, sips: false);
            model.SetWalkStyle(tray ? "Walk_Tray" : null);
            model.SetStandStyle(work switch
            {
                WorkAnim.Wash => "Wash_Glass",
                WorkAnim.Mop => "Mop",
                WorkAnim.Cook => "Cook_Loop",
                // Per-station cooking (art pass 3), falling back to the general one.
                WorkAnim.CookFryer => model.HasClip("Cook_Fryer") ? "Cook_Fryer" : "Cook_Loop",
                WorkAnim.CookGrill => model.HasClip("Cook_Grill") ? "Cook_Grill" : "Cook_Loop",
                WorkAnim.CookOven => model.HasClip("Cook_Oven") ? "Cook_Oven" : "Cook_Loop",
                WorkAnim.CalmDown => model.HasClip("Bouncer_CalmDown") ? "Bouncer_CalmDown" : "Talk_Gesture",
                WorkAnim.Door => "Bouncer_Stance",
                WorkAnim.Talk => "Talk_Gesture",
                WorkAnim.Smoke => model.HasClip("Smoke") ? "Smoke" : null, // (art pass 3)
                WorkAnim.Till => model.HasClip("Till_Ring") ? "Till_Ring" : null, // (art pass 3)
                WorkAnim.WipeBar => model.HasClip("Staff_WipeBar") ? "Staff_WipeBar" : null, // (art pass 4)
                WorkAnim.PolishGlass => model.HasClip("Staff_PolishGlass") ? "Staff_PolishGlass" : null,
                _ => tray ? "Stand_Tray" : null,
            });
            model.SetOverride(Time.time < _shoveUntil ? "Shove" : Time.time < _oneShotUntil ? _oneShot : null);
        }

        private static void Show(GameObject held, bool on)
        {
            if (held != null && held.activeSelf != on) held.SetActive(on);
        }

        [Rpc(SendTo.Everyone)]
        private void ShoveRpc()
        {
            _shoveUntil = Time.time + 0.65f;
            Sfx.At(Sfx.Shove, transform.position + Vector3.up, 0.9f);
        }

        // One-shot clips over whatever they're doing: taking the money (Take_Cash), plating up (Plate_Up).
        private string _oneShot;
        private float _oneShotUntil;

        [Rpc(SendTo.Everyone)]
        private void OneShotRpc(byte which)
        {
            _oneShot = which == 4 ? "Make_Drink" : which == 3 ? "Pour_Bottle" : which == 2 ? "Plate_Up" : "Take_Cash";
            _oneShotUntil = Time.time + (which == 4 ? MakeDrinkSeconds : which == 3 ? 1.8f : which == 2 ? 1.0f : 0.8f);
            if (which >= 3) return; // (no sound of their own yet)
            Vector3 hands = transform.position + Vector3.up * 1.1f + transform.forward * 0.4f;
            if (which == 2) Sfx.At(Sfx.Plate, hands, 0.6f, 0.05f, 14f); // plate on the steel
            else Sfx.At(Sfx.CashNote, hands, 0.6f, 0.1f, 12f);
        }

        private void RefreshGlass()
        {
            int count = _carryCount.Value;
            bool tray = _carrying.Value && count >= 2;
            if (carriedTray != null) carriedTray.SetActive(tray);
            if (trayGlasses != null)
                for (int i = 0; i < trayGlasses.Length; i++)
                    if (trayGlasses[i] != null) trayGlasses[i].SetActive(tray && i < count);
            bool inOwnHand = Drinks.IsBottled(_glassDrink.Value) || heldHighball != null && Drinks.IsMixed(_glassDrink.Value);
            if (carriedGlass != null) carriedGlass.SetActive(_carrying.Value && !tray && !inOwnHand);
            if (carriedLiquid == null) return;

            float fill = _glassFill.Value;
            bool show = _carrying.Value && fill > 0.01f;
            carriedLiquid.gameObject.SetActive(show);
            if (!show) return;

            // Same maths as PintGlass: unit cylinder, local Y from -1 to +1.
            float height = 2f * fill * 0.96f;
            carriedLiquid.localScale = new Vector3(0.86f, Mathf.Max(0.001f, height * 0.5f), 0.86f);
            carriedLiquid.localPosition = new Vector3(0f, -0.98f + height * 0.5f, 0f);
            if (carriedLiquidRenderer != null)
            {
                carriedLiquidRenderer.GetPropertyBlock(_props);
                _props.SetColor("_BaseColor", Drinks.LiquidColour(_glassDrink.Value));
                carriedLiquidRenderer.SetPropertyBlock(_props);
            }
        }
    }
}
