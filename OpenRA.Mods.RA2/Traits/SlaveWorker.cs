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
using System.Collections.Generic;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Autonomous Yuri Slave worker: mines nearby Ore/Gems in multi-bale loads, plays shovel/carry states, "
		+ "defends and follows its Slave Miner, or fights as a liberated unit when freed.")]
	public sealed class SlaveWorkerInfo : TraitInfo
	{
		[Desc("Ticks spent shoveling each bale of resources.")]
		public readonly int BaleMineDuration = 25;

		[Desc("Brief turn-around delay in ticks after unloading at the Slave Miner (retail SlaveReloadRate=25).")]
		public readonly int ReloadTicks = 25;

		[Desc("Fallback bale capacity if StoresResources trait is not present.")]
		public readonly int MaxBales = 4;

		[Desc("Cash delivered to owner per Ore bale.")]
		public readonly int OreValue = 25;

		[Desc("Cash delivered to owner per Gems bale.")]
		public readonly int GemsValue = 50;

		[Desc("Ticks between idle scans for nearby Ore/Gems.")]
		public readonly int ScanInterval = 25;

		[Desc("Maximum distance in cells before a Slave jogs to keep up with a mobile Slave Miner.")]
		public readonly int FollowDistance = 3;

		[Desc("Maximum distance from the parent Slave Miner that enslaved Slaves will pursue attackers.")]
		public readonly WDist DefensePursuitRange = WDist.FromCells(9);

		[GrantedConditionReference]
		[Desc("Condition granted while this Slave is actively shoveling resources.")]
		public readonly string MiningCondition = "mining";

		[GrantedConditionReference]
		[Desc("Condition granted while this Slave is carrying harvested resources.")]
		public readonly string CarryingCondition = "carrying";

		[GrantedConditionReference]
		[Desc("Condition granted while this Slave has been freed from its destroyed Slave Miner.")]
		public readonly string FreedCondition = "freed";

		public override object Create(ActorInitializer init) { return new SlaveWorker(this); }
	}

	public sealed class SlaveWorker : INotifyCreated, ITick, INotifyDamage, INotifyKilled, INotifyOwnerChanged, INotifyActorDisposing, ISync
	{
		enum State { Idle, MovingToResource, Mining, Returning, FollowingMiner, Defending, Freed }

		readonly SlaveWorkerInfo info;

		ISlaveOwner parentOwner;
		TemporalErasable temporal;
		Mobile mobile;
		AttackBase attackBase;
		IStoresResources storesResources;
		IResourceLayer resLayer;
		IPathFinder pathFinder;

		[VerifySync]
		State state = State.Idle;

		[VerifySync]
		CPos targetResourceCell;

		[VerifySync]
		int fallbackBales;

		[VerifySync]
		int fallbackValue;

		string fallbackResourceType;

		[VerifySync]
		int workTicks;

		[VerifySync]
		Actor defenseTarget;

		int miningToken = Actor.InvalidConditionToken;
		int carryingToken = Actor.InvalidConditionToken;
		int freedToken = Actor.InvalidConditionToken;

		public bool IsFreed => state == State.Freed;
		public bool IsMining => state == State.Mining;
		public bool IsCarrying => CarriedBales > 0;
		public int CarriedBales => storesResources != null ? storesResources.ContentsSum : fallbackBales;
		public int BaleCapacity => storesResources != null ? storesResources.Capacity : info.MaxBales;

		internal bool IsTargetingResourceCell(CPos cell)
		{
			return (state == State.MovingToResource || state == State.Mining) && targetResourceCell == cell;
		}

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
			attackBase = self.TraitOrDefault<AttackBase>();
			storesResources = self.TraitOrDefault<IStoresResources>();
			resLayer = self.World.WorldActor.TraitOrDefault<IResourceLayer>();
			pathFinder = self.World.WorldActor.TraitOrDefault<IPathFinder>();
		}

		public void LinkMiner(Actor self, Actor miner, ISlaveOwner owner)
		{
			ParentMiner = miner;
			parentOwner = owner;

			if (state == State.Freed)
				return;

			if (owner != null && !owner.IsDeployed)
			{
				SetState(self, State.FollowingMiner);
				workTicks = 0;
				self.CancelActivity();
			}
			else
			{
				SetState(self, CarriedBales >= BaleCapacity ? State.Returning : State.Idle);
				workTicks = 0;
				if (state == State.Returning && !IsAdjacentToMiner(self, ParentMiner))
					QueueReturnToMiner(self);
			}
		}

		public void FreeSlave(Actor self, Player liberator)
		{
			parentOwner?.UnlinkSlave(self, killed: false);
			ParentMiner = null;
			parentOwner = null;
			defenseTarget = null;
			ClearCarriedResources();
			SetState(self, State.Freed);
			self.CancelActivity();

			if (!string.IsNullOrEmpty(info.FreedCondition) && freedToken == Actor.InvalidConditionToken)
				freedToken = self.GrantCondition(info.FreedCondition);

			if (liberator != null && self.Owner != liberator)
				self.ChangeOwner(liberator);
		}

		void SetState(Actor self, State newState)
		{
			state = newState;
			SyncAnimationConditions(self);
		}

		void SyncAnimationConditions(Actor self)
		{
			var shouldMine = state == State.Mining;
			var shouldCarry = state != State.Mining && state != State.Freed && CarriedBales > 0;

			if (shouldMine && !string.IsNullOrEmpty(info.MiningCondition) && miningToken == Actor.InvalidConditionToken)
				miningToken = self.GrantCondition(info.MiningCondition);
			else if (!shouldMine && miningToken != Actor.InvalidConditionToken)
				miningToken = self.RevokeCondition(miningToken);

			if (shouldCarry && !string.IsNullOrEmpty(info.CarryingCondition) && carryingToken == Actor.InvalidConditionToken)
				carryingToken = self.GrantCondition(info.CarryingCondition);
			else if (!shouldCarry && carryingToken != Actor.InvalidConditionToken)
				carryingToken = self.RevokeCondition(carryingToken);
		}

		void AddCarriedBale(string resourceType)
		{
			if (storesResources != null && storesResources.HasType(resourceType))
			{
				storesResources.AddResource(resourceType, 1);
				return;
			}

			fallbackBales++;
			fallbackResourceType = resourceType;
			fallbackValue += GetBaleValue(resourceType);
		}

		void ClearCarriedResources()
		{
			if (storesResources != null)
			{
				var keys = new List<string>(storesResources.Contents.Keys);
				for (var i = 0; i < keys.Count; i++)
				{
					var key = keys[i];
					var count = storesResources.Contents[key];
					if (count > 0)
						storesResources.RemoveResource(key, count);
				}
			}

			fallbackBales = 0;
			fallbackValue = 0;
			fallbackResourceType = null;
		}

		int GetBaleValue(string resourceType)
		{
			return string.Equals(resourceType, "Gems", StringComparison.OrdinalIgnoreCase)
				? info.GemsValue
				: info.OreValue;
		}

		void DeliverResources(Actor self)
		{
			if (CarriedBales <= 0 || ParentMiner == null)
				return;

			var playerResources = self.Owner.PlayerActor.TraitOrDefault<PlayerResources>();
			if (storesResources != null)
			{
				var deliveries = new List<(string Type, int Count, int Value)>();
				var totalCash = 0;
				foreach (var kv in storesResources.Contents)
				{
					if (kv.Value <= 0)
						continue;

					var val = kv.Value * GetBaleValue(kv.Key);
					deliveries.Add((kv.Key, kv.Value, val));
					totalCash += val;
				}

				ClearCarriedResources();

				if (totalCash > 0)
				{
					playerResources?.GiveCash(totalCash);
					for (var i = 0; i < deliveries.Count; i++)
					{
						var d = deliveries[i];
						foreach (var notify in self.World.ActorsWithTrait<INotifyResourceAccepted>())
						{
							if (notify.Actor.Owner != self.Owner)
								continue;

							notify.Trait.OnResourceAccepted(notify.Actor, ParentMiner, d.Type, d.Count, d.Value);
						}
					}
				}
			}
			else if (fallbackValue > 0)
			{
				var delivered = fallbackValue;
				var bales = Math.Max(1, fallbackBales);
				var resType = fallbackResourceType ?? "Ore";
				ClearCarriedResources();
				playerResources?.GiveCash(delivered);
				foreach (var notify in self.World.ActorsWithTrait<INotifyResourceAccepted>())
				{
					if (notify.Actor.Owner != self.Owner)
						continue;

					notify.Trait.OnResourceAccepted(notify.Actor, ParentMiner, resType, bales, delivered);
				}
			}

			SyncAnimationConditions(self);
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

			// Rally to defend the parent Slave Miner or fellow Slaves when attacked by a nearby ground enemy.
			var threat = parentOwner?.CurrentThreat;
			if (threat != null && attackBase != null && !attackBase.IsTraitDisabled
				&& SlaveMinerHelper.IsValidGroundThreat(ParentMiner, threat, info.DefensePursuitRange))
			{
				if (state != State.Defending || defenseTarget != threat || self.IsIdle)
				{
					defenseTarget = threat;
					SetState(self, State.Defending);
					var attackActivity = attackBase.GetAttackActivity(
						self, AttackSource.Default, Target.FromActor(threat), allowMove: true, forceAttack: false);
					if (attackActivity != null)
						self.QueueActivity(false, attackActivity);
				}

				return;
			}
			else if (state == State.Defending)
			{
				defenseTarget = null;
				self.CancelActivity();
				workTicks = 0;
				if (parentOwner != null && !parentOwner.IsDeployed)
					SetState(self, State.FollowingMiner);
				else if (CarriedBales >= BaleCapacity)
				{
					SetState(self, State.Returning);
					if (!IsAdjacentToMiner(self, ParentMiner))
						QueueReturnToMiner(self);
				}
				else
					SetState(self, State.Idle);
			}

			// When the parent Slave Miner is mobile (SMIN), escort it instead of harvesting.
			if (parentOwner != null && !parentOwner.IsDeployed)
			{
				if (state != State.FollowingMiner)
				{
					self.CancelActivity();
					SetState(self, State.FollowingMiner);
					workTicks = 0;
				}

				TickFollowingMiner(self);
				return;
			}
			else if (state == State.FollowingMiner)
			{
				self.CancelActivity();
				workTicks = 0;
				if (CarriedBales >= BaleCapacity)
				{
					SetState(self, State.Returning);
					if (!IsAdjacentToMiner(self, ParentMiner))
						QueueReturnToMiner(self);
				}
				else
					SetState(self, State.Idle);
			}

			switch (state)
			{
				case State.Idle:
					if (workTicks > 0)
					{
						workTicks--;
						return;
					}

					if (CarriedBales >= BaleCapacity)
					{
						SetState(self, State.Returning);
						if (!IsAdjacentToMiner(self, ParentMiner))
							QueueReturnToMiner(self);
						return;
					}

					if (TryFindResourceCell(self, ParentMiner.Location, parentOwner?.SlaveScanRadius ?? 14, out var resCell))
					{
						targetResourceCell = resCell;
						SetState(self, State.MovingToResource);
						self.QueueActivity(false, mobile.MoveTo(resCell, 1));
					}
					else if (CarriedBales > 0)
					{
						SetState(self, State.Returning);
						if (!IsAdjacentToMiner(self, ParentMiner))
							QueueReturnToMiner(self);
					}
					else
						workTicks = info.ScanInterval;

					break;

				case State.MovingToResource:
				{
					var targetRes = resLayer != null && self.World.Map.Contains(targetResourceCell)
						? resLayer.GetResource(targetResourceCell)
						: ResourceLayerContents.Empty;

					if (string.IsNullOrEmpty(targetRes.Type) || targetRes.Density == 0
						|| !mobile.CanEnterCell(targetResourceCell, check: BlockedByActor.Immovable))
					{
						self.CancelActivity();
						SetState(self, State.Idle);
						workTicks = 0;
						break;
					}

					if (IsNearResourceCell(self, targetResourceCell))
					{
						self.CancelActivity();
						FaceResourceCell(self, targetResourceCell);
						SetState(self, State.Mining);
						workTicks = info.BaleMineDuration;
					}
					else if (self.IsIdle)
					{
						SetState(self, State.Idle);
						workTicks = info.ScanInterval;
					}

					break;
				}

				case State.Mining:
				{
					var contents = resLayer != null && self.World.Map.Contains(targetResourceCell)
						? resLayer.GetResource(targetResourceCell)
						: ResourceLayerContents.Empty;

					if (string.IsNullOrEmpty(contents.Type) || contents.Density == 0)
					{
						HandleDepletedResourceTile(self);
						break;
					}

					if (workTicks > 0)
					{
						workTicks--;
						return;
					}

					var removed = resLayer.RemoveResource(contents.Type, targetResourceCell, 1);
					if (removed > 0)
					{
						AddCarriedBale(contents.Type);

						if (CarriedBales >= BaleCapacity)
						{
							workTicks = 0;
							SetState(self, State.Returning);
							if (!IsAdjacentToMiner(self, ParentMiner))
								QueueReturnToMiner(self);
							return;
						}

						// Continue shoveling this tile until full or depleted.
						var remaining = resLayer.GetResource(targetResourceCell);
						if (!string.IsNullOrEmpty(remaining.Type) && remaining.Density > 0)
						{
							workTicks = info.BaleMineDuration;
							return;
						}

						HandleDepletedResourceTile(self);
						return;
					}

					HandleDepletedResourceTile(self);
					break;
				}

				case State.Returning:
					if (IsAdjacentToMiner(self, ParentMiner))
					{
						self.CancelActivity();
						DeliverResources(self);
						workTicks = info.ReloadTicks;
						SetState(self, State.Idle);
					}
					else if (self.IsIdle)
					{
						if (workTicks > 0)
						{
							workTicks--;
							return;
						}

						workTicks = info.ScanInterval;
						QueueReturnToMiner(self);
					}

					break;
			}
		}

		void HandleDepletedResourceTile(Actor self)
		{
			// If partially loaded, check for an immediately nearby ore tile to top off the 4-bale load.
			if (CarriedBales < BaleCapacity && TryFindResourceCell(self, self.Location, 3, out var nextCell))
			{
				targetResourceCell = nextCell;
				SetState(self, State.MovingToResource);
				self.QueueActivity(false, mobile.MoveTo(nextCell, 1));
				return;
			}

			if (CarriedBales > 0)
			{
				workTicks = 0;
				SetState(self, State.Returning);
				if (!IsAdjacentToMiner(self, ParentMiner))
					QueueReturnToMiner(self);
				return;
			}

			workTicks = 0;
			SetState(self, State.Idle);
		}

		void TickFollowingMiner(Actor self)
		{
			if (CarriedBales > 0 && IsAdjacentToMiner(self, ParentMiner))
				DeliverResources(self);

			if (workTicks > 0)
			{
				workTicks--;
				return;
			}

			var distSq = (self.Location - ParentMiner.Location).LengthSquared;
			if (distSq > info.FollowDistance * info.FollowDistance && self.IsIdle)
			{
				workTicks = 15;
				self.QueueActivity(false, mobile.MoveTo(ParentMiner.Location, 2));
			}
		}

		void FaceResourceCell(Actor self, CPos resourceCell)
		{
			if (mobile == null || resourceCell == self.Location)
				return;

			var delta = self.World.Map.CenterOfCell(resourceCell) - self.CenterPosition;
			if (delta.HorizontalLengthSquared > 0)
				mobile.Facing = delta.Yaw;
		}

		void QueueReturnToMiner(Actor self)
		{
			if (ParentMiner == null || mobile == null)
				return;

			// Use MoveAdjacentTo via MoveToTarget so Slaves path cleanly around obstructing buildings/terrain
			// to any walkable perimeter tile of the 2x2 ParentMiner instead of targeting its impassable top-left cell.
			var move = mobile.MoveToTarget(self, Target.FromActor(ParentMiner));
			if (move != null)
				self.QueueActivity(false, move);
		}

		static bool IsNearResourceCell(Actor self, CPos resourceCell)
		{
			if (self.Location == resourceCell)
				return true;

			if ((self.Location - resourceCell).LengthSquared > 2)
				return false;

			var map = self.World.Map;
			if (map.Grid.MaximumTerrainHeight > 0 && map.Height.Contains(self.Location) && map.Height.Contains(resourceCell))
				return Math.Abs(map.Height[self.Location] - map.Height[resourceCell]) <= 1;

			return true;
		}

		static bool IsAdjacentToMiner(Actor self, Actor miner)
		{
			var bi = miner.Info.TraitInfoOrDefault<BuildingInfo>();
			if (bi != null)
			{
				var loc = self.Location;
				var topLeft = miner.Location;
				var dims = bi.Dimensions;
				if (loc.X < topLeft.X - 1 || loc.X > topLeft.X + dims.X || loc.Y < topLeft.Y - 1 || loc.Y > topLeft.Y + dims.Y)
					return false;

				var footprint = bi.Footprint;
				for (var dy = 0; dy < dims.Y; dy++)
				{
					var tileY = topLeft.Y + dy;
					if (Math.Abs(loc.Y - tileY) > 1)
						continue;

					for (var dx = 0; dx < dims.X; dx++)
					{
						var tileX = topLeft.X + dx;
						if (Math.Abs(loc.X - tileX) > 1)
							continue;

						if (footprint.TryGetValue(new CVec(dx, dy), out var cellType) && cellType != FootprintCellType.Empty)
							return true;
					}
				}

				return false;
			}

			return (self.CenterPosition - miner.CenterPosition).HorizontalLengthSquared <= 2560L * 2560L;
		}

		readonly List<SlaveWorker> siblingWorkersScratch = [];

		bool TryFindResourceCell(Actor self, CPos origin, int scanRadius, out CPos bestCell)
		{
			bestCell = CPos.Zero;
			if (resLayer == null || ParentMiner == null || mobile == null)
				return false;

			siblingWorkersScratch.Clear();
			if (parentOwner != null)
			{
				var siblings = parentOwner.Slaves;
				for (var i = 0; i < siblings.Count; i++)
				{
					var sibling = siblings[i];
					if (sibling == self || sibling.IsDead || sibling.Disposed)
						continue;

					var worker = sibling.TraitOrDefault<SlaveWorker>();
					if (worker != null)
						siblingWorkersScratch.Add(worker);
				}
			}

			var bestScore = int.MaxValue;
			var found = false;

			foreach (var cell in self.World.Map.FindTilesInCircle(origin, scanRadius))
			{
				var res = resLayer.GetResource(cell);
				if (string.IsNullOrEmpty(res.Type) || res.Density == 0)
					continue;

				var distSq = (cell - origin).LengthSquared;
				if (distSq - 1 >= bestScore)
					continue;

				var claimedBySiblings = 0;
				for (var i = 0; i < siblingWorkersScratch.Count; i++)
					if (siblingWorkersScratch[i].IsTargetingResourceCell(cell))
						claimedBySiblings++;

				var score = distSq + claimedBySiblings * 25 - (res.Density > 1 ? 1 : 0);
				if (score >= bestScore)
					continue;

				if (!mobile.CanEnterCell(cell, check: BlockedByActor.Immovable))
					continue;

				if (pathFinder != null && !pathFinder.PathMightExistForLocomotorBlockedByImmovable(mobile.Locomotor, self.Location, cell))
					continue;

				bestScore = score;
				bestCell = cell;
				found = true;
			}

			siblingWorkersScratch.Clear();
			return found;
		}

		void INotifyDamage.Damaged(Actor self, AttackInfo e)
		{
			if (state == State.Freed || e.Damage.Value <= 0 || ParentMiner == null)
				return;

			parentOwner?.NotifyUnderAttack(ParentMiner, e.Attacker);
		}

		void INotifyOwnerChanged.OnOwnerChanged(Actor self, Player oldOwner, Player newOwner)
		{
			if (state != State.Freed && ParentMiner != null && ParentMiner.Owner != newOwner)
				FreeSlave(self, null);
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			parentOwner?.UnlinkSlave(self, killed: true);
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			parentOwner?.UnlinkSlave(self, killed: false);
		}
	}
}
