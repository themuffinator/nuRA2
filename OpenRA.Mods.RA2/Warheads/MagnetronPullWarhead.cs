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

using OpenRA.GameRules;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Warheads
{
	[Desc("Magnetron telekinetic pull warhead: draws targeted enemy ground vehicles toward",
		"the Magnetron and deals fall/impact damage when dropped onto water or blocked terrain.")]
	public sealed class MagnetronPullWarhead : Warhead
	{
		[Desc("Distance in world units pulled toward the firer per hit.")]
		public readonly WDist PullStep = new(1024);

		[Desc("Minimum distance from the Magnetron at which pulling stops and crushing drop damage occurs.")]
		public readonly WDist StopDistance = WDist.FromCells(2);

		[Desc("Impact damage applied each time a lifted vehicle is slammed down.")]
		public readonly int DropDamage = 65;

		[Desc("Lethal damage applied when a pulled vehicle is dropped into impassable water.")]
		public readonly int WaterDropDamage = 2500;

		[Desc("Damage types inflicted by the telekinetic drop.")]
		public readonly BitSet<DamageType> DamageTypes = default;

		public override void DoImpact(in Target target, WarheadArgs args)
		{
			var firedBy = args.SourceActor;
			if (firedBy == null || firedBy.Disposed || target.Type != TargetType.Actor || target.Actor == null)
				return;

			var victim = target.Actor;
			if (victim.IsDead || victim.Disposed || !victim.IsInWorld || !IsValidAgainst(victim, firedBy))
				return;

			var mobile = victim.TraitOrDefault<Mobile>();
			if (mobile == null || mobile.IsImmovable)
				return;

			var world = firedBy.World;
			var delta = firedBy.CenterPosition - victim.CenterPosition;
			var horizDist = delta.HorizontalLength;

			if (horizDist <= StopDistance.Length)
			{
				victim.InflictDamage(firedBy, new Damage(DropDamage, DamageTypes));
				return;
			}

			var step = System.Math.Min(PullStep.Length, horizDist - StopDistance.Length);
			var destPos = victim.CenterPosition + new WVec(delta.X * step / horizDist, delta.Y * step / horizDist, 0);
			var destCell = world.Map.CellContaining(destPos);

			if (!world.Map.Contains(destCell))
				return;

			var terrainType = world.Map.GetTerrainInfo(destCell).Type;
			if (terrainType == "Water" && !mobile.CanEnterCell(destCell))
			{
				victim.CancelActivity();
				victim.InflictDamage(firedBy, new Damage(WaterDropDamage, DamageTypes));
				return;
			}

			if (mobile.CanEnterCell(destCell))
			{
				victim.CancelActivity();
				mobile.SetPosition(victim, destCell);
			}

			if (DropDamage > 0)
				victim.InflictDamage(firedBy, new Damage(DropDamage, DamageTypes));
		}
	}
}
