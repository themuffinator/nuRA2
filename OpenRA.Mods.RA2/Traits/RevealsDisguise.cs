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

using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Automatically strips disguises from hostile spies entering this actor's detection range (e.g. Psychic Sensor).")]
	public class RevealsDisguiseInfo : PausableConditionalTraitInfo
	{
		[Desc("Radius within which disguised hostile spies are exposed.")]
		public readonly WDist Range = WDist.FromCells(15);

		[Desc("Interval in ticks between detection scans.")]
		public readonly int ScanInterval = 10;

		public override object Create(ActorInitializer init) { return new RevealsDisguise(this); }
	}

	public class RevealsDisguise : PausableConditionalTrait<RevealsDisguiseInfo>, ITick, ISync
	{
		[VerifySync]
		int scanTicks;

		public RevealsDisguise(RevealsDisguiseInfo info)
			: base(info) { }

		void ITick.Tick(Actor self)
		{
			if (IsTraitDisabled || IsTraitPaused || !self.IsInWorld)
				return;

			if (--scanTicks > 0)
				return;

			scanTicks = Info.ScanInterval;

			foreach (var actor in self.World.FindActorsInCircle(self.CenterPosition, Info.Range))
			{
				if (actor.IsDead || actor.Disposed || self.Owner.RelationshipWith(actor.Owner) != PlayerRelationship.Enemy)
					continue;

				var disguise = actor.TraitOrDefault<Disguise>();
				if (disguise != null && disguise.Disguised)
					disguise.DisguiseAs(null);
			}
		}
	}
}
