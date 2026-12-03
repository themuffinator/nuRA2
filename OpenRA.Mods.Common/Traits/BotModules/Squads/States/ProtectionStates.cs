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

using System.Collections.Generic;
using System.Linq;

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
					var checkedTypes = new HashSet<string> { leader.Info.Name };
					foreach (var unit in owner.Units)
					{
						if (!checkedTypes.Add(unit.Info.Name))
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

			var idleUnits = owner.Units.Where(a => !BusyAttack(a) && !IsExecutingDedicatedTask(a)).ToArray();
			if (idleUnits.Length > 0)
				owner.Bot.QueueOrder(new Order("AttackMove", null, owner.Target, false, groupedActors: idleUnits));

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

			GoToRandomOwnBuilding(owner);
			owner.FuzzyStateMachine.ChangeState(owner, new UnitsForProtectionIdleState());
		}

		public void Deactivate(Squad owner) { owner.SquadManager.UnregisterSquad(owner); }
	}
}
