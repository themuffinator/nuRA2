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
using OpenRA.Mods.Common.Warheads;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Warheads
{
	[Desc("Spawns a hazard actor (such as a Virus poison cloud) when the hit target is killed by this weapon.")]
	public sealed class SpawnActorOnKillWarhead : Warhead
	{
		[ActorReference]
		[FieldLoader.Require]
		[Desc("Actor type spawned at the victim's cell when the victim is killed.")]
		public readonly string Actor = null;

		[Desc("Spawn only if the victim is dead after prior damage warheads in the same weapon execute.")]
		public readonly bool OnlyOnKill = true;

		public override void DoImpact(in Target target, WarheadArgs args)
		{
			var firedBy = args.SourceActor;
			var victim = target.Actor;
			if (firedBy == null || firedBy.Disposed || victim == null || victim.Disposed)
				return;

			if (!AffectsParent && victim == firedBy)
				return;

			if (OnlyOnKill && !victim.IsDead)
				return;

			if (!ValidRelationships.HasRelationship(firedBy.Owner.RelationshipWith(victim.Owner)))
				return;

			if (!victim.IsDead && !IsValidAgainst(victim, firedBy))
				return;

			if (victim.IsDead)
			{
				var staticTypes = victim.GetAllTargetTypes();
				if ((!ValidTargets.IsEmpty && !ValidTargets.Overlaps(staticTypes)) || InvalidTargets.Overlaps(staticTypes))
					return;
			}

			var world = firedBy.World;
			var actorName = Actor.ToLowerInvariant();
			if (!world.Map.Rules.Actors.ContainsKey(actorName))
				return;

			var cell = world.Map.CellContaining(victim.CenterPosition);
			var owner = firedBy.Owner;
			world.AddFrameEndTask(w =>
			{
				if (w.Disposing || !w.Map.Contains(cell))
					return;

				w.CreateActor(actorName,
				[
					new LocationInit(cell),
					new OwnerInit(owner),
				]);
			});
		}
	}
}
