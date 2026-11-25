# Art pass 5: requests from the code chat (2026-11-23, logo added 2026-11-25)

Two new clips on the NPC rig, plus the game's new logo (the game is now called **Pint Pullers**). Add the clips to `NPC_Male.fbx` like the other clips; the female uses them through Humanoid retargeting.

The code already looks for these clip names. Once Unity imports a clip with one of these names, it plays with no code change.

## 1. `Wash_Hands`: a real hand-washing loop
- **When:** customers stand at the hand basin after the loo. Right now they play `Wash_Glass` (the bar-staff glass wash), which looks wrong.
- **Pose:** stand facing the basin, hands low and forward over it, about **0.85 m** high and **0.35 m** in front of the hips.
- **Motion:** rub the hands together, palms then backs, then a quick shake-off. Optionally a look up at the mirror partway through.
- **Loop:** 4–6 s, seamless, with **Loop Time** on. Root stays put (Bake Into Pose, as for the other clips).
- **Props:** none. The code adds the running-water sound.

## 2. `Walk_Cue`: walking with a pool cue
- **When:** pool players move round the table to their next shot while carrying the cue. They used to glide on the spot in `Pool_Wait`.
  - The code now plays the normal `Walk` while they move, so their legs work, but the cue arm swings as if empty.
  - With this clip they walk properly with the cue.
- **Pose:** the same walk cycle as `Walk` (same speed, **1.1 m/s**, so it matches the NavMesh speed). The right hand grips the cue at the `Socket_RightHand` socket, held upright-ish (butt near the hip, tip up past the shoulder), as in `Pool_Wait`. The right arm doesn't swing; the left arm swings normally.
- **Loop:** one stride cycle, seamless, with **Loop Time** on. Root motion baked into the pose like `Walk`.
- **Props:** the held cue is `Prop_CueHeld` (already in the project); the code attaches it to the socket.

## 3. The Pint Pullers logo (`UI_Logo_PintPullers.png`)
The game is now **Pint Pullers** (was BarOwner). The main menu stops using the old `UI_Logo` and shows the name as text until this file arrives; Unity picks it up by file name.
- **Look:** a traditional enamel pub sign or sign-writer's board. Gold lettering with a dark outline on oxblood or deep green, with a bevelled frame. A pint glass or a beer-pump handle can sit in the design (a foaming pint between the two words works).
- **Must read small.** It goes on the Steam capsule, which is shown at about 230×87 px in some places. Keep the words big and the detail low; test it at that size.
- **File:** PNG with a transparent background, about **2048×720**, into `Art/UI`. Also a square **512×512** badge version (`UI_Logo_PintPullers_Square.png`) for the app icon and socials.
- Keep the source file, and note how it was made (for the licence and AI-content file the store page needs).
- The capsule art itself will be done by a human illustrator (launch plan, phase 2). This logo is the in-game and working version.

## Export notes
- Use the fixed exporter from the arm-fix pass (`look_lib.export_char`): rest pose cleared, strips set to extrapolation *Nothing*. Then the bind pose stays correct.
- Leave the rig object's scale and the units exactly as in the last export (the 23:12 one). The importer rebuilds the avatar automatically when the file changes.
- The clip names must match exactly: `Wash_Hands`, `Walk_Cue`.

## Optional, if there's time (player character screen)
Players now build their own landlord on the main menu from the existing NPC parts. Any extra `Hair_M_*` / `Hair_F_*`, `Hat_*_*` or `Glasses_*_*` parts would give more choice. Follow the existing naming and the code needs only a one-line list change. Good candidates:
- a long-hair style for men;
- a pixie crop and curls for women;
- a bucket hat;
- a beret.
