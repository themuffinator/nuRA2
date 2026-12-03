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
	[Desc("Charges an allied Tesla Coil via TeslaChargeable when struck by a Tesla Trooper's AssaultBolt.")]
	public sealed class ChargeTeslaWarhead : Warhead
	{
		[Desc("Duration in ticks that this charger remains active on the Tesla Coil per bolt.")]
		public readonly int HoldTicks = 60;

		[Desc("Search radius around impact position when projectile impacts terrain position rather than an actor.")]
		public readonly WDist Range = WDist.FromCells(1);

		public override void DoImpact(in Target target, WarheadArgs args)
		{
			var firedBy = args.SourceActor;
			if (firedBy == null || firedBy.Disposed || HoldTicks <= 0)
				return;

			var victim = target.Type == TargetType.Actor
				? target.Actor
				: (args.WeaponTarget.Type == TargetType.Actor ? args.WeaponTarget.Actor : null);

			if (victim != null && !victim.IsDead && !victim.Disposed && victim.IsInWorld)
			{
				if (IsValidAgainst(victim, firedBy))
					victim.TraitOrDefault<TeslaChargeable>()?.ApplyCharge(firedBy, HoldTicks);
				return;
			}

			if (Range <= WDist.Zero)
				return;

			foreach (var actor in firedBy.World.FindActorsInCircle(target.CenterPosition, Range))
			{
				if (actor.IsDead || actor.Disposed || !actor.IsInWorld || !IsValidAgainst(actor, firedBy))
					continue;

				var chargeable = actor.TraitOrDefault<TeslaChargeable>();
				if (chargeable != null)
				{
					chargeable.ApplyCharge(firedBy, HoldTicks);
					return;
				}
			}
		}
	}
}
