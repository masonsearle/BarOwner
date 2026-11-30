# Pint Pullers: Road to Steam (Launch Plan)

> Written 24 Nov 2026. A living document, like the GDD: update it when a date, target or decision changes.
> The GDD says **what** the game is. This says **what order we do things in** so it ships and sells.

## The goal
Ship the game on Steam in **Early Access around autumn 2027** and make it a **solid niche hit** (10–15k copies
lifetime, about £50–90k net). That's enough to found the studio, qualify for grants and fund game two.
Anything above that is a bonus. Don't plan around going viral.

## Rules we work by from now on
1. **Feature freeze (soft) from Dec 2026.** No new big systems until EA launch. New ideas go in the
   *Post-launch backlog* at the bottom, not into the current milestone. The only exceptions are things
   that fix the first hour, co-op, pacing or the store page.
2. **It's a British pub, not a bar.** Every choice (name, art, trailer, store text, features we polish) leans into what
   only a British pub has: quiz night, last orders, chucking out, fake IDs, the match on the telly, karaoke.
3. **The first hour is the game.** Reviews and refunds (2 hours) are decided early. Polish the first evening
   of play before anything deeper.
4. **Co-op is the sales engine.** Friends buy copies to play together, so joining a mate must be one click and
   desyncs are launch-blocking bugs.
5. **Build for clips.** Physics mishaps, karaoke fails, fake-ID busts and bar fights should be big, readable and funny.
   Keep recording a clip library from today.
6. **Every milestone ends in something we can show:** a GIF, a clip, a build for playtesters.

## Where we are (status check, 25 Nov 2026)
Compared against the game as built (GDD M1–M25). The design changes this produced are in the GDD under
*Launch alignment* (L1–L12).

**Ahead of the plan**
- The tutorial and first week (M25) already exist: a guided opening night, day-by-day unlocks, goals and tips. This is
  the plan's "first hour" work, done early. It still needs watching with 5 new players.
- Online co-op already works without port forwarding (Unity Relay with join codes). A host leaving sends clients
  back to the menu with a message, and the host's pub saves when they leave or quit. Saving works at any time.
- Saves are versioned with migrations (version 3), so older pubs load into new builds.
- The art is mostly our own now (art passes 2–4 from the Blender chat): characters, props, the pub front, UI.
  Kenney models are only a fallback.
- Character creation ("Your landlord") makes co-op players recognisable to each other, which helps clips and streams.

**Gaps against Phase 1 (launch-critical), most urgent first**
1. **Pacing past the first week:** nothing new after day 7, so a campaign runs out long before 20 hours. → GDD L5
   (Pub goals) and L6 (no game over).
2. **Demo fit:** the plan's demo is days 1–3 with kegs, IDs and a quiz night, but the unlocks put quiz night on day 5
   and ID checks on day 4. Kegs start full, so you might not change one in the first three nights. → GDD L3, L4, L2.
3. **Steam invites:** join codes only, with no overlay invites or rich presence. → GDD L7.
4. **Settings:** missing rebinding, per-group volume, graphics presets, head-bob toggle, UI scale and gamepad support
   (Steam Deck). → GDD L8.
5. **Bug and crash reporting:** none yet. → GDD L9.
6. **Performance:** there's an FPS counter but no minimum spec and no full-pub profiling yet.
7. **Localisation:** text is hard-coded everywhere (hundreds of files, including generated conversation lines).
   Proposed: English-only Early Access, with new UI text going into tables from now on. → GDD L10.
8. **Co-op stability:** no 4-player, 2-hour soak test has been done yet. Late join needs checking.

**Gaps against Phases 2–3**
- The name on screen still says BarOwner (logo, product name). → GDD L1, plus a logo request to the art chat.
- No music yet (jukebox and menu theme).
- Clip moments aren't punchy enough yet (keg down the stairs, chucking out, ID bust). → GDD L11.
- No licence and provenance file. Art made with AI help has to be disclosed on Steam. → GDD L12.
- No capsule art (needs a human illustrator; see Phase 2), trailer, Steam page, Discord or socials yet.

**Rule check**
- Rule 1 (freeze): the last two features (character creation, tutorial) both count as first-hour/co-op exceptions.
  From December, everything outside L1–L12 and Phase 1 goes to the backlog.
- Rule 6: start a clip folder now. Every milestone from here ends with a 10–20 s clip.

### Suggested order for the next few weeks
1. **L3 + L4** (demo-friendly first week, keg change on night 2): small, and it shapes the first hour.
2. **L1** (name on screen) + logo request to the art chat (with pass 5).
3. **L5 + L6** (Pub goals, no game over): the pacing spine for 20+ hours.
4. **L9** (bug report) before any outside playtest, then a 4-player soak test.
5. **L7** (Steam invites) once the Steamworks app exists (needs the $100 fee).
6. **L8** (settings, gamepad), **L11** (clip moments), **L12** (licences) through Jan–Feb.
7. **L2** (demo build switch) in March, ready for Playtest waves.

## Timeline at a glance
| Phase | When | Done when |
|---|---|---|
| 0. Decisions | Dec 2026 | Name, price band, scope freeze and competitor teardown are settled |
| 1. Launch-critical core | Dec 2026 – Feb 2027 | Steam co-op invites work, pacing retuned, stable 4-player sessions |
| 2. Identity & look | Jan – Mar 2027 | Recognisable art style, logo, capsule art, trailer shot list |
| 3. Steam page live | **Target early Mar 2027** | "Coming Soon" page with trailer; Discord and socials running |
| 4. Playtests & demo | Mar – May 2027 | Next Fest registration by **25 Apr**, demo submitted by **31 May** |
| 5. Steam Next Fest | **14–21 Jun 2027** | Demo live, streaming daily, wishlists collected |
| 6. Pre-launch | Jul – Sep 2027 | Feedback fixed, EA roadmap published, launch date set, creator keys out |
| 7. Early Access launch & live ops | ~Oct 2027 onwards | Launched, updates every 4–8 weeks, working towards 1.0 |

---

## Phase 0: Decisions (Dec 2026)
- [x] **Name: Pint Pullers** (25 Nov 2026). No game of that name turned up in a search. A craft beer called
      *Pint Puller* exists, so still check the UK trademark register (classes 9 and 41), Steam, the domain and socials.
- [ ] **Price band:** £12.99–£16.99 / $14.99–$19.99. (Barfender is $12.99; Schedule I launched at $16.99.) Final price is set in Phase 6.
- [ ] **Early Access vs full release:** EA (recommended). Write down what "1.0" means (see Post-launch backlog).
- [ ] **Competitor teardown:** play Barfender: CO-OP Bar Simulator, Night Club Simulator and one shop sim. Note what reviews
      praise and complain about, and write down 3 things we do that they don't.
- [ ] **Open GDD questions settled:** bankruptcy or just slower progress? (Needed for pacing.) Proposed: no game over, a
      brewery loan instead (GDD L6).
- [ ] **Scope freeze list** agreed (see *What's in*, below).

## Phase 1: Launch-critical core (Dec 2026 – Feb 2027)
Replaces the "Next:" lists across M7–M25 for now; those move to the backlog.
- [ ] **Steam networking:** Steamworks lobbies/transport (or Unity Relay plus Steam invites): invite friends from the Steam
      overlay, join a friend's game, rich presence. Keep join codes as a backup. (GDD L7: a Steam lobby carrying the Relay code.)
- [ ] **Co-op stability pass:** 4-player sessions of 2+ hours with no desyncs, late join, host migration or a clean
      "host left" handling, and saves that survive a disconnect. (Clean host-left handling and save-on-leave are done.)
- [ ] **Pacing retune** (tuning backlog): stretch reputation, unlocks and prices so a campaign gives **20+ hours**
      before it runs out of new things, with a clear mid-game goal (second bar, licences, pub identity-lite). (GDD L5, L6.)
- [x] **First-hour polish** (code pass done 30 Nov 2026: starter bar, opening-night keg change, readable HUD, thumbnails; still to do: watch 5 new players): tutorial day 1 must be fun with no confusion. Watch 5 new players and fix every stumble.
      (The tutorial is built; it needs the watching.)
- [ ] **Settings players expect:** key rebinding, volume per group (the M8 mixer item), graphics presets, FOV, motion/head-bob
      toggle, UI scale. (FOV, sensitivity, master volume, fullscreen are done; GDD L8.)
- [ ] **Performance:** set a minimum spec, hold 60 fps on mid-range hardware with a full pub, and aim for Steam Deck playable.
- [ ] **Localisation-ready strings:** all text through tables (Unity Localization), with no hard-coded strings. Translation itself
      comes later. (Proposed: descope to English-only EA; new UI text into tables from now on. GDD L10.)
- [ ] **Crash and bug reporting:** an in-game "report bug" button that sends logs, plus a crash reporter. (GDD L9.)
- [x] **Save robustness:** versioned saves that survive updates (EA players keep their pubs). (Version 3 with migrations;
      keep adding a migration with every save change.)

## Phase 2: Identity & look (Jan – Mar 2027)
- [ ] **Art direction lock:** our own palette, silhouettes and lighting (warm tungsten against a blue street), not stock Kenney.
      Swap the most visible stock props first (bar, taps, furniture in the first room). (Mostly done in art passes 2–4.)
- [ ] **Logo and capsule art.** The capsule is the most important marketing image; budget for a pro illustrator if needed.
- [ ] **Music:** a jukebox soundtrack plus a menu theme (licensed or commissioned; keep the licences on file).
- [ ] **"Moments" pass:** make the clip-worthy beats pop (sound, camera nudge, crowd reaction): keg down the stairs,
      karaoke fail/win, fake-ID bust, chucking someone out, a 180, the match winner. (GDD L11.)
- [ ] **Trailer shot list:** about 60 s, gameplay in the first 5 s, end on the co-op chaos and the name.

## Phase 3: Steam page live (target early Mar 2027)
- [ ] Steamworks account, tax and bank forms, **$100 Steam Direct fee** (paid back once the game earns $1,000).
- [ ] Store page: capsules (all sizes), 5+ screenshots that show people and chaos, the trailer, a short description
      that says "British pub" and "co-op" in the first line, correct tags (Simulation, Management, Co-op, Online Co-Op,
      First-Person, Physics, Funny, Building).
- [ ] **AI disclosure:** fill in Steam's content survey honestly for any AI-generated content that ships (check the current
      rules). (GDD L12 keeps the provenance list.)
- [ ] Discord server (playtest sign-ups), TikTok/YouTube Shorts, X/Bluesky, a simple website with a press kit and mailing list.
- [ ] **Posting rhythm:** 2–3 short clips a week, a monthly devlog, Reddit posts in sim/management communities
      (follow each sub's self-promo rules).
- [ ] Join relevant Steam themed fests once the page is live and the game qualifies.

## Phase 4: Playtests & demo (Mar – May 2027)
- [ ] **Steam Playtest** waves (Discord first, then open). Track session length, where people quit, and co-op join success rate.
- [ ] **Demo scope:** the first 2–3 in-game days (opening night, then kegs, staff and a quiz night), co-op enabled, with a
      wishlist prompt at the end. (GDD L2, L3, L4 line the first week up with this.)
- [ ] **Register for June Next Fest by 25 Apr 2027.** Submit everything by **31 May**. (You only get one Next Fest per game,
      so it has to be the good build.)
- [ ] **Creator outreach list:** 100+ YouTubers and streamers who play management sims, Schedule I and shop sims. Email them
      demo keys before Next Fest.

## Phase 5: Steam Next Fest (14–21 Jun 2027)
- [ ] Demo live at the start, a dev livestream on the store page daily, a pinned Discord link and fast replies on the forums.
- [ ] Hotfix whatever breaks within 24 h.
- [ ] Log wishlists per day and which clips and creators drove them.

## Phase 6: Pre-launch (Jul – Sep 2027)
- [ ] Fix the top 10 complaints from Next Fest and playtests.
- [ ] **EA roadmap** on the store page (seasons, pub identities, more theme nights). It shows buyers where the game is going.
- [ ] Pick a launch date: avoid big releases and Next Fest weeks; a Thursday mid-month is typical. Keep the page live as
      "Coming Soon" for well over Steam's minimum before launch.
- [ ] Set the final price and a launch discount (10–15%).
- [ ] Launch trailer, press release and creator keys about 1–2 weeks before launch.

## Phase 7: Early Access launch & live ops (~Oct 2027 onwards)
- [ ] Launch-week presence: Discord, forums, hotfixes, thanking creators.
- [ ] **Updates every 4–8 weeks** from the backlog, each with a trailer clip and a Steam event post.
- [ ] Join the seasonal sales (autumn, winter, spring, summer).
- [ ] Translations once sales justify them (start with German, French, Simplified Chinese, Portuguese-BR, Russian, Spanish).
- [ ] 1.0 when the EA roadmap is done.

---

## What's in (scope freeze)
**Demo:** days 1–3 of the first week, co-op, serving, kegs, glasses, customers and IDs, the first staff, and a quiz night.

**EA launch:** everything already marked ✔ in the GDD (M1–M25 phases done), polished, plus Phase 1 and GDD L1–L12.

**Post-launch backlog (EA updates, then 1.0):**
- M16 seasons, weather, beer garden events, Christmas parties
- M17 pub identities (sports bar, gastropub, music venue, real-ale house, student bar)
- B6 lamps, upstairs/more land, outdoor bars and heaters
- Regulars' storylines over weeks; remembering conversations
- Staff training and references; staff knocking on the office door
- Darts 501 and leagues; pool league nights; a quiz machine
- Kitchen hygiene inspections, dirty plates, Sunday roasts and specials
- Mop and bucket, slipping on spills, broken glass to sweep
- Hold two glasses (player look is done: "Your landlord")
- Booking bands, quiz packs, a sports league table
- Full localisation (if GDD L10 is agreed)
- Everything else from the GDD's "Next:" lists

## Targets & decision gates
| Checkpoint | Target | If we miss it |
|---|---|---|
| Page live + 3 months (~Jun 2027) | 2,000+ wishlists | Rework the capsule, trailer and hook before Next Fest |
| Before Next Fest | ~7,000 wishlists (a common indie benchmark) | Still do Next Fest, but plan a later launch |
| Next Fest demo | Median playtime 30+ min; 15%+ of players wishlist | Fix the first hour before launch |
| Before launch | 15–30k wishlists | Delay launch and keep marketing; don't launch into silence |
| Launch reviews | 85%+ positive | Fix the top complaints first; hold new features |

## Sales expectations
Baseline: 40% of 2025 Steam releases never earned back the $100 fee, and only 8% made over $100K. The median first-week
sales for games over $10 is about 0.10× launch wishlists. Assume about £5–6 per copy reaches us at £14.99 after VAT,
Steam's 30%, refunds, regional pricing and discounts. Lifetime is often 3–5× week one if reviews hold.

| Scenario | Wishlists at launch | Week 1 | Lifetime | We keep (approx.) |
|---|---|---|---|---|
| Didn't break through | ~5k | ~500 | 2–3k | £10–15k |
| **Solid niche hit (target)** | ~30k | ~3k | 10–15k | £50–90k |
| Breakout | 75k+ | 7k+ | 50–100k | £250–550k |
| Viral (Schedule I) | — | — | millions | don't plan for it |

## Business & money (UK)
- Stay a **sole trader** while it's a hobby; keep the day job until there's revenue.
- Form a **limited company** before applying for grants or tax relief. Talk to an accountant first.
- **UK Games Fund Entry Track:** grants up to £20,000 for newly formed companies (check ukgamesfund.com for the next round).
- **VGEC** (Video Games Expenditure Credit): about 25.5% of eligible UK costs back for a limited company.
- **UK Global Screen Fund** video game release funding: up to £50,000 towards international launch marketing.
- Likely spend before launch: Steam fee ($100), capsule art and logo (£500–2,000), music, trailer editing,
  and a little paid promotion. Keep receipts for everything.
- Keep a licence file for every asset (Kenney CC0, sounds, fonts, music, voices). (GDD L12.)

## Risks
| Risk | What we do |
|---|---|
| Scope creep: never shipping | Feature freeze; the backlog is where ideas go |
| Co-op bugs tank reviews | Stability pass and 4-player playtests every milestone |
| Competitors in the bar-sim niche | Lean into the British pub and the depth of people systems; the store page says so |
| Looks like asset-pack art | Phase 2 art lock and custom capsule art |
| Not enough content for EA buyers | Pacing retune to 20+ h and a public roadmap (GDD L5) |
| Name clash | Trademark and Steam search for "Pint Pullers" before the page goes up |
| Burnout | Small weekly goals, a demo date to aim at, and real breaks |

## Sources
- Steam Next Fest June 2027 dates: Steamworks docs (partner.steamgames.com/doc/marketing/upcoming_events/nextfest/june_2027)
- Steam Direct fee: Steamworks docs (partner.steamgames.com/doc/gettingstarted/appfee)
- Wishlist conversion: GameDiscoverCo, The State of Steam Wishlist Conversions 2024–25
- 2025 release revenue spread: Outlook Respawn, Oct 2025
- UK Games Fund tracks: gov.uk, "£30 million funding boost…" (Apr 2026)
- VGEC and UK funding overview: GamesIndustry.biz via gamedev.net, 2026
- UK Global Screen Fund release funding: BFI, May 2026
- Barfender figures: SteamSpy app 4159680 (estimates; SteamSpy notes data recovery in progress)
