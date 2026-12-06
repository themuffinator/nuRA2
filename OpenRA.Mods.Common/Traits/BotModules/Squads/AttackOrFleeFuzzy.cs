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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using AI.Fuzzy.Library;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits.BotModules.Squads
{
	sealed class AttackOrFleeFuzzy
	{
		static readonly string[] DefaultRulesNormalOwnHealth =
		[
			"if ((OwnHealth is Normal) " +
			"and ((EnemyHealth is NearDead) or (EnemyHealth is Injured) or (EnemyHealth is Normal)) " +
			"and ((RelativeAttackPower is Weak) or (RelativeAttackPower is Equal) or (RelativeAttackPower is Strong)) " +
			"and ((RelativeSpeed is Slow) or (RelativeSpeed is Equal) or (RelativeSpeed is Fast))) " +
			"then AttackOrFlee is Attack"
		];

		static readonly string[] DefaultRulesInjuredOwnHealth =
		[
			"if ((OwnHealth is Injured) " +
			"and (EnemyHealth is NearDead) " +
			"and ((RelativeAttackPower is Weak) or (RelativeAttackPower is Equal) or (RelativeAttackPower is Strong)) " +
			"and ((RelativeSpeed is Slow) or (RelativeSpeed is Equal) or (RelativeSpeed is Fast))) " +
			"then AttackOrFlee is Attack",

			"if ((OwnHealth is Injured) " +
			"and ((EnemyHealth is Injured) or (EnemyHealth is Normal)) " +
			"and ((RelativeAttackPower is Equal) or (RelativeAttackPower is Strong)) " +
			"and ((RelativeSpeed is Slow) or (RelativeSpeed is Equal) or (RelativeSpeed is Fast))) " +
			"then AttackOrFlee is Attack",

			"if ((OwnHealth is Injured) " +
			"and ((EnemyHealth is Injured) or (EnemyHealth is Normal)) " +
			"and (RelativeAttackPower is Weak) " +
			"and (RelativeSpeed is Slow)) " +
			"then AttackOrFlee is Attack",

			"if ((OwnHealth is Injured) " +
			"and ((EnemyHealth is Injured) or (EnemyHealth is Normal)) " +
			"and (RelativeAttackPower is Weak) " +
			"and ((RelativeSpeed is Equal) or (RelativeSpeed is Fast))) " +
			"then AttackOrFlee is Flee",

			"if ((OwnHealth is Injured) " +
			"and ((EnemyHealth is NearDead) or (EnemyHealth is Injured) or (EnemyHealth is Normal)) " +
			"and ((RelativeAttackPower is Weak) or (RelativeAttackPower is Equal) or (RelativeAttackPower is Strong)) " +
			"and (RelativeSpeed is Slow)) " +
			"then AttackOrFlee is Attack"
		];

		static readonly string[] DefaultRulesNearDeadOwnHealth =
		[
			"if ((OwnHealth is NearDead) " +
			"and ((EnemyHealth is NearDead) or (EnemyHealth is Injured)) " +
			"and ((RelativeAttackPower is Equal) or (RelativeAttackPower is Strong)) " +
			"and ((RelativeSpeed is Slow) or (RelativeSpeed is Equal))) " +
			"then AttackOrFlee is Attack",

			"if ((OwnHealth is NearDead) " +
			"and ((EnemyHealth is NearDead) or (EnemyHealth is Injured)) " +
			"and (RelativeAttackPower is Weak) " +
			"and ((RelativeSpeed is Equal) or (RelativeSpeed is Fast))) " +
			"then AttackOrFlee is Flee",

			"if ((OwnHealth is NearDead) " +
			"and (EnemyHealth is Normal) " +
			"and (RelativeAttackPower is Weak) " +
			"and ((RelativeSpeed is Equal) or (RelativeSpeed is Fast))) " +
			"then AttackOrFlee is Flee",

			"if (OwnHealth is NearDead) " +
			"and (EnemyHealth is Normal) " +
			"and ((RelativeAttackPower is Equal) or (RelativeAttackPower is Strong)) " +
			"and (RelativeSpeed is Fast) " +
			"then AttackOrFlee is Flee",

			"if (OwnHealth is NearDead) " +
			"and (EnemyHealth is Injured) " +
			"and (RelativeAttackPower is Equal) " +
			"and (RelativeSpeed is Fast) " +
			"then AttackOrFlee is Flee"
		];

		public static readonly AttackOrFleeFuzzy Default = new(null, null, null);
		public static readonly AttackOrFleeFuzzy Rush = new(
		[
			"if ((OwnHealth is Normal) " +
			"and ((EnemyHealth is NearDead) or (EnemyHealth is Injured) or (EnemyHealth is Normal)) " +
			"and (RelativeAttackPower is Strong) " +
			"and ((RelativeSpeed is Slow) or (RelativeSpeed is Equal) or (RelativeSpeed is Fast))) " +
			"then AttackOrFlee is Attack",

			"if ((OwnHealth is Normal) " +
			"and ((EnemyHealth is NearDead) or (EnemyHealth is Injured) or (EnemyHealth is Normal)) " +
			"and ((RelativeAttackPower is Weak) or (RelativeAttackPower is Equal)) " +
			"and ((RelativeSpeed is Slow) or (RelativeSpeed is Equal) or (RelativeSpeed is Fast))) " +
			"then AttackOrFlee is Flee"
		], null, null);

		static readonly ConcurrentDictionary<WeaponInfo, int> WeaponPowerCache = new();

		readonly Lock fuzzyEngineLock = new();
		readonly MamdaniFuzzySystem fuzzyEngine = new();
		readonly FuzzyVariable ownHealthVar;
		readonly FuzzyVariable enemyHealthVar;
		readonly FuzzyVariable relativeAttackPowerVar;
		readonly FuzzyVariable relativeSpeedVar;
		readonly FuzzyVariable attackOrFleeVar;
		readonly Dictionary<FuzzyVariable, double> inputValues = new(4);

		public AttackOrFleeFuzzy(
			IEnumerable<string> rulesForNormalOwnHealth,
			IEnumerable<string> rulesForInjuredOwnHealth,
			IEnumerable<string> rulesForNeadDeadOwnHealth)
		{
			lock (fuzzyEngineLock)
			{
				ownHealthVar = new FuzzyVariable("OwnHealth", 0.0, 100.0);
				ownHealthVar.Terms.Add(new FuzzyTerm("NearDead", new TrapezoidMembershipFunction(0, 0, 20, 40)));
				ownHealthVar.Terms.Add(new FuzzyTerm("Injured", new TrapezoidMembershipFunction(30, 50, 50, 70)));
				ownHealthVar.Terms.Add(new FuzzyTerm("Normal", new TrapezoidMembershipFunction(50, 80, 100, 100)));
				fuzzyEngine.Input.Add(ownHealthVar);

				enemyHealthVar = new FuzzyVariable("EnemyHealth", 0.0, 100.0);
				enemyHealthVar.Terms.Add(new FuzzyTerm("NearDead", new TrapezoidMembershipFunction(0, 0, 20, 40)));
				enemyHealthVar.Terms.Add(new FuzzyTerm("Injured", new TrapezoidMembershipFunction(30, 50, 50, 70)));
				enemyHealthVar.Terms.Add(new FuzzyTerm("Normal", new TrapezoidMembershipFunction(50, 80, 100, 100)));
				fuzzyEngine.Input.Add(enemyHealthVar);

				relativeAttackPowerVar = new FuzzyVariable("RelativeAttackPower", 0.0, 1000.0);
				relativeAttackPowerVar.Terms.Add(new FuzzyTerm("Weak", new TrapezoidMembershipFunction(0, 0, 70, 90)));
				relativeAttackPowerVar.Terms.Add(new FuzzyTerm("Equal", new TrapezoidMembershipFunction(85, 100, 100, 115)));
				relativeAttackPowerVar.Terms.Add(new FuzzyTerm("Strong", new TrapezoidMembershipFunction(110, 150, 150, 1000)));
				fuzzyEngine.Input.Add(relativeAttackPowerVar);

				relativeSpeedVar = new FuzzyVariable("RelativeSpeed", 0.0, 1000.0);
				relativeSpeedVar.Terms.Add(new FuzzyTerm("Slow", new TrapezoidMembershipFunction(0, 0, 70, 90)));
				relativeSpeedVar.Terms.Add(new FuzzyTerm("Equal", new TrapezoidMembershipFunction(85, 100, 100, 115)));
				relativeSpeedVar.Terms.Add(new FuzzyTerm("Fast", new TrapezoidMembershipFunction(110, 150, 150, 1000)));
				fuzzyEngine.Input.Add(relativeSpeedVar);

				attackOrFleeVar = new FuzzyVariable("AttackOrFlee", 0.0, 50.0);
				attackOrFleeVar.Terms.Add(new FuzzyTerm("Attack", new TrapezoidMembershipFunction(0, 15, 15, 30)));
				attackOrFleeVar.Terms.Add(new FuzzyTerm("Flee", new TrapezoidMembershipFunction(25, 35, 35, 50)));
				fuzzyEngine.Output.Add(attackOrFleeVar);

				foreach (var rule in rulesForNormalOwnHealth ?? DefaultRulesNormalOwnHealth)
					AddFuzzyRule(rule);
				foreach (var rule in rulesForInjuredOwnHealth ?? DefaultRulesInjuredOwnHealth)
					AddFuzzyRule(rule);
				foreach (var rule in rulesForNeadDeadOwnHealth ?? DefaultRulesNearDeadOwnHealth)
					AddFuzzyRule(rule);
			}
		}

		void AddFuzzyRule(string rule)
		{
			fuzzyEngine.Rules.Add(fuzzyEngine.ParseRule(rule));
		}

		public bool CanAttack(IReadOnlyCollection<Actor> ownUnits, IReadOnlyCollection<Actor> enemyUnits)
		{
			var ownHealth = NormalizedHealth(ownUnits, 100);
			var enemyHealth = NormalizedHealth(enemyUnits, 100);
			var relativePower = RelativePower(ownUnits, enemyUnits);
			var relativeSpeed = RelativeSpeed(ownUnits, enemyUnits);

			double attackChance;
			lock (fuzzyEngineLock)
			{
				inputValues[ownHealthVar] = ownHealth;
				inputValues[enemyHealthVar] = enemyHealth;
				inputValues[relativeAttackPowerVar] = relativePower;
				inputValues[relativeSpeedVar] = relativeSpeed;

				var result = fuzzyEngine.Calculate(inputValues);
				attackChance = result[attackOrFleeVar];
			}

			return !double.IsNaN(attackChance) && attackChance < 30.0;
		}

		static float NormalizedHealth(IReadOnlyCollection<Actor> actors, int normalizeByValue)
		{
			var sumOfMaxHp = 0L;
			var sumOfHp = 0L;
			foreach (var a in actors)
			{
				var health = a.TraitOrDefault<IHealth>();
				if (health != null)
				{
					sumOfMaxHp += health.MaxHP;
					sumOfHp += health.HP;
				}
			}

			if (sumOfMaxHp <= 0)
				return 0.0f;

			return (int)(sumOfHp * normalizeByValue / sumOfMaxHp);
		}

		static int GetCachedWeaponPower(WeaponInfo weapon)
		{
			return WeaponPowerCache.GetOrAdd(weapon, static w =>
			{
				var sum = 0;
				var burst = w.Burst;
				var burstDelay = w.BurstDelays.Length > 0 ? w.BurstDelays[0] : 0;
				var totalReloadDelay = (w.ReloadDelay + burstDelay * (burst - 1)).Clamp(1, 200);
				for (var i = 0; i < w.Warheads.Length; i++)
				{
					if (w.Warheads[i] is DamageWarhead dw && dw.Damage > 0)
						sum += dw.Damage * burst / totalReloadDelay * 100;
				}

				return sum;
			});
		}

		static BitSet<TargetableType> CollectTargetTypes(IReadOnlyCollection<Actor> actors)
		{
			var types = default(BitSet<TargetableType>);
			foreach (var a in actors)
				types = types.Union(a.GetEnabledTargetTypes());

			return types;
		}

		static float ComputeArmyPower(IReadOnlyCollection<Actor> army, BitSet<TargetableType> opposingTargetTypes)
		{
			var total = 0f;
			var filterByTargetType = !opposingTargetTypes.IsEmpty;

			foreach (var a in army)
			{
				var meta = AIUtils.GetActorMetadata(a.Info);
				if (!meta.HasWeapon)
					continue;

				// Offline or paused combatants (e.g. unpowered turrets, offline Robot Tanks, temporally frozen units)
				// cannot deal damage right now and must not inflate perceived combat strength.
				var anyAttackActive = false;
				foreach (var ab in a.TraitsImplementing<AttackBase>())
				{
					if (!ab.IsTraitDisabled && !ab.IsTraitPaused)
					{
						anyAttackActive = true;
						break;
					}
				}

				if (!anyAttackActive)
					continue;

				var sumOfDamage = 0;
				var hasValidArmament = false;
				var hasAnyEnabledArmament = false;
				foreach (var arm in a.TraitsImplementing<Armament>())
				{
					if (arm.IsTraitDisabled)
						continue;

					hasAnyEnabledArmament = true;
					if (filterByTargetType && !arm.Weapon.IsValidTarget(opposingTargetTypes))
						continue;

					hasValidArmament = true;
					sumOfDamage += GetCachedWeaponPower(arm.Weapon);
				}

				// Combat units whose primary offense uses non-DamageWarhead mechanics (carriers, ballistic missile
				// spawners, mind controllers, temporal erasers, parasites, chaos drones, suicide units) should not
				// evaluate to 0 power when they can actually engage the opposing force.
				if (sumOfDamage == 0 && (hasValidArmament || !hasAnyEnabledArmament) && meta.Cost > 0)
					sumOfDamage = Math.Max(40, meta.Cost / 4);

				// Active Iron Curtain / Force Shield doubles effective combat threat while active.
				if (sumOfDamage > 0 && AIUtils.IsInvulnerableToDamage(a, a))
					sumOfDamage *= 2;

				total += sumOfDamage;
			}

			return total;
		}

		internal static float RelativePower(IReadOnlyCollection<Actor> own, IReadOnlyCollection<Actor> enemy)
		{
			if (enemy.Count == 0)
				return 999.0f;

			if (own.Count == 0)
				return 0.0f;

			var enemyTargetTypes = CollectTargetTypes(enemy);
			var ownTargetTypes = CollectTargetTypes(own);
			var ownVal = ComputeArmyPower(own, enemyTargetTypes);
			var enemyVal = ComputeArmyPower(enemy, ownTargetTypes);

			if (enemyVal <= 0f)
				return ownVal > 0f ? 999.0f : 100.0f;

			var relative = ownVal / enemyVal * 100.0f;
			return float.IsFinite(relative) ? relative.Clamp(0.0f, 999.0f) : 100.0f;
		}

		static float RelativeSpeed(IReadOnlyCollection<Actor> own, IReadOnlyCollection<Actor> enemy)
		{
			if (enemy.Count == 0)
				return 999.0f;

			if (own.Count == 0)
				return 0.0f;

			var ownVal = AverageSpeed(own);
			var enemyVal = AverageSpeed(enemy);
			if (enemyVal <= 0f)
				return ownVal > 0f ? 999.0f : 100.0f;

			var relative = ownVal / enemyVal * 100.0f;
			return float.IsFinite(relative) ? relative.Clamp(0.0f, 999.0f) : 100.0f;
		}

		static float AverageSpeed(IReadOnlyCollection<Actor> actors)
		{
			var sum = 0;
			var countActors = 0;
			foreach (var a in actors)
			{
				if (!a.Info.HasTraitInfo<IPositionableInfo>())
					continue;

				sum += a.Info.TraitInfoOrDefault<MobileInfo>()?.Speed
					?? a.Info.TraitInfoOrDefault<AircraftInfo>()?.Speed
					?? 0;
				countActors++;
			}

			return countActors == 0 ? 0.0f : sum / countActors;
		}
	}
}
