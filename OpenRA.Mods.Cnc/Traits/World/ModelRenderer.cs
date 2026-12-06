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
using OpenRA.Mods.Cnc.FileFormats;
using OpenRA.Mods.Cnc.Graphics;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Cnc.Traits
{
	public class ModelRenderProxy
	{
		public readonly Sprite Sprite;
		public readonly Sprite ShadowSprite;
		public readonly float ShadowDirection;
		public readonly Vector3[] ProjectedShadowBounds;
		public readonly float SpriteScale;
		public readonly float MinZ;

		public ModelRenderProxy(Sprite sprite, Sprite shadowSprite, Vector3[] projectedShadowBounds, float shadowDirection, float spriteScale = 1f, float minZ = 0f)
		{
			Sprite = sprite;
			ShadowSprite = shadowSprite;
			ProjectedShadowBounds = projectedShadowBounds;
			ShadowDirection = shadowDirection;
			SpriteScale = spriteScale;
			MinZ = minZ;
		}
	}

	[TraitLocation(SystemActors.World | SystemActors.EditorWorld)]
	[Desc("Render voxels")]
	public class ModelRendererInfo : TraitInfo, Requires<IModelCacheInfo>
	{
		public readonly int RenderBufferSize = 2048;
		public override object Create(ActorInitializer init) { return new ModelRenderer(this, init.Self); }
	}

	public sealed class ModelRenderer : IDisposable, IRenderer, INotifyActorDisposing
	{
		readonly record struct RenderCommand(
			ModelRenderData RenderData,
			Matrix4x4 Transform,
			Vector4 LightDirection,
			ImmutableArray<float> AmbientLight,
			ImmutableArray<float> DiffuseLight,
			float ColorPaletteTextureIndex,
			float NormalsPaletteTextureIndex);

		readonly struct PreparedModel
		{
			public readonly ModelAnimation Animation;
			public readonly Matrix4x4 Rotations;
			public readonly Matrix4x4 WorldTransform;
			public readonly uint Frame;

			public PreparedModel(ModelAnimation animation, in Matrix4x4 rotations, in Matrix4x4 worldTransform, uint frame)
			{
				Animation = animation;
				Rotations = rotations;
				WorldTransform = worldTransform;
				Frame = frame;
			}
		}

		// Static constants
		static readonly ImmutableArray<float> ShadowDiffuse = [0, 0, 0];
		static readonly ImmutableArray<float> ShadowAmbient = [1, 1, 1];
		static readonly Vector2 SpritePadding = new(4, 4);
		static readonly Vector4 ZeroVector = new(0, 0, 0, 1);
		static readonly Vector4 ZVector = new(0, 0, 1, 1);
		static readonly Matrix4x4 FlipMtx = Matrix4x4.CreateScale(1, -1, 1);
		static readonly Matrix4x4 ShadowScaleFlipMtx = Matrix4x4.CreateScale(2, -2, 2);
		static readonly Vector4 GroundNormal = new(0, 0, 1, 1);

		readonly Renderer renderer;
		readonly IShader shader;
		public readonly IModelCache ModelCache;

		readonly Dictionary<Sheet, IFrameBuffer> mappedBuffers = [];
		readonly Stack<KeyValuePair<Sheet, IFrameBuffer>> unmappedBuffers = [];
		readonly Dictionary<Sheet, List<RenderCommand>> renderCommandsBySheet = [];
		readonly List<Sheet> renderSheetOrder = [];
		readonly List<PreparedModel> preparedModels = [];
		readonly string tsNormalsPaletteName;
		readonly string ra2NormalsPaletteName;
		readonly int sheetSize;

		SheetBuilder sheetBuilderForFrame;
		bool isInFrame;
		bool disposed;

		public void SetPalette(HardwarePalette palette)
		{
			shader.SetTexture("Palette", palette.Texture);
			shader.SetVec("PaletteRows", palette.Height);
		}

		public ModelRenderer(ModelRendererInfo info, Actor self)
		{
			renderer = Game.Renderer;
			shader = renderer.CreateShader(new ModelShaderBindings());
			renderer.WorldRenderers = renderer.WorldRenderers.Append(this).ToArray();

			ModelCache = self.Trait<IModelCache>();

			var normalsPalettes = self.Info.TraitInfos<VoxelNormalsPaletteInfo>();
			tsNormalsPaletteName = normalsPalettes.FirstOrDefault(p => p.Type == NormalType.TiberianSun)?.Name;
			ra2NormalsPaletteName = normalsPalettes.FirstOrDefault(p => p.Type == NormalType.RedAlert2)?.Name;

			sheetSize = info.RenderBufferSize;
			var a = 2f / sheetSize;
			var view = new[]
			{
				a, 0, 0, 0,
				0, -a, 0, 0,
				0, 0, -2 * a, 0,
				-1, 1, 0, 1
			};

			shader.SetMatrix("View", view);
		}

		public static int ResolveVoxelSupersampleFactor(AntiAliasingMode mode, Vector2 tl, Vector2 br, int sheetSize)
		{
			if (mode == AntiAliasingMode.Off)
				return 1;

			// Guard against oversized custom models overflowing a single render sheet when 2x supersampled.
			var width = (br.X - tl.X) * 2f;
			var height = (br.Y - tl.Y) * 2f;
			return width < sheetSize - 16 && height < sheetSize - 16 ? 2 : 1;
		}

		public static void CalculateSupersampledSpriteGeometry(
			Vector2 tl, Vector2 br, int supersample, out Size spriteSize, out int2 spriteOffset)
		{
			CalculateSpriteGeometry(tl, br, 1f, out var baseSize, out var baseOffset);
			spriteSize = new Size(baseSize.Width * supersample, baseSize.Height * supersample);
			spriteOffset = baseOffset * supersample;
		}

		static TextureScaleFilter DesiredSheetFilter => (Game.Settings?.Graphics?.AntiAliasing ?? AntiAliasingMode.Off) != AntiAliasingMode.Off
			? TextureScaleFilter.Linear
			: TextureScaleFilter.Nearest;

		public ModelRenderProxy RenderAsync(
			WorldRenderer wr, IEnumerable<ModelAnimation> models, in WRot camera, float scale,
			in WRot groundOrientation, in WRot lightSource, ImmutableArray<float> lightAmbientColor, ImmutableArray<float> lightDiffuseColor,
			PaletteReference color, PaletteReference normals, PaletteReference shadowPalette, Vector2 subpixelOffset = default)
		{
			if (!isInFrame)
				throw new InvalidOperationException("BeginFrame has not been called. You cannot render until a frame has been started.");

			// Correct for inverted y-axis
			var scaleTransform = Matrix4x4.CreateScale(scale, scale, scale);

			// Correct for bogus light source definition
			var lightYaw = Util.MakeMatrix4x4(new WRot(WAngle.Zero, WAngle.Zero, -lightSource.Yaw).AsMatrix());
			var lightPitch = Util.MakeMatrix4x4(new WRot(WAngle.Zero, -lightSource.Pitch, WAngle.Zero).AsMatrix());
			var ground = Util.MakeMatrix4x4(groundOrientation.AsMatrix());
			if (!Matrix4x4.Invert(ground, out var invGround))
				invGround = Matrix4x4.Identity;

			// Column-major: (lightPitch * lightYaw) * invGround == Row-major: invGround * lightYaw * lightPitch
			var shadowTransform = invGround * lightYaw * lightPitch;
			var groundNormal = Vector4.Transform(GroundNormal, ground);

			if (!Matrix4x4.Invert(shadowTransform, out var invShadowTransform))
				invShadowTransform = Matrix4x4.Identity;

			var cameraTransform = Util.MakeMatrix4x4(camera.AsMatrix());
			if (!Matrix4x4.Invert(cameraTransform, out var invCameraTransform))
				invCameraTransform = Matrix4x4.Identity;

			// Sprite rectangle
			var tl = new Vector2(float.MaxValue, float.MaxValue);
			var br = new Vector2(float.MinValue, float.MinValue);

			// Shadow sprite rectangle
			var stl = new Vector2(float.MaxValue, float.MaxValue);
			var sbr = new Vector2(float.MinValue, float.MinValue);
			var hasShadow = false;
			var scaleCameraTransform = scaleTransform * cameraTransform;
			var minZ = float.MaxValue;

			preparedModels.Clear();
			foreach (var m in models)
			{
				if (!m.IsVisible)
					continue;

				// Convert screen offset back to world coords
				var sv = wr.ScreenVectorComponents(m.OffsetFunc());
				var offsetVec = Vector4.Transform(new Vector4(sv, 1f), invCameraTransform);
				var offsetTransform = Matrix4x4.CreateTranslation(offsetVec.X, offsetVec.Y, offsetVec.Z);

				var rotations = Util.MakeMatrix4x4(m.RotationFunc().AsMatrix());

				// Column-major: offsetTransform * (scaleTransform * rotations) == Row-major: rotations * scaleTransform * offsetTransform
				var worldTransform = rotations * scaleTransform * offsetTransform;

				var frame = m.FrameFunc();
				preparedModels.Add(new PreparedModel(m, rotations, worldTransform, frame));

				var bounds = m.Model.Bounds(frame);
				Util.TransformAABB(rotations * scaleCameraTransform, bounds, out var bMin, out _);
				minZ = MathF.Min(minZ, sv.Z + bMin.Z);

				Util.TransformAABB(worldTransform, bounds, out var worldMin, out var worldMax);

				Span<float> worldBounds = [worldMin.X, worldMin.Y, worldMin.Z, worldMax.X, worldMax.Y, worldMax.Z];
				Util.TransformAABB(cameraTransform, worldBounds, out var screenMin, out var screenMax);

				// Aggregate bounds rects
				tl = Vector2.Min(tl, new Vector2(screenMin.X, screenMin.Y));
				br = Vector2.Max(br, new Vector2(screenMax.X, screenMax.Y));

				if (m.ShowShadow)
				{
					hasShadow = true;
					Util.TransformAABB(shadowTransform, worldBounds, out var shadowMin, out var shadowMax);
					stl = Vector2.Min(stl, new Vector2(shadowMin.X, shadowMin.Y));
					sbr = Vector2.Max(sbr, new Vector2(shadowMax.X, shadowMax.Y));
				}
			}

			if (preparedModels.Count == 0)
				return null;

			// Inflate rects to ensure rendering is within bounds
			tl -= SpritePadding;
			br += SpritePadding;

			Vector3[] screenCorners = null;
			Sprite shadowSprite = null;
			var shadowCorrectionTransform = Matrix4x4.Identity;
			sheetBuilderForFrame ??= new SheetBuilder(SheetType.BGRA, AllocateSheet);

			var aaMode = Game.Settings?.Graphics?.AntiAliasing ?? AntiAliasingMode.Off;
			var voxelSupersample = ResolveVoxelSupersampleFactor(aaMode, tl, br, sheetSize);
			CalculateSupersampledSpriteGeometry(tl, br, voxelSupersample, out var spriteSize, out var spriteOffset);
			var sprite = sheetBuilderForFrame.Allocate(spriteSize, 0, spriteOffset.ToVector3());
			var sb = sprite.Bounds;
			var spriteCenter = new Vector2(sb.Left + sb.Width / 2, sb.Top + sb.Height / 2);
			var subpixelShift = voxelSupersample > 1 ? subpixelOffset * voxelSupersample : Vector2.Zero;
			var translateMtx = Matrix4x4.CreateTranslation(
				spriteCenter.X - spriteOffset.X + subpixelShift.X,
				sheetSize - (spriteCenter.Y - spriteOffset.Y + subpixelShift.Y),
				0);

			// Column-major: translateMtx * FlipMtx == Row-major: FlipMtx * translateMtx
			var flipMtx = voxelSupersample > 1 ? ShadowScaleFlipMtx : FlipMtx;
			var correctionTransform = flipMtx * translateMtx;

			if (hasShadow)
			{
				stl -= SpritePadding;
				sbr += SpritePadding;

				// Column-major: cameraTransform * invShadowTransform == Row-major: invShadowTransform * cameraTransform
				var shadowScreenTransform = invShadowTransform * cameraTransform;
				var shadowGroundNormal = Vector4.Transform(groundNormal, shadowTransform);
				var invNormalZ = MathF.Abs(shadowGroundNormal.Z) > 1e-6f ? 1f / shadowGroundNormal.Z : 0f;

				// Corners of the shadow quad, in shadow-space
				Span<Vector4> corners =
				[
					new Vector4(stl.X, stl.Y, 0, 1),
					new Vector4(sbr.X, sbr.Y, 0, 1),
					new Vector4(sbr.X, stl.Y, 0, 1),
					new Vector4(stl.X, sbr.Y, 0, 1)
				];

				screenCorners = new Vector3[4];
				for (var j = 0; j < 4; j++)
				{
					// Project to ground plane
					var corner = corners[j];
					corner.Z = -(corner.Y * shadowGroundNormal.Y + corner.X * shadowGroundNormal.X) * invNormalZ;

					// Rotate to camera-space
					var projected = Vector4.Transform(corner, shadowScreenTransform);
					screenCorners[j] = new Vector3(projected.X, projected.Y, 0);
				}

				// Shadows are rendered at twice the resolution to reduce artifacts, falling back to 1x if oversized.
				var shadowScale = (sbr.X - stl.X) * 2f < sheetSize - 16 && (sbr.Y - stl.Y) * 2f < sheetSize - 16 ? 2 : 1;
				CalculateSpriteGeometry(stl, sbr, shadowScale, out var shadowSpriteSize, out var shadowSpriteOffset);
				shadowSprite = sheetBuilderForFrame.Allocate(shadowSpriteSize, 0, shadowSpriteOffset.ToVector3());
				var ssb = shadowSprite.Bounds;
				var shadowCenter = new Vector2(ssb.Left + ssb.Width / 2, ssb.Top + ssb.Height / 2);
				var shadowTranslateMtx = Matrix4x4.CreateTranslation(shadowCenter.X - shadowSpriteOffset.X, sheetSize - (shadowCenter.Y - shadowSpriteOffset.Y), 0);
				shadowCorrectionTransform = (shadowScale > 1 ? ShadowScaleFlipMtx : FlipMtx) * shadowTranslateMtx;
			}

			var tsNormals = tsNormalsPaletteName != null ? wr.Palette(tsNormalsPaletteName) : null;
			var ra2Normals = ra2NormalsPaletteName != null ? wr.Palette(ra2NormalsPaletteName) : null;

			var colorCommands = GetRenderCommandsForSheet(sprite.Sheet);
			var shadowCommands = hasShadow ? GetRenderCommandsForSheet(shadowSprite.Sheet) : null;
			var cameraCorrection = cameraTransform * correctionTransform;
			var shadowCorrection = shadowTransform * shadowCorrectionTransform;

			for (var p = 0; p < preparedModels.Count; p++)
			{
				var pm = preparedModels[p];
				var m = pm.Animation;
				var voxel = m.Model as Voxel;

				// Column-major: correctionTransform * cameraTransform * worldTransform == Row-major: worldTransform * cameraTransform * correctionTransform
				var transform = pm.WorldTransform * cameraCorrection;

				if (!Matrix4x4.Invert(pm.Rotations, out var invRotations))
					invRotations = Matrix4x4.Identity;

				// Column-major: invRotations * invShadowTransform == Row-major: invShadowTransform * invRotations
				var lightTransform = invShadowTransform * invRotations;
				var shadowMtx = m.ShowShadow ? pm.WorldTransform * shadowCorrection : default;

				for (uint i = 0; i < m.Model.Sections; i++)
				{
					var rd = m.Model.RenderData(i);
					if (rd.Count == 0)
						continue;

					Matrix4x4 t;
					Matrix4x4 it;
					if (voxel != null)
					{
						t = voxel.GetTransformationMatrix(i, pm.Frame);
						if (!voxel.TryGetInverseTransformationMatrix(i, pm.Frame, out it))
							it = Matrix4x4.Identity;
					}
					else
					{
						t = Util.FromFloatArray(m.Model.TransformationMatrix(i, pm.Frame));
						if (!Matrix4x4.Invert(t, out it))
							it = Matrix4x4.Identity;
					}

					// Transform light vector from shadow -> world -> limb coords
					// Column-major: it * lightTransform == Row-major: lightTransform * it
					var lightDirection = ExtractRotationVector(lightTransform * it);
					var limbNormals = normals;
					if (voxel != null)
					{
						var normalType = voxel.LimbNormalType(i);
						if (normalType == NormalType.TiberianSun && tsNormals != null)
							limbNormals = tsNormals;
						else if (normalType == NormalType.RedAlert2 && ra2Normals != null)
							limbNormals = ra2Normals;
					}

					// Column-major: transform * t == Row-major: t * transform
					colorCommands.Add(new RenderCommand(
						rd,
						t * transform,
						lightDirection,
						lightAmbientColor,
						lightDiffuseColor,
						color.TextureIndex,
						limbNormals.TextureIndex));

					if (m.ShowShadow)
					{
						// Disable shadow normals by forcing zero diffuse and identity ambient light
						shadowCommands.Add(new RenderCommand(
							rd,
							t * shadowMtx,
							Vector4.Zero,
							ShadowAmbient,
							ShadowDiffuse,
							shadowPalette.TextureIndex,
							normals.TextureIndex));
					}
				}
			}

			preparedModels.Clear();

			var screenLightVector = Vector4.Transform(Vector4.Transform(ZVector, invShadowTransform), cameraTransform);
			var shadowDirection = MathF.Abs(screenLightVector.Y) > 1e-6f ? -screenLightVector.Z / screenLightVector.Y : 0f;
			return new ModelRenderProxy(sprite, shadowSprite, screenCorners, shadowDirection, 1f / voxelSupersample, minZ);
		}

		List<RenderCommand> GetRenderCommandsForSheet(Sheet sheet)
		{
			if (!renderCommandsBySheet.TryGetValue(sheet, out var commands))
			{
				commands = [];
				renderCommandsBySheet[sheet] = commands;
				renderSheetOrder.Add(sheet);
			}
			else if (commands.Count == 0)
				renderSheetOrder.Add(sheet);

			return commands;
		}

		static void CalculateSpriteGeometry(Vector2 tl, Vector2 br, float scale, out Size size, out int2 offset)
		{
			var width = Math.Max(2, (int)Math.Ceiling(scale * (br.X - tl.X)));
			var height = Math.Max(2, (int)Math.Ceiling(scale * (br.Y - tl.Y)));
			offset = new int2((int)Math.Round(0.5f * scale * (br.X + tl.X)), (int)Math.Round(0.5f * scale * (br.Y + tl.Y)));

			// Width and height must be even to avoid rendering glitches
			if ((width & 1) == 1)
				width++;
			if ((height & 1) == 1)
				height++;

			size = new Size(width, height);
		}

		static Vector4 ExtractRotationVector(in Matrix4x4 mtx)
		{
			var tVec = Vector4.Transform(ZVector, mtx);
			var tOrigin = Vector4.Transform(ZeroVector, mtx);
			var originScale = MathF.Abs(tOrigin.W) > 1e-6f ? tVec.W / tOrigin.W : 1f;
			var vx = tVec.X - tOrigin.X * originScale;
			var vy = tVec.Y - tOrigin.Y * originScale;
			var vz = tVec.Z - tOrigin.Z * originScale;

			// Renormalize
			var w = MathF.Sqrt(vx * vx + vy * vy + vz * vz);
			if (w > 1e-6f)
			{
				var invW = 1f / w;
				return new Vector4(vx * invW, vy * invW, vz * invW, 0f);
			}

			return Vector4.Zero;
		}

		public void BeginFrame()
		{
			if (isInFrame)
				throw new InvalidOperationException("BeginFrame has already been called. A new frame cannot be started until EndFrame has been called.");

			isInFrame = true;

			foreach (var kv in mappedBuffers)
				unmappedBuffers.Push(kv);
			mappedBuffers.Clear();
		}

		IFrameBuffer EnableFrameBuffer(Sheet s)
		{
			var fbo = mappedBuffers[s];
			Game.Renderer.Flush();
			fbo.Bind();

			Game.Renderer.EnableDepthBuffer();
			return fbo;
		}

		static void DisableFrameBuffer(IFrameBuffer fbo)
		{
			Game.Renderer.Flush();
			Game.Renderer.DisableDepthBuffer();
			fbo.Unbind();
		}

		public void EndFrame()
		{
			if (!isInFrame)
				throw new InvalidOperationException("BeginFrame has not been called. There is no frame to end.");

			isInFrame = false;
			sheetBuilderForFrame = null;

			if (renderSheetOrder.Count == 0)
				return;

			var vertexBuffer = ModelCache.VertexBuffer;
			try
			{
				for (var s = 0; s < renderSheetOrder.Count; s++)
				{
					var sheet = renderSheetOrder[s];
					var commands = renderCommandsBySheet[sheet];
					if (commands.Count == 0)
						continue;

					var fbo = EnableFrameBuffer(sheet);
					try
					{
						vertexBuffer.Bind();
						shader.Bind();

						Sheet lastDiffuseSheet = null;
						var lastColorPalette = float.NaN;
						var lastNormalsPalette = float.NaN;
						var hasLightState = false;
						ImmutableArray<float> lastAmbient = default;
						ImmutableArray<float> lastDiffuse = default;

						for (var i = 0; i < commands.Count; i++)
						{
							var cmd = commands[i];
							if (cmd.RenderData.Sheet != lastDiffuseSheet)
							{
								lastDiffuseSheet = cmd.RenderData.Sheet;
								shader.SetTexture("DiffuseTexture", lastDiffuseSheet.GetTexture());
								shader.PrepareRender();
							}

							if (cmd.ColorPaletteTextureIndex != lastColorPalette || cmd.NormalsPaletteTextureIndex != lastNormalsPalette)
							{
								lastColorPalette = cmd.ColorPaletteTextureIndex;
								lastNormalsPalette = cmd.NormalsPaletteTextureIndex;
								shader.SetVec("Palettes", lastColorPalette, lastNormalsPalette);
							}

							shader.SetMatrix("TransformMatrix", cmd.Transform);
							shader.SetVec("LightDirection", cmd.LightDirection.X, cmd.LightDirection.Y, cmd.LightDirection.Z, cmd.LightDirection.W);

							if (!hasLightState || !cmd.AmbientLight.Equals(lastAmbient))
							{
								lastAmbient = cmd.AmbientLight;
								shader.SetVec("AmbientLight", lastAmbient.AsMemory(), 3);
							}

							if (!hasLightState || !cmd.DiffuseLight.Equals(lastDiffuse))
							{
								lastDiffuse = cmd.DiffuseLight;
								shader.SetVec("DiffuseLight", lastDiffuse.AsMemory(), 3);
							}

							hasLightState = true;

							renderer.DrawBoundPrimitives(cmd.RenderData.Start, cmd.RenderData.Count, PrimitiveType.TriangleList);
						}
					}
					finally
					{
						DisableFrameBuffer(fbo);
						commands.Clear();
					}
				}
			}
			finally
			{
				renderSheetOrder.Clear();
			}
		}

		public Sheet AllocateSheet()
		{
			var filter = DesiredSheetFilter;

			// Reuse cached fbo
			if (unmappedBuffers.Count > 0)
			{
				var kv = unmappedBuffers.Pop();
				kv.Value.Texture.ScaleFilter = filter;
				mappedBuffers.Add(kv.Key, kv.Value);
				return kv.Key;
			}

			var framebuffer = renderer.CreateFrameBuffer(new Size(sheetSize, sheetSize));
			framebuffer.Texture.ScaleFilter = filter;
			var sheet = new Sheet(SheetType.BGRA, framebuffer.Texture);
			mappedBuffers.Add(sheet, framebuffer);

			return sheet;
		}

		public void Dispose()
		{
			if (disposed)
				return;

			disposed = true;
			foreach (var kvp in mappedBuffers.Concat(unmappedBuffers))
			{
				kvp.Key.Dispose();
				kvp.Value.Dispose();
			}

			mappedBuffers.Clear();
			unmappedBuffers.Clear();
			renderCommandsBySheet.Clear();
			renderSheetOrder.Clear();
			shader?.Dispose();
			renderer.WorldRenderers = renderer.WorldRenderers.Where(r => r != this).ToArray();
		}

		void INotifyActorDisposing.Disposing(Actor a)
		{
			Dispose();
		}
	}
}
