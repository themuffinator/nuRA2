# Getting Started with nuRA2

> **Development status:** nuRA2 is currently in pre-release development (`0.1.0-dev`). Pre-built installers are not yet published; see [release status](release-status.md).

## What you need

1. **A legally owned copy of *Command & Conquer: Red Alert 2*** (and *Yuri's Revenge* for expansion support) from Steam, the EA App, *The Ultimate Collection*, *The First Decade*, or original discs.
2. **A built copy of nuRA2** (see [BUILDING.md](../../BUILDING.md) while in pre-release).

## Setting up your retail game files

nuRA2 automatically detects existing retail installations read-only (without copying gigabytes of data) in this order:

1. `NURA2_RETAIL_DIR` or `RA2_PATH` environment variable (if set)
2. `.home/Content/ra2/` (or your SupportDir `Content/ra2` folder)
3. Steam (*Command & Conquer Red Alert 2 and Yuri's Revenge*, AppID `2229850`)
4. Windows Registry entries for EA App / Origin (*The Ultimate Collection*), *The First Decade*, and retail disc installs
5. Common local folders (such as `C:\Games\RA2`, `D:\Games\RA2`, `E:\Games\RA2`)

If no valid installation is detected, nuRA2 opens the **Content Installer** (`ra2-content`) so you can install from Steam, EA App, *The First Decade*, or original discs. See [Retail Assets](retail-assets.md) for the exact file list and validation details.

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
