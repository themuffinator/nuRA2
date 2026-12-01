# Governance and retail baseline

> **Development status:** Pre-release bootstrap (`0.1.0-dev`). See [release status](../../user/release-status.md).

Part of the [nuRA2 development roadmap](../roadmap.md), which carries the summary and open-task list. This document holds the full checkpoints, acceptance conditions, and dated evidence; update both together as [maintaining the roadmap](maintaining.md) describes.

## GOV completion checkpoints

**Estimate: 35%; 1/3 tasks closed.** Repository bootstrap and `.NET 10` unification are verified; automatic retail discovery and automated regression/determinism harnesses remain open.

| Task / state | Completed points and evidence | Remaining completion subpoints |
| --- | --- | --- |
| GOV-01 — Closed | Unified OpenRA `bleed` (`b70cab2`) + `OpenRA/ra2` (`61e24e3`) into `nuRA2.slnx`; `0` build warnings/errors; `509 / 511` unit tests passing; static interface checks passing; GPL v3.0 licensing, provenance, CI, and roadmap contracts in place (1 December 2026). | Maintain provenance and contract hygiene as upstream or first-party changes land. |
| GOV-02 — Not started | Local retail RA2 + Yuri's Revenge inventory inspected at `E:\Games\RA2` and documented in [Retail Assets](../../user/retail-assets.md). | Implement `mods/ra2-content/` onboarding, automatic install detection (Steam, EA App, The First Decade, custom folders), and non-destructive read-only mounting/checksum reporting. |
| GOV-03 — Not started | `OpenRA.Test`, `roadmap_index_contract.py`, and `docs_link_integrity.py` run in CI. | Add headless skirmish smoke tests, Classic-vs-3D sync-hash determinism checks, map-load sweeps, and visual capture baselines. |

## GOV task evidence and acceptance

- [x] **GOV-01 — P0, implementation and qualification: repository bootstrap and provenance baseline.**
  Import OpenRA `bleed` core and `OpenRA/ra2` into one unified `.NET 10` solution (`nuRA2.slnx`), adapt `OpenRA.Mods.RA2` to compile cleanly, establish GPL v3.0 licensing, `AGENTS.md`, `BUILDING.md`, `TECHNICAL.md`, `source-provenance.md`, CI workflow, and automated roadmap/docs contract checks. Close when the full solution builds cleanly, `OpenRA.Test` and `OpenRA.Utility` static checks pass, and `roadmap_index_contract.py` + `docs_link_integrity.py` pass with zero retail assets tracked.
  Completed, 1 December 2026: `dotnet build nuRA2.slnx -c Release` succeeds with `0` warnings and `0` errors on Windows x64; `OpenRA.Test` passes (`509` passed, `2` upstream skipped, `0` failed); `--check-explicit-interfaces` and `--check-conditional-trait-interface-overrides` pass; provenance recorded in [source-provenance.md](../source-provenance.md).
- [ ] **GOV-02 — P0, implementation and qualification: retail asset audit and automatic installation discovery.**
  Create `mods/ra2-content/` and switch `mods/ra2/mod.yaml` to `ContentInstallerFileSystem` with automatic detection for Steam (*The Ultimate Collection*), EA App/Origin, *The First Decade*, original disc installs, and user-selected directories (such as `E:\Games\RA2`). Support mounting retail `.mix` archives read-only without forcing multi-gigabyte duplication where practical, clearly distinguish required RA2 files vs. optional Yuri's Revenge and music/FMV packages, and verify clean error messaging when files are absent or corrupt. Close when a fresh install discovers both RA2 and Yuri's Revenge automatically on Windows and Linux (Steam/Proton) and passes unit/smoke checks.
- [ ] **GOV-03 — P0, implementation and qualification: automated regression, determinism, and visual verification harness.**
  Build repeatable test harnesses under `tools/tests/` and `OpenRA.Test/` covering: (1) headless AI-vs-AI skirmish soak verifying zero exceptions and identical sync hashes across repeated runs; (2) Classic vs. 3D lockstep sync-hash equality check once `R3D-01` lands; (3) system map load verification; and (4) deterministic visual frame capture for rendering regressions. Close when all harnesses execute reproducibly against stable `.install/` or `bin/` paths with isolated `.tmp/<task>/` support directories.
