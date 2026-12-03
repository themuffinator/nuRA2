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
using OpenRA.Mods.Common.Activities;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits.BotModules.Squads
{
	abstract class StateBase
	{
		static readonly BitSet<TargetableType> StructureTargetType = new("Structure");
		static readonly BitSet<TargetableType> GroundTargetType = new("Ground");

		protected static void GoToRandomOwnBuilding(Squad squad)
		{
			var loc = RandomBuildingLocation(squad);
			foreach (var a in squad.Units)
				if (!IsExecutingDedicatedTask(a))
					squad.Bot.QueueOrder(new Order("Move", a, Target.FromCell(squad.World, loc), false));
		}

		protected static CPos RandomBuildingLocation(Squad squad)
		{
			var location = squad.SquadManager.GetRandomBaseCenter();
			var buildings = squad.World.ActorsHavingTrait<Building>()
				.Where(a => a.Owner == squad.Bot.Player).ToList();
			if (buildings.Count > 0)
				location = buildings.Random(squad.Random).Location;

			return location;
		}

		internal static bool IsExecutingDedicatedTask(Actor a)
		{
			if (a.Info.HasTraitInfo<AircraftInfo>())
			{
				var deploy = a.TraitOrDefault<GrantConditionOnDeploy>();
				if (deploy != null && deploy.DeployState is DeployState.Deploying or DeployState.Deployed)
					return true;
			}

			if (a.IsIdle)
				return false;

			var activity = a.CurrentActivity;
			while (activity != null)
			{
				if (activity is RideTransport || activity is CaptureActor || activity is MoveToDock || activity is Resupply)
					return true;

				// Preserve allied-support tasks such as Repair IFV field repairs and Tesla Trooper coil charging.
				if (activity is Attack attack && attack.CurrentTarget.Type == TargetType.Actor
					&& attack.CurrentTarget.Actor != null && !attack.CurrentTarget.Actor.IsDead
					&& a.Owner.IsAlliedWith(attack.CurrentTarget.Actor.Owner))
					return true;

				var name = activity.GetType().Name;
				if (name is "EnterGarrison" or "EnterGrinder" or "Infiltrate")
					return true;

				activity = activity.NextActivity;
			}

			return false;
		}

		internal static bool CanAttackStructures(Actor a)
		{
			if (!a.Info.HasTraitInfo<AttackBaseInfo>())
				return false;

			foreach (var arm in a.TraitsImplementing<Armament>())
			{
				if (arm.IsTraitDisabled)
					continue;

				if (arm.Weapon.IsValidTarget(StructureTargetType))
					return true;
			}

			return false;
		}

		protected static bool CanAttackGeneralGround(Actor a)
		{
			if (!a.Info.HasTraitInfo<AttackBaseInfo>())
				return false;

			foreach (var arm in a.TraitsImplementing<Armament>())
			{
				if (arm.IsTraitDisabled)
					continue;

				if (arm.Weapon.IsValidTarget(GroundTargetType))
					return true;
			}

			return false;
		}

		protected static bool BusyAttack(Actor a)
		{
			if (a.IsIdle)
				return false;

			var activity = a.CurrentActivity;
			if (activity.ActivitiesImplementing<Attack>().Any() || activity.ActivitiesImplementing<FlyAttack>().Any())
				return true;

			if (a.TraitsImplementing<AttackBase>().Any(ab => ab.IsAiming))
				return true;

			var next = activity.NextActivity;
			if (next == null)
				return false;

			return next.ActivitiesImplementing<Attack>().Any() || next.ActivitiesImplementing<FlyAttack>().Any();
		}

		protected static bool CanAttackTarget(Actor a, Actor target)
		{
			if (!a.Info.HasTraitInfo<AttackBaseInfo>())
				return false;

			var targetTypes = target.GetEnabledTargetTypes();
			if (targetTypes.IsEmpty)
				return false;

			var arms = a.TraitsImplementing<Armament>();
			foreach (var arm in arms)
			{
				if (arm.IsTraitDisabled)
					continue;

				if (arm.Weapon.IsValidTarget(targetTypes))
					return true;
			}

			return false;
		}

		protected virtual bool ShouldFlee(Squad squad, Func<IReadOnlyCollection<Actor>, bool> flee)
		{
			if (!squad.IsValid || squad.SquadManager.IsLastStandActive)
				return false;

			var dangerRadius = squad.SquadManager.Info.DangerScanRadius;
			var enemyAroundUnit = new List<Actor>();
			foreach (var u in squad.World.FindActorsInCircle(squad.CenterPosition(), WDist.FromCells(dangerRadius)))
			{
				// If there are any own buildings within the DangerRadius, don't flee.
				if (u.Owner == squad.Bot.Player && u.Info.HasTraitInfo<BuildingInfo>())
					return false;

				if (!squad.SquadManager.IsPreferredEnemyUnit(u) || !u.Info.HasTraitInfo<AttackBaseInfo>())
					continue;

				foreach (var su in squad.Units)
				{
					if (CanAttackTarget(u, su))
					{
						enemyAroundUnit.Add(u);
						break;
					}
				}
			}

			if (enemyAroundUnit.Count == 0)
				return false;

			return flee(enemyAroundUnit);
		}

		protected static bool IsRearming(Actor a)
		{
			return !a.IsIdle && (a.CurrentActivity.ActivitiesImplementing<Resupply>().Any() || a.CurrentActivity.ActivitiesImplementing<ReturnToBase>().Any());
		}

		protected static bool FullAmmo(IEnumerable<AmmoPool> ammoPools)
		{
			foreach (var ap in ammoPools)
				if (!ap.HasFullAmmo)
					return false;

			return true;
		}

		protected static bool HasAmmo(IEnumerable<AmmoPool> ammoPools)
		{
			foreach (var ap in ammoPools)
				if (!ap.HasAmmo)
					return false;

			return true;
		}

		protected static bool ReloadsAutomatically(IEnumerable<AmmoPool> ammoPools, Rearmable rearmable)
		{
			if (rearmable == null)
				return true;

			foreach (var ap in ammoPools)
				if (rearmable.Info.AmmoPools.Contains(ap.Info.Name))
					return false;

			return true;
		}
	}
}
