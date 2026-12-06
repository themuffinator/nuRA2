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

using System.Collections.Generic;
using System.Collections.Immutable;
using OpenRA.GameRules;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.Graphics;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Projectiles
{
	[Desc("Water-level homing torpedo projectile rendered as a 3D voxel model (e.g. retail subt.vxl with bbblelrg bubble trail).")]
	public class VoxelTorpedoInfo : IProjectileInfo
	{
		[Desc("Voxel model image name defined in voxels.yaml (e.g. subt).")]
		public readonly string Image = null;

		[Desc("Voxel sequence name to render.")]
		public readonly string Sequence = "idle";

		[PaletteReference(nameof(IsPlayerPalette))]
		[Desc("Palette used to draw this projectile.")]
		public readonly string Palette = "player";

		[Desc("Palette is a player palette BaseName.")]
		public readonly bool IsPlayerPalette = true;

		[PaletteReference]
		public readonly string NormalsPalette = "normals";

		[PaletteReference]
		public readonly string ShadowPalette = "shadow";

		[Desc("Does this projectile cast a shadow?")]
		public readonly bool Shadow = false;

		[Desc("Scale of the voxel model (matches RenderVoxels.Scale).")]
		public readonly float Scale = 11.7f;

		public readonly WAngle CameraPitch = new(85);
		public readonly WAngle LightPitch = new(142);
		public readonly WAngle LightYaw = new(683);
		public readonly ImmutableArray<float> LightAmbientColor = [0.35f, 0.35f, 0.35f];
		public readonly ImmutableArray<float> LightDiffuseColor = [0.85f, 0.85f, 0.85f];

		[Desc("Projectile speed in WDist / tick.")]
		public readonly WDist Speed = new(160);

		[Desc("Horizontal rate of turn per tick (retail Torpedo ROT=12 -> 48 WAngle).")]
		public readonly WAngle HorizontalRateOfTurn = new(48);

		[Desc("How many ticks before this torpedo is armed and can detonate.")]
		public readonly int Arm = 2;

		[Desc("Is the torpedo blocked by actors with BlocksProjectiles?")]
		public readonly bool Blockable = true;

		[Desc("Width of projectile (used for finding blocking actors).")]
		public readonly WDist Width = new(128);

		[Desc("Run out of fuel after covering this distance. Zero defaults to weapon range.")]
		public readonly WDist RangeLimit = WDist.Zero;

		[Desc("Explode when running out of fuel.")]
		public readonly bool ExplodeWhenEmpty = true;

		[Desc("Probability of locking onto and homing on the target.")]
		public readonly int LockOnProbability = 100;

		[Desc("Explodes when entering any terrain type other than this (e.g. Water for torpedoes).")]
		public readonly string BoundToTerrainType = "Water";

		[Desc("Snap directly onto target when entering one tick of travel distance.")]
		public readonly bool AllowSnapping = true;

		[Desc("Proximity radius at which the torpedo detonates.")]
		public readonly WDist CloseEnough = new(298);

		[Desc("Image that contains the bubble/wake trail animation.")]
		public readonly string TrailImage = null;

		[SequenceReference(nameof(TrailImage), allowNullImage: true)]
		[Desc("Trail sequences spawned behind the torpedo.")]
		public readonly ImmutableArray<string> TrailSequences = ["idle"];

		[PaletteReference(nameof(TrailUsePlayerPalette))]
		[Desc("Palette used to render the trail sequence.")]
		public readonly string TrailPalette = "effect";

		[Desc("Use player palette for the trail sequence.")]
		public readonly bool TrailUsePlayerPalette = false;

		[Desc("Interval in ticks between spawning trail animations.")]
		public readonly int TrailInterval = 2;

		public IProjectile Create(ProjectileArgs args)
		{
			return new VoxelTorpedo(this, args);
		}
	}

	public class VoxelTorpedo : IProjectile, ISync
	{
		readonly VoxelTorpedoInfo info;
		readonly ProjectileArgs args;
		readonly ModelRenderer renderer;
		readonly ModelAnimation[] components;
		readonly WRot camera;
		readonly WRot lightSource;
		readonly WDist rangeLimit;
		readonly bool lockOn;
		readonly string trailPalette;
		readonly string paletteName;

		int ticks;
		int ticksToNextTrail;
		WPos targetPosition;
		WDist distanceCovered;

		[VerifySync]
		WPos pos;

		[VerifySync]
		public WAngle Facing { get; private set; }

		public VoxelTorpedo(VoxelTorpedoInfo info, ProjectileArgs args)
		{
			this.info = info;
			this.args = args;

			var world = args.SourceActor.World;
			var dat = world.Map.DistanceAboveTerrain(args.Source);
			pos = new WPos(args.Source.X, args.Source.Y, args.Source.Z - dat.Length);
			targetPosition = args.PassiveTarget;

			Facing = args.Facing;

			var limit = info.RangeLimit != WDist.Zero ? info.RangeLimit : args.Weapon.Range;
			rangeLimit = new WDist(System.Math.Max(0, OpenRA.Mods.Common.Util.ApplyPercentageModifiers(limit.Length, args.RangeModifiers) + args.RangeBonus.Length));

			if (info.LockOnProbability > 0 && world.SharedRandom.Next(100) < info.LockOnProbability)
				lockOn = true;

			trailPalette = info.TrailPalette;
			if (info.TrailUsePlayerPalette)
				trailPalette += args.SourceActor.Owner.InternalName;

			paletteName = info.Palette;
			if (paletteName != null && info.IsPlayerPalette)
				paletteName += args.SourceActor.Owner.InternalName;

			camera = new WRot(WAngle.Zero, info.CameraPitch - new WAngle(256), new WAngle(256));
			lightSource = new WRot(WAngle.Zero, new WAngle(256) - info.LightPitch, info.LightYaw);

			renderer = world.WorldActor.TraitOrDefault<ModelRenderer>();
			var modelCache = world.WorldActor.TraitOrDefault<IModelCache>();
			if (renderer != null && modelCache != null && !string.IsNullOrEmpty(info.Image) && modelCache.HasModelSequence(info.Image, info.Sequence))
			{
				var model = modelCache.GetModelSequence(info.Image, info.Sequence);
				components = [new ModelAnimation(model, () => WVec.Zero, () => WRot.FromYaw(Facing), () => false, () => 0, info.Shadow)];
			}
		}

		public void Tick(World world)
		{
			ticks++;

			if (args.GuidedTarget.IsValidFor(args.SourceActor) && lockOn)
			{
				var newTar = args.Weapon.TargetActorCenter
					? args.GuidedTarget.CenterPosition
					: args.GuidedTarget.Positions.ClosestToIgnoringPath(pos);
				targetPosition = newTar;
			}

			var tarDistVec = targetPosition - pos;
			var relTarHorDist = tarDistVec.HorizontalLength;

			if (lockOn && tarDistVec.HorizontalLengthSquared != 0)
				Facing = OpenRA.Mods.Common.Util.TickFacing(Facing, tarDistVec.Yaw, info.HorizontalRateOfTurn);

			var speed = info.Speed.Length;
			var move = new WVec(0, -speed, 0).Rotate(WRot.FromYaw(Facing));
			var lastPos = pos;

			if (info.AllowSnapping && relTarHorDist <= speed)
			{
				var targetDat = world.Map.DistanceAboveTerrain(targetPosition);
				pos = new WPos(targetPosition.X, targetPosition.Y, targetPosition.Z - targetDat.Length);
			}
			else
			{
				var nextPos = pos + move;
				var nextDat = world.Map.DistanceAboveTerrain(nextPos);
				pos = new WPos(nextPos.X, nextPos.Y, nextPos.Z - nextDat.Length);
			}

			var shouldExplode = false;
			if (info.Blockable && BlocksProjectiles.AnyBlockingActorsBetween(world, args.SourceActor.Owner, lastPos, pos, info.Width, out var blockedPos))
			{
				pos = blockedPos;
				shouldExplode = true;
			}

			if (Game.Renderer != null && !string.IsNullOrEmpty(info.TrailImage) && info.TrailSequences.Length > 0 && --ticksToNextTrail < 0)
			{
				var trailSeq = info.TrailSequences.Random(Game.CosmeticRandom);
				if (world.Map.Sequences.HasImage(info.TrailImage) && world.Map.Sequences.HasSequence(info.TrailImage, trailSeq))
				{
					var trailPos = pos - move / 2;
					var trailFacing = Facing;
					world.AddFrameEndTask(w =>
					{
						if (!w.Disposing)
							w.Add(new SpriteEffect(trailPos, trailFacing, w, info.TrailImage, trailSeq, trailPalette));
					});
				}

				ticksToNextTrail = info.TrailInterval;
			}

			distanceCovered += info.Speed;
			var cell = world.Map.CellContaining(pos);
			var newHorDist = (targetPosition - pos).HorizontalLength;
			var outOfFuel = rangeLimit >= WDist.Zero && distanceCovered > rangeLimit;

			shouldExplode |= newHorDist <= info.CloseEnough.Length
				|| (info.ExplodeWhenEmpty && outOfFuel)
				|| !world.Map.Contains(cell)
				|| (!string.IsNullOrEmpty(info.BoundToTerrainType) && world.Map.GetTerrainInfo(cell).Type != info.BoundToTerrainType);

			if (shouldExplode)
				Explode(world);
			else if (outOfFuel)
				world.AddFrameEndTask(w => w.Remove(this));
		}

		void Explode(World world)
		{
			world.AddFrameEndTask(w => w.Remove(this));

			if (ticks <= info.Arm)
				return;

			var warheadArgs = new WarheadArgs(args)
			{
				ImpactOrientation = WRot.FromYaw(Facing),
				ImpactPosition = pos,
			};

			args.Weapon.Impact(Target.FromPos(pos), warheadArgs);
		}

		public IEnumerable<IRenderable> Render(WorldRenderer wr)
		{
			if (renderer == null || components == null)
				yield break;

			var world = args.SourceActor.World;
			if (!world.FogObscures(pos))
			{
				yield return new ModelRenderable(
					renderer,
					components,
					pos,
					0,
					camera,
					info.Scale,
					lightSource,
					info.LightAmbientColor,
					info.LightDiffuseColor,
					wr.Palette(paletteName),
					wr.Palette(info.NormalsPalette),
					wr.Palette(info.ShadowPalette));
			}
		}
	}
}
