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

		readonly ActorIndex.OwnerAndNamesAndTrait<CapturesInfo> capturingActors;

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
			if (Info.CapturingActorTypes.Count == 0 || player.WinState != WinState.Undefined)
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

			var capturers = capturingActors.Actors
				.Where(a => !a.IsDead && a.IsInWorld && a.IsIdle && a.Info.HasTraitInfo<IPositionableInfo>() && !activeCapturers.ContainsKey(a))
				.Select(a => new TraitPair<CaptureManager>(a, a.TraitOrDefault<CaptureManager>()))
				.Where(tp => tp.Trait != null)
				.ToArray();

			if (capturers.Length == 0)
				return;

			var neutralTargets = new List<Actor>();
			var enemyTargets = new List<Actor>();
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
				for (var i = 0; i < capturers.Length; i++)
				{
					if (capturers[i].Trait.CanTarget(tp.Trait))
					{
						canAnyCapture = true;
						break;
					}
				}

				if (!canAnyCapture)
					continue;

				if (rel == PlayerRelationship.Neutral)
					neutralTargets.Add(target);
				else
					enemyTargets.Add(target);
			}

			if (neutralTargets.Count == 0 && enemyTargets.Count == 0)
				return;

			// Prefer Neutral tech/resource structures first; cap enemy candidate list by value.
			var candidatePool = neutralTargets.Count > 0
				? neutralTargets
				: enemyTargets.OrderByDescending(t => t.GetSellValue()).Take(maximumCaptureTargetOptions).ToList();

			var enemyFallbackPool = neutralTargets.Count > 0 && enemyTargets.Count > 0
				? enemyTargets.OrderByDescending(t => t.GetSellValue()).Take(maximumCaptureTargetOptions).ToList()
				: null;

			foreach (var capturer in capturers)
			{
				var targetActor = SelectBestTarget(capturer, candidatePool, claimedTargets);
				if (targetActor == null && enemyFallbackPool != null)
					targetActor = SelectBestTarget(capturer, enemyFallbackPool, claimedTargets);

				if (targetActor == null)
					continue;

				bot.QueueOrder(new Order("CaptureActor", capturer.Actor, Target.FromActor(targetActor), false));
				AIUtils.BotDebug("AI ({0}): Ordered {1} to capture {2}", player.ClientIndex, capturer.Actor, targetActor);
				activeCapturers[capturer.Actor] = targetActor;
				claimedTargets.Add(targetActor);
			}
		}

		static Actor SelectBestTarget(TraitPair<CaptureManager> capturer, List<Actor> candidates, HashSet<Actor> alreadyClaimed)
		{
			var unclaimed = candidates
				.Where(t => !alreadyClaimed.Contains(t) && capturer.Trait.CanTarget(t.Trait<CaptureManager>()))
				.ClosestToWithPathFrom(capturer.Actor);
			if (unclaimed != null)
				return unclaimed;

			// Fallback: if all targets are already claimed (e.g. Multi-Engineer enemy capture), allow assisting.
			return candidates
				.Where(t => capturer.Trait.CanTarget(t.Trait<CaptureManager>()))
				.ClosestToWithPathFrom(capturer.Actor);
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			capturingActors?.Dispose();
		}
	}
}
