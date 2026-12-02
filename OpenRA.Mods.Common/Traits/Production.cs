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
using System.Collections.Immutable;
using System.Linq;
using OpenRA.Mods.Common.Pathfinder;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[Desc("This unit has access to build queues.")]
	public class ProductionInfo : PausableConditionalTraitInfo
	{
		[FieldLoader.Require]
		[Desc("e.g. Infantry, Vehicles, Aircraft, Buildings")]
		public readonly ImmutableArray<string> Produces = [];

		[Desc("When owner is changed, should the Faction be updated to the new owner's faction?")]
		public readonly bool UpdateFactionOnOwnerChange = false;

		public override object Create(ActorInitializer init) { return new Production(init, this); }
	}

	public class Production : PausableConditionalTrait<ProductionInfo>, INotifyOwnerChanged
	{
		RallyPoint rp;

		public string Faction { get; private set; }

		public Production(ActorInitializer init, ProductionInfo info)
			: base(info)
		{
			Faction = init.GetValue<FactionInit, string>(init.Self.Owner.Faction.InternalName);
		}

		protected override void Created(Actor self)
		{
			rp = self.TraitOrDefault<RallyPoint>();
			base.Created(self);
		}

		public virtual void DoProduction(Actor self, ActorInfo producee, ExitInfo exitinfo, string productionType, TypeDictionary inits)
		{
			var exit = CPos.Zero;
			var exitLocations = new List<CPos>();

			// Clone the initializer dictionary for the new actor
			var td = new TypeDictionary(inits);

			if (exitinfo != null && self.OccupiesSpace != null && producee.HasTraitInfo<IOccupySpaceInfo>())
			{
				exit = self.Location + exitinfo.ExitCell;
				var spawn = self.CenterPosition + exitinfo.SpawnOffset;
				var to = self.World.Map.CenterOfCell(exit);

				WAngle initialFacing;
				if (!exitinfo.Facing.HasValue)
				{
					var delta = to - spawn;
					if (delta.HorizontalLengthSquared == 0)
					{
						var fi = producee.TraitInfoOrDefault<IFacingInfo>();
						initialFacing = fi != null ? fi.GetInitialFacing() : WAngle.Zero;
					}
					else
						initialFacing = delta.Yaw;
				}
				else
					initialFacing = exitinfo.Facing.Value;

				exitLocations = rp != null && rp.Path.Count > 0 ? rp.Path : [exit];

				td.Add(new LocationInit(exit));
				td.Add(new CenterPositionInit(spawn));
				td.Add(new FacingInit(initialFacing));
				if (exitinfo != null)
				{
					td.Add(new CreationActivityDelayInit(exitinfo.ExitDelay));
					td.Add(new RallyPointInit(exitLocations.ToArray()));
				}
			}

			self.World.AddFrameEndTask(w =>
			{
				var newUnit = self.World.CreateActor(producee.Name, td);
				if (!self.IsDead)
					foreach (var t in self.TraitsImplementing<INotifyProduction>())
						t.UnitProduced(self, newUnit, exit);

				var notifyOthers = self.World.ActorsWithTrait<INotifyOtherProduction>();
				foreach (var notify in notifyOthers)
					notify.Trait.UnitProducedByOther(notify.Actor, self, newUnit, productionType, td);
			});
		}

		protected virtual Exit SelectExit(Actor self, ActorInfo producee, string productionType, Func<Exit, bool> p)
		{
			var mobileInfo = producee.TraitInfoOrDefault<MobileInfo>();
			var locomotor = mobileInfo != null
				? self.World.WorldActor.TraitsImplementing<Locomotor>().FirstOrDefault(l => l.Info.Name == mobileInfo.Locomotor)
				: null;
			var pathFinder = locomotor != null ? self.World.WorldActor.TraitOrDefault<IPathFinder>() : null;

			if (rp != null && rp.Path.Count > 0)
			{
				var rallyCell = rp.Path[0];
				if (pathFinder != null)
				{
					var reachable = self.NearestExitOrDefault(self.World.Map.CenterOfCell(rallyCell), productionType,
						e => p(e) && pathFinder.PathExistsForLocomotor(locomotor, self.Location + e.Info.ExitCell, rallyCell));
					if (reachable != null)
						return reachable;
				}

				return self.NearestExitOrDefault(self.World.Map.CenterOfCell(rallyCell), productionType, p);
			}

			if (locomotor != null)
			{
				var nonTrapped = self.RandomExitOrDefault(self.World, productionType,
					e => p(e) && HasPassableNeighbor(self, locomotor, self.Location + e.Info.ExitCell));
				if (nonTrapped != null)
					return nonTrapped;
			}

			return self.RandomExitOrDefault(self.World, productionType, p);
		}

		static bool HasPassableNeighbor(Actor self, Locomotor locomotor, CPos exitCell)
		{
			foreach (var dir in CVec.Directions)
			{
				var neighbor = exitCell + dir;
				if (!self.World.Map.Contains(neighbor))
					continue;

				if (locomotor.MovementCostForCell(neighbor) != PathGraph.MovementCostForUnreachableCell &&
					!self.OccupiesSpace.OccupiedCells().Any(c => c.Cell == neighbor))
					return true;
			}

			return false;
		}

		protected Exit SelectExit(Actor self, ActorInfo producee, string productionType)
		{
			var reservable = self.TraitOrDefault<Reservable>();
			if (reservable != null)
			{
				// Prefer completely unoccupied pads before displacing a yielding aircraft.
				var freeExit = SelectExit(self, producee, productionType, e => CanUseExit(self, producee, e.Info)
					&& !reservable.HasAnyReservation(e));
				if (freeExit != null)
					return freeExit;
			}

			return SelectExit(self, producee, productionType, e => CanUseExit(self, producee, e.Info)
				&& (reservable == null || !reservable.IsExitReserved(e)));
		}

		public virtual bool Produce(Actor self, ActorInfo producee, string productionType, TypeDictionary inits, int refundableValue)
		{
			if (IsTraitDisabled || IsTraitPaused || Reservable.IsReserved(self))
				return false;

			// Pick a spawn/exit point pair
			var exit = SelectExit(self, producee, productionType);
			if (exit != null || self.OccupiesSpace == null || !producee.HasTraitInfo<IOccupySpaceInfo>())
			{
				DoProduction(self, producee, exit?.Info, productionType, inits);
				return true;
			}

			return false;
		}

		static bool CanUseExit(Actor self, ActorInfo producee, ExitInfo s)
		{
			var mobileInfo = producee.TraitInfoOrDefault<MobileInfo>();
			if (mobileInfo == null)
				return true;

			var exitCell = self.Location + s.ExitCell;
			if (!mobileInfo.CanEnterCell(self.World, null, exitCell, check: BlockedByActor.None))
				return false;

			self.NotifyBlocker(exitCell);

			var subCell = mobileInfo.LocomotorInfo.SharesCell ? SubCell.Any : SubCell.FullCell;
			return mobileInfo.CanEnterCell(self.World, self, exitCell, subCell, ignoreActor: self);
		}

		void INotifyOwnerChanged.OnOwnerChanged(Actor self, Player oldOwner, Player newOwner)
		{
			if (Info.UpdateFactionOnOwnerChange)
				Faction = self.Owner.Faction.InternalName;
		}
	}

	public class RallyPointInit : ValueActorInit<CPos[]>, ISingleInstanceInit
	{
		public RallyPointInit(CPos[] value)
			: base(value) { }
	}
}
