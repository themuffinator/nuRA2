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
	public class EnterGarrison : Enter
	{
		Actor rememberedTargetActor;

		public EnterGarrison(Actor self, in Target target, Color targetLineColor)
			: base(self, target, targetLineColor)
		{
			if (target.Type == TargetType.Actor)
				rememberedTargetActor = target.Actor;
		}

		protected override Target RefreshTarget(Actor self, in Target target)
		{
			if (target.Type == TargetType.Actor)
			{
				rememberedTargetActor = target.Actor;
				return target;
			}

			// When another friendly unit enters an empty neutral civilian building,
			// Garrisonable claims ownership via ChangeOwner, which increments Actor.Generation
			// and invalidates the cached Target of every other approaching/entering unit.
			// Re-bind to the same building if we are still allowed to enter it.
			if (target.Type == TargetType.Invalid && rememberedTargetActor != null
				&& !rememberedTargetActor.IsDead && !rememberedTargetActor.Disposed && rememberedTargetActor.IsInWorld)
			{
				var garrisonable = rememberedTargetActor.TraitOrDefault<Garrisonable>();
				if (garrisonable != null && garrisonable.CanEnter(self))
					return Target.FromActor(rememberedTargetActor);
			}

			return target;
		}

		protected override void TickInner(Actor self, in Target target, bool targetIsDeadOrHiddenActor)
		{
			if (targetIsDeadOrHiddenActor)
				return;

			if (target.Type == TargetType.Actor)
			{
				var garrisonable = target.Actor.TraitOrDefault<Garrisonable>();
				if (garrisonable == null || !garrisonable.CanEnter(self))
					Cancel(self, true);
			}
		}

		protected override bool TryStartEnter(Actor self, Actor targetActor)
		{
			var garrisonable = targetActor.TraitOrDefault<Garrisonable>();
			if (garrisonable == null || !garrisonable.CanEnter(self))
			{
				Cancel(self, true);
				return false;
			}

			return true;
		}

		protected override void OnEnterComplete(Actor self, Actor targetActor)
		{
			self.World.AddFrameEndTask(w =>
			{
				if (self.IsDead || self.Disposed || !self.IsInWorld || targetActor.IsDead || targetActor.Disposed || !targetActor.IsInWorld)
					return;

				var garrisonable = targetActor.TraitOrDefault<Garrisonable>();
				if (garrisonable == null || !garrisonable.Enter(self))
					return;

				w.Remove(self);
			});
		}
	}
}
