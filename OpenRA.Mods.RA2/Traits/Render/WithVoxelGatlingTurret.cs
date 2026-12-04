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
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.Traits.Render;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.Render
{
	[Desc("Renders a Gatling voxel turret whose HVA animation frames spin faster as GatlingWeapon ramps through stages 1, 2, and 3.")]
	public class WithVoxelGatlingTurretInfo : ConditionalTraitInfo, IRenderActorPreviewVoxelsInfo, Requires<RenderVoxelsInfo>, Requires<TurretedInfo>
	{
		[Desc("Voxel sequence name to use.")]
		public readonly string Sequence = "turret";

		[Desc("Turreted 'Turret' key to display.")]
		public readonly string Turret = "primary";

		[Desc("Defines if the voxel should have a shadow.")]
		public readonly bool ShowShadow = true;

		[Desc("Ticks per HVA frame while firing at Gatling Stage 1.")]
		public readonly int Stage1FrameTicks = 4;

		[Desc("Ticks per HVA frame while firing at Gatling Stage 2.")]
		public readonly int Stage2FrameTicks = 2;

		[Desc("Ticks per HVA frame while firing at Gatling Stage 3.")]
		public readonly int Stage3FrameTicks = 1;

		public override object Create(ActorInitializer init) { return new WithVoxelGatlingTurret(init.Self, this); }

		public IEnumerable<ModelAnimation> RenderPreviewVoxels(IModelCache cache,
			ActorPreviewInitializer init, RenderVoxelsInfo rv, string image, Func<WRot> orientation, int facings, PaletteReference p)
		{
			if (!EnabledByDefault)
				yield break;

			var t = init.Actor.TraitInfos<TurretedInfo>()
				.First(tt => tt.Turret == Turret);

			var model = cache.GetModelSequence(image, Sequence);
			var turretOffset = t.PreviewPosition(init, orientation);
			var turretOrientation = t.PreviewOrientation(init, orientation, facings);
			yield return new ModelAnimation(model, turretOffset, turretOrientation, () => false, () => 0, ShowShadow);
		}
	}

	public class WithVoxelGatlingTurret : ConditionalTrait<WithVoxelGatlingTurretInfo>
	{
		readonly Actor self;
		readonly Turreted turreted;
		readonly GatlingWeapon gatling;
		readonly uint totalFrames;

		public WithVoxelGatlingTurret(Actor self, WithVoxelGatlingTurretInfo info)
			: base(info)
		{
			this.self = self;
			turreted = self.TraitsImplementing<Turreted>()
				.First(tt => tt.Name == Info.Turret);
			gatling = self.TraitOrDefault<GatlingWeapon>();

			var rv = self.Trait<RenderVoxels>();
			var model = rv.Renderer.ModelCache.GetModelSequence(rv.Image, Info.Sequence);
			totalFrames = model.Frames > 0 ? model.Frames : 1;

			rv.Add(new ModelAnimation(model,
				() => turreted.Position(self), () => turreted.WorldOrientation,
				() => IsTraitDisabled, CurrentFrame, info.ShowShadow));
		}

		uint CurrentFrame()
		{
			if (totalFrames <= 1 || gatling == null || gatling.Heat <= 0)
				return 0;

			var cadence = gatling.CurrentStage >= 3
				? Info.Stage3FrameTicks
				: gatling.CurrentStage == 2 ? Info.Stage2FrameTicks : Info.Stage1FrameTicks;
			if (cadence < 1)
				cadence = 1;

			return (uint)(self.World.WorldTick / cadence % totalFrames);
		}
	}
}
