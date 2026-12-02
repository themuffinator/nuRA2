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

			var candidates = new List<(Actor Actor, HitShape Shape, long DistSq)>();
			foreach (var a in world.FindActorsInCircle(pos, DispersalRange))
			{
				if (a == firedBy || a == primaryTargetActor || a.IsDead || a.Disposed || !a.IsInWorld
					|| !a.Info.HasTraitInfo<IHealthInfo>() || !IsValidAgainst(a, firedBy))
					continue;

				HitShape shape = null;
				foreach (var tp in a.EnabledTargetablePositions)
				{
					if (tp is HitShape hs)
					{
						shape = hs;
						break;
					}
				}

				if (shape != null)
					candidates.Add((a, shape, (a.CenterPosition - pos).HorizontalLengthSquared));
			}

			if (candidates.Count == 0)
				return;

			candidates.Sort(static (x, y) =>
			{
				var cmp = x.DistSq.CompareTo(y.DistSq);
				return cmp != 0 ? cmp : x.Actor.ActorID.CompareTo(y.Actor.ActorID);
			});

			var count = candidates.Count < MaxTargets ? candidates.Count : MaxTargets;
			var color = UsePlayerColor ? firedBy.OwnerColor() : BeamColor;

			if (Game.Renderer != null)
			{
				var victimPositions = new WPos[count];
				for (var i = 0; i < count; i++)
					victimPositions[i] = candidates[i].Actor.CenterPosition;

				world.AddFrameEndTask(w =>
				{
					if (w.Disposing)
						return;

					for (var i = 0; i < victimPositions.Length; i++)
						w.Add(new PrismBeamEffect(pos, victimPositions[i], color, BeamWidth, BeamDuration));
				});
			}

			for (var i = 0; i < count; i++)
				InflictDamage(candidates[i].Actor, firedBy, candidates[i].Shape, args);
		}
	}
}
