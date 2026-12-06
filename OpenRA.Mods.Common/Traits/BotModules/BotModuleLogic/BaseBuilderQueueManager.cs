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
	sealed class BaseBuilderQueueManager
	{
		public readonly string Category;
		public int WaitTicks;

		readonly BaseBuilderBotModule baseBuilder;
		readonly World world;
		readonly Player player;
		readonly PowerManager playerPower;
		readonly PlayerResources playerResources;
		readonly IResourceLayer resourceLayer;

		readonly List<Actor> playerBuildingsBuffer = [];
		readonly List<ActorInfo> buildableThingsBuffer = [];
		readonly List<ActorInfo> availableBuildingsBuffer = [];
		readonly List<KeyValuePair<string, int>> shuffledFractionsBuffer = [];
		readonly List<CPos> candidateCellsBuffer = [];
		readonly List<CPos> nearbyResourcesBuffer = [];
		readonly HashSet<CPos> blockedExitCellsBuffer = [];

		int failCount;
		int failRetryTicks;
		string lastFailedBuilding;
		int checkForBasesTicks;
		int cachedBases;
		int cachedBuildings;
		int minimumExcessPower;
		CPos? baseCenterKeepsFailing = null;

		bool itemQueuedThisTick = false;

		WaterCheck waterState = WaterCheck.NotChecked;

		public BaseBuilderQueueManager(BaseBuilderBotModule baseBuilder, string category, Player p, PowerManager pm,
			PlayerResources pr, IResourceLayer rl)
		{
			this.baseBuilder = baseBuilder;
			world = p.World;
			player = p;
			playerPower = pm;
			playerResources = pr;
			resourceLayer = rl;
			Category = category;
			minimumExcessPower = baseBuilder.Info.MinimumExcessPower;
			if (baseBuilder.Info.NavalProductionTypes.Count == 0)
				waterState = WaterCheck.DontCheck;
		}

		bool HasWaterForNavalBuilding<T>(int radius)
		{
			if (baseBuilder.Info.NavalProductionTypes.Count == 0)
				return false;

			var checkedAnyBuilding = false;
			foreach (var navalType in baseBuilder.Info.NavalProductionTypes)
			{
				if (!world.Map.Rules.Actors.TryGetValue(navalType, out var actorInfo))
					continue;

				var bi = actorInfo.TraitInfoOrDefault<BuildingInfo>();
				if (bi == null)
					continue;

				checkedAnyBuilding = true;
				if (AIUtils.IsBuildingAreaAvailable<T>(world, player, world.Map, radius, bi, baseBuilder.Info.WaterTerrainTypes))
					return true;
			}

			return !checkedAnyBuilding && AIUtils.IsAreaAvailable<T>(world, player, world.Map, radius, baseBuilder.Info.WaterTerrainTypes);
		}

		public void Tick(IBot bot, Dictionary<string, List<ProductionQueue>> queuesByCategory)
		{
			// If we can't place any structures, give a nudge to BaseExpansionModules and hope it gets fixed.
			if (failCount >= baseBuilder.Info.MaximumFailedPlacementAttempts)
			{
				var hasExpansionModules = baseBuilder.BaseExpansionModules != null && baseBuilder.BaseExpansionModules.Length > 0;
				if (hasExpansionModules && baseCenterKeepsFailing != null)
				{
					// we should not give a nudge for defence
					if (!baseBuilder.Info.DefenseTypes.Contains(lastFailedBuilding))
					{
						var failCenter = baseCenterKeepsFailing.Value;
						var maxRadiusSq = baseBuilder.Info.MaxBaseRadius * baseBuilder.Info.MaxBaseRadius;
						Actor stuckConyard = null;
						var bestDistSq = maxRadiusSq;
						foreach (var a in baseBuilder.ConstructionYardBuildings.Actors)
						{
							if (a.IsDead || a.Disposed)
								continue;

							var distSq = (a.Location - failCenter).LengthSquared;
							if (distSq <= bestDistSq)
							{
								bestDistSq = distSq;
								stuckConyard = a;
							}
						}

						if (stuckConyard != null)
						{
							foreach (var be in baseBuilder.BaseExpansionModules)
								be.UpdateExpansionParams(bot, false, true, stuckConyard);
						}
					}

					failCount = 0;
				}

				// Either no BaseExpansionModules exist, or the placement failure had no base center (e.g. Plug).
				// Retry after StructureProductionResumeDelay so the builder never deadlocks permanently.
				else if (--failRetryTicks <= 0)
				{
					if (hasExpansionModules)
					{
						failCount = 0;
						failRetryTicks = baseBuilder.Info.StructureProductionResumeDelay;
					}
					else
					{
						var currentBuildings = 0;
						foreach (var a in world.ActorsHavingTrait<Building>())
							if (a.Owner == player)
								currentBuildings++;

						var baseProviders = 0;
						foreach (var a in world.ActorsHavingTrait<BaseProvider>())
							if (a.Owner == player)
								baseProviders++;

						if (currentBuildings < cachedBuildings || baseProviders > cachedBases)
							failCount = 0;
						else
							failRetryTicks = baseBuilder.Info.StructureProductionResumeDelay;
					}
				}

				if (failCount >= baseBuilder.Info.MaximumFailedPlacementAttempts)
					return;
			}

			if (waterState == WaterCheck.NotChecked)
			{
				if (HasWaterForNavalBuilding<BaseProvider>(baseBuilder.Info.MaxBaseRadius))
					waterState = WaterCheck.EnoughWater;
				else
				{
					waterState = WaterCheck.NotEnoughWater;
					checkForBasesTicks = baseBuilder.Info.CheckForNewBasesDelay;
				}
			}

			if (waterState == WaterCheck.NotEnoughWater && --checkForBasesTicks <= 0)
			{
				var currentBases = 0;
				foreach (var a in world.ActorsHavingTrait<BaseProvider>())
					if (a.Owner == player)
						currentBases++;

				if (currentBases > cachedBases)
				{
					cachedBases = currentBases;
					waterState = WaterCheck.NotChecked;
				}
				else
				{
					cachedBases = currentBases;
					checkForBasesTicks = baseBuilder.Info.CheckForNewBasesDelay;
				}
			}

			// Only update once per second or so
			if (WaitTicks > 0)
				return;

			playerBuildingsBuffer.Clear();
			foreach (var b in world.ActorsHavingTrait<Building>())
			{
				if (b.Owner == player && !b.IsDead && !b.Disposed)
					playerBuildingsBuffer.Add(b);
			}

			var excessPowerBonus =
				baseBuilder.Info.ExcessPowerIncrement *
				(playerBuildingsBuffer.Count / baseBuilder.Info.ExcessPowerIncreaseThreshold.Clamp(1, int.MaxValue));
			minimumExcessPower =
				(baseBuilder.Info.MinimumExcessPower + excessPowerBonus)
					.Clamp(baseBuilder.Info.MinimumExcessPower, baseBuilder.Info.MaximumExcessPower);

			// PERF: Queue only one actor at a time per category
			itemQueuedThisTick = false;
			var active = false;
			if (queuesByCategory.TryGetValue(Category, out var queues))
			{
				for (var i = 0; i < queues.Count; i++)
				{
					if (TickQueue(bot, queues[i]))
						active = true;
				}
			}

			// Add a random factor so not every AI produces at the same tick early in the game.
			// Minimum should not be negative as delays in HackyAI could be zero.
			var randomFactor = world.LocalRandom.Next(0, baseBuilder.Info.StructureProductionRandomBonusDelay);

			WaitTicks = active ? baseBuilder.Info.StructureProductionActiveDelay + randomFactor
				: baseBuilder.Info.StructureProductionInactiveDelay + randomFactor;
		}

		bool TickQueue(IBot bot, ProductionQueue queue)
		{
			ProductionItem currentBuilding = null;
			foreach (var item in queue.AllQueued())
			{
				currentBuilding = item;
				break;
			}

			// Waiting to build something
			if (currentBuilding == null && failCount < baseBuilder.Info.MaximumFailedPlacementAttempts)
			{
				// PERF: We shouldn't be queueing new units when we're low on cash
				if (playerResources.GetCashAndResources() < baseBuilder.Info.ProductionMinCashRequirement || itemQueuedThisTick)
					return false;

				var item = ChooseBuildingToBuild(queue);
				if (item == null)
					return false;

				bot.QueueOrder(Order.StartProduction(queue.Actor, item.Name, 1));
				itemQueuedThisTick = true;
			}
			else if (currentBuilding != null && currentBuilding.Done)
			{
				// Production is complete
				// Choose the placement logic
				// HACK: HACK HACK HACK
				// TODO: Derive this from BuildingCommonNames instead
				var type = BuildingType.Building;
				CPos? location = null;
				var actorVariant = 0;
				var orderString = "PlaceBuilding";

				// Check if Building is a plug for other Building
				var actorInfo = world.Map.Rules.Actors[currentBuilding.Item];
				var plugInfo = actorInfo.TraitInfoOrDefault<PlugInfo>();

				if (plugInfo != null)
				{
					foreach (var a in world.ActorsWithTrait<Pluggable>())
					{
						if (a.Actor.Owner == player && a.Trait.AcceptsPlug(plugInfo.Type))
						{
							orderString = "PlacePlug";
							location = a.Actor.Location + a.Trait.Info.Offset;
							break;
						}
					}
				}
				else
				{
					// Check if Building is a defense and if we should place it towards the enemy or not.
					if (baseBuilder.Info.DefenseTypes.Contains(actorInfo.Name) && world.LocalRandom.Next(100) < baseBuilder.Info.PlaceDefenseTowardsEnemyChance)
						type = BuildingType.Defense;
					else if (baseBuilder.Info.RefineryTypes.Contains(actorInfo.Name))
						type = BuildingType.Refinery;

					(location, baseCenterKeepsFailing, actorVariant) = ChooseBuildLocation(currentBuilding.Item, true, type);
				}

				if (location == null)
				{
					// If we just reached the maximum fail count, cache the number of current structures
					if (++failCount >= baseBuilder.Info.MaximumFailedPlacementAttempts)
					{
						AIUtils.BotDebug($"{player} has nowhere to place {currentBuilding.Item}");
						bot.QueueOrder(Order.CancelProduction(queue.Actor, currentBuilding.Item, 1));
						lastFailedBuilding = currentBuilding.Item;
						if (baseBuilder.BaseExpansionModules == null || baseBuilder.BaseExpansionModules.Length == 0)
						{
							cachedBuildings = 0;
							foreach (var a in world.ActorsHavingTrait<Building>())
								if (a.Owner == player)
									cachedBuildings++;

							cachedBases = 0;
							foreach (var a in world.ActorsHavingTrait<BaseProvider>())
								if (a.Owner == player)
									cachedBases++;
						}
					}
				}
				else
				{
					failCount = 0;

					bot.QueueOrder(new Order(orderString, player.PlayerActor, Target.FromCell(world, location.Value), false)
					{
						// Building to place
						TargetString = currentBuilding.Item,

						// Actor variant will always be small enough to safely pack in a CPos
						ExtraLocation = new CPos(actorVariant, 0),

						// Actor ID to associate the placement with
						ExtraData = queue.Actor.ActorID,
						SuppressVisualFeedback = true
					});

					// After succesfuly placing a building, nudge BaseExpansionModules to expand.
					// We want to avoid expanding too often, so we make a judgement by counting buildings.
					if (baseBuilder.Info.ProductionTypes.Contains(currentBuilding.Item)
						|| baseBuilder.Info.TechTypes.Contains(currentBuilding.Item) || baseBuilder.Info.RefineryTypes.Contains(currentBuilding.Item))
					{
						var numRef = baseBuilder.CountRefineries() + (baseBuilder.Info.RefineryTypes.Contains(currentBuilding.Item) ? 1 : 0);

						var numProd = AIUtils.CountActorByCommonName(baseBuilder.ProductionBuildings)
							+ (baseBuilder.Info.ProductionTypes.Contains(currentBuilding.Item) ? 1 : 0);

						var numTech = 0;
						for (var idx = 0; idx < playerBuildingsBuffer.Count; idx++)
							if (baseBuilder.Info.TechTypes.Contains(playerBuildingsBuffer[idx].Info.Name))
								numTech++;
						if (baseBuilder.Info.TechTypes.Contains(currentBuilding.Item))
							numTech++;

						var tolerateOnCash = playerResources.GetCashAndResources() / Math.Max(baseBuilder.Info.PerExpansionTolerateOnCash, 1);

						var expansionTolerate = baseBuilder.Info.ExpansionTolerate.Length > 0
							? baseBuilder.Info.ExpansionTolerate.Random(world.LocalRandom) : 0;
						if (numRef >= baseBuilder.Info.InititalMinimumRefineryCount + baseBuilder.Info.AdditionalMinimumRefineryCount
							&& numProd > 0 && numProd + numTech - expansionTolerate - tolerateOnCash >= numRef)
						{
							var forceTolerate = baseBuilder.Info.ForceExpansionTolerate.Length > 0
								? baseBuilder.Info.ForceExpansionTolerate.Random(world.LocalRandom) : 0;
							var undeployEvenNoBase = numProd + numTech - forceTolerate - tolerateOnCash >= numRef;

							foreach (var be in baseBuilder.BaseExpansionModules)
								be.UpdateExpansionParams(bot, true, undeployEvenNoBase, null);
						}
					}

					return true;
				}
			}

			return true;
		}

		int CountOwnedBuilding(string name, ImmutableArray<string> variants = default)
		{
			var hasVariants = !variants.IsDefaultOrEmpty;
			var count = 0;
			for (var i = 0; i < playerBuildingsBuffer.Count; i++)
			{
				var ownedName = playerBuildingsBuffer[i].Info.Name;
				if (ownedName == name)
				{
					count++;
					continue;
				}

				if (hasVariants)
				{
					for (var v = 0; v < variants.Length; v++)
					{
						if (ownedName == variants[v])
						{
							count++;
							break;
						}
					}
				}
			}

			count += baseBuilder.CountMobileRefineriesFor(name);
			return count;
		}

		static int GetDefaultPowerAmount(ActorInfo actorInfo)
		{
			var sum = 0;
			foreach (var p in actorInfo.TraitInfos<PowerInfo>())
				if (p.EnabledByDefault)
					sum += p.Amount;

			return sum;
		}

		ActorInfo GetProducibleBuilding(
			FrozenSet<string> actors,
			List<ActorInfo> buildables,
			Func<ActorInfo, int> orderBy = null,
			int limitMultiplier = 1,
			bool preferMissingTypes = false)
		{
			availableBuildingsBuffer.Clear();
			ActorInfo best = null;
			var bestScore = int.MinValue;
			var foundMissing = false;

			for (var i = 0; i < buildables.Count; i++)
			{
				var actor = buildables[i];
				if (!actors.Contains(actor.Name))
					continue;

				var owned = CountOwnedBuilding(actor.Name);
				if (baseBuilder.Info.BuildingLimits != null && baseBuilder.Info.BuildingLimits.TryGetValue(actor.Name, out var limit))
				{
					var effectiveLimit = limitMultiplier > 1 ? Math.Max(limit, limit * limitMultiplier) : limit;
					if (owned >= effectiveLimit)
						continue;
				}

				if (orderBy != null)
				{
					var score = orderBy(actor);
					if (best == null || score > bestScore)
					{
						best = actor;
						bestScore = score;
					}
				}
				else if (preferMissingTypes)
				{
					var isMissing = owned == 0 && !baseBuilder.BuildingsBeingProduced.ContainsKey(actor.Name);
					if (isMissing && !foundMissing)
					{
						availableBuildingsBuffer.Clear();
						foundMissing = true;
					}

					if (!foundMissing || isMissing)
						availableBuildingsBuffer.Add(actor);
				}
				else
					availableBuildingsBuffer.Add(actor);
			}

			if (orderBy != null)
				return best;

			if (availableBuildingsBuffer.Count == 0)
				return null;

			return availableBuildingsBuffer[world.LocalRandom.Next(availableBuildingsBuffer.Count)];
		}

		ActorInfo ChooseMissingOpeningProduction(List<ActorInfo> buildableThings)
		{
			var openingTypes = baseBuilder.Info.OpeningProductionTypes;
			if (openingTypes.Length == 0)
				return null;

			for (var i = 0; i < openingTypes.Length; i++)
			{
				var name = openingTypes[i];
				if (baseBuilder.Info.BuildingDelays != null
					&& baseBuilder.Info.BuildingDelays.TryGetValue(name, out var delay)
					&& delay > world.WorldTick)
					continue;

				ActorInfo buildable = null;
				for (var b = 0; b < buildableThings.Count; b++)
				{
					if (buildableThings[b].Name == name)
					{
						buildable = buildableThings[b];
						break;
					}
				}

				if (buildable == null)
					continue;

				var variants = buildable.TraitInfoOrDefault<PlaceBuildingVariantsInfo>()?.Actors ?? default;
				var count = CountOwnedBuilding(name, variants)
					+ baseBuilder.BuildingsBeingProduced.GetValueOrDefault(name);
				if (count > 0)
					continue;

				if (baseBuilder.Info.BuildingLimits != null
					&& baseBuilder.Info.BuildingLimits.TryGetValue(name, out var limit)
					&& limit <= 0)
					continue;

				return buildable;
			}

			return null;
		}

		bool HasSufficientPowerForActor(ActorInfo actorInfo)
		{
			return playerPower == null || GetDefaultPowerAmount(actorInfo) + playerPower.ExcessPower >= baseBuilder.Info.MinimumExcessPower;
		}

		ActorInfo ChooseBuildingToBuild(ProductionQueue queue)
		{
			buildableThingsBuffer.Clear();
			buildableThingsBuffer.AddRange(queue.BuildableItems());

			// This gets used quite a bit, so let's cache it here.
			// If we are in actual low power and hit the normal power-plant cap, allow emergency extra power plants up to 2x limit
			// so late-game full-tech bases never permanently deadlock in low power.
			var power = GetProducibleBuilding(baseBuilder.Info.PowerTypes, buildableThingsBuffer, GetDefaultPowerAmount);
			if (power == null && playerPower != null && playerPower.ExcessPower < 0)
				power = GetProducibleBuilding(baseBuilder.Info.PowerTypes, buildableThingsBuffer, GetDefaultPowerAmount, limitMultiplier: 2);

			// First priority is to get out of a low power situation
			if (playerPower != null && playerPower.ExcessPower < minimumExcessPower &&
				power != null && GetDefaultPowerAmount(power) > 0)
			{
				AIUtils.BotDebug("{0} decided to build {1}: Priority override (low power)", queue.Actor.Owner, power.Name);
				return power;
			}

			// Second priority: ensure at least the initial refinery (or an explicit expansion refinery request) is online.
			if (baseBuilder.RequestedRefineries.Count > 0 || !baseBuilder.HasMinimalRefineryCount())
			{
				var refinery = GetProducibleBuilding(baseBuilder.Info.RefineryTypes, buildableThingsBuffer);
				if (refinery != null && HasSufficientPowerForActor(refinery))
				{
					AIUtils.BotDebug("{0} decided to build {1}: Priority override (initial refinery)", queue.Actor.Owner, refinery.Name);
					return refinery;
				}

				if (power != null && refinery != null && !HasSufficientPowerForActor(refinery))
				{
					AIUtils.BotDebug("{0} decided to build {1}: Priority override (would be low power)", queue.Actor.Owner, power.Name);
					return power;
				}
			}

			// Third priority: bring core opening production online in order (e.g. Barracks then War Factory)
			// before getting sidetracked into additional refineries, airfields, shipyards, or optional structures.
			var openingProduction = ChooseMissingOpeningProduction(buildableThingsBuffer);
			if (openingProduction != null)
			{
				if (HasSufficientPowerForActor(openingProduction))
				{
					AIUtils.BotDebug("{0} decided to build {1}: Priority override (opening production)", queue.Actor.Owner, openingProduction.Name);
					return openingProduction;
				}

				if (power != null && GetDefaultPowerAmount(power) > 0)
				{
					AIUtils.BotDebug("{0} decided to build {1}: Priority override (power for opening production)", queue.Actor.Owner, power.Name);
					return power;
				}
			}

			// Fourth priority: build up a strong economy (additional refineries once core production is online).
			if (!baseBuilder.HasAdequateRefineryCount())
			{
				var refinery = GetProducibleBuilding(baseBuilder.Info.RefineryTypes, buildableThingsBuffer);
				if (refinery != null && HasSufficientPowerForActor(refinery))
				{
					AIUtils.BotDebug("{0} decided to build {1}: Priority override (refinery)", queue.Actor.Owner, refinery.Name);
					return refinery;
				}

				if (power != null && refinery != null && !HasSufficientPowerForActor(refinery))
				{
					AIUtils.BotDebug("{0} decided to build {1}: Priority override (would be low power)", queue.Actor.Owner, power.Name);
					return power;
				}
			}

			// Make sure that we can spend as fast as we are earning, preferring production types we don't own yet.
			if (baseBuilder.Info.NewProductionCashThreshold > 0 && playerResources.GetCashAndResources() > baseBuilder.Info.NewProductionCashThreshold
				&& world.LocalRandom.Next(100) < baseBuilder.Info.NewProductionChance)
			{
				var production = GetProducibleBuilding(baseBuilder.Info.ProductionTypes, buildableThingsBuffer, preferMissingTypes: true);
				if (production != null && HasSufficientPowerForActor(production))
				{
					AIUtils.BotDebug("{0} decided to build {1}: Priority override (production)", queue.Actor.Owner, production.Name);
					return production;
				}

				if (power != null && production != null && !HasSufficientPowerForActor(production))
				{
					AIUtils.BotDebug("{0} decided to build {1}: Priority override (would be low power)", queue.Actor.Owner, power.Name);
					return power;
				}
			}

			// Only consider building this if there is enough water inside the base perimeter and there are close enough adjacent buildings
			if (waterState == WaterCheck.EnoughWater && baseBuilder.Info.NewProductionCashThreshold > 0
				&& playerResources.GetCashAndResources() > baseBuilder.Info.NewProductionCashThreshold
				&& HasWaterForNavalBuilding<GivesBuildableArea>(baseBuilder.Info.CheckForWaterRadius))
			{
				var navalproduction = GetProducibleBuilding(baseBuilder.Info.NavalProductionTypes, buildableThingsBuffer);
				if (navalproduction != null && HasSufficientPowerForActor(navalproduction))
				{
					AIUtils.BotDebug("{0} decided to build {1}: Priority override (navalproduction)", queue.Actor.Owner, navalproduction.Name);
					return navalproduction;
				}

				if (power != null && navalproduction != null && !HasSufficientPowerForActor(navalproduction))
				{
					AIUtils.BotDebug("{0} decided to build {1}: Priority override (would be low power)", queue.Actor.Owner, power.Name);
					return power;
				}
			}

			// Create some head room for resource storage if we really need it
			if (playerResources.Resources > 0.8 * playerResources.ResourceCapacity)
			{
				var silo = GetProducibleBuilding(baseBuilder.Info.SiloTypes, buildableThingsBuffer);
				if (silo != null && HasSufficientPowerForActor(silo))
				{
					AIUtils.BotDebug("{0} decided to build {1}: Priority override (silo)", queue.Actor.Owner, silo.Name);
					return silo;
				}

				if (power != null && silo != null && !HasSufficientPowerForActor(silo))
				{
					AIUtils.BotDebug("{0} decided to build {1}: Priority override (would be low power)", queue.Actor.Owner, power.Name);
					return power;
				}
			}

			// Honor tactical external building requests (e.g. adaptive AA/anti-armor defenses).
			for (var i = 0; i < baseBuilder.RequestedBuildings.Count; i++)
			{
				var requestedName = baseBuilder.RequestedBuildings[i];
				if (!world.Map.Rules.Actors.TryGetValue(requestedName, out var requestedInfo))
				{
					baseBuilder.RequestedBuildings.RemoveAt(i--);
					continue;
				}

				if (baseBuilder.Info.BuildingDelays != null &&
					baseBuilder.Info.BuildingDelays.TryGetValue(requestedName, out var reqDelay) &&
					reqDelay > world.WorldTick)
					continue;

				var reqVariants = requestedInfo.TraitInfoOrDefault<PlaceBuildingVariantsInfo>()?.Actors ?? default;
				var reqCount = CountOwnedBuilding(requestedName, reqVariants)
					+ baseBuilder.BuildingsBeingProduced.GetValueOrDefault(requestedName);
				if (baseBuilder.Info.BuildingLimits != null && baseBuilder.Info.BuildingLimits.TryGetValue(requestedName, out var reqLimit) && reqLimit <= reqCount)
				{
					baseBuilder.RequestedBuildings.RemoveAt(i--);
					continue;
				}

				ActorInfo buildableRequested = null;
				for (var b = 0; b < buildableThingsBuffer.Count; b++)
				{
					if (buildableThingsBuffer[b].Name == requestedName)
					{
						buildableRequested = buildableThingsBuffer[b];
						break;
					}
				}

				if (buildableRequested == null)
					continue;

				if (playerPower != null && (playerPower.ExcessPower < minimumExcessPower || !HasSufficientPowerForActor(buildableRequested)))
				{
					if (power != null && GetDefaultPowerAmount(power) > 0)
					{
						AIUtils.BotDebug("{0} decided to build {1}: Priority override (power for tactical request {2})",
							queue.Actor.Owner, power.Name, requestedName);
						return power;
					}

					continue;
				}

				baseBuilder.RequestedBuildings.RemoveAt(i);
				AIUtils.BotDebug("{0} decided to build {1}: Tactical external request", queue.Actor.Owner, requestedName);
				return buildableRequested;
			}

			// Build everything else
			if (baseBuilder.Info.BuildingFractions == null || baseBuilder.Info.BuildingFractions.Count == 0)
				return null;

			shuffledFractionsBuffer.Clear();
			shuffledFractionsBuffer.AddRange(baseBuilder.Info.BuildingFractions);

			// In-place Fisher-Yates shuffle using LocalRandom.
			for (var i = shuffledFractionsBuffer.Count - 1; i > 0; i--)
			{
				var j = world.LocalRandom.Next(i + 1);
				(shuffledFractionsBuffer[i], shuffledFractionsBuffer[j]) = (shuffledFractionsBuffer[j], shuffledFractionsBuffer[i]);
			}

			for (var f = 0; f < shuffledFractionsBuffer.Count; f++)
			{
				var frac = shuffledFractionsBuffer[f];
				var name = frac.Key;

				// Does this building have initial delay, if so have we passed it?
				if (baseBuilder.Info.BuildingDelays != null &&
					baseBuilder.Info.BuildingDelays.TryGetValue(name, out var delay) &&
					delay > world.WorldTick)
					continue;

				// Can we build this structure?
				ActorInfo actorInfo = null;
				for (var b = 0; b < buildableThingsBuffer.Count; b++)
				{
					if (buildableThingsBuffer[b].Name == name)
					{
						actorInfo = buildableThingsBuffer[b];
						break;
					}
				}

				if (actorInfo == null)
					continue;

				// Check the number of this structure and its variants
				var variants = actorInfo.TraitInfoOrDefault<PlaceBuildingVariantsInfo>()?.Actors ?? default;
				var count = CountOwnedBuilding(name, variants)
					+ baseBuilder.BuildingsBeingProduced.GetValueOrDefault(name);

				// Do we want to build this structure?
				if (count * 100 > frac.Value * playerBuildingsBuffer.Count)
					continue;

				if (baseBuilder.Info.BuildingLimits != null && baseBuilder.Info.BuildingLimits.TryGetValue(name, out var limit) && limit <= count)
					continue;

				// If we're considering to build a naval structure, check whether there is enough water inside the base perimeter
				// and any structure providing buildable area close enough to that water.
				// TODO: Extend this check to cover any naval structure, not just production.
				if (baseBuilder.Info.NavalProductionTypes.Contains(name)
					&& (waterState == WaterCheck.NotEnoughWater
						|| !AIUtils.IsBuildingAreaAvailable<GivesBuildableArea>(
							world, player, world.Map, baseBuilder.Info.CheckForWaterRadius,
							actorInfo.TraitInfoOrDefault<BuildingInfo>(), baseBuilder.Info.WaterTerrainTypes)))
					continue;

				// Will this put us into low power?
				if (playerPower != null && (playerPower.ExcessPower < minimumExcessPower || !HasSufficientPowerForActor(actorInfo)))
				{
					// Try building a power plant instead
					if (power != null && GetDefaultPowerAmount(power) > 0)
					{
						if (playerPower.PowerOutageRemainingTicks > 0)
							AIUtils.BotDebug("{0} decided to build {1}: Priority override (is low power)", queue.Actor.Owner, power.Name);
						else
							AIUtils.BotDebug("{0} decided to build {1}: Priority override (would be low power)", queue.Actor.Owner, power.Name);

						return power;
					}
				}

				// Lets build this
				AIUtils.BotDebug("{0} decided to build {1}: Desired is {2} ({3} / {4}); current is {5} / {4}",
					queue.Actor.Owner, name, frac.Value, frac.Value * playerBuildingsBuffer.Count, playerBuildingsBuffer.Count, count);
				return actorInfo;
			}

			// Too spammy to keep enabled all the time, but very useful when debugging specific issues.
			// AIUtils.BotDebug("{0} couldn't decide what to build for queue {1}.", queue.Actor.Owner, queue.Info.Group);
			return null;
		}

		bool IsAntiAirOnlyDefense(ActorInfo actorInfo)
		{
			var hasAirWeapon = false;
			var hasGroundWeapon = false;
			var airTypes = new OpenRA.Primitives.BitSet<TargetableType>("Air");
			var groundTypes = new OpenRA.Primitives.BitSet<TargetableType>("Ground");

			foreach (var arm in actorInfo.TraitInfos<ArmamentInfo>())
			{
				if (string.IsNullOrEmpty(arm.Weapon) || !world.Map.Rules.Weapons.TryGetValue(arm.Weapon.ToLowerInvariant(), out var weapon))
					continue;

				if (weapon.IsValidTarget(airTypes))
					hasAirWeapon = true;

				if (weapon.IsValidTarget(groundTypes))
					hasGroundWeapon = true;
			}

			return hasAirWeapon && !hasGroundWeapon;
		}

		(CPos? Location, CPos? BaseCenter, int Variant) ChooseBuildLocation(string actorType, bool distanceToBaseIsImportant, BuildingType type)
		{
			var actorInfo = world.Map.Rules.Actors[actorType];
			var bi = actorInfo.TraitInfoOrDefault<BuildingInfo>();

			if (bi == null)
				return (null, null, 0);

			// Find the buildable cell that is closest to pos and centered around center
			(CPos? Location, CPos Center, int Variant) FindPos(CPos center, CPos target, int minRange, int maxRange, int? tryMaintainRange = null)
			{
				var actorVariant = 0;
				var buildingVariantInfo = actorInfo.TraitInfoOrDefault<PlaceBuildingVariantsInfo>();
				var variantActorInfo = actorInfo;
				var vbi = bi;

				if (center != target)
				{
					// Rotate building if we have a Facings in buildingVariantInfo.
					// If we don't have Facings in buildingVariantInfo, use a random variant
					if (buildingVariantInfo?.Actors != null)
					{
						if (buildingVariantInfo.Facings != null)
						{
							var vector = world.Map.CenterOfCell(target) - world.Map.CenterOfCell(center);
							var vectorLength = vector.Length;
							if (vectorLength > 0)
							{
								// The rotation Y point to upside vertically, so -Y = Y(rotation)
								var desireFacing = new WAngle(WAngle.ArcSin((int)((long)Math.Abs(vector.X) * 1024 / vectorLength)).Angle);
								if (vector.X > 0 && vector.Y >= 0)
									desireFacing = new WAngle(512) - desireFacing;
								else if (vector.X < 0 && vector.Y >= 0)
									desireFacing = new WAngle(512) + desireFacing;
								else if (vector.X < 0 && vector.Y < 0)
									desireFacing = -desireFacing;

								for (int i = 0, e = 1024; i < buildingVariantInfo.Facings.Length; i++)
								{
									var minDelta = Math.Min((desireFacing - buildingVariantInfo.Facings[i]).Angle, (buildingVariantInfo.Facings[i] - desireFacing).Angle);
									if (e > minDelta)
									{
										e = minDelta;
										actorVariant = i;
									}
								}
							}
						}
						else
							actorVariant = world.LocalRandom.Next(buildingVariantInfo.Actors.Length + 1);
					}
				}
				else if (buildingVariantInfo?.Actors != null)
					actorVariant = world.LocalRandom.Next(buildingVariantInfo.Actors.Length + 1);

				if (actorVariant != 0 && actorVariant <= buildingVariantInfo.Actors.Length)
				{
					variantActorInfo = world.Map.Rules.Actors[buildingVariantInfo.Actors[actorVariant - 1]];
					vbi = variantActorInfo.TraitInfoOrDefault<BuildingInfo>();
					if (vbi == null)
					{
						variantActorInfo = actorInfo;
						vbi = bi;
						actorVariant = 0;
					}
				}

				// Pre-compute the bounding box of friendly/allied GivesBuildableArea providers so
				// out-of-range cells are rejected before sorting/shuffling and expensive placement checks.
				var useBuildBounds = false;
				var buildMinX = int.MaxValue;
				var buildMinY = int.MaxValue;
				var buildMaxX = int.MinValue;
				var buildMaxY = int.MinValue;
				if (distanceToBaseIsImportant)
				{
					var requiresBuildableArea = variantActorInfo.TraitInfoOrDefault<RequiresBuildableAreaInfo>();
					var devMode = player.PlayerActor.TraitOrDefault<DeveloperMode>();
					if (requiresBuildableArea != null && (devMode == null || !devMode.BuildAnywhere))
					{
						var mapBuildRadius = world.WorldActor.TraitOrDefault<MapBuildRadius>();
						var allyBuildEnabled = mapBuildRadius != null && mapBuildRadius.AllyBuildRadiusEnabled;
						var anyProvider = false;
						foreach (var tp in world.ActorsWithTrait<GivesBuildableArea>())
						{
							var a = tp.Actor;
							var gba = tp.Trait;
							if (a.IsDead || !a.IsInWorld || gba.IsTraitDisabled)
								continue;

							if (a.Owner != player && !(allyBuildEnabled && a.Owner.IsAlliedWith(player)))
								continue;

							if (!requiresBuildableArea.AreaTypes.Overlaps(gba.Info.AreaTypes))
								continue;

							anyProvider = true;
							var building = a.TraitOrDefault<Building>();
							if (building != null)
							{
								var tl = building.TopLeft;
								var dims = building.Info.Dimensions;
								if (tl.X < buildMinX) buildMinX = tl.X;
								if (tl.Y < buildMinY) buildMinY = tl.Y;
								if (tl.X + dims.X - 1 > buildMaxX) buildMaxX = tl.X + dims.X - 1;
								if (tl.Y + dims.Y - 1 > buildMaxY) buildMaxY = tl.Y + dims.Y - 1;
							}
							else
							{
								foreach (var (c, _) in a.OccupiesSpace.OccupiedCells())
								{
									if (c.X < buildMinX) buildMinX = c.X;
									if (c.Y < buildMinY) buildMinY = c.Y;
									if (c.X > buildMaxX) buildMaxX = c.X;
									if (c.Y > buildMaxY) buildMaxY = c.Y;
								}
							}
						}

						if (!anyProvider)
							return (null, center, 0);

						var adjacent = requiresBuildableArea.Adjacent;
						buildMinX -= adjacent + vbi.Dimensions.X;
						buildMinY -= adjacent + vbi.Dimensions.Y;
						buildMaxX += adjacent;
						buildMaxY += adjacent;
						useBuildBounds = true;
					}
				}

				candidateCellsBuffer.Clear();
				var filterTerrain = vbi.TerrainTypes.Count > 0;
				foreach (var cell in world.Map.FindTilesInAnnulus(center, minRange, maxRange))
				{
					if (useBuildBounds && (cell.X < buildMinX || cell.X > buildMaxX || cell.Y < buildMinY || cell.Y > buildMaxY))
						continue;

					if (filterTerrain && !vbi.TerrainTypes.Contains(world.Map.GetTerrainInfo(cell).Type))
						continue;

					candidateCellsBuffer.Add(cell);
				}

				if (candidateCellsBuffer.Count == 0)
					return (null, center, 0);

				if (center != target)
				{
					if (tryMaintainRange == null)
						candidateCellsBuffer.Sort((a, b) => (a - target).LengthSquared.CompareTo((b - target).LengthSquared));
					else
					{
						var theta = tryMaintainRange.Value;
						var deta = Math.Max(1, (target - center).Length - theta);
						candidateCellsBuffer.Sort((a, b) =>
						{
							var scoreA = (long)deta * (a - target).LengthSquared + (long)theta * (a - center).LengthSquared;
							var scoreB = (long)deta * (b - target).LengthSquared + (long)theta * (b - center).LengthSquared;
							return scoreA.CompareTo(scoreB);
						});
					}
				}
				else
				{
					for (var i = candidateCellsBuffer.Count - 1; i > 0; i--)
					{
						var j = world.LocalRandom.Next(i + 1);
						(candidateCellsBuffer[i], candidateCellsBuffer[j]) = (candidateCellsBuffer[j], candidateCellsBuffer[i]);
					}
				}

				// Collect exit cells of friendly production buildings so we avoid walling off War Factory / Barracks exits.
				blockedExitCellsBuffer.Clear();
				for (var i = 0; i < playerBuildingsBuffer.Count; i++)
				{
					var pb = playerBuildingsBuffer[i];
					if (pb.IsDead || !pb.IsInWorld)
						continue;

					foreach (var exit in pb.Info.TraitInfos<ExitInfo>())
						blockedExitCellsBuffer.Add(pb.Location + exit.ExitCell);
				}

				var hasBlockedExits = blockedExitCellsBuffer.Count > 0;
				CPos? fallbackBlockingExit = null;
				for (var i = 0; i < candidateCellsBuffer.Count; i++)
				{
					var cell = candidateCellsBuffer[i];
					if (!world.CanPlaceBuilding(cell, variantActorInfo, vbi, null))
						continue;

					if (IsOccludedByTerrain(world.Map, cell, vbi))
						continue;

					if (distanceToBaseIsImportant && !vbi.IsCloseEnoughToBase(world, player, variantActorInfo, cell))
						continue;

					if (hasBlockedExits)
					{
						var blocksExit = false;
						foreach (var tile in vbi.Tiles(cell))
						{
							if (blockedExitCellsBuffer.Contains(tile))
							{
								blocksExit = true;
								break;
							}
						}

						if (blocksExit)
						{
							fallbackBlockingExit ??= cell;
							continue;
						}
					}

					return (cell, center, actorVariant);
				}

				if (fallbackBlockingExit != null)
					return (fallbackBlockingExit, center, actorVariant);

				return (null, center, 0);
			}

			static bool IsOccludedByTerrain(Map map, CPos topLeft, BuildingInfo bi)
			{
				if (map.Grid.MaximumTerrainHeight == 0)
					return false;

				foreach (var tile in bi.Tiles(topLeft))
				{
					var uv = tile.ToMPos(map);
					if (!map.Height.Contains(uv))
						continue;

					var tileHeight = map.Height[uv];
					foreach (var puv in map.ProjectedCellsCovering(uv))
					{
						foreach (var x in map.Unproject(puv))
						{
							if (x.V >= uv.V + 2 && map.Height.Contains(x) && map.Height[x] > tileHeight)
								return true;
						}
					}
				}

				return false;
			}

			var baseCenter = type == BuildingType.Defense ? baseBuilder.GetDefenseBaseCenter() : baseBuilder.GetRandomBaseCenter();

			switch (type)
			{
				case BuildingType.Defense:

					// Build defenses toward the active DefenseCenter hotspot or closest visible hostile threat
					// (never leaking disguised Spies or cloaked units). For pure AA defenses, prioritize visible
					// enemy aircraft and keep placement tight around the base core when no air threat is active.
					var isAaOnly = IsAntiAirOnlyDefense(actorInfo);
					var baseCenterPos = world.Map.CenterOfCell(baseCenter);
					Actor closestVisibleAir = null;
					var closestAirDistSq = long.MaxValue;
					Actor closestVisibleEnemy = null;
					var closestVisibleDistSq = long.MaxValue;
					Actor closestEnemyBuilding = null;
					var closestBuildingDistSq = long.MaxValue;

					foreach (var a in world.Actors)
					{
						if (a.Disposed || a.IsDead || !a.IsInWorld || a.OccupiesSpace == null || !a.AppearsHostileTo(player.PlayerActor))
							continue;

						var meta = AIUtils.GetActorMetadata(a.Info);
						var isTargetable = a.Info.HasTraitInfo<TargetableInfo>();
						var isBuilding = meta.IsBuilding;
						if (!isTargetable && !isBuilding)
							continue;

						var distSq = (a.CenterPosition - baseCenterPos).HorizontalLengthSquared;
						if (isTargetable && a.CanBeViewedByPlayer(player))
						{
							if (isAaOnly && meta.IsAircraft && distSq < closestAirDistSq)
							{
								closestAirDistSq = distSq;
								closestVisibleAir = a;
							}

							if (distSq < closestVisibleDistSq)
							{
								closestVisibleDistSq = distSq;
								closestVisibleEnemy = a;
							}
						}

						if (isBuilding && distSq < closestBuildingDistSq)
						{
							closestBuildingDistSq = distSq;
							closestEnemyBuilding = a;
						}
					}

					if (isAaOnly)
					{
						var anchor = baseBuilder.ResourceConyardCenter ?? baseCenter;
						var aaTarget = closestVisibleAir != null
							? closestVisibleAir.Location
							: (baseBuilder.DefenseCenter.HasValue && baseBuilder.DefenseCenter.Value != anchor
								&& (baseBuilder.DefenseCenter.Value - anchor).LengthSquared <= baseBuilder.Info.MaxBaseRadius * baseBuilder.Info.MaxBaseRadius
								? baseBuilder.DefenseCenter.Value
								: anchor);
						return FindPos(anchor, aaTarget, baseBuilder.Info.MinBaseRadius, Math.Min(baseBuilder.Info.MaxBaseRadius, 22),
							aaTarget != anchor ? baseBuilder.Info.TryMaintainDefenseRange : null);
					}

					var closestEnemy = closestVisibleEnemy ?? closestEnemyBuilding;
					var targetCell = baseBuilder.DefenseCenter.HasValue && baseBuilder.DefenseCenter.Value != baseCenter
						&& (baseBuilder.DefenseCenter.Value - baseCenter).LengthSquared <= baseBuilder.Info.MaxBaseRadius * baseBuilder.Info.MaxBaseRadius
						? baseBuilder.DefenseCenter.Value
						: (closestEnemy != null ? closestEnemy.Location : baseCenter);

					return FindPos(baseCenter, targetCell, baseBuilder.Info.MinBaseRadius, baseBuilder.Info.MaxBaseRadius, baseBuilder.Info.TryMaintainDefenseRange);

				case BuildingType.Refinery:

					var requestRef = baseBuilder.RequestedRefineries.Count > 0 ? baseBuilder.RequestedRefineries.Keys.First() : null;

					// Try and place the refinery near a resource field
					if (resourceLayer != null)
					{
						// If we have failed to place to the requested refinery point, try and place it near the base center
						var resourceBaseCenter = failCount > 0 ? baseCenter :
							(requestRef != null ? baseBuilder.RequestedRefineries[requestRef].ConyardLoc : (baseBuilder.ResourceConyardCenter ?? baseCenter));

						// If we have a ResourceMapModule, only consider the resource types it considers valuable
						// Otherwise consider any resource type
						nearbyResourcesBuffer.Clear();
						var valuableResources = baseBuilder.ResourceMapModule?.Info.ValuableResourceTypes;
						foreach (var c in world.Map.FindTilesInAnnulus(resourceBaseCenter, baseBuilder.Info.MinBaseRadius, baseBuilder.Info.MaxBaseRadius))
						{
							var resType = resourceLayer.GetResource(c).Type;
							if (resType != null && (valuableResources == null || valuableResources.Contains(resType)))
								nearbyResourcesBuffer.Add(c);
						}

						// Find the closest refinery we have if we have any when not failing to place for the first time
						Actor closestRefinery = null;
						if (failCount <= 0)
						{
							var resourceBaseCenterPos = world.Map.CenterOfCell(resourceBaseCenter);
							var closestRefDistSq = long.MaxValue;
							foreach (var a in baseBuilder.RefineryBuildings.Actors)
							{
								if (a.IsDead || a.Disposed)
									continue;

								var distSq = (a.CenterPosition - resourceBaseCenterPos).HorizontalLengthSquared;
								if (distSq < closestRefDistSq)
								{
									closestRefDistSq = distSq;
									closestRefinery = a;
								}
							}
						}

						if (nearbyResourcesBuffer.Count > 0)
						{
							if (closestRefinery == null)
							{
								// Place the initial refinery directly adjacent to the nearest ore/gem patch
								// rather than randomly sampling distant fields across the full base radius.
								nearbyResourcesBuffer.Sort((a, b) => (a - resourceBaseCenter).LengthSquared.CompareTo((b - resourceBaseCenter).LengthSquared));
							}
							else if (requestRef != null)
							{
								var reqResLoc = baseBuilder.RequestedRefineries[requestRef].ResourceLoc;
								nearbyResourcesBuffer.Sort((a, b) => (a - reqResLoc).LengthSquared.CompareTo((b - reqResLoc).LengthSquared));
							}
							else
							{
								var closestRefLoc = closestRefinery.Location;
								nearbyResourcesBuffer.Sort((a, b) => (b - closestRefLoc).LengthSquared.CompareTo((a - closestRefLoc).LengthSquared));
							}
						}

						var hasVariants = actorInfo.TraitInfoOrDefault<PlaceBuildingVariantsInfo>()?.Actors != null;
						var checkedResourceBaseCenter = false;
						var maxChecks = Math.Min(nearbyResourcesBuffer.Count, baseBuilder.Info.MaxResourceCellsToCheck);
						for (var idx = 0; idx < maxChecks; idx++)
						{
							var r = nearbyResourcesBuffer[idx];
							checkedResourceBaseCenter = true;
							var found = FindPos(resourceBaseCenter, r, baseBuilder.Info.MinBaseRadius, baseBuilder.Info.MaxBaseRadius);
							if (found.Location != null)
							{
								if (baseBuilder.RequestedRefineries.Count > 0)
									baseBuilder.RequestedRefineries.Remove(requestRef);
								return found;
							}

							// Changing only the distance-sort target cannot make an empty annulus buildable
							// unless the building defines rotated variants with distinct footprints.
							if (!hasVariants)
								break;
						}

						if (checkedResourceBaseCenter && !hasVariants && resourceBaseCenter == baseCenter)
						{
							if (baseBuilder.RequestedRefineries.Count > 0)
								baseBuilder.RequestedRefineries.Remove(requestRef);
							return (null, baseCenter, 0);
						}
					}

					if (baseBuilder.RequestedRefineries.Count > 0)
						baseBuilder.RequestedRefineries.Remove(requestRef);

					// Try and find a free spot somewhere else in the base
					return FindPos(baseCenter, baseCenter, baseBuilder.Info.MinBaseRadius, baseBuilder.Info.MaxBaseRadius);

				case BuildingType.Building:
					return FindPos(baseCenter, baseCenter, baseBuilder.Info.MinBaseRadius,
						distanceToBaseIsImportant ? baseBuilder.Info.MaxBaseRadius : world.Map.Grid.MaximumTileSearchRange);
			}

			// Can't find a build location
			return (null, null, 0);
		}
	}
}
