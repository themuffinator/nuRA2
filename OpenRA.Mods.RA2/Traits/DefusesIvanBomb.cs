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
using OpenRA.Activities;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Allows this actor (e.g. Engineer) to walk up to and defuse Crazy Ivan bombs attached to units and structures.")]
	public class DefusesIvanBombInfo : ConditionalTraitInfo, Requires<IMoveInfo>
	{
		[Desc("Maximum distance from the target to defuse the bomb.")]
		public readonly WDist Range = new(1536);

		[CursorReference]
		public readonly string Cursor = "remove-bomb";

		[VoiceReference]
		public readonly string Voice = "Action";

		[Desc("Color of the target line when ordered to defuse a bomb.")]
		public readonly Color TargetLineColor = Color.Yellow;

		public override object Create(ActorInitializer init) { return new DefusesIvanBomb(this); }
	}

	public class DefusesIvanBomb : ConditionalTrait<DefusesIvanBombInfo>, IIssueOrder, IResolveOrder, IOrderVoice
	{
		public const string DefuseOrderID = "DefuseIvanBomb";

		readonly IOrderTargeter[] orders;

		public DefusesIvanBomb(DefusesIvanBombInfo info)
			: base(info)
		{
			orders = [new DefuseBombOrderTargeter(info)];
		}

		IEnumerable<IOrderTargeter> IIssueOrder.Orders => IsTraitDisabled ? [] : orders;

		Order IIssueOrder.IssueOrder(Actor self, IOrderTargeter order, in Target target, bool queued)
		{
			if (order.OrderID == DefuseOrderID)
				return new Order(order.OrderID, self, target, queued);

			return null;
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			if (order.OrderString != DefuseOrderID || IsTraitDisabled || order.Target.Type != TargetType.Actor || order.Target.Actor == self)
				return;

			self.QueueActivity(order.Queued, new DefuseIvanBombActivity(this, order.Target, Info.Range, Info.TargetLineColor));
			self.ShowTargetLines();
		}

		string IOrderVoice.VoicePhraseForOrder(Actor self, Order order)
		{
			return order.OrderString == DefuseOrderID ? Info.Voice : null;
		}

		sealed class DefuseBombOrderTargeter : UnitOrderTargeter
		{
			public DefuseBombOrderTargeter(DefusesIvanBombInfo info)
				: base(DefuseOrderID, 8, info.Cursor, targetEnemyUnits: true, targetAllyUnits: true)
			{
				ForceAttack = false;
			}

			public override bool CanTargetActor(Actor self, Actor target, TargetModifiers modifiers, ref string cursor)
			{
				if (target == self)
					return false;

				var bombable = target.TraitOrDefault<IvanBombable>();
				return bombable != null && !bombable.IsTraitDisabled && bombable.HasBomb;
			}

			public override bool CanTargetFrozenActor(Actor self, FrozenActor target, TargetModifiers modifiers, ref string cursor)
			{
				return false;
			}
		}

		sealed class DefuseIvanBombActivity : Activity
		{
			readonly DefusesIvanBomb trait;
			readonly Target target;
			readonly WDist range;
			readonly Color targetLineColor;
			CPos? lastAttemptedCell;

			public DefuseIvanBombActivity(DefusesIvanBomb trait, in Target target, WDist range, Color targetLineColor)
			{
				this.trait = trait;
				this.target = target;
				this.range = range;
				this.targetLineColor = targetLineColor;
			}

			public override bool Tick(Actor self)
			{
				if (IsCanceling || trait.IsTraitDisabled || !target.IsValidFor(self) || target.Type != TargetType.Actor || target.Actor == self)
					return true;

				var bombable = target.Actor.TraitOrDefault<IvanBombable>();
				if (bombable == null || bombable.IsTraitDisabled || !bombable.HasBomb)
					return true;

				var isBuilding = target.Actor.Info.HasTraitInfo<BuildingInfo>();
				var inRange = target.IsInRange(self.CenterPosition, range)
					|| (isBuilding && Common.Util.AdjacentCells(self.World, target).Contains(self.Location));

				if (!inRange)
				{
					var targetCell = target.Actor.Location;
					if (lastAttemptedCell == targetCell)
						return true;

					lastAttemptedCell = targetCell;
					if (isBuilding)
						QueueChild(new MoveAdjacentTo(self, target, targetLineColor: targetLineColor));
					else
					{
						var move = self.Trait<IMove>();
						QueueChild(move.MoveWithinRange(target, range, targetLineColor: targetLineColor));
					}

					return false;
				}

				bombable.Defuse(self);
				return true;
			}

			public override IEnumerable<TargetLineNode> TargetLineNodes(Actor self)
			{
				yield return new TargetLineNode(target, targetLineColor);
			}
		}
	}
}
