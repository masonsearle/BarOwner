using BarOwner.Bar;
using BarOwner.Day;
using BarOwner.Decor;
using BarOwner.Economy;
using BarOwner.Events;
using BarOwner.Interaction;
using BarOwner.Player;
using BarOwner.Staff;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.UI;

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
    }

    /// <summary>
    /// A pub customer. The SERVER runs the brain (NavMeshAgent pathing, patience, ordering, paying);
    /// clients only see the synced state: position, speech bubble, patience bar, pint in hand, how
    /// drunk they are, and a name tag if they're a regular.
    ///
    /// Visit: arrive → queue (if the bar is full) → order → get served or storm out → drink at a table
    /// → maybe go back for another round (getting merrier each time) → leave the empty, go home.
    /// Rowdy types who've had a few can start CAUSING TROUBLE: they wander about shouting and spoil the
    /// atmosphere until someone chucks them out (a player, or a bouncer).
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public class Customer : NetworkBehaviour, IInteractable
    {
        [Header("Visuals")]
        [SerializeField] private Renderer bodyRenderer;
        [SerializeField] private Transform visualRoot;
        [SerializeField] private GameObject speechRoot;
        [SerializeField] private Text speech;
        [SerializeField] private GameObject patienceRoot;
        [SerializeField] private RectTransform patienceFill;
        [SerializeField] private Image patienceImage;
        [SerializeField] private GameObject heldPint;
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

        private static readonly string[] TroubleLines =
        {
            "OI! What you looking at?!", "I'll take you outside, mate!", "This pub's a DUMP!", "*knocks a stool over*",
            "WHO SPILT MY PINT?!", "*singing very loudly*", "I'm not drunk, YOU'RE drunk!",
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

        // Server-only brain state.
        private NavMeshAgent _agent;
        private CustomerDirector _director;
        private float _patienceRate;
        private float _priceTolerance; // how much dearer than standard they'll pay (1.1 = +10%)
        private float _drinkUntil;
        private float _nextTroubleMove;
        private Vector3 _faceDirection;
        private Vector3 _glassDropPoint;
        private bool _hasDestination;
        private int _drinksHad;
        private int _regularId = -1;
        private float _worstMoodAtServe = 1f;
        private DrinkType _lastDrink = DrinkType.Lager;
        private bool _visitRecorded;

        // Client-side visuals.
        private float _reactionUntil;
        private MaterialPropertyBlock _props;

        /// <summary>Every spawned customer (staff look for people waiting / causing trouble).</summary>
        public static readonly System.Collections.Generic.List<Customer> All = new();

        public CustomerState State => _state.Value;
        public DrinkType WantsDrink => _wants.Value;
        public bool IsTroublemaker => _state.Value == CustomerState.CausingTrouble;
        public bool IsSloshed => _drunk.Value >= sloshed;
        public bool IsRegular => _regularName.Value.Length > 0;
        private CustomerTraits Traits => CustomerTypes.Traits(_type.Value);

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
            ApplyLook();
            RefreshVisuals();

            if (IsServer)
            {
                _agent.enabled = true;
                if (!_agent.Warp(transform.position))
                    Debug.LogWarning("[Customer] Spawned off the NavMesh. Did the CustomerDirector build it (navMeshRoot set)?");
            }
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            _state.OnValueChanged -= OnStateChanged;
            _wants.OnValueChanged -= OnWantsChanged;
            _holding.OnValueChanged -= OnHoldingChanged;
            _seed.OnValueChanged -= OnLookChanged;
            _type.OnValueChanged -= OnTypeChanged;
            _regularName.OnValueChanged -= OnNameChanged;
            if (IsServer)
            {
                RecordVisit(RegularsBook.VisitOutcome.Meh); // no-op if already recorded
                if (_director != null) _director.ServerOnCustomerGone(this);
            }
        }

        // ================================================================ server brain

        /// <summary>SERVER: called by the director right after spawning.</summary>
        public void ServerInit(CustomerDirector director, int seed, CustomerType type, RegularsBook.Regular regular)
        {
            _director = director;
            _seed.Value = seed;
            _type.Value = type;
            if (regular != null)
            {
                _regularId = regular.id;
                _usual.Value = (DrinkType)regular.favourite;
                _regularName.Value = new FixedString32Bytes(regular.name.Length > 28 ? regular.name.Substring(0, 28) : regular.name);
            }

            var traits = Traits;
            var rng = new System.Random(seed);
            // Nicer room, the right sort of night and being a regular = more patient punters.
            float ambience = Atmosphere.Instance != null ? Atmosphere.Instance.Normalised : 0f;
            float patience = patienceSeconds * (0.7f + 0.6f * (float)rng.NextDouble()) * (1f + 0.4f * ambience)
                             * ThemeNights.PatienceMultiplier(Tonight) * traits.Patience * (IsRegular ? 1.3f : 1f);
            _patienceRate = 1f / patience;
            _priceTolerance = (0.95f + 0.4f * (float)rng.NextDouble()) * traits.PriceTolerance * (IsRegular ? 1.1f : 1f);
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
            if (IsServer && IsSpawned && _director != null) ServerTick();
            ClientTick();
        }

        private void ServerTick()
        {
            var clock = DayClock.Instance;
            bool closing = clock != null && !clock.IsServing;
            float dt = Time.deltaTime;

            switch (_state.Value)
            {
                case CustomerState.Arriving:
                    if (closing) { Leave(RegularsBook.VisitOutcome.Meh); break; }
                    if (!_director.ServerRequestPlace(this)) Leave(RegularsBook.VisitOutcome.Meh);
                    break;

                case CustomerState.Queueing:
                    if (closing) { Leave(RegularsBook.VisitOutcome.Meh); break; }
                    _patience.Value = Mathf.Max(0f, _patience.Value - _patienceRate * queuePatienceFactor * dt * TroubleStress());
                    if (_patience.Value <= 0f) StormOut();
                    break;

                case CustomerState.WalkingToBar:
                    if (closing) { Leave(RegularsBook.VisitOutcome.Meh); break; }
                    if (Arrived()) BeginOrdering();
                    break;

                case CustomerState.Ordering:
                    if (closing) { ReactRpc("Aw, closed already?"); Leave(RegularsBook.VisitOutcome.Meh); break; }
                    FaceTowards(_faceDirection);
                    _patience.Value = Mathf.Max(0f, _patience.Value - _patienceRate * dt * TroubleStress());
                    if (_patience.Value <= 0f) StormOut();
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
                    FaceTowards(_faceDirection);
                    // At closing time they neck it.
                    if (Time.time >= _drinkUntil || (clock != null && clock.Phase == PubPhase.ClosingUp))
                        FinishDrink(closing);
                    break;

                case CustomerState.CausingTrouble:
                    if (clock != null && clock.Phase == PubPhase.ClosingUp)
                    {
                        PubLedger.Instance?.ServerRecordUnresolvedTrouble();
                        ReactRpc("Fine! I'm going! This place is RUBBISH!");
                        Leave(RegularsBook.VisitOutcome.Ejected);
                        break;
                    }
                    if (Time.time >= _nextTroubleMove)
                    {
                        _nextTroubleMove = Time.time + Random.Range(4f, 8f);
                        MoveTo(_director.RandomPublicPoint());
                        ReactRpc(TroubleLines[Random.Range(0, TroubleLines.Length)]);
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

        private void BeginOrdering()
        {
            // Regulars mostly have "the usual".
            DrinkType wants = _usual.Value != DrinkType.None && Random.value < 0.8f
                ? _usual.Value
                : CustomerTypes.PickDrink(_type.Value, Tonight);
            var ledger = PubLedger.Instance;
            if (ledger != null && ledger.PriceRatio(wants) > EffectiveTolerance())
            {
                ReactRpc($"{Money.Format(ledger.PricePence(wants))} for a {Drinks.Name(wants)}?! No chance.");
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
            ReactRpc(Random.value < 0.5f ? "Forget it, I'm off!" : "Worst service in town!");
            PubLedger.Instance?.ServerRecordWalkout();
            Leave(RegularsBook.VisitOutcome.WalkedOut);
        }

        private void FinishDrink(bool closing)
        {
            _director.ServerSpawnEmptyGlass(_glassDropPoint);
            _holding.Value = DrinkType.None;
            _drinksHad++;
            var traits = Traits;
            _drunk.Value = Mathf.Min(1f, _drunk.Value + traits.DrunkPerPint * Random.Range(0.8f, 1.2f));

            // Had a few and the rowdy sort? They might kick off.
            if (!closing && IsSloshed && Random.value < traits.Rowdiness * (_drunk.Value + 0.2f))
            {
                StartTrouble();
                return;
            }

            // Another round? Happier people (and regulars) are more likely to stay.
            bool fancyAnother = !closing && _drinksHad < traits.MaxDrinks && _worstMoodAtServe > 0.3f
                                && Random.value < 0.75f - 0.15f * _drinksHad + (IsRegular ? 0.15f : 0f);
            if (fancyAnother)
            {
                _director.ServerReleaseEverything(this);
                _patience.Value = 1f;
                _state.Value = CustomerState.Arriving; // back to the bar (or the queue)
                return;
            }

            Leave(_worstMoodAtServe > 0.4f ? RegularsBook.VisitOutcome.Happy : RegularsBook.VisitOutcome.Meh);
        }

        private void StartTrouble()
        {
            _director.ServerReleaseEverything(this);
            _state.Value = CustomerState.CausingTrouble;
            _nextTroubleMove = 0f;
            PubLedger.Instance?.ServerRecordTroubleStarted();
        }

        /// <summary>SERVER: shown the door (by a player or a bouncer).</summary>
        public void ServerEject(bool byBouncer)
        {
            if (!IsServer || _state.Value == CustomerState.Leaving) return;
            ReactRpc(byBouncer ? "Alright, alright, I'm going!" : "Get your hands off me! I'm going!");
            PubLedger.Instance?.ServerRecordEjected();
            Leave(RegularsBook.VisitOutcome.Ejected);
        }

        private void CutOff()
        {
            ReactRpc("Cut me off?! Fine. *hic*");
            PubLedger.Instance?.ServerRecordCutOff();
            Leave(RegularsBook.VisitOutcome.CutOff);
        }

        private void Leave(RegularsBook.VisitOutcome outcome)
        {
            RecordVisit(outcome);
            _director.ServerReleaseEverything(this);
            _wants.Value = DrinkType.None;
            _state.Value = CustomerState.Leaving;
            MoveTo(_director.ExitPosition);
        }

        /// <summary>Regulars update their loyalty; happy strangers might become regulars.</summary>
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
            else if (outcome == RegularsBook.VisitOutcome.Happy && _drinksHad > 0)
            {
                book.MaybeRecruit(_type.Value, _lastDrink, 0.15f + 0.1f * _drinksHad);
            }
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

        // ================================================================ players (IInteractable)

        public string GetPrompt(PlayerInteractor interactor)
        {
            if (!IsSpawned) return null;
            if (_state.Value == CustomerState.CausingTrouble) return "Chuck them out";
            if (_state.Value != CustomerState.Ordering) return null;

            var glass = interactor.Held != null ? interactor.Held.GetComponent<PintGlass>() : null;
            if (glass != null) return $"Serve {glass.Describe()}";
            if (IsSloshed) return "Cut them off (they've had enough)";
            return null;
        }

        public void Interact(PlayerInteractor interactor)
        {
            if (_state.Value == CustomerState.CausingTrouble) { ChuckOutRpc(); return; }
            var glass = interactor.Held != null ? interactor.Held.GetComponent<PintGlass>() : null;
            if (glass != null) ServeRpc(glass.NetworkObject);
            else if (IsSloshed) CutOffRpc();
        }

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
            if (_state.Value != CustomerState.Ordering || _wants.Value == DrinkType.None) return;
            if (!glassRef.TryGet(out NetworkObject glassObject)) return;
            var glass = glassObject.GetComponent<PintGlass>();
            if (glass == null) return;

            // Validate: the sender really is holding it, and it's actually here.
            if (glass.Grabbable.HolderId != rpcParams.Receive.SenderClientId) return;
            if (Vector3.Distance(glass.transform.position, transform.position) > serveRange) return;

            DrinkType wanted = _wants.Value;
            string refusal = null;
            if (glass.IsEmpty) refusal = "It's empty, mate.";
            else if (glass.Drink == DrinkType.Slops) refusal = "What on earth is THAT?";
            else if (glass.Drink != wanted) refusal = $"I asked for {Drinks.Name(wanted)}!";
            else if (glass.Fill < 0.6f) refusal = "Half a pint? Top it up!";

            if (refusal != null)
            {
                _patience.Value = Mathf.Max(0.05f, _patience.Value - refusePenalty);
                ReactRpc(refusal);
                return;
            }

            float fill = glass.Fill;
            glassObject.Despawn(); // it's theirs now; the empty comes back later
            ServerCompleteServe(wanted, fill, null);
        }

        /// <summary>SERVER: a member of staff hands over a pint they poured.</summary>
        public void ServerServeByStaff(DrinkType drink, float fill, StaffWorker staff)
        {
            if (!IsServer || _state.Value != CustomerState.Ordering || drink != _wants.Value) return;
            if (fill < 0.6f) { ReactRpc("That's barely half a pint!"); return; }
            ServerCompleteServe(drink, fill, staff);
        }

        /// <summary>SERVER: take payment, then go and sit down with the drink.</summary>
        private void ServerCompleteServe(DrinkType wanted, float fill, StaffWorker staff)
        {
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
                float chance = (0.15f + 0.35f * _patience.Value + bonus) * traits.Tips * (IsRegular ? 1.5f : 1f);
                if (feelsCheap && Random.value < chance)
                {
                    tip = Mathf.Max(10, Mathf.RoundToInt(price * 0.1f * traits.Tips / 10f) * 10);
                    line = IsRegular ? "Lovely, cheers. Keep the change." : "Lovely pint! Keep the change.";
                }
                else line = feelsCheap ? (IsRegular && wanted == _usual.Value ? "The usual, perfect." : "Cheers!") : "Pricey, but cheers.";
            }
            else
            {
                paid = Mathf.RoundToInt(price * fill / 10f) * 10;
                line = "Bit short, that...";
            }

            int skimmed = staff != null ? staff.ServerMaybeSkim(paid + tip) : 0;
            BarTill.Instance?.ServerDeposit(paid + tip - skimmed, transform.position + Vector3.up * 2f);
            ledger?.ServerRecordSale(paid, tip, shortPint);
            if (skimmed > 0) ledger?.ServerRecordSkimmed(skimmed);
            ReactRpc($"{line}  (+{Money.Format(paid + tip)})");

            _worstMoodAtServe = Mathf.Min(_worstMoodAtServe, shortPint ? _patience.Value * 0.6f : _patience.Value);
            _lastDrink = wanted;
            _wants.Value = DrinkType.None;
            _holding.Value = wanted;
            _director.ServerReleaseBarSpot(this);

            if (_director.ServerTakeSeat(this, out Vector3 seat, out Vector3 face, out Vector3 glassDrop))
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

            _state.Value = CustomerState.WalkingToSeat;
            MoveTo(seat);
        }

        // ================================================================ visuals (everyone)

        [Rpc(SendTo.Everyone)]
        private void ReactRpc(string line)
        {
            if (speech != null) speech.text = line;
            _reactionUntil = Time.time + 2.5f;
            RefreshVisuals();
        }

        private void ClientTick()
        {
            if (_reactionUntil > 0f && Time.time >= _reactionUntil)
            {
                _reactionUntil = 0f;
                RefreshVisuals();
            }

            bool waiting = _state.Value == CustomerState.Queueing || _state.Value == CustomerState.Ordering;
            if (waiting && patienceFill != null)
            {
                float p = _patience.Value;
                patienceFill.localScale = new Vector3(p, 1f, 1f);
                if (patienceImage != null)
                    patienceImage.color = p > 0.5f ? Color.Lerp(Color.yellow, Color.green, (p - 0.5f) * 2f) : Color.Lerp(Color.red, Color.yellow, p * 2f);
            }

            // Drunk sway (troublemakers lurch about even more).
            if (visualRoot != null)
            {
                float drunk = _drunk.Value + (IsTroublemaker ? 0.4f : 0f);
                float t = Time.time + _seed.Value % 100;
                visualRoot.localRotation = Quaternion.Euler(Mathf.Sin(t * 1.3f) * drunk * 6f, 0f, Mathf.Sin(t * 1.7f) * drunk * 10f);
            }
        }

        private void OnStateChanged(CustomerState previous, CustomerState current) => RefreshVisuals();
        private void OnWantsChanged(DrinkType previous, DrinkType current) => RefreshVisuals();
        private void OnHoldingChanged(DrinkType previous, DrinkType current) => RefreshVisuals();
        private void OnLookChanged(int previous, int current) => ApplyLook();
        private void OnTypeChanged(CustomerType previous, CustomerType current) => ApplyLook();
        private void OnNameChanged(FixedString32Bytes previous, FixedString32Bytes current) => RefreshVisuals();

        private void RefreshVisuals()
        {
            bool reacting = _reactionUntil > 0f;
            bool ordering = _state.Value == CustomerState.Ordering && _wants.Value != DrinkType.None;

            if (speechRoot != null) speechRoot.SetActive(reacting || ordering);
            if (!reacting && ordering && speech != null)
            {
                string drink = Drinks.Name(_wants.Value);
                speech.text = IsRegular && _wants.Value == _usual.Value ? $"The usual, please! ({drink})"
                    : IsSloshed ? $"Pinta {drink}... *hic*"
                    : $"Pint of {drink}, please!";
            }

            if (patienceRoot != null)
                patienceRoot.SetActive(_state.Value == CustomerState.Queueing || _state.Value == CustomerState.Ordering);

            bool holding = _holding.Value != DrinkType.None;
            if (heldPint != null) heldPint.SetActive(holding);
            if (holding && heldPintRenderer != null)
            {
                heldPintRenderer.GetPropertyBlock(_props);
                _props.SetColor("_BaseColor", Drinks.LiquidColour(_holding.Value));
                heldPintRenderer.SetPropertyBlock(_props);
            }

            if (nameTagRoot != null) nameTagRoot.SetActive(IsRegular);
            if (nameTag != null && IsRegular) nameTag.text = _regularName.Value.ToString();
        }

        private void ApplyLook()
        {
            var traits = Traits;
            var rng = new System.Random(_seed.Value);
            if (bodyRenderer != null)
            {
                bodyRenderer.GetPropertyBlock(_props);
                _props.SetColor("_BaseColor", traits.Outfits[rng.Next(traits.Outfits.Length)]);
                bodyRenderer.SetPropertyBlock(_props);
            }
            float height = (0.92f + 0.14f * (float)rng.NextDouble()) * traits.Height;
            transform.localScale = new Vector3(1f, height, 1f);
        }
    }
}
