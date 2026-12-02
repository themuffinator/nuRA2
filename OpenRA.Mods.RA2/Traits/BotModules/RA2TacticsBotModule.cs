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
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.BotModules
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Coordinates RA2-specific AI tactics: Engineer requests for Oil Derricks & Tech Buildings, " +
		"Desolator/GI deployment, and sub-faction unique production.")]
	public sealed class RA2TacticsBotModuleInfo : ConditionalTraitInfo
	{
		[Desc("Ticks between tactical evaluation scans.")]
		public readonly int ScanInterval = 120;

		[ActorReference]
		[Desc("Engineer actor type requested when neutral Tech Buildings or Oil Derricks are available.")]
		public readonly string EngineerType = "engineer";

		[Desc("Optional Yuri Engineer actor type requested by Yuri faction when neutral Tech Buildings or Oil Derricks are available.")]
		public readonly string YuriEngineerType = "yengineer";

		[Desc("Neutral tech structure types that motivate training Engineers.")]
		public readonly FrozenSet<string> TechBuildingTypes = new HashSet<string>
		{
			"caoild", "caairp", "cahosp", "cathosp", "caoutp", "caslab", "camach", "capowr"
		}.ToFrozenSet();

		[Desc("Maximum number of Engineers to request during standard modes when neutral Tech Buildings exist.")]
		public readonly int StandardEngineerTarget = 1;

		[Desc("Maximum number of Engineers to request in Megawealth mode while neutral Oil Derricks exist.")]
		public readonly int MegawealthEngineerTarget = 2;

		[Desc("Allow Iraqi Desolators to deploy into radiation fields near enemy ground forces.")]
		public readonly bool EnableDesolatorDeploy = true;

		[Desc("Allow Allied GIs near base defense threats to deploy sandbags for heavy machine-gun fire.")]
		public readonly bool EnableGIDeploy = true;

		[Desc("Ticks between sub-faction unique unit production nudges (0 disables).")]
		public readonly int SubFactionRequestInterval = 1200;

		public override object Create(ActorInitializer init) { return new RA2TacticsBotModule(init.Self, this); }
	}

	public sealed class RA2TacticsBotModule : ConditionalTrait<RA2TacticsBotModuleInfo>,
		IBotTick, IBotPositionsUpdated
	{
		static readonly Dictionary<string, string> SubFactionUniqueUnits = new()
		{
			{ "germany", "tnkd" },
			{ "england", "snipe" },
			{ "korea", "beag" },
			{ "cuba", "terror" },
			{ "libya", "dtruck" },
			{ "iraq", "deso" },
			{ "russia", "ttnk" }
		};

		readonly World world;
		readonly Player player;

		IBotRequestUnitProduction[] requestUnitProduction;
		CPos baseCenter;
		int scanTicks;
		int subFactionTicks;

		public RA2TacticsBotModule(Actor self, RA2TacticsBotModuleInfo info)
			: base(info)
		{
			world = self.World;
			player = self.Owner;
		}

		protected override void Created(Actor self)
		{
			requestUnitProduction = self.TraitsImplementing<IBotRequestUnitProduction>().ToArray();
			base.Created(self);
		}

		protected override void TraitEnabled(Actor self)
		{
			scanTicks = world.LocalRandom.Next(0, Math.Max(1, Info.ScanInterval));
			subFactionTicks = Info.SubFactionRequestInterval > 0
				? world.LocalRandom.Next(Info.SubFactionRequestInterval / 2, Info.SubFactionRequestInterval)
				: 0;
		}

		void IBotPositionsUpdated.UpdatedBaseCenter(CPos newLocation)
		{
			baseCenter = newLocation;
		}

		void IBotPositionsUpdated.UpdatedDefenseCenter(CPos newLocation) { }

		void IBotTick.BotTick(IBot bot)
		{
			if (player.WinState != WinState.Undefined)
				return;

			if (--scanTicks > 0)
				return;

			scanTicks = Math.Max(1, Info.ScanInterval);

			ManageTechEngineers(bot);

			if (Info.EnableDesolatorDeploy)
				ManageDesolatorDeployment(bot);

			if (Info.EnableGIDeploy)
				ManageGIDeployment(bot);

			if (Info.SubFactionRequestInterval > 0)
			{
				subFactionTicks -= Info.ScanInterval;
				if (subFactionTicks <= 0)
				{
					subFactionTicks = Info.SubFactionRequestInterval;
					RequestSubFactionUnique(bot);
				}
			}
		}

		void ManageTechEngineers(IBot bot)
		{
			if ((string.IsNullOrEmpty(Info.EngineerType) && string.IsNullOrEmpty(Info.YuriEngineerType)) || Info.TechBuildingTypes.Count == 0)
				return;

			var unitBuilder = requestUnitProduction.FirstEnabledTraitOrDefault();
			if (unitBuilder == null)
				return;

			var isMegawealth = world.WorldActor.TraitOrDefault<RA2GameMode>()?.IsMegawealth == true;
			var desiredEngineers = isMegawealth ? Info.MegawealthEngineerTarget : Info.StandardEngineerTarget;
			if (desiredEngineers <= 0)
				return;

			var hasNeutralTech = false;
			foreach (var a in world.ActorsHavingTrait<Capturable>())
			{
				if (!a.IsDead && a.IsInWorld && a.Owner.NonCombatant && Info.TechBuildingTypes.Contains(a.Info.Name))
				{
					hasNeutralTech = true;
					break;
				}
			}

			if (!hasNeutralTech)
				return;

			var currentEngineers = 0;
			foreach (var a in world.ActorsHavingTrait<Captures>())
			{
				if (a.Owner == player && !a.IsDead && (a.Info.Name == Info.EngineerType || a.Info.Name == Info.YuriEngineerType))
					currentEngineers++;
			}

			var requested = (!string.IsNullOrEmpty(Info.EngineerType) ? unitBuilder.RequestedProductionCount(bot, Info.EngineerType) : 0)
				+ (!string.IsNullOrEmpty(Info.YuriEngineerType) && Info.YuriEngineerType != Info.EngineerType
					? unitBuilder.RequestedProductionCount(bot, Info.YuriEngineerType)
					: 0);
			if (currentEngineers + requested >= desiredEngineers)
				return;

			// Verify we have an active Infantry queue that can build either standard or Yuri engineers
			var queues = AIUtils.FindQueuesByCategory(player)["Infantry"];
			foreach (var q in queues)
			{
				foreach (var b in q.BuildableItems())
				{
					if ((!string.IsNullOrEmpty(Info.EngineerType) && b.Name == Info.EngineerType)
						|| (!string.IsNullOrEmpty(Info.YuriEngineerType) && b.Name == Info.YuriEngineerType))
					{
						unitBuilder.RequestUnitProduction(bot, b.Name);
						return;
					}
				}
			}
		}

		void ManageDesolatorDeployment(IBot bot)
		{
			var enemyRange = WDist.FromCells(6);
			var friendlySafeRangeSq = WDist.FromCells(4).LengthSquared;
			foreach (var tp in world.ActorsWithTrait<GrantConditionOnDeploy>())
			{
				var actor = tp.Actor;
				var deploy = tp.Trait;
				if (actor.Owner != player || actor.IsDead || !actor.IsInWorld || actor.Info.Name != "deso")
					continue;

				if (deploy.IsTraitDisabled || deploy.IsTraitPaused)
					continue;

				var enemyGroundNearby = false;
				var friendlyInfantryTooClose = false;
				var actorPos = actor.CenterPosition;

				foreach (var a in world.FindActorsInCircle(actorPos, enemyRange))
				{
					if (a == actor || a.IsDead)
						continue;

					if (!enemyGroundNearby && player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy
						&& a.Info.HasTraitInfo<MobileInfo>() && !a.Info.HasTraitInfo<AircraftInfo>())
					{
						enemyGroundNearby = true;
					}
					else if (!friendlyInfantryTooClose && a.Owner.IsAlliedWith(player)
						&& (a.CenterPosition - actorPos).HorizontalLengthSquared <= friendlySafeRangeSq
						&& a.GetEnabledTargetTypes().Contains("Infantry"))
					{
						friendlyInfantryTooClose = true;
					}

					if (enemyGroundNearby && friendlyInfantryTooClose)
						break;
				}

				if (deploy.DeployState == DeployState.Undeployed && enemyGroundNearby && !friendlyInfantryTooClose)
					bot.QueueOrder(new Order("GrantConditionOnDeploy", actor, false) { SuppressVisualFeedback = true });
				else if (deploy.DeployState == DeployState.Deployed && (!enemyGroundNearby || friendlyInfantryTooClose))
					bot.QueueOrder(new Order("GrantConditionOnDeploy", actor, false) { SuppressVisualFeedback = true });
			}
		}

		void ManageGIDeployment(IBot bot)
		{
			var center = baseCenter != CPos.Zero ? baseCenter : player.HomeLocation;
			var basePos = world.Map.CenterOfCell(center);
			var baseRangeSq = WDist.FromCells(16).LengthSquared;
			var enemyRange = WDist.FromCells(6);

			foreach (var tp in world.ActorsWithTrait<GrantConditionOnDeploy>())
			{
				var actor = tp.Actor;
				var deploy = tp.Trait;
				if (actor.Owner != player || actor.IsDead || !actor.IsInWorld || actor.Info.Name != "e1")
					continue;

				if (deploy.IsTraitDisabled || deploy.IsTraitPaused)
					continue;

				var nearBase = (actor.CenterPosition - basePos).HorizontalLengthSquared <= baseRangeSq;
				var enemyInRange = false;
				foreach (var a in world.FindActorsInCircle(actor.CenterPosition, enemyRange))
				{
					if (!a.IsDead && player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy
						&& a.Info.HasTraitInfo<ITargetableInfo>() && !a.Info.HasTraitInfo<AircraftInfo>())
					{
						enemyInRange = true;
						break;
					}
				}

				if (deploy.DeployState == DeployState.Undeployed && nearBase && actor.IsIdle && enemyInRange)
					bot.QueueOrder(new Order("GrantConditionOnDeploy", actor, false) { SuppressVisualFeedback = true });
				else if (deploy.DeployState == DeployState.Deployed && !enemyInRange)
					bot.QueueOrder(new Order("GrantConditionOnDeploy", actor, false) { SuppressVisualFeedback = true });
			}
		}

		void RequestSubFactionUnique(IBot bot)
		{
			if (!SubFactionUniqueUnits.TryGetValue(player.Faction.InternalName, out var uniqueActor))
				return;

			var unitBuilder = requestUnitProduction.FirstEnabledTraitOrDefault();
			if (unitBuilder == null || unitBuilder.RequestedProductionCount(bot, uniqueActor) > 0)
				return;

			var queues = AIUtils.FindQueuesByCategory(player);
			foreach (var group in queues)
			{
				foreach (var q in group)
				{
					if (q.BuildableItems().Any(b => b.Name == uniqueActor))
					{
						unitBuilder.RequestUnitProduction(bot, uniqueActor);
						return;
					}
				}
			}
		}
	}
}
