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

using OpenRA.Mods.Cnc.Traits.Render;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Effects;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Spawns a presentation-only 3D sinking voxel ship effect when destroyed on water (retail ShipSinkingWeight >= 3.0 parity).")]
	public class SinksOnDeathInfo : ConditionalTraitInfo
	{
		[Desc("Voxel sequence name to render while sinking (defaults to idle).")]
		public readonly string Sequence = "idle";

		[Desc("Optional fallback voxel sequence when the actor does not have the loaded condition (e.g. empty on Dreadnought/Destroyer).")]
		public readonly string EmptySequence = null;

		[Desc("Duration of the sinking animation in ticks.")]
		public readonly int Duration = 48;

		[Desc("Final pitch tilt angle in WAngle units (negative dips bow downward).")]
		public readonly int TargetPitch = -112;

		[Desc("Final roll tilt magnitude in WAngle units (direction alternates per ship).")]
		public readonly int TargetRoll = 96;

		[Desc("Total vertical distance in WDist the hull sinks beneath the water surface.")]
		public readonly int SinkDepth = 480;

		[Desc("Sound played as the ship sinks (retail SinkingSound=GenLargeWaterDie -> gnavsina.wav).")]
		public readonly string SinkingSound = "gnavsina.wav";

		[Desc("Terrain type required for the ship to sink (Water).")]
		public readonly string RequiredTerrainType = "Water";

		[Desc("Optional splash sprite image played periodically while sinking.")]
		public readonly string SplashImage = "explosion";

		[SequenceReference(nameof(SplashImage), allowNullImage: true)]
		public readonly string SplashSequence = "large_watersplash";

		[PaletteReference]
		public readonly string SplashPalette = "effect";

		[Desc("Ticks between sinking water splashes.")]
		public readonly int SplashInterval = 12;

		public override object Create(ActorInitializer init) { return new SinksOnDeath(this); }
	}

	public class SinksOnDeath : ConditionalTrait<SinksOnDeathInfo>, INotifyKilled
	{
		RenderVoxels renderVoxels;
		BodyOrientation bodyOrientation;
		IFacing facing;

		public SinksOnDeath(SinksOnDeathInfo info)
			: base(info)
		{ }

		protected override void Created(Actor self)
		{
			base.Created(self);
			renderVoxels = self.TraitOrDefault<RenderVoxels>();
			bodyOrientation = self.TraitOrDefault<BodyOrientation>();
			facing = self.TraitOrDefault<IFacing>();
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			if (IsTraitDisabled || !self.IsInWorld)
				return;

			var world = self.World;
			var cell = world.Map.CellContaining(self.CenterPosition);
			if (!world.Map.Contains(cell))
				return;

			if (!string.IsNullOrEmpty(Info.RequiredTerrainType)
				&& world.Map.GetTerrainInfo(cell).Type != Info.RequiredTerrainType)
				return;

			var pos = self.CenterPosition;
			var yaw = facing?.Facing ?? self.Orientation.Yaw;
			var rvInfo = renderVoxels?.Info;
			var image = renderVoxels?.Image ?? self.Info.Name;
			var paletteName = rvInfo != null
				? (rvInfo.Palette ?? rvInfo.PlayerPalette + self.Owner.InternalName)
				: "player" + self.Owner.InternalName;
			var normalsPalette = rvInfo?.NormalsPalette ?? "normals";
			var shadowPalette = rvInfo?.ShadowPalette ?? "shadow";
			var scale = rvInfo?.Scale ?? 11.7f;
			var cameraPitch = bodyOrientation?.CameraPitch ?? new WAngle(85);
			var lightPitch = rvInfo?.LightPitch ?? new WAngle(142);
			var lightYaw = rvInfo?.LightYaw ?? new WAngle(683);
			var lightAmbient = rvInfo?.LightAmbientColor ?? [0.35f, 0.35f, 0.35f];
			var lightDiffuse = rvInfo?.LightDiffuseColor ?? [0.85f, 0.85f, 0.85f];

			var sequence = Info.Sequence;
			if (!string.IsNullOrEmpty(Info.EmptySequence))
			{
				var hasLoadedBody = false;
				foreach (var vb in self.TraitsImplementing<WithVoxelBody>())
				{
					if (!vb.IsTraitDisabled && vb.Info.Sequence == Info.Sequence)
					{
						hasLoadedBody = true;
						break;
					}
				}

				if (!hasLoadedBody)
					sequence = Info.EmptySequence;
			}

			var rollSign = (self.ActorID & 1) == 0 ? 1 : -1;
			var pitchSign = (self.ActorID & 2) == 0 ? 1 : -1;
			var targetPitch = Info.TargetPitch * pitchSign;
			var targetRoll = Info.TargetRoll * rollSign;

			world.AddFrameEndTask(w =>
			{
				if (w.Disposing)
					return;

				w.Add(new SinkingShipEffect(
					w,
					pos,
					yaw,
					image,
					sequence,
					paletteName,
					normalsPalette,
					shadowPalette,
					scale,
					cameraPitch,
					lightPitch,
					lightYaw,
					lightAmbient,
					lightDiffuse,
					Info.Duration,
					targetPitch,
					targetRoll,
					Info.SinkDepth,
					Info.SinkingSound,
					Info.SplashImage,
					Info.SplashSequence,
					Info.SplashPalette,
					Info.SplashInterval));
			});
		}
	}
}
