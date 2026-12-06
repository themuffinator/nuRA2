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
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Mobile Yuri Slave Miner (SMIN): auto-seeks ore, accepts Harvest orders, smart-deploys, "
		+ "persists Slaves across transforms, and liberates Slaves on death.")]
	public sealed class SlaveCarrierInfo : ConditionalTraitInfo
	{
		[ActorReference]
		[Desc("Slave infantry actor type managed and freed by this mobile Slave Miner.")]
		public readonly string SlaveActor = "slav";

		[ActorReference]
		[Desc("Deployed Slave Miner building actor type.")]
		public readonly string DeployedActor = "yarefn";

		[Desc("Maximum number of Slaves owned by this Slave Miner.")]
		public readonly int SlaveCount = 5;

		[Desc("Ticks required to regenerate each lost Slave (retail SlaveRegenRate=500).")]
		public readonly int RespawnTicks = 500;

		[Desc("Long scan radius in cells when searching for an ore field (retail SlaveMinerLongScan=48).")]
		public readonly int LongScanRadius = 48;

		[Desc("Radius in cells around a deploy spot that Slaves can reach ore (retail SlaveMinerSlaveScan=14).")]
		public readonly int SlaveScanRadius = 14;

		[Desc("Ticks to wait before re-scanning when no ore is found (retail SlaveMinerKickFrameDelay=150).")]
		public readonly int KickFrameDelay = 150;

		[Desc("Automatically seek ore and deploy when produced.")]
		public readonly bool SearchOnCreation = true;

		[Desc("Resources that this Slave Miner can harvest.")]
		public readonly ImmutableArray<string> Resources = ["Ore", "Gems"];

		[Desc("Range within which attackers provoke accompanying Slaves to defend this Slave Miner.")]
		public readonly WDist DefenseRange = WDist.FromCells(7);

		[Desc("Ticks Slaves stay on defense alert after the Slave Miner or a Slave is attacked.")]
		public readonly int DefenseTimeoutTicks = 75;

		[Desc("Sound played when Slaves are liberated upon this Slave Miner's destruction.")]
		public readonly string LiberationSound = "isl1lia.wav";

		[CursorReference]
		[Desc("Cursor displayed when ordering a mobile Slave Miner to harvest an ore or gem patch.")]
		public readonly string HarvestCursor = "harvest";

		[VoiceReference]
		public readonly string HarvestVoice = "Action";

		public override object Create(ActorInitializer init) { return new SlaveCarrier(init, this); }
	}

	public sealed class SlaveCarrier : ConditionalTrait<SlaveCarrierInfo>, ISlaveOwner, ITick,
		INotifyKilled, INotifyDamage, INotifyOwnerChanged, INotifyActorDisposing,
		INotifyTransform, ITransformActorInitModifier, IIssueOrder, IResolveOrder, IOrderVoice, ISync
	{
		readonly List<Actor> slaves = [];
		readonly List<int> respawnTimers = [];

		[VerifySync]
		int packedSlaveCount;

		[VerifySync]
		int autoSeekDelayTicks = 2;

		[VerifySync]
		bool manualHold;

		[VerifySync]
		int threatTicks;

		[VerifySync]
		Actor currentThreat;

		CPos? pendingHarvestCell;
		CPos? pendingMoveCell;

		Mobile mobile;
		Transforms transforms;
		ActorInfo deployedInfo;
		BuildingInfo deployedBi;
		Locomotor slaveLocomotor;
		bool initializedLookups;
		bool wasKilled;
		bool isTransforming;

		public bool IsDeployed => false;
		public int SlaveScanRadius => Info.SlaveScanRadius;
		public IReadOnlyList<Actor> Slaves => slaves;
		public Actor CurrentThreat => threatTicks > 0 ? currentThreat : null;

		[VerifySync]
		public int TotalSurvivingSlaves => slaves.Count + packedSlaveCount;

		public SlaveCarrier(ActorInitializer init, SlaveCarrierInfo info)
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

				pendingHarvestCell = state.PendingHarvestCell;
				pendingMoveCell = state.PendingMoveCell;
				manualHold = state.ManualHold;
				autoSeekDelayTicks = 1;
			}
			else
			{
				packedSlaveCount = Info.SlaveCount;
				manualHold = !Info.SearchOnCreation;
			}
		}

		protected override void Created(Actor self)
		{
			base.Created(self);
			mobile = self.TraitOrDefault<Mobile>();
			transforms = self.TraitOrDefault<Transforms>();

			for (var i = 0; i < slaves.Count; i++)
			{
				var slave = slaves[i];
				if (!slave.IsDead && !slave.Disposed)
					slave.TraitOrDefault<SlaveWorker>()?.LinkMiner(slave, self, this);
			}
		}

		void EnsureLookups(Actor self)
		{
			if (initializedLookups)
				return;

			initializedLookups = true;
			if (self.World.Map.Rules.Actors.TryGetValue(Info.DeployedActor.ToLowerInvariant(), out deployedInfo))
				deployedBi = deployedInfo.TraitInfoOrDefault<BuildingInfo>();

			slaveLocomotor = SlaveMinerHelper.ResolveLocomotor(self.World, Info.SlaveActor);
		}

		void ITick.Tick(Actor self)
		{
			if (IsTraitDisabled || self.IsDead || !self.IsInWorld)
				return;

			EnsureLookups(self);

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
					if (slaves.Count + packedSlaveCount < Info.SlaveCount)
						packedSlaveCount++;
				}
			}

			// Execute post-undeploy Harvest or Move intent transferred from deployed YAREFN.
			if (pendingHarvestCell.HasValue)
			{
				var targetCell = pendingHarvestCell.Value;
				pendingHarvestCell = null;
				manualHold = false;
				OrderHarvestAt(self, targetCell, queued: false);
				return;
			}

			if (pendingMoveCell.HasValue)
			{
				var targetCell = pendingMoveCell.Value;
				pendingMoveCell = null;
				manualHold = true;
				if (mobile != null)
					self.QueueActivity(false, mobile.MoveTo(targetCell, 1));
				return;
			}

			// Autonomous ore seeking for human players (AI uses threat-aware RA2TacticsBotModule).
			if (!self.Owner.IsBot && !manualHold && self.IsIdle && !self.AreActionsBlocked()
				&& mobile != null && !mobile.IsTraitDisabled && !mobile.IsTraitPaused)
			{
				if (autoSeekDelayTicks > 0)
				{
					autoSeekDelayTicks--;
					return;
				}

				if (deployedInfo != null && deployedBi != null && transforms != null && !transforms.IsTraitDisabled)
				{
					if (SlaveMinerHelper.FindNearestOreAndDeployCell(
						self.World, self, deployedInfo, deployedBi, transforms.Info.Offset,
						self.Location, Info.LongScanRadius, Info.SlaveScanRadius,
						Info.Resources, mobile.Locomotor, slaveLocomotor, requireExplored: false,
						out var bestDeployCell, out _, out _))
					{
						QueueMoveAndDeploy(self, bestDeployCell, queued: false);
						autoSeekDelayTicks = 25;
					}
					else
					{
						autoSeekDelayTicks = Info.KickFrameDelay;
					}
				}
			}
		}

		void QueueSlaveRespawn()
		{
			if (slaves.Count + packedSlaveCount + respawnTimers.Count < Info.SlaveCount)
				respawnTimers.Add(Info.RespawnTicks);
		}

		void OrderHarvestAt(Actor self, CPos clickedCell, bool queued)
		{
			EnsureLookups(self);
			if (mobile == null || transforms == null || deployedInfo == null || deployedBi == null)
				return;

			if (SlaveMinerHelper.FindBestDeployCellNear(
				self.World, self, deployedInfo, deployedBi, transforms.Info.Offset,
				clickedCell, searchRadius: 6, Info.SlaveScanRadius, Info.Resources,
				mobile.Locomotor, slaveLocomotor, avoidOtherMiners: true,
				out var deployCell, out _))
			{
				QueueMoveAndDeploy(self, deployCell, queued);
				return;
			}

			if (SlaveMinerHelper.FindBestDeployCellNear(
				self.World, self, deployedInfo, deployedBi, transforms.Info.Offset,
				clickedCell, searchRadius: 12, Info.SlaveScanRadius, Info.Resources,
				mobile.Locomotor, slaveLocomotor, avoidOtherMiners: false,
				out deployCell, out _))
			{
				QueueMoveAndDeploy(self, deployCell, queued);
				return;
			}

			// Fallback: move toward the clicked ore cell and try to deploy.
			self.QueueActivity(queued, mobile.MoveTo(clickedCell, 2));
			self.QueueActivity(true, transforms.GetTransformActivity());
		}

		void QueueMoveAndDeploy(Actor self, CPos deployCell, bool queued)
		{
			if (mobile == null || transforms == null)
				return;

			if (deployCell != self.Location)
			{
				self.QueueActivity(queued, mobile.MoveTo(deployCell, 0));
				self.QueueActivity(true, transforms.GetTransformActivity());
			}
			else
			{
				self.QueueActivity(queued, transforms.GetTransformActivity());
			}

			self.ShowTargetLines();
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
				if (IsTraitDisabled || mobile == null || transforms == null || transforms.IsTraitDisabled)
					yield break;

				yield return new HarvestOrderTargeter(this);
			}
		}

		Order IIssueOrder.IssueOrder(Actor self, IOrderTargeter order, in Target target, bool queued)
		{
			if (order.OrderID == "SlaveMinerHarvest")
				return new Order(order.OrderID, self, target, queued);

			return null;
		}

		string IOrderVoice.VoicePhraseForOrder(Actor self, Order order)
		{
			if (order.OrderString == "SlaveMinerHarvest")
				return Info.HarvestVoice;

			return null;
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			if (IsTraitDisabled)
				return;

			if (order.OrderString == "SlaveMinerHarvest")
			{
				if (order.Target.Type == TargetType.Invalid)
					return;

				manualHold = false;
				var cell = self.World.Map.CellContaining(order.Target.CenterPosition);
				OrderHarvestAt(self, cell, order.Queued);
			}
			else if (order.OrderString == "DeployTransform")
			{
				// Smart deploy: if SMIN is sitting on Ore/Gems or slightly blocked, step to the nearest valid deploy cell.
				if (!order.Queued && transforms != null && !transforms.CanDeploy() && mobile != null)
				{
					EnsureLookups(self);
					if (deployedInfo != null && deployedBi != null
						&& SlaveMinerHelper.FindBestDeployCellNearSelf(
							self.World, self, deployedInfo, deployedBi, transforms.Info.Offset,
							maxRadius: 4, mobile.Locomotor, out var deployCell))
					{
						manualHold = false;
						QueueMoveAndDeploy(self, deployCell, queued: false);
					}
				}
			}
			else if (order.OrderString == "Move" || order.OrderString == "AttackMove"
				|| order.OrderString == "Attack" || order.OrderString == "ForceAttack"
				|| order.OrderString == "Stop")
			{
				manualHold = true;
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
				pendingHarvestCell: null,
				pendingMoveCell: null,
				manualHold: false)));
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			wasKilled = true;
			if (IsTraitDisabled || self.World.Disposing)
				return;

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

			if (remainingPacked > 0 && liberator != null)
			{
				var slaveName = Info.SlaveActor;
				var originCell = self.Location;
				var pos = self.CenterPosition;
				var sound = Info.LiberationSound;

				self.World.AddFrameEndTask(w =>
				{
					if (SlaveMinerHelper.SpawnFreedSlaves(w, slaveName, originCell, liberator, remainingPacked) && !freedAny)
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
			readonly SlaveCarrier carrier;

			public string OrderID => "SlaveMinerHarvest";
			public int OrderPriority => 10;
			public bool IsQueued { get; private set; }
			public bool TargetOverridesSelection(Actor self, in Target target, List<Actor> actorsAt, CPos xy, TargetModifiers modifiers) { return true; }

			public HarvestOrderTargeter(SlaveCarrier carrier)
			{
				this.carrier = carrier;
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
					.FirstOrDefault(r => r != null && carrier.Info.Resources.Contains(r));

				if (res == null)
					return false;

				cursor = carrier.Info.HarvestCursor;
				IsQueued = modifiers.HasModifier(TargetModifiers.ForceQueue);
				return true;
			}
		}
	}
}
