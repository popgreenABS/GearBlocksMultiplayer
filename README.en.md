<p align="center">
  <img src="docs/images/banner.svg" alt="GearBlocks Multiplayer" width="100%">
</p>

<p align="center"><a href="README.md">Français</a> · <b>English</b></p>

[GearBlocks](https://store.steampowered.com/app/1305080/GearBlocks/) is a single-player game. This mod lets you build and drive
**with your friends**: everybody sees the other characters, their vehicles and their constructions, live.

<p align="center">
  <img src="docs/images/buggy.jpg" alt="A friend driving a buggy, as seen by the host" width="100%">
</p>
<p align="center">
  <img src="docs/images/kart.jpg" alt="Another player's character in a go-kart" width="49%">
  <img src="docs/images/menu.jpg" alt="The multiplayer menu and chat" width="49%">
</p>

> [!NOTE]
> Beta. It has been tested with two players, on one PC and online through Steam. More than two is planned for, but has not been tried yet.
> The in-game menu is in French for now.

## Features

- **Build together**: spawning, duplicating, attaching, painting, resizing, freezing and destroying is seen by everybody.
- **Drive any vehicle**, yours or somebody else's, with controls which react at once, even for a guest.
- **Share the same physics**: the host simulates everything, so vehicles really crash, push and tow each other.
- **See the other players**, on foot or at the wheel, with their name above them.
- **Join through Steam**, with no port to open, or by IP address.
- **Join at any time**: the host's scene is sent as it is. You can leave and come back.
- **Self-repair**: scenes are compared all the time, and any difference is fixed.
- **Chat**.

## Install

Every player needs **the same version of the game and of the mod**.

1. Open the game folder: in Steam, right-click GearBlocks → *Manage* → *Browse local files*.
2. From the [BepInEx page](https://builds.bepinex.dev/projects/bepinex_be), download build **794** or later,
   **"Unity (IL2CPP) for Windows (x64) games"**, and extract it next to `GearBlocks.exe`. The x86 version does not work.
3. Download the mod from the [releases](https://github.com/popgreenABS/GearBlocksMultiplayer/releases) and extract it in the same place.
4. Start the game. The first start takes about 30 seconds more.

## Play

**F8** opens and closes the multiplayer menu.

| I want to… | How |
| --- | --- |
| **Host** | Load or create a game, then F8 → *Ouvrir ma partie aux amis* (open my game to friends) |
| **Join a Steam friend** | F8 → *Rejoindre* (join) next to their name |
| **Join by IP** | The host ticks *Accepter aussi les connexions par IP*; then F8 → type their address. Over the Internet, the host must forward TCP port 27886 |

The scene belongs to the host, who saves it. When the host changes level, everybody follows.

## Known limits

- What a guest sees of their own vehicle is a prediction, gently corrected by the host. It may shift slightly after a crash. The best host is the
  player with the best connection and PC.
- A vehicle with more than 150 moving groups is not predicted: a guest drives it with the delay of their connection.
- The character of another player is not solid: you walk through it.
- Undo history is cleared when another player changes the scene. The game is designed that way.
- Displays and logic modules of a machine may show other values for a guest than for the host.
- Lua scripts and scenarios are not synchronised.
- A game update can break the mod until its next version.

## Help

Stuck, in a vehicle or anywhere else? F8 → *Reset le joueur* gets you out of everything and back to the start.

Open an [issue](https://github.com/popgreenABS/GearBlocksMultiplayer/issues/new/choose) with `BepInEx/LogOutput.log` **from every player**.
It contains player names, so read it before sending it.

## Licence

[MIT](LICENSE). Fan project, not affiliated with SmashHammer Games. This repository contains no file from the game.
