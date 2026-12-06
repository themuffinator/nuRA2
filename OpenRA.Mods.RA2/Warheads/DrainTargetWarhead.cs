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
using OpenRA.GameRules;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Traits;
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

		[Desc("Target types identifying base defenses and support structures disabled when drained.")]
		public readonly BitSet<TargetableType> DefenseTargetTypes = new("Defense", "DrainDisable");

		public override void DoImpact(in Target target, WarheadArgs args)
		{
			var firedBy = args.SourceActor;
			if (firedBy == null || firedBy.Disposed)
				return;

			// LaserZap impacts with Target.FromPos(...) (Terrain); fall back to args.WeaponTarget to recover the targeted structure.
			var victim = target.Type == TargetType.Actor
				? target.Actor
				: (args.WeaponTarget.Type == TargetType.Actor ? args.WeaponTarget.Actor : null);
			if (victim == null || victim.IsDead || victim.Disposed || !victim.IsInWorld || !IsValidAgainst(victim, firedBy))
				return;

			if (target.Type == TargetType.Terrain && (victim.CenterPosition - target.CenterPosition).HorizontalLengthSquared > 4096L * 4096L)
				return;

			if (firedBy.Owner.RelationshipWith(victim.Owner) == PlayerRelationship.Ally)
				return;

			var temporal = victim.TraitOrDefault<TemporalErasable>();
			if (temporal != null && temporal.IsFrozen)
				return;

			var probe = new Damage(1);
			foreach (var mod in victim.TraitsImplementing<IDamageModifier>())
				if (mod.GetDamageModifier(firedBy, probe) <= 0)
					return;

			if (FloatingDiscDrain.IsBeingDrainedByOther(victim.World, firedBy, victim))
				return;

			// Delegate to continuous FloatingDiscDrain link when present so the Disc maintains a persistent beam,
			// instant blackout/disable revocation on departure, and exact 30-tick cash drain without double-stealing.
			var discDrain = firedBy.TraitOrDefault<FloatingDiscDrain>();
			if (discDrain != null && !discDrain.IsTraitDisabled)
			{
				discDrain.BeginOrRefreshDrain(firedBy, victim);
				return;
			}

			var targetTypes = victim.GetEnabledTargetTypes();

			// 1. Drain power plant -> sustain blackout on victim's power grid (even when Power trait is already disabled by outage)
			if (PowerOutageDuration > 0)
			{
				var isPowerPlant = false;
				foreach (var p in victim.TraitsImplementing<Power>())
				{
					if (p.Info.Amount > 0)
					{
						isPowerPlant = true;
						break;
					}
				}

				if (isPowerPlant)
				{
					var powerManager = victim.Owner.PlayerActor.TraitOrDefault<PowerManager>();
					if (powerManager != null && PowerOutageDuration > powerManager.PowerOutageRemainingTicks)
						powerManager.TriggerPowerOutage(PowerOutageDuration);
				}
			}

			// 2. Drain refinery -> steal credits from victim to attacker
			if (CashDrainAmount > 0 && targetTypes.Overlaps(CashDrainTargetTypes))
			{
				var victimResources = victim.Owner.PlayerActor.TraitOrDefault<PlayerResources>();
				var attackerResources = firedBy.Owner.PlayerActor.TraitOrDefault<PlayerResources>();
				if (victimResources != null && attackerResources != null)
				{
					var available = (long)victimResources.Cash + victimResources.Resources;
					var stolen = (int)Math.Min(CashDrainAmount, Math.Max(0L, available));
					if (stolen > 0 && victimResources.TakeCash(stolen))
						attackerResources.GiveCash(stolen);
				}
			}

			// 3. Drain base defense -> temporarily disable its weapons
			if (!string.IsNullOrEmpty(DefenseDisableCondition) && targetTypes.Overlaps(DefenseTargetTypes))
			{
				foreach (var ext in victim.TraitsImplementing<ExternalCondition>())
				{
					if (ext.Info.Condition == DefenseDisableCondition && ext.CanGrantCondition(firedBy))
					{
						ext.GrantCondition(victim, firedBy, DefenseDisableDuration);
						break;
					}
				}
			}
		}
	}
}
