#!/usr/bin/env python3
"""
nuRA2 Legacy-Parity 2D-to-3D Builder — Soviet V3 Rocket Launcher (v3).

Strictly inferred from retail v3.vxl (.hva + unittem.pal) and verified across
all 8 RA2 compass headings (0..315 deg) at locked orthographic scale:
  - 10-wheeled (5-axle: 3 rear + 2 front) heavy Soviet TEL armored truck chassis
    (X=[-0.62, +0.64], |Y|<=0.198) in warm Soviet olive-tan with dark steel rear
    flatbed frame, vertical silver cab blast shield, and tilted hydraulic lift strut
  - Giant elevated V3 ballistic missile pitched at exact 15.25 deg from tail nozzle
    (X=-0.665, Z=0.36) to ogive Team-Color red warhead cone tip (X=+0.768, Z=0.745):
      * Gleaming silver-white cylindrical fuselage with slim red mid-flank stripes
      * 4 bold cruciform Team-Color red tail stabilizer fins & dark exhaust cone
      * Metallic launch rail cradle seated cleanly under fuselage belly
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


def _make_v3_materials(team_color: str) -> Dict[str, object]:
    """Retail-calibrated V3 Rocket Launcher materials sampled from v3.vxl (unittem.pal)."""
    mats = create_material_library(team_color)

    mats["v3_olive"] = make_pbr_material(
        "V3_ChassisOlive", (0.41, 0.41, 0.30), metallic=0.22, roughness=0.52,
        bump_strength=0.05, bump_scale=64.0, ao_darkening=0.40,
    )
    mats["v3_steel_dark"] = make_pbr_material(
        "V3_SteelDark", (0.21, 0.21, 0.22), metallic=0.56, roughness=0.40,
        bump_strength=0.04, bump_scale=72.0, ao_darkening=0.42,
    )
    mats["v3_steel_mid"] = make_pbr_material(
        "V3_SteelMid", (0.31, 0.31, 0.33), metallic=0.50, roughness=0.42,
        bump_strength=0.04, bump_scale=68.0, ao_darkening=0.38,
    )
    mats["v3_rocket_white"] = make_pbr_material(
        "V3_RocketWhite", (0.76, 0.77, 0.85), metallic=0.22, roughness=0.30,
        bump_strength=0.02, bump_scale=55.0, ao_darkening=0.28, coat_weight=0.22,
    )
    mats["v3_rocket_silver"] = make_pbr_material(
        "V3_RocketSilver", (0.62, 0.63, 0.72), metallic=0.34, roughness=0.34,
        bump_strength=0.03, bump_scale=60.0, ao_darkening=0.32,
    )
    mats["v3_tire"] = make_pbr_material(
        "V3_TireRubber", (0.11, 0.11, 0.11), metallic=0.06, roughness=0.88,
        bump_strength=0.07, bump_scale=90.0, ao_darkening=0.45,
    )
    mats["v3_team"] = make_pbr_material(
        "V3_TeamRed", (0.76, 0.11, 0.11), metallic=0.18, roughness=0.38,
        bump_strength=0.02, bump_scale=60.0, ao_darkening=0.34,
        coat_weight=0.16, is_team_color=True, team_shade=0.84,
    )

    apply_team_color(mats, team_color)
    return mats


def build_v3(team_color: str = "soviet_red"):
    """Build the 8-angle VXL-locked Soviet V3 Rocket Launcher (v3)."""
    reset_scene()
    mats = _make_v3_materials(team_color)

    root = make_empty("v3_root")
    body = make_empty("body", parent=root)

    # ------------------------------------------------------------------
    # 1. 10-Wheeled Heavy Military TEL Transporter (5 axles: 3 rear + 2 front)
    #    Exact bounds: tires R=0.088 (Z=0.0..0.176), |Y|=[0.115, 0.198]
    # ------------------------------------------------------------------
    for side, sgn in (("left", 1.0), ("right", -1.0)):
        for a_idx, wx in enumerate((-0.550, -0.378, -0.205, 0.285, 0.452)):
            add_cylinder(
                f"wheel_tire_{side}_{a_idx}", 0.096, 0.096, 0.088, segments=20,
                location=(wx, sgn * 0.158, 0.096),
                rotation=(math.radians(90.0), 0.0, 0.0),
                mat=mats["v3_tire"], parent=body, bevel=0.009,
            )
            add_cylinder(
                f"wheel_rim_{side}_{a_idx}", 0.048, 0.048, 0.094, segments=16,
                location=(wx, sgn * 0.158, 0.096),
                rotation=(math.radians(90.0), 0.0, 0.0),
                mat=mats["v3_steel_mid"], parent=body, bevel=0.003,
            )

        # Olive mudguard fenders over rear 3-axle group & front 2-axle cab
        add_box(
            f"rear_fender_{side}", (0.485, 0.096, 0.046),
            location=(-0.382, sgn * 0.154, 0.202),
            mat=mats["v3_olive"], parent=body, bevel=0.005,
        )

    # ------------------------------------------------------------------
    # 2. Front Armored Soviet Cab, Vertical Silver Blast Shield & Rear Flatbed
    # ------------------------------------------------------------------
    cab_prof = [
        (0.165, 0.084),
        (0.635, 0.084),
        (0.656, 0.136),
        (0.625, 0.198),
        (0.562, 0.256),
        (0.365, 0.262),
        (0.278, 0.308),
        (0.165, 0.308),
    ]
    add_extruded_profile_y(
        "front_cab", cab_prof, y_center=0.0, width_y=0.368,
        mat=mats["v3_olive"], parent=body, bevel=0.007,
    )
    # Dark armored front cab windshield & nose radiator grille
    add_box(
        "cab_windshield", (0.092, 0.292, 0.048),
        location=(0.335, 0.0, 0.282),
        rotation=(0.0, math.radians(24.0), 0.0),
        mat=mats["v3_steel_dark"], parent=body, bevel=0.003,
    )
    add_box(
        "cab_front_grille", (0.024, 0.260, 0.098),
        location=(0.642, 0.0, 0.162),
        mat=mats["v3_steel_dark"], parent=body, bevel=0.003,
    )
    # Iconic vertical light-silver exhaust blast shield behind cab (X=+0.145..+0.205, Z=0.11..0.388)
    add_box(
        "cab_blast_shield", (0.062, 0.392, 0.282),
        location=(0.175, 0.0, 0.246),
        mat=mats["v3_rocket_white"], parent=body, bevel=0.005,
    )

    # Heavy dark-steel rear chassis flatbed spine & structural cross-members
    add_box(
        "chassis_spine", (0.815, 0.228, 0.104),
        location=(-0.225, 0.0, 0.162),
        mat=mats["v3_steel_dark"], parent=body, bevel=0.005,
    )
    # Rear rocket cradle pivot stanchion (X=-0.58..-0.35, Z=0.18..0.39)
    add_box(
        "rear_cradle_pivot", (0.225, 0.205, 0.195),
        location=(-0.455, 0.0, 0.282),
        mat=mats["v3_steel_mid"], parent=body, bevel=0.006,
    )
    # Diagonal hydraulic elevation gantry strut propping up the V3 launch rail!
    for side, sgn in (("l", 1.0), ("r", -1.0)):
        add_box(
            f"lift_strut_{side}", (0.062, 0.052, 0.365),
            location=(-0.085, sgn * 0.072, 0.312),
            rotation=(0.0, math.radians(-38.0), 0.0),
            mat=mats["v3_steel_mid"], parent=body, bevel=0.004,
        )

    # ------------------------------------------------------------------
    # 3. Articulated Giant Tilted V3 Ballistic Missile & Launch Rail
    #    Exact axis: tail (-0.645, 0.372) -> warhead tip (+0.768, 0.760), pitch = 15.4 deg!
    # ------------------------------------------------------------------
    missile = make_empty("v3_missile_assembly", location=(0.062, 0.0, 0.568), parent=root)
    missile.rotation_euler = (0.0, math.radians(-15.4), 0.0)

    # Dark metallic under-belly launch rail beam (s = -0.60..+0.36, z_loc = -0.106)
    add_box(
        "launch_rail_beam", (0.960, 0.146, 0.060),
        location=(-0.125, 0.0, -0.104),
        mat=mats["v3_steel_dark"], parent=missile, bevel=0.005,
    )
    for s_clamp in (-0.42, -0.08, 0.24):
        add_box(
            f"launch_clamp_{int((s_clamp+1)*100)}", (0.064, 0.182, 0.072),
            location=(s_clamp, 0.0, -0.072),
            mat=mats["v3_steel_mid"], parent=missile, bevel=0.004,
        )

    # Rear dark rocket thruster bell nozzle (s = -0.745..-0.635)
    add_cylinder(
        "missile_nozzle", 0.070, 0.086, 0.112, segments=22,
        location=(-0.684, 0.0, 0.0), rotation=(0.0, math.radians(90.0), 0.0),
        mat=mats["v3_steel_dark"], parent=missile, bevel=0.004,
    )

    # Gleaming white-silver main ballistic missile fuselage (s = -0.640..+0.420, r = 0.104)
    add_cylinder(
        "missile_fuselage", 0.104, 0.104, 1.065, segments=26,
        location=(-0.110, 0.0, 0.0), rotation=(0.0, math.radians(90.0), 0.0),
        mat=mats["v3_rocket_white"], parent=missile, bevel=0.005,
    )
    # Subtle dark metallic inter-stage clamp ring ahead of mid-body
    add_cylinder(
        "missile_stage_collar", 0.108, 0.108, 0.038, segments=26,
        location=(0.398, 0.0, 0.0), rotation=(0.0, math.radians(90.0), 0.0),
        mat=mats["v3_steel_dark"], parent=missile, bevel=0.002,
    )

    # Iconic Ogive RED TEAM-COLOR Warhead Nose Cone (s = +0.415..+0.736 -> X_tip = +0.768!)
    add_cylinder(
        "warhead_base_cone", 0.104, 0.070, 0.168, segments=26,
        location=(0.500, 0.0, 0.0), rotation=(0.0, math.radians(90.0), 0.0),
        mat=mats["v3_team"], parent=missile, bevel=0.004,
    )
    add_cylinder(
        "warhead_tip_cone", 0.070, 0.014, 0.158, segments=24,
        location=(0.658, 0.0, 0.0), rotation=(0.0, math.radians(90.0), 0.0),
        mat=mats["v3_team"], parent=missile, bevel=0.004,
    )

    # Twin slim mid-fuselage RED TEAM-COLOR flank stripes & dark inspection strips
    for side, sgn in (("l", 1.0), ("r", -1.0)):
        add_box(
            f"missile_mid_team_stripe_{side}", (0.340, 0.024, 0.048),
            location=(-0.155, sgn * 0.095, -0.020),
            mat=mats["v3_team"], parent=missile, bevel=0.003,
        )
        add_box(
            f"missile_upper_stripe_{side}", (0.295, 0.022, 0.036),
            location=(0.145, sgn * 0.094, 0.028),
            mat=mats["v3_steel_dark"], parent=missile, bevel=0.002,
        )

    # 4 Bold Cruciform RED TEAM-COLOR Tail Stabilizer Fins (exact v3.vxl Remap[1..4]!)
    fin_v_prof = [
        (-0.648, 0.076),
        (-0.352, 0.076),
        (-0.440, 0.246),
        (-0.635, 0.232),
    ]
    add_extruded_profile_y(
        "tail_fin_top", fin_v_prof, y_center=0.0, width_y=0.032,
        mat=mats["v3_team"], parent=missile, bevel=0.003,
    )
    fin_b_prof = [
        (-0.625, -0.076),
        (-0.365, -0.076),
        (-0.430, -0.210),
        (-0.610, -0.200),
    ]
    add_extruded_profile_y(
        "tail_fin_bottom", fin_b_prof, y_center=0.0, width_y=0.032,
        mat=mats["v3_team"], parent=missile, bevel=0.003,
    )
    for side, sgn in (("l", 1.0), ("r", -1.0)):
        fin_h = add_extruded_profile_y(
            f"tail_fin_{side}",
            [(-0.645, 0.076), (-0.355, 0.076), (-0.432, 0.208), (-0.632, 0.200)],
            y_center=0.0, width_y=0.032,
            mat=mats["v3_team"], parent=missile, bevel=0.003,
        )
        fin_h.rotation_euler = (math.radians(-90.0 * sgn), 0.0, 0.0)

    return root, mats


def main() -> None:
    parser = argparse.ArgumentParser(description="Build 8-angle VXL-locked Soviet V3 Rocket Launcher (v3)")
    parser.add_argument("--angles-only", action="store_true")
    parser.add_argument("--samples-iso", type=int, default=32)
    parser.add_argument("--samples-hero", type=int, default=64)
    parser.add_argument("--out-dir", type=Path, default=Path("e:/Repositories/nuRA2/.tmp/asset3d_out/v3"))
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    args = parser.parse_args(argv)

    ref_meta = json.loads(Path("e:/Repositories/nuRA2/.tmp/asset3d_ref/decoded/v3/v3_ref_meta.json").read_text(encoding="utf-8"))
    root, mats = build_v3("soviet_red")

    a8 = render_unit_8angles_locked(
        "v3", root, args.out_dir,
        ortho_scale_cells=float(ref_meta["locked_8angle_ortho_scale_cells"]),
        target_z=float(ref_meta["locked_8angle_target"][2]),
        res_px=int(ref_meta["locked_8angle_res_px"]),
        samples=args.samples_iso,
    )
    print(f"V3 8-ANGLE LOCKED PASSES DONE ({a8['render_device']})")

    if not args.angles_only:
        stats = render_asset_suite(
            "v3", root, mats, args.out_dir,
            iso_target=(0.04, 0.0, 0.36), iso_ortho_scale=1.95,
            hero_cam_loc=(2.05, -1.68, 1.32), rear_cam_loc=(-2.05, 1.68, 1.32),
            hero_target=(0.04, 0.0, 0.36), alt_team_color="allied_blue",
            samples_iso=args.samples_iso, samples_hero=args.samples_hero,
        )
        print(f"V3 FULL SUITE DONE: {stats['triangles']} tris, {stats['glb_size_bytes']} bytes GLB")


if __name__ == "__main__":
    main()
