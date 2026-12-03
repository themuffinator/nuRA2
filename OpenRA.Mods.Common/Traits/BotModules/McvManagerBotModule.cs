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

using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Manages AI MCVs.")]
	public class McvManagerBotModuleInfo : ConditionalTraitInfo
	{
		[Desc("Actor types that are considered MCVs (deploy into base builders).")]
		public readonly FrozenSet<string> McvTypes = [];

		[Desc("Actor types that are considered construction yards (base builders).")]
		public readonly FrozenSet<string> ConstructionYardTypes = [];

		[Desc("Actor types that are able to produce MCVs.")]
		public readonly FrozenSet<string> McvFactoryTypes = [];

		[Desc("Try to maintain at least this many ConstructionYardTypes, build an MCV if number is below this.")]
		public readonly int MinimumConstructionYardCount = 1;

		[Desc("Delay (in ticks) between looking for and giving out orders to new MCVs.")]
		public readonly int ScanForNewMcvInterval = 20;

		[Desc("Minimum distance in cells from center of the base when checking for MCV deployment location.")]
		public readonly int MinBaseRadius = 2;

		[Desc("Maximum distance in cells from center of the base when checking for MCV deployment location.",
			"Only applies if RestrictMCVDeploymentFallbackToBase is enabled and there's at least one construction yard.")]
		public readonly int MaxBaseRadius = 20;

		[Desc("Should deployment of additional MCVs be restricted to MaxBaseRadius if explicit deploy locations are missing or occupied?")]
		public readonly bool RestrictMCVDeploymentFallbackToBase = true;

		public override object Create(ActorInitializer init) { return new McvManagerBotModule(init.Self, this); }
	}

	public class McvManagerBotModule : ConditionalTrait<McvManagerBotModuleInfo>,
		IBotTick, IBotPositionsUpdated, IGameSaveTraitData, INotifyActorDisposing
	{
		public CPos GetRandomBaseCenter()
		{
			var randomConstructionYard = constructionYards.Actors
				.RandomOrDefault(world.LocalRandom);

			return randomConstructionYard?.Location ?? initialBaseCenter;
		}

		readonly World world;
		readonly Player player;
		readonly ActorIndex.OwnerAndNamesAndTrait<TransformsInfo> mcvs;
		readonly ActorIndex.OwnerAndNamesAndTrait<BuildingInfo> constructionYards;
		readonly ActorIndex.OwnerAndNamesAndTrait<BuildingInfo> mcvFactories;

		IBotPositionsUpdated[] notifyPositionsUpdated;
		IBotRequestUnitProduction[] requestUnitProduction;
		IPathFinder pathFinder;

		CPos initialBaseCenter;
		int scanInterval;
		bool firstTick = true;

		public McvManagerBotModule(Actor self, McvManagerBotModuleInfo info)
			: base(info)
		{
			world = self.World;
			player = self.Owner;
			mcvs = new ActorIndex.OwnerAndNamesAndTrait<TransformsInfo>(world, info.McvTypes, player);
			constructionYards = new ActorIndex.OwnerAndNamesAndTrait<BuildingInfo>(world, info.ConstructionYardTypes, player);
			mcvFactories = new ActorIndex.OwnerAndNamesAndTrait<BuildingInfo>(world, info.McvFactoryTypes, player);
		}

		protected override void Created(Actor self)
		{
			notifyPositionsUpdated = self.Owner.PlayerActor.TraitsImplementing<IBotPositionsUpdated>().ToArray();
			requestUnitProduction = self.Owner.PlayerActor.TraitsImplementing<IBotRequestUnitProduction>().ToArray();
			pathFinder = world.WorldActor.TraitOrDefault<IPathFinder>();
		}

		protected override void TraitEnabled(Actor self)
		{
			// Avoid all AIs reevaluating assignments on the same tick, randomize their initial evaluation delay.
			scanInterval = world.LocalRandom.Next(Info.ScanForNewMcvInterval, Info.ScanForNewMcvInterval * 2);
		}

		void IBotPositionsUpdated.UpdatedBaseCenter(CPos newLocation)
		{
			initialBaseCenter = newLocation;
		}

		void IBotPositionsUpdated.UpdatedDefenseCenter(CPos newLocation) { }

		void IBotTick.BotTick(IBot bot)
		{
			if (firstTick)
			{
				DeployMcvs(bot, false);
				firstTick = false;
			}

			if (--scanInterval <= 0)
			{
				scanInterval = Info.ScanForNewMcvInterval;
				DeployMcvs(bot, true);

				// No construction yards - Build a new MCV
				var unitBuilder = requestUnitProduction.FirstEnabledTraitOrDefault();
				if (unitBuilder != null && Info.McvTypes.Count > 0 && ShouldBuildMCV(bot, unitBuilder))
				{
					var buildableMcvs = AIUtils.FindQueuesByCategory(player)
						.SelectMany(g => g)
						.SelectMany(q => q.BuildableItems())
						.Where(a => Info.McvTypes.Contains(a.Name))
						.Select(a => a.Name)
						.Distinct()
						.ToList();
					if (buildableMcvs.Count > 0)
					{
						var mcvType = buildableMcvs.Random(world.LocalRandom);
						if (unitBuilder.RequestedProductionCount(bot, mcvType) == 0)
							unitBuilder.RequestUnitProduction(bot, mcvType);
					}
				}
			}
		}

		bool ShouldBuildMCV(IBot bot, IBotRequestUnitProduction unitBuilder)
		{
			// Only build MCV if we don't already have one in the field or queued in production.
			var allowedToBuildMCV = AIUtils.CountActorByCommonName(mcvs) == 0
				&& !Info.McvTypes.Any(t => unitBuilder.RequestedProductionCount(bot, t) > 0);
			if (!allowedToBuildMCV)
				return false;

			// Build MCV if we don't have the desired number of construction yards, unless we have no factory (can't build it).
			return AIUtils.CountActorByCommonName(constructionYards) < Info.MinimumConstructionYardCount &&
				AIUtils.CountActorByCommonName(mcvFactories) > 0;
		}

		void DeployMcvs(IBot bot, bool chooseLocation)
		{
			var newMCVs = mcvs.Actors
				.Where(a => !a.IsDead && a.IsInWorld && a.IsIdle)
				.ToList();
			if (newMCVs.Count == 0)
				return;

			HashSet<CPos> reservedCells = newMCVs.Count > 1 ? [] : null;
			foreach (var mcv in newMCVs)
				DeployMcv(bot, mcv, chooseLocation, reservedCells);
		}

		// Find any MCV and deploy them at a sensible location.
		void DeployMcv(IBot bot, Actor mcv, bool move, HashSet<CPos> reservedCells)
		{
			var transformsInfo = mcv.Info.TraitInfoOrDefault<TransformsInfo>();
			if (transformsInfo == null || !world.Map.Rules.Actors.TryGetValue(transformsInfo.IntoActor, out var intoActorInfo))
				return;

			var bi = intoActorInfo.TraitInfoOrDefault<BuildingInfo>();
			if (bi == null)
				return;

			var deployLocation = mcv.Location;
			var canDeployInPlace = !move
				&& world.CanPlaceBuilding(mcv.Location + transformsInfo.Offset, intoActorInfo, bi, mcv)
				&& (reservedCells == null || !bi.Tiles(mcv.Location + transformsInfo.Offset).Any(reservedCells.Contains));

			if (!canDeployInPlace)
			{
				// If we lack a base, we need to make sure we don't restrict deployment of the MCV to the base!
				var restrictToBase =
					Info.RestrictMCVDeploymentFallbackToBase &&
					AIUtils.CountActorByCommonName(constructionYards) > 0;

				var desiredLocation = ChooseMcvDeployLocation(mcv, intoActorInfo, bi, transformsInfo.Offset, restrictToBase, reservedCells);
				if (desiredLocation == null)
					return;

				deployLocation = desiredLocation.Value;
				var footprint = bi.Tiles(deployLocation + transformsInfo.Offset).ToList();
				foreach (var clearOrder in AIUtils.ClearBlockersOrders(footprint, player, mcv))
					bot.QueueOrder(clearOrder);

				bot.QueueOrder(new Order("Move", mcv, Target.FromCell(world, deployLocation), false)
				{
					SuppressVisualFeedback = true
				});
			}

			reservedCells?.UnionWith(bi.Tiles(deployLocation + transformsInfo.Offset));

			// Notify base and defense center using the actual deploy location when establishing an initial base.
			if (canDeployInPlace || AIUtils.CountActorByCommonName(constructionYards) == 0)
			{
				foreach (var n in notifyPositionsUpdated)
				{
					n.UpdatedBaseCenter(deployLocation);
					n.UpdatedDefenseCenter(deployLocation);
				}
			}

			bot.QueueOrder(new Order("DeployTransform", mcv, !canDeployInPlace));
		}

		CPos? ChooseMcvDeployLocation(Actor mcv, ActorInfo actorInfo, BuildingInfo bi, CVec offset, bool distanceToBaseIsImportant, HashSet<CPos> reservedCells)
		{
			var mobile = mcv.TraitOrDefault<Mobile>();
			var hasConYard = AIUtils.CountActorByCommonName(constructionYards) > 0;
			var baseCenter = hasConYard ? GetRandomBaseCenter() : mcv.Location;
			var maxRange = distanceToBaseIsImportant ? Info.MaxBaseRadius : world.Map.Grid.MaximumTileSearchRange;

			// Prefer nearby reachable cells so MCVs deploy promptly near their starting resources or existing base.
			var cells = world.Map.FindTilesInAnnulus(baseCenter, hasConYard ? Info.MinBaseRadius : 0, maxRange);
			if (hasConYard)
				cells = cells.OrderBy(c => (c - baseCenter).LengthSquared);

			foreach (var cell in cells)
			{
				var topLeft = cell + offset;
				if (!world.CanPlaceBuilding(topLeft, actorInfo, bi, mcv))
					continue;

				if (reservedCells != null && bi.Tiles(topLeft).Any(reservedCells.Contains))
					continue;

				if (mobile != null && pathFinder != null
					&& !pathFinder.PathMightExistForLocomotorBlockedByImmovable(mobile.Locomotor, mcv.Location, cell))
					continue;

				return cell;
			}

			return null;
		}

		List<MiniYamlNode> IGameSaveTraitData.IssueTraitData(Actor self)
		{
			if (IsTraitDisabled)
				return null;

			return
			[
				new("InitialBaseCenter", FieldSaver.FormatValue(initialBaseCenter))
			];
		}

		void IGameSaveTraitData.ResolveTraitData(Actor self, MiniYaml data)
		{
			if (self.World.IsReplay)
				return;

			var initialBaseCenterNode = data.NodeWithKeyOrDefault("InitialBaseCenter");
			if (initialBaseCenterNode != null)
				initialBaseCenter = FieldLoader.GetValue<CPos>("InitialBaseCenter", initialBaseCenterNode.Value.Value);
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			mcvs.Dispose();
			constructionYards.Dispose();
			mcvFactories.Dispose();
		}
	}
}
