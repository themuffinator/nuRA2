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
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.Render
{
	[Desc("Plays a sprite sequence (e.g. SCHPDEPL.SHP) during deploy/undeploy transitions on a voxel unit.")]
	public class WithVoxelDeployAnimationInfo : ConditionalTraitInfo, Requires<RenderSpritesInfo>, Requires<BodyOrientationInfo>
	{
		[Desc("Image used for the deploy animation. Defaults to the actor's RenderSprites image.")]
		public readonly string Image = null;

		[SequenceReference(nameof(Image), allowNullImage: true)]
		[Desc("Sequence played forward on deploy and in reverse on undeploy.")]
		public readonly string Sequence = "deploy";

		[PaletteReference(nameof(IsPlayerPalette))]
		[Desc("Custom palette name.")]
		public readonly string Palette = "player";

		[Desc("Palette is a player palette BaseName.")]
		public readonly bool IsPlayerPalette = true;

		[Desc("Offset relative to actor center.")]
		public readonly WVec Offset = WVec.Zero;

		public override object Create(ActorInitializer init)
		{
			return new WithVoxelDeployAnimation(init.Self, this);
		}
	}

	public class WithVoxelDeployAnimation : ConditionalTrait<WithVoxelDeployAnimationInfo>, INotifyDeployTriggered, IAutoMouseBounds
	{
		readonly Animation anim;
		readonly AnimationWithOffset animWithOffset;
		INotifyDeployComplete[] notifiers;
		bool isAnimating;

		public WithVoxelDeployAnimation(Actor self, WithVoxelDeployAnimationInfo info)
			: base(info)
		{
			var rs = self.Trait<RenderSprites>();
			var body = self.Trait<BodyOrientation>();
			var image = info.Image ?? rs.GetImage(self);

			anim = new Animation(self.World, image);
			if (!string.IsNullOrEmpty(info.Sequence) && anim.HasSequence(info.Sequence))
				anim.PlayFetchIndex(info.Sequence, () => 0);

			animWithOffset = new AnimationWithOffset(
				anim,
				() => body.LocalToWorld(info.Offset.Rotate(body.QuantizeOrientation(self.Orientation))),
				() => IsTraitDisabled || !isAnimating,
				p => RenderUtils.ZOffsetFromCenter(self, p, 1));

			rs.Add(animWithOffset, info.Palette, info.IsPlayerPalette);
		}

		protected override void Created(Actor self)
		{
			notifiers = self.TraitsImplementing<INotifyDeployComplete>().ToArray();
			base.Created(self);
		}

		void INotifyDeployTriggered.Deploy(Actor self, bool skipMakeAnim)
		{
			if (IsTraitDisabled)
				return;

			if (skipMakeAnim || string.IsNullOrEmpty(Info.Sequence) || !anim.HasSequence(Info.Sequence))
			{
				isAnimating = false;
				foreach (var n in notifiers)
					n.FinishedDeploy(self);
				return;
			}

			isAnimating = true;
			anim.PlayThen(Info.Sequence, () =>
			{
				isAnimating = false;
				if (self.IsDead || self.Disposed || IsTraitDisabled)
					return;

				foreach (var n in notifiers)
					n.FinishedDeploy(self);
			});
		}

		void INotifyDeployTriggered.Undeploy(Actor self, bool skipMakeAnim)
		{
			if (IsTraitDisabled)
				return;

			if (skipMakeAnim || string.IsNullOrEmpty(Info.Sequence) || !anim.HasSequence(Info.Sequence))
			{
				isAnimating = false;
				foreach (var n in notifiers)
					n.FinishedUndeploy(self);
				return;
			}

			isAnimating = true;
			anim.PlayBackwardsThen(Info.Sequence, () =>
			{
				isAnimating = false;
				if (self.IsDead || self.Disposed || IsTraitDisabled)
					return;

				foreach (var n in notifiers)
					n.FinishedUndeploy(self);
			});
		}

		protected override void TraitDisabled(Actor self)
		{
			isAnimating = false;
			base.TraitDisabled(self);
		}

		Rectangle IAutoMouseBounds.AutoMouseoverBounds(Actor self, WorldRenderer wr)
		{
			return isAnimating && !IsTraitDisabled
				? animWithOffset.ScreenBounds(self, wr)
				: Rectangle.Empty;
		}
	}
}
