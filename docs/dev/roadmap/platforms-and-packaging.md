# Platforms and packaging

> **Development status:** Pre-release bootstrap (`0.1.0-dev`). See [release status](../../user/release-status.md).

Part of the [nuRA2 development roadmap](../roadmap.md). This document holds checkpoints, acceptance conditions, and evidence for `PLAT-01` and `PLAT-02`.

## PLAT completion checkpoints

**Estimate: 20%; 0/2 tasks closed.** Windows x64 builds with `0` warnings/errors under `Debug -warnaserror` and `Release` and passes `640 / 642` tests locally; cross-platform build scripts (`Makefile`, `make.ps1`, `Directory.Build.props`, executable `.sh` launchers) and GitHub Actions CI are configured for Windows x64, Ubuntu 24.04 x64, and macOS (`osx-arm64`). Verified Linux/macOS runtime testing and release packaging remain open.

| Task / state | Completed points and evidence | Remaining completion subpoints |
| --- | --- | --- |
| PLAT-01 — Partial | Windows x64 local `Debug -warnaserror` + `Release` builds (`0` warnings/errors) and `OpenRA.Test` (`640 / 642`) verified; hardened cross-platform `Makefile`/`make.ps1`/`Directory.Build.props`/executable `.sh` launchers and expanded `.github/workflows/commit-validation.yml` to Windows x64, Ubuntu 24.04 x64, and `macos-15` (`osx-arm64`) (1–2 December 2026). | Verify CI green across all 3 OS runners on GitHub and record real desktop runtime smoke runs (Classic & 3D) on Windows, Linux, and macOS. |
| PLAT-02 — Not started | `.install/` staging convention defined in `AGENTS.md`. | Build reproducible staging and release packaging scripts producing self-contained Windows (ZIP/installer), Linux (AppImage/tar.gz), and macOS (`.app`/DMG) packages with SHA-256 manifests. |

## PLAT task evidence and acceptance

- [ ] **PLAT-01 — P1, qualification: cross-platform desktop build and runtime verification (Windows, Linux, macOS).**
  Keep Windows x64, Linux x64, and macOS (`osx-arm64` / `osx-x64`) building and passing unit/static/YAML tests in CI, and verify real desktop gameplay launches (rendering, OpenAL audio, input, retail `.mix` loading, and `.bik` video playback) on all three operating systems.
- [ ] **PLAT-02 — P2, implementation and qualification: release packaging, installers, AppImage/DMG bundles, and `.install/` staging.**
  Implement deterministic staging into `.install/` and automated release packaging for Windows x64 (portable ZIP + installer), Linux x64 (AppImage + archive), and macOS (`.app` bundle / DMG), with checksums, licence/credits notices included, zero retail game files bundled, and clean upgrade paths preserving user saves, settings, and replays.
