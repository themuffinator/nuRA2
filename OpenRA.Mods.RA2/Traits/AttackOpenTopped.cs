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

using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Allows passengers inside a Cargo transport (Battle Fortress) or vehicle bunker (Tank Bunker) to fire their own armaments out of the carrier.")]
	public sealed class AttackOpenToppedInfo : AttackOmniInfo, Requires<CargoInfo>
	{
		[Desc("Armament names on passengers that are permitted to fire out of this open-topped carrier.")]
		public readonly FrozenSet<string> PassengerArmaments = new HashSet<string>
		{
			"primary",
			"secondary",
			"elite",
			"primary-elite",
			"secondary-elite",
			"deployed",
			"deployed-elite"
		}.ToFrozenSet();

		[Desc("Condition granted to passengers while loaded inside this carrier (e.g. for Tank Bunker range/ROF/damage bonus).")]
		public readonly string PassengerCondition = null;

		[Desc("Vertical offset applied to passenger shots fired from inside the carrier.")]
		public readonly int FireZOffset = 512;

		public override object Create(ActorInitializer init) { return new AttackOpenTopped(init.Self, this); }
	}

	public sealed class AttackOpenTopped : AttackOmni, INotifyPassengerEntered, INotifyPassengerExited
	{
		public new readonly AttackOpenToppedInfo Info;

		readonly List<Armament> passengerArmaments = [];
		readonly Dictionary<Actor, IFacing> passengerFacings = [];
		readonly Dictionary<Actor, IPositionable> passengerPositions = [];
		readonly Dictionary<Actor, int> passengerConditionTokens = [];
		INotifyAttack[] notifyAttacks;

		public AttackOpenTopped(Actor self, AttackOpenToppedInfo info)
			: base(self, info)
		{
			Info = info;
		}

		protected override void Created(Actor self)
		{
			notifyAttacks = self.TraitsImplementing<INotifyAttack>().ToArray();
			base.Created(self);
		}

		protected override Func<IEnumerable<Armament>> InitializeGetArmaments(Actor self)
		{
			var ownArmaments = self.TraitsImplementing<Armament>()
				.Where(a => Info.Armaments.Contains(a.Info.Name))
				.ToArray();

			return () => ownArmaments.Concat(passengerArmaments);
		}

		void INotifyPassengerEntered.OnPassengerEntered(Actor self, Actor passenger)
		{
			if (passenger.IsDead || passenger.Disposed)
				return;

			var facing = passenger.TraitOrDefault<IFacing>();
			if (facing != null)
				passengerFacings[passenger] = facing;

			var pos = passenger.TraitOrDefault<IPositionable>();
			if (pos != null)
				passengerPositions[passenger] = pos;

			if (!string.IsNullOrEmpty(Info.PassengerCondition))
				passengerConditionTokens[passenger] = passenger.GrantCondition(Info.PassengerCondition);

			foreach (var armament in passenger.TraitsImplementing<Armament>())
			{
				if (!Info.PassengerArmaments.Contains(armament.Info.Name))
					continue;

				armament.AddNotifyAttacks(self, notifyAttacks);
				passengerArmaments.Add(armament);
			}
		}

		void INotifyPassengerExited.OnPassengerExited(Actor self, Actor passenger)
		{
			passengerFacings.Remove(passenger);
			passengerPositions.Remove(passenger);

			if (passengerConditionTokens.Remove(passenger, out var token) && !passenger.Disposed && token != Actor.InvalidConditionToken)
				passenger.RevokeCondition(token);

			for (var i = passengerArmaments.Count - 1; i >= 0; i--)
			{
				var armament = passengerArmaments[i];
				if (armament.Actor == passenger)
				{
					armament.RemoveNotifyAttacks(notifyAttacks);
					passengerArmaments.RemoveAt(i);
				}
			}
		}

		protected override void Tick(Actor self)
		{
			base.Tick(self);

			// Passengers are removed from the world while inside Cargo so their Armaments must be ticked explicitly.
			for (var i = 0; i < passengerArmaments.Count; i++)
			{
				var armament = passengerArmaments[i];
				if (!armament.Actor.IsDead && !armament.Actor.Disposed)
					((ITick)armament).Tick(armament.Actor);
			}
		}

		public override void DoAttack(Actor self, in Target target)
		{
			if (!CanAttack(self, target))
				return;

			var pos = self.CenterPosition;
			var targetPos = GetTargetPosition(pos, target);
			var targetYaw = (targetPos - pos).Yaw;
			var fireOffset = new WVec(0, 0, Info.FireZOffset);

			// Fire carrier's own armaments first (e.g. Battle Fortress 20mmRapid)
			foreach (var armament in self.TraitsImplementing<Armament>())
			{
				if (!Info.Armaments.Contains(armament.Info.Name) || armament.IsTraitDisabled)
					continue;

				armament.CheckFire(self, null, target);
			}

			// Fire eligible passenger armaments from the carrier's current position
			for (var i = 0; i < passengerArmaments.Count; i++)
			{
				var armament = passengerArmaments[i];
				if (armament.IsTraitDisabled)
					continue;

				var passenger = armament.Actor;
				if (passenger.IsDead || passenger.Disposed)
					continue;

				if (passengerFacings.TryGetValue(passenger, out var pFacing))
					pFacing.Facing = targetYaw;

				if (passengerPositions.TryGetValue(passenger, out var pPos))
					pPos.SetCenterPosition(passenger, pos + fireOffset);

				armament.CheckFire(passenger, null, target);
			}
		}
	}
}
