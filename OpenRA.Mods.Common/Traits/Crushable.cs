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

using System.Linq;
using OpenRA.Mods.Common.Activities;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[Desc("This actor is crushable.")]
	sealed class CrushableInfo : ConditionalTraitInfo
	{
		[Desc("Sound to play when being crushed.")]
		public readonly string CrushSound = null;
		[Desc("Which crush classes does this actor belong to.")]
		public readonly BitSet<CrushClass> CrushClasses = new("infantry");
		[Desc("Probability of mobile actors noticing and evading a crush attempt.")]
		public readonly int WarnProbability = 75;
		[Desc("Will friendly units just crush me instead of pathing around.")]
		public readonly bool CrushedByFriendlies = false;

		public override object Create(ActorInitializer init) { return new Crushable(init.Self, this); }
	}

	sealed class Crushable : ConditionalTrait<CrushableInfo>, ICrushable, INotifyCrushed
	{
		readonly Actor self;

		public Crushable(Actor self, CrushableInfo info)
			: base(info)
		{
			this.self = self;
		}

		void INotifyCrushed.WarnCrush(Actor self, Actor crusher, BitSet<CrushClass> crushClasses)
		{
			if (!CrushableInner(crushClasses, crusher))
				return;

			var mobile = self.TraitOrDefault<Mobile>();
			if (mobile != null && Info.WarnProbability > 0 && self.World.SharedRandom.Next(100) < Info.WarnProbability)
			{
				if (self.CurrentActivity != null && self.CurrentActivity.ActivitiesImplementing<Nudge>(false).Any())
					return;

				var activeMoveDest = self.CurrentActivity is Move activeMove && !activeMove.IsCanceling ? activeMove.GetDestination() : null;
				var queuedActivities = self.CurrentActivity?.NextActivity;
				var nudge = new Nudge(crusher);
				self.QueueActivity(false, nudge);

				if (activeMoveDest.HasValue)
					nudge.Queue(mobile.MoveTo(activeMoveDest.Value, 0));

				if (queuedActivities != null)
					nudge.Queue(queuedActivities);
			}
		}

		void INotifyCrushed.OnCrush(Actor self, Actor crusher, BitSet<CrushClass> crushClasses)
		{
			if (!CrushableInner(crushClasses, crusher))
				return;

			Game.Sound.Play(SoundType.World, Info.CrushSound, crusher.CenterPosition);

			var crusherMobile = crusher.TraitOrDefault<Mobile>();
			self.Kill(crusher, crusherMobile != null ? crusherMobile.Info.LocomotorInfo.CrushDamageTypes : default);
		}

		bool ICrushable.CrushableBy(Actor self, Actor crusher, BitSet<CrushClass> crushClasses)
		{
			return CrushableInner(crushClasses, crusher);
		}

		LongBitSet<PlayerBitMask> ICrushable.CrushableBy(Actor self, BitSet<CrushClass> crushClasses)
		{
			if (IsTraitDisabled || !Info.CrushClasses.Overlaps(crushClasses))
				return self.World.NoPlayersMask;

			if (Info.CrushedByFriendlies)
				return self.World.AllPlayersMask;

			var mask = self.World.AllPlayersMask.Except(self.Owner.AlliedPlayersMask);
			if (self.EffectiveOwner != null && self.EffectiveOwner.Disguised && self.EffectiveOwner.Owner != null)
				mask = mask.Except(self.EffectiveOwner.Owner.AlliedPlayersMask);

			return mask;
		}

		bool CrushableInner(BitSet<CrushClass> crushClasses, Actor crusher)
		{
			if (IsTraitDisabled)
				return false;

			if (!Info.CrushedByFriendlies && (crusher == null || self.AppearsFriendlyTo(crusher)))
				return false;

			return Info.CrushClasses.Overlaps(crushClasses);
		}

		protected override void TraitEnabled(Actor self)
		{
			if (self.IsInWorld && self.OccupiesSpace != null)
				self.World.ActorMap.UpdateOccupiedCells(self.OccupiesSpace);
		}

		protected override void TraitDisabled(Actor self)
		{
			if (self.IsInWorld && self.OccupiesSpace != null)
				self.World.ActorMap.UpdateOccupiedCells(self.OccupiesSpace);
		}
	}
}
