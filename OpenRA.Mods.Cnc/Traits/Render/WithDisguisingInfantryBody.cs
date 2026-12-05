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

using System.Collections.Generic;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Cnc.Traits.Render
{
	sealed class WithDisguisingInfantryBodyInfo : WithInfantryBodyInfo, Requires<DisguiseInfo>
	{
		public override object Create(ActorInitializer init) { return new WithDisguisingInfantryBody(init, this); }
	}

	sealed class WithDisguisingInfantryBody : WithInfantryBody, IRenderModifier
	{
		readonly Disguise disguise;
		readonly RenderSprites rs;
		ActorInfo disguiseActor;
		Player disguisePlayer;
		WithInfantryBodyInfo disguiseInfantryBody;
		string disguiseImage;

		ActorInfo defaultDisguiseActor;
		Player defaultDisguiseOwner;
		WithInfantryBodyInfo defaultDisguiseBody;
		Animation defaultDisguiseAnimation;
		string defaultDisguisePalette;
		bool defaultDisguiseIsPlayerPalette;
		bool defaultDisguiseMoving;

		public WithDisguisingInfantryBody(ActorInitializer init, WithDisguisingInfantryBodyInfo info)
			: base(init, info)
		{
			rs = init.Self.Trait<RenderSprites>();
			disguise = init.Self.Trait<Disguise>();
		}

		protected override WithInfantryBodyInfo GetDisplayInfo()
		{
			return disguiseInfantryBody ?? Info;
		}

		void UpdateDefaultDisguiseAnimation(Actor self)
		{
			var desiredActor = disguise.DefaultDisguiseActor;
			if (desiredActor == defaultDisguiseActor && self.Owner == defaultDisguiseOwner)
				return;

			defaultDisguiseActor = desiredActor;
			defaultDisguiseOwner = self.Owner;
			defaultDisguiseBody = null;
			defaultDisguiseAnimation = null;
			defaultDisguisePalette = null;
			defaultDisguiseIsPlayerPalette = false;
			defaultDisguiseMoving = false;

			if (desiredActor == null || self.Owner?.Faction == null)
				return;

			var renderSprites = desiredActor.TraitInfoOrDefault<RenderSpritesInfo>();
			var infantryBody = desiredActor.TraitInfos<WithInfantryBodyInfo>()
				.FirstOrDefault(t => t.EnabledByDefault);
			if (renderSprites == null || infantryBody == null)
				return;

			var image = renderSprites.GetImage(desiredActor, self.Owner.Faction.InternalName).ToLowerInvariant();
			if (!self.World.Map.Sequences.HasImage(image))
				return;

			var standSeq = infantryBody.StandSequences
				.FirstOrDefault(s => self.World.Map.Sequences.HasSequence(image, s));
			if (standSeq == null)
				return;

			defaultDisguiseBody = infantryBody;
			defaultDisguiseAnimation = new Animation(self.World, image, RenderSprites.MakeFacingFunc(self));
			defaultDisguiseAnimation.PlayRepeating(standSeq);
			defaultDisguisePalette = infantryBody.Palette ?? renderSprites.Palette ?? renderSprites.PlayerPalette;
			defaultDisguiseIsPlayerPalette = infantryBody.Palette != null ? infantryBody.IsPlayerPalette : renderSprites.Palette == null;
		}

		protected override void Tick(Actor self)
		{
			if (IsTraitDisabled)
				return;

			if (disguise.AsActor != disguiseActor || disguise.AsPlayer != disguisePlayer)
			{
				// Force actor back to the stand state to avoid mismatched sequences
				PlayStandAnimation(self);

				disguiseActor = disguise.AsActor;
				disguisePlayer = disguise.AsPlayer;
				disguiseImage = null;
				disguiseInfantryBody = null;

				RenderSpritesInfo disguiseRenderSprites = null;
				if (disguisePlayer != null)
				{
					var renderSprites = disguiseActor.TraitInfoOrDefault<RenderSpritesInfo>();
					var infantryBody = disguiseActor.TraitInfos<WithInfantryBodyInfo>()
						.FirstOrDefault(t => t.EnabledByDefault);
					if (renderSprites != null && infantryBody != null)
					{
						disguiseImage = renderSprites.GetImage(disguiseActor, disguisePlayer.Faction.InternalName);
						disguiseInfantryBody = infantryBody;
						disguiseRenderSprites = renderSprites;
					}
				}

				var targetImage = (disguiseImage ?? rs.GetImage(self)).ToLowerInvariant();
				var displayInfo = GetDisplayInfo();
				var sequence = displayInfo.StandSequences
					.Where(s => self.World.Map.Sequences.HasSequence(targetImage, s))
					.RandomOrDefault(Game.CosmeticRandom);
				if (sequence != null)
				{
					DefaultAnimation.ChangeImage(targetImage, sequence);
					PlayStandAnimation(self);
				}

				if (disguiseRenderSprites != null)
				{
					var palette = displayInfo.Palette ?? disguiseRenderSprites.Palette ?? disguiseRenderSprites.PlayerPalette;
					var isPlayerPalette = displayInfo.Palette != null ? displayInfo.IsPlayerPalette : disguiseRenderSprites.Palette == null;
					rs.UpdatePalette(DefaultAnimationWithOffset, palette, isPlayerPalette);
				}
				else
					rs.UpdatePalette(DefaultAnimationWithOffset, Info.Palette, Info.IsPlayerPalette);

				rs.UpdatePalette();
			}

			base.Tick(self);

			UpdateDefaultDisguiseAnimation(self);
			if (defaultDisguiseAnimation != null && !disguise.Disguised)
			{
				var moving = state == AnimationState.Moving;
				if (moving != defaultDisguiseMoving)
				{
					defaultDisguiseMoving = moving;
					var seq = moving
						? defaultDisguiseBody.MoveSequence
						: defaultDisguiseBody.StandSequences.FirstOrDefault(defaultDisguiseAnimation.HasSequence);
					if (!string.IsNullOrEmpty(seq) && defaultDisguiseAnimation.HasSequence(seq))
						defaultDisguiseAnimation.PlayRepeating(seq);
				}

				defaultDisguiseAnimation.Tick();
			}
		}

		IEnumerable<IRenderable> IRenderModifier.ModifyRender(Actor self, WorldRenderer wr, IEnumerable<IRenderable> r)
		{
			if (IsTraitDisabled)
				return r;

			var renderPlayer = self.World.RenderPlayer;
			var isAlliedViewer = renderPlayer == null || self.Owner.IsAlliedWith(renderPlayer);

			if (disguise.Disguised)
			{
				if (isAlliedViewer && disguise.DisguisedAlpha < 1f)
					return r.Select(a => !a.IsDecoration && a is IModifyableRenderable mr ? mr.WithAlpha(disguise.DisguisedAlpha) : a);

				return r;
			}

			if (!isAlliedViewer && !disguise.IsRevealed && defaultDisguiseAnimation != null && defaultDisguisePalette != null)
			{
				var paletteName = defaultDisguiseIsPlayerPalette ? defaultDisguisePalette + self.Owner.InternalName : defaultDisguisePalette;
				var palette = wr.Palette(paletteName);
				return r.Where(a => a.IsDecoration).Concat(defaultDisguiseAnimation.Render(self.CenterPosition, WVec.Zero, 0, palette));
			}

			return r;
		}

		IEnumerable<Rectangle> IRenderModifier.ModifyScreenBounds(Actor self, WorldRenderer wr, IEnumerable<Rectangle> bounds)
		{
			return bounds;
		}
	}
}
