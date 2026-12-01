# The road to 1.0

> **Development status:** Proposed 1 December 2026 (`0.1.0-dev`); awaiting project owner approval. See [release status](../../user/release-status.md).

Part of the [nuRA2 development roadmap](../roadmap.md). It defines what **nuRA2 1.0** is, which roadmap tasks form the 1.0 gate, and how version numbers work before and after 1.0. Every task below is defined in its category document.

## What 1.0 is

**nuRA2 1.0 is a complete, supported, modern open-source replacement for *Command & Conquer: Red Alert 2* and *Yuri's Revenge*:** every faction, unit, building, superweapon, theater, campaign mission, FMV, skirmish mode, and multiplayer mode of both games — playable from the player's own retail copy on Windows x64, Linux x64, and macOS, seamlessly offering both authentic **Classic 2D/isometric** play and the **optional full 3D rendition** with modern quality-of-life improvements throughout.

- **Platforms:** Windows x64, Linux x64, and macOS (`osx-arm64` / `osx-x64`) are the 1.0 desktop targets.
- **Classic and 3D parity:** Both Classic mode and the optional 3D mode must pass gameplay, readability, and lockstep determinism checks; players in Classic and 3D modes must be able to play together without desyncs.
- **Compatibility promise:** From 1.0 onward, settings, saves, maps, and replays created by any 1.x release remain loadable in later 1.x releases.
- **Out of scope for 1.0:** Items listed in [After 1.0](#after-10) stay on the roadmap with their priorities and ship as 1.x work.

## The 1.0 gate

**1 / 32 gate tasks closed.** A gate task closes 1.0 to the scope stated below; broader polish continues after 1.0.

| Task | Area | Scope for 1.0 |
| --- | --- | --- |
| **GOV-02** | Governance | Automatic retail RA2 & Yuri's Revenge install discovery and `ra2-content` onboarding across Steam, EA App, The First Decade, and custom folders. |
| **GOV-03** | Governance | Automated regression, lockstep determinism, and Classic/3D capture harness wired into CI/local validation. |
| **ENG-01** | Engine | Clean `ra2 --check-yaml` with zero errors across rules, sequences, and upgraded system maps. |
| **ENG-02** | Engine | High-refresh presentation interpolation (60–240+ Hz) decoupled cleanly from deterministic simulation ticks. |
| **ENG-03** | Engine | Modern GPU rendering backend supporting both Classic and 3D pipelines cleanly across Windows, Linux, and macOS. |
| **RA2-01** | Classic RA2 | Complete retail v1.006 rules/unit/weapon/tech-tree parity ledger verified against original data. |
| **RA2-02** | Classic RA2 | All RA2 units, sub-factions, garrisons, veterancy, and superweapons working faithfully. |
| **RA2-03** | Classic RA2 | Temperate, Snow, and Urban theaters, palettes, ambient lighting, bridges, crates, and environmental effects complete. |
| **RA2-04** | Classic RA2 | Classic skirmish modes and RA2-faithful skirmish AI personalities functional. |
| **YR-01** | Yuri's Revenge | Unified Yuri's Revenge expansion mounting and seamless RA2/YR mode switching from one install. |
| **YR-02** | Yuri's Revenge | Complete Yuri faction roster, structures, Mind Control, Slave Miner, Grinder, Genetic Mutator, and Psychic Dominator. |
| **YR-03** | Yuri's Revenge | All Allied, Soviet, and Tech Building Yuri's Revenge additions (Battle Fortress, Boris, Robot Tank, Industrial Plant, etc.). |
| **YR-04** | Yuri's Revenge | Lunar, Desert, and New Urban theaters plus official YR skirmish/MP map compatibility. |
| **CAMP-01** | Campaigns | Retail mission trigger, team, taskforce, and scripting runtime/importer proven on stock missions. |
| **CAMP-02** | Campaigns | All 12 Red Alert 2 Allied campaign missions playable end-to-end with saves and difficulty scaling. |
| **CAMP-03** | Campaigns | All 12 Red Alert 2 Soviet campaign missions playable end-to-end with saves and difficulty scaling. |
| **CAMP-04** | Campaigns | All 14 Yuri's Revenge campaign missions (7 Allied, 7 Soviet) playable end-to-end with saves. |
| **R3D-01** | Full 3D | Seamless Classic ↔ 3D runtime toggle sharing one deterministic simulation with zero desyncs. |
| **R3D-02** | Full 3D | 3D terrain heightfield, cliffs, bridges, animated water, directional shadows, and dynamic combat lighting. |
| **R3D-03** | Full 3D | 3D rendering for all RA2 & YR units, structures, and infantry working out-of-the-box from retail assets plus PBR mesh support. |
| **R3D-04** | Full 3D | Locked classic-angle and optional free-orbit 3D camera with clear silhouettes, selection UI, and shroud/fog shaders. |
| **UI-01** | UI & QoL | Authentic faction-themed Allied, Soviet, and Yuri sidebars, HUD, and menus scaling cleanly to widescreen/high-DPI. |
| **UI-02** | UI & QoL | Full modern RTS QoL control suite (modern/classic mouse, queues, attack-move, stances, hotkeys, indicators) in Classic and 3D. |
| **UI-03** | UI & QoL | All user-facing mod strings migrated to Fluent `.ftl` bundles with UI scale and colorblind accessibility options. |
| **AV-01** | Audio & Video | Complete retail RA2 & YR sound effects, EVA/Sofia/Yuri announcers, positional mix, and Frank Klepacki jukebox. |
| **AV-02** | Audio & Video | Native Bink (`.bik`) FMV playback for intros, briefings, victory/defeat cinematics, and radar cameos. |
| **MP-01** | Multiplayer | Verified lockstep multiplayer across LAN and Internet including Classic-vs-3D cross-presentation matches. |
| **MP-02** | Multiplayer | Replay browser, fast-seeking playback, and observer statistics HUD. |
| **TOOL-01** | Tools | Map Editor and Westwood `.map`/`.mpr`/`.yrm` import/export supporting RA2 and YR theaters. |
| **PLAT-01** | Platforms | Verified Windows x64, Linux x64, and macOS builds and runtime smoke checks. |
| **REL-01** | Release | Exact-package automated qualification matrix passing for 1.0 candidates. |
| **REL-02** | Release | Human playtest, visual/audio review (Classic & 3D), and release promotion record completed. |

## Open decisions before the 1.0 gate is final

- **D1. Default presentation mode on first launch:** Should a fresh install default to **Classic 2D/isometric** (with 3D one click away) or prompt the player on first launch to choose **Classic** vs. **3D**?
- **D2. Campaign mission authoring path (`CAMP-01`):** Execute retail `.map` triggers directly via a native Westwood trigger interpreter, or compile retail triggers into verified Lua scripts at load/import time (or hybrid)?
- **D3. macOS and Windows code signing:** Whether 1.0 ships signed/notarized installers or unsigned GitHub release archives with documented approval steps.

## After 1.0

Every remaining open task continues on the roadmap with its priority as 1.x work:

- **Engine:** ENG-04.
- **Campaigns:** CAMP-05.
- **Full 3D polish:** R3D-05.
- **Multiplayer hosting:** MP-03.
- **Modding & 3D SDK:** TOOL-02.
- **Packaging & installers:** PLAT-02.

## Version numbers

- **Before 1.0 (`0.MINOR.PATCH`):** Feature milestones increment `MINOR` (`0.1.0`, `0.2.0`, ...); fix-only cuts increment `PATCH`. Development builds on `main` carry `-dev` in `VERSION`.
- **From 1.0 (`MAJOR.MINOR.PATCH`):** `MAJOR` breaks save/replay/mod compatibility; `MINOR` adds features while keeping earlier 1.x saves and replays loadable; `PATCH` ships fixes only without breaking network protocol or formats.
- Never reuse a withdrawn version number.
