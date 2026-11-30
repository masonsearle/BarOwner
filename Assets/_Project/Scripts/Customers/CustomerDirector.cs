using System.Collections.Generic;
using BarOwner.Bar;
using BarOwner.Building;
using BarOwner.Day;
using BarOwner.Decor;
using BarOwner.Economy;
using BarOwner.Events;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using BarOwner.Localization;

namespace BarOwner.Customers
{
    /// <summary>
    /// SERVER: spawns customers while the pub is open (busier in the evening) and hands out places:
    /// spots at the bar, a queue for when the bar is full, and seats at tables. Also builds the
    /// NavMesh at runtime on the server (clients don't need one).
    /// </summary>
    public class CustomerDirector : NetworkBehaviour
    {
        public static CustomerDirector Instance { get; private set; }

        [Header("Prefabs")]
        [SerializeField] private NetworkObject customerPrefab;
        [SerializeField] private NetworkObject glassPrefab;

        [Header("Places")]
        [SerializeField, Tooltip("Root of the building's colliders; the NavMesh is built from everything under it.")]
        private Transform navMeshRoot;
        [SerializeField, Tooltip("Smaller than Unity's default 0.5 so staff fit down the walkway behind the bar.")]
        private float navAgentRadius = 0.22f;
        [SerializeField] private Transform entrance;
        [SerializeField] private Transform exit;
        [SerializeField] private Transform standingArea;
        [SerializeField, Tooltip("Where customers stand to order; forward = facing the bar.")] private Transform[] barSpots;
        [SerializeField, Tooltip("Queue line, first = next to be served.")] private Transform[] queueSpots;
        [SerializeField, Tooltip("Seats; forward = facing the table.")] private Transform[] seats;
        [SerializeField, Tooltip("Per seat: the expansion it belongs to (-1 = always open). Same length as seats.")]
        private int[] seatExpansion;
        [SerializeField, Tooltip("NavMesh build area (covers the whole site incl. cellar and garden).")]
        private Bounds navBounds = new(new Vector3(3f, 0f, 2.5f), new Vector3(34f, 14f, 32f));

        [Header("Crowd")]
        [SerializeField, Tooltip("Hard cap on customers in at once (the pub's capacity from its floor area usually bites first).")] private int maxCustomers = 40;
        [SerializeField, Tooltip("Seconds between arrivals when it's quiet.")] private float quietInterval = 15f;
        [SerializeField, Tooltip("Seconds between arrivals at the evening peak.")] private float busyInterval = 4.5f;

        private readonly List<Customer> _active = new();
        private readonly List<Customer> _queue = new();
        private readonly Dictionary<Transform, Customer> _barOccupants = new();
        private const int MaxQueue = 6;
        /// <summary>A seat: fixed ones from the scene, plus any on furniture players have placed.</summary>
        private class SeatSlot
        {
            public Transform Seat;
            public int Expansion = -1;
            public Customer Occupant;
        }
        private readonly List<SeatSlot> _seats = new();
        private bool _seatsDirty = true;
        private readonly Dictionary<Building.ToiletCubicle, Customer> _toiletOccupants = new();
        private float _nextSpawnAt;
        private bool _wasAccepting;
        private int _nextGroupId = 1;
        private readonly List<(float at, CustomerType type, RegularsBook.Regular regular, int groupId, GroupKind kind, int surnameSeed)> _pendingArrivals = new();
        private NavMeshDataInstance _navMesh;
        private NavMeshData _navData;

        public int ActiveCustomers => _active.Count;
        public Vector3 ExitPosition => exit != null ? exit.position : transform.position;

        public override void OnNetworkSpawn()
        {
            Instance = this;
            if (!IsServer) return;


            Building.Placeable.SeatsChanged += MarkSeatsDirty;
            BuildNavMesh();
        }

        public override void OnNetworkDespawn()
        {
            if (Instance == this) Instance = null;
            if (_navMesh.valid) NavMesh.RemoveNavMeshData(_navMesh);
            _navData = null;
        }

        /// <summary>
        /// Builds the walkable area at runtime from the building's colliders, with a slim agent radius
        /// so the narrow walkway behind the bar (and the cellar ramp) are walkable.
        /// </summary>
        private void BuildNavMesh()
        {
            if (navMeshRoot == null)
            {
                Debug.LogError("[CustomerDirector] No navMeshRoot assigned; customers and staff can't walk.");
                return;
            }

            var sources = CollectNavSources(out NavMeshBuildSettings settings);
            _navData = NavMeshBuilder.BuildNavMeshData(settings, sources, navBounds, Vector3.zero, Quaternion.identity);
            if (_navData != null) _navMesh = NavMesh.AddNavMeshData(_navData);
            else Debug.LogError("[CustomerDirector] NavMesh build failed.");
        }

        /// <summary>SERVER: walls came down (expansion unlocked) — update the walkable area in place.</summary>
        public void ServerRebuildNavMesh()
        {
            if (!IsServer) return;
            if (_navData == null) { BuildNavMesh(); return; }
            var sources = CollectNavSources(out NavMeshBuildSettings settings);
            NavMeshBuilder.UpdateNavMeshData(_navData, settings, sources, navBounds);
        }

        private List<NavMeshBuildSource> CollectNavSources(out NavMeshBuildSettings settings)
        {
            settings = NavMesh.GetSettingsByID(0);
            settings.agentRadius = navAgentRadius;
            settings.agentHeight = 1.8f;
            settings.agentClimb = 0.3f;
            settings.agentSlope = 40f;

            // Only active objects count, so boarded-up doorways block until their expansion is bought.
            var sources = new List<NavMeshBuildSource>();
            NavMeshBuilder.CollectSources(navMeshRoot, ~0, NavMeshCollectGeometry.PhysicsColliders, 0,
                new List<NavMeshBuildMarkup>(), sources);

            // Placed tables (and other seatless furniture/decor) are obstacles people walk round.
            // Chairs, stools, sofas and benches aren't: customers walk up to their seats.
            foreach (var p in Placeable.All)
            {
                if (p == null || !p.IsSpawned) continue;
                // Stairs: their ramp is walkable (ground floor to first floor).
                if (p.TryGetComponent(out Staircase stairs))
                {
                    var ramp = stairs.Ramp;
                    if (ramp != null)
                        sources.Add(new NavMeshBuildSource
                        {
                            shape = NavMeshBuildSourceShape.Box,
                            size = Vector3.Scale(ramp.size, ramp.transform.lossyScale),
                            transform = Matrix4x4.TRS(ramp.transform.TransformPoint(ramp.center), ramp.transform.rotation, Vector3.one),
                            area = 0,
                        });
                    continue;
                }
                // Walk-in pieces (toilet cubicles): only their partitions are in the way.
                if (p.NavBlockers != null && p.NavBlockers.Length > 0)
                {
                    foreach (var blocker in p.NavBlockers)
                    {
                        if (blocker == null) continue;
                        sources.Add(new NavMeshBuildSource
                        {
                            shape = NavMeshBuildSourceShape.Box,
                            size = Vector3.Scale(blocker.size, blocker.transform.lossyScale),
                            transform = Matrix4x4.TRS(blocker.transform.TransformPoint(blocker.center), blocker.transform.rotation, Vector3.one),
                            area = 1,
                        });
                    }
                    continue;
                }
                if (p.HasSeats || !p.BlocksNav || p.Footprint == null) continue;
                Vector3 size = Vector3.Scale(p.Footprint.size, p.transform.lossyScale);
                if (size.y < 0.1f) continue; // rugs
                sources.Add(new NavMeshBuildSource
                {
                    shape = NavMeshBuildSourceShape.Box,
                    size = size,
                    transform = Matrix4x4.TRS(p.transform.TransformPoint(p.Footprint.center), p.transform.rotation, Vector3.one),
                    area = 1, // not walkable
                });
            }
            return sources;
        }

        private void Update()
        {
            if (!IsServer || !IsSpawned) return;
            var clock = DayClock.Instance;
            bool accepting = clock != null && clock.AcceptingNewCustomers;

            if (accepting && !_wasAccepting) _nextSpawnAt = Time.time + 2f; // first customer soon after opening
            _wasAccepting = accepting;

            // Group members follow the first one in, a moment apart.
            for (int i = _pendingArrivals.Count - 1; i >= 0; i--)
            {
                var p = _pendingArrivals[i];
                if (Time.time < p.at) continue;
                _pendingArrivals.RemoveAt(i);
                if (accepting && _active.Count < PubCapacity.Capacity) SpawnOne(p.type, p.regular, p.groupId, p.kind, p.surnameSeed, Random.Range(int.MinValue, int.MaxValue));
            }

            // Never more in than the place holds (see PubCapacity): the rest go elsewhere.
            if (!accepting || _active.Count >= Mathf.Min(maxCustomers, PubCapacity.Capacity) || Time.time < _nextSpawnAt) return;

            int party = SpawnArrival(clock.Hour);
            // Word gets around: a 5-star pub draws customers ~2.5x as often as a 0-star dive.
            float reputation = PubLedger.Instance != null ? PubLedger.Instance.Reputation : 1f;
            float popularity = Mathf.Lerp(1.5f, 0.6f, reputation / 5f);
            if (Atmosphere.Instance != null) popularity *= Mathf.Lerp(1f, 0.8f, Atmosphere.Instance.Normalised);
            if (EventSchedule.Instance != null) popularity *= ThemeNights.ArrivalIntervalMultiplier(EventSchedule.Instance.Tonight);
            // A gentle start: word hasn't got round yet on the first couple of nights (and you're on your own).
            if (!Progression.EverythingUnlocked) popularity *= Progression.Day <= 1 ? 1.8f : Progression.Day == 2 ? 1.3f : 1f;
            // A party of four takes a bit longer to be followed by the next lot than someone on their own.
            float partyGap = Mathf.Lerp(1f, party, 0.6f);
            _nextSpawnAt = Time.time + ArrivalInterval(clock.Hour) * popularity * partyGap * Random.Range(0.7f, 1.3f);
        }

        /// <summary>Quiet afternoon, lunchtime bump, busy evening.</summary>
        private float ArrivalInterval(float hour)
        {
            float busyness = hour switch
            {
                >= 17f and < 21.5f => 1f,
                >= 12f and < 14f => 0.45f,
                >= 21.5f => 0.6f,
                _ => 0.25f,
            };
            return Mathf.Lerp(quietInterval, busyInterval, busyness);
        }

        /// <summary>Someone (or a couple, or a gang of mates) walks in.</summary>
        private int SpawnArrival(float hour)
        {
            var night = EventSchedule.Instance != null ? EventSchedule.Instance.Tonight : ThemeNight.None;
            var book = RegularsBook.Instance;

            // A regular popping in, maybe bringing one of their mates from the pub.
            var regular = book != null ? book.PickVisitor(hour, night) : null;
            // Room left for a party (counting anyone already on their way in behind their mates).
            int room = Mathf.Min(maxCustomers, PubCapacity.Capacity) - _active.Count - _pendingArrivals.Count;
            bool evening = hour >= 17f;

            if (regular != null)
            {
                var rType = (CustomerType)regular.type;
                // With one of their mates from the pub...
                var friend = room >= 2 ? book.PickFriendOf(regular, 0.6f) : null;
                if (friend != null)
                {
                    int gid = _nextGroupId++;
                    SpawnOne(rType, regular, gid, GroupKind.Mates, 0, 0);
                    QueueArrival((CustomerType)friend.type, friend, gid, GroupKind.Mates, 0, 1.2f);
                    if (room >= 3 && Random.value < 0.3f) { QueueArrival(rType, null, gid, GroupKind.Mates, 0, 2.3f); return 3; }
                    return 2;
                }
                // ...or with their other half, or a mate or two nobody's met yet; plenty still pop in on their own.
                float roll = Random.value;
                if (room >= 2 && roll < 0.25f)
                {
                    int gid = _nextGroupId++;
                    SpawnOne(rType, regular, gid, GroupKind.Couple, 0, 0);
                    QueueArrival(rType, null, gid, GroupKind.Couple, 0, 1.0f);
                    return 2;
                }
                if (room >= 2 && roll < 0.25f + MatesChance(rType, evening) * 0.6f)
                {
                    int gid = _nextGroupId++;
                    SpawnOne(rType, regular, gid, GroupKind.Mates, 0, 0);
                    int extra = Mathf.Min(room - 1, Random.Range(1, 3));
                    for (int i = 1; i <= extra; i++) QueueArrival(rType, null, gid, GroupKind.Mates, 0, 1.1f * i);
                    return 1 + extra;
                }
                SpawnOne(rType, regular, 0, GroupKind.None, 0, 0);
                return 1;
            }

            var type = CustomerTypes.Pick(hour, night);
            float r = Random.value;
            float couple = CoupleChance(type);

            // Couples: pensioners and locals most of all, lads never.
            if (room >= 2 && r < couple)
            {
                int gid = _nextGroupId++;
                int first = Random.Range(int.MinValue, int.MaxValue);
                SpawnOne(type, null, gid, GroupKind.Couple, 0, first);
                bool married = type == CustomerType.Pensioner || type == CustomerType.Local ? Random.value < 0.6f : Random.value < 0.2f;
                QueueArrival(type, null, gid, GroupKind.Couple, married ? first : 0, 1.0f);
                return 2;
            }

            // Mates: lads, students, sports fans and office workers come mob-handed (bigger groups in the evening);
            // locals and pensioners now and then come in with a pal or two.
            if (room >= 2 && r < couple + MatesChance(type, evening))
            {
                bool sociable = type is CustomerType.Lad or CustomerType.Student or CustomerType.SportsFan or CustomerType.OfficeWorker;
                int size = sociable ? Random.Range(2, evening ? 6 : 4) : Random.Range(2, 4);
                size = Mathf.Min(room, size);
                int gid = _nextGroupId++;
                SpawnOne(type, null, gid, GroupKind.Mates, 0, Random.Range(int.MinValue, int.MaxValue));
                for (int i = 1; i < size; i++) QueueArrival(type, null, gid, GroupKind.Mates, 0, 1.1f * i);
                return size;
            }

            SpawnOne(type, null, 0, GroupKind.None, 0, Random.Range(int.MinValue, int.MaxValue));
            return 1;
        }

        /// <summary>How likely someone of this type is to come in as half of a couple.</summary>
        private static float CoupleChance(CustomerType type) => type switch
        {
            CustomerType.Pensioner => 0.45f,
            CustomerType.Local => 0.3f,
            CustomerType.OfficeWorker => 0.2f,
            CustomerType.Student => 0.2f,
            CustomerType.SportsFan => 0.08f,
            _ => 0f, // lads
        };

        /// <summary>How likely someone of this type is to come in with a group of mates.</summary>
        private static float MatesChance(CustomerType type, bool evening)
        {
            float c = type switch
            {
                CustomerType.Lad => 0.7f,
                CustomerType.SportsFan => 0.65f,
                CustomerType.Student => 0.6f,
                CustomerType.OfficeWorker => 0.5f,
                CustomerType.Local => 0.3f,
                _ => 0.25f, // pensioners
            };
            return evening ? c : c * 0.6f;
        }

        private void QueueArrival(CustomerType type, RegularsBook.Regular regular, int groupId, GroupKind kind, int surnameSeed, float delay) =>
            _pendingArrivals.Add((Time.time + delay, type, regular, groupId, kind, surnameSeed));

        private void SpawnOne(CustomerType type, RegularsBook.Regular regular, int groupId, GroupKind kind, int surnameSeed, int seed)
        {
            // Everyone gets their own face (a regular without one yet keeps theirs from now on).
            if (seed == 0 && (regular == null || regular.seed == 0)) seed = Random.Range(int.MinValue, int.MaxValue);
            if (seed == 0) seed = 1;
            if (regular != null && regular.seed == 0) regular.seed = seed;
            Vector3 at = entrance != null ? entrance.position : transform.position;
            NetworkObject obj = Instantiate(customerPrefab, at, entrance != null ? entrance.rotation : Quaternion.identity);
            obj.Spawn();
            PubLedger.Instance?.ServerNoteCustomers(Customer.All.Count);
            var customer = obj.GetComponent<Customer>();
            _active.Add(customer);
            customer.ServerInit(this, seed, type, regular, groupId, kind, surnameSeed);
        }

        // ---------------------------------------------------------------- places (server, called by Customer)

        /// <summary>Send a new arrival to a free bar spot, or the back of the queue. False = no room, go home.</summary>
        public bool ServerRequestPlace(Customer c)
        {
            Transform spot = FreeBarSpot();
            if (spot != null)
            {
                _barOccupants[spot] = c;
                c.ServerGoToBar(spot);
                return true;
            }

            if (_queue.Count >= MaxQueue || BarSpots().Count == 0) return false; // no bar = nowhere to order
            _queue.Add(c);
            c.ServerQueueAt(QueuePosition(_queue.Count - 1));
            return true;
        }

        public void ServerReleaseBarSpot(Customer c)
        {
            Transform freed = null;
            foreach (var kv in _barOccupants)
                if (kv.Value == c) { freed = kv.Key; break; }
            if (freed == null) return;
            _barOccupants.Remove(freed);

            // Next in the queue steps up.
            if (_queue.Count > 0 && freed != null)
            {
                Customer next = _queue[0];
                _queue.RemoveAt(0);
                _barOccupants[freed] = next;
                next.ServerGoToBar(freed);
                ShuffleQueueForward();
            }
        }

        /// <summary>
        /// Every place a customer can stand to order: the front of each bar counter you've built (plus any
        /// fixed spots), as long as it's on the customer side and reachable.
        /// </summary>
        private List<Transform> BarSpots()
        {
            var spots = new List<Transform>();
            if (barSpots != null) foreach (var s in barSpots) if (s != null) spots.Add(s);
            foreach (var piece in Bar.BarPiece.All)
            {
                if (piece == null || !piece.IsCounter || piece.CustomerSpot == null) continue;
                Vector3 p = piece.CustomerSpot.position;
                if (!PubZones.IsPublic(p + Vector3.up) || !NavMesh.SamplePosition(p, out _, 0.6f, NavMesh.AllAreas)) continue;
                spots.Add(piece.CustomerSpot);
            }
            return spots;
        }

        /// <summary>The queue forms back from the middle of the bar, out into the room.</summary>
        private Vector3 QueuePosition(int index)
        {
            var spots = BarSpots();
            if (spots.Count == 0) return StandingPosition();
            Vector3 centre = Vector3.zero, facing = Vector3.zero;
            foreach (var s in spots) { centre += s.position; facing += s.forward; }
            centre /= spots.Count;
            facing.y = 0f;
            facing = facing.sqrMagnitude > 0.001f ? facing.normalized : Vector3.forward;
            Vector3 p = centre - facing * (1.3f + 0.8f * index);
            if (NavMesh.SamplePosition(p, out var hit, 1.2f, NavMesh.AllAreas) && PubZones.IsPublic(hit.position + Vector3.up)) return hit.position;
            return StandingPosition();
        }

        private void MarkSeatsDirty() => _seatsDirty = true;

        public override void OnDestroy()
        {
            Building.Placeable.SeatsChanged -= MarkSeatsDirty;
            base.OnDestroy();
        }

        /// <summary>Re-gather every seat (fixed + on placed furniture), keeping whoever's sat where.</summary>
        private void RefreshSeats()
        {
            if (!_seatsDirty) return;
            _seatsDirty = false;
            var occupants = new Dictionary<Transform, Customer>();
            foreach (var s in _seats) if (s.Seat != null && s.Occupant != null) occupants[s.Seat] = s.Occupant;
            _seats.Clear();
            if (seats != null)
                for (int i = 0; i < seats.Length; i++)
                    if (seats[i] != null)
                        _seats.Add(new SeatSlot { Seat = seats[i], Expansion = seatExpansion != null && i < seatExpansion.Length ? seatExpansion[i] : -1 });
            foreach (var t in Building.Placeable.AllSeats())
                _seats.Add(new SeatSlot { Seat = t });
            foreach (var s in _seats) if (occupants.TryGetValue(s.Seat, out var c)) s.Occupant = c;
        }

        public bool ServerTakeSeat(Customer c, out Vector3 position, out Vector3 facing, out Vector3 glassDrop)
        {
            position = facing = glassDrop = Vector3.zero;
            RefreshSeats();
            int free = 0;
            foreach (var s in _seats) if (SeatAvailable(s)) free++;
            if (free == 0) return false;

            // With mates already sat down? Take the free seat nearest to them.
            SeatSlot chosen = null;
            if (c.GroupId != 0)
            {
                float best = 3.5f;
                foreach (var mate in _seats)
                {
                    if (mate.Occupant == null || mate.Occupant.GroupId != c.GroupId) continue;
                    foreach (var s in _seats)
                    {
                        if (!SeatAvailable(s)) continue;
                        float d = Vector3.Distance(s.Seat.position, mate.Seat.position);
                        if (d < best) { best = d; chosen = s; }
                    }
                }
            }

            if (chosen == null)
            {
                int pick = Random.Range(0, free);
                foreach (var s in _seats)
                    if (SeatAvailable(s) && pick-- == 0) { chosen = s; break; }
            }
            if (chosen == null) return false;

            chosen.Occupant = c;
            Transform seat = chosen.Seat;
            position = seat.position;
            facing = seat.forward;
            glassDrop = FindGlassSpot(seat);
            return true;
        }

        /// <summary>SERVER: what they're sat on, for the sit animation: 1 = chair/sofa/bench, 2 = bar stool.</summary>
        public byte ServerSeatKind(Customer c)
        {
            foreach (var s in _seats)
            {
                if (s.Occupant != c || s.Seat == null) continue;
                var p = s.Seat.GetComponentInParent<Placeable>();
                if (p != null && !p.IsDecor && p.Furniture == FurnitureType.PoolTable) return 0; // watching spots: they stand
                return (byte)(p != null && !p.IsDecor && p.Furniture == FurnitureType.Stool ? 2 : 1);
            }
            return 1;
        }

        /// <summary>
        /// Where a seated customer puts their glass: the nearest surface at table/bar height in front of
        /// them (table, high table, the bar...), or the floor beside them if there isn't one.
        /// </summary>
        public static Vector3 FindGlassSpot(Transform seat)
        {
            for (float ahead = 0.35f; ahead <= 0.95f; ahead += 0.15f)
            {
                Vector3 probe = seat.position + seat.forward * ahead + Vector3.up * 1.6f;
                if (Physics.Raycast(probe, Vector3.down, out var hit, 1.55f, ~0, QueryTriggerInteraction.Ignore))
                {
                    float height = hit.point.y - seat.position.y;
                    int layer = hit.collider.gameObject.layer;
                    if (height > 0.45f && height < 1.3f && layer != Player.GameLayers.Npc && layer != Player.GameLayers.Player)
                        return hit.point + Vector3.up * 0.09f;
                }
            }
            return seat.position + seat.right * 0.4f + Vector3.up * 0.1f;
        }

        /// <summary>Somewhere random in an open customer area (troublemakers wander about).</summary>
        public Vector3 RandomPublicPoint()
        {
            for (int attempt = 0; attempt < 8; attempt++)
            {
                RefreshSeats();
                Vector3 basePos = _seats.Count > 0 ? _seats[Random.Range(0, _seats.Count)].Seat.position : transform.position;
                Vector2 jitter = Random.insideUnitCircle * 1.5f;
                Vector3 p = basePos + new Vector3(jitter.x, 0f, jitter.y);
                if (PubZones.IsPublic(p + Vector3.up) && NavMesh.SamplePosition(p, out var hit, 1f, NavMesh.AllAreas))
                    return hit.position;
            }
            return StandingPosition();
        }

        // ---------------------------------------------------------------- standing about

        private readonly Dictionary<Customer, Vector3> _standing = new();

        /// <summary>
        /// SERVER: somewhere to stand with a drink: next to their mates if they're stood up, otherwise near the
        /// bar or anywhere in a customer area, clear of furniture, the bar queue and other people.
        /// </summary>
        public bool ServerTakeStandingSpot(Customer c, out Vector3 position, out Vector3 facing)
        {
            position = facing = Vector3.zero;
            ServerReleaseStanding(c);
            var floor = PubCapacity.CustomerFloor;
            if (floor.Count == 0) return false;

            // Who to stand with: a mate who's already standing.
            Vector3? near = null;
            foreach (var pair in _standing)
                if (pair.Key != null && pair.Key != c && c.GroupId != 0 && pair.Key.GroupId == c.GroupId) { near = pair.Value; break; }
            var bars = BarSpots();

            for (int attempt = 0; attempt < 30; attempt++)
            {
                Vector3 p;
                if (near.HasValue && attempt < 15)
                {
                    Vector2 ring = Random.insideUnitCircle.normalized * Random.Range(0.8f, 1.3f);
                    p = near.Value + new Vector3(ring.x, 0f, ring.y);
                    if (!PubZones.IsPublic(p + Vector3.up)) continue;
                }
                else p = floor[Random.Range(0, floor.Count)] + new Vector3(Random.Range(-0.2f, 0.2f), 0f, Random.Range(-0.2f, 0.2f));

                if (!StandingClear(p, c, bars)) continue;
                if (!NavMesh.SamplePosition(p, out var hit, 0.4f, NavMesh.AllAreas)) continue;
                position = hit.position;
                // Face their mate, or the nearest bit of bar, or just somewhere.
                Vector3 look = near ?? NearestBarSpot(position, bars) ?? (position + Random.insideUnitSphere);
                facing = look - position;
                facing.y = 0f;
                if (facing.sqrMagnitude < 0.01f) facing = Vector3.forward;
                _standing[c] = position;
                return true;
            }
            return false;
        }

        private bool StandingClear(Vector3 p, Customer c, List<Transform> bars)
        {
            int mask = ~((1 << Player.GameLayers.PlayerIndex) | (1 << Player.GameLayers.NpcIndex) | (1 << 2) | (1 << 10));
            if (Physics.CheckSphere(p + Vector3.up * 0.9f, 0.32f, mask, QueryTriggerInteraction.Ignore)) return false;
            foreach (var b in bars) if (b != null && (b.position - p).sqrMagnitude < 1.6f * 1.6f) return false; // keep the bar clear
            foreach (var pair in _standing) if (pair.Key != c && (pair.Value - p).sqrMagnitude < 0.75f * 0.75f) return false;
            return true;
        }

        private static Vector3? NearestBarSpot(Vector3 from, List<Transform> bars)
        {
            Vector3? best = null;
            float bestDistance = 6f * 6f;
            foreach (var b in bars)
            {
                if (b == null) continue;
                float d = (b.position - from).sqrMagnitude;
                if (d < bestDistance) { bestDistance = d; best = b.position; }
            }
            return best;
        }

        public void ServerReleaseStanding(Customer c) => _standing.Remove(c);

        public Vector3 StandingPosition()
        {
            Vector3 centre = standingArea != null ? standingArea.position : ExitPosition;
            Vector2 offset = Random.insideUnitCircle * 0.9f;
            return centre + new Vector3(offset.x, 0f, offset.y);
        }

        // ---------------------------------------------------------------- toilets

        // Cubicles and basins are placed in build mode (Building.ToiletCubicle / HandBasin).
        public bool HasToilets => Building.ToiletCubicle.AnyUsable;

        /// <summary>Outside the door of the nearest cubicle.</summary>
        public Vector3 ToiletQueuePosition(Vector3 from)
        {
            var cubicle = Building.ToiletCubicle.NearestUsable(from);
            return cubicle != null ? cubicle.QueuePoint : ExitPosition;
        }

        /// <summary>The nearest hand basin (or just outside the cubicles if there's none).</summary>
        public Vector3 HandSinkPosition(Vector3 from)
        {
            var basin = Building.HandBasin.NearestUsable(from);
            return basin != null ? basin.StandSpot.position : ToiletQueuePosition(from);
        }

        /// <summary>SERVER: grab the nearest free cubicle. False = all engaged, wait in the queue.</summary>
        public bool ServerTryTakeToilet(Customer c, out Transform spot)
        {
            spot = null;
            if (!HasToilets) return false;
            Building.ToiletCubicle best = null;
            float bestDistance = float.MaxValue;
            foreach (var cubicle in Building.ToiletCubicle.All)
            {
                if (cubicle == null || !cubicle.Usable) continue;
                if (_toiletOccupants.TryGetValue(cubicle, out var occupant) && occupant != null && occupant.IsSpawned && occupant != c) continue;
                float d = (cubicle.transform.position - c.transform.position).sqrMagnitude;
                if (d < bestDistance) { best = cubicle; bestDistance = d; }
            }
            if (best == null) return false;
            ServerReleaseToilet(c);
            _toiletOccupants[best] = c;
            spot = best.UseSpot;
            if (best.IsDirty) c.ServerAdjustMood(-0.15f, Loc.T("the toilets were filthy"), Random.value < 0.5f ? Loc.T("Urgh! Does nobody clean these?") : Loc.T("The STATE of this toilet..."));
            best.ServerAddMess(0.1f + 0.15f * c.Drunkenness); // every visit leaves its mark (more when they've had a few)
            return true;
        }

        private static readonly List<Building.ToiletCubicle> ToiletScratch = new();

        public void ServerReleaseToilet(Customer c)
        {
            ToiletScratch.Clear();
            foreach (var pair in _toiletOccupants)
                if (pair.Key == null || pair.Value == c || pair.Value == null) ToiletScratch.Add(pair.Key);
            foreach (var key in ToiletScratch)
            {
                _toiletOccupants.Remove(key);
                if (key != null) key.ServerSetEngaged(false); // (in case they were thrown out mid-visit)
            }
        }

        /// <summary>Free every place this customer held (bar spot, queue slot, seat, cubicle).</summary>
        public void ServerReleaseEverything(Customer c)
        {
            ServerReleaseToilet(c);
            ServerReleaseBarSpot(c);
            ServerReleaseStanding(c);
            if (_queue.Remove(c)) ShuffleQueueForward();
            foreach (var s in _seats)
                if (s.Occupant == c) s.Occupant = null;
        }

        public void ServerOnCustomerGone(Customer c)
        {
            ServerReleaseEverything(c);
            _active.Remove(c);
        }

        [SerializeField, Tooltip("A beer spill on the floor (drunk customers make these).")] private NetworkObject spillPrefab;
        [SerializeField, Tooltip("Most spills lying about at once.")] private int maxSpills = 10;

        /// <summary>SERVER: a customer's slopped their pint on the floor here.</summary>
        public void ServerSpawnSpill(Vector3 position)
        {
            if (spillPrefab == null || Bar.Spill.All.Count >= maxSpills) return;
            if (!UnityEngine.AI.NavMesh.SamplePosition(position, out var hit, 0.8f, UnityEngine.AI.NavMesh.AllAreas)) return;
            var spill = Instantiate(spillPrefab, hit.position + Vector3.up * 0.005f, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
            spill.DontDestroyWithOwner = true;
            spill.Spawn();
        }

        public void ServerSpawnEmptyGlass(Vector3 position)
        {
            if (glassPrefab == null) return;
            NetworkObject glass = Instantiate(glassPrefab, position, Quaternion.identity);
            glass.DontDestroyWithOwner = true;
            glass.Spawn();
            glass.GetComponent<PintGlass>().ServerSetDirty(true); // every glass the pub owns comes back to be washed
        }

        private static bool SeatAvailable(SeatSlot s)
        {
            if (s.Seat == null || (s.Occupant != null && s.Occupant.IsSpawned)) return false;
            if (s.Expansion >= 0 && !ExpansionManager.IsUnlocked((ExpansionId)s.Expansion)) return false;
            // Seats in a part of the pub painted "staff only" are off limits.
            return s.Seat.gameObject.activeInHierarchy && PubZones.IsPublic(s.Seat.position + Vector3.up);
        }

        private Transform FreeBarSpot()
        {
            // Forget spots whose bar has been moved or sold.
            var stale = new List<Transform>();
            foreach (var kv in _barOccupants) if (kv.Key == null || kv.Value == null || !kv.Value.IsSpawned) stale.Add(kv.Key);
            foreach (var s in stale) _barOccupants.Remove(s);

            foreach (var s in BarSpots())
                if (!_barOccupants.ContainsKey(s)) return s;
            return null;
        }

        private void ShuffleQueueForward()
        {
            for (int i = 0; i < _queue.Count; i++)
                _queue[i].ServerQueueAt(QueuePosition(i));
        }
    }
}
