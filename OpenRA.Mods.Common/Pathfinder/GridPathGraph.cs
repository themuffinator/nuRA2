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
using OpenRA.Mods.Common.Traits;

namespace OpenRA.Mods.Common.Pathfinder
{
	/// <summary>
	/// A dense pathfinding graph that supports a search over all cells within a <see cref="Grid"/>.
	/// Cells outside the grid area are deemed unreachable and will not be considered.
	/// It implements the ability to cost and get connections for cells, and supports <see cref="ICustomMovementLayer"/>.
	/// </summary>
	sealed class GridPathGraph : DensePathGraph
	{
		readonly CellInfo[][] infosByLayer;
		readonly Grid grid;

		public GridPathGraph(Locomotor locomotor, Actor actor, World world, BlockedByActor check,
			Func<CPos, int> customCost, Actor ignoreActor, bool laneBias, bool inReverse, Grid grid)
			: base(locomotor, actor, world, check, customCost, ignoreActor, laneBias, inReverse)
		{
			this.grid = grid;
			infosByLayer = new CellInfo[CustomMovementLayers.Length][];
			var cellCount = grid.Width * grid.Height;
			if (grid.SingleLayer)
			{
				if (grid.TopLeft.Layer < infosByLayer.Length)
					infosByLayer[grid.TopLeft.Layer] = new CellInfo[cellCount];
			}
			else
			{
				infosByLayer[0] = new CellInfo[cellCount];
				foreach (var cml in locomotor.EnabledCustomMovementLayers)
					infosByLayer[cml.Index] = new CellInfo[cellCount];
			}
		}

		protected override bool IsValidNeighbor(CPos neighbor)
		{
			// Enforce that we only search within the grid bounds and map bounds.
			return grid.Contains(neighbor) && World.Map.Contains(neighbor);
		}

		int InfoIndex(CPos pos)
		{
			return
				(pos.Y - grid.TopLeft.Y) * grid.Width +
				(pos.X - grid.TopLeft.X);
		}

		public override CellInfo this[CPos pos]
		{
			get
			{
				var layer = pos.Layer < infosByLayer.Length ? infosByLayer[pos.Layer] : null;
				return layer != null ? layer[InfoIndex(pos)] : default;
			}

			set
			{
				var layer = infosByLayer[pos.Layer] ??= new CellInfo[grid.Width * grid.Height];
				layer[InfoIndex(pos)] = value;
			}
		}
	}
}
