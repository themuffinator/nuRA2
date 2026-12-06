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
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Activities;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Put this on the Player actor. Manages bot harvesters to ensure they always continue harvesting as long as there are resources on the map.")]
	public class HarvesterBotModuleInfo : ConditionalTraitInfo, NotBefore<IResourceLayerInfo>, NotBefore<ResourceMapBotModuleInfo>
	{
		[Desc("Actor types that are considered harvesters. If harvester count drops below RefineryTypes count, a new harvester is built.",
			"Leave empty to disable harvester replacement. Currently only needed by harvester replacement system.")]
		public readonly FrozenSet<string> HarvesterTypes = [];

		[Desc("Actor types that are counted as refineries. Currently only needed by harvester replacement system.")]
		public readonly FrozenSet<string> RefineryTypes = [];

		[Desc("Interval (in ticks) between giving out orders to idle harvesters.")]
		public readonly int ScanForIdleHarvestersInterval = 50;

		[Desc("Interval (in ticks) between giving out orders to idle harvesters.")]
		public readonly int ScanForLowEffectHarvestersInterval = 433;

		[Desc("When an idle harvester cannot find resources, increase the wait to this many scan intervals.")]
		public readonly int ScanIntervalMultiplerWhenNoResources = 5;

		[Desc("Avoid enemy actors nearby when searching for a new resource patch. Should be somewhere near the max weapon range.")]
		public readonly WDist HarvesterEnemyAvoidanceRadius = WDist.FromCells(10);

		[Desc("For each enemy within the threat radius, apply the following cost multiplier for every cell that needs to be moved through.")]
		public readonly int HarvesterEnemyAvoidanceCostMultipler = 20;

		[Desc("How many resource cells should a harvester response for.")]
		public readonly int ResourceCellsPerHarvester = 4;

		[Desc("How many harvester should player owned at least.")]
		public readonly int InitialHarvesters = 4;

		[Desc("Minimum cooldown (in ticks) between requesting extra harvesters above the refinery count.",
			"Allows factories to interleave combat vehicles with bonus harvesters while still replacing lost harvesters immediately.")]
		public readonly int ExtraHarvesterRequestCooldown = 300;

		public override object Create(ActorInitializer init) { return new HarvesterBotModule(init.Self, this); }
	}

	public class HarvesterBotModule : ConditionalTrait<HarvesterBotModuleInfo>, IBotTick, IBotRespondToAttack, INotifyActorDisposing, IWorldLoaded
	{
		sealed class HarvesterTraitWrapper
		{
			public readonly Actor Actor;
			public readonly Harvester Harvester;
			public readonly DockClientManager DockClientManager;
			public readonly Parachutable Parachutable;
			public readonly Mobile Mobile;
			public int NoResourcesCooldown { get; set; }

			public HarvesterTraitWrapper(Actor actor)
			{
				Actor = actor;
				Harvester = actor.Trait<Harvester>();
				DockClientManager = actor.Trait<DockClientManager>();
				Parachutable = actor.TraitOrDefault<Parachutable>();
				Mobile = actor.TraitOrDefault<Mobile>();
			}
		}

		readonly World world;
		readonly Player player;
		readonly Func<Actor, bool> unitCannotBeOrdered;
		readonly Dictionary<Actor, HarvesterTraitWrapper> harvesters = [];
		readonly Stack<HarvesterTraitWrapper> harvestersNeedingOrders = [];
		readonly ActorIndex.OwnerAndNamesAndTrait<BuildingInfo> refineries;
		readonly ActorIndex.OwnerAndNamesAndTrait<HarvesterInfo> harvestersIndex;
		readonly Dictionary<CPos, string> resourceTypesByCell = [];
		readonly List<Actor> staleHarvestersBuffer = [];
		readonly List<string> buildableHarvestersBuffer = [];
		readonly List<(int Attraction, int LackHarvs, CPos ResourceCenter)> lackHarvesterIndicesBuffer = [];
		readonly List<Actor> lowEffectHarvestersBuffer = [];
		readonly List<CPos> nearbyResourcesBuffer = [];
		readonly HashSet<Actor> usedHarvsBuffer = [];
		readonly List<CPos> allCandidatesBuffer = [];
		readonly List<CPos> sampledTargetsBuffer = [];
		readonly HashSet<int2> seenDistantBinsBuffer = [];
		readonly Dictionary<int2, int> avoidanceCostForBinBuffer = [];
		readonly Dictionary<Actor, int> evadeCooldownUntil = [];
		readonly List<Actor> staleEvadeKeysBuffer = [];

		IResourceLayer resourceLayer;
		ResourceClaimLayer claimLayer;
		PlayerResources playerResources;
		IBotRequestUnitProduction[] requestUnitProduction;
		IBotRequestPauseBaseBuilding[] pauseBaseBuilding;
		ResourceMapBotModule resourceMapModule;
		int minValuableResourceValue = 1;

		int scanForLowEffectHarvestersTicks;
		int scanForIdleHarvestersTicks;
		int extraHarvesterCooldownTicks;
		bool firstTick = true;
		bool resourceTypesInitialized;

		public HarvesterBotModule(Actor self, HarvesterBotModuleInfo info)
			: base(info)
		{
			world = self.World;
			player = self.Owner;
			unitCannotBeOrdered = a => a.Owner != self.Owner || a.IsDead || !a.IsInWorld;
			refineries = new ActorIndex.OwnerAndNamesAndTrait<BuildingInfo>(world, info.RefineryTypes, player);
			harvestersIndex = new ActorIndex.OwnerAndNamesAndTrait<HarvesterInfo>(world, info.HarvesterTypes, player);
		}

		protected override void Created(Actor self)
		{
			requestUnitProduction = self.Owner.PlayerActor.TraitsImplementing<IBotRequestUnitProduction>().ToArray();
			pauseBaseBuilding = self.Owner.PlayerActor.TraitsImplementing<IBotRequestPauseBaseBuilding>().ToArray();
			playerResources = self.Owner.PlayerActor.TraitOrDefault<PlayerResources>();
			resourceLayer = world.WorldActor.TraitOrDefault<IResourceLayer>();
			claimLayer = world.WorldActor.TraitOrDefault<ResourceClaimLayer>();

			if (playerResources != null && playerResources.Info.ResourceValues.Count > 0)
			{
				var minVal = int.MaxValue;
				foreach (var val in playerResources.Info.ResourceValues.Values)
					if (val > 0 && val < minVal)
						minVal = val;

				if (minVal < int.MaxValue)
					minValuableResourceValue = minVal;
			}
		}

		bool IsBaseBuildingPaused()
		{
			if (pauseBaseBuilding == null)
				return false;

			for (var i = 0; i < pauseBaseBuilding.Length; i++)
				if (pauseBaseBuilding[i].PauseBaseBuilding)
					return true;

			return false;
		}

		public void WorldLoaded(World w, WorldRenderer wr)
		{
			if (!IsTraitDisabled)
				InitializeResourceTypes();
		}

		void InitializeResourceTypes()
		{
			if (resourceTypesInitialized || resourceLayer == null)
				return;

			resourceTypesInitialized = true;
			foreach (var cell in world.Map.AllCells)
			{
				var resource = resourceLayer.GetResource(cell);
				if (resource.Type != null)
					resourceTypesByCell[cell] = resource.Type;
			}

			resourceLayer.CellChanged += ResourceCellChanged;
		}

		void ResourceCellChanged(CPos cell, string resourceType)
		{
			if (resourceType == null)
				resourceTypesByCell.Remove(cell);
			else
				resourceTypesByCell[cell] = resourceType;
		}

		protected override void TraitEnabled(Actor self)
		{
			// Avoid all AIs scanning for idle harvesters on the same tick, randomize their initial scan delay.
			scanForIdleHarvestersTicks = world.LocalRandom.Next(Info.ScanForIdleHarvestersInterval);
			scanForLowEffectHarvestersTicks = world.LocalRandom.Next(Info.ScanForLowEffectHarvestersInterval);
		}

		void IBotTick.BotTick(IBot bot)
		{
			if (extraHarvesterCooldownTicks > 0)
				extraHarvesterCooldownTicks--;

			if (resourceLayer == null || resourceLayer.IsEmpty)
				return;

			if (!resourceTypesInitialized)
				InitializeResourceTypes();

			if (firstTick)
			{
				resourceMapModule = bot.Player.PlayerActor.TraitsImplementing<ResourceMapBotModule>().FirstOrDefault(t => t.IsTraitEnabled());
				firstTick = false;
			}

			// Find idle harvesters and give them orders:
			// PERF: FindNextResource is expensive, so only perform one search per tick.
			var searchedForResources = false;
			while (harvestersNeedingOrders.TryPop(out var hno) && !searchedForResources)
				searchedForResources = HarvestIfAble(bot, hno);

			if (--scanForIdleHarvestersTicks <= 0)
			{
				scanForIdleHarvestersTicks = Info.ScanForIdleHarvestersInterval;
				FindIdleHarvester();

				// Less harvesters than refineries or initial target - build a new harvester unless Last Stand paused base building.
				var unitBuilder = requestUnitProduction.FirstEnabledTraitOrDefault();
				if (unitBuilder != null && Info.HarvesterTypes.Count > 0 && !IsBaseBuildingPaused())
				{
					var harvsNum = AIUtils.CountActorByCommonName(harvestersIndex);
					var refineryNum = AIUtils.CountActorByCommonName(refineries);
					var urgentReplacement = harvsNum == 0 || harvsNum < refineryNum;
					var wantsBonusHarvester = !urgentReplacement && harvsNum < Info.InitialHarvesters && extraHarvesterCooldownTicks <= 0;

					if (urgentReplacement || wantsBonusHarvester)
					{
						var anyRequested = false;
						foreach (var ht in Info.HarvesterTypes)
						{
							if (unitBuilder.RequestedProductionCount(bot, ht) > 0)
							{
								anyRequested = true;
								break;
							}
						}

						if (!anyRequested)
						{
							buildableHarvestersBuffer.Clear();
							foreach (var tp in world.ActorsWithTrait<ProductionQueue>())
							{
								if (tp.Actor.Owner != player || !tp.Trait.Enabled)
									continue;

								foreach (var a in tp.Trait.BuildableItems())
								{
									if (Info.HarvesterTypes.Contains(a.Name) && a.HasTraitInfo<HarvesterInfo>()
										&& !buildableHarvestersBuffer.Contains(a.Name))
										buildableHarvestersBuffer.Add(a.Name);
								}
							}

							if (buildableHarvestersBuffer.Count > 0)
							{
								var chosen = buildableHarvestersBuffer[world.LocalRandom.Next(buildableHarvestersBuffer.Count)];
								unitBuilder.RequestUnitProduction(bot, chosen);
								if (wantsBonusHarvester)
									extraHarvesterCooldownTicks = Info.ExtraHarvesterRequestCooldown;
							}
						}
					}
				}
			}

			if (--scanForLowEffectHarvestersTicks <= 0)
			{
				scanForLowEffectHarvestersTicks = Info.ScanForLowEffectHarvestersInterval;
				if (resourceMapModule != null)
					FindAndOrderLowEffectHarvesterOnResourceMap(bot);
			}
		}

		void FindAndOrderLowEffectHarvesterOnResourceMap(IBot bot)
		{
			CPos? worstEffectIndice = null;
			var worstEffectHarvesterCount = int.MaxValue;

			lackHarvesterIndicesBuffer.Clear();

			/*
			 * indiceSideLengthSquare (which is equal to indiceSideLength * indiceSideLength) is used as the basic unit to calculate the attraction of a candidate,
			 * we compare the attraction on the same scale on different factors, such as ally refinery within range or threats nearby.
			 * Note: this function requires an enabled resourceMapModule.
			 */

			var indiceSideLengthSquare = resourceMapModule.GetIndiceSideLength() * resourceMapModule.GetIndiceSideLength();

			for (var i = 0; i < resourceMapModule.GetIndicesLength(); i++)
			{
				var baseIndice = resourceMapModule.GetIndice(i);

				// Initial attraction is indiceSideLengthSquare >> 5
				var attraction = indiceSideLengthSquare >> 5;

				var cellsPerHarvester = Math.Max(1, Info.ResourceCellsPerHarvester);
				attraction += baseIndice.ResourceCellsCount - baseIndice.PlayerHarvetserCount * cellsPerHarvester;

				var lackHarvs = attraction > 0 ? attraction / cellsPerHarvester : (attraction == 0 && baseIndice.ResourceCellsCount > 0 ? 1 : -1);

				// Reduce the attraction of resource cells count
				attraction >>= 1;

				if (baseIndice.PlayerRefineryCount <= 0 && lackHarvs > 0)
					lackHarvs = 1;

				// If there is enemy in indice, reduce attraction by indiceSideLengthSquare << 4
				// If there is enemy in the nearby indices. reduce attraction by indiceSideLengthSquare >> 5 (equals to initial attraction)
				if (baseIndice.EnemyBaseCount > 0 || baseIndice.EnemyUnitCount > 0)
					attraction -= indiceSideLengthSquare << 4;
				else
				{
					var (indiceCount, nearbyEnemy, nearbyEnemyBase) = resourceMapModule.GetNearbyIndicesThreat(i);
					if (nearbyEnemyBase + nearbyEnemy > 0)
						attraction -= indiceSideLengthSquare >> 5;
				}

				if (baseIndice.PlayerRefineryCount > 0)
					attraction += indiceSideLengthSquare;

				if (baseIndice.ResourceCellsCount > 0 && attraction > 0 && lackHarvs > 0)
					lackHarvesterIndicesBuffer.Add((attraction, lackHarvs, baseIndice.ResourceCellsCenter));

				if (lackHarvs < worstEffectHarvesterCount && lackHarvs < 0)
				{
					worstEffectHarvesterCount = lackHarvs;
					worstEffectIndice = baseIndice.IndiceCenter;
				}
			}

			if (worstEffectIndice == null || lackHarvesterIndicesBuffer.Count == 0)
				return;

			var harvestersCanAssign = -worstEffectHarvesterCount;

			// Try to find a new resource patch for the worst effect harvester
			var searchRadius = resourceMapModule.GetIndiceScanRadius();

			lowEffectHarvestersBuffer.Clear();
			foreach (var a in world.FindActorsInCircle(world.Map.CenterOfCell(worstEffectIndice.Value), WDist.FromCells(searchRadius)))
			{
				if (a.Owner == player && !a.IsDead && resourceMapModule.Info.HarvesterTypes.Contains(a.Info.Name) && a.Info.HasTraitInfo<HarvesterInfo>())
					lowEffectHarvestersBuffer.Add(a);
			}

			var pathDistanceSquareFactor = Math.Max(1, resourceMapModule.GetIndiceRowCount() * resourceMapModule.GetIndiceRowCount()
					+ resourceMapModule.GetIndiceColumnCount() * resourceMapModule.GetIndiceColumnCount());

			harvestersCanAssign = Math.Min(harvestersCanAssign, lowEffectHarvestersBuffer.Count - 1);
			if (harvestersCanAssign > 0)
			{
				var firstHarvLoc = lowEffectHarvestersBuffer[0].Location;
				lackHarvesterIndicesBuffer.Sort((a, b) =>
				{
					var scoreA = a.Attraction - (firstHarvLoc - a.ResourceCenter).LengthSquared / pathDistanceSquareFactor;
					var scoreB = b.Attraction - (firstHarvLoc - b.ResourceCenter).LengthSquared / pathDistanceSquareFactor;
					return scoreB.CompareTo(scoreA);
				});

				for (var idx = 0; idx < lackHarvesterIndicesBuffer.Count; idx++)
				{
					if (harvestersCanAssign <= 0 || lowEffectHarvestersBuffer.Count == 0)
						break;

					var (_, lackHarvs, resourceCenter) = lackHarvesterIndicesBuffer[idx];
					var needHarvs = lackHarvs;
					var refHarvLoc = lowEffectHarvestersBuffer[0].Location;
					var maxDistSq = (refHarvLoc - resourceCenter).LengthSquared;

					nearbyResourcesBuffer.Clear();
					foreach (var c in world.Map.FindTilesInAnnulus(resourceCenter, 0, searchRadius))
					{
						var rtype = resourceLayer.GetResource(c).Type;
						if (rtype != null && resourceMapModule.Info.ValuableResourceTypes.Contains(rtype)
							&& (c - refHarvLoc).LengthSquared <= maxDistSq)
							nearbyResourcesBuffer.Add(c);
					}

					if (nearbyResourcesBuffer.Count <= 0 || needHarvs <= 0)
						continue;

					usedHarvsBuffer.Clear();
					for (var h = 0; h < lowEffectHarvestersBuffer.Count; h++)
					{
						if (needHarvs <= 0 || harvestersCanAssign <= 0)
							break;

						var harv = lowEffectHarvestersBuffer[h];
						var parach = harv.TraitOrDefault<Parachutable>();
						if (parach != null && parach.IsInAir)
						{
							harvestersCanAssign--;
							usedHarvsBuffer.Add(harv);
							continue;
						}

						var mobile = harv.TraitOrDefault<Mobile>();
						var tcell = nearbyResourcesBuffer[world.LocalRandom.Next(nearbyResourcesBuffer.Count)];
						if (mobile != null)
						{
							if (mobile.PathFinder.PathMightExistForLocomotorBlockedByImmovable(mobile.Locomotor, harv.Location, tcell))
							{
								bot.QueueOrder(new Order("Harvest", harv, Target.FromCell(world, tcell), false));
								needHarvs--;
								harvestersCanAssign--;
								usedHarvsBuffer.Add(harv);
							}
							else
							{
								if (needHarvs > 1)
									needHarvs = 1;
								else
									break;
							}
						}
						else
						{
							bot.QueueOrder(new Order("Harvest", harv, Target.FromCell(world, tcell), false));
							needHarvs--;
							harvestersCanAssign--;
							usedHarvsBuffer.Add(harv);
						}
					}

					if (usedHarvsBuffer.Count > 0)
						lowEffectHarvestersBuffer.RemoveAll(usedHarvsBuffer.Contains);
				}
			}
		}

		void FindIdleHarvester()
		{
			staleHarvestersBuffer.Clear();
			foreach (var kvp in harvesters)
				if (unitCannotBeOrdered(kvp.Key))
					staleHarvestersBuffer.Add(kvp.Key);

			for (var i = 0; i < staleHarvestersBuffer.Count; i++)
				harvesters.Remove(staleHarvestersBuffer[i]);
			staleHarvestersBuffer.Clear();

			// Find new harvesters
			foreach (var a in world.ActorsHavingTrait<Harvester>())
				if (!unitCannotBeOrdered(a) && !harvesters.ContainsKey(a))
					harvesters[a] = new HarvesterTraitWrapper(a);

			harvestersNeedingOrders.Clear();
			foreach (var h in harvesters)
				harvestersNeedingOrders.Push(h.Value);
		}

		// Returns true if FindNextResource was called.
		bool HarvestIfAble(IBot bot, HarvesterTraitWrapper h)
		{
			if (h.Actor.IsDead || !h.Actor.IsInWorld || h.Mobile == null)
				return false;

			if (!h.Actor.IsIdle)
			{
				// Ignore this actor if FindAndDeliverResources is working fine or it is performing a different activity
				if (h.Actor.CurrentActivity is not FindAndDeliverResources act || !act.LastSearchFailed)
					return false;
			}

			if (h.NoResourcesCooldown > 1)
			{
				h.NoResourcesCooldown--;
				return false;
			}

			if (h.Parachutable != null && h.Parachutable.IsInAir)
				return false;

			// Tell the idle harvester to quit slacking:
			var newSafeResourcePatch = FindNextResource(h.Actor, h);
			AIUtils.BotDebug($"AI: Harvester {h.Actor} is idle. Ordering to {newSafeResourcePatch} in search for new resources.");
			if (newSafeResourcePatch.Type != TargetType.Invalid)
				bot.QueueOrder(new Order("Harvest", h.Actor, newSafeResourcePatch, false));
			else
				h.NoResourcesCooldown = Info.ScanIntervalMultiplerWhenNoResources;

			return true;
		}

		int GetResourceValue(CPos cell)
		{
			if (playerResources != null && resourceTypesByCell.TryGetValue(cell, out var resType)
				&& playerResources.Info.ResourceValues.TryGetValue(resType, out var val) && val > 0)
				return val;

			return minValuableResourceValue;
		}

		Target FindNextResource(Actor actor, HarvesterTraitWrapper harv, CPos? avoidCell = null)
		{
			// Prefer resource nearby to the nearest drop off point, otherwise scan from the current location.
			var scanFromActor = harv.DockClientManager.ClosestDock(null, ignoreOccupancy: true)?.Actor ?? actor;
			var originCell = scanFromActor.Location;
			var pathFinder = harv.Mobile.PathFinder;
			var locomotor = harv.Mobile.Locomotor;
			var harvResources = harv.Harvester.Info.Resources;
			const int AvoidRadiusSq = 8 * 8;

			allCandidatesBuffer.Clear();
			foreach (var kvp in resourceTypesByCell)
			{
				if (!harvResources.Contains(kvp.Value))
					continue;

				if (avoidCell.HasValue && (kvp.Key - avoidCell.Value).LengthSquared <= AvoidRadiusSq)
					continue;

				if (claimLayer != null && !claimLayer.CanClaimCell(actor, kvp.Key))
					continue;

				if (!pathFinder.PathMightExistForLocomotorBlockedByImmovable(locomotor, originCell, kvp.Key))
					continue;

				allCandidatesBuffer.Add(kvp.Key);
			}

			if (allCandidatesBuffer.Count == 0)
				return Target.Invalid;

			avoidanceCostForBinBuffer.Clear();
			var cellRadius = Math.Max(1, Info.HarvesterEnemyAvoidanceRadius.Length / 1024);
			var minCellCost = locomotor.MinTerrainCost;
			var cellCostMultiplier = Info.HarvesterEnemyAvoidanceCostMultipler;

			static int2 CellToBin(CPos cell, int cellRadius)
			{
				return new int2(
					cell.X / cellRadius,
					cell.Y / cellRadius);
			}

			static int CalculateAvoidanceCostForBin(World world, int2 bin, int cellRadius, Actor actor, int minCellCost, int cellCostMultipler)
			{
				// Bins are overlapping, this allows actors to apply threat in both directions when they're at the edge.
				// If the bins didn't overlap, actors along the edge of a bin only affect that bin, and not the bin next to it,
				// despite the fact the are an equal risk to both.
				var r = WDist.FromCells(cellRadius);
				var vec = new WVec(r, r, WDist.Zero);
				var originCell = new CPos(bin.X * cellRadius + cellRadius / 2, bin.Y * cellRadius + cellRadius / 2);
				var origin = world.Map.CenterOfCell(originCell);
				var threatCount = 0;
				foreach (var u in world.ActorMap.ActorsInBox(origin - vec, origin + vec))
					if (!u.IsDead && actor.Owner.RelationshipWith(u.Owner) == PlayerRelationship.Enemy)
						threatCount++;

				// For each actor in the threat radius, every cell we want to move is an extra cost than a threat-free area.
				return threatCount * minCellCost * cellCostMultipler;
			}

			int CustomCost(CPos loc)
			{
				// Avoid areas with enemies.
				var bin = CellToBin(loc, cellRadius);
				if (avoidanceCostForBinBuffer.TryGetValue(bin, out var avoidanceCost))
					return avoidanceCost;

				// PERF: Calculate a "bin" for a threat area.
				// This allows future custom cost checks to reuse the result for that area,
				// rather than calculating it fresh for every cell explored for the path.
				avoidanceCost = CalculateAvoidanceCostForBin(world, bin, cellRadius, actor, minCellCost, cellCostMultiplier);
				avoidanceCostForBinBuffer.Add(bin, avoidanceCost);
				return avoidanceCost;
			}

			// PERF: Passing thousands of map-wide resource cells into HierarchicalPathFinder bloats the
			// temporary abstract graph. Keep full cell fidelity for the nearest (and highest-value Gem) cells
			// and sample 1 cell per 4x4 bin across distant fields so safe far fields remain visible at a fraction of the cost.
			const int NearestExactTargetCount = 128;
			const int DistantBinShift = 2;
			List<CPos> path;
			if (allCandidatesBuffer.Count > NearestExactTargetCount)
			{
				var baseVal = minValuableResourceValue;
				allCandidatesBuffer.Sort((a, b) =>
				{
					var scoreA = (long)(a - originCell).LengthSquared * baseVal / GetResourceValue(a);
					var scoreB = (long)(b - originCell).LengthSquared * baseVal / GetResourceValue(b);
					return scoreA.CompareTo(scoreB);
				});
				sampledTargetsBuffer.Clear();
				for (var i = 0; i < NearestExactTargetCount; i++)
					sampledTargetsBuffer.Add(allCandidatesBuffer[i]);

				seenDistantBinsBuffer.Clear();
				for (var i = NearestExactTargetCount; i < allCandidatesBuffer.Count; i++)
				{
					var cell = allCandidatesBuffer[i];
					if (seenDistantBinsBuffer.Add(new int2(cell.X >> DistantBinShift, cell.Y >> DistantBinShift)))
						sampledTargetsBuffer.Add(cell);
				}

				path = pathFinder.FindPathToTargetCells(actor, originCell, sampledTargetsBuffer, BlockedByActor.Stationary, CustomCost);
				if (path.Count == 0 && sampledTargetsBuffer.Count < allCandidatesBuffer.Count)
					path = pathFinder.FindPathToTargetCells(actor, originCell, allCandidatesBuffer, BlockedByActor.Stationary, CustomCost);
			}
			else
				path = pathFinder.FindPathToTargetCells(actor, originCell, allCandidatesBuffer, BlockedByActor.Stationary, CustomCost);

			if (path.Count == 0)
				return Target.Invalid;

			return Target.FromCell(world, path[0]);
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			refineries.Dispose();
			harvestersIndex.Dispose();

			if (resourceTypesInitialized && resourceLayer != null)
				resourceLayer.CellChanged -= ResourceCellChanged;
		}

		Actor FindSafestRefinery(WPos threatPos, DockClientManager dockClientManager)
		{
			Actor safest = null;
			var bestDistSq = -1L;
			foreach (var r in refineries.Actors)
			{
				if (r.IsDead || !r.IsInWorld || r.OccupiesSpace == null)
					continue;

				var distSq = (r.CenterPosition - threatPos).HorizontalLengthSquared;
				if (distSq > bestDistSq)
				{
					bestDistSq = distSq;
					safest = r;
				}
			}

			return safest ?? dockClientManager.ClosestDock(null, forceEnter: true, ignoreOccupancy: true)?.Actor;
		}

		void IBotRespondToAttack.RespondToAttack(IBot bot, Actor self, AttackInfo e)
		{
			if (self.IsDead || !self.IsInWorld || self.OccupiesSpace == null
				|| !Info.HarvesterTypes.Contains(self.Info.Name)
				|| e.Damage.Value < 0
				|| e.Attacker == null || e.Attacker.IsDead || !e.Attacker.AppearsHostileTo(self))
				return;

			if (evadeCooldownUntil.TryGetValue(self, out var cooldownUntil) && world.WorldTick < cooldownUntil)
				return;

			if (evadeCooldownUntil.Count > 16)
			{
				staleEvadeKeysBuffer.Clear();
				foreach (var kv in evadeCooldownUntil)
					if (kv.Key == null || kv.Key.IsDead || kv.Key.Disposed || world.WorldTick >= kv.Value)
						staleEvadeKeysBuffer.Add(kv.Key);

				for (var i = 0; i < staleEvadeKeysBuffer.Count; i++)
					evadeCooldownUntil.Remove(staleEvadeKeysBuffer[i]);
				staleEvadeKeysBuffer.Clear();
			}

			var parach = self.TraitOrDefault<Parachutable>();
			if (parach != null && parach.IsInAir)
				return;

			var dockClientManager = self.TraitOrDefault<DockClientManager>();
			if (dockClientManager == null || dockClientManager.ReservedHostActor != null)
				return;

			// Do not cancel an active return-to-dock or chrono-teleport delivery activity.
			if (!self.IsIdle && (self.CurrentActivity is not FindAndDeliverResources
				|| self.CurrentActivity.HasActivity<MoveToDock>()))
				return;

			// Armed heavy harvesters (e.g. Soviet War Miners) should not panic-abort harvesting over
			// trivial single-hit light-arms chip damage while healthy; unarmed harvesters always evade immediately.
			if (AIUtils.GetActorMetadata(self.Info).HasWeapon)
			{
				var health = self.TraitOrDefault<IHealth>();
				var attackerCost = e.Attacker != null ? AIUtils.GetActorMetadata(e.Attacker.Info).Cost : 0;
				if (health != null && health.MaxHP > 0 && health.HP * 100 >= health.MaxHP * 60
					&& e.Damage.Value * 10 < health.MaxHP && attackerCost > 0 && attackerCost <= 300)
					return;
			}

			evadeCooldownUntil[self] = world.WorldTick + 50;

			// Non-spatial attackers (e.g. PlayerActor from NukeLaunch or destroyed superweapon buildings)
			// have no OccupiesSpace; fall back to the harvester's own position as the threat origin so
			// surviving harvesters relocate away from the blast/fallout zone instead of crashing.
			var spatialAttacker = AIUtils.ResolveSpatialAttacker(e.Attacker);
			var threatCell = spatialAttacker != null ? spatialAttacker.Location : self.Location;
			var threatPos = spatialAttacker != null ? spatialAttacker.CenterPosition : self.CenterPosition;

			// If carrying resources, bank the load at the safest refinery away from the attacker.
			// If empty, relocate to a safer ore patch away from the threat (or shelter at the safest refinery if none exists).
			var harvester = self.TraitOrDefault<Harvester>();
			if (harvester != null && harvester.IsEmpty && harvesters.TryGetValue(self, out var wrapper) && wrapper.Mobile != null)
			{
				var safePatch = FindNextResource(self, wrapper, avoidCell: threatCell);
				if (safePatch.Type != TargetType.Invalid)
				{
					bot.QueueOrder(new Order("Harvest", self, safePatch, false));
					return;
				}
			}

			var safeRefinery = FindSafestRefinery(threatPos, dockClientManager);
			if (safeRefinery != null)
				bot.QueueOrder(new Order("Dock", self, Target.FromActor(safeRefinery), false));
		}
	}
}
