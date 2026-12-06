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
using System.Collections.Generic;
using OpenRA.Activities;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.Cnc.Activities
{
	public class Leap : Activity
	{
		readonly Mobile mobile;
		readonly Mobile targetMobile;
		readonly AttackLeapInfo info;
		readonly int speed;
		readonly AttackLeap attack;
		readonly EdibleByLeap edible;
		readonly Target target;
		readonly WDist maxRange;

		CPos originCell;
		CPos lastPassableCell;
		SubCell lastPassableSubCell;
		CPos destinationCell;
		SubCell destinationSubCell = SubCell.Any;
		WPos destination, origin;
		int length;
		int windupRemaining;
		bool airborne;
		bool canceled = false;
		bool jumpComplete = false;
		int ticks = 0;
		WPos targetPosition;

		public Leap(in Target target, Mobile mobile, Mobile targetMobile, AttackLeapInfo info, AttackLeap attack, EdibleByLeap edible, WDist maxRange)
		{
			this.mobile = mobile;
			this.targetMobile = targetMobile;
			this.info = info;
			this.attack = attack;
			this.target = target;
			this.edible = edible;
			this.maxRange = maxRange;
			speed = Math.Max(info.Speed.Length, 1);
			windupRemaining = Math.Max(info.WindupTicks, 0);
		}

		bool IsCellPassableForLeap(Actor self, CPos cell)
		{
			return self.World.Map.Contains(cell)
				&& mobile.Locomotor.MovementCostForCell(cell) != short.MaxValue
				&& (!info.SubjectToWalls || !LeapAttack.IsWallCell(self.World, cell, info.WallTargetTypes));
		}

		bool BeginAirborneLeap(Actor self)
		{
			if (target.Type != TargetType.Actor || !target.IsValidFor(self))
				return false;

			destinationCell = target.Actor.Location;
			if (!IsCellPassableForLeap(self, destinationCell))
				return false;

			if (targetMobile != null)
				destinationSubCell = targetMobile.ToSubCell;

			origin = self.CenterPosition;
			originCell = self.Location;
			lastPassableCell = originCell;
			lastPassableSubCell = mobile.FromSubCell;
			targetPosition = target.CenterPosition;

			if (info.SubjectToWalls && LeapAttack.HasWallAlongLine(self.World, origin, targetPosition, info.WallTargetTypes))
				return false;

			destination = self.World.Map.CenterOfSubCell(destinationCell, destinationSubCell);
			length = Math.Max((origin - destination).Length / speed, 1);

			var delta = targetPosition - origin;
			if (delta.HorizontalLengthSquared > 0)
				mobile.Facing = delta.Yaw;

			IsInterruptible = false;
			airborne = true;
			attack.RevokeWindupCondition(self);
			attack.GrantLeapCondition(self);
			return true;
		}

		protected override void OnFirstRun(Actor self)
		{
			originCell = self.Location;
			lastPassableCell = originCell;
			lastPassableSubCell = mobile.FromSubCell;
			origin = self.CenterPosition;

			// First check if we are still allowed to leap
			// We need an extra boolean as using Cancel() in OnFirstRun doesn't work
			canceled = target.Type != TargetType.Actor || !target.IsValidFor(self) || !edible.GetLeapAtBy(self);

			if (canceled)
			{
				IsInterruptible = false;
				return;
			}

			targetPosition = target.CenterPosition;
			destinationCell = target.Actor.Location;
			if (targetMobile != null)
				destinationSubCell = targetMobile.ToSubCell;

			if (windupRemaining > 0)
			{
				var delta = targetPosition - origin;
				if (delta.HorizontalLengthSquared > 0)
					mobile.Facing = delta.Yaw;

				attack.GrantWindupCondition(self);
			}
			else if (!BeginAirborneLeap(self))
			{
				canceled = true;
				IsInterruptible = false;
			}
		}

		public override bool Tick(Actor self)
		{
			// Correct the visual position after we jumped
			if (canceled || jumpComplete)
				return true;

			if (!airborne)
			{
				if (IsCanceling || attack.IsTraitDisabled || target.Type != TargetType.Actor || !target.IsValidFor(self))
				{
					canceled = true;
					return true;
				}

				targetPosition = target.CenterPosition;
				var windupMaxRange = maxRange + WDist.FromCells(1);
				if (!target.IsInRange(origin, windupMaxRange)
					|| !IsCellPassableForLeap(self, target.Actor.Location)
					|| (info.SubjectToWalls && LeapAttack.HasWallAlongLine(self.World, origin, targetPosition, info.WallTargetTypes)))
				{
					canceled = true;
					return true;
				}

				var delta = targetPosition - origin;
				if (delta.HorizontalLengthSquared > 0)
					mobile.Facing = delta.Yaw;

				if (--windupRemaining > 0)
					return false;

				if (!BeginAirborneLeap(self))
				{
					canceled = true;
					return true;
				}
			}

			if (target.Type == TargetType.Actor && target.IsValidFor(self))
			{
				var nextPos = target.CenterPosition;
				var nextCell = target.Actor.Location;
				if (IsCellPassableForLeap(self, nextCell)
					&& (!info.SubjectToWalls || !LeapAttack.HasWallAlongLine(self.World, origin, nextPos, info.WallTargetTypes)))
				{
					targetPosition = nextPos;
					destinationCell = nextCell;
					if (targetMobile != null)
						destinationSubCell = targetMobile.ToSubCell;
				}
			}

			var flightDelta = targetPosition - origin;
			if (flightDelta.HorizontalLengthSquared > 0)
				mobile.Facing = flightDelta.Yaw;

			var position = length > 1 ? WPos.Lerp(origin, targetPosition, ticks, length - 1) : targetPosition;
			var posCell = self.World.Map.CellContaining(position);

			// Retail SubjectToWalls=yes: if a wall now blocks our flight path, stop cleanly at the last passable cell
			if (info.SubjectToWalls && posCell != originCell && LeapAttack.IsWallCell(self.World, posCell, info.WallTargetTypes))
			{
				attack.IsAiming = false;
				mobile.SetLocation(lastPassableCell, lastPassableSubCell, lastPassableCell, lastPassableSubCell);
				mobile.UpdateMovement();
				attack.RevokeLeapCondition(self);
				jumpComplete = true;
				QueueChild(mobile.LocalMove(self, self.CenterPosition, self.World.Map.CenterOfSubCell(lastPassableCell, lastPassableSubCell)));
				return false;
			}

			if (IsCellPassableForLeap(self, posCell))
				lastPassableCell = posCell;

			mobile.SetCenterPosition(self, position);

			// We are at the destination
			if (++ticks >= length)
			{
				// Revoke the run condition
				attack.IsAiming = false;

				var canLandOnTarget = IsCellPassableForLeap(self, destinationCell);
				var landCell = canLandOnTarget ? destinationCell : lastPassableCell;
				var landSubCell = canLandOnTarget ? destinationSubCell : lastPassableSubCell;

				// Move to the correct subcells, if our target actor uses subcells
				// (This does not update the visual position!)
				mobile.SetLocation(landCell, landSubCell, landCell, landSubCell);

				// Update movement which results in movementType set to MovementType.None.
				// This is needed to prevent the move animation from playing.
				mobile.UpdateMovement();

				// Revoke the condition before attacking, as it is usually used to pause the attack trait
				attack.RevokeLeapCondition(self);
				if (canLandOnTarget)
					attack.DoAttack(self, target);

				jumpComplete = true;
				QueueChild(mobile.LocalMove(self, position, self.World.Map.CenterOfSubCell(landCell, landSubCell)));
			}

			return false;
		}

		protected override void OnLastRun(Actor self)
		{
			attack.RevokeWindupCondition(self);
			attack.RevokeLeapCondition(self);
			edible?.ReleaseLeap(self);
			base.OnLastRun(self);
		}

		protected override void OnActorDispose(Actor self)
		{
			attack.RevokeWindupCondition(self);
			attack.RevokeLeapCondition(self);
			edible?.ReleaseLeap(self);
			base.OnActorDispose(self);
		}

		public override IEnumerable<Target> GetTargets(Actor self)
		{
			yield return Target.FromPos(ticks < length / 2 ? origin : destination);
		}
	}
}
