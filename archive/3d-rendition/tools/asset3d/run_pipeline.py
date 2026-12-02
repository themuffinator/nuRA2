#!/usr/bin/env python3
"""
nuRA2 Legacy-Parity 2D-to-3D Pipeline — End-to-End Orchestrator (8 Showcase Assets).

Runs all stages reproducibly for the full showcase set (4 military + 4 civilian):
  Stage 0: Extract & decode retail references (.shp / .vxl / .hva / .pal) into .tmp/
  Stage 1 & 2: Build Stage-1 Initial + Stage-2 Legacy-Parity Refined 3D PBR assets
               & export validated glTF 2.0 (.glb) in Blender 4.5+
  Stage 3: Run Forensic Parity Audit (Silhouette IoU, Aspect Fit, Color Parity)
           & compose showcase cards, military/civilian banners, and progression sheets.

Usage:
  python tools/asset3d/run_pipeline.py [--assets gapowr tesla ...] [--skip-extract] [--artifact-dir PATH]
"""

from __future__ import annotations

import argparse
import json
import shutil
import subprocess
import sys
from pathlib import Path
from typing import Dict, List, Optional

sys.path.insert(0, str(Path(__file__).resolve().parent))
from verify_match import (
    compose_overview_banner,
    compose_parity_progression_sheet,
    compose_verification_and_showcase,
)

REPO_ROOT = Path(__file__).resolve().parents[2]
ASSET_CATALOG: Dict[str, Dict[str, str]] = {
    "gapowr": {
        "group": "military",
        "script": "tools/asset3d/build_gapowr.py",
        "title": "Allied Power Plant (gapowr)",
        "short": "Allied Power Plant (2x2)",
        "subtitle": "2x2 Military Structure  |  Inferred from 2D SHP (ggpowr.shp + ggpowr_a.shp)",
    },
    "tesla": {
        "group": "military",
        "script": "tools/asset3d/build_tesla.py",
        "title": "Soviet Tesla Coil (tesla)",
        "short": "Soviet Tesla Coil (1x1)",
        "subtitle": "1x1 Military Defense  |  Inferred from 2D SHP (ngtsla.shp + ngtsla_a.shp)",
    },
    "mtnk": {
        "group": "military",
        "script": "tools/asset3d/build_mtnk.py",
        "title": "Allied Grizzly Battle Tank (mtnk)",
        "short": "Allied Grizzly Tank",
        "subtitle": "Main Battle Tank  |  Inferred from VXL/HVA (gtnk + gtnktur + gtnkbarl)",
    },
    "apoc": {
        "group": "military",
        "script": "tools/asset3d/build_apoc.py",
        "title": "Soviet Apocalypse Tank (apoc)",
        "short": "Soviet Apocalypse Tank",
        "subtitle": "Quad-Track Heavy Tank  |  Inferred from VXL/HVA (mtnk + mtnktur + mtnkbarl)",
    },
    "cahse01": {
        "group": "civilian",
        "script": "tools/asset3d/build_cahse01.py",
        "title": "Suburban House (cahse01)",
        "short": "Suburban House (3x2)",
        "subtitle": "3x2 Garrisonable Civilian Building  |  Inferred from 2D SHP (cthse01.shp)",
    },
    "cawt01": {
        "group": "civilian",
        "script": "tools/asset3d/build_cawt01.py",
        "title": "Water Tower (cawt01)",
        "short": "Water Tower (1x1)",
        "subtitle": "1x1 Civilian Landmark  |  Inferred from 2D SHP (cgwt01.shp)",
    },
    "bus": {
        "group": "civilian",
        "script": "tools/asset3d/build_bus.py",
        "title": "School Bus (bus)",
        "short": "School Bus",
        "subtitle": "Civilian Vehicle  |  Inferred from VXL/HVA (bus.vxl + bus.hva)",
    },
    "cop": {
        "group": "civilian",
        "script": "tools/asset3d/build_cop.py",
        "title": "Police Car (cop)",
        "short": "Police Car",
        "subtitle": "Civilian Vehicle  |  Inferred from VXL/HVA (cop.vxl + cop.hva)",
    },
}


def find_blender(explicit: Optional[str] = None) -> Path:
    if explicit:
        p = Path(explicit)
        if p.exists():
            return p
    found = shutil.which("blender")
    if found:
        return Path(found)
    candidates = [
        Path(r"C:\Program Files\Blender Foundation\Blender 4.5\blender.exe"),
        Path(r"C:\Program Files\Blender Foundation\Blender 4.4\blender.exe"),
        Path(r"C:\Program Files\Blender Foundation\Blender 4.3\blender.exe"),
        Path("/Applications/Blender.app/Contents/MacOS/Blender"),
    ]
    for c in candidates:
        if c.exists():
            return c
    raise FileNotFoundError("Blender 4.3+ executable not found. Pass --blender PATH.")


def main() -> int:
    parser = argparse.ArgumentParser(description="Run nuRA2 legacy-parity 2D-to-3D pipeline")
    parser.add_argument("--assets", nargs="+", default=list(ASSET_CATALOG.keys()), choices=list(ASSET_CATALOG.keys()))
    parser.add_argument("--blender", default=None, help="Path to blender executable")
    parser.add_argument("--skip-extract", action="store_true")
    parser.add_argument("--skip-render", action="store_true")
    parser.add_argument("--artifact-dir", type=Path, default=None)
    args = parser.parse_args()

    ref_decoded = REPO_ROOT / ".tmp/asset3d_ref/decoded"
    out_root = REPO_ROOT / ".tmp/asset3d_out"

    if not args.skip_extract:
        subprocess.run([sys.executable, str(REPO_ROOT / "tools/asset3d/extract_reference.py")], cwd=REPO_ROOT, check=True)

    if not args.skip_render:
        blender_exe = find_blender(args.blender)
        for aid in args.assets:
            script = REPO_ROOT / ASSET_CATALOG[aid]["script"]
            print(f"\n=== Building & Rendering {aid} via {blender_exe.name} ===")
            subprocess.run([str(blender_exe), "--background", "--python", str(script)], cwd=REPO_ROOT, check=True)

    summary = {}
    mil_items = []
    civ_items = []
    for aid in args.assets:
        meta = ASSET_CATALOG[aid]
        rep = compose_verification_and_showcase(
            asset_id=aid,
            title=meta["title"],
            subtitle=meta["subtitle"],
            ref_dir=ref_decoded / aid,
            out_dir=out_root / aid,
            artifact_dir=args.artifact_dir,
        )
        m1 = rep.get("stage1_metrics")
        m2 = rep["metrics"]
        summary[aid] = {
            "group": meta["group"],
            "stage1_parity": m1["composite_parity"] if m1 else None,
            "final_parity": m2["composite_parity"],
            "silhouette_iou": m2["silhouette_iou"],
            "aspect_match": m2["aspect_match"],
            "color_parity": m2["color_parity"],
            "triangles": rep["model_stats"]["triangles"],
            "glb_kb": round(rep["model_stats"]["glb_size_bytes"] / 1024.0, 1),
            "gap_regions": m2["gap_regions"],
        }
        entry = (aid, meta["short"], ref_decoded / aid, out_root / aid)
        if meta["group"] == "military":
            mil_items.append(entry)
        else:
            civ_items.append(entry)

    def emit_banner(items, filename, title, progression=False):
        if len(items) < 2:
            return
        fn = compose_parity_progression_sheet if progression else compose_overview_banner
        fn(items, out_root / filename, title)
        if args.artifact_dir is not None:
            fn(items, args.artifact_dir / filename, title)

    emit_banner(mil_items, "military_overview.png", "nuRA2 Legacy-Parity Showcase — Military Buildings & Units")
    emit_banner(civ_items, "civilian_overview.png", "nuRA2 Legacy-Parity Showcase — Civilian Buildings & Vehicles")
    emit_banner(mil_items, "military_parity_progression.png", "Military Parity Refinement — Stage 1 → Stage 2 Gap Closure", progression=True)
    emit_banner(civ_items, "civilian_parity_progression.png", "Civilian Parity Refinement — Stage 1 → Stage 2 Gap Closure", progression=True)

    print("\n=== nuRA2 Legacy-Parity 2D-to-3D Summary ===")
    print(json.dumps(summary, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
