# Optional full 3D rendition

> **Development status:** Architectural blueprint recorded in [architecture-3d.md](../architecture-3d.md) (`0.1.0-dev`). See [release status](../../user/release-status.md).

Part of the [nuRA2 development roadmap](../roadmap.md). This document holds checkpoints, acceptance conditions, and evidence for `R3D-01` through `R3D-05`.

## R3D completion checkpoints

**Estimate: 0%; 0/5 tasks closed.** The architectural boundary ensuring zero simulation divergence between Classic and 3D presentation is documented in [architecture-3d.md](../architecture-3d.md); implementation begins after `ENG-02` and `ENG-03` establish interpolation and modern GPU rendering primitives.

| Task / state | Completed points and evidence | Remaining completion subpoints |
| --- | --- | --- |
| R3D-01 — Not started | Dual-presentation contract documented in [architecture-3d.md](../architecture-3d.md). | Implement presentation mode abstraction (`Classic` vs. `3D`), settings persistence, live/match-safe mode switching, and strict read-only simulation boundary checks. |
| R3D-02 — Not started | None yet. | Build 3D heightfield terrain mesh generator for all RA2/YR theaters, cliff/ramp geometry, 3D bridges, animated reflective water, directional shadow maps, and dynamic combat lighting. |
| R3D-03 — Not started | Retail `.vxl`/`.hva` loaders exist in `OpenRA.Mods.Cnc`. | Build GPU-cached smooth/lit 3D voxel-to-mesh pipeline + hybrid 3D structure/infantry rendering from retail assets, plus declarative glTF 2.0 / PBR 3D replacement mesh loader. |
| R3D-04 — Not started | None yet. | Implement Classic-angle 3D camera + optional free orbit/tilt/zoom camera, crisp selection rings/health bars, building-occlusion unit outlines, and 3D shroud/fog-of-war shaders. |
| R3D-05 — Not started | None yet. | Implement 3D volumetric/ribbon weapon & superweapon VFX, 3D debris/destruction physics, bloom/SSAO/AA post-processing, and scalable GPU quality presets. |

## R3D task evidence and acceptance

- [ ] **R3D-01 — P1, implementation and qualification: dual-presentation architecture and seamless Classic/3D runtime toggle.**
  Introduce a clean presentation-mode boundary (`Classic` / `3D`) in `OpenRA.Game.Graphics` so `WorldRenderer` can present the exact same deterministic world in either Classic 2D/isometric or full 3D mode. Switching modes must preserve active match state, UI HUD, selection, and network sync hashes, and Classic mode must show zero visual or performance regressions when 3D mode is off. Close with an automated Classic-vs-3D replay/multiplayer sync-hash equality check.
- [ ] **R3D-02 — P1, implementation and qualification: 3D terrain heightfield, cliffs, bridges, animated water, and dynamic lighting.**
  Generate continuous 3D terrain meshes from `Map.Height`, `RampType`, and tile textures across all six theaters (Temperate, Snow, Urban, Lunar, Desert, New Urban), with proper cliff/ramp normals, true 3D bridge decks and piers, animated reflective/refractive water, sun directional lighting with cascaded shadow maps matching per-map RA2 ambient tints, and dynamic point lights for weapons, Tesla coils, Prism beams, fires, and superweapons.
- [ ] **R3D-03 — P1, implementation and qualification: 3D unit, structure, and infantry rendering pipeline (lit voxels and PBR meshes).**
  Render every RA2 and Yuri's Revenge actor coherently in 3D without requiring external downloads:
  - Compile retail `.vxl`/`.hva` multi-section voxels into cached lit 3D GPU meshes with smooth normals, team-color remap channels, turret/barrel/rotor articulation, and damage states.
  - Render retail `.shp` structures, props, and infantry cleanly in 3D depth space (projected/extruded 3D structure volumes and depth-correct lit billboards with ground shadows as retail fallback).
  - Support declarative glTF 2.0 / GLB PBR 3D replacement meshes (albedo, normal, metallic/roughness, emissive, team-color mask, skeletal/node animation, build/damage/rubble states) seamlessly overriding any actor when installed.
- [ ] **R3D-04 — P1, implementation and qualification: 3D camera modes, tactical readability, silhouettes, and shroud/fog shaders.**
  Provide both a **Classic-Angle 3D** camera (matching familiar RA2 framing and isometric readability) and an optional **Free 3D Camera** (smooth zoom, pitch/tilt, yaw orbit, instant reset hotkey) with accurate screen-to-world raycast picking for box selection, unit orders, and building placement. Include occlusion silhouettes behind tall urban skyscrapers/cliffs, crisp 3D selection indicators, health/veterancy bars, and smooth 3D fog-of-war/shroud rendering.
- [ ] **R3D-05 — P2, implementation and qualification: 3D VFX, destruction debris, post-processing, and performance presets.**
  Upgrade combat spectacle in 3D mode with 3D particle systems, ribbon/volumetric shaders for Tesla arcs, Prism chains, Psychic tethers, Chrono warps, Weather Storm clouds/lightning, and Nuclear detonations, plus physicalized visual debris, optional bloom/SSAO/anti-aliasing, and Low/Medium/High/Ultra GPU presets verified against explicit frame-time budgets.
