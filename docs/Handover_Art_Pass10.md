# Art pass 10: the staircase and the upstairs (code chat, 30 Nov 2026)

The first floor is in (GDD M28): buy the **First floor** upgrade on the laptop, put a **staircase** in (build mode,
Fit-out tab), and build upstairs. It works in greybox. These make it look right. Unity picks the FBX files up by
name from `Art/Props`; then run **Build Pub Scene**.

## 1. `Prop_Staircase.fbx` (most important)
- **Size:** 1.2 m wide, 4.6 m long, rising **3.3 m** (16 steps, each about 0.206 rise × 0.29 run).
- **Origin:** on the floor at the **middle of the footprint**. The stairs climb towards **+Z**: the bottom step
  starts at z −2.3, and the top step's nose is at z +2.3, at y 3.3.
- **Look:** a pub's back stairs: dark wooden treads and risers, a closed string on both sides, turned spindles and
  a brass or dark-wood handrail on both sides about 0.95 m above the step noses. A carpet runner (deep red, brass stair
  rods) would be lovely.
- **No colliders** are needed: the code adds an invisible ramp people walk on.

## 1b. `Prop_Staircase_Left.fbx` and `Prop_Staircase_Right.fbx` (turning stairs)
- Two flights of 8 steps with a **1.2 m half landing** at 1.65 m: **3.5 × 3.5 m** overall (flights of 2.3 m), rising 3.3 m.
- **Origin:** on the floor at the middle of the 3.5 m square. The first flight starts at z −1.75 and climbs
  towards +Z along one side (x −1.75…−0.55 for the right-turning one, mirrored for the left); the landing fills the
  far corner (z 0.55…1.75); the second flight climbs towards +X (right) or −X (left) along z 0.55…1.75 and steps
  off at the far side at y 3.3.
- Same look as the straight one: treads, closed strings, spindles and handrails, newel posts at the landing.

## 1c. `Prop_Doorway.fbx`: split the jambs
- Doorways placed side by side now open into one wide arch: the code hides the posts between them.
- Please re-export `Prop_Doorway` with the two side posts/architraves as separate children named **`Jamb_L`**
  (−X side) and **`Jamb_R`** (+X side), and the head/lintel as **`Header`** running the full 1 m. Until then a joined
  doorway shows its greybox pieces.

## 2. `Prop_Balustrade.fbx` (nice to have)
- A 1 m length of banister rail with spindles, about 0.95 m high, origin on the floor at the middle, running along
  local X. The code will line the stairwell's open edges upstairs with these in a later pass.

## 3. Roof deck dressing (new, from the code's phase 2)
- The first floor is now a flat **roof deck** over the building and every room you build, with a brick parapet
  (0.95 m) round its open edges; rooms built up there get a flat roof with a low parapet automatically.
- `Prop_RoofDressing` pieces would make it read as a real roof (optional, placed by hand later): a chimney stack
  (0.8 × 1.5 × 0.6), a roof hatch (1 × 0.3 × 1), an extractor vent, and a strip of lead flashing/coping (1 m long,
  0.2 wide) the parapet code could use instead of its plain top.
- Textures: the deck uses the roof felt material; a tileable **roof felt** and **brick coping** texture
  (512², in the pass-5 look style) would lift it.

## 4. Upstairs walls (optional, later)
- The upstairs uses the greybox brick and wallpaper for now. A `Prop_UpstairsFront.fbx` (the first-floor storey of
  the street front: brick, three sash windows, a string course between the floors) would finish the outside.
  It sits on top of `Prop_PubFront` at y 3.3, origin like `Prop_PubFront`, about 8 m wide and 3.2 m tall.

## Notes
- Same export rules and licence notes as before (`claude/Licences.md`).

### 2026-11-30: wired in (code chat)
- Copied into `Art/Props`: the three staircases, `Prop_Doorway` (split), `Prop_Balustrade`, the four roof-dressing
  pieces, `Prop_UpstairsFront`, and the re-exported `Prop_Roof` / `Prop_PubFront`; the two textures into `Art/Textures`.
- Stairs use the new models. Joined doorways hide `Jamb_L` / `Jamb_R` and keep the art.
- The deck uses `TexC_Prop_RoofFelt` (a tile every 2 m); `Prop_RoofDressing_Coping` runs along every parapet top;
  `Prop_Balustrade` lines every stairwell edge (open where the stairs arrive, with a collider).
- `Prop_UpstairsFront` appears at (−5, 3.3, −6.1) once you've built walls along most of the front edge upstairs.
- Chimney stack, roof hatch and roof vent are buyable in build mode (Furniture tab) for the roof terrace.
- The pitched `Prop_Roof` hides when the First floor upgrade is bought.
