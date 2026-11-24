using BarOwner.Bar;
using BarOwner.Interaction;
using BarOwner.Player;
using UnityEngine;

namespace BarOwner.Staff
{
    /// <summary>A button on the staff noticeboard: hire an applicant, fire someone, or toggle a rota day.</summary>
    public class StaffButton : MonoBehaviour, IInteractable
    {
        public enum Kind { Hire, Fire, Rota, PayRise }

        [SerializeField] private Kind kind;
        [SerializeField] private int row;
        [SerializeField] private int weekday;

        public string GetPrompt(PlayerInteractor interactor)
        {
            var m = StaffManager.Instance;
            if (m == null || !m.IsSpawned) return null;

            switch (kind)
            {
                case Kind.Hire:
                    if (row >= m.Applicants.Count) return null;
                    var a = m.Applicants[row];
                    return $"~{a.Name} wants work ({Money.Format(a.WagePence)} a shift): hire on pintr (laptop, or phone [P])";
                case Kind.Fire:
                    if (row >= m.Hired.Count) return null;
                    return $"~{m.Hired[row].Name}: manage your staff on the office laptop";
                case Kind.PayRise:
                    if (row >= m.Hired.Count) return null;
                    var p = m.Hired[row];
                    return p.WantsRaise ? $"~{p.Name} wants {Money.Format(p.WantsPence)} a shift: pay it on the laptop or phone" : $"~{p.Name} is happy with {Money.Format(p.WagePence)}";
                default:
                    if (row >= m.Hired.Count) return null;
                    var s = m.Hired[row];
                    string day = StaffNames.Weekdays[weekday];
                    return $"~{s.Name} is {(s.WorksOn(weekday) ? "on" : "off")} {day}: change the rota on the office laptop";
            }
        }

        // (Display only: the rota board shows the week; the laptop runs it.)
        public void Interact(PlayerInteractor interactor) { }
    }
}
