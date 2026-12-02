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

using System.Linq;
using OpenRA.Graphics;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[Desc("Sets a custom terrain type for cells that are obscured by back-facing cliffs.",
		"This trait replicates the default CliffBackImpassability=2 behaviour from the TS/RA2 rules.ini.")]
	[TraitLocation(SystemActors.World | SystemActors.EditorWorld)]
	sealed class CliffBackImpassabilityLayerInfo : TraitInfo
	{
		public readonly string TerrainType = "Impassable";

		public override object Create(ActorInitializer init) { return new CliffBackImpassabilityLayer(this); }
	}

	sealed class CliffBackImpassabilityLayer : IWorldLoaded
	{
		readonly CliffBackImpassabilityLayerInfo info;

		public CliffBackImpassabilityLayer(CliffBackImpassabilityLayerInfo info)
		{
			this.info = info;
		}

		public void WorldLoaded(World w, WorldRenderer wr)
		{
			var map = w.Map;
			if (map.Grid.MaximumTerrainHeight == 0)
				return;

			var tileType = map.Rules.TerrainInfo.GetTerrainIndex(info.TerrainType);

			// Units are allowed behind cliffs *only* if they are part of a tunnel portal
			var tunnelPortals = w.WorldActor.Info.TraitInfos<TerrainTunnelInfo>()
				.SelectMany(mti => mti.PortalCells())
				.ToHashSet();
			var hasTunnelPortals = tunnelPortals.Count > 0;

			foreach (var uv in map.AllCells.MapCoords)
			{
				if (hasTunnelPortals && tunnelPortals.Contains(uv.ToCPos(map)))
					continue;

				// All the map cells that visually overlap the current cell
				var minOverlapV = uv.V + 4;
				var covered = false;
				foreach (var puv in map.ProjectedCellsCovering(uv))
				{
					foreach (var x in map.Unproject(puv))
					{
						if (x.V >= minOverlapV)
						{
							covered = true;
							break;
						}
					}

					if (covered)
						break;
				}

				if (covered)
					map.CustomTerrain[uv] = tileType;
			}
		}
	}
}
