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
using OpenRA.Activities;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Allows this unit (e.g. Attack Dog) to rush an enemy-garrisoned civilian building and clear the occupants inside.")]
	public class ClearsGarrisonInfo : ConditionalTraitInfo, Requires<IMoveInfo>
	{
		[Desc("Range from the building to flush out and eliminate occupants.")]
		public readonly WDist Range = new(1792);

		[CursorReference]
		public readonly string Cursor = "attack";

		[VoiceReference]
		public readonly string Voice = "Attack";

		[Desc("Sound played when clearing a garrisoned building.")]
		public readonly string ClearSound = "idogatta.wav";

		[Desc("Damage types inflicted on the cleared occupants.")]
		public readonly BitSet<DamageType> DamageTypes = new("BulletDeath");

		[Desc("Color of the target line.")]
		public readonly Color TargetLineColor = Color.Crimson;

		public override object Create(ActorInitializer init) { return new ClearsGarrison(this); }
	}

	public class ClearsGarrison : ConditionalTrait<ClearsGarrisonInfo>, IIssueOrder, IResolveOrder, IOrderVoice
	{
		public const string ClearOrderID = "ClearGarrison";

		readonly IOrderTargeter[] orders;

		public ClearsGarrison(ClearsGarrisonInfo info)
			: base(info)
		{
			orders = [new ClearGarrisonOrderTargeter(info)];
		}

		IEnumerable<IOrderTargeter> IIssueOrder.Orders => IsTraitDisabled ? [] : orders;

		Order IIssueOrder.IssueOrder(Actor self, IOrderTargeter order, in Target target, bool queued)
		{
			if (order.OrderID == ClearOrderID)
				return new Order(order.OrderID, self, target, queued);

			return null;
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			if (order.OrderString != ClearOrderID || IsTraitDisabled || order.Target.Type != TargetType.Actor || order.Target.Actor == self)
				return;

			self.QueueActivity(order.Queued, new ClearGarrisonActivity(this, order.Target, Info));
			self.ShowTargetLines();
		}

		string IOrderVoice.VoicePhraseForOrder(Actor self, Order order)
		{
			return order.OrderString == ClearOrderID ? Info.Voice : null;
		}

		sealed class ClearGarrisonOrderTargeter : UnitOrderTargeter
		{
			public ClearGarrisonOrderTargeter(ClearsGarrisonInfo info)
				: base(ClearOrderID, 6, info.Cursor, targetEnemyUnits: true, targetAllyUnits: false)
			{
				ForceAttack = false;
			}

			public override bool CanTargetActor(Actor self, Actor target, TargetModifiers modifiers, ref string cursor)
			{
				var garrisonable = target.TraitOrDefault<Garrisonable>();
				return garrisonable != null && !garrisonable.IsTraitDisabled && !garrisonable.IsEmpty
					&& self.Owner.RelationshipWith(target.Owner) == PlayerRelationship.Enemy;
			}

			public override bool CanTargetFrozenActor(Actor self, FrozenActor target, TargetModifiers modifiers, ref string cursor)
			{
				return false;
			}
		}

		sealed class ClearGarrisonActivity : Activity
		{
			readonly ClearsGarrison trait;
			readonly Target target;
			readonly ClearsGarrisonInfo info;
			CPos? lastAttemptedCell;

			public ClearGarrisonActivity(ClearsGarrison trait, in Target target, ClearsGarrisonInfo info)
			{
				this.trait = trait;
				this.target = target;
				this.info = info;
			}

			public override bool Tick(Actor self)
			{
				if (IsCanceling || trait.IsTraitDisabled || !target.IsValidFor(self) || target.Type != TargetType.Actor)
					return true;

				var garrisonable = target.Actor.TraitOrDefault<Garrisonable>();
				if (garrisonable == null || garrisonable.IsTraitDisabled || garrisonable.IsEmpty
					|| self.Owner.RelationshipWith(target.Actor.Owner) != PlayerRelationship.Enemy)
					return true;

				var inRange = target.IsInRange(self.CenterPosition, info.Range);
				if (!inRange)
				{
					foreach (var cell in Common.Util.AdjacentCells(self.World, target))
					{
						if (cell == self.Location)
						{
							inRange = true;
							break;
						}
					}
				}

				if (!inRange)
				{
					var targetCell = target.Actor.Location;
					if (lastAttemptedCell == targetCell)
						return true;

					lastAttemptedCell = targetCell;
					QueueChild(new MoveAdjacentTo(self, target, targetLineColor: info.TargetLineColor));
					return false;
				}

				if (!string.IsNullOrEmpty(info.ClearSound))
					Game.Sound.Play(SoundType.World, info.ClearSound, self.CenterPosition);

				garrisonable.KillOccupants(self, info.DamageTypes);
				return true;
			}

			public override IEnumerable<TargetLineNode> TargetLineNodes(Actor self)
			{
				yield return new TargetLineNode(target, info.TargetLineColor);
			}
		}
	}
}
