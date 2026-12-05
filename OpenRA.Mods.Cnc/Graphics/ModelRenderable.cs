#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Numerics;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Primitives;

namespace OpenRA.Mods.Cnc.Graphics
{
	public class ModelRenderable : IPalettedRenderable, IModifyableRenderable, IFreezableRenderable
	{
		readonly ModelRenderer renderer;
		readonly IEnumerable<ModelAnimation> models;
		readonly WRot camera;
		readonly WRot lightSource;
		readonly ImmutableArray<float> lightAmbientColor;
		readonly ImmutableArray<float> lightDiffuseColor;
		readonly PaletteReference normalsPalette;
		readonly PaletteReference shadowPalette;
		readonly float scale;

		public ModelRenderable(
			ModelRenderer renderer, IEnumerable<ModelAnimation> models, WPos pos, int zOffset, in WRot camera, float scale,
			in WRot lightSource, ImmutableArray<float> lightAmbientColor, ImmutableArray<float> lightDiffuseColor,
			PaletteReference color, PaletteReference normals, PaletteReference shadow)
			: this(renderer, models, pos, zOffset, camera, scale,
				lightSource, lightAmbientColor, lightDiffuseColor,
				color, normals, shadow, 1f,
				Vector3.One, TintModifiers.None, false)
		{ }

		public ModelRenderable(
			ModelRenderer renderer, IEnumerable<ModelAnimation> models, WPos pos, int zOffset, in WRot camera, float scale,
			in WRot lightSource, ImmutableArray<float> lightAmbientColor, ImmutableArray<float> lightDiffuseColor,
			PaletteReference color, PaletteReference normals, PaletteReference shadow,
			float alpha, in Vector3 tint, TintModifiers tintModifiers, bool isDecoration = false)
		{
			this.renderer = renderer;
			this.models = models;
			Pos = pos;
			ZOffset = zOffset;
			this.scale = scale;
			this.camera = camera;
			this.lightSource = lightSource;
			this.lightAmbientColor = lightAmbientColor;
			this.lightDiffuseColor = lightDiffuseColor;
			Palette = color;
			normalsPalette = normals;
			shadowPalette = shadow;
			Alpha = alpha;
			Tint = tint;
			TintModifiers = tintModifiers;
			IsDecoration = isDecoration;
		}

		public WPos Pos { get; }
		public PaletteReference Palette { get; }
		public int ZOffset { get; }
		public bool IsDecoration { get; }

		public float Alpha { get; }
		public Vector3 Tint { get; }
		public TintModifiers TintModifiers { get; }

		public IPalettedRenderable WithPalette(PaletteReference newPalette)
		{
			return new ModelRenderable(
				renderer, models, Pos, ZOffset, camera, scale,
				lightSource, lightAmbientColor, lightDiffuseColor,
				newPalette, normalsPalette, shadowPalette, Alpha, Tint, TintModifiers, IsDecoration);
		}

		public IRenderable WithZOffset(int newOffset)
		{
			return new ModelRenderable(
				renderer, models, Pos, newOffset, camera, scale,
				lightSource, lightAmbientColor, lightDiffuseColor,
				Palette, normalsPalette, shadowPalette, Alpha, Tint, TintModifiers, IsDecoration);
		}

		public IRenderable OffsetBy(in WVec vec)
		{
			return new ModelRenderable(
				renderer, models, Pos + vec, ZOffset, camera, scale,
				lightSource, lightAmbientColor, lightDiffuseColor,
				Palette, normalsPalette, shadowPalette, Alpha, Tint, TintModifiers, IsDecoration);
		}

		public IRenderable AsDecoration()
		{
			return new ModelRenderable(
				renderer, models, Pos, ZOffset, camera, scale,
				lightSource, lightAmbientColor, lightDiffuseColor,
				Palette, normalsPalette, shadowPalette, Alpha, Tint, TintModifiers, true);
		}

		public IModifyableRenderable WithAlpha(float newAlpha)
		{
			return new ModelRenderable(
				renderer, models, Pos, ZOffset, camera, scale,
				lightSource, lightAmbientColor, lightDiffuseColor,
				Palette, normalsPalette, shadowPalette, newAlpha, Tint, TintModifiers, IsDecoration);
		}

		public IModifyableRenderable WithTint(in Vector3 newTint, TintModifiers newTintModifiers)
		{
			return new ModelRenderable(
				renderer, models, Pos, ZOffset, camera, scale,
				lightSource, lightAmbientColor, lightDiffuseColor,
				Palette, normalsPalette, shadowPalette, Alpha, newTint, newTintModifiers, IsDecoration);
		}

		public IRenderable Freeze()
		{
			var frozenModels = models.Select(m => m.Snapshot()).ToArray();
			return new ModelRenderable(
				renderer, frozenModels, Pos, ZOffset, camera, scale,
				lightSource, lightAmbientColor, lightDiffuseColor,
				Palette, normalsPalette, shadowPalette, Alpha, Tint, TintModifiers, IsDecoration);
		}

		public IFinalizedRenderable PrepareRender(WorldRenderer wr)
		{
			return new FinalizedModelRenderable(wr, this);
		}

		sealed class FinalizedModelRenderable : IFinalizedRenderable
		{
			readonly ModelRenderable model;
			readonly ModelAnimation[] visibleModels;
			readonly ModelRenderProxy renderProxy;
			(Rectangle Bounds, Vector2 Z)? cachedScreen3DBounds;
			bool renderStateCached;
			Vector3 cachedPxOrigin;
			Vector3 cachedTint;
			float cachedGroundZ;
			float cachedAlpha;
			bool cachedReplaceColor;

			public FinalizedModelRenderable(WorldRenderer wr, ModelRenderable model)
			{
				this.model = model;
				List<ModelAnimation> draw = null;
				foreach (var v in model.models)
				{
					if (!v.IsVisible)
						continue;

					draw ??= [];
					draw.Add(v);
				}

				if (draw == null)
					return;

				visibleModels = draw.ToArray();
				var map = wr.World.Map;
				var groundOrientation = map.TerrainOrientation(map.CellContaining(model.Pos));
				var pxOrigin = wr.ScreenPosition(model.Pos);
				var subpixelOffset = new Vector2(pxOrigin.X - MathF.Round(pxOrigin.X), pxOrigin.Y - MathF.Round(pxOrigin.Y));
				renderProxy = model.renderer.RenderAsync(
					wr, visibleModels, model.camera, model.scale, groundOrientation, model.lightSource,
					model.lightAmbientColor, model.lightDiffuseColor,
					model.Palette, model.normalsPalette, model.shadowPalette, subpixelOffset);
			}

			public void Render(WorldRenderer wr)
			{
				if (renderProxy == null)
					return;

				var depthPass = Game.Renderer.WorldSpriteRenderer.CurrentDepthPass;
				if (depthPass == SpriteRenderer.DepthPass.Opaque && model.Alpha < 0.99f)
					return;

				if (depthPass == SpriteRenderer.DepthPass.Translucent
					&& renderProxy.SpriteScale >= 1f
					&& (model.TintModifiers & TintModifiers.ReplaceColor) != 0 && model.Alpha >= 0.99f)
					return;

				if (!renderStateCached)
				{
					var map = wr.World.Map;
					var groundPos = model.Pos - new WVec(0, 0, map.DistanceAboveTerrain(model.Pos).Length);
					cachedGroundZ = (float)map.Rules.TerrainInfo.TileSize.Height * (groundPos.Z - model.Pos.Z) / map.Grid.TileScale;
					var origin = wr.Screen3DPosition(model.Pos);

					// HACK: We don't have enough texture channels to pass the depth data to the shader
					// so for now just offset everything forward so that the back corner is rendered at pos.
					origin -= new Vector3(0, 0, Screen3DBounds(wr).Z.X);

					// HACK: The previous hack isn't sufficient for the ramp type that is half flat and half
					// sloped towards the camera. Offset it by another half cell to avoid clipping.
					var cell = map.CellContaining(model.Pos);
					if (map.Ramp.Contains(cell) && map.Ramp[cell] == 7)
						origin += new Vector3(0, 0, 0.5f * map.Rules.TerrainInfo.TileSize.Height);

					cachedPxOrigin = origin;

					var t = model.Tint;
					if (wr.TerrainLighting != null && (model.TintModifiers & TintModifiers.IgnoreWorldTint) == 0)
						t *= wr.TerrainLighting.TintAt(model.Pos);
					cachedTint = t;

					// Shader interprets negative alpha as a flag to use the tint colour directly instead of multiplying the sprite colour
					cachedReplaceColor = (model.TintModifiers & TintModifiers.ReplaceColor) != 0;
					cachedAlpha = cachedReplaceColor ? -model.Alpha : model.Alpha;
					renderStateCached = true;
				}

				var wrsr = Game.Renderer.WorldRgbaSpriteRenderer;
				var pxOrigin = cachedPxOrigin;
				var groundZ = cachedGroundZ;
				if (!cachedReplaceColor && renderProxy.ShadowSprite != null && depthPass != SpriteRenderer.DepthPass.Opaque)
				{
					// Offset the shadow slightly behind the model in depth so translucent-pass
					// depth testing (GL_LEQUAL) never paints the shadow on top of the model itself.
					var shadowOrigin = pxOrigin - groundZ * new Vector3(renderProxy.ShadowDirection, 1, 0) - new Vector3(0, 0, 0.5f);
					var psb = renderProxy.ProjectedShadowBounds;
					var sa = shadowOrigin + psb[0];
					var sb = shadowOrigin + psb[2];
					var sc = shadowOrigin + psb[1];
					var sd = shadowOrigin + psb[3];
					wrsr.DrawSprite(renderProxy.ShadowSprite, sa, sb, sc, sd, cachedTint, cachedAlpha);
				}

				var spriteScale = renderProxy.SpriteScale;
				var drawOrigin = spriteScale < 1f
					? new Vector3(MathF.Round(pxOrigin.X), MathF.Round(pxOrigin.Y), pxOrigin.Z)
					: pxOrigin;
				wrsr.DrawSprite(renderProxy.Sprite, drawOrigin - 0.5f * spriteScale * renderProxy.Sprite.Size, spriteScale, cachedTint, cachedAlpha);
			}

			public void RenderDebugGeometry(WorldRenderer wr)
			{
				if (renderProxy == null)
					return;

				var groundPos = model.Pos - new WVec(0, 0, wr.World.Map.DistanceAboveTerrain(model.Pos).Length);
				var groundZ = wr.World.Map.Rules.TerrainInfo.TileSize.Height * (groundPos.Z - model.Pos.Z) / 1024f;
				var pxOrigin = wr.Screen3DPosition(model.Pos);

				// Draw sprite rect
				var spriteScale = renderProxy.SpriteScale;
				var offset = pxOrigin + spriteScale * (renderProxy.Sprite.Offset - 0.5f * renderProxy.Sprite.Size);
				var tl = wr.Viewport.WorldToViewPx(int2.FromVector(offset));
				var br = wr.Viewport.WorldToViewPx(int2.FromVector(offset + spriteScale * renderProxy.Sprite.Size));
				Game.Renderer.RgbaColorRenderer.DrawRect(tl.ToVector3(), br.ToVector3(), 1, Color.Red);

				// Draw transformed shadow sprite rect
				if (renderProxy.ShadowSprite != null)
				{
					var shadowOrigin = pxOrigin - groundZ * new Vector3(renderProxy.ShadowDirection, 1, 0);
					var c = Color.Purple;
					var psb = renderProxy.ProjectedShadowBounds;

					Game.Renderer.RgbaColorRenderer.DrawPolygon(
					[
						wr.Viewport.WorldToViewPx(shadowOrigin + psb[1]).ToVector3(),
						wr.Viewport.WorldToViewPx(shadowOrigin + psb[3]).ToVector3(),
						wr.Viewport.WorldToViewPx(shadowOrigin + psb[0]).ToVector3(),
						wr.Viewport.WorldToViewPx(shadowOrigin + psb[2]).ToVector3()
					], 1, c);
				}

				// Draw bounding box
				var draw = model.models.Where(v => v.IsVisible);
				var scaleTransform = Util.ScaleMatrix(model.scale, model.scale, model.scale);
				var cameraTransform = Util.MakeFloatMatrix(model.camera.AsMatrix());

				foreach (var v in draw)
				{
					var bounds = v.Model.Bounds(v.FrameFunc());
					var rotation = Util.MakeFloatMatrix(v.RotationFunc().AsMatrix());
					var worldTransform = Util.MatrixMultiply(scaleTransform, rotation);

					var pxPos = pxOrigin + wr.ScreenVectorComponents(v.OffsetFunc());
					var screenTransform = Util.MatrixMultiply(cameraTransform, worldTransform);
					DrawBoundsBox(wr, pxPos, screenTransform, bounds, 1, Color.Yellow);
				}
			}

			static readonly uint[] CornerXIndex = [0, 0, 0, 0, 3, 3, 3, 3];
			static readonly uint[] CornerYIndex = [1, 1, 4, 4, 1, 1, 4, 4];
			static readonly uint[] CornerZIndex = [2, 5, 2, 5, 2, 5, 2, 5];
			static void DrawBoundsBox(WorldRenderer wr, in Vector3 pxPos, float[] transform, float[] bounds, float width, Color c)
			{
				var cr = Game.Renderer.RgbaColorRenderer;
				var corners = new Vector2[8];
				for (var i = 0; i < 8; i++)
				{
					var vec = new[] { bounds[CornerXIndex[i]], bounds[CornerYIndex[i]], bounds[CornerZIndex[i]], 1 };
					var screen = Util.MatrixVectorMultiply(transform, vec);
					corners[i] = wr.Viewport.WorldToViewPx(pxPos + new Vector3(screen[0], screen[1], screen[2])).ToVector2();
				}

				// Front face
				cr.DrawPolygon([corners[0], corners[1], corners[3], corners[2]], width, c);

				// Back face
				cr.DrawPolygon([corners[4], corners[5], corners[7], corners[6]], width, c);

				// Horizontal edges
				cr.DrawLine(corners[0], corners[4], width, c);
				cr.DrawLine(corners[1], corners[5], width, c);
				cr.DrawLine(corners[2], corners[6], width, c);
				cr.DrawLine(corners[3], corners[7], width, c);
			}

			public Rectangle ScreenBounds(WorldRenderer wr)
			{
				return Screen3DBounds(wr).Bounds;
			}

			(Rectangle Bounds, Vector2 Z) Screen3DBounds(WorldRenderer wr)
			{
				if (cachedScreen3DBounds.HasValue)
					return cachedScreen3DBounds.Value;

				if (visibleModels == null || visibleModels.Length == 0)
				{
					cachedScreen3DBounds = (Rectangle.Empty, Vector2.Zero);
					return cachedScreen3DBounds.Value;
				}

				var pxOrigin = wr.ScreenPosition(model.Pos).AsVector3();
				var scaleTransform = Matrix4x4.CreateScale(model.scale, model.scale, model.scale);
				var cameraTransform = Util.MakeMatrix4x4(model.camera.AsMatrix());
				var scaleCameraTransform = scaleTransform * cameraTransform;

				var min = new Vector3(float.MaxValue);
				var max = new Vector3(float.MinValue);

				for (var m = 0; m < visibleModels.Length; m++)
				{
					var v = visibleModels[m];
					var bounds = v.Model.Bounds(v.FrameFunc());
					var rotation = Util.MakeMatrix4x4(v.RotationFunc().AsMatrix());

					// Column-major: cameraTransform * (scaleTransform * rotation) == Row-major: rotation * scaleTransform * cameraTransform
					var screenTransform = rotation * scaleCameraTransform;
					var pxPos = pxOrigin + wr.ScreenVectorComponents(v.OffsetFunc());

					Util.TransformAABB(screenTransform, bounds, out var bMin, out var bMax);
					min = Vector3.Min(min, pxPos + bMin);
					max = Vector3.Max(max, pxPos + bMax);
				}

				cachedScreen3DBounds = (Rectangle.FromLTRB((int)min.X, (int)min.Y, (int)max.X, (int)max.Y), new Vector2(min.Z, max.Z));
				return cachedScreen3DBounds.Value;
			}
		}
	}
}
