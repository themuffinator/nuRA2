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
using System.Linq;
using OpenRA.Activities;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Drives an interceptable ballistic missile (V3, Dreadnought, Boomer) through retail pause, tilt, climb, cruise, and dive phases.")]
	public class SpawnedBallisticMissileInfo : TraitInfo, Requires<AircraftInfo>
	{
		[Desc("Maximum flight speed in WDist units per tick.")]
		public readonly int Speed = 205;

		[Desc("Speed gained per tick during climb and cruise until reaching Speed. Set to 0 for instant max speed.")]
		public readonly int Acceleration = 3;

		[Desc("Ticks spent paused on the launcher before tilting upright (retail *PauseFrames).")]
		public readonly int PauseTicks = 0;

		[Desc("Ticks spent tilting upright on the launcher before igniting and lifting off (retail *TiltFrames).")]
		public readonly int TiltTicks = 0;

		[Desc("Cruise altitude above the higher of start/target terrain (retail 768 leptons = 3072 WDist).")]
		public readonly int CruiseAltitude = 3072;

		[Desc("Use V3-style smooth lazy parabolic curve instead of Dreadnought/Boomer flat cruise and steep dive (retail *LazyCurve).")]
		public readonly bool LazyCurve = false;

		[GrantedConditionReference]
		[Desc("Condition granted once the missile finishes launch preparation and ignites into flight.")]
		public readonly string InFlightCondition = "in-flight";

		[Desc("Smoke trail sprite image.")]
		public readonly string TrailImage = "smokey2";

		[SequenceReference(nameof(TrailImage), allowNullImage: true)]
		public readonly string TrailSequence = "idle";

		[PaletteReference]
		public readonly string TrailPalette = "effect";

		[Desc("Ticks between smoke trail puffs.")]
		public readonly int TrailInterval = 3;

		public override object Create(ActorInitializer init) { return new SpawnedBallisticMissile(this); }
	}

	public class SpawnedBallisticMissile : INotifyActorDisposing
	{
		public readonly SpawnedBallisticMissileInfo Info;
		public Actor Parent { get; private set; }
		public bool Detonated { get; private set; }
		public bool IsPreparingLaunch { get; private set; }

		int inFlightToken = Actor.InvalidConditionToken;

		public SpawnedBallisticMissile(SpawnedBallisticMissileInfo info)
		{
			Info = info;
		}

		public void Launch(Actor self, Actor parent, WPos startPos, WPos targetPos, WeaponInfo impactWeapon)
		{
			Launch(self, parent, WVec.Zero, startPos, targetPos, impactWeapon, null, null);
		}

		public void Launch(Actor self, Actor parent, WPos startPos, WPos targetPos, WeaponInfo impactWeapon, int[] launchModifiers)
		{
			Launch(self, parent, WVec.Zero, startPos, targetPos, impactWeapon, launchModifiers, null);
		}

		public void Launch(
			Actor self,
			Actor parent,
			WVec localLaunchOffset,
			WPos startPos,
			WPos targetPos,
			WeaponInfo impactWeapon,
			int[] launchModifiers,
			string launchSound)
		{
			Parent = parent;
			IsPreparingLaunch = Info.PauseTicks + Info.TiltTicks > 0;
			self.QueueActivity(false, new BallisticMissileFlight(
				self,
				this,
				parent,
				localLaunchOffset,
				startPos,
				targetPos,
				impactWeapon,
				launchModifiers,
				launchSound));
		}

		public void AbortOnParentDeath(Actor self)
		{
			if (Detonated || self.IsDead || self.Disposed || self.World.Disposing)
				return;

			Detonated = true;
			IsPreparingLaunch = false;
			self.World.AddFrameEndTask(w =>
			{
				if (!self.Disposed)
					self.Dispose();
			});
		}

		internal void GrantInFlight(Actor self)
		{
			IsPreparingLaunch = false;
			if (inFlightToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.InFlightCondition))
				inFlightToken = self.GrantCondition(Info.InFlightCondition);
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			if (inFlightToken != Actor.InvalidConditionToken)
				inFlightToken = self.RevokeCondition(inFlightToken);
		}

		sealed class BallisticMissileFlight : Activity
		{
			enum FlightPhase
			{
				Preparing,
				Climbing,
				Cruising,
				Diving
			}

			// cos(45 deg) == sin(45 deg) ~= 724 / 1024
			const int ClimbTrig = 724;

			readonly SpawnedBallisticMissile trait;
			readonly Aircraft aircraft;
			readonly TemporalErasable temporal;
			readonly Actor parent;
			readonly IFacing parentFacing;
			readonly WVec localLaunchOffset;
			readonly WPos targetPos;
			readonly WeaponInfo impactWeapon;
			readonly int[] launchModifiers;
			readonly string launchSound;
			readonly int prepDuration;
			readonly int maxSpeed;
			readonly int acceleration;
			readonly int trailInterval;

			FlightPhase phase;
			WPos currentPos;
			WAngle flightYaw;
			int peakZ;
			int prepTicks;
			int currentSpeed;
			int cruiseStartHorizDist;
			int cruiseStartZ;
			int trailTicks;

			public BallisticMissileFlight(
				Actor self,
				SpawnedBallisticMissile trait,
				Actor parent,
				WVec localLaunchOffset,
				WPos startPos,
				WPos targetPos,
				WeaponInfo impactWeapon,
				int[] launchModifiers,
				string launchSound)
			{
				this.trait = trait;
				aircraft = self.Trait<Aircraft>();
				temporal = self.TraitOrDefault<TemporalErasable>();
				this.parent = parent;
				parentFacing = parent?.TraitOrDefault<IFacing>();
				this.localLaunchOffset = localLaunchOffset;
				currentPos = startPos;
				this.targetPos = targetPos;
				this.impactWeapon = impactWeapon;
				this.launchModifiers = launchModifiers;
				this.launchSound = launchSound;
				IsInterruptible = false;

				prepDuration = Math.Max(0, trait.Info.PauseTicks) + Math.Max(0, trait.Info.TiltTicks);
				maxSpeed = Math.Max(32, trait.Info.Speed);
				acceleration = Math.Max(0, trait.Info.Acceleration);
				trailInterval = Math.Max(1, trait.Info.TrailInterval);

				flightYaw = (targetPos - startPos).HorizontalLengthSquared > 0
					? (targetPos - startPos).Yaw
					: (parentFacing?.Facing ?? WAngle.Zero);
				var startTerrainZ = self.World.Map.CenterOfCell(self.World.Map.CellContaining(startPos)).Z;
				peakZ = Math.Max(startPos.Z, Math.Max(startTerrainZ, targetPos.Z) + Math.Max(256, trait.Info.CruiseAltitude));

				if (prepDuration > 0)
					phase = FlightPhase.Preparing;
				else
					BeginLiftoff(self);
			}

			void BeginLiftoff(Actor self)
			{
				phase = FlightPhase.Climbing;
				trait.GrantInFlight(self);

				var delta = targetPos - currentPos;
				if (delta.HorizontalLengthSquared > 0)
					flightYaw = delta.Yaw;

				var launchTerrainZ = self.World.Map.CenterOfCell(self.World.Map.CellContaining(currentPos)).Z;
				peakZ = Math.Max(currentPos.Z, Math.Max(launchTerrainZ, targetPos.Z) + Math.Max(256, trait.Info.CruiseAltitude));
				currentSpeed = acceleration > 0 ? Math.Min(maxSpeed, acceleration) : maxSpeed;

				if (!string.IsNullOrEmpty(launchSound))
					Game.Sound.Play(SoundType.World, launchSound, currentPos);
			}

			public override bool Tick(Actor self)
			{
				if (self.IsDead || self.Disposed || trait.Detonated)
					return true;

				if (temporal != null && temporal.IsFrozen)
					return false;

				if (phase == FlightPhase.Preparing)
				{
					if (parent == null || parent.IsDead || parent.Disposed)
					{
						trait.AbortOnParentDeath(self);
						return true;
					}

					var facing = parentFacing?.Facing ?? flightYaw;
					currentPos = parent.CenterPosition + localLaunchOffset.Rotate(WRot.FromYaw(facing));
					aircraft.Facing = facing;
					aircraft.SetCenterPosition(self, currentPos);

					if (++prepTicks >= prepDuration)
						BeginLiftoff(self);

					return false;
				}

				currentSpeed = acceleration > 0
					? Math.Min(maxSpeed, currentSpeed + acceleration)
					: maxSpeed;

				switch (phase)
				{
					case FlightPhase.Climbing:
						StepClimbing();
						break;
					case FlightPhase.Cruising:
						StepCruising(self);
						break;
					case FlightPhase.Diving:
						StepDiving(self);
						break;
				}

				if (trait.Detonated)
					return true;

				aircraft.Facing = flightYaw;
				aircraft.SetCenterPosition(self, currentPos);
				EmitTrail(self);

				return false;
			}

			void StepClimbing()
			{
				var toTarget = targetPos - currentPos;
				var horizDist = toTarget.HorizontalLength;
				if (horizDist > 0)
					flightYaw = toTarget.Yaw;

				var stepH = Math.Max(1, currentSpeed * ClimbTrig / 1024);
				var stepZ = Math.Max(1, currentSpeed * ClimbTrig / 1024);

				var moveH = Math.Min(stepH, horizDist);
				var nextX = horizDist > 0
					? currentPos.X + (int)((long)toTarget.X * moveH / horizDist)
					: currentPos.X;
				var nextY = horizDist > 0
					? currentPos.Y + (int)((long)toTarget.Y * moveH / horizDist)
					: currentPos.Y;
				var nextZ = Math.Min(peakZ, currentPos.Z + stepZ);
				currentPos = new WPos(nextX, nextY, nextZ);

				var remHoriz = (targetPos - currentPos).HorizontalLength;
				var altAboveTarget = currentPos.Z - targetPos.Z;
				if (currentPos.Z >= peakZ || remHoriz <= Math.Max(256, altAboveTarget))
				{
					cruiseStartHorizDist = Math.Max(1, remHoriz);
					cruiseStartZ = currentPos.Z;
					phase = !trait.Info.LazyCurve && remHoriz <= Math.Max(256, altAboveTarget)
						? FlightPhase.Diving
						: FlightPhase.Cruising;
				}
			}

			void StepCruising(Actor self)
			{
				var toTarget = targetPos - currentPos;
				var horizDist = toTarget.HorizontalLength;
				if (horizDist <= currentSpeed)
				{
					if (trait.Info.LazyCurve || currentPos.Z - targetPos.Z <= currentSpeed)
					{
						currentPos = targetPos;
						Detonate(self);
						return;
					}

					phase = FlightPhase.Diving;
					StepDiving(self);
					return;
				}

				flightYaw = toTarget.Yaw;
				var nextX = currentPos.X + (int)((long)toTarget.X * currentSpeed / horizDist);
				var nextY = currentPos.Y + (int)((long)toTarget.Y * currentSpeed / horizDist);
				var nextZ = currentPos.Z;

				if (trait.Info.LazyCurve)
				{
					// Smooth parabolic descent over remaining horizontal distance (retail V3 LazyCurve).
					var remHoriz = Math.Max(0, horizDist - currentSpeed);
					var denom = Math.Max(1, cruiseStartHorizDist);
					var progress = Math.Clamp(denom - remHoriz, 0, denom);
					var fracSq = (long)progress * progress;
					var denomSq = (long)denom * denom;
					var altDrop = (int)((cruiseStartZ - targetPos.Z) * fracSq / denomSq);
					nextZ = Math.Max(targetPos.Z, cruiseStartZ - altDrop);
					currentPos = new WPos(nextX, nextY, nextZ);

					if (remHoriz <= currentSpeed || currentPos.Z <= targetPos.Z)
					{
						currentPos = targetPos;
						Detonate(self);
					}
				}
				else
				{
					currentPos = new WPos(nextX, nextY, nextZ);
					var remHoriz = (targetPos - currentPos).HorizontalLength;
					var altAboveTarget = currentPos.Z - targetPos.Z;

					// Retail RocketLocomotionClass dive trigger: begin diving when distance <= altitude above target.
					if (remHoriz <= Math.Max(currentSpeed, altAboveTarget))
						phase = FlightPhase.Diving;
				}
			}

			void StepDiving(Actor self)
			{
				var toTarget = targetPos - currentPos;
				var dist3D = toTarget.Length;
				if (dist3D <= currentSpeed)
				{
					currentPos = targetPos;
					Detonate(self);
					return;
				}

				if (toTarget.HorizontalLengthSquared > 0)
					flightYaw = toTarget.Yaw;

				var nextX = currentPos.X + (int)((long)toTarget.X * currentSpeed / dist3D);
				var nextY = currentPos.Y + (int)((long)toTarget.Y * currentSpeed / dist3D);
				var nextZ = currentPos.Z + (int)((long)toTarget.Z * currentSpeed / dist3D);
				currentPos = new WPos(nextX, nextY, nextZ);

				if (currentPos.Z <= targetPos.Z && (targetPos - currentPos).HorizontalLength <= currentSpeed)
				{
					currentPos = targetPos;
					Detonate(self);
				}
			}

			void EmitTrail(Actor self)
			{
				if (Game.Renderer != null && !string.IsNullOrEmpty(trait.Info.TrailImage) && !string.IsNullOrEmpty(trait.Info.TrailSequence)
					&& ++trailTicks >= trailInterval)
				{
					trailTicks = 0;
					var pos = currentPos;
					if (self.World.Map.Sequences.Images.Contains(trait.Info.TrailImage)
						&& self.World.Map.Sequences.HasSequence(trait.Info.TrailImage, trait.Info.TrailSequence))
						self.World.AddFrameEndTask(w =>
						{
							if (!w.Disposing)
								w.Add(new SpriteEffect(pos, w, trait.Info.TrailImage, trait.Info.TrailSequence, trait.Info.TrailPalette));
						});
				}
			}

			void Detonate(Actor self)
			{
				if (trait.Detonated || self.World.Disposing)
					return;

				trait.Detonated = true;

				// Only credit parent when it still belongs to the same owner (prevents mind-controlled launchers flipping AffectsRelationships)
				var source = parent != null && !parent.Disposed && parent.Owner == self.Owner ? parent : self;
				var modifiers = launchModifiers ?? source.TraitsImplementing<IFirepowerModifier>()
					.Select(m => m.GetFirepowerModifier())
					.ToArray();

				var target = Target.FromPos(targetPos);
				var args = new WarheadArgs
				{
					Weapon = impactWeapon,
					Source = currentPos,
					SourceActor = source,
					WeaponTarget = target,
					ImpactPosition = targetPos,
					DamageModifiers = modifiers
				};

				impactWeapon.Impact(target, args);

				self.World.AddFrameEndTask(w =>
				{
					if (!self.Disposed)
						self.Dispose();
				});
			}
		}
	}
}
