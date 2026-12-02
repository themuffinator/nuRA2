# Modding and map tools

> **Development status:** Pre-release bootstrap (`0.1.0-dev`). See [release status](../../user/release-status.md).

Part of the [nuRA2 development roadmap](../roadmap.md). This document holds checkpoints, acceptance conditions, and evidence for `TOOL-01` and `TOOL-02`.

## TOOL completion checkpoints

**Estimate: 15%; 0/2 tasks closed.** `ImportRA2MapCommand` and OpenRA's built-in Map Editor compile in-tree with original GPL v3.0 RA2 editor icons (`mods/ra2/uibits/editor-icons.png`); full RA2 & Yuri's Revenge `.map`/`.mpr`/`.yrm` import/export parity and the 3D PBR asset-pack SDK remain open.

| Task / state | Completed points and evidence | Remaining completion subpoints |
| --- | --- | --- |
| TOOL-01 — Partial | `ImportRA2MapCommand.cs` updated for `.NET 10` OpenRA `bleed` with `[Map]` validation, cordon padding, and out-of-bounds filtering; authored original GPL v3.0 `mods/ra2/uibits/editor-icons.png` (11 toolbar icons) and wired `editor:` in `mods/ra2/chrome.yaml` verified by unit tests (2 December 2026). | Extend map importer and Map Editor for all RA2 and YR theaters (including Lunar, Desert, New Urban), bridges, height cliffs, lighting, triggers/waypoints, and live 3D editor preview. |
| TOOL-02 — Not started | 3D asset override architecture outlined in [architecture-3d.md](../architecture-3d.md). | Specify and test a declarative glTF 2.0 / PBR 3D asset-pack and gameplay mod overlay format with validation CLI tools in `OpenRA.Utility`. |

## TOOL task evidence and acceptance

- [ ] **TOOL-01 — P1, implementation and qualification: Map Editor and Westwood `.map`/`.mpr`/`.yrm` import and export parity.**
  Upgrade `ImportRA2MapCommand` and the in-game Map Editor to cleanly import official and community *Red Alert 2* (`.mpr`/`.map`) and *Yuri's Revenge* (`.yrm`/`.map`) maps across all six theaters, preserving terrain heights, ramps, bridges, ore/gem fields, ambient lighting, civilian structures, waypoints, and spawn points. Support editing and previewing maps in both Classic and 3D views.
- [ ] **TOOL-02 — P2, implementation and qualification: community 3D PBR asset-pack and modding SDK.**
  Publish a clean, documented mod and 3D replacement asset-pack specification (glTF 2.0 / GLB meshes, PBR textures, team-color masks, animation state bindings, audio/YAML overrides) that layers cleanly over retail assets without modifying retail `.mix` files. Add `OpenRA.Utility` validation commands so creators can lint and package 3D asset packs reproducibly.
