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

using System.Linq;
using OpenRA.Activities;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Activities
{
	[Desc("Flies a summoned Boris MiG to its designated structure, fires its Maverick3 salvo, " +
		"and exits off the map. Supports live retargeting and mission abort.")]
	public sealed class AirstrikeRun : Activity
	{
		readonly Aircraft aircraft;
		readonly Armament[] armaments;
		readonly AmmoPool ammoPool;
		readonly AirstrikeController controller;
		readonly WVec formationOffset;
		readonly WDist cordon;
		readonly WDist approachVoiceRange;
		readonly WAngle firingArcTolerance;

		Actor targetActor;
		WPos exitPosition;
		bool approachNotified;
		bool finishedNotified;

		public bool HasFired { get; private set; }
		public bool IsAborted { get; private set; }

		public AirstrikeRun(
			Actor self,
			AirstrikeController controller,
			Actor targetActor,
			in WVec formationOffset,
			WPos exitPosition,
			WDist cordon,
			WDist approachVoiceRange,
			WAngle firingArcTolerance)
		{
			aircraft = self.Trait<Aircraft>();
			armaments = self.TraitsImplementing<Armament>().ToArray();
			ammoPool = self.TraitOrDefault<AmmoPool>();
			this.controller = controller;
			this.targetActor = targetActor;
			this.formationOffset = formationOffset;
			this.exitPosition = exitPosition;
			this.cordon = cordon;
			this.approachVoiceRange = approachVoiceRange;
			this.firingArcTolerance = firingArcTolerance;
		}

		public void Retarget(Actor self, Actor newTarget)
		{
			if (HasFired || IsAborted || newTarget == null || newTarget.IsDead || newTarget.Disposed || !newTarget.IsInWorld)
				return;

			targetActor = newTarget;
			UpdateExitFromHeading(self, (newTarget.CenterPosition - self.CenterPosition).Yaw);
		}

		public void Abort(Actor self)
		{
			if (HasFired || IsAborted)
				return;

			IsAborted = true;
			UpdateExitFromHeading(self, aircraft.Facing);
		}

		void UpdateExitFromHeading(Actor self, WAngle heading)
		{
			var altitude = aircraft.Info.CruiseAltitude;
			var delta = new WVec(0, -1024, 0).Rotate(WRot.FromYaw(heading));
			var flyPos = new WPos(self.CenterPosition.X, self.CenterPosition.Y, altitude.Length);
			var dist = self.World.Map.DistanceToEdge(flyPos, delta) + cordon;
			exitPosition = flyPos + dist.Length * delta / 1024;
		}

		public override bool Tick(Actor self)
		{
			if (self.IsDead || self.Disposed)
			{
				NotifyFinished(self);
				return true;
			}

			var cruiseAltitude = aircraft.Info.CruiseAltitude;

			// If we haven't fired or aborted yet, verify the target is still alive and attack it.
			if (!HasFired && !IsAborted)
			{
				if (targetActor == null || targetActor.IsDead || targetActor.Disposed || !targetActor.IsInWorld)
				{
					Abort(self);
				}
				else
				{
					var target = Target.FromActor(targetActor);
					var aimPos = targetActor.CenterPosition + formationOffset;
					var delta = aimPos - self.CenterPosition;
					var desiredFacing = delta.HorizontalLengthSquared > 0 ? delta.Yaw : aircraft.Facing;

					if (!approachNotified && delta.HorizontalLengthSquared <= (long)approachVoiceRange.Length * approachVoiceRange.Length)
					{
						approachNotified = true;
						controller?.NotifyMigApproaching(self);
					}

					var facingDiff = System.Math.Abs((desiredFacing - aircraft.Facing).Angle);
					if (facingDiff > 512)
						facingDiff = 1024 - facingDiff;

					if (facingDiff <= firingArcTolerance.Angle)
					{
						for (var i = 0; i < armaments.Length; i++)
						{
							var armament = armaments[i];
							if (armament.IsTraitDisabled || armament.IsTraitPaused)
								continue;

							if (target.IsInRange(self.CenterPosition, armament.MaxRange()))
								armament.CheckFire(self, aircraft, target);
						}
					}

					if (ammoPool != null && !ammoPool.HasAmmo)
					{
						HasFired = true;
						controller?.NotifyMigFired(self);
						UpdateExitFromHeading(self, aircraft.Facing);
					}
					else
					{
						Fly.FlyTick(self, aircraft, desiredFacing, cruiseAltitude);
						return false;
					}
				}
			}

			// Exit phase: fly straight off the map edge.
			var exitDelta = exitPosition - self.CenterPosition;
			var exitFacing = exitDelta.HorizontalLengthSquared > 0 ? exitDelta.Yaw : aircraft.Facing;
			Fly.FlyTick(self, aircraft, exitFacing, cruiseAltitude);

			var arriveRadius = aircraft.Info.Speed * 2;
			if (exitDelta.HorizontalLengthSquared <= (long)arriveRadius * arriveRadius
				|| !self.World.Map.Contains(self.World.Map.CellContaining(self.CenterPosition)))
			{
				// Only exit once past the map boundary when leaving the map
				if (exitDelta.HorizontalLengthSquared <= (long)arriveRadius * arriveRadius)
				{
					NotifyFinished(self);
					return true;
				}
			}

			return false;
		}

		protected override void OnLastRun(Actor self)
		{
			NotifyFinished(self);
		}

		void NotifyFinished(Actor self)
		{
			if (finishedNotified)
				return;

			finishedNotified = true;
			controller?.NotifyMigFinished(self);
		}
	}
}
