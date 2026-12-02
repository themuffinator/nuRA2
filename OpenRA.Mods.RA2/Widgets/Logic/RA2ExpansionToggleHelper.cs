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

using System;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets.Logic
{
	public static class RA2ExpansionToggleHelper
	{
		[FluentReference]
		public const string TooltipSwitchRa2 = "tooltip-ra2-toggle-ra2";

		[FluentReference]
		public const string TooltipSwitchYr = "tooltip-ra2-toggle-yr";

		[FluentReference]
		public const string TooltipYrUnavailable = "tooltip-ra2-toggle-yr-unavailable";

		static readonly Color BaseActiveColor = Color.FromArgb(255, 224, 96);
		static readonly Color YrActiveColor = Color.FromArgb(228, 168, 255);
		static readonly Color InactiveColor = Color.FromArgb(215, 215, 215);
		static readonly Color DisabledColor = Color.FromArgb(128, 128, 128);

		public static void BindToggle(
			Widget container,
			ModData modData,
			Action<Widget, string> registerStatus = null,
			Action onBeforeSwitch = null)
		{
			if (container == null)
				return;

			var ra2Button = container.GetOrNull<ButtonWidget>("EXPANSION_RA2_BUTTON");
			var yrButton = container.GetOrNull<ButtonWidget>("EXPANSION_YR_BUTTON");
			if (ra2Button == null || yrButton == null)
				return;

			var isYr = RA2ExpansionManager.IsYurisRevenge(modData);
			var yrAvailable = RA2ExpansionManager.IsYurisRevengeInstalled(modData);
			var canSwitchYr = RA2ExpansionManager.CanSwitchToYurisRevenge(modData);
			var canSwitchBase = RA2ExpansionManager.CanSwitchToBaseGame();

			var ra2Tooltip = FluentProvider.GetMessage(TooltipSwitchRa2);
			var yrTooltip = FluentProvider.GetMessage(yrAvailable ? TooltipSwitchYr : TooltipYrUnavailable);

			ra2Button.IsHighlighted = () => !isYr;
			ra2Button.GetColor = () => !isYr ? BaseActiveColor : InactiveColor;
			ra2Button.Disabled = isYr && !canSwitchBase;
			ra2Button.GetTooltipText = () => ra2Tooltip;
			ra2Button.OnClick = () =>
			{
				if (!isYr)
					return;

				RA2ExpansionManager.SwitchMode(modData, enableYurisRevenge: false, onBeforeSwitch: onBeforeSwitch);
			};

			yrButton.IsHighlighted = () => isYr;
			yrButton.Disabled = !isYr && !canSwitchYr;
			yrButton.GetColor = () =>
			{
				if (yrButton.Disabled)
					return DisabledColor;

				return isYr ? YrActiveColor : InactiveColor;
			};
			yrButton.GetTooltipText = () => yrTooltip;
			yrButton.OnClick = () =>
			{
				if (isYr || !canSwitchYr)
					return;

				RA2ExpansionManager.SwitchMode(modData, enableYurisRevenge: true, onBeforeSwitch: onBeforeSwitch);
			};

			registerStatus?.Invoke(ra2Button, TooltipSwitchRa2);
			registerStatus?.Invoke(yrButton, yrAvailable ? TooltipSwitchYr : TooltipYrUnavailable);
		}
	}
}
