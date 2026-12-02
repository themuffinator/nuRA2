"""
nuRA2 2D-to-3D Pipeline — Shared Blender 4.5 (bpy) Authoring, PBR, Camera, & Export Library.

Conventions (strictly aligned with nuRA2 architecture-3d.md / R3D-03 / TOOL-02):
  - Units: 1.0 Blender unit = 1.0 RA2 cell (1024 WDist; 60x30 px isometric diamond)
  - Axes (Blender Z-up):
      +X : Front-Right (South-East) / Unit Forward (Nose)
      -Y : Front-Left  (South-West) / Unit Right flank
      +Y : Back-Right  (North-East) / Unit Left flank
      -X : Back-Left   (North-West) / Unit Rear
      +Z : Up (Z = 0.0 is ground plane)
  - Classic RA2 Isometric Camera:
      Orthographic camera at (+D, -D, D * sqrt(2) * tan(30 deg)) looking at target,
      producing exact 2:1 dimetric projection (60x30 diamond cells, CameraPitch ~30 deg).
"""

from __future__ import annotations

import json
import math
import random
from pathlib import Path
from typing import Dict, Iterable, List, Optional, Sequence, Tuple

import bmesh
import bpy
from mathutils import Euler, Matrix, Vector

from projection import (
    DIMETRIC_PITCH_DEG,
    UNIT_8_YAWS_DEG,
    blender_locked_shp_camera_spec,
    ra2_sun_direction_world,
)

# ---------------------------------------------------------------------------
# Color palettes & Faction Team-Color Swatches (linear-ready sRGB tuples)
# ---------------------------------------------------------------------------
TEAM_COLORS_SRGB: Dict[str, Tuple[float, float, float]] = {
    "allied_blue": (0.12, 0.34, 0.80),
    "soviet_red": (0.68, 0.10, 0.09),
    "gold": (0.86, 0.66, 0.14),
    "yuri_purple": (0.50, 0.14, 0.76),
    "brick_red": (0.58, 0.10, 0.09),   # Unremapped unittem.pal indices 16..31 (neutral civilian shutters/trim)
    "neutral_white": (0.78, 0.78, 0.76),
}


def srgb_to_linear(c: float) -> float:
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


def rgb_lin(r: float, g: float, b: float, a: float = 1.0) -> Tuple[float, float, float, float]:
    return (srgb_to_linear(r), srgb_to_linear(g), srgb_to_linear(b), a)


# ---------------------------------------------------------------------------
# Scene initialization & Cycles RTX GPU setup
# ---------------------------------------------------------------------------

def reset_scene() -> None:
    """Wipe scene cleanly for deterministic headless generation."""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 1.0


def configure_render_engine(
    samples: int = 48,
    res_x: int = 768,
    res_y: int = 768,
    transparent: bool = True,
    use_gpu: bool = True,
) -> str:
    """Configure Cycles (OptiX/CUDA GPU on RTX if available, fallback CPU) with denoising."""
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = samples
    scene.cycles.use_adaptive_sampling = True
    scene.cycles.adaptive_threshold = 0.02
    scene.cycles.use_denoising = True
    scene.cycles.max_bounces = 6
    scene.cycles.diffuse_bounces = 3
    scene.cycles.glossy_bounces = 3
    scene.cycles.transmission_bounces = 4
    scene.cycles.transparent_max_bounces = 4

    device_used = "CPU"
    if use_gpu:
        try:
            prefs = bpy.context.preferences.addons["cycles"].preferences
            for backend in ("OPTIX", "CUDA"):
                prefs.compute_device_type = backend
                prefs.refresh_devices()
                gpu_devs = [d for d in prefs.devices if d.type == backend]
                if gpu_devs:
                    for d in prefs.devices:
                        d.use = (d.type == backend)
                    scene.cycles.device = "GPU"
                    device_used = f"GPU:{backend} ({gpu_devs[0].name})"
                    break
            else:
                scene.cycles.device = "CPU"
        except Exception:
            scene.cycles.device = "CPU"
    else:
        scene.cycles.device = "CPU"

    scene.render.resolution_x = res_x
    scene.render.resolution_y = res_y
    scene.render.resolution_percentage = 100
    scene.render.film_transparent = transparent
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA" if transparent else "RGB"
    scene.view_settings.view_transform = "AgX"
    try:
        scene.view_settings.look = "AgX - Medium High Contrast"
    except Exception:
        scene.view_settings.look = "None"
    scene.view_settings.exposure = 0.15
    return device_used


# ---------------------------------------------------------------------------
# PBR Material Library (Procedural detail + glTF-safe metadata)
# ---------------------------------------------------------------------------

def make_pbr_material(
    name: str,
    base_srgb: Tuple[float, float, float],
    metallic: float = 0.0,
    roughness: float = 0.5,
    bump_strength: float = 0.06,
    bump_scale: float = 45.0,
    ao_darkening: float = 0.35,
    coat_weight: float = 0.0,
    emission_srgb: Optional[Tuple[float, float, float]] = None,
    emission_strength: float = 0.0,
    is_team_color: bool = False,
    team_shade: float = 1.0,
) -> bpy.types.Material:
    """Create a procedural PBR material with AO crevice shading and micro-surface grain."""
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name=name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()

    out = nt.nodes.new("ShaderNodeOutputMaterial")
    out.location = (600, 0)

    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.location = (260, 0)
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

    # Store clean linear base values for glTF export & dynamic team recoloring
    lin_col = rgb_lin(
        min(1.0, base_srgb[0] * team_shade),
        min(1.0, base_srgb[1] * team_shade),
        min(1.0, base_srgb[2] * team_shade),
    )
    mat["nura2_base_srgb"] = list(base_srgb)
    mat["nura2_metallic"] = float(metallic)
    mat["nura2_roughness"] = float(roughness)
    mat["nura2_team_color"] = bool(is_team_color)
    mat["nura2_team_shade"] = float(team_shade)
    if emission_srgb is not None:
        mat["nura2_emission_srgb"] = list(emission_srgb)
        mat["nura2_emission_strength"] = float(emission_strength)

    # Set direct socket defaults as fallback
    bsdf.inputs["Base Color"].default_value = lin_col
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    if "Coat Weight" in bsdf.inputs:
        bsdf.inputs["Coat Weight"].default_value = coat_weight
    if emission_srgb is not None and emission_strength > 0.0:
        bsdf.inputs["Emission Color"].default_value = rgb_lin(*emission_srgb)
        bsdf.inputs["Emission Strength"].default_value = emission_strength

    # Procedural weathering: Object coords -> Noise -> subtle color/roughness variation + bump
    tex_coord = nt.nodes.new("ShaderNodeTexCoord")
    tex_coord.location = (-700, -100)

    noise = nt.nodes.new("ShaderNodeTexNoise")
    noise.location = (-460, -120)
    noise.inputs["Scale"].default_value = bump_scale
    noise.inputs["Detail"].default_value = 6.0
    noise.inputs["Roughness"].default_value = 0.6
    nt.links.new(tex_coord.outputs["Object"], noise.inputs["Vector"])

    # AO crevice darkening for crisp architectural & armor panel readability
    ao = nt.nodes.new("ShaderNodeAmbientOcclusion")
    ao.location = (-460, 180)
    ao.samples = 8
    ao.inputs["Distance"].default_value = 0.18
    ao.inputs["Color"].default_value = lin_col

    dark_col = (
        lin_col[0] * (1.0 - ao_darkening),
        lin_col[1] * (1.0 - ao_darkening),
        lin_col[2] * (1.0 - ao_darkening),
        1.0,
    )

    mix_ao = nt.nodes.new("ShaderNodeMix")
    mix_ao.name = "TeamAO_Mix"
    mix_ao.data_type = "RGBA"
    mix_ao.location = (-160, 180)
    mix_ao.inputs["A"].default_value = dark_col
    mix_ao.inputs["B"].default_value = lin_col
    nt.links.new(ao.outputs["AO"], mix_ao.inputs["Factor"])

    # Subtle macro mottling so flat armor plates feel hand-painted & physically rich
    mix_grime = nt.nodes.new("ShaderNodeMix")
    mix_grime.data_type = "RGBA"
    mix_grime.blend_type = "MULTIPLY"
    mix_grime.location = (40, 180)
    mix_grime.inputs["Factor"].default_value = 0.14
    nt.links.new(mix_ao.outputs["Result"], mix_grime.inputs["A"])
    nt.links.new(noise.outputs["Fac"], mix_grime.inputs["B"])
    nt.links.new(mix_grime.outputs["Result"], bsdf.inputs["Base Color"])

    # Roughness micro-variation
    map_r = nt.nodes.new("ShaderNodeMapRange")
    map_r.location = (-160, -40)
    map_r.inputs["From Min"].default_value = 0.25
    map_r.inputs["From Max"].default_value = 0.75
    map_r.inputs["To Min"].default_value = max(0.04, roughness - 0.08)
    map_r.inputs["To Max"].default_value = min(0.98, roughness + 0.10)
    nt.links.new(noise.outputs["Fac"], map_r.inputs["Value"])
    nt.links.new(map_r.outputs["Result"], bsdf.inputs["Roughness"])

    if bump_strength > 0.0:
        bump = nt.nodes.new("ShaderNodeBump")
        bump.location = (40, -180)
        bump.inputs["Strength"].default_value = bump_strength
        bump.inputs["Distance"].default_value = 0.008
        nt.links.new(noise.outputs["Fac"], bump.inputs["Height"])
        nt.links.new(bump.outputs["Normal"], bsdf.inputs["Normal"])

    return mat


def make_mottled_material(
    name: str,
    col_a: Tuple[float, float, float],
    col_b: Tuple[float, float, float],
    col_c: Tuple[float, float, float],
    scale: float = 16.0,
    roughness: float = 0.86,
    bump_strength: float = 0.28,
) -> bpy.types.Material:
    """Create a multi-tone mottled weathered stone or shingle roof PBR material (zero external images)."""
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name=name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

    # glTF scalar fallback = mid-tone col_b
    mat["nura2_base_srgb"] = list(col_b)
    mat["nura2_metallic"] = 0.02
    mat["nura2_roughness"] = float(roughness)
    mat["nura2_team_color"] = False
    mat["nura2_team_shade"] = 1.0

    tc = nt.nodes.new("ShaderNodeTexCoord")
    vor = nt.nodes.new("ShaderNodeTexVoronoi")
    vor.inputs["Scale"].default_value = scale
    vor.inputs["Randomness"].default_value = 0.85
    nt.links.new(tc.outputs["Object"], vor.inputs["Vector"])

    noise = nt.nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = scale * 1.4
    noise.inputs["Detail"].default_value = 8.0
    nt.links.new(tc.outputs["Object"], noise.inputs["Vector"])

    mix_f = nt.nodes.new("ShaderNodeMath")
    mix_f.operation = "MULTIPLY_ADD"
    mix_f.inputs[1].default_value = 0.55
    nt.links.new(vor.outputs["Color"], mix_f.inputs[0])
    nt.links.new(noise.outputs["Fac"], mix_f.inputs[2])

    ramp = nt.nodes.new("ShaderNodeValToRGB")
    ramp.color_ramp.elements[0].position = 0.22
    ramp.color_ramp.elements[0].color = rgb_lin(*col_a)
    e_mid = ramp.color_ramp.elements.new(0.54)
    e_mid.color = rgb_lin(*col_b)
    ramp.color_ramp.elements[-1].position = 0.86
    ramp.color_ramp.elements[-1].color = rgb_lin(*col_c)
    nt.links.new(mix_f.outputs["Value"], ramp.inputs["Fac"])

    ao = nt.nodes.new("ShaderNodeAmbientOcclusion")
    ao.samples = 8
    ao.inputs["Distance"].default_value = 0.20
    mix_ao = nt.nodes.new("ShaderNodeMix")
    mix_ao.data_type = "RGBA"
    mix_ao.blend_type = "MULTIPLY"
    mix_ao.inputs["Factor"].default_value = 0.45
    nt.links.new(ramp.outputs["Color"], mix_ao.inputs["A"])
    nt.links.new(ao.outputs["AO"], mix_ao.inputs["B"])
    nt.links.new(mix_ao.outputs["Result"], bsdf.inputs["Base Color"])

    bsdf.inputs["Roughness"].default_value = roughness
    bump = nt.nodes.new("ShaderNodeBump")
    bump.inputs["Strength"].default_value = bump_strength
    bump.inputs["Distance"].default_value = 0.012
    nt.links.new(noise.outputs["Fac"], bump.inputs["Height"])
    nt.links.new(bump.outputs["Normal"], bsdf.inputs["Normal"])
    return mat


def create_material_library(team_color_name: str = "allied_blue") -> Dict[str, bpy.types.Material]:
    """Build Westwood-calibrated nuRA2 PBR material palette (military + civilian)."""
    tc = TEAM_COLORS_SRGB[team_color_name]
    return {
        # Dynamic player team-color slots (explicitly tagged for nuRA2 R3D-03 indices 16..31)
        "team": make_pbr_material(
            "TeamColor_Primary", tc, metallic=0.18, roughness=0.42,
            bump_strength=0.04, ao_darkening=0.34, coat_weight=0.12,
            is_team_color=True, team_shade=1.0,
        ),
        "team_dark": make_pbr_material(
            "TeamColor_Dark", tc, metallic=0.20, roughness=0.48,
            bump_strength=0.05, ao_darkening=0.36, coat_weight=0.08,
            is_team_color=True, team_shade=0.68,
        ),
        "team_bright": make_pbr_material(
            "TeamColor_Trim", tc, metallic=0.24, roughness=0.34,
            bump_strength=0.03, ao_darkening=0.22, coat_weight=0.24,
            is_team_color=True, team_shade=1.12,
        ),
        # Allied slate-lavender steel armor (calibrated directly to gtnk.vxl & ggpowr.shp)
        "allied_armor": make_pbr_material(
            "Allied_Armor_Steel", (0.44, 0.46, 0.58), metallic=0.38, roughness=0.42,
            bump_strength=0.05, bump_scale=55.0, ao_darkening=0.38,
        ),
        "allied_armor_light": make_pbr_material(
            "Allied_Armor_Light", (0.56, 0.58, 0.69), metallic=0.34, roughness=0.38,
            bump_strength=0.04, bump_scale=60.0, ao_darkening=0.34,
        ),
        "allied_armor_dark": make_pbr_material(
            "Allied_Armor_Dark", (0.28, 0.29, 0.38), metallic=0.46, roughness=0.46,
            bump_strength=0.06, bump_scale=50.0, ao_darkening=0.42,
        ),
        # Soviet warm military olive-tan armor (calibrated directly to mtnk.vxl)
        "soviet_olive": make_pbr_material(
            "Soviet_Armor_Olive", (0.44, 0.43, 0.32), metallic=0.20, roughness=0.52,
            bump_strength=0.06, bump_scale=48.0, ao_darkening=0.40,
        ),
        "soviet_olive_light": make_pbr_material(
            "Soviet_Armor_OliveLight", (0.56, 0.55, 0.43), metallic=0.18, roughness=0.48,
            bump_strength=0.05, bump_scale=52.0, ao_darkening=0.36,
        ),
        "soviet_olive_dark": make_pbr_material(
            "Soviet_Armor_OliveDark", (0.29, 0.29, 0.22), metallic=0.28, roughness=0.56,
            bump_strength=0.07, bump_scale=45.0, ao_darkening=0.44,
        ),
        # Shared architectural & industrial materials
        "concrete": make_pbr_material(
            "Industrial_Concrete", (0.46, 0.44, 0.35), metallic=0.02, roughness=0.86,
            bump_strength=0.14, bump_scale=35.0, ao_darkening=0.42,
        ),
        "concrete_dark": make_pbr_material(
            "Industrial_ConcreteDark", (0.31, 0.30, 0.25), metallic=0.04, roughness=0.88,
            bump_strength=0.14, bump_scale=35.0, ao_darkening=0.45,
        ),
        "steel_brushed": make_pbr_material(
            "Metal_BrushedSteel", (0.66, 0.68, 0.72), metallic=0.78, roughness=0.32,
            bump_strength=0.04, bump_scale=80.0, ao_darkening=0.28,
        ),
        "chrome": make_pbr_material(
            "Metal_ChromeEmitter", (0.86, 0.89, 0.96), metallic=0.96, roughness=0.11,
            bump_strength=0.01, bump_scale=120.0, ao_darkening=0.14, coat_weight=0.45,
        ),
        "gunmetal": make_pbr_material(
            "Metal_Gunmetal", (0.23, 0.24, 0.26), metallic=0.62, roughness=0.42,
            bump_strength=0.05, bump_scale=70.0, ao_darkening=0.36,
        ),
        "bronze": make_pbr_material(
            "Metal_BronzeConduit", (0.46, 0.31, 0.18), metallic=0.72, roughness=0.40,
            bump_strength=0.05, bump_scale=65.0, ao_darkening=0.38,
        ),
        "copper": make_pbr_material(
            "Metal_CopperCoil", (0.70, 0.42, 0.22), metallic=0.85, roughness=0.28,
            bump_strength=0.03, bump_scale=90.0, ao_darkening=0.26,
        ),
        "rubber": make_pbr_material(
            "Tracks_RubberSteel", (0.12, 0.12, 0.13), metallic=0.14, roughness=0.78,
            bump_strength=0.10, bump_scale=90.0, ao_darkening=0.42,
        ),
        "vent_dark": make_pbr_material(
            "Recess_DarkGrille", (0.07, 0.075, 0.085), metallic=0.30, roughness=0.68,
            bump_strength=0.02, ao_darkening=0.20,
        ),
        "ceramic_dark": make_pbr_material(
            "Insulator_Ceramic", (0.20, 0.21, 0.24), metallic=0.22, roughness=0.34,
            bump_strength=0.02, ao_darkening=0.30, coat_weight=0.4,
        ),
        # Authentic Westwood RA2 emissives (Power Plant violet-blue + golden crucible, Tesla arcs)
        "glow_power_blue": make_pbr_material(
            "Emissive_PowerColumn", (0.36, 0.36, 0.88), metallic=0.28, roughness=0.24,
            bump_strength=0.03, ao_darkening=0.15, coat_weight=0.55,
            emission_srgb=(0.38, 0.38, 0.94), emission_strength=1.35,
        ),
        "glow_crucible_gold": make_pbr_material(
            "Emissive_CrucibleGold", (0.92, 0.42, 0.06), metallic=0.22, roughness=0.24,
            bump_strength=0.04, ao_darkening=0.18,
            emission_srgb=(0.98, 0.46, 0.05), emission_strength=1.75,
        ),
        "glow_tesla_arc": make_pbr_material(
            "Emissive_TeslaArc", (0.52, 0.66, 1.00), metallic=0.0, roughness=0.10,
            bump_strength=0.0, ao_darkening=0.0,
            emission_srgb=(0.48, 0.64, 1.00), emission_strength=6.5,
        ),
        "glow_tesla_core": make_pbr_material(
            "Emissive_TeslaGlow", (0.48, 0.62, 0.98), metallic=0.35, roughness=0.18,
            bump_strength=0.0, ao_darkening=0.0,
            emission_srgb=(0.46, 0.62, 1.00), emission_strength=2.2,
        ),
        "glow_amber": make_pbr_material(
            "Emissive_HeadlightWarm", (0.92, 0.82, 0.42), metallic=0.05, roughness=0.18,
            bump_strength=0.0, ao_darkening=0.0,
            emission_srgb=(0.95, 0.85, 0.45), emission_strength=1.4,
        ),
        # Civilian Building Materials (calibrated directly to cthse01.shp & cgwt01.shp)
        "civ_stone_wall": make_mottled_material(
            "Civ_WeatheredStone", (0.34, 0.34, 0.30), (0.50, 0.49, 0.43), (0.66, 0.64, 0.56),
            scale=18.0, roughness=0.88, bump_strength=0.30,
        ),
        "civ_stone_dark": make_mottled_material(
            "Civ_StoneShadow", (0.26, 0.26, 0.22), (0.38, 0.37, 0.32), (0.50, 0.49, 0.42),
            scale=18.0, roughness=0.90, bump_strength=0.28,
        ),
        "civ_roof_shingle": make_mottled_material(
            "Civ_SlateShingleRoof", (0.46, 0.44, 0.36), (0.68, 0.65, 0.54), (0.86, 0.83, 0.72),
            scale=24.0, roughness=0.84, bump_strength=0.32,
        ),
        "civ_brick_chimney": make_pbr_material(
            "Civ_BrickChimney", (0.44, 0.37, 0.32), metallic=0.0, roughness=0.86,
            bump_strength=0.22, bump_scale=44.0, ao_darkening=0.42,
        ),
        "civ_window_dark": make_pbr_material(
            "Civ_WindowGlassDark", (0.10, 0.11, 0.13), metallic=0.12, roughness=0.22,
            bump_strength=0.01, ao_darkening=0.20, coat_weight=0.30,
        ),
        "civ_window_frame": make_pbr_material(
            "Civ_WindowTrimLight", (0.76, 0.75, 0.70), metallic=0.02, roughness=0.65,
            bump_strength=0.04, ao_darkening=0.28,
        ),
        "wt_rust_steel": make_pbr_material(
            "Civ_RustedTrestleSteel", (0.56, 0.30, 0.18), metallic=0.42, roughness=0.68,
            bump_strength=0.16, bump_scale=42.0, ao_darkening=0.38,
        ),
        "wt_rust_bright": make_pbr_material(
            "Civ_RustHighlight", (0.78, 0.48, 0.22), metallic=0.28, roughness=0.68,
            bump_strength=0.14, bump_scale=45.0, ao_darkening=0.32,
        ),
        "wt_tank_body": make_pbr_material(
            "Civ_WaterTankWall", (0.54, 0.52, 0.40), metallic=0.24, roughness=0.66,
            bump_strength=0.16, bump_scale=38.0, ao_darkening=0.36,
        ),
        "wt_catwalk": make_pbr_material(
            "Civ_TankCatwalk", (0.76, 0.65, 0.60), metallic=0.18, roughness=0.70,
            bump_strength=0.12, bump_scale=50.0, ao_darkening=0.30,
        ),
        "wt_roof_gold": make_pbr_material(
            "Civ_WaterTankRoof", (0.94, 0.74, 0.36), metallic=0.18, roughness=0.52,
            bump_strength=0.10, bump_scale=32.0, ao_darkening=0.22,
        ),
        # Civilian Vehicle Materials (calibrated directly to bus.vxl & cop.vxl)
        "bus_yellow": make_pbr_material(
            "Civ_SchoolBusYellow", (0.83, 0.65, 0.20), metallic=0.12, roughness=0.40,
            bump_strength=0.03, bump_scale=65.0, ao_darkening=0.30, coat_weight=0.22,
        ),
        "bus_yellow_dark": make_pbr_material(
            "Civ_SchoolBusYellowDark", (0.62, 0.48, 0.15), metallic=0.14, roughness=0.46,
            bump_strength=0.04, bump_scale=65.0, ao_darkening=0.34,
        ),
        "auto_glass": make_pbr_material(
            "Civ_AutomotiveGlass", (0.11, 0.12, 0.13), metallic=0.08, roughness=0.28,
            bump_strength=0.0, ao_darkening=0.15, coat_weight=0.18,
        ),
        "auto_glass_tinted": make_pbr_material(
            "Civ_BusWindowGlass", (0.16, 0.17, 0.14), metallic=0.08, roughness=0.26,
            bump_strength=0.01, ao_darkening=0.20, coat_weight=0.22,
        ),
        "cop_black": make_pbr_material(
            "Civ_PoliceBlack", (0.13, 0.13, 0.14), metallic=0.16, roughness=0.36,
            bump_strength=0.02, bump_scale=80.0, ao_darkening=0.24, coat_weight=0.28,
        ),
        "cop_white": make_pbr_material(
            "Civ_PoliceWhite", (0.90, 0.91, 0.93), metallic=0.06, roughness=0.34,
            bump_strength=0.02, bump_scale=80.0, ao_darkening=0.20, coat_weight=0.28,
        ),
        "cop_trim_blue": make_pbr_material(
            "Civ_PoliceTrimBlue", (0.34, 0.42, 0.76), metallic=0.18, roughness=0.36,
            bump_strength=0.02, ao_darkening=0.20,
        ),
        "cop_light_red": make_pbr_material(
            "Emissive_PoliceRed", (0.92, 0.04, 0.04), metallic=0.02, roughness=0.18,
            bump_strength=0.0, ao_darkening=0.0, coat_weight=0.6,
            emission_srgb=(0.95, 0.04, 0.04), emission_strength=0.75,
        ),
        "cop_light_blue": make_pbr_material(
            "Emissive_PoliceBlue", (0.04, 0.10, 0.94), metallic=0.02, roughness=0.18,
            bump_strength=0.0, ao_darkening=0.0, coat_weight=0.6,
            emission_srgb=(0.05, 0.12, 0.96), emission_strength=0.75,
        ),
        "taillight_red": make_pbr_material(
            "Civ_TaillightRed", (0.68, 0.08, 0.06), metallic=0.10, roughness=0.20,
            bump_strength=0.0, ao_darkening=0.15, coat_weight=0.6,
            emission_srgb=(0.75, 0.08, 0.05), emission_strength=0.6,
        ),
        "plate_green": make_pbr_material(
            "Civ_LicensePlate", (0.68, 0.78, 0.68), metallic=0.10, roughness=0.42,
            bump_strength=0.02, ao_darkening=0.20,
        ),
        "wheel_hub": make_pbr_material(
            "Civ_WheelHubGrey", (0.48, 0.50, 0.52), metallic=0.55, roughness=0.36,
            bump_strength=0.04, ao_darkening=0.32,
        ),
    }


def apply_team_color(mats: Dict[str, bpy.types.Material], team_color_name: str) -> None:
    """Dynamically recolor all TeamColor-tagged materials (proves runtime faction remapping)."""
    tc = TEAM_COLORS_SRGB[team_color_name]
    for mat in mats.values():
        if not mat.get("nura2_team_color", False):
            continue
        shade = float(mat.get("nura2_team_shade", 1.0))
        lin_col = rgb_lin(
            min(1.0, tc[0] * shade),
            min(1.0, tc[1] * shade),
            min(1.0, tc[2] * shade),
        )
        mat["nura2_base_srgb"] = list(tc)
        nt = mat.node_tree
        for node in nt.nodes:
            if node.type == "BSDF_PRINCIPLED":
                node.inputs["Base Color"].default_value = lin_col
            elif node.type == "AMBIENT_OCCLUSION":
                node.inputs["Color"].default_value = lin_col
            elif node.name == "TeamAO_Mix":
                ao_d = 0.64
                node.inputs["A"].default_value = (
                    lin_col[0] * (1.0 - ao_d),
                    lin_col[1] * (1.0 - ao_d),
                    lin_col[2] * (1.0 - ao_d),
                    1.0,
                )
                node.inputs["B"].default_value = lin_col


# ---------------------------------------------------------------------------
# Hard-Surface Geometry Builders (bmesh)
# ---------------------------------------------------------------------------

def make_empty(name: str, location=(0.0, 0.0, 0.0), parent=None) -> bpy.types.Object:
    obj = bpy.data.objects.new(name, None)
    obj.empty_display_type = "PLAIN_AXES"
    obj.empty_display_size = 0.25
    obj.location = location
    bpy.context.scene.collection.objects.link(obj)
    if parent is not None:
        obj.parent = parent
    return obj


def _finalize_mesh_obj(
    name: str,
    bm: bmesh.types.BMesh,
    mat: Optional[bpy.types.Material] = None,
    parent: Optional[bpy.types.Object] = None,
    location=(0.0, 0.0, 0.0),
    rotation=(0.0, 0.0, 0.0),
    bevel_width: float = 0.0,
    bevel_segments: int = 2,
    smooth: bool = True,
) -> bpy.types.Object:
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()

    obj = bpy.data.objects.new(name, mesh)
    obj.location = location
    obj.rotation_euler = rotation
    bpy.context.scene.collection.objects.link(obj)
    if parent is not None:
        obj.parent = parent
    if mat is not None:
        obj.data.materials.append(mat)

    if bevel_width > 0.0:
        bev = obj.modifiers.new(name="Bevel", type="BEVEL")
        bev.width = bevel_width
        bev.segments = bevel_segments
        bev.limit_method = "ANGLE"
        bev.angle_limit = math.radians(32.0)
        bev.use_clamp_overlap = True

    if smooth:
        for p in mesh.polygons:
            p.use_smooth = True
        # Blender 4.5 weighted-normal / edge-split style clean hard edges via Edge Split
        es = obj.modifiers.new(name="EdgeSplit", type="EDGE_SPLIT")
        es.split_angle = math.radians(38.0)
        es.use_edge_angle = True
    return obj


def add_box(
    name: str,
    size: Tuple[float, float, float],
    location=(0.0, 0.0, 0.0),
    rotation=(0.0, 0.0, 0.0),
    mat=None,
    parent=None,
    bevel: float = 0.008,
) -> bpy.types.Object:
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    bmesh.ops.scale(bm, vec=Vector(size), verts=bm.verts)
    return _finalize_mesh_obj(name, bm, mat=mat, parent=parent, location=location, rotation=rotation, bevel_width=bevel)


def add_cylinder(
    name: str,
    radius1: float,
    radius2: float,
    depth: float,
    segments: int = 24,
    location=(0.0, 0.0, 0.0),
    rotation=(0.0, 0.0, 0.0),
    mat=None,
    parent=None,
    bevel: float = 0.005,
    cap_ends: bool = True,
) -> bpy.types.Object:
    bm = bmesh.new()
    bmesh.ops.create_cone(
        bm,
        cap_ends=cap_ends,
        cap_tris=False,
        segments=segments,
        radius1=radius1,
        radius2=radius2,
        depth=depth,
    )
    return _finalize_mesh_obj(name, bm, mat=mat, parent=parent, location=location, rotation=rotation, bevel_width=bevel)


def add_sphere(
    name: str,
    radius: float,
    segments: int = 32,
    rings: int = 20,
    location=(0.0, 0.0, 0.0),
    scale=(1.0, 1.0, 1.0),
    mat=None,
    parent=None,
) -> bpy.types.Object:
    bm = bmesh.new()
    bmesh.ops.create_uvsphere(bm, u_segments=segments, v_segments=rings, radius=radius)
    if scale != (1.0, 1.0, 1.0):
        bmesh.ops.scale(bm, vec=Vector(scale), verts=bm.verts)
    return _finalize_mesh_obj(name, bm, mat=mat, parent=parent, location=location, bevel_width=0.0, smooth=True)


def add_torus(
    name: str,
    major_radius: float,
    minor_radius: float,
    major_seg: int = 36,
    minor_seg: int = 16,
    location=(0.0, 0.0, 0.0),
    rotation=(0.0, 0.0, 0.0),
    mat=None,
    parent=None,
) -> bpy.types.Object:
    bm = bmesh.new()
    rings = []
    for i in range(major_seg):
        theta = 2.0 * math.pi * i / major_seg
        ct, st = math.cos(theta), math.sin(theta)
        ring = []
        for j in range(minor_seg):
            phi = 2.0 * math.pi * j / minor_seg
            r = major_radius + minor_radius * math.cos(phi)
            x = r * ct
            y = r * st
            z = minor_radius * math.sin(phi)
            ring.append(bm.verts.new((x, y, z)))
        rings.append(ring)
    for i in range(major_seg):
        r0 = rings[i]
        r1 = rings[(i + 1) % major_seg]
        for j in range(minor_seg):
            jn = (j + 1) % minor_seg
            bm.faces.new((r0[j], r1[j], r1[jn], r0[jn]))
    return _finalize_mesh_obj(name, bm, mat=mat, parent=parent, location=location, rotation=rotation, bevel_width=0.0, smooth=True)


def add_extruded_poly_z(
    name: str,
    pts_xy: Sequence[Tuple[float, float]],
    z_min: float,
    z_max: float,
    top_scale: float = 1.0,
    top_shift_xy: Tuple[float, float] = (0.0, 0.0),
    mat=None,
    parent=None,
    bevel: float = 0.008,
) -> bpy.types.Object:
    """Create a 3D prism/frustum by lofting a 2D XY polygon from z_min to z_max."""
    bm = bmesh.new()
    cx = sum(p[0] for p in pts_xy) / len(pts_xy)
    cy = sum(p[1] for p in pts_xy) / len(pts_xy)
    bot = [bm.verts.new((x, y, z_min)) for (x, y) in pts_xy]
    top = [
        bm.verts.new((
            cx + (x - cx) * top_scale + top_shift_xy[0],
            cy + (y - cy) * top_scale + top_shift_xy[1],
            z_max,
        ))
        for (x, y) in pts_xy
    ]
    n = len(pts_xy)
    bm.faces.new(list(reversed(bot)))
    bm.faces.new(top)
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((bot[i], bot[j], top[j], top[i]))
    return _finalize_mesh_obj(name, bm, mat=mat, parent=parent, bevel_width=bevel)


def add_extruded_profile_y(
    name: str,
    pts_xz: Sequence[Tuple[float, float]],
    y_center: float,
    width_y: float,
    mat=None,
    parent=None,
    bevel: float = 0.006,
) -> bpy.types.Object:
    """Extrude a 2D XZ side-profile symmetrically along Y (ideal for sloped hulls & tracks)."""
    bm = bmesh.new()
    y0 = y_center - width_y * 0.5
    y1 = y_center + width_y * 0.5
    side0 = [bm.verts.new((x, y0, z)) for (x, z) in pts_xz]
    side1 = [bm.verts.new((x, y1, z)) for (x, z) in pts_xz]
    n = len(pts_xz)
    bm.faces.new(side0)
    bm.faces.new(list(reversed(side1)))
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((side0[i], side1[i], side1[j], side0[j]))
    return _finalize_mesh_obj(name, bm, mat=mat, parent=parent, bevel_width=bevel)


def add_curved_arc_panel(
    name: str,
    center_xy: Tuple[float, float],
    r_inner: float,
    r_outer: float,
    z_min: float,
    z_max: float,
    angle_start_deg: float,
    angle_end_deg: float,
    segments: int = 16,
    mat=None,
    parent=None,
    bevel: float = 0.004,
) -> bpy.types.Object:
    """Build a curved cylindrical armor plate / team-color wrap segment."""
    bm = bmesh.new()
    cx, cy = center_xy
    pts_in_b, pts_out_b, pts_in_t, pts_out_t = [], [], [], []
    for i in range(segments + 1):
        t = i / segments
        ang = math.radians(angle_start_deg + (angle_end_deg - angle_start_deg) * t)
        ca, sa = math.cos(ang), math.sin(ang)
        pts_in_b.append(bm.verts.new((cx + r_inner * ca, cy + r_inner * sa, z_min)))
        pts_out_b.append(bm.verts.new((cx + r_outer * ca, cy + r_outer * sa, z_min)))
        pts_in_t.append(bm.verts.new((cx + r_inner * ca, cy + r_inner * sa, z_max)))
        pts_out_t.append(bm.verts.new((cx + r_outer * ca, cy + r_outer * sa, z_max)))

    for i in range(segments):
        # Outer wall
        bm.faces.new((pts_out_b[i], pts_out_b[i + 1], pts_out_t[i + 1], pts_out_t[i]))
        # Inner wall
        bm.faces.new((pts_in_b[i + 1], pts_in_b[i], pts_in_t[i], pts_in_t[i + 1]))
        # Top cap
        bm.faces.new((pts_in_t[i], pts_out_t[i], pts_out_t[i + 1], pts_in_t[i + 1]))
        # Bottom cap
        bm.faces.new((pts_out_b[i], pts_in_b[i], pts_in_b[i + 1], pts_out_b[i + 1]))

    # End caps
    bm.faces.new((pts_in_b[0], pts_out_b[0], pts_out_t[0], pts_in_t[0]))
    bm.faces.new((pts_out_b[-1], pts_in_b[-1], pts_in_t[-1], pts_out_t[-1]))
    return _finalize_mesh_obj(name, bm, mat=mat, parent=parent, bevel_width=bevel)


def add_bowl(
    name: str,
    center: Tuple[float, float, float],
    r_bottom: float,
    r_top: float,
    height: float,
    wall_thick: float,
    segments: int = 32,
    mat_outer=None,
    mat_inner=None,
    parent=None,
) -> Tuple[bpy.types.Object, bpy.types.Object]:
    """Build an open-top flared industrial crucible bowl with a recessed glowing concave basin."""
    cx, cy, cz = center
    # Build proper hollow-top outer shell (bottom cap + sloped exterior wall + thick top rim)
    bm_out = bmesh.new()
    bot_ring = []
    top_out_ring = []
    top_in_ring = []
    inner_lip_ring = []
    for i in range(segments):
        ang = 2.0 * math.pi * i / segments
        ca, sa = math.cos(ang), math.sin(ang)
        bot_ring.append(bm_out.verts.new((cx + r_bottom * ca, cy + r_bottom * sa, cz)))
        top_out_ring.append(bm_out.verts.new((cx + r_top * ca, cy + r_top * sa, cz + height)))
        top_in_ring.append(bm_out.verts.new((cx + (r_top - wall_thick) * ca, cy + (r_top - wall_thick) * sa, cz + height)))
        inner_lip_ring.append(bm_out.verts.new((cx + (r_top - wall_thick * 1.15) * ca, cy + (r_top - wall_thick * 1.15) * sa, cz + height * 0.90)))
    bm_out.faces.new(list(reversed(bot_ring)))
    for i in range(segments):
        j = (i + 1) % segments
        bm_out.faces.new((bot_ring[i], bot_ring[j], top_out_ring[j], top_out_ring[i]))
        bm_out.faces.new((top_out_ring[i], top_out_ring[j], top_in_ring[j], top_in_ring[i]))
        bm_out.faces.new((top_in_ring[i], top_in_ring[j], inner_lip_ring[j], inner_lip_ring[i]))
    outer = _finalize_mesh_obj(f"{name}_outer", bm_out, mat=mat_outer, parent=parent, bevel_width=0.004, smooth=True)

    # Recessed glowing concave interior dish basin (open & directly visible from above!)
    bm = bmesh.new()
    rings = []
    steps = 6
    for s in range(steps + 1):
        t = s / steps
        r = (r_bottom * 0.30) + (r_top - wall_thick * 1.05 - r_bottom * 0.30) * (t ** 0.85)
        z = cz + height * (0.24 + 0.70 * (t ** 1.45))
        ring = []
        for i in range(segments):
            ang = 2.0 * math.pi * i / segments
            ring.append(bm.verts.new((cx + r * math.cos(ang), cy + r * math.sin(ang), z)))
        rings.append(ring)
    center_v = bm.verts.new((cx, cy, cz + height * 0.22))
    for i in range(segments):
        j = (i + 1) % segments
        bm.faces.new((center_v, rings[0][i], rings[0][j]))
    for s in range(steps):
        for i in range(segments):
            j = (i + 1) % segments
            bm.faces.new((rings[s][i], rings[s + 1][i], rings[s + 1][j], rings[s][j]))
    inner = _finalize_mesh_obj(f"{name}_glow_basin", bm, mat=mat_inner, parent=parent, bevel_width=0.0, smooth=True)
    return outer, inner


def add_vent_grille(
    name: str,
    center: Tuple[float, float, float],
    size: Tuple[float, float, float],
    slat_count: int = 5,
    slat_axis: str = "X",
    mat_frame=None,
    mat_recess=None,
    parent=None,
) -> List[bpy.types.Object]:
    """Add a recessed armored louver vent grille (super crisp on tank engine decks)."""
    objs = []
    cx, cy, cz = center
    sx, sy, sz = size
    objs.append(add_box(f"{name}_recess", (sx, sy, sz), location=(cx, cy, cz), mat=mat_recess, parent=parent, bevel=0.002))
    for i in range(slat_count):
        t = (i + 0.5) / slat_count - 0.5
        if slat_axis == "X":
            objs.append(add_box(
                f"{name}_slat_{i}",
                (sx / (slat_count * 1.9), sy * 0.92, sz * 0.9),
                location=(cx + t * sx * 0.88, cy, cz + sz * 0.25),
                rotation=(0.0, math.radians(18.0), 0.0),
                mat=mat_frame, parent=parent, bevel=0.001,
            ))
        else:
            objs.append(add_box(
                f"{name}_slat_{i}",
                (sx * 0.92, sy / (slat_count * 1.9), sz * 0.9),
                location=(cx, cy + t * sy * 0.88, cz + sz * 0.25),
                rotation=(math.radians(18.0), 0.0, 0.0),
                mat=mat_frame, parent=parent, bevel=0.001,
            ))
    return objs


def add_track_unit(
    name: str,
    x_min: float,
    x_max: float,
    y_center: float,
    width_y: float,
    z_min: float,
    z_max: float,
    num_wheels: int,
    mat_rubber,
    mat_metal,
    parent=None,
) -> List[bpy.types.Object]:
    """Build a detailed armored caterpillar track pod with road wheels, sprockets, and tread cleats."""
    objs = []
    h = z_max - z_min
    bevel_x = min(h * 0.72, (x_max - x_min) * 0.18)
    # Track belt profile (angled ascents at front & back)
    profile = [
        (x_min + bevel_x, z_min),
        (x_max - bevel_x, z_min),
        (x_max, z_min + h * 0.48),
        (x_max - bevel_x * 0.35, z_max),
        (x_min + bevel_x * 0.35, z_max),
        (x_min, z_min + h * 0.48),
    ]
    objs.append(add_extruded_profile_y(
        f"{name}_belt", profile, y_center=y_center, width_y=width_y,
        mat=mat_rubber, parent=parent, bevel=0.004,
    ))

    # Recessed metallic drive wheels / road wheels visible along outer side
    wheel_r = h * 0.36
    x_span = (x_max - x_min) - 2.0 * bevel_x
    side_sign = 1.0 if y_center >= 0.0 else -1.0
    for i in range(num_wheels):
        t = 0.5 if num_wheels == 1 else i / (num_wheels - 1)
        wx = (x_min + bevel_x) + t * x_span
        wz = z_min + wheel_r + h * 0.06
        objs.append(add_cylinder(
            f"{name}_wheel_{i}", wheel_r, wheel_r, width_y * 1.04,
            segments=16, location=(wx, y_center, wz),
            rotation=(math.radians(90.0), 0.0, 0.0),
            mat=mat_metal, parent=parent, bevel=0.003,
        ))
        # Hub cap bolt
        objs.append(add_cylinder(
            f"{name}_hub_{i}", wheel_r * 0.38, wheel_r * 0.30, width_y * 1.12,
            segments=8, location=(wx, y_center, wz),
            rotation=(math.radians(90.0), 0.0, 0.0),
            mat=mat_rubber, parent=parent, bevel=0.002,
        ))

    # Raised tread cleats across top & sloped front/rear for crisp close-up texture
    cleat_count = max(6, int((x_max - x_min) / 0.045))
    for i in range(cleat_count):
        t = (i + 0.5) / cleat_count
        cx = (x_min + bevel_x * 0.4) + t * ((x_max - x_min) - bevel_x * 0.8)
        objs.append(add_box(
            f"{name}_cleat_{i}", (0.014, width_y * 1.03, 0.008),
            location=(cx, y_center, z_max + 0.002), mat=mat_rubber, parent=parent, bevel=0.001,
        ))
    # Front/rear outer sprocket hubs
    for tag, sx in (("sprocket_f", x_max - bevel_x * 0.45), ("sprocket_r", x_min + bevel_x * 0.45)):
        objs.append(add_cylinder(
            f"{name}_{tag}", wheel_r * 0.85, wheel_r * 0.85, width_y * 1.06,
            segments=14, location=(sx, y_center, z_min + h * 0.54),
            rotation=(math.radians(90.0), 0.0, 0.0),
            mat=mat_metal, parent=parent, bevel=0.003,
        ))
    return objs


def add_lightning_arc(
    name: str,
    p0: Tuple[float, float, float],
    p1: Tuple[float, float, float],
    radius: float = 0.011,
    steps: int = 8,
    jitter: float = 0.055,
    seed: int = 42,
    mat=None,
    parent=None,
) -> bpy.types.Object:
    """Create a jagged 3D volumetric Tesla electric arc mesh between two 3D points."""
    rng = random.Random(seed)
    v0 = Vector(p0)
    v1 = Vector(p1)
    pts = [v0]
    for i in range(1, steps):
        t = i / steps
        p = v0.lerp(v1, t)
        amp = math.sin(t * math.pi) * jitter
        p += Vector((rng.uniform(-amp, amp), rng.uniform(-amp, amp), rng.uniform(-amp * 0.8, amp * 0.8)))
        pts.append(p)
    pts.append(v1)

    curve = bpy.data.curves.new(f"{name}_curve", type="CURVE")
    curve.dimensions = "3D"
    curve.bevel_depth = radius
    curve.bevel_resolution = 2
    spline = curve.splines.new("POLY")
    spline.points.add(len(pts) - 1)
    for i, p in enumerate(pts):
        spline.points[i].co = (p.x, p.y, p.z, 1.0)
    obj = bpy.data.objects.new(name, curve)
    bpy.context.scene.collection.objects.link(obj)
    if parent is not None:
        obj.parent = parent
    if mat is not None:
        obj.data.materials.append(mat)
    # Convert curve to mesh so glTF exports it cleanly
    bpy.context.view_layer.update()
    depsgraph = bpy.context.evaluated_depsgraph_get()
    eval_obj = obj.evaluated_get(depsgraph)
    mesh = bpy.data.meshes.new_from_object(eval_obj)
    mesh_obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(mesh_obj)
    if parent is not None:
        mesh_obj.parent = parent
    bpy.data.objects.remove(obj, do_unlink=True)
    bpy.data.curves.remove(curve, do_unlink=True)
    return mesh_obj


# ---------------------------------------------------------------------------
# Camera & Lighting Rigs (Exact RA2 Iso Match + Hero Cycles Studio)
# ---------------------------------------------------------------------------

def _look_at(obj: bpy.types.Object, target: Vector) -> None:
    direction = target - obj.location
    obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()


def setup_world_lighting(mode: str = "iso_match") -> List[bpy.types.Object]:
    """Create lighting rig for either exact RA2 isometric comparison or dramatic studio beauty."""
    # Remove previous lights
    for obj in list(bpy.data.objects):
        if obj.type == "LIGHT":
            bpy.data.objects.remove(obj, do_unlink=True)

    scene = bpy.context.scene
    world = bpy.data.worlds.get("World") or bpy.data.worlds.new("World")
    scene.world = world
    world.use_nodes = True
    wn = world.node_tree.nodes
    wn.clear()
    bg = wn.new("ShaderNodeBackground")
    wout = wn.new("ShaderNodeOutputWorld")
    world.node_tree.links.new(bg.outputs["Background"], wout.inputs["Surface"])

    lights: List[bpy.types.Object] = []

    def add_sun(name, energy, color, rot_deg, angle_deg=3.0):
        ldata = bpy.data.lights.new(name, type="SUN")
        ldata.energy = energy
        ldata.color = color
        ldata.angle = math.radians(angle_deg)
        lobj = bpy.data.objects.new(name, ldata)
        lobj.rotation_euler = Euler([math.radians(a) for a in rot_deg], "XYZ")
        scene.collection.objects.link(lobj)
        lights.append(lobj)
        return lobj

    def add_area(name, energy, color, loc, target, size=2.5):
        ldata = bpy.data.lights.new(name, type="AREA")
        ldata.energy = energy
        ldata.color = color
        ldata.size = size
        lobj = bpy.data.objects.new(name, ldata)
        lobj.location = Vector(loc)
        _look_at(lobj, Vector(target))
        scene.collection.objects.link(lobj)
        lights.append(lobj)
        return lobj

    if mode == "iso_match":
        # Exact Westwood RA2 sun vector triangulated from ggpowr.shp base[3] cast shadows
        # and verified against mods/ra2/rules/defaults.yaml (LightPitch=49.9 deg, WSW az=201.8 deg).
        bg.inputs["Color"].default_value = (0.30, 0.34, 0.42, 1.0)
        bg.inputs["Strength"].default_value = 0.78
        sun_dir = Vector(ra2_sun_direction_world())
        ldata = bpy.data.lights.new("Sun_RA2_Key", type="SUN")
        ldata.energy = 3.8
        ldata.color = (1.0, 0.96, 0.91)
        ldata.angle = math.radians(3.2)
        lobj = bpy.data.objects.new("Sun_RA2_Key", ldata)
        lobj.location = sun_dir * 10.0
        _look_at(lobj, Vector((0.0, 0.0, 0.0)))
        scene.collection.objects.link(lobj)
        lights.append(lobj)

        # Gentle opposite-sky bounce fill so shadowed right/east faces stay readable like RA2's ambient=0.35
        fill_dir = Vector((-sun_dir.x, -sun_dir.y, 0.85)).normalized()
        fdata = bpy.data.lights.new("Sun_RA2_Fill", type="SUN")
        fdata.energy = 0.95
        fdata.color = (0.74, 0.84, 1.0)
        fdata.angle = math.radians(22.0)
        fobj = bpy.data.objects.new("Sun_RA2_Fill", fdata)
        fobj.location = fill_dir * 10.0
        _look_at(fobj, Vector((0.0, 0.0, 0.0)))
        scene.collection.objects.link(fobj)
        lights.append(fobj)
    else:
        # High-contrast Cycles 3-point studio hero lighting for turntable showcases
        bg.inputs["Color"].default_value = (0.045, 0.055, 0.075, 1.0)
        bg.inputs["Strength"].default_value = 0.65
        add_area("Key_Warm", 220.0, (1.0, 0.94, 0.86), (3.4, -3.8, 4.2), (0.0, 0.0, 0.45), size=2.6)
        add_area("Fill_Cool", 95.0, (0.62, 0.78, 1.0), (-3.6, -2.2, 2.5), (0.0, 0.0, 0.45), size=3.4)
        add_area("Rim_Edge", 170.0, (0.82, 0.90, 1.0), (-2.8, 3.6, 3.0), (0.0, 0.0, 0.45), size=2.0)
    return lights


def add_studio_floor(radius: float = 12.0) -> bpy.types.Object:
    """Create a subtle dark matte studio turntable backdrop floor with crisp contact shadows."""
    mat = make_pbr_material(
        "Studio_Turntable_Floor", (0.09, 0.105, 0.13), metallic=0.08, roughness=0.58,
        bump_strength=0.015, bump_scale=18.0, ao_darkening=0.25,
    )
    floor = add_cylinder(
        "Studio_Floor", radius, radius, 0.04, segments=64,
        location=(0.0, 0.0, -0.02), mat=mat, bevel=0.0,
    )
    return floor


def setup_locked_shp_camera(
    canvas_w: int,
    canvas_h: int,
    anchor_u: float,
    anchor_v: float,
    supersample: int = 4,
    pitch_deg: float = DIMETRIC_PITCH_DEG,
) -> Tuple[bpy.types.Object, Dict[str, object]]:
    """
    Create a pixel-locked orthographic camera mapped 1:1 to an OpenRA SHP canvas.
    World origin (0, 0, 0) projects with <0.0001 px error to (anchor_u * S, anchor_v * S),
    and 1.0 cell maps to exact 60x30 px * S (no cropping, no rescaling, no shift fudging).
    """
    spec = blender_locked_shp_camera_spec(
        canvas_w=canvas_w,
        canvas_h=canvas_h,
        anchor_u=anchor_u,
        anchor_v=anchor_v,
        supersample=supersample,
        pitch_deg=pitch_deg,
    )
    scene = bpy.context.scene
    scene.render.resolution_x = int(spec["res_x"])
    scene.render.resolution_y = int(spec["res_y"])
    scene.render.resolution_percentage = 100

    cam_data = bpy.data.cameras.new("Cam_RA2_SHP_Locked")
    cam_data.type = "ORTHO"
    cam_data.sensor_fit = str(spec["sensor_fit"])
    cam_data.ortho_scale = float(spec["ortho_scale"])
    cam_data.shift_x = float(spec["shift_x"])
    cam_data.shift_y = float(spec["shift_y"])
    cam_data.clip_start = 0.1
    cam_data.clip_end = 150.0
    cam_obj = bpy.data.objects.new("Cam_RA2_SHP_Locked", cam_data)
    scene.collection.objects.link(cam_obj)
    cam_obj.location = Vector(spec["cam_loc"])
    _look_at(cam_obj, Vector(spec["cam_target"]))
    scene.camera = cam_obj
    bpy.context.view_layer.update()
    return cam_obj, spec


def _walk_meshes(root: bpy.types.Object) -> List[bpy.types.Object]:
    out: List[bpy.types.Object] = []

    def _rec(obj: bpy.types.Object):
        if obj.type == "MESH":
            out.append(obj)
        for ch in obj.children:
            _rec(ch)

    _rec(root)
    return out


def _render_remap_mask_with_active_camera(root: bpy.types.Object, filepath: Path) -> None:
    """
    Render an exact occlusion-accurate binary mask of all nura2_team_color materials
    using the currently active camera (white = team-color surface, black = non-team surface).
    """
    scene = bpy.context.scene
    prev_samples = scene.cycles.samples
    prev_denoise = scene.cycles.use_denoising
    prev_vt = scene.view_settings.view_transform
    prev_look = scene.view_settings.look
    prev_exp = scene.view_settings.exposure
    prev_bg = scene.render.film_transparent

    mat_white = bpy.data.materials.new("__nura2_mask_white")
    mat_white.use_nodes = True
    nt = mat_white.node_tree
    nt.nodes.clear()
    em = nt.nodes.new("ShaderNodeEmission")
    em.inputs["Color"].default_value = (1.0, 1.0, 1.0, 1.0)
    em.inputs["Strength"].default_value = 1.0
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    nt.links.new(em.outputs["Emission"], out.inputs["Surface"])

    mat_black = bpy.data.materials.new("__nura2_mask_black")
    mat_black.use_nodes = True
    nt2 = mat_black.node_tree
    nt2.nodes.clear()
    em2 = nt2.nodes.new("ShaderNodeEmission")
    em2.inputs["Color"].default_value = (0.0, 0.0, 0.0, 1.0)
    em2.inputs["Strength"].default_value = 1.0
    out2 = nt2.nodes.new("ShaderNodeOutputMaterial")
    nt2.links.new(em2.outputs["Emission"], out2.inputs["Surface"])

    saved_slots: List[Tuple[bpy.types.Object, int, Optional[bpy.types.Material]]] = []
    meshes = _walk_meshes(root)
    for obj in meshes:
        if len(obj.material_slots) == 0:
            obj.data.materials.append(mat_black)
            saved_slots.append((obj, -1, None))
        else:
            for i, slot in enumerate(obj.material_slots):
                m = slot.material
                saved_slots.append((obj, i, m))
                is_tc = bool(m.get("nura2_team_color", False)) if m is not None else False
                slot.material = mat_white if is_tc else mat_black

    try:
        scene.cycles.samples = 4
        scene.cycles.use_denoising = False
        scene.render.film_transparent = True
        scene.view_settings.view_transform = "Standard"
        scene.view_settings.look = "None"
        scene.view_settings.exposure = 0.0
        scene.render.filepath = str(filepath.resolve())
        bpy.ops.render.render(write_still=True)
    finally:
        for obj, idx, orig in saved_slots:
            if idx == -1:
                obj.data.materials.clear()
            else:
                obj.material_slots[idx].material = orig
        bpy.data.materials.remove(mat_white, do_unlink=True)
        bpy.data.materials.remove(mat_black, do_unlink=True)
        scene.cycles.samples = prev_samples
        scene.cycles.use_denoising = prev_denoise
        scene.view_settings.view_transform = prev_vt
        scene.view_settings.look = prev_look
        scene.view_settings.exposure = prev_exp
        scene.render.film_transparent = prev_bg


def _render_ground_shadow_with_active_camera(root: bpy.types.Object, filepath: Path) -> None:
    """
    Render pure ground-plane (Z=0) cast shadow from the calibrated Westwood RA2 sun.
    Building meshes cast shadows (`visible_shadow=True`) while hidden from camera
    (`visible_camera=False`) onto an infinite shadow-catcher plane at Z=0.
    """
    scene = bpy.context.scene
    prev_samples = scene.cycles.samples
    prev_denoise = scene.cycles.use_denoising
    prev_lights = [o for o in bpy.data.objects if o.type == "LIGHT"]
    prev_light_hide = {o.name: o.hide_render for o in prev_lights}
    for o in prev_lights:
        o.hide_render = True

    # World background dark so shadow alpha is crisp
    prev_world_str = None
    if scene.world and scene.world.use_nodes:
        for n in scene.world.node_tree.nodes:
            if n.type == "BACKGROUND":
                prev_world_str = (n, float(n.inputs["Strength"].default_value))
                n.inputs["Strength"].default_value = 0.0

    # Sharp sun aligned strictly to calibrated RA2 sun direction
    sun_dir = Vector(ra2_sun_direction_world())
    sdata = bpy.data.lights.new("__nura2_shadow_sun", type="SUN")
    sdata.energy = 6.0
    sdata.angle = math.radians(0.4)
    sobj = bpy.data.objects.new("__nura2_shadow_sun", sdata)
    sobj.location = sun_dir * 10.0
    _look_at(sobj, Vector((0.0, 0.0, 0.0)))
    scene.collection.objects.link(sobj)

    # Ground shadow catcher plane at Z = 0
    bpy.ops.mesh.primitive_plane_add(size=20.0, location=(0.0, 0.0, 0.0))
    catcher = bpy.context.active_object
    catcher.name = "__nura2_shadow_catcher"
    catcher.is_shadow_catcher = True

    meshes = _walk_meshes(root)
    prev_vis = [(m, m.visible_camera, m.visible_shadow) for m in meshes]
    for m, _, _ in prev_vis:
        m.visible_camera = False
        m.visible_shadow = True

    try:
        scene.cycles.samples = 8
        scene.cycles.use_denoising = False
        scene.render.film_transparent = True
        scene.render.filepath = str(filepath.resolve())
        bpy.ops.render.render(write_still=True)
    finally:
        for m, vc, vs in prev_vis:
            m.visible_camera = vc
            m.visible_shadow = vs
        bpy.data.objects.remove(catcher, do_unlink=True)
        bpy.data.objects.remove(sobj, do_unlink=True)
        bpy.data.lights.remove(sdata, do_unlink=True)
        for o in prev_lights:
            if o.name in prev_light_hide:
                o.hide_render = prev_light_hide[o.name]
        if prev_world_str is not None:
            prev_world_str[0].inputs["Strength"].default_value = prev_world_str[1]
        scene.cycles.samples = prev_samples
        scene.cycles.use_denoising = prev_denoise


def render_locked_structure_passes(
    asset_id: str,
    root: bpy.types.Object,
    out_dir: Path,
    canvas_w: int,
    canvas_h: int,
    anchor_u: float,
    anchor_v: float,
    supersample: int = 4,
    samples_iso: int = 48,
    prefix: str = "",
) -> Dict[str, object]:
    """
    Render the 3 pixel-locked exact-canvas passes for a structure:
      1. `{tag}_iso_locked.png`    — full Cycles PBR render on exact SHP grid
      2. `{tag}_remap_locked.png`  — occlusion-accurate team-color mask
      3. `{tag}_shadow_locked.png` — ground-plane Z=0 cast shadow mask
    """
    out_dir = out_dir.resolve()
    out_dir.mkdir(parents=True, exist_ok=True)
    tag = f"{asset_id}_{prefix}" if prefix else asset_id
    scene = bpy.context.scene

    dev = configure_render_engine(
        samples=samples_iso,
        res_x=canvas_w * supersample,
        res_y=canvas_h * supersample,
        transparent=True,
    )
    setup_world_lighting("iso_match")
    cam, spec = setup_locked_shp_camera(
        canvas_w=canvas_w,
        canvas_h=canvas_h,
        anchor_u=anchor_u,
        anchor_v=anchor_v,
        supersample=supersample,
    )

    iso_path = out_dir / f"{tag}_iso_locked.png"
    remap_path = out_dir / f"{tag}_remap_locked.png"
    shadow_path = out_dir / f"{tag}_shadow_locked.png"

    try:
        scene.render.filepath = str(iso_path)
        bpy.ops.render.render(write_still=True)
        _render_remap_mask_with_active_camera(root, remap_path)
        _render_ground_shadow_with_active_camera(root, shadow_path)
    finally:
        bpy.data.objects.remove(cam, do_unlink=True)

    return {
        "render_device": dev,
        "camera_spec": spec,
        "iso_locked": str(iso_path),
        "remap_locked": str(remap_path),
        "shadow_locked": str(shadow_path),
    }


def render_unit_8angles_locked(
    asset_id: str,
    root: bpy.types.Object,
    out_dir: Path,
    ortho_scale_cells: float,
    target_z: float,
    res_px: int = 256,
    samples: int = 24,
) -> Dict[str, object]:
    """
    Render a unit across all 8 RA2 compass headings (0..315 deg CCW around +Z)
    under a FIXED RA2 30-degree orthographic camera and FIXED calibrated RA2 sun,
    matching extract_reference.py's 8-angle locked-scale VXL reference renders 1:1.
    """
    angles_dir = (out_dir / "angles_8").resolve()
    angles_dir.mkdir(parents=True, exist_ok=True)
    scene = bpy.context.scene
    dev = configure_render_engine(samples=samples, res_x=res_px, res_y=res_px, transparent=True)
    setup_world_lighting("iso_match")
    cam = setup_ra2_iso_camera(
        target=(0.0, 0.0, target_z),
        ortho_scale=ortho_scale_cells,
        yaw_deg=-45.0,
        elev_deg=DIMETRIC_PITCH_DEG,
    )
    cam.data.sensor_fit = "HORIZONTAL"

    prev_rot_z = float(root.rotation_euler.z)
    rendered: Dict[int, Dict[str, str]] = {}
    try:
        for yaw_deg in UNIT_8_YAWS_DEG:
            root.rotation_euler.z = math.radians(float(yaw_deg))
            bpy.context.view_layer.update()
            iso_p = angles_dir / f"{asset_id}_iso_yaw_{yaw_deg:03d}.png"
            rm_p = angles_dir / f"{asset_id}_remap_yaw_{yaw_deg:03d}.png"
            scene.render.filepath = str(iso_p)
            bpy.ops.render.render(write_still=True)
            _render_remap_mask_with_active_camera(root, rm_p)
            rendered[yaw_deg] = {"iso": str(iso_p), "remap": str(rm_p)}
    finally:
        root.rotation_euler.z = prev_rot_z
        bpy.context.view_layer.update()
        bpy.data.objects.remove(cam, do_unlink=True)

    return {
        "render_device": dev,
        "ortho_scale_cells": ortho_scale_cells,
        "target_z": target_z,
        "res_px": res_px,
        "angles": rendered,
    }


def setup_ra2_iso_camera(
    target: Tuple[float, float, float],
    ortho_scale: float,
    yaw_deg: float = -45.0,
    elev_deg: float = 30.0,
) -> bpy.types.Object:
    """
    Create exact RA2 2:1 dimetric orthographic camera.
    At yaw=-45 deg, elev=30 deg:
      +X points Front-Right (SE), -Y points Front-Left (SW), +Z points Up.
      A 1.0x1.0 cell square projects to a 2:1 horizontal diamond (exact 60x30 ratio).
    """
    cam_data = bpy.data.cameras.new("Cam_RA2_Iso")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = ortho_scale
    cam_data.clip_start = 0.1
    cam_data.clip_end = 100.0
    cam_obj = bpy.data.objects.new("Cam_RA2_Iso", cam_data)
    bpy.context.scene.collection.objects.link(cam_obj)

    dist = 12.0
    yr = math.radians(yaw_deg)
    er = math.radians(elev_deg)
    tvec = Vector(target)
    cam_obj.location = tvec + Vector((
        dist * math.cos(er) * math.cos(yr),
        dist * math.cos(er) * math.sin(yr),
        dist * math.sin(er),
    ))
    _look_at(cam_obj, tvec)
    bpy.context.scene.camera = cam_obj
    return cam_obj


def setup_perspective_camera(
    name: str,
    location: Tuple[float, float, float],
    target: Tuple[float, float, float],
    lens_mm: float = 55.0,
) -> bpy.types.Object:
    cam_data = bpy.data.cameras.new(name)
    cam_data.type = "PERSP"
    cam_data.lens = lens_mm
    cam_data.clip_start = 0.05
    cam_data.clip_end = 100.0
    cam_obj = bpy.data.objects.new(name, cam_data)
    bpy.context.scene.collection.objects.link(cam_obj)
    cam_obj.location = Vector(location)
    _look_at(cam_obj, Vector(target))
    bpy.context.scene.camera = cam_obj
    return cam_obj


# ---------------------------------------------------------------------------
# Engine-Ready glTF 2.0 (.glb) Export & Geometry Audit
# ---------------------------------------------------------------------------

def collect_hierarchy_stats(root: bpy.types.Object) -> Dict[str, object]:
    """Compute exact evaluated triangle count, vertex count, node hierarchy, and world bounds."""
    bpy.context.view_layer.update()
    depsgraph = bpy.context.evaluated_depsgraph_get()
    total_tris = 0
    total_verts = 0
    mat_names = set()
    team_mats = set()
    nodes: List[str] = []
    min_v = Vector((1e9, 1e9, 1e9))
    max_v = Vector((-1e9, -1e9, -1e9))

    def walk(obj: bpy.types.Object):
        nonlocal total_tris, total_verts
        nodes.append(obj.name)
        if obj.type == "MESH":
            ev = obj.evaluated_get(depsgraph)
            m = ev.to_mesh()
            m.calc_loop_triangles()
            total_tris += len(m.loop_triangles)
            total_verts += len(m.vertices)
            wm = ev.matrix_world
            for v in m.vertices:
                p = wm @ v.co
                min_v.x = min(min_v.x, p.x)
                min_v.y = min(min_v.y, p.y)
                min_v.z = min(min_v.z, p.z)
                max_v.x = max(max_v.x, p.x)
                max_v.y = max(max_v.y, p.y)
                max_v.z = max(max_v.z, p.z)
            ev.to_mesh_clear()
            for slot in obj.material_slots:
                if slot.material:
                    mat_names.add(slot.material.name)
                    if slot.material.get("nura2_team_color", False):
                        team_mats.add(slot.material.name)
        for ch in obj.children:
            walk(ch)

    walk(root)
    articulated = []
    for ch in root.children:
        sub = [g.name for g in ch.children if g.type == "EMPTY"]
        if sub:
            articulated.append(f"{ch.name} -> {', '.join(sub)}")
        else:
            articulated.append(ch.name)

    return {
        "root": root.name,
        "node_count": len(nodes),
        "top_level_parts": articulated,
        "triangles": total_tris,
        "vertices": total_verts,
        "materials": sorted(mat_names),
        "team_color_materials": sorted(team_mats),
        "bounds_m_min": [round(min_v.x, 4), round(min_v.y, 4), round(min_v.z, 4)],
        "bounds_m_max": [round(max_v.x, 4), round(max_v.y, 4), round(max_v.z, 4)],
        "dimensions_m": [
            round(max_v.x - min_v.x, 4),
            round(max_v.y - min_v.y, 4),
            round(max_v.z - min_v.z, 4),
        ],
    }


def export_nura2_glb(root: bpy.types.Object, out_path: Path) -> Dict[str, object]:
    """
    Export the asset hierarchy as a clean, engine-ready glTF 2.0 binary (.glb).
    Temporarily swaps procedural AO/Noise links to clean scalar PBR sockets so every
    glTF viewer and nuRA2's R3D-03 renderer reads accurate albedo/metallic/roughness/emissive.
    """
    out_path.parent.mkdir(parents=True, exist_ok=True)
    stats = collect_hierarchy_stats(root)

    # Select only root and descendants
    bpy.ops.object.select_all(action="DESELECT")

    def select_tree(obj):
        obj.select_set(True)
        for ch in obj.children:
            select_tree(ch)

    select_tree(root)
    bpy.context.view_layer.objects.active = root

    # Create temporary glTF-clean duplicate materials so procedural Cycles mats remain untouched
    orig_mats: List[Tuple[bpy.types.Object, int, bpy.types.Material]] = []
    clean_cache: Dict[str, bpy.types.Material] = {}

    def swap_to_clean(obj):
        if obj.type == "MESH":
            for i, slot in enumerate(obj.material_slots):
                m = slot.material
                if m is None:
                    continue
                orig_mats.append((obj, i, m))
                if m.name not in clean_cache:
                    cm = bpy.data.materials.new(name=f"{m.name}__gltf")
                    cm.use_nodes = True
                    bsdf = cm.node_tree.nodes.get("Principled BSDF")
                    base = m.get("nura2_base_srgb", [0.5, 0.5, 0.5])
                    shade = float(m.get("nura2_team_shade", 1.0))
                    bsdf.inputs["Base Color"].default_value = rgb_lin(
                        min(1.0, base[0] * shade),
                        min(1.0, base[1] * shade),
                        min(1.0, base[2] * shade),
                    )
                    bsdf.inputs["Metallic"].default_value = float(m.get("nura2_metallic", 0.0))
                    bsdf.inputs["Roughness"].default_value = float(m.get("nura2_roughness", 0.5))
                    if "nura2_emission_srgb" in m:
                        em = m["nura2_emission_srgb"]
                        bsdf.inputs["Emission Color"].default_value = rgb_lin(em[0], em[1], em[2])
                        bsdf.inputs["Emission Strength"].default_value = float(m.get("nura2_emission_strength", 1.0))
                    cm["nura2_team_color"] = bool(m.get("nura2_team_color", False))
                    cm["nura2_material_id"] = m.name
                    clean_cache[m.name] = cm
                slot.material = clean_cache[m.name]
        for ch in obj.children:
            swap_to_clean(ch)

    swap_to_clean(root)
    try:
        bpy.ops.export_scene.gltf(
            filepath=str(out_path),
            export_format="GLB",
            use_selection=True,
            export_apply=True,
            export_yup=True,
            export_extras=True,
            export_materials="EXPORT",
            export_normals=True,
            export_texcoords=True,
        )
    finally:
        for obj, idx, m in orig_mats:
            obj.material_slots[idx].material = m
        for cm in clean_cache.values():
            bpy.data.materials.remove(cm, do_unlink=True)

    stats["glb_path"] = str(out_path)
    stats["glb_size_bytes"] = out_path.stat().st_size if out_path.exists() else 0
    return stats


def render_asset_suite(
    asset_id: str,
    root: bpy.types.Object,
    mats: Dict[str, bpy.types.Material],
    out_dir: Path,
    iso_target: Tuple[float, float, float],
    iso_ortho_scale: float,
    hero_cam_loc: Tuple[float, float, float],
    rear_cam_loc: Tuple[float, float, float],
    hero_target: Tuple[float, float, float],
    alt_team_color: Optional[str] = None,
    alt_cam_loc: Optional[Tuple[float, float, float]] = None,
    samples_iso: int = 40,
    samples_hero: int = 64,
    res_iso: int = 512,
    res_hero: int = 768,
    stage_prefix: str = "",
) -> Dict[str, object]:
    """
    Run automated rendering & engine-ready glTF 2.0 (.glb) export for an asset.
    When stage_prefix == 'stage1', saves only the Stage-1 Iso + Hero snapshot
    for Before/After legacy-parity comparison. Otherwise runs the full final suite.
    """
    out_dir.mkdir(parents=True, exist_ok=True)
    scene = bpy.context.scene

    if stage_prefix == "stage1":
        stats = collect_hierarchy_stats(root)
        dev = configure_render_engine(samples=max(24, samples_iso // 2), res_x=res_iso, res_y=res_iso, transparent=True)
        setup_world_lighting("iso_match")
        cam_iso = setup_ra2_iso_camera(target=iso_target, ortho_scale=iso_ortho_scale, yaw_deg=-45.0, elev_deg=30.0)
        scene.render.filepath = str(out_dir / f"{asset_id}_stage1_iso.png")
        bpy.ops.render.render(write_still=True)
        bpy.data.objects.remove(cam_iso, do_unlink=True)

        floor = add_studio_floor(radius=14.0)
        configure_render_engine(samples=max(32, samples_hero // 2), res_x=512, res_y=512, transparent=False)
        setup_world_lighting("studio")
        cam_h = setup_perspective_camera("Cam_Stage1_Hero", hero_cam_loc, hero_target, lens_mm=56.0)
        scene.render.filepath = str(out_dir / f"{asset_id}_stage1_hero.png")
        bpy.ops.render.render(write_still=True)
        for obj in (floor, cam_h):
            if obj and obj.name in bpy.data.objects:
                bpy.data.objects.remove(obj, do_unlink=True)
        stats["render_device"] = dev
        (out_dir / f"{asset_id}_stage1_stats.json").write_text(json.dumps(stats, indent=2), encoding="utf-8")
        return stats

    # 1. Export clean glTF 2.0 (.glb) first (before adding studio floor)
    stats = export_nura2_glb(root, out_dir / f"{asset_id}.glb")

    # 2. Exact RA2 Isometric Match render (transparent background, RA2 sun lighting)
    dev = configure_render_engine(samples=samples_iso, res_x=res_iso, res_y=res_iso, transparent=True)
    setup_world_lighting("iso_match")
    cam_iso = setup_ra2_iso_camera(target=iso_target, ortho_scale=iso_ortho_scale, yaw_deg=-45.0, elev_deg=30.0)
    scene.render.filepath = str(out_dir / f"{asset_id}_iso_match.png")
    bpy.ops.render.render(write_still=True)

    # 3. Studio Hero 3/4 Perspective render (Cycles OptiX on dark studio turntable)
    floor = add_studio_floor(radius=14.0)
    configure_render_engine(samples=samples_hero, res_x=res_hero, res_y=res_hero, transparent=False)
    setup_world_lighting("studio")
    cam_hero = setup_perspective_camera("Cam_Hero34", hero_cam_loc, hero_target, lens_mm=56.0)
    scene.render.filepath = str(out_dir / f"{asset_id}_hero_34.png")
    bpy.ops.render.render(write_still=True)

    # 4. Opposite Rear 3/4 Perspective render (360-degree full-3D proof)
    cam_rear = setup_perspective_camera("Cam_Rear34", rear_cam_loc, hero_target, lens_mm=56.0)
    scene.render.filepath = str(out_dir / f"{asset_id}_rear_34.png")
    bpy.ops.render.render(write_still=True)

    # 5. Alternate Panel: Dynamic Faction Remap Swatch OR Opposite Side 3/4 (for neutral assets)
    cam_alt = None
    configure_render_engine(samples=max(32, samples_hero // 2), res_x=512, res_y=512, transparent=False)
    if alt_team_color is not None:
        apply_team_color(mats, alt_team_color)
        scene.camera = cam_hero
        scene.render.filepath = str(out_dir / f"{asset_id}_swatch_{alt_team_color}.png")
        bpy.ops.render.render(write_still=True)
    else:
        alt_loc = alt_cam_loc or (hero_cam_loc[0], -hero_cam_loc[1], hero_cam_loc[2] * 0.92)
        cam_alt = setup_perspective_camera("Cam_Alt34", alt_loc, hero_target, lens_mm=56.0)
        scene.render.filepath = str(out_dir / f"{asset_id}_alt_angle.png")
        bpy.ops.render.render(write_still=True)

    for obj in (floor, cam_iso, cam_hero, cam_rear, cam_alt):
        if obj and obj.name in bpy.data.objects:
            bpy.data.objects.remove(obj, do_unlink=True)

    stats["render_device"] = dev
    stats["alt_team_color"] = alt_team_color
    (out_dir / f"{asset_id}_model_stats.json").write_text(json.dumps(stats, indent=2), encoding="utf-8")
    return stats
