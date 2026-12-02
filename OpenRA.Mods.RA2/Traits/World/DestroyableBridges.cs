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
	[TraitLocation(SystemActors.World)]
	[Desc("Controls the Destroyable Bridges lobby checkbox (retail RA2 BridgeDestruction option).")]
	public sealed class DestroyableBridgesInfo : TraitInfo, ILobbyOptions
	{
		public const string LobbyOptionId = "destroyablebridges";

		[FluentReference]
		[Desc("Descriptive label for the destroyable bridges checkbox in the lobby.")]
		public readonly string CheckboxLabel = "checkbox-destroyable-bridges.label";

		[FluentReference]
		[Desc("Tooltip description for the destroyable bridges checkbox in the lobby.")]
		public readonly string CheckboxDescription = "checkbox-destroyable-bridges.description";

		[Desc("Default value of the destroyable bridges checkbox in the lobby.")]
		public readonly bool CheckboxEnabled = true;

		[Desc("Prevent the destroyable bridges option from being changed in the lobby.")]
		public readonly bool CheckboxLocked = false;

		[Desc("Whether to display the destroyable bridges checkbox in the lobby.")]
		public readonly bool CheckboxVisible = true;

		[Desc("Display order for the destroyable bridges checkbox in the lobby.")]
		public readonly int CheckboxDisplayOrder = 0;

		IEnumerable<LobbyOption> ILobbyOptions.LobbyOptions(MapPreview map)
		{
			yield return new LobbyBooleanOption(map, LobbyOptionId,
				CheckboxLabel, CheckboxDescription,
				CheckboxVisible, CheckboxDisplayOrder, CheckboxEnabled, CheckboxLocked);
		}

		public override object Create(ActorInitializer init) { return new DestroyableBridges(this); }
	}

	public sealed class DestroyableBridges : INotifyCreated
	{
		readonly DestroyableBridgesInfo info;

		public bool Enabled { get; private set; }

		public DestroyableBridges(DestroyableBridgesInfo info)
		{
			this.info = info;
			Enabled = info.CheckboxEnabled;
		}

		void INotifyCreated.Created(Actor self)
		{
			Enabled = self.World.LobbyInfo.GlobalSettings
				.OptionOrDefault(DestroyableBridgesInfo.LobbyOptionId, info.CheckboxEnabled);
		}
	}
}
