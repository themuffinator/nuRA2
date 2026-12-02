<a id="top"></a>

<div align="center">

# nuRA2

**A modern way to play Command & Conquer: Red Alert 2 and Yuri's Revenge.**<br>
Based on [OpenRA](https://github.com/OpenRA/OpenRA) and the [OpenRA RA2 mod](https://github.com/OpenRA/ra2) — preserving the authentic classic isometric experience with modern quality-of-life improvements throughout.

[![Status](https://img.shields.io/badge/status-pre--release%20%280.1.0--dev%29-d97a1f.svg)](docs/user/release-status.md)
[![Based on OpenRA](https://img.shields.io/badge/based%20on-OpenRA-2b6cb0.svg)](https://github.com/OpenRA/OpenRA)
[![Platforms](https://img.shields.io/badge/platforms-Windows%20%7C%20Linux%20%7C%20macOS-lightgrey.svg)](#platforms-and-requirements)
[![Licence](https://img.shields.io/badge/licence-GPL%20v3.0-blue.svg)](LICENSING.md)

<a href="https://discord.gg/T32mFejwR4"><img src="https://img.shields.io/badge/Join%20the-Discord-5865F2?style=for-the-badge&logo=discord&logoColor=white" alt="Join the DarkMatter Discord"></a>

[Current state](#current-state) · [Quick start](#quick-start) · [Vision & features](#vision-and-features) · [Platforms](#platforms-and-requirements) · [Guides](#player-guides) · [Roadmap](docs/dev/roadmap.md) · [Build from source](BUILDING.md)

</div>

## What is nuRA2?

nuRA2 is an open-source modernization of *Command & Conquer: Red Alert 2* (2000) and its expansion *Yuri's Revenge* (2001), **based on the [OpenRA](https://github.com/OpenRA/OpenRA) engine (`.NET 10`) and the [OpenRA Red Alert 2 mod](https://github.com/OpenRA/ra2)**. Combining the OpenRA engine and RA2/YR game code in a single unified codebase, nuRA2's goal is to deliver every unit, faction, mechanic, campaign, FMV, and multiplayer mode of both games — faithfully preserving the authentic 2D/isometric and voxel experience with modern RTS quality-of-life improvements enabled throughout.

> [!NOTE]
> nuRA2 is currently in **active pre-release development (`0.1.0-dev`)** with no pre-built release packages yet. Classic *Red Alert 2* skirmish, *Yuri's Revenge* skirmish, Easy/Medium/Brutal AI, and native Bink (`.bik`) FMV playback are playable from source today, while single-player campaigns, full cross-platform qualification, and release packaging are still in progress. See [Current state](#current-state) and the [development roadmap](docs/dev/roadmap.md).

> [!IMPORTANT]
> nuRA2 does **not** include any copyrighted *Red Alert 2* or *Yuri's Revenge* game files. You need your own legally owned copy from Steam, the EA App, *Command & Conquer: The Ultimate Collection*, *The First Decade*, or original discs. See [Retail Assets](docs/user/retail-assets.md).

## Current state

No public release has been cut yet (`0.1.0-dev`, build from source; Windows x64 is the primary verified runtime target today).

**Playable today:**
- **Classic *Red Alert 2* skirmish:** All 9 country sub-factions, units, structures, superweapons, tech buildings, urban garrisoning, bridges, crates, Temperate/Snow/Urban theaters, 7 classic skirmish modes, 12 lobby options, and Easy/Medium/Brutal AI.
- ***Yuri's Revenge* expansion:** Seamless in-game `[ Red Alert 2 | Yuri's Revenge ]` mode switching, the complete Yuri faction (with authentic gold/crimson sidebar chrome, units, mechanics, and AI), Allied/Soviet/Tech YR additions, Desert/Lunar/New Urban theaters, `.yrm` map import, and playable YR skirmish maps.
- **Native Bink (`.bik`) FMV playback:** Built-in cross-platform Bink 1 video and audio decoder, aspect-ratio scaling, optional `.srt` subtitles, and the categorized **Play Movies** browser for retail RA2 and YR cinematics.
- **Retail-familiar UI & live display controls:** Classic RA2 menu tree, localized English Fluent UI, and instant Display Mode / Resolution / GPU / UI Scale switching without restarting.

**Still in progress:**
- **Campaigns & missions:** All 24 *Red Alert 2* and 14 *Yuri's Revenge* single-player missions plus 2-player co-op missions (not started yet).
- **Audio, UI & engine upgrades:** Yuri's Revenge audio/EVA/music polish, further RA2/YR HUD & modern RTS QoL polish, accessibility controls, high-refresh presentation interpolation, modern GPU rendering pipeline, and save-game compatibility hardening.
- **Multiplayer, tools & packaging:** Cross-platform Linux/macOS runtime and retail discovery qualification, lockstep multiplayer & replay/observer qualification, Map Editor / modding SDK parity, and pre-built installers.

For full task status and milestones, see [Release Status](docs/user/release-status.md) and the [development roadmap](docs/dev/roadmap.md).

## Quick start

Pre-built release packages are not published yet. Until the first alpha release ships, build from source:

1. Install the **.NET 10 SDK** (and Python 3.10+ if you want to run repository checks).
2. Clone the repository and build:
   - **Windows (PowerShell):** `powershell -ExecutionPolicy Bypass -File make.ps1 all`
   - **Linux / macOS:** `make all`
3. Point nuRA2 to your retail *Red Alert 2* / *Yuri's Revenge* files — see [Getting Started](docs/user/getting-started.md) and [Retail Assets](docs/user/retail-assets.md).
4. Launch with `launch-game.cmd` (Windows) or `./launch-game.sh` (Linux/macOS).

Full build steps and platform details are in [BUILDING.md](BUILDING.md).

## Vision and features

What nuRA2 is building toward (see the [development roadmap](docs/dev/roadmap.md) for current status of each area):

- 🎖️ **Complete Red Alert 2 & Yuri's Revenge.** Every faction (Allies, Soviets, Yuri, and all country sub-factions), unit, structure, superweapon, tech building, theater, skirmish mode, and campaign mission from both the base game and expansion.
- 🖼️ **Authentic Classic Presentation.** Crisp isometric 2D sprites, voxels, palettes, and lighting faithful to the original games, upgraded with widescreen, high-DPI, and modern GPU rendering.
- ⚡ **Modern RTS Quality of Life.** Widescreen and high-DPI displays, smooth high-refresh camera and animation interpolation, customizable modern or classic mouse controls, build queues, attack-move, stances, rally points, observer tools, and replay playback.
- 🎬 **Full Retail Audio & FMVs.** Native playback of original `.mix` archives, `audio.bag` sound banks, Frank Klepacki's soundtrack, EVA/Sofia/Yuri voices, and `.bik` full-motion video briefings and cinematics.
- 🌐 **Cross-Platform Multiplayer & Replays.** Deterministic lockstep multiplayer across Windows, Linux, and macOS, dedicated servers, full match replays, and spectator overlays.
- 🛠️ **Map Editor & Modding.** Native map editor, Westwood `.map`/`.mpr`/`.yrm` importer, and clean mod and asset override support.

## Platforms and requirements

| Platform | Status | Notes |
| --- | --- | --- |
| **Windows x64** | Active development target | Windows 10/11 with `.NET 10` |
| **Linux x64** | Active development target | Modern 64-bit desktop (Ubuntu 24.04 or comparable) with `.NET 10` |
| **macOS** | Planned desktop target | Apple Silicon (`osx-arm64`) and Intel (`osx-x64`) via `.NET 10` |

| | Minimum | Recommended |
| --- | --- | --- |
| **CPU** | 64-bit dual-core | Modern quad-core |
| **Memory** | 4 GB | 8 GB+ |
| **Graphics** | OpenGL 3.2+ capable GPU | Modern OpenGL 4.3+ capable GPU |
| **Storage** | ~4 GB including RA2 & Yuri's Revenge | 6 GB+ (with replays, maps, and mods) |

## Player guides

- [Getting Started](docs/user/getting-started.md): setup, first launch, and logs
- [Retail Assets](docs/user/retail-assets.md): supported Red Alert 2 and Yuri's Revenge files and how nuRA2 reads them
- [Release Status](docs/user/release-status.md): current development state and release policy

## Compatibility

- nuRA2 uses your **legally owned retail Red Alert 2 and Yuri's Revenge assets** with its OpenRA-based open-source engine and game logic.
- Original Win32 game executables (`game.exe`, `gamemd.exe`) and binary engine extensions (such as Ares/Phobos DLL hooks) are not loaded; gameplay parity and extensions are implemented natively in nuRA2.
- Deterministic lockstep simulation keeps multiplayer matches and replays compatible across Windows, Linux, and macOS.

## Getting help

- **Found a bug or parity difference?** Open an [issue](https://github.com/themuffinator/nuRA2/issues/new/choose) with your version, platform, and logs from `.home/Logs/`.
- **Want to chat?** Find us on the [DarkMatter Discord](https://discord.gg/T32mFejwR4).

## For developers

- [BUILDING.md](BUILDING.md): build and test nuRA2 on Windows, Linux, and macOS
- [TECHNICAL.md](TECHNICAL.md): repository architecture, file paths, retail asset layout, and engine internals
- [Development Roadmap](docs/dev/roadmap.md): single active plan, milestones, and [Road to 1.0](docs/dev/roadmap/version-1.md)
- [Source Layout](docs/dev/source-layout.md) · [Source Provenance](docs/dev/source-provenance.md)
- [CONTRIBUTING.md](.github/CONTRIBUTING.md) · [AGENTS.md](AGENTS.md)

## Credits

nuRA2 is based on the open-source [OpenRA](https://github.com/OpenRA/OpenRA) engine and the [OpenRA Red Alert 2 mod](https://github.com/OpenRA/ra2). **themuffinator** leads nuRA2's development, with stewardship from **DarkMatter Productions**.

<details>
<summary><b>Upstream projects and credits</b></summary>

- **themuffinator**: nuRA2 project lead, development, and maintenance
- **DarkMatter Productions**: project stewardship and [website](https://www.darkmatter-quake.com)
- **[The OpenRA Developers and Contributors](https://github.com/OpenRA/OpenRA)**: the GPL v3.0 open-source RTS engine, C&C file format loaders, platform backend, and tooling; see [OpenRA AUTHORS](LICENSES/OpenRA-AUTHORS.txt)
- **[The OpenRA Red Alert 2 Mod Authors](https://github.com/OpenRA/ra2)**: foundational Red Alert 2 traits, rules, sequences, palettes, and map importer; see [OpenRA RA2 CREDITS](LICENSES/OpenRA-RA2-CREDITS.txt)
- **Westwood Studios** and **Electronic Arts**: *Command & Conquer: Red Alert 2* (2000) and *Yuri's Revenge* (2001)

</details>

## Licence

nuRA2 is licensed under the [GNU General Public License v3.0](LICENSE). See [LICENSING.md](LICENSING.md) and [source provenance](docs/dev/source-provenance.md) for component details.

*Command & Conquer*, *Red Alert 2*, and *Yuri's Revenge* are trademarks and copyrights of Electronic Arts Inc. nuRA2 is an independent open-source project and is not affiliated with, endorsed by, or sponsored by Electronic Arts Inc.

---

<p align="center">
  <a href="https://www.darkmatter-quake.com">Website</a> · <a href="https://github.com/themuffinator/nuRA2/issues">Issues</a> · <a href="https://discord.gg/T32mFejwR4">Discord</a> · <a href="#top">Back to top</a>
</p>
