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

using System.Linq;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Effects;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Warheads
{
	[Desc("Splits a Prism Tank impact into secondary dispersed laser beams hitting nearby hostile targets.")]
	public class PrismDispersalWarhead : DamageWarhead
	{
		[Desc("Maximum number of nearby enemy targets hit by dispersed beams.")]
		public readonly int MaxTargets = 5;

		[Desc("Radius around the primary impact point to search for secondary beam targets.")]
		public readonly WDist DispersalRange = WDist.FromCells(3);

		[Desc("Width of each dispersed secondary beam.")]
		public readonly WDist BeamWidth = new(42);

		[Desc("Duration in ticks of each dispersed secondary beam.")]
		public readonly int BeamDuration = 12;

		[Desc("Use the firing player's color for dispersed beams.")]
		public readonly bool UsePlayerColor = true;

		[Desc("Fallback beam color when UsePlayerColor is false.")]
		public readonly Color BeamColor = Color.FromArgb(255, 255, 255, 255);

		public override void DoImpact(in Target target, WarheadArgs args)
		{
			if (target.Type == TargetType.Invalid)
				return;

			DoImpact(target.CenterPosition, args.SourceActor, args);
		}

		protected override void DoImpact(WPos pos, Actor firedBy, WarheadArgs args)
		{
			if (firedBy == null || firedBy.Disposed || MaxTargets <= 0 || DispersalRange.Length <= 0)
				return;

			var world = firedBy.World;
			var primaryTargetActor = args.WeaponTarget.Type == TargetType.Actor ? args.WeaponTarget.Actor : null;

			var candidates = world.FindActorsInCircle(pos, DispersalRange)
				.Where(a => a != firedBy
					&& a != primaryTargetActor
					&& !a.IsDead
					&& !a.Disposed
					&& a.IsInWorld
					&& a.Info.HasTraitInfo<IHealthInfo>()
					&& IsValidAgainst(a, firedBy))
				.Select(a => (Actor: a, Shape: a.EnabledTargetablePositions.OfType<HitShape>().FirstOrDefault()))
				.Where(x => x.Shape != null)
				.OrderBy(x => (x.Actor.CenterPosition - pos).HorizontalLengthSquared)
				.ThenBy(x => x.Actor.ActorID)
				.Take(MaxTargets)
				.ToList();

			var color = UsePlayerColor ? firedBy.OwnerColor() : BeamColor;

			foreach (var (victim, shape) in candidates)
			{
				var victimPos = victim.CenterPosition;
				world.AddFrameEndTask(w =>
					w.Add(new PrismBeamEffect(pos, victimPos, color, BeamWidth, BeamDuration)));

				InflictDamage(victim, firedBy, shape, args);
			}
		}
	}
}
