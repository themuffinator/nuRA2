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

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Numerics;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Primitives;

namespace OpenRA.Mods.Cnc.Graphics
{
	public class UIModelRenderable : IRenderable, IPalettedRenderable
	{
		readonly ModelRenderer renderer;
		readonly IEnumerable<ModelAnimation> models;
		readonly int2 screenPos;
		readonly WRot camera;
		readonly WRot lightSource;
		readonly ImmutableArray<float> lightAmbientColor;
		readonly ImmutableArray<float> lightDiffuseColor;
		readonly PaletteReference normalsPalette;
		readonly PaletteReference shadowPalette;
		readonly float scale;

		public UIModelRenderable(
			ModelRenderer renderer, IEnumerable<ModelAnimation> models, WPos effectiveWorldPos, int2 screenPos, int zOffset,
			in WRot camera, float scale, in WRot lightSource, ImmutableArray<float> lightAmbientColor, ImmutableArray<float> lightDiffuseColor,
			PaletteReference color, PaletteReference normals, PaletteReference shadow)
		{
			this.renderer = renderer;
			this.models = models;
			Pos = effectiveWorldPos;
			this.screenPos = screenPos;
			ZOffset = zOffset;
			this.scale = scale;
			this.camera = camera;
			this.lightSource = lightSource;
			this.lightAmbientColor = lightAmbientColor;
			this.lightDiffuseColor = lightDiffuseColor;
			Palette = color;
			normalsPalette = normals;
			shadowPalette = shadow;
		}

		public WPos Pos { get; }
		public PaletteReference Palette { get; }
		public int ZOffset { get; }
		public bool IsDecoration => false;

		public IPalettedRenderable WithPalette(PaletteReference newPalette)
		{
			return new UIModelRenderable(
				renderer, models, Pos, screenPos, ZOffset, camera, scale,
				lightSource, lightAmbientColor, lightDiffuseColor,
				newPalette, normalsPalette, shadowPalette);
		}

		public IRenderable WithZOffset(int newOffset) { return this; }
		public IRenderable OffsetBy(in WVec vec) { return this; }
		public IRenderable AsDecoration() { return this; }

		public IFinalizedRenderable PrepareRender(WorldRenderer wr)
		{
			return new FinalizedUIModelRenderable(wr, this);
		}

		sealed class FinalizedUIModelRenderable : IFinalizedRenderable
		{
			readonly UIModelRenderable model;
			readonly ModelRenderProxy renderProxy;

			public FinalizedUIModelRenderable(WorldRenderer wr, UIModelRenderable model)
			{
				this.model = model;
				var draw = model.models.Where(v => v.IsVisible).ToArray();
				if (draw.Length == 0)
					return;

				renderProxy = model.renderer.RenderAsync(
					wr, draw, model.camera, model.scale, WRot.None, model.lightSource,
					model.lightAmbientColor, model.lightDiffuseColor,
					model.Palette, model.normalsPalette, model.shadowPalette);
			}

			public void Render(WorldRenderer wr)
			{
				if (renderProxy == null)
					return;

				var pxOrigin = model.screenPos.ToVector3();
				if (renderProxy.ShadowSprite != null)
				{
					var psb = renderProxy.ProjectedShadowBounds;
					var sa = pxOrigin + psb[0];
					var sb = pxOrigin + psb[2];
					var sc = pxOrigin + psb[1];
					var sd = pxOrigin + psb[3];
					Game.Renderer.RgbaSpriteRenderer.DrawSprite(renderProxy.ShadowSprite, sa, sb, sc, sd, Vector3.One, 1f);
				}

				var spriteScale = renderProxy.SpriteScale;
				Game.Renderer.RgbaSpriteRenderer.DrawSprite(
					renderProxy.Sprite,
					pxOrigin - 0.5f * spriteScale * renderProxy.Sprite.Size,
					spriteScale);
			}

			public void RenderDebugGeometry(WorldRenderer wr) { }

			public Rectangle ScreenBounds(WorldRenderer wr)
			{
				return Screen3DBounds(wr).Bounds;
			}

			(Rectangle Bounds, Vector2 Z) Screen3DBounds(WorldRenderer wr)
			{
				var pxOrigin = model.screenPos.ToVector3();
				var scaleTransform = Matrix4x4.CreateScale(model.scale, model.scale, model.scale);
				var cameraTransform = Util.MakeMatrix4x4(model.camera.AsMatrix());
				var scaleCamera = scaleTransform * cameraTransform;

				var min = new Vector3(float.MaxValue);
				var max = new Vector3(float.MinValue);
				var anyVisible = false;

				foreach (var v in model.models)
				{
					if (!v.IsVisible)
						continue;

					anyVisible = true;
					var bounds = v.Model.Bounds(v.FrameFunc());
					var rotation = Util.MakeMatrix4x4(v.RotationFunc().AsMatrix());

					// Column-major: cameraTransform * (scaleTransform * rotation) == Row-major: rotation * scaleTransform * cameraTransform
					var screenTransform = rotation * scaleCamera;
					Util.TransformAABB(screenTransform, bounds, out var modelMin, out var modelMax);

					var pxPos = pxOrigin + wr.ScreenVectorComponents(v.OffsetFunc());
					min = Vector3.Min(min, pxPos + modelMin);
					max = Vector3.Max(max, pxPos + modelMax);
				}

				if (!anyVisible)
					return (Rectangle.Empty, Vector2.Zero);

				return (Rectangle.FromLTRB((int)min.X, (int)min.Y, (int)max.X, (int)max.Y), new Vector2(min.Z, max.Z));
			}
		}
	}
}
