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
using System.Collections.Generic;
using System.Linq;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Manages AI repairing base buildings.")]
	public class BuildingRepairBotModuleInfo : ConditionalTraitInfo
	{
		[Desc($"A delay (in ticks) of repair all actors with {nameof(RepairableBuilding)} periodically. Set it to -1 to disable it.")]
		public readonly int RepairAllBuildingsCoolDown = 107;

		[Desc("Minimum cash+resources required before starting periodic building repairs.")]
		public readonly int MinimumCashToRepair = 0;

		[Desc("Cash+resources threshold below which periodic building repairs are capped to the highest-value structures first.")]
		public readonly int LowCashThreshold = 1500;

		[Desc("Maximum simultaneous buildings being repaired when below LowCashThreshold.")]
		public readonly int LowCashMaxConcurrentRepairs = 2;

		public override object Create(ActorInitializer init) { return new BuildingRepairBotModule(init.Self, this); }
	}

	public class BuildingRepairBotModule : ConditionalTrait<BuildingRepairBotModuleInfo>, IBotTick, IBotRespondToAttack
	{
		readonly List<(Actor Actor, int Value)> damagedBuildings = [];
		IBotRequestPauseBaseBuilding[] pauseBaseBuilding;
		PlayerResources playerResources;
		int prevTicks = 0;
		int scanTicks;

		public BuildingRepairBotModule(Actor self, BuildingRepairBotModuleInfo info)
			: base(info)
		{
			if (info.RepairAllBuildingsCoolDown > 0)
				scanTicks = self.World.LocalRandom.Next(1, info.RepairAllBuildingsCoolDown + 1);
		}

		protected override void Created(Actor self)
		{
			pauseBaseBuilding = self.Owner.PlayerActor.TraitsImplementing<IBotRequestPauseBaseBuilding>().ToArray();
			playerResources = self.Owner.PlayerActor.TraitOrDefault<PlayerResources>();
			base.Created(self);
		}

		bool IsRepairPaused()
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
			if (Info.RepairAllBuildingsCoolDown < 0 || bot.Player.WinState != WinState.Undefined || IsRepairPaused())
				return;

			if (--scanTicks > 0)
				return;

			scanTicks = Math.Max(1, Info.RepairAllBuildingsCoolDown);
			RepairAllDamagedBuildings(bot);
		}

		void RepairAllDamagedBuildings(IBot bot)
		{
			var worldTick = bot.Player.World.WorldTick;
			if (prevTicks + Info.RepairAllBuildingsCoolDown >= worldTick)
				return;

			var cash = playerResources?.GetCashAndResources() ?? int.MaxValue;
			if (cash <= Info.MinimumCashToRepair)
				return;

			prevTicks = worldTick;
			damagedBuildings.Clear();
			var activeRepairs = 0;

			foreach (var tp in bot.Player.World.ActorsWithTrait<RepairableBuilding>())
			{
				var actor = tp.Actor;
				if (actor.Owner != bot.Player || actor.IsDead || !actor.IsInWorld || tp.Trait.IsTraitDisabled)
					continue;

				if (tp.Trait.RepairActive)
				{
					activeRepairs++;
					continue;
				}

				var health = actor.TraitOrDefault<Health>();
				if (health == null || health.DamageState <= DamageState.Undamaged || health.DamageState == DamageState.Dead)
					continue;

				var value = actor.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 0;
				if (actor.Info.HasTraitInfo<BaseBuildingInfo>() || actor.Info.HasTraitInfo<SupportPowerInfo>())
					value += 5000;
				else if (actor.Info.HasTraitInfo<ProductionInfo>() || actor.Info.HasTraitInfo<RefineryInfo>())
					value += 2000;

				damagedBuildings.Add((actor, value));
			}

			if (damagedBuildings.Count == 0)
				return;

			var maxToStart = damagedBuildings.Count;
			if (cash < Info.LowCashThreshold && Info.LowCashMaxConcurrentRepairs > 0)
			{
				maxToStart = Math.Min(maxToStart, Math.Max(0, Info.LowCashMaxConcurrentRepairs - activeRepairs));
				if (maxToStart <= 0)
					return;
			}

			damagedBuildings.Sort((a, b) => b.Value.CompareTo(a.Value));
			for (var i = 0; i < maxToStart; i++)
				bot.QueueOrder(new Order("RepairBuilding", bot.Player.PlayerActor, Target.FromActor(damagedBuildings[i].Actor), false));
		}

		void IBotRespondToAttack.RespondToAttack(IBot bot, Actor self, AttackInfo e)
		{
			if (bot.Player.WinState != WinState.Undefined || IsRepairPaused())
				return;

			// Check all buildings for repair periodically.
			// We add a RepairAllCoolDown >= 0 for d2k bots to disable it.
			if (Info.RepairAllBuildingsCoolDown >= 0 && prevTicks + Info.RepairAllBuildingsCoolDown < bot.Player.World.WorldTick)
			{
				RepairAllDamagedBuildings(bot);
				return;
			}

			// Check if the attacked building needs repair.
			// HACK: We don't want D2k bots to repair all their buildings on placement
			// where half their HP is removed via neutral terrain damage.
			// TODO: Implement concrete placement for D2k bots and remove this hack on players relationship check.
			if (self.IsDead || !self.IsInWorld || (e.Attacker != null && self.Owner.RelationshipWith(e.Attacker.Owner) == PlayerRelationship.Neutral))
				return;

			if (playerResources != null && playerResources.GetCashAndResources() <= Info.MinimumCashToRepair)
				return;

			var rb = self.TraitOrDefault<RepairableBuilding>();
			if (rb != null && !rb.IsTraitDisabled && e.DamageState > DamageState.Light && e.PreviousDamageState <= DamageState.Light && !rb.RepairActive)
			{
				AIUtils.BotDebug("{0} noticed damage {1} {2}->{3}, repairing.",
					self.Owner, self, e.PreviousDamageState, e.DamageState);
				bot.QueueOrder(new Order("RepairBuilding", self.Owner.PlayerActor, Target.FromActor(self), false));
			}
		}
	}
}
