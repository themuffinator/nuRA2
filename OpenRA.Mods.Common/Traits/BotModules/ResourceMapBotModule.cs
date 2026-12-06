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
using System.Collections.Generic;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.Player)]
	public class ResourceMapBotModuleInfo : ConditionalTraitInfo, NotBefore<IResourceLayerInfo>
	{
		[Desc("Harvestable and valuable resource types.")]
		public readonly FrozenSet<string> ValuableResourceTypes = [];

		[Desc("Tells the AI what types are considered resource creator.")]
		public readonly FrozenSet<string> ResourceCreatorTypes = [];

		[Desc($"Actor types that are considered refineries for {nameof(HarvesterTypes)}.")]
		public readonly FrozenSet<string> RefineryTypes = [];

		[Desc($"Actor types that are considered harvesters for {nameof(ValuableResourceTypes)}.")]
		public readonly FrozenSet<string> HarvesterTypes = [];

		[Desc("Actor types that are considered to be the base building for expansion. Other enemy units will also be recorded",
			"Defence and production building is suggested")]
		public readonly FrozenSet<string> EnemyBaseBuildingTypes = [];

		[Desc("Delay (in ticks) for updating the indicies.")]
		public readonly int UpdateResourceMapInverval = 67;

		[Desc("The size (in cells) of half of the side length of the indice (in square).")]
		public readonly int ResourceMapStrideRadius = 12;

		public override object Create(ActorInitializer init) { return new ResourceMapBotModule(init.Self, this); }
	}

	public class ResourceIndice
	{
		public int2 IndiceIndex;
		public CPos IndiceCenter;
		public int ResourceCellsCount;
		public CPos ResourceCellsCenter;
		public CPos[] ResourceCreatorLocs;
		public int PlayerRefineryCount;
		public int PlayerHarvetserCount;

		public int EnemyUnitCount;
		public int EnemyBaseCount;
		public int FriendlyBaseCount;
		public int FriendlyUnitCount;

		public ResourceIndice(int2 indiceIndex, CPos indiceCenter)
		{
			IndiceIndex = indiceIndex;
			IndiceCenter = indiceCenter;
			ResourceCreatorLocs = [];
		}
	}

	public class ResourceMapBotModule : IBotTick
	{
		readonly World world;
		readonly Player player;
		readonly List<CPos> resTilesBuffer = [];
		readonly List<CPos> creatorLocsBuffer = [];
		IResourceLayer resourceLayer;
		PlayerResources playerResources;
		public readonly ResourceMapBotModuleInfo Info;

		ResourceIndice[] resourceMapIndices = null;
		readonly int indiceSideLength;
		readonly int indiceResourceScanRadius;
		int resourceMapIndicesColumnCount;
		int resourceMapIndicesRowCount;

		int updateResourceMapIndex = 0;
		int updateResourceMapInterval;
		bool firstTick = true;

		public ResourceMapBotModule(Actor self, ResourceMapBotModuleInfo info)
		{
			world = self.World;
			player = self.Owner;
			indiceSideLength = info.ResourceMapStrideRadius << 1;
			Info = info;

			// FindTilesInAnnulus returns cells in a rough circle shape, and resourceMapIndices are divided in square,
			// so we need a larger range to cover cells in the indice approximately, but avoid takes too much other indices' cells.
			indiceResourceScanRadius = info.ResourceMapStrideRadius * 12 / 10; // ≈ * (sqrt(2) + 1) / 2
		}

		void IBotTick.BotTick(IBot bot)
		{
			if (firstTick)
			{
				resourceLayer = world.WorldActor.TraitOrDefault<IResourceLayer>();
				playerResources = player.PlayerActor.TraitOrDefault<PlayerResources>();
				updateResourceMapInterval = world.LocalRandom.Next(Info.UpdateResourceMapInverval, Info.UpdateResourceMapInverval << 1);

				if (resourceMapIndices == null && resourceLayer != null)
				{
					var map = world.Map;
					var actualMapWidth = map.Bounds.Width;
					var actualMapHeight = map.Bounds.Height;
					var xoffset = map.Bounds.X;
					var yoffset = map.Bounds.Y;

					resourceMapIndicesColumnCount = (actualMapWidth + indiceSideLength - 1) / indiceSideLength;
					resourceMapIndicesRowCount = (actualMapHeight + indiceSideLength - 1) / indiceSideLength;

					var overallIndiceWidth = resourceMapIndicesColumnCount * indiceSideLength;
					var overallIndiceHeight = resourceMapIndicesRowCount * indiceSideLength;

					xoffset -= (overallIndiceWidth - actualMapWidth) >> 1;
					yoffset -= (overallIndiceHeight - actualMapHeight) >> 1;

					resourceMapIndices = Exts.MakeArray(resourceMapIndicesColumnCount * resourceMapIndicesRowCount,
						i => new ResourceIndice(new int2(i % resourceMapIndicesColumnCount, i / resourceMapIndicesColumnCount),
						new MPos(
						xoffset + i % resourceMapIndicesColumnCount * indiceSideLength + (indiceSideLength >> 1),
						yoffset + i / resourceMapIndicesColumnCount * indiceSideLength + (indiceSideLength >> 1)).ToCPos(map)));

					for (var i = 0; i < resourceMapIndices.Length; i++)
						UpdateResourceMap(i);
				}

				firstTick = false;
			}

			if (resourceMapIndices == null || resourceMapIndices.Length == 0)
				return;

			if (--updateResourceMapInterval <= 0)
			{
				updateResourceMapInterval = Info.UpdateResourceMapInverval;
				UpdateResourceMap(updateResourceMapIndex);
				updateResourceMapIndex = (updateResourceMapIndex + 1) % resourceMapIndices.Length;
			}
		}

		void UpdateResourceMap(int index)
		{
			if (resourceLayer == null || resourceMapIndices == null || resourceMapIndices.Length == 0)
				return;

			var indice = resourceMapIndices[index];
			var sumCellsX = 0L;
			var sumCellsY = 0L;
			var weightedResourceScore = 0;
			var resourceValues = playerResources?.Info.ResourceValues;

			resTilesBuffer.Clear();
			foreach (var c in world.Map.FindTilesInAnnulus(indice.IndiceCenter, 0, indiceResourceScanRadius))
			{
				var resType = resourceLayer.GetResource(c).Type;
				if (resType == null || !Info.ValuableResourceTypes.Contains(resType))
					continue;

				// Weight high-value resources (e.g. Gems = 50 vs Ore = 25) so MCV expansions and mobile miners
				// naturally prefer richer fields and bias their resource center toward Gems.
				var weight = 1;
				if (resourceValues != null && resourceValues.TryGetValue(resType, out var val) && val >= 40)
					weight = Math.Min(4, val / 25);

				sumCellsX += (long)c.X * weight;
				sumCellsY += (long)c.Y * weight;
				weightedResourceScore += weight;
				resTilesBuffer.Add(c);
			}

			var resTilesCount = resTilesBuffer.Count;
			var bestCell = CPos.Zero;
			if (resTilesCount != 0)
			{
				var resAvgCell = new CPos((int)(sumCellsX / weightedResourceScore), (int)(sumCellsY / weightedResourceScore));
				bestCell = resTilesBuffer[0];
				var bestDist = (bestCell - resAvgCell).LengthSquared;
				for (var i = 1; i < resTilesCount; i++)
				{
					var c = resTilesBuffer[i];
					var dist = (c - resAvgCell).LengthSquared;
					if (dist < bestDist)
					{
						bestDist = dist;
						bestCell = c;
					}
				}
			}

			var refineryCount = 0;
			var harvesterCount = 0;
			var normalEnemyCount = 0;
			var highThreatEnemyCount = 0;
			var friendlyBaseCount = 0;
			var friendlyUnitCount = 0;

			creatorLocsBuffer.Clear();
			foreach (var a in world.FindActorsInCircle(world.Map.CenterOfCell(indice.IndiceCenter), WDist.FromCells(indiceResourceScanRadius)))
			{
				if (a.IsDead || a.Disposed)
					continue;

				if (a.AppearsHostileTo(player.PlayerActor))
				{
					if (AIUtils.GetActorMetadata(a.Info).IsBuilding && Info.EnemyBaseBuildingTypes.Contains(a.Info.Name))
						highThreatEnemyCount++;
					else
						normalEnemyCount++;
				}
				else if (a.Owner.RelationshipWith(player) == PlayerRelationship.Ally)
				{
					if (AIUtils.GetActorMetadata(a.Info).IsBuilding && Info.EnemyBaseBuildingTypes.Contains(a.Info.Name))
						friendlyBaseCount++;
					else
						friendlyUnitCount++;

					if (a.Owner == player)
					{
						if (Info.RefineryTypes.Contains(a.Info.Name))
							refineryCount++;

						if (Info.HarvesterTypes.Contains(a.Info.Name))
							harvesterCount++;
					}
				}

				if (Info.ResourceCreatorTypes.Count > 0 && Info.ResourceCreatorTypes.Contains(a.Info.Name))
					creatorLocsBuffer.Add(a.Location);
			}

			indice.ResourceCellsCount = weightedResourceScore;
			indice.ResourceCellsCenter = bestCell;
			if (!AreCreatorLocsEqual(indice.ResourceCreatorLocs, creatorLocsBuffer))
				indice.ResourceCreatorLocs = creatorLocsBuffer.Count > 0 ? creatorLocsBuffer.ToArray() : [];
			indice.PlayerRefineryCount = refineryCount;
			indice.PlayerHarvetserCount = harvesterCount;
			indice.EnemyUnitCount = normalEnemyCount;
			indice.EnemyBaseCount = highThreatEnemyCount;
			indice.FriendlyBaseCount = friendlyBaseCount;
			indice.FriendlyUnitCount = friendlyUnitCount;
		}

		static bool AreCreatorLocsEqual(CPos[] existing, List<CPos> updated)
		{
			if (existing == null)
				return updated.Count == 0;

			if (existing.Length != updated.Count)
				return false;

			for (var i = 0; i < existing.Length; i++)
				if (existing[i] != updated[i])
					return false;

			return true;
		}

		public int GetIndicesLength()
		{
			return resourceMapIndices?.Length ?? 0;
		}

		public int GetIndiceSideLength()
		{
			return indiceSideLength;
		}

		public int GetIndiceColumnCount()
		{
			return resourceMapIndicesColumnCount;
		}

		public int GetIndiceRowCount()
		{
			return resourceMapIndicesRowCount;
		}

		public int GetIndiceScanRadius()
		{
			return indiceResourceScanRadius;
		}

		public (int IndiceCount, int EnemyUnitCount, int EnemyBaseCount) GetNearbyIndicesThreat(int index)
		{
			if (resourceMapIndices == null || index < 0 || index >= resourceMapIndices.Length)
				return (0, 0, 0);

			var baseIndice = resourceMapIndices[index];

			var indiceCount = 0;
			var nearbyEnemyBase = 0;
			var nearbyEnemyUnit = 0;

			var x = baseIndice.IndiceIndex.X;
			var y = baseIndice.IndiceIndex.Y;

			for (var dy = -1; dy <= 1; dy++)
			{
				var ny = y + dy;
				if (ny < 0 || ny >= resourceMapIndicesRowCount)
					continue;

				for (var dx = -1; dx <= 1; dx++)
				{
					var nx = x + dx;
					if (nx < 0 || nx >= resourceMapIndicesColumnCount)
						continue;

					var offsetIndex = nx + ny * resourceMapIndicesColumnCount;
					if (offsetIndex != index)
					{
						var indice = resourceMapIndices[offsetIndex];
						nearbyEnemyBase += indice.EnemyBaseCount - indice.FriendlyBaseCount;
						nearbyEnemyUnit += indice.EnemyUnitCount - indice.FriendlyUnitCount;
						indiceCount++;
					}
				}
			}

			return (indiceCount, Math.Max(nearbyEnemyUnit, 0), Math.Max(nearbyEnemyBase, 0));
		}

		public ResourceIndice GetIndice(int i)
		{
			if (resourceMapIndices == null || i < 0 || i >= resourceMapIndices.Length)
				return null;

			return resourceMapIndices[i];
		}

		public ResourceIndice FindClosestIndiceFromCPos(CPos cpos)
		{
			if (resourceMapIndices == null || resourceMapIndices.Length == 0)
				return null;

			var maxDist = int.MaxValue;
			var best = 0;

			for (var i = 0; i < resourceMapIndices.Length; i++)
			{
				var index = resourceMapIndices[i];
				var dist = (index.IndiceCenter - cpos).LengthSquared;
				if (dist < maxDist)
				{
					maxDist = dist;
					best = i;
				}
			}

			return GetIndice(best);
		}
	}
}
