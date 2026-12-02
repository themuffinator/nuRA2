#!/usr/bin/env python3
"""
nuRA2 Legacy-Parity 2D-to-3D Builder — Soviet Rhino Heavy Tank (htnk).

Strictly inferred from retail htnk.vxl + htnktur.vxl + htnkbarl.vxl (.hva + unittem.pal)
and verified across all 8 RA2 compass headings (0..315 deg) at locked orthographic scale:
  - Heavy Soviet warm khaki-olive rectangular chassis (X=[-0.422, +0.589], |Y|<=0.368)
    over twin 5-roadwheel tracked pods with crisp recessed deck seam grid lines
  - Signature 6 chunky Team-Color side skirt armor blocks (3 per side: twin rear + single front)
  - Articulated overhanging Soviet turret: full-wrap Team-Color base collar (Z=[0.258, 0.312]),
    rear-overhanging khaki-olive upper hull (X=[-0.347, +0.228]), and prominent circular cupola
  - Articulated body -> turret -> bold straight dark-slate 120mm cannon barrel (X_tip=+0.693)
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


def _make_htnk_materials(team_color: str) -> Dict[str, object]:
    """Retail-calibrated Soviet Rhino materials sampled from htnk.vxl (unittem.pal idx 70, 53, 94)."""
    mats = create_material_library(team_color)

    mats["rhino_olive"] = make_pbr_material(
        "HTNK_OliveArmor", (0.31, 0.31, 0.24), metallic=0.22, roughness=0.52,
        bump_strength=0.05, bump_scale=60.0, ao_darkening=0.42,
    )
    mats["rhino_olive_dark"] = make_pbr_material(
        "HTNK_OliveDark", (0.21, 0.21, 0.17), metallic=0.28, roughness=0.55,
        bump_strength=0.05, bump_scale=64.0, ao_darkening=0.45,
    )
    mats["rhino_steel"] = make_pbr_material(
        "HTNK_SteelGrey", (0.28, 0.28, 0.29), metallic=0.52, roughness=0.40,
        bump_strength=0.04, bump_scale=70.0, ao_darkening=0.40,
    )
    mats["rhino_barrel"] = make_pbr_material(
        "HTNK_BarrelSlate", (0.21, 0.21, 0.31), metallic=0.52, roughness=0.38,
        bump_strength=0.03, bump_scale=72.0, ao_darkening=0.36,
    )
    mats["rhino_track"] = make_pbr_material(
        "HTNK_TrackRubber", (0.11, 0.11, 0.11), metallic=0.08, roughness=0.86,
        bump_strength=0.06, bump_scale=85.0, ao_darkening=0.45,
    )
    mats["rhino_team"] = make_pbr_material(
        "HTNK_TeamArmor", (0.76, 0.11, 0.11), metallic=0.18, roughness=0.42,
        bump_strength=0.03, bump_scale=62.0, ao_darkening=0.38,
        coat_weight=0.12, is_team_color=True, team_shade=0.82,
    )

    apply_team_color(mats, team_color)
    return mats


def build_htnk(team_color: str = "soviet_red"):
    """Build the 8-angle VXL-locked Soviet Rhino Heavy Tank (htnk)."""
    reset_scene()
    mats = _make_htnk_materials(team_color)

    root = make_empty("htnk_root")
    body = make_empty("body", parent=root)
    # Turret base at Z=0.258 (htnktur.vxl z_min=0.263)
    turret = make_empty("turret", location=(0.0, 0.0, 0.258), parent=root)
    # Barrel center at Z=0.319 -> local 0.061 above turret 0.258
    barrel = make_empty("barrel", location=(0.245, 0.0, 0.061), parent=turret)

    # ------------------------------------------------------------------
    # 1. Twin Heavy Track Pods & Armored Side Sponsons with 6 Team-Color Blocks
    #    Exact bounds: X=[-0.422, +0.589], |Y|<=0.375, Z=[0.0, 0.236]
    # ------------------------------------------------------------------
    for side, sgn in (("left", 1.0), ("right", -1.0)):
        add_track_unit(
            f"track_{side}",
            x_min=-0.395, x_max=0.495,
            y_center=sgn * 0.292, width_y=0.152,
            z_min=0.0, z_max=0.118,
            num_wheels=5,
            mat_rubber=mats["rhino_track"], mat_metal=mats["rhino_steel"],
            parent=body,
        )

        # Heavy side sponson armor skirt (X=-0.424..+0.535, |Y|=0.195..0.368)
        sponson_prof = [
            (-0.422, 0.095),
            (0.505, 0.095),
            (0.545, 0.148),
            (0.455, 0.232),
            (-0.415, 0.232),
            (-0.426, 0.180),
        ]
        add_extruded_profile_y(
            f"sponson_{side}", sponson_prof,
            y_center=sgn * 0.282, width_y=0.172,
            mat=mats["rhino_olive"], parent=body, bevel=0.006,
        )

        # Signature 6 Chunky Team-Color Side Skirt Armor Pods (3 per side, proud on top & outer flank!)
        # Exact htnk.vxl Remap[0..3]: X=[-0.358..-0.215], [-0.178..-0.038], [+0.248..+0.368]
        # |Y|=[0.298..0.384], Z=[0.148..0.242]
        for b_idx, (bx0, bx1) in enumerate(((-0.358, -0.215), (-0.178, -0.038), (0.248, 0.368))):
            add_box(
                f"skirt_team_pod_{side}_{b_idx}", (bx1 - bx0, 0.088, 0.090),
                location=(0.5 * (bx0 + bx1), sgn * 0.342, 0.196),
                mat=mats["rhino_team"], parent=body, bevel=0.006,
            )

        # Recessed dark engine intake louvers between middle and front side pods (X=+0.08..+0.17)
        add_box(
            f"sponson_vent_{side}", (0.086, 0.090, 0.016),
            location=(0.125, sgn * 0.278, 0.231),
            mat=mats["rhino_steel"], parent=body, bevel=0.002,
        )
        add_box(
            f"sponson_vent_core_{side}", (0.056, 0.062, 0.014),
            location=(0.125, sgn * 0.278, 0.234),
            mat=mats["vent_dark"], parent=body, bevel=0.001,
        )

    # ------------------------------------------------------------------
    # 2. Central Armored Hull with Sloped Front Nose & Deck Panel Grid Seams
    # ------------------------------------------------------------------
    hull_prof = [
        (-0.424, 0.068),
        (0.525, 0.068),
        (0.592, 0.125),
        (0.592, 0.182),
        (0.460, 0.236),
        (-0.418, 0.236),
        (-0.426, 0.175),
    ]
    add_extruded_profile_y(
        "hull_center", hull_prof, y_center=0.0, width_y=0.418,
        mat=mats["rhino_olive"], parent=body, bevel=0.007,
    )
    # Recessed dark transverse armor plate seam lines (clearly seen in Top Body Only!)
    for sx in (-0.315, -0.115, 0.075, 0.225, 0.395):
        add_box(
            f"deck_seam_x_{int((sx + 1.0) * 100)}", (0.014, 0.620, 0.008),
            location=(sx, 0.0, 0.234),
            mat=mats["rhino_steel"], parent=body, bevel=0.001,
        )
    for sy in (-0.195, 0.195):
        add_box(
            f"deck_seam_y_{int((sy + 1.0) * 100)}", (0.810, 0.014, 0.008),
            location=(0.010, sy, 0.234),
            mat=mats["rhino_steel"], parent=body, bevel=0.001,
        )
    # Front driver visor/hatch block on sloped bow glacis (X=+0.34..+0.47)
    add_box(
        "bow_driver_hatch", (0.110, 0.140, 0.018),
        location=(0.395, 0.0, 0.224),
        rotation=(0.0, math.radians(16.0), 0.0),
        mat=mats["rhino_steel"], parent=body, bevel=0.003,
    )

    # ------------------------------------------------------------------
    # 3. Articulated Heavy Overhanging Soviet Turret (exact htnktur.vxl bounds!)
    #    Red collar: X=[-0.236, +0.252], |Y|<=0.192, Z_world=[0.260, 0.314]
    #    Olive cap:  X=[-0.347, +0.228], |Y|<=0.192, Z_world=[0.312, 0.382] (rear overhang!)
    #    Cupola:     X=[-0.125, +0.030], |Y|<=0.082, Z_world=[0.380, 0.433]
    # ------------------------------------------------------------------
    collar_pts = [
        (0.256, -0.110),
        (0.256, 0.110),
        (0.180, 0.198),
        (-0.192, 0.198),
        (-0.244, 0.155),
        (-0.244, -0.155),
        (-0.192, -0.198),
        (0.180, -0.198),
    ]
    add_extruded_poly_z(
        "turret_team_collar", collar_pts,
        z_min=0.002, z_max=0.066, top_scale=0.97,
        mat=mats["rhino_team"], parent=turret, bevel=0.005,
    )

    upper_pts = [
        (0.224, -0.100),
        (0.224, 0.100),
        (0.152, 0.184),
        (-0.220, 0.184),
        (-0.346, 0.144),
        (-0.346, -0.144),
        (-0.220, -0.184),
        (0.152, -0.184),
    ]
    add_extruded_poly_z(
        "turret_upper_hull", upper_pts,
        z_min=0.064, z_max=0.124, top_scale=0.88, top_shift_xy=(-0.012, 0.0),
        mat=mats["rhino_olive"], parent=turret, bevel=0.007,
    )
    # Recessed rear bustle underside step kept cleanly above red collar!
    add_box(
        "turret_bustle_trim", (0.095, 0.265, 0.040),
        location=(-0.292, 0.0, 0.092),
        mat=mats["rhino_olive_dark"], parent=turret, bevel=0.004,
    )
    # Raised rounded commander cupola & dark hatch ring (exact Z_max = 0.433 -> local 0.175)
    add_cylinder(
        "turret_cupola_base", 0.102, 0.092, 0.032, segments=24,
        location=(-0.048, 0.0, 0.136), mat=mats["rhino_olive"], parent=turret, bevel=0.004,
    )
    add_cylinder(
        "turret_cupola_ring", 0.082, 0.076, 0.026, segments=22,
        location=(-0.048, 0.0, 0.160), mat=mats["rhino_steel"], parent=turret, bevel=0.003,
    )
    add_cylinder(
        "turret_cupola_hatch", 0.056, 0.054, 0.016, segments=20,
        location=(-0.048, 0.0, 0.168), mat=mats["vent_dark"], parent=turret, bevel=0.002,
    )
    # Low rear turret roof equipment ridge behind cupola (X=-0.28..-0.14)
    add_box(
        "turret_rear_deck_box", (0.125, 0.175, 0.024),
        location=(-0.215, 0.0, 0.130),
        mat=mats["rhino_olive_dark"], parent=turret, bevel=0.003,
    )

    # ------------------------------------------------------------------
    # 4. Articulated Heavy 120mm Cannon Barrel (exact htnkbarl.vxl!)
    #    X_world=[+0.250, +0.693], Y=[-0.023, +0.023], Z_world=[0.296, 0.342]
    # ------------------------------------------------------------------
    add_box(
        "gun_mantlet", (0.072, 0.078, 0.058),
        location=(0.012, 0.0, 0.0),
        mat=mats["rhino_barrel"], parent=barrel, bevel=0.005,
    )
    add_cylinder(
        "barrel_tube", 0.027, 0.025, 0.440, segments=20,
        location=(0.228, 0.0, 0.0), rotation=(0.0, math.radians(90.0), 0.0),
        mat=mats["rhino_barrel"], parent=barrel, bevel=0.003,
    )
    add_cylinder(
        "barrel_muzzle_bore", 0.014, 0.014, 0.016, segments=16,
        location=(0.444, 0.0, 0.0), rotation=(0.0, math.radians(90.0), 0.0),
        mat=mats["vent_dark"], parent=barrel, bevel=0.0,
    )

    return root, mats


def main() -> None:
    parser = argparse.ArgumentParser(description="Build 8-angle VXL-locked Soviet Rhino Heavy Tank (htnk)")
    parser.add_argument("--angles-only", action="store_true")
    parser.add_argument("--samples-iso", type=int, default=32)
    parser.add_argument("--samples-hero", type=int, default=64)
    parser.add_argument("--out-dir", type=Path, default=Path("e:/Repositories/nuRA2/.tmp/asset3d_out/htnk"))
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    args = parser.parse_args(argv)

    ref_meta = json.loads(Path("e:/Repositories/nuRA2/.tmp/asset3d_ref/decoded/htnk/htnk_ref_meta.json").read_text(encoding="utf-8"))
    root, mats = build_htnk("soviet_red")

    a8 = render_unit_8angles_locked(
        "htnk", root, args.out_dir,
        ortho_scale_cells=float(ref_meta["locked_8angle_ortho_scale_cells"]),
        target_z=float(ref_meta["locked_8angle_target"][2]),
        res_px=int(ref_meta["locked_8angle_res_px"]),
        samples=args.samples_iso,
    )
    print(f"HTNK 8-ANGLE LOCKED PASSES DONE ({a8['render_device']})")

    if not args.angles_only:
        stats = render_asset_suite(
            "htnk", root, mats, args.out_dir,
            iso_target=(0.08, 0.0, 0.20), iso_ortho_scale=1.55,
            hero_cam_loc=(1.58, -1.28, 0.94), rear_cam_loc=(-1.58, 1.28, 0.94),
            hero_target=(0.05, 0.0, 0.20), alt_team_color="allied_blue",
            samples_iso=args.samples_iso, samples_hero=args.samples_hero,
        )
        print(f"HTNK FULL SUITE DONE: {stats['triangles']} tris, {stats['glb_size_bytes']} bytes GLB")


if __name__ == "__main__":
    main()
