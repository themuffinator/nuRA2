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
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Redirects PenetratesBunker warhead damage (such as Floating Disc DiskWH) from an occupied Tank Bunker directly onto the bunkered vehicle.")]
	public sealed class BunkerDamageRedirectInfo : ConditionalTraitInfo, Requires<CargoInfo>
	{
		[Desc("Damage types that penetrate this bunker and damage the occupant directly instead of the bunker walls.")]
		public readonly BitSet<DamageType> PenetratingDamageTypes = new("PenetratesBunker");

		public override object Create(ActorInitializer init) { return new BunkerDamageRedirect(init.Self, this); }
	}

	public sealed class BunkerDamageRedirect : ConditionalTrait<BunkerDamageRedirectInfo>, IDamageTargetRedirector, ITick
	{
		readonly Cargo cargo;
		readonly List<Actor> deadPassengers = [];

		public BunkerDamageRedirect(Actor self, BunkerDamageRedirectInfo info)
			: base(info)
		{
			cargo = self.Trait<Cargo>();
		}

		Actor IDamageTargetRedirector.RedirectDamageTarget(Actor self, Actor firedBy, BitSet<DamageType> damageTypes)
		{
			if (IsTraitDisabled || cargo.IsEmpty() || !damageTypes.Overlaps(Info.PenetratingDamageTypes))
				return null;

			foreach (var passenger in cargo.Passengers)
			{
				if (passenger.IsDead || passenger.Disposed)
					continue;

				passenger.TraitOrDefault<IPositionable>()?.SetCenterPosition(passenger, self.CenterPosition);

				// Ensure a passenger killed inside the bunker is unloaded at frame end so the bunker walls lower cleanly.
				self.World.AddFrameEndTask(_ => CleanupDeadPassengers(self));
				return passenger;
			}

			return null;
		}

		void CleanupDeadPassengers(Actor self)
		{
			if (self.Disposed || cargo.IsEmpty())
				return;

			deadPassengers.Clear();
			foreach (var passenger in cargo.Passengers)
				if (passenger.IsDead || passenger.Disposed)
					deadPassengers.Add(passenger);

			for (var i = 0; i < deadPassengers.Count; i++)
				cargo.Unload(self, deadPassengers[i]);

			deadPassengers.Clear();
		}

		void ITick.Tick(Actor self)
		{
			CleanupDeadPassengers(self);
		}
	}
}
