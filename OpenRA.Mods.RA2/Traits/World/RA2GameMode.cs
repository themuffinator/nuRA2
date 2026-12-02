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
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public enum RA2SkirmishMode
	{
		Battle,
		FreeForAll,
		MeatGrinder,
		NavalWar,
		Megawealth,
		UnholyAlliance,
		LandRush
	}

	[TraitLocation(SystemActors.World)]
	[Desc("Exposes the classic Red Alert 2 skirmish game modes in the lobby and resolves the active mode at game start.")]
	public sealed class RA2GameModeInfo : TraitInfo, ILobbyOptions
	{
		public const string LobbyOptionId = "gamemode";

		[FluentReference]
		[Desc("Descriptive label for the game mode dropdown in the lobby.")]
		public readonly string DropdownLabel = "dropdown-game-mode.label";

		[FluentReference]
		[Desc("Tooltip description for the game mode dropdown in the lobby.")]
		public readonly string DropdownDescription = "dropdown-game-mode.description";

		[Desc("Default skirmish game mode id.")]
		public readonly string DefaultMode = "battle";

		[Desc("Prevent the game mode from being changed in the lobby.")]
		public readonly bool DropdownLocked = false;

		[Desc("Whether to display the game mode dropdown in the lobby.")]
		public readonly bool DropdownVisible = true;

		[Desc("Display order for the game mode dropdown in the lobby.")]
		public readonly int DropdownDisplayOrder = 0;

		[FluentReference]
		public readonly string BattleLabel = "options-game-mode.battle";

		[FluentReference]
		public readonly string FreeForAllLabel = "options-game-mode.freeforall";

		[FluentReference]
		public readonly string MeatGrinderLabel = "options-game-mode.meatgrinder";

		[FluentReference]
		public readonly string NavalWarLabel = "options-game-mode.navalwar";

		[FluentReference]
		public readonly string MegawealthLabel = "options-game-mode.megawealth";

		[FluentReference]
		public readonly string UnholyAllianceLabel = "options-game-mode.unholy";

		[FluentReference]
		public readonly string LandRushLabel = "options-game-mode.landrush";

		IEnumerable<LobbyOption> ILobbyOptions.LobbyOptions(MapPreview map)
		{
			var modes = new Dictionary<string, string>
			{
				{ "battle", map.GetMessage(BattleLabel) },
				{ "freeforall", map.GetMessage(FreeForAllLabel) },
				{ "meatgrinder", map.GetMessage(MeatGrinderLabel) },
				{ "navalwar", map.GetMessage(NavalWarLabel) },
				{ "megawealth", map.GetMessage(MegawealthLabel) },
				{ "unholy", map.GetMessage(UnholyAllianceLabel) },
				{ "landrush", map.GetMessage(LandRushLabel) },
			};

			yield return new LobbyOption(map, LobbyOptionId,
				DropdownLabel, DropdownDescription, DropdownVisible, DropdownDisplayOrder,
				modes, DefaultMode, DropdownLocked);
		}

		public override object Create(ActorInitializer init) { return new RA2GameMode(this); }
	}

	public sealed class RA2GameMode : INotifyCreated
	{
		readonly RA2GameModeInfo info;

		public string ModeId { get; private set; }
		public RA2SkirmishMode Mode { get; private set; }

		public bool IsBattle => Mode == RA2SkirmishMode.Battle;
		public bool IsFreeForAll => Mode == RA2SkirmishMode.FreeForAll;
		public bool IsMeatGrinder => Mode == RA2SkirmishMode.MeatGrinder;
		public bool IsNavalWar => Mode == RA2SkirmishMode.NavalWar;
		public bool IsMegawealth => Mode == RA2SkirmishMode.Megawealth;
		public bool IsUnholyAlliance => Mode == RA2SkirmishMode.UnholyAlliance;
		public bool IsLandRush => Mode == RA2SkirmishMode.LandRush;

		public RA2GameMode(RA2GameModeInfo info)
		{
			this.info = info;
			ModeId = info.DefaultMode;
			Mode = ParseMode(ModeId);
		}

		public static RA2SkirmishMode ParseMode(string modeId)
		{
			return modeId?.ToLowerInvariant() switch
			{
				"freeforall" => RA2SkirmishMode.FreeForAll,
				"meatgrinder" => RA2SkirmishMode.MeatGrinder,
				"navalwar" => RA2SkirmishMode.NavalWar,
				"megawealth" => RA2SkirmishMode.Megawealth,
				"unholy" => RA2SkirmishMode.UnholyAlliance,
				"landrush" => RA2SkirmishMode.LandRush,
				_ => RA2SkirmishMode.Battle
			};
		}

		public static string NormalizeModeId(string modeId)
		{
			return ParseMode(modeId) switch
			{
				RA2SkirmishMode.FreeForAll => "freeforall",
				RA2SkirmishMode.MeatGrinder => "meatgrinder",
				RA2SkirmishMode.NavalWar => "navalwar",
				RA2SkirmishMode.Megawealth => "megawealth",
				RA2SkirmishMode.UnholyAlliance => "unholy",
				RA2SkirmishMode.LandRush => "landrush",
				_ => "battle"
			};
		}

		void INotifyCreated.Created(Actor self)
		{
			var raw = self.World.LobbyInfo.GlobalSettings
				.OptionOrDefault(RA2GameModeInfo.LobbyOptionId, info.DefaultMode);
			ModeId = NormalizeModeId(raw);
			Mode = ParseMode(ModeId);
		}
	}
}
