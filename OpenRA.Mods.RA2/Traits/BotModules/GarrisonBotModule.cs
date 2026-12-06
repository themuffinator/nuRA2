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
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Activities;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.BotModules
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Directs RA2 AI infantry (GIs, Conscripts, Initiates) to occupy strategic Garrisonable structures and evacuate endangered garrisons.")]
	public sealed class GarrisonBotModuleInfo : ConditionalTraitInfo
	{
		[ActorReference]
		[Desc("Infantry actor types eligible to be sent into garrisons.")]
		public readonly FrozenSet<string> GarrisonerTypes = new HashSet<string> { "e1", "e2" }.ToFrozenSet();

		[Desc("Ticks between garrison evaluation scans.")]
		public readonly int ScanInterval = 175;

		[Desc("Maximum number of civilian buildings this AI will actively occupy at once.")]
		public readonly int MaxGarrisonedBuildings = 3;

		[Desc("Desired number of infantry to place in each occupied building (clamped to MaxOccupants).")]
		public readonly int TargetOccupantsPerBuilding = 4;

		[Desc("Search radius in cells around the AI's base center for strategic garrison buildings.")]
		public readonly int MaxSearchRadius = 28;

		[Desc("Minimum number of idle garrisonable infantry to keep outside garrisons for attack squads.")]
		public readonly int MinIdleInfantryReserve = 2;

		[Desc("Proactively evacuate occupied garrisons threatened by heavy damage, Desolators, or active radiation.")]
		public readonly bool EnableProactiveEvacuation = true;

		[Desc("Ticks between fast danger-evacuation checks on owned occupied garrisons.")]
		public readonly int EvacuationScanInterval = 40;

		public override object Create(ActorInitializer init) { return new GarrisonBotModule(init.Self, this); }
	}

	public sealed class GarrisonBotModule : ConditionalTrait<GarrisonBotModuleInfo>,
		IBotTick, IBotPositionsUpdated, IGameSaveTraitData
	{
		readonly World world;
		readonly Player player;
		readonly Dictionary<Actor, (Actor Building, int AssignedTick)> assignedUnits = [];
		readonly List<Actor> staleUnits = [];
		readonly List<(Actor Actor, Garrisonable Garrison)> nearbyGarrisons = [];
		readonly List<(Actor Actor, Garrisonable Garrison)> currentlyOwnedGarrisons = [];
		readonly List<(Actor Actor, Garrisonable Garrison)> ownEmptyBunkers = [];
		readonly List<(Actor Actor, Garrisonable Garrison)> neutralGarrisons = [];
		readonly List<(Actor Actor, Garrisonable Garrison)> targetBuildings = [];
		readonly List<Actor> availableInfantry = [];
		readonly List<(Actor Unit, long DistSq)> orderedInfantry = [];
		readonly List<CPos> adjacentCells = [];

		IBotRequestPauseBaseBuilding[] pauseBaseBuilding;
		TintedCellsLayer radiationLayer;
		IPathFinder pathFinder;
		CPos baseCenter;
		int scanTicks;
		int evacuationTicks;

		public GarrisonBotModule(Actor self, GarrisonBotModuleInfo info)
			: base(info)
		{
			world = self.World;
			player = self.Owner;
		}

		protected override void Created(Actor self)
		{
			pauseBaseBuilding = self.Owner.PlayerActor.TraitsImplementing<IBotRequestPauseBaseBuilding>().ToArray();
			radiationLayer = world.WorldActor.TraitsImplementing<TintedCellsLayer>()
				.FirstOrDefault(l => l.Info.Name == "radioactivity");
			pathFinder = world.WorldActor.TraitOrDefault<IPathFinder>();
			base.Created(self);
		}

		protected override void TraitEnabled(Actor self)
		{
			scanTicks = world.LocalRandom.Next(0, Math.Max(1, Info.ScanInterval));
			evacuationTicks = world.LocalRandom.Next(0, Math.Max(1, Info.EvacuationScanInterval));
		}

		void IBotPositionsUpdated.UpdatedBaseCenter(CPos newLocation)
		{
			baseCenter = newLocation;
		}

		void IBotPositionsUpdated.UpdatedDefenseCenter(CPos newLocation) { }

		bool IsLastStandActive()
		{
			if (pauseBaseBuilding == null)
				return false;

			for (var i = 0; i < pauseBaseBuilding.Length; i++)
				if (pauseBaseBuilding[i].PauseBaseBuilding)
					return true;

			return false;
		}

		void IBotTick.BotTick(IBot bot)
		{
			if (player.WinState != WinState.Undefined || Info.MaxGarrisonedBuildings <= 0)
				return;

			if ((Info.EnableProactiveEvacuation || IsLastStandActive()) && --evacuationTicks <= 0)
			{
				evacuationTicks = Math.Max(1, Info.EvacuationScanInterval);
				EvacuateEndangeredGarrisons(bot, IsLastStandActive());
			}

			if (--scanTicks > 0)
				return;

			scanTicks = Math.Max(1, Info.ScanInterval);
			AssignGarrisons(bot);
		}

		void EvacuateEndangeredGarrisons(IBot bot, bool isLastStand)
		{
			foreach (var tp in world.ActorsWithTrait<Garrisonable>())
			{
				if (tp.Trait.IsTraitDisabled || tp.Actor.IsDead || !tp.Actor.IsInWorld)
					continue;

				if (tp.Actor.Owner == player && !tp.Trait.IsEmpty && ShouldEvacuateOccupiedGarrison(tp.Actor, isLastStand))
				{
					bot.QueueOrder(new Order(Garrisonable.EvacuateOrderID, tp.Actor, false)
					{
						SuppressVisualFeedback = true
					});
				}
			}
		}

		bool HasGarrisonClearThreatNearby(Actor building)
		{
			if (building.TraitOrDefault<IvanBombable>()?.HasBomb == true)
				return true;

			if (radiationLayer != null && radiationLayer.HasActiveCells)
			{
				foreach (var cell in world.Map.FindTilesInCircle(building.Location, 2))
					if (world.Map.Contains(cell) && radiationLayer.GetLevel(cell) > 0)
						return true;
			}

			foreach (var a in world.FindActorsInCircle(building.CenterPosition, WDist.FromCells(6)))
			{
				if (a.IsDead || !a.AppearsHostileTo(player.PlayerActor))
					continue;

				if (a.Info.Name is "deso" or "dtruck" or "terror" or "civan")
					return true;

				if (a.Info.Name == "ivan" && (a.CenterPosition - building.CenterPosition).HorizontalLengthSquared <= WDist.FromCells(4).LengthSquared)
					return true;
			}

			return false;
		}

		bool HasHeavyEnemyCampersNearby(Actor building)
		{
			var hostileCombatants = 0;
			foreach (var a in world.FindActorsInCircle(building.CenterPosition, WDist.FromCells(6)))
			{
				if (a.IsDead || !a.IsInWorld || !a.AppearsHostileTo(player.PlayerActor) || !a.CanBeViewedByPlayer(player))
					continue;

				var meta = AIUtils.GetActorMetadata(a.Info);
				if (!meta.HasWeapon)
					continue;

				if (meta.IsBuilding)
					return true;

				if (++hostileCombatants >= 2)
					return true;
			}

			return false;
		}

		bool ShouldEvacuateOccupiedGarrison(Actor building, bool isLastStand)
		{
			if (isLastStand)
				return true;

			if (!Info.EnableProactiveEvacuation)
				return false;

			if (HasGarrisonClearThreatNearby(building))
				return true;

			var health = building.TraitOrDefault<IHealth>();
			if (health != null)
			{
				// Repairable player-owned Battle Bunkers stay fighting until Critical HP while being repaired;
				// non-repairable civilian buildings evacuate earlier at Heavy damage under attack.
				var isRepairableBunker = building.Info.HasTraitInfo<RepairableBuildingInfo>();
				var minDamageState = isRepairableBunker ? DamageState.Critical : DamageState.Heavy;
				if (health.DamageState >= minDamageState)
				{
					foreach (var a in world.FindActorsInCircle(building.CenterPosition, WDist.FromCells(12)))
					{
						if (!a.IsDead && a.AppearsHostileTo(building) && AIUtils.GetActorMetadata(a.Info).HasWeapon)
							return true;
					}
				}
			}

			return false;
		}

		void AssignGarrisons(IBot bot)
		{
			// Clean dead, already-garrisoned, interrupted, or stale assignments
			staleUnits.Clear();
			foreach (var kv in assignedUnits)
			{
				var unit = kv.Key;
				var (building, assignedTick) = kv.Value;
				var garrison = building != null && !building.IsDead && !building.Disposed ? building.TraitOrDefault<Garrisonable>() : null;
				if (unit.IsDead || unit.Disposed || !unit.IsInWorld || unit.Owner != player
					|| building == null || building.IsDead || !building.IsInWorld
					|| garrison == null || !garrison.CanEnter(unit)
					|| (world.WorldTick - assignedTick > 10 && unit.CurrentActivity is not EnterGarrison))
					staleUnits.Add(unit);
			}

			for (var i = 0; i < staleUnits.Count; i++)
				assignedUnits.Remove(staleUnits[i]);
			staleUnits.Clear();

			var isLastStand = IsLastStandActive();
			var center = ResolveBaseCenter();
			if (center == CPos.Zero)
				return;

			var centerPos = world.Map.CenterOfCell(center);
			var searchRangeSq = WDist.FromCells(Info.MaxSearchRadius).LengthSquared;

			nearbyGarrisons.Clear();
			currentlyOwnedGarrisons.Clear();
			ownEmptyBunkers.Clear();
			neutralGarrisons.Clear();

			foreach (var tp in world.ActorsWithTrait<Garrisonable>())
			{
				if (tp.Trait.IsTraitDisabled || tp.Actor.IsDead || !tp.Actor.IsInWorld)
					continue;

				// Always inspect owned occupied garrisons for evacuation, even beyond MaxSearchRadius.
				if (tp.Actor.Owner == player && !tp.Trait.IsEmpty && ShouldEvacuateOccupiedGarrison(tp.Actor, isLastStand))
				{
					bot.QueueOrder(new Order(Garrisonable.EvacuateOrderID, tp.Actor, false)
					{
						SuppressVisualFeedback = true
					});
					continue;
				}

				if (isLastStand || tp.Trait.IsTooDamagedToOccupy())
					continue;

				if ((tp.Actor.CenterPosition - centerPos).HorizontalLengthSquared <= searchRangeSq)
					nearbyGarrisons.Add((tp.Actor, tp.Trait));
			}

			if (isLastStand || nearbyGarrisons.Count == 0)
				return;

			for (var i = 0; i < nearbyGarrisons.Count; i++)
			{
				var entry = nearbyGarrisons[i];
				if (entry.Actor.Owner == player)
				{
					if (entry.Garrison.IsEmpty)
						ownEmptyBunkers.Add(entry);
					else
						currentlyOwnedGarrisons.Add(entry);
				}
				else if (entry.Garrison.IsEmpty && entry.Actor.Owner.NonCombatant
					&& !HasGarrisonClearThreatNearby(entry.Actor) && !HasHeavyEnemyCampersNearby(entry.Actor))
					neutralGarrisons.Add(entry);
			}

			availableInfantry.Clear();
			foreach (var tp in world.ActorsWithTrait<Garrisoner>())
			{
				var a = tp.Actor;
				if (!tp.Trait.IsTraitDisabled
					&& a.Owner == player
					&& !a.IsDead
					&& a.IsInWorld
					&& Info.GarrisonerTypes.Contains(a.Info.Name)
					&& !assignedUnits.ContainsKey(a)
					&& a.AcceptsOrder(Garrisoner.EnterOrderID)
					&& a.IsIdle)
					availableInfantry.Add(a);
			}

			var spareForCivilian = availableInfantry.Count - Info.MinIdleInfantryReserve;
			var spareForBunkers = ownEmptyBunkers.Count > 0 ? availableInfantry.Count : spareForCivilian;
			if (spareForBunkers <= 0 && spareForCivilian <= 0)
				return;

			// Prioritize: 1) player-built empty bunkers (e.g. Soviet Battle Bunkers),
			// 2) partially filled friendly garrisons, 3) closest neutral civilian buildings toward enemies.
			var enemyCenter = FindClosestEnemyCenter(centerPos);
			targetBuildings.Clear();

			if (ownEmptyBunkers.Count > 0)
			{
				ownEmptyBunkers.Sort((a, b) => ScoreBuildingPosition(a.Actor.CenterPosition, centerPos, enemyCenter)
					.CompareTo(ScoreBuildingPosition(b.Actor.CenterPosition, centerPos, enemyCenter)));
				targetBuildings.AddRange(ownEmptyBunkers);
			}

			var ownedCivilianCount = 0;
			for (var i = 0; i < currentlyOwnedGarrisons.Count; i++)
			{
				var owned = currentlyOwnedGarrisons[i];
				if (!owned.Actor.Info.HasTraitInfo<BuildableInfo>())
					ownedCivilianCount++;

				var targetCap = owned.Actor.Info.HasTraitInfo<BuildableInfo>()
					? owned.Garrison.MaxOccupants
					: Math.Min(Info.TargetOccupantsPerBuilding, owned.Garrison.MaxOccupants);
				if (owned.Garrison.OccupantCount + CountPendingFor(owned.Actor) < targetCap)
					targetBuildings.Add(owned);
			}

			var remainingSlots = Info.MaxGarrisonedBuildings - ownedCivilianCount;
			if (remainingSlots > 0 && neutralGarrisons.Count > 0)
			{
				neutralGarrisons.Sort((a, b) => ScoreBuildingPosition(a.Actor.CenterPosition, centerPos, enemyCenter)
					.CompareTo(ScoreBuildingPosition(b.Actor.CenterPosition, centerPos, enemyCenter)));

				var take = Math.Min(remainingSlots, neutralGarrisons.Count);
				for (var i = 0; i < take; i++)
					targetBuildings.Add(neutralGarrisons[i]);
			}

			for (var t = 0; t < targetBuildings.Count; t++)
			{
				var target = targetBuildings[t];
				var isPlayerBunker = target.Actor.Owner == player && target.Actor.Info.HasTraitInfo<BuildableInfo>();
				if (isPlayerBunker ? spareForBunkers <= 0 : spareForCivilian <= 0)
					continue;

				var desired = isPlayerBunker
					? target.Garrison.MaxOccupants
					: Math.Min(Info.TargetOccupantsPerBuilding, target.Garrison.MaxOccupants);
				var needed = desired - target.Garrison.OccupantCount - CountPendingFor(target.Actor);
				if (needed <= 0)
					continue;

				orderedInfantry.Clear();
				for (var i = 0; i < availableInfantry.Count; i++)
				{
					var u = availableInfantry[i];
					if (!assignedUnits.ContainsKey(u) && target.Garrison.CanEnter(u))
						orderedInfantry.Add((u, (u.CenterPosition - target.Actor.CenterPosition).LengthSquared));
				}

				if (orderedInfantry.Count == 0)
					continue;

				orderedInfantry.Sort((a, b) => a.DistSq.CompareTo(b.DistSq));

				adjacentCells.Clear();
				adjacentCells.AddRange(Common.Util.AdjacentCells(world, Target.FromActor(target.Actor)));

				for (var i = 0; i < orderedInfantry.Count; i++)
				{
					if (needed <= 0 || (isPlayerBunker ? spareForBunkers <= 0 : spareForCivilian <= 0))
						break;

					var unit = orderedInfantry[i].Unit;
					var mobile = unit.TraitOrDefault<Mobile>();
					if (pathFinder != null && mobile != null)
					{
						var canReach = false;
						for (var c = 0; c < adjacentCells.Count; c++)
						{
							if (pathFinder.PathMightExistForLocomotorBlockedByImmovable(mobile.Locomotor, unit.Location, adjacentCells[c]))
							{
								canReach = true;
								break;
							}
						}

						if (!canReach)
							continue;
					}

					bot.QueueOrder(new Order(Garrisoner.EnterOrderID, unit, Target.FromActor(target.Actor), false)
					{
						SuppressVisualFeedback = true
					});

					assignedUnits[unit] = (target.Actor, world.WorldTick);
					needed--;
					spareForBunkers--;
					spareForCivilian--;
				}
			}
		}

		int CountPendingFor(Actor building)
		{
			var count = 0;
			foreach (var entry in assignedUnits.Values)
				if (entry.Building == building)
					count++;

			return count;
		}

		CPos ResolveBaseCenter()
		{
			if (baseCenter != CPos.Zero)
				return baseCenter;

			foreach (var a in world.ActorsHavingTrait<BaseBuilding>())
				if (a.Owner == player && !a.IsDead && a.IsInWorld)
					return a.Location;

			return player.HomeLocation;
		}

		WPos? FindClosestEnemyCenter(WPos fromPos)
		{
			Actor closest = null;
			var bestDistSq = long.MaxValue;
			foreach (var a in world.ActorsHavingTrait<Building>())
			{
				if (a.IsDead || !a.IsInWorld || player.RelationshipWith(a.Owner) != PlayerRelationship.Enemy)
					continue;

				var distSq = (a.CenterPosition - fromPos).LengthSquared;
				if (distSq < bestDistSq)
				{
					bestDistSq = distSq;
					closest = a;
				}
			}

			return closest?.CenterPosition;
		}

		static long ScoreBuildingPosition(WPos buildingPos, WPos ownBasePos, WPos? enemyPos)
		{
			var distToOwn = (buildingPos - ownBasePos).HorizontalLengthSquared;
			if (enemyPos == null)
				return distToOwn;

			var distToEnemy = (buildingPos - enemyPos.Value).HorizontalLengthSquared;
			return distToOwn + distToEnemy / 4;
		}

		List<MiniYamlNode> IGameSaveTraitData.IssueTraitData(Actor self)
		{
			if (IsTraitDisabled)
				return null;

			return
			[
				new("BaseCenter", FieldSaver.FormatValue(baseCenter))
			];
		}

		void IGameSaveTraitData.ResolveTraitData(Actor self, MiniYaml data)
		{
			if (self.World.IsReplay)
				return;

			var node = data.NodeWithKeyOrDefault("BaseCenter");
			if (node != null)
				baseCenter = FieldLoader.GetValue<CPos>("BaseCenter", node.Value.Value);
		}
	}
}
