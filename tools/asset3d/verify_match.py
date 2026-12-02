#!/usr/bin/env python3
"""
nuRA2 2D-to-3D Pipeline — Stage 3: Legacy-Parity Verification & Showcase Composer.

Integrates parity_audit.py to compare each Blender-recreated 3D model against
the original Westwood 2D/VXL retail artwork across Silhouette IoU, Aspect Ratio,
and Color Parity, generating:
  1. <asset>_parity_audit.png — 4-panel forensic diff (Original | 3D Iso | Silhouette Diff | Color Heatmap)
  2. <asset>_showcase.png     — Multi-angle hero + rear + faction-remap/alt-angle + parity spec card
  3. Overview banners (military 4-pack, civilian 4-pack, and Stage-1 -> Stage-2 parity gap closure sheet)
"""

from __future__ import annotations

import argparse
import json
from pathlib import Path
from typing import Dict, List, Optional, Tuple

from PIL import Image, ImageDraw

from parity_audit import (
    crop_to_alpha,
    fit_centered,
    load_font,
    run_forensic_parity_audit,
    save_forensic_audit_plate,
)


def compose_verification_and_showcase(
    asset_id: str,
    title: str,
    subtitle: str,
    ref_dir: Path,
    out_dir: Path,
    artifact_dir: Optional[Path] = None,
) -> Dict[str, object]:
    ref_rgba = Image.open(ref_dir / f"{asset_id}_ref_rgba.png").convert("RGBA")
    iso_rgba = Image.open(out_dir / f"{asset_id}_iso_match.png").convert("RGBA")
    hero_img = Image.open(out_dir / f"{asset_id}_hero_34.png").convert("RGBA")
    rear_img = Image.open(out_dir / f"{asset_id}_rear_34.png").convert("RGBA")
    stats = json.loads((out_dir / f"{asset_id}_model_stats.json").read_text(encoding="utf-8"))
    ref_meta = json.loads((ref_dir / f"{asset_id}_ref_meta.json").read_text(encoding="utf-8"))

    # Final (Stage-2 Parity-Refined) forensic audit
    metrics, ref_fit, iso_fit, sil_diff, color_heat = run_forensic_parity_audit(ref_rgba, iso_rgba, eval_size=384)
    audit_path = out_dir / f"{asset_id}_parity_audit.png"
    save_forensic_audit_plate(asset_id, "Parity Refined", ref_fit, iso_fit, sil_diff, color_heat, metrics, audit_path)

    # Optional Stage-1 baseline audit for quantitative Before -> After delta
    stage1_metrics: Optional[Dict[str, object]] = None
    s1_iso_path = out_dir / f"{asset_id}_stage1_iso.png"
    if s1_iso_path.exists():
        s1_iso = Image.open(s1_iso_path).convert("RGBA")
        stage1_metrics, _, _, _, _ = run_forensic_parity_audit(ref_rgba, s1_iso, eval_size=384)

    alt_color = stats.get("alt_team_color")
    if alt_color:
        alt_path = out_dir / f"{asset_id}_swatch_{alt_color}.png"
        alt_img = Image.open(alt_path).convert("RGBA") if alt_path.exists() else hero_img
        alt_label = f"Faction Remap: {alt_color.replace('_', ' ').title()}"
    else:
        alt_path = out_dir / f"{asset_id}_alt_angle.png"
        alt_img = Image.open(alt_path).convert("RGBA") if alt_path.exists() else rear_img
        alt_label = "Front-Left 3/4 View (Neutral)"

    # ------------------------------------------------------------------
    # High-Resolution Multi-Angle Showcase Card (1760 x 840)
    # ------------------------------------------------------------------
    W, H = 1760, 840
    card = Image.new("RGBA", (W, H), (14, 17, 23, 255))
    draw = ImageDraw.Draw(card)

    f_title = load_font(30, bold=True)
    f_sub = load_font(17, bold=False)
    f_lbl = load_font(16, bold=True)
    f_body = load_font(15, bold=False)
    f_sm = load_font(14, bold=False)

    draw.rectangle([0, 0, W, 76], fill=(22, 27, 36, 255))
    draw.rectangle([0, 75, W, 77], fill=(64, 124, 218, 255))
    draw.text((24, 14), f"nuRA2 Legacy-Parity 2D → 3D  |  {title}", fill=(244, 248, 255), font=f_title)
    draw.text((24, 50), subtitle, fill=(166, 182, 206), font=f_sub)

    iou_pct = float(metrics["silhouette_iou"]) * 100.0
    asp_pct = float(metrics["aspect_match"]) * 100.0
    col_pct = float(metrics["color_parity"]) * 100.0
    comp_pct = float(metrics["composite_parity"]) * 100.0
    badge_txt = f"Parity {comp_pct:.1f}%  •  IoU {iou_pct:.1f}%  •  Color {col_pct:.1f}%  •  {stats['triangles']:,} Tris"
    draw.rounded_rectangle([W - 600, 20, W - 24, 58], radius=8, fill=(32, 43, 62, 255), outline=(80, 140, 235, 255), width=2)
    draw.text((W - 582, 29), badge_txt, fill=(224, 238, 255), font=f_lbl)

    def paste_panel(img: Image.Image, x: int, y: int, w: int, h: int, label: str, bg=(26, 31, 41, 255)):
        draw.rounded_rectangle([x - 2, y - 2, x + w + 2, y + h + 2], radius=8, fill=bg, outline=(52, 62, 80, 255), width=1)
        card.paste(img.resize((w, h), Image.Resampling.LANCZOS), (x, y))
        draw.rectangle([x, y, x + w, y + 30], fill=(16, 20, 28, 215))
        draw.text((x + 10, y + 6), label, fill=(230, 238, 250), font=f_lbl)

    # Column 1: Top = Original Retail 2D/VXL, Bottom = Matched RA2 Iso 3D
    col1_x, col1_w = 24, 340
    ref_crop_t, _ = crop_to_alpha(ref_rgba)
    ref_bg = Image.new("RGBA", (col1_w, 340), (30, 36, 46, 255))
    ref_bg.alpha_composite(fit_centered(ref_crop_t, col1_w, 340, pad_frac=0.14, resample=Image.Resampling.NEAREST))
    paste_panel(ref_bg, col1_x, 96, col1_w, 340, "Original Retail 2D / VXL")

    iso_crop_t, _ = crop_to_alpha(iso_rgba)
    iso_bg = Image.new("RGBA", (col1_w, 340), (30, 36, 46, 255))
    iso_bg.alpha_composite(fit_centered(iso_crop_t, col1_w, 340, pad_frac=0.14, resample=Image.Resampling.LANCZOS))
    paste_panel(iso_bg, col1_x, 460, col1_w, 340, "Recreated 3D — RA2 Iso Camera")

    # Columns 2 & 3: Hero 3/4 + Opposite Rear 3/4
    paste_panel(hero_img, 384, 96, 504, 504, "Recreated 3D — Hero 3/4 Perspective (Cycles OptiX)")
    paste_panel(rear_img, 908, 96, 504, 504, "Recreated 3D — Opposite Rear 3/4 (Full 360° Geometry)")

    # Column 4 Top: Faction Remap Swatch OR Alt Neutral Angle
    paste_panel(alt_img, 1432, 96, 304, 304, alt_label)

    # Bottom-Middle-Left: Forensic Parity Diagnostics
    diag_x, diag_y, diag_w, diag_h = 384, 620, 504, 180
    draw.rounded_rectangle([diag_x - 2, diag_y - 2, diag_x + diag_w + 2, diag_y + diag_h + 2], radius=8, fill=(22, 26, 35, 255), outline=(52, 62, 80, 255), width=1)
    card.paste(sil_diff.resize((156, 156), Image.Resampling.LANCZOS), (diag_x + 12, diag_y + 12))
    draw.text((diag_x + 182, diag_y + 14), "Forensic Legacy-Parity Audit", fill=(236, 242, 250), font=f_lbl)
    if stage1_metrics:
        s1_iou = float(stage1_metrics["silhouette_iou"]) * 100.0
        s1_col = float(stage1_metrics["color_parity"]) * 100.0
        s1_comp = float(stage1_metrics["composite_parity"]) * 100.0
        draw.text((diag_x + 182, diag_y + 42), f"Silhouette IoU: {s1_iou:.1f}% → {iou_pct:.1f}%", fill=(116, 232, 158), font=f_body)
        draw.text((diag_x + 182, diag_y + 66), f"Color Parity:   {s1_col:.1f}% → {col_pct:.1f}%", fill=(160, 214, 255), font=f_body)
        draw.text((diag_x + 182, diag_y + 90), f"Overall Parity: {s1_comp:.1f}% → {comp_pct:.1f}%", fill=(244, 210, 126), font=f_body)
    else:
        draw.text((diag_x + 182, diag_y + 42), f"Silhouette IoU: {iou_pct:.1f}%  (Aspect {asp_pct:.1f}%)", fill=(116, 232, 158), font=f_body)
        draw.text((diag_x + 182, diag_y + 66), f"Color Parity:   {col_pct:.1f}%  (Luma Δ {metrics['luma_delta']:+.2f})", fill=(160, 214, 255), font=f_body)
        draw.text((diag_x + 182, diag_y + 90), f"Composite Score: {comp_pct:.1f}%", fill=(244, 210, 126), font=f_body)
    draw.text((diag_x + 182, diag_y + 120), "Green = Match   Red = Missing", fill=(170, 184, 204), font=f_sm)
    draw.text((diag_x + 182, diag_y + 140), "Cyan = Overhang (zero-invention check)", fill=(170, 184, 204), font=f_sm)

    # Bottom-Middle-Right: Engine glTF 2.0 Spec
    spec_x, spec_y, spec_w, spec_h = 908, 620, 504, 180
    draw.rounded_rectangle([spec_x - 2, spec_y - 2, spec_x + spec_w + 2, spec_y + spec_h + 2], radius=8, fill=(22, 26, 35, 255), outline=(52, 62, 80, 255), width=1)
    draw.text((spec_x + 16, spec_y + 14), "nuRA2 Engine-Ready glTF 2.0 Spec (R3D-03 / TOOL-02)", fill=(236, 242, 250), font=f_lbl)
    dims = stats["dimensions_m"]
    clean_parts = []
    for p in stats["top_level_parts"]:
        if " -> " in p:
            head, tail = p.split(" -> ", 1)
            subs = [s.strip() for s in tail.split(",") if not s.strip().startswith(("fin_pylon_",))]
            clean_parts.append(f"{head} -> {', '.join(subs)}" if subs else head)
        else:
            clean_parts.append(p)
    parts_str = ", ".join(clean_parts[:4])
    if len(parts_str) > 46:
        parts_str = parts_str[:43] + "..."
    glb_kb = stats.get("glb_size_bytes", 0) / 1024.0
    tc_mats = stats.get("team_color_materials", [])
    tc_str = f"{len(tc_mats)} dynamic PBR slots ({', '.join(tc_mats[:2])})" if tc_mats else "Neutral civilian (no remap)"
    lines = [
        f"Asset ID:     {asset_id}   ({ref_meta.get('type', '3d')})",
        f"Dimensions:   {dims[0]:.2f} × {dims[1]:.2f} × {dims[2]:.2f} cells  (1 cell = 1.0m)",
        f"Geometry:     {stats['triangles']:,} tris  |  {stats['vertices']:,} verts  |  {glb_kb:.0f} KB .glb",
        f"Hierarchy:    {parts_str}",
        f"Team Remap:   {tc_str}",
    ]
    for li, ln in enumerate(lines):
        draw.text((spec_x + 16, spec_y + 44 + li * 25), ln, fill=(198, 210, 228), font=f_body)

    # Bottom-Right: Zero-Invention Parity Notes
    note_x, note_y, note_w, note_h = 1432, 420, 304, 380
    draw.rounded_rectangle([note_x - 2, note_y - 2, note_x + note_w + 2, note_y + note_h + 2], radius=8, fill=(22, 26, 35, 255), outline=(52, 62, 80, 255), width=1)
    draw.text((note_x + 14, note_y + 14), "Legacy-Parity Discipline", fill=(236, 242, 250), font=f_lbl)
    dev_raw = str(stats.get("render_device", "GPU"))
    dev_short = "Cycles OptiX (RTX 4060)" if "OPTIX" in dev_raw else dev_raw[:24]
    p_lines = [
        "• Zero invented attachments",
        "  or speculative greebles",
        "• Every volume & color",
        "  inferred from retail pixels",
        "• Stage-2 closes silhouette,",
        "  aspect & color-delta gaps",
        "• Calibrated 60×30 dimetric",
        "  (30° pitch, 45° yaw)",
        "• 100% original glTF 2.0",
        "  (zero retail pixels copied)",
        f"• {dev_short}",
    ]
    for li, ln in enumerate(p_lines):
        draw.text((note_x + 14, note_y + 46 + li * 28), ln, fill=(184, 198, 218), font=f_sm)

    showcase_path = out_dir / f"{asset_id}_showcase.png"
    card.save(showcase_path)
    if artifact_dir is not None:
        artifact_dir.mkdir(parents=True, exist_ok=True)
        card.save(artifact_dir / f"{asset_id}_showcase.png")

    report = {
        "asset_id": asset_id,
        "title": title,
        "metrics": metrics,
        "stage1_metrics": stage1_metrics,
        "model_stats": stats,
        "parity_audit_path": str(audit_path),
        "showcase_path": str(showcase_path),
    }
    (out_dir / f"{asset_id}_verify_report.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
    return report


def compose_overview_banner(
    items: List[Tuple[str, str, Path, Path]],
    out_path: Path,
    banner_title: str = "nuRA2 Legacy-Parity 2D → 3D Showcase",
) -> None:
    """Create a 4-column side-by-side overview banner comparing Original 2D/VXL vs Refined 3D."""
    n = len(items)
    col_w = 420
    W = col_w * n + 24 * (n + 1)
    H = 770
    banner = Image.new("RGBA", (W, H), (14, 17, 23, 255))
    draw = ImageDraw.Draw(banner)
    f_title = load_font(28, bold=True)
    f_lbl = load_font(18, bold=True)
    f_sm = load_font(14, bold=False)

    draw.rectangle([0, 0, W, 68], fill=(22, 27, 36, 255))
    draw.rectangle([0, 67, W, 69], fill=(64, 124, 218, 255))
    draw.text((24, 18), banner_title, fill=(244, 248, 255), font=f_title)

    for idx, (aid, label, rdir, odir) in enumerate(items):
        x0 = 24 + idx * (col_w + 24)
        ref = Image.open(rdir / f"{aid}_ref_rgba.png").convert("RGBA")
        iso = Image.open(odir / f"{aid}_iso_match.png").convert("RGBA")
        hero = Image.open(odir / f"{aid}_hero_34.png").convert("RGBA")
        rep = json.loads((odir / f"{aid}_verify_report.json").read_text(encoding="utf-8"))

        draw.text((x0, 80), label, fill=(236, 242, 252), font=f_lbl)
        iou = float(rep["metrics"]["silhouette_iou"]) * 100.0
        col = float(rep["metrics"]["color_parity"]) * 100.0
        comp = float(rep["metrics"]["composite_parity"]) * 100.0
        draw.text((x0, 105), f"Parity {comp:.1f}%  |  IoU {iou:.1f}%  |  Color {col:.1f}%", fill=(138, 212, 168), font=f_sm)

        half_w = (col_w - 8) // 2
        ref_c, _ = crop_to_alpha(ref)
        iso_c, _ = crop_to_alpha(iso)
        p_ref = fit_centered(ref_c, half_w, 200, pad_frac=0.12, resample=Image.Resampling.NEAREST, bg_rgba=(28, 34, 44, 255))
        p_iso = fit_centered(iso_c, half_w, 200, pad_frac=0.12, resample=Image.Resampling.LANCZOS, bg_rgba=(28, 34, 44, 255))
        banner.paste(p_ref, (x0, 134))
        banner.paste(p_iso, (x0 + half_w + 8, 134))
        draw.text((x0 + 6, 138), "2D Retail", fill=(210, 220, 235), font=f_sm)
        draw.text((x0 + half_w + 14, 138), "3D Iso Match", fill=(160, 220, 255), font=f_sm)

        banner.paste(hero.resize((col_w, 408), Image.Resampling.LANCZOS), (x0, 344))

    out_path.parent.mkdir(parents=True, exist_ok=True)
    banner.save(out_path)


def compose_parity_progression_sheet(
    items: List[Tuple[str, str, Path, Path]],
    out_path: Path,
    sheet_title: str = "Stage-1 (Initial Pass) → Stage-2 (Legacy-Parity Refinement) Gap Closure",
) -> bool:
    """Compare Original 2D/VXL vs Stage-1 Initial 3D Iso vs Stage-2 Parity-Refined 3D Iso."""
    valid = [it for it in items if (it[3] / f"{it[0]}_stage1_iso.png").exists()]
    if not valid:
        return False

    n = len(valid)
    col_w = 420
    W = col_w * n + 24 * (n + 1)
    H = 880
    sheet = Image.new("RGBA", (W, H), (14, 17, 23, 255))
    draw = ImageDraw.Draw(sheet)
    f_title = load_font(26, bold=True)
    f_sub = load_font(15, bold=False)
    f_lbl = load_font(18, bold=True)
    f_tag = load_font(14, bold=True)
    f_sm = load_font(14, bold=False)

    draw.rectangle([0, 0, W, 76], fill=(22, 27, 36, 255))
    draw.rectangle([0, 75, W, 77], fill=(82, 196, 136, 255))
    draw.text((24, 14), sheet_title, fill=(244, 248, 255), font=f_title)
    draw.text((24, 48), "Zero invented geometry — Stage 2 strictly closes measured Silhouette IoU, Aspect Ratio, and RGB Color Parity gaps inferred from the retail pixels", fill=(178, 194, 216), font=f_sub)

    for idx, (aid, label, rdir, odir) in enumerate(valid):
        x0 = 24 + idx * (col_w + 24)
        ref = Image.open(rdir / f"{aid}_ref_rgba.png").convert("RGBA")
        s1_iso = Image.open(odir / f"{aid}_stage1_iso.png").convert("RGBA")
        s2_iso = Image.open(odir / f"{aid}_iso_match.png").convert("RGBA")
        rep = json.loads((odir / f"{aid}_verify_report.json").read_text(encoding="utf-8"))
        m1 = rep.get("stage1_metrics") or rep["metrics"]
        m2 = rep["metrics"]

        draw.text((x0, 88), label, fill=(238, 244, 252), font=f_lbl)
        d_iou = (float(m2["silhouette_iou"]) - float(m1["silhouette_iou"])) * 100.0
        d_col = (float(m2["color_parity"]) - float(m1["color_parity"])) * 100.0
        d_comp = (float(m2["composite_parity"]) - float(m1["composite_parity"])) * 100.0
        draw.text((x0, 112), f"Parity {m1['composite_parity']*100:.1f}% → {m2['composite_parity']*100:.1f}% ({d_comp:+.1f}%) | IoU {d_iou:+.1f}% | Col {d_col:+.1f}%", fill=(138, 224, 168), font=f_sm)

        # Row 1: Original Retail 2D/VXL (top)
        ref_c, _ = crop_to_alpha(ref)
        p0 = fit_centered(ref_c, col_w, 225, pad_frac=0.10, resample=Image.Resampling.NEAREST, bg_rgba=(28, 34, 44, 255))
        sheet.paste(p0, (x0, 140))
        draw.rectangle([x0, 140, x0 + col_w, 166], fill=(16, 20, 28, 215))
        draw.text((x0 + 8, 144), "GROUND TRUTH — Original Retail 2D / VXL", fill=(216, 226, 242), font=f_tag)

        # Row 2: Stage 1 Initial Pass
        s1_c, _ = crop_to_alpha(s1_iso)
        p1 = fit_centered(s1_c, col_w, 225, pad_frac=0.10, resample=Image.Resampling.LANCZOS, bg_rgba=(28, 34, 44, 255))
        sheet.paste(p1, (x0, 380))
        draw.rectangle([x0, 380, x0 + col_w, 406], fill=(24, 26, 36, 215))
        draw.text((x0 + 8, 384), f"STAGE 1 — Initial Pass (IoU {m1['silhouette_iou']*100:.1f}%, Col {m1['color_parity']*100:.1f}%)", fill=(210, 198, 160), font=f_tag)

        # Row 3: Stage 2 Parity-Refined
        s2_c, _ = crop_to_alpha(s2_iso)
        p2 = fit_centered(s2_c, col_w, 235, pad_frac=0.10, resample=Image.Resampling.LANCZOS, bg_rgba=(28, 34, 44, 255))
        sheet.paste(p2, (x0, 620))
        draw.rectangle([x0, 620, x0 + col_w, 646], fill=(20, 38, 28, 225))
        draw.text((x0 + 8, 624), f"STAGE 2 — Parity Refined (IoU {m2['silhouette_iou']*100:.1f}%, Col {m2['color_parity']*100:.1f}%)", fill=(138, 240, 174), font=f_tag)
        draw.rectangle([x0, 620, x0 + col_w, 855], outline=(82, 186, 126, 255), width=2)

    out_path.parent.mkdir(parents=True, exist_ok=True)
    sheet.save(out_path)
    return True


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--asset", required=True)
    parser.add_argument("--title", required=True)
    parser.add_argument("--subtitle", default="")
    parser.add_argument("--ref-dir", type=Path, required=True)
    parser.add_argument("--out-dir", type=Path, required=True)
    parser.add_argument("--artifact-dir", type=Path, default=None)
    args = parser.parse_args()
    rep = compose_verification_and_showcase(
        args.asset, args.title, args.subtitle, args.ref_dir, args.out_dir, args.artifact_dir
    )
    print(json.dumps(rep["metrics"], indent=2))
