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
	[Desc("Grants the owning player Spy Satellite full-map coverage while active.")]
	public class ProvidesSpySatInfo : ConditionalTraitInfo
	{
		public override object Create(ActorInitializer init) { return new ProvidesSpySat(this); }
	}

	public class ProvidesSpySat : ConditionalTrait<ProvidesSpySatInfo>, INotifyAddedToWorld, INotifyRemovedFromWorld,
		INotifyKilled, INotifyActorDisposing, INotifyOwnerChanged, INotifySold
	{
		SpySatWatcher registeredWatcher;
		bool selling;

		public ProvidesSpySat(ProvidesSpySatInfo info)
			: base(info) { }

		void SyncRegistration(Actor self)
		{
			var shouldRegister = self.IsInWorld && !IsTraitDisabled && !selling && !self.IsDead && !self.Disposed && !self.Owner.NonCombatant;
			if (shouldRegister)
			{
				var targetWatcher = self.Owner.PlayerActor.TraitOrDefault<SpySatWatcher>();
				if (registeredWatcher != targetWatcher)
				{
					registeredWatcher?.Unregister(self);
					registeredWatcher = targetWatcher;
					registeredWatcher?.Register(self);
				}
			}
			else
				Unregister(self);
		}

		void Unregister(Actor self)
		{
			if (registeredWatcher == null)
				return;

			var watcher = registeredWatcher;
			registeredWatcher = null;
			watcher.Unregister(self);
		}

		void INotifyAddedToWorld.AddedToWorld(Actor self)
		{
			SyncRegistration(self);
		}

		void INotifyRemovedFromWorld.RemovedFromWorld(Actor self)
		{
			Unregister(self);
		}

		protected override void TraitEnabled(Actor self)
		{
			SyncRegistration(self);
		}

		protected override void TraitDisabled(Actor self)
		{
			Unregister(self);
		}

		void INotifyOwnerChanged.OnOwnerChanged(Actor self, Player oldOwner, Player newOwner)
		{
			SyncRegistration(self);
		}

		void INotifySold.Selling(Actor self)
		{
			selling = true;
			Unregister(self);
		}

		void INotifySold.Sold(Actor self)
		{
			selling = true;
			Unregister(self);
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			Unregister(self);
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			Unregister(self);
		}
	}
}
