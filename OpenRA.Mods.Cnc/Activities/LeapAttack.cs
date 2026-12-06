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

using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Activities;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Cnc.Activities
{
	public class LeapAttack : Activity, IActivityNotifyStanceChanged
	{
		readonly AttackLeapInfo info;
		readonly AttackLeap attack;
		readonly Mobile mobile;
		readonly bool allowMovement;
		readonly bool forceAttack;
		readonly bool persistManualLock;
		readonly Color? targetLineColor;
		readonly MoveCooldownHelper moveCooldownHelper;

		Target target;
		Target lastVisibleTarget;
		bool useLastVisibleTarget;
		WDist lastVisibleMinRange;
		WDist lastVisibleMaxRange;
		BitSet<TargetableType> lastVisibleTargetTypes;
		Player lastVisibleOwner;

		public LeapAttack(
			Actor self, in Target target, bool allowMovement, bool forceAttack, AttackLeap attack, AttackLeapInfo info,
			Color? targetLineColor = null, bool persistManualLock = false)
		{
			this.target = target;
			this.targetLineColor = targetLineColor;
			this.info = info;
			this.attack = attack;
			this.allowMovement = allowMovement;
			this.forceAttack = forceAttack;
			this.persistManualLock = persistManualLock;
			mobile = self.Trait<Mobile>();
			moveCooldownHelper = new MoveCooldownHelper(self.World, mobile);

			// The target may become hidden between the initial order request and the first tick (e.g. if queued)
			// Moving to any position (even if quite stale) is still better than immediately giving up
			if ((target.Type == TargetType.Actor && target.Actor.CanBeViewedByPlayer(self.Owner))
				|| target.Type == TargetType.FrozenActor || target.Type == TargetType.Terrain)
			{
				lastVisibleTarget = Target.FromPos(target.CenterPosition);
				lastVisibleMinRange = attack.GetMinimumRangeVersusTarget(target);
				lastVisibleMaxRange = attack.GetMaximumRangeVersusTarget(target);

				if (target.Type == TargetType.Actor)
				{
					lastVisibleOwner = target.Actor.Owner;
					lastVisibleTargetTypes = target.Actor.GetEnabledTargetTypes();
				}
				else if (target.Type == TargetType.FrozenActor)
				{
					lastVisibleOwner = target.FrozenActor.Owner;
					lastVisibleTargetTypes = target.FrozenActor.TargetTypes;
				}
			}
		}

		internal static bool IsWallCell(World world, CPos cell, BitSet<TargetableType> wallTargetTypes)
		{
			if (wallTargetTypes.IsEmpty || !world.Map.Contains(cell))
				return false;

			foreach (var actor in world.ActorMap.GetActorsAt(cell))
			{
				if (!actor.IsDead && !actor.Disposed && actor.IsInWorld && actor.GetEnabledTargetTypes().Overlaps(wallTargetTypes))
					return true;
			}

			return false;
		}

		internal static bool HasWallAlongLine(World world, WPos from, WPos to, BitSet<TargetableType> wallTargetTypes)
		{
			if (wallTargetTypes.IsEmpty)
				return false;

			var startCell = world.Map.CellContaining(from);
			var prevCell = startCell;
			var horizontalLength = (to - from).HorizontalLength;
			var steps = Math.Max(2, (horizontalLength + 255) / 256);

			for (var i = 1; i <= steps; i++)
			{
				var sample = WPos.Lerp(from, to, i, steps);
				var cell = world.Map.CellContaining(sample);
				if (cell != startCell && IsWallCell(world, cell, wallTargetTypes))
					return true;

				// Block diagonal leaps squeezing through a closed wall corner (e.g. walls at (x+1,y) and (x,y+1))
				if (cell.X != prevCell.X && cell.Y != prevCell.Y)
				{
					var cornerA = new CPos(cell.X, prevCell.Y);
					var cornerB = new CPos(prevCell.X, cell.Y);
					if (IsWallCell(world, cornerA, wallTargetTypes) && IsWallCell(world, cornerB, wallTargetTypes))
						return true;
				}

				prevCell = cell;
			}

			return false;
		}

		protected override void OnFirstRun(Actor self)
		{
			attack.IsAiming = true;
		}

		public override bool Tick(Actor self)
		{
			if (IsCanceling || attack.IsTraitDisabled)
				return true;

			target = target.Recalculate(self.Owner, out var targetIsHiddenActor);
			if (!targetIsHiddenActor && target.Type == TargetType.Actor)
			{
				lastVisibleTarget = Target.FromTargetPositions(target);
				lastVisibleMinRange = attack.GetMinimumRangeVersusTarget(target);
				lastVisibleMaxRange = attack.GetMaximumRangeVersusTarget(target);
				lastVisibleOwner = target.Actor.Owner;
				lastVisibleTargetTypes = target.Actor.GetEnabledTargetTypes();
			}

			// Target is dead (not merely hidden under fog) — stop immediately instead of looping on its corpse
			if (!targetIsHiddenActor && !target.IsValidFor(self))
				return true;

			useLastVisibleTarget = targetIsHiddenActor;

			var result = moveCooldownHelper.Tick(targetIsHiddenActor);
			if (result != null)
				return result.Value;

			// Target is hidden or dead, and we don't have a fallback position to move towards
			if (useLastVisibleTarget && !lastVisibleTarget.IsValidFor(self))
				return true;

			var pos = self.CenterPosition;
			var checkTarget = useLastVisibleTarget ? lastVisibleTarget : target;

			if (!checkTarget.IsInRange(pos, lastVisibleMaxRange)
				|| (lastVisibleMinRange > WDist.Zero && checkTarget.IsInRange(pos, lastVisibleMinRange)))
			{
				if (!allowMovement || lastVisibleMaxRange == WDist.Zero || lastVisibleMaxRange < lastVisibleMinRange)
					return true;

				moveCooldownHelper.NotifyMoveQueued();
				QueueChild(mobile.MoveWithinRange(target, lastVisibleMinRange, lastVisibleMaxRange, checkTarget.CenterPosition, Color.Red));
				return false;
			}

			// Ready to leap, but target isn't visible
			if (targetIsHiddenActor || target.Type != TargetType.Actor)
				return true;

			// Target is not valid
			if (!target.IsValidFor(self)
				|| !attack.HasValidArmamentForTarget(target, forceAttack, false, persistManualLock: persistManualLock)
				|| !attack.HasAnyValidWeapons(target))
				return true;

			// Do not leap onto impassable terrain (e.g. a swimming unit over Water)
			var destCell = target.Actor.Location;
			if (!self.World.Map.Contains(destCell) || mobile.Locomotor.MovementCostForCell(destCell) == short.MaxValue)
				return true;

			// Retail SubjectToWalls=yes: do not leap over/through blocking walls; path around if allowed
			if (info.SubjectToWalls && HasWallAlongLine(self.World, pos, target.CenterPosition, info.WallTargetTypes))
			{
				if (!allowMovement)
					return true;

				moveCooldownHelper.NotifyMoveQueued();
				QueueChild(mobile.MoveWithinRange(target, WDist.Zero, new WDist(512), checkTarget.CenterPosition, Color.Red));
				return false;
			}

			var edible = target.Actor.TraitOrDefault<EdibleByLeap>();
			if (edible == null || !edible.CanLeap(self))
				return true;

			// Wait if attack trait is paused (e.g. Chrono-frozen) or weapon is still reloading
			if (attack.IsTraitPaused || attack.Armaments.All(a => a.IsReloading))
				return false;

			// Use CenterOfSubCell with ToSubCell instead of target.Centerposition
			// to avoid continuous facing adjustments as the target moves
			var targetMobile = target.Actor.TraitOrDefault<Mobile>();
			var targetSubcell = targetMobile != null ? targetMobile.ToSubCell : SubCell.Any;

			var destination = self.World.Map.CenterOfSubCell(destCell, targetSubcell);
			var origin = self.World.Map.CenterOfSubCell(self.Location, mobile.FromSubCell);
			var delta = destination - origin;
			if (delta.HorizontalLengthSquared > 0)
			{
				var desiredFacing = delta.Yaw;
				if (mobile.Facing != desiredFacing)
				{
					QueueChild(new Turn(self, desiredFacing));
					return false;
				}
			}

			QueueChild(new Leap(target, mobile, targetMobile, info, attack, edible, lastVisibleMaxRange));

			// Re-queue the child activities to kill the target if it didn't die in one go
			return false;
		}

		protected override void OnLastRun(Actor self)
		{
			attack.IsAiming = false;
		}

		void IActivityNotifyStanceChanged.StanceChanged(Actor self, AutoTarget autoTarget, UnitStance oldStance, UnitStance newStance)
		{
			// Cancel non-forced targets when switching to a more restrictive stance if they are no longer valid for auto-targeting
			if (newStance > oldStance || forceAttack)
				return;

			// If lastVisibleTarget is invalid we could never view the target in the first place, so we just drop it here too
			if (!lastVisibleTarget.IsValidFor(self) || !autoTarget.HasValidTargetPriority(self, lastVisibleOwner, lastVisibleTargetTypes))
				target = Target.Invalid;
		}

		public override IEnumerable<TargetLineNode> TargetLineNodes(Actor self)
		{
			if (targetLineColor != null)
				yield return new TargetLineNode(useLastVisibleTarget ? lastVisibleTarget : target, targetLineColor.Value);
		}
	}
}
