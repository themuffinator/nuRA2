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
using System.Runtime.CompilerServices;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.Common
{
	public enum BuildingType { Building, Defense, Refinery }

	public enum WaterCheck { NotChecked, EnoughWater, NotEnoughWater, DontCheck }

	public sealed class BotActorMetadata
	{
		public readonly int Cost;
		public readonly bool IsBuilding;
		public readonly bool HasWeapon;
		public readonly bool IsCoreStructure;
		public readonly bool IsEconOrProd;
		public readonly bool IsHarvester;
		public readonly bool IsAircraft;
		public readonly bool IsCapturer;
		public readonly bool IsDemolisher;
		public readonly bool IsHusk;
		public readonly bool IsPower;
		public readonly bool IsRefinery;
		public readonly bool IsBaseBuilding;
		public readonly bool IsSupportPower;

		internal BotActorMetadata(ActorInfo info)
		{
			Cost = info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 0;
			IsBuilding = info.HasTraitInfo<BuildingInfo>();
			HasWeapon = info.HasTraitInfo<AttackBaseInfo>();
			IsBaseBuilding = info.HasTraitInfo<BaseBuildingInfo>();
			IsSupportPower = info.HasTraitInfo<SupportPowerInfo>();
			IsCoreStructure = IsBaseBuilding || IsSupportPower;
			IsHarvester = info.HasTraitInfo<HarvesterInfo>();
			IsRefinery = info.HasTraitInfo<RefineryInfo>();
			IsEconOrProd = IsHarvester || IsRefinery || info.HasTraitInfo<ProductionInfo>();
			IsAircraft = info.HasTraitInfo<AircraftInfo>();
			IsCapturer = info.HasTraitInfo<CapturesInfo>();
			IsDemolisher = info.HasTraitInfo<DemolitionInfo>();
			IsHusk = info.HasTraitInfo<HuskInfo>();
			IsPower = info.HasTraitInfo<PowerInfo>();
		}
	}

	public static class AIUtils
	{
		static readonly ConditionalWeakTable<ActorInfo, BotActorMetadata> ActorMetadataCache = [];
		static readonly Damage InvulnerabilityProbeDamage = new(1);

		public static BotActorMetadata GetActorMetadata(ActorInfo info)
		{
			return ActorMetadataCache.GetValue(info, static ai => new BotActorMetadata(ai));
		}

		public static bool IsInvulnerableToDamage(Actor target, Actor attacker)
		{
			if (target == null || target.IsDead || target.Disposed)
				return false;

			foreach (var mod in target.TraitsImplementing<IDamageModifier>())
				if (mod.GetDamageModifier(attacker, InvulnerabilityProbeDamage) <= 0)
					return true;

			return false;
		}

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
			var tileSet = new HashSet<CPos>(tiles);
			var adjacentTiles = new List<CPos>();
			foreach (var tile in Util.ExpandFootprint(tiles, true))
				if (!tileSet.Contains(tile) && world.Map.Contains(tile))
					adjacentTiles.Add(tile);

			var seenBlockers = new HashSet<Actor>();
			for (var i = 0; i < tiles.Count; i++)
			{
				foreach (var a in world.ActorMap.GetActorsAt(tiles[i]))
				{
					if (a.Owner != owner || !a.IsIdle || (ignoreActor != null && a == ignoreActor) || !seenBlockers.Add(a))
						continue;

					var move = a.TraitOrDefault<IMove>();
					if (move == null)
						continue;

					CPos moveCell;
					if (move is Mobile mobile)
					{
						var found = false;
						var bestDistSq = int.MaxValue;
						moveCell = default;
						for (var t = 0; t < adjacentTiles.Count; t++)
						{
							var candidate = adjacentTiles[t];
							if (!mobile.CanEnterCell(candidate))
								continue;

							var distSq = (candidate - a.Location).LengthSquared;
							if (!found || distSq < bestDistSq)
							{
								bestDistSq = distSq;
								moveCell = candidate;
								found = true;
							}
						}

						if (!found)
							continue;
					}
					else if (move is Aircraft)
						moveCell = a.Location;
					else
						continue;

					yield return new Order("Move", a, Target.FromCell(world, moveCell), false)
					{
						SuppressVisualFeedback = true
					};
				}
			}
		}
	}
}
