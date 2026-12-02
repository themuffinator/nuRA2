#!/usr/bin/env python3
"""
nuRA2 2D-to-3D Pipeline — Forensic Legacy-Parity Audit & Refinement Diagnostics.

Measures exact pixel-level fidelity between original Westwood retail 2D/VXL
art and our Blender 3D RA2 Isometric renders across three objective axes:
  1. Silhouette Parity: IoU, Precision, Recall, plus a 3x3 spatial region
     breakdown pinpointing exact missing (Red) vs. overhanging (Cyan) regions.
  2. Aspect Ratio Parity: exact width/height framing agreement.
  3. Color & Luminance Parity: mean RGB/luma similarity over overlapping
     foreground pixels + a color-delta heatmap showing tone/hue drift.

Designed to drive ZERO-INVENTION parity refinement: every change in Stage 2
must close a real silhouette, proportion, structural, or palette gap observed
directly in the original retail imagery.
"""

from __future__ import annotations

import json
from pathlib import Path
from typing import Dict, List, Optional, Sequence, Tuple

import numpy as np
from PIL import Image, ImageDraw, ImageFont

from projection import UNIT_8_LABELS, UNIT_8_YAWS_DEG, footprint_diamond_px


def load_font(size: int, bold: bool = False) -> ImageFont.FreeTypeFont | ImageFont.ImageFont:
    candidates = (
        ["C:/Windows/Fonts/segoeuib.ttf", "C:/Windows/Fonts/arialbd.ttf"]
        if bold
        else ["C:/Windows/Fonts/segoeui.ttf", "C:/Windows/Fonts/arial.ttf"]
    )
    for p in candidates:
        if Path(p).exists():
            try:
                return ImageFont.truetype(p, size)
            except Exception:
                pass
    return ImageFont.load_default()


def crop_to_alpha(img: Image.Image, alpha_thresh: int = 24) -> Tuple[Image.Image, Tuple[int, int, int, int]]:
    arr = np.array(img.convert("RGBA"))
    mask = arr[:, :, 3] >= alpha_thresh
    ys, xs = np.nonzero(mask)
    if len(xs) == 0:
        return img, (0, 0, img.width, img.height)
    bbox = (int(xs.min()), int(ys.min()), int(xs.max()) + 1, int(ys.max()) + 1)
    return img.crop(bbox), bbox


def fit_centered(
    img: Image.Image,
    target_w: int,
    target_h: int,
    pad_frac: float = 0.08,
    resample: Image.Resampling = Image.Resampling.LANCZOS,
    bg_rgba: Tuple[int, int, int, int] = (0, 0, 0, 0),
) -> Image.Image:
    avail_w = int(target_w * (1.0 - 2.0 * pad_frac))
    avail_h = int(target_h * (1.0 - 2.0 * pad_frac))
    scale = min(avail_w / max(1, img.width), avail_h / max(1, img.height))
    nw = max(1, int(round(img.width * scale)))
    nh = max(1, int(round(img.height * scale)))
    resized = img.resize((nw, nh), resample)
    canvas = Image.new("RGBA", (target_w, target_h), bg_rgba)
    ox = (target_w - nw) // 2
    oy = (target_h - nh) // 2
    canvas.alpha_composite(resized, (ox, oy))
    return canvas


def run_forensic_parity_audit(
    ref_rgba: Image.Image,
    iso3d_rgba: Image.Image,
    eval_size: int = 384,
) -> Tuple[Dict[str, object], Image.Image, Image.Image, Image.Image, Image.Image]:
    """
    Align tight crops of Original 2D/VXL and 3D RA2 Iso render, then compute:
      - Silhouette IoU / Precision / Recall
      - Aspect ratio agreement
      - Perceptual RGB Color Parity & Mean Luma delta on overlapping pixels
      - 3x3 region diagnostics (Top/Mid/Bot x Left/Center/Right)
    Returns (metrics_dict, ref_fit, iso_fit, sil_diff_img, color_delta_img).
    """
    ref_crop, _ = crop_to_alpha(ref_rgba)
    iso_crop, _ = crop_to_alpha(iso3d_rgba)

    ref_aspect = ref_crop.width / max(1, ref_crop.height)
    iso_aspect = iso_crop.width / max(1, iso_crop.height)
    aspect_match = min(ref_aspect, iso_aspect) / max(ref_aspect, iso_aspect)

    ref_fit = fit_centered(ref_crop, eval_size, eval_size, pad_frac=0.10, resample=Image.Resampling.NEAREST)
    iso_fit = fit_centered(iso_crop, eval_size, eval_size, pad_frac=0.10, resample=Image.Resampling.LANCZOS)

    ref_arr = np.array(ref_fit)
    iso_arr = np.array(iso_fit)
    ref_mask = ref_arr[:, :, 3] >= 24
    iso_mask = iso_arr[:, :, 3] >= 24

    best_iou = -1.0
    best_shift = (0, 0)
    best_iso_arr = iso_arr
    best_iso_mask = iso_mask

    for dy in range(-12, 13, 2):
        for dx in range(-12, 13, 2):
            shifted_m = np.roll(np.roll(iso_mask, dy, axis=0), dx, axis=1)
            inter = np.logical_and(ref_mask, shifted_m).sum()
            union = np.logical_or(ref_mask, shifted_m).sum()
            iou = float(inter) / max(1, int(union))
            if iou > best_iou:
                best_iou = iou
                best_shift = (dx, dy)
                best_iso_mask = shifted_m
                best_iso_arr = np.roll(np.roll(iso_arr, dy, axis=0), dx, axis=1)

    inter_m = np.logical_and(ref_mask, best_iso_mask)
    miss_m = np.logical_and(ref_mask, np.logical_not(best_iso_mask))
    extra_m = np.logical_and(np.logical_not(ref_mask), best_iso_mask)

    precision = float(inter_m.sum()) / max(1, int(best_iso_mask.sum()))
    recall = float(inter_m.sum()) / max(1, int(ref_mask.sum()))

    # Build Silhouette Diff image
    sil_arr = np.full((eval_size, eval_size, 4), (24, 28, 36, 255), dtype=np.uint8)
    sil_arr[inter_m] = (72, 214, 128, 255)   # Green = exact silhouette match
    sil_arr[miss_m] = (232, 74, 82, 255)     # Red = missing from 3D
    sil_arr[extra_m] = (72, 172, 245, 255)   # Cyan = extra 3D overhang

    # Color & Luminance Parity on matched interior foreground pixels
    ref_rgb = ref_arr[:, :, :3].astype(np.float32) / 255.0
    iso_rgb = best_iso_arr[:, :, :3].astype(np.float32) / 255.0
    rgb_dist = np.sqrt(np.mean((ref_rgb - iso_rgb) ** 2, axis=2))  # RMS per-pixel 0..1

    if inter_m.sum() > 0:
        mean_rgb_err = float(rgb_dist[inter_m].mean())
        color_parity = max(0.0, 1.0 - mean_rgb_err)
        ref_luma = (0.299 * ref_rgb[:, :, 0] + 0.587 * ref_rgb[:, :, 1] + 0.114 * ref_rgb[:, :, 2])[inter_m].mean()
        iso_luma = (0.299 * iso_rgb[:, :, 0] + 0.587 * iso_rgb[:, :, 1] + 0.114 * iso_rgb[:, :, 2])[inter_m].mean()
        luma_delta = float(iso_luma - ref_luma)
    else:
        mean_rgb_err = 1.0
        color_parity = 0.0
        luma_delta = 0.0

    # Color-delta heatmap: Deep blue/teal = faithful color match, Yellow/Orange/Red = color drift
    heat = np.full((eval_size, eval_size, 4), (24, 28, 36, 255), dtype=np.uint8)
    norm_d = np.clip(rgb_dist / 0.45, 0.0, 1.0)
    # Cool green-teal (0.0) -> gold (0.5) -> red (1.0)
    hr = np.clip(norm_d * 2.0, 0.0, 1.0) * 235 + (1.0 - np.clip(norm_d * 2.0, 0.0, 1.0)) * 45
    hg = np.where(norm_d < 0.5, 195 + norm_d * 60, 225 - (norm_d - 0.5) * 330)
    hb = np.clip(1.0 - norm_d * 2.2, 0.0, 1.0) * 160 + 25
    heat[inter_m, 0] = np.clip(hr[inter_m], 0, 255).astype(np.uint8)
    heat[inter_m, 1] = np.clip(hg[inter_m], 0, 255).astype(np.uint8)
    heat[inter_m, 2] = np.clip(hb[inter_m], 0, 255).astype(np.uint8)
    heat[inter_m, 3] = 255
    heat[miss_m] = (140, 40, 48, 255)
    heat[extra_m] = (40, 90, 140, 255)

    # 3x3 spatial region diagnostic to pinpoint exact geometry gaps
    ys, xs = np.nonzero(np.logical_or(ref_mask, best_iso_mask))
    regions: Dict[str, Dict[str, float]] = {}
    if len(xs) > 0:
        x0, x1 = int(xs.min()), int(xs.max()) + 1
        y0, y1 = int(ys.min()), int(ys.max()) + 1
        row_names = ("top", "mid", "bot")
        col_names = ("left", "center", "right")
        for ri, rname in enumerate(row_names):
            ry0 = y0 + (y1 - y0) * ri // 3
            ry1 = y0 + (y1 - y0) * (ri + 1) // 3
            for ci, cname in enumerate(col_names):
                cx0 = x0 + (x1 - x0) * ci // 3
                cx1 = x0 + (x1 - x0) * (ci + 1) // 3
                r_u = np.logical_or(ref_mask[ry0:ry1, cx0:cx1], best_iso_mask[ry0:ry1, cx0:cx1]).sum()
                if r_u < 20:
                    continue
                r_miss = float(miss_m[ry0:ry1, cx0:cx1].sum()) / r_u
                r_extra = float(extra_m[ry0:ry1, cx0:cx1].sum()) / r_u
                if r_miss > 0.14 or r_extra > 0.14:
                    regions[f"{rname}_{cname}"] = {
                        "missing_pct": round(r_miss * 100.0, 1),
                        "extra_pct": round(r_extra * 100.0, 1),
                    }

    # Composite Parity Score (weights Silhouette 55%, Aspect 20%, Color Fidelity 25%)
    composite = 0.55 * best_iou + 0.20 * aspect_match + 0.25 * color_parity

    metrics: Dict[str, object] = {
        "silhouette_iou": round(best_iou, 4),
        "silhouette_precision": round(precision, 4),
        "silhouette_recall": round(recall, 4),
        "ref_aspect_wh": round(ref_aspect, 4),
        "iso3d_aspect_wh": round(iso_aspect, 4),
        "aspect_match": round(aspect_match, 4),
        "color_parity": round(color_parity, 4),
        "mean_rgb_err": round(mean_rgb_err, 4),
        "luma_delta": round(luma_delta, 4),
        "composite_parity": round(composite, 4),
        "align_shift_px": list(best_shift),
        "gap_regions": regions,
    }
    return metrics, ref_fit, iso_fit, Image.fromarray(sil_arr), Image.fromarray(heat)


def save_forensic_audit_plate(
    asset_id: str,
    stage_label: str,
    ref_fit: Image.Image,
    iso_fit: Image.Image,
    sil_diff: Image.Image,
    color_heat: Image.Image,
    metrics: Dict[str, object],
    out_path: Path,
) -> None:
    """Save 4-panel forensic visual-diff diagnostic sheet for closing parity gaps."""
    pw = ref_fit.width
    strip = Image.new("RGBA", (pw * 4 + 40, pw + 66), (16, 20, 27, 255))
    f_hdr = load_font(17, bold=True)
    f_sm = load_font(14, bold=False)

    panels = [
        ("1. Original Retail 2D/VXL", ref_fit),
        (f"2. 3D RA2 Iso ({stage_label})", iso_fit),
        (f"3. Silhouette Diff (IoU {metrics['silhouette_iou']*100:.1f}%)", sil_diff),
        (f"4. Color Parity ({metrics['color_parity']*100:.1f}%)", color_heat),
    ]
    draw = ImageDraw.Draw(strip)
    for i, (lbl, im) in enumerate(panels):
        x0 = 8 + i * (pw + 8)
        bg = Image.new("RGBA", (pw, pw), (30, 35, 45, 255))
        bg.alpha_composite(im)
        strip.paste(bg, (x0, 42))
        draw.text((x0 + 4, 12), lbl, fill=(236, 242, 250), font=f_hdr)

    gaps = metrics.get("gap_regions", {})
    gap_summary = ", ".join(f"{k}(-{v['missing_pct']}%/+{v['extra_pct']}%)" for k, v in list(gaps.items())[:5]) or "Clean"
    draw.text(
        (12, pw + 46),
        f"{asset_id.upper()}  |  Composite Parity: {metrics['composite_parity']*100:.1f}%  |  Aspect: {metrics['aspect_match']*100:.1f}%  |  Luma Δ: {metrics['luma_delta']:+.2f}  |  Gaps: {gap_summary}",
        fill=(186, 200, 220),
        font=f_sm,
    )
    out_path.parent.mkdir(parents=True, exist_ok=True)
    strip.save(out_path)


# ---------------------------------------------------------------------------
# PIXEL-LOCKED EXACT-CANVAS STRUCTURE PARITY AUDIT (ZERO SHIFT, ZERO RESCALE)
# ---------------------------------------------------------------------------

def _binary_metrics(ref_m: np.ndarray, pred_m: np.ndarray) -> Tuple[float, float, float]:
    inter = int(np.logical_and(ref_m, pred_m).sum())
    union = int(np.logical_or(ref_m, pred_m).sum())
    iou = float(inter) / max(1, union)
    prec = float(inter) / max(1, int(pred_m.sum()))
    rec = float(inter) / max(1, int(ref_m.sum()))
    return iou, prec, rec


def _make_mask_diff_rgba(
    ref_m: np.ndarray,
    pred_m: np.ndarray,
    hit_rgb: Tuple[int, int, int] = (72, 214, 128),
    miss_rgb: Tuple[int, int, int] = (232, 74, 82),
    extra_rgb: Tuple[int, int, int] = (72, 172, 245),
    bg_rgb: Tuple[int, int, int] = (24, 28, 36),
) -> Image.Image:
    h, w = ref_m.shape
    out = np.empty((h, w, 4), dtype=np.uint8)
    out[:, :, :3] = bg_rgb
    out[:, :, 3] = 255
    inter = np.logical_and(ref_m, pred_m)
    miss = np.logical_and(ref_m, np.logical_not(pred_m))
    extra = np.logical_and(np.logical_not(ref_m), pred_m)
    out[inter, :3] = hit_rgb
    out[miss, :3] = miss_rgb
    out[extra, :3] = extra_rgb
    return Image.fromarray(out)


def _sobel_mag(gray: np.ndarray) -> np.ndarray:
    g = np.pad(gray.astype(np.float32), 1, mode="edge")
    gx = (
        -g[:-2, :-2] + g[:-2, 2:]
        - 2.0 * g[1:-1, :-2] + 2.0 * g[1:-1, 2:]
        - g[2:, :-2] + g[2:, 2:]
    )
    gy = (
        -g[:-2, :-2] - 2.0 * g[:-2, 1:-1] - g[:-2, 2:]
        + g[2:, :-2] + 2.0 * g[2:, 1:-1] + g[2:, 2:]
    )
    return np.sqrt(gx * gx + gy * gy)


def run_locked_structure_audit(
    ref_rgba_canvas: Image.Image,
    iso3d_locked_rgba: Image.Image,
    ref_remap_canvas: Optional[Image.Image] = None,
    iso3d_remap_locked: Optional[Image.Image] = None,
    ref_shadow_canvas: Optional[Image.Image] = None,
    iso3d_shadow_locked: Optional[Image.Image] = None,
    alpha_thresh: int = 32,
) -> Tuple[Dict[str, object], Dict[str, Image.Image]]:
    """
    Strictly pixel-locked exact-canvas parity audit for RA2 structures.

    NO independent tight cropping, NO independent rescaling, NO shift search!
    The 3D render (`canvas_w * S x canvas_h * S`) is compared 1:1 against the
    nearest-upscaled retail SHP canvas (`canvas_w x canvas_h` -> `* S`) at
    exact `(0, 0)` displacement, proving true world-grid alignment, true scale,
    exact team-color remap placement, and true 3D height via cast shadows.
    """
    cw, ch = ref_rgba_canvas.size
    iw, ih = iso3d_locked_rgba.size
    if iw % cw != 0 or ih % ch != 0 or (iw // cw) != (ih // ch):
        raise ValueError(
            f"Locked canvas mismatch: ref={cw}x{ch} vs iso3d={iw}x{ih} "
            f"(must be exact integer supersample of SHP canvas)"
        )
    S = iw // cw

    ref_up = ref_rgba_canvas.convert("RGBA").resize((iw, ih), Image.Resampling.NEAREST)
    iso_rgba = iso3d_locked_rgba.convert("RGBA")
    ref_arr = np.array(ref_up)
    iso_arr = np.array(iso_rgba)

    ref_fg = ref_arr[:, :, 3] >= alpha_thresh
    iso_fg = iso_arr[:, :, 3] >= alpha_thresh

    sil_iou, sil_prec, sil_rec = _binary_metrics(ref_fg, iso_fg)

    # Centroid drift diagnostic in NATIVE 1x SHP pixels (never subtracted from IoU!)
    rys, rxs = np.nonzero(ref_fg)
    iys, ixs = np.nonzero(iso_fg)
    if len(rxs) > 0 and len(ixs) > 0:
        drift_u = float(ixs.mean() - rxs.mean()) / S
        drift_v = float(iys.mean() - rys.mean()) / S
    else:
        drift_u, drift_v = 0.0, 0.0

    # Color & Luminance Parity + Structural Sobel Edge Correlation on overlapping foreground
    inter_fg = np.logical_and(ref_fg, iso_fg)
    ref_rgb = ref_arr[:, :, :3].astype(np.float32) / 255.0
    iso_rgb = iso_arr[:, :, :3].astype(np.float32) / 255.0
    rgb_dist = np.sqrt(np.mean((ref_rgb - iso_rgb) ** 2, axis=2))

    ref_luma = 0.299 * ref_rgb[:, :, 0] + 0.587 * ref_rgb[:, :, 1] + 0.114 * ref_rgb[:, :, 2]
    iso_luma = 0.299 * iso_rgb[:, :, 0] + 0.587 * iso_rgb[:, :, 1] + 0.114 * iso_rgb[:, :, 2]

    if inter_fg.sum() > 0:
        mean_rgb_err = float(rgb_dist[inter_fg].mean())
        color_parity = max(0.0, 1.0 - mean_rgb_err)
        luma_delta = float(iso_luma[inter_fg].mean() - ref_luma[inter_fg].mean())
        # Downsample both to native 1x SHP grid for Sobel structural edge correlation
        ref_1x_l = np.array(ref_rgba_canvas.convert("L"), dtype=np.float32) / 255.0
        iso_1x_rgba = iso_rgba.resize((cw, ch), Image.Resampling.LANCZOS)
        iso_1x_l = np.array(iso_1x_rgba.convert("L"), dtype=np.float32) / 255.0
        inter_1x = (np.array(ref_rgba_canvas.convert("RGBA"))[:, :, 3] >= alpha_thresh) & (
            np.array(iso_1x_rgba)[:, :, 3] >= alpha_thresh
        )
        e_ref = _sobel_mag(ref_1x_l)[inter_1x]
        e_iso = _sobel_mag(iso_1x_l)[inter_1x]
        denom = float(np.linalg.norm(e_ref) * np.linalg.norm(e_iso))
        edge_corr = float(np.dot(e_ref, e_iso) / denom) if denom > 1e-6 else 0.0
    else:
        mean_rgb_err = 1.0
        color_parity = 0.0
        luma_delta = 0.0
        edge_corr = 0.0

    # Team-color Remap Mask IoU (locked exact canvas)
    has_remap = ref_remap_canvas is not None and iso3d_remap_locked is not None
    remap_iou: Optional[float] = None
    remap_prec: Optional[float] = None
    remap_rec: Optional[float] = None
    remap_diff_img: Optional[Image.Image] = None
    if has_remap:
        rm_ref_up = np.array(ref_remap_canvas.convert("L").resize((iw, ih), Image.Resampling.NEAREST)) >= 128
        rm_iso_arr = np.array(iso3d_remap_locked.convert("RGBA"))
        # Remap pass emits white (R>128) on team-color meshes, black elsewhere
        rm_iso = (rm_iso_arr[:, :, 3] >= alpha_thresh) & (rm_iso_arr[:, :, 0] >= 128)
        if rm_ref_up.sum() > 0 or rm_iso.sum() > 0:
            remap_iou, remap_prec, remap_rec = _binary_metrics(rm_ref_up, rm_iso)
            remap_diff_img = _make_mask_diff_rgba(
                rm_ref_up, rm_iso,
                hit_rgb=(215, 95, 255), miss_rgb=(232, 74, 82), extra_rgb=(72, 172, 245),
            )
        else:
            has_remap = False

    # Cast Shadow IoU (external ground shadow: proves true 3D tower height & XY position!)
    has_shadow = ref_shadow_canvas is not None and iso3d_shadow_locked is not None
    shadow_iou: Optional[float] = None
    shadow_prec: Optional[float] = None
    shadow_rec: Optional[float] = None
    shadow_diff_img: Optional[Image.Image] = None
    if has_shadow:
        sh_ref_up = np.array(ref_shadow_canvas.convert("L").resize((iw, ih), Image.Resampling.NEAREST)) >= 128
        sh_iso_arr = np.array(iso3d_shadow_locked.convert("RGBA"))
        # Cycles shadow catcher puts shadow density in alpha channel; exclude foreground building silhouette
        sh_iso = (sh_iso_arr[:, :, 3] >= 24) & (~iso_fg)
        sh_ref_ext = sh_ref_up & (~ref_fg)
        if sh_ref_ext.sum() > 0 or sh_iso.sum() > 0:
            shadow_iou, shadow_prec, shadow_rec = _binary_metrics(sh_ref_ext, sh_iso)
            shadow_diff_img = _make_mask_diff_rgba(
                sh_ref_ext, sh_iso,
                hit_rgb=(245, 210, 68), miss_rgb=(232, 74, 82), extra_rgb=(72, 172, 245),
            )
            # Subtle gray building silhouette context on shadow diff plate
            sd_arr = np.array(shadow_diff_img)
            ctx = ref_fg & (~sh_ref_ext) & (~sh_iso)
            sd_arr[ctx, :3] = (54, 60, 72)
            shadow_diff_img = Image.fromarray(sd_arr)
        else:
            has_shadow = False

    # 3x3 spatial region error breakdown over combined silhouette bounding box
    comb = np.logical_or(ref_fg, iso_fg)
    cys, cxs = np.nonzero(comb)
    miss_fg = np.logical_and(ref_fg, ~iso_fg)
    extra_fg = np.logical_and(~ref_fg, iso_fg)
    regions: Dict[str, Dict[str, float]] = {}
    if len(cxs) > 0:
        x0, x1 = int(cxs.min()), int(cxs.max()) + 1
        y0, y1 = int(cys.min()), int(cys.max()) + 1
        for ri, rname in enumerate(("top", "mid", "bot")):
            ry0 = y0 + (y1 - y0) * ri // 3
            ry1 = y0 + (y1 - y0) * (ri + 1) // 3
            for ci, cname in enumerate(("left", "center", "right")):
                cx0 = x0 + (x1 - x0) * ci // 3
                cx1 = x0 + (x1 - x0) * (ci + 1) // 3
                ru = int(comb[ry0:ry1, cx0:cx1].sum())
                if ru < 25:
                    continue
                rmiss = float(miss_fg[ry0:ry1, cx0:cx1].sum()) / ru
                rextra = float(extra_fg[ry0:ry1, cx0:cx1].sum()) / ru
                if rmiss > 0.08 or rextra > 0.08:
                    regions[f"{rname}_{cname}"] = {
                        "missing_pct": round(rmiss * 100.0, 1),
                        "extra_pct": round(rextra * 100.0, 1),
                    }

    # Composite pixel-locked parity score (strict, zero fudge!)
    w_sil, w_col, w_rm, w_sh = 0.45, 0.25, 0.15 if has_remap else 0.0, 0.15 if has_shadow else 0.0
    w_tot = w_sil + w_col + w_rm + w_sh
    composite = (
        w_sil * sil_iou
        + w_col * color_parity
        + w_rm * (remap_iou or 0.0)
        + w_sh * (shadow_iou or 0.0)
    ) / w_tot

    # Visual panels (exact canvas resolution iw x ih)
    sil_diff_img = _make_mask_diff_rgba(ref_fg, iso_fg)
    # 50/50 alpha blend over dark slate
    bg_a = Image.new("RGBA", (iw, ih), (26, 30, 38, 255))
    bg_a.alpha_composite(ref_up)
    bg_b = Image.new("RGBA", (iw, ih), (26, 30, 38, 255))
    bg_b.alpha_composite(iso_rgba)
    blend_img = Image.blend(bg_a, bg_b, 0.5)

    # Color error heatmap
    heat = np.full((ih, iw, 4), (24, 28, 36, 255), dtype=np.uint8)
    norm_d = np.clip(rgb_dist / 0.45, 0.0, 1.0)
    hr = np.clip(norm_d * 2.0, 0.0, 1.0) * 235 + (1.0 - np.clip(norm_d * 2.0, 0.0, 1.0)) * 45
    hg = np.where(norm_d < 0.5, 195 + norm_d * 60, 225 - (norm_d - 0.5) * 330)
    hb = np.clip(1.0 - norm_d * 2.2, 0.0, 1.0) * 160 + 25
    heat[inter_fg, 0] = np.clip(hr[inter_fg], 0, 255).astype(np.uint8)
    heat[inter_fg, 1] = np.clip(hg[inter_fg], 0, 255).astype(np.uint8)
    heat[inter_fg, 2] = np.clip(hb[inter_fg], 0, 255).astype(np.uint8)
    heat[inter_fg, 3] = 255
    heat[miss_fg] = (140, 40, 48, 255)
    heat[extra_fg] = (40, 90, 140, 255)
    heat_img = Image.fromarray(heat)

    metrics: Dict[str, object] = {
        "mode": "pixel_locked_exact_canvas",
        "canvas_size_1x": [cw, ch],
        "supersample": S,
        "align_shift_px": [0, 0],
        "silhouette_iou": round(sil_iou, 4),
        "silhouette_precision": round(sil_prec, 4),
        "silhouette_recall": round(sil_rec, 4),
        "centroid_drift_1x_px": [round(drift_u, 2), round(drift_v, 2)],
        "color_parity": round(color_parity, 4),
        "mean_rgb_err": round(mean_rgb_err, 4),
        "luma_delta": round(luma_delta, 4),
        "edge_correlation": round(edge_corr, 4),
        "remap_iou": round(remap_iou, 4) if remap_iou is not None else None,
        "remap_precision": round(remap_prec, 4) if remap_prec is not None else None,
        "remap_recall": round(remap_rec, 4) if remap_rec is not None else None,
        "shadow_iou": round(shadow_iou, 4) if shadow_iou is not None else None,
        "shadow_precision": round(shadow_prec, 4) if shadow_prec is not None else None,
        "shadow_recall": round(shadow_rec, 4) if shadow_rec is not None else None,
        "composite_locked_parity": round(composite, 4),
        "gap_regions": regions,
    }
    images = {
        "ref_up": ref_up,
        "iso_locked": iso_rgba,
        "blend": blend_img,
        "sil_diff": sil_diff_img,
        "color_heat": heat_img,
        "remap_diff": remap_diff_img or heat_img,
        "shadow_diff": shadow_diff_img or heat_img,
    }
    return metrics, images


def save_locked_structure_audit_plate(
    asset_id: str,
    stage_label: str,
    metrics: Dict[str, object],
    images: Dict[str, Image.Image],
    out_path: Path,
    footprint_cells: Tuple[int, int] = (2, 2),
    anchor_px: Tuple[float, float] = (71.0, 86.0),
) -> None:
    """Save 6-panel (3x2) pixel-locked forensic diagnostic plate with exact world footprint diamond."""
    pw, ph = images["ref_up"].size
    S = int(metrics["supersample"])
    f_hdr = load_font(16, bold=True)
    f_sm = load_font(13, bold=False)

    def with_grid(im: Image.Image, draw_diamond: bool = True) -> Image.Image:
        bg = Image.new("RGBA", (pw, ph), (26, 30, 38, 255))
        bg.alpha_composite(im)
        if draw_diamond:
            d = ImageDraw.Draw(bg)
            pts = footprint_diamond_px(footprint_cells[0], footprint_cells[1], anchor_px[0], anchor_px[1], scale=float(S))
            d.polygon(pts, outline=(78, 235, 130, 210), width=max(1, S // 2))
            ax, ay = anchor_px[0] * S, anchor_px[1] * S
            d.line([(ax - 6, ay), (ax + 6, ay)], fill=(255, 220, 60, 230), width=1)
            d.line([(ax, ay - 6), (ax, ay + 6)], fill=(255, 220, 60, 230), width=1)
        return bg

    rm_str = f"{metrics['remap_iou']*100:.1f}%" if metrics.get("remap_iou") is not None else "N/A"
    sh_str = f"{metrics['shadow_iou']*100:.1f}%" if metrics.get("shadow_iou") is not None else "N/A"

    panels = [
        (f"1. Retail 2D ({metrics['canvas_size_1x'][0]}x{metrics['canvas_size_1x'][1]} + Grid)", with_grid(images["ref_up"], True)),
        (f"2. 3D Iso Pixel-Locked ({stage_label})", with_grid(images["iso_locked"], True)),
        (f"3. 50/50 Blend (Color {metrics['color_parity']*100:.1f}%)", with_grid(images["blend"], True)),
        (f"4. Locked Silhouette Diff (IoU {metrics['silhouette_iou']*100:.1f}%)", with_grid(images["sil_diff"], True)),
        (f"5. Team-Color Remap Diff (IoU {rm_str})", with_grid(images["remap_diff"], False)),
        (f"6. Cast Shadow Diff — 3D Height Proof (IoU {sh_str})", with_grid(images["shadow_diff"], True)),
    ]

    pad = 10
    hdr_h = 30
    ftr_h = 46
    sheet_w = pw * 3 + pad * 4
    sheet_h = (ph + hdr_h) * 2 + pad * 3 + ftr_h
    sheet = Image.new("RGBA", (sheet_w, sheet_h), (14, 18, 24, 255))
    draw = ImageDraw.Draw(sheet)

    for idx, (title, im) in enumerate(panels):
        c = idx % 3
        r = idx // 3
        x0 = pad + c * (pw + pad)
        y0 = pad + r * (ph + hdr_h + pad)
        draw.text((x0 + 2, y0 + 4), title, fill=(236, 242, 252), font=f_hdr)
        sheet.paste(im, (x0, y0 + hdr_h))

    gaps = metrics.get("gap_regions", {})
    gap_summary = ", ".join(f"{k}(-{v['missing_pct']}%/+{v['extra_pct']}%)" for k, v in list(gaps.items())[:5]) or "Clean"
    drift = metrics.get("centroid_drift_1x_px", [0.0, 0.0])
    fy = sheet_h - ftr_h + 6
    draw.text(
        (pad, fy),
        f"{asset_id.upper()} PIXEL-LOCKED AUDIT  |  Composite: {metrics['composite_locked_parity']*100:.1f}%  |  "
        f"Sil IoU: {metrics['silhouette_iou']*100:.1f}% (P:{metrics['silhouette_precision']*100:.1f}% R:{metrics['silhouette_recall']*100:.1f}%)  |  "
        f"Remap IoU: {rm_str}  |  Shadow IoU: {sh_str}  |  Edge Corr: {metrics['edge_correlation']*100:.1f}%",
        fill=(140, 232, 180),
        font=f_sm,
    )
    draw.text(
        (pad, fy + 20),
        f"0px Shift Enforced  |  Centroid Drift: ({drift[0]:+.2f}, {drift[1]:+.2f}) px  |  Luma Δ: {metrics['luma_delta']:+.2f}  |  Spatial Gaps: {gap_summary}",
        fill=(186, 200, 220),
        font=f_sm,
    )
    out_path.parent.mkdir(parents=True, exist_ok=True)
    sheet.save(out_path)


# ---------------------------------------------------------------------------
# 8-ANGLE MULTI-VIEW UNIT PARITY AUDIT (ALL 8 RA2 COMPASS FACINGS)
# ---------------------------------------------------------------------------

def run_unit_8angle_audit(
    asset_id: str,
    ref_angles_dir: Path,
    iso3d_angles_dir: Path,
    yaws_deg: Sequence[int] = UNIT_8_YAWS_DEG,
    alpha_thresh: int = 32,
) -> Tuple[Dict[str, object], Dict[int, Dict[str, Image.Image]]]:
    """
    Compare a 3D unit against its retail VXL/HVA reference across ALL 8 compass headings
    at locked orthographic scale and zero shift. Reports per-angle, mean, and worst-angle parity.
    """
    per_angle: Dict[str, Dict[str, object]] = {}
    angle_imgs: Dict[int, Dict[str, Image.Image]] = {}

    sil_ious: List[float] = []
    rm_ious: List[float] = []
    col_pars: List[float] = []
    worst_iou = 2.0
    worst_yaw = 0

    for yaw in yaws_deg:
        ref_p = ref_angles_dir / f"{asset_id}_ref_yaw_{yaw:03d}.png"
        iso_p = iso3d_angles_dir / f"{asset_id}_iso_yaw_{yaw:03d}.png"
        ref_rm_p = ref_angles_dir / f"{asset_id}_remap_yaw_{yaw:03d}.png"
        iso_rm_p = iso3d_angles_dir / f"{asset_id}_remap_yaw_{yaw:03d}.png"

        ref_im = Image.open(ref_p).convert("RGBA")
        iso_im = Image.open(iso_p).convert("RGBA")
        if iso_im.size != ref_im.size:
            iso_im = iso_im.resize(ref_im.size, Image.Resampling.LANCZOS)

        ra = np.array(ref_im)
        ia = np.array(iso_im)
        rmask = ra[:, :, 3] >= alpha_thresh
        imask = ia[:, :, 3] >= alpha_thresh
        iou, prec, rec = _binary_metrics(rmask, imask)

        inter = np.logical_and(rmask, imask)
        if inter.sum() > 0:
            rrgb = ra[:, :, :3].astype(np.float32) / 255.0
            irgb = ia[:, :, :3].astype(np.float32) / 255.0
            col_par = max(0.0, 1.0 - float(np.sqrt(np.mean((rrgb - irgb) ** 2, axis=2))[inter].mean()))
        else:
            col_par = 0.0

        rm_iou: Optional[float] = None
        if ref_rm_p.exists() and iso_rm_p.exists():
            rr = np.array(Image.open(ref_rm_p).convert("L")) >= 128
            ir_im = Image.open(iso_rm_p).convert("RGBA")
            if ir_im.size != ref_im.size:
                ir_im = ir_im.resize(ref_im.size, Image.Resampling.NEAREST)
            ira = np.array(ir_im)
            ir = (ira[:, :, 3] >= alpha_thresh) & (ira[:, :, 0] >= 128)
            if rr.sum() > 0 or ir.sum() > 0:
                rm_iou, _, _ = _binary_metrics(rr, ir)
                rm_ious.append(rm_iou)

        sil_ious.append(iou)
        col_pars.append(col_par)
        if iou < worst_iou:
            worst_iou = iou
            worst_yaw = int(yaw)

        per_angle[str(yaw)] = {
            "label": UNIT_8_LABELS.get(yaw, f"{yaw} deg"),
            "silhouette_iou": round(iou, 4),
            "silhouette_precision": round(prec, 4),
            "silhouette_recall": round(rec, 4),
            "color_parity": round(col_par, 4),
            "remap_iou": round(rm_iou, 4) if rm_iou is not None else None,
        }
        angle_imgs[int(yaw)] = {
            "ref": ref_im,
            "iso": iso_im,
            "diff": _make_mask_diff_rgba(rmask, imask),
        }

    mean_sil = float(np.mean(sil_ious)) if sil_ious else 0.0
    mean_col = float(np.mean(col_pars)) if col_pars else 0.0
    mean_rm = float(np.mean(rm_ious)) if rm_ious else None

    summary: Dict[str, object] = {
        "asset_id": asset_id,
        "mode": "unit_8angle_locked",
        "mean_silhouette_iou": round(mean_sil, 4),
        "worst_silhouette_iou": round(worst_iou if worst_iou <= 1.0 else 0.0, 4),
        "worst_angle_deg": worst_yaw,
        "worst_angle_label": UNIT_8_LABELS.get(worst_yaw, f"{worst_yaw} deg"),
        "mean_color_parity": round(mean_col, 4),
        "mean_remap_iou": round(mean_rm, 4) if mean_rm is not None else None,
        "per_angle": per_angle,
    }
    return summary, angle_imgs


def save_unit_8angle_audit_sheet(
    asset_id: str,
    summary: Dict[str, object],
    angle_imgs: Dict[int, Dict[str, Image.Image]],
    out_path: Path,
    tile_px: int = 168,
) -> None:
    """Save 8-angle multi-view unit parity contact sheet (4x2 headings, each showing Ref | 3D | Diff)."""
    f_hdr = load_font(15, bold=True)
    f_sm = load_font(13, bold=False)

    cell_w = tile_px * 3 + 12
    cell_h = tile_px + 34
    pad = 12
    cols, rows = 2, 4
    sheet_w = cols * cell_w + (cols + 1) * pad
    sheet_h = rows * cell_h + (rows + 1) * pad + 56
    sheet = Image.new("RGBA", (sheet_w, sheet_h), (14, 18, 24, 255))
    draw = ImageDraw.Draw(sheet)

    rm_str = f"{summary['mean_remap_iou']*100:.1f}%" if summary.get("mean_remap_iou") is not None else "N/A"
    draw.text(
        (pad, 10),
        f"{asset_id.upper()} — 8-ANGLE MULTI-VIEW LOCKED PARITY  |  Mean IoU: {summary['mean_silhouette_iou']*100:.1f}%  |  "
        f"Worst: {summary['worst_silhouette_iou']*100:.1f}% ({summary['worst_angle_label']})  |  "
        f"Mean Color: {summary['mean_color_parity']*100:.1f}%  |  Remap: {rm_str}",
        fill=(140, 232, 180),
        font=f_hdr,
    )
    draw.text(
        (pad, 32),
        "Each heading shows [Retail VXL (RA2Normals)  |  3D Locked Render  |  0px-Shift Silhouette Diff (Green=Hit, Red=Miss, Cyan=Overhang)]",
        fill=(182, 198, 218),
        font=f_sm,
    )

    yaws = sorted(angle_imgs.keys())
    for idx, yaw in enumerate(yaws):
        c = idx % cols
        r = idx // cols
        x0 = pad + c * (cell_w + pad)
        y0 = 56 + pad + r * (cell_h + pad)
        m = summary["per_angle"][str(yaw)]
        draw.rectangle([x0 - 2, y0 - 2, x0 + cell_w + 2, y0 + cell_h + 2], fill=(22, 27, 36, 255), outline=(48, 58, 74, 255))
        draw.text(
            (x0 + 4, y0 + 4),
            f"{m['label']}  |  IoU {m['silhouette_iou']*100:.1f}%  |  Color {m['color_parity']*100:.1f}%",
            fill=(236, 242, 252),
            font=f_sm,
        )
        for ti, key in enumerate(("ref", "iso", "diff")):
            im = angle_imgs[yaw][key].resize((tile_px, tile_px), Image.Resampling.LANCZOS if key == "iso" else Image.Resampling.NEAREST)
            bg = Image.new("RGBA", (tile_px, tile_px), (30, 36, 46, 255))
            bg.alpha_composite(im)
            sheet.paste(bg, (x0 + 3 + ti * (tile_px + 3), y0 + 26))

    out_path.parent.mkdir(parents=True, exist_ok=True)
    sheet.save(out_path)
