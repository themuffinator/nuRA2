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
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Activities;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Allows this unit to enter a friendly Yuri Grinder structure for cash recycling.")]
	public sealed class GrindableInfo : ConditionalTraitInfo
	{
		[Desc("Override cash value refunded when ground. Negative uses Valued.Cost.")]
		public readonly int CustomRefundValue = -1;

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

		public Grindable(GrindableInfo info)
			: base(info) { }

		IEnumerable<IOrderTargeter> IIssueOrder.Orders
		{
			get
			{
				if (IsTraitDisabled)
					yield break;

				yield return new EnterAlliedActorTargeter<GrinderInfo>(
					OrderName,
					5,
					Info.EnterCursor,
					Info.EnterBlockedCursor,
					(target, _) => CanEnter(target),
					_ => true);
			}
		}

		Order IIssueOrder.IssueOrder(Actor self, IOrderTargeter order, in Target target, bool queued)
		{
			if (order.OrderID != OrderName)
				return null;

			return new Order(order.OrderID, self, target, queued);
		}

		static bool CanEnter(Actor target)
		{
			var grinder = target.TraitOrDefault<Grinder>();
			return grinder != null && !grinder.IsTraitDisabled;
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
