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

namespace OpenRA.Mods.RA2.Campaigns
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Forwards player-owned actor damage, kill, and engineer-repair events directly to RA2CampaignRuntime.")]
	public sealed class RA2CampaignPlayerHookInfo : TraitInfo
	{
		public override object Create(ActorInitializer init)
		{
			return new RA2CampaignPlayerHook(init.Self);
		}
	}

	public sealed class RA2CampaignPlayerHook : INotifyDamage, INotifyKilled
	{
		readonly World world;
		RA2CampaignRuntime cachedRuntime;

		public RA2CampaignPlayerHook(Actor self)
		{
			world = self.World;
		}

		RA2CampaignRuntime GetRuntime()
		{
			return cachedRuntime ??= world.WorldActor.TraitOrDefault<RA2CampaignRuntime>();
		}

		void INotifyDamage.Damaged(Actor self, AttackInfo e)
		{
			var runtime = GetRuntime();
			if (runtime == null || !runtime.IsLoaded)
				return;

			if (e.Damage.Value < 0 && e.Attacker != null && !e.Attacker.Disposed
				&& e.Attacker.Info.HasTraitInfo<InstantlyRepairsInfo>())
			{
				runtime.NotifyActorEntered(self, e.Attacker);
				return;
			}

			if (e.Damage.Value > 0)
				runtime.NotifyActorDamaged(self, e.Attacker);
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			var runtime = GetRuntime();
			if (runtime == null || !runtime.IsLoaded)
				return;

			runtime.NotifyActorKilled(self, e.Attacker);
		}
	}
}
