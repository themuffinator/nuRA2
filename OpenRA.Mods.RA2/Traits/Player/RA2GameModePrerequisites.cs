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

using System.Collections.Frozen;
using System.Collections.Generic;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Grants a mode.<id> tech tree prerequisite matching the active RA2GameMode so rules and crates adapt to the chosen skirmish mode.")]
	public sealed class RA2GameModePrerequisitesInfo : TraitInfo, ITechTreePrerequisiteInfo
	{
		static readonly FrozenSet<string> AllModePrerequisites = new HashSet<string>
		{
			"mode.battle",
			"mode.freeforall",
			"mode.meatgrinder",
			"mode.navalwar",
			"mode.megawealth",
			"mode.unholy",
			"mode.landrush"
		}.ToFrozenSet();

		IEnumerable<string> ITechTreePrerequisiteInfo.Prerequisites(ActorInfo info) { return AllModePrerequisites; }

		public override object Create(ActorInitializer init) { return new RA2GameModePrerequisites(); }
	}

	public sealed class RA2GameModePrerequisites : INotifyCreated, ITechTreePrerequisite
	{
		string[] prerequisites = ["mode.battle"];

		void INotifyCreated.Created(Actor self)
		{
			var gameMode = self.World.WorldActor.TraitOrDefault<RA2GameMode>();
			var modeId = gameMode != null
				? gameMode.ModeId
				: RA2GameMode.NormalizeModeId(self.World.LobbyInfo.GlobalSettings.OptionOrDefault(RA2GameModeInfo.LobbyOptionId, "battle"));

			prerequisites = ["mode." + modeId];
		}

		IEnumerable<string> ITechTreePrerequisite.ProvidesPrerequisites => prerequisites;
	}
}
