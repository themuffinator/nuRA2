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

using OpenRA.Activities;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;

namespace OpenRA.Mods.RA2.Activities
{
	sealed class EnterCarrierParent : Activity
	{
		static readonly WDist DescentStartRange = new(2048);
		static readonly WDist PickupHorizontalRange = new(512);
		static readonly WDist PickupAltitudeRange = new(256);

		readonly Actor parent;
		readonly CarrierParent spawnerParent;
		readonly Aircraft aircraft;
		bool pickupPending;

		public EnterCarrierParent(Actor self, Actor parent, CarrierParent spawnerParent)
		{
			this.parent = parent;
			this.spawnerParent = spawnerParent;
			aircraft = self.Trait<Aircraft>();
		}

		public override bool Tick(Actor self)
		{
			if (pickupPending)
				return !self.IsInWorld || self.IsDead || self.Disposed || parent.IsDead || parent.Disposed || !parent.IsInWorld || parent.Owner != self.Owner;

			if (IsCanceling || self.IsDead || self.Disposed || parent.IsDead || parent.Disposed || !parent.IsInWorld || parent.Owner != self.Owner)
				return true;

			var targetPos = parent.CenterPosition;
			var delta = targetPos - self.CenterPosition;
			var horizontalDist = delta.HorizontalLength;
			var dat = self.World.Map.DistanceAboveTerrain(self.CenterPosition);

			if (horizontalDist <= PickupHorizontalRange.Length && dat.Length <= PickupAltitudeRange.Length)
			{
				pickupPending = true;
				CompletePickup(self);
				return false;
			}

			var desiredFacing = horizontalDist > 0 ? delta.Yaw : aircraft.Facing;
			var desiredAltitude = horizontalDist <= DescentStartRange.Length
				? new WDist(aircraft.Info.CruiseAltitude.Length * horizontalDist / DescentStartRange.Length)
				: aircraft.Info.CruiseAltitude;

			// Track the moving carrier directly on approach and descend smoothly onto its deck
			var moveStep = aircraft.FlyStep(aircraft.MovementSpeed, desiredFacing);
			if (horizontalDist < moveStep.HorizontalLength)
				moveStep = new WVec(delta.X, delta.Y, 0);

			Fly.FlyTick(self, aircraft, desiredFacing, desiredAltitude, moveStep);
			return false;
		}

		void CompletePickup(Actor self)
		{
			self.World.AddFrameEndTask(w =>
			{
				if (IsCanceling || w.Disposing || self.IsDead || self.Disposed || !self.IsInWorld
					|| parent.IsDead || parent.Disposed || !parent.IsInWorld || parent.Owner != self.Owner
					|| spawnerParent == null || spawnerParent.IsTraitDisabled)
				{
					pickupPending = false;
					return;
				}

				spawnerParent.PickupChild(parent, self);
				w.Remove(self);

				// Delayed launching is handled at spawner.
				foreach (var pool in self.TraitsImplementing<AmmoPool>())
					pool.GiveAmmo(self, pool.Info.Ammo);
			});
		}
	}
}
