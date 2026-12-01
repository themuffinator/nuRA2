# Release Status

**nuRA2 has no published release yet.** The repository is currently at **`0.1.0-dev` (pre-release bootstrap)** on `main`.

## What exists today

- A unified `.NET 10` repository containing the modern OpenRA `bleed` engine (`OpenRA.Game`, `OpenRA.Mods.Common`, `OpenRA.Mods.Cnc`, `OpenRA.Server`, `OpenRA.Utility`, `OpenRA.Test`) and the adapted `OpenRA.Mods.RA2` module (`mods/ra2/`).
- Clean compilation across all engine and RA2 projects (`0` errors, `0` warnings) and a passing OpenRA unit test suite (`509` passed) plus static interface checks.
- Governance, licensing, CI validation, and the complete [development roadmap](../dev/roadmap.md) with automated contract verification.

## What is still in progress

- Finishing migration of the inherited RA2 skirmish maps (`ENG-01`) and automatic retail install discovery (`GOV-02`).
- Complete Red Alert 2 parity (`RA2-*`), Yuri's Revenge expansion support (`YR-*`), campaigns (`CAMP-*`), Bink FMV playback (`AV-02`), and the optional full 3D rendition (`R3D-*`).

## Tracking progress

- [Development Roadmap](../dev/roadmap.md) — active milestones, categories, and task status.
- [The Road to 1.0](../dev/roadmap/version-1.md) — proposed 1.0 gate and version numbering policy.
- [Unreleased Changes](../dev/releases/unreleased.md) — running log of user-visible changes since bootstrap.
