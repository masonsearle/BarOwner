using BarOwner.Interaction;
using BarOwner.Player;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.Bar
{
    /// <summary>
    /// The rack of clean pint glasses. Take one (it spawns in your hand) or put a clean empty one back.
    /// The number of clean glasses is the pub's stock, kept by the <see cref="GlassSink"/>: when the
    /// rack's empty, someone needs to wash up.
    /// </summary>
    public class GlassRack : NetworkBehaviour, IInteractable
    {
        [SerializeField] private NetworkObject glassPrefab;
        [SerializeField] private Transform spawnPoint;
        [SerializeField] private Text countLabel;
        [SerializeField, Tooltip("Glass models on the rack, shown up to the clean count.")] private GameObject[] rackGlasses;

        private int _shown = -1;

        public string GetPrompt(PlayerInteractor interactor)
        {
            var sink = GlassSink.Instance;
            if (!IsSpawned || glassPrefab == null || sink == null) return null;

            var held = interactor.Held != null ? interactor.Held.GetComponent<PintGlass>() : null;
            if (held != null)
            {
                if (held.IsDirty) return Loc.T("~That glass is dirty: wash it in the sink");
                if (!held.IsEmpty) return Loc.T("~Glass rack (it's got a drink in it)");
                return Loc.T("Put the glass back on the rack");
            }
            if (interactor.Held != null) return Loc.T("~Glass rack (hands full)");
            if (sink.Clean <= 0) return Loc.T("~No clean glasses! Wash some at the sink");
            return Loc.F("Take a pint glass ({0} clean)", sink.Clean);
        }

        public void Interact(PlayerInteractor interactor)
        {
            var held = interactor.Held != null ? interactor.Held.GetComponent<PintGlass>() : null;
            if (held != null) ReturnGlassRpc(held.NetworkObject);
            else if (interactor.Held == null) TakeGlassRpc();
        }

        [Rpc(SendTo.Server)]
        private void TakeGlassRpc(RpcParams rpcParams = default)
        {
            var sink = GlassSink.Instance;
            if (sink == null || !sink.ServerTakeClean()) return;

            ulong sender = rpcParams.Receive.SenderClientId;
            Transform at = spawnPoint != null ? spawnPoint : transform;
            NetworkObject glass = Instantiate(glassPrefab, at.position, at.rotation);
            glass.DontDestroyWithOwner = true;
            glass.SpawnWithOwnership(sender);
            glass.GetComponent<Grabbable>().ServerGrantTo(sender);
        }

        [Rpc(SendTo.Server)]
        private void ReturnGlassRpc(NetworkObjectReference glassRef, RpcParams rpcParams = default)
        {
            if (!glassRef.TryGet(out NetworkObject obj)) return;
            var glass = obj.GetComponent<PintGlass>();
            if (glass == null || glass.Grabbable.HolderId != rpcParams.Receive.SenderClientId) return;
            if (glass.IsDirty || !glass.IsEmpty) return;
            if (Vector3.Distance(obj.transform.position, transform.position) > 3f) return;
            obj.Despawn();
            GlassSink.Instance?.ServerAddClean();
        }

        private void Update()
        {
            var sink = GlassSink.Instance;
            int clean = sink != null && sink.IsSpawned ? sink.Clean : 0;
            if (clean == _shown) return;
            _shown = clean;
            if (countLabel != null) countLabel.text = clean > 0 ? $"{clean} clean" : Loc.T("NO GLASSES");
            if (rackGlasses == null) return;
            for (int i = 0; i < rackGlasses.Length; i++)
                if (rackGlasses[i] != null) rackGlasses[i].SetActive(i < clean);
        }
    }
}
