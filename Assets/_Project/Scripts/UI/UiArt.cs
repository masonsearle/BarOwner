using UnityEngine;

namespace BarOwner.UI
{
    /// <summary>
    /// The phone and laptop UI art (art pass 3, section 4: Assets/_Project/Art/UI). The scene builder fills one
    /// of these from whatever files are there (Art/UI/UiArt.asset) and hands it to the laptop, which publishes it as
    /// <see cref="Current"/>. Every field is optional: the code draws its own plain version of anything missing.
    /// </summary>
    [CreateAssetMenu(menuName = "BarOwner/UI Art")]
    public class UiArt : ScriptableObject
    {
        public static UiArt Current;

        [Header("Fonts")]
        public Font body;
        public Font display;

        [Header("App icons (256²)")]
        public Sprite iconMessages, iconPintr, iconToday, iconStaff, iconPrices, iconOrders, iconThemeNights, iconAccounts, iconReviews;

        [Header("Phone")]
        public Sprite phoneFrame;
        public Sprite[] phoneWallpapers;

        [Header("Laptop")]
        public Sprite laptopFrame;
        public Sprite laptopWallpaper;

        [Header("pintr")]
        public Sprite pintrLogo, stampHire, stampNope, cardBack;

        [Header("Sounds")]
        public AudioClip sfxText, sfxSwipe, sfxHired, sfxTillRing, sfxBell;

        [Header("Pass 4: menus and HUD")]
        public Sprite logo;
        public Sprite buttonGold, buttonGoldPressed, buttonDark, buttonDarkPressed, buttonRed, buttonRedPressed;
        public Sprite panel, pill, keyCap, speechBubble, speechTail, crosshair, crosshairUse;
        public Sprite hudClock, hudStar, hudAmbience, hudPeople, hudKeg, hudGlass, hudToilet, hudSpill, hudStaff, hudFood, hudCoin;
        public Sprite alertInfo, alertWarning, alertDanger;
        public Texture2D cursor;
        public Font sign;

        [Header("Pass 6: controls")]
        public Sprite checkBox, checkTick, sliderTrack, sliderFill, sliderKnob, tab, tabOn, iconLock;
        [Tooltip("Brass-framed plaque behind card titles; text area x 168..856, y 38..122 of 1024×160.")] public Sprite ribbon;
        public Sprite logoSquare;

        [Header("Build mode (thumbnails rendered by BarOwner > Build Thumbnails; tab icons from the art)")]
        public Sprite[] furnitureThumbs;
        public Sprite[] decorThumbs;
        [Tooltip("Furniture, Walls, Bar, FitOut, Decor, Rooms, Floors, Kitchen (UI_TabIcon_<Tab>).")] public Sprite[] tabIcons;

        public static Sprite Thumb(Building.FurnitureType t) =>
            Current != null && Current.furnitureThumbs != null && (int)t < Current.furnitureThumbs.Length ? Current.furnitureThumbs[(int)t] : null;

        public static Sprite Thumb(Decor.DecorType t) =>
            Current != null && Current.decorThumbs != null && (int)t < Current.decorThumbs.Length ? Current.decorThumbs[(int)t] : null;

        public static Sprite TabIcon(int i) =>
            Current != null && Current.tabIcons != null && i >= 0 && i < Current.tabIcons.Length ? Current.tabIcons[i] : null;

        /// <summary>Make sure <see cref="Current"/> is set by whoever wakes first (menus, HUD, laptop).</summary>
        public static void Publish(UiArt art)
        {
            if (art != null && Current == null) Current = art;
        }

        /// <summary>A pass-4 sprite if the art's in (null-safe accessor for the code's fallbacks).</summary>
        public static Sprite Get(System.Func<UiArt, Sprite> pick) => Current != null ? pick(Current) : null;

        /// <summary>The display font if there is one, else the body font (or the default).</summary>
        public static Font Display => Current != null && Current.display != null ? Current.display : PubUi.Font;

        public static Sprite Wallpaper(int index)
        {
            var w = Current != null ? Current.phoneWallpapers : null;
            if (w == null || w.Length == 0) return null;
            return w[Mathf.Abs(index) % w.Length];
        }
    }

    /// <summary>Little UI and world sounds (the text buzz, the swipe, the till, the kitchen bell). Silent if the clip's missing.</summary>
    public static class PubSfx
    {
        private static AudioSource _ui;

        /// <summary>A flat 2D sound for the UI.</summary>
        public static void Ui(AudioClip clip, float volume = 0.8f)
        {
            if (clip == null) return;
            if (_ui == null)
            {
                var go = new GameObject("UiSounds");
                Object.DontDestroyOnLoad(go);
                _ui = go.AddComponent<AudioSource>();
                _ui.playOnAwake = false;
                _ui.spatialBlend = 0f;
            }
            _ui.PlayOneShot(clip, volume);
        }

        /// <summary>A sound out in the pub (the till, the bell), heard from where it is.</summary>
        public static void At(AudioClip clip, Vector3 position, float volume = 0.9f)
        {
            if (clip == null) return;
            if (Audio.Sfx.Clip(Audio.Sfx.Click) != null) { Audio.Sfx.At(clip, position, volume, 0.03f, 18f); return; } // pooled once the pub's sound is up
            var go = new GameObject("Sfx_" + clip.name);
            go.transform.position = position;
            var source = go.AddComponent<AudioSource>();
            source.clip = clip;
            source.volume = volume;
            source.spatialBlend = 1f;
            source.minDistance = 1.5f;
            source.maxDistance = 18f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.Play();
            Object.Destroy(go, clip.length + 0.1f);
        }

        // The pub's own sounds first (real recordings in Audio/SFX: the developer wanted realistic, not chimes);
        // the art chat's synthesised UI sounds (Art/UI/SFX_*) only fill in if one's missing.
        public static AudioClip Text => Or(Audio.Sfx.Text, UiArt.Current != null ? UiArt.Current.sfxText : null);
        public static AudioClip Swipe => Or(Audio.Sfx.Swipe, UiArt.Current != null ? UiArt.Current.sfxSwipe : null);
        public static AudioClip Hired => Or(Audio.Sfx.Hired, UiArt.Current != null ? UiArt.Current.sfxHired : null);
        public static AudioClip TillRing => Or(Audio.Sfx.TillRing, UiArt.Current != null ? UiArt.Current.sfxTillRing : null);
        public static AudioClip Bell => Or(Audio.Sfx.ServiceBell, UiArt.Current != null ? UiArt.Current.sfxBell : null);
        public static AudioClip Click => Audio.Sfx.Clip(Audio.Sfx.Click);

        private static AudioClip Or(string library, AudioClip art)
        {
            var own = Audio.Sfx.Clip(library);
            return own != null ? own : art;
        }
    }
}
