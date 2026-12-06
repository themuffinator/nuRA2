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
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Warheads
{
	[Desc("Retail Yuri's Revenge Magnetron LocomotorBeam warhead (IsLocomotor=yes): captures a targeted ground",
		"vehicle or mechanical naval vessel into continuous telekinetic levitation and pull via MagnetronController.")]
	public sealed class MagnetronPullWarhead : Warhead
	{
		public override void DoImpact(in Target target, WarheadArgs args)
		{
			var firedBy = args.SourceActor;
			if (firedBy == null || firedBy.IsDead || firedBy.Disposed || !firedBy.IsInWorld)
				return;

			// Beam/InstantHit projectiles may impact with Target.FromPos(...) (Terrain); recover the targeted actor via args.WeaponTarget.
			var victim = target.Type == TargetType.Actor
				? target.Actor
				: (args.WeaponTarget.Type == TargetType.Actor ? args.WeaponTarget.Actor : null);
			if (victim == null || victim.IsDead || victim.Disposed || !victim.IsInWorld || !IsValidAgainst(victim, firedBy))
				return;

			if (target.Type == TargetType.Terrain && (victim.CenterPosition - target.CenterPosition).HorizontalLengthSquared > 2048L * 2048L)
				return;

			var controller = firedBy.TraitOrDefault<MagnetronController>();
			if (controller != null)
			{
				controller.CaptureTarget(firedBy, victim);
				return;
			}

			// Fallback if fired by a non-Magnetron actor that lacks MagnetronController.
			var liftable = victim.TraitOrDefault<MagnetronLiftable>();
			liftable?.BeginLift(victim, firedBy);
		}
	}
}
