using System.Collections.Generic;
using BarOwner.Interaction;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Building
{
    /// <summary>
    /// A toilet cubicle placed in build mode. Customers queue outside its door, use it, then wash their
    /// hands at the nearest <see cref="HandBasin"/>. Every use makes it a bit grubbier (more when they're
    /// drunk); once it's dirty customers notice and moan, until someone holds [E] on it to clean it (or a
    /// cleaner does). Only counts once its room is open.
    /// </summary>
    public class ToiletCubicle : HoldToClean
    {
        public static readonly List<ToiletCubicle> All = new();

        /// <summary>Mess at which it counts as dirty (customers notice, cleaners come).</summary>
        public const float DirtyAt = 0.55f;

        [SerializeField, Tooltip("Where a customer stands inside; forward = facing out of the door.")] private Transform useSpot;
        [SerializeField, Tooltip("How far outside the door to wait (m).")] private float queueDistance = 1.3f;
        [SerializeField, Tooltip("Shown once it's dirty.")] private GameObject messVisual;
        [Header("Door (shuts while someone's in)")]
        [SerializeField] private Transform door;
        [SerializeField] private Quaternion doorOpen = Quaternion.identity;
        [SerializeField] private Quaternion doorClosed = Quaternion.identity;
        [SerializeField] private float doorSpeed = 4f;

        private readonly NetworkVariable<float> _mess = new(0f);
        private readonly NetworkVariable<bool> _engaged = new(false);
        private float _doorT;

        /// <summary>Someone's in there with the door shut.</summary>
        public bool Engaged => _engaged.Value;

        /// <summary>SERVER: a customer's gone in (door shuts) or come out (door opens).</summary>
        public void ServerSetEngaged(bool engaged)
        {
            if (IsServer) _engaged.Value = engaged;
        }

        protected override void Update()
        {
            base.Update();
            if (door == null) return;
            float target = _engaged.Value ? 1f : 0f;
            if (Mathf.Approximately(_doorT, target)) return;
            _doorT = Mathf.MoveTowards(_doorT, target, Time.deltaTime * doorSpeed);
            door.localRotation = Quaternion.Slerp(doorOpen, doorClosed, Mathf.SmoothStep(0f, 1f, _doorT));
        }

        public Transform UseSpot => useSpot != null ? useSpot : transform;

        /// <summary>Just outside the door.</summary>
        public Vector3 QueuePoint => UseSpot.position + UseSpot.forward * queueDistance;

        /// <summary>In an open part of the building (not boarded up).</summary>
        public bool Usable => PubZones.IsIndoorOpen(transform.position + Vector3.up);

        public float Mess => _mess.Value;
        public bool IsDirty => _mess.Value >= DirtyAt;

        public override bool NeedsCleaning => _mess.Value >= 0.2f;
        protected override string CleanPrompt => IsDirty ? Loc.T("Clean the toilet (it's minging)") : Loc.T("Give the toilet a clean");
        protected override string CleanInfo => Loc.T("~Toilet (clean)");
        public override Vector3 CleanPosition => UseSpot.position;

        protected override void OnEnable()
        {
            base.OnEnable();
            All.Add(this);
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            All.Remove(this);
        }

        public override void OnNetworkSpawn()
        {
            _mess.OnValueChanged += OnMessChanged;
            _engaged.OnValueChanged += OnEngagedChanged;
            OnMessChanged(0f, _mess.Value);
        }

        public override void OnNetworkDespawn()
        {
            _mess.OnValueChanged -= OnMessChanged;
            _engaged.OnValueChanged -= OnEngagedChanged;
        }

        // In: the door bangs shut behind them. Out: a flush, then the door.
        private void OnEngagedChanged(bool previous, bool current)
        {
            Vector3 at = UseSpot.position + Vector3.up;
            if (current) Audio.Sfx.AtDelayed(Audio.Sfx.DoorClose, at, 0.35f, 0.6f);
            else
            {
                Audio.Sfx.At(Audio.Sfx.Flush, at, 0.55f, 0.05f, 16f);
                Audio.Sfx.AtDelayed(Audio.Sfx.DoorClose, at, 0.9f, 0.4f);
            }
        }

        private void OnMessChanged(float previous, float current)
        {
            if (messVisual != null) messVisual.SetActive(current >= DirtyAt);
            if (previous < DirtyAt && current >= DirtyAt) UI.PubAlerts.Raise(Loc.T("A toilet needs cleaning: customers are noticing"), UI.AlertKind.Warning);
        }

        /// <summary>SERVER: someone's used it.</summary>
        public void ServerAddMess(float amount)
        {
            if (IsServer) _mess.Value = Mathf.Clamp01(_mess.Value + amount);
        }

        protected override void ServerCleaned() => _mess.Value = 0f;

        /// <summary>SERVER: the overnight cleaner's been round.</summary>
        public void ServerResetMess()
        {
            if (IsServer) _mess.Value = 0f;
        }

        public static bool AnyUsable
        {
            get
            {
                foreach (var c in All) if (c != null && c.Usable) return true;
                return false;
            }
        }

        /// <summary>How many usable cubicles are dirty.</summary>
        public static int DirtyCount
        {
            get
            {
                int n = 0;
                foreach (var c in All) if (c != null && c.Usable && c.IsDirty) n++;
                return n;
            }
        }

        public static ToiletCubicle NearestUsable(Vector3 from)
        {
            ToiletCubicle best = null;
            float bestDistance = float.MaxValue;
            foreach (var c in All)
            {
                if (c == null || !c.Usable) continue;
                float d = (c.transform.position - from).sqrMagnitude;
                if (d < bestDistance) { best = c; bestDistance = d; }
            }
            return best;
        }
    }
}
