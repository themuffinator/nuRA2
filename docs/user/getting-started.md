# Getting Started with nuRA2

> **Development status:** nuRA2 is currently in pre-release development (`0.1.0-dev`). Pre-built installers are not yet published; see [release status](release-status.md).

## What you need

1. **A legally owned copy of *Command & Conquer: Red Alert 2*** (and *Yuri's Revenge* for expansion support) from Steam, the EA App, *The Ultimate Collection*, *The First Decade*, or original discs.
2. **A built copy of nuRA2** (see [BUILDING.md](../../BUILDING.md) while in pre-release).

## Setting up your retail game files

Until automatic Steam/EA App/folder discovery (`GOV-02`) is complete, place or link your retail `.mix` archives into the workspace support directory:

- Default local dev content path: `<repo>/.home/Content/ra2/`
- Required base Red Alert 2 files: `ra2.mix`, `language.mix` (or `langmd.mix`), `multi.mix`, and optionally `theme.mix` for music.
- Yuri's Revenge files (used as expansion support lands under `YR-01`): `ra2md.mix`, `langmd.mix`, `multimd.mix`, `thememd.mix`, `movmd03.mix`, `expandmd*.mix`.

On Windows, you can create a directory junction or symbolic links to your existing install folder without duplicating gigabytes of data — see [Retail Assets](retail-assets.md) for the exact file list and commands.

## First launch

- **Windows:** run `launch-game.cmd` from the repository root (or use the `Launch nuRA2 (Red Alert 2)` launch configuration in VS Code).
- **Linux / macOS:** run `./launch-game.sh` from the repository root.

## Logs and reporting a problem

When launched from the repository scripts, nuRA2 writes all logs, settings, replays, and saves inside `.home/` in the repository folder:

- `.home/Logs/exception.log` — crash stack traces
- `.home/Logs/debug.log` — engine and mod startup messages
- `.home/Logs/graphics.log` — GPU, OpenGL, and shader diagnostics
- `.home/Logs/perf.log` — frame and tick timing warnings

If something breaks, open an [issue](https://github.com/themuffinator/nuRA2/issues/new/choose) and attach the relevant log files.
