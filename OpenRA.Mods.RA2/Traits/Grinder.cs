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
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Yuri's Grinder structure: recycles friendly and mind-controlled units for a cash refund.")]
	public sealed class GrinderInfo : ConditionalTraitInfo
	{
		[Desc("Percentage of the unit's Valued.Cost refunded when ground.")]
		public readonly int RefundPercentage = 100;

		[Desc("Sound played when a unit enters the Grinder (retail GrinderGrinding = bgrinda.wav).")]
		public readonly string GrindSound = "bgrinda.wav";

		[SequenceReference]
		[Desc("Optional custom building sequence played while grinding a unit.")]
		public readonly string ActiveSequence = "active";

		[GrantedConditionReference]
		[Desc("Optional condition granted while the grinding animation is playing so idle overlays can hide cleanly.")]
		public readonly string GrindingCondition = "grinding";

		public override object Create(ActorInitializer init) { return new Grinder(this); }
	}

	public sealed class Grinder : ConditionalTrait<GrinderInfo>
	{
		int grindingToken = Actor.InvalidConditionToken;

		public Grinder(GrinderInfo info)
			: base(info) { }

		public bool CanAccept(Actor self, Actor candidate)
		{
			if (IsTraitDisabled || self.IsDead || self.Disposed || self.WillDispose || !self.IsInWorld
				|| candidate == null || candidate.IsDead || candidate.Disposed || candidate.WillDispose || !candidate.IsInWorld)
				return false;

			if (candidate.Owner != self.Owner)
				return false;

			var selfTemporal = self.TraitOrDefault<TemporalErasable>();
			if (selfTemporal != null && selfTemporal.IsFrozen)
				return false;

			var candTemporal = candidate.TraitOrDefault<TemporalErasable>();
			if (candTemporal != null && candTemporal.IsFrozen)
				return false;

			var grindable = candidate.TraitOrDefault<Grindable>();
			return grindable != null && !grindable.IsTraitDisabled;
		}

		static long ResolveUnitRefundValue(Actor actor, Grindable grindable)
		{
			if (grindable != null && grindable.Info.CustomRefundValue >= 0)
				return grindable.Info.CustomRefundValue;

			long cost = actor.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 0;
			var pct = grindable != null ? System.Math.Clamp(grindable.Info.RefundPercentage, 0, 100) : 100;
			return cost * pct / 100L;
		}

		public int GrindUnit(Actor self, Actor unit)
		{
			if (!CanAccept(self, unit))
				return 0;

			var grindable = unit.Trait<Grindable>();
			var baseValue = ResolveUnitRefundValue(unit, grindable);

			// Also include passenger value when recycling loaded transports so passengers are never silently vaporized for $0
			var cargo = unit.TraitOrDefault<Cargo>();
			if (cargo != null)
			{
				foreach (var passenger in cargo.Passengers)
				{
					if (passenger.IsDead || passenger.Disposed)
						continue;

					var pGrindable = passenger.TraitOrDefault<Grindable>();
					baseValue += ResolveUnitRefundValue(passenger, pGrindable);

					var pMc = passenger.TraitOrDefault<MindControllable>();
					if (pMc != null && pMc.Master != null)
						pMc.UnlinkMaster(passenger, pMc.Master);
				}
			}

			var refund = (int)System.Math.Min(int.MaxValue, baseValue * Info.RefundPercentage / 100L);
			if (refund > 0)
				self.Owner.PlayerActor.TraitOrDefault<PlayerResources>()?.GiveCash(refund);

			if (!string.IsNullOrEmpty(Info.GrindSound))
				Game.Sound.Play(SoundType.World, Info.GrindSound, self.CenterPosition);

			var wsb = self.TraitOrDefault<WithSpriteBody>();
			if (wsb != null && !string.IsNullOrEmpty(Info.ActiveSequence) && wsb.DefaultAnimation.HasSequence(Info.ActiveSequence))
			{
				if (!string.IsNullOrEmpty(Info.GrindingCondition) && grindingToken == Actor.InvalidConditionToken)
					grindingToken = self.GrantCondition(Info.GrindingCondition);

				wsb.PlayCustomAnimation(self, Info.ActiveSequence, () =>
				{
					if (!self.Disposed && grindingToken != Actor.InvalidConditionToken)
						grindingToken = self.RevokeCondition(grindingToken);
				});
			}

			// Unlink any mind-control master cleanly so the unit is recycled without reverting to its original owner.
			var mc = unit.TraitOrDefault<MindControllable>();
			if (mc != null && mc.Master != null)
				mc.UnlinkMaster(unit, mc.Master);

			unit.Dispose();
			return refund;
		}

		protected override void TraitDisabled(Actor self)
		{
			if (!self.Disposed && grindingToken != Actor.InvalidConditionToken)
				grindingToken = self.RevokeCondition(grindingToken);
		}
	}
}
