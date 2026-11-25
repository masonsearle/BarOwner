using BarOwner.Bar;
using BarOwner.Interaction;
using BarOwner.Player;
using UnityEngine;
using BarOwner.Localization;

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
                    return Loc.F("~{0} wants work ({1} a shift): hire on pintr (laptop, or phone [P])", a.Name, Money.Format(a.WagePence));
                case Kind.Fire:
                    if (row >= m.Hired.Count) return null;
                    return Loc.F("~{0}: manage your staff on the office laptop", m.Hired[row].Name);
                case Kind.PayRise:
                    if (row >= m.Hired.Count) return null;
                    var p = m.Hired[row];
                    return p.WantsRaise ? Loc.F("~{0} wants {1} a shift: pay it on the laptop or phone", p.Name, Money.Format(p.WantsPence)) : Loc.F("~{0} is happy with {1}", p.Name, Money.Format(p.WagePence));
                default:
                    if (row >= m.Hired.Count) return null;
                    var s = m.Hired[row];
                    string day = StaffNames.Weekdays[weekday];
                    return Loc.F("~{0} is {1} {2}: change the rota on the office laptop", s.Name, (s.WorksOn(weekday) ? Loc.T("on") : Loc.T("off")), day);
            }
        }

        // (Display only: the rota board shows the week; the laptop runs it.)
        public void Interact(PlayerInteractor interactor) { }
    }
}
