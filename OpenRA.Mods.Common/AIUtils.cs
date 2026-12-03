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

using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.Common
{
	public enum BuildingType { Building, Defense, Refinery }

	public enum WaterCheck { NotChecked, EnoughWater, NotEnoughWater, DontCheck }

	public static class AIUtils
	{
		public static bool IsAreaAvailable<T>(World world, Player player, Map map, int radius, FrozenSet<string> terrainTypes)
		{
			// TODO: Properly check building foundation rather than 3x3 area.
			foreach (var actor in world.ActorsHavingTrait<T>())
			{
				if (actor.Owner != player || actor.IsDead || !actor.IsInWorld)
					continue;

				foreach (var cell in map.FindTilesInCircle(actor.Location, radius))
				{
					if (!map.Contains(cell) || !terrainTypes.Contains(map.GetTerrainInfo(cell).Type))
						continue;

					var allAdjacentMatch = true;
					foreach (var adjacent in Util.AdjacentCells(world, Target.FromCell(world, cell)))
					{
						if (!map.Contains(adjacent) || !terrainTypes.Contains(map.GetTerrainInfo(adjacent).Type))
						{
							allAdjacentMatch = false;
							break;
						}
					}

					if (allAdjacentMatch)
						return true;
				}
			}

			return false;
		}

		public static bool IsBuildingAreaAvailable<T>(World world, Player player, Map map, int radius, BuildingInfo buildingInfo, FrozenSet<string> terrainTypes)
		{
			if (buildingInfo == null)
				return IsAreaAvailable<T>(world, player, map, radius, terrainTypes);

			var requiredTerrain = buildingInfo.TerrainTypes.Count > 0 ? buildingInfo.TerrainTypes : terrainTypes;
			var visited = new HashSet<CPos>();
			foreach (var actor in world.ActorsHavingTrait<T>())
			{
				if (actor.Owner != player || actor.IsDead || !actor.IsInWorld)
					continue;

				foreach (var cell in map.FindTilesInCircle(actor.Location, radius))
				{
					if (!visited.Add(cell) || !map.Contains(cell) || !requiredTerrain.Contains(map.GetTerrainInfo(cell).Type))
						continue;

					var footprintMatches = true;
					foreach (var tile in buildingInfo.Tiles(cell))
					{
						if (!map.Contains(tile) || !requiredTerrain.Contains(map.GetTerrainInfo(tile).Type))
						{
							footprintMatches = false;
							break;
						}
					}

					if (footprintMatches)
						return true;
				}
			}

			return false;
		}

		public static ILookup<string, ProductionQueue> FindQueuesByCategory(Player player)
		{
			return player.World.ActorsWithTrait<ProductionQueue>()
				.Where(a => a.Actor.Owner == player && a.Trait.Enabled)
				.Select(a => a.Trait)
				.ToLookup(pq => pq.Info.Type);
		}

		public static void PopulateQueuesByCategory(Player player, Dictionary<string, List<ProductionQueue>> destination)
		{
			foreach (var list in destination.Values)
				list.Clear();

			foreach (var tp in player.World.ActorsWithTrait<ProductionQueue>())
			{
				if (tp.Actor.Owner != player || !tp.Trait.Enabled)
					continue;

				var type = tp.Trait.Info.Type;
				if (!destination.TryGetValue(type, out var list))
				{
					list = [];
					destination.Add(type, list);
				}

				list.Add(tp.Trait);
			}
		}

		public static int CountActorsWithNameAndTrait<T>(string actorName, Player owner)
		{
			var count = 0;
			foreach (var a in owner.World.ActorsHavingTrait<T>())
				if (a.Owner == owner && a.Info.Name == actorName)
					count++;

			return count;
		}

		public static int CountActorByCommonName<TTraitInfo>(
			ActorIndex.OwnerAndNamesAndTrait<TTraitInfo> actorIndex) where TTraitInfo : ITraitInfoInterface
		{
			var count = 0;
			foreach (var a in actorIndex.Actors)
				if (!a.IsDead)
					count++;

			return count;
		}

		// Resolves an AttackInfo attacker to an in-world spatial actor (redirecting passengers and
		// garrisoned units to their containing transport or building), or null for non-spatial
		// attackers such as PlayerActor (e.g. NukeLaunch) or WorldActor.
		public static Actor ResolveSpatialAttacker(Actor attacker)
		{
			if (attacker == null || attacker.Disposed)
				return null;

			if (!attacker.IsInWorld)
			{
				var passenger = attacker.TraitOrDefault<Passenger>();
				if (passenger != null && passenger.Transport != null && passenger.Transport.IsInWorld && !passenger.Transport.IsDead)
					attacker = passenger.Transport;
				else
				{
					foreach (var redirect in attacker.TraitsImplementing<IAttackerRedirect>())
					{
						var redirected = redirect.RedirectAttacker(attacker);
						if (redirected != null && redirected.IsInWorld && !redirected.IsDead)
						{
							attacker = redirected;
							break;
						}
					}
				}
			}

			return attacker.IsInWorld && !attacker.Disposed && attacker.OccupiesSpace != null ? attacker : null;
		}

		public static void BotDebug(string format, params object[] args)
		{
			if (Game.Settings.Debug.BotDebug)
				TextNotificationsManager.Debug(format, args);
		}

		public static IEnumerable<Order> ClearBlockersOrders(List<CPos> tiles, Player owner, Actor ignoreActor = null)
		{
			var world = owner.World;
			var adjacentTiles = Util.ExpandFootprint(tiles, true).Except(tiles)
				.Where(world.Map.Contains).ToList();

			var blockers = tiles.SelectMany(world.ActorMap.GetActorsAt)
				.Where(a => a.Owner == owner && a.IsIdle && (ignoreActor == null || a != ignoreActor))
				.Select(a => new TraitPair<IMove>(a, a.TraitOrDefault<IMove>()))
				.Where(x => x.Trait != null);

			foreach (var blocker in blockers)
			{
				CPos moveCell;
				if (blocker.Trait is Mobile mobile)
				{
					var availableCells = adjacentTiles.Where(t => mobile.CanEnterCell(t)).ToList();
					if (availableCells.Count == 0)
						continue;

					moveCell = blocker.Actor.ClosestCell(availableCells);
				}
				else if (blocker.Trait is Aircraft)
					moveCell = blocker.Actor.Location;
				else
					continue;

				yield return new Order("Move", blocker.Actor, Target.FromCell(world, moveCell), false)
				{
					SuppressVisualFeedback = true
				};
			}
		}
	}
}
