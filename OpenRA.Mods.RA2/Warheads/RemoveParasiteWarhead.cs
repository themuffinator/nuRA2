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
using OpenRA.GameRules;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Warheads
{
	[Desc("Removes or kills matching parasites attached to impacted actors",
		"(e.g. Repair IFV removing Terror Drones, Dolphin Sonic freeing ships from Giant Squids).")]
	public class RemoveParasiteWarhead : Warhead
	{
		[Desc("Parasite types to remove. Empty removes any parasite.")]
		public readonly HashSet<string> ParasiteTypes = [];

		[Desc("If true, detaches the parasite back into the world instead of killing it immediately.")]
		public readonly bool ReleaseInsteadOfKill = false;

		[Desc("Damage dealt to the released parasite when ReleaseInsteadOfKill is true.")]
		public readonly int DamageToParasite = 0;

		[Desc("Radius used when impacting a ground or water position.")]
		public readonly WDist Range = new(512);

		public override void DoImpact(in Target target, WarheadArgs args)
		{
			var firedBy = args.SourceActor;
			if (firedBy == null || firedBy.Disposed || target.Type == TargetType.Invalid)
				return;

			if (target.Type == TargetType.Actor)
			{
				TryRemove(target.Actor, firedBy);
				return;
			}

			foreach (var actor in firedBy.World.FindActorsInCircle(target.CenterPosition, Range))
				TryRemove(actor, firedBy);
		}

		void TryRemove(Actor actor, Actor firedBy)
		{
			if (actor == null || actor.IsDead || actor.Disposed || !actor.IsInWorld || !IsValidAgainst(actor, firedBy))
				return;

			foreach (var parasiteable in actor.TraitsImplementing<Parasiteable>())
			{
				if (!parasiteable.IsParasitized)
					continue;

				if (ParasiteTypes.Count > 0 && !ParasiteTypes.Contains(parasiteable.ParasiteType))
					continue;

				parasiteable.PurgeParasite(!ReleaseInsteadOfKill, firedBy, DamageToParasite);
			}
		}
	}
}
