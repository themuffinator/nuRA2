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
using System.Collections.Immutable;
using System.Linq;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Pathfinder;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Yuri deployed Slave Miner (YAREFN): spawns, regenerates, directs, relocates, and frees autonomous mining Slave workers.")]
	public sealed class SlaveMinerInfo : ConditionalTraitInfo
	{
		[ActorReference]
		[Desc("Slave infantry actor type spawned to mine ore and gems.")]
		public readonly string SlaveActor = "slav";

		[ActorReference]
		[Desc("Mobile Slave Miner actor type transformed into when packing up.")]
		public readonly string MobileActor = "smin";

		[Desc("Maximum number of active Slaves managed by this deployed Slave Miner.")]
		public readonly int MaxSlaves = 5;

		[Desc("Ticks required to regenerate each lost Slave (retail SlaveRegenRate=500).")]
		public readonly int RespawnTicks = 500;

		[Desc("Scan radius in cells around this Slave Miner for Slaves to harvest (retail SlaveMinerSlaveScan=14).")]
		public readonly int ScanRadius = 14;

		[Desc("Short scan radius in cells used to decide whether the Slave Miner should scoot closer to ore (retail SlaveMinerShortScan=8).")]
		public readonly int ShortScanRadius = 8;

		[Desc("Long scan radius in cells when searching for a new ore field (retail SlaveMinerLongScan=48).")]
		public readonly int LongScanRadius = 48;

		[Desc("Minimum improvement in cells required before scooting closer to nearby ore (retail SlaveMinerScanCorrection=3).")]
		public readonly int ScanCorrection = 3;

		[Desc("Ticks to wait before waking up to re-scan when no ore was found (retail SlaveMinerKickFrameDelay=150).")]
		public readonly int KickFrameDelay = 150;

		[Desc("Resources that this Slave Miner can be ordered to harvest.")]
		public readonly ImmutableArray<string> Resources = ["Ore", "Gems"];

		[Desc("Range within which attackers provoke Slaves to defend this Slave Miner.")]
		public readonly WDist DefenseRange = WDist.FromCells(7);

		[Desc("Ticks Slaves stay on defense alert after the Slave Miner or a Slave is attacked.")]
		public readonly int DefenseTimeoutTicks = 75;

		[Desc("Sound played when Slaves are liberated upon this Slave Miner's destruction.")]
		public readonly string LiberationSound = "isl1lia.wav";

		[CursorReference]
		[Desc("Cursor displayed when ordering a deployed Slave Miner to harvest an ore or gem patch.")]
		public readonly string HarvestCursor = "harvest";

		[CursorReference]
		[Desc("Cursor displayed when ordering a deployed Slave Miner to pack up and move.")]
		public readonly string MoveCursor = "move";

		[VoiceReference]
		public readonly string HarvestVoice = "Action";

		[VoiceReference]
		public readonly string MoveVoice = "Move";

		public override object Create(ActorInitializer init) { return new SlaveMiner(init, this); }
	}

	public sealed class SlaveMiner : ConditionalTrait<SlaveMinerInfo>, ISlaveOwner, ITick,
		INotifyAddedToWorld, INotifyKilled, INotifyDamage, INotifyOwnerChanged, INotifyActorDisposing,
		INotifyTransform, ITransformActorInitModifier, IIssueOrder, IResolveOrder, IOrderVoice, ISync
	{
		readonly List<Actor> slaves = [];
		readonly List<int> respawnTimers = [];

		[VerifySync]
		int packedSlaveCount;

		[VerifySync]
		int relocateCheckTicks = 15;

		[VerifySync]
		int threatTicks;

		[VerifySync]
		Actor currentThreat;

		[VerifySync]
		public int ActiveSlaveCount => slaves.Count;

		public bool IsDeployed => true;
		public int SlaveScanRadius => Info.ScanRadius;
		public IReadOnlyList<Actor> Slaves => slaves;
		public Actor CurrentThreat => threatTicks > 0 ? currentThreat : null;

		Transforms transforms;
		BuildingInfo buildingInfo;
		Locomotor slaveLocomotor;
		Locomotor mobileLocomotor;
		bool locomotorsResolved;

		CPos? pendingHarvestCell;
		CPos? pendingMoveCell;
		bool pendingManualHold = true;
		bool initialized;
		bool wasKilled;
		bool isTransforming;

		public SlaveMiner(ActorInitializer init, SlaveMinerInfo info)
			: base(info)
		{
			var rosterInit = init.GetOrDefault<SlaveRosterInit>();
			if (rosterInit != null)
			{
				var state = rosterInit.Value;
				foreach (var slave in state.LiveSlaves)
				{
					if (slave != null && !slave.IsDead && !slave.Disposed)
						slaves.Add(slave);
				}

				packedSlaveCount = Math.Max(0, state.PackedSlaveCount);
				for (var i = 0; i < state.RespawnTimers.Length; i++)
				{
					if (state.RespawnTimers[i] > 0)
						respawnTimers.Add(state.RespawnTimers[i]);
				}

				// Clamp total slots to Info.MaxSlaves in case rules changed.
				while (slaves.Count + packedSlaveCount + respawnTimers.Count > Info.MaxSlaves)
				{
					if (respawnTimers.Count > 0)
						respawnTimers.RemoveAt(respawnTimers.Count - 1);
					else if (packedSlaveCount > 0)
						packedSlaveCount--;
					else
						break;
				}
			}
			else
			{
				packedSlaveCount = Info.MaxSlaves;
			}
		}

		protected override void Created(Actor self)
		{
			base.Created(self);
			transforms = self.TraitOrDefault<Transforms>();
			buildingInfo = self.Info.TraitInfoOrDefault<BuildingInfo>();

			// Re-link any living slaves transferred across transform from mobile SMIN.
			for (var i = 0; i < slaves.Count; i++)
			{
				var slave = slaves[i];
				if (!slave.IsDead && !slave.Disposed)
					slave.TraitOrDefault<SlaveWorker>()?.LinkMiner(slave, self, this);
			}
		}

		void EnsureLocomotors(Actor self)
		{
			if (locomotorsResolved)
				return;

			locomotorsResolved = true;
			slaveLocomotor = SlaveMinerHelper.ResolveLocomotor(self.World, Info.SlaveActor);
			mobileLocomotor = SlaveMinerHelper.ResolveLocomotor(self.World, Info.MobileActor);
		}

		void INotifyAddedToWorld.AddedToWorld(Actor self)
		{
			if (initialized || IsTraitDisabled)
				return;

			initialized = true;
			if (packedSlaveCount <= 0)
				return;

			self.World.AddFrameEndTask(w =>
			{
				if (w.Disposing || IsTraitDisabled || self.IsDead || self.Disposed || !self.IsInWorld)
					return;

				while (packedSlaveCount > 0 && slaves.Count < Info.MaxSlaves)
				{
					if (!TrySpawnSlave(self))
						break;

					packedSlaveCount--;
				}
			});
		}

		void ITick.Tick(Actor self)
		{
			if (IsTraitDisabled || self.IsDead || !self.IsInWorld)
				return;

			EnsureLocomotors(self);

			if (threatTicks > 0)
			{
				threatTicks--;
				if (threatTicks == 0 || !SlaveMinerHelper.IsValidGroundThreat(self, currentThreat, Info.DefenseRange))
				{
					currentThreat = null;
					threatTicks = 0;
				}
			}

			for (var i = slaves.Count - 1; i >= 0; i--)
			{
				var slave = slaves[i];
				if (slave.IsDead || slave.Disposed || slave.Owner != self.Owner)
				{
					slaves.RemoveAt(i);
					QueueSlaveRespawn();
				}
			}

			for (var i = respawnTimers.Count - 1; i >= 0; i--)
			{
				if (--respawnTimers[i] <= 0)
				{
					respawnTimers.RemoveAt(i);
					if (slaves.Count + packedSlaveCount < Info.MaxSlaves)
						packedSlaveCount++;
				}
			}

			if (packedSlaveCount > 0 && slaves.Count < Info.MaxSlaves)
			{
				self.World.AddFrameEndTask(w =>
				{
					if (w.Disposing || IsTraitDisabled || self.IsDead || self.Disposed || !self.IsInWorld)
						return;

					while (packedSlaveCount > 0 && slaves.Count < Info.MaxSlaves)
					{
						if (!TrySpawnSlave(self))
							break;

						packedSlaveCount--;
					}
				});
			}

			// Retail autonomous relocation for human players (AI uses threat-aware RA2TacticsBotModule).
			if (!self.Owner.IsBot)
				TickAutoRelocate(self);
		}

		void TickAutoRelocate(Actor self)
		{
			if (transforms == null || transforms.IsTraitDisabled || transforms.IsTraitPaused)
				return;

			if (self.CurrentActivity != null && self.CurrentActivity.ActivitiesImplementing<Transform>().Any())
				return;

			if (relocateCheckTicks > 0)
			{
				relocateCheckTicks--;
				return;
			}

			// Don't pack up in the middle of an active enemy attack.
			if (threatTicks > 0)
			{
				relocateCheckTicks = 25;
				return;
			}

			var hasLocalOre = SlaveMinerHelper.FindClosestReachableOre(
				self.World, self, self.Location, buildingInfo, Info.ScanRadius,
				Info.Resources, slaveLocomotor, out _, out var currentOreDistSq);

			var shortScanSq = Info.ShortScanRadius * Info.ShortScanRadius;
			if (hasLocalOre && currentOreDistSq <= shortScanSq)
			{
				relocateCheckTicks = 35;
				return;
			}

			var deployOffset = GetMobileDeployOffset(self);
			if (!SlaveMinerHelper.FindNearestOreAndDeployCell(
				self.World, self, self.Info, buildingInfo, deployOffset,
				self.Location, Info.LongScanRadius, Info.ScanRadius,
				Info.Resources, mobileLocomotor, slaveLocomotor, requireExplored: false,
				out var bestDeployCell, out var bestOreCell, out var bestOreDistSq))
			{
				// Sleep until KickFrameDelay elapses before scanning again (retail ShouldWakeUpNow).
				relocateCheckTicks = Info.KickFrameDelay;
				return;
			}

			if (hasLocalOre)
			{
				// Retail SlaveMinerScanCorrection: only scoot closer if the new spot is meaningfully closer to ore.
				var currentDist = (int)Math.Sqrt(currentOreDistSq);
				var newDist = (int)Math.Sqrt(bestOreDistSq);
				if (newDist + Info.ScanCorrection > currentDist || (bestDeployCell - self.Location).LengthSquared < 9)
				{
					relocateCheckTicks = 50;
					return;
				}
			}

			pendingHarvestCell = bestOreCell;
			pendingMoveCell = null;
			pendingManualHold = false;
			transforms.DeployTransform(false);
			relocateCheckTicks = 50;
		}

		CVec GetMobileDeployOffset(Actor self)
		{
			if (!self.World.Map.Rules.Actors.TryGetValue(Info.MobileActor.ToLowerInvariant(), out var mobileInfo))
				return CVec.Zero;

			return mobileInfo.TraitInfoOrDefault<TransformsInfo>()?.Offset ?? CVec.Zero;
		}

		void QueueSlaveRespawn()
		{
			if (slaves.Count + packedSlaveCount + respawnTimers.Count < Info.MaxSlaves)
				respawnTimers.Add(Info.RespawnTicks);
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

		public void UnlinkSlave(Actor slave, bool killed)
		{
			if (slaves.Remove(slave) && killed)
				QueueSlaveRespawn();
		}

		public void NotifyUnderAttack(Actor self, Actor attacker)
		{
			var resolved = SlaveMinerHelper.ResolveThreatActor(attacker);
			if (SlaveMinerHelper.IsValidGroundThreat(self, resolved, Info.DefenseRange))
			{
				currentThreat = resolved;
				threatTicks = Info.DefenseTimeoutTicks;
			}
		}

		void INotifyDamage.Damaged(Actor self, AttackInfo e)
		{
			if (e.Damage.Value <= 0)
				return;

			NotifyUnderAttack(self, e.Attacker);
		}

		IEnumerable<IOrderTargeter> IIssueOrder.Orders
		{
			get
			{
				if (IsTraitDisabled || transforms == null || transforms.IsTraitDisabled)
					yield break;

				yield return new HarvestOrderTargeter(this);
				yield return new PackAndMoveOrderTargeter(this);
			}
		}

		Order IIssueOrder.IssueOrder(Actor self, IOrderTargeter order, in Target target, bool queued)
		{
			if (order.OrderID == "SlaveMinerHarvest" || order.OrderID == "SlaveMinerMove")
				return new Order(order.OrderID, self, target, queued);

			return null;
		}

		string IOrderVoice.VoicePhraseForOrder(Actor self, Order order)
		{
			if (order.OrderString == "SlaveMinerHarvest")
				return Info.HarvestVoice;

			if (order.OrderString == "SlaveMinerMove")
				return Info.MoveVoice;

			return null;
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			if (IsTraitDisabled || transforms == null || transforms.IsTraitDisabled)
				return;

			if (order.OrderString == "SlaveMinerHarvest")
			{
				if (order.Target.Type == TargetType.Invalid)
					return;

				pendingHarvestCell = self.World.Map.CellContaining(order.Target.CenterPosition);
				pendingMoveCell = null;
				pendingManualHold = false;
				transforms.DeployTransform(order.Queued);
			}
			else if (order.OrderString == "SlaveMinerMove")
			{
				if (order.Target.Type == TargetType.Invalid)
					return;

				pendingMoveCell = self.World.Map.CellContaining(order.Target.CenterPosition);
				pendingHarvestCell = null;
				pendingManualHold = true;
				transforms.DeployTransform(order.Queued);
			}
			else if (order.OrderString == "DeployTransform")
			{
				// Explicit manual undeploy keeps mobile SMIN parked until the player orders it.
				pendingHarvestCell = null;
				pendingMoveCell = null;
				pendingManualHold = true;
			}
		}

		void INotifyTransform.BeforeTransform(Actor self) { }

		void INotifyTransform.OnTransform(Actor self)
		{
			isTransforming = true;
		}

		void INotifyTransform.AfterTransform(Actor toActor) { }

		void ITransformActorInitModifier.ModifyTransformActorInit(Actor self, TypeDictionary init)
		{
			var liveSlaves = slaves.Where(s => s != null && !s.IsDead && !s.Disposed).ToArray();
			slaves.Clear();
			var timers = respawnTimers.ToArray();
			respawnTimers.Clear();
			var packed = packedSlaveCount;
			packedSlaveCount = 0;

			init.Add(new SlaveRosterInit(new SlaveRosterState(
				liveSlaves,
				packed,
				timers,
				pendingHarvestCell,
				pendingMoveCell,
				pendingManualHold)));
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			wasKilled = true;
			var liberator = SlaveMinerHelper.ResolveLiberator(self, e);

			var currentSlaves = slaves.ToArray();
			slaves.Clear();
			var remainingPacked = packedSlaveCount;
			packedSlaveCount = 0;
			respawnTimers.Clear();

			var freedAny = false;
			foreach (var slave in currentSlaves)
			{
				if (slave.IsDead || slave.Disposed)
					continue;

				slave.TraitOrDefault<SlaveWorker>()?.FreeSlave(slave, liberator);
				freedAny = true;
			}

			if (remainingPacked > 0 && liberator != null && !self.World.Disposing)
			{
				var originCell = self.Location;
				var pos = self.CenterPosition;
				var sound = Info.LiberationSound;
				var slaveActor = Info.SlaveActor;
				self.World.AddFrameEndTask(w =>
				{
					if (SlaveMinerHelper.SpawnFreedSlaves(w, slaveActor, originCell, liberator, remainingPacked) && !freedAny)
						SlaveMinerHelper.PlayLiberationSound(pos, sound);
				});
			}

			if (freedAny)
				SlaveMinerHelper.PlayLiberationSound(self.CenterPosition, Info.LiberationSound);
		}

		internal void LiberateSlavesForTemporalErase(Actor self, Actor killer)
		{
			wasKilled = true;
			var liberator = killer != null && !killer.Disposed && killer.Owner != null && killer.Owner != self.Owner
				? killer.Owner
				: null;

			var currentSlaves = slaves.ToArray();
			slaves.Clear();
			packedSlaveCount = 0;
			respawnTimers.Clear();

			var freedAny = false;
			foreach (var slave in currentSlaves)
			{
				if (slave.IsDead || slave.Disposed)
					continue;

				slave.TraitOrDefault<SlaveWorker>()?.FreeSlave(slave, liberator);
				freedAny = true;
			}

			if (freedAny)
				SlaveMinerHelper.PlayLiberationSound(self.CenterPosition, Info.LiberationSound);
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			// When erased (not killed and not transforming into mobile SMIN), dispose any active Slaves cleanly.
			if (wasKilled || isTransforming || slaves.Count == 0)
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

		sealed class HarvestOrderTargeter : IOrderTargeter
		{
			readonly SlaveMiner miner;

			public string OrderID => "SlaveMinerHarvest";
			public int OrderPriority => 10;
			public bool IsQueued { get; private set; }
			public bool TargetOverridesSelection(Actor self, in Target target, List<Actor> actorsAt, CPos xy, TargetModifiers modifiers) { return true; }

			public HarvestOrderTargeter(SlaveMiner miner)
			{
				this.miner = miner;
			}

			public bool CanTarget(Actor self, in Target target, ref TargetModifiers modifiers, ref string cursor)
			{
				if (target.Type != TargetType.Terrain || modifiers.HasModifier(TargetModifiers.ForceMove))
					return false;

				var location = self.World.Map.CellContaining(target.CenterPosition);
				if (!self.Owner.Shroud.IsExplored(location))
					return false;

				var res = self.World.WorldActor.TraitsImplementing<IResourceRenderer>()
					.Select(r => r.GetRenderedResourceType(location))
					.FirstOrDefault(r => r != null && miner.Info.Resources.Contains(r));

				if (res == null)
					return false;

				cursor = miner.Info.HarvestCursor;
				IsQueued = modifiers.HasModifier(TargetModifiers.ForceQueue);
				return true;
			}
		}

		sealed class PackAndMoveOrderTargeter : IOrderTargeter
		{
			readonly SlaveMiner miner;

			public string OrderID => "SlaveMinerMove";
			public int OrderPriority => 4;
			public bool IsQueued { get; private set; }
			public bool TargetOverridesSelection(Actor self, in Target target, List<Actor> actorsAt, CPos xy, TargetModifiers modifiers) { return false; }

			public PackAndMoveOrderTargeter(SlaveMiner miner)
			{
				this.miner = miner;
			}

			public bool CanTarget(Actor self, in Target target, ref TargetModifiers modifiers, ref string cursor)
			{
				if (target.Type != TargetType.Terrain || modifiers.HasModifier(TargetModifiers.ForceAttack))
					return false;

				var location = self.World.Map.CellContaining(target.CenterPosition);
				if (!self.World.Map.Contains(location))
					return false;

				// Let DeployOrderTargeter handle clicks directly on the Slave Miner's own footprint.
				if (miner.buildingInfo != null)
				{
					foreach (var tile in miner.buildingInfo.Tiles(self.Location))
						if (tile == location)
							return false;
				}

				miner.EnsureLocomotors(self);
				if (miner.mobileLocomotor != null
					&& miner.mobileLocomotor.MovementCostToEnterCell(self, location, BlockedByActor.None, self) == PathGraph.MovementCostForUnreachableCell)
					return false;

				cursor = miner.Info.MoveCursor;
				IsQueued = modifiers.HasModifier(TargetModifiers.ForceQueue);
				return true;
			}
		}
	}
}
