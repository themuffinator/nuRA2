# nuRA2 Agent Guide

This file describes project goals, engineering rules, local references, and upstream credits for anyone working on nuRA2.

## Project Metadata

- **Name:** nuRA2
- **Author:** themuffinator
- **Stewardship:** DarkMatter Productions
- **Current status:** Pre-release bootstrap (`0.1.0-dev`); no public release published yet. See `docs/user/release-status.md`.
- **Website:** `www.darkmatter-quake.com`
- **Repository:** `https://github.com/themuffinator/nuRA2`
- **Licence:** GNU GPL v3.0 (engine, game modules, mod definitions, and tooling); retail Red Alert 2 and Yuri's Revenge assets are never shipped.
- **Engine & Game Sources:** Unified in-tree repository based on OpenRA (`bleed`, `.NET 10`) and `OpenRA/ra2` (`OpenRA.Game/`, `OpenRA.Mods.Common/`, `OpenRA.Mods.Cnc/`, `OpenRA.Mods.RA2/`, `mods/ra2/`).

## Goals

- Deliver a complete, modern, open-source *Command & Conquer: Red Alert 2* and *Yuri's Revenge* experience on modern PCs (Windows, Linux, and macOS).
- Own both the engine and the RA2/YR mod in one unified repository so engine, renderer, audio/video, AI, campaign, and gameplay changes evolve together cleanly.
- Seamlessly preserve the classic isometric experience (original sprites, voxels, palettes, rules, factions, campaigns, skirmish, and multiplayer) while maintaining modern quality-of-life improvements throughout.
- Offer an **optional full 3D rendition** of Red Alert 2 and Yuri's Revenge alongside the classic 2D/isometric presentation, sharing the same deterministic simulation so classic and 3D views stay gameplay-identical and switchable without fragmenting multiplayer or replays.
- Achieve full functional parity across both *Red Alert 2* and *Yuri's Revenge* — all factions (Allies, Soviets, Yuri, and every sub-faction), units, structures, superweapons, tech buildings, campaigns, FMV cinematics, skirmish AI, map editor, and multiplayer modes.
- Run cleanly from the user's legally owned retail installation (Steam, EA App, The First Decade, or original discs) without shipping proprietary Westwood/EA assets.

## Rules

### Architecture & Ownership
- Keep the OpenRA engine and the RA2/YR game code in this single repository (`nuRA2.slnx`). Do not reintroduce external engine-zip download scripts (`AUTOMATIC_ENGINE_MANAGEMENT`); engine modifications are first-party nuRA2 work.
- Keep `ra2` (with Red Alert 2 and Yuri's Revenge rulesets/campaigns cleanly integrated) as the unified game experience; avoid fragmenting saves, settings, or engine binaries across disconnected builds.
- **Simulation determinism is sacred.** OpenRA's lockstep multiplayer and replay system depends on deterministic simulation ticks (`WPos`, `WDist`, `WAngle`, `MersenneTwister`, `[VerifySync]`). Any visual upgrade — especially the optional 3D renderer, smooth high-refresh interpolation, lighting, shadows, and camera controls — must remain strictly presentation-side and never alter simulation state or desync classic vs. 3D clients.
- **Optional 3D mode must never break Classic mode.** Classic 2D/isometric rendering remains a first-class, switchable presentation mode. Any 3D renderer work must keep classic presentation intact and verifiable.
- **Never commit retail assets or proprietary code.** Do not commit `.mix`, `.bag`, `.idx`, `.bik`, extracted `.shp`/`.vxl`/`.wav`/`.aud` retail assets, original campaign maps, or decompiled/leaked proprietary code. Local retail installations and reverse-engineering repositories are reference-only.
- **No AI attribution in git history.** Never include an AI, agent, or assistant as a co-author (`Co-Authored-By:`) or attribute authorship to an AI/agent in git commits, comments, or PRs.
- **Commit your hunks after each major task completion.** After finishing and verifying each major task, stage and commit only the hunks/files belonging to that task (never sweeping in unrelated or in-progress working-tree changes) with a clear commit message.
- Always consider cross-platform compatibility (Windows x64, Linux x64, macOS arm64/x64) for all engine, shader, audio, path, and script changes.

### Code Quality & Localization
- Match OpenRA's `.editorconfig`, StyleCop, and Roslynator conventions in C# files. Run `make.ps1 check` (or `dotnet build nuRA2.slnx -c Debug -warnaserror`) and `OpenRA.Utility` static checks before landing code changes.
- Localize all user-facing UI and mod text using OpenRA's Fluent `.ftl` bundles (`mods/ra2/fluent/`). Do not introduce new hardcoded display strings when a Fluent key can be defined; progressively retire the inherited hardcoded strings tracked in the UI/Localization roadmap.
- Follow `docs/dev/source-layout.md` for directory placement and file naming. Keep upstream licence notices intact and update `docs/dev/source-provenance.md` and `CONTRIBUTORS.md` whenever incorporating external work.

### Roadmap & Documentation Discipline
- Use `docs/dev/roadmap.md` as the **single active development plan**. It is the brief index: progress overview, category table, priorities, 1.0 gate summary, and one line per open task.
- Each category's checkpoints, task checkboxes, acceptance conditions, and dated evidence live in `docs/dev/roadmap/<category>.md`. Record progress there and keep the index's task lines, closed lists, and counts in step (`python tools/tests/roadmap_index_contract.py` enforces this).
- Never create parallel plans or competing TODO backlogs. Extend stable task IDs and acceptance gates in the roadmap instead.
- `README.md` is the players' front door. Add to it only concise, benefit-first descriptions or player-guide links once players can actually use a feature. Keep developer contracts, investigation notes, and progress details in `docs/dev/` and `docs/user/`.
- Keep `python tools/tests/docs_link_integrity.py` passing whenever editing documentation.
- Treat release changelog maintenance as part of feature completion: keep ongoing changes in `docs/dev/releases/unreleased.md` and candidate readiness notes in `docs/dev/release-completion.md`, and write player-first curated notes in `docs/dev/releases/vX.Y.Z.md` before cutting a release.

### Build, Staging, and Testing Conventions
- Build with `.NET 10` (`dotnet build nuRA2.slnx` or `powershell -ExecutionPolicy Bypass -File make.ps1 all`). Compiled outputs land in `bin/`.
- Use `.install/` as the release-style staged package root when testing packaged layouts; keep compiler intermediates in `*/obj/`.
- Use `.home/` as the local workspace support/save directory (`Engine.SupportDir=.home`) during development so local testing never pollutes `%APPDATA%\OpenRA` or mixes settings with upstream OpenRA installs.
- Use `.tmp/` in the repository for any temporary scratch files, extracted test probes, or disposable outputs. Never commit `.tmp/`, `.home/`, `.install/`, or `.private/`.
- Never add VS Code `preLaunchTask` entries to `.vscode/launch.json`; launch configurations must remain direct game launches.
- Reuse stable executable paths across runtime tests so Windows Firewall permissions remain valid. Isolate per-test writable state via `Engine.SupportDir` under `.tmp/<task>/`.
- Do not treat main-menu startup alone as sufficient validation for gameplay, rendering, or mod changes: enter an actual skirmish, campaign mission, or replay relevant to the change and inspect `.home/Logs/` (`exception.log`, `debug.log`, `perf.log`, `graphics.log`) before concluding tests.

## Development Debug Loop

1. Build with `powershell -ExecutionPolicy Bypass -File make.ps1 all` (or `dotnet build nuRA2.slnx -c Debug`).
2. Run automated checks:
   - `dotnet test bin/OpenRA.Test.dll --test-adapter-path:.`
   - `powershell -ExecutionPolicy Bypass -File make.ps1 test`
   - `python tools/tests/roadmap_index_contract.py`
   - `python tools/tests/docs_link_integrity.py`
3. Launch locally with isolated support dir (`launch-game.cmd` or VS Code launch config) and exercise the affected map/mode/renderer.
4. Inspect `.home/Logs/exception.log`, `.home/Logs/debug.log`, and `.home/Logs/graphics.log` for errors or regressions.
5. Resolve findings and repeat until clean.

## Release Changelog Workflow

1. Treat release-note maintenance as part of the definition of done for any shipped user-facing, packaging, compatibility, rendering, input, or platform change.
2. Record user-visible changes in `docs/dev/releases/unreleased.md` and candidate readiness in `docs/dev/release-completion.md` as work lands.
3. Before cutting a release, promote curated notes into `docs/dev/releases/vX.Y.Z.md` with clear sections (`Highlights`, `Upgrade Notes`, `Change Log`) written in benefit-first language for players.
4. Never reuse a withdrawn version number.

## Local References (Not Included In Repo)

- **Retail Red Alert 2 & Yuri's Revenge media:** `E:\Games\Red Alert 2` (original 3-disc Allied, Soviet, and Yuri's Revenge `.bin`/`.cue` images; extracted read-only into gitignored `.home/Content/ra2/` for local development with full base RA2 and Yuri's Revenge `.mix` archives). Read-only reference; never modify or commit files from here.
- **Local behavioral references (read-only; never copy proprietary or incompatible-licence code):**
  - `E:\Repositories\ra2-decomp` (community RA2/YR binary reconstruction reference for verifying edge-case original game math/behavior)
  - `E:\Repositories\redalert2-recomp` (static recompilation reference for original RA2/YR behavior comparisons)

## Upstream Credits

- **[The OpenRA Developers and Contributors](https://github.com/OpenRA/OpenRA)** — core engine, C&C file format loaders, platform backend, and tooling (GPL v3.0).
- **[The OpenRA Red Alert 2 Mod Authors](https://github.com/OpenRA/ra2)** — initial Red Alert 2 traits, rules, sequences, and map importer (GPL v3.0).
- **Westwood Studios** and **Electronic Arts** — *Command & Conquer: Red Alert 2* (2000) and *Yuri's Revenge* (2001).
