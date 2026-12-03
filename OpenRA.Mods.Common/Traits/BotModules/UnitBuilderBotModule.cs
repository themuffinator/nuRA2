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
			// PERF: We shouldn't be queueing new units when we're low on cash
			if (playerResources.GetCashAndResources() < Info.ProductionMinCashRequirement || requestPause.Any(rp => rp.PauseUnitProduction))
				return;

			ticks++;

			var interval = Info.BuildInterval > 0 ? Info.BuildInterval : FeedbackTime;
			if (ticks % interval == 0)
			{
				ILookup<string, ProductionQueue> queuesByCategory = null;
				HashSet<ProductionQueue> queuesOrderedThisTick = null;

				if (queuedBuildRequests.Count > 0)
				{
					queuesByCategory ??= AIUtils.FindQueuesByCategory(player);
					queuesOrderedThisTick = [];
					for (var i = 0; i < queuedBuildRequests.Count;)
					{
						if (TryBuildUnit(bot, queuedBuildRequests[i], queuesByCategory, queuesOrderedThisTick))
							queuedBuildRequests.RemoveAt(i);
						else
							i++;
					}
				}

				if (Info.UnitQueues.Length > 0 && (Info.IdleBaseUnitsMaximum <= 0 || Info.IdleBaseUnitsMaximum > idleUnitCount))
				{
					queuesByCategory ??= AIUtils.FindQueuesByCategory(player);
					if (Info.UnitsToBuild != null && Info.UnitsToBuild.Count > 0)
					{
						var allUnits = unitsToBuild.Actors.Where(a => !a.IsDead).ToArray();
						var countsByName = BuildUnitCounts(allUnits, queuesByCategory);
						var totalUnits = allUnits.Length;
						var orderedCount = 0;

						// Rotate starting category so queues share priority fairly when cash is tight,
						// while filling all currently idle queues in one pass instead of leaving factories idle for minutes.
						var startIndex = currentQueueIndex;
						currentQueueIndex = (currentQueueIndex + 1) % Info.UnitQueues.Length;
						for (var i = 0; i < Info.UnitQueues.Length; i++)
						{
							var category = Info.UnitQueues[(startIndex + i) % Info.UnitQueues.Length];
							var freeQueue = queuesByCategory[category]
								.FirstOrDefault(q => !q.AllQueued().Any() && (queuesOrderedThisTick == null || !queuesOrderedThisTick.Contains(q)));
							if (freeQueue == null)
								continue;

							var unit = ChooseRandomUnitToBuild(freeQueue, queuesByCategory, countsByName, totalUnits);
							if (unit == null)
								continue;

							bot.QueueOrder(Order.StartProduction(freeQueue.Actor, unit.Name, 1));
							queuesOrderedThisTick ??= [];
							queuesOrderedThisTick.Add(freeQueue);
							countsByName[unit.Name] = countsByName.GetValueOrDefault(unit.Name) + 1;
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

		void IBotRequestUnitProduction.RequestUnitProduction(IBot bot, string requestedActor)
		{
			queuedBuildRequests.Add(requestedActor);
		}

		int CountQueuedProduction(string actorName)
		{
			var count = queuedBuildRequests.Count(r => r == actorName);
			foreach (var group in AIUtils.FindQueuesByCategory(player))
				foreach (var q in group)
					foreach (var item in q.AllQueued())
						if (item.Item == actorName)
							count++;

			return count;
		}

		int IBotRequestUnitProduction.RequestedProductionCount(IBot bot, string requestedActor)
		{
			return CountQueuedProduction(requestedActor);
		}

		// In cases where we want to build a specific unit but don't know the queue name (because there's more than one possibility).
		// Returns true if the request was fulfilled or permanently unbuildable, false if a matching queue exists but is currently busy.
		bool TryBuildUnit(IBot bot, string name, ILookup<string, ProductionQueue> queuesByCategory, HashSet<ProductionQueue> queuesOrderedThisTick)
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
				foreach (var candidate in queuesByCategory[pq])
				{
					if (!candidate.BuildableItems().Any(a => a.Name == name))
						continue;

					hasMatchingQueue = true;
					if (!candidate.AllQueued().Any() && !queuesOrderedThisTick.Contains(candidate))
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

		Dictionary<string, int> BuildUnitCounts(Actor[] allUnits, ILookup<string, ProductionQueue> queuesByCategory)
		{
			var countsByName = new Dictionary<string, int>(allUnits.Length + queuedBuildRequests.Count);
			for (var i = 0; i < allUnits.Length; i++)
			{
				var name = allUnits[i].Info.Name;
				countsByName[name] = countsByName.GetValueOrDefault(name) + 1;
			}

			for (var i = 0; i < queuedBuildRequests.Count; i++)
			{
				var name = queuedBuildRequests[i];
				countsByName[name] = countsByName.GetValueOrDefault(name) + 1;
			}

			foreach (var group in queuesByCategory)
				foreach (var q in group)
					foreach (var item in q.AllQueued())
						countsByName[item.Item] = countsByName.GetValueOrDefault(item.Item) + 1;

			return countsByName;
		}

		ActorInfo ChooseRandomUnitToBuild(
			ProductionQueue queue,
			ILookup<string, ProductionQueue> queuesByCategory,
			Dictionary<string, int> countsByName,
			int totalUnits)
		{
			var buildableThings = queue.BuildableItems().Shuffle(world.LocalRandom).ToArray();
			if (buildableThings.Length == 0)
				return null;

			ActorInfo desiredUnit = null;
			var desiredError = int.MaxValue;
			foreach (var unit in buildableThings)
			{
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
		bool HasAdequateAirUnitReloadBuildings(ActorInfo actorInfo, ILookup<string, ProductionQueue> queuesByCategory)
		{
			var aircraftInfo = actorInfo.TraitInfoOrDefault<AircraftInfo>();
			if (aircraftInfo == null)
				return true;

			// If actor isn't Rearmable, it doesn't need a RearmActor to reload
			var rearmableInfo = actorInfo.TraitInfoOrDefault<RearmableInfo>();
			if (rearmableInfo == null)
				return true;

			var buildableInfo = actorInfo.TraitInfoOrDefault<BuildableInfo>();
			if (buildableInfo != null && buildableInfo.LimitToRearmActorPads)
			{
				var totalPads = world.ActorsWithTrait<Reservable>()
					.Where(r => r.Actor.Owner == player && !r.Actor.IsDead && r.Actor.IsInWorld
						&& rearmableInfo.RearmActors.Contains(r.Actor.Info.Name))
					.Sum(r => r.Trait.Info.MaxReservations);

				var countPadAircraft = world.ActorsHavingTrait<Buildable>()
					.Count(a => a.Owner == player && !a.IsDead
						&& a.Info.TraitInfo<BuildableInfo>().LimitToRearmActorPads
						&& a.Info.TraitInfoOrDefault<RearmableInfo>()?.RearmActors.Overlaps(rearmableInfo.RearmActors) == true);

				var queuedPadAircraft = 0;
				foreach (var group in queuesByCategory)
				{
					foreach (var q in group)
					{
						foreach (var pi in q.AllQueued())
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
			var countBuildings = rearmableInfo.RearmActors.Sum(b => AIUtils.CountActorsWithNameAndTrait<Building>(b, player));
			if (countOwnAir >= countBuildings)
				return false;

			return true;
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
