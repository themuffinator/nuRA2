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

using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Activities;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Allows this unit to enter a friendly Yuri Grinder structure for cash recycling.")]
	public sealed class GrindableInfo : ConditionalTraitInfo
	{
		[Desc("Override cash value refunded when ground. Negative uses Valued.Cost scaled by RefundPercentage.")]
		public readonly int CustomRefundValue = -1;

		[Desc("Percentage of Valued.Cost refunded when CustomRefundValue is negative (retail YR: 100 for vehicles, 50 for infantry).")]
		public readonly int RefundPercentage = 100;

		[CursorReference]
		public readonly string EnterCursor = "enter";

		[CursorReference]
		public readonly string EnterBlockedCursor = "enter-blocked";

		[VoiceReference]
		public readonly string Voice = "Move";

		public override object Create(ActorInitializer init) { return new Grindable(this); }
	}

	public sealed class Grindable : ConditionalTrait<GrindableInfo>, IIssueOrder, IResolveOrder, IOrderVoice
	{
		public const string OrderName = "EnterGrinder";

		readonly IOrderTargeter[] orders;

		public Grindable(GrindableInfo info)
			: base(info)
		{
			orders = [new EnterGrinderOrderTargeter(info)];
		}

		IEnumerable<IOrderTargeter> IIssueOrder.Orders => IsTraitDisabled ? [] : orders;

		Order IIssueOrder.IssueOrder(Actor self, IOrderTargeter order, in Target target, bool queued)
		{
			if (order.OrderID != OrderName)
				return null;

			return new Order(order.OrderID, self, target, queued);
		}

		sealed class EnterGrinderOrderTargeter : UnitOrderTargeter
		{
			readonly GrindableInfo info;

			public EnterGrinderOrderTargeter(GrindableInfo info)
				: base(OrderName, 7, info.EnterCursor, targetEnemyUnits: false, targetAllyUnits: true)
			{
				this.info = info;
				ForceAttack = false;
			}

			public override bool CanTargetActor(Actor self, Actor target, TargetModifiers modifiers, ref string cursor)
			{
				if (target.Owner != self.Owner)
					return false;

				var grinder = target.TraitOrDefault<Grinder>();
				if (grinder == null)
					return false;

				// Engineers repair damaged Grinders and enter undamaged Grinders to be recycled (retail YR parity).
				if (target.GetDamageState() > DamageState.Undamaged
					&& self.TraitsImplementing<InstantlyRepairs>().Any(r => !r.IsTraitDisabled))
					return false;

				cursor = grinder.CanAccept(target, self) ? info.EnterCursor : info.EnterBlockedCursor;
				return true;
			}

			public override bool CanTargetFrozenActor(Actor self, FrozenActor target, TargetModifiers modifiers, ref string cursor)
			{
				return false;
			}
		}

		string IOrderVoice.VoicePhraseForOrder(Actor self, Order order)
		{
			return order.OrderString == OrderName ? Info.Voice : null;
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			if (order.OrderString != OrderName || IsTraitDisabled)
				return;

			if (order.Target.Type != TargetType.Actor || order.Target.Actor == null)
				return;

			var grinder = order.Target.Actor.TraitOrDefault<Grinder>();
			if (grinder == null || !grinder.CanAccept(order.Target.Actor, self))
				return;

			self.QueueActivity(order.Queued, new EnterGrinder(self, order.Target));
			self.ShowTargetLines();
		}
	}
}
