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

using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Manages AI capturing logic.")]
	public class CaptureManagerBotModuleInfo : ConditionalTraitInfo
	{
		[Desc("Actor types that can capture other actors (via `Captures`).",
			"Leave this empty to disable capturing.")]
		public readonly FrozenSet<string> CapturingActorTypes = [];

		[Desc("Actor types that can be targeted for capturing.",
			"Leave this empty to include all actors.")]
		public readonly FrozenSet<string> CapturableActorTypes = [];

		[Desc("High-value capturable actor types (e.g. Oil Derricks) prioritized above generic neutral structures.")]
		public readonly FrozenSet<string> PriorityCapturableActorTypes = [];

		[Desc("Radius in cells around a capture target scanned for hostile defenses/units to avoid suicide runs (0 disables).")]
		public readonly int AvoidDefenseRadius = 7;

		[Desc("Minimum delay (in ticks) between trying to capture with CapturingActorTypes.")]
		public readonly int MinimumCaptureDelay = 375;

		[Desc("Maximum number of options to consider for capturing.",
			"If a value less than 1 is given 1 will be used instead.")]
		public readonly int MaximumCaptureTargetOptions = 10;

		[Desc("Should visibility (Shroud, Fog, Cloak, etc) be considered when searching for capturable targets?")]
		public readonly bool CheckCaptureTargetsForVisibility = true;

		[Desc("Player relationships that capturers should attempt to target.")]
		public readonly PlayerRelationship CapturableRelationships = PlayerRelationship.Enemy | PlayerRelationship.Neutral;

		public override object Create(ActorInitializer init) { return new CaptureManagerBotModule(init.Self, this); }
	}

	public class CaptureManagerBotModule : ConditionalTrait<CaptureManagerBotModuleInfo>, IBotTick, INotifyActorDisposing
	{
		readonly World world;
		readonly Player player;
		readonly Predicate<Actor> unitCannotBeOrderedOrIsIdle;
		readonly int maximumCaptureTargetOptions;
		int minCaptureDelayTicks;

		// Units that the bot already knows about and has given a capture order, mapped to their assigned target.
		readonly Dictionary<Actor, Actor> activeCapturers = [];
		readonly List<Actor> staleCapturers = [];
		readonly HashSet<Actor> claimedTargets = [];
		readonly List<TraitPair<CaptureManager>> capturersBuffer = [];
		readonly List<TraitPair<CaptureManager>> neutralTargetsBuffer = [];
		readonly List<TraitPair<CaptureManager>> enemyTargetsBuffer = [];
		readonly List<(TraitPair<CaptureManager> Entry, int SellValue)> scoredEnemyTargetsBuffer = [];

		readonly ActorIndex.OwnerAndNamesAndTrait<CapturesInfo> capturingActors;
		IBotRequestPauseBaseBuilding[] pauseBaseBuilding;
		IPathFinder pathFinder;

		public CaptureManagerBotModule(Actor self, CaptureManagerBotModuleInfo info)
			: base(info)
		{
			world = self.World;
			player = self.Owner;

			if (world.Type == WorldType.Editor)
				return;

			unitCannotBeOrderedOrIsIdle = a => a.Owner != player || a.IsDead || !a.IsInWorld || a.IsIdle;

			maximumCaptureTargetOptions = Math.Max(1, Info.MaximumCaptureTargetOptions);

			capturingActors = new ActorIndex.OwnerAndNamesAndTrait<CapturesInfo>(world, Info.CapturingActorTypes, player);
		}

		protected override void Created(Actor self)
		{
			pauseBaseBuilding = self.Owner.PlayerActor.TraitsImplementing<IBotRequestPauseBaseBuilding>().ToArray();
			pathFinder = world.WorldActor.TraitOrDefault<IPathFinder>();
			base.Created(self);
		}

		bool IsBaseBuildingPaused()
		{
			if (pauseBaseBuilding == null)
				return false;

			for (var i = 0; i < pauseBaseBuilding.Length; i++)
				if (pauseBaseBuilding[i].PauseBaseBuilding)
					return true;

			return false;
		}

		protected override void TraitEnabled(Actor self)
		{
			// Avoid all AIs reevaluating assignments on the same tick, randomize their initial evaluation delay.
			minCaptureDelayTicks = world.LocalRandom.Next(0, Info.MinimumCaptureDelay);
		}

		void IBotTick.BotTick(IBot bot)
		{
			if (--minCaptureDelayTicks <= 0)
			{
				minCaptureDelayTicks = Info.MinimumCaptureDelay;
				QueueCaptureOrders(bot);
			}
		}

		void QueueCaptureOrders(IBot bot)
		{
			if (Info.CapturingActorTypes.Count == 0 || player.WinState != WinState.Undefined || IsBaseBuildingPaused())
				return;

			staleCapturers.Clear();
			claimedTargets.Clear();
			foreach (var kv in activeCapturers)
			{
				if (unitCannotBeOrderedOrIsIdle(kv.Key) || kv.Value == null || kv.Value.IsDead || !kv.Value.IsInWorld || kv.Value.Owner == player)
					staleCapturers.Add(kv.Key);
				else
					claimedTargets.Add(kv.Value);
			}

			for (var i = 0; i < staleCapturers.Count; i++)
				activeCapturers.Remove(staleCapturers[i]);
			staleCapturers.Clear();

			capturersBuffer.Clear();
			foreach (var a in capturingActors.Actors)
			{
				if (a.IsDead || !a.IsInWorld || !a.IsIdle || !a.Info.HasTraitInfo<IPositionableInfo>() || activeCapturers.ContainsKey(a))
					continue;

				var cm = a.TraitOrDefault<CaptureManager>();
				if (cm != null)
					capturersBuffer.Add(new TraitPair<CaptureManager>(a, cm));
			}

			if (capturersBuffer.Count == 0)
				return;

			neutralTargetsBuffer.Clear();
			enemyTargetsBuffer.Clear();
			var restrictTypes = Info.CapturableActorTypes.Count > 0;

			foreach (var tp in world.ActorsWithTrait<CaptureManager>())
			{
				var target = tp.Actor;
				if (target.IsDead || !target.IsInWorld || target.Owner.Spectating)
					continue;

				var rel = player.RelationshipWith(target.Owner);
				if (!Info.CapturableRelationships.HasRelationship(rel))
					continue;

				if (restrictTypes && !Info.CapturableActorTypes.Contains(target.Info.Name))
					continue;

				if (Info.CheckCaptureTargetsForVisibility && !target.CanBeViewedByPlayer(player))
					continue;

				var canAnyCapture = false;
				for (var i = 0; i < capturersBuffer.Count; i++)
				{
					if (capturersBuffer[i].Trait.CanTarget(tp.Trait))
					{
						canAnyCapture = true;
						break;
					}
				}

				if (!canAnyCapture)
					continue;

				if (rel == PlayerRelationship.Neutral)
					neutralTargetsBuffer.Add(tp);
				else
					enemyTargetsBuffer.Add(tp);
			}

			if (neutralTargetsBuffer.Count == 0 && enemyTargetsBuffer.Count == 0)
				return;

			if (enemyTargetsBuffer.Count > maximumCaptureTargetOptions)
			{
				scoredEnemyTargetsBuffer.Clear();
				for (var i = 0; i < enemyTargetsBuffer.Count; i++)
					scoredEnemyTargetsBuffer.Add((enemyTargetsBuffer[i], enemyTargetsBuffer[i].Actor.GetSellValue()));

				scoredEnemyTargetsBuffer.Sort((a, b) => b.SellValue.CompareTo(a.SellValue));
				enemyTargetsBuffer.Clear();
				for (var i = 0; i < maximumCaptureTargetOptions; i++)
					enemyTargetsBuffer.Add(scoredEnemyTargetsBuffer[i].Entry);
			}

			var primaryPool = neutralTargetsBuffer.Count > 0 ? neutralTargetsBuffer : enemyTargetsBuffer;
			var fallbackPool = neutralTargetsBuffer.Count > 0 && enemyTargetsBuffer.Count > 0 ? enemyTargetsBuffer : null;

			for (var i = 0; i < capturersBuffer.Count; i++)
			{
				var capturer = capturersBuffer[i];
				var targetActor = SelectBestTarget(capturer, primaryPool, claimedTargets);
				if (targetActor == null && fallbackPool != null)
					targetActor = SelectBestTarget(capturer, fallbackPool, claimedTargets);

				if (targetActor == null)
					continue;

				bot.QueueOrder(new Order("CaptureActor", capturer.Actor, Target.FromActor(targetActor), false));
				AIUtils.BotDebug("AI ({0}): Ordered {1} to capture {2}", player.ClientIndex, capturer.Actor, targetActor);
				activeCapturers[capturer.Actor] = targetActor;
				claimedTargets.Add(targetActor);
			}
		}

		Actor SelectBestTarget(TraitPair<CaptureManager> capturer, List<TraitPair<CaptureManager>> candidates, HashSet<Actor> alreadyClaimed)
		{
			var bestUnclaimed = SelectBestTargetPass(capturer, candidates, alreadyClaimed, skipClaimed: true);
			if (bestUnclaimed != null)
				return bestUnclaimed;

			// Fallback: if all targets are already claimed (e.g. Multi-Engineer enemy capture), allow assisting.
			return SelectBestTargetPass(capturer, candidates, alreadyClaimed, skipClaimed: false);
		}

		Actor SelectBestTargetPass(
			TraitPair<CaptureManager> capturer,
			List<TraitPair<CaptureManager>> candidates,
			HashSet<Actor> alreadyClaimed,
			bool skipClaimed)
		{
			var mobile = capturer.Actor.TraitOrDefault<Mobile>();
			var capturerLoc = capturer.Actor.Location;
			var threatRadius = Info.AvoidDefenseRadius > 0 ? WDist.FromCells(Info.AvoidDefenseRadius) : WDist.Zero;
			Actor best = null;
			var bestScore = int.MinValue;

			for (var i = 0; i < candidates.Count; i++)
			{
				var candidate = candidates[i];
				var target = candidate.Actor;
				if (skipClaimed && alreadyClaimed.Contains(target))
					continue;

				if (!capturer.Trait.CanTarget(candidate.Trait))
					continue;

				if (mobile != null && pathFinder != null)
				{
					var reachable = false;
					foreach (var adj in Util.AdjacentCells(world, Target.FromActor(target)))
					{
						if (pathFinder.PathMightExistForLocomotorBlockedByImmovable(mobile.Locomotor, capturerLoc, adj))
						{
							reachable = true;
							break;
						}
					}

					if (!reachable)
						continue;
				}

				var score = 0;
				if (Info.PriorityCapturableActorTypes.Contains(target.Info.Name))
					score += 4000;
				else if (player.RelationshipWith(target.Owner) == PlayerRelationship.Neutral)
					score += 2000;
				else
					score += Math.Min(3000, target.GetSellValue());

				var distCells = (target.Location - capturerLoc).Length;
				score -= distCells * 25;

				// Avoid sending lone Engineers straight into visible enemy defenses or combat groups.
				if (threatRadius > WDist.Zero)
				{
					var defenseCount = 0;
					var combatUnitCount = 0;
					foreach (var nearby in world.FindActorsInCircle(target.CenterPosition, threatRadius))
					{
						if (nearby.IsDead || !nearby.IsInWorld || !nearby.AppearsHostileTo(capturer.Actor)
							|| !nearby.CanBeViewedByPlayer(player))
							continue;

						var nearbyMeta = AIUtils.GetActorMetadata(nearby.Info);
						if (!nearbyMeta.HasWeapon)
							continue;

						if (nearbyMeta.IsBuilding)
							defenseCount++;
						else
							combatUnitCount++;
					}

					if (defenseCount >= 2 && player.RelationshipWith(target.Owner) == PlayerRelationship.Enemy)
						continue;

					score -= defenseCount * 1500 + combatUnitCount * 400;
				}

				if (score > bestScore)
				{
					bestScore = score;
					best = target;
				}
			}

			return best;
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			capturingActors?.Dispose();
		}
	}
}
