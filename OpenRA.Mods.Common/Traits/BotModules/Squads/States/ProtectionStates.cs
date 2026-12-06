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
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits.BotModules.Squads
{
	sealed class UnitsForProtectionIdleState : GroundStateBase, IState
	{
		public void Activate(Squad owner) { }
		public void Tick(Squad owner) { owner.FuzzyStateMachine.ChangeState(owner, new UnitsForProtectionAttackState()); }
		public void Deactivate(Squad owner) { }
	}

	sealed class UnitsForProtectionAttackState : GroundStateBase, IState
	{
		public const int BackoffTicks = 4;
		internal int Backoff = BackoffTicks;

		public void Activate(Squad owner) { }

		public void Tick(Squad owner)
		{
			if (!owner.IsValid)
				return;

			var leader = Leader(owner);
			if (!IsTargetValidForSquad(owner))
			{
				var radius = WDist.FromCells(owner.SquadManager.Info.ProtectionScanRadius);
				var target = owner.SquadManager.FindClosestEnemy(leader, radius);
				if (target.Actor == null)
				{
					// Check one representative per distinct unit type (e.g. an AA unit in a mixed ground squad).
					CheckedTypesBuffer.Clear();
					CheckedTypesBuffer.Add(leader.Info.Name);
					foreach (var unit in owner.Units)
					{
						if (!CheckedTypesBuffer.Add(unit.Info.Name))
							continue;

						target = owner.SquadManager.FindClosestEnemy(unit, radius);
						if (target.Actor != null)
							break;
					}
				}

				owner.SetActorToTarget(target);
				if (target.Actor == null)
				{
					owner.FuzzyStateMachine.ChangeState(owner, new UnitsForProtectionFleeState());
					return;
				}
			}

			// Leash defenders back to base if the raider has fled far outside any friendly base perimeter
			// so protection squads do not get baited across the map into enemy base defenses.
			if (owner.TargetActor != null && !owner.SquadManager.IsLastStandActive)
			{
				var leashCells = Math.Max(owner.SquadManager.Info.ProtectUnitScanRadius * 2, 24);
				var leashSq = WDist.FromCells(leashCells).LengthSquared;
				var nearOwnBase = false;
				var targetPos = owner.TargetActor.CenterPosition;
				foreach (var b in owner.World.ActorsHavingTrait<Building>())
				{
					if (b.Owner == owner.Bot.Player && !b.IsDead && b.IsInWorld
						&& (b.CenterPosition - targetPos).HorizontalLengthSquared <= leashSq)
					{
						nearOwnBase = true;
						break;
					}
				}

				if (!nearOwnBase)
				{
					owner.FuzzyStateMachine.ChangeState(owner, new UnitsForProtectionFleeState());
					return;
				}
			}

			// Focus-fire high-priority base raiders (air bombers, siege units, commandos, engineers, heavy armor)
			// when defenders are already within close interception distance; otherwise AttackMove toward the breach.
			var focusRangeSq = WDist.FromCells(owner.SquadManager.Info.ProtectionScanRadius + 4).LengthSquared;
			var focusRaider = owner.TargetActor != null
				&& owner.Target.Type == TargetType.Actor
				&& (owner.TargetActor.CenterPosition - leader.CenterPosition).HorizontalLengthSquared <= focusRangeSq
				&& (owner.TargetActor.Info.HasTraitInfo<AircraftInfo>()
					|| owner.TargetActor.Info.HasTraitInfo<AttackBaseInfo>()
					|| owner.TargetActor.Info.HasTraitInfo<CapturesInfo>());

			OrderUnitsBuffer.Clear();
			SupportAdvanceBuffer.Clear();
			foreach (var a in owner.Units)
			{
				if (BusyAttack(a) || IsExecutingDedicatedTask(a))
					continue;

				if (focusRaider && CanAttackTarget(a, owner.TargetActor))
					OrderUnitsBuffer.Add(a);
				else
					SupportAdvanceBuffer.Add(a);
			}

			if (OrderUnitsBuffer.Count > 0)
				owner.Bot.QueueOrder(new Order("Attack", null, owner.Target, false, groupedActors: OrderUnitsBuffer.ToArray()));

			if (SupportAdvanceBuffer.Count > 0)
				owner.Bot.QueueOrder(new Order("AttackMove", null, owner.Target, false, groupedActors: SupportAdvanceBuffer.ToArray()));

			if (!owner.IsTargetVisible)
			{
				if (Backoff < 0)
				{
					owner.FuzzyStateMachine.ChangeState(owner, new UnitsForProtectionFleeState());
					Backoff = BackoffTicks;
					return;
				}

				Backoff--;
			}
			else
			{
				Backoff = BackoffTicks;
			}
		}

		public void Deactivate(Squad owner) { }
	}

	sealed class UnitsForProtectionFleeState : GroundStateBase, IState
	{
		public void Activate(Squad owner) { }

		public void Tick(Squad owner)
		{
			if (!owner.IsValid)
				return;

			var rallyCell = owner.SquadManager.GetRandomBaseCenter();
			if (rallyCell != CPos.Zero)
			{
				OrderUnitsBuffer.Clear();
				foreach (var a in owner.Units)
					if (!IsExecutingDedicatedTask(a))
						OrderUnitsBuffer.Add(a);

				if (OrderUnitsBuffer.Count > 0)
					owner.Bot.QueueOrder(new Order("AttackMove", null, Target.FromCell(owner.World, rallyCell), false, groupedActors: OrderUnitsBuffer.ToArray()));
			}
			else
				GoToRandomOwnBuilding(owner);

			owner.FuzzyStateMachine.ChangeState(owner, new UnitsForProtectionIdleState());
		}

		public void Deactivate(Squad owner) { owner.SquadManager.UnregisterSquad(owner); }
	}
}
