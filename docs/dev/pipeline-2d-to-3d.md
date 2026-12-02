# 2D-to-3D Asset Recreation Pipeline (Pixel-Locked Legacy-Parity Standard)

> **Status:** Active prototype pipeline (`0.1.0-dev`), aligned with [`architecture-3d.md`](architecture-3d.md), [`R3D-03`](roadmap/full-3d-rendition.md), and [`TOOL-02`](roadmap/modding-and-tools.md).

This guide specifies nuRA2's reproducible process for recreating classic *Red Alert 2* and *Yuri's Revenge* 2D isometric sprites (`.shp`) and low-resolution voxels (`.vxl`/`.hva`) as **high-quality, strictly faithful, engine-ready 3D PBR glTF 2.0 (`.glb`) models** — with zero retail asset redistribution and **zero invented attachments**.

## Core Principles

1. **Legacy parity is paramount — never invent.** Every volume, silhouette notch, roof pitch, window, lightbar, material value, and faction remap region must be inferred directly from original retail imagery (including idle sprites, active glow overlays, cast shadow frames, and `mk` build animations). Do not add speculative greebles that contradict Westwood's original art.
2. **Infer unseen building backs from visible front architecture and symmetry groups.** Classic 2D isometric sprites only render one fixed camera angle, occluding rear walls, back-facing wings, and hidden flanks. In optional full-3D mode (`R3D-03`), players can rotate or tilt the camera — so occluded backs must **never** be left bare, stripped down, or inconsistently modeled. Deduce the building's true symmetry group (e.g., 3-fold `120°` rotational symmetry, bilateral mirror symmetry, or repeating structural bays) and propagate the exact front architectural grammar (walls, skirts, trim rims, parapets, pilasters, team-color shields, windows, and structural supports) around occluded faces.
3. **Pixel-locked exact-canvas verification (zero crop/rescale/shift cheating).** Earlier tight-crop IoU metrics masked real scale, footprint, and anchor drift by independently cropping/rescaling both renders and allowing arbitrary pixel shifts. Structures must now be evaluated **pixel-locked at `(0, 0)` shift** on their exact OpenRA SHP canvas (`canvas_w * S × canvas_h * S`) anchored to `actor.CenterPosition`, auditing four simultaneous metrics:
   - **Locked Silhouette IoU** (exact scale & footprint registration)
   - **Locked Team-Color Remap Mask IoU** (occlusion-accurate 3D `nura2_team_color` render pass vs. retail palette indices `16–31`)
   - **Locked Cast Shadow IoU** (3D ground-plane shadow catcher under calibrated Westwood sun vs. retail `ShadowStart` frame — proving true 3D height and XY placement!)
   - **Locked Color, Luminance, and Sobel Edge Parity**
4. **8-angle multi-view verification for all units.** Single-angle vehicle checks hide broken rear, flank, and front silhouettes or missing rear team-color bands. Every unit is verified across all **8 RA2 compass headings (`0°, 45°, 90°, 135°, 180°, 225°, 270°, 315°`)** at a locked orthographic scale under exact `RA2Normals` directional lighting, reporting both **Mean 8-Angle IoU** and **Worst-Angle IoU**.
5. **Strict retail hygiene.** Locally owned retail archives under `.home/Content/ra2/` are read-only references. Extracted `.shp`, `.vxl`, `.hva`, `.pal` probes and decoded PNGs live strictly under gitignored `.tmp/asset3d_ref/` and `.tmp/asset3d_out/`. Never commit retail bytes or textures copied from retail pixels.

## End-to-End Pipeline Architecture

```mermaid
flowchart LR
    S0["Stage 0: Forensic Extraction\nOpenRA.Utility + extract_reference.py\n(Idle, Anim, Shadow, Make SHP; 8-Angle VXL)"]
    S1["Stage 1: Inverse-Projection Deconstruction\nprojection.py\n(Exact 60x30 Grid Anchor, Shadow Heights, Kinematics)"]
    S2["Stage 2: Blender 3D Authoring\nBlender 4.5+ bpy Builders / BlenderMCP\n(Grid-locked Geometry, PBR, Articulated Rig)"]
    S3["Stage 3: Pixel-Locked Parity Audit\nparity_audit.py\n(0px-Shift Sil/Remap/Shadow IoU; 8-Angle Unit Sheet)"]
    S4["Stage 4: Engine Export (R3D-03 / TOOL-02)\nClean glTF 2.0 (.glb) + nura2_team_color Extras"]

    S0 --> S1
    S1 --> S2
    S2 --> S3
    S3 -->|"Close silhouette, remap, shadow & color gaps"| S2
    S3 -->|"Pixel-locked parity & 360-deg views verified"| S4
```

## Exact OpenRA Isometric Projection Standard (`tools/asset3d/projection.py`)

Every coordinate transform in `tools/asset3d/projection.py` is derived directly from OpenRA's engine C# source (`OpenRA.Game/Graphics/WorldRenderer.cs`, `OpenRA.Game/Map/Map.cs`, `OpenRA.Game/Graphics/SpriteRenderable.cs`, `OpenRA.Mods.Common/SpriteLoaders/ShpTSLoader.cs`, `OpenRA.Mods.Cnc/Traits/World/VoxelNormalsPalette.cs`, and `mods/ra2/rules/defaults.yaml`):

- **World scale:** `1.0` Blender unit (`1.0 m`) = `1.0` RA2 map cell (`1024 WDist`; `TileScale = 1448 = round(1024 * sqrt(2))`; `TileSize = 60 × 30 px`; cell edge = `42.426407 px`).
- **True 2:1 dimetric pitch:** `sin(alpha) = 30 / 60 = 0.5` -> `alpha = 30.0°` (matching OpenRA `BodyOrientation.CameraPitch = 85 WAngle = 29.88°`). Under this orthographic projection:
  - `+X` (SE, Front-Right / Unit Forward) projects by `(+30.0, +15.0) px/cell`
  - `+Y` (NE, Back-Right / Unit Left flank) projects by `(+30.0, -15.0) px/cell`
  - `+Z` (Vertical Up, `Z = 0` ground plane) projects by `(0.0, -36.742346) px/cell` (`42.4264 * cos(30°)`)
- **Exact SHP Canvas World Origin:** From `SpriteRenderable.ScreenPosition` + `ShpTSFrame.Offset` + `DefaultSpriteSequence.Offset = (ox, oy)`:
  - `u0 = canvas_w / 2.0 - ox`
  - `v0 = canvas_h / 2.0 - oy`
  - Example (`gapowr`, `142 × 110`, `Offset: 0, -31, 31`): `actor.CenterPosition (0, 0, 0)` maps to **`(71.0, 86.0)`**.
- **Pixel-Locked Blender Camera (`setup_locked_shp_camera`):**
  - Uses `type = 'ORTHO'`, `sensor_fit = 'HORIZONTAL'`, `res = (canvas_w * S, canvas_h * S)`, `ortho_scale = canvas_w / 42.426407`, `shift_x = -(u0 - canvas_w/2) / canvas_w`, and `shift_y = +(v0 - canvas_h/2) / canvas_w`.
  - Empirically verified inside Blender 4.5 to **`< 0.0001 px`** projection error across all 3 axes.
- **Calibrated Westwood Sun Vector:** Triangulated simultaneously from `ggpowr.shp` `base[3]` (`ShadowStart: 3`) cast tower shadow tips and cross-checked against `mods/ra2/rules/defaults.yaml` (`LightPitch = 142 WAngle = 49.9°`): azimuth `199.5°` CCW from screen East (WSW, upper-left-front), elevation `52.6°`.
- **Voxel Scale & 8-Angle Lighting:** VXL sections convert to meters via `limb.Scale * 11.7 / 42.426407` and render across all 8 compass headings (`0°, 45°, 90°, 135°, 180°, 225°, 270°, 315°`) by rotating the unit around `+Z` under the fixed RA2 camera and fixed WSW sun using OpenRA's exact 244-entry `RA2Normals` lookup table (`Ambient = 0.35`, `Diffuse = 0.85`).

## Tooling Stack & Selection Matrix

| Tool / Component | Role in nuRA2 Pipeline | Best Used For | Known Limitations |
| --- | --- | --- | --- |
| **`tools/asset3d/projection.py`** | **Single Source of Truth.** Exact OpenRA `60×30` projection, SHP canvas anchor math, Blender `shift_x`/`shift_y` locked camera spec, calibrated sun vector, and `RA2Normals` table. | Keeping extraction, Blender rendering, and parity auditing mathematically locked to `< 0.0001 px`. | Assumes flat terrain (`Z = 0`); sloped ramp variants require ramp pitch rotation. |
| **`OpenRA.Utility` + `tools/asset3d/extract_reference.py`** | **Stage 0 Ground Truth.** Decodes `.shp` (idle + active overlay + `ShadowStart` cast shadows + build `mk` frames) and `.vxl`/`.hva` (1:1 meter `.obj` cages + `RA2Normals`-lit 8-angle locked renders). | All military and civilian buildings, vehicles, aircraft, naval, and infantry references. | Requires a local retail install (`.home/Content/ra2/` or `NURA2_RETAIL_DIR`). |
| **Blender 4.5 LTS (`--background --python`)** | **Stage 2 Authoring & Export.** Deterministic Python (`bpy`) builders (`tools/asset3d/build_*.py`) emitting pixel-locked ISO/Remap/Shadow passes, 8-angle unit passes, Cycles Hero/Rear beauty turntables, and glTF 2.0 `.glb` assets. | Reproducible structures, vehicles, batch regression rendering, and CI export. | Interactive sculpting/look-dev for organic silhouettes benefits from pairing with Blender MCP GUI mode. |
| **`tools/asset3d/parity_audit.py`** | **Stage 3 Forensic Gate.** Runs zero-shift `run_locked_structure_audit` (6-panel plate: Retail, 3D Locked, 50/50 Blend, Silhouette Diff, Team Remap Diff, Cast Shadow Diff) and `run_unit_8angle_audit` (8-heading contact sheet + Worst-Angle IoU). | Driving zero-invention iterative parity loops and gating `TOOL-02` asset packs. | Always inspect 3D Hero & Rear perspective renders alongside iso plates to catch mesh clipping invisible from the isometric angle. |
| **Blender MCP (`ahujasid/blender-mcp`)** | **Optional Live-Viewport Bridge.** Connects an agent directly to a running Blender GUI session over a local socket for interactive inspection and tweaking. | Conversational look-dev and manual alignment against reference plates. | GUI mode only (`blender -b` does not start the socket server). |
| **Image-to-3D AI (Meshy, Hunyuan3D-2 / TRELLIS)** | **Optional Blockout Helper (Organic Only).** Rapid base volumes for organic characters/foliage prior to retopology. | Infantry (`e1`, `e2`, Tanya, Attack Dog), trees, statues. | Unsuitable for hard-surface buildings/vehicles (warps 2:1 footprint, bakes lighting/team colors, fuses turrets). |

## Case Study: Allied Power Plant (`gapowr`) Forensic Deconstruction

Inspecting `gtpowrmk.shp` (build animation) alongside `ggpowr.shp` (`base[0]` idle + `base[3]` shadow) and `ggpowr_a.shp` (`anim[0..7]` active glow) — combined with full 360° back-face architectural inference — established three exact structural truths:

1. **Strict 3-fold (`120°`) rotational symmetry across all three sectors and bays:** Rather than leaving the occluded rear chimney bare behind two front walls, all three sectors (`+124.8°` Back, `-115.2°` Left, `+4.8°` Right) share an identical `120°` assembly — flared buttress skirt with lower dark intake ports and sloped ribs, bottom team-color rim, tall curved team-color armor wall, stepped metallic parapet + solid armored inner deck, dual framing pilasters with copper edge strips, outward curved upper team-color shoulder shield, inward crucible-facing molten-gold plasma strip, and radial core strut — separated by three identical open courtyard bays (`-55.2°`, `+64.8°`, `-175.2°`) each holding a silver-domed stanchion and twin curved brass rails docked cleanly into the neighboring tower cores.
2. **Equal-height equilateral tower triad:** Inverse-projecting the three tower tops (`RMS = 0.34 px`) and triangulating the two right-extending cast shadow fingers in `base[3]` (`(+51.0, -10.0) px` and `(+51.0, -10.4) px`) proved all three plasma columns share the **exact same 3D height** (`Z_tip ≈ 1.63` cells) on an equilateral triangle (`R = 0.462` cells). The rear column only looks taller in 2D because it sits further north, and its golden plasma glow faces straight toward the isometric camera purely by geometry (`inward_deg ± 30°`).
3. **3-fold symmetric notched concrete pad:** Polar boundary extraction of `gtpowrmk.shp` frame `6` revealed an inscribed circular concrete pad (`R = 0.978` cells inside the `2×2` footprint) with three `120°`-symmetric recessed bay notches (`-55.2°`, `+64.8°`, `-175.2°`).

Enforcing pure 3-fold symmetry not only delivered a coherent 360° Rear 3/4 view — it also outperformed the earlier asymmetric 2-wall build on every isometric metric, lifting `gapowr` under strict zero-shift evaluation from `75.6% → 95.2%` Silhouette IoU (`(-0.04, -0.08) px` centroid drift, `0` spatial gap regions), `32.2% → 67.6%` Team-Color Remap IoU, `36.4% → 61.5%` Cast Shadow IoU, `75.8% → 82.3%` Color Parity, `60.2% → 67.3%` Sobel Edge Correlation, and `63.2% → 82.8%` Composite Locked Parity (`84,142` tris, `1,261 KB` `.glb`).

## Case Study: 8-Angle VXL Tank Rebuilds (`mtnk` & `apoc`)

Running `extract_reference.py` (with Z-occluded reference remap rasterization) + 6-view millimeter VXL/HVA ortho blueprints across all 8 RA2 compass headings (`0°..315°`) exposed dimensional, mast, fender, and team-color discrepancies hidden by single-angle checks:

- **Allied Grizzly Battle Tank (`mtnk` / `gtnk.vxl`, `gtnktur.vxl`, `gtnkbarl.vxl`):** Rebuilt with stepped low-profile sponsons (`|Y| = 0.335` rear → `0.314` front, `Z_max = 0.204`), raised twin rear engine intake bays (`Z_max = 0.248`), deep rear U-notch with the rear transom team-color cross-bar (closing the `0.0%` `N 135°` rear remap gap), exact mid-rear sponson & narrow bow glacis team-color stripes, forward-widest faceted low turret with cantilevered commander optics pod, and slim 105mm main gun (`14,416` tris, `355 KB` `.glb`). Improved across all 8 angles from `85.4% → 93.1%` Mean Silhouette IoU (`84.3% → 91.3%` Worst Angle), `14.4% → 65.9%` Mean Remap IoU (`4.6×`; `N 135°: 0.0% → 65.0%`), and `80.6% → 86.3%` Mean Color Parity.
- **Soviet Apocalypse Tank (`apoc` / `mtnk.vxl`, `mtnktur.vxl`, `mtnkbarl.vxl`):** Rebuilt with asymmetric-width quad tracks (`|Y| = 0.336` rear pods under `0.358` haunches stepping inward to `|Y| = 0.290` front pods under `0.312` fenders with open center waist arch), 4 low-embedded ribbed team-color rear fuel drums (`Z = 0.176..0.294`), twin square rear engine hatches + vertical-slatted rear transom grille, seamless curved spiked ramming cowcatcher, rear-notched khaki-olive turret cap over full-wrap team collar, inboard rear-leaning twin comm masts (`Y = ±0.098`, `Z_tip = 0.624`), compact octagonal Mammoth Tusk AA pods, and parallel twin 120mm barrels with separate mantlet sleeves preserving the exposed central red collar (`22,292` tris, `529 KB` `.glb`). Improved across all 8 angles from `81.6% → 91.5%` Mean Silhouette IoU (`78.6% → 90.8%` Worst Angle), `38.9% → 69.9%` Mean Remap IoU, and `85.7% → 89.7%` Mean Color Parity.
- **Expanded 5-Unit Military Roster (8-Angle Locked VXL Rebuilds):** Using the same 6-view millimeter VXL blueprint + 8-angle locked audit workflow, five additional iconic RA2 military units were authored with full 360° visual inspection and clean binary glTF 2.0 `.glb` export:
  - **Soviet Rhino Heavy Tank (`htnk`, `13,376` tris, `326 KB` `.glb`):** `90.7%` Mean Sil IoU (`88.1%` worst), `55.3%` Remap IoU, `88.3%` Color Parity (`body → turret → barrel`).
  - **Allied Prism Tank (`sref`, `13,916` tris, `333 KB` `.glb`):** `89.7%` Mean Sil IoU (`SE 0°: 93.4%`, `85.0%` worst), `49.1%` Remap IoU, `87.3%` Color Parity (`body → prism turret`, emissive crystal aperture).
  - **Allied Infantry Fighting Vehicle (`fv`, `7,392` tris, `166 KB` `.glb`):** `91.2%` Mean Sil IoU (`N 135°: 96.0%`, `88.6%` worst), `48.3%` Remap IoU, `88.1%` Color Parity (`6×6` wheeled APC `body → 8-cell missile turret`).
  - **Soviet V3 Rocket Launcher (`v3`, `8,148` tris, `185 KB` `.glb`):** `88.2%` Mean Sil IoU (`NW 180°: 91.4%`, `86.5%` worst), `65.1%` Remap IoU, `84.2%` Color Parity (`10×10` TEL `chassis → tilted V3 missile assembly`).
  - **Soviet Kirov Airship (`zep`, `7,640` tris, `176 KB` `.glb`):** `86.0%` Mean Sil IoU (`W 225°: 90.4%`, `78.6%` worst), `51.9%` Remap IoU, `86.0%` Color Parity (`3.09 m` armored dirigible with flush surface-conforming shark-face nose art, 5 ducted nacelles, 4 cruciform tail fins, and underslung bomb-bay gondola).

## Engine-Ready glTF 2.0 / PBR Contract (`R3D-03` / `TOOL-02`)

1. **Articulated Node Hierarchy:**
   - Structures: `<id>_root` → `body`, plus `emissive_core` / `capacitor_coils` / turret sub-nodes.
   - Turreted vehicles: `<id>_root` → `body` and `turret` (pivoted at OpenRA's turret center) → `barrel` (pivoted at the mantlet trunnion).
2. **Dynamic Player Team-Color Remapping:**
   - Surfaces matching Westwood palette indices `16–31` use materials tagged with glTF custom extras `"nura2_team_color": true` and verified directly via the pixel-locked remap mask pass.
3. **Clean Export Geometry:**
   - Verified in 360° Cycles Hero/Rear turntables for zero mesh poke-through before glTF 2.0 `.glb` export.

## Setting Up Blender MCP for Interactive Authoring

1. **Install `uv`** (`winget install astral-sh.uv`).
2. **Enable `BlenderMCP`** in Blender 4.5 GUI (*Edit → Preferences → Add-ons*), open the 3D Viewport sidebar (`N`), and click **Connect to MCP server**.
3. **Register the MCP server** in your agent MCP configuration:
   ```json
   {
     "mcpServers": {
       "blender": {
         "command": "uvx",
         "args": ["blender-mcp"]
       }
     }
   }
   ```

## Running the Pipeline Locally

With retail archives in `.home/Content/ra2/` (or `NURA2_RETAIL_DIR`) and Blender 4.5+ installed:

```powershell
# 1. Extract retail references (include build *mk.shp files for structural kinematics!)
New-Item -ItemType Directory -Force .tmp/asset3d_ref | Out-Null
Push-Location .tmp/asset3d_ref
$env:ENGINE_DIR = (Resolve-Path ../..).Path
$env:NURA2_RETAIL_DIR = (Resolve-Path ../../.home/Content/ra2).Path
dotnet ../../bin/OpenRA.Utility.dll ra2 --extract unittem.pal isotem.pal ggpowr.shp ggpowr_a.shp gtpowrmk.shp ngtsla.shp ngtsla_a.shp gtnk.vxl gtnk.hva gtnktur.vxl gtnktur.hva gtnkbarl.vxl gtnkbarl.hva mtnk.vxl mtnk.hva mtnktur.vxl mtnktur.hva mtnkbarl.vxl mtnkbarl.hva cthse01.shp cgwt01.shp bus.vxl bus.hva cop.vxl cop.hva
Pop-Location

# 2. Decode references (extracts idle, remap, shadow masks, and 8-angle RA2Normals unit sheets)
python tools/asset3d/extract_reference.py

# 3. Rebuild and run pixel-locked audit for Allied Power Plant (gapowr)
& "C:\Program Files\Blender Foundation\Blender 4.5\blender.exe" --background --python tools/asset3d/build_gapowr.py -- --samples-iso 48 --samples-hero 64
```
