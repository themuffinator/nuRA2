#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common.Effects;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Can be teleported via Chronoshift power.")]
	public class ChronoshiftableWithSpriteEffectInfo : ChronoshiftableInfo
	{
		[Desc("Image used for the teleport effects. Defaults to the actor's type.")]
		public readonly string Image = null;

		[Desc("Sequence used for the effect played where the unit jumped from.")]
		[SequenceReference("Image", allowNullImage: true)]
		public readonly string WarpInSequence = null;

		[Desc("Sequence used for the effect played where the unit jumped to.")]
		[SequenceReference("Image", allowNullImage: true)]
		public readonly string WarpOutSequence = null;

		[Desc("Palette to render the warp in/out sprites in.")]
		[PaletteReference]
		public readonly string Palette = "effect";

		public override object Create(ActorInitializer init) { return new ChronoshiftableWithSpriteEffect(init, this); }
	}

	public class ChronoshiftableWithSpriteEffect : Chronoshiftable
	{
		readonly ChronoshiftableWithSpriteEffectInfo info;

		public ChronoshiftableWithSpriteEffect(ActorInitializer init, ChronoshiftableWithSpriteEffectInfo info)
			: base(init, info)
		{
			this.info = info;
		}

		public override bool Teleport(Actor self, CPos targetLocation, int duration, bool killCargo, Actor chronosphere)
		{
			var cachedSourcePosition = self.CenterPosition;
			var cachedTargetPosition = self.World.Map.CenterOfCell(targetLocation);

			if (!base.Teleport(self, targetLocation, duration, killCargo, chronosphere))
				return false;

			var parasiteable = self.TraitOrDefault<Parasiteable>();
			if (parasiteable != null && parasiteable.IsParasitized)
				parasiteable.PurgeParasite(killParasite: true, purgedBy: chronosphere ?? self);

			var image = info.Image ?? self.Info.Name;
			var explodeAtSourceOnly = Info.ExplodeInstead;

			self.World.AddFrameEndTask(w =>
			{
				if (explodeAtSourceOnly)
					PlaySourceWarpEffect(w, image, cachedSourcePosition);
				else
					PlayWarpEffects(w, image, cachedSourcePosition, cachedTargetPosition);
			});

			return true;
		}

		internal void PlayWarpEffects(World w, Actor self, WPos sourcePos, WPos targetPos)
		{
			PlayWarpEffects(w, info.Image ?? self.Info.Name, sourcePos, targetPos);
		}

		void PlaySourceWarpEffect(World w, string image, WPos sourcePos)
		{
			if (Game.Renderer == null || string.IsNullOrEmpty(image))
				return;

			if (!string.IsNullOrEmpty(info.WarpInSequence) && w.Map.Sequences.HasSequence(image, info.WarpInSequence))
				w.Add(new SpriteEffect(sourcePos, w, image, info.WarpInSequence, info.Palette));
		}

		void PlayWarpEffects(World w, string image, WPos sourcePos, WPos targetPos)
		{
			if (Game.Renderer == null || string.IsNullOrEmpty(image))
				return;

			if (!string.IsNullOrEmpty(info.WarpInSequence) && w.Map.Sequences.HasSequence(image, info.WarpInSequence))
				w.Add(new SpriteEffect(sourcePos, w, image, info.WarpInSequence, info.Palette));

			if (!string.IsNullOrEmpty(info.WarpOutSequence) && w.Map.Sequences.HasSequence(image, info.WarpOutSequence))
				w.Add(new SpriteEffect(targetPos, w, image, info.WarpOutSequence, info.Palette));
		}
	}
}
