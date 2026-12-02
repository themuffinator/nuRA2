#!/usr/bin/env python3
"""
nuRA2 Legacy-Parity 2D-to-3D Builder — Soviet Kirov Airship (zep).

Strictly inferred from retail zep.vxl (.hva + unittem.pal) and verified across
all 8 RA2 compass headings (0..315 deg) at locked orthographic scale:
  - Massive 3.09m weathered olive-khaki armored dirigible cigar envelope
    (X=[-1.45, +1.608], Z_axis=0.895, R_y=0.415, R_z=0.375)
  - 3 dark-steel circumferential armor hoops + wide aft Team-Color red hull ring
  - Signature painted Shark-Face nose art conforming smoothly to the prow flanks
    (charcoal jaw mask, jagged amber-gold shark teeth, slanted amber eyes)
  - 4 bold cruciform Team-Color red tail stabilizer fins (X=[-1.487, -1.097])
  - 5 outboard Team-Color red engine nacelles with rear ducted propeller shroud rings
    (1 top-aft pylon + 2 aft-side + 2 mid-side)
  - Underslung armored steel spine, forward rounded Team-Color red command bubble,
    and deep vertical bomb-bay keel with stepped silver front radiator louvers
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

from blender_common import (
    add_box,
    add_cylinder,
    add_extruded_profile_y,
    add_sphere,
    add_torus,
    apply_team_color,
    create_material_library,
    make_empty,
    make_pbr_material,
    render_asset_suite,
    render_unit_8angles_locked,
    reset_scene,
)


# Exact hull cross-section radius envelope (x_m, r_y, r_z) matched to zep_forensic_ortho.png
# (FRONT ALL & REAR ALL confirm exact dirigible radius R_y=0.376, R_z=0.354 centered at Z=0.892)
ZEP_Z_AXIS = 0.892
ZEP_HULL_STATIONS: List[Tuple[float, float, float]] = [
    (-1.460, 0.058, 0.055),
    (-1.320, 0.142, 0.134),
    (-1.120, 0.225, 0.212),
    (-0.880, 0.295, 0.278),
    (-0.680, 0.340, 0.320),
    (-0.380, 0.370, 0.348),
    ( 0.000, 0.378, 0.356),
    ( 0.480, 0.374, 0.352),
    ( 0.860, 0.352, 0.332),
    ( 1.150, 0.308, 0.290),
    ( 1.380, 0.238, 0.224),
    ( 1.530, 0.152, 0.142),
    ( 1.608, 0.048, 0.045),
]


def _interp_hull_r(x: float) -> Tuple[float, float]:
    """Interpolate (ry, rz) of the Kirov dirigible envelope at longitudinal coordinate x."""
    if x <= ZEP_HULL_STATIONS[0][0]:
        return ZEP_HULL_STATIONS[0][1], ZEP_HULL_STATIONS[0][2]
    if x >= ZEP_HULL_STATIONS[-1][0]:
        return ZEP_HULL_STATIONS[-1][1], ZEP_HULL_STATIONS[-1][2]
    for (x0, ry0, rz0), (x1, ry1, rz1) in zip(ZEP_HULL_STATIONS[:-1], ZEP_HULL_STATIONS[1:]):
        if x0 <= x <= x1:
            t = (x - x0) / max(1e-6, x1 - x0)
            return ry0 + t * (ry1 - ry0), rz0 + t * (rz1 - rz0)
    return 0.4, 0.36


def _add_lofted_envelope(
    name: str,
    stations: List[Tuple[float, float, float]],
    z_axis: float,
    segments: int,
    mat: bpy.types.Material,
    parent: bpy.types.Object,
    close_ends: bool = True,
) -> bpy.types.Object:
    """Create a smooth multi-station elliptical dirigible envelope or circumferential band along X."""
    mesh = bpy.data.meshes.new(name)
    bm = bmesh.new()
    rings = []
    for x, ry, rz in stations:
        ring = []
        for i in range(segments):
            a = 2.0 * math.pi * i / segments
            ring.append(bm.verts.new((x, ry * math.cos(a), z_axis + rz * math.sin(a))))
        rings.append(ring)

    for r0, r1 in zip(rings[:-1], rings[1:]):
        for i in range(segments):
            j = (i + 1) % segments
            bm.faces.new((r0[i], r0[j], r1[j], r1[i]))

    if close_ends:
        x_tail = stations[0][0] - 0.018
        vt = bm.verts.new((x_tail, 0.0, z_axis))
        for i in range(segments):
            j = (i + 1) % segments
            bm.faces.new((rings[0][j], rings[0][i], vt))
        x_nose = stations[-1][0] + 0.015
        vn = bm.verts.new((x_nose, 0.0, z_axis))
        for i in range(segments):
            j = (i + 1) % segments
            bm.faces.new((rings[-1][i], rings[-1][j], vn))

    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(mesh)
    bm.free()
    for p in mesh.polygons:
        p.use_smooth = True

    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.parent = parent
    obj.data.materials.append(mat)
    return obj


def _add_surface_decal_patch(
    name: str,
    uv_polys: List[List[Tuple[float, float]]],  # list of polygons in (x, theta_deg) surface coords!
    offset: float,
    mat: bpy.types.Material,
    parent: bpy.types.Object,
) -> bpy.types.Object:
    """
    Create a sleek flush surface-conforming nose-art patch projected directly onto the exact
    dirigible envelope (x, (ry+offset)*cos(theta), Z_axis + (rz+offset)*sin(theta)) with zero
    blocky box edges sticking out of the curved prow!
    """
    mesh = bpy.data.meshes.new(name)
    bm = bmesh.new()
    for poly in uv_polys:
        outer_v = []
        inner_v = []
        for x, th_deg in poly:
            ry, rz = _interp_hull_r(x)
            th = math.radians(th_deg)
            ct, st = math.cos(th), math.sin(th)
            outer_v.append(bm.verts.new((x, (ry + offset) * ct, ZEP_Z_AXIS + (rz + offset) * st)))
            inner_v.append(bm.verts.new((x, (ry - 0.004) * ct, ZEP_Z_AXIS + (rz - 0.004) * st)))
        if len(outer_v) >= 3:
            bm.faces.new(outer_v)
            bm.faces.new(list(reversed(inner_v)))
            n = len(outer_v)
            for i in range(n):
                j = (i + 1) % n
                bm.faces.new((outer_v[i], outer_v[j], inner_v[j], inner_v[i]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(mesh)
    bm.free()
    for p in mesh.polygons:
        p.use_smooth = False
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.parent = parent
    obj.data.materials.append(mat)
    return obj


def _make_zep_materials(team_color: str) -> Dict[str, object]:
    """Retail-calibrated Kirov Airship materials sampled from zep.vxl (unittem.pal)."""
    mats = create_material_library(team_color)

    # Sampled zep.vxl golden-khaki armored envelope: idx 135=(150,134,81), 138=(121,105,65), 160=(69,56,36)
    mats["zep_envelope"] = make_pbr_material(
        "ZEP_EnvelopeKhaki", (0.50, 0.43, 0.25), metallic=0.16, roughness=0.52,
        bump_strength=0.06, bump_scale=36.0, ao_darkening=0.42,
    )
    mats["zep_steel_dark"] = make_pbr_material(
        "ZEP_SteelDark", (0.22, 0.22, 0.23), metallic=0.56, roughness=0.40,
        bump_strength=0.04, bump_scale=64.0, ao_darkening=0.42,
    )
    mats["zep_steel_mid"] = make_pbr_material(
        "ZEP_SteelMid", (0.34, 0.34, 0.36), metallic=0.50, roughness=0.40,
        bump_strength=0.04, bump_scale=62.0, ao_darkening=0.38,
    )
    mats["zep_window_silver"] = make_pbr_material(
        "ZEP_BaySilver", (0.72, 0.73, 0.76), metallic=0.36, roughness=0.32,
        bump_strength=0.02, bump_scale=60.0, ao_darkening=0.28,
    )
    mats["zep_shark_black"] = make_pbr_material(
        "ZEP_SharkBlack", (0.06, 0.06, 0.07), metallic=0.08, roughness=0.62,
        bump_strength=0.02, bump_scale=50.0, ao_darkening=0.35,
    )
    mats["zep_shark_gold"] = make_pbr_material(
        "ZEP_SharkAmber", (0.94, 0.62, 0.08), metallic=0.10, roughness=0.35,
        bump_strength=0.01, bump_scale=50.0, ao_darkening=0.15,
        emission_srgb=(0.94, 0.56, 0.06), emission_strength=0.35,
    )
    mats["zep_team"] = make_pbr_material(
        "ZEP_TeamRed", (0.76, 0.11, 0.11), metallic=0.20, roughness=0.40,
        bump_strength=0.03, bump_scale=58.0, ao_darkening=0.36,
        coat_weight=0.14, is_team_color=True, team_shade=0.84,
    )

    apply_team_color(mats, team_color)
    return mats


def _add_nacelle(
    name: str,
    pod_center: Tuple[float, float, float],
    pylon_start: Tuple[float, float, float],
    mats: Dict[str, object],
    parent: bpy.types.Object,
) -> None:
    """Build ONE outboard Team-Color red engine nacelle + pylon + rear ducted propeller ring."""
    px, py, pz = pod_center
    sx, sy, sz = pylon_start
    mx, my, mz = 0.5 * (px + sx), 0.5 * (py + sy), 0.5 * (pz + sz)
    dx, dy, dz = px - sx, py - sy, pz - sz
    span_yz = math.hypot(dy, dz)
    # Pylon connecting envelope solidly to engine pod
    if abs(dy) > abs(dz):
        add_box(
            f"{name}_pylon", (0.145, span_yz + 0.06, 0.062),
            location=(mx, my, mz),
            rotation=(0.0, 0.0, math.atan2(dx, dy) * -0.4),
            mat=mats["zep_team"], parent=parent, bevel=0.005,
        )
    else:
        add_box(
            f"{name}_pylon", (0.145, 0.068, span_yz + 0.06),
            location=(mx, my, mz),
            mat=mats["zep_team"], parent=parent, bevel=0.005,
        )
    # Main engine bullet nacelle
    add_cylinder(
        f"{name}_body", 0.088, 0.072, 0.270, segments=18,
        location=(px + 0.025, py, pz), rotation=(0.0, math.radians(90.0), 0.0),
        mat=mats["zep_team"], parent=parent, bevel=0.006,
    )
    # Rear ducted propeller shroud ring & dark inner rotor hub
    shroud = add_torus(
        f"{name}_shroud", 0.106, 0.028, major_seg=20, minor_seg=10,
        location=(px - 0.100, py, pz), mat=mats["zep_team"], parent=parent,
    )
    shroud.rotation_euler = (0.0, math.radians(90.0), 0.0)
    add_cylinder(
        f"{name}_prop_hub", 0.046, 0.036, 0.065, segments=14,
        location=(px - 0.110, py, pz), rotation=(0.0, math.radians(90.0), 0.0),
        mat=mats["zep_steel_dark"], parent=parent, bevel=0.003,
    )


def build_zep(team_color: str = "soviet_red"):
    """Build the 8-angle VXL-locked Soviet Kirov Airship (zep)."""
    reset_scene()
    mats = _make_zep_materials(team_color)

    root = make_empty("zep_root")
    body = make_empty("body", parent=root)

    # ------------------------------------------------------------------
    # 1. Massive Armored Olive-Khaki Dirigible Envelope
    # ------------------------------------------------------------------
    _add_lofted_envelope(
        "dirigible_envelope", ZEP_HULL_STATIONS, ZEP_Z_AXIS, segments=32,
        mat=mats["zep_envelope"], parent=body, close_ends=True,
    )

    # 3 Heavy Dark-Steel Circumferential Structural Hoops (X = -0.78, +0.05, +0.76)
    for r_idx, rx in enumerate((-0.78, 0.05, 0.76)):
        ry, rz = _interp_hull_r(rx)
        ring_st = [
            (rx - 0.055, ry + 0.014, rz + 0.014),
            (rx + 0.055, ry + 0.014, rz + 0.014),
        ]
        _add_lofted_envelope(
            f"hull_steel_hoop_{r_idx}", ring_st, ZEP_Z_AXIS, segments=32,
            mat=mats["zep_steel_dark"], parent=body, close_ends=False,
        )

    # Wide Aft RED TEAM-COLOR Hull Band (exact zep.vxl Remap[0]: X=[-0.707, -0.364])
    band_st = []
    for bx in (-0.705, -0.590, -0.475, -0.365):
        ry, rz = _interp_hull_r(bx)
        band_st.append((bx, ry + 0.010, rz + 0.010))
    _add_lofted_envelope(
        "hull_aft_team_band", band_st, ZEP_Z_AXIS, segments=32,
        mat=mats["zep_team"], parent=body, close_ends=False,
    )

    # ------------------------------------------------------------------
    # 2. Iconic Painted Shark-Face Nose Art (100% flush surface-conforming polygons!)
    #    Projected cleanly onto the curved dirigible prow with zero sticking-out boxes!
    # ------------------------------------------------------------------
    jaw_polys: List[List[Tuple[float, float]]] = []
    teeth_polys: List[List[Tuple[float, float]]] = []
    eye_bg_polys: List[List[Tuple[float, float]]] = []
    eye_glow_polys: List[List[Tuple[float, float]]] = []

    for sgn in (1.0, -1.0):
        def th(deg_from_side: float) -> float:
            # 0 deg = pure +Y (left flank) or 180 deg = pure -Y (right flank); +deg goes UP (+Z)
            return deg_from_side if sgn > 0 else (180.0 - deg_from_side)

        # Curved dark shark mouth mask along lower prow (X = +0.92..+1.54)
        jaw_xs = [0.94, 1.06, 1.18, 1.30, 1.42, 1.52]
        jaw_lo = [-44.0, -52.0, -56.0, -55.0, -48.0, -34.0]
        jaw_hi = [-14.0, -20.0, -22.0, -18.0, -12.0, -6.0]
        for i in range(len(jaw_xs) - 1):
            jaw_polys.append([
                (jaw_xs[i], th(jaw_lo[i])),
                (jaw_xs[i + 1], th(jaw_lo[i + 1])),
                (jaw_xs[i + 1], th(jaw_hi[i + 1])),
                (jaw_xs[i], th(jaw_hi[i])),
            ])

        # Sharp triangular jagged amber-gold shark teeth inside the grinning mouth!
        for i in range(len(jaw_xs) - 1):
            x0, x1 = jaw_xs[i], jaw_xs[i + 1]
            xm = 0.5 * (x0 + x1)
            t_hi = 0.5 * (jaw_hi[i] + jaw_hi[i + 1]) - 2.0
            t_lo = 0.5 * (jaw_lo[i] + jaw_lo[i + 1]) + 4.0
            # Upper fangs pointing down
            teeth_polys.append([(x0 + 0.015, th(t_hi)), (x1 - 0.015, th(t_hi)), (xm, th(t_lo + 4.0))])
            # Lower fangs pointing up between upper teeth
            if i < len(jaw_xs) - 2:
                teeth_polys.append([(xm, th(t_lo)), (x1 + 0.045, th(t_lo)), (x1, th(t_hi - 5.0))])

        # Menacing slanted almond-shaped shark eye (dark outline + amber glow iris!)
        eye_bg_polys.append([
            (1.08, th(34.0)), (1.24, th(28.0)), (1.38, th(18.0)),
            (1.34, th(10.0)), (1.20, th(18.0)), (1.06, th(26.0)),
        ])
        eye_glow_polys.append([
            (1.12, th(30.0)), (1.24, th(25.0)), (1.34, th(18.0)),
            (1.31, th(14.0)), (1.20, th(20.0)), (1.10, th(26.0)),
        ])

    _add_surface_decal_patch("shark_jaw_mask", jaw_polys, offset=0.005, mat=mats["zep_shark_black"], parent=body)
    _add_surface_decal_patch("shark_teeth", teeth_polys, offset=0.009, mat=mats["zep_shark_gold"], parent=body)
    _add_surface_decal_patch("shark_eyes_bg", eye_bg_polys, offset=0.005, mat=mats["zep_shark_black"], parent=body)
    _add_surface_decal_patch("shark_eyes_glow", eye_glow_polys, offset=0.009, mat=mats["zep_shark_gold"], parent=body)

    # ------------------------------------------------------------------
    # 3. 4 Cruciform RED TEAM-COLOR Tail Stabilizer Fins (X=[-1.487, -1.097])
    #    Exact zep.vxl Remap[1..4]: Z=[0.478..1.275], |Y|<=0.402, bold wide blades!
    # ------------------------------------------------------------------
    fin_top_prof = [
        (-1.490, ZEP_Z_AXIS + 0.06),
        (-1.095, ZEP_Z_AXIS + 0.14),
        (-1.175, 1.285),
        (-1.490, 1.285),
    ]
    add_extruded_profile_y(
        "tail_fin_top", fin_top_prof, y_center=0.0, width_y=0.115,
        mat=mats["zep_team"], parent=body, bevel=0.008,
    )
    fin_bot_prof = [
        (-1.490, ZEP_Z_AXIS - 0.06),
        (-1.095, ZEP_Z_AXIS - 0.14),
        (-1.175, 0.472),
        (-1.490, 0.472),
    ]
    add_extruded_profile_y(
        "tail_fin_bot", fin_bot_prof, y_center=0.0, width_y=0.115,
        mat=mats["zep_team"], parent=body, bevel=0.008,
    )
    for side, sgn in (("left", 1.0), ("right", -1.0)):
        fh = add_extruded_profile_y(
            f"tail_fin_{side}",
            [(-1.490, 0.06), (-1.095, 0.14), (-1.175, 0.406), (-1.490, 0.406)],
            y_center=0.0, width_y=0.115,
            mat=mats["zep_team"], parent=body, bevel=0.008,
        )
        fh.location = (0.0, 0.0, ZEP_Z_AXIS)
        fh.rotation_euler = (math.radians(-90.0 * sgn), 0.0, 0.0)

    # ------------------------------------------------------------------
    # 4. 5 Outboard RED TEAM-COLOR Engine Nacelles + Ducted Thruster Shrouds
    #    Exact zep.vxl Remap[0, 5, 6]:
    #      * Top-aft:  X=-0.545, Y=0,     Z=1.415 (reaches Z_max = 1.525)
    #      * Aft-side: X=-0.545, Y=+/-0.545, Z=0.892 (reaches |Y| = 0.654)
    #      * Mid-side: X=+0.085, Y=+/-0.562, Z=0.892 (reaches |Y| = 0.675)
    # ------------------------------------------------------------------
    _add_nacelle("nacelle_top", (-0.545, 0.0, 1.415), (-0.545, 0.0, 1.180), mats, body)
    for side, sgn in (("left", 1.0), ("right", -1.0)):
        _add_nacelle(f"nacelle_aft_{side}", (-0.545, sgn * 0.545, ZEP_Z_AXIS), (-0.545, sgn * 0.355, ZEP_Z_AXIS), mats, body)
        _add_nacelle(f"nacelle_mid_{side}", (0.085, sgn * 0.562, ZEP_Z_AXIS), (0.045, sgn * 0.380, ZEP_Z_AXIS), mats, body)

    # ------------------------------------------------------------------
    # 5. Underslung Armored Gondola Keel, Forward Red Command Bubble & Silver Louver Bay
    #    Exact bounds: spine X=[-0.72..+0.96], red bubble X=[+0.622..+0.874, Z=0.364..0.501],
    #                  deep keel X=[-0.54..+0.20, Z=0.0..0.48]
    # ------------------------------------------------------------------
    spine_prof = [
        (-0.740, 0.520),
        (-0.620, 0.460),
        (0.930, 0.460),
        (0.995, 0.515),
        (0.930, 0.570),
        (-0.700, 0.590),
    ]
    add_extruded_profile_y(
        "gondola_spine", spine_prof, y_center=0.0, width_y=0.220,
        mat=mats["zep_steel_mid"], parent=body, bevel=0.008,
    )

    # Forward Rounded RED TEAM-COLOR Observation / Command Bubble (exact zep.vxl Remap[7]!)
    add_sphere(
        "gondola_red_nose_bubble", 0.132,
        location=(0.748, 0.0, 0.422),
        scale=(1.08, 1.00, 0.68),
        mat=mats["zep_team"], parent=body, segments=22, rings=12,
    )

    # Deep Vertical Armored Bomb-Bay / Rudder Keel (Z = 0.0..0.48, X = -0.54..+0.19)
    keel_prof = [
        (-0.470, 0.002),
        (0.165, 0.002),
        (0.185, 0.370),
        (0.280, 0.470),
        (-0.560, 0.470),
        (-0.375, 0.220),
    ]
    add_extruded_profile_y(
        "gondola_bomb_keel", keel_prof, y_center=0.0, width_y=0.175,
        mat=mats["zep_steel_dark"], parent=body, bevel=0.008,
    )

    # Stepped light-silver front bay radiator/window stack on forward keel face (X=+0.08..+0.19, Z=0.04..0.38)
    for s_idx, sz in enumerate((0.065, 0.155, 0.245, 0.335)):
        add_box(
            f"keel_front_window_{s_idx}", (0.056, 0.148, 0.058),
            location=(0.168, 0.0, sz),
            mat=mats["zep_window_silver"], parent=body, bevel=0.004,
        )

    return root, mats


def main() -> None:
    parser = argparse.ArgumentParser(description="Build 8-angle VXL-locked Soviet Kirov Airship (zep)")
    parser.add_argument("--angles-only", action="store_true")
    parser.add_argument("--samples-iso", type=int, default=32)
    parser.add_argument("--samples-hero", type=int, default=64)
    parser.add_argument("--out-dir", type=Path, default=Path("e:/Repositories/nuRA2/.tmp/asset3d_out/zep"))
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    args = parser.parse_args(argv)

    ref_meta = json.loads(Path("e:/Repositories/nuRA2/.tmp/asset3d_ref/decoded/zep/zep_ref_meta.json").read_text(encoding="utf-8"))
    root, mats = build_zep("soviet_red")

    a8 = render_unit_8angles_locked(
        "zep", root, args.out_dir,
        ortho_scale_cells=float(ref_meta["locked_8angle_ortho_scale_cells"]),
        target_z=float(ref_meta["locked_8angle_target"][2]),
        res_px=int(ref_meta["locked_8angle_res_px"]),
        samples=args.samples_iso,
    )
    print(f"ZEP 8-ANGLE LOCKED PASSES DONE ({a8['render_device']})")

    if not args.angles_only:
        stats = render_asset_suite(
            "zep", root, mats, args.out_dir,
            iso_target=(0.05, 0.0, 0.72), iso_ortho_scale=3.80,
            hero_cam_loc=(3.85, -3.15, 2.25), rear_cam_loc=(-3.85, 3.15, 2.25),
            hero_target=(0.05, 0.0, 0.72), alt_team_color="allied_blue",
            samples_iso=args.samples_iso, samples_hero=args.samples_hero,
        )
        print(f"ZEP FULL SUITE DONE: {stats['triangles']} tris, {stats['glb_size_bytes']} bytes GLB")


if __name__ == "__main__":
    main()
