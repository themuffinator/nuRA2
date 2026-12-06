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

using OpenRA.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Mods.RA2.Graphics
{
	public readonly struct ElectricBoltRenderable : IRenderable, IFinalizedRenderable
	{
		readonly WPos[] offsets;
		readonly WDist width;
		readonly Color color;

		public ElectricBoltRenderable(WPos[] offsets, int zOffset, WDist width, Color color)
		{
			this.offsets = offsets;
			ZOffset = zOffset;
			this.width = width;
			this.color = color;
		}

		public WPos Pos => offsets != null && offsets.Length > 0 ? new WPos(offsets[0].X, offsets[0].Y, 0) : WPos.Zero;
		public int ZOffset { get; }
		public bool IsDecoration => true;

		public IRenderable WithZOffset(int newOffset) { return new ElectricBoltRenderable(offsets, newOffset, width, color); }

		public IRenderable OffsetBy(in WVec vec)
		{
			if (offsets == null || offsets.Length == 0)
				return this;

			var shifted = new WPos[offsets.Length];
			for (var i = 0; i < offsets.Length; i++)
				shifted[i] = offsets[i] + vec;

			return new ElectricBoltRenderable(shifted, ZOffset, width, color);
		}

		public IRenderable AsDecoration() { return this; }

		public IFinalizedRenderable PrepareRender(WorldRenderer wr) { return this; }
		public void Render(WorldRenderer wr)
		{
			if (offsets == null || offsets.Length < 2)
				return;

			var depthPass = Game.Renderer.WorldSpriteRenderer.CurrentDepthPass;
			if ((depthPass == SpriteRenderer.DepthPass.Opaque && color.A < 253)
				|| (depthPass == SpriteRenderer.DepthPass.Translucent && color.A >= 253))
				return;

			var screenWidth = wr.ScreenVectorComponents(new WVec(width, WDist.Zero, WDist.Zero)).X;
			var renderer = Game.Renderer.WorldRgbaColorRenderer;
			var prev = wr.Screen3DPosition(offsets[0]);
			for (var i = 1; i < offsets.Length; i++)
			{
				var next = wr.Screen3DPosition(offsets[i]);
				renderer.DrawLine(prev, next, screenWidth, color);
				prev = next;
			}
		}

		public void RenderDebugGeometry(WorldRenderer wr) { }
		public Rectangle ScreenBounds(WorldRenderer wr) { return Rectangle.Empty; }
	}
}
