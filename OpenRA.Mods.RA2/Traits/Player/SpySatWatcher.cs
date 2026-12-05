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
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Tracks active Spy Satellite Uplink providers for a player, revealing the map while online, "
		+ "reshrouding on loss of the last uplink, playing activation/deactivation audio, and preventing shroud resets.")]
	public class SpySatWatcherInfo : TraitInfo
	{
		[NotificationReference("Sounds")]
		[Desc("Sound notification played to the owning player when Spy Satellite coverage comes online.")]
		public readonly string ActivationSound = "SpySatUp";

		[NotificationReference("Sounds")]
		[Desc("Sound notification played to the owning player when the last Spy Satellite provider goes offline.")]
		public readonly string DeactivationSound = "SpySatDown";

		[Desc("When optional Fog of War is enabled, only explore shroud instead of removing fog.")]
		public readonly bool RespectFogOfWar = true;

		public override object Create(ActorInitializer init) { return new SpySatWatcher(init.Self.Owner, this); }
	}

	public class SpySatWatcher : ISync, IPreventsShroudReset
	{
		readonly Player owner;
		readonly SpySatWatcherInfo info;
		readonly HashSet<Actor> providers = [];

		[VerifySync]
		public bool Active { get; private set; }

		[VerifySync]
		bool addedShroudSource;

		public int ActiveProviderCount => providers.Count;

		public SpySatWatcher(Player owner, SpySatWatcherInfo info)
		{
			this.owner = owner;
			this.info = info;
		}

		public void Register(Actor provider)
		{
			if (provider == null || owner.NonCombatant || !providers.Add(provider))
				return;

			if (!Active)
			{
				Active = true;
				ApplyReveal();

				if (owner.World.WorldTick > 0 && !owner.World.Disposing && !string.IsNullOrEmpty(info.ActivationSound))
					Game.Sound.PlayNotification(owner.World.Map.Rules, owner, "Sounds", info.ActivationSound, owner.Faction.InternalName);
			}
		}

		public void Unregister(Actor provider)
		{
			if (provider == null || !providers.Remove(provider))
				return;

			if (providers.Count == 0 && Active)
			{
				Active = false;
				RemoveRevealAndReshroud();

				if (owner.World.WorldTick > 0 && !owner.World.Disposing && !string.IsNullOrEmpty(info.DeactivationSound))
					Game.Sound.PlayNotification(owner.World.Map.Rules, owner, "Sounds", info.DeactivationSound, owner.Faction.InternalName);
			}
		}

		void ApplyReveal()
		{
			if (info.RespectFogOfWar && owner.Shroud.FogEnabled)
				owner.Shroud.ExploreAll();
			else if (!addedShroudSource)
			{
				// PassiveVisibility lets enemy Gap Generators (SourceType.Shroud) override the reveal
				// and immediately re-reveals the cells once the Gap Generator powers down or is destroyed.
				owner.Shroud.AddSource(this, Shroud.SourceType.PassiveVisibility, owner.World.Map.ProjectedCells);
				addedShroudSource = true;
			}
		}

		void RemoveRevealAndReshroud()
		{
			if (addedShroudSource)
			{
				owner.Shroud.RemoveSource(this);
				addedShroudSource = false;
			}

			if (!owner.Shroud.ExploreMapEnabled)
				owner.Shroud.ResetExploration();
		}

		bool IPreventsShroudReset.PreventShroudReset(Actor self)
		{
			return Active;
		}
	}
}
