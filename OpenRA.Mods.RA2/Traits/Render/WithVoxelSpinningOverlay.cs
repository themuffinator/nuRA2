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
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.Traits.Render;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Renders a secondary voxel sequence (such as the Floating Disc spinning upper turret) that rotates continuously around the actor's local Z axis.")]
	public class WithVoxelSpinningOverlayInfo : PausableConditionalTraitInfo,
		IRenderActorPreviewVoxelsInfo, Requires<RenderVoxelsInfo>, Requires<BodyOrientationInfo>
	{
		[Desc("Voxel sequence name to render.")]
		public readonly string Sequence = "turret";

		[Desc("Local position offset relative to the actor body.")]
		public readonly WVec Offset = WVec.Zero;

		[Desc("Angular spin velocity per tick (in WAngle units).")]
		public readonly WAngle SpinSpeed = new(16);

		[Desc("Defines if the voxel overlay casts a shadow.")]
		public readonly bool ShowShadow = true;

		public override object Create(ActorInitializer init) { return new WithVoxelSpinningOverlay(init.Self, this); }

		public IEnumerable<ModelAnimation> RenderPreviewVoxels(IModelCache cache,
			ActorPreviewInitializer init, RenderVoxelsInfo rv, string image, Func<WRot> orientation, int facings, PaletteReference p)
		{
			if (!EnabledByDefault)
				yield break;

			var body = init.Actor.TraitInfo<BodyOrientationInfo>();
			var model = cache.GetModelSequence(image, Sequence);
			yield return new ModelAnimation(model, () => body.LocalToWorld(Offset.Rotate(orientation())),
				() => body.QuantizeOrientation(orientation(), facings),
				() => false, () => 0, ShowShadow);
		}
	}

	public class WithVoxelSpinningOverlay : PausableConditionalTrait<WithVoxelSpinningOverlayInfo>, ITick
	{
		readonly BodyOrientation body;
		WAngle spinYaw;

		public WithVoxelSpinningOverlay(Actor self, WithVoxelSpinningOverlayInfo info)
			: base(info)
		{
			body = self.Trait<BodyOrientation>();
			var rv = self.Trait<RenderVoxels>();

			var model = rv.Renderer.ModelCache.GetModelSequence(rv.Image, info.Sequence);
			rv.Add(new ModelAnimation(
				model,
				() => body.LocalToWorld(info.Offset.Rotate(body.QuantizeOrientation(self.Orientation))),
				() => WRot.FromYaw(spinYaw).Rotate(body.QuantizeOrientation(self.Orientation)),
				() => IsTraitDisabled,
				() => 0,
				info.ShowShadow));
		}

		void ITick.Tick(Actor self)
		{
			if (IsTraitDisabled || IsTraitPaused)
				return;

			spinYaw += Info.SpinSpeed;
		}
	}
}
