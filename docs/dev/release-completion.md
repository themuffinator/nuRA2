# Release Completion Ledger

This ledger tracks candidate readiness for the next upcoming **nuRA2** release. It is a release record, not a second development backlog — all tasks and acceptance criteria live in the [development roadmap](roadmap.md).

## Next candidate: `0.1.0` (Bootstrap Alpha — planned, not yet cut)

| Gate | Status | Notes |
| --- | --- | --- |
| Clean `.NET 10` build on Windows, Linux, and macOS | Ready on Windows; CI configured for Windows, Ubuntu, & macOS (`osx-arm64`) | `nuRA2.slnx` builds with `0` errors / `0` warnings in both `Debug -warnaserror` and `Release` locally on Windows x64 |
| `OpenRA.Test` unit & soak suite passing | Passing (`650 / 652`, 2 upstream skipped) | Includes `RetailInstallLocatorTest`, `AudioBagLoaderTest`, `MergedStreamTest`, `RA2ParityRulesTest`, `RA2EnvironmentParityTest`, `RA2MechanicsTest`, `RA2SkirmishAndAITest` (28-map sweep + 750-tick lockstep AI soak), `RA2Wave4RegressionTest`, `RA2EngineAndFormatRegressionTest`, and `BinkVideoTest` (all 142 retail RA2 & YR `.bik` movies) (2 December 2026) |
| `OpenRA.Utility` static interface checks passing | Passing | Both `--check-explicit-interfaces` and `--check-conditional-trait-interface-overrides` clean |
| `ra2 --check-yaml` clean (`ENG-01`, `UI-03`) | Passing (`0` errors, `0` warnings) | All rules, sequences, chrome, hotkeys, tilesets, 28 system maps, and `ra2-content` pass `--check-yaml` with `0` errors and `0` warnings |
| Retail asset auto-discovery (`GOV-02`) | Partial (Windows verified) | `RetailInstallLocator`, `RA2FileSystemLoader`, `mods/ra2-content/`, and `InstallerUtils` verified live against intact retail RA2 + YR (`0` missing sprites across `TEMPERATE`/`SNOW`/`URBAN`, zero-exception `south-pacific` live skirmish launch); Linux/macOS runtime qualification open |
| Roadmap & documentation contract checks | Passing | `roadmap_index_contract.py` and `docs_link_integrity.py` green |
| Curated player release notes (`docs/dev/releases/v0.1.0.md`) | Pending | Will be drafted from `releases/unreleased.md` once `0.1.0` scope locks |
