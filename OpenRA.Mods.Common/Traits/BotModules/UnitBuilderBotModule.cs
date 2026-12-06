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
	[Desc("Controls AI unit production.")]
	public class UnitBuilderBotModuleInfo : ConditionalTraitInfo
	{
		// TODO: Investigate whether this might the (or at least one) reason why bots occasionally get into a state of doing nothing.
		// Reason: If this is less than SquadSize, the bot might get stuck between not producing more units due to this,
		// but also not creating squads since there aren't enough idle units.
		[Desc("If > 0, only produce units as long as there are less than this amount of units idling inside the base.",
			"Beware: if it is less than squad size, e.g. the `SquadSize` from `SquadManagerBotModule`, " +
			"the bot might get stuck as there aren't enough idle units to create squad.")]
		public readonly int IdleBaseUnitsMaximum = -1;

		[Desc("Production queues AI uses for producing units.")]
		public readonly ImmutableArray<string> UnitQueues = ["Vehicle", "Infantry", "Plane", "Ship", "Aircraft"];

		[Desc("What units to the AI should build.", "What relative share of the total army must be this type of unit.")]
		public readonly FrozenDictionary<string, int> UnitsToBuild = null;

		[Desc("What units should the AI have a maximum limit to train.")]
		public readonly FrozenDictionary<string, int> UnitLimits = null;

		[Desc("When should the AI start train specific units.")]
		public readonly FrozenDictionary<string, int> UnitDelays = null;

		[Desc("Only queue construction of a new unit when above this requirement.")]
		public readonly int ProductionMinCashRequirement = 500;

		[Desc("Interval (in ticks) between unit production evaluations. Must be >= typical order latency.")]
		public readonly int BuildInterval = UnitBuilderBotModule.FeedbackTime;

		public override object Create(ActorInitializer init) { return new UnitBuilderBotModule(init.Self, this); }
	}

	public class UnitBuilderBotModule : ConditionalTrait<UnitBuilderBotModuleInfo>,
		IBotTick, IBotNotifyIdleBaseUnits, IBotRequestUnitProduction, IGameSaveTraitData, INotifyActorDisposing
	{
		public const int FeedbackTime = 30; // ticks; = a bit over 1s. must be >= netlag.

		readonly World world;
		readonly Player player;

		readonly List<string> queuedBuildRequests = [];
		readonly ActorIndex.OwnerAndNames unitsToBuild;
		readonly Dictionary<string, int> countsByNameBuffer = [];
		readonly HashSet<ProductionQueue> queuesOrderedThisTickBuffer = [];
		readonly List<ActorInfo> buildableThingsBuffer = [];
		readonly Dictionary<string, List<ProductionQueue>> queuesByCategoryBuffer = [];

		IBotRequestPauseUnitProduction[] requestPause;
		int idleUnitCount;
		int currentQueueIndex = 0;
		PlayerResources playerResources;

		int ticks;

		public UnitBuilderBotModule(Actor self, UnitBuilderBotModuleInfo info)
			: base(info)
		{
			world = self.World;
			player = self.Owner;
			unitsToBuild = new ActorIndex.OwnerAndNames(world, info.UnitsToBuild?.Keys ?? [], player);
		}

		protected override void Created(Actor self)
		{
			requestPause = self.Owner.PlayerActor.TraitsImplementing<IBotRequestPauseUnitProduction>().ToArray();
			playerResources = self.Owner.PlayerActor.Trait<PlayerResources>();
		}

		void IBotNotifyIdleBaseUnits.UpdatedIdleBaseUnits(List<Actor> idleUnits)
		{
			idleUnitCount = idleUnits.Count;
		}

		void IBotTick.BotTick(IBot bot)
		{
			var cash = playerResources.GetCashAndResources();
			var hasUrgentRequests = queuedBuildRequests.Count > 0;
			var minUrgentCash = Math.Min(Info.ProductionMinCashRequirement, 200);

			// PERF: We shouldn't be queueing new units when we're low on cash,
			// but allow urgent external requests (harvesters, engineers, AA counters) above minUrgentCash.
			if (cash < (hasUrgentRequests ? minUrgentCash : Info.ProductionMinCashRequirement))
				return;

			for (var i = 0; i < requestPause.Length; i++)
				if (requestPause[i].PauseUnitProduction)
					return;

			ticks++;

			var interval = Info.BuildInterval > 0 ? Info.BuildInterval : FeedbackTime;
			if (ticks % interval == 0)
			{
				var queuesPopulated = false;
				queuesOrderedThisTickBuffer.Clear();

				if (queuedBuildRequests.Count > 0)
				{
					AIUtils.PopulateQueuesByCategory(player, queuesByCategoryBuffer);
					queuesPopulated = true;
					for (var i = 0; i < queuedBuildRequests.Count;)
					{
						if (TryBuildUnit(bot, queuedBuildRequests[i], queuesByCategoryBuffer, queuesOrderedThisTickBuffer))
							queuedBuildRequests.RemoveAt(i);
						else
							i++;
					}
				}

				if (cash >= Info.ProductionMinCashRequirement && Info.UnitQueues.Length > 0
					&& (Info.IdleBaseUnitsMaximum <= 0 || Info.IdleBaseUnitsMaximum > idleUnitCount))
				{
					if (!queuesPopulated)
						AIUtils.PopulateQueuesByCategory(player, queuesByCategoryBuffer);

					if (Info.UnitsToBuild != null && Info.UnitsToBuild.Count > 0)
					{
						var totalUnits = BuildUnitCounts(queuesByCategoryBuffer);
						var orderedCount = 0;

						// Rotate starting category so queues share priority fairly when cash is tight,
						// while filling all currently idle queues in one pass instead of leaving factories idle for minutes.
						var startIndex = currentQueueIndex;
						currentQueueIndex = (currentQueueIndex + 1) % Info.UnitQueues.Length;
						for (var i = 0; i < Info.UnitQueues.Length; i++)
						{
							var category = Info.UnitQueues[(startIndex + i) % Info.UnitQueues.Length];
							if (!queuesByCategoryBuffer.TryGetValue(category, out var categoryQueues))
								continue;

							ProductionQueue freeQueue = null;
							for (var qIdx = 0; qIdx < categoryQueues.Count; qIdx++)
							{
								var q = categoryQueues[qIdx];
								if (!queuesOrderedThisTickBuffer.Contains(q) && !HasQueuedItems(q))
								{
									freeQueue = q;
									break;
								}
							}

							if (freeQueue == null)
								continue;

							var unit = ChooseRandomUnitToBuild(freeQueue, queuesByCategoryBuffer, countsByNameBuffer, totalUnits);
							if (unit == null)
								continue;

							bot.QueueOrder(Order.StartProduction(freeQueue.Actor, unit.Name, 1));
							queuesOrderedThisTickBuffer.Add(freeQueue);
							countsByNameBuffer[unit.Name] = countsByNameBuffer.GetValueOrDefault(unit.Name) + 1;
							totalUnits++;
							orderedCount++;

							// On tight cash, queue only one new unit per interval to avoid stalling all queues simultaneously.
							if (orderedCount >= 1 && playerResources.GetCashAndResources() < Info.ProductionMinCashRequirement * 2)
								break;
						}
					}
				}
			}
		}

		static bool HasQueuedItems(ProductionQueue queue)
		{
			foreach (var _ in queue.AllQueued())
				return true;

			return false;
		}

		void IBotRequestUnitProduction.RequestUnitProduction(IBot bot, string requestedActor)
		{
			queuedBuildRequests.Add(requestedActor);
		}

		int CountQueuedProduction(string actorName)
		{
			var count = 0;
			for (var i = 0; i < queuedBuildRequests.Count; i++)
				if (queuedBuildRequests[i] == actorName)
					count++;

			foreach (var tp in world.ActorsWithTrait<ProductionQueue>())
			{
				if (tp.Actor.Owner != player || !tp.Trait.Enabled)
					continue;

				foreach (var item in tp.Trait.AllQueued())
					if (item.Item == actorName)
						count++;
			}

			return count;
		}

		int IBotRequestUnitProduction.RequestedProductionCount(IBot bot, string requestedActor)
		{
			return CountQueuedProduction(requestedActor);
		}

		// In cases where we want to build a specific unit but don't know the queue name (because there's more than one possibility).
		// Returns true if the request was fulfilled or permanently unbuildable, false if a matching queue exists but is currently busy.
		bool TryBuildUnit(
			IBot bot,
			string name,
			Dictionary<string, List<ProductionQueue>> queuesByCategory,
			HashSet<ProductionQueue> queuesOrderedThisTick)
		{
			if (!world.Map.Rules.Actors.TryGetValue(name, out var actorInfo))
				return true;

			var buildableInfo = actorInfo.TraitInfoOrDefault<BuildableInfo>();
			if (buildableInfo == null)
				return true;

			var hasMatchingQueue = false;
			ProductionQueue queue = null;
			foreach (var pq in buildableInfo.Queue)
			{
				if (!queuesByCategory.TryGetValue(pq, out var candidates))
					continue;

				for (var cIdx = 0; cIdx < candidates.Count; cIdx++)
				{
					var candidate = candidates[cIdx];
					var canBuild = false;
					foreach (var item in candidate.BuildableItems())
					{
						if (item.Name == name)
						{
							canBuild = true;
							break;
						}
					}

					if (!canBuild)
						continue;

					hasMatchingQueue = true;
					if (!queuesOrderedThisTick.Contains(candidate) && !HasQueuedItems(candidate))
					{
						queue = candidate;
						break;
					}
				}

				if (queue != null)
					break;
			}

			if (queue != null)
			{
				bot.QueueOrder(Order.StartProduction(queue.Actor, name, 1));
				queuesOrderedThisTick.Add(queue);
				AIUtils.BotDebug("{0} decided to build {1} (external request)", queue.Actor.Owner, name);
				return true;
			}

			return !hasMatchingQueue;
		}

		int BuildUnitCounts(Dictionary<string, List<ProductionQueue>> queuesByCategory)
		{
			countsByNameBuffer.Clear();
			var totalUnits = 0;

			foreach (var a in unitsToBuild.Actors)
			{
				if (a.IsDead)
					continue;

				var name = a.Info.Name;
				countsByNameBuffer[name] = countsByNameBuffer.GetValueOrDefault(name) + 1;
				totalUnits++;
			}

			for (var i = 0; i < queuedBuildRequests.Count; i++)
			{
				var name = queuedBuildRequests[i];
				countsByNameBuffer[name] = countsByNameBuffer.GetValueOrDefault(name) + 1;
			}

			foreach (var group in queuesByCategory.Values)
				for (var qIdx = 0; qIdx < group.Count; qIdx++)
					foreach (var item in group[qIdx].AllQueued())
						countsByNameBuffer[item.Item] = countsByNameBuffer.GetValueOrDefault(item.Item) + 1;

			return totalUnits;
		}

		ActorInfo ChooseRandomUnitToBuild(
			ProductionQueue queue,
			Dictionary<string, List<ProductionQueue>> queuesByCategory,
			Dictionary<string, int> countsByName,
			int totalUnits)
		{
			buildableThingsBuffer.Clear();
			buildableThingsBuffer.AddRange(queue.BuildableItems());

			if (buildableThingsBuffer.Count == 0)
				return null;

			for (var i = buildableThingsBuffer.Count - 1; i > 0; i--)
			{
				var j = world.LocalRandom.Next(i + 1);
				(buildableThingsBuffer[i], buildableThingsBuffer[j]) = (buildableThingsBuffer[j], buildableThingsBuffer[i]);
			}

			ActorInfo desiredUnit = null;
			var desiredError = int.MaxValue;
			for (var i = 0; i < buildableThingsBuffer.Count; i++)
			{
				var unit = buildableThingsBuffer[i];
				if (!Info.UnitsToBuild.TryGetValue(unit.Name, out var share) ||
					(Info.UnitDelays != null && Info.UnitDelays.TryGetValue(unit.Name, out var delay) && delay > world.WorldTick))
					continue;

				var unitCount = countsByName.GetValueOrDefault(unit.Name);
				if (Info.UnitLimits != null && Info.UnitLimits.TryGetValue(unit.Name, out var count) && unitCount >= count)
					continue;

				if (!HasAdequateAirUnitReloadBuildings(unit, queuesByCategory))
					continue;

				var error = totalUnits > 0 ? unitCount * 100 / totalUnits - share : -1;
				if (error < 0)
					return unit;

				if (error < desiredError)
				{
					desiredError = error;
					desiredUnit = unit;
				}
			}

			return desiredUnit;
		}

		// For mods like RA/RA2 (number of RearmActors or their Reservable pads must accommodate produced aircraft)
		bool HasAdequateAirUnitReloadBuildings(ActorInfo actorInfo, Dictionary<string, List<ProductionQueue>> queuesByCategory)
		{
			if (!AIUtils.GetActorMetadata(actorInfo).IsAircraft)
				return true;

			// If actor isn't Rearmable, it doesn't need a RearmActor to reload
			var rearmableInfo = actorInfo.TraitInfoOrDefault<RearmableInfo>();
			if (rearmableInfo == null)
				return true;

			var buildableInfo = actorInfo.TraitInfoOrDefault<BuildableInfo>();
			if (buildableInfo != null && buildableInfo.LimitToRearmActorPads)
			{
				var totalPads = 0;
				foreach (var r in world.ActorsWithTrait<Reservable>())
				{
					if (r.Actor.Owner == player && !r.Actor.IsDead && r.Actor.IsInWorld
						&& rearmableInfo.RearmActors.Contains(r.Actor.Info.Name))
						totalPads += r.Trait.Info.MaxReservations;
				}

				if (totalPads == 0)
					return false;

				var countPadAircraft = 0;
				foreach (var a in world.ActorsHavingTrait<Aircraft>())
				{
					if (a.Owner != player || a.IsDead)
						continue;

					var abi = a.Info.TraitInfoOrDefault<BuildableInfo>();
					if (abi != null && abi.LimitToRearmActorPads
						&& a.Info.TraitInfoOrDefault<RearmableInfo>()?.RearmActors.Overlaps(rearmableInfo.RearmActors) == true)
						countPadAircraft++;
				}

				var queuedPadAircraft = 0;
				foreach (var group in queuesByCategory.Values)
				{
					for (var qIdx = 0; qIdx < group.Count; qIdx++)
					{
						foreach (var pi in group[qIdx].AllQueued())
						{
							if (world.Map.Rules.Actors.TryGetValue(pi.Item, out var info)
								&& info.TraitInfoOrDefault<BuildableInfo>()?.LimitToRearmActorPads == true
								&& info.TraitInfoOrDefault<RearmableInfo>()?.RearmActors.Overlaps(rearmableInfo.RearmActors) == true)
								queuedPadAircraft++;
						}
					}
				}

				return countPadAircraft + queuedPadAircraft < totalPads;
			}

			var countOwnAir = AIUtils.CountActorsWithNameAndTrait<IPositionable>(actorInfo.Name, player);
			var countBuildings = 0;
			foreach (var b in rearmableInfo.RearmActors)
				countBuildings += AIUtils.CountActorsWithNameAndTrait<Building>(b, player);

			return countOwnAir < countBuildings;
		}

		List<MiniYamlNode> IGameSaveTraitData.IssueTraitData(Actor self)
		{
			if (IsTraitDisabled)
				return null;

			return
			[
				new("QueuedBuildRequests", FieldSaver.FormatValue(queuedBuildRequests.ToArray())),
				new("IdleUnitCount", FieldSaver.FormatValue(idleUnitCount))
			];
		}

		void IGameSaveTraitData.ResolveTraitData(Actor self, MiniYaml data)
		{
			if (self.World.IsReplay)
				return;

			var queuedBuildRequestsNode = data.NodeWithKeyOrDefault("QueuedBuildRequests");
			if (queuedBuildRequestsNode != null)
			{
				queuedBuildRequests.Clear();
				queuedBuildRequests.AddRange(FieldLoader.GetValue<ImmutableArray<string>>("QueuedBuildRequests", queuedBuildRequestsNode.Value.Value));
			}

			var idleUnitCountNode = data.NodeWithKeyOrDefault("IdleUnitCount");
			if (idleUnitCountNode != null)
				idleUnitCount = FieldLoader.GetValue<int>("IdleUnitCount", idleUnitCountNode.Value.Value);
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			unitsToBuild.Dispose();
		}
	}
}
