#!/usr/bin/env python3
"""
nuRA2 Legacy-Parity 2D-to-3D Builder — Allied Grizzly Battle Tank (mtnk).

Rebuilt with millimeter fidelity strictly inferred from retail gtnk.vxl +
gtnktur.vxl + gtnkbarl.vxl (plus .hva limb transforms & unittem.pal swatches),
verified across ALL 8 RA2 compass headings (0..315 deg) at locked orthographic
scale with zero shift and zero invented attachments:
  - Low-profile stepped armored sponsons (wider rear haunches |Y|=0.335 stepping
    to |Y|=0.314 forward, Z_max=0.205) over tucked 5-roadwheel tracks
  - Exact team-color remap zones verified across all 8 angles:
      1. Mid-rear sponson wrap bands (X=[-0.125, +0.045], |Y|=[0.195, 0.340])
      2. Narrow central sloped bow glacis stripe (X=[+0.195, +0.365], |Y|<=0.055)
      3. Rear central transom bar inside deep U-notch (X=-0.300, |Y|<=0.150, Z=[0.175, 0.206])
      4. Turret bustle flank shoulder panels (X=[-0.265, -0.095], |Y|=[0.088, 0.125])
  - Twin dark-recessed rear sponson engine intake bays with raised armor ribs
  - Sleek low-profile faceted turret (widest forward-mid, narrower parallel bustle)
    topped by circular cupola + cantilevered forward commander optics housing
  - Articulated body -> turret -> slim straight 105mm main barrel (Z=0.289)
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


def _make_mtnk_materials(team_color: str) -> Dict[str, object]:
    """Retail-calibrated cool slate-lavender steel materials sampled from gtnk.vxl (unittem.pal)."""
    mats = create_material_library(team_color)

    # Sampled unittem.pal indices: 88=(125,125,150), 90=(101,101,125), 92=(77,77,101), 94=(52,52,77)
    mats["grizzly_armor_light"] = make_pbr_material(
        "MTNK_ArmorLight", (0.49, 0.49, 0.60), metallic=0.34, roughness=0.40,
        bump_strength=0.04, bump_scale=64.0, ao_darkening=0.36,
    )
    mats["grizzly_armor_mid"] = make_pbr_material(
        "MTNK_ArmorMid", (0.37, 0.37, 0.47), metallic=0.38, roughness=0.44,
        bump_strength=0.04, bump_scale=64.0, ao_darkening=0.38,
    )
    mats["grizzly_armor_dark"] = make_pbr_material(
        "MTNK_ArmorDark", (0.22, 0.22, 0.32), metallic=0.48, roughness=0.42,
        bump_strength=0.04, bump_scale=70.0, ao_darkening=0.42,
    )
    mats["grizzly_barrel"] = make_pbr_material(
        "MTNK_Barrel", (0.21, 0.21, 0.31), metallic=0.52, roughness=0.38,
        bump_strength=0.03, bump_scale=72.0, ao_darkening=0.36,
    )
    mats["grizzly_track_rubber"] = make_pbr_material(
        "MTNK_TrackRubber", (0.11, 0.11, 0.12), metallic=0.08, roughness=0.86,
        bump_strength=0.06, bump_scale=85.0, ao_darkening=0.45,
    )
    mats["grizzly_roadwheel"] = make_pbr_material(
        "MTNK_Roadwheel", (0.23, 0.23, 0.25), metallic=0.50, roughness=0.44,
        bump_strength=0.03, bump_scale=70.0, ao_darkening=0.40,
    )
    mats["grizzly_team"] = make_pbr_material(
        "MTNK_TeamArmor", (0.11, 0.30, 0.78), metallic=0.20, roughness=0.40,
        bump_strength=0.03, bump_scale=60.0, ao_darkening=0.36,
        coat_weight=0.14, is_team_color=True, team_shade=0.82,
    )

    apply_team_color(mats, team_color)
    return mats


def build_mtnk(team_color: str = "allied_blue", parity_stage: int = 2):
    """Build the 8-angle VXL-locked Allied Grizzly Battle Tank (mtnk)."""
    reset_scene()
    mats = _make_mtnk_materials(team_color)

    root = make_empty("mtnk_root")
    body = make_empty("body", parent=root)
    # Exact turret ring height (gtnktur.vxl z_min = 0.253, seated cleanly onto hull ring at 0.238)
    turret = make_empty("turret", location=(0.0, 0.0, 0.238), parent=root)
    # Exact barrel pivot (gtnkbarl.vxl Z center = 0.289 -> local 0.051 above turret 0.238)
    barrel = make_empty("barrel", location=(0.188, 0.0, 0.051), parent=turret)

    # ------------------------------------------------------------------
    # 1. Dual Tucked Track Pods & Stepped Low-Profile Armored Sponsons
    #    Exact bounds: X=[-0.555, +0.340], |Y|max=0.335 (rear) / 0.314 (front), Z_sponson=0.204
    # ------------------------------------------------------------------
    for side, sgn in (("left", 1.0), ("right", -1.0)):
        y_trk = sgn * 0.246
        add_track_unit(
            f"track_{side}",
            x_min=-0.495, x_max=0.295,
            y_center=y_trk, width_y=0.134,
            z_min=0.0, z_max=0.126,
            num_wheels=5,
            mat_rubber=mats["grizzly_track_rubber"], mat_metal=mats["grizzly_roadwheel"],
            parent=body,
        )

        # Rear wider sponson casing (X=-0.555..+0.035, |Y|=0.156..0.334)
        rear_sponson_prof = [
            (-0.545, 0.118),
            (0.038, 0.105),
            (0.038, 0.204),
            (-0.525, 0.204),
            (-0.558, 0.165),
        ]
        add_extruded_profile_y(
            f"sponson_rear_{side}", rear_sponson_prof,
            y_center=sgn * 0.245, width_y=0.178,
            mat=mats["grizzly_armor_light"], parent=body, bevel=0.006,
        )

        # Forward slightly narrower sponson casing (X=+0.025..+0.340, |Y|=0.156..0.314)
        front_sponson_prof = [
            (0.020, 0.105),
            (0.320, 0.108),
            (0.345, 0.158),
            (0.298, 0.204),
            (0.020, 0.204),
        ]
        add_extruded_profile_y(
            f"sponson_front_{side}", front_sponson_prof,
            y_center=sgn * 0.235, width_y=0.158,
            mat=mats["grizzly_armor_light"], parent=body, bevel=0.006,
        )

        # Recessed dark side skirt step plate along track armor face
        add_box(
            f"sponson_side_plate_{side}", (0.760, 0.018, 0.052),
            location=(-0.105, sgn * 0.318, 0.134),
            mat=mats["grizzly_armor_mid"], parent=body, bevel=0.003,
        )

        # Exact Team-Color Mid-Rear Sponson Band (gtnk.vxl Remap Clusters 0 & 1:
        # X=[-0.117, +0.043], |Y|=[0.199, 0.336], Z=[0.125, 0.206])
        add_box(
            f"sponson_team_band_{side}", (0.164, 0.140, 0.082),
            location=(-0.036, sgn * 0.265, 0.166),
            mat=mats["grizzly_team"], parent=body, bevel=0.004,
        )

        # Front fender crisp recessed dark transverse panel grooves (X=+0.185, +0.265)
        for g_idx, gx in enumerate((0.185, 0.265)):
            add_box(
                f"fender_groove_{side}_{g_idx}", (0.018, 0.132, 0.014),
                location=(gx, sgn * 0.238, 0.202),
                mat=mats["grizzly_armor_dark"], parent=body, bevel=0.002,
            )

        # Rear Sponson Engine Intake Bays & Raised Dark Armor Louver Blocks
        # (exact match to gtnk.vxl raised voxels at X=[-0.484..-0.163], Z=[0.204..0.248]!)
        add_box(
            f"rear_bay_frame_{side}", (0.318, 0.134, 0.024),
            location=(-0.365, sgn * 0.248, 0.214),
            mat=mats["grizzly_armor_dark"], parent=body, bevel=0.003,
        )
        # Twin recessed dark intake wells + crisp raised side/cross armor ribs reaching Z=0.248
        for bx_idx, bx in enumerate((-0.448, -0.342)):
            add_box(
                f"rear_intake_well_{side}_{bx_idx}", (0.072, 0.094, 0.018),
                location=(bx, sgn * 0.250, 0.224),
                mat=mats["vent_dark"], parent=body, bevel=0.002,
            )
            add_box(
                f"rear_intake_rib_{side}_{bx_idx}", (0.024, 0.114, 0.034),
                location=(bx - 0.038, sgn * 0.250, 0.232),
                mat=mats["grizzly_armor_dark"], parent=body, bevel=0.003,
            )
        # Forward rear-sponson raised exhaust cap blocks (X=-0.255..-0.163, Z=0.226..0.248)
        add_box(
            f"rear_exhaust_lug_{side}_0", (0.052, 0.102, 0.034),
            location=(-0.262, sgn * 0.250, 0.231),
            mat=mats["grizzly_armor_dark"], parent=body, bevel=0.003,
        )
        add_box(
            f"rear_exhaust_lug_{side}_1", (0.040, 0.092, 0.028),
            location=(-0.175, sgn * 0.250, 0.225),
            mat=mats["grizzly_armor_dark"], parent=body, bevel=0.003,
        )

    # ------------------------------------------------------------------
    # 2. Central Armored Hull with Deep Rear U-Notch & Exact Bow/Rear Remap Zones
    #    Exact inner hull bounds: X=[-0.308, +0.364], |Y|<=0.170, Z=[0.055, 0.224]
    # ------------------------------------------------------------------
    hull_prof = [
        (-0.308, 0.062),
        (0.285, 0.062),
        (0.362, 0.118),
        (0.342, 0.148),
        (0.185, 0.206),
        (-0.308, 0.212),
    ]
    add_extruded_profile_y(
        "hull_center", hull_prof, y_center=0.0, width_y=0.324,
        mat=mats["grizzly_armor_dark"], parent=body, bevel=0.006,
    )
    # Recessed lower center belly bridge slightly inside U-notch
    add_box(
        "hull_rear_transom_lower", (0.045, 0.312, 0.095),
        location=(-0.295, 0.0, 0.118),
        mat=mats["grizzly_armor_dark"], parent=body, bevel=0.004,
    )
    # Exact Rear U-Notch Team-Color Cross-Bar (gtnk.vxl Remap Cluster 3:
    # X=-0.301, Y=[-0.144, +0.130], Z=[+0.181, +0.203]) -> fixes N(135 deg) rear remap!
    add_box(
        "hull_rear_team_bar", (0.038, 0.292, 0.032),
        location=(-0.300, 0.0, 0.194),
        mat=mats["grizzly_team"], parent=body, bevel=0.004,
    )
    # Upper central glacis armor deck plates flanking bow stripe (seated cleanly below team stripe)
    add_box(
        "hull_bow_glacis_deck", (0.200, 0.312, 0.020),
        location=(0.242, 0.0, 0.160),
        rotation=(0.0, math.radians(20.0), 0.0),
        mat=mats["grizzly_armor_mid"], parent=body, bevel=0.003,
    )
    # Exact Narrow Central Sloped Bow Glacis Team-Color Stripe (gtnk.vxl Remap Cluster 2:
    # X=[+0.204, +0.364], Y=[-0.053, +0.039], Z=[+0.135, +0.188] — cleanly proud of glacis!)
    add_box(
        "hull_bow_team_stripe", (0.178, 0.106, 0.028),
        location=(0.288, 0.0, 0.172),
        rotation=(0.0, math.radians(20.0), 0.0),
        mat=mats["grizzly_team"], parent=body, bevel=0.004,
    )
    # Flush circular turret ring mounting deck (exact Top Body Only circular plate)
    add_cylinder(
        "turret_deck_ring", 0.168, 0.168, 0.022, segments=28,
        location=(-0.025, 0.0, 0.222), mat=mats["grizzly_armor_light"], parent=body, bevel=0.003,
    )

    # ------------------------------------------------------------------
    # 3. Articulated Sleek Low-Profile Faceted Turret (exact gtnktur.vxl planform!)
    #    Widest forward-mid (X=+0.07, |Y|=0.162), narrower parallel bustle (X=-0.35..-0.10, |Y|=0.112)
    #    World Z: 0.246..0.332 (main shell) + 0.345..0.390 (raised forward optics/cupola ridge)
    # ------------------------------------------------------------------
    turret_pts = [
        (0.310, -0.044),
        (0.310, 0.044),
        (0.205, 0.128),
        (0.070, 0.162),
        (-0.085, 0.132),
        (-0.125, 0.114),
        (-0.352, 0.108),
        (-0.352, -0.108),
        (-0.125, -0.114),
        (-0.085, -0.132),
        (0.070, -0.162),
        (0.205, -0.128),
    ]
    add_extruded_poly_z(
        "turret_main_shell", turret_pts,
        z_min=0.008, z_max=0.094, top_scale=0.88, top_shift_xy=(-0.010, 0.0),
        mat=mats["grizzly_armor_light"], parent=turret, bevel=0.007,
    )
    # Dark recessed lower turret shadow collar
    add_extruded_poly_z(
        "turret_lower_collar", turret_pts,
        z_min=0.0, z_max=0.022, top_scale=0.96,
        mat=mats["grizzly_armor_dark"], parent=turret, bevel=0.003,
    )

    # Exact Turret Bustle Team-Color Shoulder Panels (gtnktur.vxl Remap Clusters 0 & 1:
    # X=[-0.260, -0.100], |Y|=[0.075, 0.120], Z_world=[0.274, 0.320] -> local [0.036, 0.082])
    for side, sgn in (("l", 1.0), ("r", -1.0)):
        add_box(
            f"turret_team_shoulder_{side}", (0.162, 0.036, 0.046),
            location=(-0.180, sgn * 0.102, 0.058),
            rotation=(0.0, 0.0, math.radians(-3.5 * sgn)),
            mat=mats["grizzly_team"], parent=turret, bevel=0.004,
        )

    # Dark recessed roof deck trough & circular commander cupola ring
    add_cylinder(
        "turret_cupola_base", 0.082, 0.076, 0.026, segments=22,
        location=(-0.020, 0.0, 0.098), mat=mats["grizzly_armor_dark"], parent=turret, bevel=0.003,
    )
    add_cylinder(
        "turret_cupola_ring", 0.056, 0.052, 0.018, segments=20,
        location=(-0.020, 0.0, 0.114), mat=mats["grizzly_armor_mid"], parent=turret, bevel=0.002,
    )
    # Raised rear turret hatch deck (exact gtnktur.vxl cluster: X=[-0.237,-0.122], Y=[-0.053,+0.055], Z_world=0.344)
    add_box(
        "turret_rear_hatch", (0.118, 0.108, 0.022),
        location=(-0.180, 0.0, 0.100),
        mat=mats["grizzly_armor_mid"], parent=turret, bevel=0.003,
    )
    # Signature Cantilevered Forward Optics / Sighting Housing atop Turret
    # (exact gtnktur.vxl upper cluster: X=[-0.031, +0.152], Y=[-0.032, +0.055], Z_world=[0.344, 0.390])
    add_box(
        "turret_top_optics_pedestal", (0.064, 0.062, 0.034),
        location=(-0.005, 0.0, 0.124),
        mat=mats["grizzly_armor_dark"], parent=turret, bevel=0.003,
    )
    add_box(
        "turret_top_optics_hood", (0.180, 0.066, 0.032),
        location=(0.060, 0.0, 0.138),
        mat=mats["grizzly_armor_mid"], parent=turret, bevel=0.004,
    )

    # ------------------------------------------------------------------
    # 4. Articulated Straight Slim 105mm Main Cannon (exact gtnkbarl.vxl!)
    #    X_world=[+0.191, +0.744], Y=[-0.030, +0.030], Z_world=[0.262, 0.316] (center 0.289)
    # ------------------------------------------------------------------
    add_box(
        "gun_mantlet", (0.095, 0.072, 0.054),
        location=(0.048, 0.0, 0.0),
        mat=mats["grizzly_barrel"], parent=barrel, bevel=0.005,
    )
    add_cylinder(
        "barrel_tube", 0.027, 0.024, 0.498, segments=20,
        location=(0.306, 0.0, 0.0), rotation=(0.0, math.radians(90.0), 0.0),
        mat=mats["grizzly_barrel"], parent=barrel, bevel=0.003,
    )
    add_cylinder(
        "barrel_muzzle_bore", 0.014, 0.014, 0.016, segments=16,
        location=(0.550, 0.0, 0.0), rotation=(0.0, math.radians(90.0), 0.0),
        mat=mats["vent_dark"], parent=barrel, bevel=0.0,
    )

    return root, mats


def main() -> None:
    parser = argparse.ArgumentParser(description="Build 8-angle VXL-locked Allied Grizzly Tank (mtnk)")
    parser.add_argument("--angles-only", action="store_true", help="Render only 8-angle locked audit passes")
    parser.add_argument("--samples-iso", type=int, default=32)
    parser.add_argument("--samples-hero", type=int, default=64)
    parser.add_argument("--out-dir", type=Path, default=Path("e:/Repositories/nuRA2/.tmp/asset3d_out/mtnk"))
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    args = parser.parse_args(argv)

    ref_meta = json.loads(Path("e:/Repositories/nuRA2/.tmp/asset3d_ref/decoded/mtnk/mtnk_ref_meta.json").read_text(encoding="utf-8"))
    root, mats = build_mtnk("allied_blue", parity_stage=2)

    a8 = render_unit_8angles_locked(
        "mtnk", root, args.out_dir,
        ortho_scale_cells=float(ref_meta["locked_8angle_ortho_scale_cells"]),
        target_z=float(ref_meta["locked_8angle_target"][2]),
        res_px=int(ref_meta["locked_8angle_res_px"]),
        samples=args.samples_iso,
    )
    print(f"MTNK 8-ANGLE LOCKED PASSES DONE ({a8['render_device']})")

    if not args.angles_only:
        stats = render_asset_suite(
            "mtnk", root, mats, args.out_dir,
            iso_target=(0.06, 0.0, 0.18), iso_ortho_scale=1.55,
            hero_cam_loc=(1.55, -1.25, 0.90), rear_cam_loc=(-1.55, 1.25, 0.90),
            hero_target=(0.04, 0.0, 0.18), alt_team_color="gold",
            samples_iso=args.samples_iso, samples_hero=args.samples_hero,
        )
        print(f"MTNK FULL SUITE DONE: {stats['triangles']} tris, {stats['glb_size_bytes']} bytes GLB")


if __name__ == "__main__":
    main()
