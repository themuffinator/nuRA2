# Engine modernization and performance

> **Development status:** Pre-release bootstrap (`0.1.0-dev`). See [release status](../../user/release-status.md).

Part of the [nuRA2 development roadmap](../roadmap.md). This document holds checkpoints, acceptance conditions, and evidence for `ENG-01` through `ENG-04`.

## ENG completion checkpoints

**Estimate: 30%; 1/4 tasks closed.** The `.NET 10` OpenRA `bleed` engine compiles cleanly, all 28 RA2 system maps load with zero `--check-yaml` errors (`ENG-01` closed), and `Map.cs` invalid-tile sanitization is hardened. High-refresh presentation interpolation, modern GPU rendering, and save reliability remain open.

| Task / state | Completed points and evidence | Remaining completion subpoints |
| --- | --- | --- |
| ENG-01 — Closed | Restored uncorrupted raw `map.bin` blobs (fixing upstream `OpenRA/ra2` `.gitattributes` CRLF mangling), hardened `Map.cs` event registration order during `PostInit()`, removed deprecated `Refinery` fields, and wired zero-error `ra2 --check-yaml` + `ra2-content --check-yaml` into `make.ps1`/`Makefile`/CI (1 December 2026). | Keep `ra2 --check-yaml` error-free as rules and maps evolve; the 795 Fluent-key warnings are tracked separately under `UI-03`. |
| ENG-02 — Not started | Engine builds on `.NET 10` with existing 25 Hz (`40 ms`) default tick cadence. | Design and implement presentation-side interpolation for camera, unit transforms, turrets, aircraft, projectiles, and effects at 60–240+ Hz without mutating simulation state. |
| ENG-03 — Not started | Existing OpenGL sprite/voxel renderer builds cleanly. | Modernize GPU device/shader abstraction (core OpenGL 4.x / Vulkan evaluation), render-target/HDR pipeline, high-DPI scaling, and frame-pacing diagnostics needed by both Classic and 3D modes. |
| ENG-04 — Not started | OpenRA's baseline save/load framework exists in-tree. | Qualify skirmish and campaign save/load durability, corruption recovery, and versioned compatibility guarantees across upgrades. |

## ENG task evidence and acceptance

- [x] **ENG-01 — P0, implementation and qualification: complete OpenRA `bleed` MiniYAML and legacy map migration.**
  Resolve all remaining `Error:` lines reported by `OpenRA.Utility ra2 --check-yaml`.
  Completed, 1 December 2026: traced the 26 map load exceptions to upstream `OpenRA/ra2` lacking `*.bin binary` in `.gitattributes` (causing Windows `core.autocrlf` to expand `0x0A` bytes in `map.bin`), extracted exact raw `map.bin` blobs (protected by nuRA2's `.gitattributes`), and fixed an upstream `OpenRA.Game/Map/Map.cs` event-order bug where `Tiles.CellEntryChanged` triggered `InitializeCellProjection()` before `PostInit()` finished replacing invalid tiles. `OpenRA.Utility ra2 --check-yaml` now exits with `0` errors across all rules, sequences, tilesets, and all 28 system maps, and both `ra2 --check-yaml` and `ra2-content --check-yaml` are gated in CI. The 795 inherited Fluent localization warnings belong to `UI-03`.
- [ ] **ENG-02 — P1, implementation and qualification: high-refresh frame-rate-independent presentation interpolation.**
  Decouple visible rendering from the fixed deterministic simulation tick (25 Hz default) so camera scrolling, ground/air/naval unit positions and facings, turret rotations, projectiles, and animations interpolate smoothly at 60, 120, 144, and 240+ Hz. Interpolation must be strictly read-only over previous/current tick snapshots and optionally toggleable back to tick-stepped classic presentation. Close with verified frame-pacing measurements and zero lockstep sync divergence against non-interpolated clients.
- [ ] **ENG-03 — P1, implementation and qualification: modern GPU rendering backend and shader pipeline.**
  Extend `OpenRA.Platforms.Default` / `OpenRA.Game.Graphics` with the modern rendering infrastructure required for high-DPI Classic scaling, post-processing, and the optional 3D renderer (`R3D-*`): depth/multisampled offscreen render targets, uniform buffers, instanced mesh/voxel rendering, shader hot-reload diagnostics, and an explicit evaluation/decision on OpenGL 4.x core vs. Vulkan backend support across Windows, Linux, and macOS. Close when Classic rendering shows zero regressions and the backend passes GPU capability/lifecycle tests on NVIDIA, AMD, and Intel drivers.
- [ ] **ENG-04 — P2, implementation and qualification: save-game reliability and cross-version compatibility.**
  Qualify saving and loading across long skirmish matches and multi-stage campaigns (including mid-combat, active superweapons, Mind Control links, Chronoshift/Iron Curtain timers, and garrisoned buildings). Ensure corrupt or incompatible saves fail cleanly with recovery back to menus rather than crashing, and establish versioned save compatibility tests for 1.x upgrades.
