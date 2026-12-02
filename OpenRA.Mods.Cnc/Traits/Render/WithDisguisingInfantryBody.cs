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

using System.Linq;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Traits;

namespace OpenRA.Mods.Cnc.Traits.Render
{
	sealed class WithDisguisingInfantryBodyInfo : WithInfantryBodyInfo, Requires<DisguiseInfo>
	{
		public override object Create(ActorInitializer init) { return new WithDisguisingInfantryBody(init, this); }
	}

	sealed class WithDisguisingInfantryBody : WithInfantryBody
	{
		readonly Disguise disguise;
		readonly RenderSprites rs;
		ActorInfo disguiseActor;
		Player disguisePlayer;
		WithInfantryBodyInfo disguiseInfantryBody;
		string disguiseImage;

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
		}
	}
}
