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

using OpenRA.Mods.Cnc.Effects;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Radar;
using OpenRA.Traits;

namespace OpenRA.Mods.Cnc.Traits
{
	[Desc("Requires `GpsWatcher` on the player actor.")]
	sealed class GpsPowerInfo : SupportPowerInfo
	{
		[Desc("Delay in ticks between launching and revealing the map.")]
		public readonly int RevealDelay = 0;

		public readonly string DoorImage = "atek";

		[SequenceReference(nameof(DoorImage))]
		public readonly string DoorSequence = "active";

		[PaletteReference(nameof(DoorPaletteIsPlayerPalette))]
		[Desc("Palette to use for rendering the launch animation")]
		public readonly string DoorPalette = "player";

		[Desc("Custom palette is a player palette BaseName")]
		public readonly bool DoorPaletteIsPlayerPalette = true;

		public readonly string SatelliteImage = "sputnik";

		[SequenceReference(nameof(SatelliteImage))]
		public readonly string SatelliteSequence = "idle";

		[PaletteReference(nameof(SatellitePaletteIsPlayerPalette))]
		[Desc("Palette to use for rendering the satellite projectile")]
		public readonly string SatellitePalette = "player";

		[Desc("Custom palette is a player palette BaseName")]
		public readonly bool SatellitePaletteIsPlayerPalette = true;

		[Desc("Requires an actor with an online `ProvidesRadar` to show GPS dots.")]
		public readonly bool RequiresActiveRadar = true;

		public override object Create(ActorInitializer init) { return new GpsPower(init.Self, this); }
	}

	sealed class GpsPower : SupportPower, INotifyAddedToWorld, INotifyRemovedFromWorld, INotifyKilled, INotifySold, INotifyOwnerChanged, ITick
	{
		readonly Actor self;
		readonly GpsPowerInfo info;
		GpsWatcher owner;
		bool registered;
		bool wasPaused;

		public GpsPower(Actor self, GpsPowerInfo info)
			: base(self, info)
		{
			this.self = self;
			this.info = info;
			owner = self.Owner.PlayerActor.Trait<GpsWatcher>();
		}

		public override void Charged(Actor self, string key)
		{
			if (self.Owner.PlayerActor.Trait<SupportPowerManager>().Powers.TryGetValue(key, out var power))
				power.Activate(new Order(key, self.Owner.PlayerActor, false));
		}

		public override void Activate(Actor self, Order order, SupportPowerManager manager)
		{
			base.Activate(self, order, manager);

			self.World.AddFrameEndTask(w =>
			{
				PlayLaunchSounds();

				w.Add(new SatelliteLaunch(self, info));
			});
		}

		void INotifyAddedToWorld.AddedToWorld(Actor self)
		{
			if (!wasPaused)
				AddGps(self);
		}

		void INotifyRemovedFromWorld.RemovedFromWorld(Actor self) { RemoveGps(self); }

		void INotifyKilled.Killed(Actor self, AttackInfo e) { RemoveGps(self); }

		void INotifySold.Selling(Actor self) { }
		void INotifySold.Sold(Actor self) { RemoveGps(self); }

		void AddGps(Actor self)
		{
			if (registered)
				return;

			owner.GpsAdd(self);
			registered = true;
		}

		void RemoveGps(Actor self)
		{
			if (!registered)
				return;

			owner.GpsRemove(self);
			registered = false;
		}

		void INotifyOwnerChanged.OnOwnerChanged(Actor self, Player oldOwner, Player newOwner)
		{
			RemoveGps(self);
			owner = newOwner.PlayerActor.Trait<GpsWatcher>();
			if (self.IsInWorld && !wasPaused)
				AddGps(self);
		}

		bool NoActiveRadar
		{
			get
			{
				foreach (var pair in self.World.ActorsWithTrait<ProvidesRadar>())
					if (pair.Actor.Owner == self.Owner && !pair.Trait.IsTraitDisabled)
						return false;

				return true;
			}
		}

		void ITick.Tick(Actor self)
		{
			if (!self.IsInWorld)
				return;

			var shouldPause = IsTraitPaused || (info.RequiresActiveRadar && NoActiveRadar);
			if (!wasPaused && shouldPause)
			{
				wasPaused = true;
				RemoveGps(self);
			}
			else if (wasPaused && !shouldPause)
			{
				wasPaused = false;
				AddGps(self);
			}
		}
	}
}
