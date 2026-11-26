# Art pass 7: bar fridge and bottles (code chat, 2026-11-26)

Bottled drinks are in (GDD M27 phase 2). Staff and players pour a bottle from a bar fridge into a pint glass. Until the art comes, the fridge is a greybox. Unity picks each file up by name, and **BarOwner → Build Pub Scene** puts it in.

## 1. `Prop_BarFridge.fbx` (most important)
- **What:** an under-counter glass-door bottle fridge, one 1 m back-bar unit. It sits beside the back bars, so match `Prop_BackBar`'s cabinet style (dark wood or black, the same top).
- **Size:** 1.0 × 0.93 × 0.45 m, origin on the floor at the centre.
- **Front:** the glass doors face **+Z**, the staff side, the same as the back bar.
  - Two hinged or sliding glass doors with a brass or chrome handle.
  - A cool white-blue strip light inside at the top.
  - A small temperature display is a nice extra.
- **Top:** a flat top at 0.93, because a glass rack or sink can sit on it.
- **Inside:** two wire shelves, at about 0.22 and 0.56.
  - Put **16 bottles** on them as separate child objects named **`Bottle_0` … `Bottle_15`**. The code shows more of them as the fridge fills up.
  - Mix brown and green glass, with a few labels in plain colours. No real brands.

## 2. `Prop_Bottle.fbx` (for later, but model it now)
- A 330 ml beer bottle: Ø 0.06 × 0.22 m, origin at the centre, a crown cap, and the label as a separate material (`Prop_BottleLabel`) so the code can tint it per drink.
- It will be used when a staff member or player is seen pouring a bottle, and on tables.

## 3. `Prop_BottleCrate.fbx` (for later)
- A plastic crate of 24 (4 × 6) with bottles: 0.4 × 0.3 × 0.27 m, origin on the floor. Crates will be carried in from deliveries in a later pass.

## 4. Clip `Pour_Bottle` (NPC rig, optional)
- Bar staff take a bottle from the fridge, crouching slightly to the fridge at about 0.5 m, and pour it into a glass in the other hand. A 1.5–2 s one-shot.
- Bake it like the other staff clips.

## Notes
- **Plain back bar:** the back bar without the bottle shelf needs no new art. It's `Prop_BackBar` without `Prop_BackBarBottles`.
- **Lettering:** labels and any lettering must use OFL fonts, not Windows fonts (see `claude/Licences.md`).
- **Export:** export the same way as pass 6, and keep the sources.
