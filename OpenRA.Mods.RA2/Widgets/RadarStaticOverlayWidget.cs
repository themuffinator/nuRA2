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

			// Animated CRT static snow bands and scanlines
			const int CellSize = 4;
			var cols = Math.Max(1, rb.Width / CellSize);
			var rows = Math.Max(1, rb.Height / CellSize);
			var seed = (uint)(tick * 1664525 + 1013904223);

			for (var y = 0; y < rows; y++)
			{
				var py = rb.Top + y * CellSize;
				var scanlineBoost = (y & 1) == 0 ? 18 : 0;

				// Draw horizontal noise speckles per row
				for (var x = 0; x < cols; x += 2)
				{
					seed = seed * 1103515245 + 12345;
					var v = (int)((seed >> 16) & 0x7F);
					if (v < 40)
						continue;

					var luma = Math.Min(200, v + scanlineBoost);
					var px = rb.Left + x * CellSize;
					var w = Math.Min(CellSize * 2, rb.Right - px);
					var h = Math.Min(CellSize - 1, rb.Bottom - py);
					if (w > 0 && h > 0)
						cr.FillRect(new Vector3(px, py, 0), new Vector3(px + w, py + h, 0), Color.FromArgb(145, luma, luma + 6, luma + 12));
				}
			}

			// Sweeping horizontal CRT interference bar
			var sweepY = rb.Top + ((tick * 5) % Math.Max(1, rb.Height));
			var sweepBottom = Math.Min(rb.Bottom, sweepY + 6);
			cr.FillRect(new Vector3(rb.Left, sweepY, 0), new Vector3(rb.Right, sweepBottom, 0), Color.FromArgb(70, 160, 185, 200));
		}
	}
}
