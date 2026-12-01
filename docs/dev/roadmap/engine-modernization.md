# Engine modernization and performance

> **Development status:** Pre-release bootstrap (`0.1.0-dev`). See [release status](../../user/release-status.md).

Part of the [nuRA2 development roadmap](../roadmap.md). This document holds checkpoints, acceptance conditions, and evidence for `ENG-01` through `ENG-04`.

## ENG completion checkpoints

**Estimate: 15%; 0/4 tasks closed.** The `.NET 10` OpenRA `bleed` engine compiles cleanly and passes unit tests; legacy map migration (`ENG-01`), high-refresh presentation interpolation, modern GPU rendering, and save reliability remain open.

| Task / state | Completed points and evidence | Remaining completion subpoints |
| --- | --- | --- |
| ENG-01 — Partial | `OpenRA.Utility ra2 --update-mod release-20231010 --apply --yes` ran; 4 deprecated `Refinery` fields removed. | Upgrade or re-import the 26 legacy system maps failing binary tile loads so `ra2 --check-yaml` exits with `0` errors; gate `--check-yaml` in CI. |
| ENG-02 — Not started | Engine builds on `.NET 10` with existing 25 Hz (`40 ms`) default tick cadence. | Design and implement presentation-side interpolation for camera, unit transforms, turrets, aircraft, projectiles, and effects at 60–240+ Hz without mutating simulation state. |
| ENG-03 — Not started | Existing OpenGL sprite/voxel renderer builds cleanly. | Modernize GPU device/shader abstraction (core OpenGL 4.x / Vulkan evaluation), render-target/HDR pipeline, high-DPI scaling, and frame-pacing diagnostics needed by both Classic and 3D modes. |
| ENG-04 — Not started | OpenRA's baseline save/load framework exists in-tree. | Qualify skirmish and campaign save/load durability, corruption recovery, and versioned compatibility guarantees across upgrades. |

## ENG task evidence and acceptance

- [ ] **ENG-01 — P0, implementation and qualification: complete OpenRA `bleed` MiniYAML and legacy map migration.**
  Resolve all remaining `Error:` lines reported by `OpenRA.Utility ra2 --check-yaml`. Progress, 1 December 2026: running `--update-mod release-20231010 --apply --yes` and removing `TickLifetime`/`TickVelocity` from `allied-structures.yaml` and `soviet-structures.yaml` eliminated all rule/trait errors, leaving `26` legacy system maps failing binary tile loading (`KeyNotFoundException` / `IndexOutOfRangeException` on map format upgrade). Upgrade or re-pack all 26 maps cleanly, verify every shipped map loads in-game without errors, and add `ra2 --check-yaml` (zero-error check) to CI.
- [ ] **ENG-02 — P1, implementation and qualification: high-refresh frame-rate-independent presentation interpolation.**
  Decouple visible rendering from the fixed deterministic simulation tick (25 Hz default) so camera scrolling, ground/air/naval unit positions and facings, turret rotations, projectiles, and animations interpolate smoothly at 60, 120, 144, and 240+ Hz. Interpolation must be strictly read-only over previous/current tick snapshots and optionally toggleable back to tick-stepped classic presentation. Close with verified frame-pacing measurements and zero lockstep sync divergence against non-interpolated clients.
- [ ] **ENG-03 — P1, implementation and qualification: modern GPU rendering backend and shader pipeline.**
  Extend `OpenRA.Platforms.Default` / `OpenRA.Game.Graphics` with the modern rendering infrastructure required for high-DPI Classic scaling, post-processing, and the optional 3D renderer (`R3D-*`): depth/multisampled offscreen render targets, uniform buffers, instanced mesh/voxel rendering, shader hot-reload diagnostics, and an explicit evaluation/decision on OpenGL 4.x core vs. Vulkan backend support across Windows, Linux, and macOS. Close when Classic rendering shows zero regressions and the backend passes GPU capability/lifecycle tests on NVIDIA, AMD, and Intel drivers.
- [ ] **ENG-04 — P2, implementation and qualification: save-game reliability and cross-version compatibility.**
  Qualify saving and loading across long skirmish matches and multi-stage campaigns (including mid-combat, active superweapons, Mind Control links, Chronoshift/Iron Curtain timers, and garrisoned buildings). Ensure corrupt or incompatible saves fail cleanly with recovery back to menus rather than crashing, and establish versioned save compatibility tests for 1.x upgrades.
