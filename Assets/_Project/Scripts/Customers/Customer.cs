using System.Collections.Generic;
using BarOwner.Audio;
using BarOwner.Bar;
using BarOwner.Day;
using BarOwner.Decor;
using BarOwner.Economy;
using BarOwner.Events;
using BarOwner.Games;
using BarOwner.Interaction;
using BarOwner.Player;
using BarOwner.Staff;
using BarOwner.UI;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.Customers
{
    public enum CustomerState : byte
    {
        Arriving = 0,
        Queueing = 1,
        WalkingToBar = 2,
        Ordering = 3,
        WalkingToSeat = 4,
        Drinking = 5,
        Leaving = 6,
        CausingTrouble = 7,
        IdCheck = 8,
        UsingToilet = 9,
        WaitingAtTable = 10, // table service: sat waiting for a waiter to take their order and bring it
    }

    /// <summary>Who someone came in with.</summary>
    public enum GroupKind : byte
    {
        None = 0,
        Couple = 1,
        Mates = 2,
    }

    /// <summary>
    /// A pub customer. The SERVER runs the brain (NavMeshAgent pathing, patience, ordering, paying,
    /// chatting); clients only see the synced state: position, speech bubbles, patience bar, pint in
    /// hand, how drunk they are, and a name tag if they're a regular. Their identity (name, age, job,
    /// licence) is worked out from the synced seed on every machine (see <see cref="Identity"/>).
    ///
    /// Visit: arrive → ID check at the door if a bouncer's on → queue → order → get served or storm
    /// out → drink at a table, chatting to their mates or wandering over to talk to someone → maybe
    /// another round (getting merrier) → leave the empty, go home. Arguments can turn into trouble.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public partial class Customer : NetworkBehaviour, IInteractable, ITalkable
    {
        [Header("Visuals")]
        [SerializeField, Tooltip("The rigged character (both sexes). When set, the primitive body below isn't used.")] private Characters.NpcModel model;
        [SerializeField] private Renderer bodyRenderer;
        [SerializeField] private Renderer hairRenderer;
        [SerializeField] private Transform visualRoot;
        [SerializeField] private GameObject speechRoot;
        [SerializeField] private Text speech;
        [SerializeField] private GameObject patienceRoot;
        [SerializeField] private RectTransform patienceFill;
        [SerializeField] private Image patienceImage;
        [SerializeField] private GameObject heldPint;
        [SerializeField, Tooltip("Prop_Bottle in the hand while they drink a bottled drink.")] private GameObject heldBottle;
        [SerializeField, Tooltip("Prop_HighballGlass (with a Liquid child) in the hand while they drink a mixed drink.")] private GameObject heldHighball;
        private Renderer _heldHighballLiquid;
        [SerializeField] private Renderer heldPintRenderer;
        [SerializeField] private GameObject nameTagRoot;
        [SerializeField] private Text nameTag;

        [Header("Behaviour")]
        [SerializeField, Tooltip("Seconds of waiting at the bar before they storm out (randomised ±30%).")]
        private float patienceSeconds = 50f;
        [SerializeField, Tooltip("Patience drains this much slower while queueing.")] private float queuePatienceFactor = 0.4f;
        [SerializeField] private Vector2 drinkSeconds = new(25f, 45f);
        [SerializeField] private float serveRange = 3f;
        [SerializeField, Tooltip("Patience lost when you hand over the wrong thing.")] private float refusePenalty = 0.12f;
        [SerializeField, Tooltip("Drunkenness at which they're 'sloshed' (can be cut off; may kick off).")] private float sloshed = 0.7f;
        [SerializeField, Tooltip("Seconds the bouncer spends looking at an ID.")] private float idCheckSeconds = 2.5f;

        private static readonly string[] TroubleLines =
        {
            Loc.T("OI! What you looking at?!"), Loc.T("I'll take you outside, mate!"), Loc.T("This pub's a DUMP!"), Loc.T("*knocks a stool over*"),
            Loc.T("WHO SPILT MY PINT?!"), Loc.T("*singing very loudly*"), Loc.T("I'm not drunk, YOU'RE drunk!"),
        };

        private readonly NetworkVariable<CustomerState> _state = new(CustomerState.Arriving);
        private readonly NetworkVariable<DrinkType> _wants = new(DrinkType.None);
        private readonly NetworkVariable<DrinkType> _holding = new(DrinkType.None);
        private readonly NetworkVariable<float> _patience = new(1f);
        private readonly NetworkVariable<int> _seed = new(0);
        private readonly NetworkVariable<CustomerType> _type = new(CustomerType.Local);
        private readonly NetworkVariable<float> _drunk = new(0f);
        private readonly NetworkVariable<FixedString32Bytes> _regularName = new();
        private readonly NetworkVariable<DrinkType> _usual = new(DrinkType.None);
        private readonly NetworkVariable<int> _visits = new(0);
        private readonly NetworkVariable<int> _groupId = new(0);
        private readonly NetworkVariable<GroupKind> _groupKind = new(GroupKind.None);
        private readonly NetworkVariable<int> _surnameSeed = new(0);

        // Server-only brain state.
        private NavMeshAgent _agent;
        private CustomerDirector _director;
        private float _patienceRate;
        private float _priceTolerance; // how much dearer than standard they'll pay (1.1 = +10%)
        private float _drinkUntil;
        private float _nextTroubleMove;
        private Vector3 _faceDirection;
        private Vector3 _glassDropPoint;
        private Vector3 _seatPosition;

        // How their night's going (0 miserable .. 1 having a great time): shown when you talk to them,
        // decides tips, whether they stay for another and the review they leave.
        private readonly NetworkVariable<float> _mood = new(0.6f);
        private readonly NetworkVariable<byte> _seatKind = new(); // 0 standing, 1 chair/sofa/bench, 2 stool (picks the sit clip)
        private bool _snapped; // SERVER: sat exactly on the seat, agent parked
        public float Mood => _mood.Value;
        private LifeEvent _lifeEvent;
        private readonly List<string> _liked = new();
        private readonly List<string> _gripes = new();
        private float _nextMoodTick;

        /// <summary>SERVER: something good or bad happened. Notes go into their review.</summary>
        public void ServerAdjustMood(float delta, string note = null, string say = null)
        {
            if (!IsServer) return;
            _mood.Value = Mathf.Clamp01(_mood.Value + delta);
            if (!string.IsNullOrEmpty(note))
            {
                var list = delta >= 0f ? _liked : _gripes;
                if (!list.Contains(note)) list.Add(note);
            }
            if (!string.IsNullOrEmpty(say)) ReactRpc(say);
        }

        /// <summary>How likely they are to stand rather than sit (lads at the bar, pensioners want a chair).</summary>
        private float StandChance => _type.Value switch
        {
            CustomerType.Lad => 0.45f, CustomerType.SportsFan => 0.4f, CustomerType.Student => 0.35f,
            CustomerType.OfficeWorker => 0.3f, CustomerType.Local => 0.2f, _ => 0.05f,
        };

        private bool MatesStanding()
        {
            foreach (var m in Mates())
                if (m != null && m._state.Value == CustomerState.Drinking && !m._seated) return true;
            return false;
        }

        private int ExtraDrinks => _lifeEvent switch
        {
            LifeEvent.Birthday => 2, LifeEvent.BrokeUp => 2, LifeEvent.Engaged => 1, LifeEvent.Promotion => 1, LifeEvent.LostJob => -1, _ => 0,
        };

        public LifeEvent Life => _lifeEvent;
        private bool _hasDestination;
        private int _drinksHad;
        private int _regularId = -1;
        private float _worstMoodAtServe = 1f;
        private DrinkType _lastDrink = DrinkType.Lager;
        private bool _visitRecorded;
        private bool _doorChecked;
        private StaffWorker _doorman;
        private float _idCheckDoneAt;
        private string _pendingLine;
        private float _pendingAt;
        private float _nextChatAt;
        private float _talkedUntil;
        private Customer _mingleTarget;
        private float _mingleUntil;
        private readonly HashSet<ulong> _met = new();
        private float _bladder;
        private float _nextBladderCheck;
        [SerializeField, Tooltip("How fast they need the loo just from sitting with a drink (per second, ×(1 + drunk)).")]
        private float bladderPerSecond = 0.0025f;
        private int _toiletPhase;
        private float _toiletUntil;
        private float _tripStarted;
        private Transform _toilet;
        private bool _complainedNoLoo;
        private enum Activity { None, FruitMachine, Pool, WatchPool, DartsGame, WatchDarts, Show, Perform }
        private Activity _activity;
        private float _nextActivityAction;
        private int _activityCount;
        private int _activityLimit;
        private FruitMachine _machine;

        // Client-side visuals.
        private float _reactionUntil;
        private MaterialPropertyBlock _props;
        private Identity _identity;
        private (int seed, CustomerType type, int surname, bool regular) _identityKey = (int.MinValue, CustomerType.Local, 0, false);

        /// <summary>Every spawned customer (staff look for people waiting / causing trouble).</summary>
        public static readonly List<Customer> All = new();

        public CustomerState State => _state.Value;
        public DrinkType WantsDrink => _wants.Value;
        public bool IsTroublemaker => _state.Value == CustomerState.CausingTrouble;
        public bool IsSloshed => _drunk.Value >= sloshed;
        public float Drunkenness => _drunk.Value;
        public bool IsRegular => _regularName.Value.Length > 0;
        public string RegularName => _regularName.Value.ToString();
        public DrinkType Usual => _usual.Value;
        public int Visits => _visits.Value;
        public CustomerType Type => _type.Value;
        public int Seed => _seed.Value;
        public Characters.NpcModel Model => model;
        /// <summary>The draw Dress uses for this customer's look (the licence photo predicts from it without a model).</summary>
        public System.Random LookRandom() => new(_seed.Value * 31 + 7);
        public bool LooksOlder => _type.Value == CustomerType.Pensioner || Identity.Age >= 60;
        public Color TopColour { get { var t = Traits; var rng = new System.Random(_seed.Value); return t.Outfits[(rng.Next(t.Outfits.Length) + GroupSlot()) % t.Outfits.Length]; } }

        /// <summary>Where this one came in among their mates (0 = first): shifts their top so a group never matches.</summary>
        private int GroupSlot()
        {
            if (_groupId.Value == 0) return 0;
            int slot = 0;
            foreach (var c in All)
                if (c != null && c != this && c.IsSpawned && c.GroupId == _groupId.Value && c.NetworkObjectId < NetworkObjectId) slot++;
            return slot;
        }
        public int GroupId => _groupId.Value;
        // For SpeechLayout (client): the bubble, whether it's just chatter (not an order), when it started; the name tag.
        public GameObject SpeechRoot => speechRoot;
        public bool SpeechIsChatter => _reactionUntil > 0f && !WantsServing && _food.Value == Kitchen.DishType.None;
        public float SpeechStartedAt { get; private set; }
        public GameObject NameTagRoot => nameTagRoot;
        public GroupKind Group => _groupKind.Value;
        private CustomerTraits Traits => CustomerTypes.Traits(_type.Value);

        /// <summary>Name, age, licence and so on (the same on every machine).</summary>
        public Identity Identity
        {
            get
            {
                var key = (_seed.Value, _type.Value, _surnameSeed.Value, IsRegular);
                if (key != _identityKey)
                {
                    _identityKey = key;
                    _identity = Identity.For(_seed.Value, _type.Value, _surnameSeed.Value, canBeUnderage: !IsRegular && Progression.Has(Feature.IdChecks));
                }
                return _identity;
            }
        }

        /// <summary>The name people call them by (regulars keep the name the pub knows them by).</summary>
        public string DisplayName => IsRegular ? RegularName : Identity.FullName;

        /// <summary>Hair colour for a hair shade (pensioners go grey). Used for the head and the licence photo.</summary>
        public static Color HairColour(CustomerType type, int shade)
        {
            var hair = Identity.HairPalette[Mathf.Clamp(shade, 0, Identity.HairColours - 1)];
            return type == CustomerType.Pensioner ? Color.Lerp(hair, new Color(0.85f, 0.85f, 0.85f), 0.8f) : hair;
        }

        /// <summary>The people they came in with (same group), if still here.</summary>
        public IEnumerable<Customer> Mates()
        {
            if (_groupId.Value == 0) yield break;
            foreach (var c in All)
                if (c != this && c != null && c.IsSpawned && c._groupId.Value == _groupId.Value) yield return c;
        }

        private void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            _agent.enabled = false; // only the server paths; clients just follow the NetworkTransform
            _props = new MaterialPropertyBlock();
        }

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            _state.OnValueChanged += OnStateChanged;
            _wants.OnValueChanged += OnWantsChanged;
            _holding.OnValueChanged += OnHoldingChanged;
            _seed.OnValueChanged += OnLookChanged;
            _type.OnValueChanged += OnTypeChanged;
            _regularName.OnValueChanged += OnNameChanged;
            _pose.OnValueChanged += OnPoseChanged;
            StyleOverheads();
            ApplyLook();
            if (model != null && heldPint != null) model.Attach(heldPint.transform); // in the hand of whichever body is shown
            if (model != null && heldBottle != null) model.Attach(heldBottle.transform);
            if (model != null && heldHighball != null)
            {
                model.Attach(heldHighball.transform);
                var l = heldHighball.transform.Find("Liquid");
                if (l != null) _heldHighballLiquid = l.GetComponent<Renderer>();
            }
            if (model != null && heldCue != null) model.Attach(heldCue.transform);
            if (model != null && heldDart != null) model.Attach(heldDart.transform);
            if (model != null && heldKnife != null) model.Attach(heldKnife.transform);
            if (model != null && heldFork != null) model.AttachLeft(heldFork.transform);
            if (model != null && heldCashNote != null) model.AttachLeft(heldCashNote.transform);
            if (model != null && heldPhone != null) model.AttachLeft(heldPhone.transform);
            if (model != null && heldCueLeft != null) model.AttachLeft(heldCueLeft.transform);
            RefreshVisuals();

            if (IsServer)
            {
                _agent.enabled = true;
                if (!_agent.Warp(transform.position))
                    Debug.LogWarning("[Customer] Spawned off the NavMesh. Did the CustomerDirector build it (navMeshRoot set)?");
                _nextChatAt = Time.time + Random.Range(4f, 10f);
            }
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            _state.OnValueChanged -= OnStateChanged;
            _pose.OnValueChanged -= OnPoseChanged;
            _wants.OnValueChanged -= OnWantsChanged;
            _holding.OnValueChanged -= OnHoldingChanged;
            _seed.OnValueChanged -= OnLookChanged;
            _type.OnValueChanged -= OnTypeChanged;
            _regularName.OnValueChanged -= OnNameChanged;
            CustomerPanel.OnCustomerGone(this);
            if (IsServer)
            {
                RecordVisit(RegularsBook.VisitOutcome.Meh); // no-op if already recorded
                if (_director != null) _director.ServerOnCustomerGone(this);
            }
        }

        // ================================================================ server brain

        /// <summary>SERVER: called by the director right after spawning.</summary>
        public void ServerInit(CustomerDirector director, int seed, CustomerType type, RegularsBook.Regular regular,
            int groupId = 0, GroupKind group = GroupKind.None, int surnameSeed = 0)
        {
            _director = director;
            _type.Value = type;
            _groupId.Value = groupId;
            _groupKind.Value = groupId != 0 ? group : GroupKind.None;
            _surnameSeed.Value = surnameSeed;
            if (regular != null)
            {
                if (regular.seed != 0) seed = regular.seed; // same person, same face and licence every visit
                _regularId = regular.id;
                _usual.Value = (DrinkType)regular.favourite;
                _visits.Value = regular.visits;
                _regularName.Value = new FixedString32Bytes(regular.name.Length > 28 ? regular.name.Substring(0, 28) : regular.name);
            }
            _seed.Value = seed;

            var traits = Traits;
            var rng = new System.Random(seed);
            // Nicer room, the right sort of night and being a regular = more patient punters.
            float ambience = Atmosphere.Instance != null ? Atmosphere.Instance.Normalised : 0f;
            float patience = patienceSeconds * (0.7f + 0.6f * (float)rng.NextDouble()) * (1f + 0.4f * ambience)
                             * ThemeNights.PatienceMultiplier(Tonight) * traits.Patience * (IsRegular ? 1.3f : 1f);
            _patienceRate = 1f / patience;
            _priceTolerance = (0.95f + 0.4f * (float)rng.NextDouble()) * traits.PriceTolerance * (IsRegular ? 1.1f : 1f);

            // Everyone walks in in a slightly different mood; what's going on in their life shows.
            float mood = 0.55f + ((float)rng.NextDouble() - 0.5f) * 0.2f + (IsRegular ? 0.1f : 0f);
            _lifeEvent = LifeEvent.None;
            if (regular != null && regular.lifeEvent != 0 && DayClock.Instance != null && regular.eventUntilDay >= DayClock.Instance.Day)
            {
                _lifeEvent = (LifeEvent)regular.lifeEvent;
                if (LifeEvents.Celebrating(_lifeEvent)) { mood += 0.2f; _priceTolerance *= 1.15f; }
                if (LifeEvents.Down(_lifeEvent)) mood -= 0.15f;
                if (_lifeEvent == LifeEvent.LostJob) _priceTolerance *= 0.85f;
            }
            _mood.Value = Mathf.Clamp01(mood);
            _liked.Clear();
            _gripes.Clear();
        }

        public void ServerQueueAt(Vector3 position)
        {
            _state.Value = CustomerState.Queueing;
            MoveTo(position);
        }

        public void ServerGoToBar(Transform spot)
        {
            _state.Value = CustomerState.WalkingToBar;
            _faceDirection = spot.forward;
            MoveTo(spot.position);
        }

        private void Update()
        {
            if (IsServer && IsSpawned && _director != null) { ServerTick(); ServerSeatSnap(); ServerPoseTick(); ServerGlassDownTick(); }
            ClientTick();
        }

        /// <summary>
        /// SERVER: once a seated customer has walked up to their seat and stopped, put them exactly on it (the sit
        /// clips assume the root is on the seat transform) and park the agent; let go as soon as they move off.
        /// </summary>
        private void ServerSeatSnap()
        {
            bool want = _seated && _agent.enabled && _agent.isOnNavMesh
                        && (_state.Value == CustomerState.Drinking || _state.Value == CustomerState.WaitingAtTable)
                        && _mingleTarget == null && _activity == Activity.None && !_agent.pathPending
                        && _agent.velocity.sqrMagnitude < 0.04f
                        && new Vector2(_agent.nextPosition.x - _seatPosition.x, _agent.nextPosition.z - _seatPosition.z).sqrMagnitude < 0.9f * 0.9f;
            if (want && !_snapped)
            {
                _snapped = true;
                _agent.updatePosition = false;
                _seatKind.Value = _director.ServerSeatKind(this);
            }
            else if (!want && _snapped)
            {
                _snapped = false;
                _seatKind.Value = 0;
                if (_agent.enabled) _agent.updatePosition = true; // back to wherever the agent stopped
                return;
            }
            if (_snapped)
            {
                Vector3 face = _faceDirection;
                face.y = 0f;
                transform.SetPositionAndRotation(_seatPosition, face.sqrMagnitude > 0.001f ? Quaternion.LookRotation(face) : transform.rotation);
            }
        }

        private void ServerTick()
        {
            var clock = DayClock.Instance;
            bool closing = clock != null && !clock.IsServing;
            float dt = Time.deltaTime;
            float talkingSlowdown = Time.time < _talkedUntil ? 0.3f : 1f; // chatting to the bar staff passes the time

            // A reply in a conversation, said a moment after the other person spoke.
            if (_pendingAt > 0f && Time.time >= _pendingAt)
            {
                _pendingAt = 0f;
                if (_state.Value != CustomerState.Leaving) ReactRpc(_pendingLine);
            }

            switch (_state.Value)
            {
                case CustomerState.Arriving:
                    if (closing) { Leave(RegularsBook.VisitOutcome.Meh); break; }
                    if (!_doorChecked && TryStartIdCheck()) break;
                    if (!_director.ServerRequestPlace(this)) Leave(RegularsBook.VisitOutcome.Meh);
                    break;

                case CustomerState.IdCheck:
                    UpdateIdCheck(closing);
                    break;

                case CustomerState.Queueing:
                    if (closing) { Leave(RegularsBook.VisitOutcome.Meh); break; }
                    _patience.Value = Mathf.Max(0f, _patience.Value - _patienceRate * queuePatienceFactor * dt * TroubleStress() * talkingSlowdown);
                    if (_patience.Value <= 0f) StormOut();
                    break;

                case CustomerState.WalkingToBar:
                    if (closing) { Leave(RegularsBook.VisitOutcome.Meh); break; }
                    if (Arrived()) BeginOrdering();
                    break;

                case CustomerState.Ordering:
                    if (closing) { ReactRpc(Loc.T("Aw, closed already?")); Leave(RegularsBook.VisitOutcome.Meh); break; }
                    FaceTowards(_faceDirection);
                    _patience.Value = Mathf.Max(0f, _patience.Value - _patienceRate * dt * TroubleStress() * talkingSlowdown);
                    if (_patience.Value <= 0f) StormOut();
                    break;

                case CustomerState.WaitingAtTable:
                    if (closing) { ReactRpc(Loc.T("Never came, did it. Night.")); Leave(RegularsBook.VisitOutcome.Meh); break; }
                    if (Arrived()) FaceTowards(_faceDirection);
                    // Sitting down is comfier than queueing: they're more patient, more so once someone's taken the order.
                    _patience.Value = Mathf.Max(0f, _patience.Value - _patienceRate * dt * (_orderTaken ? 0.35f : 0.6f) * TroubleStress());
                    if (_patience.Value <= 0f)
                    {
                        ReactRpc(Loc.T("Sod it, I'll go to the bar myself."));
                        _orderTaken = false;
                        _wants.Value = DrinkType.None;
                        _director.ServerReleaseEverything(this);
                        _patience.Value = 0.7f;
                        _state.Value = CustomerState.Arriving;
                    }
                    break;

                case CustomerState.WalkingToSeat:
                    if (Arrived())
                    {
                        _state.Value = CustomerState.Drinking;
                        _drinkUntil = Time.time + Random.Range(drinkSeconds.x, drinkSeconds.y)
                                      * ThemeNights.DrinkTimeMultiplier(Tonight) * Traits.DrinkTime;
                    }
                    break;

                case CustomerState.Drinking:
                    if (_activity != Activity.None) UpdateActivity();
                    else if (_mingleTarget != null) UpdateMingle();
                    else if (Arrived()) FaceTowards(_faceDirection);

                    // A pint goes straight through you, and more so the more you've had. (Not in the first day:
                    // toilets come with day 2.)
                    if (Progression.Has(Feature.Toilets)) _bladder += dt * bladderPerSecond * (1f + _drunk.Value);
                    if (_bladder >= 0.75f && Progression.Has(Feature.Toilets) && _mingleTarget == null && _activity == Activity.None && Time.time >= _nextBladderCheck && clock != null && clock.Phase != PubPhase.ClosingUp)
                    {
                        _nextBladderCheck = Time.time + 8f;
                        if (_director.HasToilets) { StartToiletTrip(); break; }
                        if (_bladder >= 1.3f && !_complainedNoLoo)
                        {
                            _complainedNoLoo = true;
                            ServerAdjustMood(-0.15f, Loc.T("no toilets"), Loc.T("You've got no TOILETS?! I'm going in the alley..."));
                            _drinkUntil = Mathf.Min(_drinkUntil, Time.time + 4f); // and they won't stay long
                        }
                    }

                    if (Time.time >= _nextMoodTick) ServerMoodTick();

                    // Waiting for food or eating: the pint can wait.
                    ServerFoodTick();
                    if (FoodKeepsThemHere && (clock == null || clock.Phase != PubPhase.ClosingUp))
                        _drinkUntil = Mathf.Max(_drinkUntil, Time.time + 0.5f);

                    // At closing time they neck it.
                    if (Time.time >= _drinkUntil || (clock != null && clock.Phase == PubPhase.ClosingUp))
                    {
                        _mingleTarget = null;
                        EndActivity(goBackToSeat: false);
                        FinishDrink(closing);
                        break;
                    }
                    ServerChatTick();
                    break;

                case CustomerState.UsingToilet:
                    UpdateToiletTrip(clock);
                    break;

                case CustomerState.CausingTrouble:
                    if (clock != null && clock.Phase == PubPhase.ClosingUp)
                    {
                        PubLedger.Instance?.ServerRecordUnresolvedTrouble();
                        ReactRpc(Loc.T("Fine! I'm going! This place is RUBBISH!"));
                        Leave(RegularsBook.VisitOutcome.Ejected);
                        break;
                    }
                    if (Time.time >= _nextTroubleMove)
                    {
                        _nextTroubleMove = Time.time + Random.Range(4f, 8f);
                        MoveTo(_director.RandomPublicPoint());
                        ReactRpc(Shout(TroubleLines[Random.Range(0, TroubleLines.Length)]));
                    }
                    break;

                case CustomerState.Leaving:
                    if (Arrived()) NetworkObject.Despawn();
                    break;
            }
        }

        /// <summary>Patience drains faster while someone's kicking off in the pub.</summary>
        private float TroubleStress()
        {
            int trouble = 0;
            foreach (var c in All) if (c != this && c.IsTroublemaker) trouble++;
            return 1f + 0.5f * trouble;
        }

        // ---------------------------------------------------------------- the door

        /// <summary>If a bouncer is on the door, queue up to show them some ID first.</summary>
        private bool TryStartIdCheck()
        {
            _doorChecked = true;
            var staff = StaffManager.Instance;
            _doorman = staff != null ? staff.ServerFindDoorman() : null;
            if (_doorman == null) return false;

            _state.Value = CustomerState.IdCheck;
            _idCheckDoneAt = 0f;
            MoveTo(staff.DoorCheckPosition);
            return true;
        }

        private void UpdateIdCheck(bool closing)
        {
            if (closing) { Leave(RegularsBook.VisitOutcome.Meh); return; }
            if (_doorman == null || !_doorman.IsSpawned) { _state.Value = CustomerState.Arriving; return; }
            if (!Arrived()) return;

            FaceTowards(_doorman.transform.position - transform.position);
            if (_idCheckDoneAt <= 0f)
            {
                _idCheckDoneAt = Time.time + idCheckSeconds;
                _doorman.ServerSay(Loc.T("ID please."));
                ReactRpc(Identity.IsFake && Random.value < 0.5f ? Loc.T("*hands over ID, not making eye contact*") : Loc.T("*hands over ID*"));
                return;
            }
            if (Time.time < _idCheckDoneAt) return;

            bool admitted = _doorman.ServerJudgeId(Identity);
            if (admitted)
            {
                _doorman.ServerSay(IsRegular ? Loc.F("Evening, {0}.", DisplayName) : Loc.T("In you go."));
                _state.Value = CustomerState.Arriving; // carry on in to the bar
                return;
            }

            _doorman.ServerSay(Identity.IsFake ? Loc.T("Nice try. This is fake. Off you go.") : Loc.T("Not tonight, pal."));
            if (Identity.IsFake) DayClock.Instance?.ServerMoment(Moment.FakeIdBust, transform.position);
            ReactRpc(Identity.IsFake ? Loc.T("Aw, come ON! It's real!") : Loc.T("Seriously?!"));
            PubLedger.Instance?.ServerRecordRefusedAtDoor(Identity.IsUnderage);
            Leave(RegularsBook.VisitOutcome.Refused);
        }

        // ---------------------------------------------------------------- ordering

        private static readonly List<DrinkType> PouredNow = new();

        /// <summary>
        /// What they'll have, from what's on the taps (GDD M27). Regulars mostly have "the usual" if it's on. Otherwise
        /// every drink pouring gets a weight: their type's taste for its style (and tonight's theme), three times that
        /// for their favourite style, strength (the rowdier the crowd the stronger they like it; the rest want a
        /// session pint), price (dearer than they'll stand is a long shot, cheap is tempting) and a nudge to stick
        /// with what they're on. Nobody orders what the pub doesn't pour.
        /// </summary>
        private DrinkType PickDrink()
        {
            var poured = Drinks.Poured(PouredNow);
            if (_usual.Value != DrinkType.None && Random.value < 0.8f && poured.Contains(_usual.Value)) return _usual.Value;
            if (poured.Count == 0) return _usual.Value != DrinkType.None ? _usual.Value : DrinkType.Lager;
            if (poured.Count == 1) return poured[0];

            var ledger = PubLedger.Instance;
            var traits = Traits;
            float tolerance = EffectiveTolerance();
            float total = 0f;
            var weights = new float[poured.Count];
            for (int i = 0; i < poured.Count; i++)
            {
                var d = poured[i];
                var style = Drinks.StyleOf(d);
                float w = CustomerTypes.StyleWeight(_type.Value, Tonight, style) + 0.05f;
                if (style == Identity.Favourite) w *= 3f;
                w *= Mathf.Clamp(1f + (traits.Rowdiness - 0.3f) * (Drinks.Abv(d) - 4.5f) * 0.6f, 0.35f, 2f);
                if (ledger != null)
                {
                    float ratio = ledger.PriceRatio(d);
                    if (ratio > tolerance) w *= 0.15f;
                    else if (ratio < 0.9f) w *= 1.3f;
                }
                if (d == _lastDrink && _drinksHad > 0) w *= 1.6f;
                weights[i] = w;
                total += w;
            }
            float roll = Random.value * total;
            for (int i = 0; i < poured.Count; i++)
            {
                roll -= weights[i];
                if (roll <= 0f) return poured[i];
            }
            return poured[poured.Count - 1];
        }

        /// <summary>Waiting to be served, at the bar or (table service) in their seat.</summary>
        public bool WantsServing => (_state.Value == CustomerState.Ordering || _state.Value == CustomerState.WaitingAtTable) && _wants.Value != DrinkType.None;
        public bool IsWaitingAtTable => _state.Value == CustomerState.WaitingAtTable && _wants.Value != DrinkType.None;

        private bool _orderTaken;
        private bool _seated; // got a proper seat (not propping up the wall)

        /// <summary>SERVER: a waiter's come over and taken the order.</summary>
        public void ServerOrderTaken()
        {
            if (!IsServer || _state.Value != CustomerState.WaitingAtTable || _orderTaken) return;
            _orderTaken = true;
            _patience.Value = Mathf.Max(_patience.Value, 0.6f);
            ReactRpc(IsRegular && _wants.Value == _usual.Value ? Loc.F("The usual, ta. ({0})", Drinks.Name(_wants.Value)) : Loc.F("Pint of {0}, please.", Drinks.Name(_wants.Value)));
        }

        /// <summary>Another round, ordered from their seat (when there's a waiter on).</summary>
        private bool TryOrderAtTable()
        {
            DrinkType wants = PickDrink();
            var ledger = PubLedger.Instance;
            if (ledger != null && ledger.PriceRatio(wants) > EffectiveTolerance()) return false; // they'll go and grumble at the bar
            _orderTaken = false;
            _patience.Value = 1f;
            _wants.Value = wants;
            _state.Value = CustomerState.WaitingAtTable;
            MoveTo(_seatPosition); // back to their seat if they'd wandered off
            if (Random.value < 0.35f) ReactRpc(Random.value < 0.5f ? Loc.T("Can we get another over here?") : Loc.T("Same again when you're ready!"));
            return true;
        }

        private void BeginOrdering()
        {
            DrinkType wants = PickDrink();
            var ledger = PubLedger.Instance;
            if (ledger != null && ledger.PriceRatio(wants) > EffectiveTolerance())
            {
                ReactRpc(Loc.F("{0} for a {1}?! No chance.", Money.Format(ledger.PricePence(wants)), Drinks.Name(wants)));
                ledger.ServerRecordPricedOut();
                Leave(RegularsBook.VisitOutcome.PricedOut);
                return;
            }

            _patience.Value = 1f; // fresh round, fresh patience
            _state.Value = CustomerState.Ordering;
            _wants.Value = wants;
        }

        private static ThemeNight Tonight => EventSchedule.Instance != null ? EventSchedule.Instance.Tonight : ThemeNight.None;

        /// <summary>A well-loved pub can charge more before people balk.</summary>
        private float EffectiveTolerance()
        {
            float reputation = PubLedger.Instance != null ? PubLedger.Instance.Reputation : 1f;
            return _priceTolerance * (1f + 0.05f * reputation);
        }

        private void StormOut()
        {
            ReactRpc(Random.value < 0.5f ? Loc.T("Forget it, I'm off!") : Loc.T("Worst service in town!"));
            PubLedger.Instance?.ServerRecordWalkout();
            Leave(RegularsBook.VisitOutcome.WalkedOut);
        }

        /// <summary>Whatever's in their hand: the bottle for a bottled drink, otherwise the pint.</summary>
        private GameObject HandDrink => heldBottle != null && Drinks.IsBottled(_holding.Value) ? heldBottle
            : heldHighball != null && Drinks.IsMixed(_holding.Value) ? heldHighball : heldPint;

        private void FinishDrink(bool closing)
        {
            if (!Drinks.IsBottled(_holding.Value)) _director.ServerSpawnEmptyGlass(_glassDropPoint); // bottles go in the recycling
            DrinkType had = _holding.Value;
            _holding.Value = DrinkType.None;
            _drinksHad++;
            _bladder += Random.Range(0.45f, 0.65f) + _drunk.Value * 0.2f;
            var traits = Traits;
            // Stronger stuff gets them there faster (a 7% IPA is about 1.7 ordinary pints).
            _drunk.Value = Mathf.Min(1f, _drunk.Value + traits.DrunkPerPint * Drinks.Strength(had != DrinkType.None ? had : _lastDrink) * Random.Range(0.8f, 1.2f));

            if (!IsSloshed) _mood.Value = Mathf.Min(1f, _mood.Value + 0.03f); // a pint or two cheers anyone up

            // The more they've had, the more ends up on the floor.
            if (_drunk.Value > 0.35f && Random.value < 0.35f * _drunk.Value)
            {
                Vector2 off = Random.insideUnitCircle * 0.5f;
                _director.ServerSpawnSpill(transform.position + new Vector3(off.x, 0f, off.y));
            }

            // Had a few and the rowdy sort? They might kick off.
            if (!closing && IsSloshed && Progression.Has(Feature.Trouble) && Random.value < traits.Rowdiness * (_drunk.Value + 0.2f))
            {
                StartTrouble();
                return;
            }

            // Another round? Happier people (and regulars) are more likely to stay; groups go home together.
            bool fancyAnother = !closing && _drinksHad < traits.MaxDrinks + ExtraDrinks && _worstMoodAtServe > 0.3f && _mood.Value > 0.25f && !GroupHeadingHome()
                                && Random.value < 0.75f - 0.15f * _drinksHad + (IsRegular ? 0.15f : 0f) + (_groupId.Value != 0 ? 0.1f : 0f);
            if (fancyAnother)
            {
                // Waiter on? Stay put and order from the table.
                if (_seated && StaffManager.Instance != null && StaffManager.Instance.ServerHasWaiterOnShift() && TryOrderAtTable())
                    return;
                _director.ServerReleaseEverything(this);
                _patience.Value = 1f;
                _state.Value = CustomerState.Arriving; // back to the bar (or the queue)
                return;
            }

            Leave(_worstMoodAtServe > 0.4f ? RegularsBook.VisitOutcome.Happy : RegularsBook.VisitOutcome.Meh);
        }

        // ---------------------------------------------------------------- games (darts, fruit machine)

        private bool MaybeStartActivity()
        {
            if (TryStartShow()) return true; // tonight's show first
            if (TryStartPool()) return true;

            if (TryStartDarts()) return true;

            float fruit = _type.Value switch
            {
                CustomerType.Lad => 0.3f, CustomerType.Local => 0.25f, CustomerType.Pensioner => 0.2f,
                CustomerType.SportsFan => 0.2f, CustomerType.Student => 0.15f, _ => 0.1f,
            };
            if (Random.value < fruit)
            {
                var machine = FruitMachine.ServerFindFree(transform.position, 25f, this);
                if (machine != null && machine.ServerTryReserve(this, 45f))
                {
                    _activity = Activity.FruitMachine;
                    _machine = machine;
                    _activityCount = 0;
                    _activityLimit = Random.Range(3, 9);
                    _nextActivityAction = Time.time + 1.5f;
                    MoveTo(machine.PlayPosition);
                    return true;
                }
            }
            return false;
        }

        private void UpdateActivity()
        {
            if (_activity == Activity.Pool || _activity == Activity.WatchPool) { UpdatePool(); return; }
            if (_activity == Activity.DartsGame || _activity == Activity.WatchDarts) { UpdateDarts(); return; }
            if (_activity == Activity.Show) { UpdateShow(); return; }
            if (_activity == Activity.Perform) { UpdatePerform(); return; }
            if (!Arrived() || Time.time < _nextActivityAction) return;

            if (_activity == Activity.FruitMachine)
            {
                if (_machine == null || !_machine.IsSpawned || !_machine.IsInPub) { EndActivity(goBackToSeat: true); return; }
                FaceTowards(_machine.transform.position - transform.position);
                _nextActivityAction = Time.time + Random.Range(2.4f, 3.2f);
                int payout = _machine.ServerCustomerSpin();
                _activityCount++;
                if (payout >= 5000) { ReactRpc(Loc.T("JACKPOT!!! I'm RICH!")); EndActivity(goBackToSeat: true); return; }
                if (payout > 0) ReactRpc(Loc.F("Get in! {0}!", Money.Format(payout)));
                else if (Random.value < 0.25f) ReactRpc(Random.value < 0.5f ? Loc.T("Come ON...") : Loc.T("One more go..."));
                if (_activityCount >= _activityLimit) EndActivity(goBackToSeat: true);
            }
        }

        private void EndActivity(bool goBackToSeat)
        {
            if (_activity == Activity.None) return;
            if (_activity == Activity.Pool || _activity == Activity.WatchPool) EndPool();
            if (_activity == Activity.DartsGame || _activity == Activity.WatchDarts) EndDarts();
            if (_activity == Activity.Show || _activity == Activity.Perform) EndShows();
            if (_machine != null) _machine.ServerRelease(this);
            _machine = null;
            _activity = Activity.None;
            if (goBackToSeat) MoveTo(_seatPosition);
        }

        // ---------------------------------------------------------------- toilets

        private void StartToiletTrip()
        {
            _state.Value = CustomerState.UsingToilet;
            _tripStarted = Time.time;
            _toiletPhase = 0;
            _toilet = null;
            if (Random.value < 0.3f) ReactRpc(Random.value < 0.5f ? Loc.T("Back in a sec, need the loo.") : Loc.T("Breaking the seal..."));
            MoveTo(_director.ToiletQueuePosition(transform.position));
        }

        private void UpdateToiletTrip(DayClock clock)
        {
            if (clock != null && clock.Phase == PubPhase.ClosingUp)
            {
                if (_toiletPhase == 2) SetCubicleEngaged(false);
                if (_pose.Value == PoseWashHands) _pose.Value = PoseNone;
                _director.ServerReleaseToilet(this);
                Leave(RegularsBook.VisitOutcome.Meh);
                return;
            }

            switch (_toiletPhase)
            {
                case 0: // waiting for a free cubicle
                    if (Time.time < _toiletUntil) break;
                    _toiletUntil = Time.time + 1f;
                    if (_director.ServerTryTakeToilet(this, out _toilet))
                    {
                        _toiletPhase = 1;
                        MoveTo(_toilet.position);
                    }
                    else if (Time.time - _tripStarted > 75f)
                    {
                        ServerAdjustMood(-0.08f, Loc.T("queued for the loo"), Random.value < 0.5f ? Loc.T("I've been waiting AGES for the loo!") : Loc.T("You need more toilets in here."));
                        FinishToiletTrip(); // gave up
                    }
                    break;
                case 1: // walking into the cubicle
                    if (!Arrived()) break;
                    _toiletPhase = 2;
                    SetCubicleEngaged(true); // door shut
                    _toiletUntil = Time.time + Random.Range(6f, 12f);
                    break;
                case 2: // ...
                    if (_toilet != null) FaceTowards(_toilet.forward);
                    if (Time.time < _toiletUntil) break;
                    SetCubicleEngaged(false);
                    _director.ServerReleaseToilet(this);
                    _toiletPhase = 3;
                    MoveTo(_director.HandSinkPosition(transform.position));
                    break;
                case 3: // washing hands (mostly: the odd one skips it)
                    if (!Arrived()) break;
                    _toiletPhase = 4;
                    bool washes = Random.value < 0.85f;
                    _toiletUntil = Time.time + (washes ? Random.Range(3f, 5f) : 0.5f);
                    if (washes) _pose.Value = PoseWashHands;
                    break;
                case 4:
                    var basin = Building.HandBasin.NearestUsable(transform.position);
                    if (basin != null) FaceTowards(basin.StandSpot.forward);
                    if (Time.time >= _toiletUntil) FinishToiletTrip();
                    break;
            }
        }

        /// <summary>The cubicle they're in shuts its door while they're in there.</summary>
        private void SetCubicleEngaged(bool engaged)
        {
            var cubicle = _toilet != null ? _toilet.GetComponentInParent<Building.ToiletCubicle>() : null;
            if (cubicle != null) cubicle.ServerSetEngaged(engaged);
        }

        private void FinishToiletTrip()
        {
            if (_toiletPhase == 2) SetCubicleEngaged(false);
            if (_pose.Value == PoseWashHands) _pose.Value = PoseNone;
            _director.ServerReleaseToilet(this);
            _bladder = 0f;
            _drinkUntil += Time.time - _tripStarted; // the pint waited for them
            _state.Value = CustomerState.Drinking;
            MoveTo(_seatPosition);
        }

        private bool GroupHeadingHome()
        {
            foreach (var m in Mates()) if (m._state.Value == CustomerState.Leaving) return true;
            return false;
        }

        private void StartTrouble()
        {
            _mingleTarget = null;
            EndActivity(goBackToSeat: false);
            _director.ServerReleaseEverything(this);
            _state.Value = CustomerState.CausingTrouble;
            _nextTroubleMove = 0f;
            PubLedger.Instance?.ServerRecordTroubleStarted();
        }

        /// <summary>SERVER: shown the door (by a player or a bouncer).</summary>
        public void ServerEject(bool byBouncer)
        {
            if (!IsServer || _state.Value == CustomerState.Leaving) return;
            ReactRpc(byBouncer ? Loc.T("Alright, alright, I'm going!") : Loc.T("Get your hands off me! I'm going!"));
            PubLedger.Instance?.ServerRecordEjected();
            DayClock.Instance?.ServerMoment(Moment.ChuckedOut, transform.position);
            Gossip.Add(Loc.F("{0} got chucked out of here", FirstName));
            foreach (var c in All)
                if (c != this && c.IsSpawned && c._state.Value == CustomerState.Drinking && (c.transform.position - transform.position).sqrMagnitude < 36f)
                    c.ServerAdjustMood(0.04f, Loc.T("they deal with troublemakers")); // the room relaxes
            Leave(RegularsBook.VisitOutcome.Ejected);
        }

        private void CutOff()
        {
            ReactRpc(Loc.T("Cut me off?! Fine. *hic*"));
            PubLedger.Instance?.ServerRecordCutOff();
            Leave(RegularsBook.VisitOutcome.CutOff);
        }

        private void Leave(RegularsBook.VisitOutcome outcome)
        {
            MaybeWriteReview(outcome);
            RecordVisit(outcome);
            EndActivity(goBackToSeat: false);
            if (_holding.Value != DrinkType.None)
            {
                // Leaving mid-pint: they put the glass down where they are (a bottle just goes with them).
                if (!Drinks.IsBottled(_holding.Value)) _director.ServerSpawnEmptyGlass(transform.position + transform.forward * 0.35f + Vector3.up * 0.1f);
                _holding.Value = DrinkType.None;
            }
            _mingleTarget = null;
            _director.ServerReleaseEverything(this);
            _wants.Value = DrinkType.None;
            ServerCancelFood();
            _state.Value = CustomerState.Leaving;
            MoveTo(_director.ExitPosition);

            // Their mates drink up and follow them out (unless they were thrown out: then mates stay, sheepishly).
            if (outcome == RegularsBook.VisitOutcome.Happy || outcome == RegularsBook.VisitOutcome.Meh)
                foreach (var m in Mates())
                    if (m._state.Value == CustomerState.Drinking) m._drinkUntil = Mathf.Min(m._drinkUntil, Time.time + Random.Range(3f, 8f));
        }

        /// <summary>Regulars update their loyalty; happy strangers might become regulars; mates become friends.</summary>
        private void RecordVisit(RegularsBook.VisitOutcome outcome)
        {
            if (_visitRecorded) return;
            _visitRecorded = true;
            var book = RegularsBook.Instance;
            if (book == null) return;

            if (_regularId >= 0)
            {
                book.OnVisitEnded(_regularId, outcome);
                if (outcome == RegularsBook.VisitOutcome.Happy) PubLedger.Instance?.ServerRecordRegularHappy();
            }
            else if (outcome == RegularsBook.VisitOutcome.Happy && _drinksHad > 0 && !Identity.IsUnderage)
            {
                var recruited = book.MaybeRecruit(_type.Value, _lastDrink, _seed.Value, Identity.FullName, 0.15f + 0.1f * _drinksHad);
                if (recruited != null) _regularId = recruited.id;
            }

            // People who came in together (or got chatting) and are both regulars now know each other.
            if (_regularId >= 0)
            {
                foreach (var m in Mates()) if (m._regularId >= 0) book.ServerNoteFriends(_regularId, m._regularId);
                foreach (var c in All)
                    if (c != this && c._regularId >= 0 && _met.Contains(c.NetworkObjectId)) book.ServerNoteFriends(_regularId, c._regularId);
            }
        }

        // ---------------------------------------------------------------- mood + reviews (server)

        public string FirstName => DisplayName.Split(' ')[0];

        /// <summary>Every so often while they're drinking: the room rubs off on them.</summary>
        private void ServerMoodTick()
        {
            _nextMoodTick = Time.time + 15f;
            float ambience = Atmosphere.Instance != null ? Atmosphere.Instance.Normalised : 0.3f;
            float target = 0.3f + 0.55f * ambience;
            _mood.Value = Mathf.Clamp01(_mood.Value + (target - _mood.Value) * 0.12f);
            if (ambience > 0.65f) ServerAdjustMood(0f, Loc.T("lovely atmosphere"));
            else if (ambience < 0.2f) ServerAdjustMood(-0.02f, Loc.T("a bit grim inside"));

            foreach (var spill in Bar.Spill.All)
                if (spill != null && (spill.transform.position - transform.position).sqrMagnitude < 9f)
                {
                    ServerAdjustMood(-0.03f, Loc.T("beer all over the floor"));
                    break;
                }
            foreach (var c in All)
                if (c != null && c != this && c.IsTroublemaker && (c.transform.position - transform.position).sqrMagnitude < 64f)
                {
                    ServerAdjustMood(-0.05f, Loc.T("some idiot kicking off"));
                    break;
                }
            if (Tonight != ThemeNight.None && _mood.Value > 0.6f) ServerAdjustMood(0f, Loc.F("great {0} night", ThemeNights.Name(Tonight).ToLowerInvariant()));
        }

        /// <summary>On the way out: maybe tell the internet about it. Great and awful nights get written up most.</summary>
        private void MaybeWriteReview(RegularsBook.VisitOutcome outcome)
        {
            if (_reviewWritten || outcome == RegularsBook.VisitOutcome.Refused || Identity.IsUnderage) return;
            _reviewWritten = true;
            float mood = _mood.Value;
            float chance = 0.22f + Mathf.Abs(mood - 0.5f) * 0.7f;
            switch (outcome)
            {
                case RegularsBook.VisitOutcome.WalkedOut: _gripes.Insert(0, Loc.T("waited forever and gave up")); mood -= 0.3f; chance += 0.2f; break;
                case RegularsBook.VisitOutcome.PricedOut: _gripes.Insert(0, Loc.T("daylight robbery prices")); mood -= 0.2f; chance += 0.15f; break;
                case RegularsBook.VisitOutcome.CutOff: _gripes.Insert(0, Loc.T("refused to serve me")); mood -= 0.3f; break;
                case RegularsBook.VisitOutcome.Ejected: _gripes.Insert(0, Loc.T("heavy-handed staff")); mood -= 0.4f; break;
            }
            if (LifeEvents.Celebrating(_lifeEvent) && mood > 0.5f) _liked.Add(_lifeEvent == LifeEvent.Birthday ? Loc.T("had a great birthday here") : Loc.T("perfect for a celebration"));
            if (Random.value > chance) return;

            int stars = Mathf.Clamp(Mathf.RoundToInt(0.6f + Mathf.Clamp01(mood) * 4.8f), 1, 5);
            string text = ReviewWriter.Write(stars, _liked, _gripes);
            var clock = DayClock.Instance;
            var parts = DisplayName.Split(' ');
            string reviewer = parts.Length > 1 && parts[parts.Length - 1].Length > 0 ? $"{parts[0]} {parts[parts.Length - 1][0]}." : parts[0];
            PubLedger.Instance?.ServerAddReview(reviewer, stars, text, clock != null ? clock.Day : 0);
            if (stars <= 1) Gossip.Add(Loc.T("someone gave this place one star online"));
            else if (stars >= 5 && Random.value < 0.5f) Gossip.Add(Loc.T("this place got a five-star review"));
        }

        private bool _reviewWritten;

        // ---------------------------------------------------------------- chatting (server)

        /// <summary>SERVER: say something in a moment (a reply in a conversation).</summary>
        private void SayLater(string line, float delay)
        {
            _pendingLine = line;
            _pendingAt = Time.time + delay;
        }

        private void ServerChatTick()
        {
            if (_activity != Activity.None) return; // busy playing
            if (Time.time < _nextChatAt || Time.time < _talkedUntil || _pendingAt > 0f) return;
            _nextChatAt = Time.time + Random.Range(7f, 14f);
            if (Random.value < 0.3f) return; // a comfortable silence

            Customer partner = _mingleTarget;
            bool stranger = partner != null;
            if (partner == null) partner = NearestDrinker(4f, mates: true);
            if (partner == null && Random.value < 0.35f) { partner = NearestDrinker(2.4f, mates: false); stranger = partner != null; }
            if (partner == null)
            {
                if (!MaybeStartActivity()) MaybeStartMingle();
                return;
            }
            if (partner._pendingAt > 0f || Time.time < partner._talkedUntil) return; // they're busy

            bool couple = _groupKind.Value == GroupKind.Couple && partner._groupId.Value == _groupId.Value;
            float heat = (Traits.Rowdiness + partner.Traits.Rowdiness) * 0.5f + (couple ? 0.08f : 0f);
            // Rows: mostly the drunk and the rowdy, but a sober couple can bicker too.
            bool argue = (_drunk.Value > 0.35f && partner._drunk.Value > 0.25f && Random.value < heat * _drunk.Value * 1.4f)
                         || (couple && Random.value < 0.04f);
            if (Time.time < _calmedUntil || Time.time < partner._calmedUntil) argue = false; // the bouncer's had a word

            (string a, string b) = argue ? Chatter.PickArgument()
                : stranger && !_met.Contains(partner.NetworkObjectId) ? Chatter.PickIntroduction()
                : Chatter.PickChat(_type.Value, couple);
            if (!argue && !(stranger && !_met.Contains(partner.NetworkObjectId)) && Random.value < 0.25f && Gossip.TryChat(out var ga, out var gb))
                (a, b) = (ga, gb);
            if (argue)
            {
                ServerAdjustMood(-0.06f);
                partner.ServerAdjustMood(-0.06f);
                // A row in progress: a bouncer on shift will come over and calm it down.
                _arguingUntil = partner._arguingUntil = Time.time + 25f;
                _arguingWith = partner;
                partner._arguingWith = this;
            }
            if (stranger)
            {
                _met.Add(partner.NetworkObjectId);
                partner._met.Add(NetworkObjectId);
            }

            ReactRpc(argue ? Shout(a) : Chatter.Slur(a, _drunk.Value));
            partner.SayLater(argue ? Shout(b) : Chatter.Slur(b, partner._drunk.Value), 2.6f);
            partner._nextChatAt = Mathf.Max(partner._nextChatAt, Time.time + 6f);

            // A heated row between two sloshed people can boil over.
            if (argue && IsSloshed && Progression.Has(Feature.Trouble) && Random.value < Traits.Rowdiness * 0.5f) StartTrouble();
        }

        // ---------------------------------------------------------------- paying (server)

        /// <summary>
        /// SERVER: they hand over the money. With a till built it goes into the hand of whoever served them (a
        /// player rings it up with E at the till; staff walk over and ring it up); otherwise straight in.
        /// </summary>
        private void ServerPay(int pence, StaffWorker staff, ulong servedBy)
        {
            if (pence <= 0) return;
            ServerPulsePose(PosePay, 0.8f); // hands a note over (Pay_Cash)
            if (TillRegister.Any)
            {
                if (staff != null) { staff.ServerTakeCash(pence); return; }
                var nm = NetworkManager;
                if (servedBy != ulong.MaxValue && nm != null && nm.ConnectedClients.TryGetValue(servedBy, out var client) && client.PlayerObject != null)
                {
                    var avatar = client.PlayerObject.GetComponent<PlayerAvatar>();
                    if (avatar != null) { avatar.ServerAddCash(pence); return; }
                }
            }
            BarTill.Instance?.ServerDeposit(pence, transform.position + Vector3.up * 2f);
        }

        // ---------------------------------------------------------------- rows (server)

        private float _arguingUntil, _calmedUntil;
        private Customer _arguingWith;

        /// <summary>SERVER: in the middle of a row with someone (a bouncer will come and break it up).</summary>
        public bool IsArguing => Time.time < _arguingUntil && _state.Value == CustomerState.Drinking;

        /// <summary>SERVER: the bouncer's had a word. The row's over and they won't kick off again for a while.</summary>
        public void ServerCalmedDown()
        {
            if (!IsServer) return;
            string[] lines = { Loc.T("Alright, alright..."), Loc.T("He started it!"), Loc.T("Fine. Sorry."), Loc.T("We're just talking, mate!"), Loc.T("Yeah, OK.") };
            _arguingUntil = 0f;
            _calmedUntil = Time.time + 150f;
            ReactRpc(lines[Random.Range(0, lines.Length)]);
            var other = _arguingWith;
            _arguingWith = null;
            if (other != null && other.IsSpawned && other._arguingWith == this)
            {
                other._arguingUntil = 0f;
                other._calmedUntil = Time.time + 150f;
                other._arguingWith = null;
                other.SayLater(lines[Random.Range(0, lines.Length)], 1.8f);
            }
        }

        private Customer NearestDrinker(float range, bool mates)
        {
            Customer best = null;
            float bestDist = range;
            foreach (var c in All)
            {
                if (c == this || c == null || !c.IsSpawned || c._state.Value != CustomerState.Drinking) continue;
                bool isMate = _groupId.Value != 0 && c._groupId.Value == _groupId.Value;
                if (isMate != mates) continue;
                float d = Vector3.Distance(c.transform.position, transform.position);
                if (d < bestDist) { bestDist = d; best = c; }
            }
            return best;
        }

        /// <summary>Sociable types sometimes get up and wander over to talk to someone.</summary>
        private void MaybeStartMingle()
        {
            float chance = _type.Value switch
            {
                CustomerType.Student => 0.35f,
                CustomerType.Local => 0.3f,
                CustomerType.Lad => 0.3f,
                CustomerType.SportsFan => 0.25f,
                CustomerType.OfficeWorker => 0.15f,
                _ => 0.08f,
            } + _drunk.Value * 0.2f;
            if (Random.value > chance) return;

            var options = new List<Customer>();
            foreach (var c in All)
            {
                if (c == this || c == null || !c.IsSpawned || c._state.Value != CustomerState.Drinking || c._mingleTarget != null) continue;
                if (_groupId.Value != 0 && c._groupId.Value == _groupId.Value) continue;
                if (Vector3.Distance(c.transform.position, transform.position) > 14f) continue;
                options.Add(c);
            }
            if (options.Count == 0) return;

            _mingleTarget = options[Random.Range(0, options.Count)];
            _mingleUntil = Time.time + Random.Range(18f, 30f);
            _nextChatAt = Time.time + 1f;
            Vector3 toMe = transform.position - _mingleTarget.transform.position;
            toMe.y = 0f;
            Vector3 stand = _mingleTarget.transform.position + (toMe.sqrMagnitude > 0.01f ? toMe.normalized : Vector3.back) * 0.9f;
            MoveTo(NavMesh.SamplePosition(stand, out var hit, 1f, NavMesh.AllAreas) ? hit.position : stand);
        }

        private void UpdateMingle()
        {
            if (_mingleTarget == null || !_mingleTarget.IsSpawned || _mingleTarget._state.Value != CustomerState.Drinking
                || Time.time >= _mingleUntil)
            {
                _mingleTarget = null;
                MoveTo(_seatPosition); // back to my seat
                return;
            }
            if (Arrived()) FaceTowards(_mingleTarget.transform.position - transform.position);
        }

        /// <summary>You asked them to leave: right call for troublemakers and kids, rude for anyone else.</summary>
        private void ServerAskedToLeave()
        {
            if (IsTroublemaker) { ServerEject(byBouncer: false); return; }
            var ledger = PubLedger.Instance;
            if (Identity.IsUnderage)
            {
                ReactRpc(Loc.T("Aw man... how did you know?"));
                ledger?.ServerRecordRefusedUnderage();
                if (Identity.IsFake) DayClock.Instance?.ServerMoment(Moment.FakeIdBust, transform.position);
            }
            else if (IsSloshed)
            {
                ReactRpc(Loc.T("Fine. I know when I'm not wanted. *hic*"));
                ledger?.ServerRecordCutOff();
            }
            else
            {
                ReactRpc(Loc.T("What?! What've I done?! I'm never coming back here!"));
                ledger?.ServerRecordWronglyRefused();
            }
            Leave(RegularsBook.VisitOutcome.Refused);
        }

        // ================================================================ players (IInteractable / ITalkable)

        public string GetPrompt(PlayerInteractor interactor)
        {
            if (!IsSpawned) return null;
            if (_state.Value == CustomerState.CausingTrouble) return Loc.T("Chuck them out");
            if (PromptFood(interactor, out string foodPrompt)) return foodPrompt;
            if (!WantsServing) return null;

            var glass = interactor.Held != null ? interactor.Held.GetComponent<PintGlass>() : null;
            if (glass != null) return $"Serve {glass.Describe()}";
            var heldBottle = interactor.Held != null ? interactor.Held.GetComponent<BeerBottle>() : null;
            if (heldBottle != null) return Loc.F("Serve {0}", heldBottle.Describe());
            if (IsSloshed) return Loc.T("Cut them off (they've had enough)");
            return null;
        }

        public void Interact(PlayerInteractor interactor)
        {
            if (_state.Value == CustomerState.CausingTrouble) { ChuckOutRpc(); return; }
            if (InteractFood(interactor)) return;
            var glass = interactor.Held != null ? interactor.Held.GetComponent<PintGlass>() : null;
            var bottle = interactor.Held != null ? interactor.Held.GetComponent<BeerBottle>() : null;
            if (glass != null) ServeRpc(glass.NetworkObject);
            else if (bottle != null) ServeBottleRpc(bottle.NetworkObject);
            else if (IsSloshed) CutOffRpc();
        }

        public string GetTalkPrompt(PlayerInteractor interactor) =>
            IsSpawned && _state.Value != CustomerState.Leaving ? Loc.F("Talk to {0}", DisplayName) : null;

        public void Talk(PlayerInteractor interactor) => CustomerPanel.Open(this);

        [Rpc(SendTo.Server)]
        private void ChuckOutRpc()
        {
            if (_state.Value == CustomerState.CausingTrouble) ServerEject(byBouncer: false);
        }

        [Rpc(SendTo.Server)]
        private void CutOffRpc()
        {
            if (_state.Value == CustomerState.Ordering && IsSloshed) CutOff();
        }

        [Rpc(SendTo.Server)]
        private void ServeRpc(NetworkObjectReference glassRef, RpcParams rpcParams = default)
        {
            if (!WantsServing) return;
            if (!glassRef.TryGet(out NetworkObject glassObject)) return;
            var glass = glassObject.GetComponent<PintGlass>();
            if (glass == null) return;

            // Validate: the sender really is holding it, and it's actually here.
            if (glass.Grabbable.HolderId != rpcParams.Receive.SenderClientId) return;
            if (Vector3.Distance(glass.transform.position, transform.position) > serveRange) return;

            DrinkType wanted = _wants.Value;
            string refusal = null;
            if (glass.IsEmpty) refusal = Loc.T("It's empty, mate.");
            else if (glass.IsDirty) refusal = Loc.T("This glass is FILTHY! Someone's drunk out of it!");
            else if (glass.Drink == DrinkType.Slops) refusal = Loc.T("What on earth is THAT?");
            bool mixedOrder = Drinks.IsMixed(wanted);
            string grumble = null;
            if (refusal == null && mixedOrder && glass.Drink != wanted)
            {
                // Mixed drinks: right spirit, shots and mixer but the wrong bits on top is near enough (they grumble).
                var want = Drinks.MixOf(wanted);
                var got = glass.Mix;
                if (got.SameDrink(want) && glass.Drink != DrinkType.Slops)
                {
                    var missing = want.Garnish & ~got.Garnish;
                    grumble = missing != Garnish.None
                        ? Loc.F("No {0}? Go on then.", Spirits.Name(FirstGarnish(missing)).ToLowerInvariant())
                        : Loc.T("Bit fancy, but alright.");
                }
                else refusal = got.Spirit != want.Spirit && got.Spirit != SpiritKind.None
                    ? Loc.F("That's {0}! I asked for {1}.", Spirits.Name(got.Spirit).ToLowerInvariant(), Drinks.NameInText(wanted))
                    : Loc.F("That's not a {0}!", Drinks.Name(wanted));
            }
            else if (refusal == null && glass.Drink != wanted) refusal = Loc.F("I asked for {0}!", Drinks.Name(wanted));
            else if (refusal == null && !mixedOrder && glass.Fill < 0.6f) refusal = Loc.T("Half a pint? Top it up!");
            else if (refusal == null && mixedOrder && glass.Mix.Mixer != MixerKind.None && glass.Fill < Spirits.MixerFill - 0.05f) refusal = Loc.T("Top it up, it's half empty!");

            if (refusal != null)
            {
                _patience.Value = Mathf.Max(0.05f, _patience.Value - refusePenalty);
                ServerAdjustMood(-0.05f, glass.IsDirty ? Loc.T("tried to give me a dirty glass") : null);
                ReactRpc(refusal);
                return;
            }

            if (grumble != null) { ServerAdjustMood(-0.03f, null); ReactRpc(grumble); }
            float fill = mixedOrder ? 1f : glass.Fill;
            glassObject.Despawn(); // it's theirs now; the empty comes back later
            ServerCompleteServe(wanted, fill, null, rpcParams.Receive.SenderClientId);
        }

        private static Garnish FirstGarnish(Garnish g)
        {
            foreach (var one in Spirits.Garnishes) if ((g & one) != 0) return one;
            return Garnish.None;
        }

        [Rpc(SendTo.Server)]
        private void ServeBottleRpc(NetworkObjectReference bottleRef, RpcParams rpcParams = default)
        {
            if (!WantsServing || !bottleRef.TryGet(out NetworkObject obj) || !obj.TryGetComponent(out BeerBottle bottle)) return;
            if (bottle.Grabbable.HolderId != rpcParams.Receive.SenderClientId) return;
            if (Vector3.Distance(bottle.transform.position, transform.position) > serveRange) return;
            DrinkType wanted = _wants.Value;
            if (bottle.Drink != wanted)
            {
                _patience.Value = Mathf.Max(0.05f, _patience.Value - refusePenalty);
                ReactRpc(Loc.F("I asked for {0}!", Drinks.Name(wanted)));
                return;
            }
            obj.Despawn(); // theirs now (the empty goes in the recycling, no glass to wash)
            ServerCompleteServe(wanted, 1f, null, rpcParams.Receive.SenderClientId);
        }

        /// <summary>SERVER: a member of staff hands over a pint they poured.</summary>
        public bool ServerServeByStaff(DrinkType drink, float fill, StaffWorker staff)
        {
            if (!IsServer || !WantsServing || drink != _wants.Value) return false;
            if (fill < 0.6f) { ReactRpc(Loc.T("That's barely half a pint!")); return false; }
            ServerCompleteServe(drink, fill, staff);
            return true;
        }

        /// <summary>SERVER: take payment, then go and sit down with the drink (near their mates if they can).</summary>
        private void ServerCompleteServe(DrinkType wanted, float fill, StaffWorker staff, ulong servedBy = ulong.MaxValue)
        {
            DayClock.Instance?.ServerReach(Milestone.FirstServe);
            var ledger = PubLedger.Instance;
            var traits = Traits;
            int price = ledger != null ? ledger.PricePence(wanted) : Drinks.PricePence(wanted);
            bool feelsCheap = ledger == null || ledger.PriceRatio(wanted) <= EffectiveTolerance() * 0.85f;
            int paid, tip = 0;
            bool shortPint = fill < 0.95f;
            string line;
            if (!shortPint)
            {
                paid = price;
                // Quick, full, fairly-priced pints earn tips: the happier they were, the likelier.
                float bonus = (staff != null ? staff.CharmTipBonus : 0f) + ThemeNights.TipBonus(Tonight)
                              + (Atmosphere.Instance != null ? Atmosphere.Instance.Normalised * 0.1f : 0f);
                if (LifeEvents.Celebrating(_lifeEvent)) bonus += 0.2f;
                float chance = (0.15f + 0.35f * _patience.Value + bonus) * traits.Tips * (IsRegular ? 1.5f : 1f) * (0.6f + 0.8f * _mood.Value);
                if (feelsCheap && Random.value < chance)
                {
                    tip = Mathf.Max(10, Mathf.RoundToInt(price * 0.1f * traits.Tips / 10f) * 10);
                    line = IsRegular ? Loc.T("Lovely, cheers. Keep the change.") : Loc.T("Lovely pint! Keep the change.");
                }
                else line = feelsCheap ? (IsRegular && wanted == _usual.Value ? Loc.T("The usual, perfect.") : Loc.T("Cheers!")) : Loc.T("Pricey, but cheers.");
            }
            else
            {
                paid = Mathf.RoundToInt(price * fill / 10f) * 10;
                line = Loc.T("Bit short, that...");
            }

            int skimmed = staff != null ? staff.ServerMaybeSkim(paid + tip) : 0;
            ServerPay(paid + tip - skimmed, staff, servedBy);
            ledger?.ServerRecordSale(paid, tip, shortPint);
            if (skimmed > 0) ledger?.ServerRecordSkimmed(skimmed);
            if (Identity.IsUnderage) ledger?.ServerRecordUnderageServed(); // you'd better hope licensing don't find out
            ReactRpc($"{line}  (+{Money.Format(paid + tip)})");

            _worstMoodAtServe = Mathf.Min(_worstMoodAtServe, shortPint ? _patience.Value * 0.6f : _patience.Value);
            // How the service felt.
            if (_patience.Value > 0.65f) ServerAdjustMood(0.06f, staff == null ? Loc.T("the landlord's quick at the bar") : Loc.T("quick service"));
            else if (_patience.Value < 0.3f) ServerAdjustMood(-0.12f, Loc.T("waited ages to get served"));
            if (shortPint) ServerAdjustMood(-0.08f, Loc.T("short-changed on pints"));
            if (feelsCheap) ServerAdjustMood(0.02f, Loc.T("fair prices"));
            else ServerAdjustMood(-0.05f, Loc.T("pricey pints"));
            _lastDrink = wanted;
            bool atTable = _state.Value == CustomerState.WaitingAtTable;
            _wants.Value = DrinkType.None;
            _holding.Value = wanted;
            _orderTaken = false;
            _director.ServerReleaseBarSpot(this);

            if (atTable)
            {
                // Table service: they stay in their seat and get on with it.
                _state.Value = CustomerState.Drinking;
                _drinkUntil = Time.time + Random.Range(drinkSeconds.x, drinkSeconds.y) * ThemeNights.DrinkTimeMultiplier(Tonight) * Traits.DrinkTime;
                ServerMaybeOrderFood();
                return;
            }

            // Not everyone wants a seat: some stand about with their mates or by the bar.
            bool stand = Random.value < StandChance || MatesStanding();
            Vector3 seat = default, face = default, glassDrop = default;
            bool placed = false;
            _seated = false;
            if (!stand && _director.ServerTakeSeat(this, out seat, out face, out glassDrop))
            {
                _seated = placed = true;
            }
            else if (_director.ServerTakeStandingSpot(this, out seat, out face))
            {
                placed = true;
                glassDrop = seat + face.normalized * 0.35f + Vector3.up * 0.1f; // the empty ends up by their feet
            }
            else if (stand && _director.ServerTakeSeat(this, out seat, out face, out glassDrop))
            {
                _seated = placed = true; // nowhere to stand: sit down after all
            }

            if (placed)
            {
                _faceDirection = face;
                _glassDropPoint = glassDrop;
            }
            else
            {
                // No seat: prop up the wall and leave the glass on the floor.
                seat = _director.StandingPosition();
                _faceDirection = Vector3.forward;
                _glassDropPoint = seat + Vector3.up * 0.1f + transform.forward * 0.4f;
            }

            _seatPosition = seat;
            _state.Value = CustomerState.WalkingToSeat;
            MoveTo(seat);
            ServerMaybeOrderFood(); // ordered at the bar with the drink, brought to the table
        }

        private void MoveTo(Vector3 position)
        {
            if (!_agent.enabled || !_agent.isOnNavMesh) return;
            _agent.SetDestination(position);
            _hasDestination = true;
        }

        private bool Arrived()
        {
            if (!_hasDestination || !_agent.enabled || !_agent.isOnNavMesh) return true;
            if (_agent.pathPending) return false;
            return _agent.remainingDistance <= _agent.stoppingDistance + 0.2f;
        }

        private void FaceTowards(Vector3 direction)
        {
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.001f) return;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(direction), 6f * Time.deltaTime);
        }

        private static string Shout(string line) => $"<color=#ff6b5a>{line}</color>";

        // ================================================================ visuals (everyone)

        [Rpc(SendTo.Everyone)]
        private void ReactRpc(string line)
        {
            if (speech != null) speech.text = line;
            if (_bubblePop != null && _bubblePop.isActiveAndEnabled) _bubblePop.Replay();
            // They say something out loud (a line of pub chatter in their own voice; louder when they've had a few).
            Sfx.Voice(transform, Characters.NpcNames.IsFemale(DisplayName), Sfx.PitchFor(DisplayName), IsSloshed ? 0.7f : 0.55f);
            _reactionUntil = Time.time + Mathf.Clamp(1.5f + line.Length * 0.045f, 2.5f, 6f);
            SpeechStartedAt = Time.time;
            RefreshVisuals();
        }

        private Kitchen.DishType _shownFood;

        // ---------------------------------------------------------------- order highlight (local player only)

        private readonly List<Renderer> _orderOutline = new();
        private bool _orderOutlineBuilt;

        /// <summary>
        /// Your screen only (Player.OrderHighlight): an outline round them while you carry what they ordered. The
        /// outline copies are made the first time and just switched on and off after that.
        /// </summary>
        public void SetOrderHighlight(bool on, Material outline, Color colour, float width)
        {
            if (on && !_orderOutlineBuilt && outline != null)
            {
                _orderOutlineBuilt = true;
                var source = new List<Renderer>();
                var root = model != null ? model.transform : transform;
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                    if (r.name != "Outline" && (r is SkinnedMeshRenderer || r is MeshRenderer) && r.GetComponentInParent<Canvas>() == null) source.Add(r);
                Player.PlayerOutline.AddTo(source, outline, colour, width);
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                    if (r.name == "Outline") _orderOutline.Add(r);
            }
            foreach (var r in _orderOutline) if (r != null) r.enabled = on;
        }

        private void ClientTick()
        {
            if (_food.Value != _shownFood) RefreshVisuals(); // ordered / got their food: update the label
            if (_reactionUntil > 0f && Time.time >= _reactionUntil)
            {
                _reactionUntil = 0f;
                RefreshVisuals();
            }

            ClientFoodVisuals();
            ClientPoolVisuals();
            bool waitingForFood = _food.Value != Kitchen.DishType.None;
            bool waiting = _state.Value == CustomerState.Queueing || _state.Value == CustomerState.Ordering || _state.Value == CustomerState.WaitingAtTable;
            if (patienceRoot != null && waitingForFood && !waiting && !patienceRoot.activeSelf) patienceRoot.SetActive(true);
            if (patienceRoot != null && !waitingForFood && !waiting && patienceRoot.activeSelf) patienceRoot.SetActive(false);
            if ((waiting || waitingForFood) && patienceFill != null)
            {
                float p = waiting ? _patience.Value : FoodPatienceLeft;
                patienceFill.localScale = new Vector3(p, 1f, 1f);
                if (patienceImage != null)
                    patienceImage.color = p > 0.5f ? Color.Lerp(Color.yellow, Color.green, (p - 0.5f) * 2f) : Color.Lerp(Color.red, Color.yellow, p * 2f);
            }

            if (model != null)
            {
                bool seated = _seatKind.Value != 0;
                // (No pint in hand while they're playing a game: it's on the side.)
                bool inHand = _holding.Value != DrinkType.None && !HandsBusy && !GlassPutDown;
                model.SetState(inHand, seated, _seatKind.Value == 2, false, sips: true);
                model.Mood = _mood.Value;
                model.Drunk = _drunk.Value;
                model.Talking = speechRoot != null && speechRoot.activeSelf && _reactionUntil > 0f;
                // How they walk, wait and sit: legless, desperate for the loo, tucking into their dinner.
                bool eating = seated && IsEating;
                model.SetWalkStyle(_drunk.Value >= 0.65f || IsTroublemaker ? "Drunk_Walk" : null);
                model.SetStandStyle(StandStyle());
                bool onPhone = _standStyle == "Check_Phone";
                if (heldPhone != null && heldPhone.activeSelf != onPhone) heldPhone.SetActive(onPhone);
                model.SetSitStyle(eating ? "Sit_Eat" : null);
                if (heldKnife != null && heldKnife.activeSelf != eating) heldKnife.SetActive(eating);
                if (heldFork != null && heldFork.activeSelf != eating) heldFork.SetActive(eating);
                bool paying = _pose.Value == PosePay;
                if (heldCashNote != null && heldCashNote.activeSelf != paying) heldCashNote.SetActive(paying);
            }

            // Drunk sway (troublemakers lurch about even more).
            if (visualRoot != null)
            {
                float drunk = _drunk.Value + (IsTroublemaker ? 0.4f : 0f);
                float t = Time.time + _seed.Value % 100;
                visualRoot.localRotation = Quaternion.Euler(Mathf.Sin(t * 1.3f) * drunk * 6f, 0f, Mathf.Sin(t * 1.7f) * drunk * 10f);
            }
        }

        private void OnStateChanged(CustomerState previous, CustomerState current)
        {
            RefreshVisuals();
            if (current == CustomerState.CausingTrouble && previous != CustomerState.CausingTrouble)
                PubAlerts.Raise(Loc.F("Trouble! {0} is kicking off", DisplayName), AlertKind.Danger);
        }

        /// <summary>How much longer they'll wait (1 = just arrived, 0 = storming out).</summary>
        public float Patience => _patience.Value;
        private void OnWantsChanged(DrinkType previous, DrinkType current) => RefreshVisuals();
        private void OnHoldingChanged(DrinkType previous, DrinkType current)
        {
            if (IsServer && previous == DrinkType.None && current != DrinkType.None) ServerMaybeClink();
            // A pint handed over: the clink of the glass leaving the bar.
            if (previous == DrinkType.None && current != DrinkType.None) Sfx.At(Sfx.GlassPickup, transform.position + Vector3.up * 1.1f, 0.5f, 0.08f, 14f);
            RefreshVisuals();
        }

        private string _standStyle;

        /// <summary>
        /// How they stand while idle: waiting for the loo; leaning on the bar while they wait to be served; swaying
        /// when they're sloshed; on their phone if they're drinking on their own (some people, not all).
        /// </summary>
        private string StandStyle()
        {
            string style = null;
            if (_state.Value == CustomerState.UsingToilet) style = "Toilet_Wait";
            else if (_seatKind.Value == 0 && _activity == Activity.None && model != null)
            {
                if (_state.Value == CustomerState.Ordering && model.HasClip("Lean_Bar")) style = "Lean_Bar";
                else if (_drunk.Value >= 0.6f && model.HasClip("Drunk_Idle")) style = "Drunk_Idle";
                else if (_state.Value == CustomerState.Drinking && GroupId == 0 && (_seed.Value & 0x7fffffff) % 5 < 2 && model.HasClip("Check_Phone"))
                    style = "Check_Phone";
            }
            _standStyle = style;
            return style;
        }

        private PopIn _bubblePop;
        private bool _overheadsStyled;

        /// <summary>Rounded speech bubble that fits the words (with a pop), and a rounded patience bar.</summary>
        private void StyleOverheads()
        {
            if (_overheadsStyled) return;
            _overheadsStyled = true;
            if (speech != null)
            {
                var oldBackground = speech.transform.parent != null ? speech.transform.parent.Find("Background") : null;
                _bubblePop = WorldUi.StyleBubble(speech, oldBackground != null ? oldBackground.gameObject : null);
            }
            if (patienceRoot != null)
            {
                var bg = patienceRoot.transform.Find("Background");
                WorldUi.StyleBar(bg != null ? bg.GetComponent<Image>() : null, patienceImage);
            }
        }

        private void OnPoseChanged(byte previous, byte current)
        {
            Vector3 head = transform.position + Vector3.up * 1.5f;
            if (current == PosePay) Sfx.At(Sfx.CashNote, head - Vector3.up * 0.35f, 0.6f, 0.1f, 12f);
            // A cheer or a groan: one per little crowd (everyone round the telly reacting at once is one roar).
            else if (current == PoseCheer) Sfx.At(Sfx.CrowdCheer, head, 0.75f, 0.1f, 28f, 1.2f);
            else if (current == PoseGroan) Sfx.At(Sfx.CrowdGroan, head, 0.7f, 0.1f, 28f, 1.2f);
            else if (current == PoseWashHands) Sfx.At(Sfx.WaterLoop, head - Vector3.up * 0.6f, 0.4f, 0.05f, 10f);
            else if (current == PoseClink) Sfx.At(Sfx.GlassCheers, head - Vector3.up * 0.2f, 0.6f, 0.06f, 14f, 1.0f);
            RefreshVisuals();
        }
        private void OnLookChanged(int previous, int current) => ApplyLook();
        private void OnTypeChanged(CustomerType previous, CustomerType current) => ApplyLook();
        private void OnNameChanged(FixedString32Bytes previous, FixedString32Bytes current) { ApplyLook(); RefreshVisuals(); }

        private void RefreshVisuals()
        {
            bool reacting = _reactionUntil > 0f;
            bool ordering = WantsServing;
            bool waitingFood = _food.Value != Kitchen.DishType.None;
            _shownFood = _food.Value;

            if (speechRoot != null) speechRoot.SetActive(reacting || ordering || waitingFood);
            if (!reacting && ordering && speech != null)
            {
                string drink = Drinks.Name(_wants.Value);
                speech.text = IsRegular && _wants.Value == _usual.Value ? Loc.F("The usual, please! ({0})", drink)
                    : IsSloshed ? Loc.F("Pinta {0}... *hic*", drink)
                    : Loc.F("Pint of {0}, please!", drink);
            }
            else if (!reacting && waitingFood && speech != null)
                speech.text = Loc.F("Waiting for: {0}", Kitchen.Dishes.Name(_food.Value)); // so you know whose plate is whose

            if (patienceRoot != null)
                patienceRoot.SetActive(_state.Value == CustomerState.Queueing || _state.Value == CustomerState.Ordering || _state.Value == CustomerState.WaitingAtTable);

            bool holding = _holding.Value != DrinkType.None;
            bool bottle = holding && heldBottle != null && Drinks.IsBottled(_holding.Value);
            bool tall = holding && heldHighball != null && Drinks.IsMixed(_holding.Value);
            bool inHand = holding && !HandsBusy && !GlassPutDown; // a cue or a dart in their hand, or it's on the side
            bool pint = inHand && !bottle && !tall;
            if (heldPint != null && heldPint.activeSelf != pint) heldPint.SetActive(pint);
            if (heldBottle != null && heldBottle.activeSelf != (inHand && bottle)) heldBottle.SetActive(inHand && bottle);
            if (heldHighball != null && heldHighball.activeSelf != (inHand && tall))
            {
                heldHighball.SetActive(inHand && tall);
                if (tall && _heldHighballLiquid != null)
                {
                    _heldHighballLiquid.GetPropertyBlock(_props);
                    _props.SetColor("_BaseColor", Drinks.LiquidColour(_holding.Value));
                    _heldHighballLiquid.SetPropertyBlock(_props);
                }
            }
            if (holding && !bottle && !tall && heldPintRenderer != null)
            {
                heldPintRenderer.GetPropertyBlock(_props);
                _props.SetColor("_BaseColor", Drinks.LiquidColour(_holding.Value));
                heldPintRenderer.SetPropertyBlock(_props);
            }

            // (The name tag shows only while you look at them: SpeechLayout.)
            if (nameTag != null && IsRegular) nameTag.text = _regularName.Value.ToString();
        }

        private void ApplyLook()
        {
            var traits = Traits;
            var rng = new System.Random(_seed.Value);
            if (model != null && model.HasModel)
            {
                var id = Identity;
                model.Show(Characters.NpcNames.IsFemale(DisplayName));
                bool casual = _type.Value is CustomerType.Lad or CustomerType.Student or CustomerType.SportsFan;
                int topRoll = rng.Next(traits.Outfits.Length);
                Color top = traits.Outfits[(topRoll + GroupSlot()) % traits.Outfits.Length]; // mates never wear the same top
                // Hats and glasses by type (their own random, so the hair/face draw the licence photo copies doesn't move).
                var extra = new System.Random(_seed.Value * 13 + 5);
                string hat = null;
                float hatChance = _type.Value switch
                {
                    CustomerType.Pensioner => 0.35f, CustomerType.Lad => 0.25f, CustomerType.SportsFan => 0.3f,
                    CustomerType.Student => 0.2f, CustomerType.Local => 0.15f, _ => 0.04f,
                };
                if (extra.NextDouble() < hatChance)
                    hat = _type.Value switch
                    {
                        CustomerType.Pensioner or CustomerType.Local => extra.Next(4) == 0 ? "Beanie" : "FlatCap",
                        CustomerType.Lad or CustomerType.SportsFan => extra.Next(3) == 0 ? "Beanie" : "Cap",
                        _ => extra.Next(2) == 0 ? "Beanie" : "Cap",
                    };
                Color[] hatColours = { new(0.15f, 0.15f, 0.18f), new(0.35f, 0.25f, 0.15f), new(0.12f, 0.2f, 0.4f), new(0.5f, 0.12f, 0.12f), new(0.25f, 0.3f, 0.22f), new(0.6f, 0.58f, 0.52f) };
                Color hatColour = hatColours[extra.Next(hatColours.Length)];
                float glassesChance = LooksOlder ? 0.5f : _type.Value == CustomerType.OfficeWorker ? 0.3f : _type.Value == CustomerType.Student ? 0.2f : 0.1f;
                string glasses = extra.NextDouble() < glassesChance ? (extra.Next(2) == 0 ? "Round" : "Square") : null;
                bool skirt = !casual && extra.Next(4) == 0;
                model.Dress(LookRandom(), Characters.NpcOutfit.Customer, HairColour(_type.Value, id.HairShade), top,
                    older: LooksOlder, shorts: casual && rng.Next(4) == 0, hat: hat, hatColour: hatColour, glasses: glasses, skirt: skirt);
                // A few of the lads are built like brick outhouses.
                model.SetBulk(_type.Value == CustomerType.Lad ? (float)(extra.NextDouble() * 40.0) : 0f);
                float h = (0.95f + 0.1f * (float)rng.NextDouble()) * Mathf.Lerp(1f, traits.Height, 0.5f) * (id.IsUnderage ? 0.96f : 1f);
                transform.localScale = Vector3.one;
                // Uniform, on the model only: a non-uniform scale squashes a skinned character.
                if (visualRoot != null) visualRoot.localScale = Vector3.one * h;
                return;
            }
            if (bodyRenderer != null)
            {
                bodyRenderer.GetPropertyBlock(_props);
                _props.SetColor("_BaseColor", traits.Outfits[rng.Next(traits.Outfits.Length)]);
                bodyRenderer.SetPropertyBlock(_props);
            }
            if (hairRenderer != null)
            {
                hairRenderer.GetPropertyBlock(_props);
                _props.SetColor("_BaseColor", HairColour(_type.Value, Identity.HairShade));
                hairRenderer.SetPropertyBlock(_props);
            }
            float height = (0.92f + 0.14f * (float)rng.NextDouble()) * traits.Height * (Identity.IsUnderage ? 0.96f : 1f);
            transform.localScale = new Vector3(1f, height, 1f);
        }
    }
}
