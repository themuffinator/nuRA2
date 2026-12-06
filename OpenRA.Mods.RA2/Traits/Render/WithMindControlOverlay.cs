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
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.Render
{
	[Desc("Renders retail overhead psychic mind-control ring animation (MINDANIM / MINDANIMR in YR, YURICNTL in RA2) " +
		"above mind-controlled units and structures without requiring per-actor sequence duplication.")]
	public sealed class WithMindControlOverlayInfo : TraitInfo, Requires<MindControllableInfo>
	{
		[Desc("Sprite image containing mind-control ring sequences.")]
		public readonly string Image = "mindcontrol-anim";

		[SequenceReference(nameof(Image))]
		[Desc("Looping overhead animation sequence while temporarily mind-controlled (retail ControlledAnimationType = MINDANIM).")]
		public readonly string NormalSequence = "normal";

		[SequenceReference(nameof(Image))]
		[Desc("Looping overhead animation sequence while permanently mind-controlled (retail PermaControlledAnimationType = MINDANIMR).")]
		public readonly string PermanentSequence = "permanent";

		[PaletteReference]
		public readonly string Palette = "effect";

		[Desc("World-space offset above actor center (retail MindControlRingOffset / building Height * 256).")]
		public readonly WVec Offset = new(0, 0, 768);

		[Desc("ZOffset adjustment so the ring draws cleanly above the unit or building.")]
		public readonly int ZOffset = 512;

		public override object Create(ActorInitializer init) { return new WithMindControlOverlay(init.Self, this); }
	}

	public sealed class WithMindControlOverlay : ITick, IRender
	{
		readonly WithMindControlOverlayInfo info;
		readonly MindControllable mindControllable;
		readonly Animation anim;
		bool showingPermanent;
		bool initialized;

		public WithMindControlOverlay(Actor self, WithMindControlOverlayInfo info)
		{
			this.info = info;
			mindControllable = self.Trait<MindControllable>();

			if (Game.Renderer != null && self.World.Map.Sequences.HasImage(info.Image))
				anim = new Animation(self.World, info.Image);
		}

		void SyncSequence()
		{
			if (anim == null)
				return;

			var wantPermanent = mindControllable.IsPermanentlyDominated;
			if (initialized && showingPermanent == wantPermanent)
				return;

			var seq = wantPermanent && !string.IsNullOrEmpty(info.PermanentSequence) && anim.HasSequence(info.PermanentSequence)
				? info.PermanentSequence
				: info.NormalSequence;

			if (!string.IsNullOrEmpty(seq) && anim.HasSequence(seq))
			{
				anim.PlayRepeating(seq);
				showingPermanent = wantPermanent;
				initialized = true;
			}
		}

		void ITick.Tick(Actor self)
		{
			if (anim == null || self.IsDead || self.Disposed || !self.IsInWorld)
				return;

			if (!mindControllable.IsMindControlled)
			{
				initialized = false;
				return;
			}

			SyncSequence();
			if (initialized)
				anim.Tick();
		}

		IEnumerable<IRenderable> IRender.Render(Actor self, WorldRenderer wr)
		{
			if (anim == null || self.IsDead || self.Disposed || !self.IsInWorld || !mindControllable.IsMindControlled)
				return SpriteRenderable.None;

			SyncSequence();
			if (!initialized || anim.CurrentSequence == null)
				return SpriteRenderable.None;

			return anim.Render(self.CenterPosition + info.Offset, WVec.Zero, info.ZOffset, wr.Palette(info.Palette));
		}

		IEnumerable<Rectangle> IRender.ScreenBounds(Actor self, WorldRenderer wr)
		{
			yield break;
		}
	}
}
