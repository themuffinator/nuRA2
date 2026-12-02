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

using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Activities
{
	public sealed class EnterGrinder : Enter
	{
		public EnterGrinder(Actor self, Target target)
			: base(self, target, Color.Yellow) { }

		protected override void TickInner(Actor self, in Target target, bool targetIsDeadOrHiddenActor)
		{
			if (targetIsDeadOrHiddenActor)
				return;

			if (target.Type == TargetType.Actor)
			{
				var grinder = target.Actor.TraitOrDefault<Grinder>();
				if (grinder == null || !grinder.CanAccept(target.Actor, self))
					Cancel(self, true);
			}
		}

		protected override bool TryStartEnter(Actor self, Actor targetActor)
		{
			var grinder = targetActor.TraitOrDefault<Grinder>();
			if (grinder == null || !grinder.CanAccept(targetActor, self))
			{
				Cancel(self, true);
				return false;
			}

			return true;
		}

		protected override void OnEnterComplete(Actor self, Actor targetActor)
		{
			if (self.IsDead || self.Disposed || targetActor.IsDead || targetActor.Disposed)
				return;

			var grinder = targetActor.TraitOrDefault<Grinder>();
			grinder?.GrindUnit(targetActor, self);
		}
	}
}
