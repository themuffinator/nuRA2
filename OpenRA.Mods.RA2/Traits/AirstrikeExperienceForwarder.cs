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

using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Forwards experience gained by a summoned airstrike aircraft (e.g. Boris MiG) back to the calling actor.")]
	public sealed class AirstrikeExperienceForwarderInfo : TraitInfo
	{
		public override object Create(ActorInitializer init) { return new AirstrikeExperienceForwarder(); }
	}

	public sealed class AirstrikeExperienceForwarder : INotifyExperienceGained
	{
		Actor caller;

		public void SetCaller(Actor source)
		{
			caller = source;
		}

		void INotifyExperienceGained.ExperienceGained(Actor self, int experience, bool silent)
		{
			if (experience <= 0 || caller == null || caller.IsDead || caller.Disposed)
				return;

			if (caller.Owner != self.Owner)
				return;

			caller.TraitOrDefault<GainsExperience>()?.GiveExperience(experience, silent);
		}
	}
}
