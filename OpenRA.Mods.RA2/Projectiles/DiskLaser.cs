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
using System.Collections.Generic;
using OpenRA.GameRules;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Projectiles
{
	[Desc("Yuri Floating Disc ring-draw laser (retail DiskLaserClass): traces twin magenta arcs around both sides of the saucer rim",
		"with DiskLaserChargeUp audio before converging at the front rim and firing the main beam with Report audio and warhead impact.")]
	public sealed class DiskLaserInfo : IProjectileInfo
	{
		[Desc("Horizontal radius of the circular charge-up ring around the Disc rim (retail 240 leptons = 960 WDist).")]
		public readonly WDist RingRadius = new(960);

		[Desc("Ticks between successive twin-arc charge steps around the 16-point rim (retail 2 ticks/step across 8 steps = 16 ticks).")]
		public readonly int RingStepDelay = 2;

		[Desc("Width of the inner rim charge-up arcs.")]
		public readonly WDist RingWidth = new(64);

		[Desc("Width of the outer rim charge-up glow arcs.")]
		public readonly WDist RingSecondaryWidth = new(128);

		[Desc("The width of the main laser beam.")]
		public readonly WDist Width = new(85);

		[Desc("The shape of the main beam. Accepts values Cylindrical or Flat.")]
		public readonly BeamRenderableShape Shape = BeamRenderableShape.Cylindrical;

		[Desc("Equivalent to sequence ZOffset. Controls Z sorting.")]
		public readonly int ZOffset = 2047;

		[Desc("Duration (in ticks) of the main laser beam after the ring finishes converging (retail LaserDuration = 15).")]
		public readonly int Duration = 15;

		public readonly bool UsePlayerColor = false;

		[Desc("Inner core color of the ring arcs and main beam (retail LaserInnerColor = 216,0,184).")]
		public readonly Color Color = Color.FromArgb(216, 0, 184);

		[Desc("Draw a second outer glow beam (retail LaserOuterColor).")]
		public readonly bool SecondaryBeam = true;

		[Desc("Width of the outer glow beam.")]
		public readonly WDist SecondaryBeamWidth = new(170);

		[Desc("The shape of the outer glow beam. Accepts values Cylindrical or Flat.")]
		public readonly BeamRenderableShape SecondaryBeamShape = BeamRenderableShape.Cylindrical;

		[Desc("Equivalent to sequence ZOffset for the outer glow beam.")]
		public readonly int SecondaryBeamZOffset = 2046;

		public readonly bool SecondaryBeamUsePlayerColor = false;

		[Desc("Color of the outer glow beam (retail LaserOuterColor = 80,0,88).")]
		public readonly Color SecondaryBeamColor = Color.FromArgb(80, 0, 88);

		[Desc("World sound played when the ring charge-up begins on step 0 (retail AudioVisual.DiskLaserChargeUp = vfloat1a.wav).")]
		public readonly string ChargeUpSound = "vfloat1a.wav";

		[Desc("World sound played when the twin arcs converge and the main beam fires (retail DiskLaser.Report = vfloatta.wav).")]
		public readonly string FireSound = "vfloatta.wav";

		[Desc("Main beam tracks the target while charging and firing.")]
		public readonly bool TrackTarget = true;

		[Desc("Extra horizontal grace distance beyond weapon range while charging before cancelling the shot.")]
		public readonly WDist RangeGrace = new(1024);

		[Desc("Beam can be blocked by projectile-blocking actors.")]
		public readonly bool Blockable = false;

		public IProjectile Create(ProjectileArgs args)
		{
			var c = UsePlayerColor ? args.SourceActor.OwnerColor() : Color;
			return new DiskLaser(this, args, c);
		}
	}

	public sealed class DiskLaser : IProjectile, ISync
	{
		const int RingPoints = 16;
		const int HalfSteps = RingPoints / 2;

		struct RimSegment
		{
			public int FromIdx;
			public int ToIdx;
			public int RemainingTicks;
			public int TotalTicks;
		}

		readonly ProjectileArgs args;
		readonly DiskLaserInfo info;
		readonly Color color;
		readonly Color secondaryColor;
		readonly WVec[] rimOffsets;
		readonly List<RimSegment> activeSegments = new(RingPoints);
		readonly bool hadActorTarget;
		ISound chargeSound;

		[VerifySync]
		WPos source;

		[VerifySync]
		WPos target;

		[VerifySync]
		readonly int startIdx;

		[VerifySync]
		readonly int frontIdx;

		[VerifySync]
		int step;

		[VerifySync]
		int stepTimer;

		[VerifySync]
		bool beamFired;

		[VerifySync]
		int beamTicks;

		[VerifySync]
		bool removed;

		public DiskLaser(DiskLaserInfo info, ProjectileArgs args, Color color)
		{
			this.info = info;
			this.args = args;
			this.color = color;
			secondaryColor = info.SecondaryBeamUsePlayerColor ? args.SourceActor.OwnerColor() : info.SecondaryBeamColor;

			source = args.Source;
			target = args.PassiveTarget;
			hadActorTarget = args.GuidedTarget.Type == TargetType.Actor;

			var radius = info.RingRadius.Length;
			rimOffsets = new WVec[RingPoints];
			var baseVec = new WVec(0, -radius, 0);
			for (var i = 0; i < RingPoints; i++)
				rimOffsets[i] = baseVec.Rotate(WRot.FromYaw(new WAngle(i * (1024 / RingPoints))));

			var yaw = (target - source).Yaw;
			frontIdx = ((yaw.Angle + 32) / 64) & (RingPoints - 1);
			startIdx = (frontIdx + HalfSteps) & (RingPoints - 1);
		}

		bool IsSourceValid()
		{
			var owner = args.SourceActor;
			if (owner == null || owner.IsDead || owner.Disposed || !owner.IsInWorld)
				return false;

			var temporal = owner.TraitOrDefault<TemporalErasable>();
			if (temporal != null && temporal.IsFrozen)
				return false;

			return true;
		}

		bool IsTargetWithinChargeRange()
		{
			if (hadActorTarget)
			{
				if (!args.GuidedTarget.IsValidFor(args.SourceActor))
					return false;

				var victim = args.GuidedTarget.Actor;
				if (victim == null || victim.IsDead || victim.Disposed || !victim.IsInWorld)
					return false;
			}

			var maxRange = args.Weapon.Range.Length + info.RangeGrace.Length;
			var maxSq = (long)maxRange * maxRange;
			if ((target - source).HorizontalLengthSquared <= maxSq)
				return true;

			if (args.GuidedTarget.Type == TargetType.Actor && args.GuidedTarget.IsValidFor(args.SourceActor))
			{
				foreach (var pos in args.GuidedTarget.Positions)
					if ((pos - source).HorizontalLengthSquared <= maxSq)
						return true;
			}

			return false;
		}

		void UpdateSourceAndTarget()
		{
			var owner = args.SourceActor;
			if (owner != null && !owner.IsDead && !owner.Disposed && owner.IsInWorld)
				source = args.CurrentSource();

			if (info.TrackTarget && args.GuidedTarget.IsValidFor(args.SourceActor))
			{
				target = args.Weapon.TargetActorCenter
					? args.GuidedTarget.CenterPosition
					: args.GuidedTarget.Positions.ClosestToIgnoringPath(source);
			}
		}

		void Cancel(World world)
		{
			if (removed)
				return;

			removed = true;
			if (chargeSound != null)
			{
				Game.Sound.StopSound(chargeSound);
				chargeSound = null;
			}

			world.AddFrameEndTask(w => w.Remove(this));
		}

		public void Tick(World world)
		{
			if (removed)
				return;

			UpdateSourceAndTarget();

			// Age existing rim arc segments
			for (var i = activeSegments.Count - 1; i >= 0; i--)
			{
				var seg = activeSegments[i];
				seg.RemainingTicks--;
				if (seg.RemainingTicks <= 0)
					activeSegments.RemoveAt(i);
				else
					activeSegments[i] = seg;
			}

			if (!beamFired)
			{
				// Retail DiskLaserClass::Update cancels the charge-up if the Disc dies/freezes or the target dies/leaves range.
				if (!IsSourceValid() || !IsTargetWithinChargeRange())
				{
					Cancel(world);
					return;
				}

				if (stepTimer > 0)
				{
					stepTimer--;
					return;
				}

				if (step < HalfSteps)
				{
					if (step == 0 && !string.IsNullOrEmpty(info.ChargeUpSound))
						chargeSound = Game.Sound.Play(SoundType.World, info.ChargeUpSound, source);

					var idxA = (startIdx + step) & (RingPoints - 1);
					var nextA = (idxA + 1) & (RingPoints - 1);
					var idxB = (startIdx - step) & (RingPoints - 1);
					var nextB = (idxB - 1) & (RingPoints - 1);

					// Retail duration = 8 - step (extended slightly so final arcs bridge cleanly into the convergence beam).
					var segDuration = Math.Max(2, HalfSteps - step + 2);
					activeSegments.Add(new RimSegment { FromIdx = idxA, ToIdx = nextA, RemainingTicks = segDuration, TotalTicks = segDuration });
					activeSegments.Add(new RimSegment { FromIdx = idxB, ToIdx = nextB, RemainingTicks = segDuration, TotalTicks = segDuration });

					step++;
					stepTimer = Math.Max(0, info.RingStepDelay - 1);
					return;
				}

				// Step == HalfSteps: twin arcs meet at frontIdx — fire the main beam and deliver warhead damage!
				var fireOrigin = source + rimOffsets[frontIdx];
				var impactPos = target;

				if (info.Blockable && BlocksProjectiles.AnyBlockingActorsBetween(world, args.SourceActor.Owner, fireOrigin, impactPos, info.Width, out var blockedPos))
					impactPos = blockedPos;

				target = impactPos;
				beamFired = true;
				beamTicks = 0;

				if (!string.IsNullOrEmpty(info.FireSound))
					Game.Sound.Play(SoundType.World, info.FireSound, fireOrigin);

				var warheadArgs = new WarheadArgs(args)
				{
					ImpactOrientation = new WRot(WAngle.Zero, Common.Util.GetVerticalAngle(fireOrigin, impactPos), (impactPos - fireOrigin).Yaw),
					ImpactPosition = impactPos,
				};

				args.Weapon.Impact(Target.FromPos(impactPos), warheadArgs);
				return;
			}

			if (++beamTicks >= info.Duration && activeSegments.Count == 0)
			{
				removed = true;
				world.AddFrameEndTask(w => w.Remove(this));
			}
		}

		public IEnumerable<IRenderable> Render(WorldRenderer wr)
		{
			if (wr.World.FogObscures(target) && wr.World.FogObscures(source))
				yield break;

			// Render active rim charge-up arcs anchored to the Disc's current position
			for (var i = 0; i < activeSegments.Count; i++)
			{
				var seg = activeSegments[i];
				var p0 = source + rimOffsets[seg.FromIdx];
				var p1 = source + rimOffsets[seg.ToIdx];

				// Retail rim arcs fade from 1.0 down to 0.5 intensity across their lifetime
				var alphaFactor = seg.TotalTicks > 0 ? (seg.TotalTicks + seg.RemainingTicks) / (2f * seg.TotalTicks) : 1f;
				var innerAlpha = (int)Math.Clamp(color.A * alphaFactor, 0, 255);
				var innerColor = Color.FromArgb(innerAlpha, color);

				if (info.SecondaryBeam && info.RingSecondaryWidth.Length > 0)
				{
					var outerAlpha = (int)Math.Clamp(secondaryColor.A * alphaFactor, 0, 255);
					var outerColor = Color.FromArgb(outerAlpha, secondaryColor);
					yield return new BeamRenderable(p0, info.SecondaryBeamZOffset, p1 - p0, info.SecondaryBeamShape, info.RingSecondaryWidth, outerColor);
				}

				yield return new BeamRenderable(p0, info.ZOffset, p1 - p0, info.Shape, info.RingWidth, innerColor);
			}

			// Render the main magenta laser beam from the front rim convergence point to the target
			if (beamFired && info.Duration > 0 && beamTicks < info.Duration)
			{
				var origin = source + rimOffsets[frontIdx];
				var delta = target - origin;
				var innerAlpha = (info.Duration - beamTicks) * color.A / info.Duration;
				var rc = Color.FromArgb(innerAlpha, color);

				if (info.SecondaryBeam)
				{
					var outerAlpha = (info.Duration - beamTicks) * secondaryColor.A / info.Duration;
					var src = Color.FromArgb(outerAlpha, secondaryColor);
					yield return new BeamRenderable(origin, info.SecondaryBeamZOffset, delta, info.SecondaryBeamShape, info.SecondaryBeamWidth, src);
				}

				yield return new BeamRenderable(origin, info.ZOffset, delta, info.Shape, info.Width, rc);
			}
		}
	}
}
