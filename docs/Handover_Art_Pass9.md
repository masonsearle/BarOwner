# Art pass 9: build-mode tab icons and small fixes (code chat, 30 Nov 2026)

The early-game and UI pass is in. Build mode now shows a rendered picture of every placeable (the code makes
these itself: **BarOwner > Build Thumbnails**, also at the end of Build Pub Scene). These small pieces are left
for the art.

## 1. Build-mode tab icons (most important)
- Eight flat white icons on transparent PNGs, **128×128**, readable at 26 px. The code tints them dark brown on the gold tab.
- Use the same style as the `UI_Hud_*` icons. Export them to `Art/UI/`:

| File | Idea |
|---|---|
| `UI_TabIcon_Furniture.png` | a chair or table |
| `UI_TabIcon_Walls.png` | a brick wall section |
| `UI_TabIcon_Bar.png` | a beer tap |
| `UI_TabIcon_FitOut.png` | a toilet or tap and basin |
| `UI_TabIcon_Decor.png` | a picture frame or plant |
| `UI_TabIcon_Rooms.png` | a floor plan or paint roller |
| `UI_TabIcon_Floors.png` | floorboards |
| `UI_TabIcon_Kitchen.png` | a frying pan |

## 2. `Icon_Orders` (laptop app icon)
- The keg reads like a rice cooker. Redraw it as a recognisable metal keg (ribs, coupler on top) or a delivery box,
  in the same glossy phone-parody style as the other app icons.

## 3. Housekeeping
- `Art/UI/UI_Logo.png` (the old BarOwner logo) isn't used by anything any more. The developer deletes it from the
  project; keep the source in `BarOwner_Art` if you want it.

## Notes
- Unity picks the tab icons up by name as soon as they're in `Art/UI` (no rebuild needed for the icons; Build Pub
  Scene re-renders the thumbnails).
- Same export rules and licence notes as before (`claude/Licences.md`).
