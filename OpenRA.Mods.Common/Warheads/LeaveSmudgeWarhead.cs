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
using System.Collections.Frozen;
using System.Collections.Immutable;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Warheads
{
	[Desc("Creates a smudge in `SmudgeLayer`.")]
	public class LeaveSmudgeWarhead : Warhead
	{
		[Desc("Size of the area. A smudge will be created in each tile.", "Provide 2 values for a ring effect (outer/inner).")]
		public readonly ImmutableArray<int> Size = [0, 0];

		[Desc("Type of smudge to apply to terrain.")]
		public readonly FrozenSet<string> SmudgeType = [];

		[Desc("Percentage chance the smudge is created.")]
		public readonly int Chance = 100;

		public override void DoImpact(in Target target, WarheadArgs args)
		{
			if (target.Type == TargetType.Invalid)
				return;

			var firedBy = args.SourceActor;
			var world = firedBy.World;

			if (Chance <= world.LocalRandom.Next(100))
				return;

			var pos = target.CenterPosition;
			var dat = world.Map.DistanceAboveTerrain(pos);

			if (dat > AirThreshold)
				return;

			var targetTile = world.Map.CellContaining(pos);
			var smudgeLayers = world.WorldActor.TraitsImplementing<SmudgeLayer>();

			var minRange = (Size.Length > 1 && Size[1] > 0) ? Size[1] : 0;
			var allCells = world.Map.FindTilesInAnnulus(targetTile, minRange, Size[0]);

			// Draw the smudges:
			foreach (var sc in allCells)
			{
				string smudgeType = null;
				foreach (var accepted in world.Map.GetTerrainInfo(sc).AcceptsSmudgeType)
				{
					if (SmudgeType.Contains(accepted))
					{
						smudgeType = accepted;
						break;
					}
				}

				if (smudgeType == null)
					continue;

				var blocked = false;
				foreach (var a in world.ActorMap.GetActorsAt(sc))
				{
					if (!IsValidAgainst(a, firedBy))
					{
						blocked = true;
						break;
					}
				}

				if (blocked)
					continue;

				SmudgeLayer smudgeLayer = null;
				foreach (var layer in smudgeLayers)
				{
					if (layer.Info.Type == smudgeType)
					{
						smudgeLayer = layer;
						break;
					}
				}

				if (smudgeLayer == null)
					throw new NotImplementedException($"Unknown smudge type `{smudgeType}`");

				smudgeLayer.AddSmudge(sc);
			}
		}
	}
}
