# Release qualification

> **Development status:** Pre-release bootstrap (`0.1.0-dev`). See [release status](../../user/release-status.md).

Part of the [nuRA2 development roadmap](../roadmap.md). This document holds checkpoints, acceptance conditions, and evidence for `REL-01` and `REL-02`.

## REL completion checkpoints

**Estimate: 0%; 0/2 tasks closed.** Pre-release bootstrap is active; release qualification procedures will be exercised before cutting the first public alpha and again for every release candidate toward 1.0.

| Task / state | Completed points and evidence | Remaining completion subpoints |
| --- | --- | --- |
| REL-01 — Not started | Candidate ledger created in [release-completion.md](../release-completion.md). | Run an exact-package verification matrix (build, unit tests, `--check-yaml`, static interface checks, headless skirmish soak, Classic-vs-3D sync check, retail asset detection, zero copyrighted files check) against frozen release candidates. |
| REL-02 — Not started | Curated release-notes template established in [releases/unreleased.md](../releases/unreleased.md). | Complete human playtest, visual/audio review across Classic and 3D modes, curated player release notes (`docs/dev/releases/vX.Y.Z.md`), and honest support-tier promotion records. |

## REL task evidence and acceptance

- [ ] **REL-01 — P1, qualification: exact-package automated qualification matrix.**
  Before any tagged release, qualify the exact staged package (`.install/` or packaged archive — never only raw developer build output) against the full automated test matrix: `OpenRA.Test`, static interface checks, `ra2 --check-yaml` (`0` errors), roadmap/docs contract checks, automated retail asset detection, headless skirmish/replay determinism, and package-contents audit confirming zero retail Westwood/EA assets are shipped.
- [ ] **REL-02 — P1, qualification: human playtest, visual/audio review, and release promotion record.**
  Record human playtesting across the release's declared scope (skirmish, campaigns, multiplayer Classic-vs-3D cross-play, audio/FMV listening & viewing pass), publish benefit-first curated release notes in `docs/dev/releases/vX.Y.Z.md`, and label any preview or experimental features truthfully in both the release notes and `README.md`.
