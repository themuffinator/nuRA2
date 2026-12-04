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
	public sealed class AttackOpenToppedInfo : AttackFollowInfo, Requires<CargoInfo>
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

		[Desc("Vertical offset applied to passenger shots fired from inside the carrier when PassengerFireOffsets is empty.")]
		public readonly int FireZOffset = 512;

		[Desc("Per-passenger local firing port offsets rotated by the carrier's orientation (e.g. Battle Fortress AlternateFLH0..4).")]
		public readonly WVec[] PassengerFireOffsets = [];

		[Desc("Optional sound played when a passenger enters this open-topped carrier.")]
		public readonly string EnterSound = null;

		[Desc("Optional sound played when a passenger exits this open-topped carrier.")]
		public readonly string ExitSound = null;

		public override object Create(ActorInitializer init) { return new AttackOpenTopped(init.Self, this); }
	}

	public sealed class AttackOpenTopped : AttackFollow, INotifyPassengerEntered, INotifyPassengerExited, INotifyActorDisposing
	{
		public new readonly AttackOpenToppedInfo Info;

		readonly List<Armament> allArmaments = [];
		readonly List<Armament> passengerArmaments = [];
		readonly Dictionary<Actor, IFacing> passengerFacings = [];
		readonly Dictionary<Actor, IPositionable> passengerPositions = [];
		readonly Dictionary<Actor, Turreted[]> passengerTurrets = [];
		readonly Dictionary<Actor, int> passengerConditionTokens = [];
		Cargo cargo;
		BodyOrientation body;
		Armament[] ownArmaments = [];
		Turreted[] ownTurrets = [];
		INotifyAttack[] notifyAttacks;

		public AttackOpenTopped(Actor self, AttackOpenToppedInfo info)
			: base(self, info)
		{
			Info = info;
		}

		protected override void Created(Actor self)
		{
			cargo = self.Trait<Cargo>();
			body = self.TraitOrDefault<BodyOrientation>();
			notifyAttacks = self.TraitsImplementing<INotifyAttack>().ToArray();
			ownTurrets = self.TraitsImplementing<Turreted>().ToArray();
			base.Created(self);
		}

		protected override Func<IEnumerable<Armament>> InitializeGetArmaments(Actor self)
		{
			ownArmaments = self.TraitsImplementing<Armament>()
				.Where(a => Info.Armaments.Contains(a.Info.Name))
				.ToArray();
			allArmaments.Clear();
			allArmaments.AddRange(ownArmaments);

			return () => allArmaments;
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

			var turrets = passenger.TraitsImplementing<Turreted>().ToArray();
			if (turrets.Length > 0)
				passengerTurrets[passenger] = turrets;

			if (!string.IsNullOrEmpty(Info.PassengerCondition) && !passengerConditionTokens.ContainsKey(passenger))
				passengerConditionTokens[passenger] = passenger.GrantCondition(Info.PassengerCondition);

			foreach (var armament in passenger.TraitsImplementing<Armament>())
			{
				if (!Info.PassengerArmaments.Contains(armament.Info.Name))
					continue;

				armament.AddNotifyAttacks(self, notifyAttacks);
				passengerArmaments.Add(armament);
				allArmaments.Add(armament);
			}

			if (!string.IsNullOrEmpty(Info.EnterSound) && self.IsInWorld && !self.IsDead)
				Game.Sound.Play(SoundType.World, Info.EnterSound, self.CenterPosition);
		}

		void INotifyPassengerExited.OnPassengerExited(Actor self, Actor passenger)
		{
			passengerFacings.Remove(passenger);
			passengerPositions.Remove(passenger);
			passengerTurrets.Remove(passenger);

			if (passengerConditionTokens.Remove(passenger, out var token) && !passenger.Disposed && token != Actor.InvalidConditionToken)
				passenger.RevokeCondition(token);

			for (var i = passengerArmaments.Count - 1; i >= 0; i--)
			{
				var armament = passengerArmaments[i];
				if (armament.Actor == passenger)
				{
					armament.RemoveNotifyAttacks(notifyAttacks);
					passengerArmaments.RemoveAt(i);
					allArmaments.Remove(armament);
				}
			}

			if (!string.IsNullOrEmpty(Info.ExitSound) && self.IsInWorld && !self.IsDead)
				Game.Sound.Play(SoundType.World, Info.ExitSound, self.CenterPosition);
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			for (var i = 0; i < passengerArmaments.Count; i++)
				passengerArmaments[i].RemoveNotifyAttacks(notifyAttacks);

			foreach (var kv in passengerConditionTokens)
			{
				if (!kv.Key.Disposed && kv.Value != Actor.InvalidConditionToken)
					kv.Key.RevokeCondition(kv.Value);
			}

			passengerArmaments.Clear();
			passengerFacings.Clear();
			passengerPositions.Clear();
			passengerTurrets.Clear();
			passengerConditionTokens.Clear();
			allArmaments.Clear();
			allArmaments.AddRange(ownArmaments);
		}

		WVec ResolvePassengerFireOffset(Actor self, Actor passenger)
		{
			if (Info.PassengerFireOffsets.Length == 0)
				return new WVec(0, 0, Info.FireZOffset);

			var slot = 0;
			foreach (var p in cargo.Passengers)
			{
				if (p == passenger)
					break;

				slot++;
			}

			var local = Info.PassengerFireOffsets[slot % Info.PassengerFireOffsets.Length];
			if (body != null)
			{
				var orientation = body.QuantizeOrientation(self.Orientation);
				return body.LocalToWorld(local.Rotate(orientation));
			}

			return local.Rotate(self.Orientation);
		}

		public override void DoAttack(Actor self, in Target target)
		{
			if (!CanAttack(self, target))
				return;

			var pos = self.CenterPosition;
			var targetPos = GetTargetPosition(pos, target);
			var targetYaw = (targetPos - pos).Yaw;

			// Rotate carrier's own turrets toward target and fire own armaments (e.g. Battle Fortress 20mmRapid)
			for (var i = 0; i < ownTurrets.Length; i++)
				ownTurrets[i].FaceTarget(self, target);

			for (var i = 0; i < ownArmaments.Length; i++)
			{
				var armament = ownArmaments[i];
				if (!armament.IsTraitDisabled)
					armament.CheckFire(self, null, target);
			}

			// Fire eligible passenger armaments from the carrier's firing ports (or bunker center)
			for (var i = 0; i < passengerArmaments.Count; i++)
			{
				var armament = passengerArmaments[i];
				if (armament.IsTraitDisabled)
					continue;

				var passenger = armament.Actor;
				if (passenger.IsDead || passenger.Disposed)
					continue;

				var hasTurret = passengerTurrets.TryGetValue(passenger, out var pTurrets);

				// Keep turreted vehicle hulls aligned (e.g. Tank Bunker occupants) while rotating only their turrets.
				if (!hasTurret && passengerFacings.TryGetValue(passenger, out var pFacing))
					pFacing.Facing = targetYaw;

				if (passengerPositions.TryGetValue(passenger, out var pPos))
					pPos.SetCenterPosition(passenger, pos + ResolvePassengerFireOffset(self, passenger));

				if (hasTurret)
				{
					for (var t = 0; t < pTurrets.Length; t++)
						pTurrets[t].FaceTarget(passenger, target);
				}

				armament.CheckFire(passenger, null, target);
			}
		}
	}
}
