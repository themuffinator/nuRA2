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
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.Render
{
	[Desc("Renders Yuri Tank Bunker raising/lowering armored walls, plays hydraulic audio,",
		"and displays the bunkered tank with its rotating turret inside.")]
	public sealed class WithTankBunkerInfo : ConditionalTraitInfo, Requires<CargoInfo>, Requires<RenderSpritesInfo>
	{
		[SequenceReference]
		[Desc("Back wall raising animation sequence (retail SpecialAnimTwo = ngtbnk_b).")]
		public readonly string BackWallSequence = "walls-back";

		[SequenceReference]
		[Desc("Front wall raising animation sequence (retail SpecialAnim = ngtbnk_a).")]
		public readonly string FrontWallSequence = "walls-front";

		[Desc("Ticks per animation frame while raising or lowering the armored walls.")]
		public readonly int FrameTicks = 2;

		[Desc("Sound played when a tank enters the bunker and the walls raise (retail TankBunkerWallsUp = btanupa.wav).")]
		public readonly string WallsUpSound = "btanupa.wav";

		[Desc("Sound played when a tank leaves the bunker and the walls lower (retail TankBunkerWallsDown = btandowa.wav).")]
		public readonly string WallsDownSound = "btandowa.wav";

		[Desc("Hull facing assigned to a tank when seated inside the bunker.")]
		public readonly WAngle PassengerFacing = new(384);

		[Desc("World position offset where the bunkered tank is rendered inside the bunker.")]
		public readonly WVec TankOffset = WVec.Zero;

		[Desc("Equal Y/Z depth bias advancing the bunkered tank's OpenGL depth in front of the 2x2 bunker floor without shifting screen X/Y.")]
		public readonly int TankDepthBias = 640;

		[Desc("ZOffset applied to the back armored wall.")]
		public readonly int BackWallZOffset = -512;

		[Desc("ZOffset applied to the visible bunkered tank (between back and front walls).")]
		public readonly int TankZOffset = 0;

		[Desc("ZOffset applied to the front armored wall (in front of the bunkered tank).")]
		public readonly int FrontWallZOffset = 1024;

		public override object Create(ActorInitializer init) { return new WithTankBunker(init.Self, this); }
	}

	public sealed class WithTankBunker : ConditionalTrait<WithTankBunkerInfo>,
		ITick, IRender, INotifyPassengerEntered, INotifyPassengerExited, INotifyDamageStateChanged
	{
		readonly Cargo cargo;
		readonly Animation backWall;
		readonly Animation frontWall;
		readonly int maxFrame;

		readonly List<IRenderable> renderablesBuffer = [];
		readonly List<Rectangle> boundsBuffer = [];
		Actor cachedPassenger;
		IRender cachedVoxelRender;
		IRender cachedSpriteRender;
		int currentFrame;
		int frameDelay;
		bool targetRaised;

		public WithTankBunker(Actor self, WithTankBunkerInfo info)
			: base(info)
		{
			cargo = self.Trait<Cargo>();
			var rs = self.Trait<RenderSprites>();
			var image = rs.GetImage(self);

			backWall = new Animation(self.World, image);
			frontWall = new Animation(self.World, image);

			var backSeq = RenderSprites.NormalizeSequence(backWall, self.GetDamageState(), info.BackWallSequence);
			var frontSeq = RenderSprites.NormalizeSequence(frontWall, self.GetDamageState(), info.FrontWallSequence);

			backWall.PlayFetchIndex(backSeq, () => currentFrame);
			frontWall.PlayFetchIndex(frontSeq, () => currentFrame);

			var backLen = backWall.CurrentSequence?.Length ?? 1;
			var frontLen = frontWall.CurrentSequence?.Length ?? 1;
			maxFrame = Math.Max(0, Math.Min(backLen, frontLen) - 1);
			targetRaised = !cargo.IsEmpty();
			currentFrame = targetRaised ? maxFrame : 0;

			rs.Add(new AnimationWithOffset(
				backWall,
				null,
				() => IsTraitDisabled || (!targetRaised && currentFrame == 0),
				p => RenderUtils.ZOffsetFromCenter(self, p, info.BackWallZOffset)));
			rs.Add(new AnimationWithOffset(
				frontWall,
				null,
				() => IsTraitDisabled || (!targetRaised && currentFrame == 0),
				p => RenderUtils.ZOffsetFromCenter(self, p, info.FrontWallZOffset)));
		}

		void INotifyPassengerEntered.OnPassengerEntered(Actor self, Actor passenger)
		{
			targetRaised = true;
			frameDelay = 0;

			if (!passenger.IsDead && !passenger.Disposed)
			{
				var facing = passenger.TraitOrDefault<IFacing>();
				if (facing != null)
					facing.Facing = Info.PassengerFacing;

				var pos = passenger.TraitOrDefault<IPositionable>();
				pos?.SetCenterPosition(passenger, self.CenterPosition + Info.TankOffset);
			}

			if (!string.IsNullOrEmpty(Info.WallsUpSound) && self.IsInWorld && !self.IsDead)
				Game.Sound.Play(SoundType.World, Info.WallsUpSound, self.CenterPosition);
		}

		void INotifyPassengerExited.OnPassengerExited(Actor self, Actor passenger)
		{
			targetRaised = !cargo.IsEmpty();
			frameDelay = 0;

			if (!targetRaised && !string.IsNullOrEmpty(Info.WallsDownSound) && self.IsInWorld && !self.IsDead)
				Game.Sound.Play(SoundType.World, Info.WallsDownSound, self.CenterPosition);
		}

		void INotifyDamageStateChanged.DamageStateChanged(Actor self, AttackInfo e)
		{
			backWall.PlayFetchIndex(RenderSprites.NormalizeSequence(backWall, e.DamageState, Info.BackWallSequence), () => currentFrame);
			frontWall.PlayFetchIndex(RenderSprites.NormalizeSequence(frontWall, e.DamageState, Info.FrontWallSequence), () => currentFrame);
		}

		void ITick.Tick(Actor self)
		{
			if (IsTraitDisabled)
				return;

			var targetFrame = targetRaised ? maxFrame : 0;
			if (currentFrame == targetFrame)
				return;

			if (++frameDelay < Math.Max(1, Info.FrameTicks))
				return;

			frameDelay = 0;
			currentFrame += currentFrame < targetFrame ? 1 : -1;
		}

		void RefreshCachedPassenger()
		{
			var passenger = cargo.IsEmpty() ? null : cargo.Passengers.FirstOrDefault();
			if (passenger == cachedPassenger)
				return;

			cachedPassenger = passenger;
			if (passenger == null || passenger.IsDead || passenger.Disposed)
			{
				cachedVoxelRender = null;
				cachedSpriteRender = null;
				return;
			}

			cachedVoxelRender = passenger.TraitOrDefault<RenderVoxels>();
			cachedSpriteRender = passenger.TraitOrDefault<WithSpriteBody>() == null
				? passenger.TraitOrDefault<RenderSprites>()
				: null;
		}

		IEnumerable<IRenderable> IRender.Render(Actor self, WorldRenderer wr)
		{
			if (IsTraitDisabled || cargo.IsEmpty())
			{
				cachedPassenger = null;
				cachedVoxelRender = null;
				cachedSpriteRender = null;
				return SpriteRenderable.None;
			}

			RefreshCachedPassenger();
			var passenger = cachedPassenger;
			if (passenger == null || passenger.IsDead || passenger.Disposed)
				return SpriteRenderable.None;

			renderablesBuffer.Clear();
			var depthBias = new WVec(0, Info.TankDepthBias, Info.TankDepthBias);
			var desiredPos = self.CenterPosition + Info.TankOffset + depthBias;
			var delta = desiredPos - passenger.CenterPosition;
			var tankZOffset = Info.TankZOffset;

			if (cachedVoxelRender != null)
			{
				foreach (var r in cachedVoxelRender.Render(passenger, wr))
					renderablesBuffer.Add(r.OffsetBy(delta).WithZOffset(tankZOffset));
			}

			// Also render transient muzzle flashes when the bunkered tank fires.
			if (cachedSpriteRender != null)
			{
				foreach (var r in cachedSpriteRender.Render(passenger, wr))
					renderablesBuffer.Add(r.OffsetBy(delta).WithZOffset(tankZOffset + 64));
			}

			return renderablesBuffer.Count > 0 ? renderablesBuffer : SpriteRenderable.None;
		}

		IEnumerable<Rectangle> IRender.ScreenBounds(Actor self, WorldRenderer wr)
		{
			if (IsTraitDisabled || cargo.IsEmpty())
				return [];

			RefreshCachedPassenger();
			var passenger = cachedPassenger;
			if (passenger == null || passenger.IsDead || passenger.Disposed || cachedVoxelRender == null)
				return [];

			boundsBuffer.Clear();
			boundsBuffer.AddRange(cachedVoxelRender.ScreenBounds(passenger, wr));

			return boundsBuffer;
		}
	}
}
