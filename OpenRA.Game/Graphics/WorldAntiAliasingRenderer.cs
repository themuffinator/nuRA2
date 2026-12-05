#region Copyright & License Information
/*
 * Copyright (c) The nuRA2 and OpenRA Developers and Contributors
 * This file is part of nuRA2, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see LICENSE.
 */
#endregion

using System;
using System.Numerics;
using OpenRA.Primitives;

namespace OpenRA.Graphics
{
	sealed class WorldAntiAliasingShaderBindings : ShaderBindings
	{
		public WorldAntiAliasingShaderBindings(string fragmentShaderName)
			: base("aa_world", fragmentShaderName) { }

		public override ShaderVertexAttribute[] Attributes { get; } =
		[
			new ShaderVertexAttribute("aVertexPosition", ShaderVertexAttributeType.Float, 2, 0)
		];
	}

	public static class AntiAliasingMath
	{
		public const float CornerKeepFactor = 0.25f;

		public static bool UsesWorldPostProcess(AntiAliasingMode mode)
		{
			return mode == AntiAliasingMode.FXAA || mode == AntiAliasingMode.SMAA;
		}

		public static bool CanDirectCompositeToScreen(
			Size visibleWorldSize,
			Size surfaceSize,
			Vector2 fractionalOffset)
		{
			return visibleWorldSize.Width == surfaceSize.Width
				&& visibleWorldSize.Height == surfaceSize.Height
				&& float.IsInteger(fractionalOffset.X)
				&& float.IsInteger(fractionalOffset.Y);
		}

		public static void ComputeWorldToScreenUV(
			Size worldBufferSize,
			Size visibleWorldSize,
			Vector2 fractionalOffset,
			out Vector2 sourceOrigin,
			out Vector2 sourceScale)
		{
			var invW = 1f / worldBufferSize.Width;
			var invH = 1f / worldBufferSize.Height;
			sourceOrigin = new Vector2(-fractionalOffset.X * invW, -fractionalOffset.Y * invH);
			sourceScale = new Vector2(visibleWorldSize.Width * invW, visibleWorldSize.Height * invH);
		}

		public static Vector4 ComputeActiveClampUV(Size worldBufferSize, Size activeSize)
		{
			var invW = 1f / worldBufferSize.Width;
			var invH = 1f / worldBufferSize.Height;
			var maxX = Math.Max(0.5f, activeSize.Width - 0.5f);
			var maxY = Math.Max(0.5f, activeSize.Height - 0.5f);
			return new Vector4(0.5f * invW, 0.5f * invH, maxX * invW, maxY * invH);
		}

		public static Vector2 ComputeSegmentArea(float y0, float y1)
		{
			if (y0 >= 0f && y1 >= 0f)
				return new Vector2(0.5f * (y0 + y1), 0f);
			if (y0 <= 0f && y1 <= 0f)
				return new Vector2(0f, -0.5f * (y0 + y1));

			var t = y0 / (y0 - y1);
			if (y0 > 0f)
				return new Vector2(0.5f * t * y0, -0.5f * (1f - t) * y1);

			return new Vector2(0.5f * (1f - t) * y1, -0.5f * t * y0);
		}

		public static Vector2 ComputeOrthoArea(int d1, int d2, bool upL, bool dnL, bool upR, bool dnR)
		{
			var leftSign = dnL && !upL ? 1f : (upL && !dnL ? -1f : 0f);
			var rightSign = dnR && !upR ? 1f : (upR && !dnR ? -1f : 0f);

			if (leftSign == 0f && rightSign == 0f)
				return Vector2.Zero;

			var total = (float)(d1 + d2 + 1);
			var x0 = (float)d1;
			var x1 = x0 + 1f;

			if (leftSign == rightSign)
			{
				var halfLen = 0.5f * total;
				var peak = 0.5f * leftSign;
				var u0 = MathF.Abs(x0 - halfLen) / halfLen;
				var u1 = MathF.Abs(x1 - halfLen) / halfLen;

				if (x0 < halfLen && x1 > halfLen)
				{
					var a = 0.25f * (u0 * (halfLen - x0) + u1 * (x1 - halfLen));
					return leftSign > 0f ? new Vector2(a, 0f) : new Vector2(0f, a);
				}

				return ComputeSegmentArea(peak * u0, peak * u1);
			}

			var yL = 0.5f * leftSign;
			var yR = 0.5f * rightSign;
			var y0 = yL + (yR - yL) * (x0 / total);
			var y1 = yL + (yR - yL) * (x1 / total);
			return ComputeSegmentArea(y0, y1);
		}

		public static Vector2 ComputeDiagArea(int d1, int d2, bool end1Shift, bool end2Shift)
		{
			if (end1Shift == end2Shift)
				return new Vector2(0.25f, 0.25f);

			var total = (float)(d1 + d2 + 1);
			var t = (d1 + 0.5f) / total;
			if (end1Shift)
				return new Vector2(0.5f * (1f - t), 0.5f * t);

			return new Vector2(0.5f * t, 0.5f * (1f - t));
		}
	}

	public sealed class WorldAntiAliasingRenderer : IDisposable
	{
		readonly Renderer renderer;

		IVertexBuffer<RenderPostProcessPassVertex> quadBuffer;
		IShader fxaaShader;
		IShader smaaEdgeShader;
		IShader smaaWeightShader;
		IShader smaaBlendShader;
		IShader compositeShader;

		IFrameBuffer auxBufferA;
		IFrameBuffer auxBufferB;
		Size auxBufferSize;
		bool disposed;

		public WorldAntiAliasingRenderer(Renderer renderer)
		{
			this.renderer = renderer;
		}

		void EnsureQuadBuffer()
		{
			if (quadBuffer != null)
				return;

			var vertices = new RenderPostProcessPassVertex[]
			{
				new(0f, 0f),
				new(1f, 0f),
				new(1f, 1f),
				new(1f, 1f),
				new(0f, 1f),
				new(0f, 0f)
			};
			quadBuffer = renderer.CreateVertexBuffer(vertices, false);
		}

		void EnsureAuxiliaryBuffers(Size worldBufferSize, bool needBufferA, bool needBufferB)
		{
			if (!needBufferA && !needBufferB)
			{
				ReleaseAuxiliaryBuffers();
				return;
			}

			if (auxBufferSize != worldBufferSize)
			{
				ReleaseAuxiliaryBuffers();
				auxBufferSize = worldBufferSize;
			}

			if (needBufferA && auxBufferA == null)
			{
				auxBufferA = renderer.CreateFrameBuffer(worldBufferSize, Color.FromArgb(0), enableDepthBuffer: false);
				auxBufferA.Texture.ScaleFilter = TextureScaleFilter.Linear;
			}
			else if (!needBufferA && auxBufferA != null)
			{
				auxBufferA.Dispose();
				auxBufferA = null;
			}

			if (needBufferB && auxBufferB == null)
			{
				auxBufferB = renderer.CreateFrameBuffer(worldBufferSize, Color.FromArgb(0), enableDepthBuffer: false);
				auxBufferB.Texture.ScaleFilter = TextureScaleFilter.Nearest;
			}
			else if (!needBufferB && auxBufferB != null)
			{
				auxBufferB.Dispose();
				auxBufferB = null;
			}
		}

		void ReleaseAuxiliaryBuffers()
		{
			auxBufferA?.Dispose();
			auxBufferA = null;
			auxBufferB?.Dispose();
			auxBufferB = null;
			auxBufferSize = default;
		}

		/// <summary>
		/// Executes world-space anti-aliasing and composites the world into <paramref name="screenBuffer"/>.
		/// Returns true if compositing was handled (leaving <paramref name="screenBuffer"/> bound),
		/// or false if the caller should use the standard pixel-art blit.
		/// </summary>
		public bool Draw(
			AntiAliasingMode mode,
			IFrameBuffer worldBuffer,
			Sprite worldSprite,
			IFrameBuffer screenBuffer,
			Sprite screenSprite)
		{
			if (disposed || !AntiAliasingMath.UsesWorldPostProcess(mode))
			{
				ReleaseAuxiliaryBuffers();
				return false;
			}

			if (worldBuffer == null || worldSprite == null || screenBuffer == null || screenSprite == null)
				return false;

			var worldBufferSize = worldSprite.Sheet.Size;
			var screenBufferSize = screenSprite.Sheet.Size;
			var visibleW = worldSprite.Bounds.Width - 1;
			var visibleH = worldSprite.Bounds.Height - 1;
			var activeW = Math.Clamp(worldSprite.Bounds.Width, 0, worldBufferSize.Width);
			var activeH = Math.Clamp(worldSprite.Bounds.Height, 0, worldBufferSize.Height);
			var surfaceW = screenSprite.Bounds.Width;
			var surfaceH = -screenSprite.Bounds.Height;

			if (visibleW <= 0 || visibleH <= 0 || activeW <= 1 || activeH <= 1 || surfaceW <= 0 || surfaceH <= 0)
				return false;

			var visibleWorldSize = new Size(visibleW, visibleH);
			var surfaceSize = new Size(surfaceW, surfaceH);
			var fractionalOffset = new Vector2(worldSprite.Offset.X, worldSprite.Offset.Y);
			var isDirect = AntiAliasingMath.CanDirectCompositeToScreen(visibleWorldSize, surfaceSize, fractionalOffset);

			EnsureQuadBuffer();

			var invWorldW = 1f / worldBufferSize.Width;
			var invWorldH = 1f / worldBufferSize.Height;
			var activeSize = new Size(activeW, activeH);
			var activeUvScale = new Vector2(activeW * invWorldW, activeH * invWorldH);
			var clampUv = AntiAliasingMath.ComputeActiveClampUV(worldBufferSize, activeSize);

			var screenDestScale = new Vector2(
				(float)surfaceW / screenBufferSize.Width,
				(float)surfaceH / screenBufferSize.Height);
			AntiAliasingMath.ComputeWorldToScreenUV(
				worldBufferSize,
				visibleWorldSize,
				fractionalOffset,
				out var screenSourceOrigin,
				out var screenSourceScale);

			renderer.Context.SetBlendMode(BlendMode.None);

			if (mode == AntiAliasingMode.FXAA)
			{
				fxaaShader ??= renderer.CreateShader(new WorldAntiAliasingShaderBindings("aa_fxaa"));

				if (isDirect)
				{
					EnsureAuxiliaryBuffers(worldBufferSize, needBufferA: false, needBufferB: false);
					screenBuffer.Bind();
					DrawFxaaPass(
						worldBuffer.Texture,
						Vector2.Zero,
						screenDestScale,
						screenSourceOrigin,
						screenSourceScale,
						invWorldW,
						invWorldH,
						clampUv,
						outputEdgeMask: false);
				}
				else
				{
					EnsureAuxiliaryBuffers(worldBufferSize, needBufferA: true, needBufferB: false);

					auxBufferA.Bind();
					DrawFxaaPass(
						worldBuffer.Texture,
						Vector2.Zero,
						activeUvScale,
						Vector2.Zero,
						activeUvScale,
						invWorldW,
						invWorldH,
						clampUv,
						outputEdgeMask: true);
					auxBufferA.Unbind();

					screenBuffer.Bind();
					DrawCompositePass(
						auxBufferA.Texture,
						worldBufferSize,
						screenDestScale,
						screenSourceOrigin,
						screenSourceScale,
						clampUv,
						surfaceSize);
				}

				return true;
			}

			// SMAA 1x (Color Edge Detection -> Analytical Ortho+Diag Blending Weights -> Neighborhood Blend)
			smaaEdgeShader ??= renderer.CreateShader(new WorldAntiAliasingShaderBindings("aa_smaa_edge"));
			smaaWeightShader ??= renderer.CreateShader(new WorldAntiAliasingShaderBindings("aa_smaa_weight"));
			smaaBlendShader ??= renderer.CreateShader(new WorldAntiAliasingShaderBindings("aa_smaa_blend"));

			EnsureAuxiliaryBuffers(worldBufferSize, needBufferA: true, needBufferB: true);

			// Pass 1: Perceptual Color Edge Detection with local contrast adaptation (worldBuffer -> auxBufferA)
			auxBufferA.Bind();
			smaaEdgeShader.SetTexture("SourceTexture", worldBuffer.Texture);
			smaaEdgeShader.SetVec("DestOrigin", 0f, 0f);
			smaaEdgeShader.SetVec("DestScale", activeUvScale.X, activeUvScale.Y);
			smaaEdgeShader.SetVec("SourceOrigin", 0f, 0f);
			smaaEdgeShader.SetVec("SourceScale", activeUvScale.X, activeUvScale.Y);
			smaaEdgeShader.SetVec("InvTextureSize", invWorldW, invWorldH);
			smaaEdgeShader.SetVec("ClampUV", clampUv.X, clampUv.Y, clampUv.Z, clampUv.W);
			smaaEdgeShader.PrepareRender();
			renderer.DrawBatch(quadBuffer, smaaEdgeShader, 0, 6, PrimitiveType.TriangleList);
			auxBufferA.Unbind();

			// Pass 2: Orthogonal + Diagonal Blending Weights with 90-degree corner preservation (auxBufferA -> auxBufferB)
			auxBufferB.Bind();
			smaaWeightShader.SetTexture("EdgesTexture", auxBufferA.Texture);
			smaaWeightShader.SetVec("DestOrigin", 0f, 0f);
			smaaWeightShader.SetVec("DestScale", activeUvScale.X, activeUvScale.Y);
			smaaWeightShader.SetVec("SourceOrigin", 0f, 0f);
			smaaWeightShader.SetVec("SourceScale", activeUvScale.X, activeUvScale.Y);
			smaaWeightShader.SetVec("TextureSize", worldBufferSize.Width, worldBufferSize.Height);
			smaaWeightShader.SetVec("ActiveSize", activeW, activeH);
			smaaWeightShader.PrepareRender();
			renderer.DrawBatch(quadBuffer, smaaWeightShader, 0, 6, PrimitiveType.TriangleList);
			auxBufferB.Unbind();

			// Pass 3: Neighborhood Blending (directly into screenBuffer at 1:1, or reusing auxBufferA before scaled composite)
			if (isDirect)
			{
				screenBuffer.Bind();
				DrawSmaaBlendPass(
					worldBuffer.Texture,
					auxBufferB.Texture,
					worldBufferSize,
					activeSize,
					Vector2.Zero,
					screenDestScale,
					screenSourceOrigin,
					screenSourceScale,
					invWorldW,
					invWorldH,
					clampUv,
					outputEdgeMask: false);
			}
			else
			{
				auxBufferA.Bind();
				DrawSmaaBlendPass(
					worldBuffer.Texture,
					auxBufferB.Texture,
					worldBufferSize,
					activeSize,
					Vector2.Zero,
					activeUvScale,
					Vector2.Zero,
					activeUvScale,
					invWorldW,
					invWorldH,
					clampUv,
					outputEdgeMask: true);
				auxBufferA.Unbind();

				screenBuffer.Bind();
				DrawCompositePass(
					auxBufferA.Texture,
					worldBufferSize,
					screenDestScale,
					screenSourceOrigin,
					screenSourceScale,
					clampUv,
					surfaceSize);
			}

			return true;
		}

		void DrawFxaaPass(
			ITexture sourceTexture,
			Vector2 destOrigin,
			Vector2 destScale,
			Vector2 sourceOrigin,
			Vector2 sourceScale,
			float invWorldW,
			float invWorldH,
			Vector4 clampUv,
			bool outputEdgeMask)
		{
			fxaaShader.SetTexture("SourceTexture", sourceTexture);
			fxaaShader.SetVec("DestOrigin", destOrigin.X, destOrigin.Y);
			fxaaShader.SetVec("DestScale", destScale.X, destScale.Y);
			fxaaShader.SetVec("SourceOrigin", sourceOrigin.X, sourceOrigin.Y);
			fxaaShader.SetVec("SourceScale", sourceScale.X, sourceScale.Y);
			fxaaShader.SetVec("InvTextureSize", invWorldW, invWorldH);
			fxaaShader.SetVec("ClampUV", clampUv.X, clampUv.Y, clampUv.Z, clampUv.W);
			fxaaShader.SetBool("OutputEdgeMask", outputEdgeMask);
			fxaaShader.PrepareRender();
			renderer.DrawBatch(quadBuffer, fxaaShader, 0, 6, PrimitiveType.TriangleList);
		}

		void DrawSmaaBlendPass(
			ITexture sourceTexture,
			ITexture weightsTexture,
			Size worldBufferSize,
			Size activeSize,
			Vector2 destOrigin,
			Vector2 destScale,
			Vector2 sourceOrigin,
			Vector2 sourceScale,
			float invWorldW,
			float invWorldH,
			Vector4 clampUv,
			bool outputEdgeMask)
		{
			smaaBlendShader.SetTexture("SourceTexture", sourceTexture);
			smaaBlendShader.SetTexture("WeightsTexture", weightsTexture);
			smaaBlendShader.SetVec("DestOrigin", destOrigin.X, destOrigin.Y);
			smaaBlendShader.SetVec("DestScale", destScale.X, destScale.Y);
			smaaBlendShader.SetVec("SourceOrigin", sourceOrigin.X, sourceOrigin.Y);
			smaaBlendShader.SetVec("SourceScale", sourceScale.X, sourceScale.Y);
			smaaBlendShader.SetVec("TextureSize", worldBufferSize.Width, worldBufferSize.Height);
			smaaBlendShader.SetVec("InvTextureSize", invWorldW, invWorldH);
			smaaBlendShader.SetVec("ClampUV", clampUv.X, clampUv.Y, clampUv.Z, clampUv.W);
			smaaBlendShader.SetVec("ActiveSize", activeSize.Width, activeSize.Height);
			smaaBlendShader.SetBool("OutputEdgeMask", outputEdgeMask);
			smaaBlendShader.PrepareRender();
			renderer.DrawBatch(quadBuffer, smaaBlendShader, 0, 6, PrimitiveType.TriangleList);
		}

		void DrawCompositePass(
			ITexture sourceTexture,
			Size worldBufferSize,
			Vector2 destScale,
			Vector2 sourceOrigin,
			Vector2 sourceScale,
			Vector4 clampUv,
			Size surfaceSize)
		{
			compositeShader ??= renderer.CreateShader(new WorldAntiAliasingShaderBindings("aa_composite"));

			compositeShader.SetTexture("SourceTexture", sourceTexture);
			compositeShader.SetVec("DestOrigin", 0f, 0f);
			compositeShader.SetVec("DestScale", destScale.X, destScale.Y);
			compositeShader.SetVec("SourceOrigin", sourceOrigin.X, sourceOrigin.Y);
			compositeShader.SetVec("SourceScale", sourceScale.X, sourceScale.Y);
			compositeShader.SetVec("TextureSize", worldBufferSize.Width, worldBufferSize.Height);
			compositeShader.SetVec("ClampUV", clampUv.X, clampUv.Y, clampUv.Z, clampUv.W);
			compositeShader.SetVec("TexelStep", sourceScale.X / surfaceSize.Width, sourceScale.Y / surfaceSize.Height);
			compositeShader.PrepareRender();
			renderer.DrawBatch(quadBuffer, compositeShader, 0, 6, PrimitiveType.TriangleList);
		}

		public void Dispose()
		{
			if (disposed)
				return;

			disposed = true;
			ReleaseAuxiliaryBuffers();
			quadBuffer?.Dispose();
			quadBuffer = null;

			(fxaaShader as IDisposable)?.Dispose();
			(smaaEdgeShader as IDisposable)?.Dispose();
			(smaaWeightShader as IDisposable)?.Dispose();
			(smaaBlendShader as IDisposable)?.Dispose();
			(compositeShader as IDisposable)?.Dispose();
			fxaaShader = null;
			smaaEdgeShader = null;
			smaaWeightShader = null;
			smaaBlendShader = null;
			compositeShader = null;
		}
	}
}
