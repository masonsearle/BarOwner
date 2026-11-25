using BarOwner.Interaction;
using BarOwner.Player;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.Bar
{
    /// <summary>
    /// An under-counter glasswasher (an upgrade on the bar): dirty glasses that go in the sink get washed
    /// automatically, a few at a time, and go straight back on the rack. Saves a lot of standing at the
    /// sink spraying, but it isn't instant.
    /// </summary>
    public class GlasswasherFixture : NetworkBehaviour, IInteractable
    {
        [SerializeField, Tooltip("Seconds per cycle.")] private float cycleSeconds = 12f;
        [SerializeField, Tooltip("Glasses washed per cycle.")] private int glassesPerCycle = 4;
        [SerializeField] private GameObject runningLight;
        [SerializeField] private Text label;

        private readonly NetworkVariable<bool> _running = new(false);
        private float _timer;

        public override void OnNetworkSpawn()
        {
            _running.OnValueChanged += OnRunningChanged;
            OnRunningChanged(false, _running.Value);
        }

        public override void OnNetworkDespawn() => _running.OnValueChanged -= OnRunningChanged;

        private void OnRunningChanged(bool previous, bool current)
        {
            if (runningLight != null) runningLight.SetActive(current);
        }

        public string GetPrompt(PlayerInteractor interactor)
        {
            var stock = GlassSink.Instance;
            if (!IsSpawned || stock == null) return null;
            return stock.Dirty > 0 ? Loc.F("~Glasswasher: washing ({0} dirty in the sink)", stock.Dirty) : Loc.T("~Glasswasher: nothing to wash");
        }

        public void Interact(PlayerInteractor interactor) { }

        private void Update()
        {
            var stock = GlassSink.Instance;
            if (label != null) label.text = _running.Value ? Loc.T("WASHING") : "";
            if (!IsServer || !IsSpawned || stock == null) return;

            bool run = stock.Dirty > 0;
            if (_running.Value != run) _running.Value = run;
            if (!run) { _timer = 0f; return; }
            _timer += Time.deltaTime;
            if (_timer < cycleSeconds) return;
            _timer = 0f;
            for (int i = 0; i < glassesPerCycle; i++)
            {
                if (!stock.ServerTakeDirty()) break;
                stock.ServerAddClean();
            }
        }
    }
}
