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

using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets.Logic
{
	[IncludeStaticFluentReferences(typeof(RA2ExpansionToggleHelper))]
	public sealed class RA2LobbyToggleLogic : ChromeLogic
	{
		[ObjectCreator.UseCtor]
		public RA2LobbyToggleLogic(Widget widget, ModData modData, bool skirmishMode)
		{
			widget.IsVisible = () => skirmishMode;

			RA2ExpansionToggleHelper.BindToggle(
				widget,
				modData,
				onBeforeSwitch: () =>
				{
					RA2MainMenuLogic.RequestResumeSkirmishOnNextLoad();
					Game.Disconnect();
				});
		}
	}
}
