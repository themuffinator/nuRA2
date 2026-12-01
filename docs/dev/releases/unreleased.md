# Unreleased Changes (`0.1.0-dev`)

Changes accumulated on `main` since repository bootstrap (1 December 2026). Player-facing summaries here are promoted into `docs/dev/releases/vX.Y.Z.md` before cutting a release.

## Highlights

- **Retail `audio.bag` PCM & `MergedStream` fix (`AV-01`):** Fixed a 64-bit `byteRate` WAV header overflow in `AudioBagLoader` that crashed UI click and PCM sounds on playback, and fixed `MergedStream` `Seek`/`Read` cross-boundary handling.
- **Automatic retail RA2 & Yuri's Revenge discovery (`GOV-02`):** Added read-only retail directory discovery (`NURA2_RETAIL_DIR`/`RA2_PATH`, `SupportDir`, Steam AppID `2229850`, EA App/Origin/The First Decade/Westwood registry keys, common paths) with MIX header corruption validation and the `mods/ra2-content/` onboarding installer.
- **All 28 RA2 system maps upgraded cleanly (`ENG-01`):** Restored uncorrupted raw `map.bin` blobs, fixed an OpenRA `Map.cs` event-ordering crash when sanitizing invalid tiles on height-enabled maps, and gated zero-error `ra2 --check-yaml` and `ra2-content --check-yaml` checks in CI.
- **Unified `.NET 10` repository bootstrap:** Combined the modern OpenRA `bleed` engine (`b70cab2`) with the OpenRA Red Alert 2 mod (`61e24e3`) in a single in-tree solution (`nuRA2.slnx`), updated `OpenRA.Mods.RA2` to C# 13 / `.NET 10`, and migrated `mods/ra2/` definitions via `--update-mod`.
- **Developer workflow & governance:** Added Windows/Linux/macOS build and launch scripts (`make.ps1`, `Makefile`, `launch-game.*`, `utility.*`), VS Code build/launch configs, GitHub issue templates and CI validation workflow, licensing/provenance records, player/developer documentation, and the contract-checked [development roadmap](../roadmap.md).
