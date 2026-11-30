using BarOwner.Interaction;
using BarOwner.Localization;
using BarOwner.Player;
using Unity.Netcode;
using UnityEngine;

namespace BarOwner.Bar
{
    /// <summary>
    /// The mixer gun (tonic, cola, lemonade, soda, ginger beer: tops the glass up) or the tray of ice and garnish
    /// (ice, lime, lemon, mint) on a spirits back bar. E with a glass opens a quick pick; click what you want.
    /// </summary>
    public class MixStation : NetworkBehaviour, IInteractable
    {
        [SerializeField, Tooltip("Off = the mixer gun; on = the ice and garnish tray.")] private bool garnishTray;

        public string GetPrompt(PlayerInteractor interactor)
        {
            var glass = SpiritsBar.HeldGlass(interactor);
            if (glass == null) return garnishTray ? Loc.T("~Ice & garnish: hold a glass and press E") : Loc.T("~Mixer gun: hold a glass and press E");
            if (glass.IsDirty) return Loc.T("~That glass needs washing first");
            return garnishTray ? Loc.T("Add ice or a garnish") : Loc.T("Add a mixer");
        }

        public void Interact(PlayerInteractor interactor)
        {
            if (Time.frameCount - UI.QuickPickPanel.LastClosedFrame <= 1) return; // the E that just closed it
            var glass = SpiritsBar.HeldGlass(interactor);
            if (glass == null || glass.IsDirty) return;
            var glassRef = new NetworkObjectReference(glass.NetworkObject);
            if (garnishTray)
            {
                var names = new string[Spirits.Garnishes.Length];
                for (int i = 0; i < names.Length; i++) names[i] = Spirits.Name(Spirits.Garnishes[i]);
                UI.QuickPickPanel.Open(Loc.T("ICE & GARNISH"), names, i => GarnishRpc(glassRef, (byte)Spirits.Garnishes[i]), transform);
            }
            else
            {
                var names = new string[Spirits.Mixers.Length];
                for (int i = 0; i < names.Length; i++) names[i] = Spirits.Name(Spirits.Mixers[i]);
                UI.QuickPickPanel.Open(Loc.T("MIXER"), names, i => MixerRpc(glassRef, (byte)Spirits.Mixers[i]), transform);
            }
        }

        [Rpc(SendTo.Server)]
        private void MixerRpc(NetworkObjectReference glassRef, byte mixer, RpcParams rpcParams = default)
        {
            var glass = SpiritsBar.ServerHeldGlass(glassRef, rpcParams.Receive.SenderClientId, transform.position);
            if (glass == null || mixer == 0 || mixer > (byte)MixerKind.GingerBeer) return;
            glass.ServerAddMixer((MixerKind)mixer);
            FxRpc(false);
        }

        [Rpc(SendTo.Server)]
        private void GarnishRpc(NetworkObjectReference glassRef, byte garnish, RpcParams rpcParams = default)
        {
            var glass = SpiritsBar.ServerHeldGlass(glassRef, rpcParams.Receive.SenderClientId, transform.position);
            if (glass == null || garnish == 0 || garnish > 15) return;
            string problem = glass.ServerAddGarnish((Garnish)garnish);
            if (problem != null) { Day.DayClock.Instance?.ServerAnnounce(problem, 1.5f); return; }
            FxRpc(true);
        }

        [Rpc(SendTo.Everyone)]
        private void FxRpc(bool garnish) =>
            Audio.Sfx.At(garnish ? Audio.Sfx.GlassSetDown : Audio.Sfx.TapPull, transform.position, garnish ? 0.35f : 0.6f, 0.15f, 10f);
    }
}
