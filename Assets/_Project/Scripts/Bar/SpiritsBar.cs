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
    /// The spirits back bar (GDD M27 phase 3): optics of gin, vodka, rum and whisky on a brass rail, a mixer gun and a
    /// tray of ice and garnish. Players build mixed drinks in a glass bit by bit; staff make them for orders.
    /// Stock is pub-wide (PubLedger shots); a delivered box of a spirit is put on the optics here (E).
    /// </summary>
    public class SpiritsBar : NetworkBehaviour, IInteractable
    {
        public static readonly List<SpiritsBar> All = new();
        public static int Count => All.Count;

        private BarPiece _piece;

        public Vector3 StaffPoint => _piece != null ? _piece.StaffPosition : transform.position + transform.forward * 0.65f;

        private void Awake() => _piece = GetComponent<BarPiece>();
        public override void OnNetworkSpawn() => All.Add(this);
        public override void OnNetworkDespawn() => All.Remove(this);

        /// <summary>The nearest spirits bar, preferring the given bar (BarGroups index, -1 = any).</summary>
        public static SpiritsBar Nearest(Vector3 from, int bar = -1)
        {
            SpiritsBar best = null;
            float bestScore = float.MaxValue;
            foreach (var s in All)
            {
                if (s == null || !s.IsSpawned) continue;
                float score = (s.transform.position - from).sqrMagnitude;
                if (bar >= 0 && BarGroups.GroupAt(s.transform.position, 1.2f) != bar) score += 10000f;
                if (score < bestScore) { bestScore = score; best = s; }
            }
            return best;
        }

        public string GetPrompt(PlayerInteractor interactor)
        {
            var box = interactor.Held != null ? interactor.Held.GetComponent<BottleCrate>() : null;
            if (box != null && box.Spirit != SpiritKind.None) return Loc.F("Put the {0} on the optic", Spirits.Name(box.Spirit));
            return "~" + StockLine();
        }

        public void Interact(PlayerInteractor interactor)
        {
            var box = interactor.Held != null ? interactor.Held.GetComponent<BottleCrate>() : null;
            if (box != null && box.Spirit != SpiritKind.None) StockRpc(box.NetworkObject);
        }

        /// <summary>"Gin 40 · Vodka 12 · Rum 0 · Whisky 28 shots".</summary>
        public static string StockLine()
        {
            var sb = new System.Text.StringBuilder(Loc.T("Spirits: "));
            for (int i = 0; i < Spirits.Kinds.Length; i++)
            {
                var k = Spirits.Kinds[i];
                if (i > 0) sb.Append(" · ");
                sb.Append(Spirits.Name(k)).Append(' ').Append(Drinks.ShotsOf(k));
            }
            return sb.Append(Loc.T(" shots")).ToString();
        }

        /// <summary>Any client holding a box of a spirit: put it on the optics.</summary>
        public void ClientStock(BottleCrate box) => StockRpc(box.NetworkObject);

        [Rpc(SendTo.Server)]
        private void StockRpc(NetworkObjectReference boxRef, RpcParams rpcParams = default)
        {
            if (!boxRef.TryGet(out var obj) || !obj.TryGetComponent(out BottleCrate box) || box.Spirit == SpiritKind.None) return;
            if (box.Grabbable.HolderId != rpcParams.Receive.SenderClientId) return;
            var ledger = PubLedger.Instance;
            if (ledger == null) return;
            var kind = box.Spirit;
            if (ledger.ShotsOf(kind) + Spirits.ShotsPerBottle > ledger.ShotSpace)
            {
                Day.DayClock.Instance?.ServerAnnounce(Loc.F("No room for more {0}: each spirits back bar holds two bottles of each.", Spirits.Name(kind)), 3f);
                return;
            }
            obj.Despawn();
            ledger.ServerAddShots(kind, Spirits.ShotsPerBottle);
            Day.DayClock.Instance?.ServerAnnounce(Loc.F("{0} on the optic ({1} shots).", Spirits.Name(kind), ledger.ShotsOf(kind)), 2f);
        }

        /// <summary>SERVER: whoever sent this is holding a glass near enough to work on it? Returns it.</summary>
        public static PintGlass ServerHeldGlass(NetworkObjectReference glassRef, ulong sender, Vector3 near)
        {
            if (!glassRef.TryGet(out var obj) || !obj.TryGetComponent(out PintGlass glass)) return null;
            if (glass.Grabbable.HolderId != sender) return null;
            return (glass.transform.position - near).sqrMagnitude < 9f ? glass : null;
        }

        /// <summary>CLIENT: the glass in this player's hand, if it is one.</summary>
        public static PintGlass HeldGlass(PlayerInteractor interactor) => interactor.Held != null ? interactor.Held.GetComponent<PintGlass>() : null;
    }
}
