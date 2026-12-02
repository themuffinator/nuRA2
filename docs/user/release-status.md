# Release Status

**nuRA2 has no published release yet.** The repository is currently at **`0.1.0-dev` (pre-release bootstrap)** on `main`.

## What exists today

- A unified `.NET 10` repository containing the modern OpenRA `bleed` engine (`OpenRA.Game`, `OpenRA.Mods.Common`, `OpenRA.Mods.Cnc`, `OpenRA.Server`, `OpenRA.Utility`, `OpenRA.Test`) and the adapted `OpenRA.Mods.RA2` module (`mods/ra2/`, `mods/ra2-content/`).
- Clean compilation across all 9 engine and RA2 projects (`0` errors, `0` warnings under both `Debug -warnaserror` and `Release`), `0` errors and `0` warnings in `ra2 --check-yaml` (all rules, sequences, chrome, hotkeys, tilesets, Fluent localization, and 28 bundled system maps), and a passing NUnit test & soak suite (`640` passed, `2` upstream skipped) plus static interface checks.
- Complete Classic Red Alert 2 parity (`RA2-01`–`RA2-04`: all 9 sub-factions, urban garrisoning, superweapons, theaters, bridges, crates, 7 skirmish modes, 12 lobby options, and Easy/Medium/Brutal AI) verified against intact local retail assets.
- Governance, licensing, cross-platform CI validation (Windows, Ubuntu, macOS), and the complete [development roadmap](../dev/roadmap.md) with automated contract verification.

## What is still in progress

- Cross-platform Linux/macOS retail discovery qualification (`GOV-02`, `PLAT-01`) and automated visual regression baselines (`GOV-03`).
- Yuri's Revenge expansion support (`YR-*`), campaigns (`CAMP-*`), authentic RA2/YR chrome & accessibility controls (`UI-*`), Bink FMV playback (`AV-02`), high-refresh/modern GPU upgrades (`ENG-02`/`ENG-03`), and the optional full 3D rendition (`R3D-*`).

## Tracking progress

- [Development Roadmap](../dev/roadmap.md) — active milestones, categories, and task status.
- [The Road to 1.0](../dev/roadmap/version-1.md) — proposed 1.0 gate and version numbering policy.
- [Unreleased Changes](../dev/releases/unreleased.md) — running log of user-visible changes since bootstrap.
