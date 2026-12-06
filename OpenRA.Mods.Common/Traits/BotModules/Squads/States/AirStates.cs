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
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits.BotModules.Squads
{
	abstract class AirStateBase : StateBase
	{
		protected const int MissileUnitMultiplier = 3;
		protected static readonly BitSet<TargetableType> DrainPriorityTargets = new("Drainable", "DrainCash", "DrainDisable");
		protected readonly List<Actor> AirScanBuffer = [];
		protected readonly HashSet<Actor> ClaimedDrainTargetsBuffer = [];

		protected static bool IsHeavyAssaultAir(Squad owner)
		{
			// Heavy bombers without external rearm limits (e.g. RA2 Kirov Airships) press home attacks
			// rather than aborting at the sight of light AA. Require majority so 1 Kirov does not suicide Harriers.
			var heavyCount = 0;
			foreach (var a in owner.Units)
			{
				var health = a.TraitOrDefault<IHealth>();
				if (health != null && health.MaxHP >= 1000 && a.TraitOrDefault<Rearmable>() == null)
					heavyCount++;
			}

			return heavyCount > 0 && heavyCount * 2 >= owner.Units.Count;
		}

		protected static bool CanAnyAirUnitAttack(Squad owner, Actor target)
		{
			foreach (var u in owner.Units)
				if (CanAttackTarget(u, target))
					return true;

			return false;
		}

		protected static bool HasDrainWeapon(Actor unit)
		{
			foreach (var arm in unit.TraitsImplementing<Armament>())
				if (!arm.IsTraitDisabled && arm.Weapon.IsValidTarget(DrainPriorityTargets))
					return true;

			return false;
		}

		protected static bool HasAnyDrainWeapon(Squad owner)
		{
			foreach (var u in owner.Units)
				if (HasDrainWeapon(u))
					return true;

			return false;
		}

		protected static bool NeedsRearm(Actor a)
		{
			var rearmable = a.TraitOrDefault<Rearmable>();
			if (rearmable == null)
				return false;

			var hasRearmablePool = false;
			var hasAnyAmmo = false;
			foreach (var ap in a.TraitsImplementing<AmmoPool>())
			{
				if (rearmable.Info.AmmoPools.Contains(ap.Info.Name))
				{
					hasRearmablePool = true;
					if (ap.HasAmmo)
						hasAnyAmmo = true;
				}
			}

			return hasRearmablePool && !hasAnyAmmo;
		}

		protected static bool IsFullAmmoStrikeWing(Squad owner)
		{
			var strikeCount = 0;
			foreach (var a in owner.Units)
			{
				var rearmable = a.TraitOrDefault<Rearmable>();
				if (rearmable == null)
					continue;

				var full = true;
				foreach (var ap in a.TraitsImplementing<AmmoPool>())
				{
					if (rearmable.Info.AmmoPools.Contains(ap.Info.Name) && !ap.HasFullAmmo)
					{
						full = false;
						break;
					}
				}

				if (full)
					strikeCount++;
			}

			return strikeCount > 0 && strikeCount * 2 >= owner.Units.Count;
		}

		protected static bool IsHighValueAirStrikeTarget(Actor target)
		{
			if (target == null)
				return false;

			var meta = AIUtils.GetActorMetadata(target.Info);
			if (meta.IsHarvester || meta.IsCoreStructure || meta.IsRefinery || meta.IsPower)
				return true;

			return meta.Cost >= 1000;
		}

		protected static int ScoreAirTarget(Squad owner, Actor target, bool squadHasDrainWeapon)
		{
			var meta = AIUtils.GetActorMetadata(target.Info);
			var score = meta.Cost > 0 ? meta.Cost : 200;

			if (meta.IsHarvester || meta.IsRefinery)
				score += 900;
			else if (meta.IsCoreStructure)
				score += 1200;
			else if (meta.IsPower)
				score += 700;
			else if (meta.IsBuilding)
				score += 400;

			// Focus-fire already wounded high-value threats.
			var health = target.TraitOrDefault<IHealth>();
			if (health != null && health.MaxHP > 0 && health.HP * 2 < health.MaxHP)
				score += 450;

			// Bonus for drainable targets when the air wing has a drain-capable unit (e.g. Floating Disc).
			if (squadHasDrainWeapon && target.GetEnabledTargetTypes().Overlaps(DrainPriorityTargets))
			{
				score += 1200;
				if (meta.IsPower || meta.IsRefinery)
					score += 600;
			}

			// Strongly avoid wasting air sorties on Iron Curtained, Force Shielded, or Temporally Frozen targets.
			if (AIUtils.IsInvulnerableToDamage(target, owner.Bot.Player.PlayerActor))
				score -= 4000;

			return score;
		}

		protected static void PopulateActiveDrainClaims(Squad owner, HashSet<Actor> claimed)
		{
			claimed.Clear();
			foreach (var tp in owner.World.ActorsWithTrait<IBotExclusiveTargetClaim>())
			{
				if (tp.Actor.Owner != owner.Bot.Player || tp.Actor.IsDead || !tp.Actor.IsInWorld)
					continue;

				var target = tp.Trait.ClaimedTarget;
				if (target != null && !target.IsDead && target.IsInWorld)
					claimed.Add(target);
			}
		}

		protected static Actor FindBestDrainTarget(Squad owner, Actor disc, HashSet<Actor> claimedTargets)
		{
			var pos = disc.CenterPosition;
			var playerActor = owner.Bot.Player.PlayerActor;
			Actor best = null;
			var bestScore = long.MinValue;
			foreach (var a in owner.World.Actors)
			{
				if (!owner.SquadManager.IsPreferredEnemyUnit(a) || !a.GetEnabledTargetTypes().Overlaps(DrainPriorityTargets))
					continue;

				if (claimedTargets != null && claimedTargets.Contains(a))
					continue;

				if (AIUtils.IsInvulnerableToDamage(a, playerActor))
					continue;

				if (!CanAttackTarget(disc, a))
					continue;

				var meta = AIUtils.GetActorMetadata(a.Info);
				var score = (long)(meta.Cost > 0 ? meta.Cost : 300);
				if (meta.IsPower)
				{
					var enemyPm = a.Owner.PlayerActor.TraitOrDefault<PowerManager>();
					var alreadyBlackedOut = enemyPm != null && enemyPm.PowerOutageRemainingTicks > 0;
					score += alreadyBlackedOut ? 400 : 2200;
				}
				else if (meta.IsRefinery)
				{
					var enemyPr = a.Owner.PlayerActor.TraitOrDefault<PlayerResources>();
					var hasCash = enemyPr == null || enemyPr.GetCashAndResources() >= 100;
					score += hasCash ? 1700 : 600;
				}
				else if (meta.IsSupportPower || meta.HasWeapon)
					score += 1400;

				var distCells = (a.CenterPosition - pos).HorizontalLength / 1024;
				score -= distCells * 25L;
				if (score > bestScore)
				{
					bestScore = score;
					best = a;
				}
			}

			return best;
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

				var canHitAir = false;
				foreach (var ab in unit.TraitsImplementing<AttackBase>())
				{
					if (ab.IsTraitDisabled || ab.IsTraitPaused)
						continue;

					foreach (var a in ab.Armaments)
					{
						if (!a.IsTraitDisabled && a.Weapon.IsValidTarget(owner.SquadManager.Info.AircraftTargetType))
						{
							canHitAir = true;
							break;
						}
					}

					if (canHitAir)
						break;
				}

				if (canHitAir)
					missileUnitsCount++;
			}

			return missileUnitsCount;
		}

		protected bool NearToPosSafely(Squad owner, WPos loc)
		{
			return NearToPosSafely(owner, loc, out _);
		}

		protected bool NearToPosSafely(Squad owner, WPos loc, out Actor detectedEnemyTarget)
		{
			detectedEnemyTarget = null;
			var dangerRadius = owner.SquadManager.Info.DangerScanRadius;
			AirScanBuffer.Clear();
			foreach (var a in owner.World.FindActorsInCircle(loc, WDist.FromCells(dangerRadius)))
				if (owner.SquadManager.IsPreferredEnemyUnit(a))
					AirScanBuffer.Add(a);

			if (AirScanBuffer.Count == 0)
				return true;

			var aaCount = CountAntiAirUnits(owner, AirScanBuffer);
			var allowStrikeThroughLightAA = aaCount <= 1 && IsFullAmmoStrikeWing(owner) && IsHighValueAirStrikeTarget(owner.TargetActor);
			if (IsHeavyAssaultAir(owner) || allowStrikeThroughLightAA || aaCount * MissileUnitMultiplier < owner.Units.Count)
			{
				// Pick the highest-value target that at least one aircraft in this squad can actually engage.
				var hasDrainWeapon = HasAnyDrainWeapon(owner);
				Actor bestTarget = null;
				var bestScore = int.MinValue;
				for (var i = 0; i < AirScanBuffer.Count; i++)
				{
					var candidate = AirScanBuffer[i];
					if (!CanAnyAirUnitAttack(owner, candidate))
						continue;

					var score = ScoreAirTarget(owner, candidate, hasDrainWeapon);
					if (score > bestScore)
					{
						bestScore = score;
						bestTarget = candidate;
					}
				}

				detectedEnemyTarget = bestTarget;
				return true;
			}

			return false;
		}

		protected static Actor FindBestAirTarget(Squad owner)
		{
			var centerPos = owner.CenterPosition();
			var hasDrainWeapon = HasAnyDrainWeapon(owner);
			Actor best = null;
			var bestScore = long.MinValue;
			foreach (var a in owner.World.Actors)
			{
				if (!owner.SquadManager.IsPreferredEnemyUnit(a) || !CanAnyAirUnitAttack(owner, a))
					continue;

				var distCells = (a.CenterPosition - centerPos).HorizontalLength / 1024;
				var score = ScoreAirTarget(owner, a, hasDrainWeapon) - distCells * 15L;
				if (score > bestScore)
				{
					bestScore = score;
					best = a;
				}
			}

			return best;
		}

		// Checks the number of anti air enemies around units
		protected virtual bool ShouldFlee(Squad owner)
		{
			if (owner.SquadManager.IsLastStandActive || IsHeavyAssaultAir(owner))
				return false;

			return ShouldFlee(owner, enemies => CountAntiAirUnits(owner, enemies) * MissileUnitMultiplier > owner.Units.Count);
		}
	}

	sealed class AirIdleState : AirStateBase, IState
	{
		const int MaxCheckTimesPerTick = 6;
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
			dangerIndiceSideLength = Math.Max(1, dangerRadius * 141 / 100); // approx. DangerScanRadius * sqrt(2)

			columnCount = Math.Max(1, (map.Bounds.Width + dangerIndiceSideLength - 1) / dangerIndiceSideLength);
			rowCount = Math.Max(1, (map.Bounds.Height + dangerIndiceSideLength - 1) / dangerIndiceSideLength);

			if (airStrikeCheckIndices == null)
			{
				airStrikeCheckIndices = Exts.MakeArray(columnCount * rowCount, i => i);
				for (var i = airStrikeCheckIndices.Length - 1; i > 0; i--)
				{
					var j = owner.World.LocalRandom.Next(i + 1);
					(airStrikeCheckIndices[i], airStrikeCheckIndices[j]) = (airStrikeCheckIndices[j], airStrikeCheckIndices[i]);
				}
			}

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
				var u = Math.Min(map.Bounds.Right - 1,
					map.Bounds.Left + checkIndex % columnCount * dangerIndiceSideLength + dangerIndiceSideLength / 2);
				var v = Math.Min(map.Bounds.Bottom - 1,
					map.Bounds.Top + checkIndex / columnCount * dangerIndiceSideLength + dangerIndiceSideLength / 2);
				var pos = new MPos(u, v).ToCPos(map);

				var wpos = map.CenterOfCell(pos);

				// Skip corridors saturated with enemy anti-air unless flying heavy assault air
				if (!IsHeavyAssaultAir(owner))
				{
					AirScanBuffer.Clear();
					foreach (var a in owner.World.FindActorsOnLine(position, wpos, WDist.FromCells(dangerRadius)))
						if (owner.SquadManager.IsPreferredEnemyUnit(a))
							AirScanBuffer.Add(a);

					if (CountAntiAirUnits(owner, AirScanBuffer) * MissileUnitMultiplier >= owner.Units.Count)
						continue;
				}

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

			// If ProtectOwn assigned an urgent base-defense target that we can attack (e.g. enemy Kirov/raider), engage immediately.
			if (owner.TargetActor != null && !owner.TargetActor.IsDead && owner.TargetActor.IsInWorld
				&& owner.SquadManager.IsPreferredEnemyUnit(owner.TargetActor)
				&& CanAnyAirUnitAttack(owner, owner.TargetActor))
			{
				owner.FuzzyStateMachine.ChangeState(owner, new AirAttackState());
				return;
			}

			if (ShouldFlee(owner))
			{
				owner.FuzzyStateMachine.ChangeState(owner, new AirFleeState());
				return;
			}

			var e = FindDefenselessTarget(owner);
			if (e == null)
			{
				idleScansWithoutTarget++;

				// Once an air wing has searched several times (or is flying heavy bombers), commit to a prioritized
				// strike on a reachable high-value target even if the enemy maintains baseline AA.
				if (IsHeavyAssaultAir(owner) || idleScansWithoutTarget >= 3)
				{
					var fallback = FindBestAirTarget(owner);
					if (fallback != null)
					{
						owner.SetActorToTarget((fallback, WVec.Zero));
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

			var targetValid = owner.TargetActor != null && !owner.TargetActor.IsDead && owner.TargetActor.IsInWorld
				&& owner.SquadManager.IsPreferredEnemyUnit(owner.TargetActor)
				&& CanAnyAirUnitAttack(owner, owner.TargetActor);

			if (!targetValid)
			{
				var nextTarget = FindBestAirTarget(owner);
				if (nextTarget == null)
				{
					owner.SetActorToTarget(default);
					owner.FuzzyStateMachine.ChangeState(owner, new AirFleeState());
					return;
				}

				owner.SetActorToTarget((nextTarget, WVec.Zero));
			}

			if (!IsHeavyAssaultAir(owner) && owner.Units.Count < 3)
			{
				Actor closestToTarget = null;
				var bestDistSq = long.MaxValue;
				var targetPos = owner.TargetActor.CenterPosition;
				foreach (var u in owner.Units)
				{
					var distSq = (u.CenterPosition - targetPos).HorizontalLengthSquared;
					if (distSq < bestDistSq)
					{
						bestDistSq = distSq;
						closestToTarget = u;
					}
				}

				if (closestToTarget != null && !NearToPosSafely(owner, closestToTarget.CenterPosition))
				{
					owner.FuzzyStateMachine.ChangeState(owner, new AirFleeState());
					return;
				}
			}

			var anyDrainCapable = HasAnyDrainWeapon(owner);
			if (anyDrainCapable)
				PopulateActiveDrainClaims(owner, ClaimedDrainTargetsBuffer);

			foreach (var a in owner.Units)
			{
				if (IsRearming(a) || IsExecutingDedicatedTask(a))
					continue;

				if (NeedsRearm(a))
				{
					owner.Bot.QueueOrder(new Order("ReturnToBase", a, false));
					continue;
				}

				if (anyDrainCapable && HasDrainWeapon(a))
				{
					// If this Disc is already flying to drain an unclaimed drainable building, let it finish approaching.
					var reqTarget = a.TraitOrDefault<AttackAircraft>()?.RequestedTarget ?? Target.Invalid;
					if (reqTarget.Type == TargetType.Actor && reqTarget.Actor != null && !reqTarget.Actor.IsDead
						&& reqTarget.Actor.GetEnabledTargetTypes().Overlaps(DrainPriorityTargets)
						&& !ClaimedDrainTargetsBuffer.Contains(reqTarget.Actor))
					{
						ClaimedDrainTargetsBuffer.Add(reqTarget.Actor);
						continue;
					}

					// Drain-capable raiders (e.g. Floating Disc) split across distinct unclaimed enemy Power Plants,
					// Refineries, or Defenses rather than stacking on one already-drained structure.
					var mainTargetValidDrain = owner.TargetActor.GetEnabledTargetTypes().Overlaps(DrainPriorityTargets)
						&& !ClaimedDrainTargetsBuffer.Contains(owner.TargetActor)
						&& !AIUtils.IsInvulnerableToDamage(owner.TargetActor, owner.Bot.Player.PlayerActor);
					if (mainTargetValidDrain)
					{
						ClaimedDrainTargetsBuffer.Add(owner.TargetActor);
						owner.Bot.QueueOrder(new Order("Attack", a, owner.Target, false));
						continue;
					}

					var drainTarget = FindBestDrainTarget(owner, a, ClaimedDrainTargetsBuffer);
					if (drainTarget != null)
					{
						ClaimedDrainTargetsBuffer.Add(drainTarget);
						owner.Bot.QueueOrder(new Order("Attack", a, Target.FromActor(drainTarget), false));
						continue;
					}
				}

				if (BusyAttack(a))
					continue;

				if (CanAttackTarget(a, owner.TargetActor))
					owner.Bot.QueueOrder(new Order("Attack", a, owner.Target, false));
				else
				{
					// Mixed air wings (e.g. Jumpjets engaging enemy aircraft + Harriers that only hit ground):
					// let ground-only aircraft pick their own valid target instead of idling.
					var alt = owner.SquadManager.FindClosestEnemy(a);
					if (alt.Actor != null)
						owner.Bot.QueueOrder(new Order("Attack", a, Target.FromActor(alt.Actor), false));
				}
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

			owner.SetActorToTarget(default);

			foreach (var a in owner.Units)
			{
				if (IsRearming(a) || IsExecutingDedicatedTask(a))
					continue;

				var rearmable = a.TraitOrDefault<Rearmable>();
				if (rearmable != null)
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
