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
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Allows this infantry unit to enter and occupy Garrisonable civilian structures.")]
	public class GarrisonerInfo : ConditionalTraitInfo
	{
		[GrantedConditionReference]
		[Desc("Condition granted to this unit while garrisoned inside a building.")]
		public readonly string GarrisonCondition = "in-garrison";

		[Desc("Custom pip color type displayed in WithGarrisonPipsDecoration.")]
		public readonly string CustomPipType = null;

		[Desc("Optional muzzle flash image override played at building windows when this occupant fires (e.g. ucflash, uccons, ucinit).")]
		public readonly string MuzzleImage = null;

		[CursorReference]
		[Desc("Cursor displayed when the building can be garrisoned.")]
		public readonly string EnterCursor = "enter";

		[CursorReference]
		[Desc("Cursor displayed when the building is full or too damaged to garrison.")]
		public readonly string EnterBlockedCursor = "enter-blocked";

		[VoiceReference]
		[Desc("Voice played when ordered to garrison a building.")]
		public readonly string Voice = "Move";

		[Desc("Color of the target line when ordered to garrison a building.")]
		public readonly Color TargetLineColor = Color.Green;

		public override object Create(ActorInitializer init) { return new Garrisoner(this); }
	}

	public class Garrisoner : ConditionalTrait<GarrisonerInfo>, IIssueOrder, IResolveOrder, IOrderVoice, IAttackerRedirect, IRangeBonus
	{
		public const string EnterOrderID = "EnterGarrison";

		readonly IOrderTargeter[] orders;
		int garrisonConditionToken = Actor.InvalidConditionToken;
		WDist garrisonRangeBonus = WDist.Zero;

		public Actor GarrisonBuilding { get; private set; }

		Actor IAttackerRedirect.RedirectAttacker(Actor self) => GarrisonBuilding;

		WDist IRangeBonus.GetRangeBonus() => GarrisonBuilding != null ? garrisonRangeBonus : WDist.Zero;

		public Garrisoner(GarrisonerInfo info)
			: base(info)
		{
			orders = [new EnterGarrisonOrderTargeter(info)];
		}

		internal void OnEnteredGarrison(Actor self, Actor building)
		{
			GarrisonBuilding = building;
			garrisonRangeBonus = ComputeGarrisonRangeBonus(self, building);

			if (garrisonConditionToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.GarrisonCondition))
				garrisonConditionToken = self.GrantCondition(Info.GarrisonCondition);
		}

		internal void OnExitedGarrison(Actor self)
		{
			GarrisonBuilding = null;
			garrisonRangeBonus = WDist.Zero;

			if (garrisonConditionToken != Actor.InvalidConditionToken)
				garrisonConditionToken = self.RevokeCondition(garrisonConditionToken);
		}

		static WDist ComputeGarrisonRangeBonus(Actor self, Actor building)
		{
			var attackGarrison = building?.TraitOrDefault<AttackGarrison>();
			if (attackGarrison == null || attackGarrison.Info.OccupyWeaponRange <= WDist.Zero)
				return WDist.Zero;

			var targetRange = attackGarrison.GetRetailOccupyRange(building);
			foreach (var arm in self.TraitsImplementing<Armament>())
			{
				if (attackGarrison.Info.Armaments.Contains(arm.Info.Name))
					return new WDist(targetRange.Length - arm.Weapon.Range.Length);
			}

			return WDist.Zero;
		}

		IEnumerable<IOrderTargeter> IIssueOrder.Orders => IsTraitDisabled ? [] : orders;

		Order IIssueOrder.IssueOrder(Actor self, IOrderTargeter order, in Target target, bool queued)
		{
			if (order.OrderID == EnterOrderID)
				return new Order(order.OrderID, self, target, queued);

			return null;
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			if (order.OrderString != EnterOrderID || IsTraitDisabled)
				return;

			var target = order.Target;
			if (target.Type == TargetType.Invalid && target.Actor != null && !target.Actor.IsDead && !target.Actor.Disposed && target.Actor.IsInWorld)
			{
				// Recover from an actor generation bump caused by another friendly unit entering or evacuating
				// this building while the order was in flight.
				var staleGarrisonable = target.Actor.TraitOrDefault<Garrisonable>();
				if (staleGarrisonable != null && staleGarrisonable.CanEnter(self))
					target = Target.FromActor(target.Actor);
			}

			if (target.Type != TargetType.Actor && target.Type != TargetType.FrozenActor)
				return;

			if (target.Type == TargetType.Actor)
			{
				if (target.Actor == self)
					return;

				var garrisonable = target.Actor.TraitOrDefault<Garrisonable>();
				if (garrisonable == null || !garrisonable.CanEnter(self))
					return;
			}

			self.QueueActivity(order.Queued, new EnterGarrison(self, target, Info.TargetLineColor));
			self.ShowTargetLines();
		}

		string IOrderVoice.VoicePhraseForOrder(Actor self, Order order)
		{
			if (order.OrderString != EnterOrderID || IsTraitDisabled)
				return null;

			if (order.Target.Type == TargetType.Actor)
			{
				var garrisonable = order.Target.Actor.TraitOrDefault<Garrisonable>();
				if (garrisonable == null || !garrisonable.CanEnter(self))
					return null;
			}

			return Info.Voice;
		}

		sealed class EnterGarrisonOrderTargeter : UnitOrderTargeter
		{
			readonly GarrisonerInfo info;

			public EnterGarrisonOrderTargeter(GarrisonerInfo info)
				: base(EnterOrderID, 7, info.EnterCursor, targetEnemyUnits: false, targetAllyUnits: true)
			{
				this.info = info;
				ForceAttack = false;
			}

			public override bool CanTargetActor(Actor self, Actor target, TargetModifiers modifiers, ref string cursor)
			{
				var garrisonable = target.TraitOrDefault<Garrisonable>();
				if (garrisonable == null || !garrisonable.CanTargetForGarrison(self))
					return false;

				cursor = garrisonable.CanEnter(self) ? info.EnterCursor : info.EnterBlockedCursor;
				return true;
			}

			public override bool CanTargetFrozenActor(Actor self, FrozenActor target, TargetModifiers modifiers, ref string cursor)
			{
				var mc = self.TraitOrDefault<MindControllable>();
				if (mc != null && mc.Master != null)
					return false;

				var garrisonable = target.Info.TraitInfoOrDefault<GarrisonableInfo>();
				if (garrisonable == null)
					return false;

				if (!target.Owner.NonCombatant && target.Owner != self.Owner)
					return false;

				cursor = info.EnterCursor;
				return true;
			}
		}
	}
}
