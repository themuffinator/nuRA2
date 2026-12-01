# Release Completion Ledger

This ledger tracks candidate readiness for the next upcoming **nuRA2** release. It is a release record, not a second development backlog — all tasks and acceptance criteria live in the [development roadmap](roadmap.md).

## Next candidate: `0.1.0` (Bootstrap Alpha — planned, not yet cut)

| Gate | Status | Notes |
| --- | --- | --- |
| Clean `.NET 10` build on Windows x64 and Linux x64 | Ready on Windows; CI configured for Windows & Ubuntu | `nuRA2.slnx` builds with `0` errors / `0` warnings locally on Windows x64 |
| `OpenRA.Test` unit suite passing | Passing (`509 / 511`, 2 upstream skipped) | Verified 1 December 2026 |
| `OpenRA.Utility` static interface checks passing | Passing | Both `--check-explicit-interfaces` and `--check-conditional-trait-interface-overrides` clean |
| `ra2 --check-yaml` clean (`ENG-01`) | Open | 26 legacy map binary loads and 795 Fluent-key warnings remain to resolve |
| Retail asset auto-discovery (`GOV-02`) | Open | Manual junction to `.home/Content/ra2/` required until `GOV-02` lands |
| Roadmap & documentation contract checks | Passing | `roadmap_index_contract.py` and `docs_link_integrity.py` green |
| Curated player release notes (`docs/dev/releases/v0.1.0.md`) | Pending | Will be drafted from `releases/unreleased.md` once `0.1.0` scope locks |
