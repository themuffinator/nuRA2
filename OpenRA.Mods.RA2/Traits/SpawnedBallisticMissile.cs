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
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Drives an interceptable ballistic missile (V3, Dreadnought, Boomer) through retail RocketLocomotionClass " +
		"pause, tilt/raise, climb, cruise, and dive phases with full 3D pitch/yaw rotation.")]
	public class SpawnedBallisticMissileInfo : TraitInfo, Requires<AircraftInfo>
	{
		[Desc("Maximum flight speed in WDist units per tick.")]
		public readonly int Speed = 205;

		[Desc("Speed gained per tick during climb and cruise until reaching Speed. Set to 0 for instant max speed.")]
		public readonly int Acceleration = 8;

		[Desc("Ticks spent paused on the launcher before tilting upright or rising vertically (retail *PauseFrames).")]
		public readonly int PauseTicks = 0;

		[Desc("Ticks spent tilting upright on the launcher or rising vertically out of launch tubes before igniting (retail *TiltFrames).")]
		public readonly int TiltTicks = 0;

		[Desc("Initial launch pitch angle on the launcher before tilting (WAngle, +256 = +90 deg straight up; retail *PitchInitial * 256).")]
		public readonly int PitchInitial = 0;

		[Desc("Final launch pitch angle after tilting and during climb (WAngle, +128 = +45 deg, +256 = +90 deg; retail *PitchFinal * 256).")]
		public readonly int PitchFinal = 128;

		[Desc("Maximum pitch change per tick in WAngle units during cruise level-off and dive (retail *TurnRate * 1024 / 2pi).")]
		public readonly int PitchTurnRate = 13;

		[Desc("When true, missile launches vertically out of submerged tubes (retail CMisl state 6) rising RaiseRate per tick for TiltTicks instead of tilting.")]
		public readonly bool VerticalRaise = false;

		[Desc("Vertical rise in WDist per tick during VerticalRaise launch preparation (retail *RaiseRate * 4).")]
		public readonly int RaiseRate = 4;

		[Desc("Cruise altitude above the higher of start/target terrain (retail 768 leptons = 3072 WDist).")]
		public readonly int CruiseAltitude = 3072;

		[Desc("Distance from missile tail pivot to nose warhead in WDist for retail nose-impact detonation (retail *BodyLength * 4).")]
		public readonly int BodyLength = 512;

		[Desc("Use V3-style smooth lazy parabolic curve instead of Dreadnought/Boomer flat cruise and steep dive (retail *LazyCurve).")]
		public readonly bool LazyCurve = false;

		[GrantedConditionReference]
		[Desc("Condition granted once the missile finishes launch preparation and ignites into flight.")]
		public readonly string InFlightCondition = "in-flight";

		[Desc("Ignition/takeoff plume sprite image (retail V3TAKOFF).")]
		public readonly string TakeoffImage = "v3takoff";

		[SequenceReference(nameof(TakeoffImage), allowNullImage: true)]
		public readonly string TakeoffSequence = "idle";

		[PaletteReference]
		public readonly string TakeoffPalette = "effect";

		[Desc("Ticks between submerged takeoff/bubble plumes during VerticalRaise preparation (retail 24 frames).")]
		public readonly int VerticalRaisePlumeInterval = 24;

		[Desc("In-flight smoke trail sprite image (retail V3TRAIL).")]
		public readonly string TrailImage = "v3trail";

		[SequenceReference(nameof(TrailImage), allowNullImage: true)]
		public readonly string TrailSequence = "idle";

		[PaletteReference]
		public readonly string TrailPalette = "effect";

		[Desc("Ticks between smoke trail puffs (retail 3 frames).")]
		public readonly int TrailInterval = 3;

		public override object Create(ActorInitializer init) { return new SpawnedBallisticMissile(this); }
	}

	public class SpawnedBallisticMissile : INotifyActorDisposing, ISync
	{
		public readonly SpawnedBallisticMissileInfo Info;
		public Actor Parent { get; private set; }
		public bool Detonated { get; private set; }
		public bool IsPreparingLaunch { get; private set; }

		[VerifySync]
		public int SyncPhase { get; private set; }

		[VerifySync]
		public int SyncPitch { get; private set; }

		[VerifySync]
		public int SyncSpeed { get; private set; }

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

		internal void UpdateSyncState(int phase, int pitch, int speed)
		{
			SyncPhase = phase;
			SyncPitch = pitch;
			SyncSpeed = speed;
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			if (inFlightToken != Actor.InvalidConditionToken)
				inFlightToken = self.RevokeCondition(inFlightToken);
		}

		static int ToSignedPitch(WAngle angle)
		{
			return angle.Angle > 512 ? angle.Angle - 1024 : angle.Angle;
		}

		static WVec LocalOffsetToWorld(BodyOrientation parentBody, in WVec localOffset, WAngle facing)
		{
			var worldLocal = parentBody != null
				? parentBody.LocalToWorld(localOffset)
				: new WVec(localOffset.Y, -localOffset.X, localOffset.Z);
			return worldLocal.Rotate(WRot.FromYaw(facing));
		}

		sealed class BallisticMissileFlight : Activity
		{
			enum FlightPhase
			{
				Pausing = 1,
				Tilting = 2,
				Climbing = 3,
				Cruising = 4,
				Diving = 5,
				Raising = 6
			}

			readonly SpawnedBallisticMissile trait;
			readonly Aircraft aircraft;
			readonly TemporalErasable temporal;
			readonly Actor parent;
			readonly IFacing parentFacing;
			readonly BodyOrientation parentBody;
			readonly WVec localLaunchOffset;
			readonly WPos targetPos;
			readonly WeaponInfo impactWeapon;
			readonly int[] launchModifiers;
			readonly string launchSound;
			readonly int pauseTicks;
			readonly int tiltTicks;
			readonly int pitchInitial;
			readonly int pitchFinal;
			readonly int pitchTurnRate;
			readonly int raiseRate;
			readonly int bodyLength;
			readonly int maxSpeed;
			readonly int acceleration;
			readonly int trailInterval;
			readonly int verticalRaisePlumeInterval;
			readonly WAngle yawTurnSpeed;

			FlightPhase phase;
			WPos currentPos;
			WAngle flightYaw;
			int pitchAngle;
			int peakZ;
			int phaseTicks;
			int currentSpeed;
			int cruiseStartHorizDist;
			int lazyMinHorizDist;
			int trailTicks;
			int raisePlumeCountdown;
			int raisedZOffset;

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
				parentBody = parent?.TraitOrDefault<BodyOrientation>();
				this.localLaunchOffset = localLaunchOffset;
				currentPos = startPos;
				this.targetPos = targetPos;
				this.impactWeapon = impactWeapon;
				this.launchModifiers = launchModifiers;
				this.launchSound = launchSound;
				IsInterruptible = false;

				pauseTicks = Math.Max(0, trait.Info.PauseTicks);
				tiltTicks = Math.Max(0, trait.Info.TiltTicks);
				pitchInitial = Math.Clamp(trait.Info.PitchInitial, -256, 256);
				pitchFinal = Math.Clamp(trait.Info.PitchFinal, -256, 256);
				pitchTurnRate = Math.Max(1, trait.Info.PitchTurnRate);
				raiseRate = Math.Max(0, trait.Info.RaiseRate);
				bodyLength = Math.Max(0, trait.Info.BodyLength);
				maxSpeed = Math.Max(32, trait.Info.Speed);
				acceleration = Math.Max(0, trait.Info.Acceleration);
				trailInterval = Math.Max(1, trait.Info.TrailInterval);
				verticalRaisePlumeInterval = Math.Max(1, trait.Info.VerticalRaisePlumeInterval);
				yawTurnSpeed = aircraft.Info.TurnSpeed.Angle > 0 ? aircraft.Info.TurnSpeed : new WAngle(16);

				flightYaw = parentFacing?.Facing
					?? ((targetPos - startPos).HorizontalLengthSquared > 0 ? (targetPos - startPos).Yaw : aircraft.Facing);
				pitchAngle = pitchInitial;

				var startTerrainZ = self.World.Map.CenterOfCell(self.World.Map.CellContaining(startPos)).Z;
				peakZ = Math.Max(startPos.Z, Math.Max(startTerrainZ, targetPos.Z) + Math.Max(256, trait.Info.CruiseAltitude));

				if (pauseTicks > 0)
					phase = FlightPhase.Pausing;
				else if (tiltTicks > 0)
					phase = trait.Info.VerticalRaise ? FlightPhase.Raising : FlightPhase.Tilting;
				else
					BeginLiftoff(self);

				ApplyTransform(self);
			}

			void ApplyTransform(Actor self)
			{
				aircraft.Facing = flightYaw;
				aircraft.Pitch = new WAngle(pitchAngle);
				aircraft.Roll = WAngle.Zero;
				aircraft.SetCenterPosition(self, currentPos);
				trait.UpdateSyncState((int)phase, pitchAngle, currentSpeed);
			}

			WPos ComputeAttachedPos(WAngle facing)
			{
				var basePos = parent.CenterPosition + LocalOffsetToWorld(parentBody, localLaunchOffset, facing);
				return raisedZOffset != 0
					? new WPos(basePos.X, basePos.Y, basePos.Z + raisedZOffset)
					: basePos;
			}

			void BeginLiftoff(Actor self)
			{
				phase = FlightPhase.Climbing;
				phaseTicks = 0;
				pitchAngle = pitchFinal;
				trait.GrantInFlight(self);

				var launchTerrainZ = self.World.Map.CenterOfCell(self.World.Map.CellContaining(currentPos)).Z;
				peakZ = Math.Max(currentPos.Z, Math.Max(launchTerrainZ, targetPos.Z) + Math.Max(256, trait.Info.CruiseAltitude));
				currentSpeed = acceleration > 0 ? Math.Min(maxSpeed, acceleration) : maxSpeed;
				trailTicks = 0;

				if (!trait.Info.VerticalRaise)
					EmitTakeoffPlume(self);

				if (!string.IsNullOrEmpty(launchSound))
					Game.Sound.Play(SoundType.World, launchSound, currentPos);
			}

			WVec ForwardStepVector(int distance)
			{
				var pitch = new WAngle(pitchAngle);
				var horiz = (int)((long)distance * pitch.Cos() / 1024);
				var vert = (int)((long)distance * pitch.Sin() / 1024);
				return new WVec(0, -horiz, vert).Rotate(WRot.FromYaw(flightYaw));
			}

			WPos ComputeNosePos()
			{
				return bodyLength > 0 ? currentPos + ForwardStepVector(bodyLength) : currentPos;
			}

			bool CheckNoseImpact(Actor self)
			{
				var nosePos = ComputeNosePos();
				var noseTerrainZ = self.World.Map.Contains(self.World.Map.CellContaining(nosePos))
					? self.World.Map.CenterOfCell(self.World.Map.CellContaining(nosePos)).Z
					: targetPos.Z;
				var groundZ = Math.Max(targetPos.Z, noseTerrainZ);

				if (nosePos.Z <= targetPos.Z
					|| (pitchAngle < 0 && nosePos.Z <= groundZ)
					|| (targetPos - nosePos).Length <= Math.Max(currentSpeed, 64))
				{
					var impact = (targetPos - nosePos).HorizontalLength <= Math.Max(bodyLength + currentSpeed, 512)
						? targetPos
						: new WPos(nosePos.X, nosePos.Y, Math.Max(nosePos.Z, noseTerrainZ));
					Detonate(self, impact);
					return true;
				}

				return false;
			}

			int DesiredPitchToTarget()
			{
				var toTarget = targetPos - currentPos;
				var horizDist = toTarget.HorizontalLength;
				if (horizDist <= 0)
					return toTarget.Z >= 0 ? 256 : -256;

				return Math.Clamp(ToSignedPitch(WAngle.ArcTan(toTarget.Z, horizDist)), -256, 256);
			}

			public override bool Tick(Actor self)
			{
				if (self.IsDead || self.Disposed || trait.Detonated)
					return true;

				if (temporal != null && temporal.IsFrozen)
					return false;

				switch (phase)
				{
					case FlightPhase.Pausing:
						if (!TickPausing(self))
							return true;
						ApplyTransform(self);
						return false;

					case FlightPhase.Tilting:
						if (!TickTilting(self))
							return true;
						ApplyTransform(self);
						return false;

					case FlightPhase.Raising:
						if (!TickRaising(self))
							return true;
						ApplyTransform(self);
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

				// Advance along actual 3D orientation (Yaw, Pitch), matching retail RocketLocomotionClass.
				var step = ForwardStepVector(currentSpeed);
				var nextPos = currentPos + step;

				if (phase == FlightPhase.Diving || (phase == FlightPhase.Cruising && trait.Info.LazyCurve))
				{
					var toTargetNow = targetPos - currentPos;
					if (toTargetNow.Length <= currentSpeed)
					{
						currentPos = targetPos;
						ApplyTransform(self);
						Detonate(self, targetPos);
						return true;
					}
				}

				currentPos = nextPos;

				var cell = self.World.Map.CellContaining(currentPos);
				if (!self.World.Map.Contains(cell))
				{
					Detonate(self, currentPos);
					return true;
				}

				var terrainZ = self.World.Map.CenterOfCell(cell).Z;
				if (phase != FlightPhase.Climbing && currentPos.Z <= terrainZ)
				{
					var impact = (targetPos - currentPos).HorizontalLength <= Math.Max(bodyLength + currentSpeed, 512)
						? targetPos
						: new WPos(currentPos.X, currentPos.Y, terrainZ);
					currentPos = impact;
					ApplyTransform(self);
					Detonate(self, impact);
					return true;
				}

				ApplyTransform(self);
				EmitTrail(self);

				return false;
			}

			bool TickPausing(Actor self)
			{
				if (parent == null || parent.IsDead || parent.Disposed || !parent.IsInWorld)
				{
					trait.AbortOnParentDeath(self);
					return false;
				}

				flightYaw = parentFacing?.Facing ?? flightYaw;
				pitchAngle = pitchInitial;
				currentPos = ComputeAttachedPos(flightYaw);

				if (trait.Info.VerticalRaise && --raisePlumeCountdown <= 0)
				{
					EmitTakeoffPlume(self);
					raisePlumeCountdown = verticalRaisePlumeInterval;
				}

				if (++phaseTicks >= pauseTicks)
				{
					phaseTicks = 0;
					if (tiltTicks > 0)
						phase = trait.Info.VerticalRaise ? FlightPhase.Raising : FlightPhase.Tilting;
					else
						BeginLiftoff(self);
				}

				return true;
			}

			bool TickTilting(Actor self)
			{
				if (parent == null || parent.IsDead || parent.Disposed || !parent.IsInWorld)
				{
					trait.AbortOnParentDeath(self);
					return false;
				}

				flightYaw = parentFacing?.Facing ?? flightYaw;
				currentPos = ComputeAttachedPos(flightYaw);

				phaseTicks++;
				if (phaseTicks >= tiltTicks)
				{
					pitchAngle = pitchFinal;
					BeginLiftoff(self);
				}
				else
				{
					pitchAngle = pitchInitial + (pitchFinal - pitchInitial) * phaseTicks / tiltTicks;
				}

				return true;
			}

			bool TickRaising(Actor self)
			{
				if (parent == null || parent.IsDead || parent.Disposed || !parent.IsInWorld)
				{
					trait.AbortOnParentDeath(self);
					return false;
				}

				flightYaw = parentFacing?.Facing ?? flightYaw;
				pitchAngle = pitchFinal;

				if (--raisePlumeCountdown <= 0)
				{
					EmitTakeoffPlume(self);
					raisePlumeCountdown = verticalRaisePlumeInterval;
				}

				phaseTicks++;
				if (phaseTicks >= tiltTicks)
				{
					currentPos = ComputeAttachedPos(flightYaw);
					BeginLiftoff(self);
				}
				else
				{
					raisedZOffset += raiseRate;
					currentPos = ComputeAttachedPos(flightYaw);
				}

				return true;
			}

			void StepClimbing()
			{
				pitchAngle = pitchFinal;

				var remHoriz = (targetPos - currentPos).HorizontalLength;
				var altAboveTarget = currentPos.Z - targetPos.Z;
				if (currentPos.Z >= peakZ || (!trait.Info.LazyCurve && altAboveTarget >= 512 && remHoriz <= altAboveTarget))
				{
					cruiseStartHorizDist = Math.Max(1, remHoriz);
					lazyMinHorizDist = cruiseStartHorizDist;
					phase = !trait.Info.LazyCurve && remHoriz <= Math.Max(256, altAboveTarget)
						? FlightPhase.Diving
						: FlightPhase.Cruising;
				}
			}

			void StepCruising(Actor self)
			{
				var toTarget = targetPos - currentPos;
				var horizDist = toTarget.HorizontalLength;

				if (horizDist > 0)
					flightYaw = Util.TickFacing(flightYaw, toTarget.Yaw, yawTurnSpeed);

				if (trait.Info.LazyCurve && cruiseStartHorizDist > 0)
				{
					if (CheckNoseImpact(self))
						return;

					// Retail RocketLocomotionClass LazyCurve: blend pitch smoothly from PitchFinal to target angle.
					// Keep progress monotonic once descending so near-overhead targets transition cleanly into a dive.
					if (horizDist < lazyMinHorizDist)
						lazyMinHorizDist = horizDist;
					else if (pitchAngle < 0 && horizDist <= currentSpeed * 4)
					{
						phase = FlightPhase.Diving;
						return;
					}

					var effectiveHoriz = Math.Min(horizDist, lazyMinHorizDist);
					var ratio = Math.Clamp((long)effectiveHoriz * 1024 / cruiseStartHorizDist, 0L, 1024L);
					var inv = 1024L - ratio;
					var targetAngle = DesiredPitchToTarget();
					pitchAngle = Math.Clamp((int)((targetAngle * inv + pitchFinal * ratio) / 1024L), -256, 256);
				}
				else
				{
					// Retail RocketLocomotionClass non-LazyCurve (DMISL/CMISL): smoothly pitch down to level flight.
					if (pitchAngle > 0)
						pitchAngle = Math.Max(0, pitchAngle - pitchTurnRate);

					var altAboveTarget = currentPos.Z - targetPos.Z;
					if (horizDist <= Math.Max(currentSpeed, altAboveTarget))
						phase = FlightPhase.Diving;
				}
			}

			void StepDiving(Actor self)
			{
				if (CheckNoseImpact(self))
					return;

				var toTarget = targetPos - currentPos;
				var horizDist = toTarget.HorizontalLength;
				if (horizDist > 0)
				{
					// Keep steering toward target; tighten turn when directly overhead so missile never orbits.
					var turnStep = horizDist <= currentSpeed * 3 ? new WAngle(128) : yawTurnSpeed;
					flightYaw = Util.TickFacing(flightYaw, toTarget.Yaw, turnStep);
				}

				var desiredPitch = DesiredPitchToTarget();
				var delta = desiredPitch - pitchAngle;
				if (Math.Abs(delta) <= pitchTurnRate)
					pitchAngle = desiredPitch;
				else
					pitchAngle += delta > 0 ? pitchTurnRate : -pitchTurnRate;

				pitchAngle = Math.Clamp(pitchAngle, -256, 256);
			}

			void EmitTakeoffPlume(Actor self)
			{
				if (Game.Renderer == null || string.IsNullOrEmpty(trait.Info.TakeoffImage) || string.IsNullOrEmpty(trait.Info.TakeoffSequence))
					return;

				var pos = currentPos;
				if (self.World.Map.Sequences.HasImage(trait.Info.TakeoffImage)
					&& self.World.Map.Sequences.HasSequence(trait.Info.TakeoffImage, trait.Info.TakeoffSequence))
				{
					self.World.AddFrameEndTask(w =>
					{
						if (!w.Disposing)
							w.Add(new SpriteEffect(pos, w, trait.Info.TakeoffImage, trait.Info.TakeoffSequence, trait.Info.TakeoffPalette));
					});
				}
			}

			void EmitTrail(Actor self)
			{
				if (Game.Renderer != null && !string.IsNullOrEmpty(trait.Info.TrailImage) && !string.IsNullOrEmpty(trait.Info.TrailSequence)
					&& ++trailTicks >= trailInterval)
				{
					trailTicks = 0;
					var pos = currentPos;
					if (self.World.Map.Sequences.HasImage(trait.Info.TrailImage)
						&& self.World.Map.Sequences.HasSequence(trait.Info.TrailImage, trait.Info.TrailSequence))
					{
						self.World.AddFrameEndTask(w =>
						{
							if (!w.Disposing)
								w.Add(new SpriteEffect(pos, w, trait.Info.TrailImage, trait.Info.TrailSequence, trait.Info.TrailPalette));
						});
					}
				}
			}

			void Detonate(Actor self, WPos impactPosition)
			{
				if (trait.Detonated || self.World.Disposing)
					return;

				trait.Detonated = true;

				// Only credit parent when it still belongs to the same owner (prevents mind-controlled launchers flipping AffectsRelationships)
				var source = parent != null && !parent.Disposed && parent.Owner == self.Owner ? parent : self;
				var modifiers = launchModifiers ?? source.TraitsImplementing<IFirepowerModifier>()
					.Select(m => m.GetFirepowerModifier())
					.ToArray();

				var target = Target.FromPos(impactPosition);
				var args = new WarheadArgs
				{
					Weapon = impactWeapon,
					Source = currentPos,
					SourceActor = source,
					WeaponTarget = target,
					ImpactPosition = impactPosition,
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
