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
	/// <summary>
	/// Expanding translucent psychic shockwave ring rendered on Psychic Dominator detonation
	/// (matching retail PsyDom::Fire shockwave ring expansion across the 7-cell blast radius).
	/// </summary>
	public sealed class PsychicWaveEffect : IEffect
	{
		const int Segments = 40;

		readonly WPos center;
		readonly WDist maxRadius;
		readonly int duration;
		readonly Color innerColor;
		readonly Color outerColor;
		int ticks;

		public PsychicWaveEffect(WPos center, WDist maxRadius, int duration = 32, Color? innerColor = null, Color? outerColor = null)
		{
			this.center = center;
			this.maxRadius = maxRadius > WDist.Zero ? maxRadius : WDist.FromCells(7);
			this.duration = Math.Max(1, duration);
			this.innerColor = innerColor ?? Color.FromArgb(230, 255, 130, 235);
			this.outerColor = outerColor ?? Color.FromArgb(200, 195, 36, 225);
		}

		void IEffect.Tick(World world)
		{
			if (++ticks >= duration)
				world.AddFrameEndTask(w => w.Remove(this));
		}

		IEnumerable<IRenderable> IEffect.Render(WorldRenderer wr)
		{
			if (ticks >= duration || wr.World.FogObscures(center))
				yield break;

			var progress = (float)ticks / duration;
			var fade = 1f - progress;
			var eased = 1f - (1f - progress) * (1f - progress);

			var primaryRadius = Math.Max(160, (int)(maxRadius.Length * eased));
			var primaryAlpha = Math.Clamp((int)(outerColor.A * fade), 0, 255);
			if (primaryAlpha > 0)
			{
				var c = Color.FromArgb(primaryAlpha, outerColor.R, outerColor.G, outerColor.B);
				foreach (var r in BuildRing(primaryRadius, new WDist(256), c, 1536))
					yield return r;
			}

			// Bright inner psychic crest trailing slightly behind the leading shockwave
			var innerProgress = Math.Clamp(progress * 1.25f - 0.12f, 0f, 1f);
			if (innerProgress > 0f && innerProgress < 1f)
			{
				var innerFade = 1f - innerProgress;
				var innerRadius = Math.Max(96, (int)(maxRadius.Length * 0.86f * innerProgress));
				var innerAlpha = Math.Clamp((int)(innerColor.A * innerFade), 0, 255);
				if (innerAlpha > 0)
				{
					var c = Color.FromArgb(innerAlpha, innerColor.R, innerColor.G, innerColor.B);
					foreach (var r in BuildRing(innerRadius, new WDist(160), c, 1664))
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
