# Release Completion Ledger

This ledger tracks candidate readiness for the next upcoming **nuRA2** release. It is a release record, not a second development backlog — all tasks and acceptance criteria live in the [development roadmap](roadmap.md).

## Next candidate: `0.1.0` (Bootstrap Alpha — planned, not yet cut)

| Gate | Status | Notes |
| --- | --- | --- |
| Clean `.NET 10` build on Windows x64 and Linux x64 | Ready on Windows; CI configured for Windows & Ubuntu | `nuRA2.slnx` builds with `0` errors / `0` warnings locally on Windows x64 |
| `OpenRA.Test` unit suite passing | Passing (`575 / 577`, 2 upstream skipped) | Includes `RetailInstallLocatorTest`, `AudioBagLoaderTest`, `MergedStreamTest`, `RA2ParityRulesTest`, `RA2EnvironmentParityTest`, and `RA2MechanicsTest` (2 December 2026) |
| `OpenRA.Utility` static interface checks passing | Passing | Both `--check-explicit-interfaces` and `--check-conditional-trait-interface-overrides` clean |
| `ra2 --check-yaml` clean (`ENG-01`) | Passing (`0` errors) | All 28 system maps and `ra2-content` pass `--check-yaml`; 793 Fluent-key warnings tracked in `UI-03` |
| Retail asset auto-discovery (`GOV-02`) | Partial (implemented) | `RetailInstallLocator`, `RA2FileSystemLoader`, `mods/ra2-content/`, and MIX header checks passing unit tests; live intact-retail qualification open |
| Roadmap & documentation contract checks | Passing | `roadmap_index_contract.py` and `docs_link_integrity.py` green |
| Curated player release notes (`docs/dev/releases/v0.1.0.md`) | Pending | Will be drafted from `releases/unreleased.md` once `0.1.0` scope locks |
