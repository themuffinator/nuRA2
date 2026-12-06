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
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Projectiles
{
	[Desc("Gravity bomb projectile rendered as a 3D voxel model (e.g. Kirov Airship zbomb.vxl).")]
	public class VoxelGravityBombInfo : IProjectileInfo
	{
		[Desc("Voxel model image name defined in voxels.yaml (e.g. zbomb).")]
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

		[Desc("Projectile movement vector per tick (forward, right, up), use negative values for opposite directions.")]
		public readonly WVec Velocity = WVec.Zero;

		[Desc("Value added to Velocity every tick.")]
		public readonly WVec Acceleration = new(0, 0, -15);

		public IProjectile Create(ProjectileArgs args)
		{
			return new VoxelGravityBomb(this, args);
		}
	}

	public class VoxelGravityBomb : IProjectile, ISync
	{
		readonly VoxelGravityBombInfo info;
		readonly ProjectileArgs args;
		readonly WVec acceleration;
		readonly ModelRenderer renderer;
		readonly ModelAnimation[] components;
		readonly WRot camera;
		readonly WRot lightSource;
		readonly string paletteName;

		WVec velocity;

		[VerifySync]
		WPos pos, lastPos;

		public VoxelGravityBomb(VoxelGravityBombInfo info, ProjectileArgs args)
		{
			this.info = info;
			this.args = args;
			pos = args.Source;
			lastPos = pos;

			var yaw = WRot.FromYaw(args.Facing);
			var convertedVelocity = new WVec(info.Velocity.Y, -info.Velocity.X, info.Velocity.Z);
			velocity = convertedVelocity.Rotate(yaw);
			var convertedAcceleration = new WVec(info.Acceleration.Y, -info.Acceleration.X, info.Acceleration.Z);
			acceleration = convertedAcceleration.Rotate(yaw);

			camera = new WRot(WAngle.Zero, info.CameraPitch - new WAngle(256), new WAngle(256));
			lightSource = new WRot(WAngle.Zero, new WAngle(256) - info.LightPitch, info.LightYaw);
			paletteName = info.Palette;
			if (paletteName != null && info.IsPlayerPalette)
				paletteName += args.SourceActor.Owner.InternalName;

			var world = args.SourceActor.World;
			renderer = world.WorldActor.TraitOrDefault<ModelRenderer>();
			var modelCache = world.WorldActor.TraitOrDefault<IModelCache>();
			if (renderer != null && modelCache != null && !string.IsNullOrEmpty(info.Image) && modelCache.HasModelSequence(info.Image, info.Sequence))
			{
				var model = modelCache.GetModelSequence(info.Image, info.Sequence);
				var rotation = WRot.FromYaw(args.Facing);
				components = [new ModelAnimation(model, () => WVec.Zero, () => rotation, () => false, () => 0, info.Shadow)];
			}
		}

		public void Tick(World world)
		{
			lastPos = pos;
			pos += velocity;
			velocity += acceleration;

			var dat = world.Map.DistanceAboveTerrain(pos);
			if (dat <= WDist.Zero)
			{
				pos -= new WVec(WDist.Zero, WDist.Zero, dat);
				world.AddFrameEndTask(w => w.Remove(this));

				var warheadArgs = new WarheadArgs(args)
				{
					ImpactOrientation = new WRot(WAngle.Zero, OpenRA.Mods.Common.Util.GetVerticalAngle(lastPos, pos), args.Facing),
					ImpactPosition = pos,
				};

				args.Weapon.Impact(Target.FromPos(pos), warheadArgs);
			}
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
