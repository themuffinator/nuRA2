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

using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Allows an actor to be driven berserk by Chaos Drone psychedelic gas, uncontrollably attacking the nearest combat unit including allies.")]
	public sealed class BerserkableInfo : ConditionalTraitInfo
	{
		[GrantedConditionReference]
		[Desc("Condition granted while this actor is berserk.")]
		public readonly string Condition = "berserk";

		[Desc("Radius within which a berserk unit scans for its nearest target.")]
		public readonly WDist ScanRadius = WDist.FromCells(8);

		[Desc("Ticks between berserk retarget checks.")]
		public readonly int RetargetInterval = 15;

		[Desc("Target types ignored by berserk units (retail CAOS BerserkFriendly = yes).")]
		public readonly BitSet<TargetableType> IgnoredTargetTypes = new("BerserkFriendly");

		public override object Create(ActorInitializer init) { return new Berserkable(this); }
	}

	public sealed class Berserkable : ConditionalTrait<BerserkableInfo>, ITick, ISync
	{
		[VerifySync]
		public int RemainingTicks { get; private set; }

		[VerifySync]
		int retargetTicks;

		int conditionToken = Actor.InvalidConditionToken;

		public bool IsBerserk => RemainingTicks > 0;

		public Berserkable(BerserkableInfo info)
			: base(info) { }

		public void TriggerBerserk(Actor self, int duration)
		{
			if (IsTraitDisabled || self.IsDead || self.Disposed || !self.IsInWorld || duration <= 0)
				return;

			var temporal = self.TraitOrDefault<TemporalErasable>();
			if (temporal != null && temporal.IsFrozen)
				return;

			var wasBerserk = RemainingTicks > 0;
			if (duration > RemainingTicks)
				RemainingTicks = duration;

			retargetTicks = 0;

			if (!wasBerserk)
				self.CancelActivity();

			if (!string.IsNullOrEmpty(Info.Condition) && conditionToken == Actor.InvalidConditionToken)
				conditionToken = self.GrantCondition(Info.Condition);
		}

		void ClearBerserk(Actor self)
		{
			RemainingTicks = 0;
			retargetTicks = 0;

			if (conditionToken != Actor.InvalidConditionToken)
				conditionToken = self.RevokeCondition(conditionToken);
		}

		void ITick.Tick(Actor self)
		{
			if (RemainingTicks <= 0)
				return;

			if (IsTraitDisabled || self.IsDead || !self.IsInWorld)
			{
				ClearBerserk(self);
				return;
			}

			var temporal = self.TraitOrDefault<TemporalErasable>();
			if (temporal != null && temporal.IsFrozen)
				return;

			RemainingTicks--;
			if (RemainingTicks <= 0)
			{
				ClearBerserk(self);
				return;
			}

			if (retargetTicks > 0)
			{
				retargetTicks--;
				return;
			}

			retargetTicks = Info.RetargetInterval;
			AttackNearestTarget(self);
		}

		void AttackNearestTarget(Actor self)
		{
			AttackBase attack = null;
			foreach (var a in self.TraitsImplementing<AttackBase>())
			{
				if (!a.IsTraitDisabled && !a.IsTraitPaused)
				{
					attack = a;
					break;
				}
			}

			if (attack == null)
				return;

			Actor nearest = null;
			var bestDistSq = long.MaxValue;
			var selfPos = self.CenterPosition;

			foreach (var candidate in self.World.FindActorsInCircle(selfPos, Info.ScanRadius))
			{
				if (candidate == self || candidate.IsDead || candidate.Disposed || !candidate.IsInWorld)
					continue;

				if (candidate.Owner.NonCombatant)
					continue;

				if (!Info.IgnoredTargetTypes.IsEmpty && candidate.GetEnabledTargetTypes().Overlaps(Info.IgnoredTargetTypes))
					continue;

				// Respect stealth/cloak and owner shroud deterministically (never call client-local World.FogObscures in synced simulation)
				if (!candidate.CanBeViewedByPlayer(self.Owner))
					continue;

				var target = Target.FromActor(candidate);
				if (!attack.HasAnyValidWeapons(target))
					continue;

				var distSq = (candidate.CenterPosition - selfPos).LengthSquared;
				if (distSq < bestDistSq || (distSq == bestDistSq && (nearest == null || candidate.ActorID < nearest.ActorID)))
				{
					bestDistSq = distSq;
					nearest = candidate;
				}
			}

			if (nearest != null)
				attack.AttackTarget(Target.FromActor(nearest), AttackSource.AutoTarget, queued: false, allowMove: true, forceAttack: true);
		}

		protected override void TraitDisabled(Actor self)
		{
			ClearBerserk(self);
		}
	}
}
