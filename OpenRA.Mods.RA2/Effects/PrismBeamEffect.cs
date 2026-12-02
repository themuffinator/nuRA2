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

using System.Collections.Generic;
using OpenRA.Effects;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Mods.RA2.Effects
{
	public sealed class PrismBeamEffect : IEffect
	{
		readonly WPos source;
		readonly WPos target;
		readonly Color outerColor;
		readonly Color innerColor;
		readonly WDist outerWidth;
		readonly WDist innerWidth;
		readonly int duration;
		readonly int zOffset;

		int ticks;

		public PrismBeamEffect(
			WPos source,
			WPos target,
			Color outerColor,
			WDist outerWidth,
			int duration = 15,
			int zOffset = 2047)
		{
			this.source = source;
			this.target = target;
			this.outerColor = outerColor;
			innerColor = Color.White;
			this.outerWidth = outerWidth;
			innerWidth = new WDist(outerWidth.Length * 45 / 100);
			this.duration = duration > 0 ? duration : 1;
			this.zOffset = zOffset;
		}

		void IEffect.Tick(World world)
		{
			if (++ticks >= duration)
				world.AddFrameEndTask(w => w.Remove(this));
		}

		IEnumerable<IRenderable> IEffect.Render(WorldRenderer wr)
		{
			if (wr.World.FogObscures(source) && wr.World.FogObscures(target))
				yield break;

			if (ticks >= duration)
				yield break;

			var remaining = duration - ticks;
			var outerAlpha = remaining * outerColor.A / duration;
			var innerAlpha = remaining * innerColor.A / duration;

			var outer = Color.FromArgb(outerAlpha, outerColor);
			var inner = Color.FromArgb(innerAlpha, innerColor);
			var delta = target - source;

			yield return new BeamRenderable(source, zOffset, delta, BeamRenderableShape.Cylindrical, outerWidth, outer);
			if (innerWidth.Length > 0)
				yield return new BeamRenderable(source, zOffset + 1, delta, BeamRenderableShape.Cylindrical, innerWidth, inner);
		}
	}
}
