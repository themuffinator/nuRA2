<div align="center">

# nuRA2 Technical Reference

</div>

> **Development reference:** This document tracks the current source tree (`0.1.0-dev`). See [release status](docs/user/release-status.md) for published package status.

This reference is for developers, modders, and server operators. It documents nuRA2's unified engine/mod architecture, directory layout, retail asset handling, simulation determinism rules, and build/version conventions.

For a player-focused overview, see [README.md](README.md). For build instructions, see [BUILDING.md](BUILDING.md).

---

## Table of Contents

- [Architecture Overview](#architecture-overview)
- [Repository Layout](#repository-layout)
- [Retail Asset Handling](#retail-asset-handling)
- [Simulation vs. Presentation Boundary](#simulation-vs-presentation-boundary)
- [File System and Support Paths](#file-system-and-support-paths)
- [Utility CLI and Diagnostics](#utility-cli-and-diagnostics)
- [Version Numbers](#version-numbers)

---

## Architecture Overview

nuRA2 is structured as a **single unified repository** containing both the OpenRA-derived RTS engine and the Red Alert 2 / Yuri's Revenge game module:

- **Engine core (`OpenRA.Game`, `OpenRA.Platforms.Default`, `OpenRA.Launcher`, `OpenRA.Server`, `OpenRA.Utility`):** Deterministic lockstep simulation, networking, file system/package loaders, audio/video subsystems, input, UI widget tree, and GPU rendering pipeline (`glsl/`).
- **Shared & C&C game layers (`OpenRA.Mods.Common`, `OpenRA.Mods.Cnc`, `mods/common/`):** Reusable RTS traits, pathfinding, AI modules, map editor, lobby/replay UI, and Westwood file format loaders (`.mix`, `.shp`, `.vxl`, `.hva`, `.tmp`, `.aud`, `.vqa`).
- **Red Alert 2 & Yuri's Revenge layer (`OpenRA.Mods.RA2`, `mods/ra2/`):** RA2/YR-specific traits, projectiles, renderables, `AudioBagLoader` (`.bag`/`.idx`), map importer (`--import-ra2-map`), actor/weapon/sequence/tileset YAML definitions, chrome layouts, and Fluent localization files.

Unlike downstream OpenRA Mod SDK projects that download a frozen upstream engine archive, nuRA2 maintains the engine in-tree so engine-level features — such as the optional full 3D renderer, Bink `.bik` video decoding, high-refresh presentation interpolation, and Yuri's Revenge mechanics — can be implemented and tested cohesively.

---

## Repository Layout

See [docs/dev/source-layout.md](docs/dev/source-layout.md) for the complete directory inventory and placement rules. At a high level:

```text
nuRA2/
├── nuRA2.slnx                  # Unified .NET 10 solution
├── Directory.Build.props       # Shared .NET 10 / C# 13 / analyzer settings
├── OpenRA.Game/                # Core engine
├── OpenRA.Platforms.Default/   # SDL2 / OpenGL / OpenAL platform backend
├── OpenRA.Launcher/            # Desktop game launcher
├── OpenRA.WindowsLauncher/     # Windows native launcher wrapper
├── OpenRA.Server/              # Dedicated server executable
├── OpenRA.Utility/             # CLI utility (YAML checks, map import, extraction)
├── OpenRA.Test/                # NUnit automated test suite
├── OpenRA.Mods.Common/         # Shared RTS traits, widgets, and systems
├── OpenRA.Mods.Cnc/            # Westwood C&C file formats and shared traits
├── OpenRA.Mods.RA2/            # Red Alert 2 & Yuri's Revenge C# logic
├── glsl/                       # Engine shaders (2D/voxel + future 3D passes)
├── mods/
│   ├── all/                    # Meta-mod for cross-assembly static checks
│   ├── common/                 # Shared UI chrome, fonts, hotkeys, Fluent strings
│   ├── common-content/         # Shared content-installer UI assets
│   └── ra2/                    # RA2 & Yuri's Revenge YAML rules, sequences, maps, UI
├── docs/
│   ├── user/                   # Player-facing guides
│   └── dev/                    # Architecture, provenance, release notes, and roadmap
├── tools/tests/                # Repository contract and documentation checks
├── LICENSES/                   # Upstream author/credit records and third-party notices
├── bin/                        # Build output (gitignored)
├── .home/                      # Isolated local dev SupportDir (gitignored)
├── .install/                   # Staged release-style test package root (gitignored)
└── .tmp/                       # Scratch workspace for probes and temp files (gitignored)
```

---

## Retail Asset Handling

nuRA2 reads original *Red Alert 2* and *Yuri's Revenge* assets directly from the user's installation (or mounted under `^SupportDir|Content/ra2`) without modifying or redistributing them:

- **Base Red Alert 2:** `ra2.mix`, `language.mix`, `multi.mix`, `theme.mix`, `movies01.mix`, `movies02.mix` (plus nested `audio.mix`, `audio.bag`/`audio.idx`, `cameo.mix`, `conquer.mix`, `generic.mix`, `isogen.mix`, `isosnow.mix`, `isotemp.mix`, `isourb.mix`, `temperat.mix`, `snow.mix`, `urban.mix`, `sidec01.mix`, `sidec02.mix`, `local.mix`, `load.mix`, `neutral.mix`, `cache.mix`).
- **Yuri's Revenge:** `ra2md.mix`, `langmd.mix`, `multimd.mix`, `thememd.mix`, `movmd03.mix`, `expandmd*.mix`, and associated expansion theater/audio/speech archives.

See [Retail Assets](docs/user/retail-assets.md) for player setup instructions and `GOV-02` / `YR-01` on the [roadmap](docs/dev/roadmap.md) for planned automatic discovery (Steam, EA App, The First Decade, custom folders) and `ra2-content` onboarding.

---

## Simulation vs. Presentation Boundary

OpenRA's deterministic lockstep architecture is a hard invariant for nuRA2:

1. **Simulation state** uses fixed-point integer math (`WPos`, `WDist`, `WAngle`, `CPos`, `MPos`), deterministic PRNG (`MersenneTwister`), and `[VerifySync]` fields.
2. **Presentation state** — including Classic 2D/isometric sprite rendering, optional full 3D terrain/mesh/voxel rendering, camera pitch/yaw/zoom, dynamic lighting, shadows, particles, and high-refresh sub-tick interpolation — reads simulation snapshots without mutating simulation state.
3. Because of this boundary, a Classic 2D client and a 3D client in the same multiplayer match or replay produce identical sync hashes every tick. See [docs/dev/architecture-3d.md](docs/dev/architecture-3d.md) for the full 3D renderer design contract.

---

## File System and Support Paths

- **Repository launches (`launch-game.cmd` / `launch-game.sh`):** Pass `Engine.SupportDir=<repo>/.home`, isolating configs (`settings.yaml`), logs (`.home/Logs/`), replays, saves, and mounted content (`.home/Content/ra2/`) inside the repository workspace.
- **Standard user installs (planned packages):** Follow platform conventions (`%APPDATA%\nuRA2` on Windows, `~/.config/nura2` on Linux, `~/Library/Application Support/nuRA2` on macOS) so nuRA2 never collides with upstream OpenRA installs.

---

## Utility CLI and Diagnostics

Run `utility.cmd` (Windows) or `./utility.sh` (Linux/macOS) to invoke `OpenRA.Utility`:

```bash
# Static C# trait checks across all assemblies
./utility.sh all --check-explicit-interfaces
./utility.sh all --check-conditional-trait-interface-overrides

# Validate RA2 MiniYAML rules, weapons, sequences, and maps
./utility.sh ra2 --check-yaml

# Import an original Westwood Red Alert 2 map
./utility.sh ra2 --import-ra2-map path/to/map.mpr
```

---

## Version Numbers

Version policy follows `docs/dev/roadmap/version-1.md`:

- Pre-1.0 builds use `0.MINOR.PATCH` (`0.1.0-dev` on the development branch prior to the first tagged alpha).
- Breaking changes to saves, replays, or network protocol before 1.0 increment the minor version; fixes increment the patch version.
- From `1.0.0` onward, `MAJOR.MINOR.PATCH` semantic compatibility applies for saves, configs, and replays.
