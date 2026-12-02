#!/usr/bin/env python3
"""
nuRA2 2D-to-3D Pipeline — Stage 0: Retail Ground-Truth Reference Extractor.

Reads locally extracted Westwood Red Alert 2 / Yuri's Revenge retail assets
(.pal, .shp, .vxl, .hva) from a gitignored scratch directory (default:
.tmp/asset3d_ref/) and emits clean visual references, alpha/team-color remap
masks, exact 3D voxel reference meshes (.obj), and dimensional metadata JSON
for Blender 3D reconstruction and isometric visual-diff verification.

NEVER commit outputs generated from retail archives; keep all extracted files
and reference renders strictly under .tmp/.
"""

from __future__ import annotations

import argparse
import colorsys
import json
import math
import struct
import subprocess
import sys
from dataclasses import dataclass
from pathlib import Path
from typing import Dict, List, Optional, Sequence, Tuple

import numpy as np
from PIL import Image, ImageDraw

from projection import (
    CELL_SIDE_PX,
    DIMETRIC_PITCH_DEG,
    RA2_LIGHT_AMBIENT,
    RA2_LIGHT_DIFFUSE,
    RA2_VOXEL_PITCH_DEG,
    RA2_VOXEL_SCALE,
    TILE_HEIGHT_PX,
    TILE_WIDTH_PX,
    UNIT_8_LABELS,
    UNIT_8_YAWS_DEG,
    VERT_PX_PER_CELL,
    lookup_ra2_normal,
    ra2_sun_direction_world,
    shp_world_origin_px,
)

# ---------------------------------------------------------------------------
# Constants matching mods/ra2/mod.yaml and mods/ra2/rules/defaults.yaml
# ---------------------------------------------------------------------------
DEFAULT_VOXEL_SCALE = RA2_VOXEL_SCALE
DEFAULT_CAMERA_PITCH_DEG = RA2_VOXEL_PITCH_DEG
REMAP_INDEX_START = 16
REMAP_INDEX_END = 31  # inclusive (16 indices)

FACTION_SWATCHES: Dict[str, Tuple[int, int, int]] = {
    "allied_blue": (46, 114, 240),
    "soviet_red": (224, 38, 38),
    "gold": (240, 198, 42),
    "yuri_purple": (162, 54, 224),
    "neutral": (180, 180, 180),
}


# ---------------------------------------------------------------------------
# Palette (.pal) loader with OpenRA-compatible PlayerColorPalette remapping
# ---------------------------------------------------------------------------

def load_palette(pal_path: Path, team_rgb: Optional[Tuple[int, int, int]] = None) -> np.ndarray:
    """Load a 256-entry 6-bit Westwood .pal file as (256, 3) uint8 RGB."""
    raw = pal_path.read_bytes()
    if len(raw) < 768:
        raise ValueError(f"Palette {pal_path} too short ({len(raw)} bytes)")
    pal = np.frombuffer(raw[:768], dtype=np.uint8).reshape(256, 3).astype(np.uint16)
    # 6-bit VGA (0..63) -> 8-bit (0..255)
    pal = ((pal << 2) | (pal >> 4)).astype(np.uint8)

    if team_rgb is not None:
        r, g, b = [c / 255.0 for c in team_rgb]
        base_h, base_s, base_v = colorsys.rgb_to_hsv(r, g, b)
        # Indices 16..31 form a bright-to-dark luminance ramp in RA2 palettes.
        for i, idx in enumerate(range(REMAP_INDEX_START, REMAP_INDEX_END + 1)):
            orig = pal[idx]
            orig_v = max(orig) / 255.0
            # Preserve Westwood's ramp luminance and subtle highlight desaturation
            ramp_t = 1.0 - (i / 15.0)
            v = min(1.0, max(0.08, (orig_v * 0.75 + ramp_t * 0.25) * max(0.65, base_v)))
            s = base_s * (0.68 + 0.32 * (1.0 - max(0.0, (ramp_t - 0.75) / 0.25)))
            rr, gg, bb = colorsys.hsv_to_rgb(base_h, s, v)
            pal[idx] = (int(round(rr * 255)), int(round(gg * 255)), int(round(bb * 255)))
    return pal


# ---------------------------------------------------------------------------
# ShpTS (.shp) decoder — exact port of OpenRA.Mods.Common ShpTSLoader.cs
# ---------------------------------------------------------------------------

@dataclass
class ShpFrame:
    x: int
    y: int
    width: int
    height: int
    canvas_w: int
    canvas_h: int
    fmt: int
    indices: np.ndarray  # (height, width) uint8


def decode_rle_zero(src: bytes, width: int) -> np.ndarray:
    out = np.zeros(width, dtype=np.uint8)
    i = 0
    pos = 0
    n = len(src)
    while i < n and pos < width:
        cmd = src[i]
        i += 1
        if cmd == 0:
            if i >= n:
                break
            count = src[i]
            i += 1
            pos += count
        else:
            out[pos] = cmd
            pos += 1
    return out


def load_shp_ts(shp_path: Path) -> Tuple[int, int, List[ShpFrame]]:
    """Decode a Tiberian Sun / Red Alert 2 .shp file into canvas-aligned frames."""
    data = shp_path.read_bytes()
    zero, canvas_w, canvas_h, frame_count = struct.unpack_from("<HHHH", data, 0)
    if zero != 0:
        raise ValueError(f"{shp_path} is not a valid ShpTS file (header word={zero})")

    frames: List[ShpFrame] = []
    header_pos = 8
    for _ in range(frame_count):
        x, y, w, h, fmt = struct.unpack_from("<HHHHB", data, header_pos)
        file_offset = struct.unpack_from("<I", data, header_pos + 20)[0]
        header_pos += 24

        if file_offset == 0 or w == 0 or h == 0:
            frames.append(ShpFrame(x, y, 0, 0, canvas_w, canvas_h, fmt, np.zeros((0, 0), dtype=np.uint8)))
            continue

        arr = np.zeros((h, w), dtype=np.uint8)
        cursor = file_offset
        if fmt == 3:
            for row in range(h):
                row_len = struct.unpack_from("<H", data, cursor)[0] - 2
                cursor += 2
                arr[row] = decode_rle_zero(data[cursor:cursor + row_len], w)
                cursor += row_len
        elif fmt == 2:
            row_len = struct.unpack_from("<H", data, cursor)[0] - 2
            cursor += 2
            for row in range(h):
                seg = data[cursor:cursor + min(row_len, w)]
                arr[row, :len(seg)] = np.frombuffer(seg, dtype=np.uint8)
                cursor += row_len
        else:
            for row in range(h):
                seg = data[cursor:cursor + w]
                arr[row, :len(seg)] = np.frombuffer(seg, dtype=np.uint8)
                cursor += w

        frames.append(ShpFrame(x, y, w, h, canvas_w, canvas_h, fmt, arr))

    return canvas_w, canvas_h, frames


def render_shp_canvas(
    frames: Sequence[ShpFrame],
    frame_indices: Sequence[int],
    palette: np.ndarray,
    shadow_frame_indices: Sequence[int] = (),
) -> Tuple[Image.Image, Image.Image, Image.Image, Dict[str, object]]:
    """
    Composite one or more ShpTS frames onto their full canvas.
    Returns (rgba_img, alpha_mask, remap_mask, metadata).
    """
    canvas_w = frames[0].canvas_w
    canvas_h = frames[0].canvas_h
    idx_canvas = np.zeros((canvas_h, canvas_w), dtype=np.uint8)
    shadow_canvas = np.zeros((canvas_h, canvas_w), dtype=np.uint8)

    for sidx in shadow_frame_indices:
        if 0 <= sidx < len(frames):
            f = frames[sidx]
            if f.width > 0 and f.height > 0:
                sub = shadow_canvas[f.y:f.y + f.height, f.x:f.x + f.width]
                sub[f.indices > 0] = 1

    for fidx in frame_indices:
        if 0 <= fidx < len(frames):
            f = frames[fidx]
            if f.width > 0 and f.height > 0:
                sub = idx_canvas[f.y:f.y + f.height, f.x:f.x + f.width]
                nz = f.indices > 0
                sub[nz] = f.indices[nz]

    rgba = np.zeros((canvas_h, canvas_w, 4), dtype=np.uint8)
    # Paint shadow first (dark semi-transparent)
    sh = (shadow_canvas > 0) & (idx_canvas == 0)
    rgba[sh] = (0, 0, 0, 128)

    # Paint foreground pixels (excluding palette index 0 transparent & index 1 shadow)
    fg = idx_canvas > 1
    rgba[fg, :3] = palette[idx_canvas[fg]]
    rgba[fg, 3] = 255
    # Index 1 inside foreground frame acts as shadow in unittem/isotem
    fg_sh = idx_canvas == 1
    rgba[fg_sh] = (0, 0, 0, 128)

    alpha_mask = np.where(fg, 255, 0).astype(np.uint8)
    remap_bool = (idx_canvas >= REMAP_INDEX_START) & (idx_canvas <= REMAP_INDEX_END)
    remap_mask = np.where(remap_bool, 255, 0).astype(np.uint8)

    ys, xs = np.nonzero(fg)
    if len(xs) > 0:
        bbox = [int(xs.min()), int(ys.min()), int(xs.max()) + 1, int(ys.max()) + 1]
    else:
        bbox = [0, 0, canvas_w, canvas_h]

    meta = {
        "canvas_size": [canvas_w, canvas_h],
        "fg_bbox": bbox,
        "fg_size_px": [bbox[2] - bbox[0], bbox[3] - bbox[1]],
        "fg_pixels": int(fg.sum()),
        "remap_pixels": int(remap_bool.sum()),
        "remap_ratio": round(float(remap_bool.sum()) / max(1, int(fg.sum())), 4),
    }
    return (
        Image.fromarray(rgba, "RGBA"),
        Image.fromarray(alpha_mask, "L"),
        Image.fromarray(remap_mask, "L"),
        meta,
    )


def composite_building_reference(
    base_shp: Path,
    overlay_shps: Sequence[Tuple[Path, int]],
    pal_path: Path,
    team_name: Optional[str],
    footprint_cells: Tuple[int, int],
    seq_offset: Tuple[int, int],
    out_dir: Path,
    asset_id: str,
    shadow_frame: Optional[int] = None,
    overlay_shadow_shps: Sequence[Tuple[Path, int]] = (),
) -> Dict[str, object]:
    """Composite a building's base SHP + active overlay SHP(s) + cast shadow onto an exact aligned canvas."""
    palette = load_palette(pal_path, FACTION_SWATCHES[team_name] if team_name else None)
    cw, ch, base_frames = load_shp_ts(base_shp)

    idx_canvas = np.zeros((ch, cw), dtype=np.uint8)
    shadow_canvas = np.zeros((ch, cw), dtype=np.uint8)

    # Base frame 0
    bf = base_frames[0]
    if bf.width > 0 and bf.height > 0:
        sub = idx_canvas[bf.y:bf.y + bf.height, bf.x:bf.x + bf.width]
        nz = bf.indices > 0
        sub[nz] = bf.indices[nz]

    # Auto-detect Westwood ShadowStart (standard structures have N normal frames + N shadow frames)
    if shadow_frame is None and len(base_frames) >= 2 and len(base_frames) % 2 == 0:
        shadow_frame = len(base_frames) // 2
    if shadow_frame is not None and 0 <= shadow_frame < len(base_frames):
        sf = base_frames[shadow_frame]
        if sf.width > 0 and sf.height > 0:
            sub_s = shadow_canvas[sf.y:sf.y + sf.height, sf.x:sf.x + sf.width]
            sub_s[sf.indices > 0] = 1

    # Composite active overlays (same canvas alignment in RA2 structures)
    for ov_path, ov_frame in overlay_shps:
        ocw, och, ov_frames = load_shp_ts(ov_path)
        if 0 <= ov_frame < len(ov_frames):
            of = ov_frames[ov_frame]
            if of.width > 0 and of.height > 0:
                ox = of.x + (cw - ocw) // 2
                oy = of.y + (ch - och) // 2
                x0 = max(0, ox)
                y0 = max(0, oy)
                x1 = min(cw, ox + of.width)
                y1 = min(ch, oy + of.height)
                if x1 > x0 and y1 > y0:
                    src = of.indices[y0 - oy:y1 - oy, x0 - ox:x1 - ox]
                    dst = idx_canvas[y0:y1, x0:x1]
                    nz = src > 1
                    dst[nz] = src[nz]

    for ov_path, ov_sframe in overlay_shadow_shps:
        ocw, och, ov_frames = load_shp_ts(ov_path)
        if 0 <= ov_sframe < len(ov_frames):
            sf = ov_frames[ov_sframe]
            if sf.width > 0 and sf.height > 0:
                ox = sf.x + (cw - ocw) // 2
                oy = sf.y + (ch - och) // 2
                x0 = max(0, ox)
                y0 = max(0, oy)
                x1 = min(cw, ox + sf.width)
                y1 = min(ch, oy + sf.height)
                if x1 > x0 and y1 > y0:
                    src = sf.indices[y0 - oy:y1 - oy, x0 - ox:x1 - ox]
                    dst = shadow_canvas[y0:y1, x0:x1]
                    dst[src > 0] = 1

    fg = idx_canvas > 1
    # Visible cast shadow (external to building silhouette, matching OpenRA draw order)
    vis_shadow = ((shadow_canvas > 0) | (idx_canvas == 1)) & (~fg)
    rgba = np.zeros((ch, cw, 4), dtype=np.uint8)
    rgba[fg, :3] = palette[idx_canvas[fg]]
    rgba[fg, 3] = 255

    alpha_mask = np.where(fg, 255, 0).astype(np.uint8)
    remap_bool = (idx_canvas >= REMAP_INDEX_START) & (idx_canvas <= REMAP_INDEX_END)
    remap_mask = np.where(remap_bool, 255, 0).astype(np.uint8)
    shadow_mask = np.where(vis_shadow, 255, 0).astype(np.uint8)

    ys, xs = np.nonzero(fg)
    bbox = [int(xs.min()), int(ys.min()), int(xs.max()) + 1, int(ys.max()) + 1]
    fg_w = bbox[2] - bbox[0]
    fg_h = bbox[3] - bbox[1]
    anchor_u, anchor_v = shp_world_origin_px(cw, ch, seq_offset[0], seq_offset[1])

    out_dir.mkdir(parents=True, exist_ok=True)
    rgba_img = Image.fromarray(rgba)
    rgba_img.save(out_dir / f"{asset_id}_ref_rgba.png")
    Image.fromarray(alpha_mask).save(out_dir / f"{asset_id}_ref_alpha.png")
    Image.fromarray(remap_mask).save(out_dir / f"{asset_id}_ref_remap.png")
    Image.fromarray(shadow_mask).save(out_dir / f"{asset_id}_ref_shadow.png")

    # Also save a 4x zoomed inspection plate with footprint diamond overlay & remap preview
    scale = 4
    pad = 12
    crop = rgba_img.crop((max(0, bbox[0] - pad), max(0, bbox[1] - pad), min(cw, bbox[2] + pad), min(ch, bbox[3] + pad)))
    crop_remap = Image.fromarray(remap_mask).crop((max(0, bbox[0] - pad), max(0, bbox[1] - pad), min(cw, bbox[2] + pad), min(ch, bbox[3] + pad)))

    w_z, h_z = crop.width * scale, crop.height * scale
    sheet = Image.new("RGBA", (w_z * 2 + 24, h_z + 40), (26, 30, 38, 255))
    bg_left = Image.new("RGBA", (w_z, h_z), (38, 44, 54, 255))
    bg_left.alpha_composite(crop.resize((w_z, h_z), Image.Resampling.NEAREST))
    sheet.paste(bg_left, (8, 32))

    remap_vis = np.zeros((crop.height, crop.width, 4), dtype=np.uint8)
    crop_arr = np.array(crop)
    rm_arr = np.array(crop_remap) > 0
    gray = (crop_arr[:, :, :3].mean(axis=2)).astype(np.uint8)
    remap_vis[:, :, 0] = np.where(rm_arr, 255, gray // 2)
    remap_vis[:, :, 1] = np.where(rm_arr, 60, gray // 2)
    remap_vis[:, :, 2] = np.where(rm_arr, 220, gray // 2)
    remap_vis[:, :, 3] = crop_arr[:, :, 3]
    bg_right = Image.new("RGBA", (w_z, h_z), (38, 44, 54, 255))
    bg_right.alpha_composite(Image.fromarray(remap_vis).resize((w_z, h_z), Image.Resampling.NEAREST))
    sheet.paste(bg_right, (w_z + 16, 32))

    draw = ImageDraw.Draw(sheet)
    draw.text((10, 8), f"{asset_id.upper()} | Retail SHP ({fg_w}x{fg_h}px, {footprint_cells[0]}x{footprint_cells[1]} cells)", fill=(235, 240, 248))
    draw.text((w_z + 18, 8), f"Team-Color Remap Mask ({100.0 * remap_bool.sum() / max(1, fg.sum()):.1f}% pixels)", fill=(255, 130, 235))
    sheet.save(out_dir / f"{asset_id}_ref_inspect.png")

    fp_px_w = (footprint_cells[0] + footprint_cells[1]) * (TILE_WIDTH_PX / 2.0)
    fp_px_h = (footprint_cells[0] + footprint_cells[1]) * (TILE_HEIGHT_PX / 2.0)
    est_height_cells = max(0.5, (fg_h - fp_px_h * 0.5) / VERT_PX_PER_CELL)

    meta = {
        "asset_id": asset_id,
        "type": "building_shp",
        "base_shp": base_shp.name,
        "footprint_cells": list(footprint_cells),
        "sequence_offset": list(seq_offset),
        "world_origin_px": [round(anchor_u, 2), round(anchor_v, 2)],
        "canvas_size": [cw, ch],
        "fg_bbox": bbox,
        "fg_size_px": [fg_w, fg_h],
        "footprint_diamond_px": [fp_px_w, fp_px_h],
        "estimated_height_cells": round(est_height_cells, 3),
        "fg_pixels": int(fg.sum()),
        "remap_pixels": int(remap_bool.sum()),
        "remap_ratio": round(float(remap_bool.sum()) / max(1, int(fg.sum())), 4),
        "shadow_pixels": int(vis_shadow.sum()),
        "shadow_frame": shadow_frame,
    }
    (out_dir / f"{asset_id}_ref_meta.json").write_text(json.dumps(meta, indent=2), encoding="utf-8")
    return meta


# ---------------------------------------------------------------------------
# VXL + HVA decoder — exact port of VxlReader.cs, HvaReader.cs, Voxel.cs
# ---------------------------------------------------------------------------

@dataclass
class VxlLimb:
    name: str
    scale: float
    bounds: Tuple[float, float, float, float, float, float]  # minx, miny, minz, maxx, maxy, maxz
    size: Tuple[int, int, int]
    normal_type: int
    voxels: Dict[Tuple[int, int, int], Tuple[int, int]]  # (x,y,z) -> (color, normal)


def load_vxl(vxl_path: Path) -> List[VxlLimb]:
    data = vxl_path.read_bytes()
    if not data[:16].startswith(b"Voxel Animation"):
        raise ValueError(f"{vxl_path} is not a valid VXL file")
    _u1, limb_count, _u2, body_size = struct.unpack_from("<IIII", data, 16)
    pos = 16 + 16 + 770  # 802

    names: List[str] = []
    for _ in range(limb_count):
        raw_name = data[pos:pos + 16].split(b"\x00", 1)[0].decode("ascii", errors="replace")
        names.append(raw_name)
        pos += 28

    footer_pos = 802 + 28 * limb_count + body_size
    limbs: List[VxlLimb] = []
    offsets: List[int] = []
    for i in range(limb_count):
        fp = footer_pos + i * 92
        data_offset = struct.unpack_from("<I", data, fp)[0]
        scale = struct.unpack_from("<f", data, fp + 12)[0]
        # Skip 48 bytes (3x4 transform matrix in VXL footer)
        bounds = struct.unpack_from("<6f", data, fp + 12 + 4 + 48)
        sx, sy, sz, ntype = struct.unpack_from("<BBBB", data, fp + 12 + 4 + 48 + 24)
        offsets.append(data_offset)
        limbs.append(VxlLimb(names[i], scale, bounds, (sx, sy, sz), ntype, {}))

    body_base = 802 + 28 * limb_count
    for limb, off in zip(limbs, offsets):
        sx, sy, sz = limb.size
        base_size = sx * sy
        col_starts = struct.unpack_from(f"<{base_size}i", data, body_base + off)
        data_start = body_base + off + 8 * base_size
        for idx, cs in enumerate(col_starts):
            if cs == -1:
                continue
            x = idx % sx
            y = idx // sx
            cur = data_start + cs
            z = 0
            while z < sz:
                skip = data[cur]
                count = data[cur + 1]
                cur += 2
                z += skip
                for _ in range(count):
                    col = data[cur]
                    norm = data[cur + 1]
                    cur += 2
                    limb.voxels[(x, y, z)] = (col, norm)
                    z += 1
                cur += 1  # duplicate count
    return limbs


def load_hva(hva_path: Path) -> Tuple[int, int, List[np.ndarray]]:
    """Return (frame_count, limb_count, list_of_4x4_matrices_row_major_frame0)."""
    data = hva_path.read_bytes()
    frame_count, limb_count = struct.unpack_from("<II", data, 16)
    pos = 24 + 16 * limb_count
    mats: List[np.ndarray] = []
    # Read frame 0 transforms for each limb
    for _ in range(limb_count):
        vals = struct.unpack_from("<12f", data, pos)
        pos += 48
        # HVA stores 3 rows of 4 floats (3x4 affine matrix)
        m = np.eye(4, dtype=np.float64)
        m[0, :] = vals[0:4]
        m[1, :] = vals[4:8]
        m[2, :] = vals[8:12]
        mats.append(m)
    return frame_count, limb_count, mats


def limb_world_points_meters(
    limb: VxlLimb,
    hva_mat: np.ndarray,
    voxel_scale: float = DEFAULT_VOXEL_SCALE,
) -> Tuple[np.ndarray, np.ndarray, np.ndarray]:
    """
    Transform all voxel centers of a VXL limb into nuRA2 world meters (1 cell = 1.0m).
    Coordinate system: X = forward, Y = left, Z = up (standard Blender right-handed Z-up).
    Returns (pts_xyz [N,3], color_indices [N], normal_indices [N]).
    """
    sx, sy, sz = limb.size
    bx0, by0, bz0, bx1, by1, bz1 = limb.bounds
    m = hva_mat.copy()
    # Exact match to OpenRA Voxel.cs lines 72-78
    m[0, 3] *= limb.scale * (bx1 - bx0) / max(1, sx)
    m[1, 3] *= limb.scale * (by1 - by0) / max(1, sy)
    m[2, 3] *= limb.scale * (bz1 - bz0) / max(1, sz)

    # Voxel grid (ix, iy, iz) -> local coords shifted by bounds min, scaled by HVA + limb.scale
    n = len(limb.voxels)
    if n == 0:
        return np.zeros((0, 3)), np.zeros(0, dtype=np.uint8), np.zeros(0, dtype=np.uint8)

    coords = np.empty((n, 4), dtype=np.float64)
    cols = np.empty(n, dtype=np.uint8)
    norms = np.empty(n, dtype=np.uint8)
    for i, ((vx, vy, vz), (c, nm)) in enumerate(limb.voxels.items()):
        coords[i, 0] = (vx + 0.5) * (bx1 - bx0) / max(1, sx) + bx0
        coords[i, 1] = (vy + 0.5) * (by1 - by0) / max(1, sy) + by0
        coords[i, 2] = (vz + 0.5) * (bz1 - bz0) / max(1, sz) + bz0
        coords[i, 3] = 1.0
        cols[i] = c
        norms[i] = nm

    # Apply HVA transform then scale (l.Scale, -l.Scale, l.Scale) * voxel_scale -> pixels
    # Then divide by CELL_SIDE_PX to get nuRA2 world cells (meters).
    px_per_m = CELL_SIDE_PX
    s_fac = limb.scale * voxel_scale / px_per_m
    transformed = (coords @ m.T)[:, :3]
    transformed[:, 0] *= s_fac
    transformed[:, 1] *= -s_fac
    transformed[:, 2] *= s_fac
    return transformed, cols, norms


def export_voxel_section_obj(
    limb: VxlLimb,
    hva_mat: np.ndarray,
    obj_path: Path,
    voxel_scale: float = DEFAULT_VOXEL_SCALE,
) -> Dict[str, object]:
    """Export exposed faces of a VXL section as a clean 3D OBJ reference mesh in meters."""
    sx, sy, sz = limb.size
    bx0, by0, bz0, bx1, by1, bz1 = limb.bounds
    dx = (bx1 - bx0) / max(1, sx)
    dy = (by1 - by0) / max(1, sy)
    dz = (bz1 - bz0) / max(1, sz)

    m = hva_mat.copy()
    m[0, 3] *= limb.scale * (bx1 - bx0) / max(1, sx)
    m[1, 3] *= limb.scale * (by1 - by0) / max(1, sy)
    m[2, 3] *= limb.scale * (bz1 - bz0) / max(1, sz)
    s_fac = limb.scale * voxel_scale / CELL_SIDE_PX

    def to_world(vx: float, vy: float, vz: float) -> Tuple[float, float, float]:
        lx = vx * dx + bx0
        ly = vy * dy + by0
        lz = vz * dz + bz0
        wx = (m[0, 0] * lx + m[0, 1] * ly + m[0, 2] * lz + m[0, 3]) * s_fac
        wy = -(m[1, 0] * lx + m[1, 1] * ly + m[1, 2] * lz + m[1, 3]) * s_fac
        wz = (m[2, 0] * lx + m[2, 1] * ly + m[2, 2] * lz + m[2, 3]) * s_fac
        return wx, wy, wz

    # 6 neighbor offsets and quad corners in local voxel grid space
    face_defs = [
        ((1, 0, 0), [(1, 0, 0), (1, 1, 0), (1, 1, 1), (1, 0, 1)]),
        ((-1, 0, 0), [(0, 1, 0), (0, 0, 0), (0, 0, 1), (0, 1, 1)]),
        ((0, 1, 0), [(1, 1, 0), (0, 1, 0), (0, 1, 1), (1, 1, 1)]),
        ((0, -1, 0), [(0, 0, 0), (1, 0, 0), (1, 0, 1), (0, 0, 1)]),
        ((0, 0, 1), [(0, 0, 1), (1, 0, 1), (1, 1, 1), (0, 1, 1)]),
        ((0, 0, -1), [(0, 1, 0), (1, 1, 0), (1, 0, 0), (0, 0, 0)]),
    ]

    voxels = limb.voxels
    verts: List[Tuple[float, float, float]] = []
    faces: List[Tuple[int, int, int, int]] = []
    remap_count = 0

    for (vx, vy, vz), (col, _nm) in voxels.items():
        if REMAP_INDEX_START <= col <= REMAP_INDEX_END:
            remap_count += 1
        for (nx, ny, nz), corners in face_defs:
            if (vx + nx, vy + ny, vz + nz) not in voxels:
                base_idx = len(verts) + 1
                for cx, cy, cz in corners:
                    verts.append(to_world(vx + cx, vy + cy, vz + cz))
                faces.append((base_idx, base_idx + 1, base_idx + 2, base_idx + 3))

    lines = [f"# nuRA2 VXL reference mesh: {limb.name}\n", f"o {limb.name or 'section'}\n"]
    for x, y, z in verts:
        lines.append(f"v {x:.5f} {y:.5f} {z:.5f}\n")
    for a, b, c, d in faces:
        lines.append(f"f {a} {b} {c} {d}\n")
    obj_path.write_text("".join(lines), encoding="utf-8")

    arr = np.array(verts) if verts else np.zeros((1, 3))
    vmin = arr.min(axis=0)
    vmax = arr.max(axis=0)
    return {
        "limb_name": limb.name,
        "voxel_count": len(voxels),
        "remap_voxels": remap_count,
        "grid_size": list(limb.size),
        "bounds_m_min": [round(float(v), 4) for v in vmin],
        "bounds_m_max": [round(float(v), 4) for v in vmax],
        "dimensions_m": [round(float(v), 4) for v in (vmax - vmin)],
        "center_m": [round(float(v), 4) for v in ((vmin + vmax) * 0.5)],
    }


def render_voxel_iso_views(
    sections: List[Tuple[np.ndarray, np.ndarray, np.ndarray]],  # list of (pts_xyz, color_idx, world_normals)
    palette: np.ndarray,
    out_dir: Path,
    asset_id: str,
    res_px: int = 256,
    locked_ortho_scale_cells: Optional[float] = None,
) -> Dict[str, object]:
    """
    Software-rasterize exact-projection, RA2Normals-lit orthographic views of assembled VXL sections:
      - All 8 RA2 compass facings (0..315 deg CCW around +Z) at a LOCKED orthographic scale
        matching Blender's render_unit_8angles_locked (zero cropping / zero rescaling!)
      - Classic RA2 SE Isometric (yaw=0), Top, Side, Front blueprints
      - Team-color remap masks for EVERY compass angle
    """
    all_pts = np.concatenate([s[0] for s in sections if len(s[0]) > 0], axis=0)
    all_cols = np.concatenate([s[1] for s in sections if len(s[1]) > 0], axis=0)
    all_norms = np.concatenate([s[2] for s in sections if len(s[2]) > 0], axis=0)

    vmin = all_pts.min(axis=0)
    vmax = all_pts.max(axis=0)
    z_floor = float(vmin[2])
    pts_base = all_pts.copy()
    pts_base[:, 2] -= z_floor

    # Anchor unit horizontally at (0, 0) in X/Y? Check voxel centroid vs origin!
    # VXL models in OpenRA rotate around world (0, 0, z); center camera target at (0, 0, z_mid)
    # so both VXL reference and Blender 3D model share the exact same world pivot (0, 0, 0)!
    dims = vmax - vmin
    max_span = float(max(dims[0], dims[1], dims[2]))
    if locked_ortho_scale_cells is None:
        # Round cleanly up so every 8-angle rotation fits comfortably inside res_px x res_px
        locked_ortho_scale_cells = round(max(1.2, max_span * 1.65), 2)
    z_target = round(float(dims[2]) * 0.45, 4)
    cam_target = np.array([0.0, 0.0, z_target], dtype=np.float64)
    px_per_cell = float(res_px) / locked_ortho_scale_cells

    # Calibrated RA2 sun direction (fixed in world space while unit rotates!)
    sun_world = np.array(ra2_sun_direction_world(), dtype=np.float64)
    sun_world /= max(1e-6, np.linalg.norm(sun_world))
    amb = float(RA2_LIGHT_AMBIENT[0])
    diff = float(RA2_LIGHT_DIFFUSE[0])

    # Fixed RA2 30-degree orthographic camera basis (looking from (+1, -1, sqrt(2)*tan(30)) toward target)
    def make_cam_basis(cam_yaw_deg: float, elev_deg: float):
        yr = math.radians(cam_yaw_deg)
        er = math.radians(elev_deg)
        cam_dir = np.array([
            math.cos(er) * math.cos(yr),
            math.cos(er) * math.sin(yr),
            math.sin(er),
        ], dtype=np.float64)
        up_world = np.array([0.0, 0.0, 1.0]) if abs(elev_deg) < 89.0 else np.array([0.0, 1.0, 0.0])
        right = np.cross(up_world, cam_dir)
        right /= np.linalg.norm(right)
        up = np.cross(cam_dir, right)
        return cam_dir, right, up

    def rasterize_rotated(
        unit_yaw_deg: float,
        cam_yaw_deg: float = -45.0,
        elev_deg: float = DIMETRIC_PITCH_DEG,
        splat_r: int = 2,
    ) -> Tuple[Image.Image, Image.Image]:
        cy = math.cos(math.radians(unit_yaw_deg))
        sy = math.sin(math.radians(unit_yaw_deg))
        rot_z = np.array([[cy, -sy, 0.0], [sy, cy, 0.0], [0.0, 0.0, 1.0]], dtype=np.float64)

        pts_r = pts_base @ rot_z.T
        norms_r = all_norms @ rot_z.T
        n_len = np.linalg.norm(norms_r, axis=1, keepdims=True)
        norms_r = norms_r / np.maximum(n_len, 1e-6)

        cam_dir, right, up = make_cam_basis(cam_yaw_deg, elev_deg)
        rel = pts_r - cam_target
        u = rel @ right
        v = rel @ up
        depth = rel @ cam_dir  # larger = closer to camera

        # Exact RA2 voxel directional lighting (Ambient + Diffuse * max(0, dot(N, L)))
        ndotl = np.clip(norms_r @ sun_world, 0.0, 1.0)
        shade = np.clip(amb + diff * ndotl, 0.25, 1.18)

        order = np.argsort(depth)
        img = np.zeros((res_px, res_px, 4), dtype=np.uint8)
        rm = np.zeros((res_px, res_px), dtype=np.uint8)

        cx = res_px * 0.5
        cy_px = res_px * 0.5
        us = np.round(cx + u * px_per_cell).astype(np.int32)
        vs = np.round(cy_px - v * px_per_cell).astype(np.int32)

        for i in order:
            px, py = us[i], vs[i]
            if px < splat_r or px >= res_px - splat_r or py < splat_r or py >= res_px - splat_r:
                continue
            cidx = all_cols[i]
            rgb = np.clip(palette[cidx].astype(np.float32) * shade[i], 0, 255).astype(np.uint8)
            img[py - splat_r:py + splat_r + 1, px - splat_r:px + splat_r + 1, :3] = rgb
            img[py - splat_r:py + splat_r + 1, px - splat_r:px + splat_r + 1, 3] = 255
            if REMAP_INDEX_START <= cidx <= REMAP_INDEX_END:
                rm[py - splat_r:py + splat_r + 1, px - splat_r:px + splat_r + 1] = 255
            else:
                rm[py - splat_r:py + splat_r + 1, px - splat_r:px + splat_r + 1] = 0
        return Image.fromarray(img), Image.fromarray(rm)

    out_dir.mkdir(parents=True, exist_ok=True)
    angles_dir = out_dir / "angles_8"
    angles_dir.mkdir(parents=True, exist_ok=True)

    # Render ALL 8 compass headings with locked scale & fixed RA2 iso camera/sun
    angle_imgs: Dict[int, Image.Image] = {}
    splat = max(1, int(round(px_per_cell / 95.0)))
    for yaw_deg in UNIT_8_YAWS_DEG:
        a_rgba, a_rm = rasterize_rotated(yaw_deg, cam_yaw_deg=-45.0, elev_deg=DIMETRIC_PITCH_DEG, splat_r=splat)
        a_rgba.save(angles_dir / f"{asset_id}_ref_yaw_{yaw_deg:03d}.png")
        a_rm.save(angles_dir / f"{asset_id}_remap_yaw_{yaw_deg:03d}.png")
        angle_imgs[yaw_deg] = a_rgba

    # Save canonical SE facing (yaw=0) as primary ref_rgba / ref_alpha / ref_remap
    iso_se = angle_imgs[0]
    iso_se.save(out_dir / f"{asset_id}_ref_rgba.png")
    iso_se.getchannel("A").save(out_dir / f"{asset_id}_ref_alpha.png")
    Image.open(angles_dir / f"{asset_id}_remap_yaw_000.png").save(out_dir / f"{asset_id}_ref_remap.png")

    # Also compose an 8-angle reference contact sheet (4x2)
    sheet8 = Image.new("RGBA", (res_px * 4 + 40, res_px * 2 + 76), (20, 24, 30, 255))
    d8 = ImageDraw.Draw(sheet8)
    for k, yaw_deg in enumerate(UNIT_8_YAWS_DEG):
        col_i = k % 4
        row_i = k // 4
        x0 = 8 + col_i * (res_px + 8)
        y0 = 32 + row_i * (res_px + 36)
        bg = Image.new("RGBA", (res_px, res_px), (36, 42, 52, 255))
        bg.alpha_composite(angle_imgs[yaw_deg])
        sheet8.paste(bg, (x0, y0))
        d8.text((x0 + 4, y0 - 20), f"{asset_id.upper()} | {UNIT_8_LABELS[yaw_deg]}", fill=(235, 240, 248))
    sheet8.save(out_dir / f"{asset_id}_ref_8angles.png")

    # Classic 4-panel blueprint (SE, SW, Side, Top)
    iso_sw = angle_imgs[270]
    top_v, _ = rasterize_rotated(0.0, cam_yaw_deg=-90.0, elev_deg=89.9, splat_r=splat)
    side_v, _ = rasterize_rotated(0.0, cam_yaw_deg=-90.0, elev_deg=0.0, splat_r=splat)

    sheet = Image.new("RGBA", (res_px * 4 + 40, res_px + 40), (26, 30, 38, 255))
    panels = [
        ("RA2 Iso SE (0 deg)", iso_se),
        ("RA2 Iso SW (270 deg)", iso_sw),
        ("Side Profile (X=Fwd)", side_v),
        ("Top Plan", top_v),
    ]
    draw = ImageDraw.Draw(sheet)
    for idx, (label, pim) in enumerate(panels):
        x0 = 8 + idx * (res_px + 8)
        bg = Image.new("RGBA", (res_px, res_px), (38, 44, 54, 255))
        bg.alpha_composite(pim)
        sheet.paste(bg, (x0, 32))
        draw.text((x0 + 4, 8), label, fill=(235, 240, 248))
    sheet.save(out_dir / f"{asset_id}_ref_inspect.png")

    return {
        "total_bounds_m_min": [round(float(v), 4) for v in (vmin - np.array([0, 0, z_floor]))],
        "total_bounds_m_max": [round(float(v), 4) for v in (vmax - np.array([0, 0, z_floor]))],
        "total_dimensions_m": [round(float(v), 4) for v in dims],
        "z_floor_shift_m": round(z_floor, 4),
        "locked_8angle_res_px": res_px,
        "locked_8angle_ortho_scale_cells": locked_ortho_scale_cells,
        "locked_8angle_target": [0.0, 0.0, z_target],
        "angles_8_yaws_deg": list(UNIT_8_YAWS_DEG),
    }


def extract_unit_reference(
    ref_dir: Path,
    parts: List[Tuple[str, str]],  # [(part_role, base_name), ...]
    pal_path: Path,
    team_name: Optional[str],
    out_dir: Path,
    asset_id: str,
) -> Dict[str, object]:
    """Decode multi-section VXL/HVA vehicle and export reference OBJ meshes + 8-angle blueprint renders."""
    palette = load_palette(pal_path, FACTION_SWATCHES[team_name] if team_name else None)
    out_dir.mkdir(parents=True, exist_ok=True)
    sections_pts: List[Tuple[np.ndarray, np.ndarray, np.ndarray]] = []
    parts_meta: Dict[str, object] = {}

    for role, stem in parts:
        vxl_path = ref_dir / f"{stem}.vxl"
        hva_path = ref_dir / f"{stem}.hva"
        limbs = load_vxl(vxl_path)
        _fc, _lc, mats = load_hva(hva_path)
        role_pts = []
        role_cols = []
        role_norms = []
        limb_metas = []
        for li, (limb, mat) in enumerate(zip(limbs, mats)):
            pts, cols, norms_idx = limb_world_points_meters(limb, mat)
            # Lookup exact RA2 normals and transform by HVA rotation + Y-flip to Blender world space
            local_n = lookup_ra2_normal(norms_idx).astype(np.float64)
            rot3 = mat[:3, :3]
            world_n = local_n @ rot3.T
            world_n[:, 1] *= -1.0
            role_pts.append(pts)
            role_cols.append(cols)
            role_norms.append(world_n)
            obj_name = f"{asset_id}_ref_{role}_{li}.obj"
            lm = export_voxel_section_obj(limb, mat, out_dir / obj_name)
            lm["obj_file"] = obj_name
            limb_metas.append(lm)
        if role_pts:
            sections_pts.append((
                np.concatenate(role_pts, axis=0),
                np.concatenate(role_cols, axis=0),
                np.concatenate(role_norms, axis=0),
            ))
        parts_meta[role] = {"vxl": vxl_path.name, "limbs": limb_metas}

    view_meta = render_voxel_iso_views(sections_pts, palette, out_dir, asset_id)
    meta = {
        "asset_id": asset_id,
        "type": "unit_vxl",
        "team_preview": team_name,
        "parts": parts_meta,
        **view_meta,
    }
    (out_dir / f"{asset_id}_ref_meta.json").write_text(json.dumps(meta, indent=2), encoding="utf-8")
    return meta


# ---------------------------------------------------------------------------
# Default showcase extraction driver
# ---------------------------------------------------------------------------

def main() -> int:
    parser = argparse.ArgumentParser(description="Extract nuRA2 retail 2D/VXL references into .tmp/")
    parser.add_argument("--ref-dir", type=Path, default=Path(".tmp/asset3d_ref"))
    parser.add_argument("--out-dir", type=Path, default=Path(".tmp/asset3d_ref/decoded"))
    args = parser.parse_args()

    ref_dir: Path = args.ref_dir
    out_dir: Path = args.out_dir
    pal = ref_dir / "unittem.pal"
    if not pal.exists():
        print(f"ERROR: {pal} not found. Run OpenRA.Utility --extract first.", file=sys.stderr)
        return 1

    results = {}

    # Building 1: Allied Power Plant (gapowr, 2x2)
    results["gapowr"] = composite_building_reference(
        base_shp=ref_dir / "ggpowr.shp",
        overlay_shps=[(ref_dir / "ggpowr_a.shp", 3)],
        pal_path=pal,
        team_name="allied_blue",
        footprint_cells=(2, 2),
        seq_offset=(0, -31),
        out_dir=out_dir / "gapowr",
        asset_id="gapowr",
        shadow_frame=3,
        overlay_shadow_shps=[(ref_dir / "ggpowr_a.shp", 19)],
    )

    # Building 2: Soviet Tesla Coil (tesla, 1x1)
    results["tesla"] = composite_building_reference(
        base_shp=ref_dir / "ngtsla.shp",
        overlay_shps=[(ref_dir / "ngtsla_a.shp", 4)],
        pal_path=pal,
        team_name="soviet_red",
        footprint_cells=(1, 1),
        seq_offset=(0, -15),
        out_dir=out_dir / "tesla",
        asset_id="tesla",
    )

    # Building 3 (bonus ref check): Allied Prism Tower (atesla, 1x1)
    if (ref_dir / "ggpris.shp").exists():
        results["atesla"] = composite_building_reference(
            base_shp=ref_dir / "ggpris.shp",
            overlay_shps=[(ref_dir / "ggpris_b.shp", 4)],
            pal_path=pal,
            team_name="allied_blue",
            footprint_cells=(1, 1),
            seq_offset=(1, -15),
            out_dir=out_dir / "atesla",
            asset_id="atesla",
        )

    # Unit 1: Allied Grizzly Battle Tank (mtnk -> gtnk/gtnktur/gtnkbarl)
    results["mtnk"] = extract_unit_reference(
        ref_dir=ref_dir,
        parts=[("body", "gtnk"), ("turret", "gtnktur"), ("barrel", "gtnkbarl")],
        pal_path=pal,
        team_name="allied_blue",
        out_dir=out_dir / "mtnk",
        asset_id="mtnk",
    )

    # Unit 2: Soviet Apocalypse Tank (apoc -> mtnk/mtnktur/mtnkbarl)
    results["apoc"] = extract_unit_reference(
        ref_dir=ref_dir,
        parts=[("body", "mtnk"), ("turret", "mtnktur"), ("barrel", "mtnkbarl")],
        pal_path=pal,
        team_name="soviet_red",
        out_dir=out_dir / "apoc",
        asset_id="apoc",
    )

    # Unit 3: Soviet Rhino Heavy Tank (htnk -> htnk/htnktur/htnkbarl)
    if (ref_dir / "htnk.vxl").exists():
        results["htnk"] = extract_unit_reference(
            ref_dir=ref_dir,
            parts=[("body", "htnk"), ("turret", "htnktur"), ("barrel", "htnkbarl")],
            pal_path=pal,
            team_name="soviet_red",
            out_dir=out_dir / "htnk",
            asset_id="htnk",
        )

    # Unit 4: Allied Prism Tank (sref -> sref/sreftur)
    if (ref_dir / "sref.vxl").exists():
        results["sref"] = extract_unit_reference(
            ref_dir=ref_dir,
            parts=[("body", "sref"), ("turret", "sreftur")],
            pal_path=pal,
            team_name="allied_blue",
            out_dir=out_dir / "sref",
            asset_id="sref",
        )

    # Unit 5: Allied Infantry Fighting Vehicle (fv -> fv/fvtur)
    if (ref_dir / "fv.vxl").exists():
        results["fv"] = extract_unit_reference(
            ref_dir=ref_dir,
            parts=[("body", "fv"), ("turret", "fvtur")],
            pal_path=pal,
            team_name="allied_blue",
            out_dir=out_dir / "fv",
            asset_id="fv",
        )

    # Unit 6: Soviet V3 Rocket Launcher (v3 -> v3)
    if (ref_dir / "v3.vxl").exists():
        results["v3"] = extract_unit_reference(
            ref_dir=ref_dir,
            parts=[("body", "v3")],
            pal_path=pal,
            team_name="soviet_red",
            out_dir=out_dir / "v3",
            asset_id="v3",
        )

    # Unit 7: Soviet Kirov Airship (zep -> zep)
    if (ref_dir / "zep.vxl").exists():
        results["zep"] = extract_unit_reference(
            ref_dir=ref_dir,
            parts=[("body", "zep")],
            pal_path=pal,
            team_name="soviet_red",
            out_dir=out_dir / "zep",
            asset_id="zep",
        )

    # Civilian Building 1: Barn (cabarn02, 2x2 — uses unittem.pal neutral)
    if (ref_dir / "ctbarn02.shp").exists():
        results["cabarn02"] = composite_building_reference(
            base_shp=ref_dir / "ctbarn02.shp",
            overlay_shps=[],
            pal_path=pal,
            team_name=None,
            footprint_cells=(2, 2),
            seq_offset=(0, -30),
            out_dir=out_dir / "cabarn02",
            asset_id="cabarn02",
        )

    # Civilian Building 2: Suburban House (cahse01, 3x2 — uses unittem.pal neutral)
    if (ref_dir / "cthse01.shp").exists():
        results["cahse01"] = composite_building_reference(
            base_shp=ref_dir / "cthse01.shp",
            overlay_shps=[],
            pal_path=pal,
            team_name=None,
            footprint_cells=(3, 2),
            seq_offset=(-15, -37),
            out_dir=out_dir / "cahse01",
            asset_id="cahse01",
        )

    # Civilian Building 3 (check): Water Tower (cawt01, 1x1)
    if (ref_dir / "cgwt01.shp").exists():
        results["cawt01"] = composite_building_reference(
            base_shp=ref_dir / "cgwt01.shp",
            overlay_shps=[],
            pal_path=pal,
            team_name=None,
            footprint_cells=(1, 1),
            seq_offset=(0, -15),
            out_dir=out_dir / "cawt01",
            asset_id="cawt01",
        )

    # Civilian Vehicle 1: School Bus (bus.vxl)
    if (ref_dir / "bus.vxl").exists():
        results["bus"] = extract_unit_reference(
            ref_dir=ref_dir,
            parts=[("body", "bus")],
            pal_path=pal,
            team_name=None,
            out_dir=out_dir / "bus",
            asset_id="bus",
        )

    # Civilian Vehicle 2: Police Car (cop.vxl)
    if (ref_dir / "cop.vxl").exists():
        results["cop"] = extract_unit_reference(
            ref_dir=ref_dir,
            parts=[("body", "cop")],
            pal_path=pal,
            team_name=None,
            out_dir=out_dir / "cop",
            asset_id="cop",
        )

    print(json.dumps(results, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
