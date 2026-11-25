using BarOwner.Interaction;
using BarOwner.Player;
using BarOwner.Staff;
using UnityEngine;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.Events
{
    /// <summary>One weekday on the events board. Interact to cycle that day's theme night.</summary>
    public class EventBoardButton : MonoBehaviour, IInteractable
    {
        [SerializeField] private int weekday;
        [SerializeField] private Text label;

        public string GetPrompt(PlayerInteractor interactor)
        {
            var schedule = EventSchedule.Instance;
            if (schedule == null || !schedule.IsSpawned) return null;
            var current = schedule.ThemeFor(weekday);
            return Loc.F("~{0}: {1}. Book theme nights on the office laptop", StaffNames.Weekdays[weekday], (current == ThemeNight.None ? Loc.T("nothing on") : ThemeNights.Name(current)));
        }

        // (Display only: the What's On board.)
        public void Interact(PlayerInteractor interactor) { }

        private void Update()
        {
            if (label == null) return;
            var schedule = EventSchedule.Instance;
            var night = schedule != null && schedule.IsSpawned ? schedule.ThemeFor(weekday) : ThemeNight.None;
            string text = $"{StaffNames.Weekdays[weekday]}   {(night == ThemeNight.None ? "-" : ThemeNights.Name(night))}";
            var needs = ThemeNights.Requires(night);
            int cost = ThemeNights.CostPence(night);
            if (needs.HasValue || cost > 0)
                text += Loc.F("<size=20>   ({0}{1}{2})</size>", (needs.HasValue ? Loc.F("needs {0}", Decor.DecorCatalog.Name(needs.Value)) : ""), (needs.HasValue && cost > 0 ? ", " : ""), (cost > 0 ? Bar.Money.Format(cost) : ""));
            if (label.text != text) label.text = text;
        }
    }
}
