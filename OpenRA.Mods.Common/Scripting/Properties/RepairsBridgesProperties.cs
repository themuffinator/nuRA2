#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Scripting;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Scripting
{
	[ScriptPropertyGroup("Ability")]
	public class RepairsBridgesProperties : ScriptActorProperties, Requires<IMoveInfo>, Requires<RepairsBridgesInfo>
	{
		readonly RepairsBridgesInfo info;

		public RepairsBridgesProperties(ScriptContext context, Actor self)
			: base(context, self)
		{
			info = Self.Info.TraitInfo<RepairsBridgesInfo>();
		}

		[ScriptActorPropertyActivity]
		[Desc("Enter the target bridge repair hut to repair its bridge.")]
		public void RepairBridge(Actor target)
		{
			Self.QueueActivity(new RepairBridge(
				Self,
				Target.FromActor(target),
				info.EnterBehaviour,
				info.RepairNotification,
				info.RepairTextNotification,
				info.RepairSound,
				info.TargetLineColor));
		}
	}
}
