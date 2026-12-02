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
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets
{
	public sealed class RadarStaticOverlayWidget : Widget
	{
		int tick;

		public override void Tick()
		{
			tick++;
		}

		public override void Draw()
		{
			var rb = RenderBounds;
			if (rb.Width <= 0 || rb.Height <= 0)
				return;

			var cr = Game.Renderer.RgbaColorRenderer;

			// Dark CRT screen backing
			cr.FillRect(new Vector3(rb.Left, rb.Top, 0), new Vector3(rb.Right, rb.Bottom, 0), Color.FromArgb(235, 10, 14, 18));

			// Animated CRT static snow bands and scanlines (bounded draw call count per frame)
			const int RowStep = 6;
			var rows = Math.Max(1, (rb.Height + RowStep - 1) / RowStep);
			var seed = (uint)(tick * 1664525 + 1013904223);

			for (var y = 0; y < rows; y++)
			{
				var py = rb.Top + y * RowStep;
				var bandH = Math.Min(2, rb.Bottom - py);
				if (bandH <= 0)
					break;

				seed = seed * 1103515245 + 12345;
				var v = (int)((seed >> 16) & 0x7F);
				var luma = Math.Min(190, 40 + v + ((y & 1) == 0 ? 18 : 0));

				// Draw 1-2 static noise segments per scanline row
				var segX = rb.Left + (int)((seed >> 24) % (uint)Math.Max(1, rb.Width));
				var segW = Math.Min(Math.Max(12, rb.Width / 3), rb.Right - segX);
				if (segW > 0)
					cr.FillRect(new Vector3(segX, py, 0), new Vector3(segX + segW, py + bandH, 0), Color.FromArgb(135, luma, luma + 6, luma + 12));
			}

			// Sweeping horizontal CRT interference bar
			var sweepY = rb.Top + tick * 5 % Math.Max(1, rb.Height);
			var sweepBottom = Math.Min(rb.Bottom, sweepY + 6);
			cr.FillRect(new Vector3(rb.Left, sweepY, 0), new Vector3(rb.Right, sweepBottom, 0), Color.FromArgb(70, 160, 185, 200));
		}
	}
}
