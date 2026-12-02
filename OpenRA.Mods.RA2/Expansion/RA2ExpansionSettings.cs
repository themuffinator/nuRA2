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

namespace OpenRA.Mods.RA2.Expansion
{
	[YamlNode("Expansion", shared: true)]
	public sealed class RA2ExpansionSettings : SettingsModule
	{
		[Desc("Preferred expansion mode ('ra2' for Red Alert 2 or 'yr' for Yuri's Revenge).")]
		public string ActiveMode = RA2ExpansionManager.BaseModId;
	}
}
