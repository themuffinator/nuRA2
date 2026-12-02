# Archived 3D Rendition & 2D-to-3D Asset Pipeline

This archive preserves the exploratory **optional full 3D rendition** design documents and **pixel-locked / 8-angle 2D-to-3D asset reconstruction pipeline** developed during early nuRA2 prototyping. Active nuRA2 development focuses exclusively on the authentic classic 2D/isometric + voxel experience; this work is retained here for potential reuse in a future project.

## Contents

### Design & Specification Docs (`docs/`)
- [`docs/architecture-3d.md`](docs/architecture-3d.md) — Presentation-only 3D renderer blueprint (deterministic simulation boundary, render-state snapshot, camera controls, PBR & team-colour material contract).
- [`docs/pipeline-2d-to-3d.md`](docs/pipeline-2d-to-3d.md) — Strict legacy-parity 2D-to-3D reconstruction workflow (exact `60×30 px` isometric projection lock, Z-occluded VXL reference rasterization, back-face inference rules, and locked 8-angle silhouette/remap/colour verification).
- [`docs/full-3d-rendition.md`](docs/full-3d-rendition.md) — Former roadmap specification (`R3D-01` through `R3D-05`).

### Blender 4.5 / Python Asset Pipeline (`tools/asset3d/`)
Originally located under `tools/asset3d/` (relative paths in `run_pipeline.py` reflect that original location). No retail game assets, `.glb` binaries, or extracted sprites are stored here.

- **Core tooling:**
  - `projection.py` — Exact RA2 isometric orthographic projection (`60×30 px` cell grid, `arctan(1/√2)` elevation) and VXL-to-world coordinate transforms.
  - `extract_reference.py` — Retail `.mix`/`.shp`/`.vxl`/`.hva`/`.pal` reference decoder with Z-occluded remap rasterization across 8 canonical headings (`S, SE, E, NE, N, NW, W, SW`).
  - `blender_common.py` — Headless Blender 4.5 procedural geometry, shading, team-colour remap material, glTF 2.0 (`.glb`) export, and multi-angle Cycles/Workbench rendering helpers.
  - `parity_audit.py` & `verify_match.py` — Zero-shift silhouette IoU, team-colour remap IoU, shadow IoU, and colour-parity contact-sheet generators.
  - `run_pipeline.py` — Batch runner wrapping reference extraction, Blender builds, and parity verification.
- **Authored procedural asset builders (13 units & structures):**
  - Structures (4): `build_gapowr.py` (Allied Power Plant, 3-fold `120°` symmetrical pixel-locked build), `build_tesla.py` (Soviet Tesla Coil), `build_cahse01.py` (Civilian House), `build_cawt01.py` (Civilian Water Tower).
  - Military units (7, 8-angle VXL-locked): `build_mtnk.py` (Grizzly Battle Tank), `build_apoc.py` (Apocalypse Tank), `build_htnk.py` (Rhino Heavy Tank), `build_sref.py` (Prism Tank), `build_fv.py` (IFV), `build_v3.py` (V3 Rocket Launcher), `build_zep.py` (Kirov Airship).
  - Civilian vehicles (2): `build_bus.py` (School Bus), `build_cop.py` (Police Car).

## Reuse Notes

1. Retail RA2/YR `.mix` files must be extracted locally (never committed) into a temporary directory expected by `extract_reference.py`.
2. Individual `build_*.py` scripts import siblings via `Path(__file__).resolve().parent` and accept `--out-dir` when invoked under headless Blender 4.5 (`blender --background --python <script>.py -- ...`).
3. If invoking `run_pipeline.py` directly from this archive directory, update `REPO_ROOT` (`parents[2]`) and the `tools/asset3d/` script prefixes inside `run_pipeline.py` to match the target project layout.
