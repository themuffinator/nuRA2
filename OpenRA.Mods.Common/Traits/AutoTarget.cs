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
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	public enum UnitStance { HoldFire, ReturnFire, Defend, AttackAnything }

	[RequireExplicitImplementation]
	public interface IActivityNotifyStanceChanged : IActivityInterface
	{
		void StanceChanged(Actor self, AutoTarget autoTarget, UnitStance oldStance, UnitStance newStance);
	}

	[RequireExplicitImplementation]
	public interface INotifyStanceChanged
	{
		void StanceChanged(Actor self, AutoTarget autoTarget, UnitStance oldStance, UnitStance newStance);
	}

	[Desc("The actor will automatically engage the enemy when it is in range.")]
	public class AutoTargetInfo : ConditionalTraitInfo, Requires<AttackBaseInfo>, IEditorActorOptions
	{
		[Desc("It will try to hunt down the enemy if it is set to AttackAnything.")]
		public readonly bool AllowMovement = true;

		[Desc("It will try to pivot to face the enemy if stance is not HoldFire.")]
		public readonly bool AllowTurning = true;

		[Desc("Scan for new targets when idle.")]
		public readonly bool ScanOnIdle = true;

		[Desc("Set to a value >1 to override weapons maximum range for this.")]
		public readonly int ScanRadius = -1;

		[Desc("Possible values are HoldFire, ReturnFire, Defend and AttackAnything.",
			"Used for computer-controlled players, both Lua-scripted and regular Skirmish AI alike.")]
		public readonly UnitStance InitialStanceAI = UnitStance.AttackAnything;

		[Desc("Possible values are HoldFire, ReturnFire, Defend and AttackAnything. Used for human players.")]
		public readonly UnitStance InitialStance = UnitStance.Defend;

		[GrantedConditionReference]
		[Desc("The condition to grant to self while in the HoldFire stance.")]
		public readonly string HoldFireCondition = null;

		[GrantedConditionReference]
		[Desc("The condition to grant to self while in the ReturnFire stance.")]
		public readonly string ReturnFireCondition = null;

		[GrantedConditionReference]
		[Desc("The condition to grant to self while in the Defend stance.")]
		public readonly string DefendCondition = null;

		[GrantedConditionReference]
		[Desc("The condition to grant to self while in the AttackAnything stance.")]
		public readonly string AttackAnythingCondition = null;

		[FieldLoader.Ignore]
		public FrozenDictionary<UnitStance, string> ConditionByStance = FrozenDictionary<UnitStance, string>.Empty;

		[Desc("Allow the player to change the unit stance.")]
		public readonly bool EnableStances = true;

		[Desc("Ticks to wait until next AutoTarget: attempt.")]
		public readonly int MinimumScanTimeInterval = 3;

		[Desc("Ticks to wait until next AutoTarget: attempt.")]
		public readonly int MaximumScanTimeInterval = 8;

		[Desc("Display order for the stance dropdown in the map editor")]
		public readonly int EditorStanceDisplayOrder = 1;

		public override object Create(ActorInitializer init) { return new AutoTarget(init, this); }

		public override void RulesetLoaded(Ruleset rules, ActorInfo info)
		{
			base.RulesetLoaded(rules, info);

			var conditionByStance = new Dictionary<UnitStance, string>();
			if (HoldFireCondition != null)
				conditionByStance[UnitStance.HoldFire] = HoldFireCondition;

			if (ReturnFireCondition != null)
				conditionByStance[UnitStance.ReturnFire] = ReturnFireCondition;

			if (DefendCondition != null)
				conditionByStance[UnitStance.Defend] = DefendCondition;

			if (AttackAnythingCondition != null)
				conditionByStance[UnitStance.AttackAnything] = AttackAnythingCondition;

			ConditionByStance = conditionByStance.ToFrozenDictionary();
		}

		IEnumerable<EditorActorOption> IEditorActorOptions.ActorOptions(ActorInfo ai, World world)
		{
			// Indexed by UnitStance
			var stances = new[] { "holdfire", "returnfire", "defend", "attackanything" };

			var labels = new Dictionary<string, string>()
			{
				{ "holdfire", "Hold Fire" },
				{ "returnfire", "Return Fire" },
				{ "defend", "Defend" },
				{ "attackanything", "Attack Anything" },
			};

			yield return new EditorActorDropdown("Stance", EditorStanceDisplayOrder, _ => labels,
				(actor, _) =>
				{
					var init = actor.GetInitOrDefault<StanceInit>(this);
					var botOwned = actor.Owner.Bot != null || !actor.Owner.Playable;
					var stance = init?.Value;
					stance ??= botOwned ? InitialStanceAI : InitialStance;
					return stances[(int)stance];
				},
				(actor, value) => actor.ReplaceInit(new StanceInit(this, (UnitStance)stances.IndexOf(value))));
		}
	}

	public class AutoTarget : ConditionalTrait<AutoTargetInfo>, INotifyIdle, INotifyDamage, ITick, IResolveOrder, ISync, INotifyOwnerChanged
	{
		public readonly IEnumerable<AttackBase> ActiveAttackBases;

		readonly bool ignoresDisguise;

		[VerifySync]
		int nextScanTime = 0;

		public UnitStance Stance { get; private set; }
		public bool CanMove { get; }
		public bool AllowMove => CanMove && Stance > UnitStance.Defend;

		[VerifySync]
		public Actor Aggressor;

		// NOT SYNCED: do not refer to this anywhere other than UI code
		public UnitStance PredictedStance;
		readonly AttackBase[] allAttackBases;
		IOverrideAutoTarget[] overrideAutoTarget;
		INotifyStanceChanged[] notifyStanceChanged;
		AutoTargetPriority[] sortedTargetPriorities;
		int conditionToken = Actor.InvalidConditionToken;

		public void SetStance(Actor self, UnitStance value)
		{
			if (Stance == value)
				return;

			var oldStance = Stance;
			Stance = PredictedStance = value;
			ApplyStanceCondition(self);

			foreach (var nsc in notifyStanceChanged)
				nsc.StanceChanged(self, this, oldStance, Stance);

			if (self.CurrentActivity != null)
				foreach (var a in self.CurrentActivity.ActivitiesImplementing<IActivityNotifyStanceChanged>())
					a.StanceChanged(self, this, oldStance, Stance);
		}

		void ApplyStanceCondition(Actor self)
		{
			if (conditionToken != Actor.InvalidConditionToken)
				conditionToken = self.RevokeCondition(conditionToken);

			if (Info.ConditionByStance.TryGetValue(Stance, out var condition))
				conditionToken = self.GrantCondition(condition);
		}

		public AutoTarget(ActorInitializer init, AutoTargetInfo info)
			: base(info)
		{
			var self = init.Self;
			allAttackBases = self.TraitsImplementing<AttackBase>().ToArray();
			ActiveAttackBases = allAttackBases.Where(t => !t.IsTraitDisabled);

			Stance = init.GetValue<StanceInit, UnitStance>(self.Owner.IsBot || !self.Owner.Playable ? info.InitialStanceAI : info.InitialStance);

			PredictedStance = Stance;

			CanMove = Info.AllowMovement && self.TraitOrDefault<IMove>() != null;
			ignoresDisguise = self.Info.HasTraitInfo<IgnoresDisguiseInfo>();
		}

		protected override void Created(Actor self)
		{
			// AutoTargetPriority and their Priorities are fixed - so we can safely cache them sorted descending by Priority.
			sortedTargetPriorities = self.TraitsImplementing<AutoTargetPriority>()
				.OrderByDescending(ati => ati.Info.Priority)
				.ToArray();

			overrideAutoTarget = self.TraitsImplementing<IOverrideAutoTarget>().ToArray();
			notifyStanceChanged = self.TraitsImplementing<INotifyStanceChanged>().ToArray();
			ApplyStanceCondition(self);

			base.Created(self);
		}

		void INotifyOwnerChanged.OnOwnerChanged(Actor self, Player oldOwner, Player newOwner)
		{
			SetStance(self, self.Owner.IsBot || !self.Owner.Playable ? Info.InitialStanceAI : Info.InitialStance);
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			if (order.OrderString == "SetUnitStance" && Info.EnableStances && order.ExtraData <= (uint)UnitStance.AttackAnything)
				SetStance(self, (UnitStance)order.ExtraData);
		}

		void INotifyDamage.Damaged(Actor self, AttackInfo e)
		{
			if (IsTraitDisabled || !self.IsIdle || Stance < UnitStance.ReturnFire)
				return;

			// Don't retaliate against healers
			if (e.Damage.Value < 0)
				return;

			var attacker = e.Attacker;
			if (attacker == null || attacker.Disposed)
				return;

			// Don't change targets when there is a target overriding auto-targeting
			foreach (var oat in overrideAutoTarget)
				if (oat.TryGetAutoTargetOverride(self, out _))
					return;

			if (!attacker.IsInWorld)
			{
				// If the aggressor is in a transport or garrison, attack the containing actor instead
				var passenger = attacker.TraitOrDefault<Passenger>();
				if (passenger != null && passenger.Transport != null)
					attacker = passenger.Transport;
				else
				{
					foreach (var redirect in attacker.TraitsImplementing<IAttackerRedirect>())
					{
						var redirected = redirect.RedirectAttacker(attacker);
						if (redirected != null && redirected.IsInWorld && !redirected.IsDead)
						{
							attacker = redirected;
							break;
						}
					}
				}
			}

			// Don't retaliate against unseen/cloaked/shrouded enemies
			if (!attacker.CanBeViewedByPlayer(self.Owner))
				return;

			// Don't retaliate against friendly units force-firing on us or disguised enemies (e.g. Mirage Tanks, Spies)
			if (attacker.AppearsFriendlyTo(self) || !attacker.AppearsHostileTo(self))
				return;

			if (PreventsAutoTarget(self, attacker))
				return;

			// Not a lot we can do about things we can't hurt... although maybe we should automatically run away?
			var attackerAsTarget = Target.FromActor(attacker);
			var hasValidWeapons = false;
			for (var i = 0; i < allAttackBases.Length; i++)
			{
				var ab = allAttackBases[i];
				if (!ab.IsTraitDisabled && ab.HasAnyValidWeapons(attackerAsTarget))
				{
					hasValidWeapons = true;
					break;
				}
			}

			if (!hasValidWeapons)
				return;

			// Mobile units with AllowMovement (retail CanApproachTarget=yes) move into range to retaliate against visible attackers.
			var allowRetaliateMove = CanMove && Stance >= UnitStance.ReturnFire;

			// Respect AutoAttack priorities.
			var target = attackerAsTarget;
			if (Stance > UnitStance.ReturnFire)
			{
				var autoTarget = ScanForTarget(self, AllowMove, true);

				if (autoTarget.Type != TargetType.Invalid)
				{
					target = autoTarget;
					if (autoTarget.Type == TargetType.Actor)
						attacker = autoTarget.Actor;
					else if (autoTarget.Type == TargetType.FrozenActor && autoTarget.FrozenActor.Actor != null)
						attacker = autoTarget.FrozenActor.Actor;
				}
			}

			Aggressor = attacker;

			Attack(target, allowRetaliateMove);
		}

		void INotifyIdle.TickIdle(Actor self)
		{
			if (IsTraitDisabled || !Info.ScanOnIdle || Stance < UnitStance.Defend)
				return;

			var allowTurn = Info.AllowTurning && Stance > UnitStance.HoldFire;
			ScanAndAttack(self, AllowMove, allowTurn);
		}

		void ITick.Tick(Actor self)
		{
			if (IsTraitDisabled)
				return;

			if (nextScanTime > 0)
				--nextScanTime;
		}

		static bool HasActiveArmament(AttackBase ab)
		{
			var armaments = ab.Armaments;
			if (armaments is Armament[] array)
			{
				for (var i = 0; i < array.Length; i++)
					if (!array[i].IsTraitDisabled && !array[i].IsTraitPaused)
						return true;

				return false;
			}

			foreach (var a in armaments)
				if (!a.IsTraitDisabled && !a.IsTraitPaused)
					return true;

			return false;
		}

		public Target ScanForTarget(Actor self, bool allowMove, bool allowTurn, bool ignoreScanInterval = false)
		{
			if (!ignoreScanInterval && nextScanTime > 0)
				return Target.Invalid;

			var hasActiveAttackBase = false;
			for (var i = 0; i < allAttackBases.Length; i++)
			{
				if (!allAttackBases[i].IsTraitDisabled)
				{
					hasActiveAttackBase = true;
					break;
				}
			}

			if (!hasActiveAttackBase)
				return Target.Invalid;

			if (!ignoreScanInterval)
				nextScanTime = self.World.SharedRandom.Next(Info.MinimumScanTimeInterval, Info.MaximumScanTimeInterval);

			var anyUsableArmament = false;
			for (var i = 0; i < allAttackBases.Length; i++)
			{
				var ab = allAttackBases[i];
				if (!ab.IsTraitDisabled && HasActiveArmament(ab))
				{
					anyUsableArmament = true;
					break;
				}
			}

			if (!anyUsableArmament)
				return Target.Invalid;

			for (var i = 0; i < overrideAutoTarget.Length; i++)
				if (overrideAutoTarget[i].TryGetAutoTargetOverride(self, out var existingTarget))
					return existingTarget;

			for (var i = 0; i < allAttackBases.Length; i++)
			{
				var ab = allAttackBases[i];
				if (ab.IsTraitDisabled)
					continue;

				// If we can't attack right now, there's no need to try and find a target.
				var attackStances = ab.UnforcedAttackTargetStances();
				if (attackStances != PlayerRelationship.None && HasActiveArmament(ab))
				{
					var range = Info.ScanRadius > 0 ? WDist.FromCells(Info.ScanRadius) : ab.GetMaximumRange();
					var target = ChooseTarget(self, ab, attackStances, range, allowMove, allowTurn);
					if (target.Type != TargetType.Invalid)
						return target;
				}
			}

			return Target.Invalid;
		}

		public Target ScanForTargetForAttackBase(Actor self, AttackBase ab, bool allowMove, bool allowTurn)
		{
			if (IsTraitDisabled || ab.IsTraitDisabled || Stance < UnitStance.Defend)
				return Target.Invalid;

			var attackStances = ab.UnforcedAttackTargetStances();
			if (attackStances == PlayerRelationship.None || !HasActiveArmament(ab))
				return Target.Invalid;

			for (var i = 0; i < overrideAutoTarget.Length; i++)
				if (overrideAutoTarget[i].TryGetAutoTargetOverride(self, out var existingTarget)
					&& ab.HasValidArmamentForTarget(existingTarget, false, !allowMove))
					return existingTarget;

			var range = Info.ScanRadius > 0 ? WDist.FromCells(Info.ScanRadius) : ab.GetMaximumRange();
			return ChooseTarget(self, ab, attackStances, range, allowMove, allowTurn);
		}

		public Target ScanForTargetExcluding(Actor self, AttackBase ab, IReadOnlyList<Actor> excludedActors, bool allowMove, bool allowTurn)
		{
			if (IsTraitDisabled || ab.IsTraitDisabled || Stance <= UnitStance.ReturnFire)
				return Target.Invalid;

			var attackStances = ab.UnforcedAttackTargetStances();
			if (attackStances == PlayerRelationship.None || !HasActiveArmament(ab))
				return Target.Invalid;

			var range = Info.ScanRadius > 0 ? WDist.FromCells(Info.ScanRadius) : ab.GetMaximumRange();
			return ChooseTarget(self, ab, attackStances, range, allowMove, allowTurn, excludedActors);
		}

		public void ScanAndAttack(Actor self, bool allowMove, bool allowTurn)
		{
			var target = ScanForTarget(self, allowMove, allowTurn);
			if (target.Type != TargetType.Invalid)
				Attack(target, allowMove);
		}

		void Attack(in Target target, bool allowMove)
		{
			for (var i = 0; i < allAttackBases.Length; i++)
			{
				var ab = allAttackBases[i];
				if (!ab.IsTraitDisabled && ab.HasValidArmamentForTarget(target, false, false))
				{
					ab.AttackTarget(target, AttackSource.AutoTarget, false, allowMove);
					return;
				}
			}
		}

		public bool HasValidTargetPriority(Actor self, Player owner, BitSet<TargetableType> targetTypes)
		{
			if (owner == null || Stance <= UnitStance.ReturnFire)
				return false;

			var relationship = self.Owner.RelationshipWith(owner);
			for (var i = 0; i < sortedTargetPriorities.Length; i++)
			{
				var atp = sortedTargetPriorities[i];
				if (atp.IsTraitDisabled)
					continue;

				var ati = atp.Info;
				if (!ati.ValidRelationships.HasRelationship(relationship))
					continue;

				if (!ati.ValidTargets.Overlaps(targetTypes) || ati.InvalidTargets.Overlaps(targetTypes))
					continue;

				return true;
			}

			return false;
		}

		Target ChooseTarget(
			Actor self, AttackBase ab, PlayerRelationship attackStances, WDist scanRange,
			bool allowMove, bool allowTurn, IReadOnlyList<Actor> excludedActors = null)
		{
			var chosenTarget = Target.Invalid;
			var chosenTargetPriority = int.MinValue;
			var chosenTargetRangeSq = long.MaxValue;

			var hasEnabledPriority = false;
			for (var i = 0; i < sortedTargetPriorities.Length; i++)
			{
				if (!sortedTargetPriorities[i].IsTraitDisabled)
				{
					hasEnabledPriority = true;
					break;
				}
			}

			if (!hasEnabledPriority)
				return chosenTarget;

			var selfPos = self.CenterPosition;
			var selfOwner = self.Owner;

			void ConsiderCandidate(in Target target, Player owner, BitSet<TargetableType> targetTypes)
			{
				var relationship = selfOwner.RelationshipWith(owner);
				var bestPriority = int.MinValue;
				var foundPriority = false;

				// sortedTargetPriorities is sorted descending by Priority, so we can stop as soon as we match or drop below chosenTargetPriority.
				for (var i = 0; i < sortedTargetPriorities.Length; i++)
				{
					var atp = sortedTargetPriorities[i];
					if (atp.IsTraitDisabled)
						continue;

					var ati = atp.Info;
					if (ati.Priority < chosenTargetPriority)
						break;

					if (!ati.ValidRelationships.HasRelationship(relationship))
						continue;

					if (!ati.ValidTargets.Overlaps(targetTypes) || ati.InvalidTargets.Overlaps(targetTypes))
						continue;

					bestPriority = ati.Priority;
					foundPriority = true;
					break;
				}

				if (!foundPriority)
					return;

				// Make sure that we can actually fire on the actor
				if (!ab.HasValidArmamentForTarget(target, false, !allowMove))
					return;

				if (!allowTurn && !ab.TargetInFiringArc(self, target, ab.Info.FacingTolerance))
					return;

				// Evaluate whether we want to target this actor using its nearest targetable footprint position
				var targetRangeSq = ClosestHorizontalDistanceSquared(target, selfPos);
				if (chosenTarget.Type == TargetType.Invalid || chosenTargetPriority < bestPriority
					|| (chosenTargetPriority == bestPriority && targetRangeSq < chosenTargetRangeSq))
				{
					chosenTarget = target;
					chosenTargetPriority = bestPriority;
					chosenTargetRangeSq = targetRangeSq;
				}
			}

			// Pad spatial box so multi-cell buildings (e.g. 4x4 ConYard/Shipyard, 5x3 War Factory)
			// whose edge TargetablePositions fall within scanRange are never missed by CenterPosition filtering.
			var footprintPad = Math.Max(self.World.ActorMap.LargestActorRadius.Length, WDist.FromCells(3).Length);
			var boxDelta = new WVec(scanRange.Length + footprintPad, scanRange.Length + footprintPad, 0);
			foreach (var actor in self.World.ActorMap.ActorsInBox(selfPos - boxDelta, selfPos + boxDelta))
			{
				// PERF: Most units can only attack enemy units. If this is the case but the target is not an enemy, we
				// can bail early and avoid the more expensive targeting checks and armament selection.
				if (attackStances == PlayerRelationship.Enemy && !actor.AppearsHostileTo(self))
					continue;

				if (excludedActors != null && ContainsActor(excludedActors, actor))
					continue;

				var target = Target.FromActor(actor);
				if (!target.IsInRange(selfPos, scanRange))
					continue;

				var targetTypes = actor.GetEnabledTargetTypes();
				if (PreventsAutoTarget(self, actor) || !actor.CanBeViewedByPlayer(selfOwner))
					continue;

				var effectiveOwner = actor.EffectiveOwner;
				var apparentOwner = !ignoresDisguise && !selfOwner.IsAlliedWith(actor.Owner) && effectiveOwner != null && effectiveOwner.Disguised
					? effectiveOwner.Owner
					: actor.Owner;
				ConsiderCandidate(target, apparentOwner, targetTypes);
			}

			if ((allowMove || ab.Info.TargetFrozenActors) && selfOwner.FrozenActorLayer != null)
			{
				var isBot = selfOwner.IsBot;
				foreach (var frozen in selfOwner.FrozenActorLayer.FrozenActorsInCircle(self.World, selfPos, scanRange))
				{
					if (attackStances == PlayerRelationship.Enemy && selfOwner.RelationshipWith(frozen.Owner) == PlayerRelationship.Ally)
						continue;

					// Bot-controlled units aren't yet capable of understanding visibility changes
					// Prevent that bot-controlled units endlessly fire at frozen actors.
					if (isBot && frozen.Actor == null)
						continue;

					var target = Target.FromFrozenActor(frozen);
					ConsiderCandidate(target, frozen.Owner, frozen.TargetTypes);
				}
			}

			return chosenTarget;
		}

		static long ClosestHorizontalDistanceSquared(in Target target, WPos origin)
		{
			var best = long.MaxValue;
			foreach (var pos in target.Positions)
			{
				var distSq = (pos - origin).HorizontalLengthSquared;
				if (distSq < best)
					best = distSq;
			}

			return best != long.MaxValue ? best : (target.CenterPosition - origin).HorizontalLengthSquared;
		}

		static bool ContainsActor(IReadOnlyList<Actor> list, Actor actor)
		{
			for (var i = 0; i < list.Count; i++)
				if (list[i] == actor)
					return true;

			return false;
		}

		static bool PreventsAutoTarget(Actor attacker, Actor target)
		{
			foreach (var deat in target.TraitsImplementing<IDisableEnemyAutoTarget>())
				if (deat.DisableEnemyAutoTarget(target, attacker))
					return true;

			return false;
		}
	}

	public class StanceInit : ValueActorInit<UnitStance>, ISingleInstanceInit
	{
		public StanceInit(TraitInfo info, UnitStance value)
			: base(info, value) { }
	}
}
