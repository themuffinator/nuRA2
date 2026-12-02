# Source Layout and Naming Conventions

This document defines where code, assets, documentation, tests, and build artifacts live in **nuRA2**.

## Top-level directories

| Directory | Purpose |
| --- | --- |
| `OpenRA.Game/` | Core RTS engine: simulation loop, networking, filesystem, audio/video interfaces, UI widget framework, and renderer front-end |
| `OpenRA.Platforms.Default/` | Cross-platform desktop backend (SDL2 windowing/input, OpenGL/modern GPU device, OpenAL audio) |
| `OpenRA.Launcher/` | Cross-platform managed game entry point |
| `OpenRA.WindowsLauncher/` | Native Windows launcher shim |
| `OpenRA.Server/` | Standalone dedicated multiplayer server |
| `OpenRA.Utility/` | Command-line utility for YAML validation, static interface checks, map import, and asset diagnostics |
| `OpenRA.Test/` | Automated NUnit test suite for engine and game logic |
| `OpenRA.Mods.Common/` | Shared RTS traits, activities, widgets, AI modules, and map editor |
| `OpenRA.Mods.Cnc/` | Westwood C&C archive/media loaders (`.mix`, `.shp`, `.vxl`, `.hva`, `.tmp`, `.aud`, `.vqa`) and C&C traits |
| `OpenRA.Mods.RA2/` | Red Alert 2 & Yuri's Revenge C# traits, projectiles, renderables, `AudioBagLoader`, map importer, and YR runtime logic |
| `glsl/` | Engine shader programs (2D sprite, voxel, and post-processing passes) |
| `mods/common/` | Shared UI layouts, fonts, cursors, hotkeys, and Fluent localization bundles |
| `mods/common-content/` | Shared content-installer UI assets |
| `mods/all/` | Meta-mod registering all assemblies for cross-assembly static checks |
| `mods/ra2/` | Base Red Alert 2 MiniYAML rules, weapons, sequences, tilesets, chrome, maps, and Fluent localization (`languages/`) |
| `mods/yr/` | Hidden companion Yuri's Revenge overlay manifest (`mod.yaml`), Yuri/YR rules, weapons, sequences, Desert/Lunar/New Urban tilesets, Yuri emblem/flag/radar chrome overrides (`chrome.yaml`, `uibits/`), YR skirmish maps, and Fluent localization (`languages/`) |
| `mods/ra2-content/` | Retail Red Alert 2 & Yuri's Revenge onboarding content-installer definitions (`installer/`, `fluent/`) |
| `archive/` | Archived exploratory prototypes retained for future reference (not part of active build or roadmap) |
| `docs/user/` | End-user setup, retail asset, and gameplay guides |
| `docs/dev/` | Developer architecture, provenance, release notes, and the [development roadmap](roadmap.md) |
| `tools/tests/` | Python repository contract checks (`roadmap_index_contract.py`, `docs_link_integrity.py`, future validation harnesses) |
| `LICENSES/` | Retained upstream `AUTHORS`, `CREDITS`, and third-party licence notices |

## Ignored local directories (never committed)

- `bin/` and `*/obj/` — `.NET` build outputs and compiler intermediates.
- `.home/` — isolated local workspace `Engine.SupportDir` (settings, logs, replays, content junctions).
- `.install/` — release-style staged runtime package root for packaging validation.
- `.tmp/` — temporary scratch files, upstream comparison checkouts, and disposable test artifacts.
- `.private/` — local signing or release credentials.

## Naming conventions

- **C# source files:** Follow OpenRA's `.editorconfig`, StyleCop, and Roslynator conventions (PascalCase types/files, tab indentation, explicit interface implementation where required by `[RequireExplicitImplementation]`). Do not rename inherited OpenRA files unnecessarily.
- **YAML and Fluent files:** Lowercase hyphenated names (`allied-structures.yaml`, `soviet-vehicles.yaml`), tab indentation matching OpenRA MiniYAML conventions.
- **Documentation and scripts:** Lowercase hyphenated Markdown files (`docs/dev/source-layout.md`) and lowercase snake_case Python scripts (`tools/tests/roadmap_index_contract.py`).
