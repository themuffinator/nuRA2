# Optional Full 3D Rendition — Architecture Blueprint

> **Design status:** Architectural blueprint established at project bootstrap (1 December 2026). Implementation is tracked under [`R3D-01` through `R3D-05`](roadmap/full-3d-rendition.md).

One of nuRA2's defining goals is to let players experience *Command & Conquer: Red Alert 2* and *Yuri's Revenge* seamlessly in **Classic 2D/isometric mode** OR an **optional full 3D rendition** — without splitting the game, breaking original mechanics, or fragmenting multiplayer and replays.

## Core architectural invariants

1. **Single deterministic simulation.** Both Classic and 3D renderers read the exact same `World`, `Map`, `Actor`, and `IEffect` simulation state (`WPos`, `WDist`, `WAngle`, fixed-point ticks). Nothing in the 3D renderer may ever mutate simulation state, pathfinding, hitboxes, or random seeds.
2. **Classic mode stays first-class.** Turning 3D mode off (`Classic`) always runs the authentic isometric sprite/voxel renderer with exact Westwood palettes and proportions. Classic and 3D players can compete in the same lockstep multiplayer match and watch the same `.orarep` replays.
3. **Graceful asset layering.** The 3D renderer must look cohesive out of the box using only the player's legally owned retail RA2/YR installation — by lifting retail heightmaps, terrain tiles, `.vxl`/`.hva` voxels, and `.shp` sprites into a lit 3D scene — while also supporting clean optional high-detail 3D PBR replacement asset packs (glTF 2.0 + PBR textures, tracked in `TOOL-02`).
4. **High-refresh presentation interpolation.** Both Classic and 3D modes share a presentation interpolation layer (`ENG-02`) that smoothly interpolates unit transforms, turret rotations, projectiles, and camera movement at 60–240+ Hz between deterministic 25 Hz simulation ticks.

## Dual-presentation pipeline

```mermaid
flowchart LR
    Sim["Deterministic Simulation (World / Actors / WPos / Fixed Ticks)"]
    Snap["Read-Only Presentation Snapshot + Sub-Tick Interpolation (ENG-02)"]
    Classic["Classic Isometric Renderer (SHP / VXL / Palettes)"]
    R3D["Full 3D Renderer (Terrain Mesh / 3D Models & Lit Voxels / PBR / Shadows / VFX)"]
    HUD["Shared RA2/YR Sidebar, HUD & QoL Controls (UI-01, UI-02)"]

    Sim --> Snap
    Snap --> Classic
    Snap --> R3D
    Classic --> HUD
    R3D --> HUD
```

## Planned 3D subsystems

### 1. Terrain, Elevation, Cliffs, Bridges, and Water (`R3D-02`)
- Construct a continuous 3D heightfield mesh directly from OpenRA's `Map.Height`, `RampType`, and tile definitions (`TEMPERATE`, `SNOW`, `URBAN`, plus Yuri's Revenge `LUNAR`, `DESERT`, `NEWURBAN`).
- Sample retail tile textures (or optional HD PBR terrain packs) onto the 3D mesh with smooth cliff normals, height-blended transitions, animated reflective/refractive 3D water planes, and true 3D bridge spans with underside clearances.
- Render dynamic directional sunlight (matching per-map ambient/tint lighting from RA2 map definitions), cascaded shadow maps, and real-time dynamic point/spot lights for Tesla coils, Prism beams, fires, explosions, and superweapons.

### 2. Units, Structures, and Infantry (`R3D-03`)
- **Tier 1 (Zero-extra-assets 3D from retail data):**
  - Vehicles, aircraft, and naval units: compile retail `.vxl` + `.hva` multi-section voxel models directly into cached GPU 3D meshes with smooth/beveled normals, team-color remap channels, specular highlights, and articulated turret/rotor animation.
  - Structures and terrain props: support hybrid 3D extruded/projected representations from retail `.shp` assets until dedicated 3D mesh definitions or community packs supply full meshes, with clean build/damage/rubble states.
  - Infantry: crisp camera-facing billboarded/depth-correct sprites with dynamic lighting and ground shadows when no 3D infantry mesh is loaded, upgrading seamlessly when 3D infantry meshes are installed.
- **Tier 2 (Full 3D PBR Replacement Pipeline):**
  - Load optional open-format 3D models (glTF 2.0 / GLB) with albedo, normal, roughness/metallic, emissive, and faction team-color masks, mapped declaratively per actor/sequence/state in YAML (`TOOL-02`).
  - See [2D-to-3D Asset Recreation Pipeline](pipeline-2d-to-3d.md) for the Blender 4.5 / glTF 2.0 authoring workflow, isometric camera calibration standard, and closed-loop visual-diff verification tooling under `tools/asset3d/`.

### 3. Camera, Readability, and Controls (`R3D-04`)
- **Classic Locked Perspective / Ortho-3D:** Matches the familiar RA2 viewing angle and zoom scale so muscle memory transfers immediately.
- **Free 3D Camera (optional):** Smooth zoom, tilt/pitch, and yaw rotation around the battlefield with instant snap-back hotkey (`Home` / reset view) and consistent edge/drag scrolling.
- **Tactical Readability:** High-contrast team colors, crisp selection rings, health/veterancy bars, occlusion outlines for units behind tall urban buildings/trees, and clean 3D shroud/fog-of-war rendering.

### 4. VFX, Post-Processing, and Performance Tiers (`R3D-05`)
- 3D volumetric/ribbon shaders for Prism beams, Tesla arcs, Psychic/Mind-Control tethers, Chrono warps, Weather Storm lightning/clouds, and Nuclear Mushroom clouds.
- Optional bloom, screen-space ambient occlusion, anti-aliasing, and hardware-scaled quality presets so 3D mode maintains smooth frame pacing on mid-range GPUs.
