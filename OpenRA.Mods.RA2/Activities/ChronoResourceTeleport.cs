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

using OpenRA.Activities;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;

namespace OpenRA.Mods.RA2.Activities
{
	public class ChronoResourceTeleport : Activity
	{
		readonly CPos destination;
		readonly ChronoResourceDeliveryInfo info;
		readonly Actor refinery;

		public ChronoResourceTeleport(CPos destination, ChronoResourceDeliveryInfo info, Actor refinery = null)
		{
			this.destination = destination;
			this.info = info;
			this.refinery = refinery;
		}

		public override bool Tick(Actor self)
		{
			if (IsCanceling || self.IsDead || self.Disposed || !self.IsInWorld)
				return true;

			if (refinery != null && (refinery.IsDead || refinery.Disposed || !refinery.IsInWorld || refinery.Owner != self.Owner))
				return true;

			var temporal = self.TraitOrDefault<TemporalErasable>();
			if (temporal != null && (temporal.IsErasing || temporal.IsTemporallyErased))
				return true;

			var mobile = self.TraitOrDefault<Mobile>();
			if (mobile != null && (mobile.IsTraitDisabled || mobile.IsTraitPaused))
				return true;

			var pos = self.TraitOrDefault<IPositionable>();
			if (pos == null || !self.World.Map.Contains(destination) || !pos.CanEnterCell(destination))
				return true;

			// Retail TeleportLocomotionClass: when a Chrono Miner teleports back to its refinery,
			// any attached Terror Drone parasite is ejected at the ore field before teleporting.
			var parasiteable = self.TraitOrDefault<Parasiteable>();
			if (parasiteable != null && parasiteable.IsParasitized)
				parasiteable.PurgeParasite(killParasite: false, purgedBy: self);

			var image = info.Image ?? self.Info.Name;
			var sequences = self.World.Map.Sequences;
			var hasImage = Game.Renderer != null && sequences.HasImage(image);

			var sourcepos = self.CenterPosition;

			if (hasImage && !string.IsNullOrEmpty(info.WarpInSequence) && sequences.HasSequence(image, info.WarpInSequence))
				self.World.AddFrameEndTask(w =>
				{
					if (!w.Disposing)
						w.Add(new SpriteEffect(sourcepos, w, image, info.WarpInSequence, info.Palette));
				});

			if (info.WarpInSound != null)
				Game.Sound.Play(SoundType.World, info.WarpInSound, self.CenterPosition);

			pos.SetPosition(self, destination);
			self.Generation++;

			var destinationpos = self.CenterPosition;

			if (hasImage && !string.IsNullOrEmpty(info.WarpOutSequence) && sequences.HasSequence(image, info.WarpOutSequence))
				self.World.AddFrameEndTask(w =>
				{
					if (!w.Disposing)
						w.Add(new SpriteEffect(destinationpos, w, image, info.WarpOutSequence, info.Palette));
				});

			if (info.WarpOutSound != null)
				Game.Sound.Play(SoundType.World, info.WarpOutSound, self.CenterPosition);

			return true;
		}
	}
}
