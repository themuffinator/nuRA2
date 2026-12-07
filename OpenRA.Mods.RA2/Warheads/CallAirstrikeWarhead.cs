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
using System.Collections.Immutable;
using OpenRA.GameRules;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Warheads
{
	[Desc("Summons a flight of airstrike aircraft (Boris MiG airstrike) from the map edge to bomb the designated target.")]
	public sealed class CallAirstrikeWarhead : Warhead
	{
		[ActorReference]
		[Desc("Aircraft actor type spawned to perform the airstrike.")]
		public readonly string UnitType = "bpln";

		[Desc("Number of aircraft summoned per strike.")]
		public readonly int SquadSize = 2;

		[Desc("Spacing between wingmen in the strike squad.")]
		public readonly WVec SquadOffset = new(-1536, 1536, 0);

		[Desc("Distance past the map edge where the aircraft spawn and exit.")]
		public readonly WDist Cordon = WDist.FromCells(5);

		[Desc("Optional global voice/sound clip played to the airstrike owner when the squad is summoned.")]
		public readonly ImmutableArray<string> LaunchSounds = [];

		public override void DoImpact(in Target target, WarheadArgs args)
		{
			var firedBy = args.SourceActor;
			if (firedBy == null || firedBy.Disposed || target.Type == TargetType.Invalid)
				return;

			if ((target.Type == TargetType.Actor && !IsValidAgainst(target.Actor, firedBy))
				|| (target.Type == TargetType.FrozenActor && !IsValidAgainst(target.FrozenActor, firedBy)))
				return;

			var world = firedBy.World;
			var controller = firedBy.TraitOrDefault<AirstrikeController>();
			if (controller != null)
			{
				var targetActor = ResolveTargetActor(world, firedBy, target);
				if (targetActor != null)
				{
					controller.StartOrRetargetMission(firedBy, targetActor, this);
					return;
				}
			}

			var actorName = UnitType.ToLowerInvariant();
			if (!world.Map.Rules.Actors.TryGetValue(actorName, out var planeRules))
				return;

			var targetPos = target.CenterPosition;
			var aircraftInfo = planeRules.TraitInfoOrDefault<AircraftInfo>();
			var altitude = aircraftInfo?.CruiseAltitude.Length ?? 2048;

			var facing = new WAngle(world.SharedRandom.Next(1024));
			var attackRotation = WRot.FromYaw(facing);
			var delta = new WVec(0, -1024, 0).Rotate(attackRotation);
			var flyTarget = targetPos + new WVec(0, 0, altitude);
			var startEdge = flyTarget - (world.Map.DistanceToEdge(flyTarget, -delta) + Cordon).Length * delta / 1024;
			var finishEdge = flyTarget + (world.Map.DistanceToEdge(flyTarget, delta) + Cordon).Length * delta / 1024;

			var owner = firedBy.Owner;
			if (LaunchSounds.Length > 0)
			{
				var sound = LaunchSounds[Game.CosmeticRandom.Next(LaunchSounds.Length)];
				Game.Sound.PlayToPlayer(SoundType.UI, owner, sound);
			}

			world.AddFrameEndTask(w =>
			{
				if (w.Disposing)
					return;

				for (var i = -SquadSize / 2; i <= SquadSize / 2; i++)
				{
					if (i == 0 && (SquadSize & 1) == 0)
						continue;

					var spawnOffset = new WVec(i * SquadOffset.Y, -Math.Abs(i) * SquadOffset.X, 0).Rotate(attackRotation);

					var plane = w.CreateActor(actorName,
					[
						new CenterPositionInit(startEdge + spawnOffset),
						new OwnerInit(owner),
						new FacingInit(facing),
					]);

					plane.TraitOrDefault<AirstrikeExperienceForwarder>()?.SetCaller(firedBy);

					var bomber = plane.TraitOrDefault<AttackBomber>();
					bomber?.SetTarget(flyTarget);

					plane.QueueActivity(new Fly(plane, Target.FromPos(flyTarget + spawnOffset)));
					plane.QueueActivity(new Fly(plane, Target.FromPos(finishEdge + spawnOffset)));
					plane.QueueActivity(new RemoveSelf());
				}
			});
		}

		Actor ResolveTargetActor(World world, Actor firedBy, in Target target)
		{
			if (target.Type == TargetType.Actor && !target.Actor.IsDead && !target.Actor.Disposed)
				return target.Actor;

			// LaserZap impacts with Target.FromPos(...) (TargetType.Terrain), so recover the locked actor
			// from the caller's active Attack activity first, then from actors occupying the impact cell.
			if (firedBy.CurrentActivity != null)
			{
				foreach (var act in firedBy.CurrentActivity.ActivitiesImplementing<Attack>())
				{
					if (act.CurrentTarget.Type == TargetType.Actor
						&& !act.CurrentTarget.Actor.IsDead
						&& !act.CurrentTarget.Actor.Disposed
						&& IsValidAgainst(act.CurrentTarget.Actor, firedBy))
						return act.CurrentTarget.Actor;
				}
			}

			var impactCell = world.Map.CellContaining(target.CenterPosition);
			foreach (var candidate in world.ActorMap.GetActorsAt(impactCell))
			{
				if (!candidate.IsDead && !candidate.Disposed && IsValidAgainst(candidate, firedBy))
					return candidate;
			}

			return null;
		}
	}
}
