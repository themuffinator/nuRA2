# Roadmap baseline and dependencies

> **Development status:** Baseline recorded on 1 December 2026 (`0.1.0-dev`). See [release status](../../user/release-status.md).

Part of the [nuRA2 development roadmap](../roadmap.md): the verified bootstrap baseline, invariants that all work must preserve, and dependencies between workstreams.

## Bootstrap baseline (1 December 2026)

| Area | Current verified state |
| --- | --- |
| Unified solution (`nuRA2.slnx`) | Imports OpenRA `bleed` (`b70cab2`) core + `OpenRA/ra2` (`61e24e3`) in-tree on `.NET 10` / C# 13. Builds with `0` warnings and `0` errors on Windows x64 (`dotnet build nuRA2.slnx -c Release`). |
| Engine unit & static checks | `OpenRA.Test`: `509` passed, `0` failed, `2` upstream skipped. `OpenRA.Utility all --check-explicit-interfaces` and `--check-conditional-trait-interface-overrides` pass cleanly. |
| RA2 MiniYAML & maps | `OpenRA.Utility ra2 --update-mod release-20231010 --apply --yes` completed and the 4 deprecated `Refinery` fields were removed. Remaining `--check-yaml` findings: `26` legacy map binary load errors (`ENG-01`) and `795` Fluent localization key warnings (`UI-03`). |
| Retail installation reference | Local developer install confirmed at `E:\Games\RA2` containing both base Red Alert 2 (`ra2.mix`, `theme.mix`, `movies01.mix`, `movies02.mix`, `multi.mix`) and Yuri's Revenge (`ra2md.mix`, `thememd.mix`, `movmd03.mix`, `multimd.mix`, `langmd.mix`, `expandmd06.mix`). No retail files are committed. |
| Governance & CI | GPL v3.0 `LICENSE`, `LICENSING.md`, `AGENTS.md`, `BUILDING.md`, `TECHNICAL.md`, `CONTRIBUTORS.md`, `source-provenance.md`, GitHub Actions CI, and Python contract tests (`roadmap_index_contract.py`, `docs_link_integrity.py`) active. |

## Core invariants to preserve

1. **Deterministic simulation:** Simulation logic uses fixed-point math (`WPos`, `WDist`, `WAngle`), `MersenneTwister`, and `[VerifySync]`. Visual interpolation (`ENG-02`) and the optional 3D renderer (`R3D-*`) must never alter simulation state or desync Classic vs. 3D clients.
2. **Classic mode remains first-class:** Classic 2D/isometric rendering with original palettes, sprites, and voxels stays fully functional and switchable at all times.
3. **Zero copyrighted assets in Git:** Retail Westwood/EA files are read from the user's own installation; no retail `.mix`, `.bag`, `.bik`, `.shp`, `.vxl`, `.wav`, or proprietary binaries are ever committed.
4. **Cross-platform desktop parity:** All engine, shader, audio, and script work targets Windows x64, Linux x64, and macOS cleanly.

## Delivery sequence and dependencies

| Stage | Work to conduct | Exit condition |
| --- | --- | --- |
| 1. Clean baseline | `GOV-01` (closed), `GOV-02`, `GOV-03`, `ENG-01`, `RA2-01` | Clean `--check-yaml`, automatic retail RA2/YR discovery, deterministic headless test harness, and complete retail v1.006 parity ledger. |
| 2. Core RA2 & YR parity | `RA2-02`–`04`, `YR-01`–`04`, `UI-01`–`03`, `AV-01` | Complete Allies, Soviets, and Yuri skirmish play across all base and expansion theaters with authentic sidebars, full QoL controls, localized Fluent text, and retail audio/music. |
| 3. Campaigns, FMVs & engine modernization | `CAMP-01`–`04`, `AV-02`, `ENG-02`, `ENG-03`, `ENG-04` | All 38 RA2/YR campaign missions playable with `.bik` FMV briefings/cinematics, smooth high-refresh interpolation, modern GPU backend, and durable saves. |
| 4. Optional full 3D rendition | `R3D-01`–`05` | Seamless Classic ↔ 3D switching with 3D terrain/water/lighting, lit voxel & PBR model pipeline, flexible 3D camera, tactical readability, and 3D VFX. |
| 5. Multiplayer, tools & release qualification | `MP-01`–`03`, `TOOL-01`–`02`, `PLAT-01`–`02`, `CAMP-05`, `REL-01`–`02` | Cross-presentation Classic-vs-3D lockstep multiplayer verified, map editor & 3D SDK ready, desktop packages qualified across Windows/Linux/macOS. |

### Key cross-workstream dependencies

| Work | Required predecessor or boundary |
| --- | --- |
| Yuri's Revenge (`YR-01`–`04`) | Builds on `GOV-02` retail discovery and `RA2-01`/`RA2-02` base rules so YR extends RA2 cleanly inside one unified installation. |
| Campaigns (`CAMP-02`–`04`) | Requires `CAMP-01` trigger/script pipeline, `RA2-02`/`YR-02` unit parity, and `AV-02` for FMV briefings. |
| Optional 3D mode (`R3D-01`–`05`) | Builds on `ENG-02` presentation interpolation and `ENG-03` modern GPU backend; strictly read-only over simulation state so `MP-01` Classic-vs-3D cross-play holds. |
| 3D PBR asset-pack SDK (`TOOL-02`) | Follows `R3D-03` 3D model/material loader contract so community packs plug into the same runtime path. |
| Release qualification (`REL-01`–`02`) | Requires `GOV-03` harness, `PLAT-01` cross-platform runs, and human signoff on both Classic and 3D presentation modes. |
