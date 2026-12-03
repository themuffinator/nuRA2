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

using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.Render
{
	[Desc("Creates the illusion of another actor.")]
	sealed class WithMirageSpriteBodyInfo : WithSpriteBodyInfo, Requires<MirageInfo>
	{
		public override object Create(ActorInitializer init) { return new WithMirageSpriteBody(init, this); }
	}

	sealed class WithMirageSpriteBody : WithSpriteBody, ITick, IAutoMouseBounds, IMouseBoundsExpander
	{
		readonly Mirage mirage;
		readonly RenderSprites renderSprites;
		ActorInfo disguiseActor;
		Player disguisePlayer;
		string disguiseImage;
		bool hasDisguiseSprite;

		public WithMirageSpriteBody(ActorInitializer init, WithMirageSpriteBodyInfo info)
			: base(init, info)
		{
			var self = init.Self;
			renderSprites = self.Trait<RenderSprites>();
			mirage = self.Trait<Mirage>();
		}

		protected override void TraitEnabled(Actor self)
		{
			base.TraitEnabled(self);
			UpdateDisguise(self);
			if (self.IsInWorld && !self.Disposed)
				self.World.ScreenMap.AddOrUpdate(self);
		}

		protected override void TraitDisabled(Actor self)
		{
			base.TraitDisabled(self);
			if (self.IsInWorld && !self.Disposed)
				self.World.ScreenMap.AddOrUpdate(self);
		}

		void ITick.Tick(Actor self)
		{
			UpdateDisguise(self);
		}

		void UpdateDisguise(Actor self)
		{
			if (IsTraitDisabled || IsTraitPaused || mirage.ActorType == null)
				return;

			if (mirage.ActorType != disguiseActor || mirage.Owner != disguisePlayer)
			{
				disguiseActor = mirage.ActorType;
				disguisePlayer = mirage.Owner;
				disguiseImage = null;
				hasDisguiseSprite = false;

				if (disguisePlayer?.Faction != null)
				{
					var renderSpritesInfo = disguiseActor.TraitInfoOrDefault<RenderSpritesInfo>();
					if (renderSpritesInfo != null)
						disguiseImage = renderSpritesInfo.GetImage(disguiseActor, disguisePlayer.Faction.InternalName);
				}

				var withSpriteBody = disguiseActor.TraitInfoOrDefault<WithSpriteBodyInfo>();
				if (withSpriteBody != null
					&& self.World.Map.Sequences.HasImage(disguiseImage)
					&& self.World.Map.Sequences.HasSequence(disguiseImage, withSpriteBody.Sequence))
				{
					DefaultAnimation.ChangeImage(disguiseImage, withSpriteBody.Sequence);
					DefaultAnimation.PlayRepeating(NormalizeSequence(self, withSpriteBody.Sequence));
					hasDisguiseSprite = true;
				}

				renderSprites.UpdatePalette();
				if (self.IsInWorld && !self.Disposed)
					self.World.ScreenMap.AddOrUpdate(self);
			}
		}

		Rectangle IAutoMouseBounds.AutoMouseoverBounds(Actor self, WorldRenderer wr)
		{
			if (IsTraitDisabled || !hasDisguiseSprite)
				return Rectangle.Empty;

			return DefaultAnimation.ScreenBounds(wr, self.CenterPosition, WVec.Zero);
		}
	}
}
