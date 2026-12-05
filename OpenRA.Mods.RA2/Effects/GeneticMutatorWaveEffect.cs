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
using System.Collections.Generic;
using OpenRA.Effects;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Mods.RA2.Effects
{
	[Desc("Expanding green genetic energy pulse wave rendered at the Genetic Mutator target zone.")]
	public sealed class GeneticMutatorWaveEffect : IEffect
	{
		const int Segments = 32;

		readonly WPos center;
		readonly WDist maxRadius;
		readonly int duration;
		readonly Color innerColor;
		readonly Color outerColor;
		int ticks;

		public GeneticMutatorWaveEffect(WPos center, WDist maxRadius, int duration = 30)
		{
			this.center = center;
			this.maxRadius = maxRadius > WDist.Zero ? maxRadius : WDist.FromCells(5);
			this.duration = Math.Max(1, duration);
			innerColor = Color.FromArgb(220, 150, 255, 110);
			outerColor = Color.FromArgb(190, 48, 235, 72);
		}

		public void Tick(World world)
		{
			if (++ticks >= duration)
				world.AddFrameEndTask(w => w.Remove(this));
		}

		public IEnumerable<IRenderable> Render(WorldRenderer wr)
		{
			if (ticks >= duration || wr.World.FogObscures(center))
				yield break;

			var progress = (float)ticks / duration;
			var fade = 1f - progress;
			var eased = 1f - (1f - progress) * (1f - progress);

			var primaryRadius = Math.Max(128, (int)(maxRadius.Length * eased));
			var primaryAlpha = Math.Clamp((int)(outerColor.A * fade), 0, 255);
			if (primaryAlpha > 0)
			{
				var c = Color.FromArgb(primaryAlpha, outerColor.R, outerColor.G, outerColor.B);
				foreach (var r in BuildRing(primaryRadius, new WDist(192), c, 1024))
					yield return r;
			}

			// Secondary bright inner harmonic ring trailing slightly behind the leading edge
			var innerProgress = Math.Clamp(progress * 1.25f - 0.15f, 0f, 1f);
			if (innerProgress > 0f && innerProgress < 1f)
			{
				var innerFade = 1f - innerProgress;
				var innerRadius = Math.Max(96, (int)(maxRadius.Length * 0.85f * innerProgress));
				var innerAlpha = Math.Clamp((int)(innerColor.A * innerFade), 0, 255);
				if (innerAlpha > 0)
				{
					var c = Color.FromArgb(innerAlpha, innerColor.R, innerColor.G, innerColor.B);
					foreach (var r in BuildRing(innerRadius, new WDist(128), c, 1152))
						yield return r;
				}
			}
		}

		IEnumerable<IRenderable> BuildRing(int radius, WDist width, Color color, int zOffset)
		{
			var prev = PointOnRing(0, radius);
			for (var i = 1; i <= Segments; i++)
			{
				var next = PointOnRing(i % Segments, radius);
				yield return new BeamRenderable(prev, zOffset, next - prev, BeamRenderableShape.Flat, width, color);
				prev = next;
			}
		}

		WPos PointOnRing(int index, int radius)
		{
			var angle = new WAngle(index * 1024 / Segments);
			var offset = new WVec(0, -radius, 0).Rotate(WRot.FromYaw(angle));
			return center + offset + new WVec(0, 0, 64);
		}
	}
}
