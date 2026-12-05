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
	[Desc("Plays world sounds when passengers enter or exit Cargo (e.g. IFV turret transformation sound).")]
	public sealed class WithCargoSoundInfo : ConditionalTraitInfo, Requires<CargoInfo>
	{
		[Desc("Sounds played when a passenger enters this transport.")]
		public readonly ImmutableArray<string> EnterSounds = [];

		[Desc("Sounds played when a passenger exits this transport.")]
		public readonly ImmutableArray<string> ExitSounds = [];

		[Desc("Whether the sound can be heard under fog of war.")]
		public readonly bool AudibleThroughFog = false;

		public override object Create(ActorInitializer init) { return new WithCargoSound(this); }
	}

	public sealed class WithCargoSound : ConditionalTrait<WithCargoSoundInfo>, INotifyPassengerEntered, INotifyPassengerExited
	{
		public WithCargoSound(WithCargoSoundInfo info)
			: base(info) { }

		void INotifyPassengerEntered.OnPassengerEntered(Actor self, Actor passenger)
		{
			PlaySound(self, Info.EnterSounds);
		}

		void INotifyPassengerExited.OnPassengerExited(Actor self, Actor passenger)
		{
			PlaySound(self, Info.ExitSounds);
		}

		void PlaySound(Actor self, ImmutableArray<string> sounds)
		{
			if (IsTraitDisabled || sounds.Length == 0 || !self.IsInWorld || self.IsDead || self.Disposed)
				return;

			if (!Info.AudibleThroughFog && self.World.FogObscures(self))
				return;

			Game.Sound.Play(SoundType.World, sounds.Random(Game.CosmeticRandom), self.CenterPosition);
		}
	}
}
