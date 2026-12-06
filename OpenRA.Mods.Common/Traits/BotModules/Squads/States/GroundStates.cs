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
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits.BotModules.Squads
{
	abstract class GroundStateBase : StateBase
	{
		Actor leader;
		protected readonly HashSet<string> CheckedTypesBuffer = [];
		protected readonly List<Actor> OrderUnitsBuffer = [];
		protected readonly List<Actor> SupportAdvanceBuffer = [];
		readonly List<Actor> leaderCandidatesBuffer = [];
		readonly List<Actor> leaderFilteredBuffer = [];
		protected readonly List<Actor> EnemyScanBuffer = [];
		protected readonly HashSet<Actor> OwnNearbySetBuffer = [];

		/// <summary>
		/// Elects a unit to lead the squad, other units in the squad will regroup to the leader if they start to spread out.
		/// The leader remains the same unless a new one is forced or the leader is no longer part of the squad.
		/// </summary>
		protected Actor Leader(Squad owner)
		{
			if (leader == null || !owner.Units.Contains(leader))
				leader = NewLeader(owner);
			return leader;
		}

		Actor NewLeader(Squad owner)
		{
			leaderCandidatesBuffer.Clear();
			var leastCommonDenominator = int.MaxValue;

			// Identify the Locomotor with the most restrictive passable terrain list. For squads with mixed
			// locomotors, we hope to choose the most restrictive option. This means we won't nominate a leader who has
			// more options. This avoids situations where we would nominate a hovercraft as the leader and tanks would
			// fail to follow it because they can't go over water.
			foreach (var a in owner.Units)
			{
				var mobile = a.TraitOrDefault<Mobile>();
				if (mobile == null)
					continue;

				var speedCount = mobile.Locomotor.Info.TerrainSpeeds.Count;
				if (speedCount < leastCommonDenominator)
				{
					leastCommonDenominator = speedCount;
					leaderCandidatesBuffer.Clear();
					leaderCandidatesBuffer.Add(a);
				}
				else if (speedCount == leastCommonDenominator)
					leaderCandidatesBuffer.Add(a);
			}

			if (leaderCandidatesBuffer.Count == 0)
				leaderCandidatesBuffer.AddRange(owner.Units);

			// Prefer general-purpose combatants that can engage structures/ground targets so specialist units
			// (Aegis cruisers, attack dogs, snipers, terror drones, tank destroyers, mind controllers) do not
			// hijack squad leadership and abort assaults when their narrow target class is absent.
			leaderFilteredBuffer.Clear();
			for (var i = 0; i < leaderCandidatesBuffer.Count; i++)
				if (CanAttackStructures(leaderCandidatesBuffer[i]))
					leaderFilteredBuffer.Add(leaderCandidatesBuffer[i]);

			if (leaderFilteredBuffer.Count == 0)
			{
				for (var i = 0; i < leaderCandidatesBuffer.Count; i++)
					if (CanAttackGeneralGround(leaderCandidatesBuffer[i]))
						leaderFilteredBuffer.Add(leaderCandidatesBuffer[i]);
			}

			var pool = leaderFilteredBuffer.Count > 0 ? leaderFilteredBuffer : leaderCandidatesBuffer;

			// Choosing a unit in the center reduces the need for an immediate regroup.
			long sumX = 0;
			long sumY = 0;
			long sumZ = 0;
			for (var i = 0; i < pool.Count; i++)
			{
				var p = pool[i].CenterPosition;
				sumX += p.X;
				sumY += p.Y;
				sumZ += p.Z;
			}

			var centerPosition = new WPos((int)(sumX / pool.Count), (int)(sumY / pool.Count), (int)(sumZ / pool.Count));
			var best = pool[0];
			var bestDistSq = (best.CenterPosition - centerPosition).LengthSquared;
			for (var i = 1; i < pool.Count; i++)
			{
				var candidate = pool[i];
				var distSq = (candidate.CenterPosition - centerPosition).LengthSquared;
				if (distSq < bestDistSq)
				{
					bestDistSq = distSq;
					best = candidate;
				}
			}

			return best;
		}

		protected virtual bool ShouldFlee(Squad owner)
		{
			return ShouldFlee(owner, enemies => !AttackOrFleeFuzzy.Default.CanAttack(owner.Units, enemies));
		}

		protected (Actor Actor, WVec Offset) NewLeaderAndFindClosestEnemy(Squad owner)
		{
			leader = null; // Force a new leader to be elected, useful if we are targeting a new enemy.
			var currentLeader = Leader(owner);
			var target = owner.SquadManager.FindClosestEnemy(currentLeader);
			if (target.Actor != null)
				return target;

			// Fallback for mixed squads: check one representative of each other unit type before giving up.
			CheckedTypesBuffer.Clear();
			CheckedTypesBuffer.Add(currentLeader.Info.Name);
			foreach (var unit in owner.Units)
			{
				if (!CheckedTypesBuffer.Add(unit.Info.Name))
					continue;

				target = owner.SquadManager.FindClosestEnemy(unit);
				if (target.Actor != null)
					return target;
			}

			return default;
		}

		protected bool IsTargetValidForSquad(Squad owner)
		{
			var currentLeader = Leader(owner);
			if (owner.IsTargetValid(currentLeader))
				return true;

			if (owner.TargetActor == null || owner.TargetActor.IsDead || !owner.TargetActor.IsInWorld)
				return false;

			CheckedTypesBuffer.Clear();
			CheckedTypesBuffer.Add(currentLeader.Info.Name);
			foreach (var unit in owner.Units)
			{
				if (!CheckedTypesBuffer.Add(unit.Info.Name))
					continue;

				if (owner.IsTargetValid(unit))
					return true;
			}

			return false;
		}

		protected static bool AnyUnitBusyAttacking(Squad owner)
		{
			foreach (var unit in owner.Units)
			{
				if (BusyAttack(unit))
					return true;
			}

			return false;
		}

		protected void PopulateEnemies(Squad owner, IEnumerable<Actor> actors, List<Actor> destination)
		{
			owner.SquadManager.PopulateEnemies(actors, Leader(owner), destination);
		}

		protected static Actor ClosestToEnemy(Squad owner)
		{
			return SquadManagerBotModule.ClosestTo(owner.Units, owner.TargetActor);
		}
	}

	sealed class GroundUnitsIdleState : GroundStateBase, IState
	{
		public void Activate(Squad owner) { }

		public void Tick(Squad owner)
		{
			if (!owner.IsValid)
				return;

			if (!IsTargetValidForSquad(owner))
			{
				var closestEnemy = NewLeaderAndFindClosestEnemy(owner);
				owner.SetActorToTarget(closestEnemy);
				if (closestEnemy.Actor == null)
					return;
			}

			// Scan around TargetActor.CenterPosition (not owner.Target.CenterPosition, which can be offset
			// by max weapon range for long-range naval/artillery squads beyond IdleScanRadius).
			var scanPos = owner.TargetActor?.CenterPosition ?? owner.Target.CenterPosition;
			PopulateEnemies(owner, owner.World.FindActorsInCircle(scanPos, WDist.FromCells(owner.SquadManager.Info.IdleScanRadius)), EnemyScanBuffer);

			if (EnemyScanBuffer.Count == 0 && owner.TargetActor != null && owner.SquadManager.IsPreferredEnemyUnit(owner.TargetActor))
				EnemyScanBuffer.Add(owner.TargetActor);

			if (EnemyScanBuffer.Count == 0)
				return;

			var commitMassedSquad = owner.SquadManager.IsLastStandActive
				|| owner.Units.Count >= Math.Max(owner.SquadManager.Info.SquadSize * 2, 12);
			if (commitMassedSquad || AttackOrFleeFuzzy.Default.CanAttack(owner.Units, EnemyScanBuffer))
			{
				OrderUnitsBuffer.Clear();
				foreach (var a in owner.Units)
					if (!IsExecutingDedicatedTask(a))
						OrderUnitsBuffer.Add(a);

				if (OrderUnitsBuffer.Count > 0)
					owner.Bot.QueueOrder(new Order("AttackMove", null, owner.Target, false, groupedActors: OrderUnitsBuffer.ToArray()));

				// We have gathered sufficient units. Attack the nearest enemy unit.
				owner.FuzzyStateMachine.ChangeState(owner, new GroundUnitsAttackMoveState());
			}
			else
				owner.FuzzyStateMachine.ChangeState(owner, new GroundUnitsFleeState());
		}

		public void Deactivate(Squad owner) { }
	}

	sealed class GroundUnitsAttackMoveState : GroundStateBase, IState
	{
		int lastUpdatedTick;
		CPos? lastLeaderLocation;
		Actor lastTarget;
		int consecutiveRegroupStops;

		public void Activate(Squad owner)
		{
			lastUpdatedTick = owner.World.WorldTick;
			consecutiveRegroupStops = 0;
		}

		public void Tick(Squad owner)
		{
			if (!owner.IsValid)
				return;

			if (!IsTargetValidForSquad(owner))
			{
				var closestEnemy = NewLeaderAndFindClosestEnemy(owner);
				owner.SetActorToTarget(closestEnemy);
				if (closestEnemy.Actor == null)
				{
					owner.FuzzyStateMachine.ChangeState(owner, new GroundUnitsFleeState());
					return;
				}
			}

			var leader = Leader(owner);
			if (leader.Location != lastLeaderLocation || owner.TargetActor != lastTarget || AnyUnitBusyAttacking(owner))
			{
				lastLeaderLocation = leader.Location;
				lastTarget = owner.TargetActor;
				lastUpdatedTick = owner.World.WorldTick;
			}

			// HACK: Drop back to the idle state if we haven't moved or fought in ~4 seconds
			// This works around the squad being stuck trying to attack-move to a location
			// that they cannot path to, generating expensive pathfinding calls each tick.
			if (owner.World.WorldTick > lastUpdatedTick + 100)
			{
				owner.FuzzyStateMachine.ChangeState(owner, new GroundUnitsIdleState());
				return;
			}

			var regroupCells = Math.Max(5, owner.Units.Count / 2);
			OwnNearbySetBuffer.Clear();
			foreach (var a in owner.World.FindActorsInCircle(leader.CenterPosition, WDist.FromCells(regroupCells)))
				if (owner.Units.Contains(a))
					OwnNearbySetBuffer.Add(a);

			// Only pause the leader to regroup if a significant share of the squad is lagging behind,
			// and cap consecutive stops so a single trapped straggler never freezes an entire army.
			if (OwnNearbySetBuffer.Count * 3 < owner.Units.Count * 2 && consecutiveRegroupStops < 2)
			{
				consecutiveRegroupStops++;
				if (!BusyAttack(leader) && !IsExecutingDedicatedTask(leader))
					owner.Bot.QueueOrder(new Order("Stop", leader, false));

				OrderUnitsBuffer.Clear();
				foreach (var a in owner.Units)
					if (!OwnNearbySetBuffer.Contains(a) && !BusyAttack(a) && !IsExecutingDedicatedTask(a))
						OrderUnitsBuffer.Add(a);

				if (OrderUnitsBuffer.Count > 0)
					owner.Bot.QueueOrder(new Order("AttackMove", null, Target.FromCell(owner.World, leader.Location), false, groupedActors: OrderUnitsBuffer.ToArray()));
			}
			else
			{
				consecutiveRegroupStops = 0;
				var target = owner.SquadManager.FindClosestEnemy(leader, WDist.FromCells(owner.SquadManager.Info.AttackScanRadius));
				if (target.Actor != null)
				{
					owner.SetActorToTarget(target);
					owner.FuzzyStateMachine.ChangeState(owner, new GroundUnitsAttackState());
				}
				else
				{
					OrderUnitsBuffer.Clear();
					foreach (var a in owner.Units)
						if (!BusyAttack(a) && !IsExecutingDedicatedTask(a))
							OrderUnitsBuffer.Add(a);

					if (OrderUnitsBuffer.Count > 0)
						owner.Bot.QueueOrder(new Order("AttackMove", null, owner.Target, false, groupedActors: OrderUnitsBuffer.ToArray()));
				}
			}

			if (ShouldFlee(owner))
				owner.FuzzyStateMachine.ChangeState(owner, new GroundUnitsFleeState());
		}

		public void Deactivate(Squad owner) { }
	}

	sealed class GroundUnitsAttackState : GroundStateBase, IState
	{
		int lastUpdatedTick;
		CPos? lastLeaderLocation;
		Actor lastTarget;

		public void Activate(Squad owner)
		{
			lastUpdatedTick = owner.World.WorldTick;
		}

		public void Tick(Squad owner)
		{
			if (!owner.IsValid)
				return;

			if (!IsTargetValidForSquad(owner))
			{
				var closestEnemy = NewLeaderAndFindClosestEnemy(owner);
				owner.SetActorToTarget(closestEnemy);
				if (closestEnemy.Actor == null)
				{
					owner.FuzzyStateMachine.ChangeState(owner, new GroundUnitsFleeState());
					return;
				}
			}

			var leader = Leader(owner);
			if (leader.Location != lastLeaderLocation || owner.TargetActor != lastTarget || AnyUnitBusyAttacking(owner))
			{
				lastLeaderLocation = leader.Location;
				lastTarget = owner.TargetActor;
				lastUpdatedTick = owner.World.WorldTick;
			}

			// Drop back to idle only if the squad has neither moved nor attacked for ~4 seconds.
			if (owner.World.WorldTick > lastUpdatedTick + 100)
			{
				owner.FuzzyStateMachine.ChangeState(owner, new GroundUnitsIdleState());
				return;
			}

			var scanRadius = WDist.FromCells(owner.SquadManager.Info.AttackScanRadius);
			var focusRadius = WDist.FromCells(owner.SquadManager.Info.AttackScanRadius + 4);
			var scanRadiusSq = scanRadius.LengthSquared;
			var playerActor = owner.Bot.Player.PlayerActor;

			// If our current target became invulnerable mid-fight (Iron Curtain, Force Shield, Temporal Freeze),
			// immediately pivot onto a vulnerable nearby target instead of wasting fire until invulnerability wears off.
			if (owner.TargetActor != null && AIUtils.IsInvulnerableToDamage(owner.TargetActor, playerActor))
			{
				var vulnerableAlt = owner.SquadManager.FindClosestEnemy(leader, focusRadius);
				if (vulnerableAlt.Actor != null && !AIUtils.IsInvulnerableToDamage(vulnerableAlt.Actor, playerActor))
					owner.SetActorToTarget(vulnerableAlt);
			}

			// If we are attacking a non-core unarmed structure (or marching toward a distant unarmed structure)
			// and an enemy combat threat engages inside AttackScanRadius, pivot onto the combat threat.
			var currentMeta = owner.TargetActor != null ? AIUtils.GetActorMetadata(owner.TargetActor.Info) : null;
			if (owner.TargetActor != null && !currentMeta.HasWeapon)
			{
				var distantTarget = (owner.TargetActor.CenterPosition - leader.CenterPosition).HorizontalLengthSquared > scanRadiusSq;
				if (distantTarget || !currentMeta.IsCoreStructure)
				{
					var interceptor = owner.SquadManager.FindClosestEnemy(leader, scanRadius);
					if (interceptor.Actor != null && !AIUtils.IsInvulnerableToDamage(interceptor.Actor, playerActor))
					{
						var interceptorMeta = AIUtils.GetActorMetadata(interceptor.Actor.Info);
						if (interceptorMeta.HasWeapon && (distantTarget || !interceptorMeta.IsBuilding))
							owner.SetActorToTarget(interceptor);
					}
				}
			}

			var focusRangeSq = focusRadius.LengthSquared;
			var targetMeta = owner.TargetActor != null ? AIUtils.GetActorMetadata(owner.TargetActor.Info) : null;
			var focusMainTarget = owner.TargetActor != null
				&& owner.Target.Type == TargetType.Actor
				&& !AIUtils.IsInvulnerableToDamage(owner.TargetActor, playerActor)
				&& (owner.TargetActor.CenterPosition - leader.CenterPosition).HorizontalLengthSquared <= focusRangeSq
				&& (targetMeta.HasWeapon || targetMeta.IsCoreStructure || targetMeta.IsEconOrProd);

			OrderUnitsBuffer.Clear();
			SupportAdvanceBuffer.Clear();
			foreach (var a in owner.Units)
			{
				if (BusyAttack(a) || IsExecutingDedicatedTask(a))
					continue;

				if (owner.TargetActor != null && !CanAttackTarget(a, owner.TargetActor))
				{
					// Specialist unit (e.g. Aegis, Terror Drone, Sniper, Yuri) cannot attack the main target:
					// engage a nearby valid threat if present, otherwise advance with the squad via AttackMove
					// (never issue direct Attack on an untargetable main target, which would be ignored).
					var localTarget = owner.SquadManager.FindClosestEnemy(a, scanRadius);
					if (localTarget.Actor != null)
					{
						var target = localTarget.Offset == WVec.Zero
							? Target.FromActor(localTarget.Actor)
							: Target.FromPos(localTarget.Actor.CenterPosition + localTarget.Offset);
						owner.Bot.QueueOrder(new Order("AttackMove", a, target, false));
						continue;
					}

					SupportAdvanceBuffer.Add(a);
					continue;
				}

				OrderUnitsBuffer.Add(a);
			}

			if (OrderUnitsBuffer.Count > 0)
			{
				// Focus-fire high-priority enemy threats and critical structures within engagement range;
				// use AttackMove while closing from farther out so units react to ambushes en route.
				var orderName = focusMainTarget ? "Attack" : "AttackMove";
				owner.Bot.QueueOrder(new Order(orderName, null, owner.Target, false, groupedActors: OrderUnitsBuffer.ToArray()));
			}

			if (SupportAdvanceBuffer.Count > 0)
				owner.Bot.QueueOrder(new Order("AttackMove", null, owner.Target, false, groupedActors: SupportAdvanceBuffer.ToArray()));

			if (ShouldFlee(owner))
				owner.FuzzyStateMachine.ChangeState(owner, new GroundUnitsFleeState());
		}

		public void Deactivate(Squad owner) { }
	}

	sealed class GroundUnitsFleeState : GroundStateBase, IState
	{
		public void Activate(Squad owner) { }

		public void Tick(Squad owner)
		{
			if (!owner.IsValid)
				return;

			GoToRandomOwnBuilding(owner);
			owner.FuzzyStateMachine.ChangeState(owner, new GroundUnitsIdleState());
		}

		public void Deactivate(Squad owner) { owner.SquadManager.UnregisterSquad(owner); }
	}
}
