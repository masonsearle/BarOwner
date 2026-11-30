using BarOwner.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.EditorTools
{
    public static partial class GreyboxBarBuilder
    {
        /// <summary>
        /// The phone/laptop UI art (art pass 3, section 4) gathered into Art/UI/UiArt.asset from whatever files are in
        /// Art/UI (by their handover names); null if there's no Art/UI folder yet.
        /// </summary>
        /// <summary>Re-gather Art/UI into UiArt.asset (ArtImport calls this when UI art lands, so no rebuild is needed).</summary>
        internal static void RefreshUiArt() => BuildUiArt();

        private static UiArt BuildUiArt()
        {
            const string dir = ArtImport.UiDir;
            if (!AssetDatabase.IsValidFolder(dir)) return null;
            string assetPath = dir + "/UiArt.asset";
            var art = AssetDatabase.LoadAssetAtPath<UiArt>(assetPath);
            if (art == null)
            {
                art = ScriptableObject.CreateInstance<UiArt>();
                AssetDatabase.CreateAsset(art, assetPath);
            }

            // Files can sit anywhere under Art/UI (the zip may have subfolders): find each by name.
            T Find<T>(string name) where T : Object
            {
                string filter = typeof(T) == typeof(Sprite) ? "t:Sprite" : typeof(T) == typeof(Font) ? "t:Font" : "t:AudioClip";
                foreach (string guid in AssetDatabase.FindAssets(name + " " + filter, new[] { dir }))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    if (System.IO.Path.GetFileNameWithoutExtension(path) != name) continue;
                    var found = AssetDatabase.LoadAssetAtPath<T>(path);
                    if (found != null) return found;
                }
                return null;
            }

            // Pass 4: menus, HUD and the world UI.
            art.logo = Find<Sprite>("UI_Logo_PintPullers"); // (the old BarOwner logo isn't used any more)
            art.buttonGold = Find<Sprite>("UI_Button_Gold"); art.buttonGoldPressed = Find<Sprite>("UI_Button_Gold_Pressed");
            art.buttonDark = Find<Sprite>("UI_Button_Dark"); art.buttonDarkPressed = Find<Sprite>("UI_Button_Dark_Pressed");
            art.buttonRed = Find<Sprite>("UI_Button_Red"); art.buttonRedPressed = Find<Sprite>("UI_Button_Red_Pressed");
            art.panel = Find<Sprite>("UI_Panel");
            art.pill = Find<Sprite>("UI_Pill");
            art.keyCap = Find<Sprite>("UI_KeyCap");
            art.speechBubble = Find<Sprite>("UI_SpeechBubble");
            art.speechTail = Find<Sprite>("UI_SpeechTail");
            art.crosshair = Find<Sprite>("UI_Crosshair");
            art.crosshairUse = Find<Sprite>("UI_Crosshair_Use");
            art.hudClock = Find<Sprite>("UI_Hud_Clock"); art.hudStar = Find<Sprite>("UI_Hud_Star"); art.hudAmbience = Find<Sprite>("UI_Hud_Ambience");
            art.hudPeople = Find<Sprite>("UI_Hud_People"); art.hudKeg = Find<Sprite>("UI_Hud_Keg"); art.hudGlass = Find<Sprite>("UI_Hud_Glass");
            art.hudToilet = Find<Sprite>("UI_Hud_Toilet"); art.hudSpill = Find<Sprite>("UI_Hud_Spill"); art.hudStaff = Find<Sprite>("UI_Hud_Staff");
            art.hudFood = Find<Sprite>("UI_Hud_Food"); art.hudCoin = Find<Sprite>("UI_Hud_Coin");
            art.alertInfo = Find<Sprite>("UI_Alert_Info"); art.alertWarning = Find<Sprite>("UI_Alert_Warning"); art.alertDanger = Find<Sprite>("UI_Alert_Danger");
            art.cursor = AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "/UI_Cursor.png");
            art.sign = Find<Font>("UI_Font_Sign");
            // Pass 6: checkbox, slider, tabs and the lock (any that are missing stay code-drawn).
            art.checkBox = Find<Sprite>("UI_Check_Box"); art.checkTick = Find<Sprite>("UI_Check_Tick");
            art.sliderTrack = Find<Sprite>("UI_Slider_Track"); art.sliderFill = Find<Sprite>("UI_Slider_Fill"); art.sliderKnob = Find<Sprite>("UI_Slider_Knob");
            art.tab = Find<Sprite>("UI_Tab"); art.tabOn = Find<Sprite>("UI_Tab_On");
            art.iconLock = Find<Sprite>("UI_Icon_Lock");
            art.ribbon = Find<Sprite>("UI_Ribbon");
            art.logoSquare = Find<Sprite>("UI_Logo_PintPullers_Square");
            // The square badge is the game's icon (window, taskbar, the built .exe).
            if (art.logoSquare != null)
            {
                var icon = art.logoSquare.texture;
                var current = PlayerSettings.GetIcons(UnityEditor.Build.NamedBuildTarget.Unknown, IconKind.Any);
                if (current == null || current.Length == 0 || current[0] != icon)
                    PlayerSettings.SetIcons(UnityEditor.Build.NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
            }

            // Build-mode thumbnails (ThumbnailBuilder) and tab icons (art: UI_TabIcon_<Tab>).
            int furnitureCount = 0, decorCount = 0;
            // (Both enums are bytes underneath, so convert rather than cast the boxed values.)
            foreach (object v in System.Enum.GetValues(typeof(BarOwner.Building.FurnitureType))) furnitureCount = Mathf.Max(furnitureCount, System.Convert.ToInt32(v) + 1);
            foreach (object v in System.Enum.GetValues(typeof(BarOwner.Decor.DecorType))) decorCount = Mathf.Max(decorCount, System.Convert.ToInt32(v) + 1);
            art.furnitureThumbs = new Sprite[furnitureCount];
            foreach (BarOwner.Building.FurnitureType t in System.Enum.GetValues(typeof(BarOwner.Building.FurnitureType)))
                art.furnitureThumbs[(int)t] = AssetDatabase.LoadAssetAtPath<Sprite>($"{ThumbnailBuilder.ThumbDir}/Furniture_{t}.png");
            art.decorThumbs = new Sprite[decorCount];
            foreach (BarOwner.Decor.DecorType t in System.Enum.GetValues(typeof(BarOwner.Decor.DecorType)))
                art.decorThumbs[(int)t] = AssetDatabase.LoadAssetAtPath<Sprite>($"{ThumbnailBuilder.ThumbDir}/Decor_{t}.png");
            string[] tabs = { "Furniture", "Walls", "Bar", "FitOut", "Decor", "Rooms", "Floors", "Kitchen" };
            art.tabIcons = new Sprite[tabs.Length];
            for (int i = 0; i < tabs.Length; i++) art.tabIcons[i] = Find<Sprite>("UI_TabIcon_" + tabs[i]);

            art.body = Find<Font>("UI_Font_Body");
            art.display = Find<Font>("UI_Font_Display");
            art.iconMessages = Find<Sprite>("UI_Icon_Messages");
            art.iconPintr = Find<Sprite>("UI_Icon_Pintr");
            art.iconToday = Find<Sprite>("UI_Icon_Today");
            art.iconStaff = Find<Sprite>("UI_Icon_Staff");
            art.iconPrices = Find<Sprite>("UI_Icon_Prices");
            art.iconOrders = Find<Sprite>("UI_Icon_Orders");
            art.iconThemeNights = Find<Sprite>("UI_Icon_ThemeNights");
            art.iconAccounts = Find<Sprite>("UI_Icon_Accounts");
            art.iconReviews = Find<Sprite>("UI_Icon_Reviews");
            art.phoneFrame = Find<Sprite>("UI_Phone_Frame");
            var walls = new System.Collections.Generic.List<Sprite>();
            foreach (string w in new[] { "UI_Phone_Wallpaper", "UI_Phone_Wallpaper_BeerMats", "UI_Phone_Wallpaper_Sunset" })
            {
                var s = Find<Sprite>(w);
                if (s != null) walls.Add(s);
            }
            art.phoneWallpapers = walls.ToArray();
            art.laptopFrame = Find<Sprite>("UI_Laptop_Frame");
            art.laptopWallpaper = Find<Sprite>("UI_Laptop_Wallpaper");
            art.pintrLogo = Find<Sprite>("UI_Pintr_Logo");
            art.stampHire = Find<Sprite>("UI_Stamp_Hire");
            art.stampNope = Find<Sprite>("UI_Stamp_Nope");
            art.cardBack = Find<Sprite>("UI_Card_Back");
            art.sfxText = Find<AudioClip>("SFX_Text");
            art.sfxSwipe = Find<AudioClip>("SFX_Swipe");
            art.sfxHired = Find<AudioClip>("SFX_Hired");
            art.sfxTillRing = Find<AudioClip>("SFX_TillRing");
            art.sfxBell = Find<AudioClip>("SFX_Bell");
            EditorUtility.SetDirty(art);
            AssetDatabase.SaveAssets();
            return art;
        }

        /// <summary>The office laptop's screen: frame, tabs, a content area and templates (pages are built at runtime).</summary>
        private static void BuildLaptopScreen(Transform canvas, Font font)
        {
            var res = UiResources();

            var dim = UiElement<Image>("LaptopScreen", canvas, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(4000f, 4000f));
            dim.color = new Color(0f, 0f, 0f, 0.6f);
            dim.raycastTarget = true;

            // Laptop body + screen.
            var body = UiElement<Image>("Body", dim.transform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1540f, 900f));
            body.sprite = res.standard;
            body.type = Image.Type.Sliced;
            body.color = new Color(0.16f, 0.16f, 0.18f);
            var screen = UiElement<Image>("Screen", body.transform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1480f, 840f));
            screen.color = new Color(0.07f, 0.09f, 0.13f);

            var title = UiElement<Text>("Title", screen.transform, new Vector2(0.5f, 1f), new Vector2(0f, -40f), new Vector2(1400f, 56f));
            title.font = font;
            title.fontSize = 34;
            title.fontStyle = FontStyle.Bold;
            title.alignment = TextAnchor.MiddleLeft;
            title.color = new Color(0.95f, 0.93f, 0.88f);
            title.supportRichText = true;

            Button MakeButton(string label, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, int fontSize)
            {
                var go = DefaultControls.CreateButton(res);
                go.name = $"Button_{label}";
                var rt = (RectTransform)go.transform;
                rt.SetParent(parent, false);
                rt.anchorMin = rt.anchorMax = anchor;
                rt.anchoredPosition = pos;
                rt.sizeDelta = size;
                go.GetComponent<Image>().color = new Color(0.95f, 0.78f, 0.45f);
                var t = go.GetComponentInChildren<Text>();
                t.text = label;
                t.font = font;
                t.fontSize = fontSize;
                t.color = new Color(0.12f, 0.07f, 0.03f);
                return go.GetComponent<Button>();
            }

            string[] tabs = { Loc.Key("Staff & rota"), Loc.Key("Prices"), Loc.Key("Orders"), Loc.Key("Theme nights"), Loc.Key("Accounts"), Loc.Key("Reviews") };
            var tabButtons = new Button[tabs.Length];
            for (int i = 0; i < tabs.Length; i++)
                tabButtons[i] = MakeButton(tabs[i], screen.transform, new Vector2(0f, 1f), new Vector2(120f + i * 200f, -100f), new Vector2(190f, 46f), 22);
            var close = MakeButton(Loc.Key("Close  [Tab / Esc]"), screen.transform, new Vector2(1f, 1f), new Vector2(-150f, -100f), new Vector2(250f, 46f), 20);
            close.GetComponent<Image>().color = new Color(0.9f, 0.45f, 0.4f);

            // Content area: rows stacked top-down.
            var contentGo = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup));
            var content = (RectTransform)contentGo.transform;
            content.SetParent(screen.transform, false);
            content.anchorMin = new Vector2(0f, 0f);
            content.anchorMax = new Vector2(1f, 1f);
            content.offsetMin = new Vector2(30f, 25f);
            content.offsetMax = new Vector2(-30f, -140f);
            var layout = contentGo.GetComponent<VerticalLayoutGroup>();
            layout.spacing = 6f;
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            // Templates the page builder clones.
            var textTemplate = UiElement<Text>("TextTemplate", screen.transform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(400f, 40f));
            textTemplate.font = font;
            textTemplate.fontSize = 22;
            textTemplate.alignment = TextAnchor.MiddleLeft;
            textTemplate.color = new Color(0.92f, 0.92f, 0.9f);
            textTemplate.supportRichText = true;
            textTemplate.horizontalOverflow = HorizontalWrapMode.Wrap;
            textTemplate.verticalOverflow = VerticalWrapMode.Overflow;
            var buttonTemplate = MakeButton("Template", screen.transform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(120f, 44f), 20);

            var laptop = canvas.gameObject.AddComponent<LaptopScreen>();
            SetRef(laptop, "root", dim.gameObject);
            SetRef(laptop, "content", content);
            SetRef(laptop, "title", title);
            SetRefs(laptop, "tabButtons", tabButtons);
            SetRef(laptop, "closeButton", close);
            SetRef(laptop, "buttonTemplate", buttonTemplate);
            SetRef(laptop, "textTemplate", textTemplate);
            var uiArt = BuildUiArt();
            if (uiArt != null) SetRef(laptop, "uiArt", uiArt);
            dim.gameObject.SetActive(false);
        }
    }
}
