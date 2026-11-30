# Art pass 8: spirits back bar (code → art)

The spirits back bar works in greybox now (GDD M27 phase 3). These models make it look right. Same rules as
before: FBX, metres, +Z = the staff side (where the bartender stands), origin on the floor at the centre of the
1 m back-bar footprint unless noted, shared `Pub_Atlas` where possible.

| File | What | Notes for the code |
|---|---|---|
| `Prop_SpiritsRail.fbx` | Backboard + brass optic rail + four upside-down 70 cl bottles in optics | Sits on top of `Prop_BackBar` (no bottle shelf). Bottles centred at x = -0.36, -0.12, 0.12, 0.36, z = -0.15, bottle middle y ≈ 1.5, measure/lever at y ≈ 1.3. Name the bottle meshes `Bottle_Gin`, `Bottle_Vodka`, `Bottle_Rum`, `Bottle_Whisky` (the code tints them and finds them by name). |
| `Prop_MixerGun.fbx` | Soda gun in its holster with the hose dropping behind | Origin at the base of the holster; placed at (0.36, 0.93, 0.08). About 0.12 × 0.3 × 0.15. |
| `Prop_GarnishTray.fbx` | Stainless tray with four wells: ice, lime wedges, lemon slices, mint | Origin at the bottom centre; placed at (-0.3, 0.93, 0.08). About 0.34 × 0.08 × 0.16. |
| `Prop_SpiritBox.fbx` (nice to have) | Cardboard box holding one 70 cl bottle, carried in from deliveries | Origin on the floor; about 0.12 × 0.32 × 0.12. Today it uses the bottle crate. |
| `Prop_HighballGlass.fbx` (later) | Tall glass for mixed drinks | Same setup as the pint glass (unit-cylinder liquid inside). Mixed drinks use pint glasses for now. |

Animation (nice to have): `Make_Drink` on `NPC_Male`/`NPC_Female`, about 2 s, at a back bar: glass up to an optic,
a squirt from the gun, drop a wedge in. Staff use `Pour_Bottle` for this today.

### 2026-11-30: wired in (code chat)
- All five props and the new `NPC_Male.fbx` are copied into `Art/Props` / `Art/Characters`.
- The spirits back bar uses `Prop_SpiritsRail` (bottles tinted per spirit), `Prop_MixerGun` and `Prop_GarnishTray`.
- Delivered spirits come in `Prop_SpiritBox` (its own prefab).
- A glass turns into `Prop_HighballGlass` once a shot, mixer or garnish goes in (narrower liquid). Customers drink mixed drinks from a highball, and staff hold one while making and carrying them.
- Staff play `Make_Drink` (2.3 s) at the spirits bar, facing it.
