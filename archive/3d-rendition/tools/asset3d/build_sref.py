#!/usr/bin/env python3
"""
nuRA2 Legacy-Parity 2D-to-3D Builder — Allied Prism Tank (sref).

Strictly inferred from retail sref.vxl + sreftur.vxl (.hva + unittem.pal)
and verified across all 8 RA2 compass headings (0..315 deg) at locked orthographic scale:
  - Low-slung wide tracked Allied chassis (X=[-0.646, +0.466], |Y|<=0.375) with curved
    blue-trimmed winged sponsons, 4 rear deck capacitor blocks, sloped driver nose, and
    signature circular Team-Color turret well collar framing a khaki-olive power core
  - Articulated tall optical Prism Emitter turret (Z=[0.348, 0.820]):
      * Vertical gunmetal pedestal stalk
      * Team-Color armored emitter head with circular side trunnion drums, rear curved
        cooling reflector shroud, lower chin brace, and crisp white emissive crystal aperture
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
    add_torus,
    add_track_unit,
    apply_team_color,
    create_material_library,
    make_empty,
    make_pbr_material,
    render_asset_suite,
    render_unit_8angles_locked,
    reset_scene,
)


def _make_sref_materials(team_color: str) -> Dict[str, object]:
    """Retail-calibrated Allied Prism Tank materials sampled from sref.vxl + sreftur.vxl."""
    mats = create_material_library(team_color)

    mats["prism_armor_light"] = make_pbr_material(
        "SREF_ArmorLight", (0.49, 0.49, 0.60), metallic=0.34, roughness=0.40,
        bump_strength=0.04, bump_scale=62.0, ao_darkening=0.36,
    )
    mats["prism_armor_mid"] = make_pbr_material(
        "SREF_ArmorMid", (0.31, 0.31, 0.42), metallic=0.42, roughness=0.42,
        bump_strength=0.04, bump_scale=64.0, ao_darkening=0.38,
    )
    mats["prism_armor_dark"] = make_pbr_material(
        "SREF_ArmorDark", (0.21, 0.21, 0.31), metallic=0.48, roughness=0.42,
        bump_strength=0.04, bump_scale=70.0, ao_darkening=0.42,
    )
    mats["prism_core_olive"] = make_pbr_material(
        "SREF_CoreOlive", (0.50, 0.49, 0.38), metallic=0.30, roughness=0.44,
        bump_strength=0.04, bump_scale=64.0, ao_darkening=0.36,
    )
    mats["prism_steel"] = make_pbr_material(
        "SREF_Steel", (0.24, 0.24, 0.26), metallic=0.56, roughness=0.38,
        bump_strength=0.03, bump_scale=70.0, ao_darkening=0.40,
    )
    mats["prism_track"] = make_pbr_material(
        "SREF_TrackRubber", (0.11, 0.11, 0.12), metallic=0.08, roughness=0.86,
        bump_strength=0.06, bump_scale=85.0, ao_darkening=0.45,
    )
    mats["prism_crystal"] = make_pbr_material(
        "SREF_PrismCrystal", (0.96, 0.98, 1.00), metallic=0.05, roughness=0.10,
        bump_strength=0.0, bump_scale=40.0, ao_darkening=0.0, coat_weight=0.85,
        emission_srgb=(0.94, 0.97, 1.00), emission_strength=1.35,
    )
    mats["prism_team"] = make_pbr_material(
        "SREF_TeamArmor", (0.11, 0.30, 0.78), metallic=0.22, roughness=0.38,
        bump_strength=0.03, bump_scale=60.0, ao_darkening=0.34,
        coat_weight=0.16, is_team_color=True, team_shade=0.84,
    )

    apply_team_color(mats, team_color)
    return mats


def build_sref(team_color: str = "allied_blue"):
    """Build the 8-angle VXL-locked Allied Prism Tank (sref)."""
    reset_scene()
    mats = _make_sref_materials(team_color)

    root = make_empty("sref_root")
    body = make_empty("body", parent=root)
    # Articulated prism emitter turret mounted on central capacitor ring (sreftur.vxl z_min = 0.348)
    turret = make_empty("turret", location=(0.0, 0.0, 0.350), parent=root)

    # ------------------------------------------------------------------
    # 1. Wide Low-Slung Tracks & Curved Team-Trimmed Side Sponsons
    #    Exact bounds: X=[-0.646, +0.466], |Y|<=0.375, Z=[0.0, 0.422]
    # ------------------------------------------------------------------
    for side, sgn in (("left", 1.0), ("right", -1.0)):
        add_track_unit(
            f"track_{side}",
            x_min=-0.525, x_max=0.320,
            y_center=sgn * 0.282, width_y=0.144,
            z_min=0.0, z_max=0.180,
            num_wheels=5,
            mat_rubber=mats["prism_track"], mat_metal=mats["prism_steel"],
            parent=body,
        )

        # Lower wide sponson skirt deck (X=-0.646..+0.360, |Y|=0.195..0.362, Z=0.175..0.242)
        sponson_low_prof = [
            (-0.630, 0.195),
            (-0.540, 0.165),
            (0.352, 0.165),
            (0.368, 0.212),
            (0.320, 0.244),
            (-0.646, 0.244),
            (-0.646, 0.215),
        ]
        add_extruded_profile_y(
            f"sponson_low_{side}", sponson_low_prof,
            y_center=sgn * 0.278, width_y=0.168,
            mat=mats["prism_armor_mid"], parent=body, bevel=0.005,
        )

        # Signature Swept Team-Color Blue Sponson Trim Rail seated at exact sref.vxl Z=[0.212, 0.278]!
        trim_pts = [
            (-0.638, sgn * 0.220),
            (-0.638, sgn * 0.364),
            (-0.040, sgn * 0.364),
            (0.145, sgn * 0.262),
            (0.185, sgn * 0.205),
            (0.080, sgn * 0.205),
            (-0.075, sgn * 0.308),
            (-0.548, sgn * 0.308),
            (-0.548, sgn * 0.220),
        ]
        if sgn < 0:
            trim_pts = list(reversed(trim_pts))
        add_extruded_poly_z(
            f"sponson_team_rail_{side}", trim_pts,
            z_min=0.212, z_max=0.278, top_scale=0.98,
            mat=mats["prism_team"], parent=body, bevel=0.004,
        )

        # Twin dark square power capacitor blocks atop rear deck (X=-0.505, -0.265, |Y|=0.165, Z=0.29..0.385)
        for c_idx, cx in enumerate((-0.505, -0.265)):
            add_box(
                f"rear_capacitor_{side}_{c_idx}", (0.132, 0.105, 0.084),
                location=(cx, sgn * 0.165, 0.336),
                mat=mats["prism_armor_dark"], parent=body, bevel=0.005,
            )

    # ------------------------------------------------------------------
    # 2. Central Armored Body, Sloped Nose & Signature Circular Team-Color Turret Ring
    # ------------------------------------------------------------------
    hull_prof = [
        (-0.646, 0.195),
        (-0.560, 0.138),
        (0.370, 0.138),
        (0.466, 0.168),
        (0.466, 0.222),
        (0.320, 0.296),
        (-0.646, 0.296),
    ]
    add_extruded_profile_y(
        "hull_center", hull_prof, y_center=0.0, width_y=0.415,
        mat=mats["prism_armor_light"], parent=body, bevel=0.007,
    )
    # Front sloped nose driver cupola (+Y left) & optical sensor block (-Y right)
    add_cylinder(
        "nose_driver_cupola", 0.095, 0.082, 0.042, segments=20,
        location=(0.275, 0.092, 0.284), mat=mats["prism_armor_mid"], parent=body, bevel=0.004,
    )
    add_box(
        "nose_sensor_box", (0.165, 0.090, 0.036),
        location=(0.312, -0.098, 0.272),
        rotation=(0.0, math.radians(18.0), 0.0),
        mat=mats["prism_armor_mid"], parent=body, bevel=0.004,
    )

    # Signature Bold Circular Team-Color Turret Well Ring framing the Khaki-Olive Capacitor Core!
    # Exact sref.vxl Z=[0.270, 0.324]
    add_cylinder(
        "turret_well_team_ring", 0.230, 0.218, 0.052, segments=32,
        location=(-0.025, 0.0, 0.298), mat=mats["prism_team"], parent=body, bevel=0.005,
    )
    add_cylinder(
        "turret_well_dark_liner", 0.176, 0.172, 0.048, segments=28,
        location=(-0.025, 0.0, 0.316), mat=mats["prism_armor_dark"], parent=body, bevel=0.004,
    )
    add_cylinder(
        "turret_core_olive_drum", 0.130, 0.126, 0.068, segments=26,
        location=(-0.025, 0.0, 0.354), mat=mats["prism_core_olive"], parent=body, bevel=0.005,
    )

    # ------------------------------------------------------------------
    # 3. Articulated Tall Optical Prism Emitter Turret (exact sreftur.vxl!)
    #    X=[-0.189, +0.188], Y=[-0.094, +0.080], Z_world=[0.348, 0.820] -> local [0.0..0.470]
    # ------------------------------------------------------------------
    # Vertical steel pedestal stalk (Z_world=0.35..0.58 -> local 0.0..0.23)
    add_cylinder(
        "prism_stalk", 0.052, 0.050, 0.225, segments=20,
        location=(0.0, 0.0, 0.118), mat=mats["prism_steel"], parent=turret, bevel=0.004,
    )
    add_torus(
        "prism_stalk_collar", 0.058, 0.012, major_seg=22, minor_seg=10,
        location=(0.0, 0.0, 0.056), mat=mats["prism_armor_dark"], parent=turret,
    )

    # Lower forward chin emitter cradle (Z_world=0.525..0.595 -> local 0.175..0.245, X=-0.04..+0.185)
    add_box(
        "prism_chin_cradle", (0.205, 0.108, 0.068),
        location=(0.076, 0.0, 0.205),
        mat=mats["prism_armor_dark"], parent=turret, bevel=0.005,
    )

    # Main Tall Team-Color Blue Optical Emitter Housing (sreftur.vxl Remap[0]:
    # X=[-0.115, +0.135], Y=[-0.054, +0.054], Z_world=[0.578, 0.812] -> local [0.228, 0.462])
    head_prof = [
        (-0.108, 0.228),
        (0.136, 0.228),
        (0.136, 0.448),
        (0.085, 0.462),
        (-0.078, 0.462),
        (-0.112, 0.415),
        (-0.112, 0.280),
    ]
    add_extruded_profile_y(
        "prism_head_team_housing", head_prof,
        y_center=0.0, width_y=0.108,
        mat=mats["prism_team"], parent=turret, bevel=0.005,
    )

    # Circular armored side elevation trunnion drums on left & right of emitter head
    for side, sgn in (("l", 1.0), ("r", -1.0)):
        add_cylinder(
            f"prism_trunnion_{side}", 0.072, 0.066, 0.032, segments=22,
            location=(-0.010, sgn * 0.062, 0.340),
            rotation=(math.radians(90.0), 0.0, 0.0),
            mat=mats["prism_armor_mid"], parent=turret, bevel=0.004,
        )
        add_cylinder(
            f"prism_trunnion_hub_{side}", 0.034, 0.032, 0.020, segments=18,
            location=(-0.010, sgn * 0.076, 0.340),
            rotation=(math.radians(90.0), 0.0, 0.0),
            mat=mats["prism_armor_dark"], parent=turret, bevel=0.002,
        )

    # Rear curved dark metallic cooling shroud / counterweight scoop (X=-0.188..-0.102, width_y=0.102)
    shroud_prof = [
        (-0.188, 0.235),
        (-0.102, 0.235),
        (-0.095, 0.436),
        (-0.145, 0.432),
        (-0.188, 0.358),
    ]
    add_extruded_profile_y(
        "prism_rear_shroud", shroud_prof,
        y_center=0.0, width_y=0.102,
        mat=mats["prism_armor_mid"], parent=turret, bevel=0.005,
    )

    # Signature Forward Emissive White Optical Prism Lens Frame & Glowing Crystal Aperture
    add_box(
        "prism_lens_bezel", (0.044, 0.100, 0.192),
        location=(0.136, 0.0, 0.348),
        mat=mats["prism_armor_dark"], parent=turret, bevel=0.004,
    )
    add_box(
        "prism_crystal_aperture", (0.034, 0.074, 0.160),
        location=(0.152, 0.0, 0.348),
        mat=mats["prism_crystal"], parent=turret, bevel=0.003,
    )

    return root, mats


def main() -> None:
    parser = argparse.ArgumentParser(description="Build 8-angle VXL-locked Allied Prism Tank (sref)")
    parser.add_argument("--angles-only", action="store_true")
    parser.add_argument("--samples-iso", type=int, default=32)
    parser.add_argument("--samples-hero", type=int, default=64)
    parser.add_argument("--out-dir", type=Path, default=Path("e:/Repositories/nuRA2/.tmp/asset3d_out/sref"))
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    args = parser.parse_args(argv)

    ref_meta = json.loads(Path("e:/Repositories/nuRA2/.tmp/asset3d_ref/decoded/sref/sref_ref_meta.json").read_text(encoding="utf-8"))
    root, mats = build_sref("allied_blue")

    a8 = render_unit_8angles_locked(
        "sref", root, args.out_dir,
        ortho_scale_cells=float(ref_meta["locked_8angle_ortho_scale_cells"]),
        target_z=float(ref_meta["locked_8angle_target"][2]),
        res_px=int(ref_meta["locked_8angle_res_px"]),
        samples=args.samples_iso,
    )
    print(f"SREF 8-ANGLE LOCKED PASSES DONE ({a8['render_device']})")

    if not args.angles_only:
        stats = render_asset_suite(
            "sref", root, mats, args.out_dir,
            iso_target=(-0.05, 0.0, 0.34), iso_ortho_scale=1.65,
            hero_cam_loc=(1.70, -1.38, 1.15), rear_cam_loc=(-1.70, 1.38, 1.15),
            hero_target=(-0.04, 0.0, 0.34), alt_team_color="gold",
            samples_iso=args.samples_iso, samples_hero=args.samples_hero,
        )
        print(f"SREF FULL SUITE DONE: {stats['triangles']} tris, {stats['glb_size_bytes']} bytes GLB")


if __name__ == "__main__":
    main()
