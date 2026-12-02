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

using System;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Traits;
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
			if (firedBy == null || firedBy.Disposed || !firedBy.IsInWorld)
				return;

			// LaserZap impacts with Target.FromPos(...) (Terrain); fall back to args.WeaponTarget to recover the targeted actor.
			var victim = target.Type == TargetType.Actor
				? target.Actor
				: (args.WeaponTarget.Type == TargetType.Actor ? args.WeaponTarget.Actor : null);
			if (victim == null || victim.IsDead || victim.Disposed || !victim.IsInWorld || !IsValidAgainst(victim, firedBy))
				return;

			if (target.Type == TargetType.Terrain && (victim.CenterPosition - target.CenterPosition).HorizontalLengthSquared > 2048L * 2048L)
				return;

			var temporal = victim.TraitOrDefault<TemporalErasable>();
			if (temporal != null && temporal.IsFrozen)
				return;

			var probe = new Damage(1, DamageTypes);
			foreach (var mod in victim.TraitsImplementing<IDamageModifier>())
				if (mod.GetDamageModifier(firedBy, probe) <= 0)
					return;

			var mobile = victim.TraitOrDefault<Mobile>();
			if (mobile == null || mobile.IsImmovable || mobile.IsTraitDisabled || mobile.IsTraitPaused)
				return;

			var world = firedBy.World;
			var delta = firedBy.CenterPosition - victim.CenterPosition;
			var horizDist = delta.HorizontalLength;

			if (horizDist <= StopDistance.Length)
			{
				if (DropDamage > 0)
					victim.InflictDamage(firedBy, new Damage(DropDamage, DamageTypes));
				return;
			}

			var step = Math.Min(PullStep.Length, horizDist - StopDistance.Length);
			var destPos = victim.CenterPosition + new WVec((int)((long)delta.X * step / horizDist), (int)((long)delta.Y * step / horizDist), 0);
			var destCell = world.Map.CellContaining(destPos);

			if (!world.Map.Contains(destCell))
				return;

			// Preserve elevated-bridge layer if the destination tile supports a custom movement layer passable by this unit
			if (victim.Location.Layer != 0)
			{
				var layeredCell = new CPos(destCell.X, destCell.Y, victim.Location.Layer);
				if (mobile.CanEnterCell(layeredCell, check: BlockedByActor.None))
					destCell = layeredCell;
			}

			var terrainType = world.Map.GetTerrainInfo(destCell).Type;
			if (destCell.Layer == 0 && terrainType == "Water" && !mobile.CanEnterCell(destCell, check: BlockedByActor.None))
			{
				victim.CancelActivity();
				victim.InflictDamage(firedBy, new Damage(WaterDropDamage, DamageTypes));
				return;
			}

			if (mobile.CanEnterCell(destCell))
			{
				victim.CancelActivity();
				var targetCell = destCell;
				world.AddFrameEndTask(w =>
				{
					if (w.Disposing || victim.IsDead || victim.Disposed || !victim.IsInWorld)
						return;

					if (mobile.IsImmovable || mobile.IsTraitDisabled || mobile.IsTraitPaused)
						return;

					if (mobile.CanEnterCell(targetCell))
					{
						mobile.SetPosition(victim, targetCell);
						victim.Generation++;
					}
				});
			}

			if (DropDamage > 0)
				victim.InflictDamage(firedBy, new Damage(DropDamage, DamageTypes));
		}
	}
}
