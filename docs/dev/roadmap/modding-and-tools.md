# Modding and map tools

> **Development status:** Pre-release bootstrap (`0.1.0-dev`). See [release status](../../user/release-status.md).

Part of the [nuRA2 development roadmap](../roadmap.md). This document holds checkpoints, acceptance conditions, and evidence for `TOOL-01` and `TOOL-02`.

## TOOL completion checkpoints

**Estimate: 15%; 0/2 tasks closed.** `ImportRA2MapCommand` and OpenRA's built-in Map Editor compile in-tree with original GPL v3.0 RA2 editor icons (`mods/ra2/uibits/editor-icons.png`); full RA2 & Yuri's Revenge `.map`/`.mpr`/`.yrm` import/export parity and the community modding SDK remain open.

| Task / state | Completed points and evidence | Remaining completion subpoints |
| --- | --- | --- |
| TOOL-01 — Partial | `ImportRA2MapCommand.cs` updated for `.NET 10` OpenRA `bleed` with `[Map]` validation, cordon padding, and out-of-bounds filtering; authored original GPL v3.0 `mods/ra2/uibits/editor-icons.png` (11 toolbar icons) and wired `editor:` in `mods/ra2/chrome.yaml` (2 December 2026); added `IMapPackageProvider`, `CsfFile`, `PktMapCatalog`, thread-safe `RA2MapConverter` (with lazy minimap preview rendering and fixed `LampActors` YAML casing), `MixFile` hash-lookup fallback, and `RA2RetailMapProvider` directly mounting `62` official *Red Alert 2* (`multi.mix`) and `151` official *Yuri's Revenge* (`multimd.mix`, including *Bay of Pigs*) skirmish maps at runtime across all theaters with deterministic multiplayer UIDs (`RA2RetailMapLoadingTest`, 3 December 2026). | Extend Map Editor export to `.map`/`.mpr`/`.yrm` and complete campaign trigger/waypoint/script authoring parity. |
| TOOL-02 — Not started | OpenRA's MiniYAML rules, sequence, and content package layering exist in-tree. | Specify and test a declarative gameplay mod and sprite/voxel/audio asset-override format with validation CLI tools in `OpenRA.Utility`. |

## TOOL task evidence and acceptance

- [ ] **TOOL-01 — P1, implementation and qualification: Map Editor and Westwood `.map`/`.mpr`/`.yrm` import and export parity.**
  Upgrade `ImportRA2MapCommand` and the in-game Map Editor to cleanly import official and community *Red Alert 2* (`.mpr`/`.map`) and *Yuri's Revenge* (`.yrm`/`.map`) maps across all six theaters, preserving terrain heights, ramps, bridges, ore/gem fields, ambient lighting, civilian structures, waypoints, and spawn points.
- [ ] **TOOL-02 — P2, implementation and qualification: community modding and asset-override SDK.**
  Publish a clean, documented mod and replacement asset-pack specification (MiniYAML rule/weapon/unit overrides, `.shp`/`.vxl`/`.hva`/palette assets, Fluent localization, and audio overrides) that layers cleanly over retail assets without modifying retail `.mix` files. Add `OpenRA.Utility` validation commands so creators can lint and package mods reproducibly.
