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

namespace OpenRA.Mods.Common.Traits
{
	[Desc("Applies a flat additive range bonus to weapons fired by this actor.")]
	public class RangeBonusInfo : ConditionalTraitInfo, IRangeBonusInfo
	{
		[FieldLoader.Require]
		[Desc("Flat range bonus to add to weapons fired by this actor.")]
		public readonly WDist Bonus = WDist.Zero;

		public override object Create(ActorInitializer init) { return new RangeBonus(this); }

		WDist IRangeBonusInfo.GetRangeBonusDefault() { return EnabledByDefault ? Bonus : WDist.Zero; }
	}

	public class RangeBonus : ConditionalTrait<RangeBonusInfo>, IRangeBonus
	{
		public RangeBonus(RangeBonusInfo info)
			: base(info) { }

		WDist IRangeBonus.GetRangeBonus() { return IsTraitDisabled ? WDist.Zero : Info.Bonus; }
	}
}
