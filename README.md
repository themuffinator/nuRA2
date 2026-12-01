<a id="top"></a>

<div align="center">

# nuRA2

**A modern way to play Command & Conquer: Red Alert 2 and Yuri's Revenge.**<br>
Built from OpenRA and the RA2 mod — offering the authentic classic experience seamlessly alongside an optional full 3D rendition, with modern quality-of-life improvements throughout.

[![Status](https://img.shields.io/badge/status-pre--release%20bootstrap-d97a1f.svg)](docs/user/release-status.md)
[![Platforms](https://img.shields.io/badge/platforms-Windows%20%7C%20Linux%20%7C%20macOS-lightgrey.svg)](#platforms-and-requirements)
[![Licence](https://img.shields.io/badge/licence-GPL%20v3.0-blue.svg)](LICENSING.md)
[![Proudly vibecoded](assets/docs/img/badge-proudly-vibecoded.svg)](AGENTS.md)

<a href="https://discord.gg/T32mFejwR4"><img src="https://img.shields.io/badge/Join%20the-Discord-5865F2?style=for-the-badge&logo=discord&logoColor=white" alt="Join the DarkMatter Discord"></a>

[Quick start](#quick-start) · [Vision & features](#vision-and-features) · [Platforms](#platforms-and-requirements) · [Guides](#player-guides) · [Roadmap](docs/dev/roadmap.md) · [Build from source](BUILDING.md)

</div>

## What is nuRA2?

nuRA2 is an open-source modernization of *Command & Conquer: Red Alert 2* (2000) and its expansion *Yuri's Revenge* (2001). Starting from the modern `.NET 10` [OpenRA](https://github.com/OpenRA/OpenRA) engine and the [OpenRA Red Alert 2 mod](https://github.com/OpenRA/ra2) in a single unified codebase, nuRA2's goal is to deliver every unit, faction, mechanic, campaign, FMV, and multiplayer mode of both games — playable in **Classic 2D/isometric mode** or an **optional full 3D rendition**, with modern RTS quality-of-life improvements enabled throughout.

> [!NOTE]
> nuRA2 is currently in **early pre-release development (`0.1.0-dev`)**. The engine and RA2 mod build cleanly on `.NET 10`, while full Red Alert 2 parity, Yuri's Revenge expansion support, campaigns, Bink FMV playback, and the optional 3D renderer are actively tracked on the [development roadmap](docs/dev/roadmap.md).

> [!IMPORTANT]
> nuRA2 does **not** include any copyrighted *Red Alert 2* or *Yuri's Revenge* game files. You need your own legally owned copy from Steam, the EA App, *Command & Conquer: The Ultimate Collection*, *The First Decade*, or original discs. See [Retail Assets](docs/user/retail-assets.md).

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
- 🖼️ **Seamless Classic & Optional Full 3D.** Play in authentic isometric 2D/voxel presentation or switch to a full 3D rendition with dynamic lighting, shadows, 3D terrain, and modern camera controls — powered by the exact same deterministic simulation so Classic and 3D players can play together without desyncs.
- ⚡ **Modern RTS Quality of Life.** Widescreen and high-DPI displays, smooth high-refresh camera and animation interpolation, customizable modern or classic mouse controls, build queues, attack-move, stances, rally points, observer tools, and replay playback.
- 🎬 **Full Retail Audio & FMVs.** Native playback of original `.mix` archives, `audio.bag` sound banks, Frank Klepacki's soundtrack, EVA/Sofia/Yuri voices, and `.bik` full-motion video briefings and cinematics.
- 🌐 **Cross-Platform Multiplayer & Replays.** Deterministic lockstep multiplayer across Windows, Linux, and macOS, dedicated servers, full match replays, and spectator overlays.
- 🛠️ **Map Editor & Modding.** Native map editor, Westwood `.map`/`.mpr`/`.yrm` importer, and clean mod/3D asset-pack override support.

## Platforms and requirements

| Platform | Status | Notes |
| --- | --- | --- |
| **Windows x64** | Active development target | Windows 10/11 with `.NET 10` |
| **Linux x64** | Active development target | Modern 64-bit desktop (Ubuntu 24.04 or comparable) with `.NET 10` |
| **macOS** | Planned desktop target | Apple Silicon (`osx-arm64`) and Intel (`osx-x64`) via `.NET 10` |

| | Minimum (Classic mode) | Recommended (3D mode & high refresh) |
| --- | --- | --- |
| **CPU** | 64-bit dual-core | Modern quad-core |
| **Memory** | 4 GB | 8 GB+ |
| **Graphics** | OpenGL 3.2+ capable GPU | Modern OpenGL 4.3+ / Vulkan-capable GPU with 2 GB+ VRAM |
| **Storage** | ~4 GB including RA2 & Yuri's Revenge | 8 GB+ (with optional 3D asset packs) |

## Player guides

- [Getting Started](docs/user/getting-started.md): setup, first launch, and logs
- [Retail Assets](docs/user/retail-assets.md): supported Red Alert 2 and Yuri's Revenge files and how nuRA2 reads them
- [Release Status](docs/user/release-status.md): current development state and release policy

## Compatibility

- nuRA2 uses your **legally owned retail Red Alert 2 and Yuri's Revenge assets** with its own open-source engine and game logic.
- Original Win32 game executables (`game.exe`, `gamemd.exe`) and binary engine extensions (such as Ares/Phobos DLL hooks) are not loaded; gameplay parity and extensions are implemented natively in nuRA2.
- Classic 2D/isometric mode and optional 3D mode share one deterministic simulation, so replays and multiplayer sessions remain compatible across presentation modes.

## Getting help

- **Found a bug or parity difference?** Open an [issue](https://github.com/themuffinator/nuRA2/issues/new/choose) with your version, platform, and logs from `.home/Logs/`.
- **Want to chat?** Find us on the [DarkMatter Discord](https://discord.gg/T32mFejwR4).

## For developers

- [BUILDING.md](BUILDING.md): build and test nuRA2 on Windows, Linux, and macOS
- [TECHNICAL.md](TECHNICAL.md): repository architecture, file paths, retail asset layout, and engine internals
- [Development Roadmap](docs/dev/roadmap.md): single active plan, milestones, and [Road to 1.0](docs/dev/roadmap/version-1.md)
- [3D Rendition Architecture](docs/dev/architecture-3d.md): design boundary for the optional full 3D presentation mode
- [Source Layout](docs/dev/source-layout.md) · [Source Provenance](docs/dev/source-provenance.md)
- [CONTRIBUTING.md](.github/CONTRIBUTING.md) · [AGENTS.md](AGENTS.md)

## Credits

**themuffinator** leads nuRA2's development, with stewardship from **DarkMatter Productions**.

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
