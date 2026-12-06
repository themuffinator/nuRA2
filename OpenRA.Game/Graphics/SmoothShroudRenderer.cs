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
using System.Numerics;
using OpenRA.Primitives;

namespace OpenRA.Graphics
{
	sealed class SmoothShroudShaderBindings : ShaderBindings
	{
		public SmoothShroudShaderBindings()
			: base("shroud") { }

		public override ShaderVertexAttribute[] Attributes { get; } =
		[
			new ShaderVertexAttribute("aVertexPosition", ShaderVertexAttributeType.Float, 2, 0)
		];
	}

	public sealed class SmoothShroudRenderer : IDisposable
	{
		readonly Renderer renderer;
		IShader shader;
		IVertexBuffer<RenderPostProcessPassVertex> vertexBuffer;
		bool hasCachedStaticUniforms;
		Size lastTileSize;
		bool lastIsIsometric;
		Size lastTextureSize;
		Vector4 lastShroudColor;
		Vector4 lastFogColor;
		Vector4 lastSmoothParams;
		bool disposed;

		public SmoothShroudRenderer(Renderer renderer)
		{
			this.renderer = renderer;
		}

		void EnsureInitialized()
		{
			if (shader != null)
				return;

			shader = renderer.CreateShader(new SmoothShroudShaderBindings());
			var vertices = new RenderPostProcessPassVertex[]
			{
				new(-1, -1),
				new(1, -1),
				new(1, 1),
				new(1, 1),
				new(-1, 1),
				new(-1, -1)
			};
			vertexBuffer = renderer.CreateVertexBuffer(vertices, false);
		}

		public void Draw(
			ITexture visibilityTexture,
			int2 scroll,
			Vector2 worldExtent,
			Vector2 cellOrigin,
			Size tileSize,
			bool isIsometric,
			Vector4 shroudColor,
			Vector4 fogColor,
			Vector4 smoothParams)
		{
			if (disposed || visibilityTexture == null || visibilityTexture.Size.Width <= 0 || visibilityTexture.Size.Height <= 0)
				return;

			EnsureInitialized();

			renderer.Flush();
			shader.SetTexture("VisibilityTexture", visibilityTexture);
			shader.SetVec("Scroll", scroll.X, scroll.Y);
			shader.SetVec("WorldExtent", worldExtent.X, worldExtent.Y);
			shader.SetVec("CellOrigin", cellOrigin.X, cellOrigin.Y);

			if (!hasCachedStaticUniforms || lastTileSize != tileSize)
			{
				shader.SetVec("TileSize", tileSize.Width, tileSize.Height);
				lastTileSize = tileSize;
			}

			if (!hasCachedStaticUniforms || lastIsIsometric != isIsometric)
			{
				shader.SetBool("IsIsometric", isIsometric);
				lastIsIsometric = isIsometric;
			}

			var texSize = visibilityTexture.Size;
			if (!hasCachedStaticUniforms || lastTextureSize != texSize)
			{
				shader.SetVec("InvTextureSize", 1f / texSize.Width, 1f / texSize.Height);
				lastTextureSize = texSize;
			}

			if (!hasCachedStaticUniforms || lastShroudColor != shroudColor)
			{
				shader.SetVec("ShroudColor", shroudColor.X, shroudColor.Y, shroudColor.Z, shroudColor.W);
				lastShroudColor = shroudColor;
			}

			if (!hasCachedStaticUniforms || lastFogColor != fogColor)
			{
				shader.SetVec("FogColor", fogColor.X, fogColor.Y, fogColor.Z, fogColor.W);
				lastFogColor = fogColor;
			}

			if (!hasCachedStaticUniforms || lastSmoothParams != smoothParams)
			{
				shader.SetVec("SmoothParams", smoothParams.X, smoothParams.Y, smoothParams.Z, smoothParams.W);
				lastSmoothParams = smoothParams;
			}

			hasCachedStaticUniforms = true;

			renderer.Context.SetBlendMode(BlendMode.Alpha);
			renderer.Context.SetDepthWrite(false);
			shader.PrepareRender();
			renderer.DrawBatch(vertexBuffer, shader, 0, 6, PrimitiveType.TriangleList);
			renderer.Context.SetDepthWrite(true);
			renderer.Context.SetBlendMode(BlendMode.None);
		}

		public void Dispose()
		{
			if (disposed)
				return;

			disposed = true;
			vertexBuffer?.Dispose();
			vertexBuffer = null;
			shader?.Dispose();
			shader = null;
		}
	}
}
