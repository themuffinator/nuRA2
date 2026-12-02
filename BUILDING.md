# Building nuRA2 from Source

This guide covers building, testing, and running **nuRA2** from source on Windows, Linux, and macOS.

## Prerequisites

- **Git** (2.30+ recommended)
- **.NET 10 SDK** (`dotnet --version` should report `10.0.x`)
- **Python 3.10+** (for running roadmap and documentation contract checks)
- **Retail game data** (runtime only — not required to compile or run unit tests): a legally owned copy of *Command & Conquer: Red Alert 2* (and *Yuri's Revenge* for expansion features). See [Retail Assets](docs/user/retail-assets.md).

### Platform runtime notes

- **Windows:** Windows 10/11 x64 (or ARM64) with OpenGL-capable graphics drivers. Native runtime dependencies (SDL2, OpenAL Soft, FreeType, Lua) are restored automatically through NuGet packages.
- **Linux:** Modern 64-bit distribution (e.g., Ubuntu 24.04+) with OpenGL drivers, SDL2/OpenAL system audio/video support, and `make`.
- **macOS:** macOS 13+ on Apple Silicon (`osx-arm64`) or Intel (`osx-x64`) with `.NET 10 SDK`.

## Quick build

### Windows (PowerShell or Command Prompt)

```powershell
# Build Release (engine, server, utility, unit tests, and OpenRA.Mods.RA2)
powershell -ExecutionPolicy Bypass -File make.ps1 all

# Or via batch wrapper
.\make.cmd all
```

For a Debug build with Roslynator and StyleCop analyzers enabled:

```powershell
powershell -ExecutionPolicy Bypass -File make.ps1 all CONFIGURATION=Debug
```

### Linux and macOS

```bash
make all
# Debug build with analyzers:
make all CONFIGURATION=Debug
```

### Direct `dotnet` CLI

```bash
dotnet build nuRA2.slnx -c Release --nologo -p:TargetPlatform=win-x64
# Use linux-x64 or osx-arm64 on Linux/macOS
```

Compiled assemblies and native runtime libraries are written to `bin/`.

## Running tests and validation checks

### Windows

```powershell
# .NET unit test suite (OpenRA.Test)
powershell -ExecutionPolicy Bypass -File make.ps1 tests

# Debug build + OpenRA explicit-interface & conditional-trait static checks
powershell -ExecutionPolicy Bypass -File make.ps1 check

# RA2 MiniYAML check
powershell -ExecutionPolicy Bypass -File make.ps1 test

# Roadmap contract and documentation link integrity checks
powershell -ExecutionPolicy Bypass -File make.ps1 docs
```

### Linux and macOS

```bash
make tests
make check
make test
make docs
```

## Launching locally

nuRA2 uses a workspace-local `.home/` directory (`Engine.SupportDir`) when launched from the repository scripts so development settings, logs, replays, and content links stay isolated from user-global OpenRA folders.

### Windows

```cmd
launch-game.cmd
```

### Linux and macOS

```bash
./launch-game.sh
```

### Dedicated server

```cmd
launch-dedicated.cmd Server.Name="nuRA2 Local"
```

### Utility CLI

```cmd
utility.cmd ra2 --check-yaml
```

## VS Code workflow

Workspace build tasks and direct launch configurations are provided in `.vscode/tasks.json` and `.vscode/launch.json`:

- **Build:** `Ctrl+Shift+B` runs `Build nuRA2 (Release)` (`make.ps1 all`).
- **Launch:** Select `Launch nuRA2 (Red Alert 2)` or `Launch nuRA2 (Yuri's Revenge)` (or the matching dedicated server configuration) in the Run and Debug panel. Launch configurations intentionally omit `preLaunchTask` so launching is always direct; build first when code has changed.

## Cleaning build artifacts

```powershell
powershell -ExecutionPolicy Bypass -File make.ps1 clean
```

Or on Linux/macOS:

```bash
make clean
```

## Troubleshooting

- **Preview .NET 10 SDK message (`NETSDK1057`):** Informational notice from the .NET SDK when using a preview toolchain; does not indicate a build failure.
- **Missing retail files at runtime:** See [Retail Assets](docs/user/retail-assets.md) for how to expose your installed `.mix` and `.bag` archives to `.home/Content/ra2/`.
- **Logs:** Runtime logs are written to `.home/Logs/` (`exception.log`, `debug.log`, `graphics.log`, `perf.log`).
