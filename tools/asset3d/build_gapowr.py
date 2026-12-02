#!/usr/bin/env python3
"""
nuRA2 Legacy-Parity 2D-to-3D Builder — Allied Power Plant (gapowr, 2x2 cells).

Rebuilt strictly from forensic inverse-projection of Westwood's retail assets:
  - ggpowr.shp (frame 0 idle + frame 3 cast shadow triangulation)
  - ggpowr_a.shp (frames 0..7 plasma pulse & crucible glow)
  - gtpowrmk.shp (frames 0..24 build kinematics proving the split-clamshell & 3-notch pad)

Zero invented greebles. Every major dimension is mathematically anchored to OpenRA's
exact RectangularIsometric 60x30 grid (Offset: 0, -31 -> world origin at (71, 86) px):
  1. 3-fold symmetric circular concrete foundation pad (R = 0.960 cells) with 120-deg
     recessed bay notches at -55 deg (front), +65 deg (right-rear), and -175 deg (left-rear).
  2. Symmetric twin parted clamshell reactor housings with flared buttressed silver-concrete
     skirts, lower dark intake ports, thin bottom curved team-color rim trim, full-height
     unobstructed curved team-color armor walls, crisp parapet lips, and inset cut-face
     vertical pilasters backed by a compact rear structural core bulkhead.
  3. Equilateral triad of IDENTICAL-HEIGHT plasma generator columns (Z_tip = 1.63 cells —
     proved simultaneously by 3-tower screen heights AND base[3] cast-shadow triangulation),
     with flared lavender-silver collars, glowing cobalt-violet glass tubes, focused molten-gold
     internal plasma glow facing the crucible, outward curved team-color shoulder shields,
     and closed stepped metallic-lavender rounded dome caps.
  4. Central olive-bronze ribbed turbine core supporting the open parabolic molten-gold
     crucible dish (burnt copper exterior, deep fiery orange-to-gold concave basin) and
     radial support struts to the 3 tower pedestals.
  5. Front courtyard stanchion with silver domed cap and twin curved horizontal guard bars.
"""

from __future__ import annotations

import argparse
import json
import math
import sys
from pathlib import Path
from typing import Dict, List, Tuple

sys.path.insert(0, str(Path(__file__).resolve().parent))

import bmesh
import bpy
from mathutils import Vector

from blender_common import (
    add_bowl,
    add_box,
    add_cylinder,
    add_extruded_poly_z,
    add_sphere,
    add_torus,
    apply_team_color,
    create_material_library,
    make_empty,
    make_pbr_material,
    render_asset_suite,
    render_locked_structure_passes,
    reset_scene,
)


# ---------------------------------------------------------------------------
# Forensic-Calibrated 3D Geometry Constants (units = RA2 world cells)
# ---------------------------------------------------------------------------
CENTER_X = -0.052
CENTER_Y = -0.012

FRONT_AXIS_DEG = -55.0
SLIDE_AXIS_DEG = FRONT_AXIS_DEG + 90.0  # +35.0 deg


def _make_gapowr_materials(team_color: str) -> Dict[str, bpy.types.Material]:
    """
    Retail-calibrated PBR materials sampled directly from ggpowr.shp + ggpowr_a.shp
    (unittem.pal), preserving clean glTF 2.0 scalar PBR + nura2_team_color metadata.
    """
    mats = create_material_library(team_color)

    # 1. Warm olive-tan weathered concrete pad (sampled med RGB ~ (97, 89, 65))
    mats["pad_concrete"] = make_pbr_material(
        "GAPOWR_PadConcrete", (0.33, 0.30, 0.21), metallic=0.02, roughness=0.90,
        bump_strength=0.10, bump_scale=52.0, ao_darkening=0.44,
    )
    mats["pad_inner_dark"] = make_pbr_material(
        "GAPOWR_PadInnerDark", (0.18, 0.16, 0.12), metallic=0.08, roughness=0.84,
        bump_strength=0.08, bump_scale=60.0, ao_darkening=0.45,
    )

    # 2. Flared skirt weathered cool-silver metal/concrete (left lit ~(145,148,162), right shaded ~(85,82,80))
    mats["skirt_steel"] = make_pbr_material(
        "GAPOWR_SkirtSteel", (0.46, 0.46, 0.50), metallic=0.30, roughness=0.48,
        bump_strength=0.05, bump_scale=46.0, ao_darkening=0.40,
    )
    mats["skirt_trim"] = make_pbr_material(
        "GAPOWR_SkirtTrim", (0.31, 0.32, 0.38), metallic=0.50, roughness=0.38,
        bump_strength=0.04, bump_scale=55.0, ao_darkening=0.42,
    )

    # 3. Deep rich Allied team color matching ggpowr.shp blue wall (med ~(20, 44, 92) under iso sun)
    mats["team_wall"] = make_pbr_material(
        "GAPOWR_TeamWall", (0.09, 0.25, 0.68), metallic=0.18, roughness=0.42,
        bump_strength=0.03, bump_scale=55.0, ao_darkening=0.40,
        coat_weight=0.14, is_team_color=True, team_shade=0.72,
    )
    mats["team_rim"] = make_pbr_material(
        "GAPOWR_TeamRim", (0.11, 0.33, 0.84), metallic=0.14, roughness=0.35,
        bump_strength=0.02, bump_scale=55.0, ao_darkening=0.25,
        coat_weight=0.18, is_team_color=True, team_shade=0.92,
    )

    # 4. Central weathered olive-bronze/gunmetal core & burnt-copper cut pilasters
    mats["core_dark_bronze"] = make_pbr_material(
        "GAPOWR_CoreDarkBronze", (0.28, 0.26, 0.19), metallic=0.52, roughness=0.44,
        bump_strength=0.05, bump_scale=58.0, ao_darkening=0.38,
    )
    mats["core_brass_ring"] = make_pbr_material(
        "GAPOWR_CoreBrassRing", (0.56, 0.47, 0.28), metallic=0.68, roughness=0.30,
        bump_strength=0.03, bump_scale=65.0, ao_darkening=0.28,
    )
    mats["pilaster_rust_edge"] = make_pbr_material(
        "GAPOWR_PilasterRust", (0.36, 0.18, 0.09), metallic=0.45, roughness=0.48,
        bump_strength=0.04, bump_scale=60.0, ao_darkening=0.38,
    )
    mats["stanchion_cap_silver"] = make_pbr_material(
        "GAPOWR_StanchionSilver", (0.74, 0.73, 0.67), metallic=0.65, roughness=0.25,
        bump_strength=0.02, bump_scale=60.0, ao_darkening=0.20,
    )

    # 5. Parabolic Crucible Bowl: saturated fiery burnt-orange to rich molten-gold under AgX
    mats["crucible_outer"] = make_pbr_material(
        "GAPOWR_CrucibleOuter", (0.21, 0.10, 0.04), metallic=0.62, roughness=0.38,
        bump_strength=0.04, bump_scale=55.0, ao_darkening=0.45,
    )
    mats["crucible_glow_deep"] = make_pbr_material(
        "GAPOWR_CrucibleGlowDeep", (0.62, 0.20, 0.02), metallic=0.10, roughness=0.32,
        bump_strength=0.02, bump_scale=40.0, ao_darkening=0.25,
        emission_srgb=(0.72, 0.22, 0.02), emission_strength=0.55,
    )
    mats["crucible_glow_mid"] = make_pbr_material(
        "GAPOWR_CrucibleGlowMid", (0.86, 0.38, 0.02), metallic=0.06, roughness=0.24,
        bump_strength=0.01, bump_scale=40.0, ao_darkening=0.12,
        emission_srgb=(0.94, 0.42, 0.02), emission_strength=0.82,
    )
    mats["crucible_glow_hot"] = make_pbr_material(
        "GAPOWR_CrucibleGlowHot", (0.98, 0.64, 0.05), metallic=0.04, roughness=0.20,
        bump_strength=0.0, bump_scale=40.0, ao_darkening=0.04,
        emission_srgb=(1.0, 0.64, 0.04), emission_strength=1.15,
    )

    # 6. Generator Columns: metallic-lavender caps & collars + rich indigo-cobalt glass + golden plasma
    mats["tower_cap_lavender"] = make_pbr_material(
        "GAPOWR_TowerCapLav", (0.45, 0.45, 0.74), metallic=0.46, roughness=0.24,
        bump_strength=0.03, bump_scale=55.0, ao_darkening=0.28, coat_weight=0.30,
    )
    mats["tower_collar_lavender"] = make_pbr_material(
        "GAPOWR_TowerCollarLav", (0.47, 0.48, 0.78), metallic=0.44, roughness=0.28,
        bump_strength=0.03, bump_scale=50.0, ao_darkening=0.26,
        emission_srgb=(0.35, 0.37, 0.78), emission_strength=0.24,
    )
    mats["tower_glass_cobalt"] = make_pbr_material(
        "GAPOWR_TowerGlassCobalt", (0.28, 0.29, 0.70), metallic=0.22, roughness=0.16,
        bump_strength=0.01, bump_scale=50.0, ao_darkening=0.20, coat_weight=0.72,
        emission_srgb=(0.33, 0.34, 0.78), emission_strength=0.78,
    )
    mats["tower_plasma_gold"] = make_pbr_material(
        "GAPOWR_TowerPlasmaGold", (0.98, 0.62, 0.06), metallic=0.04, roughness=0.18,
        bump_strength=0.0, bump_scale=40.0, ao_darkening=0.0,
        emission_srgb=(1.0, 0.64, 0.06), emission_strength=1.18,
    )
    mats["tower_rail_dark"] = make_pbr_material(
        "GAPOWR_TowerRailDark", (0.20, 0.20, 0.28), metallic=0.60, roughness=0.36,
        bump_strength=0.03, bump_scale=60.0, ao_darkening=0.34,
    )

    apply_team_color(mats, team_color)
    return mats


def _add_tapered_arc_shell(
    name: str,
    center_xy: Tuple[float, float],
    r_bot_in: float,
    r_bot_out: float,
    r_top_in: float,
    r_top_out: float,
    z_bot: float,
    z_top: float,
    ang_start_deg: float,
    ang_end_deg: float,
    segments: int,
    mat: bpy.types.Material,
    parent: bpy.types.Object,
    bevel: float = 0.004,
) -> bpy.types.Object:
    """Create a solid flared/tapered curved annular shell segment with clean cut ends."""
    mesh = bpy.data.meshes.new(name)
    bm = bmesh.new()
    cx, cy = center_xy

    bo, bi, to, ti = [], [], [], []
    for i in range(segments + 1):
        t = i / float(segments)
        a = math.radians(ang_start_deg + t * (ang_end_deg - ang_start_deg))
        ca, sa = math.cos(a), math.sin(a)
        bo.append(bm.verts.new((cx + r_bot_out * ca, cy + r_bot_out * sa, z_bot)))
        bi.append(bm.verts.new((cx + r_bot_in * ca, cy + r_bot_in * sa, z_bot)))
        to.append(bm.verts.new((cx + r_top_out * ca, cy + r_top_out * sa, z_top)))
        ti.append(bm.verts.new((cx + r_top_in * ca, cy + r_top_in * sa, z_top)))

    for i in range(segments):
        bm.faces.new((bo[i], bo[i + 1], to[i + 1], to[i]))
        bm.faces.new((bi[i + 1], bi[i], ti[i], ti[i + 1]))
        bm.faces.new((to[i], to[i + 1], ti[i + 1], ti[i]))
        bm.faces.new((bi[i], bi[i + 1], bo[i + 1], bo[i]))

    bm.faces.new((bi[0], bo[0], to[0], ti[0]))
    bm.faces.new((bo[-1], bi[-1], ti[-1], to[-1]))

    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    if bevel > 0.0:
        bmesh.ops.bevel(
            bm, geom=list(bm.edges), offset=bevel, segments=2,
            affect="EDGES", clamp_overlap=True,
        )
    bm.to_mesh(mesh)
    bm.free()

    for p in mesh.polygons:
        p.use_smooth = True

    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.parent = parent
    obj.data.materials.append(mat)
    return obj


def _build_concrete_pad(mats: Dict[str, bpy.types.Material], parent: bpy.types.Object) -> None:
    """
    Build the exact 3-fold (120-deg) symmetric circular concrete foundation pad (R = 0.962 cells)
    with recessed bay notches at -55 deg (front), +65 deg (right-rear), and -175 deg (left-rear).
    """
    pts: List[Tuple[float, float]] = []
    n_samples = 96
    r_outer = 0.974

    notches = [
        (FRONT_AXIS_DEG,         0.665, 17.5, 25.0),
        (FRONT_AXIS_DEG + 120.0, 0.740, 16.0, 24.0),
        (FRONT_AXIS_DEG - 120.0, 0.740, 16.0, 24.0),
    ]

    def ang_diff(a: float, b: float) -> float:
        return abs((a - b + 180.0) % 360.0 - 180.0)

    for i in range(n_samples):
        ang_deg = -180.0 + (360.0 * i / n_samples)
        r = r_outer
        for n_ang, r_in, w_flat, w_blend in notches:
            d = ang_diff(ang_deg, n_ang)
            if d <= w_flat:
                r = min(r, r_in)
            elif d < w_blend:
                t = (d - w_flat) / (w_blend - w_flat)
                s = t * t * (3.0 - 2.0 * t)
                r = min(r, r_in + s * (r_outer - r_in))
        ar = math.radians(ang_deg)
        pts.append((CENTER_X + r * math.cos(ar), CENTER_Y + r * math.sin(ar)))

    add_extruded_poly_z(
        "foundation_pad", pts, z_min=0.0, z_max=0.060, top_scale=0.978,
        mat=mats["pad_concrete"], parent=parent, bevel=0.007,
    )

    inner_pts: List[Tuple[float, float]] = []
    for i in range(48):
        ang_deg = -180.0 + (360.0 * i / 48)
        d_min = min(ang_diff(ang_deg, n[0]) for n in notches)
        r = 0.56 if d_min <= 20.0 else 0.74
        ar = math.radians(ang_deg)
        inner_pts.append((CENTER_X + r * math.cos(ar), CENTER_Y + r * math.sin(ar)))
    add_extruded_poly_z(
        "foundation_inner_bay", inner_pts, z_min=0.046, z_max=0.066, top_scale=0.99,
        mat=mats["pad_inner_dark"], parent=parent, bevel=0.003,
    )


def _build_clamshell_half(
    side: str,
    center_xy: Tuple[float, float],
    ang_start: float,
    ang_end: float,
    wall_ang_start: float,
    wall_ang_end: float,
    mats: Dict[str, bpy.types.Material],
    parent: bpy.types.Object,
) -> None:
    """
    Build one half of the parted split-clamshell reactor casing calibrated pixel-for-pixel
    against ggpowr.shp silhouette & remap mask:
      - Thin curved bright team-color base rim band (Z = 0.052..0.098, r = 0.585..0.608)
      - Flared ribbed weathered silver-concrete skirt (Z = 0.060..0.372, r = 0.592 -> 0.412)
      - Tall UNOBSTRUCTED curved cylindrical team-color armor wall (Z = 0.365..0.795, r = 0.410)
      - Compact metallic parapet rim cap (Z = 0.795..0.840)
      - Inset cut-face dark-bronze vertical pilasters tucked cleanly INSIDE the opening edge
        so they never occlude the curved exterior blue wall!
    """
    cx, cy = center_xy
    r_skirt_bot = 0.580
    r_skirt_top = 0.415
    r_wall_out = 0.414
    r_wall_in = 0.342

    # 1. Flared buttress skirt
    _add_tapered_arc_shell(
        f"clamshell_{side}_skirt", (cx, cy),
        r_bot_in=r_wall_in + 0.02, r_bot_out=r_skirt_bot,
        r_top_in=r_wall_in, r_top_out=r_skirt_top,
        z_bot=0.052, z_top=0.356,
        ang_start_deg=ang_start, ang_end_deg=ang_end,
        segments=28, mat=mats["skirt_steel"], parent=parent, bevel=0.004,
    )

    # 2. Thin curved bright team-color base rim trim hugging the flared skirt lip
    _add_tapered_arc_shell(
        f"clamshell_{side}_bot_team_rim", (cx, cy),
        r_bot_in=r_skirt_bot - 0.014, r_bot_out=r_skirt_bot + 0.014,
        r_top_in=r_skirt_bot - 0.024, r_top_out=r_skirt_bot + 0.005,
        z_bot=0.048, z_top=0.088,
        ang_start_deg=ang_start + 1.0, ang_end_deg=ang_end - 1.0,
        segments=28, mat=mats["team_rim"], parent=parent, bevel=0.002,
    )

    # 3. Crisp lower dark intake recesses & sloped buttress ribs
    span_deg = ang_end - ang_start
    num_bays = 5
    for k in range(num_bays):
        bay_a = math.radians(ang_start + (k + 0.5) * span_deg / num_bays)
        r_vent = 0.538
        vx = cx + r_vent * math.cos(bay_a)
        vy = cy + r_vent * math.sin(bay_a)
        add_box(
            f"clamshell_{side}_vent_{k}", (0.046, 0.054, 0.080),
            location=(vx, vy, 0.140),
            rotation=(0.0, math.radians(-28.0), bay_a),
            mat=mats["vent_dark"], parent=parent, bevel=0.003,
        )
        if k > 0:
            rib_a = math.radians(ang_start + k * span_deg / num_bays)
            rx = cx + 0.495 * math.cos(rib_a)
            ry = cy + 0.495 * math.sin(rib_a)
            add_box(
                f"clamshell_{side}_rib_{k}", (0.034, 0.032, 0.285),
                location=(rx, ry, 0.208),
                rotation=(0.0, math.radians(-28.0), rib_a),
                mat=mats["skirt_steel"], parent=parent, bevel=0.004,
            )

    # 4. Mid horizontal metallic seam collar
    _add_tapered_arc_shell(
        f"clamshell_{side}_mid_seam", (cx, cy),
        r_bot_in=r_wall_in, r_bot_out=r_wall_out + 0.011,
        r_top_in=r_wall_in, r_top_out=r_wall_out + 0.009,
        z_bot=0.336, z_top=0.356,
        ang_start_deg=ang_start, ang_end_deg=ang_end,
        segments=26, mat=mats["skirt_trim"], parent=parent, bevel=0.002,
    )

    # 5. Tall UNOBSTRUCTED curved TEAM-COLOR cylindrical armor wall (Z = 0.356..0.764)
    _add_tapered_arc_shell(
        f"clamshell_{side}_inner_backing", (cx, cy),
        r_bot_in=r_wall_in, r_bot_out=r_wall_out - 0.012,
        r_top_in=r_wall_in, r_top_out=r_wall_out - 0.012,
        z_bot=0.356, z_top=0.768,
        ang_start_deg=ang_start, ang_end_deg=ang_end,
        segments=26, mat=mats["core_dark_bronze"], parent=parent, bevel=0.003,
    )
    _add_tapered_arc_shell(
        f"clamshell_{side}_team_wall", (cx, cy),
        r_bot_in=r_wall_out - 0.014, r_bot_out=r_wall_out + 0.006,
        r_top_in=r_wall_out - 0.014, r_top_out=r_wall_out + 0.006,
        z_bot=0.356, z_top=0.764,
        ang_start_deg=wall_ang_start, ang_end_deg=wall_ang_end,
        segments=26, mat=mats["team_wall"], parent=parent, bevel=0.003,
    )

    # 6. Sleek stepped metallic parapet rim cap (Z = 0.764..0.814)
    _add_tapered_arc_shell(
        f"clamshell_{side}_top_parapet", (cx, cy),
        r_bot_in=r_wall_in - 0.010, r_bot_out=r_wall_out + 0.014,
        r_top_in=r_wall_in - 0.004, r_top_out=r_wall_out + 0.008,
        z_bot=0.764, z_top=0.814,
        ang_start_deg=ang_start, ang_end_deg=ang_end,
        segments=26, mat=mats["skirt_steel"], parent=parent, bevel=0.004,
    )

    # 7. Cut-face vertical dark-bronze edge pilasters framing the front courtyard cleanly
    front_cut = (wall_ang_start - 7.0) if side == "right" else (wall_ang_end + 7.0)
    back_cut = ang_end if side == "right" else ang_start
    for end_tag, end_ang in (("front", front_cut), ("back", back_cut)):
        ea = math.radians(end_ang)
        px = cx + (r_wall_out - 0.038) * math.cos(ea)
        py = cy + (r_wall_out - 0.038) * math.sin(ea)
        pil_h = 0.760 if end_tag == "front" else 0.620
        pil_z = 0.440 if end_tag == "front" else 0.370
        add_box(
            f"clamshell_{side}_pilaster_{end_tag}", (0.100, 0.076, pil_h),
            location=(px, py, pil_z),
            rotation=(0.0, 0.0, ea),
            mat=mats["core_dark_bronze"], parent=parent, bevel=0.004,
        )
        if end_tag == "front":
            rx = cx + (r_wall_out + 0.004) * math.cos(ea)
            ry = cy + (r_wall_out + 0.004) * math.sin(ea)
            add_box(
                f"clamshell_{side}_cut_strip", (0.022, 0.020, 0.700),
                location=(rx, ry, 0.415),
                rotation=(0.0, 0.0, ea),
                mat=mats["pilaster_rust_edge"], parent=parent, bevel=0.002,
            )


def _build_generator_tower(
    name: str,
    xy: Tuple[float, float],
    outward_deg: float,
    crucible_dir_deg: float,
    is_back_tower: bool,
    mats: Dict[str, bpy.types.Material],
    body_parent: bpy.types.Object,
    fx_parent: bpy.types.Object,
) -> None:
    """
    Build one of the three IDENTICAL-HEIGHT plasma generator columns (Z_tip = 1.628 cells).
    """
    tx, ty = xy
    r_col = 0.123

    # 1. Lower structural steel housing (tucked cleanly inside clamshell radius)
    add_cylinder(
        f"{name}_lower_core", 0.158, 0.152, 0.700, segments=24,
        location=(tx, ty, 0.060 + 0.350), mat=mats["core_dark_bronze"], parent=body_parent, bevel=0.004,
    )

    # 2. Flared metallic-lavender pedestal collar seated cleanly atop clamshell deck (zero wall poke-through!)
    add_cylinder(
        f"{name}_flared_collar", 0.168, 0.136, 0.148, segments=28,
        location=(tx, ty, 0.762 + 0.074), mat=mats["tower_collar_lavender"], parent=body_parent, bevel=0.006,
    )
    add_torus(
        f"{name}_collar_ring_bot", 0.166, 0.014, major_seg=28, minor_seg=10,
        location=(tx, ty, 0.770), mat=mats["skirt_trim"], parent=body_parent,
    )
    add_torus(
        f"{name}_collar_ring_top", 0.138, 0.015, major_seg=28, minor_seg=10,
        location=(tx, ty, 0.908), mat=mats["tower_rail_dark"], parent=body_parent,
    )

    # 3. Glowing cobalt-violet cylindrical plasma tube (Z = 0.905..1.470)
    col_z0 = 0.905
    col_z1 = 1.468
    col_h = col_z1 - col_z0
    add_cylinder(
        f"{name}_glass_tube", r_col, r_col, col_h, segments=28,
        location=(tx, ty, col_z0 + col_h * 0.5), mat=mats["tower_glass_cobalt"], parent=fx_parent, bevel=0.003,
    )

    # 4. Focused molten-gold plasma filament/reflection facing the central crucible
    if is_back_tower:
        _add_tapered_arc_shell(
            f"{name}_gold_plasma_arc", (tx, ty),
            r_bot_in=r_col - 0.020, r_bot_out=r_col + 0.004,
            r_top_in=r_col - 0.020, r_top_out=r_col + 0.004,
            z_bot=col_z0 + 0.03, z_top=col_z1 - 0.03,
            ang_start_deg=crucible_dir_deg - 28.0, ang_end_deg=crucible_dir_deg + 28.0,
            segments=12, mat=mats["tower_plasma_gold"], parent=fx_parent, bevel=0.001,
        )
    else:
        _add_tapered_arc_shell(
            f"{name}_gold_plasma_streak", (tx, ty),
            r_bot_in=r_col - 0.014, r_bot_out=r_col + 0.004,
            r_top_in=r_col - 0.014, r_top_out=r_col + 0.004,
            z_bot=col_z0 + 0.04, z_top=col_z1 - 0.05,
            ang_start_deg=crucible_dir_deg - 16.0, ang_end_deg=crucible_dir_deg + 16.0,
            segments=10, mat=mats["tower_plasma_gold"], parent=fx_parent, bevel=0.001,
        )

    # 5. Sleek vertical dark-steel guide rails flanking the glass cylinder
    for rail_off in (-88.0, +88.0):
        ra = math.radians(outward_deg + rail_off)
        rx = tx + (r_col + 0.003) * math.cos(ra)
        ry = ty + (r_col + 0.003) * math.sin(ra)
        add_box(
            f"{name}_rail_{int(rail_off)}", (0.018, 0.020, col_h + 0.02),
            location=(rx, ry, col_z0 + col_h * 0.5),
            rotation=(0.0, 0.0, ra),
            mat=mats["tower_rail_dark"], parent=body_parent, bevel=0.002,
        )

    # 6. Outward curved TEAM-COLOR shoulder shield plate (tightly matched to Panel 5 remap!)
    sh_z0 = 1.148
    sh_z1 = 1.396
    _add_tapered_arc_shell(
        f"{name}_upper_team_shield", (tx, ty),
        r_bot_in=r_col - 0.004, r_bot_out=r_col + 0.025,
        r_top_in=r_col - 0.004, r_top_out=r_col + 0.025,
        z_bot=sh_z0, z_top=sh_z1,
        ang_start_deg=outward_deg - 42.0, ang_end_deg=outward_deg + 42.0,
        segments=16, mat=mats["team_wall"], parent=body_parent, bevel=0.003,
    )
    for lip_tag, lz in (("bot", sh_z0 - 0.015), ("top", sh_z1 + 0.002)):
        _add_tapered_arc_shell(
            f"{name}_shield_lip_{lip_tag}", (tx, ty),
            r_bot_in=r_col - 0.002, r_bot_out=r_col + 0.030,
            r_top_in=r_col - 0.002, r_top_out=r_col + 0.030,
            z_bot=lz, z_top=lz + 0.020,
            ang_start_deg=outward_deg - 46.0, ang_end_deg=outward_deg + 46.0,
            segments=16, mat=mats["pilaster_rust_edge"], parent=body_parent, bevel=0.002,
        )

    # 7. Closed stepped metallic-lavender rounded dome cap (Z_top = 1.628 cells)
    add_cylinder(
        f"{name}_cap_base_collar", r_col + 0.009, r_col + 0.005, 0.040, segments=28,
        location=(tx, ty, col_z1 + 0.018), mat=mats["tower_cap_lavender"], parent=body_parent, bevel=0.004,
    )
    add_cylinder(
        f"{name}_cap_crown_drum", r_col + 0.002, r_col - 0.015, 0.084, segments=28,
        location=(tx, ty, col_z1 + 0.074), mat=mats["tower_cap_lavender"], parent=body_parent, bevel=0.008,
    )
    add_torus(
        f"{name}_cap_top_ring", r_col - 0.022, 0.017, major_seg=28, minor_seg=10,
        location=(tx, ty, col_z1 + 0.120), mat=mats["tower_cap_lavender"], parent=body_parent,
    )
    add_sphere(
        f"{name}_cap_dome_center", r_col - 0.024,
        location=(tx, ty, col_z1 + 0.115),
        scale=(1.0, 1.0, 0.44),
        mat=mats["tower_glass_cobalt"], parent=body_parent, segments=24, rings=12,
    )


def _build_central_reactor_and_crucible(
    towers: List[Tuple[str, Tuple[float, float], float, float, bool]],
    mats: Dict[str, bpy.types.Material],
    body_parent: bpy.types.Object,
    fx_parent: bpy.types.Object,
) -> None:
    """
    Build the central olive-bronze ribbed turbine shaft, radial tower support struts,
    parabolic fiery molten-gold crucible dish, and front courtyard stanchion + curved rails.
    """
    cx, cy = CENTER_X - 0.005, CENTER_Y + 0.015

    # 1. Central cylindrical turbine core shaft with 4 crisp horizontal brass cooling fin rings
    add_cylinder(
        "central_turbine_shaft", 0.214, 0.188, 0.600, segments=28,
        location=(cx, cy, 0.065 + 0.300), mat=mats["core_dark_bronze"], parent=body_parent, bevel=0.005,
    )
    for i, rz in enumerate((0.185, 0.305, 0.425, 0.545)):
        add_torus(
            f"turbine_fin_{i}", 0.224 - i * 0.005, 0.025, major_seg=28, minor_seg=10,
            location=(cx, cy, rz), mat=mats["core_brass_ring"], parent=body_parent,
        )

    # Compact rear core hub bulkhead (tucked inside r=0.35 so cast shadow keeps the crisp
    # deep valley between the Back Tower and Right Tower shadow fingers!)
    _add_tapered_arc_shell(
        "rear_core_bulkhead", (CENTER_X, CENTER_Y),
        r_bot_in=0.18, r_bot_out=0.36,
        r_top_in=0.18, r_top_out=0.32,
        z_bot=0.062, z_top=0.520,
        ang_start_deg=88.0, ang_end_deg=162.0,
        segments=16, mat=mats["core_dark_bronze"], parent=body_parent, bevel=0.004,
    )

    # Radial structural bridge struts connecting central core to each of the 3 tower pedestals
    # (closes the small gap between the back tower & crucible seen in the 10x blueprint!)
    for tname, (tx, ty), _, _, _ in towers:
        dx, dy = tx - cx, ty - cy
        dist = math.hypot(dx, dy)
        ang = math.atan2(dy, dx)
        mx, my = cx + 0.52 * dx, cy + 0.52 * dy
        add_box(
            f"core_strut_{tname}", (dist * 0.65, 0.075, 0.145),
            location=(mx, my, 0.785),
            rotation=(0.0, 0.0, ang),
            mat=mats["core_dark_bronze"], parent=body_parent, bevel=0.004,
        )

    # Narrow burnt-bronze waist pedestal directly beneath crucible bowl
    add_cylinder(
        "crucible_neck", 0.155, 0.132, 0.120, segments=24,
        location=(cx, cy, 0.665), mat=mats["crucible_outer"], parent=body_parent, bevel=0.004,
    )

    # 2. Wide, saucer-parabolic molten-gold Crucible Bowl (exposes full fiery golden basin!)
    dish_z0 = 0.768
    dish_h = 0.212
    r_rim = 0.292
    add_bowl(
        "crucible_dish", (cx, cy, dish_z0),
        r_bottom=0.150, r_top=r_rim, height=dish_h, wall_thick=0.024, segments=36,
        mat_outer=mats["crucible_outer"], mat_inner=mats["crucible_glow_deep"], parent=fx_parent,
    )
    add_torus(
        "crucible_rim_lip", r_rim - 0.005, 0.014, major_seg=36, minor_seg=12,
        location=(cx, cy, dish_z0 + dish_h - 0.002), mat=mats["crucible_outer"], parent=body_parent,
    )
    # Strictly contained inside concave inner bowl wall (zero poke-through from any 360-deg angle!)
    add_sphere(
        "crucible_molten_mid", 0.194,
        location=(cx, cy, dish_z0 + 0.125),
        scale=(1.0, 1.0, 0.22),
        mat=mats["crucible_glow_mid"], parent=fx_parent, segments=28, rings=14,
    )
    add_sphere(
        "crucible_molten_hot", 0.138,
        location=(cx + 0.020, cy - 0.020, dish_z0 + 0.146),
        scale=(1.0, 1.0, 0.20),
        mat=mats["crucible_glow_hot"], parent=fx_parent, segments=24, rings=12,
    )

    # 3. Front courtyard central stanchion & twin curved horizontal bars
    fr = math.radians(FRONT_AXIS_DEG)
    sx = CENTER_X + 0.352 * math.cos(fr)
    sy = CENTER_Y + 0.352 * math.sin(fr)
    add_cylinder(
        "front_stanchion_foot", 0.095, 0.075, 0.070, segments=20,
        location=(sx, sy, 0.062 + 0.035), mat=mats["core_dark_bronze"], parent=body_parent, bevel=0.004,
    )
    add_cylinder(
        "front_stanchion_post", 0.058, 0.056, 0.315, segments=20,
        location=(sx, sy, 0.132 + 0.1575), mat=mats["core_dark_bronze"], parent=body_parent, bevel=0.003,
    )
    add_torus(
        "front_stanchion_collar", 0.068, 0.014, major_seg=20, minor_seg=10,
        location=(sx, sy, 0.432), mat=mats["core_brass_ring"], parent=body_parent,
    )
    add_sphere(
        "front_stanchion_cap", 0.062,
        location=(sx, sy, 0.458),
        scale=(1.0, 1.0, 0.72),
        mat=mats["stanchion_cap_silver"], parent=body_parent, segments=20, rings=12,
    )

    for r_idx, rz in enumerate((0.215, 0.335)):
        _add_tapered_arc_shell(
            f"front_bay_rail_{r_idx}", (CENTER_X, CENTER_Y),
            r_bot_in=0.335, r_bot_out=0.370, r_top_in=0.335, r_top_out=0.370,
            z_bot=rz - 0.018, z_top=rz + 0.018,
            ang_start_deg=FRONT_AXIS_DEG - 40.0, ang_end_deg=FRONT_AXIS_DEG + 40.0,
            segments=20, mat=mats["core_brass_ring"], parent=body_parent, bevel=0.003,
        )


def build_gapowr(team_color: str = "allied_blue", parity_stage: int = 2):
    """Build the pixel-locked legacy-parity Allied Power Plant (gapowr, 2x2 cells)."""
    reset_scene()
    mats = _make_gapowr_materials(team_color)

    root = make_empty("gapowr_root")
    body = make_empty("body", parent=root)
    fx = make_empty("emissive_core", parent=root)

    # 1. 3-fold symmetric circular notched concrete foundation pad
    _build_concrete_pad(mats, body)

    # 2. Symmetric twin parted clamshell casings (exact remap bounds & clean outer silhouette!)
    slide_d = 0.244
    sr = math.radians(SLIDE_AXIS_DEG)
    dx_s, dy_s = slide_d * math.cos(sr), slide_d * math.sin(sr)
    left_c = (CENTER_X - dx_s, CENTER_Y - dy_s)
    right_c = (CENTER_X + dx_s, CENTER_Y + dy_s)

    _build_clamshell_half(
        "left", left_c,
        ang_start=-198.0, ang_end=-54.0,
        wall_ang_start=-196.0, wall_ang_end=-87.0,
        mats=mats, parent=body,
    )
    _build_clamshell_half(
        "right", right_c,
        ang_start=-54.0, ang_end=+74.0,
        wall_ang_start=-33.0, wall_ang_end=+73.0,
        mats=mats, parent=body,
    )

    # 3. Equilateral triad of IDENTICAL-HEIGHT plasma generator columns (Z_tip = 1.628 cells)
    towers = [
        ("tower_back",  (-0.335, +0.402), +125.0, -55.0, True),
        ("tower_left",  (-0.285, -0.382), -152.0, +42.0, False),
        ("tower_right", (+0.384, +0.072),  +20.0, -170.0, False),
    ]
    for tname, txy, out_deg, cruc_deg, is_back in towers:
        _build_generator_tower(tname, txy, out_deg, cruc_deg, is_back, mats, body, fx)

    # 4. Central turbine shaft, radial struts, molten crucible bowl, and front bay stanchion
    _build_central_reactor_and_crucible(towers, mats, body, fx)

    return root, mats


def main() -> None:
    parser = argparse.ArgumentParser(description="Build Allied Power Plant (gapowr) in Blender")
    parser.add_argument("--locked-only", action="store_true", help="Render only pixel-locked audit passes")
    parser.add_argument("--samples-iso", type=int, default=40)
    parser.add_argument("--samples-hero", type=int, default=64)
    parser.add_argument("--out-dir", type=Path, default=Path("e:/Repositories/nuRA2/.tmp/asset3d_out/gapowr"))
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    args = parser.parse_args(argv)

    ref_meta_path = Path("e:/Repositories/nuRA2/.tmp/asset3d_ref/decoded/gapowr/gapowr_ref_meta.json")
    ref_meta = json.loads(ref_meta_path.read_text(encoding="utf-8"))
    cw, ch = ref_meta["canvas_size"]
    au, av = ref_meta["world_origin_px"]

    root, mats = build_gapowr("allied_blue", parity_stage=2)

    locked = render_locked_structure_passes(
        "gapowr", root, args.out_dir,
        canvas_w=cw, canvas_h=ch, anchor_u=au, anchor_v=av,
        supersample=4, samples_iso=args.samples_iso,
    )
    print(f"GAPOWR LOCKED PASSES DONE ({locked['render_device']})")

    if not args.locked_only:
        stats = render_asset_suite(
            "gapowr", root, mats, args.out_dir,
            iso_target=(CENTER_X, CENTER_Y, 0.72), iso_ortho_scale=2.75,
            hero_cam_loc=(2.75, -2.55, 2.05), rear_cam_loc=(-2.75, 2.55, 2.05),
            hero_target=(CENTER_X, CENTER_Y, 0.74), alt_team_color="soviet_red",
            samples_iso=args.samples_iso, samples_hero=args.samples_hero,
        )
        print(f"GAPOWR FULL SUITE DONE: {stats['triangles']} tris, {stats['glb_size_bytes']} bytes GLB")


if __name__ == "__main__":
    main()
