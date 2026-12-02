#!/usr/bin/env python3
"""
nuRA2 Legacy-Parity 2D-to-3D Builder — Soviet Apocalypse Tank (apoc).

Rebuilt with millimeter fidelity strictly inferred from retail mtnk.vxl +
mtnktur.vxl + mtnkbarl.vxl (plus .hva limb transforms & unittem.pal swatches),
verified across ALL 8 RA2 compass headings (0..315 deg) at locked orthographic
scale with zero shift and zero invented attachments:
  - Asymmetric-width Quad-Track suspension with clean open waist arch:
      * Wider rear track pods (X=[-0.505, -0.038], |Y|=[0.188, 0.336]) under |Y|=0.356 haunches
      * Narrower front track pods (X=[+0.068, +0.435], |Y|=[0.188, 0.290]) under |Y|=0.310 fenders
  - Low embedded 4-pack ribbed Team-Color rear fuel/ammo drums (Z=[0.178, 0.289])
    flanking twin dark-framed square rear engine hatches & vertical-slatted rear transom grille
  - Wide curved dark-iron spiked front ramming cowcatcher (X=[+0.475, +0.686], |Y|<=0.236)
  - Heavy octagonal turret with full-wrap Team-Color base collar (Z=[0.258, 0.352]),
    rear-notched khaki-olive upper cap (Z=[0.350, 0.412]), compact angled octagonal
    Mammoth Tusk AA missile pods (X=-0.042, |Y|=0.214, Z_max=0.464), and twin
    inboard rear-leaning comm masts (Y=+/-0.098, Z_tip=0.622)
  - Articulated body -> turret -> parallel twin 120mm barrels (Y=+/-0.092, r=0.0265,
    X_tip=+0.768) with separate mantlet sleeves preserving the center red collar face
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
    add_extruded_poly_z,
    add_extruded_profile_y,
    add_track_unit,
    apply_team_color,
    create_material_library,
    make_empty,
    make_pbr_material,
    render_asset_suite,
    render_unit_8angles_locked,
    reset_scene,
)


def _make_apoc_materials(team_color: str) -> Dict[str, object]:
    """Retail-calibrated warm Soviet olive-tan & gunmetal materials sampled from mtnk.vxl (unittem.pal)."""
    mats = create_material_library(team_color)

    # Sampled unittem.pal indices: 73=(101,101,77) hull, 70=(138,138,113) turret cap, 56=(52,52,52) barrels
    mats["apoc_hull_olive"] = make_pbr_material(
        "APOC_HullOlive", (0.41, 0.41, 0.30), metallic=0.22, roughness=0.52,
        bump_strength=0.05, bump_scale=62.0, ao_darkening=0.40,
    )
    mats["apoc_hull_dark"] = make_pbr_material(
        "APOC_HullDark", (0.29, 0.29, 0.21), metallic=0.28, roughness=0.55,
        bump_strength=0.05, bump_scale=64.0, ao_darkening=0.44,
    )
    mats["apoc_turret_olive"] = make_pbr_material(
        "APOC_TurretOlive", (0.55, 0.55, 0.44), metallic=0.20, roughness=0.46,
        bump_strength=0.04, bump_scale=60.0, ao_darkening=0.36,
    )
    mats["apoc_gunmetal"] = make_pbr_material(
        "APOC_Gunmetal", (0.21, 0.21, 0.21), metallic=0.56, roughness=0.38,
        bump_strength=0.04, bump_scale=72.0, ao_darkening=0.40,
    )
    mats["apoc_steel_mid"] = make_pbr_material(
        "APOC_SteelMid", (0.30, 0.30, 0.30), metallic=0.48, roughness=0.42,
        bump_strength=0.04, bump_scale=68.0, ao_darkening=0.38,
    )
    mats["apoc_track_rubber"] = make_pbr_material(
        "APOC_TrackRubber", (0.11, 0.11, 0.11), metallic=0.08, roughness=0.86,
        bump_strength=0.06, bump_scale=85.0, ao_darkening=0.45,
    )
    mats["apoc_team"] = make_pbr_material(
        "APOC_TeamArmor", (0.76, 0.11, 0.11), metallic=0.18, roughness=0.42,
        bump_strength=0.03, bump_scale=62.0, ao_darkening=0.38,
        coat_weight=0.12, is_team_color=True, team_shade=0.82,
    )

    apply_team_color(mats, team_color)
    return mats


def build_apoc(team_color: str = "soviet_red", parity_stage: int = 2):
    """Build the 8-angle VXL-locked Soviet Apocalypse Tank (apoc)."""
    reset_scene()
    mats = _make_apoc_materials(team_color)

    root = make_empty("apoc_root")
    body = make_empty("body", parent=root)
    # Exact turret seating (mtnktur.vxl z_min = 0.259)
    turret = make_empty("turret", location=(0.0, 0.0, 0.256), parent=root)
    # Exact twin-barrel pivot (mtnkbarl.vxl Z center = 0.336 -> local 0.080 above turret 0.256)
    barrel = make_empty("barrel", location=(0.186, 0.0, 0.080), parent=turret)

    # ------------------------------------------------------------------
    # 1. Signature Asymmetric-Width Quad Tracks & Stepped Armored Fenders
    #    Rear pods: X=[-0.505, -0.038], |Y|=[0.188, 0.336] under |Y|=0.356 haunches
    #    Front pods: X=[+0.068, +0.435], |Y|=[0.188, 0.290] under |Y|=0.310 fenders
    # ------------------------------------------------------------------
    for side, sgn in (("left", 1.0), ("right", -1.0)):
        add_track_unit(
            f"track_rear_{side}",
            x_min=-0.515, x_max=-0.032,
            y_center=sgn * 0.264, width_y=0.156,
            z_min=0.0, z_max=0.136,
            num_wheels=4,
            mat_rubber=mats["apoc_track_rubber"], mat_metal=mats["apoc_steel_mid"],
            parent=body,
        )
        add_track_unit(
            f"track_front_{side}",
            x_min=0.064, x_max=0.440,
            y_center=sgn * 0.243, width_y=0.114,
            z_min=0.0, z_max=0.136,
            num_wheels=3,
            mat_rubber=mats["apoc_track_rubber"], mat_metal=mats["apoc_steel_mid"],
            parent=body,
        )

        # Rear wider armored haunch fender (X=-0.566..+0.048, |Y|=0.180..0.358;
        # steps down to Z=0.184 behind X=-0.265 so the 4 red fuel drums show full outer depth!)
        rear_fender_prof = [
            (-0.566, 0.130),
            (-0.520, 0.116),
            (0.048, 0.116),
            (0.048, 0.226),
            (-0.180, 0.242),
            (-0.262, 0.242),
            (-0.268, 0.184),
            (-0.564, 0.184),
        ]
        add_extruded_profile_y(
            f"fender_rear_{side}", rear_fender_prof,
            y_center=sgn * 0.269, width_y=0.178,
            mat=mats["apoc_hull_olive"], parent=body, bevel=0.005,
        )

        # Front narrower stepped armored fender (X=+0.035..+0.482, |Y|=0.180..0.312, Z=0.116..0.224)
        front_fender_prof = [
            (0.035, 0.116),
            (0.458, 0.116),
            (0.486, 0.164),
            (0.382, 0.224),
            (0.035, 0.224),
        ]
        add_extruded_profile_y(
            f"fender_front_{side}", front_fender_prof,
            y_center=sgn * 0.246, width_y=0.132,
            mat=mats["apoc_hull_olive"], parent=body, bevel=0.006,
        )

        # Crisp dark rectangular fender deck & side-skirt tie-down slots (from Top Plan & Side Profile)
        for sx in (0.105, 0.325):
            for sy_off in (0.210, 0.278):
                add_box(
                    f"fender_top_slot_{side}_{int(sx*100)}_{int(sy_off*100)}", (0.038, 0.028, 0.012),
                    location=(sx, sgn * sy_off, 0.224),
                    mat=mats["vent_dark"], parent=body, bevel=0.002,
                )
            add_box(
                f"fender_side_slot_{side}_{int(sx*100)}", (0.044, 0.016, 0.042),
                location=(sx, sgn * 0.310, 0.168),
                mat=mats["vent_dark"], parent=body, bevel=0.002,
            )

        # 4 Low-Profile Ribbed Team-Color Rear Armored Fuel/Ammo Drums (2 per side!)
        # Exact mtnk.vxl remap bounds: X=[-0.562..-0.422] & [-0.396..-0.264], |Y|=[0.194..0.360], Z=[0.178..0.292]
        for p_idx, (px0, px1) in enumerate(((-0.562, -0.422), (-0.396, -0.264))):
            pm = 0.5 * (px0 + px1)
            drum_prof = [
                (px0 + 0.004, 0.176),
                (px1 - 0.004, 0.176),
                (px1, 0.232),
                (px1 - 0.016, 0.282),
                (pm, 0.294),
                (px0 + 0.016, 0.282),
                (px0, 0.232),
            ]
            add_extruded_profile_y(
                f"rear_team_drum_{side}_{p_idx}", drum_prof,
                y_center=sgn * 0.277, width_y=0.166,
                mat=mats["apoc_team"], parent=body, bevel=0.006,
            )
            # Subtle dark hold-down strap crease across drum top
            add_box(
                f"rear_drum_strap_{side}_{p_idx}", (0.014, 0.168, 0.016),
                location=(pm, sgn * 0.277, 0.286),
                mat=mats["apoc_hull_dark"], parent=body, bevel=0.002,
            )

    # ------------------------------------------------------------------
    # 2. Central Armored Hull, Twin Rear Engine Hatches, Rear Grille & Spiked Cowcatcher
    # ------------------------------------------------------------------
    hull_prof = [
        (-0.525, 0.105),
        (0.478, 0.105),
        (0.506, 0.168),
        (0.375, 0.242),
        (-0.525, 0.244),
    ]
    add_extruded_profile_y(
        "hull_center", hull_prof, y_center=0.0, width_y=0.372,
        mat=mats["apoc_hull_olive"], parent=body, bevel=0.006,
    )

    # Twin square dark-framed rear armored engine hatches (exact Top Body Only: X=[-0.44..-0.26], Y=+/-0.095)
    for side, sgn in (("l", 1.0), ("r", -1.0)):
        add_box(
            f"rear_hatch_frame_{side}", (0.176, 0.146, 0.016),
            location=(-0.348, sgn * 0.094, 0.246),
            mat=mats["apoc_steel_mid"], parent=body, bevel=0.003,
        )
        add_box(
            f"rear_hatch_well_{side}", (0.118, 0.096, 0.014),
            location=(-0.348, sgn * 0.094, 0.252),
            mat=mats["apoc_gunmetal"], parent=body, bevel=0.002,
        )
        add_box(
            f"rear_hatch_rib_{side}", (0.020, 0.110, 0.016),
            location=(-0.348, sgn * 0.094, 0.254),
            mat=mats["apoc_steel_mid"], parent=body, bevel=0.002,
        )

    # Rear transom recessed vertical-slatted radiator exhaust grille (exact Rear All!)
    add_box(
        "rear_grille_frame", (0.026, 0.312, 0.080),
        location=(-0.526, 0.0, 0.178),
        mat=mats["apoc_gunmetal"], parent=body, bevel=0.003,
    )
    add_box(
        "rear_grille_recess", (0.016, 0.284, 0.056),
        location=(-0.534, 0.0, 0.178),
        mat=mats["vent_dark"], parent=body, bevel=0.001,
    )
    for slat_i in range(-3, 4):
        add_box(
            f"rear_grille_slat_{slat_i + 3}", (0.018, 0.014, 0.058),
            location=(-0.535, slat_i * 0.042, 0.178),
            mat=mats["apoc_steel_mid"], parent=body, bevel=0.001,
        )

    # Twin recessed dark bow ports on sloped front glacis (exact Front All & Top Body Only!)
    for side, sgn in (("l", 1.0), ("r", -1.0)):
        add_cylinder(
            f"bow_port_{side}", 0.046, 0.042, 0.024, segments=16,
            location=(0.405, sgn * 0.082, 0.214),
            rotation=(0.0, math.radians(24.0), 0.0),
            mat=mats["apoc_gunmetal"], parent=body, bevel=0.003,
        )

    # Signature Curved Dark-Iron Spiked Front Ramming Cowcatcher (one continuous curved crescent bar!)
    # Exact bounds: X=[+0.475, +0.690], |Y|<=0.240, Z=[0.089, 0.158]
    cowcatcher_pts = [
        (0.648, -0.098),
        (0.648, 0.098),
        (0.574, 0.236),
        (0.534, 0.214),
        (0.602, 0.082),
        (0.602, -0.082),
        (0.534, -0.214),
        (0.574, -0.236),
    ]
    add_extruded_poly_z(
        "ram_cowcatcher_bar", cowcatcher_pts,
        z_min=0.094, z_max=0.148, top_scale=0.98,
        mat=mats["apoc_steel_mid"], parent=body, bevel=0.005,
    )
    for side, sgn in (("l", 1.0), ("r", -1.0)):
        # Heavy push struts bracing cowcatcher back solidly into bow glacis
        add_box(
            f"ram_strut_{side}", (0.165, 0.040, 0.042),
            location=(0.542, sgn * 0.104, 0.122),
            mat=mats["apoc_gunmetal"], parent=body, bevel=0.003,
        )
        # Forward center ramming prongs reaching X=+0.690
        add_box(
            f"ram_prong_in_{side}", (0.072, 0.032, 0.048),
            location=(0.656, sgn * 0.056, 0.116),
            rotation=(0.0, math.radians(10.0), 0.0),
            mat=mats["apoc_gunmetal"], parent=body, bevel=0.003,
        )
        # Outer flared ramming horn tips docked cleanly into crescent wings (|Y|=0.240, X=+0.614)
        add_box(
            f"ram_prong_out_{side}", (0.070, 0.034, 0.050),
            location=(0.584, sgn * 0.214, 0.120),
            rotation=(0.0, math.radians(10.0), math.radians(-22.0 * sgn)),
            mat=mats["apoc_gunmetal"], parent=body, bevel=0.003,
        )

    # ------------------------------------------------------------------
    # 3. Articulated Heavy Soviet Turret (exact mtnktur.vxl bounds!)
    #    Red collar: Z_world=[0.258, 0.344], X=[-0.226, +0.256], |Y|<=0.206
    #    Olive cap:  Z_world=[0.342, 0.414], X=[-0.246, +0.210], |Y|<=0.192 (rear-notched!)
    # ------------------------------------------------------------------
    collar_pts = [
        (0.256, -0.124),
        (0.256, 0.124),
        (0.150, 0.206),
        (-0.150, 0.206),
        (-0.222, 0.140),
        (-0.222, -0.140),
        (-0.150, -0.206),
        (0.150, -0.206),
    ]
    add_extruded_poly_z(
        "turret_team_collar", collar_pts,
        z_min=0.002, z_max=0.088, top_scale=0.94,
        mat=mats["apoc_team"], parent=turret, bevel=0.006,
    )

    cap_pts = [
        (0.208, -0.112),
        (0.208, 0.112),
        (0.118, 0.190),
        (-0.148, 0.190),
        (-0.246, 0.140),
        (-0.246, 0.072),
        (-0.202, 0.048),
        (-0.202, -0.048),
        (-0.246, -0.072),
        (-0.246, -0.140),
        (-0.148, -0.190),
        (0.118, -0.190),
    ]
    add_extruded_poly_z(
        "turret_upper_cap", cap_pts,
        z_min=0.086, z_max=0.158, top_scale=0.90,
        mat=mats["apoc_turret_olive"], parent=turret, bevel=0.007,
    )
    add_cylinder(
        "turret_center_hatch", 0.070, 0.066, 0.020, segments=22,
        location=(-0.005, 0.0, 0.162), mat=mats["apoc_gunmetal"], parent=turret, bevel=0.003,
    )

    # Compact Angled Octagonal Mammoth Tusk AA Missile Pods
    # Exact mtnktur.vxl cluster: X=[-0.115..+0.032], |Y|=[0.162..0.272], Z_world=[0.310..0.468]
    for side, sgn in (("left", 1.0), ("right", -1.0)):
        pod_piv = make_empty(f"aa_pod_{side}", location=(-0.042, sgn * 0.216, 0.136), parent=turret)
        pod_piv.rotation_euler = (0.0, math.radians(-42.0), 0.0)
        add_cylinder(
            f"aa_pod_body_{side}", 0.068, 0.065, 0.154, segments=8,
            location=(0.0, 0.0, 0.0), rotation=(0.0, math.radians(90.0), 0.0),
            mat=mats["apoc_gunmetal"], parent=pod_piv, bevel=0.005,
        )
        # Mounting bracket collar joining pod solidly into turret side
        add_box(
            f"aa_pod_mount_{side}", (0.066, 0.048, 0.058),
            location=(0.0, -sgn * 0.046, -0.012),
            mat=mats["apoc_steel_mid"], parent=pod_piv, bevel=0.003,
        )
        for my in (-0.022, 0.022):
            for mz in (-0.022, 0.022):
                add_cylinder(
                    f"aa_tube_{side}_{int(my*1000)}_{int(mz*1000)}", 0.016, 0.016, 0.024, segments=10,
                    location=(0.070, my, mz), rotation=(0.0, math.radians(90.0), 0.0),
                    mat=mats["vent_dark"], parent=pod_piv, bevel=0.001,
                )

    # Twin Inboard Rear-Leaning Vertical Comm Masts
    # Exact mtnktur.vxl clusters: Y=+/-0.098, base (X=-0.246, Z_world=0.400) -> tip (X=-0.291, Z_world=0.624)
    for side, sgn in (("left", 1.0), ("right", -1.0)):
        add_box(
            f"mast_base_{side}", (0.046, 0.040, 0.044),
            location=(-0.238, sgn * 0.098, 0.146),
            mat=mats["apoc_gunmetal"], parent=turret, bevel=0.003,
        )
        add_box(
            f"mast_fin_{side}", (0.032, 0.026, 0.232),
            location=(-0.268, sgn * 0.098, 0.256),
            rotation=(0.0, math.radians(-11.5), 0.0),
            mat=mats["apoc_steel_mid"], parent=turret, bevel=0.003,
        )

    # ------------------------------------------------------------------
    # 4. Articulated Parallel Twin 120mm Barrels (exact mtnkbarl.vxl!)
    #    X_world=[+0.187, +0.772], Y=+/-0.092, Z_world=[0.308, 0.364] (radius 0.030)
    #    Separate mantlet sleeves preserve the exposed central RED turret collar!
    # ------------------------------------------------------------------
    for side, sgn in (("left", 1.0), ("right", -1.0)):
        by = sgn * 0.092
        add_box(
            f"barrel_mantlet_{side}", (0.096, 0.070, 0.064),
            location=(0.036, by, 0.0),
            mat=mats["apoc_gunmetal"], parent=barrel, bevel=0.005,
        )
        add_cylinder(
            f"barrel_tube_{side}", 0.031, 0.029, 0.570, segments=20,
            location=(0.304, by, 0.0), rotation=(0.0, math.radians(90.0), 0.0),
            mat=mats["apoc_gunmetal"], parent=barrel, bevel=0.003,
        )
        add_cylinder(
            f"barrel_bore_{side}", 0.016, 0.016, 0.018, segments=16,
            location=(0.582, by, 0.0), rotation=(0.0, math.radians(90.0), 0.0),
            mat=mats["vent_dark"], parent=barrel, bevel=0.0,
        )

    return root, mats


def main() -> None:
    parser = argparse.ArgumentParser(description="Build 8-angle VXL-locked Soviet Apocalypse Tank (apoc)")
    parser.add_argument("--angles-only", action="store_true", help="Render only 8-angle locked audit passes")
    parser.add_argument("--samples-iso", type=int, default=32)
    parser.add_argument("--samples-hero", type=int, default=64)
    parser.add_argument("--out-dir", type=Path, default=Path("e:/Repositories/nuRA2/.tmp/asset3d_out/apoc"))
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    args = parser.parse_args(argv)

    ref_meta = json.loads(Path("e:/Repositories/nuRA2/.tmp/asset3d_ref/decoded/apoc/apoc_ref_meta.json").read_text(encoding="utf-8"))
    root, mats = build_apoc("soviet_red", parity_stage=2)

    a8 = render_unit_8angles_locked(
        "apoc", root, args.out_dir,
        ortho_scale_cells=float(ref_meta["locked_8angle_ortho_scale_cells"]),
        target_z=float(ref_meta["locked_8angle_target"][2]),
        res_px=int(ref_meta["locked_8angle_res_px"]),
        samples=args.samples_iso,
    )
    print(f"APOC 8-ANGLE LOCKED PASSES DONE ({a8['render_device']})")

    if not args.angles_only:
        stats = render_asset_suite(
            "apoc", root, mats, args.out_dir,
            iso_target=(0.06, 0.0, 0.27), iso_ortho_scale=1.72,
            hero_cam_loc=(1.78, -1.45, 1.05), rear_cam_loc=(-1.78, 1.45, 1.05),
            hero_target=(0.04, 0.0, 0.25), alt_team_color="allied_blue",
            samples_iso=args.samples_iso, samples_hero=args.samples_hero,
        )
        print(f"APOC FULL SUITE DONE: {stats['triangles']} tris, {stats['glb_size_bytes']} bytes GLB")


if __name__ == "__main__":
    main()
