# Art pass 6: requests from the code chat (2026-11-25)

Three jobs:
1. Fix the glass sink, which has no tap.
2. A proper player glass-washing animation.
3. A small kit of UI pieces from the UI review.

The pass-5 jobs (`Wash_Hands`, `Walk_Cue`, the Pint Pullers logo) still stand. The logo matters most: the main menu still shows the name as plain text.

## 1. `Prop_GlassSink`: add the tap (bug)
- **Problem:** when `Prop_GlassSink` loads, the code hides its own greybox basin, tap and drainer. The model has a basin and drainer but **no tap**, so the bar sink has none. The spray of water then comes out of thin air when you wash a glass.
- **Fix:** add a tap to the model, as a child mesh called **`Tap`**.
  - A pillar tap with a gooseneck spout, or a pub pre-rinse spray: a tall spout on a spring with a squeeze head. The pre-rinse spray suits the "hold E to spray" action best.
  - **Mount:** at the back corner of the basin on the staff side, around (x −0.46, z +0.12), on the bar top (y 0).
  - **Spout tip:** over the middle of the basin at about **(x −0.22, y 0.32, z 0)**, pointing straight down. The water the code draws runs from there into the basin (its top is at y ≈ 0.23).
  - Add an empty **`SprayPoint`** at the spout tip, with Y pointing down the water. The code will move the water and the hand target to it.
  - Height: keep the top of the tap under **0.45 m** above the bar top. Customers look over it.
- **Re-export:** keep everything else the same: origin on the bar top, basin at x −0.23 (0.54 × 0.12 × 0.42), drainer 0.46 wide at x +0.27.
- The hand basin in the toilets (`Prop_HandBasin`) has a tap already; no change needed.

## 2. Player glass wash: `Hands_WashGlass`
- **Now:** holding E at the sink pushes the right glove into a fist over the basin and jiggles it, about 8 mm at 30 Hz. The left hand grips the air where the spray is. It reads as "vibrating fist", not washing up. The code poses the first-person gloves (`Player_Hands.fbx`, shape keys Grip/Fist/Point/Flat, no bones), so this is a small keyframed clip for the code to sample.
- **Deliverable:** `Player_HandsWash.fbx` (into `Art/Props`), with:
  - an empty **`View`** at the origin: the player's eye, −Z forward like a Unity camera, Y up;
  - under it, two empties **`Hand_R`** and **`Hand_L`**. These are the grip points, with the same axes as the glove meshes (+Z fingers, +Y up, the right palm facing −X);
  - an empty **`Glass`**: the centre of the pint glass being washed;
  - a float custom property on each hand, **`pose_Grip`**, **`pose_Fist`**, **`pose_Point`**, **`pose_Flat`** (0–1), keyed alongside the transforms. Shape-key animation on a copy of the gloves is fine too; the code only needs the weights;
  - one clip, **`Hands_WashGlass`**.
- **Motion:** one glass, **1.1 s** (exactly the wash time per glass), looping seamlessly.
  1. The left hand dips into the basin and grips a glass upside down (`Grip`).
  2. It pushes the glass up onto the spray with a quick half-twist, twice.
  3. It lifts the glass, gives it one small flick to shake it off, and moves it towards the drainer on the right.
  4. Meanwhile the right hand holds the spray head, palm round it (`Fist`), and squeezes in time with each twist (a small 5–10° wrist roll, not a jiggle).
- **Where things are:** the sink is about **0.55 m** in front of and **0.5 m** below the eye; the spray tip is about 0.3 m above the basin.
  - Keep both hands inside a 0.45 m reach of `View`, and below the eye-line.
  - The glass must stay in view (it's the point of the shot).
- **The glass:** the code puts a `Prop_PintGlass` at the `Glass` empty for the length of the wash, so don't model one into the clip. It's Ø 0.085 × 0.15 with its origin at the centre.
- The code chat wires it: when the clip is in, holding E at the sink plays it instead of the jiggle. Other players see the same hands round your head, as they do now.

## 3. UI kit pieces (from the UI review)
The code fixed the layout problems: content over the frame, missing checkbox labels, clipped build bar, stretched laptop buttons. These pieces are what's still drawn by code in a plainer style than the rest of the art. PNGs into `Art/UI`, same style as the pass-4 buttons (enamel, brass, warm wood). Sizes are the art size; they get drawn about half that on a 1080p screen.

| File | Size | What it is |
|---|---|---|
| `UI_Check_Box.png` | 64×64 | Empty checkbox: a dark recessed square with a thin brass rim. 9-slice border 20 px. |
| `UI_Check_Tick.png` | 64×64 | The tick that sits in it: a hand-painted gold tick, transparent background. |
| `UI_Slider_Track.png` | 256×32 | Slider groove, dark and recessed. 9-slice border 16 px left and right. |
| `UI_Slider_Fill.png` | 256×32 | The filled part, warm gold. Same 9-slice. |
| `UI_Slider_Knob.png` | 64×64 | A brass knob, like a beer-pump ball or a bar-stool stud. |
| `UI_Tab.png`, `UI_Tab_On.png` | 220×80 | Build-mode tab plates, off and selected. 9-slice border 24 px. The selected one is gold, like `UI_Button_Gold`. |
| `UI_Icon_Lock.png` | 128×128 | A small padlock for things that unlock later in the first week: build tabs, catalogue items, laptop apps. Gold or cream, readable at 24 px. |
| `UI_Laptop_Wallpaper.png` | 2960×1680 | **Redo**: it still says **THE RED LION**. Make it the Pint Pullers pub sign, or a neutral bar-back photo look with no name. |
| `UI_Ribbon.png` | 1024×160 | Optional: a title ribbon or brass plaque for card titles ("DAY 3 REPORT", "SETTINGS"). Transparent ends; the text is drawn by code. |

- **The card frame needs no change.** For the record, the code now 9-slices `UI_Panel.png` at **96 px**, so the whole stitched corner stays put. If you redo the panel, keep the dashed line inside 90 px of the edge.
- **Optional: the phone in the hand.** The player holds a plain grey slab while the phone UI is up (`Prop_Phone`). Something matching `UI_Phone_Frame`, about 0.075 × 0.155 × 0.009 m: a dark bezel, camera pill, and a separate `Screen` material the code can light up.

## Export notes
- Use the same exporter and settings as pass 5. For the sink, re-export just `Prop_GlassSink.fbx`.
- Names must match exactly: `Tap`, `SprayPoint`, `View`, `Hand_R`, `Hand_L`, `Glass`, `Hands_WashGlass`.
- Keep the source files and note how each was made, for the licence and AI-content list (`claude/Licences.md`).
