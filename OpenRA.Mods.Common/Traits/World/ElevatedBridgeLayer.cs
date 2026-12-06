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

using System.Collections.Generic;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Pathfinder;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.World)]
	public class ElevatedBridgeLayerInfo : TraitInfo, ILobbyCustomRulesIgnore, ICustomMovementLayerInfo
	{
		[Desc("Terrain type used by cells outside any elevated bridge footprint.")]
		public readonly string ImpassableTerrainType = "Impassable";

		public override object Create(ActorInitializer init) { return new ElevatedBridgeLayer(init.Self, this); }
	}

	public class ElevatedBridgeLayer : ICustomMovementLayer, IElevatedCellPicker, IWorldLoaded
	{
		readonly World world;
		readonly Map map;
		readonly byte impassableTerrainIndex;
		readonly CellLayer<WPos> cellCenters;
		readonly CellLayer<byte> terrainIndices;
		readonly CellLayer<byte> baseTerrainIndices;
		readonly HashSet<CPos> ends = [];
		readonly HashSet<MPos> destroyedCells = [];
		Locomotor[] locomotors;

		public bool IsEnabled { get; }

		public ElevatedBridgeLayer(Actor self, ElevatedBridgeLayerInfo info)
		{
			world = self.World;
			map = self.World.Map;
			impassableTerrainIndex = map.Rules.TerrainInfo.GetTerrainIndex(info.ImpassableTerrainType);
			cellCenters = new CellLayer<WPos>(map);
			terrainIndices = new CellLayer<byte>(map);
			baseTerrainIndices = new CellLayer<byte>(map);
			terrainIndices.Clear(impassableTerrainIndex);
			baseTerrainIndices.Clear(impassableTerrainIndex);

			var cellHeight = map.CellHeightStep.Length;
			foreach (var tti in self.Info.TraitInfos<ElevatedBridgePlaceholderInfo>())
			{
				IsEnabled = true;

				var terrain = map.Rules.TerrainInfo.GetTerrainIndex(tti.TerrainType);
				foreach (var c in tti.BridgeCells())
				{
					var uv = c.ToMPos(map);
					if (!terrainIndices.Contains(uv))
						continue;

					baseTerrainIndices[uv] = terrain;
					terrainIndices[uv] = destroyedCells.Contains(uv) ? impassableTerrainIndex : terrain;

					var pos = map.CenterOfCell(c);
					cellCenters[uv] = pos - new WVec(0, 0, pos.Z - cellHeight * tti.Height);
				}

				var end = tti.EndCells();
				foreach (var c in end)
				{
					// Need to explicitly set both default and elevated bridge layers, otherwise the .Contains check will fail
					ends.Add(new CPos(c.X, c.Y, 0));
					ends.Add(new CPos(c.X, c.Y, CustomMovementLayerType.ElevatedBridge));
				}
			}
		}

		public void WorldLoaded(World world, WorldRenderer wr)
		{
			locomotors = world.WorldActor.TraitsImplementing<Locomotor>().ToArray();
		}

		public void SetCellsDestroyed(IEnumerable<CPos> groundCells, bool destroyed, Actor killer = null, BitSet<DamageType> damageTypes = default)
		{
			foreach (var c in groundCells)
			{
				var uv = c.ToMPos(map);
				if (!terrainIndices.Contains(uv))
					continue;

				if (destroyed)
				{
					destroyedCells.Add(uv);
					terrainIndices[uv] = impassableTerrainIndex;
				}
				else
				{
					destroyedCells.Remove(uv);
					terrainIndices[uv] = baseTerrainIndices[uv];
				}

				var elevatedCell = new CPos(c.X, c.Y, CustomMovementLayerType.ElevatedBridge);
				if (locomotors != null)
					foreach (var l in locomotors)
						l.RefreshCustomLayerCell(elevatedCell);

				if (destroyed)
				{
					foreach (var a in world.ActorMap.GetActorsAt(elevatedCell).ToArray())
						if (!a.IsDead && a.Info.HasTraitInfo<IPositionableInfo>())
							a.Kill(killer ?? world.WorldActor, damageTypes);
				}
			}
		}

		bool ICustomMovementLayer.EnabledForLocomotor(LocomotorInfo li) { return IsEnabled; }
		byte ICustomMovementLayer.Index => CustomMovementLayerType.ElevatedBridge;
		bool ICustomMovementLayer.InteractsWithDefaultLayer => true;
		bool ICustomMovementLayer.ReturnToGroundLayerOnIdle => false;

		WPos ICustomMovementLayer.CenterOfCell(CPos cell)
		{
			return cellCenters[cell];
		}

		short ICustomMovementLayer.EntryMovementCost(LocomotorInfo li, CPos cell)
		{
			return ends.Contains(cell) ? (short)0 : PathGraph.MovementCostForUnreachableCell;
		}

		short ICustomMovementLayer.ExitMovementCost(LocomotorInfo li, CPos cell)
		{
			return ends.Contains(cell) ? (short)0 : PathGraph.MovementCostForUnreachableCell;
		}

		byte ICustomMovementLayer.GetTerrainIndex(CPos cell)
		{
			return terrainIndices[cell];
		}

		public bool TryGetCellCenter(CPos cell, out WPos center)
		{
			var uv = cell.ToMPos(map);
			if (IsEnabled && baseTerrainIndices.Contains(uv) && baseTerrainIndices[uv] != impassableTerrainIndex)
			{
				center = cellCenters[uv];
				return true;
			}

			center = WPos.Zero;
			return false;
		}

		bool IElevatedCellPicker.HasElevatedCells => IsEnabled;
		byte IElevatedCellPicker.LayerIndex => CustomMovementLayerType.ElevatedBridge;

		bool IElevatedCellPicker.ContainsCell(CPos cell)
		{
			var uv = cell.ToMPos(map);
			return IsEnabled && terrainIndices.Contains(uv) && terrainIndices[uv] != impassableTerrainIndex;
		}

		WPos IElevatedCellPicker.CenterOfCell(CPos cell)
		{
			return cellCenters[cell];
		}
	}
}
