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
using System.Collections.Immutable;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Pathfinder;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public interface ISlaveOwner
	{
		bool IsDeployed { get; }
		int SlaveScanRadius { get; }
		IReadOnlyList<Actor> Slaves { get; }
		Actor CurrentThreat { get; }
		void UnlinkSlave(Actor slave, bool killed);
		void NotifyUnderAttack(Actor self, Actor attacker);
	}

	public sealed class SlaveRosterState
	{
		public readonly Actor[] LiveSlaves;
		public readonly int PackedSlaveCount;
		public readonly int[] RespawnTimers;
		public readonly CPos? PendingHarvestCell;
		public readonly CPos? PendingMoveCell;
		public readonly bool ManualHold;

		public SlaveRosterState(
			Actor[] liveSlaves,
			int packedSlaveCount,
			int[] respawnTimers,
			CPos? pendingHarvestCell,
			CPos? pendingMoveCell,
			bool manualHold)
		{
			LiveSlaves = liveSlaves ?? [];
			PackedSlaveCount = packedSlaveCount;
			RespawnTimers = respawnTimers ?? [];
			PendingHarvestCell = pendingHarvestCell;
			PendingMoveCell = pendingMoveCell;
			ManualHold = manualHold;
		}
	}

	public sealed class SlaveRosterInit : ValueActorInit<SlaveRosterState>, ISingleInstanceInit, ISuppressInitExport
	{
		public SlaveRosterInit(SlaveRosterState value)
			: base(value) { }
	}

	static class SlaveMinerHelper
	{
		public static bool HasResourceAt(IResourceLayer resLayer, CPos cell, ImmutableArray<string> allowedResources)
		{
			if (resLayer == null)
				return false;

			var res = resLayer.GetResource(cell);
			if (string.IsNullOrEmpty(res.Type) || res.Density == 0)
				return false;

			if (allowedResources.IsDefaultOrEmpty)
				return true;

			for (var i = 0; i < allowedResources.Length; i++)
			{
				if (string.Equals(res.Type, allowedResources[i], StringComparison.OrdinalIgnoreCase))
					return true;
			}

			return false;
		}

		public static Locomotor ResolveLocomotor(World world, string actorName)
		{
			if (string.IsNullOrEmpty(actorName))
				return null;

			if (!world.Map.Rules.Actors.TryGetValue(actorName.ToLowerInvariant(), out var actorInfo))
				return null;

			var locoName = actorInfo.TraitInfoOrDefault<MobileInfo>()?.Locomotor;
			if (string.IsNullOrEmpty(locoName))
				return null;

			foreach (var l in world.WorldActor.TraitsImplementing<Locomotor>())
				if (l.Info.Name == locoName)
					return l;

			return null;
		}

		public static CPos GetPathStartCell(Actor mover, BuildingInfo buildingInfo, Locomotor moverLocomotor)
		{
			if (mover.TraitOrDefault<Mobile>() != null || buildingInfo == null || moverLocomotor == null)
				return mover.Location;

			var topLeft = mover.Location;
			var dims = buildingInfo.Dimensions;
			for (var dy = -1; dy <= dims.Y; dy++)
			{
				for (var dx = -1; dx <= dims.X; dx++)
				{
					if (dx >= 0 && dx < dims.X && dy >= 0 && dy < dims.Y)
						continue;

					var cell = topLeft + new CVec(dx, dy);
					if (mover.World.Map.Contains(cell)
						&& moverLocomotor.MovementCostToEnterCell(mover, cell, BlockedByActor.Immovable, mover) != PathGraph.MovementCostForUnreachableCell)
						return cell;
				}
			}

			return mover.Location;
		}

		public static bool FindClosestReachableOre(
			World world,
			Actor miner,
			CPos topLeft,
			BuildingInfo buildingInfo,
			int scanRadius,
			ImmutableArray<string> allowedResources,
			Locomotor slaveLocomotor,
			out CPos bestOreCell,
			out int bestDistSq)
		{
			bestOreCell = CPos.Zero;
			bestDistSq = int.MaxValue;

			var resLayer = world.WorldActor.TraitOrDefault<IResourceLayer>();
			if (resLayer == null)
				return false;

			var pathFinder = world.WorldActor.TraitOrDefault<IPathFinder>();
			var dims = buildingInfo != null ? buildingInfo.Dimensions : new CVec(1, 1);
			var perimeter = new List<CPos>(12);

			if (buildingInfo != null)
			{
				for (var dy = -1; dy <= dims.Y; dy++)
				{
					for (var dx = -1; dx <= dims.X; dx++)
					{
						if (dx >= 0 && dx < dims.X && dy >= 0 && dy < dims.Y)
							continue;

						var cell = topLeft + new CVec(dx, dy);
						if (!world.Map.Contains(cell))
							continue;

						if (slaveLocomotor != null
							&& slaveLocomotor.MovementCostToEnterCell(miner, cell, BlockedByActor.Immovable, miner) == PathGraph.MovementCostForUnreachableCell)
							continue;

						perimeter.Add(cell);
					}
				}
			}
			else
			{
				perimeter.Add(topLeft);
			}

			if (perimeter.Count == 0)
				return false;

			var maxX = topLeft.X + dims.X - 1;
			var maxY = topLeft.Y + dims.Y - 1;
			var searchRadius = scanRadius + Math.Max(dims.X, dims.Y);
			var maxDistSq = scanRadius * scanRadius;

			foreach (var cell in world.Map.FindTilesInCircle(topLeft, searchRadius))
			{
				if (!HasResourceAt(resLayer, cell, allowedResources))
					continue;

				var dx = cell.X < topLeft.X ? topLeft.X - cell.X : (cell.X > maxX ? cell.X - maxX : 0);
				var dy = cell.Y < topLeft.Y ? topLeft.Y - cell.Y : (cell.Y > maxY ? cell.Y - maxY : 0);
				var distSq = dx * dx + dy * dy;
				if (distSq > maxDistSq || distSq >= bestDistSq)
					continue;

				if (slaveLocomotor != null
					&& slaveLocomotor.MovementCostToEnterCell(miner, cell, BlockedByActor.Immovable, miner) == PathGraph.MovementCostForUnreachableCell)
					continue;

				if (pathFinder != null && slaveLocomotor != null)
				{
					var nearestPerimeter = perimeter[0];
					var nearestPerimDistSq = (nearestPerimeter - cell).LengthSquared;
					for (var p = 1; p < perimeter.Count; p++)
					{
						var pd = (perimeter[p] - cell).LengthSquared;
						if (pd < nearestPerimDistSq)
						{
							nearestPerimDistSq = pd;
							nearestPerimeter = perimeter[p];
						}
					}

					if (!pathFinder.PathMightExistForLocomotorBlockedByImmovable(slaveLocomotor, nearestPerimeter, cell))
						continue;
				}

				bestDistSq = distSq;
				bestOreCell = cell;
			}

			return bestDistSq != int.MaxValue;
		}

		public static bool FindBestDeployCellNear(
			World world,
			Actor mover,
			ActorInfo deployedInfo,
			BuildingInfo deployedBi,
			CVec deployOffset,
			CPos anchorCell,
			int searchRadius,
			int slaveScanRadius,
			ImmutableArray<string> allowedResources,
			Locomotor moverLocomotor,
			Locomotor slaveLocomotor,
			bool avoidOtherMiners,
			out CPos bestDeployCell,
			out int bestOreDistSq)
		{
			bestDeployCell = CPos.Zero;
			bestOreDistSq = int.MaxValue;

			var pathFinder = world.WorldActor.TraitOrDefault<IPathFinder>();
			var startCell = GetPathStartCell(mover, mover.Info.TraitInfoOrDefault<BuildingInfo>(), moverLocomotor);

			List<CPos> otherMiners = null;
			if (avoidOtherMiners)
			{
				otherMiners = [];
				foreach (var a in world.ActorsWithTrait<SlaveMiner>())
				{
					if (a.Actor == mover || a.Actor.Owner != mover.Owner || a.Actor.IsDead || a.Actor.Disposed)
						continue;

					otherMiners.Add(a.Actor.Location);
				}
			}

			var bestScore = int.MaxValue;
			var found = false;

			foreach (var deployCell in world.Map.FindTilesInCircle(anchorCell, searchRadius))
			{
				var topLeft = deployCell + deployOffset;
				if (!world.Map.Contains(topLeft))
					continue;

				if (!world.CanPlaceBuilding(topLeft, deployedInfo, deployedBi, mover))
					continue;

				if (moverLocomotor != null
					&& moverLocomotor.MovementCostToEnterCell(mover, deployCell, BlockedByActor.Immovable, mover) == PathGraph.MovementCostForUnreachableCell)
					continue;

				if (pathFinder != null && moverLocomotor != null
					&& startCell != deployCell
					&& !pathFinder.PathMightExistForLocomotorBlockedByImmovable(moverLocomotor, startCell, deployCell))
					continue;

				if (!FindClosestReachableOre(world, mover, topLeft, deployedBi, slaveScanRadius, allowedResources, slaveLocomotor, out _, out var oreDistSq))
					continue;

				var anchorDistSq = (deployCell - anchorCell).LengthSquared;
				var travelDistSq = (deployCell - startCell).LengthSquared;
				var crowdingPenalty = 0;
				if (otherMiners != null)
				{
					for (var i = 0; i < otherMiners.Count; i++)
					{
						var dSq = (topLeft - otherMiners[i]).LengthSquared;
						if (dSq < 16)
							crowdingPenalty += 200;
						else if (dSq < 36)
							crowdingPenalty += 40;
					}
				}

				var score = oreDistSq * 24 + anchorDistSq * 6 + Math.Min(travelDistSq, 400) + crowdingPenalty;
				if (score < bestScore)
				{
					bestScore = score;
					bestDeployCell = deployCell;
					bestOreDistSq = oreDistSq;
					found = true;
				}
			}

			return found;
		}

		public static bool FindBestDeployCellNearSelf(
			World world,
			Actor mover,
			ActorInfo deployedInfo,
			BuildingInfo deployedBi,
			CVec deployOffset,
			int maxRadius,
			Locomotor moverLocomotor,
			out CPos bestDeployCell)
		{
			bestDeployCell = CPos.Zero;
			var pathFinder = world.WorldActor.TraitOrDefault<IPathFinder>();
			var startCell = mover.Location;
			var bestDistSq = int.MaxValue;
			var found = false;

			foreach (var deployCell in world.Map.FindTilesInCircle(startCell, maxRadius))
			{
				var topLeft = deployCell + deployOffset;
				if (!world.Map.Contains(topLeft))
					continue;

				if (!world.CanPlaceBuilding(topLeft, deployedInfo, deployedBi, mover))
					continue;

				if (moverLocomotor != null
					&& moverLocomotor.MovementCostToEnterCell(mover, deployCell, BlockedByActor.Immovable, mover) == PathGraph.MovementCostForUnreachableCell)
					continue;

				if (pathFinder != null && moverLocomotor != null
					&& startCell != deployCell
					&& !pathFinder.PathMightExistForLocomotorBlockedByImmovable(moverLocomotor, startCell, deployCell))
					continue;

				var distSq = (deployCell - startCell).LengthSquared;
				if (distSq < bestDistSq)
				{
					bestDistSq = distSq;
					bestDeployCell = deployCell;
					found = true;
				}
			}

			return found;
		}

		public static bool FindNearestOreAndDeployCell(
			World world,
			Actor mover,
			ActorInfo deployedInfo,
			BuildingInfo deployedBi,
			CVec deployOffset,
			CPos scanOrigin,
			int longScanRadius,
			int slaveScanRadius,
			ImmutableArray<string> allowedResources,
			Locomotor moverLocomotor,
			Locomotor slaveLocomotor,
			bool requireExplored,
			out CPos bestDeployCell,
			out CPos bestOreCell,
			out int bestOreDistSq)
		{
			bestDeployCell = CPos.Zero;
			bestOreCell = CPos.Zero;
			bestOreDistSq = int.MaxValue;

			var resLayer = world.WorldActor.TraitOrDefault<IResourceLayer>();
			if (resLayer == null)
				return false;

			var pathFinder = world.WorldActor.TraitOrDefault<IPathFinder>();
			var startCell = GetPathStartCell(mover, mover.Info.TraitInfoOrDefault<BuildingInfo>(), moverLocomotor);

			// Collect representative ore cluster anchors sorted by proximity so scanning 48-cell radius stays O(1) fast.
			var anchors = new List<CPos>(8);
			foreach (var cell in world.Map.FindTilesInCircle(scanOrigin, longScanRadius))
			{
				if (requireExplored && !mover.Owner.Shroud.IsExplored(cell))
					continue;

				if (!HasResourceAt(resLayer, cell, allowedResources))
					continue;

				var tooCloseToExisting = false;
				for (var i = 0; i < anchors.Count; i++)
				{
					if ((anchors[i] - cell).LengthSquared < 25)
					{
						tooCloseToExisting = true;
						break;
					}
				}

				if (tooCloseToExisting)
					continue;

				if (slaveLocomotor != null
					&& slaveLocomotor.MovementCostToEnterCell(mover, cell, BlockedByActor.Immovable, mover) == PathGraph.MovementCostForUnreachableCell)
					continue;

				if (pathFinder != null && moverLocomotor != null
					&& !pathFinder.PathMightExistForLocomotorBlockedByImmovable(moverLocomotor, startCell, cell))
					continue;

				anchors.Add(cell);
				if (anchors.Count >= 8)
					break;
			}

			var bestScore = int.MaxValue;
			var found = false;

			for (var i = 0; i < anchors.Count; i++)
			{
				var anchor = anchors[i];
				if (!FindBestDeployCellNear(
					world, mover, deployedInfo, deployedBi, deployOffset,
					anchor, searchRadius: 6, slaveScanRadius, allowedResources,
					moverLocomotor, slaveLocomotor, avoidOtherMiners: true,
					out var deployCell, out var oreDistSq))
					continue;

				var travelDistSq = (deployCell - startCell).LengthSquared;
				var score = travelDistSq + oreDistSq * 12;
				if (score < bestScore)
				{
					bestScore = score;
					bestDeployCell = deployCell;
					bestOreCell = anchor;
					bestOreDistSq = oreDistSq;
					found = true;
				}
			}

			return found;
		}

		public static Actor ResolveThreatActor(Actor attacker)
		{
			if (attacker == null || attacker.Disposed)
				return null;

			if (!attacker.IsInWorld)
			{
				var passenger = attacker.TraitOrDefault<Passenger>();
				if (passenger != null && passenger.Transport != null)
					return passenger.Transport;

				foreach (var redirect in attacker.TraitsImplementing<IAttackerRedirect>())
				{
					var redirected = redirect.RedirectAttacker(attacker);
					if (redirected != null && redirected.IsInWorld && !redirected.IsDead)
						return redirected;
				}
			}

			return attacker;
		}

		public static bool IsValidGroundThreat(Actor ownerActor, Actor candidate, WDist maxRange)
		{
			if (ownerActor == null || ownerActor.OccupiesSpace == null || ownerActor.Owner == null
				|| candidate == null || candidate.IsDead || candidate.Disposed || !candidate.IsInWorld
				|| candidate.OccupiesSpace == null || candidate.Owner == null)
				return false;

			if (ownerActor.Owner.RelationshipWith(candidate.Owner) != PlayerRelationship.Enemy)
				return false;

			if (candidate.World.Map.DistanceAboveTerrain(candidate.CenterPosition).Length > 128)
				return false;

			return (candidate.CenterPosition - ownerActor.CenterPosition).HorizontalLengthSquared <= (long)maxRange.Length * maxRange.Length;
		}

		public static Player ResolveLiberator(Actor self, AttackInfo e)
		{
			return e.Attacker != null && !e.Attacker.Disposed && e.Attacker.Owner != null
				&& self.Owner.RelationshipWith(e.Attacker.Owner) == PlayerRelationship.Enemy
				&& !e.Attacker.Owner.NonCombatant
				&& e.Attacker.Owner.WinState != WinState.Lost
				? e.Attacker.Owner
				: null;
		}

		public static bool SpawnFreedSlaves(World world, string slaveActorName, CPos originCell, Player liberator, int count)
		{
			if (count <= 0 || liberator == null || world.Disposing)
				return false;

			var slaveName = slaveActorName.ToLowerInvariant();
			if (!world.Map.Rules.Actors.TryGetValue(slaveName, out var slaveRules))
				return false;

			var ip = slaveRules.TraitInfoOrDefault<IPositionableInfo>();
			if (ip == null)
				return false;

			var spawned = 0;
			foreach (var cell in world.Map.FindTilesInCircle(originCell, 3))
			{
				while (spawned < count && ip.CanEnterCell(world, null, cell))
				{
					var subCell = ip.SharesCell ? world.ActorMap.FreeSubCell(cell) : SubCell.FullCell;
					if (ip.SharesCell && subCell == SubCell.Invalid)
						break;

					var slave = world.CreateActor(slaveName,
					[
						new OwnerInit(liberator),
						new LocationInit(cell),
						new SubCellInit(subCell),
						new FacingInit(new WAngle(world.SharedRandom.Next(1024))),
					]);

					slave.TraitOrDefault<SlaveWorker>()?.FreeSlave(slave, liberator);
					spawned++;
				}

				if (spawned >= count)
					break;
			}

			return spawned > 0;
		}

		public static void PlayLiberationSound(WPos pos, string sound)
		{
			if (!string.IsNullOrEmpty(sound))
				Game.Sound.Play(SoundType.World, sound, pos);
		}
	}
}
