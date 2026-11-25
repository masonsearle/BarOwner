using System.Collections.Generic;
using BarOwner.Player;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Interaction
{
    /// <summary>
    /// Something dirty you clean by holding [E] on it (a spill, a grubby toilet). Players hold to clean;
    /// staff (cleaners) call <see cref="ServerCleanStep"/>. The server keeps the progress.
    /// </summary>
    public abstract class HoldToClean : NetworkBehaviour, IHoldInteractable, IHandPose
    {
        // Scrubbing round the spot you're looking at.
        public virtual HandAction HandAction => HandAction.Scrub;
        public virtual bool TryGetHandPoint(out Vector3 point) { point = default; return false; }

        /// <summary>Everything that can be cleaned (cleaners look through these).</summary>
        public static readonly List<HoldToClean> AllCleanable = new();

        [SerializeField, Tooltip("Seconds of holding [E] to clean it.")] protected float cleanSeconds = 2f;

        private readonly HashSet<ulong> _cleaners = new();
        private float _progress;

        /// <summary>Dirty enough to be worth cleaning.</summary>
        public abstract bool NeedsCleaning { get; }

        /// <summary>What holding [E] does, e.g. "Mop up the spill".</summary>
        protected abstract string CleanPrompt { get; }

        /// <summary>Info prompt when it's clean (null = no prompt).</summary>
        protected virtual string CleanInfo => null;

        /// <summary>Where a cleaner stands to do it.</summary>
        public virtual Vector3 CleanPosition => transform.position;

        /// <summary>SERVER: it's clean now.</summary>
        protected abstract void ServerCleaned();

        protected virtual void OnEnable() => AllCleanable.Add(this);
        protected virtual void OnDisable() => AllCleanable.Remove(this);

        public string GetPrompt(PlayerInteractor interactor)
        {
            if (!IsSpawned) return null;
            if (!NeedsCleaning) return CleanInfo;
            if (interactor.Held != null) return Loc.T("~Hands full");
            return CleanPrompt;
        }

        public void Interact(PlayerInteractor interactor) { } // hold-to-use: see HoldStart

        public void HoldStart(PlayerInteractor interactor) => StartCleanRpc();
        public void HoldEnd(PlayerInteractor interactor) => StopCleanRpc();

        [Rpc(SendTo.Server)]
        private void StartCleanRpc(RpcParams rpcParams = default) => _cleaners.Add(rpcParams.Receive.SenderClientId);

        [Rpc(SendTo.Server)]
        private void StopCleanRpc(RpcParams rpcParams = default) => _cleaners.Remove(rpcParams.Receive.SenderClientId);

        /// <summary>SERVER: a member of staff scrubs for <paramref name="seconds"/>. True once it's clean.</summary>
        public bool ServerCleanStep(float seconds)
        {
            if (!IsServer || !IsSpawned) return true;
            if (!NeedsCleaning) return true;
            _progress += seconds;
            if (_progress < cleanSeconds) return false;
            _progress = 0f;
            ServerCleaned();
            return true;
        }

        protected virtual void Update()
        {
            if (!IsServer || !IsSpawned || _cleaners.Count == 0) return;
            if (!NeedsCleaning) { _cleaners.Clear(); _progress = 0f; return; }
            _progress += Time.deltaTime;
            if (_progress < cleanSeconds) return;
            _progress = 0f;
            _cleaners.Clear();
            ServerCleaned();
        }
    }
}
