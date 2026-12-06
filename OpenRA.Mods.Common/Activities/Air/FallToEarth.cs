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
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Activities
{
	public class FallToEarth : Activity
	{
		readonly Aircraft aircraft;
		readonly FallsToEarthInfo info;

		readonly int acceleration;
		readonly WAngle targetRoll;
		int spin;
		int crashTicks;
		bool soundPlayed;

		public FallToEarth(Actor self, FallsToEarthInfo info)
		{
			this.info = info;
			IsInterruptible = false;
			aircraft = self.Trait<Aircraft>();
			if (!info.MaximumSpinSpeed.HasValue || info.MaximumSpinSpeed.Value != WAngle.Zero)
				acceleration = self.World.SharedRandom.Next(2) * 2 - 1;

			if (info.TargetRoll != WAngle.Zero)
			{
				var rollSign = info.RandomizeRollDirection ? self.World.SharedRandom.Next(2) * 2 - 1 : 1;
				targetRoll = new WAngle(info.TargetRoll.Angle * rollSign);
			}
		}

		public override bool Tick(Actor self)
		{
			var dat = self.World.Map.DistanceAboveTerrain(self.CenterPosition);
			if (dat.Length <= 0)
			{
				// Clamp impact cleanly to the ground/water surface so explosions and craters are never buried below terrain.
				var impactPos = self.CenterPosition - new WVec(WDist.Zero, WDist.Zero, dat);

				// Use .FromPos since this actor is killed. Cannot use Target.FromActor
				info.ExplosionWeapon?.Impact(Target.FromPos(impactPos), self);

				self.Kill(self);
				Cancel(self);
				return true;
			}

			if (!soundPlayed)
			{
				soundPlayed = true;
				if (info.CrashSounds.Length > 0)
				{
					var sound = info.CrashSounds[Game.CosmeticRandom.Next(info.CrashSounds.Length)];
					Game.Sound.Play(SoundType.World, sound, self.CenterPosition);
				}
			}

			if (acceleration != 0)
			{
				if (!info.MaximumSpinSpeed.HasValue)
					spin += 4 * acceleration; // TODO: Possibly unhardcode this
				else
				{
					var maxSpin = info.MaximumSpinSpeed.Value.Angle;
					if (Math.Abs(spin) < maxSpin)
						spin = Math.Clamp(spin + 4 * acceleration, -maxSpin, maxSpin);
				}

				// Allow for negative spin values and convert from facing to angle units
				aircraft.Facing = new WAngle(aircraft.Facing.Angle + spin);
			}

			if (info.PitchSpeed != WAngle.Zero && aircraft.Pitch != info.TargetPitch)
				aircraft.Pitch = Util.TickFacing(aircraft.Pitch, info.TargetPitch, info.PitchSpeed);

			if (info.RollSpeed != WAngle.Zero && aircraft.Roll != targetRoll)
				aircraft.Roll = Util.TickFacing(aircraft.Roll, targetRoll, info.RollSpeed);

			if (info.CrashExplosionWeapon != null && info.CrashExplosionInterval > 0)
			{
				if (crashTicks % info.CrashExplosionInterval == 0)
				{
					var offset = WVec.Zero;
					var radius = info.CrashExplosionRadius.Length;
					if (radius > 0)
					{
						var ox = self.World.SharedRandom.Next(-radius, radius + 1);
						var oy = self.World.SharedRandom.Next(-radius, radius + 1);
						offset = new WVec(ox, oy, info.CrashExplosionZOffset.Length);
					}
					else if (info.CrashExplosionZOffset != WDist.Zero)
						offset = new WVec(0, 0, info.CrashExplosionZOffset.Length);

					info.CrashExplosionWeapon.Impact(Target.FromPos(self.CenterPosition + offset), self);
				}

				crashTicks++;
			}

			var move = info.Moves ? aircraft.FlyStep(aircraft.Facing) : WVec.Zero;
			move -= new WVec(WDist.Zero, WDist.Zero, info.Velocity);
			aircraft.SetPosition(self, aircraft.CenterPosition + move);

			return false;
		}
	}
}
