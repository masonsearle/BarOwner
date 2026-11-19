using System;
using BarOwner.Building;
using BarOwner.Day;
using BarOwner.Interaction;
using BarOwner.Player;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;
using Random = UnityEngine.Random;

namespace BarOwner.Games
{
    /// <summary>One dart in the board: where it landed (board coordinates, metres from the bull) and what it scored.</summary>
    public struct DartHit : INetworkSerializable, IEquatable<DartHit>
    {
        public Vector2 Position;
        public int Score;
        public FixedString32Bytes Label; // "T20", "D16", "BULL", "Miss"

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref Score);
            serializer.SerializeValue(ref Label);
        }

        public bool Equals(DartHit other) => Position == other.Position && Score == other.Score && Label.Equals(other.Label);
        public override bool Equals(object obj) => obj is DartHit other && Equals(other);
        public override int GetHashCode() => Position.GetHashCode() ^ Score;
    }

    /// <summary>
    /// The dartboard (placed in build mode, one per pub). Stand behind the oche, look at the board and press E to throw:
    /// the dart goes roughly where you're looking (with a bit of wobble). Three darts a turn, proper
    /// dartboard scoring (trebles, doubles, bull), and the best turn of the night goes on the chalkboard.
    /// Customers play too when nobody else is using it.
    /// </summary>
    public class DartBoard : NetworkBehaviour, IInteractable, ILongReach
    {
        public float Reach => ILongReach.MaxReach;

        public static DartBoard Instance { get; private set; }

        private static readonly int[] Segments = { 20, 1, 18, 4, 13, 6, 10, 15, 2, 17, 3, 19, 7, 16, 8, 11, 14, 9, 12, 5 };

        // Real board dimensions (metres from the centre).
        private const float Bull = 0.00635f, OuterBull = 0.016f, TrebleIn = 0.099f, TrebleOut = 0.107f,
                            DoubleIn = 0.162f, DoubleOut = 0.170f, BoardEdge = 0.225f;

        [SerializeField, Tooltip("Centre of the board face; forward points out of the board into the room.")] private Transform face;
        [SerializeField, Tooltip("Where you stand to throw (customers walk here).")] private Transform oche;
        [SerializeField] private GameObject[] dartVisuals;
        [SerializeField] private Text scoreText;
        [SerializeField] private float minDistance = 1.8f;
        [SerializeField] private float maxDistance = 3.4f;
        [SerializeField, Tooltip("How far (m) a player's dart wanders from where they aimed.")] private float playerSpread = 0.035f;

        private NetworkList<DartHit> _hits;
        private readonly NetworkVariable<FixedString32Bytes> _thrower = new();
        private readonly NetworkVariable<int> _best = new();
        private readonly NetworkVariable<FixedString32Bytes> _bestName = new();

        private float _nextThrowAllowed;
        private float _playerUsedAt = -999f;
        private object _reservedBy;
        private float _reservedUntil;
        private int _bestDay = -1;

        public Vector3 OchePosition => oche != null ? oche.position : transform.position - transform.forward * 2.3f;
        public Vector3 FacePosition => face != null ? face.position : transform.position;
        public static bool Available => Instance != null && Instance.IsSpawned && PubZones.IsPublic(Instance.OchePosition + Vector3.up);

        private void Awake() => _hits = new NetworkList<DartHit>();

        public override void OnNetworkSpawn()
        {
            Instance = this;
            _hits.OnListChanged += OnHitsChanged;
            _best.OnValueChanged += (_, _) => RefreshText();
            _thrower.OnValueChanged += (_, _) => RefreshText();
            RefreshDarts();
            RefreshText();
        }

        public override void OnNetworkDespawn()
        {
            _hits.OnListChanged -= OnHitsChanged;
            if (Instance == this) Instance = null;
        }

        // ---------------------------------------------------------------- scoring

        /// <summary>Score for a dart at this board position (x = right as you look at it, y = up).</summary>
        public static (int score, string label) Score(Vector2 p)
        {
            float r = p.magnitude;
            if (r <= Bull) return (50, "BULL");
            if (r <= OuterBull) return (25, "25");
            if (r > DoubleOut) return (0, r > BoardEdge ? "Miss" : "Out");

            float angle = Mathf.Atan2(p.x, p.y) * Mathf.Rad2Deg; // 0 = straight up (the 20), clockwise positive
            if (angle < 0f) angle += 360f;
            int number = Segments[Mathf.FloorToInt((angle + 9f) / 18f) % 20];

            if (r >= TrebleIn && r <= TrebleOut) return (number * 3, $"T{number}");
            if (r >= DoubleIn) return (number * 2, $"D{number}");
            return (number, number.ToString());
        }

        private Vector3 ViewerRight => face != null ? -face.right : Vector3.forward;

        private Vector3 BoardToWorld(Vector2 p) =>
            FacePosition + ViewerRight * p.x + Vector3.up * p.y + (face != null ? face.forward : Vector3.left) * 0.03f;

        // ---------------------------------------------------------------- players

        public string GetPrompt(PlayerInteractor interactor)
        {
            if (!Available) return null;
            if (interactor.Held != null) return "~Dartboard (put down what you're holding)";
            float d = HorizontalDistance(interactor.transform.position);
            if (d < minDistance) return "~Step back behind the oche to throw";
            if (d > maxDistance) return "~Dartboard: get to the oche to throw";
            return _hits.Count >= 3 ? "Throw a dart (new turn)" : $"Throw a dart ({_hits.Count + 1} of 3)";
        }

        public void Interact(PlayerInteractor interactor)
        {
            if (!Available || interactor.Held != null || Time.time < _nextThrowAllowed) return;
            var cam = interactor.CameraTransform;
            if (cam == null) return;
            _nextThrowAllowed = Time.time + 0.5f;

            // Where on the board are we looking? Then add the wobble every player has.
            var plane = new Plane(face.forward, FacePosition);
            var ray = new Ray(cam.position, cam.forward);
            if (!plane.Raycast(ray, out float enter)) return;
            Vector3 hit = ray.GetPoint(enter) - FacePosition;
            var p = new Vector2(Vector3.Dot(hit, ViewerRight), Vector3.Dot(hit, Vector3.up));
            float sway = Mathf.PerlinNoise(Time.time * 0.8f, 0.3f) - 0.5f;
            p += Random.insideUnitCircle * playerSpread + new Vector2(sway, Mathf.PerlinNoise(0.7f, Time.time * 0.8f) - 0.5f) * 0.03f;
            ThrowRpc(p);
        }

        [Rpc(SendTo.Server)]
        private void ThrowRpc(Vector2 position, RpcParams rpcParams = default)
        {
            if (!Available) return;
            if (!NetworkManager.ConnectedClients.TryGetValue(rpcParams.Receive.SenderClientId, out var client) || client.PlayerObject == null) return;
            float d = HorizontalDistance(client.PlayerObject.transform.position);
            if (d < minDistance - 0.3f || d > maxDistance + 0.5f) return;

            _playerUsedAt = Time.time;
            _reservedBy = null; // players always get the board
            string name = $"Player {rpcParams.Receive.SenderClientId + 1}";
            ServerAddDart(position, name, null);
        }

        // ---------------------------------------------------------------- customers

        /// <summary>SERVER: a customer wants a game. True = the board's theirs for a while.</summary>
        public bool ServerTryReserve(object who, float seconds)
        {
            if (!IsServer || !Available) return false;
            if (Time.time - _playerUsedAt < 20f) return false;                  // someone's playing
            if (_reservedBy != null && _reservedBy != who && Time.time < _reservedUntil) return false;
            _reservedBy = who;
            _reservedUntil = Time.time + seconds;
            return true;
        }

        public void ServerRelease(object who)
        {
            if (_reservedBy == who) _reservedBy = null;
        }

        public bool ServerIsReservedBy(object who) => _reservedBy == who && Time.time < _reservedUntil;

        /// <summary>SERVER: a customer throws, aiming for treble 20. Skill 0..1; drunk darts go anywhere.</summary>
        public (int score, string label, int turnTotal, bool turnOver) ServerNpcThrow(string name, float skill, float drunk)
        {
            float spread = Mathf.Lerp(0.075f, 0.022f, Mathf.Clamp01(skill)) + drunk * 0.07f;
            Vector2 aim = new(0f, 0.103f); // T20
            Vector2 p = aim + new Vector2(Gaussian(), Gaussian()) * spread;
            return ServerAddDart(p, name, null);
        }

        private static float Gaussian()
        {
            // Box-Muller
            float u1 = 1f - Random.value, u2 = Random.value;
            return Mathf.Sqrt(-2f * Mathf.Log(u1)) * Mathf.Sin(2f * Mathf.PI * u2);
        }

        // ---------------------------------------------------------------- shared

        private (int, string, int, bool) ServerAddDart(Vector2 p, string name, object _)
        {
            // Best-of-the-night resets each day.
            int day = DayClock.Instance != null ? DayClock.Instance.Day : 0;
            if (day != _bestDay) { _bestDay = day; _best.Value = 0; _bestName.Value = default; }

            // A new turn (or a new player) clears the board.
            if (_hits.Count >= 3 || _thrower.Value.ToString() != name)
            {
                _hits.Clear();
                _thrower.Value = new FixedString32Bytes(name.Length > 28 ? name.Substring(0, 28) : name);
            }

            var (score, label) = Score(p);
            if (p.magnitude > 0.4f) p = p.normalized * 0.4f; // bounced off the wall, landed near-ish
            _hits.Add(new DartHit { Position = p, Score = score, Label = new FixedString32Bytes(label) });

            int total = 0;
            foreach (var h in _hits) total += h.Score;
            bool turnOver = _hits.Count >= 3;
            if (turnOver)
            {
                if (total > _best.Value)
                {
                    _best.Value = total;
                    _bestName.Value = _thrower.Value;
                }
                if (total == 180) DayClock.Instance?.ServerAnnounce($"ONE HUNDRED AND EIGHTYYYY! ({_thrower.Value})", 4f);
                else if (total >= 100) DayClock.Instance?.ServerAnnounce($"{_thrower.Value}: {total} on the darts!", 2.5f);
            }
            return (score, label, total, turnOver);
        }

        private float HorizontalDistance(Vector3 position)
        {
            Vector3 d = position - FacePosition;
            d.y = 0f;
            return d.magnitude;
        }

        // ---------------------------------------------------------------- visuals

        private void OnHitsChanged(NetworkListEvent<DartHit> change)
        {
            RefreshDarts();
            RefreshText();
        }

        private void RefreshDarts()
        {
            if (dartVisuals == null) return;
            for (int i = 0; i < dartVisuals.Length; i++)
            {
                if (dartVisuals[i] == null) continue;
                bool show = _hits != null && i < _hits.Count;
                dartVisuals[i].SetActive(show);
                if (!show) continue;
                dartVisuals[i].transform.position = BoardToWorld(_hits[i].Position);
                if (face != null) dartVisuals[i].transform.rotation = Quaternion.LookRotation(face.forward);
            }
        }

        private void RefreshText()
        {
            if (scoreText == null || _hits == null) return;
            string darts = "";
            int total = 0;
            foreach (var h in _hits)
            {
                darts += (darts.Length > 0 ? "  " : "") + h.Label;
                total += h.Score;
            }
            string turn = _hits.Count == 0 ? "Step up to the oche!" : $"{_thrower.Value}: {darts}  =  <b>{total}</b>";
            string best = _best.Value > 0 ? $"\n<size=26>Best tonight: {_best.Value} ({_bestName.Value})</size>" : "";
            scoreText.text = turn + best;
        }
    }
}
