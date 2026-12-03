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
using System.Linq;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Yuri deployed Slave Miner (YAREFN): spawns, regenerates, recalls, and frees autonomous mining Slave workers.")]
	public sealed class SlaveMinerInfo : ConditionalTraitInfo
	{
		[ActorReference]
		[Desc("Slave infantry actor type spawned to mine ore and gems.")]
		public readonly string SlaveActor = "slav";

		[Desc("Maximum number of active Slaves managed by this deployed Slave Miner.")]
		public readonly int MaxSlaves = 5;

		[Desc("Ticks required to regenerate a lost Slave.")]
		public readonly int RespawnTicks = 150;

		[Desc("Scan radius in cells around this Slave Miner for Ore and Gems.")]
		public readonly int ScanRadius = 14;

		public override object Create(ActorInitializer init) { return new SlaveMiner(this); }
	}

	public sealed class SlaveMiner : ConditionalTrait<SlaveMinerInfo>, ITick,
		INotifyAddedToWorld, INotifyKilled, INotifyOwnerChanged, INotifyActorDisposing, ISync
	{
		readonly List<Actor> slaves = [];

		[VerifySync]
		int respawnTimer;

		[VerifySync]
		public int ActiveSlaveCount => slaves.Count;

		public IReadOnlyList<Actor> Slaves => slaves;

		bool initialized;
		bool wasKilled;

		public SlaveMiner(SlaveMinerInfo info)
			: base(info) { }

		void INotifyAddedToWorld.AddedToWorld(Actor self)
		{
			if (initialized || IsTraitDisabled)
				return;

			initialized = true;
			self.World.AddFrameEndTask(w =>
			{
				if (w.Disposing || IsTraitDisabled || self.IsDead || self.Disposed || !self.IsInWorld)
					return;

				while (slaves.Count < Info.MaxSlaves)
				{
					if (!TrySpawnSlave(self))
						break;
				}
			});
		}

		void ITick.Tick(Actor self)
		{
			if (IsTraitDisabled || self.IsDead || !self.IsInWorld)
				return;

			for (var i = slaves.Count - 1; i >= 0; i--)
			{
				var slave = slaves[i];
				if (slave.IsDead || slave.Disposed || slave.Owner != self.Owner)
					slaves.RemoveAt(i);
			}

			if (slaves.Count < Info.MaxSlaves)
			{
				if (++respawnTimer >= Info.RespawnTicks)
				{
					respawnTimer = 0;
					self.World.AddFrameEndTask(w =>
					{
						if (w.Disposing || IsTraitDisabled || self.IsDead || self.Disposed || !self.IsInWorld || slaves.Count >= Info.MaxSlaves)
							return;

						TrySpawnSlave(self);
					});
				}
			}
			else
				respawnTimer = 0;
		}

		bool TrySpawnSlave(Actor self)
		{
			var slaveName = Info.SlaveActor.ToLowerInvariant();
			if (!self.World.Map.Rules.Actors.TryGetValue(slaveName, out var slaveRules))
				return false;

			var ip = slaveRules.TraitInfoOrDefault<IPositionableInfo>();
			if (ip == null)
				return false;

			var occupied = self.OccupiesSpace.OccupiedCells().Select(c => c.Cell).ToArray();
			var candidates = Common.Util.ExpandFootprint(occupied, true).Except(occupied);
			CPos? spawnCell = null;
			CPos? fallbackCell = null;

			foreach (var cell in candidates)
			{
				if (!self.World.Map.Contains(cell) || !ip.CanEnterCell(self.World, null, cell))
					continue;

				if (!self.World.ActorMap.AnyActorsAt(cell))
				{
					spawnCell = cell;
					break;
				}

				fallbackCell ??= cell;
			}

			spawnCell ??= fallbackCell;

			if (spawnCell == null)
			{
				foreach (var cell in self.World.Map.FindTilesInAnnulus(self.Location, 2, 4))
				{
					if (ip.CanEnterCell(self.World, null, cell))
					{
						spawnCell = cell;
						break;
					}
				}
			}

			if (spawnCell == null)
				return false;

			var subCell = ip.SharesCell ? self.World.ActorMap.FreeSubCell(spawnCell.Value) : SubCell.FullCell;
			if (ip.SharesCell && subCell == SubCell.Invalid)
				return false;
			var slave = self.World.CreateActor(slaveName,
			[
				new OwnerInit(self.Owner),
				new LocationInit(spawnCell.Value),
				new SubCellInit(subCell),
				new FacingInit(new WAngle(self.World.SharedRandom.Next(1024))),
			]);

			slave.TraitOrDefault<SlaveWorker>()?.LinkMiner(slave, self, this);
			slaves.Add(slave);
			return true;
		}

		public void UnlinkSlave(Actor slave)
		{
			slaves.Remove(slave);
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			wasKilled = true;
			var liberator = e.Attacker != null && !e.Attacker.Disposed
				&& self.Owner.RelationshipWith(e.Attacker.Owner) == PlayerRelationship.Enemy
				&& !e.Attacker.Owner.NonCombatant
				&& e.Attacker.Owner.WinState != WinState.Lost
				? e.Attacker.Owner
				: null;

			var currentSlaves = slaves.ToArray();
			slaves.Clear();

			foreach (var slave in currentSlaves)
			{
				if (slave.IsDead || slave.Disposed)
					continue;

				slave.TraitOrDefault<SlaveWorker>()?.FreeSlave(slave, liberator);
			}
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			// When undeploying back into mobile SMIN, selling, or temporally erasing (not killed), pack/dispose active Slaves cleanly.
			if (wasKilled || slaves.Count == 0)
				return;

			var currentSlaves = slaves.ToArray();
			slaves.Clear();

			if (self.World.Disposing)
				return;

			self.World.AddFrameEndTask(w =>
			{
				if (w.Disposing)
					return;

				foreach (var slave in currentSlaves)
				{
					if (!slave.IsDead && !slave.Disposed)
						slave.Dispose();
				}
			});
		}

		void INotifyOwnerChanged.OnOwnerChanged(Actor self, Player oldOwner, Player newOwner)
		{
			if (newOwner == null)
				return;

			foreach (var slave in slaves)
			{
				if (!slave.IsDead && !slave.Disposed && slave.Owner != newOwner)
					slave.ChangeOwner(newOwner);
			}
		}
	}
}
