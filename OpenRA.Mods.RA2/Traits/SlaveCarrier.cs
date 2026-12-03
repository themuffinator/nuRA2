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

using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Mobile Yuri Slave Miner (SMIN) liberation: when destroyed while mobile, releases surviving Slaves to the liberating enemy player.")]
	public sealed class SlaveCarrierInfo : ConditionalTraitInfo
	{
		[ActorReference]
		[Desc("Slave infantry actor type freed when this mobile Slave Miner is destroyed.")]
		public readonly string SlaveActor = "slav";

		[Desc("Number of carried Slaves freed upon destruction.")]
		public readonly int SlaveCount = 5;

		public override object Create(ActorInitializer init) { return new SlaveCarrier(this); }
	}

	public sealed class SlaveCarrier : ConditionalTrait<SlaveCarrierInfo>, INotifyKilled
	{
		public SlaveCarrier(SlaveCarrierInfo info)
			: base(info) { }

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			if (IsTraitDisabled || Info.SlaveCount <= 0 || self.World.Disposing)
				return;

			var liberator = e.Attacker != null && !e.Attacker.Disposed
				&& self.Owner.RelationshipWith(e.Attacker.Owner) == PlayerRelationship.Enemy
				&& !e.Attacker.Owner.NonCombatant
				&& e.Attacker.Owner.WinState != WinState.Lost
				? e.Attacker.Owner
				: null;

			if (liberator == null)
				return;

			var slaveName = Info.SlaveActor.ToLowerInvariant();
			var originCell = self.Location;

			self.World.AddFrameEndTask(w =>
			{
				if (w.Disposing || !w.Map.Rules.Actors.TryGetValue(slaveName, out var slaveRules))
					return;

				var ip = slaveRules.TraitInfoOrDefault<IPositionableInfo>();
				if (ip == null)
					return;

				var spawned = 0;
				foreach (var cell in w.Map.FindTilesInCircle(originCell, 3))
				{
					while (spawned < Info.SlaveCount && ip.CanEnterCell(w, null, cell))
					{
						var subCell = ip.SharesCell ? w.ActorMap.FreeSubCell(cell) : SubCell.FullCell;
						if (ip.SharesCell && subCell == SubCell.Invalid)
							break;

						var slave = w.CreateActor(slaveName,
						[
							new OwnerInit(liberator),
							new LocationInit(cell),
							new SubCellInit(subCell),
							new FacingInit(new WAngle(w.SharedRandom.Next(1024))),
						]);

						slave.TraitOrDefault<SlaveWorker>()?.FreeSlave(slave, liberator);
						spawned++;
					}

					if (spawned >= Info.SlaveCount)
						break;
				}
			});
		}
	}
}
