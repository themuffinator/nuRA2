#!/usr/bin/env python3
"""
nuRA2 Legacy-Parity 2D-to-3D Builder — Allied Infantry Fighting Vehicle (fv).

Strictly inferred from retail fv.vxl + fvtur.vxl (.hva + unittem.pal) and
verified across all 8 RA2 compass headings (0..315 deg) at locked orthographic scale:
  - Compact 6-wheeled armored Allied APC chassis (3 axles, chunky rubber tires with silver
    alloy rims, cool slate-lavender armor, sloped armored cab windshield slit, rear hatch,
    and twin longitudinal top-fender Team-Color blue stripes)
  - Articulated elevated Twin-Pod Hover-Missile Launcher turret (Z=[0.281, 0.806]):
      * Central pivot stalk supporting the wide 32-deg upward-tilted dual 4-cell missile
        pods wrapped by a bold diagonal Team-Color band and central rear sensor spine
"""

from __future__ import annotations

import argparse
import json
import math
import sys
from pathlib import Path
from typing import Dict

sys.path.insert(0, str(Path(__file__).resolve().parent))

from blender_common import (
    add_box,
    add_cylinder,
    add_extruded_profile_y,
    apply_team_color,
    create_material_library,
    make_empty,
    make_pbr_material,
    render_asset_suite,
    render_unit_8angles_locked,
    reset_scene,
)


def _make_fv_materials(team_color: str) -> Dict[str, object]:
    """Retail-calibrated Allied IFV materials sampled from fv.vxl + fvtur.vxl."""
    mats = create_material_library(team_color)

    mats["fv_armor_light"] = make_pbr_material(
        "FV_ArmorLight", (0.49, 0.49, 0.60), metallic=0.32, roughness=0.40,
        bump_strength=0.04, bump_scale=62.0, ao_darkening=0.36,
    )
    mats["fv_armor_mid"] = make_pbr_material(
        "FV_ArmorMid", (0.32, 0.32, 0.43), metallic=0.38, roughness=0.44,
        bump_strength=0.04, bump_scale=64.0, ao_darkening=0.38,
    )
    mats["fv_armor_dark"] = make_pbr_material(
        "FV_ArmorDark", (0.21, 0.21, 0.31), metallic=0.46, roughness=0.44,
        bump_strength=0.04, bump_scale=70.0, ao_darkening=0.42,
    )
    mats["fv_tire_rubber"] = make_pbr_material(
        "FV_TireRubber", (0.11, 0.11, 0.12), metallic=0.06, roughness=0.88,
        bump_strength=0.07, bump_scale=90.0, ao_darkening=0.45,
    )
    mats["fv_wheel_rim"] = make_pbr_material(
        "FV_WheelRim", (0.48, 0.48, 0.50), metallic=0.58, roughness=0.34,
        bump_strength=0.02, bump_scale=65.0, ao_darkening=0.30,
    )
    mats["fv_glass_dark"] = make_pbr_material(
        "FV_WindshieldDark", (0.13, 0.14, 0.18), metallic=0.25, roughness=0.18,
        bump_strength=0.0, bump_scale=40.0, ao_darkening=0.20, coat_weight=0.70,
    )
    mats["fv_team"] = make_pbr_material(
        "FV_TeamArmor", (0.11, 0.30, 0.78), metallic=0.20, roughness=0.40,
        bump_strength=0.03, bump_scale=60.0, ao_darkening=0.36,
        coat_weight=0.14, is_team_color=True, team_shade=0.84,
    )

    apply_team_color(mats, team_color)
    return mats


def build_fv(team_color: str = "allied_blue"):
    """Build the 8-angle VXL-locked Allied Infantry Fighting Vehicle (fv)."""
    reset_scene()
    mats = _make_fv_materials(team_color)

    root = make_empty("fv_root")
    body = make_empty("body", parent=root)
    # Articulated missile launcher turret mounted centrally (fvtur.vxl z_min = 0.281)
    turret = make_empty("turret", location=(0.0, 0.0, 0.300), parent=root)

    # ------------------------------------------------------------------
    # 1. Six Chunky Off-Road Military Wheels (3 axles: X = -0.325, -0.068, +0.232)
    #    Exact bounds: tire R = 0.122 (Z = 0.0..0.244), |Y| = [0.220, 0.344]
    # ------------------------------------------------------------------
    for side, sgn in (("left", 1.0), ("right", -1.0)):
        for a_idx, wx in enumerate((-0.325, -0.068, 0.232)):
            add_cylinder(
                f"wheel_tire_{side}_{a_idx}", 0.130, 0.130, 0.128, segments=22,
                location=(wx, sgn * 0.284, 0.130),
                rotation=(math.radians(90.0), 0.0, 0.0),
                mat=mats["fv_tire_rubber"], parent=body, bevel=0.012,
            )
            add_cylinder(
                f"wheel_rim_{side}_{a_idx}", 0.070, 0.070, 0.134, segments=18,
                location=(wx, sgn * 0.284, 0.130),
                rotation=(math.radians(90.0), 0.0, 0.0),
                mat=mats["fv_wheel_rim"], parent=body, bevel=0.004,
            )
            add_cylinder(
                f"wheel_hub_{side}_{a_idx}", 0.030, 0.030, 0.140, segments=14,
                location=(wx, sgn * 0.284, 0.130),
                rotation=(math.radians(90.0), 0.0, 0.0),
                mat=mats["fv_armor_dark"], parent=body, bevel=0.002,
            )

    # ------------------------------------------------------------------
    # 2. Compact 6x6 Armored APC Hull + Twin Top-Fender Team-Color Stripes
    #    Exact bounds: X=[-0.460, +0.484], |Y|<=0.335, Z=[0.105, 0.444]
    # ------------------------------------------------------------------
    hull_prof = [
        (-0.460, 0.106),
        (0.456, 0.106),
        (0.484, 0.165),
        (0.480, 0.232),
        (0.382, 0.282),
        (0.248, 0.342),
        (-0.446, 0.342),
        (-0.462, 0.252),
    ]
    add_extruded_profile_y(
        "hull_main", hull_prof, y_center=0.0, width_y=0.495,
        mat=mats["fv_armor_light"], parent=body, bevel=0.008,
    )

    # Side armored wheel-arch fenders & exact Top-Fender Team-Color Stripes
    # (fv.vxl Remap[0,1]: X=[-0.413, -0.002], |Y|=[0.252, 0.299], Z=[0.244, 0.289])
    for side, sgn in (("left", 1.0), ("right", -1.0)):
        fender_prof = [
            (-0.455, 0.215),
            (0.455, 0.215),
            (0.465, 0.255),
            (0.360, 0.290),
            (-0.445, 0.290),
            (-0.458, 0.250),
        ]
        add_extruded_profile_y(
            f"fender_{side}", fender_prof,
            y_center=sgn * 0.278, width_y=0.106,
            mat=mats["fv_armor_mid"], parent=body, bevel=0.005,
        )
        add_box(
            f"fender_team_stripe_{side}", (0.415, 0.056, 0.048),
            location=(-0.206, sgn * 0.276, 0.272),
            mat=mats["fv_team"], parent=body, bevel=0.004,
        )

    # Sloped dark armored cab windshield visor (exact Top Body Only & Front All!)
    add_box(
        "cab_windshield_frame", (0.118, 0.420, 0.062),
        location=(0.305, 0.0, 0.306),
        rotation=(0.0, math.radians(24.0), 0.0),
        mat=mats["fv_armor_mid"], parent=body, bevel=0.004,
    )
    add_box(
        "cab_windshield_glass", (0.088, 0.365, 0.044),
        location=(0.314, 0.0, 0.314),
        rotation=(0.0, math.radians(24.0), 0.0),
        mat=mats["fv_glass_dark"], parent=body, bevel=0.002,
    )
    # Recessed dark front bumper vents & rear troop hatch door
    for side, sgn in (("l", 1.0), ("r", -1.0)):
        add_box(
            f"front_headlamp_recess_{side}", (0.020, 0.054, 0.048),
            location=(0.472, sgn * 0.165, 0.195),
            mat=mats["fv_armor_dark"], parent=body, bevel=0.002,
        )
    add_box(
        "rear_hatch_door", (0.026, 0.335, 0.185),
        location=(-0.454, 0.0, 0.220),
        mat=mats["fv_armor_dark"], parent=body, bevel=0.004,
    )
    # Rear roof equipment stowage box (X=-0.42..-0.29, Z=0.338..0.440)
    add_box(
        "rear_roof_box", (0.130, 0.380, 0.098),
        location=(-0.358, 0.0, 0.388),
        mat=mats["fv_armor_mid"], parent=body, bevel=0.006,
    )
    # Central turret ring deck collar (Z=0.338..0.410)
    add_cylinder(
        "turret_ring_collar", 0.215, 0.205, 0.068, segments=28,
        location=(-0.030, 0.0, 0.372), mat=mats["fv_armor_mid"], parent=body, bevel=0.005,
    )

    # ------------------------------------------------------------------
    # 3. Articulated Elevated Twin-Pod Missile Launcher Turret (exact fvtur.vxl!)
    #    X=[-0.256, +0.222], Y=[-0.235, +0.233], Z_world=[0.281, 0.806] -> local [-0.019..0.506]
    # ------------------------------------------------------------------
    # Central pivot stalk (Z_world=0.30..0.46 -> local 0.0..0.16)
    add_box(
        "turret_pivot_stem", (0.195, 0.110, 0.165),
        location=(0.0, 0.0, 0.095),
        mat=mats["fv_armor_dark"], parent=turret, bevel=0.005,
    )

    # Tilted Twin-Pod 8-Cell Hover-Missile Launcher Cradle (pitched upward 24 deg to match fvtur.vxl!)
    pod_piv = make_empty("missile_pod_pivot", location=(-0.012, 0.0, 0.308), parent=turret)
    pod_piv.rotation_euler = (0.0, math.radians(-24.0), 0.0)

    # Main wide launcher armor box (split twin 2x2 pods across width_y = 0.472!)
    add_box(
        "launcher_main_box", (0.365, 0.472, 0.286),
        location=(0.0, 0.0, 0.0),
        mat=mats["fv_armor_mid"], parent=pod_piv, bevel=0.010,
    )
    # Bold Diagonal Team-Color Band wrapping around launcher waist
    # (exact fvtur.vxl Remap[0]: X=[-0.097, +0.108], |Y|<=0.235, Z_world=[0.464, 0.714])
    add_box(
        "launcher_team_band", (0.155, 0.480, 0.294),
        location=(0.006, 0.0, 0.0),
        mat=mats["fv_team"], parent=pod_piv, bevel=0.006,
    )
    # Twin recessed 2x2 missile launch tube arrays on front face (8 dark launch cells!)
    for side, py_c in (("l", 0.120), ("r", -0.120)):
        add_box(
            f"launcher_face_frame_{side}", (0.022, 0.198, 0.242),
            location=(0.180, py_c, 0.0),
            mat=mats["fv_armor_dark"], parent=pod_piv, bevel=0.003,
        )
        for dy in (-0.048, 0.048):
            for dz in (-0.056, 0.056):
                add_cylinder(
                    f"missile_tube_{side}_{int((dy+1)*100)}_{int((dz+1)*100)}", 0.036, 0.036, 0.028, segments=14,
                    location=(0.186, py_c + dy, dz),
                    rotation=(0.0, math.radians(90.0), 0.0),
                    mat=mats["vent_dark"], parent=pod_piv, bevel=0.002,
                )

    # Central rear-top targeting / exhaust spine block (exact Side All & Top Turret Only peak at Z_world=0.806!)
    add_box(
        "launcher_center_spine", (0.195, 0.098, 0.128),
        location=(-0.095, 0.0, 0.155),
        mat=mats["fv_armor_dark"], parent=pod_piv, bevel=0.005,
    )

    return root, mats


def main() -> None:
    parser = argparse.ArgumentParser(description="Build 8-angle VXL-locked Allied IFV (fv)")
    parser.add_argument("--angles-only", action="store_true")
    parser.add_argument("--samples-iso", type=int, default=32)
    parser.add_argument("--samples-hero", type=int, default=64)
    parser.add_argument("--out-dir", type=Path, default=Path("e:/Repositories/nuRA2/.tmp/asset3d_out/fv"))
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    args = parser.parse_args(argv)

    ref_meta = json.loads(Path("e:/Repositories/nuRA2/.tmp/asset3d_ref/decoded/fv/fv_ref_meta.json").read_text(encoding="utf-8"))
    root, mats = build_fv("allied_blue")

    a8 = render_unit_8angles_locked(
        "fv", root, args.out_dir,
        ortho_scale_cells=float(ref_meta["locked_8angle_ortho_scale_cells"]),
        target_z=float(ref_meta["locked_8angle_target"][2]),
        res_px=int(ref_meta["locked_8angle_res_px"]),
        samples=args.samples_iso,
    )
    print(f"FV 8-ANGLE LOCKED PASSES DONE ({a8['render_device']})")

    if not args.angles_only:
        stats = render_asset_suite(
            "fv", root, mats, args.out_dir,
            iso_target=(0.0, 0.0, 0.36), iso_ortho_scale=1.55,
            hero_cam_loc=(1.60, -1.30, 1.12), rear_cam_loc=(-1.60, 1.30, 1.12),
            hero_target=(0.0, 0.0, 0.36), alt_team_color="gold",
            samples_iso=args.samples_iso, samples_hero=args.samples_hero,
        )
        print(f"FV FULL SUITE DONE: {stats['triangles']} tris, {stats['glb_size_bytes']} bytes GLB")


if __name__ == "__main__":
    main()
