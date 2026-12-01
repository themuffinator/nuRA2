# Contributing to nuRA2

Thank you for your interest in helping build **nuRA2** — a modern, open-source *Command & Conquer: Red Alert 2* and *Yuri's Revenge* experience with seamless Classic and optional full 3D presentation. Bug reports, parity reports, testing feedback, documentation improvements, and code contributions are all welcome.

---

## Table of Contents

- [Code of Conduct](#code-of-conduct)
- [How to Contribute](#how-to-contribute)
  - [Reporting Bugs](#reporting-bugs)
  - [Reporting Original Game Parity Issues](#reporting-original-game-parity-issues)
  - [Suggesting Features or Improvements](#suggesting-features-or-improvements)
  - [Contributing Code](#contributing-code)
- [Development Workflow](#development-workflow)
  - [Prerequisites](#prerequisites)
  - [Building and Testing](#building-and-testing)
  - [Before Submitting a Pull Request](#before-submitting-a-pull-request)
- [Style and Conventions](#style-and-conventions)
- [Licensing and Attribution](#licensing-and-attribution)
- [Getting Help](#getting-help)

---

## Code of Conduct

This project is governed by our [Code of Conduct](CODE_OF_CONDUCT.md). By participating, you are expected to uphold it.

---

## How to Contribute

### Reporting Bugs

Before opening a new issue, please search [existing issues](https://github.com/themuffinator/nuRA2/issues) to avoid duplicates.

[Open an issue](https://github.com/themuffinator/nuRA2/issues/new/choose) using the matching form:

- **Bug report**: something looks, sounds, or behaves wrong in gameplay, menus, 3D/Classic rendering, audio, or multiplayer.
- **Crash or won't start**: nuRA2 closes, freezes, or fails to initialize.
- **Original game parity report**: a unit, building, weapon, superweapon, AI behavior, or campaign trigger differs from original Red Alert 2 or Yuri's Revenge.
- **Idea or feature request**: suggestions for QoL, 3D presentation, modding, or multiplayer features.
- **Building, tools, or modding**: source builds, `OpenRA.Utility`, map import, or asset pipeline tooling.

What helps most:

- **Exact version / commit hash** and operating system.
- **Logs** from your support directory (`.home/Logs/` when running from source: `exception.log`, `debug.log`, `graphics.log`).
- **Map, game mode, presentation mode (Classic vs. 3D), and steps to reproduce** (replays `.orarep` are especially valuable).

### Reporting Original Game Parity Issues

nuRA2 aims to deliver full functional parity with retail *Red Alert 2* (v1.006) and *Yuri's Revenge* (v1.001) while keeping modern QoL improvements. When reporting a parity gap:

- Specify whether it applies to **Red Alert 2**, **Yuri's Revenge**, or both.
- Describe the exact behavior in the original game versus nuRA2.
- Note whether the behavior is a deliberate QoL improvement or an unintended discrepancy.

### Suggesting Features or Improvements

Use the **Idea or feature request** form. Proposals that preserve deterministic simulation, keep Classic mode intact, and work across both Classic and 3D views are easiest to adopt.

### Contributing Code

1. Fork the repository and create a topic branch for your change.
2. Make focused commits with clear messages.
3. Follow the [Development Workflow](#development-workflow) and [Style and Conventions](#style-and-conventions) below.
4. Open a pull request referencing any related issue or roadmap task ID.

---

## Development Workflow

Use the [development roadmap](../docs/dev/roadmap.md) as the single active plan. Relate work to its stable task IDs and update scope, checkpoints, and evidence in `docs/dev/roadmap/<category>.md`, keeping `docs/dev/roadmap.md` and `docs/dev/roadmap/version-1.md` in step. Do not create competing plans or TODO backlogs.

### Prerequisites

See [BUILDING.md](../BUILDING.md) for full platform setup. In short:

- **.NET 10 SDK** (Windows x64/ARM64, Linux x64/ARM64, or macOS)
- **Python 3.10+** (for repository contract and documentation checks)
- A legally owned copy of *Command & Conquer: Red Alert 2* (and *Yuri's Revenge* for expansion testing) for runtime validation.

### Building and Testing

On Windows:

```powershell
powershell -ExecutionPolicy Bypass -File make.ps1 all
powershell -ExecutionPolicy Bypass -File make.ps1 tests
powershell -ExecutionPolicy Bypass -File make.ps1 check
powershell -ExecutionPolicy Bypass -File make.ps1 docs
```

On Linux / macOS:

```bash
make all
make tests
make check
make docs
```

### Before Submitting a Pull Request

- Confirm `nuRA2.slnx` builds cleanly in both Release and Debug configurations.
- Run `make tests`, `make check`, and `make docs` (`roadmap_index_contract.py` and `docs_link_integrity.py`).
- For gameplay, UI, or rendering changes, launch the game and verify inside an actual match/mission — main-menu startup alone is not sufficient.
- Check `.home/Logs/` for new exceptions or warnings.
- Update documentation and `docs/dev/releases/unreleased.md` for user-visible changes.

---

## Style and Conventions

- Follow `.editorconfig`, StyleCop, and Roslynator rules across all C# code.
- Never introduce non-deterministic state into simulation code; keep visual interpolation, 3D rendering, and camera effects strictly on the presentation side.
- Prefer Fluent `.ftl` keys for user-facing strings instead of hardcoded UI text.
- Never commit copyrighted retail game files (`.mix`, `.bag`, `.idx`, `.bik`, etc.) or proprietary code.
- Keep `CONTRIBUTORS.md` and `docs/dev/source-provenance.md` accurate when adopting external work.

---

## Licensing and Attribution

All nuRA2 source code, mod definitions, shaders, and scripts are licensed under the [GNU General Public License v3.0](../LICENSE). See [LICENSING.md](../LICENSING.md) for component boundaries and retail asset rules.

---

## Getting Help

- [Discord](https://discord.gg/T32mFejwR4) — DarkMatter Productions community server.
- [Issue tracker](https://github.com/themuffinator/nuRA2/issues) — bug reports, parity issues, and feature discussion.
- [Website](https://www.darkmatter-quake.com) — project news and updates.
