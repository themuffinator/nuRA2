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
using OpenRA.Mods.RA2.Campaigns;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Scripting;

namespace OpenRA.Mods.RA2.Scripting
{
	[ScriptPropertyGroup("Shroud")]
	public class RA2ShroudPlayerProperties : ScriptPlayerProperties
	{
		public RA2ShroudPlayerProperties(ScriptContext context, Player player)
			: base(context, player) { }

		[Desc("Reveals shroud in a circle of the given cell radius around the specified cell (retail default radius is 9).")]
		public void RevealShroud(CPos cell, int radius = 9)
		{
			RA2CampaignRuntime.RevealCircleForPlayer(Player.World, Player, cell, radius);
		}

		[Desc("Reveals the entire connected passable terrain zone containing the specified cell without leaking across water or cliffs.")]
		public void RevealZone(CPos cell)
		{
			RA2CampaignRuntime.RevealZoneForPlayer(Player.World, Player, cell);
		}

		[Desc("Re-shrouds a circular area of the given cell radius around the specified cell.")]
		public void ShroudArea(CPos cell, int radius = 9)
		{
			var runtime = Player.World.WorldActor.TraitOrDefault<RA2CampaignRuntime>();
			if (runtime != null && Player == runtime.GetHumanPlayer())
				runtime.ShroudAroundCell(cell, radius);
			else
				RA2CampaignRuntime.ShroudCircleForPlayer(Player.World, Player, cell, radius);
		}

		[Desc("Resets explored shroud across the entire map for this player.")]
		public void ReshroudMap()
		{
			var runtime = Player.World.WorldActor.TraitOrDefault<RA2CampaignRuntime>();
			if (runtime != null && Player == runtime.GetHumanPlayer())
				runtime.ReshroudHumanPlayerMap();
			else
				Player.Shroud.ResetExploration();
		}

		[Desc("Reveals the entire map for this player.")]
		public void RevealAll()
		{
			Player.Shroud.ExploreAll();
		}
	}

	[ScriptPropertyGroup("Campaign")]
	public class RA2CampaignPlayerProperties : ScriptPlayerProperties
	{
		public RA2CampaignPlayerProperties(ScriptContext context, Player player)
			: base(context, player) { }

		[Desc("Triggers the retail victory cheer animation on all eligible idle infantry owned by this player.")]
		public int Cheer(bool playSound = true)
		{
			var cheerMgr = Player.PlayerActor.TraitOrDefault<CheerManager>();
			if (cheerMgr != null)
				return cheerMgr.TriggerCheer(playSound, ignoreCooldown: true);

			return CheerManager.CheerPlayer(Player, playSound);
		}

		[Desc("Flashes the sidebar production cameo for the specified actor type for the given number of ticks.")]
		public void FlashCameo(string actorType, int ticks = 125)
		{
			if (string.IsNullOrWhiteSpace(actorType) || ticks <= 0)
				return;

			Player.PlayerActor.TraitOrDefault<ProductionIconFlashManager>()?.Flash(actorType, ticks);
			var runtime = Player.World.WorldActor.TraitOrDefault<RA2CampaignRuntime>();
			if (runtime != null && Player == runtime.GetHumanPlayer())
				runtime.FlashCameo(actorType, ticks);
		}
	}

	[ScriptPropertyGroup("General")]
	public class RA2CheerActorProperties : ScriptActorProperties
	{
		public RA2CheerActorProperties(ScriptContext context, Actor self)
			: base(context, self) { }

		[Desc("Plays the retail cheer animation if this actor is an eligible idle infantry unit. Returns true if started.")]
		public bool Cheer()
		{
			return CheerManager.TryCheerActor(Self);
		}
	}
}
