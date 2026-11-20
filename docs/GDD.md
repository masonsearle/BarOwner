# BarOwner — Game Design Document

> Working title. Living document: update it when a decision changes, not after.

## Pitch
A first-person, physics-driven bar management game. You (solo or with up to 3 friends) own a run-down
bar and turn it into the best spot in town. You do every job with your own hands: pour the pints,
haul kegs up from the cellar, chuck out troublemakers, paint the walls, and write the rota. It plays
like Schedule I's hands-on business loop with How to Fish's tactile physics and co-op chaos.

## Design pillars
1. **Hands-on everything.** Anything you can do from a menu, you can also do physically. Kegs are heavy
   objects you carry. Glasses can break. A pint is poured by holding and tilting. Menus are reserved for
   things that are menus in real life too: the rota, the supplier order sheet, the till.
2. **Simple first, deep later.** Day 1 is "pour lager, take money". Complexity unlocks with reputation:
   multiple taps, cocktails, staff, theme nights, pricing strategy. Each system has a *simple layer*
   (always on) and a *deep layer* (opt-in or unlocked).
3. **Chaos is better with friends.** Co-op is a first-class feature, not a mode. Physics mishaps (a
   dropped keg rolling down the stairs) should be funny, not punishing.
4. **Your bar, your identity.** Decor, theme nights, prices and staff all express what kind of bar
   you run, and they attract different customers.

## Core loop
```
PREP (morning)  →  SERVICE (open hours)  →  CLOSE (night)  →  INVEST  → next day
order stock        serve, change kegs,      cash up, clean,    hire, decorate,
set prices         handle customers,        read the day's     upgrade, plan
check rota         clean spills             report             theme nights
```
A day of service lasts about 12–15 real minutes and is tunable.

## Systems (simple layer → deep layer)
| System | Simple layer | Deep layer |
|---|---|---|
| **Serving** | Grab glass, hold under tap, serve, take cash | Head quality from tilt, cocktails with recipes, ice/garnish, glass washing |
| **Kegs & cellar** | Keg runs dry; carry a new one down and connect it | Line cleaning, fobbing/waste, cellar temperature, stock rotation |
| **Customers** | Walk in, queue, order, pay, leave; patience bar | Customer types (students, regulars, sports fans, troublemakers), moods, tabs, tips, reviews, regulars who remember you |
| **Economy & pricing** | Set one price per drink | Demand curves per customer type, supplier deals, deliveries, happy hours |
| **Staff & rota** | Hire one bartender who serves automatically | Applicant stats (speed, charm, honesty), weekly rota grid, wages, fatigue, theft |
| **Theme nights** | Pick a night (quiz/karaoke/live music/sports) | Each shifts the customer mix, demand and mess; needs equipment and decor |
| **Decor & build** | Place furniture from a catalogue | Ambience score, capacity, layout affects flow, paint/flooring |
| **Incidents** | Spills to mop, broken glass | Fights, drunk customers, bouncers, licence inspections |
| **Progression** | Reputation stars unlock items | Expanding the building, licences (late hours, live music), second bar |

## Level & progression: your pub and your land
You've bought a small pub: the **bar room** (front door on the street, completely empty), the **office**
behind it (desk and safe; bare walls) and the **cellar** down the stairs behind the staff door,
plus a starting budget of **£2,000**. You build the bar, tables and everything else in build mode.

Round the pub is **your land** (grass, x -1..17, z -6..15). It can't be used until you build on it: put up walls
and as soon as an area is fully closed in (by your walls alone or against the pub's own walls; doorways and
windows count as wall, a door isn't needed) it becomes a **room**: a floor, ceiling/roof and ceiling light go
in automatically, and it counts as indoors and customer area (paint it staff-only, put toilets in it,
whatever). The bar room's east wall is ordinary wall pieces, so you can cut doorways (or windows) through
into the rooms you build. Lay patio, decking or gravel on open land (Floors/Walls tab) and it becomes an outdoor
customer area: a beer garden, a smoking area.

Upgrades on the upgrades board in the office: night cleaner (£40 + £12 a night), glass trays (£80), office laptop (£250).
Before the first night you put up the staff noticeboard, brewery order board and price board (build mode, Loos/Office tab;
the first of each board is free): the pub won't open without them. Boards can go on any wall and be moved later.
Capacity comes from the customer floor area (1.6 m² a person): more room, more punters.

Layout (x east, z north, street to the south): bar room x -9..-1, z -6..3; office x -9..-3, z 3..9; cellar stairs
x -3..-1, z 3..9; cellar under the ground to the north (x -3..4, z 9..14). Keg and furniture deliveries are left
on the pavement out front. Props are Kenney Furniture Kit (CC0) models in `Assets/_Project/Art/Kenney/FurnitureKit`.

## Co-op model
- Host + up to 3 clients (Unity Netcode for GameObjects, client-hosted).
- Shared bar, shared money, the host owns the save file. Any player can do any job.
- **Authority rules** (see `CLAUDE.md`): the server owns the simulation (customers, economy, time,
  stock). A player owns their own movement and whatever object they are holding.
- Later: Steam friends invites via Unity Relay/Lobby or Steamworks transport.

## Feel targets
- First-person movement: weighty but responsive, with a slight head bob. Sprint and a small hop, but no parkour.
- Held objects follow a springy physics hold point and keep their mass. Heavy items (kegs) slow you down,
  can't be thrown far, and later can be carried by two players.
- Every interaction gets feedback: sound, small particle/UI response, and a camera nudge where it fits.

## Art & audio direction
Stylised low-poly with chunky silhouettes and flat colours plus soft gradients (Schedule I / How to Fish).
Warm tungsten bar lighting against a cool blue street outside. Audio: room tone, glass clinks, crowd murmur
that scales with occupancy, and a jukebox you control.

## Tech
- Unity 6.3 (6000.3.x), URP, Input System (project-wide actions), Netcode for GameObjects 2.x.
- Code under `Assets/_Project/`. Greybox first, art pass later.

## Roadmap
Each milestone ends in a playable build, tested in co-op.

| # | Milestone | Done when |
|---|---|---|
| ✅ M1 | Foundation | Two players can join, walk around a greybox bar, pick up / carry / throw objects, and see each other do it |
| ✅ M2 | Pour a pint | Glass + tap: hold to fill, fill level visible, serve to a test customer, cash goes in the till (synced) |
| ✅ M3 | Customers v1 | Customers spawn, queue at the bar, order, wait with patience, pay or leave angry; day timer |
| ✅ M4 | Kegs & cellar | Kegs deplete per pour; carry new keg from cellar and couple it; deliveries |
| ✅ M5 | Day cycle & economy | Prep → service → close; prices; stock ordering; end-of-day report; save/load |
| ✅ M6 | Staff & rota | Hire, rota grid, staff AI serve/clean, wages |
| **M7** | **Decor & theme nights** | Phase 1: furniture placement mode, ambience, theme night scheduling. ✔ **Phase 2 (shows you can play)**: each theme night has a show at its stage kit (quiz and karaoke at the mic stand, now needed for the quiz too; live music at the amp; the match at the telly), with a floating show board over it (question, now singing, now playing, the score) and customers gathering in front to watch or dance. **Quiz Night**: E at the mic from 7pm to host (minigame from the mic: read the question, start the clock, reveal; you see the answer) or it runs itself from 8.30; 2 rounds × 5 questions from a bank of general-knowledge questions; every group of customers is a team (cleverer by type, worse when drunk, bigger tables do better) scribbling at their table; other players are "the landlord's lot" and answer 1/2/3 in their own minigame view; scores after each round, the winners take the prize (stays in the till if the players win), hosted quizzes go down better. **Karaoke**: from 6.30 customers get up and sing one after another (the drunk and the brave first), the crowd cheers or winces by how it's going; put your name down at the mic and when you're up it's a rhythm minigame (D F J K, notes fall to a hit line, perfect/good/miss) with crowd reactions and a whip-round for the till scaled by the crowd and your accuracy. **Live Music**: a band (four spawned Performer NPCs: singer, guitar, bass, drums with greybox kit) sets up round the amp at 7.30 and plays 8–9 and 9.30–10.30; the crowd dances, cheers between songs, mood lifts; ask for one more song once a set. **Sports Night**: a simulated match on the telly (kick-off 7.45, half time, full time ~9.45), goals (home side favoured), near misses and cards with crowd roars and groans, a £1 sweepstake from the fans into the till, mood by the result; turn it up once a match. Animation hooks Dance, Sing, Quiz_Write, Play_Guitar, Play_Bass, Play_Drums (see the art handover). Next: theme-night props and art, booking better bands, quiz question packs, a real league table for sports nights |
| **M8** | **Vertical slice** | Corner pub level + progression ✔, menus + online co-op (join codes) ✔ (in progress); audio + feel, art polish, Steam page |
| ✅ M9 | Living pub: NPC personalities | 6 customer types drawn by time of day and theme night; several rounds and drunkenness; troublemakers (chuck out / cut off); bouncer staff role; saved named regulars who order "the usual" |
| **M10** | **Social pub** | ✔ Phase 1: every customer has an identity (name, age, job, town, favourite drink) and a UK driving licence you can inspect (F); fake IDs with tells (expired, misspelt, no hologram, wrong photo); bouncers ID-check at the door; licensing fines for serving under-18s; talk to customers (how's your night, opinion of the pub, about them, ask to leave); couples and groups of mates arrive and sit together; customers chat, argue (can boil over into trouble) and wander over to talk to strangers; regulars remember friends and come in together. ✔ Phase 2: mood that changes over the night (service speed, short pints, prices, ambience, spills, dirty toilets, rows, troublemakers) and drives tips, staying for another and reviews; online reviews on the way out (stars + a line about their night) on a laptop Reviews tab and the day report, nudging reputation; gossip (ejections, reviews, regulars' news, staff quitting) in conversations and when you ask how their night is; regulars' life events (birthday, engaged, new baby, promotion, new job, break-up, lost job) change how often they come in, how they drink and tip and what they talk about; mood on the customer panel. ✔ Phase 3 (conversations): the talk panel offers three things to say at a time (click or 1/2/3), picked for who they are: their job (lines per job), home town (each town has its thing), drink, who they're with, weekend plans, uni/work/the old days/the gym by type, their team (banter or cheer), tonight's theme night, gossip, their news (follow-ups: congratulate, commiserate, a drink on the house), holidays, family, telly, music, what would make the pub better (from what it's actually missing), a joke (lands with lads, pensioners and the merry), and date of birth / star sign (fake-ID holders can slip up). Mates chip in and nosy strangers butt in; every few turns they ask you something (how long you've had the place, any trouble, best pint, food, what's on this week from the real schedule, prices, hiring, can I get you one (a tip in the till), are you seeing anyone, should I text my ex...) with three replies (warm / joke / blunt) that move their mood. Lines are slurred when drunk; troublemakers are hostile. The licence is a proper UK photocard drawn at runtime (guilloche card, numbered fields, signature, ghost photo, shimmering hologram) with a portrait that matches the customer's model; fakes show their tell. Talk gesture animation hooks (Talk_Gesture, Sit_Talk, SitStool_Talk). Next: regulars' storylines over weeks, remembering what you talked about |
| **M11** | **Staff personalities** | ✔ Phase 1: six personalities (reliable, student, grafter, party animal, old hand, moody) with no-show/lateness odds, shifts per week they want and preferred days off; morale goes down with overwork and lost days off and up with rest; unhappy staff skip shifts, work slower and quit; excuses and late arrivals announced; rota board shows preferences (orange = working a day they asked off); ask staff how they're doing (F). ✔ Phase 2: pay rise requests on levelling up (morale drops until you pay: PAY on the noticeboard, Pay on the laptop); proper sick days (2-3 days off); personalities that clash (moody vs party animal, old hand vs student, grafter vs party animal) lose morale on shared shifts, with a warning. Next: references, staff chatting to customers, training |
| **M12** | **Chores & upkeep** | ✔ Phase 1: a fixed stock of pint glasses (12 to start, buy boxes of 6); customers leave dirty empties; collect them, put them in the sink, hold E to spray them clean onto the drainer, put them back on the rack; run out and nobody gets served; staff collect and wash up too; dirty glasses get refused; thrown glasses smash; customers use the toilets (queue, cubicle, wash hands); toilets/sinks/mirror face the right way and cubicles have doors. ✔ Phase 2: toilets get grubbier with every visit (more when drunk) and customers moan until someone holds E to clean them; drunk customers spill pints (hold E to mop); the overnight tidy is now the Night cleaner upgrade (£40, then £12 a night: washes up, racks, mops, cleans the loos; without one the mess is still there in the morning); glasswasher bar fixture (£400, washes what's in the sink by itself); Cleaner staff role (spills, toilets, then glasses). Next: mop and bucket you carry, slipping on spills, broken glass to sweep, pest inspections |
| **M13** | **Office laptop & management upgrades** | ✔ Phase 1: office laptop on the builders' board (£250, rep 1.0): one screen for staff & rota (hire, fire, rota with preferences), prices, orders (kegs, glasses), theme nights and accounts (last 28 days: punters, pints, walk-outs, income, costs, profit, till, reputation; saved); staff slots 3 → 5. Next: more slots from a staff room, staff reviews/raises, supplier deals, booking bands, online reviews tab |
| **M13b** | **More staff roles** | ✔ Phase 1: porter role (collects empties, washes, racks; never serves; bar staff leave glasses to them unless they pile up); experience (every shift counts: Trainee → Junior → Regular → Experienced → Veteran), faster work (+4%/level) and more glasses carried at once (1/2/2/3/3); glass trays upgrade (£80, +3 glasses, tray shown in hand); experienced applicants ask for more. ✔ Phase 2: Waiter role: with a waiter on shift, seated customers order the next round from their table; the waiter takes the order, pours it and brings it over (customers give up and go to the bar if it takes too long; players can serve table orders too). Next: training |
| **M14** | **Pub games & gambling** | ✔ Phase 1: darts in the games room (stand at the oche, aim, E to throw; real board scoring, 3-dart turns, best turn of the night on the chalkboard; customers play when it's free, worse when drunk); fruit machine (furniture catalogue, £250: £1 a go, ~83% return; customers' losses build up in its cash box, empty it with F or it's banked overnight; you can gamble the pub's money too). Also: players walk through customers and staff. ✔ Phase 2 (pool minigame): the pool table is a real game (British pub rules, simplified: reds and yellows, first legal pot picks your colour, clear yours then the black; fouls for potting the white, wrong ball first or missing; black early loses) with server-simulated physics balls synced to everyone. Minigame camera mode (shared MinigameCamera: low aim camera behind the white with a guide line, TV angle that follows the balls after the strike, over-the-shoulder view while a customer lines up, slow orbit at the end) and a pool HUD (score line, last call, power bar, controls); aim with the mouse (Shift fine), hold LMB and pull back for power, release to strike; Tab steps away, Q twice concedes. Rack up (E), then a mate joins, a customer takes you on (often for a £5 bet on the till), or practise alone; customers also play each other (£1 a game into the till) and wander over to watch, cheering pots and groaning at fouls; NPCs pick shots with ghost-ball aiming and miss more when drunk. Animation hooks for cue/aim/strike/cheer/groan (NpcModel overrides; any new clip in NPC_Male.fbx becomes a state automatically). Next: art (table, balls, cue, clips), quiz machine, darts minigame camera (M20), league nights |
| **M19** | **Build your own pub** (big overhaul) | Top-down build mode (B, only while closed): grid placement with free-hand (Alt) adjustment, no overlaps, server-validated. ✔ **B1**: buy/place/move/rotate/sell furniture (tables, chairs, stools, high tables, sofas, benches, coffee tables) and decor; seats come from placed furniture; customers put drinks on whatever surface is in front of them; layout saved per slot. Also: held items stay upright; glasses snap onto a tap's drip tray. ✔ **B2**: walls, doorways and half walls on half-metre grid lines (drag to build a run; anywhere indoors except behind the bar; they meet/cross each other; NavMesh rebuilt); Rooms tab paints floor as customer area / staff only (overrides the building's default zones: seats, furniture, decor ambience and glass collecting follow the paint), overlay shows what's what. Toilet/office/kitchen room types come with their fixtures in B3. ✔ **B3 (bar)**: the bar is modular: 1 m bar counters (customers order at the front, staff work behind) and back bars, with fixtures on top (lager/bitter/cider taps fed from the cellar lines, till, glass rack, glass-washing sink); drag to build a run of counter; fixtures move/sell with their piece; bar spots, the queue, the staff side of the bar, staff work spots/idle spots, glass returns and washing all come from wherever you build it; older saves get the standard bar. ✔ **B3 (loos/office)**: Loos/Office tab: walk-in toilet cubicles (customers queue outside the nearest one, use it, then wash at the nearest hand basin + mirror) and the office desk (the laptop appears on it once bought), placeable anywhere indoors except behind the bar; toilets only count once their room is open; the no-toilets moan/ambience penalty follows whether you've any usable cubicle; older saves get the standard toilets/desk (save layoutVersion). Walk-in pieces have a trigger footprint plus solid partitions for the NavMesh; furniture can't block a doorway. Also fixed: glasses bounced off the tap (its collider covered the drip tray). Also: blue preview for wall runs, doorways cut into walls, build camera turns (Z/C, middle mouse). ✔ **B4 (land)**: everyone starts in the same box room (snug + back office + cellar stairs, all fixed); the old fixed rooms are now five empty plots of land (see Level & progression) bought from the build-mode Land tab (overlay: amber for sale, red not yet, green yours; click to select, click again to buy) or the builders' board; buying knocks through the dividing wall or unboards the doorway; the plots arrive empty except the old toilets in the back room and the dartboard in the corner unit; new placeable pool table (4 spots to stand and watch) and picnic table (4 seats); deliveries go on the front pavement; old saves keep the furniture their bought rooms came with, as placeable pieces (layoutVersion 2). ✔ **B4b (blank canvas)**: a new pub starts as an empty snug + office + cellar stairs with a £2,000 budget (no starting bar, tables or toilets); the walls between bits of land come down once you own both sides (LandSeam), so you lay out every room yourself; the beer garden is now plain outdoor land (side plot); the dartboard is placeable furniture (one per pub, with its oche and chalkboard); land has no built-in ambience; older saves keep what they had (classic layout for pieces they're missing; a dartboard if they own the corner unit; layoutVersion 3). ✔ **B4c (build your own rooms)**: the pub is cut down to the bar room, the office (moved behind the bar) and the cellar; no signs on the walls; the rest of the site is your land as grass; RoomBuilder floods the half-metre grid from outside the site and any land closed in by walls (doorways and windows count) becomes a room with an automatic floor, ceiling/roof and lights, counting as indoors + customer area; walls can go anywhere on your land; new placeable window (cut into a wall like a doorway); the bar room's east wall is placeable wall pieces; land plots and the Land tab are gone (the builders' board just has upgrades); no PC screen on the desk; older saves keep what's in the bar room and get refunded for pieces that were elsewhere (layoutVersion 4). ✔ **B5**: Floors/Walls tab: indoor floor finishes (carpet, boards, tiles) and outdoor surfaces (patio, decking, gravel) laid on open land make an outdoor customer area (beer garden); wall finishes (six papers/paints, per 1 m piece, kept through doorways/windows); the office boards (staff, orders, theme nights, catalogue, upgrades, prices) and the dartboard are wall-mounted pieces that snap flush to any wall inside (you always keep one of each board); built rooms' lights follow the main light switch. ✔ **B5b**: a new pub has no noticeboards: put up the staff, order and price boards before the first night (the pub won't open without them; the first of each board is free); wall-mounted pieces are picked up by clicking near them. Next (**B6**): placeable lamps, more land / upstairs, outdoor bars and heaters. |
| ✅ M21 | Pub HUD & capacity | Status panel (top right, I to hide): pints left on each line with low/empty colours, spare kegs, punters in vs capacity, average mood, reputation, clean/dirty glasses, staff on, spills and dirty loos, and what a pub this size needs (seats, toilets, bar staff) with warnings. Alert feed (left): trouble kicking off, spillages, dirty toilets, keg low / run dry, out of clean glasses, pub full, mood turning sour. Capacity from customer floor area (1.6 m² each, min 6): nobody else comes in once full; about half want a seat (1 toilet per 20, 1 bar staff per 15). Not every customer needs a seat: lads, sports fans, students and office workers often stand in groups on the floor (near their mates, clear of the bar), and anyone who can't get a seat stands. Next: per-room capacity, fire-safety limit by exits |
| ✅ M20 | Cinematic darts | Darts is a minigame (shares MinigameCamera and the minigame HUD with pool): 301, double out, three darts a visit, bust rules; start a game (E), a mate joins, a customer takes you on (often £5 on it) or practise; customers play each other and gather to watch, cheering tons and 180s. Cameras: zoomed oche view with a swaying aim marker (hold RMB to steady your breath briefly, LMB throws), each dart flies in and the camera pushes in where it landed (slow arc for a 180 or the checkout), side-on or over-the-shoulder while others throw, slow arc for the result. NPCs aim like pub players (treble 20, then set up and hit the double; worse when drunk). Best visit of the night on the chalkboard. Animation hooks Darts_Aim / Darts_Throw. Next: 501 and best-of-3 legs, darts league night |
| **M15** | **Food & kitchen** | ✔ Phase 1: kitchen kit in build mode's Fit-out tab (kitchen fridge £300, deep fryer £350, grill £300, oven £400, kitchen pass £150, menu board £30): menu of chips, fish & chips (fryer), burger (grill) and pie & mash (oven); order boxes from the menu board or laptop (cash and carry drops them out front like kegs; carry them to the fridge); seated customers may order food with their drink (more at lunch and teatime, by type, if the price is fair); E at the fridge takes out the next order's portion, E on the right station cooks it (runs on the server clock; ready → take it out plated; leave it and it burns), carry the plate to them (E); they pay, eat at the table, then finish their pint; the pass's ticket rail lists orders with waiting times and bins burnt/unwanted food; patience bar while they wait, give up after ~2.5 min; food money in the day report and accounts; HUD kitchen section and alerts (ready, about to burn, burnt, out of a dish). Chef staff role (cooks several orders at once, leaves plates on the pass when a waiter's on, otherwise runs them out); waiters run plates. Food prices on the menu board / laptop. Next: hygiene inspections and a kitchen mess, dirty plates to wash, Sunday roasts, specials, food-led pubs |
| M16 | Seasons, weather & beer garden | Seasons and weather through the year: beer garden busy in summer and empty in winter, Christmas parties, bank holidays, summer BBQs, smokers' corner, heaters |
| M17 | Pub identity & upgrades | Specialise the pub (sports bar, gastropub, music venue, real-ale house, student bar): each draws a different crowd, unlocks its own upgrades, decor and events |
| **M18** | **Art & character pass** | ✔ Phase 1 (from the Blender art, see claude/Art_Characters.md): rigged male/female NPCs for customers and staff (Humanoid, one shared NPC.controller: stand/hold/carry/walk, sit on chairs and stools with or without a pint, pouring); random hair, facial hair, tops, bottoms, shoes and skin per customer (same on every machine), bar staff and bouncer uniforms, women's names get the female model; faces blink, smile/frown with mood, droop when drunk and talk; held pints sit in the hand; customers sit exactly on their seat; bar staff step up to the tap to pour (handle pulls towards them); modelled chair, stool, bar counter, back bar, taps and nonic pint glass. Next: remaining props, clips for trays, talking, mopping, washing up, darts, drunk walk. Was: final character models (made by the developer once the features are settled), animations: sitting on chairs and stools, drinking, gesturing while talking, walking over to friends |

## Vision: the living pub (from the developer)
The aim is total immersion: every feature a real pub has, so the pub feels alive and every punter is a person.
- **People, not punters.** Each customer has a name, age, job, home town and favourite drink, shown on
  their ID (driving licence) when you inspect them. You can have a conversation with anyone.
- **Relationships.** Customers form relationships: couples, friend groups, people who meet in your pub and
  become mates. They chat to each other, argue, walk around to talk to people, use the chairs and stools.
- **Opinions.** Customers have views on your pub (prices, service, decor, what's missing) and tell you if you ask.
- **The door.** Bouncers check IDs for age and spot fakes; underage drinkers are a real risk to your licence.
- **Staff are people too.** Personalities, reliability (students no-show), preferred days off, they don't
  want to work every day.
- **Real chores.** Glasses are finite: collect, wash (sink + spray), rack. Toilets get used (and later messy).
- **Grow the business.** An office laptop for the rota, prices and orders, unlocking more staff as you grow.
- **Seasons.** The year turns: the beer garden is packed in summer and dead in winter; seasonal events.
- **Later:** food, beer garden, games (darts, pool), gambling (fruit machines), and choosing what kind of pub
  you become (with upgrades that suit that type).

## Decisions
- **Saves:** 3 named slots (time played, last played, day, money). Going back to the main menu reloads the
  scene so nothing leaks between pubs. The host's slot is the co-op save; clients don't save.
- **Setting: a British pub.** Pints, £ (prices stored in pence), lager/bitter/cider on tap, quiz nights, "last orders".

## Tuning backlog
- Overdraft: kegs can be ordered down to -£500; 10% interest on a negative balance each night (tune limit/rate).
- Progression is too fast (expansions/reputation): stretch prices, reputation gain and arrival rates for a
  longer campaign once the core loop is complete.

## Open questions
- Do customers physically drink (glass returns as empties to collect)? Probably yes, since it creates a job.
- Is there failure (bankruptcy) or only slower progress?
