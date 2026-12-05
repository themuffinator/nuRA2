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

namespace OpenRA.Mods.RA2.Traits.Sound
{
	[Desc("Plays world sounds when a condition transitions between disabled and enabled (e.g. amphibious enter/leave water splashes).")]
	public sealed class WithConditionSoundInfo : ConditionalTraitInfo
	{
		[Desc("Sounds played when the condition becomes active.")]
		public readonly ImmutableArray<string> EnabledSounds = [];

		[Desc("Sounds played when the condition becomes inactive.")]
		public readonly ImmutableArray<string> DisabledSounds = [];

		[Desc("Whether to play EnabledSounds immediately if the condition is already active when the actor is created.")]
		public readonly bool PlayOnCreated = false;

		[Desc("Whether the sound can be heard under fog of war.")]
		public readonly bool AudibleThroughFog = false;

		public override object Create(ActorInitializer init) { return new WithConditionSound(this); }
	}

	public sealed class WithConditionSound : ConditionalTrait<WithConditionSoundInfo>
	{
		bool initialized;

		public WithConditionSound(WithConditionSoundInfo info)
			: base(info) { }

		protected override void Created(Actor self)
		{
			base.Created(self);
			initialized = true;

			if (Info.PlayOnCreated && !IsTraitDisabled)
				PlaySound(self, Info.EnabledSounds);
		}

		protected override void TraitEnabled(Actor self)
		{
			if (!initialized)
				return;

			PlaySound(self, Info.EnabledSounds);
		}

		protected override void TraitDisabled(Actor self)
		{
			if (!initialized)
				return;

			PlaySound(self, Info.DisabledSounds);
		}

		void PlaySound(Actor self, ImmutableArray<string> sounds)
		{
			if (sounds.Length == 0 || !self.IsInWorld || self.IsDead || self.Disposed)
				return;

			if (!Info.AudibleThroughFog && self.World.FogObscures(self))
				return;

			Game.Sound.Play(SoundType.World, sounds.Random(Game.CosmeticRandom), self.CenterPosition);
		}
	}
}
