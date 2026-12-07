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
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Activities;
using OpenRA.Mods.RA2.Warheads;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Retail Yuri's Revenge Boris AirstrikeClass controller: manages a single active MiG flight, " +
		"recharge timer, continuous oscillating laser beam, target building tint, live retargeting, and mission abort.")]
	public sealed class AirstrikeControllerInfo : ConditionalTraitInfo
	{
		[ActorReference]
		[Desc("Aircraft actor type spawned to perform the airstrike.")]
		public readonly string UnitType = "bpln";

		[Desc("Number of aircraft summoned per strike at normal/veteran rank (retail AirstrikeTeam=2).")]
		public readonly int SquadSize = 2;

		[Desc("Number of aircraft summoned per strike at elite rank (retail EliteAirstrikeTeam=4).")]
		public readonly int EliteSquadSize = 4;

		[Desc("Condition checked to determine elite airstrike count and recharge delay.")]
		public readonly string EliteCondition = "rank-elite";

		[Desc("Recharge delay in ticks after an airstrike flight finishes (retail AirstrikeRechargeTime=100).")]
		public readonly int RechargeDelay = 100;

		[Desc("Elite recharge delay in ticks after an airstrike flight finishes (retail EliteAirstrikeRechargeTime=50).")]
		public readonly int EliteRechargeDelay = 50;

		[Desc("Spacing between wingmen in the strike squad.")]
		public readonly WVec SquadOffset = new(-1536, 1536, 0);

		[Desc("Distance past the map edge where the aircraft spawn and exit.")]
		public readonly WDist Cordon = WDist.FromCells(5);

		[Desc("Maximum distance from caller to target before the laser lock breaks.")]
		public readonly WDist MaxLockRange = WDist.FromCells(13);

		[Desc("Distance from target at which MiGs play their attack voice (MIGAttackVoice).")]
		public readonly WDist ApproachVoiceRange = WDist.FromCells(10);

		[Desc("Maximum angle offset from target for MiGs to fire missiles.")]
		public readonly WAngle FiringArcTolerance = new(160);

		[GrantedConditionReference]
		[Desc("Condition granted on the calling actor while actively designating a structure.")]
		public readonly string DesignatingCondition = "airstrike-designating";

		[Desc("ExternalCondition name granted on the designated target structure to drive the pulsing red airstrike tint.")]
		public readonly string TargetCondition = "airstrike-target";

		[Desc("Local offset from the calling actor where the laser designator beam starts.")]
		public readonly WVec BeamStartOffset = new(128, 0, 512);

		[Desc("Width of the targeting laser beam.")]
		public readonly WDist BeamWidth = new(40);

		[Desc("Fallback laser beam color when UsePlayerColor is false.")]
		public readonly Color BeamColor = Color.FromArgb(255, 255, 48, 48);

		[Desc("Use the calling player's house color for the targeting laser beam (retail Flare IsHouseColor=true).")]
		public readonly bool UsePlayerColor = true;

		[Desc("ZOffset for the targeting laser beam renderable.")]
		public readonly int BeamZOffset = 2047;

		[Desc("Global voice clips played to the airstrike owner when MiGs are dispatched (retail AirstrikeAttackVoice=MIGMove).")]
		public readonly ImmutableArray<string> LaunchSounds = ["vmigmoa.wav", "vmigmob.wav"];

		[Desc("Voice clips played to the owner when MiGs close in to attack (retail MIGAttackVoice).")]
		public readonly ImmutableArray<string> AttackVoiceSounds = ["vmigata.wav", "vmigatb.wav"];

		[Desc("Voice clips played to the owner when an airstrike is aborted mid-flight (retail AirstrikeAbortSound=MIGMissionAborted).")]
		public readonly ImmutableArray<string> AbortSounds = ["vmigdib.wav"];

		public override object Create(ActorInitializer init) { return new AirstrikeController(init.Self, this); }
	}

	public sealed class AirstrikeController : ConditionalTrait<AirstrikeControllerInfo>,
		ITick, ISync, IRenderAboveShroud, INotifyKilled, INotifyActorDisposing, INotifyOwnerChanged, INotifyEnteredCargo
	{
		readonly Actor self;
		readonly List<Actor> activeMigs = [];
		readonly IFacing facing;
		readonly BodyOrientation body;
		readonly List<IRenderable> beamRenderables = [];

		int targetConditionToken = Actor.InvalidConditionToken;
		int designatingToken = Actor.InvalidConditionToken;

		[VerifySync]
		public int RechargeRemaining { get; private set; }

		[VerifySync]
		public bool IsMissionActive { get; private set; }

		[VerifySync]
		bool waitingForSpawn;

		[VerifySync]
		bool attackVoicePlayed;

		[VerifySync]
		WPos lockStartPos;

		[VerifySync]
		bool lockHadAttackActivity;

		[VerifySync]
		int lockStartTick;

		public bool IsDesignating => CurrentTarget != null && !CurrentTarget.IsDead && !CurrentTarget.Disposed;
		public Actor CurrentTarget { get; private set; }
		public int ActiveMigCount => activeMigs.Count;

		public AirstrikeController(Actor self, AirstrikeControllerInfo info)
			: base(info)
		{
			this.self = self;
			facing = self.TraitOrDefault<IFacing>();
			body = self.TraitOrDefault<BodyOrientation>();
		}

		static bool IsElite(Actor actor)
		{
			if (actor == null || actor.IsDead || actor.Disposed)
				return false;

			var gainsExp = actor.TraitOrDefault<GainsExperience>();
			return gainsExp != null && gainsExp.Level >= 2;
		}

		public void StartOrRetargetMission(Actor caller, Actor targetActor, CallAirstrikeWarhead warheadOverride = null)
		{
			if (IsTraitDisabled || caller == null || caller.IsDead || caller.Disposed || !caller.IsInWorld)
				return;

			if (targetActor == null || targetActor.IsDead || targetActor.Disposed || !targetActor.IsInWorld)
				return;

			// Retail AirstrikeClass::StartMission (0x41D830):
			// If a flight is already active, never spawn duplicate MiGs; only retarget unfired MiGs if target changed.
			if (IsMissionActive || waitingForSpawn)
			{
				if (targetActor == CurrentTarget)
					return;

				RetargetActiveMission(caller, targetActor);
				return;
			}

			// If recharging between flights, hold the laser lock on the building until recharge reaches zero.
			if (RechargeRemaining > 0)
			{
				SetTargetLock(caller, targetActor);
				return;
			}

			LaunchFlight(caller, targetActor, warheadOverride);
		}

		void RetargetActiveMission(Actor caller, Actor newTarget)
		{
			var anyUnfired = waitingForSpawn;
			for (var i = 0; i < activeMigs.Count; i++)
			{
				var mig = activeMigs[i];
				if (mig.IsDead || mig.Disposed)
					continue;

				if (mig.CurrentActivity is AirstrikeRun run && !run.HasFired && !run.IsAborted)
				{
					anyUnfired = true;
					run.Retarget(mig, newTarget);
				}
			}

			if (!anyUnfired)
				return;

			SetTargetLock(caller, newTarget);
		}

		void LaunchFlight(Actor caller, Actor targetActor, CallAirstrikeWarhead warheadOverride)
		{
			var world = caller.World;
			var unitType = (warheadOverride?.UnitType ?? Info.UnitType).ToLowerInvariant();
			if (!world.Map.Rules.Actors.TryGetValue(unitType, out var planeRules))
				return;

			var squadSize = warheadOverride != null
				? warheadOverride.SquadSize
				: (IsElite(caller) ? Info.EliteSquadSize : Info.SquadSize);

			var squadOffset = warheadOverride?.SquadOffset ?? Info.SquadOffset;
			var cordon = warheadOverride?.Cordon ?? Info.Cordon;
			var launchSounds = warheadOverride != null && warheadOverride.LaunchSounds.Length > 0
				? warheadOverride.LaunchSounds
				: Info.LaunchSounds;

			var targetPos = targetActor.CenterPosition;
			var aircraftInfo = planeRules.TraitInfoOrDefault<AircraftInfo>();
			var altitude = aircraftInfo?.CruiseAltitude.Length ?? 3840;

			var approachFacing = new WAngle(world.SharedRandom.Next(1024));
			var attackRotation = WRot.FromYaw(approachFacing);
			var delta = new WVec(0, -1024, 0).Rotate(attackRotation);
			var flyTarget = new WPos(targetPos.X, targetPos.Y, altitude);
			var startEdge = flyTarget - (world.Map.DistanceToEdge(flyTarget, -delta) + cordon).Length * delta / 1024;
			var finishEdge = flyTarget + (world.Map.DistanceToEdge(flyTarget, delta) + cordon).Length * delta / 1024;

			IsMissionActive = true;
			waitingForSpawn = true;
			attackVoicePlayed = false;
			SetTargetLock(caller, targetActor);

			var owner = caller.Owner;
			if (launchSounds.Length > 0)
			{
				var sound = launchSounds[Game.CosmeticRandom.Next(launchSounds.Length)];
				Game.Sound.PlayToPlayer(SoundType.UI, owner, sound);
			}

			world.AddFrameEndTask(w =>
			{
				waitingForSpawn = false;
				if (w.Disposing)
				{
					IsMissionActive = false;
					return;
				}

				if (!IsMissionActive || CurrentTarget == null || CurrentTarget.IsDead || CurrentTarget.Disposed || !CurrentTarget.IsInWorld)
				{
					IsMissionActive = false;
					ClearTargetLock(caller);
					return;
				}

				var spawnTarget = CurrentTarget;
				for (var i = -squadSize / 2; i <= squadSize / 2; i++)
				{
					if (i == 0 && (squadSize & 1) == 0)
						continue;

					var spawnOffset = new WVec(i * squadOffset.Y, -Math.Abs(i) * squadOffset.X, 0).Rotate(attackRotation);

					var plane = w.CreateActor(unitType,
					[
						new CenterPositionInit(startEdge + spawnOffset),
						new OwnerInit(owner),
						new FacingInit(approachFacing),
					]);

					plane.TraitOrDefault<AirstrikeExperienceForwarder>()?.SetCaller(caller);
					activeMigs.Add(plane);

					plane.QueueActivity(new AirstrikeRun(
						plane,
						this,
						spawnTarget,
						spawnOffset,
						finishEdge + spawnOffset,
						cordon,
						Info.ApproachVoiceRange,
						Info.FiringArcTolerance));
					plane.QueueActivity(new RemoveSelf());
				}
			});
		}

		void SetTargetLock(Actor caller, Actor targetActor)
		{
			if (CurrentTarget != targetActor)
			{
				RevokeTargetCondition();
				CurrentTarget = targetActor;
				GrantTargetCondition(targetActor);
				lockStartTick = caller.World.WorldTick;
			}

			lockStartPos = caller.CenterPosition;
			lockHadAttackActivity = caller.CurrentActivity != null;

			if (designatingToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.DesignatingCondition) && !caller.Disposed)
				designatingToken = caller.GrantCondition(Info.DesignatingCondition);

			if (facing != null && targetActor != null)
			{
				var delta = targetActor.CenterPosition - caller.CenterPosition;
				if (delta.HorizontalLengthSquared > 0)
					facing.Facing = delta.Yaw;
			}
		}

		void ClearTargetLock(Actor caller)
		{
			RevokeTargetCondition();
			CurrentTarget = null;
			lockHadAttackActivity = false;

			if (designatingToken != Actor.InvalidConditionToken && caller != null && !caller.Disposed)
				designatingToken = caller.RevokeCondition(designatingToken);
			else
				designatingToken = Actor.InvalidConditionToken;
		}

		void GrantTargetCondition(Actor target)
		{
			if (target == null || target.IsDead || target.Disposed || string.IsNullOrEmpty(Info.TargetCondition))
				return;

			var external = target.TraitsImplementing<ExternalCondition>()
				.FirstOrDefault(t => t.Info.Condition == Info.TargetCondition && t.CanGrantCondition(self));
			if (external != null)
				targetConditionToken = external.GrantCondition(target, self);
		}

		void RevokeTargetCondition()
		{
			if (targetConditionToken != Actor.InvalidConditionToken && CurrentTarget != null && !CurrentTarget.Disposed)
			{
				var external = CurrentTarget.TraitsImplementing<ExternalCondition>()
					.FirstOrDefault(t => t.Info.Condition == Info.TargetCondition);
				external?.TryRevokeCondition(CurrentTarget, self, targetConditionToken);
			}

			targetConditionToken = Actor.InvalidConditionToken;
		}

		public void AbortMission(Actor caller, bool playAbortSound)
		{
			var hadLock = CurrentTarget != null;
			ClearTargetLock(caller);

			var abortedAny = waitingForSpawn;
			if (waitingForSpawn)
			{
				IsMissionActive = false;
			}

			for (var i = 0; i < activeMigs.Count; i++)
			{
				var mig = activeMigs[i];
				if (mig.IsDead || mig.Disposed)
					continue;

				if (mig.CurrentActivity is AirstrikeRun run && !run.HasFired && !run.IsAborted)
				{
					run.Abort(mig);
					abortedAny = true;
				}
			}

			if (playAbortSound && (abortedAny || (hadLock && IsMissionActive)) && Info.AbortSounds.Length > 0 && caller != null && !caller.Disposed)
			{
				var sound = Info.AbortSounds[Game.CosmeticRandom.Next(Info.AbortSounds.Length)];
				Game.Sound.PlayToPlayer(SoundType.UI, caller.Owner, sound);
			}
		}

		public void NotifyMigApproaching(Actor mig)
		{
			if (attackVoicePlayed || Info.AttackVoiceSounds.Length == 0 || self.Disposed)
				return;

			attackVoicePlayed = true;
			var sound = Info.AttackVoiceSounds[Game.CosmeticRandom.Next(Info.AttackVoiceSounds.Length)];
			Game.Sound.PlayToPlayer(SoundType.UI, self.Owner, sound);
		}

		public void NotifyMigFired(Actor mig)
		{
			// Once all active MiGs have released their payload, clear the laser lock so Boris is free
			// while the MiGs fly off the map.
			if (CurrentTarget == null)
				return;

			var anyUnfired = false;
			for (var i = 0; i < activeMigs.Count; i++)
			{
				var m = activeMigs[i];
				if (m.IsDead || m.Disposed)
					continue;

				if (m.CurrentActivity is AirstrikeRun run && !run.HasFired && !run.IsAborted)
				{
					anyUnfired = true;
					break;
				}
			}

			if (!anyUnfired)
				ClearTargetLock(self);
		}

		public void NotifyMigFinished(Actor mig)
		{
			activeMigs.Remove(mig);
			CheckFlightCompleted();
		}

		void CheckFlightCompleted()
		{
			if (!IsMissionActive || waitingForSpawn || activeMigs.Count > 0)
				return;

			IsMissionActive = false;
			RechargeRemaining = IsElite(self) ? Info.EliteRechargeDelay : Info.RechargeDelay;
			ClearTargetLock(self);
		}

		static Actor FindCurrentAttackTargetActor(Actor caller)
		{
			if (caller.CurrentActivity == null)
				return null;

			foreach (var act in caller.CurrentActivity.ActivitiesImplementing<Attack>())
			{
				if (act.CurrentTarget.Type == TargetType.Actor)
					return act.CurrentTarget.Actor;
			}

			return null;
		}

		static bool IsValidAirstrikeStructure(Actor candidate)
		{
			return candidate != null
				&& !candidate.IsDead
				&& !candidate.Disposed
				&& candidate.IsInWorld
				&& candidate.GetEnabledTargetTypes().Contains("Structure");
		}

		void ITick.Tick(Actor actor)
		{
			if (RechargeRemaining > 0)
				RechargeRemaining--;

			// Prune any MiGs that were shot down or removed from world.
			if (activeMigs.Count > 0)
			{
				for (var i = activeMigs.Count - 1; i >= 0; i--)
				{
					var mig = activeMigs[i];
					if (mig.IsDead || mig.Disposed || !mig.IsInWorld)
						activeMigs.RemoveAt(i);
				}

				CheckFlightCompleted();
			}

			if (CurrentTarget == null)
				return;

			// If Boris was switched to attack another structure in range while MiGs are inbound, seamlessly retarget them.
			if (lockHadAttackActivity)
			{
				var activeAttackActor = FindCurrentAttackTargetActor(actor);
				if (activeAttackActor != null && activeAttackActor != CurrentTarget && IsValidAirstrikeStructure(activeAttackActor))
				{
					var newDistSq = (activeAttackActor.CenterPosition - actor.CenterPosition).HorizontalLengthSquared;
					if (newDistSq <= (long)Info.MaxLockRange.Length * Info.MaxLockRange.Length)
					{
						if (IsMissionActive || waitingForSpawn)
							RetargetActiveMission(actor, activeAttackActor);
						else
							SetTargetLock(actor, activeAttackActor);
					}
				}
			}

			// Validate laser lock: target destroyed, Boris dead/moved/frozen/left world, or player cancelled/switched orders.
			var targetGone = CurrentTarget.IsDead || CurrentTarget.Disposed || !CurrentTarget.IsInWorld;
			var callerInvalid = IsTraitDisabled || actor.IsDead || actor.Disposed || !actor.IsInWorld || actor.AreActionsBlocked();
			var callerMoved = actor.CenterPosition != lockStartPos;
			var outOfRange = !targetGone
				&& (CurrentTarget.CenterPosition - actor.CenterPosition).HorizontalLengthSquared > (long)Info.MaxLockRange.Length * Info.MaxLockRange.Length;
			var orderCancelled = lockHadAttackActivity && FindCurrentAttackTargetActor(actor) != CurrentTarget;

			if (targetGone || callerInvalid || callerMoved || outOfRange || orderCancelled)
			{
				AbortMission(actor, playAbortSound: !targetGone);
				return;
			}

			// Keep Boris facing the painted structure.
			if (facing != null)
			{
				var delta = CurrentTarget.CenterPosition - actor.CenterPosition;
				if (delta.HorizontalLengthSquared > 0)
					facing.Facing = delta.Yaw;
			}

			// If recharge just finished while Boris held his laser on the structure, dispatch the next flight.
			if (!IsMissionActive && !waitingForSpawn && RechargeRemaining <= 0)
				LaunchFlight(actor, CurrentTarget, null);
		}

		IEnumerable<IRenderable> IRenderAboveShroud.RenderAboveShroud(Actor actor, WorldRenderer wr)
		{
			beamRenderables.Clear();
			if (CurrentTarget == null || CurrentTarget.IsDead || CurrentTarget.Disposed || !CurrentTarget.IsInWorld
				|| actor.IsDead || actor.Disposed || !actor.IsInWorld)
				return beamRenderables;

			var startOffset = body != null
				? body.LocalToWorld(Info.BeamStartOffset.Rotate(body.QuantizeOrientation(actor.Orientation)))
				: (facing != null ? Info.BeamStartOffset.Rotate(WRot.FromYaw(facing.Facing)) : Info.BeamStartOffset);
			var start = actor.CenterPosition + startOffset;

			// Retail Tactical.cpp oscillating laser scan across the building center.
			var elapsed = actor.World.WorldTick - lockStartTick;
			var phase = elapsed * 0.28;
			var wobbleX = (int)(Math.Sin(phase * 1.35) * 192.0);
			var wobbleZ = (int)(Math.Cos(phase) * 192.0);
			var end = CurrentTarget.CenterPosition + new WVec(wobbleX, 0, 512 + wobbleZ);
			var length = end - start;

			var baseColor = Info.UsePlayerColor ? actor.Owner.Color : Info.BeamColor;
			var outerColor = Color.FromArgb(145, baseColor.R, baseColor.G, baseColor.B);
			var innerColor = Color.FromArgb(245,
				Math.Min(255, baseColor.R + 100),
				Math.Min(255, baseColor.G + 100),
				Math.Min(255, baseColor.B + 100));

			beamRenderables.Add(new BeamRenderable(start, Info.BeamZOffset, length, BeamRenderableShape.Cylindrical, new WDist(Info.BeamWidth.Length * 2), outerColor));
			beamRenderables.Add(new BeamRenderable(start, Info.BeamZOffset + 1, length, BeamRenderableShape.Cylindrical, Info.BeamWidth, innerColor));
			return beamRenderables;
		}

		bool IRenderAboveShroud.SpatiallyPartitionable => false;

		void INotifyKilled.Killed(Actor actor, AttackInfo e)
		{
			AbortMission(actor, playAbortSound: true);
		}

		void INotifyActorDisposing.Disposing(Actor actor)
		{
			AbortMission(actor, playAbortSound: false);
		}

		void INotifyOwnerChanged.OnOwnerChanged(Actor actor, Player oldOwner, Player newOwner)
		{
			AbortMission(actor, playAbortSound: true);
		}

		void INotifyEnteredCargo.OnEnteredCargo(Actor actor, Actor cargo)
		{
			AbortMission(actor, playAbortSound: true);
		}

		protected override void TraitDisabled(Actor actor)
		{
			AbortMission(actor, playAbortSound: true);
		}
	}
}
