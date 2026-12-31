# HKMP.Spectator

[![HKMP addon](docs/badges/addon.svg)](https://github.com/Extremelyd1/HKMP)
[![GitHub release](https://img.shields.io/github/v/release/aristocrat27/HKMP.Spectator)](https://github.com/aristocrat27/HKMP.Spectator/releases)
[![GitHub downloads](https://img.shields.io/github/downloads/aristocrat27/HKMP.Spectator/total)](https://github.com/aristocrat27/HKMP.Spectator/releases)

Free camera, player following and map pins for spectators in Hollow Knight Multiplayer.

<p align="center">
  <a href="docs/screenshots/free-camera.png"><img src="docs/screenshots/free-camera.png" width="49%" alt="Free camera with room exits, the spectator toolbar and the active viewer list"></a>
  <a href="docs/screenshots/map-pins.png"><img src="docs/screenshots/map-pins.png" width="49%" alt="Two camera pins near Dirtmouth with the selected pin’s coordinates and controls"></a>
</p>

## Features

| Feature | Functions |
| --- | --- |
| **Free camera** | Independent movement and zoom. Adjustable speed, acceleration and smoothing. Clickable room exits. |
| **Follow** | Switch between players and follow the selected player across rooms. Adjust zoom independently. |
| **Combat** | Visual synchronization of enemies, bosses, summons and attacks in Follow mode, including projectiles, beams, trails and particles. |
| **Map pins** | Saved camera positions on the quick map and world map. Jump between rooms without changing the spectator’s return point. Up to 32 pins per room and 256 in total. |
| **Viewers** | All active spectators in Free Camera or viewers of the selected player in Follow. Six entries per page. |
| **Cinema mode** | Hide the spectator interface while keeping the camera active. |
| **HKMP.Rounds** | Spectating after death and automatic bench return at the end of a round. |

### Server settings

The host and HKMP admins control both settings for all spectators.

- **Target Info** — health and Soul of the followed player. The HUD uses the game’s mask icons, including Lifeblood and Joni’s Blessing. Disabling this setting stops the server from sending these values.
- **Lock Spectator Exit** — warning before entry and a block on manual exit through **EXIT**, **BENCH** and the API. Automatic round returns remain available.

## Controls

| Action | Default | Where |
| --- | :---: | --- |
| Enter spectator mode | **SPECTATE** | Pause menu |
| Move the camera | <kbd>W</kbd> <kbd>A</kbd> <kbd>S</kbd> <kbd>D</kbd> or movement keys | Free Camera |
| Move faster | Hold <kbd>Left Shift</kbd> | Free Camera |
| Zoom in or out | Mouse wheel | Both modes |
| Switch camera mode | **FOLLOW** / **FREE CAM** | Toolbar |
| Previous or next player | **←** / **→** | Toolbar |
| Show or hide room exits | **PATHS** / **HIDE PATHS** | Toolbar |
| Save a camera position | <kbd>B</kbd> or **+ PIN** | Free Camera |
| Jump to a pin | Left-click | Map |
| Cycle through overlapping pins | Right-click | Map |
| Remove the highlighted pin | <kbd>Delete</kbd> | Map |
| Show or hide the viewer list | **VIEWERS** | Toolbar |
| Toggle Cinema Mode | <kbd>H</kbd> | Both modes |
| Leave spectator mode | **EXIT** | Toolbar |

**Options → Mods → HKMP.Spectator** includes camera speed, acceleration, smoothing and key bindings for Fast Camera, Save Camera Point and Cinema Mode.

**Soul Display** changes your Follow HUD when **Target Info** is enabled. **MP** shows current and maximum Soul, including reserves. **Casts** shows remaining and maximum casts at 33 Soul per spell, or 24 if the followed player has Spell Twister equipped.

## Credits

- [Architect](https://github.com/cometcake575/Architect-HK) by cometcake575 — original [free camera logic](https://github.com/cometcake575/Architect-HK/blob/a25b2e30b9f2c87b05e03555419b4e74bd0d5d57/Behaviour/Custom/Binoculars.cs) and [binoculars icon](https://github.com/cometcake575/Architect-HK/blob/a25b2e30b9f2c87b05e03555419b4e74bd0d5d57/Resources/binoculars.png)
