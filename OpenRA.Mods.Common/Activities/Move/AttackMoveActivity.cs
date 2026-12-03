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
using OpenRA.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Activities
{
	public class AttackMoveActivity : Activity
	{
		readonly Func<Activity> getMove;
		readonly bool isAssaultMove;
		readonly AutoTarget autoTarget;
		readonly AttackMove attackMove;
		readonly Mobile mobile;

		bool runningMoveActivity = false;
		int token = Actor.InvalidConditionToken;
		Target target = Target.Invalid;
		CPos? lastScanCell;

		public AttackMoveActivity(Actor self, Func<Activity> getMove, bool assaultMoving = false)
		{
			this.getMove = getMove;
			autoTarget = self.TraitOrDefault<AutoTarget>();
			attackMove = self.TraitOrDefault<AttackMove>();
			mobile = self.TraitOrDefault<Mobile>();
			isAssaultMove = assaultMoving;
			ChildHasPriority = false;
		}

		protected override void OnFirstRun(Actor self)
		{
			if (attackMove == null || autoTarget == null)
			{
				QueueChild(getMove());
				return;
			}

			if (isAssaultMove)
				token = self.GrantCondition(attackMove.Info.AssaultMoveCondition);
			else
				token = self.GrantCondition(attackMove.Info.AttackMoveCondition);
		}

		public override bool Tick(Actor self)
		{
			if (IsCanceling || attackMove == null || autoTarget == null)
				return TickChild(self);

			// We are currently not attacking, so scan for new targets.
			if (ChildActivity == null || runningMoveActivity)
			{
				// Defer scanning while on a transit-only cell (e.g. factory exit) so we never stall production.
				if (mobile == null || mobile.CanStayInCell(self.Location))
				{
					// Scan immediately when entering a new cell or after an attack completes to avoid over-travel into enemy fire.
					var enteredNewCell = lastScanCell != self.Location;
					lastScanCell = self.Location;
					var allowMove = autoTarget.AllowMove || (autoTarget.CanMove && autoTarget.Stance >= UnitStance.Defend);
					target = autoTarget.ScanForTarget(self, allowMove, true, !runningMoveActivity || enteredNewCell);

					// Cancel the current move activity and queue attack activities if we find a new target.
					if (target.Type != TargetType.Invalid)
					{
						runningMoveActivity = false;
						ChildActivity?.Cancel(self);

						foreach (var ab in autoTarget.ActiveAttackBases)
							if (ab.HasValidArmamentForTarget(target, false, false))
								QueueChild(ab.GetAttackActivity(self, AttackSource.AttackMove, target, allowMove, false));
					}
				}

				// Continue with the move activity (or queue a new one) when there are no targets.
				if (ChildActivity == null)
				{
					runningMoveActivity = true;
					QueueChild(getMove());
				}
			}

			// If the move activity finished, we have reached our destination and there are no more enemies on our path.
			return TickChild(self) && runningMoveActivity;
		}

		protected override void OnLastRun(Actor self)
		{
			if (token != Actor.InvalidConditionToken)
				token = self.RevokeCondition(token);
		}

		public override IEnumerable<Target> GetTargets(Actor self)
		{
			if (ChildActivity != null)
				return ChildActivity.GetTargets(self);

			return Target.None;
		}

		Activity cachedTargetLineMove;

		public override IEnumerable<TargetLineNode> TargetLineNodes(Actor self)
		{
			if (runningMoveActivity && ChildActivity != null)
			{
				foreach (var n in ChildActivity.TargetLineNodes(self))
					yield return n;

				yield break;
			}

			cachedTargetLineMove ??= getMove();
			foreach (var n in cachedTargetLineMove.TargetLineNodes(self))
				yield return n;
		}
	}
}
