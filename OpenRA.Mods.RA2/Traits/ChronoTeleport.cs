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
using System.Linq;
using OpenRA.Activities;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("RA2 chrono-locomotor teleportation with unlimited explored range and distance-proportional chrono phase-in freeze.")]
	public class ChronoTeleportInfo : PausableConditionalTraitInfo, Requires<IPositionableInfo>
	{
		[Desc("Minimum distance (in cells) before a normal Move order uses chrono teleport instead of walking.")]
		public readonly int MinMoveTeleportDistance = 1;

		[Desc("Minimum phase-in freeze duration (in ticks) after teleporting (retail ChronoMinimumDelay = 16).")]
		public readonly int MinPhaseDelay = 16;

		[Desc("Maximum phase-in freeze duration (in ticks) after teleporting (0 = uncapped, matching retail RA2).")]
		public readonly int MaxPhaseDelay = 750;

		[Desc("Retail ChronoDistanceFactor (leptons per tick; 1 cell = 256 leptons, default 48 -> ~5.33 ticks/cell).")]
		public readonly int DistanceFactor = 48;

		[Desc("Range in cells within which phase-in delay stays constant at MinPhaseDelay (retail ChronoRangeMinimum = 0).")]
		public readonly int RangeMinimum = 0;

		[Desc("Condition granted during the post-teleport phase-in freeze.")]
		[GrantedConditionReference]
		public readonly string PhaseCondition = "chronodisable";

		[Desc("Sound played at origin and destination when teleporting.")]
		public readonly string TeleportSound = "ichrmova.wav";

		[Desc("Image used for warp in/out effects.")]
		public readonly string EffectImage = "chrono";

		[SequenceReference(nameof(EffectImage), allowNullImage: true)]
		public readonly string WarpInSequence = "warpin";

		[SequenceReference(nameof(EffectImage), allowNullImage: true)]
		public readonly string WarpOutSequence = "warpout";

		[PaletteReference]
		public readonly string EffectPalette = "effect";

		[CursorReference]
		public readonly string DeployCursor = "chronosphere";

		[CursorReference]
		public readonly string DeployBlockedCursor = "move-blocked";

		[CursorReference]
		public readonly string TargetCursor = "chronosphere";

		[CursorReference]
		public readonly string TargetBlockedCursor = "move-blocked";

		[VoiceReference]
		public readonly string Voice = "Move";

		public override object Create(ActorInitializer init) { return new ChronoTeleport(init.Self, this); }
	}

	public class ChronoTeleport : PausableConditionalTrait<ChronoTeleportInfo>,
		IIssueOrder, IResolveOrder, IOrderVoice, ITick, ISync, ISelectionBar
	{
		public const string TeleportOrderID = "ChronoTeleport";
		public const string DeployOrderID = "ChronoTeleportDeploy";

		readonly Actor self;
		readonly IOrderTargeter[] orders;
		TemporalErasable temporal;
		int phaseToken = Actor.InvalidConditionToken;

		[VerifySync]
		public int PhaseRemaining { get; private set; }

		[VerifySync]
		int phaseDuration;

		[VerifySync]
		bool hasPendingTeleport;

		[VerifySync]
		CPos pendingTeleportCell;

		public bool IsPhasing => PhaseRemaining > 0;
		public bool CanTeleport => !IsTraitDisabled && !IsTraitPaused && PhaseRemaining <= 0
			&& !self.AreActionsBlocked()
			&& (temporal == null || !temporal.IsFrozen);

		public ChronoTeleport(Actor self, ChronoTeleportInfo info)
			: base(info)
		{
			this.self = self;
			orders =
			[
				new ChronoTeleportOrderTargeter(info),
				new DeployOrderTargeter(DeployOrderID, 5, () => CanTeleport ? Info.DeployCursor : Info.DeployBlockedCursor)
			];
		}

		protected override void Created(Actor self)
		{
			temporal = self.TraitOrDefault<TemporalErasable>();
			base.Created(self);
		}

		public int ComputePhaseDelay(CPos from, CPos to)
		{
			// Retail TeleportLocomotionClass formula: delay = distanceLeptons / ChronoDistanceFactor, min ChronoMinimumDelay (16).
			// 1 OpenRA cell = 1024 WDist = 256 RA2 leptons.
			var dx = (long)(to.X - from.X) * 256;
			var dy = (long)(to.Y - from.Y) * 256;
			var distLeptons = (int)Math.Sqrt(dx * dx + dy * dy);
			if (Info.RangeMinimum > 0 && distLeptons < Info.RangeMinimum * 256)
				return Info.MinPhaseDelay;

			var delay = Info.DistanceFactor > 0 ? distLeptons / Info.DistanceFactor : Info.MinPhaseDelay;
			delay = Math.Max(delay, Info.MinPhaseDelay);
			return Info.MaxPhaseDelay > 0 ? Math.Min(delay, Info.MaxPhaseDelay) : delay;
		}

		public bool TryTeleportTo(Actor self, CPos destination)
		{
			if (!CanTeleport || !self.IsInWorld || self.IsDead || self.Disposed)
				return false;

			if (!self.World.Map.Contains(destination) || !self.Owner.Shroud.IsExplored(destination))
				return false;

			var pos = self.Trait<IPositionable>();
			var landing = FindBestLandingCell(self, pos, destination);
			if (landing == null || landing.Value.Cell == self.Location)
				return false;

			// Retail TeleportLocomotionClass: teleporting immediately breaks any temporal beam this unit is holding.
			TemporalErasable.ReleaseBeamsFromAttacker(self);

			var originCell = self.Location;
			var originPos = self.CenterPosition;
			var targetCell = landing.Value.Cell;
			var subCell = landing.Value.SubCell;

			var delay = ComputePhaseDelay(originCell, targetCell);

			if (!string.IsNullOrEmpty(Info.TeleportSound))
				Game.Sound.Play(SoundType.World, Info.TeleportSound, originPos);

			pos.SetPosition(self, targetCell, subCell);
			self.Generation++;

			var destPos = self.CenterPosition;

			if (!string.IsNullOrEmpty(Info.TeleportSound))
				Game.Sound.Play(SoundType.World, Info.TeleportSound, destPos);

			if (Game.Renderer != null && !string.IsNullOrEmpty(Info.EffectImage))
			{
				self.World.AddFrameEndTask(w =>
				{
					if (w.Disposing || !w.Map.Sequences.Images.Contains(Info.EffectImage))
						return;

					if (!string.IsNullOrEmpty(Info.WarpInSequence) && w.Map.Sequences.HasSequence(Info.EffectImage, Info.WarpInSequence))
						w.Add(new SpriteEffect(originPos, w, Info.EffectImage, Info.WarpInSequence, Info.EffectPalette));

					if (!string.IsNullOrEmpty(Info.WarpOutSequence) && w.Map.Sequences.HasSequence(Info.EffectImage, Info.WarpOutSequence))
						w.Add(new SpriteEffect(destPos, w, Info.EffectImage, Info.WarpOutSequence, Info.EffectPalette));
				});
			}

			StartPhaseFreeze(delay);
			return true;
		}

		void StartPhaseFreeze(int ticks)
		{
			if (ticks <= 0)
				return;

			phaseDuration = ticks;
			PhaseRemaining = ticks;

			if (phaseToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.PhaseCondition))
				phaseToken = self.GrantCondition(Info.PhaseCondition);
		}

		static (CPos Cell, SubCell SubCell)? FindBestLandingCell(Actor self, IPositionable pos, CPos destination)
		{
			if (self.World.Map.Contains(destination) && self.Owner.Shroud.IsExplored(destination) && pos.CanEnterCell(destination))
			{
				var sub = pos.GetAvailableSubCell(destination);
				if (sub != SubCell.Invalid)
					return (destination, sub);
			}

			foreach (var tile in self.World.Map.FindTilesInCircle(destination, 4))
			{
				if (self.World.Map.Contains(tile) && self.Owner.Shroud.IsExplored(tile) && pos.CanEnterCell(tile))
				{
					var sub = pos.GetAvailableSubCell(tile);
					if (sub != SubCell.Invalid)
						return (tile, sub);
				}
			}

			return null;
		}

		void ITick.Tick(Actor self)
		{
			if (IsTraitPaused || (temporal != null && temporal.IsFrozen))
				return;

			if (PhaseRemaining > 0)
			{
				PhaseRemaining--;
				if (PhaseRemaining <= 0 && phaseToken != Actor.InvalidConditionToken)
					phaseToken = self.RevokeCondition(phaseToken);
			}

			if (hasPendingTeleport)
			{
				if (self.IsIdle)
				{
					hasPendingTeleport = false;
				}
				else if (CanTeleport)
				{
					var dest = pendingTeleportCell;
					hasPendingTeleport = false;
					TryTeleportTo(self, dest);
				}
			}
		}

		protected override void TraitDisabled(Actor self)
		{
			PhaseRemaining = 0;
			hasPendingTeleport = false;
			if (phaseToken != Actor.InvalidConditionToken)
				phaseToken = self.RevokeCondition(phaseToken);
		}

		IEnumerable<IOrderTargeter> IIssueOrder.Orders => IsTraitDisabled ? [] : orders;

		Order IIssueOrder.IssueOrder(Actor self, IOrderTargeter order, in Target target, bool queued)
		{
			if (order.OrderID == DeployOrderID)
			{
				if (CanTeleport)
					self.World.OrderGenerator = new ChronoTeleportOrderGenerator(self, this);

				return new Order(order.OrderID, self, Target.Invalid, queued);
			}

			if (order.OrderID == TeleportOrderID)
				return new Order(order.OrderID, self, target, queued);

			return null;
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			if (IsTraitDisabled || IsTraitPaused)
				return;

			if (!order.Queued)
				hasPendingTeleport = false;

			if (order.Target.Type == TargetType.Invalid)
				return;

			if (order.OrderString == TeleportOrderID)
			{
				TemporalErasable.ReleaseBeamsFromAttacker(self);
				var cell = self.World.Map.Clamp(self.World.Map.CellContaining(order.Target.CenterPosition));
				if (!order.Queued)
					self.CancelActivity();

				self.QueueActivity(new ChronoTeleportActivity(this, cell));
				self.ShowTargetLines();
			}
			else if (order.OrderString == "Move")
			{
				var cell = self.World.Map.Clamp(self.World.Map.CellContaining(order.Target.CenterPosition));
				if (!self.Owner.Shroud.IsExplored(cell))
				{
					// Retail MoveToShroud=no: teleporters never walk into unexplored shroud.
					if (!order.Queued)
						self.CancelActivity();
					return;
				}

				if ((cell - self.Location).Length >= Info.MinMoveTeleportDistance
					&& FindBestLandingCell(self, self.Trait<IPositionable>(), cell) != null)
				{
					TemporalErasable.ReleaseBeamsFromAttacker(self);
					if (!order.Queued)
						self.CancelActivity();

					self.QueueActivity(new ChronoTeleportActivity(this, cell));
					self.ShowTargetLines();
				}
			}
			else if (!order.Queued && (order.OrderString == "AttackMove" || order.OrderString == "AssaultMove"))
			{
				var cell = self.World.Map.Clamp(self.World.Map.CellContaining(order.Target.CenterPosition));
				if ((cell - self.Location).Length >= Info.MinMoveTeleportDistance
					&& self.Owner.Shroud.IsExplored(cell))
				{
					var landing = FindBestLandingCell(self, self.Trait<IPositionable>(), cell);
					if (landing != null && landing.Value.Cell != self.Location)
					{
						hasPendingTeleport = true;
						pendingTeleportCell = landing.Value.Cell;
					}
				}
			}
			else if (!order.Queued && (order.OrderString == "Attack" || order.OrderString == "ForceAttack"))
			{
				var targetCell = self.World.Map.Clamp(self.World.Map.CellContaining(order.Target.CenterPosition));
				var maxRange = GetMaxAttackRange(self);
				if (maxRange > WDist.Zero && !order.Target.IsInRange(self.CenterPosition, maxRange))
				{
					var desiredRadius = Math.Max(1, maxRange.Length / 1024 - 1);
					var landing = FindNearestStandOffCell(self, targetCell, desiredRadius);
					if (landing != null && landing.Value != self.Location)
					{
						hasPendingTeleport = true;
						pendingTeleportCell = landing.Value;
					}
				}
			}
			else if (!order.Queued && (order.OrderString == "C4" || order.OrderString == "EnterTransport"))
			{
				var targetCell = self.World.Map.Clamp(self.World.Map.CellContaining(order.Target.CenterPosition));
				if ((targetCell - self.Location).Length > 2)
				{
					var landing = FindNearestAdjacentTargetCell(self, order.Target, targetCell);
					if (landing != null && landing.Value != self.Location)
					{
						hasPendingTeleport = true;
						pendingTeleportCell = landing.Value;
					}
				}
			}
		}

		static WDist GetMaxAttackRange(Actor self)
		{
			var maxRange = WDist.Zero;
			foreach (var attack in self.TraitsImplementing<AttackBase>())
			{
				if (attack.IsTraitDisabled)
					continue;

				var range = attack.GetMaximumRange();
				if (range > maxRange)
					maxRange = range;
			}

			return maxRange;
		}

		static CPos? FindNearestStandOffCell(Actor self, CPos targetCell, int maxRadius)
		{
			var pos = self.Trait<IPositionable>();
			CPos? best = null;
			var bestDistSq = int.MaxValue;

			foreach (var tile in self.World.Map.FindTilesInCircle(targetCell, Math.Clamp(maxRadius, 1, 8)))
			{
				if (!self.World.Map.Contains(tile) || !self.Owner.Shroud.IsExplored(tile) || !pos.CanEnterCell(tile))
					continue;

				if (pos.GetAvailableSubCell(tile) == SubCell.Invalid)
					continue;

				var distSq = (tile - self.Location).LengthSquared;
				if (distSq < bestDistSq)
				{
					bestDistSq = distSq;
					best = tile;
				}
			}

			return best;
		}

		static CPos? FindNearestAdjacentTargetCell(Actor self, in Target target, CPos fallbackCell)
		{
			var pos = self.Trait<IPositionable>();
			CPos? best = null;
			var bestDistSq = int.MaxValue;

			var candidates = target.Type == TargetType.Actor && target.Actor != null && !target.Actor.Disposed
				? Common.Util.AdjacentCells(self.World, target)
				: self.World.Map.FindTilesInCircle(fallbackCell, 2);

			foreach (var tile in candidates)
			{
				if (!self.World.Map.Contains(tile) || !self.Owner.Shroud.IsExplored(tile) || !pos.CanEnterCell(tile))
					continue;

				if (pos.GetAvailableSubCell(tile) == SubCell.Invalid)
					continue;

				var distSq = (tile - self.Location).LengthSquared;
				if (distSq < bestDistSq)
				{
					bestDistSq = distSq;
					best = tile;
				}
			}

			return best ?? FindNearestStandOffCell(self, fallbackCell, 3);
		}

		string IOrderVoice.VoicePhraseForOrder(Actor self, Order order)
		{
			return order.OrderString == TeleportOrderID ? Info.Voice : null;
		}

		float ISelectionBar.GetValue()
		{
			if (PhaseRemaining <= 0 || phaseDuration <= 0)
				return 0f;

			return (float)PhaseRemaining / phaseDuration;
		}

		Color ISelectionBar.GetColor() { return Color.White; }
		bool ISelectionBar.DisplayWhenEmpty => false;

		sealed class ChronoTeleportActivity : Activity
		{
			readonly ChronoTeleport chrono;
			readonly CPos destination;

			public ChronoTeleportActivity(ChronoTeleport chrono, CPos destination)
			{
				this.chrono = chrono;
				this.destination = destination;
			}

			public override bool Tick(Actor self)
			{
				if (IsCanceling || self.IsDead || self.Disposed || chrono.IsTraitDisabled)
					return true;

				if (!chrono.CanTeleport)
					return false;

				chrono.TryTeleportTo(self, destination);
				return true;
			}
		}

		sealed class ChronoTeleportOrderTargeter : IOrderTargeter
		{
			readonly ChronoTeleportInfo info;

			public ChronoTeleportOrderTargeter(ChronoTeleportInfo info)
			{
				this.info = info;
			}

			public string OrderID => TeleportOrderID;
			public int OrderPriority => 5;
			public bool IsQueued { get; private set; }
			public bool TargetOverridesSelection(Actor self, in Target target, List<Actor> actorsAt, CPos xy, TargetModifiers modifiers) { return true; }

			public bool CanTarget(Actor self, in Target target, ref TargetModifiers modifiers, ref string cursor)
			{
				if (modifiers.HasModifier(TargetModifiers.ForceAttack))
					return false;

				var isForceMove = modifiers.HasModifier(TargetModifiers.ForceMove);
				if (!isForceMove && target.Type != TargetType.Terrain)
					return false;

				var xy = self.World.Map.CellContaining(target.CenterPosition);
				IsQueued = modifiers.HasModifier(TargetModifiers.ForceQueue);

				if (self.IsInWorld && self.Owner.Shroud.IsExplored(xy)
					&& (xy - self.Location).Length >= info.MinMoveTeleportDistance
					&& self.Trait<IPositionable>().CanEnterCell(xy))
				{
					cursor = info.TargetCursor;
					return true;
				}

				return false;
			}
		}

		sealed class ChronoTeleportOrderGenerator : UnitOrderGenerator
		{
			readonly Actor self;
			readonly ChronoTeleport chrono;

			protected override MouseActionType ActionType => MouseActionType.ConfirmOrder;
			public override bool ClearSelectionOnLeftClick => false;

			public ChronoTeleportOrderGenerator(Actor self, ChronoTeleport chrono)
				: base(self.World)
			{
				this.self = self;
				this.chrono = chrono;
			}

			protected override IEnumerable<Order> OrderInner(World world, CPos cell, int2 worldPixel, MouseInput mi)
			{
				if (self.IsInWorld && self.Location != cell && chrono.CanTeleport && self.Owner.Shroud.IsExplored(cell))
				{
					world.CancelInputMode();
					yield return new Order(TeleportOrderID, self, Target.FromCell(world, cell), mi.Modifiers.HasModifier(Modifiers.Shift));
				}
			}

			public override void SelectionChanged(World world, IEnumerable<Actor> selected)
			{
				if (!selected.Contains(self))
					world.CancelInputMode();
			}

			public override void Tick(World world)
			{
				if (!self.IsInWorld || self.IsDead || self.Disposed || chrono.IsTraitDisabled || chrono.IsTraitPaused)
					world.CancelInputMode();
			}

			public override IEnumerable<IRenderable> Render(WorldRenderer wr, World world) { yield break; }
			public override IEnumerable<IRenderable> RenderAboveShroud(WorldRenderer wr, World world) { yield break; }
			public override IEnumerable<IRenderable> RenderAnnotations(WorldRenderer wr, World world) { yield break; }

			public override string GetCursor(World world, CPos cell, int2 worldPixel, MouseInput mi)
			{
				if (self.IsInWorld && self.Location != cell && chrono.CanTeleport && self.Owner.Shroud.IsExplored(cell))
					return chrono.Info.TargetCursor;

				return chrono.Info.TargetBlockedCursor;
			}
		}
	}
}
