#!/usr/bin/env python3
"""
nuRA2 Legacy-Parity 2D-to-3D Builder — Soviet Tesla Coil (tesla, 1x1 cell).

Strictly inferred from retail ngtsla.shp + ngtsla_a.shp with ZERO invented greebles.
  - Stage 1: Initial blockout (narrower rounded fins, darker base struts).
  - Stage 2: Legacy-Parity Refinement closing real silhouette & palette gaps
    (crisp wider-stance rectangular crimson armored fin pylons with clean angled
    tops, gleaming bright-silver bolted pedestal base & 4 flared foot flanges,
    glossy metallic mid-junction sphere, 3 stacked steel capacitor rings, smooth
    chrome apex emitter orb, and authentic electric-blue forked discharge arcs).
"""

from __future__ import annotations

import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from blender_common import (
    add_box,
    add_cylinder,
    add_extruded_profile_y,
    add_lightning_arc,
    add_sphere,
    add_torus,
    create_material_library,
    make_empty,
    render_asset_suite,
    reset_scene,
)


def build_tesla(team_color: str = "soviet_red", parity_stage: int = 2):
    reset_scene()
    mats = create_material_library(team_color)

    root = make_empty("tesla_root")
    body = make_empty("body", parent=root)
    coils = make_empty("capacitor_coils", parent=root)
    fx = make_empty("emissive_arcs", parent=root)

    # 1. Heavy Bolted Metallic Base Pedestal & 4 Bright Flared Silver Foot Flanges
    base_mat = mats["steel_brushed"] if parity_stage == 2 else mats["concrete_dark"]
    add_cylinder(
        "base_plinth_low", 0.42, 0.38, 0.08, segments=16,
        location=(0.0, 0.0, 0.04), mat=base_mat, parent=body, bevel=0.006,
    )
    add_cylinder(
        "base_steel_collar", 0.33, 0.28, 0.14, segments=16,
        location=(0.0, 0.0, 0.13), mat=mats["steel_brushed"], parent=body, bevel=0.005,
    )
    for k in range(4):
        ang = math.radians(45.0 + k * 90.0)
        r_foot = 0.35 if parity_stage == 2 else 0.31
        add_cylinder(
            f"base_foot_{k}", 0.125 if parity_stage == 2 else 0.10, 0.075, 0.12, segments=14,
            location=(r_foot * math.cos(ang), r_foot * math.sin(ang), 0.062),
            mat=mats["steel_brushed"], parent=body, bevel=0.005,
        )
        add_cylinder(
            f"base_strut_{k}", 0.038, 0.032, 0.38, segments=12,
            location=(0.24 * math.cos(ang), 0.24 * math.sin(ang), 0.24),
            rotation=(0.0, math.radians(-24.0), ang),
            mat=mats["steel_brushed"], parent=body, bevel=0.003,
        )

    # 2. Four Tall Clean Vertical Armored Team-Color Fin Pylons (ZERO invented rivets/stripes!)
    if parity_stage == 1:
        fin_profile_xz = [(0.14, 0.02), (0.43, 0.02), (0.42, 0.72), (0.35, 0.86), (0.16, 0.88), (0.14, 0.76)]
        fin_w = 0.145
        fin_bev = 0.012
    else:
        fin_profile_xz = [(0.23, 0.02), (0.50, 0.02), (0.50, 0.78), (0.41, 0.87), (0.24, 0.87), (0.23, 0.78)]
        fin_w = 0.132
        fin_bev = 0.005

    for idx, ang_deg in enumerate((0.0, 90.0, 180.0, 270.0)):
        fin_pivot = make_empty(f"fin_pylon_{idx}", parent=body)
        fin_pivot.rotation_euler = (0.0, 0.0, math.radians(ang_deg))
        add_extruded_profile_y(
            f"fin_body_{idx}", fin_profile_xz, y_center=0.0, width_y=fin_w,
            mat=mats["team"], parent=fin_pivot, bevel=fin_bev,
        )
        # Subtle recessed inner face matching vertical dark-red shadow band in ngtsla.shp
        add_box(
            f"fin_inner_step_{idx}", (0.042, fin_w + 0.010, 0.58),
            location=(0.29 if parity_stage == 2 else 0.24, 0.0, 0.38),
            mat=mats["team_dark"], parent=fin_pivot, bevel=0.003,
        )

    # 3. Central Armored Core Shaft, Mid Metallic Junction Orb & Ceramic Insulator Mast
    add_cylinder(
        "core_lower_column", 0.158, 0.142, 0.62, segments=20,
        location=(0.0, 0.0, 0.15 + 0.31), mat=mats["steel_brushed"], parent=body, bevel=0.004,
    )
    for z_band in (0.30, 0.50, 0.68):
        add_torus(
            f"core_band_{int(z_band*100)}", 0.156, 0.020, major_seg=24, minor_seg=10,
            location=(0.0, 0.0, z_band), mat=mats["gunmetal"], parent=body,
        )
    add_sphere(
        "mid_junction_bulb", 0.158, segments=24, rings=16,
        location=(0.0, 0.0, 0.80), scale=(1.0, 1.0, 0.86), mat=mats["steel_brushed"], parent=body,
    )
    add_torus(
        "mid_junction_collar", 0.168, 0.022, major_seg=24, minor_seg=10,
        location=(0.0, 0.0, 0.90), mat=mats["bronze"], parent=body,
    )
    add_cylinder(
        "insulator_mast", 0.072, 0.058, 0.66, segments=20,
        location=(0.0, 0.0, 0.88 + 0.33), mat=mats["ceramic_dark"], parent=coils, bevel=0.003,
    )
    for i in range(6):
        add_torus(
            f"insulator_rib_{i}", 0.082 - i * 0.002, 0.014, major_seg=20, minor_seg=10,
            location=(0.0, 0.0, 0.98 + i * 0.086), mat=mats["ceramic_dark"], parent=coils,
        )

    # 4. Three Concentric Stacked Metallic Capacitor Rings + Tie-Rods
    ring_specs = [
        ("coil_ring_bot", 1.04, 0.275, 0.028),
        ("coil_ring_mid", 1.22, 0.228, 0.025),
        ("coil_ring_top", 1.39, 0.175, 0.022),
    ]
    for rname, rz, maj_r, min_r in ring_specs:
        add_torus(rname, maj_r, min_r, major_seg=36, minor_seg=14, location=(0.0, 0.0, rz), mat=mats["steel_brushed"], parent=coils)
        add_torus(f"{rname}_glow", maj_r - 0.030, 0.010, major_seg=32, minor_seg=10, location=(0.0, 0.0, rz), mat=mats["glow_tesla_core"], parent=fx)
        for k in range(4):
            ang = math.radians(k * 90.0 + 45.0)
            mid_r = (0.07 + maj_r) * 0.5
            add_cylinder(
                f"{rname}_spoke_{k}", 0.011, 0.011, maj_r - 0.06, segments=8,
                location=(mid_r * math.cos(ang), mid_r * math.sin(ang), rz),
                rotation=(0.0, math.radians(90.0), ang),
                mat=mats["bronze"], parent=coils, bevel=0.0,
            )
    for k in range(4):
        ang = math.radians(k * 90.0 + 45.0)
        add_cylinder(
            f"coil_tie_rod_{k}", 0.012, 0.010, 0.42, segments=10,
            location=(0.22 * math.cos(ang), 0.22 * math.sin(ang), 1.21),
            rotation=(0.0, math.radians(-14.0), ang),
            mat=mats["gunmetal"], parent=coils, bevel=0.002,
        )

    # 5. Narrow Bronze Emitter Stem & Smooth Mirror-Chrome Apex Sphere (exact ngtsla.shp!)
    add_cylinder(
        "emitter_neck", 0.054, 0.044, 0.25, segments=18,
        location=(0.0, 0.0, 1.48 + 0.125), mat=mats["bronze"], parent=coils, bevel=0.003,
    )
    add_cylinder(
        "emitter_neck_flange", 0.082, 0.064, 0.040, segments=20,
        location=(0.0, 0.0, 1.65), mat=mats["gunmetal"], parent=coils, bevel=0.003,
    )
    add_sphere(
        "emitter_chrome_sphere", 0.235, segments=36, rings=24,
        location=(0.0, 0.0, 1.87), mat=mats["chrome"], parent=coils,
    )

    # 6. Authentic Forked Electric-Blue Plasma Discharge Arcs (matching ngtsla_a.shp wings)
    arc_defs = (
        [((-0.15, -0.10, 1.42), (-0.34, -0.24, 1.00), 101), ((0.15, 0.12, 1.40), (0.35, 0.25, 1.18), 203)]
        if parity_stage == 1
        else [
            ((-0.14, -0.09, 1.44), (-0.43, -0.35, 1.05), 101),
            ((-0.43, -0.35, 1.05), (-0.22, -0.22, 0.90), 102),
            ((0.14, 0.10, 1.44), (0.44, 0.35, 1.28), 203),
            ((0.44, 0.35, 1.28), (0.28, 0.18, 0.96), 204),
            ((0.22, -0.18, 1.26), (-0.14, -0.26, 1.02), 305),
            ((-0.20, 0.20, 1.34), (0.18, 0.24, 1.04), 406),
        ]
    )
    for i, (p0, p1, seed) in enumerate(arc_defs):
        add_lightning_arc(
            f"tesla_arc_{i}", p0, p1, radius=0.012, steps=7, jitter=0.048,
            seed=seed, mat=mats["glow_tesla_arc"], parent=fx,
        )

    return root, mats


def main() -> None:
    out_dir = Path("e:/Repositories/nuRA2/.tmp/asset3d_out/tesla")
    r1, m1 = build_tesla("soviet_red", parity_stage=1)
    render_asset_suite(
        "tesla", r1, m1, out_dir,
        iso_target=(0.0, 0.0, 1.04), iso_ortho_scale=2.50,
        hero_cam_loc=(3.15, -3.05, 2.35), rear_cam_loc=(-3.15, 3.05, 2.35),
        hero_target=(0.0, 0.0, 1.04), alt_team_color="allied_blue",
        stage_prefix="stage1",
    )
    r2, m2 = build_tesla("soviet_red", parity_stage=2)
    stats = render_asset_suite(
        "tesla", r2, m2, out_dir,
        iso_target=(0.0, 0.0, 1.04), iso_ortho_scale=2.50,
        hero_cam_loc=(3.15, -3.05, 2.35), rear_cam_loc=(-3.15, 3.05, 2.35),
        hero_target=(0.0, 0.0, 1.04), alt_team_color="allied_blue",
        samples_iso=40, samples_hero=64,
    )
    print(f"TESLA DONE: {stats['triangles']} tris, {stats['glb_size_bytes']} bytes GLB")


if __name__ == "__main__":
    main()
