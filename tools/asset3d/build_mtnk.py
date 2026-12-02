#!/usr/bin/env python3
"""
nuRA2 Legacy-Parity 2D-to-3D Builder — Allied Grizzly Battle Tank (mtnk).

Strictly inferred from retail gtnk.vxl + gtnktur.vxl + gtnkbarl.vxl with ZERO
invented attachments (no pintle MG, no glowing headlights, no smoke pods, no antenna).
  - Stage 1: Initial blockout (full-length center hull overhanging rear U-notch,
    brighter silver armor, tall antenna).
  - Stage 2: Legacy-Parity Refinement closing real silhouette & palette gaps
    observed in gtnk.vxl's 4-view blueprint (deeply recessed center-rear U-notch
    between track sponsons, recessed sloped bow glacis, authentic slate-lavender
    steel armor palette, stepped low-profile turret with rounded cupola & blue
    rear shoulder panels, and clean straight matte 105mm main barrel).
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


def build_mtnk(team_color: str = "allied_blue", parity_stage: int = 2):
    reset_scene()
    mats = create_material_library(team_color)

    if parity_stage == 1:
        mats["allied_armor"] = make_pbr_material("Stage1_Allied", (0.58, 0.62, 0.68), metallic=0.42, roughness=0.36)
        mats["allied_armor_light"] = make_pbr_material("Stage1_AlliedLight", (0.70, 0.73, 0.78), metallic=0.38, roughness=0.32)

    root = make_empty("mtnk_root")
    body = make_empty("body", parent=root)
    turret = make_empty("turret", location=(0.0, 0.0, 0.252), parent=root)
    barrel = make_empty("barrel", location=(0.185, 0.0, 0.048), parent=turret)

    # 1. Dual Heavy Track Pods & Armored Sponsons (exact gtnk.vxl bounds)
    for side, y_c in (("left", 0.238), ("right", -0.238)):
        add_track_unit(
            f"track_{side}",
            x_min=-0.525, x_max=0.335,
            y_center=y_c, width_y=0.168,
            z_min=0.0, z_max=0.160,
            num_wheels=5,
            mat_rubber=mats["rubber"], mat_metal=mats["gunmetal"],
            parent=body,
        )
        sponson_profile = [
            (-0.555, 0.132),
            (0.360, 0.132),
            (0.376, 0.188),
            (0.315, 0.246),
            (-0.495, 0.250),
            (-0.562, 0.205),
        ]
        add_extruded_profile_y(
            f"sponson_{side}", sponson_profile, y_center=y_c, width_y=0.204,
            mat=mats["allied_armor"], parent=body, bevel=0.007,
        )
        sign = 1.0 if y_c > 0 else -1.0
        add_box(
            f"skirt_outer_{side}", (0.80, 0.024, 0.088),
            location=(-0.095, y_c + sign * 0.100, 0.155),
            mat=mats["allied_armor_light"], parent=body, bevel=0.004,
        )
        # Signature bold Team-Color band wrapping forward-mid sponson (exact gtnk.vxl remap!)
        add_box(
            f"sponson_team_band_{side}", (0.175, 0.214, 0.118),
            location=(0.090, y_c, 0.195),
            mat=mats["team"], parent=body, bevel=0.005,
        )
        # Sloped front sponson nose plate (NO invented glowing headlights!)
        add_box(
            f"fender_nose_{side}", (0.125, 0.188, 0.030),
            location=(0.318, y_c, 0.214),
            rotation=(0.0, math.radians(22.0), 0.0),
            mat=mats["allied_armor_light"], parent=body, bevel=0.004,
        )
        # Rear dark slatted louver cooling grille recessed atop each sponson (exact Top Plan!)
        add_vent_grille(
            f"sponson_vent_{side}",
            center=(-0.365, y_c, 0.250),
            size=(0.24, 0.132, 0.016),
            slat_count=5, slat_axis="X",
            mat_frame=mats["allied_armor_dark"], mat_recess=mats["vent_dark"],
            parent=body,
        )

    # 2. Central Hull — Stage 2 carves authentic recessed rear U-notch & recessed bow glacis!
    hull_x_min = -0.520 if parity_stage == 1 else -0.365
    hull_x_top_min = -0.460 if parity_stage == 1 else -0.320
    hull_profile = [
        (hull_x_min, 0.085),
        (0.245, 0.085),
        (0.320, 0.150),
        (0.215, 0.242),
        (hull_x_top_min, 0.246),
        (hull_x_min - 0.015, 0.185),
    ]
    add_extruded_profile_y(
        "hull_core", hull_profile, y_center=0.0, width_y=0.310,
        mat=mats["allied_armor_dark"], parent=body, bevel=0.007,
    )
    # Recessed sloped front bow glacis team-color stripe (directly visible in gtnk.vxl!)
    add_box(
        "hull_bow_team_plate", (0.140, 0.265, 0.030),
        location=(0.235, 0.0, 0.198),
        rotation=(0.0, math.radians(30.0), 0.0),
        mat=mats["team"], parent=body, bevel=0.004,
    )
    add_cylinder(
        "turret_ring_collar", 0.168, 0.168, 0.032, segments=24,
        location=(-0.015, 0.0, 0.246), mat=mats["gunmetal"], parent=body, bevel=0.003,
    )

    # 3. Articulated Low-Profile Faceted Turret (exact match to gtnktur.vxl!)
    turret_pts = [
        (0.285, -0.072),
        (0.285, 0.072),
        (0.105, 0.168),
        (-0.215, 0.162),
        (-0.348, 0.122),
        (-0.348, -0.122),
        (-0.215, -0.162),
        (0.105, -0.168),
    ]
    add_extruded_poly_z(
        "turret_hull", turret_pts, z_min=0.0, z_max=0.105, top_scale=0.86,
        top_shift_xy=(-0.012, 0.0), mat=mats["allied_armor_light"], parent=turret, bevel=0.009,
    )
    # Authentic blue team-color shoulder panels along turret flanks/rear (matches gtnktur.vxl!)
    for side, sy in (("l", 0.145), ("r", -0.145)):
        add_box(
            f"turret_team_cheek_{side}", (0.165, 0.036, 0.068),
            location=(-0.115, sy, 0.058),
            rotation=(0.0, 0.0, math.radians(-3.0 if sy > 0 else 3.0)),
            mat=mats["team"], parent=turret, bevel=0.004,
        )
    # Raised central rounded cupola ring & dark recessed top hatch (exact gtnktur.vxl roof!)
    add_cylinder(
        "commander_cupola", 0.088, 0.078, 0.044, segments=22,
        location=(-0.025, 0.0, 0.122), mat=mats["allied_armor"], parent=turret, bevel=0.005,
    )
    add_cylinder(
        "commander_hatch", 0.052, 0.050, 0.016, segments=18,
        location=(-0.025, 0.0, 0.146), mat=mats["allied_armor_dark"], parent=turret, bevel=0.002,
    )
    # Rear turret bustle deck box
    add_box(
        "turret_bustle_box", (0.090, 0.215, 0.066),
        location=(-0.330, 0.0, 0.062),
        mat=mats["allied_armor_dark"], parent=turret, bevel=0.005,
    )
    if parity_stage == 1:
        # Stage 1 baseline had tall antenna & smoke pods (removed in Stage 2 zero-invention parity!)
        add_cylinder(
            "stage1_antenna", 0.007, 0.003, 0.17, segments=8,
            location=(-0.29, 0.095, 0.185), mat=mats["gunmetal"], parent=turret, bevel=0.0,
        )

    # 4. Articulated Straight 105mm Cannon Barrel (exact clean profile of gtnkbarl.vxl!)
    add_box(
        "gun_mantlet", (0.105, 0.098, 0.068),
        location=(0.038, 0.0, 0.0), mat=mats["allied_armor_dark"], parent=barrel, bevel=0.006,
    )
    add_cylinder(
        "barrel_tube", 0.032, 0.028, 0.505, segments=20,
        location=(0.315, 0.0, 0.0), rotation=(0.0, math.radians(90.0), 0.0),
        mat=mats["allied_armor_dark"], parent=barrel, bevel=0.003,
    )
    add_cylinder(
        "barrel_muzzle_bore", 0.016, 0.016, 0.018, segments=16,
        location=(0.562, 0.0, 0.0), rotation=(0.0, math.radians(90.0), 0.0),
        mat=mats["vent_dark"], parent=barrel, bevel=0.0,
    )

    return root, mats


def main() -> None:
    out_dir = Path("e:/Repositories/nuRA2/.tmp/asset3d_out/mtnk")
    r1, m1 = build_mtnk("allied_blue", parity_stage=1)
    render_asset_suite(
        "mtnk", r1, m1, out_dir,
        iso_target=(0.08, 0.0, 0.19), iso_ortho_scale=1.55,
        hero_cam_loc=(1.55, -1.25, 0.92), rear_cam_loc=(-1.55, 1.25, 0.92),
        hero_target=(0.04, 0.0, 0.19), alt_team_color="gold",
        stage_prefix="stage1",
    )
    r2, m2 = build_mtnk("allied_blue", parity_stage=2)
    stats = render_asset_suite(
        "mtnk", r2, m2, out_dir,
        iso_target=(0.08, 0.0, 0.19), iso_ortho_scale=1.55,
        hero_cam_loc=(1.55, -1.25, 0.92), rear_cam_loc=(-1.55, 1.25, 0.92),
        hero_target=(0.04, 0.0, 0.19), alt_team_color="gold",
        samples_iso=40, samples_hero=64,
    )
    print(f"MTNK DONE: {stats['triangles']} tris, {stats['glb_size_bytes']} bytes GLB")


if __name__ == "__main__":
    main()
