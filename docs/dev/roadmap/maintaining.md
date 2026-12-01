# Maintaining the roadmap

> **Development status:** This document governs nuRA2's active development plan (`0.1.0-dev`). See [release status](../../user/release-status.md).

Rules for keeping the [nuRA2 development roadmap](../roadmap.md) accurate and synchronized.

## Layout

- [`roadmap.md`](../roadmap.md) is the brief index: progress overview, category table, delivery sequence, 1.0 gate summary, and per category a short status, one line per open task, and the closed task IDs. Keep it brief; detailed evidence and acceptance criteria belong in the category documents.
- Each category document in `docs/dev/roadmap/` holds completion checkpoints, task checkboxes (`- [ ] **ID — Priority, kind: title.**`), acceptance conditions, and dated evidence. Record progress there.
- When a task opens, closes, is added, or is renamed, update its category document, its index line in `roadmap.md`, the dashboard counts, and its placement in [`version-1.md`](version-1.md) together. Run `python tools/tests/roadmap_index_contract.py` to verify they agree.
- Never create competing plans or parallel TODO backlogs. Extend stable task IDs and acceptance gates here instead.

## Priorities and task types

- **P0** establishes safety, retail asset integrity, clean baselines, and verification harnesses.
- **P1** closes functional parity and core product gaps (Classic RA2, Yuri's Revenge, campaigns, QoL, audio/FMVs, and optional full 3D).
- **P2** completes broader polish, tools, packaging, and secondary modes.
- **P3** is optional expansion or deferred ambition, never a release promise.
- Task kinds: **implementation** (code/assets missing), **integration** (components exist but are not wired into production), **qualification** (implementation exists but needs verification evidence), **decision** (scope/architecture must be settled first).

## Completion estimates

Completion estimates are engineering judgments of progress toward each category's stated scope (implementation + integration + qualification), accurate to roughly **±10 percentage points**. Do not average them into a single project percentage. Credit working verified paths; retain substantial remaining scope for unverified parity, full playthroughs, 3D rendering quality, and cross-platform signoff. The task closure column (`X / Y`) is exact.

## Evidence discipline

- Keep task IDs stable. Record commits, commands, tested platforms, and remaining limitations before closing a task.
- A unit test or headless `--check-yaml` pass proves only its declared scope — it cannot substitute for in-game skirmish/campaign playthroughs, Classic-vs-3D visual checks, or multiplayer lockstep verification.
- Keep `docs/dev/release-completion.md` and `docs/dev/releases/unreleased.md` updated as user-visible work lands.
