using BarOwner.Events;
using UnityEngine;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.Decor
{
    /// <summary>The pavement A-board: chalks up tonight's theme night (or the house specials) for passers-by.</summary>
    public class ABoard : MonoBehaviour
    {
        [SerializeField] private Text text;

        private ThemeNight _shown = (ThemeNight)255;
        private float _next;

        private void Update()
        {
            if (text == null || Time.time < _next) return;
            _next = Time.time + 2f;
            var tonight = EventSchedule.Instance != null ? EventSchedule.Instance.Tonight : ThemeNight.None;
            if (tonight == _shown) return;
            _shown = tonight;
            text.text = tonight == ThemeNight.None
                ? Loc.T("Real ales\n~\nPub grub\n~\nPool & darts\n\n<size=40>Everyone welcome</size>")
                : $"TONIGHT\n~\n<size=78>{ThemeNights.Name(tonight)}</size>\n\n<size=40>{Blurb(tonight)}</size>";
        }

        private static string Blurb(ThemeNight night) => night switch
        {
            ThemeNight.Quiz => Loc.T("8.30pm · prizes!"),
            ThemeNight.Karaoke => Loc.T("from 6.30 · give us a song"),
            ThemeNight.LiveMusic => Loc.T("band on at 8"),
            ThemeNight.Sports => Loc.T("kick-off 7.45 · big screen"),
            _ => Loc.T("come on in"),
        };
    }
}
