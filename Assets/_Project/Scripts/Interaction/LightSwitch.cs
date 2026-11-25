using BarOwner.Player;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Interaction
{
    /// <summary>
    /// Example of the standard shared-state interaction pattern:
    /// local Interact() → Rpc to server → server changes a NetworkVariable → every client reacts.
    /// Copy this shape for taps, the till, doors, the jukebox, etc.
    /// </summary>
    public class LightSwitch : NetworkBehaviour, IInteractable
    {
        [SerializeField] private Light[] lights;
        [SerializeField] private Transform toggleVisual;

        private readonly NetworkVariable<bool> _on = new(true);

        /// <summary>Are the pub's lights on (the main switch)? Lights made at runtime (built rooms) follow it.</summary>
        public static bool PubLightsOn { get; private set; } = true;
        public static event System.Action<bool> Toggled;

        public override void OnNetworkSpawn()
        {
            _on.OnValueChanged += OnChanged;
            Apply(_on.Value); // late joiners get the current state
        }

        public override void OnNetworkDespawn() => _on.OnValueChanged -= OnChanged;

        public string GetPrompt(PlayerInteractor interactor) =>
            IsSpawned ? (_on.Value ? Loc.T("Turn lights off") : Loc.T("Turn lights on")) : null;

        public void Interact(PlayerInteractor interactor) => ToggleRpc();

        [Rpc(SendTo.Server)]
        private void ToggleRpc() => _on.Value = !_on.Value;

        private void OnChanged(bool previous, bool current)
        {
            Audio.Sfx.At(Audio.Sfx.LightSwitch, transform.position, 0.7f, 0.05f, 12f);
            Apply(current);
        }

        private void Apply(bool on)
        {
            foreach (var l in lights)
                if (l != null) l.enabled = on;
            if (toggleVisual != null) toggleVisual.localRotation = Quaternion.Euler(on ? -20f : 20f, 0f, 0f);
            PubLightsOn = on;
            Toggled?.Invoke(on);
        }
    }
}
