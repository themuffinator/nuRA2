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

using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public enum SmudgeBlockType
	{
		None,
		Building,
		Overlay
	}

	[Desc("Overrides how this actor interacts with RA2/YR scorch mark and crater placement.",
		"Actors with Building default to Building unless overridden here (e.g. None for trees/props, Overlay for walls/fences/rubble/rocks/bridges/crates).")]
	public class RA2SmudgeBlockerInfo : TraitInfo
	{
		public readonly SmudgeBlockType Type = SmudgeBlockType.Overlay;

		public override object Create(ActorInitializer init) { return new RA2SmudgeBlocker(this); }
	}

	public class RA2SmudgeBlocker
	{
		public readonly RA2SmudgeBlockerInfo Info;

		public RA2SmudgeBlocker(RA2SmudgeBlockerInfo info)
		{
			Info = info;
		}
	}
}
