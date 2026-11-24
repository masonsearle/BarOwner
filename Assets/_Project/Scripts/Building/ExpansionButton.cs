using BarOwner.Bar;
using BarOwner.Interaction;
using BarOwner.Player;
using UnityEngine;
using UnityEngine.UI;

namespace BarOwner.Building
{
    /// <summary>One job on the builder's board in the office. Shows price/requirements; interact to buy.</summary>
    public class ExpansionButton : MonoBehaviour, IInteractable
    {
        [SerializeField] private ExpansionId id;
        [SerializeField] private Text label;
        [SerializeField] private Renderer swatch;

        private MaterialPropertyBlock _props;
        private float _nextRefresh;

        public string GetPrompt(PlayerInteractor interactor)
        {
            var m = ExpansionManager.Instance;
            if (m == null || !m.IsSpawned) return null;
            if (ExpansionManager.IsUnlocked(id)) return $"~{Expansions.Name(id)}: done";
            string reason = m.BlockReason(id);
            return reason != null
                ? $"~{Expansions.Name(id)}: {reason}"
                : $"~{Expansions.Name(id)} ({Money.Format(Expansions.PricePence(id))}): buy it on the office laptop (Upgrades)";
        }

        // (Display only: the laptop runs the pub now.)
        public void Interact(PlayerInteractor interactor) { }

        private void Update()
        {
            if (Time.time < _nextRefresh) return;
            _nextRefresh = Time.time + 0.5f;

            var m = ExpansionManager.Instance;
            bool live = m != null && m.IsSpawned;
            bool done = ExpansionManager.IsUnlocked(id);
            string reason = live && !done ? m.BlockReason(id) : null;

            if (label != null)
            {
                string status = done ? "DONE" : reason != null ? reason : "available";
                string text = $"<b>{Expansions.Name(id)}</b>  {Money.Format(Expansions.PricePence(id))}\n<size=20>{Expansions.Blurb(id)}  [{status}]</size>";
                if (label.text != text) label.text = text;
            }

            if (swatch != null)
            {
                _props ??= new MaterialPropertyBlock();
                swatch.GetPropertyBlock(_props);
                _props.SetColor("_BaseColor", done ? new Color(0.3f, 0.7f, 0.3f) : reason == null ? new Color(0.95f, 0.75f, 0.2f) : new Color(0.4f, 0.38f, 0.35f));
                swatch.SetPropertyBlock(_props);
            }
        }
    }
}
