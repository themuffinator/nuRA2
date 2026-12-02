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

using System.Linq;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Warheads
{
	[Desc("Yuri Floating Disc drain warhead: steals cash from enemy refineries,",
		"triggers power outage on enemy power plants, and temporarily disables enemy base defenses.")]
	public sealed class DrainTargetWarhead : Warhead
	{
		[Desc("Credits stolen per pulse when draining an enemy refinery.")]
		public readonly int CashDrainAmount = 30;

		[Desc("Power outage duration in ticks triggered when draining an enemy power plant.")]
		public readonly int PowerOutageDuration = 120;

		[Desc("External condition granted to temporarily disable enemy base defenses.")]
		public readonly string DefenseDisableCondition = "disk-disabled";

		[Desc("Duration in ticks that an enemy base defense stays disabled per drain pulse.")]
		public readonly int DefenseDisableDuration = 80;

		[Desc("Target types identifying structures whose owner loses cash when drained.")]
		public readonly BitSet<TargetableType> CashDrainTargetTypes = new("Refinery", "DrainCash");

		[Desc("Target types identifying base defenses disabled when drained.")]
		public readonly BitSet<TargetableType> DefenseTargetTypes = new("Defense");

		public override void DoImpact(in Target target, WarheadArgs args)
		{
			var firedBy = args.SourceActor;
			if (firedBy == null || firedBy.Disposed || target.Type != TargetType.Actor || target.Actor == null)
				return;

			var victim = target.Actor;
			if (victim.IsDead || victim.Disposed || !IsValidAgainst(victim, firedBy))
				return;

			if (firedBy.Owner.RelationshipWith(victim.Owner) == PlayerRelationship.Ally)
				return;

			var targetTypes = victim.GetEnabledTargetTypes();

			// 1. Drain power plant -> blackout victim's power grid
			var powerTraits = victim.TraitsImplementing<Power>();
			if (powerTraits.Any(p => !p.IsTraitDisabled && p.Info.Amount > 0))
			{
				var powerManager = victim.Owner.PlayerActor.TraitOrDefault<PowerManager>();
				powerManager?.TriggerPowerOutage(PowerOutageDuration);
			}

			// 2. Drain refinery -> steal credits from victim to attacker
			if (CashDrainAmount > 0 && targetTypes.Overlaps(CashDrainTargetTypes))
			{
				var victimResources = victim.Owner.PlayerActor.TraitOrDefault<PlayerResources>();
				var attackerResources = firedBy.Owner.PlayerActor.TraitOrDefault<PlayerResources>();
				if (victimResources != null && attackerResources != null)
				{
					var available = victimResources.Cash + victimResources.Resources;
					var stolen = System.Math.Min(CashDrainAmount, available);
					if (stolen > 0 && victimResources.TakeCash(stolen))
						attackerResources.GiveCash(stolen);
				}
			}

			// 3. Drain base defense -> temporarily disable its weapons
			if (!string.IsNullOrEmpty(DefenseDisableCondition) && targetTypes.Overlaps(DefenseTargetTypes))
			{
				var ext = victim.TraitsImplementing<ExternalCondition>()
					.FirstOrDefault(t => t.Info.Condition == DefenseDisableCondition && t.CanGrantCondition(firedBy));
				ext?.GrantCondition(victim, firedBy, DefenseDisableDuration);
			}
		}
	}
}
