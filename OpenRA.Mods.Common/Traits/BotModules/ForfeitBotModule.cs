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
using OpenRA.Mods.Common.Traits.BotModules.Squads;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Evaluates hopeless match states for AI players, executing an optional RA2-style Fire Sale and Last Stand before cleanly forfeiting.")]
	public sealed class ForfeitBotModuleInfo : ConditionalTraitInfo
	{
		[Desc("Ticks between forfeit condition evaluations.")]
		public readonly int ScanInterval = 150;

		[Desc("Minimum world ticks elapsed before this bot may evaluate forfeit or last-stand conditions.")]
		public readonly int MinimumMatchTicks = 3000;

		[Desc("Consecutive hopeless evaluations required before entering Last Stand or forfeiting.")]
		public readonly int ConfirmationScans = 2;

		[Desc("Commit surviving combat units into a final all-out assault before surrendering.")]
		public readonly bool EnableLastStand = true;

		[Desc("Sell remaining sellable structures upon entering Last Stand to rally survivors for a final push.")]
		public readonly bool EnableFireSale = true;

		[Desc("Maximum duration (in ticks) of the Last Stand phase before issuing Surrender.")]
		public readonly int LastStandDurationTicks = 500;

		[Desc("Avoid forfeiting in team games while an allied teammate remains active unless completely unable to contribute.")]
		public readonly bool RespectAlliedTeammates = true;

		[ActorReference]
		[Desc("Actor types treated as Construction Yards (base providers).")]
		public readonly FrozenSet<string> ConstructionYardTypes = [];

		[ActorReference]
		[Desc("Actor types treated as deployable MCVs.")]
		public readonly FrozenSet<string> McvTypes = [];

		[ActorReference]
		[Desc("Factory types capable of training replacement MCVs.")]
		public readonly FrozenSet<string> McvFactoryTypes = [];

		[ActorReference]
		[Desc("Harvester or mobile miner actor types providing active ore income.")]
		public readonly FrozenSet<string> HarvesterTypes = [];

		[ActorReference]
		[Desc("Refinery actor types.")]
		public readonly FrozenSet<string> RefineryTypes = [];

		[ActorReference]
		[Desc("Passive income structures (e.g. Tech Oil Derricks) that allow gradual recovery.")]
		public readonly FrozenSet<string> IncomeBuildingTypes = [];

		[ActorReference]
		[Desc("Non-combat or support actor types excluded from combat army strength calculations.")]
		public readonly FrozenSet<string> ExcludedCombatTypes = [];

		[Desc("Cash+resources threshold needed to treat a surviving MCV factory as able to replace a lost Construction Yard.")]
		public readonly int McvCostThreshold = 2500;

		[Desc("Cash+resources threshold below which a bot with no harvesters or income structures is considered broke.")]
		public readonly int HopelessCashThreshold = 600;

		[Desc("Do not forfeit if own combat army value is at least this percentage of the strongest active enemy's combat value.")]
		public readonly int LastStandMaxArmyRatioPercent = 65;

		[Desc("Minimum strongest-enemy combat army value required before an economy-dead bot without production gives up.")]
		public readonly int OverwhelmingEnemyArmyValue = 4000;

		[Desc("In team games with a strong ally, only forfeit once own combat army value drops below this threshold alongside zero recovery infrastructure.")]
		public readonly int AlliedEliminatedCombatValueThreshold = 500;

		public override object Create(ActorInitializer init) { return new ForfeitBotModule(init.Self, this); }
	}

	public sealed class ForfeitBotModule : ConditionalTrait<ForfeitBotModuleInfo>,
		IBotTick, IBotRequestPauseUnitProduction, IBotRequestPauseBaseBuilding, IGameSaveTraitData
	{
		readonly World world;
		readonly Player player;

		readonly List<Actor> ownCombatUnits = [];
		readonly List<Actor> ownSellableBuildings = [];
		readonly List<Actor> enemyBuildingTargets = [];
		readonly List<Actor> enemyUnitTargets = [];
		readonly List<Actor> groundOrderUnitsBuffer = [];
		readonly Dictionary<Player, int> enemyCombatValueByPlayer = [];
		readonly Dictionary<Player, int> enemyBuildingCountByPlayer = [];
		readonly Dictionary<Player, int> allyStrengthByPlayer = [];
		readonly HashSet<Actor> fireSoldBuildings = [];

		PlayerResources playerResources;
		bool shortGame;
		int scanTicks;
		int hopelessScans;
		int lastStandStartTick = -1;
		bool forfeitIssued;

		public bool IsInLastStand { get; private set; }

		bool IBotRequestPauseUnitProduction.PauseUnitProduction => !IsTraitDisabled && IsInLastStand;
		bool IBotRequestPauseBaseBuilding.PauseBaseBuilding => !IsTraitDisabled && IsInLastStand;

		public ForfeitBotModule(Actor self, ForfeitBotModuleInfo info)
			: base(info)
		{
			world = self.World;
			player = self.Owner;
		}

		protected override void Created(Actor self)
		{
			playerResources = self.Owner.PlayerActor.TraitOrDefault<PlayerResources>();
			shortGame = world.WorldActor.TraitOrDefault<MapOptions>()?.ShortGame ?? false;
			base.Created(self);
		}

		protected override void TraitEnabled(Actor self)
		{
			scanTicks = world.LocalRandom.Next(0, Math.Max(1, Info.ScanInterval));
		}

		void IBotTick.BotTick(IBot bot)
		{
			if (forfeitIssued || player.WinState != WinState.Undefined || player.NonCombatant)
				return;

			if (world.WorldTick < Info.MinimumMatchTicks)
				return;

			if (--scanTicks > 0)
				return;

			scanTicks = Math.Max(1, Info.ScanInterval);
			EvaluateForfeit(bot);
		}

		void EvaluateForfeit(IBot bot)
		{
			ownCombatUnits.Clear();
			ownSellableBuildings.Clear();
			enemyBuildingTargets.Clear();
			enemyUnitTargets.Clear();
			enemyCombatValueByPlayer.Clear();
			enemyBuildingCountByPlayer.Clear();
			allyStrengthByPlayer.Clear();

			var conYardCount = 0;
			var mcvCount = 0;
			var mcvFactoryCount = 0;
			var otherProductionCount = 0;
			var harvesterCount = 0;
			var incomeBuildingCount = 0;
			var requiredShortGameBuildings = 0;
			var structureAttackerCount = 0;
			var ownCombatValue = 0;

			foreach (var a in world.Actors)
			{
				if (a.IsDead || !a.IsInWorld || a.Owner == null || a.Owner.NonCombatant || a.OccupiesSpace == null)
					continue;

				var owner = a.Owner;
				if (owner == player)
				{
					var name = a.Info.Name;
					var isBuilding = a.Info.HasTraitInfo<BuildingInfo>();

					if (isBuilding)
					{
						if (Info.ConstructionYardTypes.Contains(name))
							conYardCount++;
						else if (Info.McvFactoryTypes.Contains(name))
							mcvFactoryCount++;
						else if (a.Info.HasTraitInfo<ProductionInfo>() || a.Info.HasTraitInfo<ProductionQueueInfo>())
							otherProductionCount++;

						if (Info.HarvesterTypes.Contains(name))
							harvesterCount++;

						if (Info.IncomeBuildingTypes.Contains(name))
							incomeBuildingCount++;

						var mustBeDestroyed = a.Info.TraitInfoOrDefault<MustBeDestroyedInfo>();
						if (mustBeDestroyed != null && mustBeDestroyed.RequiredForShortGame)
							requiredShortGameBuildings++;

						var sellable = a.TraitOrDefault<Sellable>();
						if (sellable != null && !sellable.IsTraitDisabled && a.AcceptsOrder("Sell") && !fireSoldBuildings.Contains(a))
							ownSellableBuildings.Add(a);
					}
					else
					{
						if (Info.McvTypes.Contains(name))
							mcvCount++;

						if (Info.HarvesterTypes.Contains(name))
							harvesterCount++;

						if (!Info.ExcludedCombatTypes.Contains(name)
							&& a.Info.HasTraitInfo<AttackBaseInfo>()
							&& (a.AcceptsOrder("AttackMove") || a.AcceptsOrder("Attack")))
						{
							ownCombatUnits.Add(a);
							ownCombatValue += a.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 200;
							if (StateBase.CanAttackStructures(a))
								structureAttackerCount++;
						}
					}

					continue;
				}

				if (owner.WinState != WinState.Undefined)
					continue;

				if (player.IsAlliedWith(owner))
				{
					var val = a.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 0;
					if (val > 0 && (a.Info.HasTraitInfo<BuildingInfo>() || a.Info.HasTraitInfo<AttackBaseInfo>()))
						allyStrengthByPlayer[owner] = allyStrengthByPlayer.GetValueOrDefault(owner) + val;

					continue;
				}

				if (player.RelationshipWith(owner) != PlayerRelationship.Enemy)
					continue;

				if (a.Info.HasTraitInfo<BuildingInfo>())
				{
					enemyBuildingCountByPlayer[owner] = enemyBuildingCountByPlayer.GetValueOrDefault(owner) + 1;
					enemyBuildingTargets.Add(a);
				}
				else if (a.Info.HasTraitInfo<AttackBaseInfo>() && !a.Info.HasTraitInfo<HuskInfo>())
				{
					var cost = a.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 200;
					enemyCombatValueByPlayer[owner] = enemyCombatValueByPlayer.GetValueOrDefault(owner) + cost;
					enemyUnitTargets.Add(a);
				}
			}

			var strongestEnemyCombatValue = 0;
			var strongestEnemyBuildingCount = 0;
			var hasActiveEnemy = false;
			foreach (var p in world.Players)
			{
				if (p.NonCombatant || p.WinState != WinState.Undefined || player.RelationshipWith(p) != PlayerRelationship.Enemy)
					continue;

				var bCount = enemyBuildingCountByPlayer.GetValueOrDefault(p);
				var cValue = enemyCombatValueByPlayer.GetValueOrDefault(p);
				if (bCount > 0 || cValue > 0)
					hasActiveEnemy = true;

				if (cValue > strongestEnemyCombatValue)
					strongestEnemyCombatValue = cValue;

				if (bCount > strongestEnemyBuildingCount)
					strongestEnemyBuildingCount = bCount;
			}

			if (!hasActiveEnemy)
			{
				CancelLastStand();
				return;
			}

			var hasQueuedMcv = HasQueuedMcv();
			var cashAndResources = playerResources?.GetCashAndResources() ?? 0;

			var canRecoverBase = conYardCount > 0
				|| mcvCount > 0
				|| hasQueuedMcv
				|| (mcvFactoryCount > 0 && (cashAndResources >= Info.McvCostThreshold || harvesterCount > 0 || incomeBuildingCount > 0));

			var hasActiveEconomy = harvesterCount > 0 || incomeBuildingCount > 0 || cashAndResources >= Info.HopelessCashThreshold;
			var hasProduction = conYardCount > 0 || mcvFactoryCount > 0 || otherProductionCount > 0;
			var hasCompetitiveArmy = strongestEnemyCombatValue <= 0
				|| ownCombatValue * 100L >= (long)strongestEnemyCombatValue * Info.LastStandMaxArmyRatioPercent;

			// If we miraculously recovered (e.g. captured a Construction Yard or rebuilt an MCV), resume normal play.
			if (IsInLastStand && canRecoverBase && hasActiveEconomy)
			{
				CancelLastStand();
				return;
			}

			var isUnwinnableRemnant = !canRecoverBase
				&& !hasProduction
				&& strongestEnemyBuildingCount > 0
				&& (ownCombatUnits.Count == 0 || (structureAttackerCount == 0 && ownCombatValue < Info.AlliedEliminatedCombatValueThreshold));

			var isCrippledWithoutRecovery = !canRecoverBase
				&& !hasCompetitiveArmy
				&& (mcvFactoryCount == 0 || !hasActiveEconomy);

			var isOverwhelmedWithoutEconomy = !hasActiveEconomy
				&& !hasProduction
				&& strongestEnemyCombatValue >= Info.OverwhelmingEnemyArmyValue
				&& ownCombatValue * 100L < strongestEnemyCombatValue * 15L;

			var isHopeless = isUnwinnableRemnant || isCrippledWithoutRecovery || isOverwhelmedWithoutEconomy;

			if (isHopeless && Info.RespectAlliedTeammates)
			{
				var hasStrongAlly = false;
				foreach (var strength in allyStrengthByPlayer.Values)
				{
					if (strength >= 2500)
					{
						hasStrongAlly = true;
						break;
					}
				}

				if (hasStrongAlly)
				{
					var completelyEliminated = !canRecoverBase
						&& !hasProduction
						&& harvesterCount == 0
						&& incomeBuildingCount == 0
						&& ownCombatValue < Info.AlliedEliminatedCombatValueThreshold;

					if (!completelyEliminated)
						isHopeless = false;
				}
			}

			if (!IsInLastStand)
			{
				if (!isHopeless)
				{
					hopelessScans = 0;
					return;
				}

				hopelessScans++;
				if (hopelessScans < Math.Max(1, Info.ConfirmationScans))
					return;

				if (!Info.EnableLastStand || ownCombatUnits.Count == 0)
				{
					if (Info.EnableFireSale)
						ExecuteFireSale(bot, keepOneShortGameBuilding: false, requiredShortGameBuildings);

					IssueForfeit(bot);
					return;
				}

				IsInLastStand = true;
				lastStandStartTick = world.WorldTick;

				if (Info.EnableFireSale)
					ExecuteFireSale(bot, keepOneShortGameBuilding: shortGame && ownCombatUnits.Count > 0, requiredShortGameBuildings);

				LaunchLastStandAssault(bot);
				return;
			}

			// Active Last Stand phase: keep survivors attacking until timer expires or all combat units fall.
			if (ownCombatUnits.Count == 0 || world.WorldTick - lastStandStartTick >= Info.LastStandDurationTicks)
			{
				IssueForfeit(bot);
				return;
			}

			LaunchLastStandAssault(bot);
		}

		bool HasQueuedMcv()
		{
			if (Info.McvTypes.Count == 0)
				return false;

			foreach (var tp in world.ActorsWithTrait<ProductionQueue>())
			{
				if (tp.Actor.Owner != player || !tp.Trait.Enabled)
					continue;

				foreach (var item in tp.Trait.AllQueued())
				{
					if (Info.McvTypes.Contains(item.Item))
						return true;
				}
			}

			return false;
		}

		void ExecuteFireSale(IBot bot, bool keepOneShortGameBuilding, int requiredShortGameBuildings)
		{
			if (ownSellableBuildings.Count == 0)
				return;

			var remainingShortGame = requiredShortGameBuildings;
			for (var i = 0; i < ownSellableBuildings.Count; i++)
			{
				var b = ownSellableBuildings[i];
				var isShortGameRequired = b.Info.TraitInfoOrDefault<MustBeDestroyedInfo>()?.RequiredForShortGame == true;
				if (keepOneShortGameBuilding && isShortGameRequired && remainingShortGame <= 1)
					continue;

				bot.QueueOrder(new Order("Sell", b, Target.FromActor(b), false)
				{
					SuppressVisualFeedback = true
				});
				fireSoldBuildings.Add(b);
				if (isShortGameRequired)
					remainingShortGame--;
			}
		}

		void LaunchLastStandAssault(IBot bot)
		{
			if (ownCombatUnits.Count == 0)
				return;

			var targetActor = FindLastStandTarget();
			if (targetActor == null)
				return;

			var target = Target.FromActor(targetActor);
			groundOrderUnitsBuffer.Clear();

			for (var i = 0; i < ownCombatUnits.Count; i++)
			{
				var unit = ownCombatUnits[i];
				if (!unit.IsIdle)
					continue;

				if (unit.Info.HasTraitInfo<AircraftInfo>())
				{
					bot.QueueOrder(new Order("Attack", unit, target, false)
					{
						SuppressVisualFeedback = true
					});
				}
				else if (unit.AcceptsOrder("AttackMove"))
				{
					groundOrderUnitsBuffer.Add(unit);
				}
				else if (unit.AcceptsOrder("Attack"))
				{
					bot.QueueOrder(new Order("Attack", unit, target, false)
					{
						SuppressVisualFeedback = true
					});
				}
			}

			if (groundOrderUnitsBuffer.Count > 0)
			{
				bot.QueueOrder(new Order("AttackMove", null, target, false, groupedActors: groundOrderUnitsBuffer.ToArray())
				{
					SuppressVisualFeedback = true
				});
			}
		}

		Actor FindLastStandTarget()
		{
			var origin = ownCombatUnits[0].CenterPosition;
			Actor best = null;
			var bestDistSq = long.MaxValue;

			var primaryList = enemyBuildingTargets.Count > 0 ? enemyBuildingTargets : enemyUnitTargets;
			for (var i = 0; i < primaryList.Count; i++)
			{
				var candidate = primaryList[i];
				var distSq = (candidate.CenterPosition - origin).HorizontalLengthSquared;
				if (distSq < bestDistSq)
				{
					bestDistSq = distSq;
					best = candidate;
				}
			}

			return best;
		}

		void IssueForfeit(IBot bot)
		{
			if (forfeitIssued)
				return;

			forfeitIssued = true;
			AIUtils.BotDebug("{0} is forfeiting the match (hopeless position).", player);
			bot.QueueOrder(new Order("Surrender", player.PlayerActor, false));
		}

		void CancelLastStand()
		{
			hopelessScans = 0;
			IsInLastStand = false;
			lastStandStartTick = -1;
			fireSoldBuildings.Clear();
		}

		List<MiniYamlNode> IGameSaveTraitData.IssueTraitData(Actor self)
		{
			if (IsTraitDisabled)
				return null;

			return
			[
				new("HopelessScans", FieldSaver.FormatValue(hopelessScans)),
				new("IsInLastStand", FieldSaver.FormatValue(IsInLastStand)),
				new("LastStandStartTick", FieldSaver.FormatValue(lastStandStartTick)),
				new("ForfeitIssued", FieldSaver.FormatValue(forfeitIssued))
			];
		}

		void IGameSaveTraitData.ResolveTraitData(Actor self, MiniYaml data)
		{
			if (self.World.IsReplay)
				return;

			var nodes = data.ToDictionary();

			if (nodes.TryGetValue("HopelessScans", out var hopelessNode))
				hopelessScans = FieldLoader.GetValue<int>("HopelessScans", hopelessNode.Value);

			if (nodes.TryGetValue("IsInLastStand", out var lastStandNode))
				IsInLastStand = FieldLoader.GetValue<bool>("IsInLastStand", lastStandNode.Value);

			if (nodes.TryGetValue("LastStandStartTick", out var startTickNode))
				lastStandStartTick = FieldLoader.GetValue<int>("LastStandStartTick", startTickNode.Value);

			if (nodes.TryGetValue("ForfeitIssued", out var forfeitNode))
				forfeitIssued = FieldLoader.GetValue<bool>("ForfeitIssued", forfeitNode.Value);
		}
	}
}
