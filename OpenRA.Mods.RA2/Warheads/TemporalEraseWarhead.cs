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

using OpenRA.GameRules;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Warheads
{
	[Desc("Applies temporal stasis and erasure progress to hit actors with the TemporalErasable trait.")]
	public class TemporalEraseWarhead : Warhead
	{
		[Desc("Temporal warp points removed per tick while the beam is held on the target.")]
		public readonly int PowerPerTick = 8;

		[Desc("Number of ticks the temporal beam persists from a single weapon pulse.")]
		public readonly int HoldTicks = 25;

		[Desc("Fallback radius used when impacting a ground position instead of a direct actor target.")]
		public readonly WDist Range = new(128);

		public override void DoImpact(in Target target, WarheadArgs args)
		{
			var firedBy = args.SourceActor;
			if (firedBy == null || firedBy.Disposed || target.Type == TargetType.Invalid)
				return;

			var modifiedPower = Util.ApplyPercentageModifiers(PowerPerTick, args.DamageModifiers);
			if (modifiedPower <= 0)
				modifiedPower = 1;

			if (target.Type == TargetType.Actor)
			{
				ApplyToVictim(target.Actor, firedBy, modifiedPower);
				return;
			}

			foreach (var victim in firedBy.World.FindActorsInCircle(target.CenterPosition, Range))
				ApplyToVictim(victim, firedBy, modifiedPower);
		}

		void ApplyToVictim(Actor victim, Actor firedBy, int modifiedPower)
		{
			if (victim == null || victim.IsDead || victim.Disposed || !victim.IsInWorld || !IsValidAgainst(victim, firedBy))
				return;

			var erasable = victim.TraitsImplementing<TemporalErasable>()
				.FirstEnabledConditionalTraitOrDefault();

			erasable?.ApplyTemporalBeam(firedBy, modifiedPower, HoldTicks);
		}
	}
}
