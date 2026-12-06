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
using System.Collections.Immutable;
using System.Linq;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Manages AI base construction.")]
	public class BaseBuilderBotModuleInfo : ConditionalTraitInfo, NotBefore<ResourceMapBotModuleInfo>, NotBefore<IResourceLayerInfo>
	{
		[Desc("Tells the AI what building types are considered construction yards.")]
		public readonly FrozenSet<string> ConstructionYardTypes = [];

		[Desc("Tells the AI what building types are considered refineries.")]
		public readonly FrozenSet<string> RefineryTypes = [];

		[Desc("Tells the AI what mobile actor types count as refineries (e.g. mobile Yuri Slave Miners).")]
		public readonly FrozenSet<string> MobileRefineryTypes = [];

		[Desc("Tells the AI what building types are considered power plants.")]
		public readonly FrozenSet<string> PowerTypes = [];

		[Desc("Tells the AI what building types are considered production facilities.")]
		public readonly FrozenSet<string> ProductionTypes = [];

		[Desc("Ordered list of core production building types (e.g. Barracks then War Factory) to prioritize building once",
			"after the initial refinery and before additional refineries, airfields, or optional structures.")]
		public readonly ImmutableArray<string> OpeningProductionTypes = [];

		[Desc("Tells the AI what building types are considered tech buildings.")]
		public readonly FrozenSet<string> TechTypes = [];

		[Desc("Tells the AI what building types are considered naval production facilities.")]
		public readonly FrozenSet<string> NavalProductionTypes = [];

		[Desc("Tells the AI what building types are considered silos (resource storage).")]
		public readonly FrozenSet<string> SiloTypes = [];

		[Desc("Tells the AI what building types are considered defenses.")]
		public readonly FrozenSet<string> DefenseTypes = [];

		[Desc("Production queues AI uses for buildings.")]
		public readonly FrozenSet<string> BuildingQueues = new HashSet<string> { "Building" }.ToFrozenSet();

		[Desc("Production queues AI uses for defenses.")]
		public readonly FrozenSet<string> DefenseQueues = new HashSet<string> { "Defense" }.ToFrozenSet();

		[Desc("Minimum distance in cells from center of the base when checking for building placement.")]
		public readonly int MinBaseRadius = 2;

		[Desc("Radius in cells around the center of the base to expand.")]
		public readonly int MaxBaseRadius = 20;

		[Desc("Minimum excess power the AI should try to maintain.")]
		public readonly int MinimumExcessPower = 0;

		[Desc("The targeted excess power the AI tries to maintain cannot rise above this.")]
		public readonly int MaximumExcessPower = 0;

		[Desc("Increase maintained excess power by this amount for every ExcessPowerIncreaseThreshold of base buildings.")]
		public readonly int ExcessPowerIncrement = 0;

		[Desc("Increase maintained excess power by ExcessPowerIncrement for every N base buildings.")]
		public readonly int ExcessPowerIncreaseThreshold = 1;

		[Desc("Number of refineries to build before building any production building.")]
		public readonly int InititalMinimumRefineryCount = 1;

		[Desc("Number of refineries to build additionally after building any production building.")]
		public readonly int AdditionalMinimumRefineryCount = 1;

		[Desc("Additional delay (in ticks) between structure production checks when there is no active production.",
			"StructureProductionRandomBonusDelay is added to this.")]
		public readonly int StructureProductionInactiveDelay = 125;

		[Desc("Additional delay (in ticks) added between structure production checks when actively building things.",
			"Note: this should be at least as large as the typical order latency to avoid duplicated build choices.")]
		public readonly int StructureProductionActiveDelay = 25;

		[Desc("A random delay (in ticks) of up to this is added to active/inactive production delays.")]
		public readonly int StructureProductionRandomBonusDelay = 10;

		[Desc("Delay (in ticks) until retrying to build structure after the last 3 consecutive attempts failed.")]
		public readonly int StructureProductionResumeDelay = 1500;

		[Desc("After how many failed attempts to place a structure should AI give up and wait",
			"for StructureProductionResumeDelay before retrying.")]
		public readonly int MaximumFailedPlacementAttempts = 3;

		[Desc("How many randomly chosen cells with resources to check when deciding refinery placement.")]
		public readonly int MaxResourceCellsToCheck = 3;

		[Desc("Delay (in ticks) until rechecking for new BaseProviders.")]
		public readonly int CheckForNewBasesDelay = 1500;

		[Desc("Chance that the AI will place the defenses in the direction of the closest enemy building.")]
		public readonly int PlaceDefenseTowardsEnemyChance = 100;

		[Desc("Desired range at which to build defensive structures near a combat hotspot if possible.")]
		public readonly int TryMaintainDefenseRange = 5;

		[Desc("Try to build another production building if there is too much cash.")]
		public readonly int NewProductionCashThreshold = 5000;

		[Desc("Chance to build another production building if there is too much cash.")]
		public readonly int NewProductionChance = 50;

		[Desc("Radius in cells around a factory scanned for rally points by the AI.")]
		public readonly int RallyPointScanRadius = 8;

		[Desc("Radius in cells around each building with ProvideBuildableArea",
			"to check for a 3x3 area of water where naval structures can be built.",
			"Should match maximum adjacency of naval structures.")]
		public readonly int CheckForWaterRadius = 8;

		[Desc("Terrain types which are considered water for base building purposes.")]
		public readonly FrozenSet<string> WaterTerrainTypes = new HashSet<string> { "Water" }.ToFrozenSet();

		[Desc("What buildings to the AI should build.", "What integer percentage of the total base must be this type of building.")]
		public readonly FrozenDictionary<string, int> BuildingFractions = null;

		[Desc("What buildings should the AI have a maximum limit to build.")]
		public readonly FrozenDictionary<string, int> BuildingLimits = null;

		[Desc("When should the AI start building specific buildings.")]
		public readonly FrozenDictionary<string, int> BuildingDelays = null;

		[Desc("Only queue construction of a new structure when above this requirement.")]
		public readonly int ProductionMinCashRequirement = 500;

		[Desc("Delay (in ticks) between reassigning rally points.")]
		public readonly int AssignRallyPointsInterval = 100;

		[Desc("Delay (in ticks) for finding a good resource to place a refinery next to.")]
		public readonly int CheckBestResourceLocationInterval = 151;

		[Desc("Interval (in ticks) between checking whether to sell a redundant refinery. Set to -1 to disable.")]
		public readonly int SellRefineryInterval = 5000;

		[Desc("Distance (in cells) for refineries finding redundant refineries.")]
		public readonly int SellRefineryTooCloseCellDistance = 6;

		[Desc("Maximum distance (in cells) from resources before refineries are eligible to be sold.")]
		public readonly int SellRefineryNoResourceDistance = 12;

		[Desc("Maximum refinery count per area. Area size is defined in " + nameof(ResourceMapBotModule) + ".")]
		public readonly int MaxRefineryPerIndice = 2;

		[Desc($"AI will move mcv when those numbers of refinery <= productions + tech - {nameof(ExpansionTolerate)}.")]
		public readonly ImmutableArray<int> ExpansionTolerate = [0, 1];

		[Desc($"AI will move the only mcv when those numbers of refinery <= productions + tech - {nameof(ForceExpansionTolerate)}.")]
		public readonly ImmutableArray<int> ForceExpansionTolerate = [2, 3];

		[Desc("Decrease the expansion tolerate by Cash / this. Used to prevent AI from expanding when it has enough cash.")]
		public readonly int PerExpansionTolerateOnCash = 12000;

		public override object Create(ActorInitializer init) { return new BaseBuilderBotModule(init.Self, this); }
	}

	public class BaseBuilderBotModule : ConditionalTrait<BaseBuilderBotModuleInfo>, IGameSaveTraitData,
		IBotTick, IBotPositionsUpdated, IBotRespondToAttack, IBotRequestPauseUnitProduction, IBotSuggestRefineryProduction,
		IBotRequestBuildingProduction, INotifyActorDisposing
	{
		public CPos GetRandomBaseCenter()
		{
			Actor chosen = null;
			var seen = 0;
			foreach (var a in ConstructionYardBuildings.Actors)
			{
				if (a.IsDead)
					continue;

				seen++;
				if (world.LocalRandom.Next(seen) == 0)
					chosen = a;
			}

			return chosen?.Location ?? initialBaseCenter;
		}

		public CPos GetDefenseBaseCenter()
		{
			if (DefenseCenter != null)
			{
				var defenseCenter = DefenseCenter.Value;
				Actor closest = null;
				var bestDistSq = int.MaxValue;
				foreach (var a in ConstructionYardBuildings.Actors)
				{
					if (a.IsDead)
						continue;

					var distSq = (defenseCenter - a.Location).LengthSquared;
					if (distSq < bestDistSq)
					{
						bestDistSq = distSq;
						closest = a;
					}
				}

				if (closest != null)
					return closest.Location;
			}

			return GetRandomBaseCenter();
		}

		public CPos? DefenseCenter { get; private set; }

		// Actor, ActorCount.
		public Dictionary<string, int> BuildingsBeingProduced = [];
		public readonly List<string> RequestedBuildings = [];
		public IBotBaseExpansion[] BaseExpansionModules;
		public ResourceMapBotModule ResourceMapModule;

		readonly World world;
		readonly Player player;
		PowerManager playerPower;
		PlayerResources playerResources;
		IResourceLayer resourceLayer;
		IPathFinder pathFinder;
		IBotPositionsUpdated[] positionsUpdatedModules;
		IBotRequestPauseBaseBuilding[] pauseBaseBuilding;
		CPos initialBaseCenter;
		public CPos? ResourceConyardCenter;
		public Dictionary<Actor, (CPos ConyardLoc, CPos ResourceLoc)> RequestedRefineries = [];

		readonly Stack<TraitPair<RallyPoint>> rallyPoints = [];
		readonly List<CPos> possibleRallyPointsBuffer = [];
		readonly List<Actor> staleRequestedRefineryKeys = [];
		readonly List<Actor> refineriesBuffer = [];
		readonly Dictionary<string, List<ProductionQueue>> queuesByCategoryBuffer = [];
		readonly HashSet<string> producerCategoriesBuffer = [];
		readonly HashSet<string> locomotorNamesBuffer = [];
		readonly List<Locomotor> locomotorsBuffer = [];
		readonly string[] singlePrereqBuffer = new string[1];
		bool shortGame;
		int assignRallyPointsTicks;
		int checkBestResourceLocationTicks;
		int sellRefineryTick;
		bool firstTick = true;

		readonly BaseBuilderQueueManager[] builders;
		int currentBuilderIndex = 0;

		public readonly ActorIndex.OwnerAndNamesAndTrait<BuildingInfo> RefineryBuildings;
		public readonly ActorIndex.OwnerAndNames MobileRefineries;
		readonly ActorIndex.OwnerAndNamesAndTrait<BuildingInfo> powerBuildings;
		public readonly ActorIndex.OwnerAndNamesAndTrait<BuildingInfo> ConstructionYardBuildings;
		public readonly ActorIndex.OwnerAndNamesAndTrait<BuildingInfo> ProductionBuildings;

		public BaseBuilderBotModule(Actor self, BaseBuilderBotModuleInfo info)
			: base(info)
		{
			world = self.World;
			player = self.Owner;
			builders = new BaseBuilderQueueManager[info.BuildingQueues.Count + info.DefenseQueues.Count];
			RefineryBuildings = new ActorIndex.OwnerAndNamesAndTrait<BuildingInfo>(world, info.RefineryTypes, player);
			MobileRefineries = info.MobileRefineryTypes.Count > 0
				? new ActorIndex.OwnerAndNames(world, info.MobileRefineryTypes, player)
				: null;
			powerBuildings = new ActorIndex.OwnerAndNamesAndTrait<BuildingInfo>(world, info.PowerTypes, player);
			ConstructionYardBuildings = new ActorIndex.OwnerAndNamesAndTrait<BuildingInfo>(world, info.ConstructionYardTypes, player);
			ProductionBuildings = new ActorIndex.OwnerAndNamesAndTrait<BuildingInfo>(world, info.ProductionTypes, player);
		}

		protected override void Created(Actor self)
		{
			playerPower = self.Owner.PlayerActor.TraitOrDefault<PowerManager>();
			playerResources = self.Owner.PlayerActor.Trait<PlayerResources>();
			resourceLayer = self.World.WorldActor.TraitOrDefault<IResourceLayer>();
			pathFinder = self.World.WorldActor.TraitOrDefault<IPathFinder>();
			positionsUpdatedModules = self.Owner.PlayerActor.TraitsImplementing<IBotPositionsUpdated>().ToArray();
			pauseBaseBuilding = self.Owner.PlayerActor.TraitsImplementing<IBotRequestPauseBaseBuilding>().ToArray();
			BaseExpansionModules = self.Owner.PlayerActor.TraitsImplementing<IBotBaseExpansion>().ToArray();
			shortGame = world.WorldActor.TraitOrDefault<MapOptions>()?.ShortGame ?? false;

			var i = 0;

			foreach (var building in Info.BuildingQueues)
				builders[i++] = new BaseBuilderQueueManager(this, building, player, playerPower, playerResources, resourceLayer);

			foreach (var defense in Info.DefenseQueues)
				builders[i++] = new BaseBuilderQueueManager(this, defense, player, playerPower, playerResources, resourceLayer);
		}

		protected override void TraitEnabled(Actor self)
		{
			// Avoid all AIs reevaluating assignments on the same tick, randomize their initial evaluation delay.
			assignRallyPointsTicks = world.LocalRandom.Next(0, Info.AssignRallyPointsInterval);
			checkBestResourceLocationTicks = world.LocalRandom.Next(0, Info.CheckBestResourceLocationInterval);
			sellRefineryTick = Info.SellRefineryInterval < 0 ? 0 : world.LocalRandom.Next(0, Info.SellRefineryInterval);
		}

		void IBotPositionsUpdated.UpdatedBaseCenter(CPos newLocation)
		{
			initialBaseCenter = newLocation;
		}

		void IBotPositionsUpdated.UpdatedDefenseCenter(CPos newLocation)
		{
			DefenseCenter = newLocation;
		}

		bool IBotRequestPauseUnitProduction.PauseUnitProduction =>
			!IsTraitDisabled && !HasMinimalRefineryCount() && AIUtils.CountActorByCommonName(ConstructionYardBuildings) > 0;

		void IBotTick.BotTick(IBot bot)
		{
			if (pauseBaseBuilding != null)
			{
				for (var i = 0; i < pauseBaseBuilding.Length; i++)
					if (pauseBaseBuilding[i].PauseBaseBuilding)
						return;
			}

			if (firstTick)
			{
				ResourceMapModule = bot.Player.PlayerActor.TraitsImplementing<ResourceMapBotModule>().FirstOrDefault(t => t.IsTraitEnabled());
				firstTick = false;
			}

			if (--assignRallyPointsTicks <= 0)
			{
				assignRallyPointsTicks = Math.Max(2, Info.AssignRallyPointsInterval);
				foreach (var rp in world.ActorsWithTrait<RallyPoint>())
					if (rp.Actor.Owner == player)
						rallyPoints.Push(rp);
			}
			else
			{
				// PERF: Spread out rally point assignments updates across multiple ticks.
				var updateCount = Exts.IntegerDivisionRoundingAwayFromZero(rallyPoints.Count, assignRallyPointsTicks);
				for (var i = 0; i < updateCount; i++)
				{
					var rp = rallyPoints.Pop();
					if (rp.Actor.Owner == player && !rp.Actor.Disposed)
						SetRallyPoint(bot, rp);
				}
			}

			if (--checkBestResourceLocationTicks <= 0 && resourceLayer != null)
			{
				checkBestResourceLocationTicks = Info.CheckBestResourceLocationInterval;

				// Clear outdated refinery requests or requests from dead/disposed MCVs
				staleRequestedRefineryKeys.Clear();
				foreach (var kvp in RequestedRefineries)
				{
					var mcv = kvp.Key;
					if (mcv == null || mcv.IsDead || mcv.Disposed)
					{
						staleRequestedRefineryKeys.Add(mcv);
						continue;
					}

					if (ResourceMapModule != null)
					{
						var indice = ResourceMapModule.FindClosestIndiceFromCPos(kvp.Value.ResourceLoc);
						if (indice != null && indice.PlayerRefineryCount >= Info.MaxRefineryPerIndice)
							staleRequestedRefineryKeys.Add(mcv);
					}
				}

				for (var i = 0; i < staleRequestedRefineryKeys.Count; i++)
					RequestedRefineries.Remove(staleRequestedRefineryKeys[i]);
				staleRequestedRefineryKeys.Clear();

				Actor bestconyard = null;
				var best = int.MinValue;

				foreach (var conyard in ConstructionYardBuildings.Actors)
				{
					if (conyard.IsDead)
						continue;

					var hasValuableResource = false;
					var valuableTypes = ResourceMapModule?.Info.ValuableResourceTypes;
					foreach (var c in world.Map.FindTilesInAnnulus(conyard.Location, Info.MinBaseRadius, Info.MaxBaseRadius))
					{
						var resType = resourceLayer.GetResource(c).Type;
						if (resType != null && (valuableTypes == null || valuableTypes.Contains(resType)))
						{
							hasValuableResource = true;
							break;
						}
					}

					if (!hasValuableResource)
						continue;

					var refs = 0;
					var enemies = 0;
					foreach (var a in world.FindActorsInCircle(conyard.CenterPosition, WDist.FromCells(Info.MaxBaseRadius)))
					{
						if (a.IsDead || a.Disposed)
							continue;

						if (a.Owner == player && (Info.RefineryTypes.Contains(a.Info.Name) || Info.MobileRefineryTypes.Contains(a.Info.Name)))
							refs++;
						else if (a.AppearsHostileTo(player.PlayerActor))
							enemies++;
					}

					var suitable = -enemies - refs;

					if (suitable > best)
					{
						best = suitable;
						bestconyard = conyard;
					}
				}

				ResourceConyardCenter = bestconyard?.Location;
			}

			BuildingsBeingProduced.Clear();

			// PERF: We tick only one type of valid queue at a time
			// if AI gets enough cash, it can fill all of its queues with enough ticks
			var findQueue = false;
			var canProduce = playerResources.GetCashAndResources() >= Info.ProductionMinCashRequirement;
			AIUtils.PopulateQueuesByCategory(player, queuesByCategoryBuffer);
			for (int i = 0, builderIndex = currentBuilderIndex; i < builders.Length; i++)
			{
				if (++builderIndex >= builders.Length)
					builderIndex = 0;

				--builders[builderIndex].WaitTicks;

				if (!queuesByCategoryBuffer.TryGetValue(builders[builderIndex].Category, out var categoryQueues) || categoryQueues.Count == 0)
					continue;

				if (!findQueue)
				{
					currentBuilderIndex = builderIndex;
					findQueue = true;
				}

				// Refresh "BuildingsBeingProduced" only when AI can produce
				if (canProduce)
				{
					for (var qIdx = 0; qIdx < categoryQueues.Count; qIdx++)
					{
						foreach (var producing in categoryQueues[qIdx].AllQueued())
						{
							if (BuildingsBeingProduced.TryGetValue(producing.Item, out var number))
								BuildingsBeingProduced[producing.Item] = number + 1;
							else
								BuildingsBeingProduced.Add(producing.Item, 1);

							break;
						}
					}
				}
			}

			builders[currentBuilderIndex].Tick(bot, queuesByCategoryBuffer);

			if (Info.SellRefineryInterval >= 0 && --sellRefineryTick <= 0)
			{
				SellUselessRefinery(bot);
				sellRefineryTick = Info.SellRefineryInterval;
			}
		}

		void IBotRespondToAttack.RespondToAttack(IBot bot, Actor self, AttackInfo e)
		{
			var attacker = AIUtils.ResolveSpatialAttacker(e.Attacker);
			if (attacker == null)
				return;

			if (!attacker.AppearsHostileTo(self))
				return;

			if (!attacker.Info.HasTraitInfo<ITargetableInfo>())
				return;

			// Protect buildings
			if (self.Info.HasTraitInfo<BuildingInfo>())
				foreach (var n in positionsUpdatedModules)
					n.UpdatedDefenseCenter(attacker.Location);
		}

		void SetRallyPoint(IBot bot, TraitPair<RallyPoint> rp)
		{
			if (rp.Actor.IsDead || !rp.Actor.IsInWorld)
				return;

			var locomotors = LocomotorsForProducibles(rp.Actor);
			var exitCell = GetProducerExitCell(rp.Actor);
			var buildingInfo = rp.Actor.Info.TraitInfoOrDefault<BuildingInfo>();
			var needsRallyPoint = rp.Trait.Path.Count == 0
				|| !IsRallyPointValid(exitCell, rp.Trait.Path[0], locomotors, buildingInfo);

			if (needsRallyPoint)
			{
				var chosen = ChooseRallyLocationNear(rp.Actor, exitCell, locomotors, buildingInfo);
				if (rp.Trait.Path.Count > 0 && rp.Trait.Path[0] == chosen)
					return;

				bot.QueueOrder(new Order("SetRallyPoint", rp.Actor, Target.FromCell(world, chosen), false)
				{
					SuppressVisualFeedback = true
				});
			}
		}

		CPos GetProducerExitCell(Actor producer)
		{
			var exitInfo = producer.Info.TraitInfos<ExitInfo>().FirstOrDefault();
			if (exitInfo != null)
			{
				var candidate = producer.Location + exitInfo.ExitCell;
				if (world.Map.Contains(candidate))
					return candidate;
			}

			return producer.Location;
		}

		CPos ChooseRallyLocationNear(Actor producer, CPos exitCell, List<Locomotor> locomotors, BuildingInfo buildingInfo)
		{
			possibleRallyPointsBuffer.Clear();
			foreach (var c in world.Map.FindTilesInCircle(exitCell, Info.RallyPointScanRadius))
			{
				if (IsRallyPointValid(exitCell, c, locomotors, buildingInfo))
					possibleRallyPointsBuffer.Add(c);
			}

			if (possibleRallyPointsBuffer.Count == 0)
			{
				AIUtils.BotDebug("{0} has no possible rallypoint near {1}", producer.Owner, producer.Location);
				return exitCell;
			}

			// Prefer rallying a few cells clear of the factory exit (and angled toward DefenseCenter when known)
			// so idle base units stage cleanly on the perimeter instead of clogging production exits.
			var biasTarget = DefenseCenter;
			var hasBias = biasTarget.HasValue && biasTarget.Value != exitCell;
			var bestScore = int.MinValue;
			var bestCell = possibleRallyPointsBuffer[0];
			var preferredCount = 0;

			for (var i = 0; i < possibleRallyPointsBuffer.Count; i++)
			{
				var c = possibleRallyPointsBuffer[i];
				var distFromExitSq = (c - exitCell).LengthSquared;
				if (distFromExitSq >= 9)
					preferredCount++;

				var score = distFromExitSq >= 9 ? 500 : distFromExitSq * 30;
				if (hasBias)
					score -= (c - biasTarget.Value).LengthSquared;

				// Deterministic jitter via LocalRandom so multiple factories spread staging points cleanly.
				score += world.LocalRandom.Next(0, 24);
				if (score > bestScore)
				{
					bestScore = score;
					bestCell = c;
				}
			}

			return preferredCount > 0 || hasBias ? bestCell : possibleRallyPointsBuffer.Random(world.LocalRandom);
		}

		List<Locomotor> LocomotorsForProducibles(Actor producer)
		{
			locomotorsBuffer.Clear();
			producerCategoriesBuffer.Clear();
			locomotorNamesBuffer.Clear();

			// Per-actor production
			foreach (var p in producer.TraitsImplementing<Production>())
				foreach (var prod in p.Info.Produces)
					producerCategoriesBuffer.Add(prod);

			// Non-producing structures with RallyPoint (e.g. Service Depot): use locomotors of units that repair here.
			if (producerCategoriesBuffer.Count == 0)
			{
				if (producer.Info.HasTraitInfo<RepairsUnitsInfo>())
				{
					foreach (var ai in world.Map.Rules.Actors.Values)
					{
						var ri = ai.TraitInfoOrDefault<RepairableInfo>();
						if (ri == null || !ri.RepairActors.Contains(producer.Info.Name))
							continue;

						var loc = ai.TraitInfoOrDefault<MobileInfo>()?.Locomotor;
						if (loc != null)
							locomotorNamesBuffer.Add(loc);
					}

					if (locomotorNamesBuffer.Count != 0)
					{
						foreach (var l in world.WorldActor.TraitsImplementing<Locomotor>())
							if (locomotorNamesBuffer.Contains(l.Info.Name))
								locomotorsBuffer.Add(l);
					}

					return locomotorsBuffer;
				}

				foreach (var x in producer.World.ActorsWithTrait<Production>())
				{
					if (x.Actor.Owner != producer.Owner)
						continue;

					foreach (var prod in x.Trait.Info.Produces)
						producerCategoriesBuffer.Add(prod);
				}
			}

			if (producerCategoriesBuffer.Count > 0)
			{
				// Per-actor production, falling back to player-wide production.
				var foundActorQueue = false;
				foreach (var pq in producer.TraitsImplementing<ProductionQueue>())
				{
					foundActorQueue = true;
					if (!producerCategoriesBuffer.Contains(pq.Info.Type))
						continue;

					foreach (var item in pq.BuildableItems())
					{
						var mi = item.TraitInfoOrDefault<MobileInfo>();
						if (mi != null)
							locomotorNamesBuffer.Add(mi.Locomotor);
					}
				}

				if (!foundActorQueue)
				{
					foreach (var pq in producer.Owner.PlayerActor.TraitsImplementing<ProductionQueue>())
					{
						if (!producerCategoriesBuffer.Contains(pq.Info.Type))
							continue;

						foreach (var item in pq.BuildableItems())
						{
							var mi = item.TraitInfoOrDefault<MobileInfo>();
							if (mi != null)
								locomotorNamesBuffer.Add(mi.Locomotor);
						}
					}
				}

				if (locomotorNamesBuffer.Count != 0)
				{
					foreach (var l in world.WorldActor.TraitsImplementing<Locomotor>())
						if (locomotorNamesBuffer.Contains(l.Info.Name))
							locomotorsBuffer.Add(l);
				}
			}

			return locomotorsBuffer;
		}

		bool IsRallyPointValid(CPos exitCell, CPos rallyPointLocation, List<Locomotor> locomotors, BuildingInfo buildingInfo)
		{
			if (!world.Map.Contains(rallyPointLocation))
				return false;

			if (locomotors.Count > 0)
			{
				for (var i = 0; i < locomotors.Count; i++)
				{
					var l = locomotors[i];
					if (l.MovementCostForCell(rallyPointLocation) == short.MaxValue)
						return false;

					if (pathFinder != null && !pathFinder.PathMightExistForLocomotorBlockedByImmovable(l, exitCell, rallyPointLocation))
						return false;
				}

				return true;
			}

			return buildingInfo == null || world.IsCellBuildable(rallyPointLocation, null, buildingInfo);
		}

		public int CountMobileRefineries()
		{
			if (MobileRefineries == null)
				return 0;

			var count = 0;
			foreach (var a in MobileRefineries.Actors)
				if (!a.IsDead && !a.Disposed)
					count++;

			return count;
		}

		public int CountMobileRefineriesFor(string buildingName)
		{
			if (MobileRefineries == null || !Info.RefineryTypes.Contains(buildingName))
				return 0;

			var count = 0;
			foreach (var a in MobileRefineries.Actors)
			{
				if (a.IsDead || a.Disposed)
					continue;

				var transformsInfo = a.Info.TraitInfoOrDefault<TransformsInfo>();
				if (transformsInfo == null || transformsInfo.IntoActor == buildingName)
					count++;
			}

			return count;
		}

		public int CountRefineries() =>
			AIUtils.CountActorByCommonName(RefineryBuildings) + CountMobileRefineries();

		// Require at least one refinery, unless we can't build it (e.g. Megawealth mode disables refineries).
		public bool HasAdequateRefineryCount() =>
			Info.RefineryTypes.Count == 0 ||
			!HasBuildableRefineryOption() ||
			CountRefineries() >= OptimalRefineryCount() ||
			AIUtils.CountActorByCommonName(powerBuildings) == 0 ||
			AIUtils.CountActorByCommonName(ConstructionYardBuildings) == 0;

		int OptimalRefineryCount() =>
			AIUtils.CountActorByCommonName(ProductionBuildings) > 0
			? Info.InititalMinimumRefineryCount + Info.AdditionalMinimumRefineryCount
			: Info.InititalMinimumRefineryCount;

		public bool HasMinimalRefineryCount() =>
			Info.RefineryTypes.Count == 0 ||
			!HasBuildableRefineryOption() ||
			CountRefineries() >= Info.InititalMinimumRefineryCount;

		bool HasBuildableRefineryOption()
		{
			var techTree = player.PlayerActor.TraitOrDefault<TechTree>();
			if (techTree == null)
				return true;

			foreach (var name in Info.RefineryTypes)
			{
				if (!world.Map.Rules.Actors.TryGetValue(name, out var actorInfo))
					continue;

				var bi = actorInfo.TraitInfoOrDefault<BuildableInfo>();
				if (bi == null)
					continue;

				var blockedByNegative = false;
				foreach (var p in bi.Prerequisites)
				{
					if (p.StartsWith('!') || p.StartsWith("~!", StringComparison.Ordinal))
					{
						singlePrereqBuffer[0] = p;
						if (!techTree.HasPrerequisites(singlePrereqBuffer))
						{
							blockedByNegative = true;
							break;
						}
					}
				}

				if (!blockedByNegative)
					return true;
			}

			return false;
		}

		List<MiniYamlNode> IGameSaveTraitData.IssueTraitData(Actor self)
		{
			if (IsTraitDisabled)
				return null;

			return
			[
				new("InitialBaseCenter", FieldSaver.FormatValue(initialBaseCenter)),
				new("DefenseCenter", FieldSaver.FormatValue(DefenseCenter))
			];
		}

		void SellUselessRefinery(IBot bot)
		{
			// Sell at most one obsolete refinery each interval while preserving core refinery count and mobile/transforming refineries (e.g. Slave Miners).
			refineriesBuffer.Clear();
			var requiredShortGameCount = 0;
			foreach (var a in world.ActorsHavingTrait<Building>())
			{
				if (a.Owner != player || a.IsDead || !a.IsInWorld)
					continue;

				if (shortGame && a.Info.TraitInfoOrDefault<MustBeDestroyedInfo>()?.RequiredForShortGame == true)
					requiredShortGameCount++;

				if (a.Info.HasTraitInfo<RefineryInfo>())
					refineriesBuffer.Add(a);
			}

			if (refineriesBuffer.Count <= Info.InititalMinimumRefineryCount + Info.AdditionalMinimumRefineryCount)
				return;

			var tooCloseDistSq = Info.SellRefineryTooCloseCellDistance * Info.SellRefineryTooCloseCellDistance;
			var noResRange = WDist.FromCells(Info.SellRefineryNoResourceDistance);

			for (var i = 0; i < refineriesBuffer.Count; i++)
			{
				var refActor = refineriesBuffer[i];

				// Never sell transforming mobile refineries (e.g. Yuri Slave Miners) or structures that cannot be sold.
				if (refActor.Info.HasTraitInfo<TransformsInfo>())
					continue;

				var sellable = refActor.TraitOrDefault<Sellable>();
				if (sellable == null || sellable.IsTraitDisabled || !refActor.AcceptsOrder("Sell"))
					continue;

				if (shortGame && requiredShortGameCount <= 1
					&& refActor.Info.TraitInfoOrDefault<MustBeDestroyedInfo>()?.RequiredForShortGame == true)
					continue;

				var hasNearbyResources = false;
				var localResourceCells = 0;
				if (ResourceMapModule != null && resourceLayer != null)
				{
					foreach (var c in world.Map.FindTilesInAnnulus(refActor.Location, 0, Info.SellRefineryNoResourceDistance))
					{
						var resType = resourceLayer.GetResource(c).Type;
						if (resType != null && ResourceMapModule.Info.ValuableResourceTypes.Contains(resType))
						{
							hasNearbyResources = true;
							if (++localResourceCells >= 12)
								break;
						}
					}

					if (!hasNearbyResources && ResourceMapModule.Info.ResourceCreatorTypes.Count > 0)
					{
						foreach (var a in world.FindActorsInCircle(refActor.CenterPosition, noResRange))
						{
							if (!a.IsDead && ResourceMapModule.Info.ResourceCreatorTypes.Contains(a.Info.Name))
							{
								hasNearbyResources = true;
								localResourceCells = 12;
								break;
							}
						}
					}

					if (!hasNearbyResources)
					{
						bot.QueueOrder(new Order("Sell", refActor, Target.FromActor(refActor), false));
						return;
					}
				}

				// Only sell a tightly packed duplicate refinery when its surrounding ore field is nearly exhausted.
				if (localResourceCells < 12)
				{
					for (var j = i + 1; j < refineriesBuffer.Count; j++)
					{
						if ((refActor.Location - refineriesBuffer[j].Location).LengthSquared <= tooCloseDistSq)
						{
							bot.QueueOrder(new Order("Sell", refActor, Target.FromActor(refActor), false));
							return;
						}
					}
				}
			}
		}

		void IGameSaveTraitData.ResolveTraitData(Actor self, MiniYaml data)
		{
			if (self.World.IsReplay)
				return;

			var initialBaseCenterNode = data.NodeWithKeyOrDefault("InitialBaseCenter");
			if (initialBaseCenterNode != null)
				initialBaseCenter = FieldLoader.GetValue<CPos>("InitialBaseCenter", initialBaseCenterNode.Value.Value);

			var defenseCenterNode = data.NodeWithKeyOrDefault("DefenseCenter");
			if (defenseCenterNode != null)
				DefenseCenter = FieldLoader.GetValue<CPos?>("DefenseCenter", defenseCenterNode.Value.Value);
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			RefineryBuildings.Dispose();
			MobileRefineries?.Dispose();
			powerBuildings.Dispose();
			ConstructionYardBuildings.Dispose();
			ProductionBuildings.Dispose();
		}

		void IBotSuggestRefineryProduction.RequestLocation(CPos refineryLocation, CPos conyardLocation, Actor expandActor)
		{
			var indice = ResourceMapModule?.FindClosestIndiceFromCPos(refineryLocation);
			if (indice == null || indice.PlayerRefineryCount < Info.MaxRefineryPerIndice)
				RequestedRefineries[expandActor] = (conyardLocation, refineryLocation);
		}

		void IBotRequestBuildingProduction.RequestBuildingProduction(IBot bot, string requestedBuilding)
		{
			if (string.IsNullOrEmpty(requestedBuilding) || RequestedBuildings.Count >= 8)
				return;

			RequestedBuildings.Add(requestedBuilding);
		}

		int IBotRequestBuildingProduction.RequestedBuildingCount(IBot bot, string requestedBuilding)
		{
			var count = BuildingsBeingProduced.GetValueOrDefault(requestedBuilding);
			for (var i = 0; i < RequestedBuildings.Count; i++)
				if (RequestedBuildings[i] == requestedBuilding)
					count++;

			return count;
		}
	}
}
