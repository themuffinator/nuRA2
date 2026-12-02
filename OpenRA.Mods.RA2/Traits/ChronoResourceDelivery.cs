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

using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Activities;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("When returning to a refinery to deliver resources, this actor will teleport if possible.")]
	public class ChronoResourceDeliveryInfo : TraitInfo, Requires<HarvesterInfo>
	{
		[Desc("The number of ticks between each check to see if we can teleport to the refinery.")]
		public readonly int CheckTeleportDelay = 10;

		[Desc("Image used for the teleport effects. Defaults to the actor's type.")]
		public readonly string Image = null;

		[Desc("Sequence used for the effect played where the harvester jumped from.")]
		[SequenceReference("Image", allowNullImage: true)]
		public readonly string WarpInSequence = null;

		[Desc("Sequence used for the effect played where the harvester jumped to.")]
		[SequenceReference("Image", allowNullImage: true)]
		public readonly string WarpOutSequence = null;

		[Desc("Palette to render the warp in/out sprites in.")]
		[PaletteReference]
		public readonly string Palette = "effect";

		[Desc("Sound played where the harvester jumped from.")]
		public readonly string WarpInSound = null;

		[Desc("Sound where the harvester jumped to.")]
		public readonly string WarpOutSound = null;

		public override object Create(ActorInitializer init) { return new ChronoResourceDelivery(this); }
	}

	public class ChronoResourceDelivery : INotifyHarvestAction, INotifyDockClientMoving, ITick, ISync
	{
		readonly ChronoResourceDeliveryInfo info;

		CPos? destination;
		Actor refinery;
		IDockHost dockHost;

		[VerifySync]
		int ticksTillCheck;

		// TODO: Rewrite this entire thing, possible to be a subclass of harvester
		// and make it work properly with activities
		public ChronoResourceDelivery(ChronoResourceDeliveryInfo info)
		{
			this.info = info;
		}

		void ITick.Tick(Actor self)
		{
			if (!destination.HasValue || self.IsDead || self.Disposed || !self.IsInWorld)
				return;

			if (ticksTillCheck <= 0)
			{
				ticksTillCheck = info.CheckTeleportDelay;

				TeleportIfPossible(self);
			}
			else
				ticksTillCheck--;
		}

		void INotifyHarvestAction.MovingToResources(Actor self, CPos targetCell)
		{
			Reset();
		}

		void INotifyHarvestAction.MovementCancelled(Actor self)
		{
			Reset();
		}

		void INotifyHarvestAction.Harvested(Actor self, string resourceType) { }

		void INotifyDockClientMoving.MovingToDock(Actor self, Actor hostActor, IDockHost host)
		{
			var targetCell = self.World.Map.CellContaining(host.DockPosition);
			if (destination != null && destination.Value != targetCell)
				ticksTillCheck = 0;

			refinery = hostActor;
			dockHost = host;
			destination = targetCell;
		}

		void INotifyDockClientMoving.MovementCancelled(Actor self)
		{
			Reset();
		}

		void TeleportIfPossible(Actor self)
		{
			if (self.IsDead || self.Disposed || !self.IsInWorld)
				return;

			// We're already here; no need to interfere.
			if (self.Location == destination.Value)
			{
				Reset();
				return;
			}

			if (refinery == null || refinery.IsDead || refinery.Disposed || !refinery.IsInWorld || refinery.Owner != self.Owner)
			{
				Reset();
				return;
			}

			var mobile = self.TraitOrDefault<Mobile>();
			if (mobile != null && (mobile.IsTraitDisabled || mobile.IsTraitPaused))
				return;

			var temporal = self.TraitOrDefault<TemporalErasable>();
			if (temporal != null && temporal.IsFrozen)
				return;

			// HACK: Cancelling the current activity will call Reset, so cache the destination here
			var dest = destination.Value;
			var hostActor = refinery;
			var host = dockHost;
			var pos = self.Trait<IPositionable>();
			if (pos.CanEnterCell(dest))
			{
				self.CancelActivity();
				self.QueueActivity(new ChronoResourceTeleport(dest, info, hostActor));

				// HACK: Manually queue a delivery and new find since we just cancelled all activities
				self.QueueActivity(new MoveToDock(self, hostActor, host));
				self.QueueActivity(new FindAndDeliverResources(self));
				Reset();
			}
		}

		void Reset()
		{
			ticksTillCheck = 0;
			destination = null;
			refinery = null;
			dockHost = null;
		}
	}
}
