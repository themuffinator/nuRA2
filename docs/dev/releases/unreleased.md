# Unreleased Changes (`0.1.0-dev`)

Changes accumulated on `main` since repository bootstrap (1 December 2026). Player-facing summaries here are promoted into `docs/dev/releases/vX.Y.Z.md` before cutting a release.

## Highlights

- **Unified `.NET 10` repository bootstrap:** Combined the modern OpenRA `bleed` engine (`b70cab2`) with the OpenRA Red Alert 2 mod (`61e24e3`) in a single in-tree solution (`nuRA2.slnx`), updated `OpenRA.Mods.RA2` to C# 13 / `.NET 10`, and migrated `mods/ra2/` definitions via `--update-mod`.
- **Developer workflow & governance:** Added Windows/Linux/macOS build and launch scripts (`make.ps1`, `Makefile`, `launch-game.*`, `utility.*`), VS Code build/launch configs, GitHub issue templates and CI validation workflow, licensing/provenance records, player/developer documentation, and the contract-checked [development roadmap](../roadmap.md).
