# nuRA2 development roadmap

> **Development status:** This document describes the current source tree (`0.1.0-dev`) and its verified evidence. No public release package has been cut yet. See [release status](../user/release-status.md).

This is nuRA2's single active development plan: where each area stands and what remains open to deliver a complete, modern *Command & Conquer: Red Alert 2* and *Yuri's Revenge* experience preserving authentic classic 2D/isometric and voxel presentation. Each category's full checkpoints, acceptance conditions, and dated evidence live in its own document under [`roadmap/`](roadmap/), linked from its section below.

- [Maintaining the roadmap](roadmap/maintaining.md): how to add, update, and close work items.
- [Baseline and dependencies](roadmap/baseline.md): behavior to preserve and how workstreams depend on one another.
- [Report and contribution traceability](roadmap/traceability.md): GitHub issues and PRs mapped to work items.

Status initialized on 1 December 2026 against the unified `.NET 10` bootstrap build, `OpenRA.Test` suite, and `--check-yaml` audit. Uncommitted work and other branches are not credited.

## Progress overview

| Measure | Result |
| --- | --- |
| Roadmap tasks closed | **12 / 34** (22 open) |
| Categories | 11: 2 complete, 7 partial, 2 not started; the 4 OPT decisions are not scored |
| `.NET 10` build & unit tests | Passing on Windows x64: `0` errors / `0` warnings (`Debug -warnaserror` & `Release`); `RA2` + `YR` suites passing (including `RA2CampaignTest` 7/7 covering all 50 retail campaign/co-op missions & lockstep runtime soaks, `YRExpansionTest` 12/12, `RA2ChromeTest`, `RA2ParityRulesTest`, `RA2EnvironmentParityTest`, `RA2MechanicsTest`, `RA2SkirmishAndAITest`, `RA2Wave4RegressionTest`, `RA2EngineAndFormatRegressionTest`, and `BinkVideoTest`) |
| `ra2` & `yr --check-yaml` baseline | `0` errors across `ra2` (28 maps, 3 tilesets), `yr` (31 maps, 6 tilesets), and `ra2-content` |
| Release acceptance | 0 / 2 REL tasks closed; `0.1.0-dev` pre-release |
| [1.0 gate](roadmap/version-1.md#the-10-gate) | 11 / 28 gate tasks closed (proposed, awaiting owner review) |

Completion estimates are engineering judgments, accurate to roughly ±10 points, not measured effort; do not average them. See [completion estimates](roadmap/maintaining.md#completion-estimates).

| Category | Estimate | Closed | Main remaining work |
| --- | ---: | ---: | --- |
| [Governance (GOV)](#governance-and-retail-baseline) | 75% | 1 / 3 | Linux/macOS retail discovery qualification (`GOV-02`), visual capture harness (`GOV-03`) |
| [Engine (ENG)](#engine-modernization-and-performance) | 30% | 1 / 4 | High-refresh interpolation, modern GPU pipeline, save reliability |
| [Classic RA2 parity (RA2)](#classic-red-alert-2-parity) | 100% | 4 / 4 | Complete; all classic RA2 parity tasks closed |
| [Yuri's Revenge (YR)](#yuris-revenge-expansion) | 100% | 4 / 4 | Complete; unified mode toggle, Yuri faction, Allied/Soviet/Tech YR additions, and Desert/Lunar/New Urban theaters closed |
| [Campaigns (CAMP)](#campaigns-and-missions) | 65% | 1 / 5 | Full human mission-by-mission playthrough qualification across RA2 Allied/Soviet, YR Allied/Soviet, and YR co-op campaigns (`CAMP-01` native runtime closed) |
| [UI and QoL (UI)](#user-interface-and-quality-of-life) | 50% | 0 / 3 | Authentic RA2/YR in-game sidebars & HUDs, full modern RTS QoL suite, accessibility controls (retail menu tree & Fluent migration done) |
| [Audio and video (AV)](#audio-and-fmv-playback) | 65% | 1 / 2 | Yuri's Revenge `audiomd.bag`/EVA/music pipeline (`AV-01`); native Bink `.bik` FMV playback closed (`AV-02`) |
| [Multiplayer and replays (MP)](#multiplayer-and-replays) | 5% | 0 / 3 | Cross-platform lockstep verification, replay & observer tools, dedicated server & discovery |
| [Modding and tools (TOOL)](#modding-and-map-tools) | 15% | 0 / 2 | Map Editor & Westwood `.map`/`.mpr`/`.yrm` parity, community modding SDK |
| [Platforms and packaging (PLAT)](#platforms-and-packaging) | 20% | 0 / 2 | Cross-platform desktop CI & runtime verification (Windows, Linux, macOS), release packaging |
| [Deferred decisions (OPT)](#deferred-design-decisions) | Not scored | 4 decisions | Settle scope before any implementation |
| [Release (REL)](#release-qualification) | 0% | 0 / 2 | Exact-package matrix, human playtest & visual/audio signoff |

## Priorities and sequence

**P0** establishes safety, retail asset integrity, and clean baselines; **P1** closes functional parity and core product gaps across Classic RA2, Yuri's Revenge, campaigns, audio/FMVs, and QoL; **P2** adds broader polish, tooling, and packaging; **P3** is optional. Independent workstreams run in parallel where dependencies allow.

1. **Bootstrap & clean baseline**, in progress: unified `.NET 10` build (`GOV-01` closed), automatic retail discovery (`GOV-02`), clean `--check-yaml` (`ENG-01`), and retail RA2 parity ledger (`RA2-01`).
2. **Core RA2 & Yuri's Revenge parity**: complete factions, units, superweapons, theaters, audio, UI/QoL, and skirmish AI (`RA2-02`–`04`, `YR-01`–`04`, `UI-01`–`03`, `AV-01`).
3. **Campaigns, FMVs & high-refresh engine**: retail mission runtime, all RA2 & YR campaigns, `.bik` FMVs, high-refresh interpolation, and modern GPU backend (`CAMP-01`–`04`, `AV-02`, `ENG-02`–`03`).
4. **Multiplayer, tools, platforms & release qualification**: cross-platform lockstep verification, map editor/modding SDK, installers, and final-package signoff (`MP-01`–`03`, `TOOL-01`–`02`, `PLAT-01`–`02`, `REL-01`–`02`).

Full dependencies between workstreams live in [baseline and dependencies](roadmap/baseline.md#delivery-sequence-and-dependencies).

## The road to 1.0

Proposed 1 December 2026, awaiting project owner review. **nuRA2 1.0** is a complete, faithful, modern open-source replacement for both *Command & Conquer: Red Alert 2* and *Yuri's Revenge* on Windows x64, Linux x64, and macOS, preserving authentic classic 2D/isometric and voxel presentation over one deterministic simulation, with all original campaigns, skirmish, multiplayer, audio, FMVs, and modern QoL intact. 28 of the 34 roadmap tasks form the proposed 1.0 gate (11 closed, 17 open); 5 open tasks continue after 1.0.

Gate, decisions, and version-number policy: [roadmap/version-1.md](roadmap/version-1.md).

## Governance and retail baseline

Bootstrap (`GOV-01`) is closed; automatic read-only retail discovery (`GOV-02`) is verified live on Windows x64; and the 28-map load sweep, 750-tick lockstep AI replay soak, and engine/format regression tests are active (`GOV-03`). Open: Linux/macOS retail discovery qualification and deterministic visual frame captures.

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

Complete. Seamless in-process `[ Red Alert 2 | Yuri's Revenge ]` mode toggling and unified retail expansion mounting (`YR-01`), the complete Yuri faction roster, authentic gold/crimson `sidec02` sidebar chrome with Yuri radar insignia, voices/EVA/music, psychic/genetic/grinder/slave-miner/gatling/chaos/magnetron/mastermind/floating-disc/boomer mechanics, and Easy/Medium/Brutal AI (`YR-02`), all Allied, Soviet, and Tech Building expansion additions and v1.001 balance rules (`YR-03`), and full Desert, Lunar, and New Urban theaters, `.yrm` map import parity, and 3 playable YR skirmish maps (`YR-04`) are implemented and verified.

Closed: YR-01, YR-02, YR-03, YR-04.

Checkpoints, acceptance, and evidence: [roadmap/yuris-revenge.md](roadmap/yuris-revenge.md).

## Campaigns and missions

The native deterministic Westwood campaign runtime (`CAMP-01`) is closed, mounting and executing all 50 official retail missions directly from the player's `.mix` archives (*Red Alert 2* Boot Camp + 12 Allied + 12 Soviet, *Yuri's Revenge* 7 Allied + 7 Soviet, and 10 *Yuri's Revenge* 2-player cooperative missions) with native triggers, teams, scripts, AI triggers, EVA/sound/music/radar `.bik` feeds, mission timers, objective banners, Select Campaign & Mission Browser UI, persistent progression, and Continue to Next Mission chaining. Open: full mission-by-mission human playthrough qualification across all tracks and difficulty levels.

- **CAMP-02** Red Alert 2 Allied campaign (all 12 missions). *P1, partial.*
- **CAMP-03** Red Alert 2 Soviet campaign (all 12 missions). *P1, partial.*
- **CAMP-04** Yuri's Revenge Allied and Soviet campaigns (all 14 missions). *P1, partial.*
- **CAMP-05** Yuri's Revenge 2-player cooperative campaign missions. *P2, partial.*

Closed: CAMP-01.

Checkpoints, acceptance, and evidence: [roadmap/campaigns-and-missions.md](roadmap/campaigns-and-missions.md).

## User interface and quality of life

The full retail *Red Alert 2* menu tree (main menu, Single Player, Select Campaign, Play Movies, Internet & Network LAN browsers, Options, Movies & Credits, Extras, bottom hover status bar, and nuRA2 credits without OpenRA project-specific forum/news/telemetry UI) is implemented, and all inherited hardcoded strings in `mods/ra2/` have been migrated to Fluent `.ftl` bundles (`ra2 --check-yaml`: `0` errors, `0` warnings). Open: authentic faction-themed RA2/YR in-game sidebars and HUDs, the complete modern RTS QoL control/indicator suite, and UI accessibility controls (subtitles, font tiers, colorblind palettes).

- **UI-01** Authentic Red Alert 2 and Yuri's Revenge sidebars, HUD, and menu chrome. *P1, partial.*
- **UI-02** Modern RTS quality-of-life controls, queuing, indicators, and spectator HUD. *P1, not started.*
- **UI-03** Fluent localization migration and accessibility controls. *P1, partial.*

Checkpoints, acceptance, and evidence: [roadmap/ui-and-qol.md](roadmap/ui-and-qol.md).

## Audio and FMV playback

Native Bink (`.bik`) FMV playback (`AV-02`) is complete with a pure managed C# Bink 1 video & RDFT/DCT audio decoder, aspect-ratio-preserving scaling (`Bilinear`/`Integer`/`Nearest`), `.srt` subtitle overlays, in-sidebar radar video feeds, and the categorized **Play Movies** browser verified across all 142 retail RA2 and Yuri's Revenge `.bik` movies. `AudioBagLoader` and OpenAL Soft are verified for base RA2 `audio.bag` and `theme.mix`. Open: Yuri's Revenge `audiomd.bag`/`thememd.mix`, faction announcers, and jukebox/positional audio polish.

- **AV-01** Complete retail Red Alert 2 and Yuri's Revenge audio, EVA, and jukebox music pipeline. *P1, partial.*

Closed: AV-02.

Checkpoints, acceptance, and evidence: [roadmap/audio-and-video.md](roadmap/audio-and-video.md).

## Multiplayer and replays

OpenRA's lockstep networking and replay infrastructure is in-tree. Open: qualifying cross-platform lockstep matches, refining the replay/observer experience, and hardening dedicated server hosting and discovery.

- **MP-01** Cross-platform lockstep multiplayer verification. *P1, not started.*
- **MP-02** Replay library, fast-seeking observer tools, and match statistics. *P1, not started.*
- **MP-03** Dedicated server hosting, map transfer, moderation, and server discovery. *P2, not started.*

Checkpoints, acceptance, and evidence: [roadmap/multiplayer-and-replays.md](roadmap/multiplayer-and-replays.md).

## Modding and map tools

`ImportRA2MapCommand` and OpenRA's Map Editor build in-tree with original GPL v3.0 RA2 editor toolbar icons (`mods/ra2/uibits/editor-icons.png`). Open: full RA2 & YR `.map`/`.mpr`/`.yrm` editor and import/export parity and a clean SDK for community gameplay mods and asset overrides.

- **TOOL-01** Map Editor and Westwood `.map`/`.mpr`/`.yrm` import and export parity. *P1, partial.*
- **TOOL-02** Community modding and asset-override SDK. *P2, not started.*

Checkpoints, acceptance, and evidence: [roadmap/modding-and-tools.md](roadmap/modding-and-tools.md).

## Platforms and packaging

Windows x64 builds locally with `0` warnings/errors under `Debug -warnaserror` and `Release`, and GitHub Actions CI is configured for Windows x64, Ubuntu 24.04 x64, and macOS (`osx-arm64`). Open: verified Linux and macOS runtime testing and portable release packaging/installers.

- **PLAT-01** Cross-platform desktop build and runtime verification (Windows, Linux, macOS). *P1, partial.*
- **PLAT-02** Release packaging, installers, AppImage/DMG bundles, and `.install/` staging. *P2, not started.*

Checkpoints, acceptance, and evidence: [roadmap/platforms-and-packaging.md](roadmap/platforms-and-packaging.md).

## Deferred design decisions

Four deferred ambitions, not promised features: Steam/storefront platform integration, handheld/controller/touch layouts, optional competitive rebalance ruleset alongside vanilla parity, and an in-game mod browser. Promote an item into a scoped roadmap task before implementing it.

Checkpoints, acceptance, and evidence: [roadmap/deferred-decisions.md](roadmap/deferred-decisions.md).

## Release qualification

Not started. Every tagged release must pass an exact-package verification matrix and human playtest/visual/audio review before promotion.

- **REL-01** Exact-package automated qualification matrix. *P1, not started.*
- **REL-02** Human playtest, visual/audio review, and release promotion record. *P1, not started.*

Checkpoints, acceptance, and evidence: [roadmap/release.md](roadmap/release.md).
