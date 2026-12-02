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

using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Activities;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[Desc("Reserve landing places for aircraft.")]
	public class ReservableInfo : TraitInfo
	{
		[Desc("Maximum number of aircraft that can simultaneously reserve landing pads on this actor.")]
		public readonly int MaxReservations = 1;

		public override object Create(ActorInitializer init) { return new Reservable(this); }
	}

	public class Reservable : ITick, INotifyOwnerChanged, INotifySold, INotifyActorDisposing, INotifyCreated
	{
		sealed class Reservation
		{
			public readonly Actor Actor;
			public readonly Aircraft Aircraft;
			public readonly Exit Exit;

			public Reservation(Actor actor, Aircraft aircraft, Exit exit)
			{
				Actor = actor;
				Aircraft = aircraft;
				Exit = exit;
			}
		}

		public readonly ReservableInfo Info;
		readonly List<Reservation> reservations = [];
		RallyPoint rallyPoint;

		public Reservable(ReservableInfo info)
		{
			Info = info;
		}

		void INotifyCreated.Created(Actor self)
		{
			rallyPoint = self.TraitOrDefault<RallyPoint>();
		}

		void ITick.Tick(Actor self)
		{
			for (var i = reservations.Count - 1; i >= 0; i--)
			{
				var r = reservations[i];
				if (!Target.FromActor(r.Actor).IsValidFor(self))
				{
					// Not likely to arrive now.
					r.Aircraft.UnReserve();
				}
			}
		}

		static bool NeedsResupply(Actor forActor)
		{
			if (forActor == null || forActor.IsDead)
				return false;

			var health = forActor.TraitOrDefault<IHealth>();
			if (health != null && health.DamageState > DamageState.Undamaged)
				return true;

			var rearmable = forActor.TraitOrDefault<Rearmable>();
			if (rearmable != null && rearmable.RearmableAmmoPools.Any(p => !p.HasFullAmmo))
				return true;

			return false;
		}

		Exit PickAvailableExit(Actor self, Actor forActor)
		{
			var usedExits = reservations.Select(r => r.Exit).Where(e => e != null).ToHashSet();
			var freeExits = self.Exits().Where(e => !usedExits.Contains(e)).ToArray();
			if (freeExits.Length > 0)
				return freeExits.MinBy(e => (self.CenterPosition + e.Info.SpawnOffset - forActor.CenterPosition).HorizontalLengthSquared);

			return self.NearestExitOrDefault(forActor.CenterPosition);
		}

		public Exit GetReservedExit(Actor forActor)
		{
			return reservations.FirstOrDefault(r => r.Actor == forActor)?.Exit;
		}

		public bool IsExitReserved(Exit exit)
		{
			return exit != null && reservations.Any(r => r.Exit == exit && !r.Aircraft.MayYieldReservation);
		}

		public bool HasAnyReservation(Exit exit)
		{
			return exit != null && reservations.Any(r => r.Exit == exit);
		}

		public static bool HasFreePad(Actor a)
		{
			var res = a.TraitOrDefault<Reservable>();
			return res == null || res.reservations.Count < res.Info.MaxReservations;
		}

		public IDisposable Reserve(Actor self, Actor forActor, Aircraft forAircraft)
		{
			var existing = reservations.FirstOrDefault(r => r.Actor == forActor);
			var projectedCount = existing != null ? reservations.Count - 1 : reservations.Count;

			if (projectedCount >= Info.MaxReservations)
			{
				// Prefer evicting an airborne yielding aircraft before displacing one parked on a pad.
				var yielding = reservations.FirstOrDefault(r => r.Actor != forActor && r.Aircraft.MayYieldReservation && r.Aircraft.GetActorBelow() != self)
					?? reservations.FirstOrDefault(r => r.Actor != forActor && r.Aircraft.MayYieldReservation);
				if (yielding != null)
					UnReserve(self, yielding);
				else
					return null;
			}

			if (existing != null)
				reservations.Remove(existing);

			var exit = existing?.Exit ?? PickAvailableExit(self, forActor);
			var entry = new Reservation(forActor, forAircraft, exit);
			reservations.Add(entry);

			// NOTE: we really don't care about the GC eating DisposableActions that apply to a world *other* than
			// the one we're playing in.
			return new DisposableAction(
				() => reservations.Remove(entry),
				() => Game.RunAfterTick(() =>
				{
					if (Game.IsCurrentWorld(self.World))
						throw new InvalidOperationException(
							$"Attempted to finalize an undisposed DisposableAction. {forActor.Info.Name} ({forActor.ActorID}) reserved {self.Info.Name} ({self.ActorID})");
				}));
		}

		public static bool IsReserved(Actor a)
		{
			var res = a.TraitOrDefault<Reservable>();
			if (res == null)
				return false;

			var activeCount = res.reservations.Count(r => !r.Aircraft.MayYieldReservation);
			return activeCount >= res.Info.MaxReservations;
		}

		public static bool IsAvailableFor(Actor reservable, Actor forActor)
		{
			var res = reservable.TraitOrDefault<Reservable>();
			if (res == null)
				return true;

			if (res.reservations.Any(r => r.Actor == forActor))
				return true;

			if (res.reservations.Count < res.Info.MaxReservations)
				return true;

			// Prevent idle full-ammo aircraft from kicking each other off in an endless loop;
			// allow evicting a yielding aircraft only when the incoming aircraft needs resupply.
			return NeedsResupply(forActor) && res.reservations.Any(r => r.Aircraft.MayYieldReservation);
		}

		void UnReserve(Actor self, Reservation entry)
		{
			if (!entry.Actor.IsDead && !entry.Actor.Disposed && entry.Actor.IsInWorld && entry.Aircraft.GetActorBelow() == self)
			{
				// HACK: Cache this in a local var, such that the inner activity of AttackMoveActivity can access the trait easily after UnReserve
				var aircraft = entry.Aircraft;
				var actor = entry.Actor;
				if (rallyPoint != null && rallyPoint.Path.Count > 0)
					foreach (var cell in rallyPoint.Path)
						actor.QueueActivity(new AttackMoveActivity(actor, () => aircraft.MoveTo(cell, 1, targetLineColor: Color.OrangeRed)));
				else
					actor.QueueActivity(new TakeOff(actor));
			}

			entry.Aircraft.UnReserve();
		}

		void UnReserveAll(Actor self)
		{
			foreach (var entry in reservations.ToArray())
				UnReserve(self, entry);
		}

		void INotifyActorDisposing.Disposing(Actor self) { UnReserveAll(self); }

		void INotifyOwnerChanged.OnOwnerChanged(Actor self, Player oldOwner, Player newOwner) { UnReserveAll(self); }

		void INotifySold.Selling(Actor self) { UnReserveAll(self); }
		void INotifySold.Sold(Actor self) { UnReserveAll(self); }
	}
}
