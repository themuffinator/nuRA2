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
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits.BotModules.Squads
{
	abstract class AirStateBase : StateBase
	{
		protected const int MissileUnitMultiplier = 3;

		protected static bool IsHeavyAssaultAir(Squad owner)
		{
			// Heavy bombers without external rearm limits (e.g. RA2 Kirov Airships) press home attacks
			// rather than aborting at the sight of light AA.
			return owner.Units.Any(a =>
			{
				var health = a.TraitOrDefault<IHealth>();
				return health != null && health.MaxHP >= 1000 && a.TraitOrDefault<Rearmable>() == null;
			});
		}

		protected static int CountAntiAirUnits(Squad owner, IReadOnlyCollection<Actor> units)
		{
			if (units.Count == 0)
				return 0;

			var missileUnitsCount = 0;
			foreach (var unit in units)
			{
				if (unit == null || unit.Info.HasTraitInfo<AircraftInfo>())
					continue;

				foreach (var ab in unit.TraitsImplementing<AttackBase>())
				{
					if (ab.IsTraitDisabled || ab.IsTraitPaused)
						continue;

					foreach (var a in ab.Armaments)
					{
						if (a.Weapon.IsValidTarget(owner.SquadManager.Info.AircraftTargetType))
						{
							missileUnitsCount++;
							break;
						}
					}
				}
			}

			return missileUnitsCount;
		}

		protected static bool NearToPosSafely(Squad owner, WPos loc)
		{
			return NearToPosSafely(owner, loc, out _);
		}

		protected static bool NearToPosSafely(Squad owner, WPos loc, out Actor detectedEnemyTarget)
		{
			detectedEnemyTarget = null;
			var dangerRadius = owner.SquadManager.Info.DangerScanRadius;
			var unitsAroundPos = owner.World.FindActorsInCircle(loc, WDist.FromCells(dangerRadius))
				.Where(owner.SquadManager.IsPreferredEnemyUnit).ToList();

			if (unitsAroundPos.Count == 0)
				return true;

			if (IsHeavyAssaultAir(owner) || CountAntiAirUnits(owner, unitsAroundPos) * MissileUnitMultiplier < owner.Units.Count)
			{
				detectedEnemyTarget = unitsAroundPos.Random(owner.Random);
				return true;
			}

			return false;
		}

		// Checks the number of anti air enemies around units
		protected virtual bool ShouldFlee(Squad owner)
		{
			if (IsHeavyAssaultAir(owner))
				return false;

			return ShouldFlee(owner, enemies => CountAntiAirUnits(owner, enemies) * MissileUnitMultiplier > owner.Units.Count);
		}
	}

	sealed class AirIdleState : AirStateBase, IState
	{
		const int MaxCheckTimesPerTick = 2;
		Map map;
		int dangerRadius;
		int dangerIndiceSideLength;
		int columnCount;
		int rowCount;

		int[] airStrikeCheckIndices = null;
		int checkedIndex = 0;
		int idleScansWithoutTarget = 0;

		public void Activate(Squad owner)
		{
			map = owner.World.Map;
			dangerRadius = owner.SquadManager.Info.DangerScanRadius;
			dangerIndiceSideLength = System.Math.Max(1, dangerRadius * 141 / 100); // approx. DangerScanRadius * sqrt(2)

			columnCount = System.Math.Max(1, (map.Bounds.Width + dangerIndiceSideLength - 1) / dangerIndiceSideLength);
			rowCount = System.Math.Max(1, (map.Bounds.Height + dangerIndiceSideLength - 1) / dangerIndiceSideLength);

			airStrikeCheckIndices ??= Exts.MakeArray(columnCount * rowCount, i => i).Shuffle(owner.World.LocalRandom).ToArray();
			idleScansWithoutTarget = 0;
		}

		Actor FindDefenselessTarget(Squad owner)
		{
			var position = owner.CenterPosition();

			for (var checktime = 0; checktime <= MaxCheckTimesPerTick; checkedIndex++, checktime++)
			{
				if (checkedIndex >= airStrikeCheckIndices.Length)
					checkedIndex = 0;

				var checkIndex = airStrikeCheckIndices[checkedIndex];
				var u = System.Math.Min(map.Bounds.Right - 1,
					map.Bounds.Left + checkIndex % columnCount * dangerIndiceSideLength + dangerIndiceSideLength / 2);
				var v = System.Math.Min(map.Bounds.Bottom - 1,
					map.Bounds.Top + checkIndex / columnCount * dangerIndiceSideLength + dangerIndiceSideLength / 2);
				var pos = new MPos(u, v).ToCPos(map);

				var wpos = map.CenterOfCell(pos);

				// Skip corridors saturated with enemy anti-air unless flying heavy assault air
				if (!IsHeavyAssaultAir(owner) &&
					CountAntiAirUnits(owner, owner.World.FindActorsOnLine(position, wpos, WDist.FromCells(dangerRadius))
						.Where(owner.SquadManager.IsPreferredEnemyUnit).ToList()) * MissileUnitMultiplier
					>= owner.Units.Count)
					continue;

				if (NearToPosSafely(owner, wpos, out var detectedEnemyTarget))
				{
					if (detectedEnemyTarget == null)
						continue;

					checkedIndex = owner.World.LocalRandom.Next(airStrikeCheckIndices.Length);
					return detectedEnemyTarget;
				}
			}

			return null;
		}

		public void Tick(Squad owner)
		{
			if (!owner.IsValid)
				return;

			if (ShouldFlee(owner))
			{
				owner.FuzzyStateMachine.ChangeState(owner, new AirFleeState());
				return;
			}

			var e = FindDefenselessTarget(owner);
			if (e == null)
			{
				idleScansWithoutTarget++;

				// Once an air wing has massed (or is flying heavy bombers), commit to a strike
				// on a reachable enemy target even if the enemy maintains baseline AA.
				if (IsHeavyAssaultAir(owner) || (owner.Units.Count >= 2 && idleScansWithoutTarget >= 4))
				{
					var leader = owner.CenterUnit();
					var fallback = owner.SquadManager.FindClosestEnemy(leader);
					if (fallback.Actor != null)
					{
						owner.SetActorToTarget(fallback);
						owner.FuzzyStateMachine.ChangeState(owner, new AirAttackState());
					}
				}

				return;
			}

			owner.SetActorToTarget((e, WVec.Zero));
			owner.FuzzyStateMachine.ChangeState(owner, new AirAttackState());
		}

		public void Deactivate(Squad owner) { }
	}

	sealed class AirAttackState : AirStateBase, IState
	{
		public void Activate(Squad owner) { }

		public void Tick(Squad owner)
		{
			if (!owner.IsValid)
				return;

			var leader = owner.CenterUnit();
			if (!owner.IsTargetValid(leader))
			{
				var closestEnemy = owner.SquadManager.FindClosestEnemy(leader);
				owner.SetActorToTarget(closestEnemy);
				if (closestEnemy.Actor == null)
				{
					owner.FuzzyStateMachine.ChangeState(owner, new AirFleeState());
					return;
				}
			}

			if (!IsHeavyAssaultAir(owner) && owner.Units.Count < 3 &&
				!NearToPosSafely(owner, owner.Units.ClosestToIgnoringPath(owner.TargetActor).CenterPosition))
			{
				owner.FuzzyStateMachine.ChangeState(owner, new AirFleeState());
				return;
			}

			foreach (var a in owner.Units)
			{
				if (BusyAttack(a) || IsRearming(a))
					continue;

				var ammoPools = a.TraitsImplementing<AmmoPool>().ToArray();
				if (!ReloadsAutomatically(ammoPools, a.TraitOrDefault<Rearmable>()) && !HasAmmo(ammoPools))
				{
					owner.Bot.QueueOrder(new Order("ReturnToBase", a, false));
					continue;
				}

				if (CanAttackTarget(a, owner.TargetActor))
					owner.Bot.QueueOrder(new Order("Attack", a, owner.Target, false));
			}
		}

		public void Deactivate(Squad owner) { }
	}

	sealed class AirFleeState : AirStateBase, IState
	{
		public void Activate(Squad owner) { }

		public void Tick(Squad owner)
		{
			if (!owner.IsValid)
				return;

			foreach (var a in owner.Units)
			{
				var ammoPools = a.TraitsImplementing<AmmoPool>().ToArray();

				if (IsRearming(a))
					continue;

				if (!ReloadsAutomatically(ammoPools, a.TraitOrDefault<Rearmable>()) && !FullAmmo(ammoPools))
				{
					owner.Bot.QueueOrder(new Order("ReturnToBase", a, false));
					continue;
				}

				owner.Bot.QueueOrder(new Order("Move", a, Target.FromCell(owner.World, RandomBuildingLocation(owner)), false));
			}

			owner.FuzzyStateMachine.ChangeState(owner, new AirIdleState());
		}

		public void Deactivate(Squad owner) { }
	}
}
