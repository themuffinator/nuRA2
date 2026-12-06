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

using System.Collections.Immutable;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.Sound
{
	[Desc("Plays a retail-style movement start sound when a mobile unit begins moving.")]
	public sealed class WithMoveSoundInfo : ConditionalTraitInfo
	{
		[Desc("Sound files to choose from when the actor starts moving.")]
		public readonly ImmutableArray<string> SoundFiles = [];

		[Desc("Enable movement start sound playback.")]
		public readonly bool Enabled = true;

		[Desc("Minimum delay (in ticks) between movement start sounds.")]
		public readonly int Cooldown = 45;

		[Desc("Whether the sound can be heard under fog of war.")]
		public readonly bool AudibleThroughFog = false;

		public override object Create(ActorInitializer init) { return new WithMoveSound(this); }
	}

	public sealed class WithMoveSound : ConditionalTrait<WithMoveSoundInfo>, ITick, INotifyCreated
	{
		IMove move;
		bool wasMoving;
		int cooldownTicks;

		public WithMoveSound(WithMoveSoundInfo info)
			: base(info) { }

		protected override void Created(Actor self)
		{
			base.Created(self);
			move = self.TraitOrDefault<IMove>();
		}

		void ITick.Tick(Actor self)
		{
			if (cooldownTicks > 0)
				cooldownTicks--;

			if (!Info.Enabled || move == null || IsTraitDisabled || !self.IsInWorld || Info.SoundFiles.Length == 0)
			{
				wasMoving = false;
				return;
			}

			var isMoving = move.CurrentMovementTypes.HasMovementType(MovementType.Horizontal);
			if (isMoving && !wasMoving && cooldownTicks <= 0)
			{
				if (Info.AudibleThroughFog || !self.World.FogObscures(self))
				{
					var clip = Info.SoundFiles.Random(Game.CosmeticRandom);
					Game.Sound.Play(SoundType.World, clip, self.CenterPosition);
				}

				cooldownTicks = Info.Cooldown;
			}

			wasMoving = isMoving;
		}
	}
}
