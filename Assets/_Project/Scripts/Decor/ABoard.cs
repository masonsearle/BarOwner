using BarOwner.Events;
using UnityEngine;
using UnityEngine.UI;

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
                ? "Real ales\n~\nPub grub\n~\nPool & darts\n\n<size=40>Everyone welcome</size>"
                : $"TONIGHT\n~\n<size=78>{ThemeNights.Name(tonight)}</size>\n\n<size=40>{Blurb(tonight)}</size>";
        }

        private static string Blurb(ThemeNight night) => night switch
        {
            ThemeNight.Quiz => "8.30pm · prizes!",
            ThemeNight.Karaoke => "from 6.30 · give us a song",
            ThemeNight.LiveMusic => "band on at 8",
            ThemeNight.Sports => "kick-off 7.45 · big screen",
            _ => "come on in",
        };
    }
}
