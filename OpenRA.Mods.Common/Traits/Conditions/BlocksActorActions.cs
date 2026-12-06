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

namespace OpenRA.Mods.Common.Traits
{
	public interface IBlockActorActions
	{
		bool ActionsBlocked { get; }
	}

	[Desc("Temporarily blocks attacks, transforms, cargo unloading, and enter activities while enabled (e.g. during Chrono phase-in delay).")]
	public sealed class BlocksActorActionsInfo : ConditionalTraitInfo
	{
		public override object Create(ActorInitializer init) { return new BlocksActorActions(this); }
	}

	public sealed class BlocksActorActions : ConditionalTrait<BlocksActorActionsInfo>, IBlockActorActions
	{
		public BlocksActorActions(BlocksActorActionsInfo info)
			: base(info) { }

		bool IBlockActorActions.ActionsBlocked => !IsTraitDisabled;
	}

	public static class ActorActionBlockerExts
	{
		public static bool AreActionsBlocked(this Actor self)
		{
			foreach (var blocker in self.TraitsImplementing<IBlockActorActions>())
			{
				if (blocker.ActionsBlocked)
					return true;
			}

			return false;
		}
	}
}
