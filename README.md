# BarOwner

First-person, physics-based co-op bar management game (Unity 6.3, URP, Netcode for GameObjects).
Design doc: [`docs/GDD.md`](docs/GDD.md).

## Getting started
1. Clone/pull, open the folder in Unity Hub with **Unity 6000.3.x**. Netcode for GameObjects installs automatically.
2. Menu **BarOwner → Build Pub Scene** (re-run any time to regenerate it).
3. Open `Assets/_Project/Scenes/Pub_Corner.unity`, press **Play** and use the main menu (Play → pick one of 3 save slots, or Join).

## Controls (dev)
| | |
|---|---|
| WASD / Mouse | Move / look |
| Shift / Space | Sprint / hop |
| Left mouse | Pick up / drop |
| Right mouse | Throw held item |
| Scroll | Push/pull held item |
| Q / R | Turn held item |
| E | Use (e.g. light switch by the door) |
| F | Talk to / inspect a customer (their ID, opinions, ask them to leave) |
| B | Build mode (pub closed): place, move, rotate, sell furniture and decor |
| Esc | Pause menu (invite code, settings, leave) |

## Playing with friends
Online (default): **Play** a save slot to create a session; press **Esc** to see the **invite code**,
friends type it into **Join**. Uses Unity Relay, so no port forwarding is needed (the project must stay
linked to Unity Cloud). For same-network play without online services, tick **LAN / direct IP** and join
by the host's IP address.

## Testing co-op on one PC
**File → Build And Run**, start a game in the build, then press Play in the Editor and join with the code
(or install the Multiplayer Play Mode package to run 2–4 players inside the Editor).
