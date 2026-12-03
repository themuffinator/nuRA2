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

using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Attach this to the player actor to allow building repair.")]
	public sealed class AllyRepairInfo : TraitInfo
	{
		[Desc("Allow repairing buildings owned by allied teammates.")]
		public readonly bool AllowAllies = true;

		public override object Create(ActorInitializer init) { return new AllyRepair(this); }
	}

	public sealed class AllyRepair : IResolveOrder
	{
		readonly AllyRepairInfo info;

		public AllyRepair(AllyRepairInfo info)
		{
			this.info = info;
		}

		public void ResolveOrder(Actor self, Order order)
		{
			if (order.OrderString == "RepairBuilding" && order.Target.Type == TargetType.Actor)
			{
				var building = order.Target.Actor;
				if (info.AllowAllies ? !building.AppearsFriendlyTo(self) : building.Owner != self.Owner)
					return;

				building.TraitOrDefault<RepairableBuilding>()?.RepairBuilding(building, self.Owner);
			}
		}
	}
}
