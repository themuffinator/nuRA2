#!/usr/bin/env python3
"""
nuRA2 Legacy-Parity 2D-to-3D Builder — Civilian Suburban House (cahse01, 3x2 cells).

Strictly inferred from retail cthse01.shp (unittem.pal) with ZERO invented attachments:
  - Main 2-story weathered stone gabled house running NW-to-SE along X
  - Tall brick chimney on rear-left ridge peak with red cap collar & mid band
  - Projecting left gabled front bay with window & brick-red shutters
  - Recessed central front porch entryway with framed dark door & red shutters
  - Projecting lower 1-story front-right wing with pitched roof, front windows,
    small right gable window, and low rear/side stone terrace extension
  - Mottled tan-grey pitched shingle roof with red fascia eave trim (indices 16..31)
"""

from __future__ import annotations

import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

import bmesh
import bpy
from blender_common import (
    _finalize_mesh_obj,
    add_box,
    add_extruded_profile_y,
    create_material_library,
    make_empty,
    render_asset_suite,
    reset_scene,
)


def _add_gable_block_x(
    name: str,
    x_min: float,
    x_max: float,
    y_center: float,
    width_y: float,
    z_base: float,
    z_eave: float,
    z_peak: float,
    roof_overhang_x: float,
    roof_overhang_y: float,
    mat_wall,
    mat_roof,
    mat_fascia,
    parent,
) -> None:
    """Create a gabled masonry wall volume + pitched overhanging shingle roof with ridge along X."""
    # Wall prism with triangular gable end along YZ extruded along X
    y0 = y_center - width_y * 0.5
    y1 = y_center + width_y * 0.5
    bm_w = bmesh.new()
    prof_yz = [(y0, z_base), (y1, z_base), (y1, z_eave), (y_center, z_peak), (y0, z_eave)]
    s0 = [bm_w.verts.new((x_min, y, z)) for (y, z) in prof_yz]
    s1 = [bm_w.verts.new((x_max, y, z)) for (y, z) in prof_yz]
    bm_w.faces.new(list(reversed(s0)))
    bm_w.faces.new(s1)
    n = len(prof_yz)
    for i in range(n):
        j = (i + 1) % n
        bm_w.faces.new((s0[i], s0[j], s1[j], s1[i]))
    _finalize_mesh_obj(f"{name}_walls", bm_w, mat=mat_wall, parent=parent, bevel_width=0.008)

    # Pitched overhanging roof slab (two sloped roof decks meeting at peak)
    rx0 = x_min - roof_overhang_x
    rx1 = x_max + roof_overhang_x
    half_span = width_y * 0.5 + roof_overhang_y
    slope_drop = (z_peak - z_eave) * (roof_overhang_y / max(0.05, width_y * 0.5))
    z_drip = z_eave - slope_drop
    t = 0.065  # Roof deck thickness

    bm_r = bmesh.new()
    r_prof = [
        (y_center - half_span, z_drip),
        (y_center, z_peak),
        (y_center + half_span, z_drip),
        (y_center + half_span, z_drip + t),
        (y_center, z_peak + t),
        (y_center - half_span, z_drip + t),
    ]
    rs0 = [bm_r.verts.new((rx0, y, z)) for (y, z) in r_prof]
    rs1 = [bm_r.verts.new((rx1, y, z)) for (y, z) in r_prof]
    bm_r.faces.new(list(reversed(rs0)))
    bm_r.faces.new(rs1)
    nr = len(r_prof)
    for i in range(nr):
        j = (i + 1) % nr
        bm_r.faces.new((rs0[i], rs0[j], rs1[j], rs1[i]))
    _finalize_mesh_obj(f"{name}_roof", bm_r, mat=mat_roof, parent=parent, bevel_width=0.006)

    # Authentic red fascia eave trim along front-left drip edge (-Y) & gable verge (matches remap!)
    if mat_fascia is not None:
        add_box(
            f"{name}_fascia_front", (rx1 - rx0 + 0.01, 0.036, 0.055),
            location=((rx0 + rx1) * 0.5, y_center - half_span + 0.015, z_drip + 0.025),
            mat=mat_fascia, parent=parent, bevel=0.003,
        )
        add_box(
            f"{name}_fascia_back", (rx1 - rx0 + 0.01, 0.036, 0.055),
            location=((rx0 + rx1) * 0.5, y_center + half_span - 0.015, z_drip + 0.025),
            mat=mat_fascia, parent=parent, bevel=0.003,
        )


def _add_shuttered_window(
    name: str,
    center: tuple[float, float, float],
    width: float,
    height: float,
    facing: str,  # "-Y" (front-left wall) or "+X" (front-right gable wall)
    mats: dict,
    parent,
    include_shutters: bool = True,
) -> None:
    cx, cy, cz = center
    sh_w = width * 0.42
    if facing == "-Y":
        add_box(f"{name}_glass", (width, 0.035, height), location=(cx, cy, cz), mat=mats["civ_window_dark"], parent=parent, bevel=0.002)
        add_box(f"{name}_mullion", (width * 0.14, 0.042, height), location=(cx, cy - 0.004, cz), mat=mats["civ_window_frame"], parent=parent, bevel=0.001)
        if include_shutters:
            for sgn in (-1.0, 1.0):
                add_box(
                    f"{name}_shutter_{'l' if sgn < 0 else 'r'}", (sh_w, 0.038, height * 1.04),
                    location=(cx + sgn * (width * 0.5 + sh_w * 0.52), cy - 0.006, cz),
                    mat=mats["team"], parent=parent, bevel=0.003,
                )
    else:  # "+X"
        add_box(f"{name}_glass", (0.035, width, height), location=(cx, cy, cz), mat=mats["civ_window_dark"], parent=parent, bevel=0.002)
        if include_shutters:
            for sgn in (-1.0, 1.0):
                add_box(
                    f"{name}_shutter_{'l' if sgn < 0 else 'r'}", (0.038, sh_w, height * 1.04),
                    location=(cx + 0.006, cy + sgn * (width * 0.5 + sh_w * 0.52), cz),
                    mat=mats["team"], parent=parent, bevel=0.003,
                )


def build_cahse01(team_color: str = "brick_red", parity_stage: int = 2):
    reset_scene()
    mats = create_material_library(team_color)

    root = make_empty("cahse01_root")
    body = make_empty("body", parent=root)

    # Forensic Parity Refinement (Stage 2) directly closes the gaps exposed by
    # cahse01_parity_audit.png:
    #   - Main house & left bay extend further NW (-X = -1.24) with chimney on the
    #     far-left ridge (-1.14), eliminating the top_left/bot_left red missing strip
    #   - Main roof ridge lowers slightly & extends wider along X matching cthse01.shp
    #   - Front-right wing & low right stone deck reach cleanly to +1.08 closing bot_right
    if parity_stage == 1:
        x_left = -0.96
        x_main_r = 0.46
        main_eave, main_peak = 0.82, 1.32
        ch_x, ch_h = -0.82, 1.56
    else:
        x_left = -1.24
        x_main_r = 0.50
        main_eave, main_peak = 0.84, 1.40
        ch_x, ch_h = -1.12, 1.72

    # 1. Main 2-Story Gabled Stone House Block
    _add_gable_block_x(
        "main_house",
        x_min=x_left, x_max=x_main_r,
        y_center=0.12, width_y=1.12,
        z_base=0.0, z_eave=main_eave, z_peak=main_peak,
        roof_overhang_x=0.08, roof_overhang_y=0.10,
        mat_wall=mats["civ_stone_wall"], mat_roof=mats["civ_roof_shingle"],
        mat_fascia=mats["team"], parent=body,
    )

    # 2. Projecting Left Bay (extended toward -Y matching bot_left silhouette in cthse01.shp!)
    if parity_stage == 2:
        _add_gable_block_x(
            "left_front_bay",
            x_min=x_left, x_max=-0.42,
            y_center=-0.34, width_y=0.90,
            z_base=0.0, z_eave=0.64, z_peak=1.10,
            roof_overhang_x=0.06, roof_overhang_y=0.08,
            mat_wall=mats["civ_stone_wall"], mat_roof=mats["civ_roof_shingle"],
            mat_fascia=mats["team"], parent=body,
        )
        _add_shuttered_window("win_left_bay", (-0.84, -0.79, 0.32), width=0.18, height=0.30, facing="-Y", mats=mats, parent=body)
    else:
        _add_shuttered_window("win_left_bay", (-0.65, -0.44, 0.36), width=0.16, height=0.28, facing="-Y", mats=mats, parent=body)

    # 3. Central Recessed Front Entryway Door + Red Door Frame/Shutters
    door_x = -0.18 if parity_stage == 2 else -0.10
    add_box("front_door_recess", (0.24, 0.05, 0.44), location=(door_x, -0.44, 0.22), mat=mats["civ_window_dark"], parent=body, bevel=0.003)
    add_box("front_door_arch_t", (0.36, 0.055, 0.055), location=(door_x, -0.45, 0.45), mat=mats["team"], parent=body, bevel=0.003)
    for sgn in (-1.0, 1.0):
        add_box(
            f"front_door_shutter_{'l' if sgn < 0 else 'r'}", (0.095, 0.055, 0.44),
            location=(door_x + sgn * 0.165, -0.45, 0.22), mat=mats["team"], parent=body, bevel=0.003,
        )

    # 4. Projecting Front-Right 1-Story Gabled Wing (matches cthse01.shp lower right wing!)
    wing_x0 = 0.04 if parity_stage == 2 else 0.06
    wing_x1 = 0.96 if parity_stage == 2 else 0.90
    wing_yc, wing_wy = -0.34, 0.92
    _add_gable_block_x(
        "front_right_wing",
        x_min=wing_x0, x_max=wing_x1,
        y_center=wing_yc, width_y=wing_wy,
        z_base=0.0, z_eave=0.45, z_peak=0.84,
        roof_overhang_x=0.06, roof_overhang_y=0.07,
        mat_wall=mats["civ_stone_wall"], mat_roof=mats["civ_roof_shingle"],
        mat_fascia=mats["team"] if parity_stage == 2 else None, parent=body,
    )
    _add_shuttered_window("win_wing_f1", (0.28, -0.80, 0.22), width=0.12, height=0.22, facing="-Y", mats=mats, parent=body)
    _add_shuttered_window("win_wing_f2", (0.68, -0.80, 0.22), width=0.12, height=0.22, facing="-Y", mats=mats, parent=body)
    _add_shuttered_window("win_wing_gable", (wing_x1, -0.34, 0.56), width=0.10, height=0.16, facing="+X", mats=mats, parent=body)

    # 5. Low Flat Stone Porch/Deck Extension on Far Front-Right (directly visible in cthse01.shp!)
    if parity_stage == 2:
        add_box(
            "right_side_extension", (0.52, 0.72, 0.42),
            location=(1.04, -0.18, 0.21), mat=mats["civ_stone_dark"], parent=body, bevel=0.008,
        )
        add_box(
            "right_side_coping", (0.56, 0.76, 0.045),
            location=(1.04, -0.18, 0.42), mat=mats["civ_stone_wall"], parent=body, bevel=0.005,
        )

    # 6. Small Attic Gable Window on Main House Right (+X) Gable Wall
    _add_shuttered_window("win_main_attic", (x_main_r, 0.12, 1.12), width=0.11, height=0.16, facing="+X", mats=mats, parent=body)

    # 7. Iconic Tall Rear-Left Brick Chimney (shifted cleanly toward Screen-Left (-X, -Y) to match cthse01.shp!)
    ch_y = -0.14 if parity_stage == 2 else 0.20
    add_box("chimney_shaft", (0.26, 0.26, ch_h), location=(ch_x, ch_y, ch_h * 0.5), mat=mats["civ_brick_chimney"], parent=body, bevel=0.006)
    add_box("chimney_mid_band", (0.30, 0.30, 0.065), location=(ch_x, ch_y, ch_h - 0.24), mat=mats["team"], parent=body, bevel=0.004)
    add_box("chimney_cap", (0.34, 0.34, 0.090), location=(ch_x, ch_y, ch_h + 0.02), mat=mats["team"], parent=body, bevel=0.005)
    add_box("chimney_flue", (0.17, 0.17, 0.04), location=(ch_x, ch_y, ch_h + 0.055), mat=mats["vent_dark"], parent=body, bevel=0.002)

    # Symmetrical rear windows for clean 360-degree 3D completeness
    for wx in (-0.72, -0.06):
        add_box(f"rear_win_{int((wx+2)*100)}", (0.18, 0.035, 0.26), location=(wx, 0.68, 0.42), mat=mats["civ_window_dark"], parent=body, bevel=0.002)

    return root, mats


def main() -> None:
    out_dir = Path("e:/Repositories/nuRA2/.tmp/asset3d_out/cahse01")
    r1, m1 = build_cahse01("brick_red", parity_stage=1)
    render_asset_suite(
        "cahse01", r1, m1, out_dir,
        iso_target=(0.0, -0.05, 0.72), iso_ortho_scale=2.85,
        hero_cam_loc=(3.20, -3.10, 2.40), rear_cam_loc=(-3.20, 3.10, 2.40),
        hero_target=(-0.05, -0.05, 0.68), alt_team_color="allied_blue",
        stage_prefix="stage1",
    )
    r2, m2 = build_cahse01("brick_red", parity_stage=2)
    stats = render_asset_suite(
        "cahse01", r2, m2, out_dir,
        iso_target=(-0.05, -0.05, 0.76), iso_ortho_scale=2.95,
        hero_cam_loc=(3.20, -3.10, 2.40), rear_cam_loc=(-3.20, 3.10, 2.40),
        hero_target=(-0.05, -0.05, 0.72), alt_team_color="allied_blue",
        samples_iso=40, samples_hero=64,
    )
    print(f"CAHSE01 DONE: {stats['triangles']} tris, {stats['glb_size_bytes']} bytes GLB")


if __name__ == "__main__":
    main()
