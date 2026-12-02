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
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Activities;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.BotModules
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Directs RA2 AI infantry (GIs and Conscripts) to occupy strategic Garrisonable civilian buildings near the base and frontline.")]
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

		public override object Create(ActorInitializer init) { return new GarrisonBotModule(init.Self, this); }
	}

	public sealed class GarrisonBotModule : ConditionalTrait<GarrisonBotModuleInfo>,
		IBotTick, IBotPositionsUpdated, IGameSaveTraitData
	{
		readonly World world;
		readonly Player player;
		readonly Dictionary<Actor, (Actor Building, int AssignedTick)> assignedUnits = [];
		readonly List<Actor> staleUnits = [];

		CPos baseCenter;
		int scanTicks;

		public GarrisonBotModule(Actor self, GarrisonBotModuleInfo info)
			: base(info)
		{
			world = self.World;
			player = self.Owner;
		}

		protected override void TraitEnabled(Actor self)
		{
			scanTicks = world.LocalRandom.Next(0, Math.Max(1, Info.ScanInterval));
		}

		void IBotPositionsUpdated.UpdatedBaseCenter(CPos newLocation)
		{
			baseCenter = newLocation;
		}

		void IBotPositionsUpdated.UpdatedDefenseCenter(CPos newLocation) { }

		void IBotTick.BotTick(IBot bot)
		{
			if (player.WinState != WinState.Undefined || Info.MaxGarrisonedBuildings <= 0)
				return;

			if (--scanTicks > 0)
				return;

			scanTicks = Math.Max(1, Info.ScanInterval);
			AssignGarrisons(bot);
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
				var orderDropped = world.WorldTick - assignedTick > 10 && unit.CurrentActivity is not EnterGarrison;
				if (unit.IsDead || !unit.IsInWorld || unit.Owner != player
					|| building == null || building.IsDead || !building.IsInWorld
					|| garrison == null || !garrison.CanEnter(unit) || orderDropped)
					staleUnits.Add(unit);
			}

			for (var i = 0; i < staleUnits.Count; i++)
				assignedUnits.Remove(staleUnits[i]);
			staleUnits.Clear();

			var center = ResolveBaseCenter();
			if (center == CPos.Zero)
				return;

			var centerPos = world.Map.CenterOfCell(center);
			var searchRangeSq = WDist.FromCells(Info.MaxSearchRadius).LengthSquared;

			var nearbyGarrisons = new List<(Actor Actor, Garrisonable Garrison)>();
			foreach (var tp in world.ActorsWithTrait<Garrisonable>())
			{
				if (tp.Trait.IsTraitDisabled || tp.Actor.IsDead || !tp.Actor.IsInWorld || tp.Trait.IsTooDamagedToOccupy())
					continue;

				if ((tp.Actor.CenterPosition - centerPos).HorizontalLengthSquared <= searchRangeSq)
					nearbyGarrisons.Add((tp.Actor, tp.Trait));
			}

			if (nearbyGarrisons.Count == 0)
				return;

			var currentlyOwnedGarrisons = nearbyGarrisons
				.Where(x => !x.Garrison.IsEmpty && x.Actor.Owner == player)
				.ToList();

			var homeDefenseRangeSq = WDist.FromCells(14).LengthSquared;
			var availableInfantry = world.ActorsWithTrait<Garrisoner>()
				.Where(tp => !tp.Trait.IsTraitDisabled
					&& tp.Actor.Owner == player
					&& !tp.Actor.IsDead
					&& tp.Actor.IsInWorld
					&& Info.GarrisonerTypes.Contains(tp.Actor.Info.Name)
					&& !assignedUnits.ContainsKey(tp.Actor)
					&& (tp.Actor.IsIdle || (tp.Actor.CenterPosition - centerPos).HorizontalLengthSquared <= homeDefenseRangeSq))
				.Select(tp => tp.Actor)
				.ToList();

			var spareInfantry = availableInfantry.Count - Info.MinIdleInfantryReserve;
			if (spareInfantry <= 0)
				return;

			// Prioritize partially filled friendly garrisons first, then closest neutral buildings toward enemies
			var enemyCenter = FindClosestEnemyCenter(centerPos);
			var targetBuildings = new List<(Actor Actor, Garrisonable Garrison)>();

			foreach (var owned in currentlyOwnedGarrisons)
			{
				var targetCap = Math.Min(Info.TargetOccupantsPerBuilding, owned.Garrison.MaxOccupants);
				if (owned.Garrison.OccupantCount + CountPendingFor(owned.Actor) < targetCap)
					targetBuildings.Add(owned);
			}

			var remainingSlots = Info.MaxGarrisonedBuildings - currentlyOwnedGarrisons.Count;
			if (remainingSlots > 0)
			{
				var neutralCandidates = nearbyGarrisons
					.Where(x => x.Garrison.IsEmpty && x.Actor.Owner.NonCombatant)
					.OrderBy(x => ScoreBuildingPosition(x.Actor.CenterPosition, centerPos, enemyCenter))
					.Take(remainingSlots);

				targetBuildings.AddRange(neutralCandidates);
			}

			var pathFinder = world.WorldActor.TraitOrDefault<IPathFinder>();
			foreach (var target in targetBuildings)
			{
				if (spareInfantry <= 0)
					break;

				var desired = Math.Min(Info.TargetOccupantsPerBuilding, target.Garrison.MaxOccupants);
				var needed = desired - target.Garrison.OccupantCount - CountPendingFor(target.Actor);
				if (needed <= 0)
					continue;

				var orderedInfantry = availableInfantry
					.Where(u => !assignedUnits.ContainsKey(u) && target.Garrison.CanEnter(u))
					.OrderBy(u => (u.CenterPosition - target.Actor.CenterPosition).LengthSquared)
					.ToList();

				var adjacentCells = Common.Util.AdjacentCells(world, Target.FromActor(target.Actor)).ToList();
				foreach (var unit in orderedInfantry)
				{
					if (needed <= 0 || spareInfantry <= 0)
						break;

					var mobile = unit.TraitOrDefault<Mobile>();
					if (pathFinder != null && mobile != null &&
						!adjacentCells.Any(c => pathFinder.PathMightExistForLocomotorBlockedByImmovable(mobile.Locomotor, unit.Location, c)))
						continue;

					bot.QueueOrder(new Order(Garrisoner.EnterOrderID, unit, Target.FromActor(target.Actor), false)
					{
						SuppressVisualFeedback = true
					});

					assignedUnits[unit] = (target.Actor, world.WorldTick);
					needed--;
					spareInfantry--;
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

			var building = world.ActorsHavingTrait<BaseBuilding>()
				.FirstOrDefault(a => a.Owner == player && !a.IsDead && a.IsInWorld);

			return building?.Location ?? player.HomeLocation;
		}

		WPos? FindClosestEnemyCenter(WPos fromPos)
		{
			var enemy = world.ActorsHavingTrait<Building>()
				.Where(a => !a.IsDead && a.IsInWorld && player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy)
				.MinByOrDefault(a => (a.CenterPosition - fromPos).LengthSquared);

			return enemy?.CenterPosition;
		}

		static long ScoreBuildingPosition(WPos buildingPos, WPos ownBasePos, WPos? enemyPos)
		{
			// Prefer buildings near our base that also face toward the enemy approach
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
