# HKMP.Spectator

*Free Cam mode logic is inherited from [Architect](https://github.com/cometcake575/Architect-HK)*
## Chat Commands & Controls
* `Pause` -> `Binoculars Button` — **toggles spectator mode**. *Button appears in the bottom left corner of the pause menu.*
* `WASD` — **moves the camera** in Free Cam mode. 
* `Mouse Wheel` — **zooms** the camera.
* `Central Panel Button` — **switches camera mode** (Free Cam <-> Follow Player).
* `Side Arrow Buttons` — **cycles between players** in Follow mode.
* `Exits Button` — **highlights exits and teleports** the spectator to the selected room on click.
---

### Free Cam & Follow Player Modes:
* In Free Cam mode, the spectator moves independently. Enabling this mode activates the cursor and bottom control panel.
* In Follow mode, the camera attaches to a player and follows their movements.
* When the tracked player changes rooms, areas, Dreams, or Godhome, the spectator automatically teleports along with them.

### HKMP.Rounds integration:
* Exits and transitions are never blocked for the spectator during active PvP rounds.
* The spectator is excluded from match win statistics and does not need to type `/rd` to start a round.
* If a player dies during a round, they are transferred to Follow mode to spectate their killer.
* Switching between other surviving players remains available via the bottom arrow buttons.

---
## Community & Credits
`HKMP.Rounds` is a proud part of the official RU **Hollow Knight PvP-Events Community**.  
Announcements, tournaments, custom PvP modes, and additional information can be found here:
* **[Events HK on Telegram](https://t.me/Events_HK)**

> *A portion of this project's code was optimized and generated using AI. The final codebase is fully maintained, integrated, and thoroughly tested by the project author.*
