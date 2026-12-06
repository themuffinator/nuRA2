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
using OpenRA.Activities;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Traits;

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
		readonly BodyOrientation parentBody;
		readonly IFacing parentFacing;
		readonly WVec localLandingOffset;
		bool pickupPending;

		public EnterCarrierParent(Actor self, Actor parent, CarrierParent spawnerParent)
		{
			this.parent = parent;
			this.spawnerParent = spawnerParent;
			aircraft = self.Trait<Aircraft>();
			parentBody = parent.TraitOrDefault<BodyOrientation>();
			parentFacing = parent.TraitOrDefault<IFacing>();

			var count = 0;
			long sumX = 0, sumY = 0, sumZ = 0;
			foreach (var exit in parent.Exits())
			{
				sumX += exit.Info.SpawnOffset.X;
				sumY += exit.Info.SpawnOffset.Y;
				sumZ += exit.Info.SpawnOffset.Z;
				count++;
			}

			localLandingOffset = count > 0
				? new WVec((int)(sumX / count), (int)(sumY / count), (int)(sumZ / count))
				: WVec.Zero;
		}

		WPos GetLandingPosition()
		{
			if (localLandingOffset == WVec.Zero)
				return parent.CenterPosition;

			var worldOffset = parentBody != null
				? parentBody.LocalToWorld(localLandingOffset.Rotate(parentBody.QuantizeOrientation(parent.Orientation)))
				: parentFacing != null ? localLandingOffset.Rotate(WRot.FromYaw(parentFacing.Facing)) : localLandingOffset;

			return parent.CenterPosition + worldOffset;
		}

		public override bool Tick(Actor self)
		{
			if (pickupPending)
				return !self.IsInWorld || self.IsDead || self.Disposed || parent.IsDead || parent.Disposed || !parent.IsInWorld || parent.Owner != self.Owner;

			if (IsCanceling || self.IsDead || self.Disposed || parent.IsDead || parent.Disposed || !parent.IsInWorld || parent.Owner != self.Owner)
				return true;

			var targetPos = GetLandingPosition();
			var delta = targetPos - self.CenterPosition;
			var horizontalDist = delta.HorizontalLength;
			var dat = self.World.Map.DistanceAboveTerrain(self.CenterPosition);
			var deckAltitude = Math.Max(0, localLandingOffset.Z);
			var pickupAltitude = Math.Max(PickupAltitudeRange.Length, deckAltitude + 128);

			if (horizontalDist <= PickupHorizontalRange.Length)
			{
				if (dat.Length <= pickupAltitude)
				{
					pickupPending = true;
					CompletePickup(self);
					return false;
				}

				// Over the carrier deck: track the carrier helipad horizontally while descending at AltitudeVelocity
				// so VTOL/carrier aircraft do not stall at cruise altitude when FlyTick's pitch-based descent reaches 0.
				var deckStep = horizontalDist > 0
					? (horizontalDist < aircraft.MovementSpeed
						? new WVec(delta.X, delta.Y, 0)
						: aircraft.FlyStep(aircraft.MovementSpeed, delta.Yaw))
					: WVec.Zero;
				var remainingDescent = Math.Max(0, dat.Length - deckAltitude);
				var descendZ = Math.Min(remainingDescent, Math.Max(1, aircraft.Info.AltitudeVelocity.Length));
				var deckFacing = parentFacing?.Facing ?? aircraft.Facing;
				aircraft.Facing = Util.TickFacing(aircraft.Facing, deckFacing, aircraft.GetTurnSpeed(false));
				aircraft.SetPosition(self, self.CenterPosition + new WVec(deckStep.X, deckStep.Y, -descendZ));
				return false;
			}

			var desiredFacing = horizontalDist > 0 ? delta.Yaw : aircraft.Facing;
			var cruiseZ = aircraft.Info.CruiseAltitude.Length;
			var desiredAltitude = horizontalDist <= DescentStartRange.Length
				? new WDist(deckAltitude + (cruiseZ - deckAltitude) * horizontalDist / DescentStartRange.Length)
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

				if (aircraft.Info.LandingSounds.Length > 0)
					Game.Sound.Play(SoundType.World, aircraft.Info.LandingSounds, w, self.CenterPosition);

				spawnerParent.PickupChild(parent, self);
				w.Remove(self);

				// Delayed launching is handled at spawner.
				foreach (var pool in self.TraitsImplementing<AmmoPool>())
					pool.GiveAmmo(self, pool.Info.Ammo);
			});
		}
	}
}
