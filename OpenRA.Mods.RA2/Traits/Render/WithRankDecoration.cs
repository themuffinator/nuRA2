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

using OpenRA.Mods.Common.Traits.Render;

namespace OpenRA.Mods.RA2.Traits.Render
{
	[Desc("Displays a veteran or elite rank chevron visible to all viewers while hiding it from non-allies when the actor is cloaked, submerged, or disguised.")]
	public class WithRankDecorationInfo : WithDecorationInfo
	{
		public override object Create(ActorInitializer init) { return new WithRankDecoration(init.Self, this); }
	}

	public class WithRankDecoration : WithDecoration
	{
		Mirage mirage;

		public WithRankDecoration(Actor self, WithRankDecorationInfo info)
			: base(self, info) { }

		protected override void Created(Actor self)
		{
			mirage = self.TraitOrDefault<Mirage>();
			base.Created(self);
		}

		public static bool CanViewerSeeRank(Actor self, Player viewer, Mirage mirage)
		{
			if (viewer != null && !self.Owner.IsAlliedWith(viewer))
			{
				if (!self.CanBeViewedByPlayer(viewer))
					return false;

				if (mirage != null && mirage.IsVisuallyMiraged)
					return false;
			}

			return true;
		}

		protected override bool ShouldRender(Actor self)
		{
			if (!base.ShouldRender(self))
				return false;

			return CanViewerSeeRank(self, self.World.RenderPlayer, mirage);
		}
	}
}
