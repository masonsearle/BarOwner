using System.Collections.Generic;
using BarOwner.Economy;
using BarOwner.Interaction;
using BarOwner.Localization;
using BarOwner.Player;
using Unity.Netcode;
using UnityEngine;

namespace BarOwner.Bar
{
    /// <summary>
    /// One optic on a spirits back bar: hold a glass up to it and press E for a 25 ml shot (up to three in a glass).
    /// Holding a delivered box of this spirit, E puts it on.
    /// </summary>
    public class SpiritOptic : NetworkBehaviour, IInteractable
    {
        public static readonly List<SpiritOptic> All = new();

        [SerializeField] private SpiritKind kind = SpiritKind.Gin;
        [SerializeField, Tooltip("The bottle (tinted by the spirit, hidden when it's run out).")] private Renderer bottle;

        public SpiritKind Kind => kind;

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            if (bottle != null)
            {
                var block = new MaterialPropertyBlock();
                block.SetColor("_BaseColor", Spirits.BottleColour(kind));
                bottle.SetPropertyBlock(block);
            }
        }

        public override void OnNetworkDespawn() => All.Remove(this);

        public string GetPrompt(PlayerInteractor interactor)
        {
            int shots = Drinks.ShotsOf(kind);
            var box = interactor.Held != null ? interactor.Held.GetComponent<BottleCrate>() : null;
            if (box != null && box.Spirit != SpiritKind.None) return Loc.F("Put the {0} on the optic", Spirits.Name(box.Spirit));
            var glass = SpiritsBar.HeldGlass(interactor);
            if (glass == null) return Loc.F("~{0} optic: {1} shots left. Hold a glass up to it for a shot", Spirits.Name(kind), shots);
            if (glass.IsDirty) return Loc.T("~That glass needs washing first");
            if (shots <= 0) return Loc.F("~Out of {0}! Order a bottle on the laptop (Orders)", Spirits.Name(kind));
            return Loc.F("A shot of {0} ({1} left)", Spirits.Name(kind), shots);
        }

        public void Interact(PlayerInteractor interactor)
        {
            var box = interactor.Held != null ? interactor.Held.GetComponent<BottleCrate>() : null;
            if (box != null && box.Spirit != SpiritKind.None)
            {
                var bar = GetComponentInParent<SpiritsBar>();
                if (bar != null) bar.ClientStock(box);
                return;
            }
            var glass = SpiritsBar.HeldGlass(interactor);
            if (glass != null && !glass.IsDirty) ShotRpc(glass.NetworkObject);
        }

        [Rpc(SendTo.Server)]
        private void ShotRpc(NetworkObjectReference glassRef, RpcParams rpcParams = default)
        {
            var glass = SpiritsBar.ServerHeldGlass(glassRef, rpcParams.Receive.SenderClientId, transform.position);
            var ledger = PubLedger.Instance;
            if (glass == null || ledger == null || glass.IsDirty) return;
            if (glass.Mix.Shots >= 3) { Day.DayClock.Instance?.ServerAnnounce(Loc.T("Three shots is plenty."), 1.5f); return; }
            if (!ledger.ServerAddShots(kind, -1)) return;
            glass.ServerAddShot(kind);
            FxRpc();
        }

        [Rpc(SendTo.Everyone)]
        private void FxRpc() => Audio.Sfx.At(Audio.Sfx.TapPull, transform.position, 0.5f, 0.12f, 10f);
    }
}
