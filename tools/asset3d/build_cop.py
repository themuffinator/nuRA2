#!/usr/bin/env python3
"""
nuRA2 Legacy-Parity 2D-to-3D Builder — Civilian Police Car (cop).

Strictly inferred from retail cop.vxl + cop.hva (1.028 x 0.407 x 0.354 m)
with ZERO invented attachments:
  - Classic 1990s black-and-white American sedan cruiser:
      * Charcoal-black sloped hood & front fenders (+X)
      * Crisp bright-white center doors & white roof with blue A-pillar trim
      * Charcoal-black rear quarter panels & flat trunk deck (-X)
  - Dark raked windshield, side windows & rear window
  - Iconic roof lightbar: RED dome on Left (+Y), BLUE dome on Right (-Y),
    white center bridge (exact polarity verified against cop.vxl Top & Iso!)
  - Warm yellow headlights, front grille, pale-green/white front license plate,
    red rear taillights, and 4 black tires with dark-grey rims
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
    create_material_library,
    make_empty,
    render_asset_suite,
    reset_scene,
)


def _add_car_wheel(name: str, x: float, y: float, radius: float, width: float, mats: dict, parent) -> None:
    add_cylinder(
        f"{name}_tire", radius, radius, width, segments=20,
        location=(x, y, radius), rotation=(math.radians(90.0), 0.0, 0.0),
        mat=mats["rubber"], parent=parent, bevel=0.006,
    )
    add_cylinder(
        f"{name}_rim", radius * 0.54, radius * 0.54, width * 1.06, segments=14,
        location=(x, y, radius), rotation=(math.radians(90.0), 0.0, 0.0),
        mat=mats["wheel_hub"], parent=parent, bevel=0.002,
    )


def build_cop(parity_stage: int = 2):
    reset_scene()
    mats = create_material_library("neutral_white")

    root = make_empty("cop_root")
    body = make_empty("body", parent=root)
    lightbar = make_empty("emissive_lightbar", parent=root)

    # Exact cop.vxl bounds: x in [-0.524, +0.504], y in [-0.207, +0.200], z in [0.0, 0.354]
    w_body = 0.396

    # 1. Black Front Hood & Front Fenders (x = +0.16..+0.50)
    front_prof = [
        (0.155, 0.072),
        (0.498, 0.075),
        (0.504, 0.145),
        (0.455, 0.188),
        (0.155, 0.215),
    ]
    add_extruded_profile_y(
        "front_hood_body", front_prof, y_center=0.0, width_y=w_body,
        mat=mats["cop_black"], parent=body, bevel=0.012,
    )

    # 2. Bright White Center Door Section (x = -0.22..+0.16)
    mid_prof = [
        (-0.225, 0.072),
        (0.160, 0.072),
        (0.160, 0.215),
        (-0.225, 0.215),
    ]
    add_extruded_profile_y(
        "mid_doors_white", mid_prof, y_center=0.0, width_y=w_body + 0.002,
        mat=mats["cop_white"], parent=body, bevel=0.008,
    )
    # Subtle periwinkle-blue vertical door-front seam trim visible in cop.vxl Side & Iso!
    if parity_stage == 2:
        add_box("door_trim_blue", (0.022, w_body + 0.008, 0.135), location=(0.152, 0.0, 0.142), mat=mats["cop_trim_blue"], parent=body, bevel=0.002)

    # 3. Black Rear Quarter Panels & Flat Trunk Deck (x = -0.52..-0.22)
    rear_prof = [
        (-0.520, 0.085),
        (-0.220, 0.072),
        (-0.220, 0.215),
        (-0.485, 0.208),
        (-0.520, 0.175),
    ]
    add_extruded_profile_y(
        "rear_trunk_body", rear_prof, y_center=0.0, width_y=w_body,
        mat=mats["cop_black"], parent=body, bevel=0.012,
    )

    # 4. Greenhouse Cabin (Stage 2 matches exact roof height & wider red/blue lightbar domes of cop.vxl!)
    roof_z = 0.312 if parity_stage == 2 else 0.296
    cabin_prof = [
        (-0.315, 0.205),
        (0.205, 0.205),
        (0.095, roof_z),
        (-0.195, roof_z),
    ]
    add_extruded_profile_y(
        "cabin_glass", cabin_prof, y_center=0.0, width_y=0.342,
        mat=mats["auto_glass"], parent=body, bevel=0.008,
    )
    add_box("cabin_roof_white", (0.295, 0.336, 0.028), location=(-0.050, 0.0, roof_z - 0.004), mat=mats["cop_white"], parent=body, bevel=0.008)
    if parity_stage == 2:
        for sgn in (-1.0, 1.0):
            add_box(f"b_pillar_{'l' if sgn > 0 else 'r'}", (0.032, 0.024, 0.100), location=(-0.035, sgn * 0.166, 0.256), mat=mats["cop_white"], parent=body, bevel=0.003)
            add_box(f"a_pillar_{'l' if sgn > 0 else 'r'}", (0.024, 0.024, 0.135), location=(0.140, sgn * 0.164, 0.256), rotation=(0.0, math.radians(-50.0), 0.0), mat=mats["cop_white"], parent=body, bevel=0.002)
            add_box(f"mirror_{'l' if sgn > 0 else 'r'}", (0.032, 0.042, 0.024), location=(0.145, sgn * 0.195, 0.215), mat=mats["cop_black"], parent=body, bevel=0.003)

    # 5. Iconic Vivid Red-Left (+Y) / Blue-Right (-Y) Roof Lightbar (exact scale & polarity in cop.vxl!)
    bar_x = -0.028
    bar_z = roof_z + 0.028
    bar_h = 0.054 if parity_stage == 2 else 0.036
    bar_l = 0.096 if parity_stage == 2 else 0.072
    add_box("lightbar_center", (bar_l * 0.85, 0.068, bar_h * 0.80), location=(bar_x, 0.0, bar_z), mat=mats["cop_white"], parent=lightbar, bevel=0.005)
    add_box("lightbar_red_left", (bar_l, 0.098, bar_h), location=(bar_x, 0.078, bar_z), mat=mats["cop_light_red"], parent=lightbar, bevel=0.015)
    add_box("lightbar_blue_right", (bar_l, 0.098, bar_h), location=(bar_x, -0.078, bar_z), mat=mats["cop_light_blue"], parent=lightbar, bevel=0.015)

    # 6. Authentic Nose & Rear Details from cop.vxl (warm headlights, front plate, red taillights)
    add_box("front_grille", (0.020, 0.18, 0.048), location=(0.502, 0.0, 0.132), mat=mats["wheel_hub"], parent=body, bevel=0.002)
    add_box("front_plate", (0.024, 0.068, 0.038), location=(0.504, 0.0, 0.118), mat=mats["plate_green"], parent=body, bevel=0.002)
    for sgn in (-1.0, 1.0):
        add_box(f"headlight_{'l' if sgn > 0 else 'r'}", (0.022, 0.062, 0.032), location=(0.496, sgn * 0.142, 0.132), mat=mats["glow_amber"], parent=body, bevel=0.003)
        add_box(f"taillight_{'l' if sgn > 0 else 'r'}", (0.022, 0.068, 0.042), location=(-0.518, sgn * 0.142, 0.155), mat=mats["taillight_red"], parent=body, bevel=0.003)
    # Subtle silver rear bumper tip (visible in Side Profile of cop.vxl)
    add_box("rear_bumper", (0.030, 0.392, 0.034), location=(-0.516, 0.0, 0.095), mat=mats["wheel_hub"], parent=body, bevel=0.004)
    add_box("front_bumper", (0.030, 0.392, 0.032), location=(0.500, 0.0, 0.090), mat=mats["rubber"], parent=body, bevel=0.004)

    # 7. Four Black Rubber Tires with Dark-Grey Rims (front x=+0.295, rear x=-0.295)
    for ax_tag, ax in (("front", 0.295), ("rear", -0.295)):
        for side, wy in (("l", 0.172), ("r", -0.172)):
            _add_car_wheel(f"wheel_{ax_tag}_{side}", ax, wy, radius=0.086, width=0.066, mats=mats, parent=body)

    return root, mats


def main() -> None:
    out_dir = Path("e:/Repositories/nuRA2/.tmp/asset3d_out/cop")
    r1, m1 = build_cop(parity_stage=1)
    render_asset_suite(
        "cop", r1, m1, out_dir,
        iso_target=(0.0, 0.0, 0.17), iso_ortho_scale=1.22,
        hero_cam_loc=(1.38, -1.15, 0.80), rear_cam_loc=(-1.38, 1.15, 0.80),
        hero_target=(0.0, 0.0, 0.16), alt_team_color=None,
        stage_prefix="stage1",
    )
    r2, m2 = build_cop(parity_stage=2)
    stats = render_asset_suite(
        "cop", r2, m2, out_dir,
        iso_target=(0.0, 0.0, 0.17), iso_ortho_scale=1.22,
        hero_cam_loc=(1.38, -1.15, 0.80), rear_cam_loc=(-1.38, 1.15, 0.80),
        hero_target=(0.0, 0.0, 0.16), alt_team_color=None,
        samples_iso=40, samples_hero=64,
    )
    print(f"COP DONE: {stats['triangles']} tris, {stats['glb_size_bytes']} bytes GLB")


if __name__ == "__main__":
    main()
