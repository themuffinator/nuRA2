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

using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.Render
{
	[Desc("Switches the structure's WithSpriteBody to its fortified garrison sequence while garrisoned.")]
	public class WithGarrisonAnimationInfo : ConditionalTraitInfo, Requires<WithSpriteBodyInfo>
	{
		[SequenceReference]
		[Desc("Sequence played while this trait is enabled (typically while garrisoned).")]
		public readonly string Sequence = "garrison";

		[Desc("Which WithSpriteBody instance to animate.")]
		public readonly string Body = "body";

		public override object Create(ActorInitializer init) { return new WithGarrisonAnimation(init.Self, this); }
	}

	public class WithGarrisonAnimation : ConditionalTrait<WithGarrisonAnimationInfo>, INotifyDamageStateChanged
	{
		readonly WithSpriteBody wsb;

		public WithGarrisonAnimation(Actor self, WithGarrisonAnimationInfo info)
			: base(info)
		{
			wsb = self.TraitsImplementing<WithSpriteBody>().Single(w => w.Info.Name == info.Body);
		}

		void ApplyGarrisonSequence(Actor self)
		{
			if (string.IsNullOrEmpty(Info.Sequence))
				return;

			var seq = wsb.NormalizeSequence(self, Info.Sequence);
			if (wsb.DefaultAnimation.HasSequence(seq))
				wsb.PlayCustomAnimationRepeating(self, seq);
			else if (wsb.DefaultAnimation.HasSequence(Info.Sequence))
				wsb.PlayCustomAnimationRepeating(self, Info.Sequence);
		}

		protected override void TraitEnabled(Actor self)
		{
			ApplyGarrisonSequence(self);
		}

		protected override void TraitDisabled(Actor self)
		{
			wsb.CancelCustomAnimation(self);
		}

		void INotifyDamageStateChanged.DamageStateChanged(Actor self, AttackInfo e)
		{
			if (!IsTraitDisabled)
				ApplyGarrisonSequence(self);
		}
	}
}
