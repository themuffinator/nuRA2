# nuRA2 development roadmap

> **Development status:** This document describes the current source tree (`0.1.0-dev`) and its verified evidence. No public release package has been cut yet. See [release status](../user/release-status.md).

This is nuRA2's single active development plan: where each area stands and what remains open to deliver a complete, modern *Command & Conquer: Red Alert 2* and *Yuri's Revenge* experience with seamless Classic 2D/isometric and optional full 3D presentation. Each category's full checkpoints, acceptance conditions, and dated evidence live in its own document under [`roadmap/`](roadmap/), linked from its section below.

- [Maintaining the roadmap](roadmap/maintaining.md): how to add, update, and close work items.
- [Baseline and dependencies](roadmap/baseline.md): behavior to preserve and how workstreams depend on one another.
- [Report and contribution traceability](roadmap/traceability.md): GitHub issues and PRs mapped to work items.

Status initialized on 1 December 2026 against the unified `.NET 10` bootstrap build, `OpenRA.Test` suite, and `--check-yaml` audit. Uncommitted work and other branches are not credited.

## Progress overview

| Measure | Result |
| --- | --- |
| Roadmap tasks closed | **6 / 39** (33 open) |
| Categories | 12: 1 complete, 6 partial, 5 not started; the 5 OPT decisions are not scored |
| `.NET 10` build & unit tests | Passing on Windows x64: `0` errors / `0` warnings (`Debug -warnaserror` & `Release`); `640 / 642` tests passing (2 upstream skipped), including `RA2ParityRulesTest`, `RA2EnvironmentParityTest`, `RA2MechanicsTest`, `RA2SkirmishAndAITest` (28-map sweep + 750-tick lockstep soak), `RA2Wave4RegressionTest`, and `RA2EngineAndFormatRegressionTest` |
| `ra2 --check-yaml` baseline | `0` errors, `0` warnings across all rules, sequences, chrome, hotkeys, tilesets, and 28 system maps (`ENG-01` closed; Fluent migration complete under `UI-03`); `ra2-content` clean (`0` errors, `0` warnings) |
| Release acceptance | 0 / 2 REL tasks closed; `0.1.0-dev` pre-release |
| [1.0 gate](roadmap/version-1.md#the-10-gate) | 5 / 32 gate tasks closed (proposed, awaiting owner review) |

Completion estimates are engineering judgments, accurate to roughly ±10 points, not measured effort; do not average them. See [completion estimates](roadmap/maintaining.md#completion-estimates).

| Category | Estimate | Closed | Main remaining work |
| --- | ---: | ---: | --- |
| [Governance (GOV)](#governance-and-retail-baseline) | 75% | 1 / 3 | Linux/macOS retail discovery qualification (`GOV-02`), Classic-vs-3D & visual capture harness (`GOV-03`) |
| [Engine (ENG)](#engine-modernization-and-performance) | 30% | 1 / 4 | High-refresh interpolation, modern GPU pipeline, save reliability |
| [Classic RA2 parity (RA2)](#classic-red-alert-2-parity) | 100% | 4 / 4 | Complete; all classic RA2 parity tasks closed |
| [Yuri's Revenge (YR)](#yuris-revenge-expansion) | 0% | 0 / 4 | Unified YR content mounting, full Yuri faction, Allied/Soviet YR additions, Lunar/Desert/New Urban theaters |
| [Campaigns (CAMP)](#campaigns-and-missions) | 0% | 0 / 5 | Retail trigger/script pipeline, RA2 Allied & Soviet campaigns, YR campaigns, co-op missions |
| [Full 3D rendition (R3D)](#optional-full-3d-rendition) | 0% | 0 / 5 | Dual-presentation toggle, 3D terrain & lighting, 3D voxel/PBR unit & structure pipeline, 3D camera, VFX |
| [UI and QoL (UI)](#user-interface-and-quality-of-life) | 40% | 0 / 3 | Authentic RA2/YR sidebars & chrome, full modern RTS QoL suite, accessibility controls (Fluent migration done) |
| [Audio and video (AV)](#audio-and-fmv-playback) | 20% | 0 / 2 | Yuri's Revenge `audiomd.bag`/EVA/music pipeline, Bink `.bik` FMV playback |
| [Multiplayer and replays (MP)](#multiplayer-and-replays) | 5% | 0 / 3 | Cross-presentation Classic/3D lockstep verification, replay & observer tools, dedicated server & discovery |
| [Modding and tools (TOOL)](#modding-and-map-tools) | 15% | 0 / 2 | Map Editor & Westwood `.map`/`.mpr`/`.yrm` parity, 3D PBR asset-pack SDK |
| [Platforms and packaging (PLAT)](#platforms-and-packaging) | 20% | 0 / 2 | Cross-platform desktop CI & runtime verification (Windows, Linux, macOS), release packaging |
| [Deferred decisions (OPT)](#deferred-design-decisions) | Not scored | 5 decisions | Settle scope before any implementation |
| [Release (REL)](#release-qualification) | 0% | 0 / 2 | Exact-package matrix, human playtest & visual/audio signoff |

## Priorities and sequence

**P0** establishes safety, retail asset integrity, and clean baselines; **P1** closes functional parity and core product gaps across Classic RA2, Yuri's Revenge, QoL, and optional 3D; **P2** adds broader polish, tooling, and packaging; **P3** is optional. Independent workstreams run in parallel where dependencies allow.

1. **Bootstrap & clean baseline**, in progress: unified `.NET 10` build (`GOV-01` closed), automatic retail discovery (`GOV-02`), clean `--check-yaml` (`ENG-01`), and retail RA2 parity ledger (`RA2-01`).
2. **Core RA2 & Yuri's Revenge parity**: complete factions, units, superweapons, theaters, audio, UI/QoL, and skirmish AI (`RA2-02`–`04`, `YR-01`–`04`, `UI-01`–`03`, `AV-01`).
3. **Campaigns, FMVs & high-refresh engine**: retail mission runtime, all RA2 & YR campaigns, `.bik` FMVs, high-refresh interpolation, and modern GPU backend (`CAMP-01`–`04`, `AV-02`, `ENG-02`–`03`).
4. **Optional full 3D rendition**: seamless Classic ↔ 3D presentation toggle, 3D terrain/water/lighting, voxel-to-mesh + PBR model pipeline, 3D camera, and 3D VFX (`R3D-01`–`05`).
5. **Multiplayer, tools, platforms & release qualification**: Classic-vs-3D cross-play verification, map editor/3D SDK, installers, and final-package signoff (`MP-01`–`03`, `TOOL-01`–`02`, `PLAT-01`–`02`, `REL-01`–`02`).

Full dependencies between workstreams live in [baseline and dependencies](roadmap/baseline.md#delivery-sequence-and-dependencies).

## The road to 1.0

Proposed 1 December 2026, awaiting project owner review. **nuRA2 1.0** is a complete, faithful, modern open-source replacement for both *Command & Conquer: Red Alert 2* and *Yuri's Revenge* on Windows x64, Linux x64, and macOS, offering authentic Classic 2D/isometric play and the optional full 3D rendition seamlessly over one deterministic simulation, with all original campaigns, skirmish, multiplayer, audio, FMVs, and modern QoL intact. 32 of the 39 roadmap tasks form the proposed 1.0 gate (5 closed, 27 open); 6 open tasks continue after 1.0.

Gate, decisions, and version-number policy: [roadmap/version-1.md](roadmap/version-1.md).

## Governance and retail baseline

Bootstrap (`GOV-01`) is closed; automatic read-only retail discovery (`GOV-02`) is verified live on Windows x64; and the 28-map load sweep, 750-tick lockstep AI replay soak, and engine/format regression tests are active (`GOV-03`). Open: Linux/macOS retail discovery qualification, Classic-vs-3D sync verification once `R3D-01` lands, and deterministic visual frame captures.

- **GOV-02** Retail asset audit and automatic installation discovery. *P0, partial.*
- **GOV-03** Automated regression, determinism, and visual verification harness. *P0, partial.*

Closed: GOV-01.

Checkpoints, acceptance, and evidence: [roadmap/governance.md](roadmap/governance.md).

## Engine modernization and performance

OpenRA `bleed` (`.NET 10`, C# 13) builds cleanly in-tree with `OpenRA.Mods.RA2`, and all 28 system maps pass `--check-yaml` with zero errors (`ENG-01` closed). Open: adding high-refresh presentation interpolation, modernizing the GPU rendering backend, and hardening save-game versioning.

- **ENG-02** High-refresh frame-rate-independent presentation interpolation. *P1, not started.*
- **ENG-03** Modern GPU rendering backend and shader pipeline. *P1, not started.*
- **ENG-04** Save-game reliability and cross-version compatibility. *P2, not started.*

Closed: ENG-01.

Checkpoints, acceptance, and evidence: [roadmap/engine-modernization.md](roadmap/engine-modernization.md).

## Classic Red Alert 2 parity

Complete. Retail v1.006 automated parity auditing (`tools/ra2_parity_audit.py`) and the full [RA2 parity ledger](ra2-parity-ledger.md) (`RA2-01`), core Red Alert 2 unit, sub-faction, special-ability, garrison, veterancy, tech-building, and superweapon parity (`RA2-02`), Temperate/Snow/Urban theater fidelity, bridges, lamps, mystery crates, radiation, and environmental effects (`RA2-03`), and all 7 classic skirmish game modes, 12 lobby options, and Easy/Medium/Brutal RA2 skirmish AI personalities (`RA2-04`) are implemented and verified.

Closed: RA2-01, RA2-02, RA2-03, RA2-04.

Checkpoints, acceptance, and evidence: [roadmap/classic-ra2-parity.md](roadmap/classic-ra2-parity.md).

## Yuri's Revenge expansion

Not started. Yuri's Revenge will mount cleanly alongside base Red Alert 2 inside the unified nuRA2 build, delivering the full Yuri faction, Allied/Soviet expansion units and buildings, tech structures, and all three expansion theaters.

- **YR-01** Unified Yuri's Revenge content mounting and mode selection. *P1, not started.*
- **YR-02** Complete Yuri faction roster, structures, and psychic/genetic mechanics. *P1, not started.*
- **YR-03** Allied, Soviet, and Tech Building Yuri's Revenge additions and balance parity. *P1, not started.*
- **YR-04** Yuri's Revenge theaters (Lunar, Desert, New Urban) and official map compatibility. *P1, not started.*

Checkpoints, acceptance, and evidence: [roadmap/yuris-revenge.md](roadmap/yuris-revenge.md).

## Campaigns and missions

Not started. All original *Red Alert 2* (12 Allied, 12 Soviet) and *Yuri's Revenge* (7 Allied, 7 Soviet) campaign missions — plus optional 2-player co-op missions — must ultimately be playable from retail assets with briefings, objectives, triggers, difficulty scaling, and saves.

- **CAMP-01** Retail Westwood mission trigger, team, and script pipeline. *P1, not started.*
- **CAMP-02** Red Alert 2 Allied campaign (all 12 missions). *P1, not started.*
- **CAMP-03** Red Alert 2 Soviet campaign (all 12 missions). *P1, not started.*
- **CAMP-04** Yuri's Revenge Allied and Soviet campaigns (all 14 missions). *P1, not started.*
- **CAMP-05** Yuri's Revenge 2-player cooperative campaign missions. *P2, not started.*

Checkpoints, acceptance, and evidence: [roadmap/campaigns-and-missions.md](roadmap/campaigns-and-missions.md).

## Optional full 3D rendition

Not started; architectural blueprint recorded in [architecture-3d.md](architecture-3d.md). The 3D mode runs over the exact same deterministic simulation as Classic mode so players can toggle freely and compete together without desyncs.

- **R3D-01** Dual-presentation architecture and seamless Classic/3D runtime toggle. *P1, not started.*
- **R3D-02** 3D terrain heightfield, cliffs, bridges, animated water, and dynamic lighting. *P1, not started.*
- **R3D-03** 3D unit, structure, and infantry rendering pipeline (lit voxels and PBR meshes). *P1, not started.*
- **R3D-04** 3D camera modes, tactical readability, silhouettes, and shroud/fog shaders. *P1, not started.*
- **R3D-05** 3D VFX, destruction debris, post-processing, and performance presets. *P2, not started.*

Checkpoints, acceptance, and evidence: [roadmap/full-3d-rendition.md](roadmap/full-3d-rendition.md).

## User interface and quality of life

OpenRA provides a functional baseline lobby, settings, and sidebar chrome, and all inherited hardcoded strings in `mods/ra2/` have been migrated to Fluent `.ftl` bundles (`ra2 --check-yaml`: `0` errors, `0` warnings). Open: authentic faction-themed RA2/YR sidebars and menus, the complete modern RTS QoL control/indicator suite across both Classic and 3D modes, and UI accessibility controls (subtitles, font tiers, colorblind palettes).

- **UI-01** Authentic Red Alert 2 and Yuri's Revenge sidebars, HUD, and menu chrome. *P1, not started.*
- **UI-02** Modern RTS quality-of-life controls, queuing, indicators, and spectator HUD. *P1, not started.*
- **UI-03** Fluent localization migration and accessibility controls. *P1, partial.*

Checkpoints, acceptance, and evidence: [roadmap/ui-and-qol.md](roadmap/ui-and-qol.md).

## Audio and FMV playback

`AudioBagLoader` builds and reads `.bag`/`.idx` banks, and OpenAL Soft is integrated. Open: complete retail RA2 & YR sound/EVA/jukebox music coverage and native Bink (`.bik`) FMV playback for campaign briefings and radar cameos.

- **AV-01** Complete retail Red Alert 2 and Yuri's Revenge audio, EVA, and jukebox music pipeline. *P1, partial.*
- **AV-02** Native Bink (`.bik`) FMV playback for briefings, cinematics, and radar cameos. *P1, not started.*

Checkpoints, acceptance, and evidence: [roadmap/audio-and-video.md](roadmap/audio-and-video.md).

## Multiplayer and replays

OpenRA's lockstep networking and replay infrastructure is in-tree. Open: qualifying cross-presentation Classic-vs-3D lockstep matches, refining the replay/observer experience, and hardening dedicated server hosting and discovery.

- **MP-01** Cross-presentation Classic and 3D lockstep multiplayer verification. *P1, not started.*
- **MP-02** Replay library, fast-seeking observer tools, and match statistics. *P1, not started.*
- **MP-03** Dedicated server hosting, map transfer, moderation, and server discovery. *P2, not started.*

Checkpoints, acceptance, and evidence: [roadmap/multiplayer-and-replays.md](roadmap/multiplayer-and-replays.md).

## Modding and map tools

`ImportRA2MapCommand` and OpenRA's Map Editor build in-tree with original GPL v3.0 RA2 editor toolbar icons (`mods/ra2/uibits/editor-icons.png`). Open: full RA2 & YR `.map`/`.mpr`/`.yrm` editor and import/export parity and a clean SDK for optional 3D PBR asset packs and gameplay mods.

- **TOOL-01** Map Editor and Westwood `.map`/`.mpr`/`.yrm` import and export parity. *P1, partial.*
- **TOOL-02** Community 3D PBR asset-pack and modding SDK. *P2, not started.*

Checkpoints, acceptance, and evidence: [roadmap/modding-and-tools.md](roadmap/modding-and-tools.md).

## Platforms and packaging

Windows x64 builds locally with `0` warnings/errors under `Debug -warnaserror` and `Release`, and GitHub Actions CI is configured for Windows x64, Ubuntu 24.04 x64, and macOS (`osx-arm64`). Open: verified Linux and macOS runtime testing and portable release packaging/installers.

- **PLAT-01** Cross-platform desktop build and runtime verification (Windows, Linux, macOS). *P1, partial.*
- **PLAT-02** Release packaging, installers, AppImage/DMG bundles, and `.install/` staging. *P2, not started.*

Checkpoints, acceptance, and evidence: [roadmap/platforms-and-packaging.md](roadmap/platforms-and-packaging.md).

## Deferred design decisions

Five deferred ambitions, not promised features: VR/stereoscopic tabletop view, Steam/storefront platform integration, handheld/controller/touch layouts, optional competitive rebalance ruleset alongside vanilla parity, and an in-game mod/3D-pack browser. Promote an item into a scoped roadmap task before implementing it.

Checkpoints, acceptance, and evidence: [roadmap/deferred-decisions.md](roadmap/deferred-decisions.md).

## Release qualification

Not started. Every tagged release must pass an exact-package verification matrix and human playtest/visual/audio review before promotion.

- **REL-01** Exact-package automated qualification matrix. *P1, not started.*
- **REL-02** Human playtest, visual/audio review, and release promotion record. *P1, not started.*

Checkpoints, acceptance, and evidence: [roadmap/release.md](roadmap/release.md).
