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

		[Desc("Maximum number of ConstructionYardTypes to expand up to when ExpandBaseCashThreshold is enabled (> 0).")]
		public readonly int MaximumConstructionYardCount = 1;

		[Desc("When > 0, request an additional expansion MCV once cash reaches this amount and a safe distant resource patch is available.")]
		public readonly int ExpandBaseCashThreshold = 0;

		[Desc("Minimum world ticks elapsed before considering building an optional expansion MCV.")]
		public readonly int ExpansionMinMatchTicks = 4500;

		[Desc("Minimum distance in cells from existing construction yards for a resource patch to qualify for MCV expansion.")]
		public readonly int ExpansionMinDistanceFromConYard = 20;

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
			Actor chosen = null;
			var seen = 0;
			foreach (var a in constructionYards.Actors)
			{
				if (a.IsDead || !a.IsInWorld)
					continue;

				if (world.LocalRandom.Next(++seen) == 0)
					chosen = a;
			}

			return chosen?.Location ?? initialBaseCenter;
		}

		readonly World world;
		readonly Player player;
		readonly ActorIndex.OwnerAndNamesAndTrait<TransformsInfo> mcvs;
		readonly ActorIndex.OwnerAndNamesAndTrait<BuildingInfo> constructionYards;
		readonly ActorIndex.OwnerAndNamesAndTrait<BuildingInfo> mcvFactories;
		readonly List<Actor> idleMcvsBuffer = [];
		readonly List<string> buildableMcvsBuffer = [];
		readonly List<CPos> footprintBuffer = [];
		readonly List<(CPos Cell, int Score)> expansionSpotsBuffer = [];

		IBotPositionsUpdated[] notifyPositionsUpdated;
		IBotRequestUnitProduction[] requestUnitProduction;
		IBotRequestPauseBaseBuilding[] pauseBaseBuilding;
		PlayerResources playerResources;
		ResourceMapBotModule resourceMapModule;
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
			pauseBaseBuilding = self.Owner.PlayerActor.TraitsImplementing<IBotRequestPauseBaseBuilding>().ToArray();
			playerResources = self.Owner.PlayerActor.TraitOrDefault<PlayerResources>();
			pathFinder = world.WorldActor.TraitOrDefault<IPathFinder>();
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
				resourceMapModule = bot.Player.PlayerActor.TraitsImplementing<ResourceMapBotModule>().FirstOrDefault(t => t.IsTraitEnabled());
				DeployMcvs(bot, false);
				firstTick = false;
			}

			if (--scanInterval <= 0)
			{
				scanInterval = Info.ScanForNewMcvInterval;
				DeployMcvs(bot, true);

				// No construction yards (or rich late-game ore expansion) - Build a new MCV
				var unitBuilder = requestUnitProduction.FirstEnabledTraitOrDefault();
				if (unitBuilder != null && Info.McvTypes.Count > 0 && ShouldBuildMCV(bot, unitBuilder))
				{
					buildableMcvsBuffer.Clear();
					foreach (var tp in world.ActorsWithTrait<ProductionQueue>())
					{
						if (tp.Actor.Owner != player || !tp.Trait.Enabled)
							continue;

						foreach (var a in tp.Trait.BuildableItems())
						{
							if (Info.McvTypes.Contains(a.Name) && !buildableMcvsBuffer.Contains(a.Name))
								buildableMcvsBuffer.Add(a.Name);
						}
					}

					if (buildableMcvsBuffer.Count > 0)
					{
						var mcvType = buildableMcvsBuffer[world.LocalRandom.Next(buildableMcvsBuffer.Count)];
						if (unitBuilder.RequestedProductionCount(bot, mcvType) == 0)
							unitBuilder.RequestUnitProduction(bot, mcvType);
					}
				}
			}
		}

		bool ShouldBuildMCV(IBot bot, IBotRequestUnitProduction unitBuilder)
		{
			if (IsBaseBuildingPaused())
				return false;

			// Only build MCV if we don't already have one in the field or queued in production.
			if (AIUtils.CountActorByCommonName(mcvs) != 0)
				return false;

			foreach (var t in Info.McvTypes)
				if (unitBuilder.RequestedProductionCount(bot, t) > 0)
					return false;

			if (AIUtils.CountActorByCommonName(mcvFactories) <= 0)
				return false;

			var conYardCount = AIUtils.CountActorByCommonName(constructionYards);

			// Build MCV if we don't have the minimum desired number of construction yards.
			if (conYardCount < Info.MinimumConstructionYardCount)
				return true;

			// Optional late-game ore expansion when cash overflows and a safe, uncrowded distant ore field exists.
			if (Info.ExpandBaseCashThreshold > 0
				&& conYardCount < Info.MaximumConstructionYardCount
				&& world.WorldTick >= Info.ExpansionMinMatchTicks
				&& playerResources != null
				&& playerResources.GetCashAndResources() >= Info.ExpandBaseCashThreshold
				&& FindExpansionResourceCenters())
				return true;

			return false;
		}

		bool FindExpansionResourceCenters()
		{
			expansionSpotsBuffer.Clear();
			if (resourceMapModule == null)
				return false;

			var len = resourceMapModule.GetIndicesLength();
			var minDistSq = Info.ExpansionMinDistanceFromConYard * Info.ExpansionMinDistanceFromConYard;
			for (var i = 0; i < len; i++)
			{
				var indice = resourceMapModule.GetIndice(i);
				if (indice == null || indice.ResourceCellsCount < 12 || indice.PlayerRefineryCount > 0
					|| indice.EnemyBaseCount > 0 || indice.EnemyUnitCount >= 3)
					continue;

				var (_, nearbyEnemyUnits, nearbyEnemyBases) = resourceMapModule.GetNearbyIndicesThreat(i);
				if (nearbyEnemyBases > 0 || nearbyEnemyUnits >= 6)
					continue;

				var resCenter = indice.ResourceCellsCenter;
				var tooClose = false;
				var nearestConYardDistSq = int.MaxValue;
				foreach (var cy in constructionYards.Actors)
				{
					if (cy.IsDead || !cy.IsInWorld)
						continue;

					var distSq = (resCenter - cy.Location).LengthSquared;
					if (distSq < minDistSq)
					{
						tooClose = true;
						break;
					}

					if (distSq < nearestConYardDistSq)
						nearestConYardDistSq = distSq;
				}

				if (tooClose)
					continue;

				var score = indice.ResourceCellsCount * 20 - nearestConYardDistSq / 8 - indice.EnemyUnitCount * 250;
				expansionSpotsBuffer.Add((resCenter, score));
			}

			if (expansionSpotsBuffer.Count == 0)
				return false;

			expansionSpotsBuffer.Sort((a, b) => b.Score.CompareTo(a.Score));
			return true;
		}

		void DeployMcvs(IBot bot, bool chooseLocation)
		{
			idleMcvsBuffer.Clear();
			foreach (var a in mcvs.Actors)
				if (!a.IsDead && a.IsInWorld && a.IsIdle)
					idleMcvsBuffer.Add(a);

			if (idleMcvsBuffer.Count == 0)
				return;

			HashSet<CPos> reservedCells = idleMcvsBuffer.Count > 1 ? [] : null;
			for (var i = 0; i < idleMcvsBuffer.Count; i++)
				DeployMcv(bot, idleMcvsBuffer[i], chooseLocation, reservedCells);
		}

		static bool OverlapsReserved(BuildingInfo bi, CPos topLeft, HashSet<CPos> reservedCells)
		{
			if (reservedCells == null)
				return false;

			foreach (var tile in bi.Tiles(topLeft))
				if (reservedCells.Contains(tile))
					return true;

			return false;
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
				&& !OverlapsReserved(bi, mcv.Location + transformsInfo.Offset, reservedCells);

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
				footprintBuffer.Clear();
				footprintBuffer.AddRange(bi.Tiles(deployLocation + transformsInfo.Offset));

				foreach (var clearOrder in AIUtils.ClearBlockersOrders(footprintBuffer, player, mcv))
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

			// When deploying an expansion MCV, prefer a safe, reachable, uncrowded distant resource field.
			if (hasConYard && Info.MaximumConstructionYardCount > 1 && FindExpansionResourceCenters())
			{
				var maxCenters = System.Math.Min(4, expansionSpotsBuffer.Count);
				for (var i = 0; i < maxCenters; i++)
				{
					var targetCenter = expansionSpotsBuffer[i].Cell;
					foreach (var cell in world.Map.FindTilesInAnnulus(targetCenter, 2, 12))
					{
						var topLeft = cell + offset;
						if (!world.CanPlaceBuilding(topLeft, actorInfo, bi, mcv))
							continue;

						if (OverlapsReserved(bi, topLeft, reservedCells))
							continue;

						if (mobile != null && pathFinder != null
							&& !pathFinder.PathMightExistForLocomotorBlockedByImmovable(mobile.Locomotor, mcv.Location, cell))
							continue;

						return cell;
					}
				}
			}

			var baseCenter = hasConYard ? GetRandomBaseCenter() : mcv.Location;
			var maxRange = distanceToBaseIsImportant ? Info.MaxBaseRadius : world.Map.Grid.MaximumTileSearchRange;

			// FindTilesInAnnulus already yields tiles in expanding concentric rings around baseCenter,
			// avoiding an O(N log N) full-map sort allocation.
			foreach (var cell in world.Map.FindTilesInAnnulus(baseCenter, hasConYard ? Info.MinBaseRadius : 0, maxRange))
			{
				var topLeft = cell + offset;
				if (!world.CanPlaceBuilding(topLeft, actorInfo, bi, mcv))
					continue;

				if (OverlapsReserved(bi, topLeft, reservedCells))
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
