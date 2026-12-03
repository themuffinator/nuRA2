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
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Autonomous Yuri Slave worker: mines nearby Ore/Gems and delivers credits back to its parent SlaveMiner, or fights as a liberated unit when freed.")]
	public sealed class SlaveWorkerInfo : TraitInfo
	{
		[Desc("Ticks spent shoveling a load of resources.")]
		public readonly int MineDuration = 35;

		[Desc("Cash delivered to owner per Ore load.")]
		public readonly int OreValue = 25;

		[Desc("Cash delivered to owner per Gems load.")]
		public readonly int GemsValue = 50;

		[Desc("Ticks between idle scans for nearby Ore/Gems.")]
		public readonly int ScanInterval = 25;

		[GrantedConditionReference]
		[Desc("Condition granted while this Slave has been freed from its destroyed Slave Miner.")]
		public readonly string FreedCondition = "freed";

		public override object Create(ActorInitializer init) { return new SlaveWorker(this); }
	}

	public sealed class SlaveWorker : INotifyCreated, ITick, INotifyKilled, INotifyOwnerChanged, INotifyActorDisposing, ISync
	{
		enum State { Idle, MovingToResource, Mining, Returning, Freed }

		readonly SlaveWorkerInfo info;

		SlaveMiner parentTrait;
		TemporalErasable temporal;
		Mobile mobile;
		IResourceLayer resLayer;
		IPathFinder pathFinder;

		[VerifySync]
		State state = State.Idle;

		[VerifySync]
		CPos targetResourceCell;

		[VerifySync]
		int carryValue;

		string carryResourceType;

		[VerifySync]
		int workTicks;

		int freedToken = Actor.InvalidConditionToken;

		public bool IsFreed => state == State.Freed;

		[VerifySync]
		public Actor ParentMiner { get; private set; }

		public SlaveWorker(SlaveWorkerInfo info)
		{
			this.info = info;
		}

		void INotifyCreated.Created(Actor self)
		{
			temporal = self.TraitOrDefault<TemporalErasable>();
			mobile = self.TraitOrDefault<Mobile>();
			resLayer = self.World.WorldActor.TraitOrDefault<IResourceLayer>();
			pathFinder = self.World.WorldActor.TraitOrDefault<IPathFinder>();
		}

		public void LinkMiner(Actor self, Actor miner, SlaveMiner trait)
		{
			ParentMiner = miner;
			parentTrait = trait;
			state = State.Idle;
			workTicks = 0;
		}

		public void FreeSlave(Actor self, Player liberator)
		{
			parentTrait?.UnlinkSlave(self);
			ParentMiner = null;
			parentTrait = null;
			state = State.Freed;
			carryValue = 0;
			self.CancelActivity();

			if (!string.IsNullOrEmpty(info.FreedCondition) && freedToken == Actor.InvalidConditionToken)
				freedToken = self.GrantCondition(info.FreedCondition);

			if (liberator != null && self.Owner != liberator)
				self.ChangeOwner(liberator);
		}

		void ITick.Tick(Actor self)
		{
			if (self.IsDead || !self.IsInWorld || state == State.Freed)
				return;

			if (ParentMiner == null || ParentMiner.IsDead || ParentMiner.Disposed || !ParentMiner.IsInWorld || ParentMiner.Owner != self.Owner)
			{
				FreeSlave(self, null);
				return;
			}

			if (temporal != null && temporal.IsFrozen)
				return;

			if (mobile == null || mobile.IsTraitDisabled || mobile.IsTraitPaused)
				return;

			switch (state)
			{
				case State.Idle:
					if (workTicks > 0)
					{
						workTicks--;
						return;
					}

					if (TryFindResourceCell(self, out var resCell))
					{
						targetResourceCell = resCell;
						state = State.MovingToResource;
						self.QueueActivity(false, mobile.MoveTo(resCell, 1));
					}
					else
						workTicks = info.ScanInterval;

					break;

				case State.MovingToResource:
					if ((self.Location - targetResourceCell).LengthSquared <= 2)
					{
						state = State.Mining;
						workTicks = info.MineDuration;
					}
					else if (self.IsIdle)
					{
						state = State.Idle;
						workTicks = info.ScanInterval;
					}

					break;

				case State.Mining:
					if (workTicks > 0)
					{
						workTicks--;
						return;
					}

					var contents = resLayer != null && self.World.Map.Contains(targetResourceCell)
						? resLayer.GetResource(targetResourceCell)
						: ResourceLayerContents.Empty;

					if (!string.IsNullOrEmpty(contents.Type) && contents.Density > 0)
					{
						var removed = resLayer.RemoveResource(contents.Type, targetResourceCell, 1);
						if (removed > 0)
						{
							carryResourceType = contents.Type;
							carryValue = string.Equals(contents.Type, "Gems", StringComparison.OrdinalIgnoreCase)
								? info.GemsValue
								: info.OreValue;
							workTicks = 0;
							state = State.Returning;
							self.QueueActivity(false, mobile.MoveTo(ParentMiner.Location, 2));
							return;
						}
					}

					state = State.Idle;
					break;

				case State.Returning:
					if ((self.CenterPosition - ParentMiner.CenterPosition).HorizontalLengthSquared <= 3072L * 3072L
						|| (self.Location - ParentMiner.Location).LengthSquared <= 9)
					{
						if (carryValue > 0)
						{
							var delivered = carryValue;
							var resType = carryResourceType ?? "Ore";
							carryValue = 0;
							carryResourceType = null;
							self.Owner.PlayerActor.TraitOrDefault<PlayerResources>()?.GiveCash(delivered);
							foreach (var notify in self.World.ActorsWithTrait<INotifyResourceAccepted>())
							{
								if (notify.Actor.Owner != self.Owner)
									continue;

								notify.Trait.OnResourceAccepted(notify.Actor, ParentMiner, resType, 1, delivered);
							}
						}

						workTicks = 0;
						state = State.Idle;
					}
					else if (self.IsIdle)
					{
						if (workTicks > 0)
						{
							workTicks--;
							return;
						}

						workTicks = info.ScanInterval;
						self.QueueActivity(false, mobile.MoveTo(ParentMiner.Location, 2));
					}

					break;
			}
		}

		bool TryFindResourceCell(Actor self, out CPos bestCell)
		{
			bestCell = CPos.Zero;
			if (resLayer == null || ParentMiner == null || mobile == null)
				return false;

			var scanRadius = parentTrait?.Info.ScanRadius ?? 14;
			var bestDistSq = int.MaxValue;
			var found = false;

			foreach (var cell in self.World.Map.FindTilesInCircle(ParentMiner.Location, scanRadius))
			{
				var res = resLayer.GetResource(cell);
				if (string.IsNullOrEmpty(res.Type) || res.Density == 0)
					continue;

				var distSq = (cell - ParentMiner.Location).LengthSquared;
				if (distSq >= bestDistSq)
					continue;

				if (!mobile.CanEnterCell(cell, check: BlockedByActor.Immovable))
					continue;

				if (pathFinder != null && !pathFinder.PathMightExistForLocomotorBlockedByImmovable(mobile.Locomotor, self.Location, cell))
					continue;

				bestDistSq = distSq;
				bestCell = cell;
				found = true;
			}

			return found;
		}

		void INotifyOwnerChanged.OnOwnerChanged(Actor self, Player oldOwner, Player newOwner)
		{
			if (state != State.Freed && ParentMiner != null && ParentMiner.Owner != newOwner)
				FreeSlave(self, null);
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			parentTrait?.UnlinkSlave(self);
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			parentTrait?.UnlinkSlave(self);
		}
	}
}
