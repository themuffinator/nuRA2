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
using System.Numerics;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.Render
{
	[Desc("Renders a pulsing laser-target tint (retail LaserTargetColor / GetAirstrikeTintIntensity) while a building is designated by Boris's airstrike laser.")]
	public sealed class WithAirstrikeTargetTintInfo : ConditionalTraitInfo
	{
		[Desc("Base tint color applied to the targeted structure.")]
		public readonly Color Color = Color.FromArgb(140, 255, 32, 32);

		[Desc("Minimum overlay alpha (0-255) during the pulse cycle.")]
		public readonly int MinAlpha = 55;

		[Desc("Maximum overlay alpha (0-255) during the pulse cycle.")]
		public readonly int MaxAlpha = 165;

		[Desc("Pulse cycle period in ticks.")]
		public readonly int PulsePeriod = 24;

		public override object Create(ActorInitializer init) { return new WithAirstrikeTargetTint(this); }
	}

	public sealed class WithAirstrikeTargetTint : ConditionalTrait<WithAirstrikeTargetTintInfo>, IRenderModifier
	{
		readonly Vector3 tint;

		public WithAirstrikeTargetTint(WithAirstrikeTargetTintInfo info)
			: base(info)
		{
			tint = info.Color.ToVector4().AsVector3();
		}

		IEnumerable<IRenderable> IRenderModifier.ModifyRender(Actor self, WorldRenderer wr, IEnumerable<IRenderable> r)
		{
			if (IsTraitDisabled)
				return r;

			var period = Math.Max(1, Info.PulsePeriod);
			var phase = self.World.WorldTick % period * (2.0 * Math.PI / period);
			var factor = 0.5 - 0.5 * Math.Cos(phase);
			var alphaByte = Info.MinAlpha + (Info.MaxAlpha - Info.MinAlpha) * factor;
			var alpha = (float)alphaByte / 255f;

			return ModifiedRender(r, alpha);
		}

		IEnumerable<IRenderable> ModifiedRender(IEnumerable<IRenderable> r, float alpha)
		{
			foreach (var a in r)
			{
				yield return a;

				if (!a.IsDecoration && a is IModifyableRenderable ma)
					yield return ma.WithTint(tint, ma.TintModifiers | TintModifiers.ReplaceColor).WithAlpha(alpha).AsDecoration();
			}
		}

		IEnumerable<Rectangle> IRenderModifier.ModifyScreenBounds(Actor self, WorldRenderer wr, IEnumerable<Rectangle> bounds)
		{
			return bounds;
		}
	}
}
