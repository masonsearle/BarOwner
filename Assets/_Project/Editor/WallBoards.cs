using System.Linq;
using BarOwner.Bar;
using BarOwner.Building;
using BarOwner.Decor;
using BarOwner.Economy;
using BarOwner.Events;
using BarOwner.Staff;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using BarOwner.Localization;

namespace BarOwner.EditorTools
{
    /// <summary>
    /// The noticeboards you run the pub from, as wall-mounted placeable prefabs (B5). Each is built round
    /// its own origin: the root sits on the wall's surface at floor level, facing out into the room (+Z).
    /// The root's footprint is a thin trigger box over the board, so it can't overlap other boards but
    /// doesn't get in the way of pressing its buttons.
    /// </summary>
    public static partial class GreyboxBarBuilder
    {
        private static readonly Color BoardInk = new(0.12f, 0.08f, 0.05f);

        /// <summary>The frame every board is drawn in: on the root's wall, facing +Z.</summary>
        private static WallFrame BoardFrame => new(Vector3.zero, Vector3.forward);

        private static void BuildWallBoard(FurnitureType type, GameObject root, Palette m, BoxCollider box)
        {
            var f = BoardFrame;
            var t = root.transform;
            switch (type)
            {
                case FurnitureType.StaffBoard: BuildStaffBoardOn(f, t, m); Footprint(box, 1.68f, 3.6f, 1.6f); break;
                case FurnitureType.OrderBoard: BuildOrderBoardOn(f, t, m); Footprint(box, 1.33f, 1.0f, 1.25f); break;
                case FurnitureType.EventsBoard: BuildEventsBoardOn(f, t, m); Footprint(box, 1.55f, 1.6f, 1.45f); break;
                case FurnitureType.CatalogueBoard: BuildCatalogueOn(f, t, m); Footprint(box, 1.5f, 1.25f, 1.55f); break;
                case FurnitureType.UpgradesBoard: BuildUpgradesBoardOn(f, t, m); Footprint(box, 1.5f, 1.55f, 1.55f); break;
                case FurnitureType.MenuBoard: BuildMenuBoardOn(f, t, m); Footprint(box, 1.6f, 1.5f, 1.25f); break;
                default: BuildPriceBoardOn(f, t, m); Footprint(box, 1.62f, 1.0f, 0.8f); break;
            }
        }

        /// <summary>The modelled board in place of the greybox backing, its face just behind the drawn text and buttons.</summary>
        private static void BoardArt(Transform board, string prop, string greyboxPanel)
        {
            // Only on a board built round its own origin (the placeable prefabs), not on one drawn onto a room wall.
            if (board.parent != null) return;
            AlignFront(ArtSkin(board, prop, Vector3.zero, 0f, greyboxPanel), board, 0.02f);
        }

        private static void Footprint(BoxCollider box, float centreHeight, float width, float height)
        {
            box.center = new Vector3(0f, centreHeight, 0.04f);
            box.size = new Vector3(width, height, 0.08f);
            box.isTrigger = true;
        }

        private static void BuildStaffBoardOn(WallFrame f, Transform board, Palette m)
        {
            var ink = BoardInk;
            FramePanel(f, board, "Cork", 0f, 1.68f, 3.6f, 1.45f, m.Crate, 0.01f);
            BoardArt(board, "Prop_Board_Staff", "Cork");
            FrameText(f, board, "Title", 0f, 2.27f, new Vector2(1200f, 60f), 44, Loc.Key("STAFF NOTICEBOARD"), ink, bold: true);
            FrameText(f, board, "ApplicantsHeader", -0.95f, 2.12f, new Vector2(700f, 40f), 28, Loc.Key("WANTED: BAR STAFF (applicants today)"), ink, align: TextAnchor.MiddleLeft);
            FrameText(f, board, "StaffHeader", 0.75f, 2.12f, new Vector2(560f, 40f), 28, Loc.Key("YOUR STAFF & ROTA"), ink, align: TextAnchor.MiddleLeft);

            var applicantTexts = new Text[StaffManager.ApplicantsPerDay];
            var hireButtons = new GameObject[StaffManager.ApplicantsPerDay];
            var staffTexts = new Text[StaffManager.BoardRows];
            var fireButtons = new GameObject[StaffManager.BoardRows];
            var rota = new Renderer[StaffManager.BoardRows * 7];
            var headers = new Text[7];
            for (int i = 0; i < StaffManager.ApplicantsPerDay; i++)
            {
                float v = 1.88f - i * 0.38f;
                applicantTexts[i] = FrameText(f, board, $"Applicant_{i}", -1.12f, v, new Vector2(320f, 180f), 22, "", ink, align: TextAnchor.MiddleLeft);
                applicantTexts[i].horizontalOverflow = HorizontalWrapMode.Wrap;
                hireButtons[i] = FrameButton(f, board, $"Hire_{i}", -0.5f, v, 0.24f, 0.12f, m.HandleCider);
                StaffButtonSetup(hireButtons[i], StaffButton.Kind.Hire, i, 0);
                FrameText(f, hireButtons[i].transform, "Label", -0.5f, v, new Vector2(120f, 50f), 30, "HIRE", Color.black, bold: true, offset: 0.05f);
            }
            for (int d = 0; d < 7; d++)
                headers[d] = FrameText(f, board, $"Day_{d}", 0.55f + d * 0.09f, 2.0f, new Vector2(60f, 40f), 24, "", ink);
            for (int r = 0; r < StaffManager.BoardRows; r++)
            {
                float v = 1.85f - r * 0.38f;
                staffTexts[r] = FrameText(f, board, $"Staff_{r}", 0.07f, v, new Vector2(370f, 180f), 21, "", ink, align: TextAnchor.MiddleLeft);
                staffTexts[r].horizontalOverflow = HorizontalWrapMode.Wrap;
                for (int d = 0; d < 7; d++)
                {
                    var b = FrameButton(f, board, $"Rota_{r}_{d}", 0.55f + d * 0.09f, v, 0.075f, 0.08f, m.Liquid);
                    StaffButtonSetup(b, StaffButton.Kind.Rota, r, d);
                    rota[r * 7 + d] = b.GetComponent<Renderer>();
                }
                fireButtons[r] = FrameButton(f, board, $"Fire_{r}", 1.42f, v + 0.06f, 0.2f, 0.1f, m.Customer);
                StaffButtonSetup(fireButtons[r], StaffButton.Kind.Fire, r, 0);
                FrameText(f, fireButtons[r].transform, "Label", 1.42f, v + 0.06f, new Vector2(120f, 50f), 30, "FIRE", Color.black, bold: true, offset: 0.05f);
                var pay = FrameButton(f, board, $"Pay_{r}", 1.42f, v - 0.07f, 0.2f, 0.1f, m.HandleCider);
                StaffButtonSetup(pay, StaffButton.Kind.PayRise, r, 0);
                FrameText(f, pay.transform, "Label", 1.42f, v - 0.07f, new Vector2(120f, 50f), 30, "PAY", Color.black, bold: true, offset: 0.05f);
            }
            var sb = board.gameObject.AddComponent<StaffBoard>();
            SetRefs(sb, "applicantTexts", applicantTexts.Cast<Object>().ToArray());
            SetRefs(sb, "hireButtons", hireButtons.Cast<Object>().ToArray());
            SetRefs(sb, "staffTexts", staffTexts.Cast<Object>().ToArray());
            SetRefs(sb, "fireButtons", fireButtons.Cast<Object>().ToArray());
            SetRefs(sb, "rotaButtons", rota.Cast<Object>().ToArray());
            SetRefs(sb, "weekdayHeaders", headers.Cast<Object>().ToArray());
        }

        private static void BuildOrderBoardOn(WallFrame f, Transform board, Palette m)
        {
            var ink = BoardInk;
            FramePanel(f, board, "Backing", 0f, 1.33f, 1.0f, 1.25f, m.WoodDark, 0.01f);
            BoardArt(board, "Prop_Board_Orders", "Backing");
            FrameText(f, board, "Title", 0f, 1.85f, new Vector2(400f, 60f), 38, Loc.Key("BREWERY ORDERS"), Color.white, bold: true);
            DrinkType[] drinks = { DrinkType.Lager, DrinkType.Bitter, DrinkType.Cider };
            for (int i = 0; i < drinks.Length; i++)
            {
                float v = 1.62f - i * 0.25f;
                var button = FrameButton(f, board, $"Order_{drinks[i]}", 0f, v, 0.85f, 0.2f, m.Ceiling);
                var so = new SerializedObject(button.AddComponent<KegOrderButton>());
                so.FindProperty("drink").intValue = (int)drinks[i];
                so.ApplyModifiedPropertiesWithoutUndo();
                FrameText(f, board, "Label", 0f, v, new Vector2(380f, 80f), 34,
                    $"{Drinks.Name(drinks[i])} keg  {Money.Format(KegSupplier.KegPricePence(drinks[i]))}", ink, offset: 0.05f);
            }
            var glasses = FrameButton(f, board, "Order_Glasses", 0f, 0.85f, 0.85f, 0.2f, m.Ceiling);
            glasses.AddComponent<GlassOrderButton>();
            FrameText(f, board, "Label", 0f, 0.85f, new Vector2(380f, 80f), 30, Loc.Key("Box of 6 glasses  £9.00"), ink, offset: 0.05f);
        }

        private static void BuildEventsBoardOn(WallFrame f, Transform board, Palette m)
        {
            FramePanel(f, board, "Backing", 0f, 1.55f, 1.6f, 1.45f, m.Dark, 0.01f);
            BoardArt(board, "Prop_Board_Events", "Backing");
            FrameText(f, board, "Title", 0f, 2.15f, new Vector2(700f, 60f), 36, Loc.Key("THEME NIGHTS (weekly)"), Color.white, bold: true);
            for (int d = 0; d < 7; d++)
            {
                float v = 1.98f - d * 0.15f;
                var button = FrameButton(f, board, $"Day_{d}", 0f, v, 1.45f, 0.12f, m.WoodDark);
                var label = FrameText(f, board, $"Label_{d}", 0f, v, new Vector2(700f, 55f), 28, "", Color.white, align: TextAnchor.MiddleLeft, offset: 0.05f);
                var so = new SerializedObject(button.AddComponent<EventBoardButton>());
                so.FindProperty("weekday").intValue = d;
                so.FindProperty("label").objectReferenceValue = label;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static void BuildCatalogueOn(WallFrame f, Transform board, Palette m)
        {
            var ink = BoardInk;
            FramePanel(f, board, "Backing", 0f, 1.5f, 1.25f, 1.55f, m.Ceiling, 0.01f);
            BoardArt(board, "Prop_Board_Catalogue", "Backing");
            FrameText(f, board, "Title", 0f, 2.18f, new Vector2(520f, 60f), 36, Loc.Key("FURNITURE CATALOGUE"), ink, bold: true);
            for (int i = 0; i < DecorCatalog.All.Length; i++)
            {
                var type = DecorCatalog.All[i];
                float v = 2.0f - i * 0.17f;
                var button = FrameButton(f, board, $"Buy_{type}", 0f, v, 1.1f, 0.14f, m.Wood);
                var so = new SerializedObject(button.AddComponent<DecorOrderButton>());
                so.FindProperty("type").intValue = (int)type;
                so.ApplyModifiedPropertiesWithoutUndo();
                FrameText(f, board, $"Label_{type}", 0f, v, new Vector2(500f, 60f), 28,
                    $"{DecorCatalog.Name(type)}   {Money.Format(DecorCatalog.PricePence(type))}", ink, offset: 0.05f);
            }
        }

        private static void BuildUpgradesBoardOn(WallFrame f, Transform board, Palette m)
        {
            FramePanel(f, board, "Backing", 0f, 1.5f, 1.55f, 1.55f, m.Hazard, 0.01f);
            BoardArt(board, "Prop_Board_Upgrades", "Backing");
            FrameText(f, board, "Title", 0f, 2.18f, new Vector2(700f, 60f), 34, "UPGRADES", BoardInk, bold: true);
            for (int i = 0; i < Expansions.All.Length; i++)
            {
                var id = Expansions.All[i];
                float v = 1.99f - i * 0.19f;
                var swatch = FrameButton(f, board, $"Job_{id}", 0f, v, 1.45f, 0.17f, m.Ceiling);
                var label = FrameText(f, board, $"Label_{id}", 0f, v, new Vector2(700f, 100f), 26, "", BoardInk, align: TextAnchor.MiddleLeft, offset: 0.05f);
                var so = new SerializedObject(swatch.AddComponent<ExpansionButton>());
                so.FindProperty("id").intValue = (int)id;
                so.FindProperty("label").objectReferenceValue = label;
                so.FindProperty("swatch").objectReferenceValue = swatch.GetComponent<Renderer>();
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static void BuildPriceBoardOn(WallFrame f, Transform board, Palette m)
        {
            var chalk = new Color(0.95f, 0.95f, 0.9f);
            FramePanel(f, board, "Chalkboard", 0f, 1.62f, 1.0f, 0.8f, m.Dark, 0.01f);
            BoardArt(board, "Prop_Board_Prices", "Chalkboard");
            FrameText(f, board, "Title", 0f, 1.93f, new Vector2(400f, 60f), 40, "PRICES", chalk, bold: true);
            DrinkType[] drinks = { DrinkType.Lager, DrinkType.Bitter, DrinkType.Cider };
            var labels = new Text[drinks.Length];
            for (int i = 0; i < drinks.Length; i++)
            {
                float v = 1.74f - i * 0.2f;
                labels[i] = FrameText(f, board, $"Label_{drinks[i]}", -0.16f, v, new Vector2(270f, 60f), 30, "", chalk, align: TextAnchor.MiddleLeft);
                foreach (var (du, delta, symbol) in new[] { (0.26f, -10, "-"), (0.38f, 10, "+") })
                {
                    var button = FrameButton(f, board, $"{(delta < 0 ? "Minus" : "Plus")}_{drinks[i]}", du, v, 0.09f, 0.09f, m.Ceiling);
                    var so = new SerializedObject(button.AddComponent<PriceButton>());
                    so.FindProperty("drink").intValue = (int)drinks[i];
                    so.FindProperty("deltaPence").intValue = delta;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    FrameText(f, board, "Symbol", du, v, new Vector2(40f, 40f), 36, symbol, Color.black, offset: 0.05f);
                }
            }
            SetRefs(board.gameObject.AddComponent<PriceBoard>(), "labels", labels.Cast<Object>().ToArray());
        }
    }
}
