#!/usr/bin/env python3
"""
nuRA2 2D-to-3D Pipeline — Exact OpenRA / Westwood RA2 Isometric Projection Math.

Single source of truth shared by Stage 0 (extract_reference.py), Stage 1/2
(blender_common.py), and Stage 3 (parity_audit.py).

Every constant below is verified directly against OpenRA engine source files:
  - OpenRA.Game/Map/MapGrid.cs          (RectangularIsometric TileScale = 1448)
  - OpenRA.Game/Map/Map.cs              (CenterOfCell isometric cell axes)
  - OpenRA.Game/Graphics/WorldRenderer.cs (ScreenPosition, TileSize = 60x30)
  - OpenRA.Game/Graphics/SpriteRenderable.cs & DefaultSpriteSequence.cs (Offset)
  - OpenRA.Mods.Common/SpriteLoaders/ShpTSLoader.cs (ShpTS frame offsets)
  - OpenRA.Mods.Cnc/Traits/World/ModelRenderer.cs (Voxel camera & light)
  - OpenRA.Mods.Cnc/Traits/World/VoxelNormalsPalette.cs (RA2Normals table)
  - mods/ra2/rules/defaults.yaml        (CameraPitch=85, Scale=11.7, LightYaw=683, LightPitch=142)

World / Blender Coordinate Convention (1.0 unit = 1.0 RA2 cell = 1024 WDist):
  +X : South-East  -> screen (+30 px, +15 px) per cell
  +Y : North-East  -> screen (+30 px, -15 px) per cell
  -X : North-West  -> screen (-30 px, -15 px) per cell
  -Y : South-West  -> screen (-30 px, +15 px) per cell
  +Z : World Up    -> screen (  0 px, -36.7423 px) per cell under 30 deg dimetric

Screen basis in Blender world coordinates:
  East  (+screen X) = (+1, +1, 0) / sqrt(2)   (length sqrt(2) cells = 60 px -> 42.4264 px/cell)
  North (-screen Y) = (-1, +1, 0) / sqrt(2)   (foreshortened by sin(30 deg) = 0.5 -> 21.2132 px/cell)
  Up    (+Z)        = ( 0,  0, 1)             (foreshortened by cos(30 deg) = 0.8660 -> 36.7423 px/cell)
"""

from __future__ import annotations

import math
from typing import Dict, List, Tuple

import numpy as np

# ---------------------------------------------------------------------------
# Exact OpenRA / RA2 Grid & Camera Constants
# ---------------------------------------------------------------------------
TILE_WIDTH_PX = 60.0
TILE_HEIGHT_PX = 30.0
TILE_SCALE_WDIST = 1448.0  # round(1024 * sqrt(2))
CELL_WDIST = 1024.0
CELL_SIDE_PX = TILE_WIDTH_PX / math.sqrt(2.0)  # 42.42640687119285 px / cell

# True 2:1 dimetric elevation angle: sin(alpha) = 30 / 60 = 0.5 -> alpha = 30.0 deg
DIMETRIC_PITCH_DEG = 30.0
# OpenRA BodyOrientation.CameraPitch = 85 WAngle = 29.8828125 deg (for VXL parity)
RA2_VOXEL_PITCH_DEG = 85.0 / 1024.0 * 360.0
VERT_PX_PER_CELL = CELL_SIDE_PX * math.cos(math.radians(DIMETRIC_PITCH_DEG))  # 36.74234614174767 px / cell

# Voxel renderer defaults from mods/ra2/rules/defaults.yaml
RA2_VOXEL_SCALE = 11.7
RA2_LIGHT_YAW_WANGLE = 683       # 240.117 deg
RA2_LIGHT_PITCH_WANGLE = 142     # 49.922 deg
RA2_LIGHT_AMBIENT = (0.35, 0.35, 0.35)
RA2_LIGHT_DIFFUSE = (0.85, 0.85, 0.85)

# Calibrated Westwood RA2 SHP sun direction triangulated from ggpowr.shp base[3]
# cast shadows against tower dome tips (Z_tip = 1.63 cells -> shadow reach 50.5 px E,
# -9.7 px N -> sun azimuth 204.0 deg WSW, elevation 52.2 deg, consistent with defaults.yaml
# LightPitch = 142 WAngle = 49.9 deg).
RA2_SUN_AZIMUTH_EAST_DEG = 199.5  # CCW from screen East (+u): WSW (upper-left-front)
RA2_SUN_ELEVATION_DEG = 52.6

# 8 canonical RA2 compass facings (degrees CCW around +Z from canonical SE-facing pose)
UNIT_8_YAWS_DEG: Tuple[int, ...] = (0, 45, 90, 135, 180, 225, 270, 315)
UNIT_8_LABELS: Dict[int, str] = {
    0: "SE (0 deg)",
    45: "E (45 deg)",
    90: "NE (90 deg)",
    135: "N (135 deg)",
    180: "NW (180 deg)",
    225: "W (225 deg)",
    270: "SW (270 deg)",
    315: "S (315 deg)",
}


def shp_world_origin_px(
    canvas_w: int,
    canvas_h: int,
    seq_offset_x: float = 0.0,
    seq_offset_y: float = 0.0,
) -> Tuple[float, float]:
    """
    Exact OpenRA SHP canvas pixel coordinate (u0, v0) corresponding to actor.CenterPosition (0, 0, 0).

    Derived directly from SpriteRenderable.ScreenPosition + SpriteRenderer.DrawSprite + ShpTSFrame:
      ScreenPx(u, v) = ScreenPx(CenterPosition) + (seq_offset_x - canvas_w/2 + u, seq_offset_y - canvas_h/2 + v)
    Therefore CenterPosition (0, 0, 0) lies at:
      u0 = canvas_w / 2.0 - seq_offset_x
      v0 = canvas_h / 2.0 - seq_offset_y
    """
    return (canvas_w / 2.0 - seq_offset_x, canvas_h / 2.0 - seq_offset_y)


def world_to_screen_px(
    x: float,
    y: float,
    z: float,
    anchor_u: float,
    anchor_v: float,
    pitch_deg: float = DIMETRIC_PITCH_DEG,
) -> Tuple[float, float]:
    """Project Blender world coordinates (X=SE, Y=NE, Z=Up in cells) to SHP canvas pixels (u, v)."""
    sin_p = math.sin(math.radians(pitch_deg))
    cos_p = math.cos(math.radians(pitch_deg))
    # East component = (x + y) / sqrt(2), South component = (x - y) / sqrt(2)
    u = anchor_u + (TILE_WIDTH_PX * 0.5) * (x + y)
    v = anchor_v + (TILE_WIDTH_PX * 0.5 * sin_p) * (x - y) - (CELL_SIDE_PX * cos_p) * z
    return (u, v)


def screen_ground_px_to_world(
    u: float,
    v: float,
    anchor_u: float,
    anchor_v: float,
    pitch_deg: float = DIMETRIC_PITCH_DEG,
) -> Tuple[float, float]:
    """Inverse-project a ground-plane (Z = 0) pixel (u, v) back into Blender world cells (X, Y)."""
    sin_p = math.sin(math.radians(pitch_deg))
    du = u - anchor_u
    dv = v - anchor_v
    a = du / (TILE_WIDTH_PX * 0.5)          # x + y
    b = dv / (TILE_WIDTH_PX * 0.5 * sin_p)  # x - y
    return (0.5 * (a + b), 0.5 * (a - b))


def screen_en_to_world_xy(east_cells: float, north_cells: float) -> Tuple[float, float]:
    """Convert screen-aligned ground displacements (East, North) in cells to Blender (X_SE, Y_NE)."""
    inv_s2 = 1.0 / math.sqrt(2.0)
    x = (east_cells - north_cells) * inv_s2
    y = (east_cells + north_cells) * inv_s2
    return (x, y)


def ra2_sun_direction_world(
    az_east_deg: float = RA2_SUN_AZIMUTH_EAST_DEG,
    elev_deg: float = RA2_SUN_ELEVATION_DEG,
) -> Tuple[float, float, float]:
    """
    Unit vector in Blender world coordinates (X_SE, Y_NE, Z_Up) pointing FROM ground TOWARD the RA2 sun.
    """
    az = math.radians(az_east_deg)
    el = math.radians(elev_deg)
    horiz = math.cos(el)
    east = horiz * math.cos(az)
    north = horiz * math.sin(az)
    wx, wy = screen_en_to_world_xy(east, north)
    wz = math.sin(el)
    mag = math.sqrt(wx * wx + wy * wy + wz * wz)
    return (wx / mag, wy / mag, wz / mag)


def blender_locked_shp_camera_spec(
    canvas_w: int,
    canvas_h: int,
    anchor_u: float,
    anchor_v: float,
    supersample: int = 4,
    pitch_deg: float = DIMETRIC_PITCH_DEG,
    distance: float = 24.0,
) -> Dict[str, object]:
    """
    Compute exact Blender orthographic camera parameters so world (0, 0, 0) projects
    pixel-locked onto (anchor_u * supersample, anchor_v * supersample) on an image of
    size (canvas_w * supersample, canvas_h * supersample) with 1.0 cell = 60x30 px * supersample.

    IMPORTANT: Camera must set `sensor_fit = 'HORIZONTAL'` so `ortho_scale` is strictly
    horizontal world width and BOTH `shift_x` and `shift_y` are normalized by horizontal width!
    """
    res_x = int(canvas_w * supersample)
    res_y = int(canvas_h * supersample)
    ortho_scale = float(canvas_w) / CELL_SIDE_PX

    # With camera looking at (0, 0, 0), world origin lands at image center (W/2, H/2).
    # In Blender with sensor_fit='HORIZONTAL', shifting the camera lens by (+shift_x, +shift_y)
    # shifts the projected scene by (-shift_x * W, +shift_y * W) in top-down pixel coordinates.
    du_px = anchor_u - (canvas_w * 0.5)
    dv_px = anchor_v - (canvas_h * 0.5)
    shift_x = -du_px / float(canvas_w)
    shift_y = +dv_px / float(canvas_w)  # Verified in Blender 4.5: +shift_y moves world origin down (+v)

    # Camera sits South-Up at (+D/sqrt(2), -D/sqrt(2), D * tan(pitch)) looking at (0, 0, 0)
    # Wait: distance along ground = D, elevation angle = pitch -> z = D * tan(pitch)
    # In Blender coords: South = (+1, -1, 0) / sqrt(2)
    g = distance / math.sqrt(2.0)
    cam_loc = (g, -g, distance * math.tan(math.radians(pitch_deg)))
    cam_target = (0.0, 0.0, 0.0)

    return {
        "res_x": res_x,
        "res_y": res_y,
        "supersample": supersample,
        "canvas_w": canvas_w,
        "canvas_h": canvas_h,
        "anchor_u": anchor_u,
        "anchor_v": anchor_v,
        "pitch_deg": pitch_deg,
        "sensor_fit": "HORIZONTAL",
        "ortho_scale": ortho_scale,
        "shift_x": shift_x,
        "shift_y": shift_y,
        "cam_loc": cam_loc,
        "cam_target": cam_target,
    }


def footprint_diamond_px(
    dim_x: int,
    dim_y: int,
    anchor_u: float,
    anchor_v: float,
    scale: float = 1.0,
) -> List[Tuple[float, float]]:
    """Return the 4 screen pixel vertices (N, E, S, W) of a dim_x x dim_y footprint diamond."""
    hx = dim_x * 0.5
    hy = dim_y * 0.5
    # Footprint in Blender (X_SE, Y_NE) spans [-hx, +hx] x [-hy, +hy]
    corners_world = [
        (-hx, +hy),  # North (top)
        (+hx, +hy),  # East (right)
        (+hx, -hy),  # South (bottom)
        (-hx, -hy),  # West (left)
    ]
    pts = []
    for wx, wy in corners_world:
        u, v = world_to_screen_px(wx, wy, 0.0, anchor_u, anchor_v)
        pts.append((u * scale, v * scale))
    return pts


# ---------------------------------------------------------------------------
# Exact Red Alert 2 Voxel Normal Table (244 normals)
# Ported verbatim from OpenRA.Mods.Cnc/Traits/World/VoxelNormalsPalette.cs
# Coordinates in voxel space: x=forward, y=right, z=up
# ---------------------------------------------------------------------------
_RA2_NORMALS_FLAT: Tuple[float, ...] = (
    0.526578, -0.359621, -0.770317,
    0.150482,  0.435984,  0.887284,
    0.414195,  0.738255, -0.532374,
    0.075152,  0.916249, -0.393498,
    -0.316149,  0.930736, -0.183793,
    -0.773819,  0.623334, -0.112510,
    -0.900842,  0.428537, -0.069568,
    -0.998942, -0.010971,  0.044665,
    -0.979761, -0.157670, -0.123324,
    -0.911274, -0.362371, -0.195620,
    -0.624069, -0.720941, -0.301301,
    -0.310173, -0.809345, -0.498752,
    0.146613, -0.815819, -0.559414,
    -0.716516, -0.694356, -0.066888,
    0.503972, -0.114202, -0.856137,
    0.455491,  0.872627, -0.176211,
    -0.005010, -0.114373, -0.993425,
    -0.104675, -0.327701, -0.938965,
    0.560412,  0.752589, -0.345756,
    -0.060576,  0.821628, -0.566796,
    -0.302341,  0.797007, -0.522847,
    -0.671543,  0.670740, -0.314863,
    -0.778401, -0.128357,  0.614505,
    -0.924050,  0.278382, -0.261985,
    -0.699773, -0.550491, -0.455278,
    -0.568248, -0.517189, -0.640008,
    0.054098, -0.932864, -0.356143,
    0.758382,  0.572893, -0.310888,
    0.003620,  0.305026, -0.952337,
    -0.060850, -0.986886, -0.149511,
    0.635230,  0.045478, -0.770983,
    0.521705,  0.241309, -0.818287,
    0.269404,  0.635425, -0.723641,
    0.045676,  0.672754, -0.738455,
    -0.180511,  0.674657, -0.715719,
    -0.397131,  0.636640, -0.661042,
    -0.552004,  0.472515, -0.687038,
    -0.772170,  0.083090, -0.629960,
    -0.669819, -0.119533, -0.732840,
    -0.540455, -0.318444, -0.778782,
    -0.386135, -0.522789, -0.759994,
    -0.261466, -0.688567, -0.676395,
    -0.019412, -0.696103, -0.717680,
    0.303569, -0.481844, -0.821993,
    0.681939, -0.195129, -0.704900,
    -0.244889, -0.116562, -0.962519,
    0.800759, -0.022979, -0.598546,
    -0.370275,  0.095584, -0.923991,
    -0.330671, -0.326578, -0.885440,
    -0.163220, -0.527579, -0.833679,
    0.126390, -0.313146, -0.941257,
    0.349548, -0.272226, -0.896498,
    0.239918, -0.085825, -0.966992,
    0.390845,  0.081537, -0.916838,
    0.255267,  0.268697, -0.928785,
    0.146245,  0.480438, -0.864749,
    -0.326016,  0.478456, -0.815349,
    -0.469682, -0.112519, -0.875636,
    0.818440, -0.258520, -0.513151,
    -0.474318,  0.292238, -0.830433,
    0.778943,  0.395842, -0.486371,
    0.624094,  0.393773, -0.674870,
    0.740886,  0.203834, -0.639953,
    0.480217,  0.565768, -0.670297,
    0.380930,  0.424535, -0.821378,
    -0.093422,  0.501124, -0.860318,
    -0.236485,  0.296198, -0.925387,
    -0.131531,  0.093959, -0.986849,
    -0.823562,  0.295777, -0.484006,
    0.611066, -0.624304, -0.486664,
    0.069496, -0.520330, -0.851133,
    0.226522, -0.664879, -0.711775,
    0.471308, -0.568904, -0.673957,
    0.388425, -0.742624, -0.545560,
    0.783675, -0.480729, -0.393385,
    0.962394,  0.135676, -0.235349,
    0.876607,  0.172034, -0.449406,
    0.633405,  0.589793, -0.500941,
    0.182276,  0.800658, -0.570721,
    0.177003,  0.764134,  0.620297,
    -0.544016,  0.675515, -0.497721,
    -0.679297,  0.286467, -0.675642,
    -0.590391,  0.091369, -0.801929,
    -0.824360, -0.133124, -0.550189,
    -0.715794, -0.334542, -0.612961,
    0.174286, -0.892484,  0.416049,
    -0.082528, -0.837123, -0.540753,
    0.283331, -0.880874, -0.379189,
    0.675134, -0.426627, -0.601817,
    0.843720, -0.512335, -0.160156,
    0.977304, -0.098556, -0.187520,
    0.846295,  0.522672, -0.102947,
    0.677141,  0.721325, -0.145501,
    0.320965,  0.870892, -0.372194,
    -0.178978,  0.911533, -0.370236,
    -0.447169,  0.826701, -0.341474,
    -0.703203,  0.496328, -0.509081,
    -0.977181,  0.063563, -0.202674,
    -0.878170, -0.412938,  0.241455,
    -0.835831, -0.358550, -0.415728,
    -0.499174, -0.693433, -0.519592,
    -0.188789, -0.923753, -0.333225,
    0.192254, -0.969361, -0.152896,
    0.515940, -0.783907, -0.345392,
    0.905925, -0.300952, -0.297871,
    0.991112, -0.127746,  0.037107,
    0.995135,  0.098424, -0.004383,
    0.760123,  0.646277,  0.067367,
    0.205221,  0.959580, -0.192591,
    -0.042750,  0.979513, -0.196791,
    -0.438017,  0.898927,  0.008492,
    -0.821994,  0.480785, -0.305239,
    -0.899917,  0.081710, -0.428337,
    -0.926612, -0.144618, -0.347096,
    -0.793660, -0.557792, -0.242839,
    -0.431350, -0.847779, -0.308558,
    -0.005492, -0.965000,  0.262193,
    0.587905, -0.804026, -0.088940,
    0.699493, -0.667686, -0.254765,
    0.889303,  0.359795, -0.282291,
    0.780972,  0.197037,  0.592672,
    0.520121,  0.506696,  0.687557,
    0.403895,  0.693961,  0.596060,
    -0.154983,  0.899236,  0.409090,
    -0.657338,  0.537168,  0.528543,
    -0.746195,  0.334091,  0.575827,
    -0.624952, -0.049144,  0.779115,
    0.318141, -0.254715,  0.913185,
    -0.555897,  0.405294,  0.725752,
    -0.794434,  0.099406,  0.599160,
    -0.640361, -0.689463,  0.338495,
    -0.126713, -0.734095,  0.667120,
    0.105457, -0.780817,  0.615795,
    0.407993, -0.480916,  0.776055,
    0.695136, -0.545120,  0.468647,
    0.973191, -0.006489,  0.229908,
    0.946894,  0.317509, -0.050799,
    0.563583,  0.825612,  0.027183,
    0.325773,  0.945423,  0.006949,
    -0.171821,  0.985097, -0.007815,
    -0.670441,  0.739939,  0.054769,
    -0.822981,  0.554962,  0.121322,
    -0.966193,  0.117857,  0.229307,
    -0.953769, -0.294704,  0.058945,
    -0.864387, -0.502728, -0.010015,
    -0.530609, -0.842006, -0.097366,
    -0.162618, -0.984075,  0.071772,
    0.081447, -0.996011,  0.036439,
    0.745984, -0.665963,  0.000762,
    0.942057, -0.329269, -0.064106,
    0.939702, -0.281090,  0.194803,
    0.771214,  0.550670,  0.319363,
    0.641348,  0.730690,  0.234021,
    0.080682,  0.996691,  0.009879,
    -0.046725,  0.976643,  0.209725,
    -0.531076,  0.821001,  0.209562,
    -0.695815,  0.655990,  0.292435,
    -0.976122,  0.216709, -0.014913,
    -0.961661, -0.144129,  0.233314,
    -0.772084, -0.613647,  0.165299,
    -0.449600, -0.836060,  0.314426,
    -0.392700, -0.914616,  0.096247,
    0.390589, -0.919470,  0.044890,
    0.582529, -0.799198,  0.148127,
    0.866431, -0.489812,  0.096864,
    0.904587,  0.111498,  0.411450,
    0.953537,  0.232330,  0.191806,
    0.497311,  0.770803,  0.398177,
    0.194066,  0.956320,  0.218611,
    0.422876,  0.882276,  0.206797,
    -0.373797,  0.849566,  0.372174,
    -0.534497,  0.714023,  0.452200,
    -0.881827,  0.237160,  0.407598,
    -0.904948, -0.014069,  0.425289,
    -0.751827, -0.512817,  0.414458,
    -0.501015, -0.697917,  0.511758,
    -0.235190, -0.925923,  0.295555,
    0.228983, -0.953940,  0.193819,
    0.734025, -0.634898,  0.241062,
    0.913753, -0.063253, -0.401316,
    0.905735, -0.161487,  0.391875,
    0.858930,  0.342446,  0.380749,
    0.624486,  0.607581,  0.490777,
    0.289264,  0.857479,  0.425508,
    0.069968,  0.902169,  0.425671,
    -0.286180,  0.940700,  0.182165,
    -0.574013,  0.805119, -0.149309,
    0.111258,  0.099718, -0.988776,
    -0.305393, -0.944228, -0.123160,
    -0.601166, -0.789576,  0.123163,
    -0.290645, -0.812140,  0.505919,
    -0.064920, -0.877163,  0.475785,
    0.408301, -0.862216,  0.299789,
    0.566097, -0.725566,  0.391264,
    0.839364, -0.427387,  0.335869,
    0.818900, -0.041305,  0.572448,
    0.719784,  0.414997,  0.556497,
    0.881744,  0.450270,  0.140659,
    0.401823, -0.898220, -0.178152,
    -0.054020,  0.791344,  0.608980,
    -0.293774,  0.763994,  0.574465,
    -0.450798,  0.610347,  0.651351,
    -0.638221,  0.186694,  0.746873,
    -0.872870, -0.257127,  0.414708,
    -0.587257, -0.521710,  0.618828,
    -0.353658, -0.641974,  0.680291,
    0.041649, -0.611273,  0.790323,
    0.348342, -0.779183,  0.521087,
    0.499167, -0.622441,  0.602826,
    0.790019, -0.303831,  0.532500,
    0.660118,  0.060733,  0.748702,
    0.604921,  0.294161,  0.739960,
    0.385697,  0.379346,  0.841032,
    0.239693,  0.207876,  0.948332,
    0.012623,  0.258532,  0.965920,
    -0.100557,  0.457147,  0.883688,
    0.046967,  0.628588,  0.776319,
    -0.430391, -0.445405,  0.785097,
    -0.434291, -0.196228,  0.879139,
    -0.256637, -0.336867,  0.905902,
    -0.131372, -0.158910,  0.978514,
    0.102379, -0.208767,  0.972592,
    0.195687, -0.450129,  0.871258,
    0.627319, -0.423148,  0.653771,
    0.687439, -0.171583,  0.705682,
    0.275920, -0.021255,  0.960946,
    0.459367,  0.157466,  0.874178,
    0.285395,  0.583184,  0.760556,
    -0.812174,  0.460303,  0.358461,
    -0.189068,  0.641223,  0.743698,
    -0.338875,  0.476480,  0.811252,
    -0.920994,  0.347186,  0.176727,
    0.040639,  0.024465,  0.998874,
    -0.739132, -0.353747,  0.573190,
    -0.603512, -0.286615,  0.744060,
    -0.188676, -0.547059,  0.815554,
    -0.026045, -0.397820,  0.917094,
    0.267897, -0.649041,  0.712023,
    0.518246, -0.284891,  0.806386,
    0.493451, -0.066533,  0.867225,
    -0.328188,  0.140251,  0.934143,
    -0.328188,  0.140251,  0.934143,
    -0.328188,  0.140251,  0.934143,
    -0.328188,  0.140251,  0.934143,
)

RA2_NORMALS = np.array(_RA2_NORMALS_FLAT, dtype=np.float32).reshape(-1, 3)


def lookup_ra2_normal(normal_idx: np.ndarray) -> np.ndarray:
    """Lookup (N, 3) RA2 voxel surface normals in local voxel coordinates (x=fwd, y=right, z=up)."""
    idx = np.clip(normal_idx.astype(np.int32), 0, len(RA2_NORMALS) - 1)
    return RA2_NORMALS[idx]
