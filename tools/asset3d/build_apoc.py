#!/usr/bin/env python3
"""
nuRA2 Legacy-Parity 2D-to-3D Builder — Soviet Apocalypse Tank (apoc).

Strictly inferred from retail mtnk.vxl + mtnktur.vxl + mtnkbarl.vxl with ZERO
invented attachments (no amber mast beacons, no glowing running lights, no
protruding crimson warheads, no invented barrel clamps or muzzle slots).
  - Stage 1: Initial blockout (boxier AA pods, cooler olive armor).
  - Stage 2: Legacy-Parity Refinement closing measured Silhouette & Color gaps
    (warm weathered Soviet olive-tan armor palette, tighter quad-track fenders
    showing dark front fender recess marks from Top Plan, compact angled
    cylindrical/octagonal dark Mammoth Tusk AA pods, clean vertical rear comm
    masts, and bold heavy parallel twin 120mm barrels).
"""

from __future__ import annotations

import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from blender_common import (
    add_box,
    add_cylinder,
    add_extruded_poly_z,
    add_extruded_profile_y,
    add_track_unit,
    add_vent_grille,
    create_material_library,
    make_empty,
    make_pbr_material,
    render_asset_suite,
    reset_scene,
)


def build_apoc(team_color: str = "soviet_red", parity_stage: int = 2):
    reset_scene()
    mats = create_material_library(team_color)

    if parity_stage == 1:
        mats["soviet_olive"] = make_pbr_material("Stage1_Olive", (0.36, 0.37, 0.28), metallic=0.28, roughness=0.45)

    root = make_empty("apoc_root")
    body = make_empty("body", parent=root)
    turret = make_empty("turret", location=(-0.015, 0.0, 0.270), parent=root)
    barrel = make_empty("barrel", location=(0.200, 0.0, 0.072), parent=turret)

    # 1. Signature Quad-Tracked Suspension (4 distinct track pods with middle gap!)
    for side, y_c in (("left", 0.256), ("right", -0.256)):
        add_track_unit(
            f"track_front_{side}",
            x_min=0.055, x_max=0.530,
            y_center=y_c, width_y=0.180,
            z_min=0.0, z_max=0.172,
            num_wheels=3,
            mat_rubber=mats["rubber"], mat_metal=mats["wheel_hub"],
            parent=body,
        )
        add_track_unit(
            f"track_rear_{side}",
            x_min=-0.525, x_max=-0.045,
            y_center=y_c, width_y=0.180,
            z_min=0.0, z_max=0.172,
            num_wheels=3,
            mat_rubber=mats["rubber"], mat_metal=mats["wheel_hub"],
            parent=body,
        )
        fender_profile = [
            (-0.562, 0.162),
            (0.550, 0.162),
            (0.580, 0.212),
            (0.470, 0.266),
            (-0.542, 0.274),
            (-0.572, 0.222),
        ]
        add_extruded_profile_y(
            f"fender_{side}", fender_profile, y_center=y_c, width_y=0.220,
            mat=mats["soviet_olive"], parent=body, bevel=0.007,
        )
        sign = 1.0 if y_c > 0 else -1.0
        add_box(
            f"side_armor_beam_{side}", (1.04, 0.028, 0.070),
            location=(0.0, y_c + sign * 0.102, 0.192),
            mat=mats["soviet_olive_dark"], parent=body, bevel=0.004,
        )
        # Authentic dark rectangular fender recess marks visible along front decks in mtnk.vxl Top Plan
        if parity_stage == 2:
            for rx in (0.39, 0.24, 0.09):
                add_box(
                    f"fender_slot_{side}_{int(rx*100)}", (0.045, 0.055, 0.014),
                    location=(rx, y_c + sign * 0.030, 0.268),
                    mat=mats["vent_dark"], parent=body, bevel=0.002,
                )

        # 4 Chunky Team-Color Rear Armored Fuel/Ammo Pods (2 per side, exact mtnk.vxl!)
        add_box(
            f"rear_team_pod_outer_{side}", (0.155, 0.200, 0.100),
            location=(-0.482, y_c, 0.308),
            mat=mats["team"], parent=body, bevel=0.010,
        )
        add_box(
            f"rear_team_pod_inner_{side}", (0.145, 0.200, 0.094),
            location=(-0.312, y_c, 0.304),
            mat=mats["team"], parent=body, bevel=0.010,
        )

    # 2. Central Armored Hull + Curved Dark Steel Front Ramming Bumper
    hull_profile = [
        (-0.548, 0.105),
        (0.492, 0.105),
        (0.590, 0.182),
        (0.442, 0.274),
        (-0.542, 0.278),
        (-0.572, 0.198),
    ]
    add_extruded_profile_y(
        "hull_center", hull_profile, y_center=0.0, width_y=0.350,
        mat=mats["soviet_olive"], parent=body, bevel=0.007,
    )
    add_cylinder(
        "bow_hatch", 0.068, 0.062, 0.022, segments=16,
        location=(0.355, 0.0, 0.274), mat=mats["gunmetal"], parent=body, bevel=0.003,
    )
    for side, gy in (("l", 0.085), ("r", -0.085)):
        add_vent_grille(
            f"rear_engine_grille_{side}",
            center=(-0.395, gy, 0.280),
            size=(0.24, 0.122, 0.018),
            slat_count=5, slat_axis="X",
            mat_frame=mats["soviet_olive_dark"], mat_recess=mats["vent_dark"],
            parent=body,
        )
    # Front curved ramming bumper bar & prongs (exact dark steel bow guard in mtnk.vxl)
    add_box("ram_bar_center", (0.048, 0.33, 0.052), location=(0.610, 0.0, 0.142), mat=mats["gunmetal"], parent=body, bevel=0.005)
    for sy in (-0.205, 0.205):
        add_box(
            f"ram_bar_wing_{int(sy*100)}", (0.048, 0.140, 0.052),
            location=(0.572, sy, 0.142),
            rotation=(0.0, 0.0, math.radians(-26.0 if sy > 0 else 26.0)),
            mat=mats["gunmetal"], parent=body, bevel=0.005,
        )
    for idx, (tx, ty) in enumerate(((0.658, -0.082), (0.658, 0.082), (0.618, -0.220), (0.618, 0.220))):
        add_box(
            f"ram_tooth_{idx}", (0.078, 0.038, 0.064),
            location=(tx, ty, 0.132), rotation=(0.0, math.radians(14.0), 0.0),
            mat=mats["gunmetal"], parent=body, bevel=0.004,
        )
    for sy in (-0.13, 0.13):
        add_box(f"ram_strut_{int(sy*100)}", (0.14, 0.038, 0.042), location=(0.542, sy, 0.140), mat=mats["soviet_olive_dark"], parent=body, bevel=0.003)

    # 3. Articulated Heavy Turret + Team-Color Skirt Collar + Compact AA Pods + Twin Masts
    turret_base_pts = [
        (0.250, -0.142), (0.250, 0.142), (0.142, 0.220), (-0.200, 0.220),
        (-0.275, 0.162), (-0.275, -0.162), (-0.200, -0.220), (0.142, -0.220),
    ]
    add_extruded_poly_z(
        "turret_team_skirt", turret_base_pts, z_min=0.0, z_max=0.090, top_scale=0.92,
        mat=mats["team"], parent=turret, bevel=0.009,
    )
    turret_top_pts = [
        (0.224, -0.128), (0.224, 0.128), (0.122, 0.194), (-0.182, 0.194),
        (-0.252, 0.145), (-0.252, -0.145), (-0.182, -0.194), (0.122, -0.194),
    ]
    add_extruded_poly_z(
        "turret_upper_cap", turret_top_pts, z_min=0.086, z_max=0.158, top_scale=0.88,
        mat=mats["soviet_olive_light"], parent=turret, bevel=0.009,
    )
    add_cylinder(
        "turret_center_hatch", 0.086, 0.080, 0.024, segments=22,
        location=(-0.015, 0.0, 0.164), mat=mats["gunmetal"], parent=turret, bevel=0.004,
    )
    add_box("turret_rear_pack", (0.072, 0.255, 0.082), location=(-0.270, 0.0, 0.092), mat=mats["team_dark"], parent=turret, bevel=0.007)

    # Compact angled Mammoth Tusk AA Missile Pods (octagonal cylindrical profile matching mtnktur.vxl!)
    for side, sy in (("left", 0.220), ("right", -0.220)):
        pod_piv = make_empty(f"aa_pod_{side}", location=(0.010, sy, 0.130), parent=turret)
        pod_piv.rotation_euler = (0.0, math.radians(-38.0), 0.0)
        if parity_stage == 1:
            add_box(f"aa_box_{side}", (0.175, 0.115, 0.125), location=(0.0, 0.0, 0.0), mat=mats["gunmetal"], parent=pod_piv, bevel=0.008)
        else:
            add_cylinder(
                f"aa_pod_body_{side}", 0.068, 0.066, 0.155, segments=8,
                location=(0.0, 0.0, 0.0), rotation=(0.0, math.radians(90.0), 0.0),
                mat=mats["gunmetal"], parent=pod_piv, bevel=0.006,
            )
        for my in (-0.022, 0.022):
            for mz in (-0.022, 0.022):
                add_cylinder(
                    f"aa_tube_{side}_{int(my*1000)}_{int(mz*1000)}", 0.016, 0.016, 0.028, segments=10,
                    location=(0.072, my, mz), rotation=(0.0, math.radians(90.0), 0.0),
                    mat=mats["vent_dark"], parent=pod_piv, bevel=0.001,
                )

    # Clean Twin Tall Vertical Rear Comm Masts (exact dark-grey blades in mtnktur.vxl!)
    for side, my in (("left", 0.156), ("right", -0.156)):
        add_box(f"mast_base_{side}", (0.048, 0.048, 0.050), location=(-0.218, my, 0.162), mat=mats["gunmetal"], parent=turret, bevel=0.003)
        add_box(f"mast_fin_{side}", (0.032, 0.024, 0.225), location=(-0.225, my, 0.278), mat=mats["gunmetal"], parent=turret, bevel=0.003)

    # 4. Articulated Heavy Parallel Twin 120mm Barrels (clean bold silhouette of mtnkbarl.vxl!)
    add_box("dual_mantlet", (0.105, 0.250, 0.082), location=(0.025, 0.0, 0.0), mat=mats["gunmetal"], parent=barrel, bevel=0.007)
    for side, by in (("left", 0.082), ("right", -0.082)):
        add_cylinder(
            f"barrel_tube_{side}", 0.038, 0.034, 0.565, segments=20,
            location=(0.305, by, 0.0), rotation=(0.0, math.radians(90.0), 0.0),
            mat=mats["gunmetal"], parent=barrel, bevel=0.004,
        )
        add_cylinder(
            f"barrel_bore_{side}", 0.020, 0.020, 0.020, segments=16,
            location=(0.584, by, 0.0), rotation=(0.0, math.radians(90.0), 0.0),
            mat=mats["vent_dark"], parent=barrel, bevel=0.0,
        )

    return root, mats


def main() -> None:
    out_dir = Path("e:/Repositories/nuRA2/.tmp/asset3d_out/apoc")
    r1, m1 = build_apoc("soviet_red", parity_stage=1)
    render_asset_suite(
        "apoc", r1, m1, out_dir,
        iso_target=(0.08, 0.0, 0.28), iso_ortho_scale=1.72,
        hero_cam_loc=(1.78, -1.45, 1.08), rear_cam_loc=(-1.78, 1.45, 1.08),
        hero_target=(0.04, 0.0, 0.25), alt_team_color="allied_blue",
        stage_prefix="stage1",
    )
    r2, m2 = build_apoc("soviet_red", parity_stage=2)
    stats = render_asset_suite(
        "apoc", r2, m2, out_dir,
        iso_target=(0.08, 0.0, 0.28), iso_ortho_scale=1.72,
        hero_cam_loc=(1.78, -1.45, 1.08), rear_cam_loc=(-1.78, 1.45, 1.08),
        hero_target=(0.04, 0.0, 0.25), alt_team_color="allied_blue",
        samples_iso=40, samples_hero=64,
    )
    print(f"APOC DONE: {stats['triangles']} tris, {stats['glb_size_bytes']} bytes GLB")


if __name__ == "__main__":
    main()
