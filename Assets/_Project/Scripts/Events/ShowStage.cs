using BarOwner.Decor;
using BarOwner.Interaction;
using BarOwner.Player;
using UnityEngine;

namespace BarOwner.Events
{
    /// <summary>
    /// On the mic stand, amp and telly: when it's tonight's stage, E does tonight's thing (host the quiz, sing, watch
    /// the match...). Otherwise there's no prompt and it's just furniture (moved in build mode).
    /// </summary>
    public class ShowStage : MonoBehaviour, IInteractable, ILongReach
    {
        public float Reach => 3.5f;

        private DecorItem _decor;

        private void Awake() => _decor = GetComponent<DecorItem>();

        private TonightShow ShowHere
        {
            get
            {
                var show = TonightShow.Current;
                return show != null && EventSchedule.Instance != null && EventSchedule.Instance.Anchor == _decor ? show : null;
            }
        }

        public string GetPrompt(PlayerInteractor interactor) => interactor.Held != null ? null : ShowHere?.GetStagePrompt(interactor);

        public void Interact(PlayerInteractor interactor)
        {
            if (interactor.Held == null) ShowHere?.StageInteract(interactor);
        }
    }
}
