#!/usr/bin/env python3
"""
nuRA2 Legacy-Parity 2D-to-3D Builder — Civilian School Bus (bus).

Strictly inferred from retail bus.vxl + bus.hva (1.653 x 0.557 x 0.494 m)
with ZERO invented attachments:
  - Classic American conventional-nose school-bus ochre yellow body
  - Stepped forward engine hood with dark center strip, flat front radiator
    grille, recessed round headlights, front fenders, and black bumpers
  - Wraparound dark windshield, 8 rectangular side passenger windows per side
    with yellow mullions, black horizontal rub-rails, and rear emergency glass
  - Twin exterior side-view mirrors at A-pillars (explicitly visible in bus.vxl)
  - Four black rubber tires with light-grey steel hubcaps inside wheel arches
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


def _add_wheel(name: str, x: float, y: float, radius: float, width: float, mats: dict, parent) -> None:
    add_cylinder(
        f"{name}_tire", radius, radius, width, segments=20,
        location=(x, y, radius), rotation=(math.radians(90.0), 0.0, 0.0),
        mat=mats["rubber"], parent=parent, bevel=0.008,
    )
    add_cylinder(
        f"{name}_hub", radius * 0.56, radius * 0.56, width * 1.06, segments=16,
        location=(x, y, radius), rotation=(math.radians(90.0), 0.0, 0.0),
        mat=mats["wheel_hub"], parent=parent, bevel=0.003,
    )


def build_bus(parity_stage: int = 2):
    reset_scene()
    mats = create_material_library("neutral_white")

    root = make_empty("bus_root")
    body = make_empty("body", parent=root)

    # Exact bus.vxl extents: x in [-0.825, +0.827], y in [-0.275, +0.281], z in [0.0, 0.494]
    # 1. Main Passenger Coach Body (Stage 2 squares back roof corner & tightens wheel arch clearance!)
    rear_top_x = -0.808 if parity_stage == 2 else -0.765
    coach_prof = [
        (-0.820, 0.145),
        (0.495, 0.135),
        (0.495, 0.468),
        (0.455, 0.494),
        (rear_top_x, 0.494),
        (-0.820, 0.468),
    ]
    add_extruded_profile_y(
        "coach_body", coach_prof, y_center=0.0, width_y=0.515,
        mat=mats["bus_yellow"], parent=body, bevel=0.012,
    )

    # 2. Stepped Conventional Front Engine Hood & Front Fenders (x = +0.49..+0.815)
    hood_prof = [
        (0.475, 0.125),
        (0.812, 0.125),
        (0.812, 0.275),
        (0.765, 0.305),
        (0.475, 0.328),
    ]
    add_extruded_profile_y(
        "front_hood", hood_prof, y_center=0.0, width_y=0.355 if parity_stage == 2 else 0.46,
        mat=mats["bus_yellow"], parent=body, bevel=0.010,
    )
    # Sculpted lower front wheel fenders flanking the stepped hood (matches bus.vxl Top & Front Iso!)
    if parity_stage == 2:
        fender_prof = [
            (0.475, 0.125),
            (0.805, 0.125),
            (0.805, 0.245),
            (0.735, 0.272),
            (0.475, 0.278),
        ]
        for side, fy in (("l", 0.205), ("r", -0.205)):
            add_extruded_profile_y(
                f"front_fender_{side}", fender_prof, y_center=fy, width_y=0.105,
                mat=mats["bus_yellow"], parent=body, bevel=0.008,
            )

    # Dark center hood crease / intake stripe visible on top of hood in bus.vxl
    add_box("hood_center_strip", (0.24, 0.085, 0.016), location=(0.64, 0.0, 0.318), rotation=(0.0, math.radians(4.0), 0.0), mat=mats["vent_dark"], parent=body, bevel=0.002)
    # Front dark radiator grille & twin recessed round headlights (exact bus.vxl nose!)
    add_box("front_grille", (0.025, 0.235, 0.115), location=(0.810, 0.0, 0.210), mat=mats["vent_dark"], parent=body, bevel=0.003)
    for sgn in (-1.0, 1.0):
        add_cylinder(
            f"headlight_{'l' if sgn > 0 else 'r'}", 0.028, 0.028, 0.024, segments=14,
            location=(0.806, sgn * 0.195, 0.212), rotation=(0.0, math.radians(90.0), 0.0),
            mat=mats["vent_dark"], parent=body, bevel=0.002,
        )
    # Black front & rear steel bumpers + dark lower underbody chassis
    add_box("front_bumper", (0.045, 0.515, 0.052), location=(0.818, 0.0, 0.125), mat=mats["rubber"], parent=body, bevel=0.005)
    add_box("rear_bumper", (0.042, 0.515, 0.052), location=(-0.822, 0.0, 0.145), mat=mats["rubber"], parent=body, bevel=0.005)
    add_box("chassis_floor", (1.42, 0.42, 0.065), location=(-0.06, 0.0, 0.115), mat=mats["rubber"], parent=body, bevel=0.004)

    # 3. Dark Wraparound Front Windshield & 8 Side Passenger Windows per side
    add_box("windshield", (0.032, 0.445, 0.125), location=(0.492, 0.0, 0.392), mat=mats["auto_glass"], parent=body, bevel=0.003)
    # Central narrow vertical windshield divider pillar
    add_box("windshield_pillar", (0.038, 0.024, 0.128), location=(0.494, 0.0, 0.392), mat=mats["bus_yellow"], parent=body, bevel=0.002)

    # Continuous dark passenger window band recessed slightly along both sides, subdivided by 8 crisp yellow mullions
    for side, wy in (("l", 0.254), ("r", -0.254)):
        add_box(f"win_band_{side}", (1.16, 0.024, 0.118), location=(-0.155, wy, 0.388), mat=mats["auto_glass_tinted"], parent=body, bevel=0.002)
        if parity_stage == 2:
            for k in range(8):
                px = -0.64 + k * 0.142
                add_box(f"win_mullion_{side}_{k}", (0.026, 0.032, 0.122), location=(px, wy, 0.388), mat=mats["bus_yellow"], parent=body, bevel=0.002)
        # Signature thin black horizontal rub-rail below the windows (exact Side Profile!)
        add_box(f"rub_rail_{side}", (1.28, 0.026, 0.020), location=(-0.16, wy + (0.005 if wy > 0 else -0.005), 0.312), mat=mats["rubber"], parent=body, bevel=0.002)
        # Subtle dark roof-edge trim strip visible in Top Plan of bus.vxl
        add_box(f"roof_trim_{side}", (1.22, 0.018, 0.016), location=(-0.16, wy - (0.018 if wy > 0 else -0.018), 0.492), mat=mats["rubber"], parent=body, bevel=0.001)

    # Rear flat emergency window (visible on back face)
    add_box("rear_window", (0.025, 0.38, 0.115), location=(-0.818, 0.0, 0.388), mat=mats["auto_glass_tinted"], parent=body, bevel=0.002)

    # Twin Exterior Side-View Mirrors protruding cleanly at A-pillars (exact match to bus.vxl Top & Front Iso!)
    if parity_stage == 2:
        for side, sgn in (("l", 1.0), ("r", -1.0)):
            add_box(f"mirror_arm_{side}", (0.018, 0.055, 0.014), location=(0.515, sgn * 0.258, 0.335), mat=mats["rubber"], parent=body, bevel=0.001)
            add_box(f"mirror_head_{side}", (0.026, 0.022, 0.068), location=(0.520, sgn * 0.280, 0.355), mat=mats["rubber"], parent=body, bevel=0.003)

    # 4. Dark Wheel-Well Arch Cavities & 4 Rubber Tires with Steel Hubcaps (Stage 2 tightens tire radius to match bus.vxl sill!)
    w_rad = 0.104 if parity_stage == 2 else 0.118
    for ax_tag, ax in (("front", 0.565), ("rear", -0.345)):
        for side, wy in (("l", 0.215), ("r", -0.215)):
            _add_wheel(f"wheel_{ax_tag}_{side}", ax, wy, radius=w_rad, width=0.084, mats=mats, parent=body)
            add_cylinder(
                f"arch_{ax_tag}_{side}", w_rad + 0.016, w_rad + 0.016, 0.068, segments=18,
                location=(ax, wy * 1.04, w_rad + 0.004), rotation=(math.radians(90.0), 0.0, 0.0),
                mat=mats["vent_dark"], parent=body, bevel=0.002,
            )

    return root, mats


def main() -> None:
    out_dir = Path("e:/Repositories/nuRA2/.tmp/asset3d_out/bus")
    r1, m1 = build_bus(parity_stage=1)
    render_asset_suite(
        "bus", r1, m1, out_dir,
        iso_target=(0.0, 0.0, 0.24), iso_ortho_scale=1.78,
        hero_cam_loc=(1.85, -1.50, 1.02), rear_cam_loc=(-1.85, 1.50, 1.02),
        hero_target=(0.0, 0.0, 0.23), alt_team_color=None,
        stage_prefix="stage1",
    )
    r2, m2 = build_bus(parity_stage=2)
    stats = render_asset_suite(
        "bus", r2, m2, out_dir,
        iso_target=(0.0, 0.0, 0.24), iso_ortho_scale=1.78,
        hero_cam_loc=(1.85, -1.50, 1.02), rear_cam_loc=(-1.85, 1.50, 1.02),
        hero_target=(0.0, 0.0, 0.23), alt_team_color=None,
        samples_iso=40, samples_hero=64,
    )
    print(f"BUS DONE: {stats['triangles']} tris, {stats['glb_size_bytes']} bytes GLB")


if __name__ == "__main__":
    main()
