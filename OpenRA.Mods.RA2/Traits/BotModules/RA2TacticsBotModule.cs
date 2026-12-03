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
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.BotModules
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Coordinates RA2 and Yuri's Revenge AI tactics: Engineer requests for Oil Derricks & Tech Buildings, " +
		"GI/GGI/Desolator/Siege Chopper deployment, Yuri/Chaos timed abilities, Yuri Slave Miner lifecycle, " +
		"Bio Reactor/Battle Fortress/Tank Bunker loading, Service Depot repairs, Grinder recycling, Spy raids, " +
		"and sub-faction unique production.")]
	public sealed class RA2TacticsBotModuleInfo : ConditionalTraitInfo
	{
		[Desc("Ticks between tactical evaluation scans.")]
		public readonly int ScanInterval = 120;

		[ActorReference]
		[Desc("Engineer actor type requested when neutral Tech Buildings or Oil Derricks are available.")]
		public readonly string EngineerType = "engineer";

		[Desc("Optional Yuri Engineer actor type requested by Yuri faction when neutral Tech Buildings or Oil Derricks are available.")]
		public readonly string YuriEngineerType = "yengineer";

		[Desc("Neutral tech structure types that motivate training Engineers.")]
		public readonly FrozenSet<string> TechBuildingTypes = new HashSet<string>
		{
			"caoild", "caairp", "cahosp", "cathosp", "caoutp", "caslab", "camach", "capowr"
		}.ToFrozenSet();

		[Desc("Maximum number of Engineers to request during standard modes when neutral Tech Buildings exist.")]
		public readonly int StandardEngineerTarget = 1;

		[Desc("Maximum number of Engineers to request in Megawealth mode while neutral Oil Derricks exist.")]
		public readonly int MegawealthEngineerTarget = 2;

		[Desc("Allow Iraqi Desolators to deploy into radiation fields near enemy ground forces.")]
		public readonly bool EnableDesolatorDeploy = true;

		[Desc("Allow Allied GIs and Guardian GIs to deploy against matching threats.")]
		public readonly bool EnableGIDeploy = true;

		[Desc("Allow Soviet Siege Choppers to land and deploy into 160mm artillery at standoff range.")]
		public readonly bool EnableSiegeChopperDeploy = true;

		[Desc("Allow Yuri Clones, Yuri Prime, and Chaos Drones to trigger timed PsiWave / Chaos Gas deployments.")]
		public readonly bool EnableTimedDeployAbilities = true;

		[Desc("Manage Yuri Slave Miner production, deployment near ore, and relocation when patches deplete.")]
		public readonly bool EnableSlaveMinerManagement = true;

		[Desc("Desired number of active Yuri Slave Miners (yarefn + smin).")]
		public readonly int TargetSlaveMiners = 3;

		[Desc("Allow Yuri AI to garrison spare Initiates inside Bio Reactors when power reserve is low.")]
		public readonly bool EnableBioReactorGarrison = true;

		[Desc("Allow Allied AI to load nearby infantry into empty Battle Fortresses.")]
		public readonly bool EnableBattleFortressLoading = true;

		[Desc("Allow Yuri AI to load nearby tanks into empty Tank Bunkers.")]
		public readonly bool EnableTankBunkerLoading = true;

		[Desc("Send heavily damaged idle friendly vehicles near base to Service Depots for repair.")]
		public readonly bool EnableServiceDepotRepair = true;

		[Desc("Send nearby mind-controlled enemy units into friendly Yuri Grinders for credits and slot recovery.")]
		public readonly bool EnableGrinderRecycling = true;

		[Desc("Allow Allied AI to train, disguise, and infiltrate enemy high-value structures with Spies.")]
		public readonly bool EnableSpyInfiltration = false;

		[Desc("Maximum simultaneous active Spies for infiltration raids.")]
		public readonly int MaxSpies = 1;

		[Desc("Ticks between sub-faction unique unit production nudges (0 disables).")]
		public readonly int SubFactionRequestInterval = 1200;

		public override object Create(ActorInitializer init) { return new RA2TacticsBotModule(init.Self, this); }
	}

	public sealed class RA2TacticsBotModule : ConditionalTrait<RA2TacticsBotModuleInfo>,
		IBotTick, IBotPositionsUpdated
	{
		static readonly Dictionary<string, string> SubFactionUniqueUnits = new()
		{
			{ "germany", "tnkd" },
			{ "england", "snipe" },
			{ "korea", "beag" },
			{ "cuba", "terror" },
			{ "libya", "dtruck" },
			{ "iraq", "deso" },
			{ "russia", "ttnk" }
		};

		static readonly BitSet<TargetableType> InfantryTargetType = new("Infantry");
		static readonly BitSet<TargetableType> VehicleOrAirTargetType = new("Vehicle", "Air");

		readonly World world;
		readonly Player player;

		IBotRequestUnitProduction[] requestUnitProduction;
		PlayerResources playerResources;
		PowerManager powerManager;
		IResourceLayer resourceLayer;
		IPathFinder pathFinder;
		ResourceMapBotModule resourceMapModule;

		CPos baseCenter;
		int scanTicks;
		int subFactionTicks;
		int spyRequestCooldownTicks;
		int scanCount;
		bool firstTick = true;

		public RA2TacticsBotModule(Actor self, RA2TacticsBotModuleInfo info)
			: base(info)
		{
			world = self.World;
			player = self.Owner;
		}

		protected override void Created(Actor self)
		{
			requestUnitProduction = self.TraitsImplementing<IBotRequestUnitProduction>().ToArray();
			playerResources = self.Owner.PlayerActor.TraitOrDefault<PlayerResources>();
			powerManager = self.Owner.PlayerActor.TraitOrDefault<PowerManager>();
			resourceLayer = world.WorldActor.TraitOrDefault<IResourceLayer>();
			pathFinder = world.WorldActor.TraitOrDefault<IPathFinder>();
			base.Created(self);
		}

		protected override void TraitEnabled(Actor self)
		{
			scanTicks = world.LocalRandom.Next(0, Math.Max(1, Info.ScanInterval));
			subFactionTicks = Info.SubFactionRequestInterval > 0
				? world.LocalRandom.Next(Info.SubFactionRequestInterval / 2, Info.SubFactionRequestInterval)
				: 0;
			spyRequestCooldownTicks = 2500;
		}

		void IBotPositionsUpdated.UpdatedBaseCenter(CPos newLocation)
		{
			baseCenter = newLocation;
		}

		void IBotPositionsUpdated.UpdatedDefenseCenter(CPos newLocation) { }

		void IBotTick.BotTick(IBot bot)
		{
			if (player.WinState != WinState.Undefined)
				return;

			if (firstTick)
			{
				resourceMapModule = player.PlayerActor.TraitsImplementing<ResourceMapBotModule>().FirstOrDefault(t => t.IsTraitEnabled());
				firstTick = false;
			}

			if (--scanTicks > 0)
				return;

			scanTicks = Math.Max(1, Info.ScanInterval);
			scanCount++;

			ManageTechEngineers(bot);

			if (Info.EnableSlaveMinerManagement)
				ManageSlaveMiners(bot);

			if (Info.EnableDesolatorDeploy)
				ManageDesolatorDeployment(bot);

			if (Info.EnableGIDeploy)
				ManageGIDeployment(bot);

			if (Info.EnableSiegeChopperDeploy)
				ManageSiegeChoppers(bot);

			if (Info.EnableTimedDeployAbilities)
				ManageTimedDeployAbilities(bot);

			if (Info.EnableBioReactorGarrison)
				ManageBioReactors(bot);

			if (Info.EnableBattleFortressLoading)
				ManageBattleFortresses(bot);

			if (Info.EnableTankBunkerLoading)
				ManageTankBunkers(bot);

			if (Info.EnableServiceDepotRepair && (scanCount & 1) == 0)
				ManageServiceDepotRepairs(bot);

			if (Info.EnableGrinderRecycling)
				ManageGrinderRecycling(bot);

			if (Info.EnableSpyInfiltration)
				ManageSpies(bot);

			if (Info.SubFactionRequestInterval > 0)
			{
				subFactionTicks -= Info.ScanInterval;
				if (subFactionTicks <= 0)
				{
					subFactionTicks = Info.SubFactionRequestInterval;
					RequestSubFactionUnique(bot);
				}
			}
		}

		void ManageTechEngineers(IBot bot)
		{
			if ((string.IsNullOrEmpty(Info.EngineerType) && string.IsNullOrEmpty(Info.YuriEngineerType)) || Info.TechBuildingTypes.Count == 0)
				return;

			var unitBuilder = requestUnitProduction.FirstEnabledTraitOrDefault();
			if (unitBuilder == null)
				return;

			var isMegawealth = world.WorldActor.TraitOrDefault<RA2GameMode>()?.IsMegawealth == true;
			var desiredEngineers = isMegawealth ? Info.MegawealthEngineerTarget : Info.StandardEngineerTarget;
			if (desiredEngineers <= 0)
				return;

			var hasNeutralTech = false;
			foreach (var a in world.ActorsHavingTrait<Capturable>())
			{
				if (!a.IsDead && a.IsInWorld && a.Owner.NonCombatant && Info.TechBuildingTypes.Contains(a.Info.Name))
				{
					hasNeutralTech = true;
					break;
				}
			}

			if (!hasNeutralTech)
				return;

			var currentEngineers = 0;
			foreach (var a in world.ActorsHavingTrait<Captures>())
			{
				if (a.Owner == player && !a.IsDead && (a.Info.Name == Info.EngineerType || a.Info.Name == Info.YuriEngineerType))
					currentEngineers++;
			}

			var requested = (!string.IsNullOrEmpty(Info.EngineerType) ? unitBuilder.RequestedProductionCount(bot, Info.EngineerType) : 0)
				+ (!string.IsNullOrEmpty(Info.YuriEngineerType) && Info.YuriEngineerType != Info.EngineerType
					? unitBuilder.RequestedProductionCount(bot, Info.YuriEngineerType)
					: 0);
			if (currentEngineers + requested >= desiredEngineers)
				return;

			// Verify we have an active Infantry queue that can build either standard or Yuri engineers
			var queues = AIUtils.FindQueuesByCategory(player)["Infantry"];
			foreach (var q in queues)
			{
				foreach (var b in q.BuildableItems())
				{
					if ((!string.IsNullOrEmpty(Info.EngineerType) && b.Name == Info.EngineerType)
						|| (!string.IsNullOrEmpty(Info.YuriEngineerType) && b.Name == Info.YuriEngineerType))
					{
						unitBuilder.RequestUnitProduction(bot, b.Name);
						return;
					}
				}
			}
		}

		void ManageSlaveMiners(IBot bot)
		{
			if (resourceLayer == null || resourceLayer.IsEmpty)
				return;

			if (world.WorldActor.TraitOrDefault<RA2GameMode>()?.IsMegawealth == true)
				return;

			if (!world.Map.Rules.Actors.TryGetValue("yarefn", out var yarefnInfo))
				return;

			var yarefnBi = yarefnInfo.TraitInfoOrDefault<BuildingInfo>();
			if (yarefnBi == null)
				return;

			var deployedMiners = new List<(Actor Actor, SlaveMiner Miner)>();
			var mobileMiners = new List<Actor>();

			foreach (var tp in world.ActorsWithTrait<SlaveMiner>())
			{
				if (tp.Actor.Owner == player && !tp.Actor.IsDead && tp.Actor.IsInWorld)
					deployedMiners.Add((tp.Actor, tp.Trait));
			}

			foreach (var a in world.ActorsHavingTrait<Transforms>())
			{
				if (a.Owner == player && !a.IsDead && a.IsInWorld && a.Info.Name == "smin")
					mobileMiners.Add(a);
			}

			// 1. Deploy idle mobile Slave Miners (smin) near safe ore/gem patches.
			var reservedDeploySpots = new HashSet<CPos>();
			foreach (var dm in deployedMiners)
				reservedDeploySpots.Add(dm.Actor.Location);

			foreach (var smin in mobileMiners)
			{
				if (!smin.IsIdle)
					continue;

				var transformsInfo = smin.Info.TraitInfoOrDefault<TransformsInfo>();
				if (transformsInfo == null)
					continue;

				// If already near ore and can deploy here safely, deploy immediately.
				if (HasOreWithinRadius(smin.Location, 8)
					&& world.CanPlaceBuilding(smin.Location + transformsInfo.Offset, yarefnInfo, yarefnBi, smin))
				{
					bot.QueueOrder(new Order("DeployTransform", smin, false) { SuppressVisualFeedback = true });
					reservedDeploySpots.Add(smin.Location);
					continue;
				}

				var deployCell = FindSafeSlaveMinerDeployCell(smin, yarefnInfo, yarefnBi, transformsInfo.Offset, reservedDeploySpots);
				if (deployCell != null)
				{
					bot.QueueOrder(new Order("Move", smin, Target.FromCell(world, deployCell.Value), false) { SuppressVisualFeedback = true });
					bot.QueueOrder(new Order("DeployTransform", smin, true) { SuppressVisualFeedback = true });
					reservedDeploySpots.Add(deployCell.Value);
				}
			}

			// 2. Periodically relocate deployed Slave Miners whose local ore patch is completely depleted.
			if ((scanCount & 1) == 0 && deployedMiners.Count > 0)
			{
				foreach (var (minerActor, minerTrait) in deployedMiners)
				{
					var transforms = minerActor.TraitOrDefault<Transforms>();
					if (transforms == null || transforms.IsTraitDisabled)
						continue;

					if (HasOreWithinRadius(minerActor.Location, minerTrait.Info.ScanRadius))
						continue;

					// Do not pack up under close enemy fire.
					var underCloseThreat = false;
					foreach (var nearby in world.FindActorsInCircle(minerActor.CenterPosition, WDist.FromCells(8)))
					{
						if (!nearby.IsDead && nearby.AppearsHostileTo(player.PlayerActor) && nearby.Info.HasTraitInfo<AttackBaseInfo>())
						{
							underCloseThreat = true;
							break;
						}
					}

					if (underCloseThreat)
						continue;

					// Only pack up if another safe ore field exists on the map.
					if (FindSafeSlaveMinerDeployCell(minerActor, yarefnInfo, yarefnBi, CVec.Zero, reservedDeploySpots) != null)
					{
						bot.QueueOrder(new Order("DeployTransform", minerActor, false) { SuppressVisualFeedback = true });
						break;
					}
				}
			}

			// 3. Maintain target Slave Miner count via Vehicle production when Yuri has yaweap.
			var unitBuilder = requestUnitProduction.FirstEnabledTraitOrDefault();
			if (unitBuilder == null || Info.TargetSlaveMiners <= 0)
				return;

			var totalMiners = deployedMiners.Count + mobileMiners.Count + unitBuilder.RequestedProductionCount(bot, "smin");
			if (totalMiners >= Info.TargetSlaveMiners)
				return;

			if (totalMiners > 0 && playerResources != null && playerResources.GetCashAndResources() < 1500)
				return;

			var vehicleQueues = AIUtils.FindQueuesByCategory(player)["Vehicle"];
			foreach (var q in vehicleQueues)
			{
				if (q.BuildableItems().Any(b => b.Name == "smin"))
				{
					unitBuilder.RequestUnitProduction(bot, "smin");
					return;
				}
			}
		}

		bool HasOreWithinRadius(CPos center, int radius)
		{
			if (resourceLayer == null)
				return false;

			foreach (var cell in world.Map.FindTilesInCircle(center, radius))
			{
				var res = resourceLayer.GetResource(cell);
				if (!string.IsNullOrEmpty(res.Type) && res.Density > 0)
					return true;
			}

			return false;
		}

		CPos? FindSafeSlaveMinerDeployCell(Actor mover, ActorInfo yarefnInfo, BuildingInfo yarefnBi, CVec offset, HashSet<CPos> existingMiners)
		{
			var mobile = mover.TraitOrDefault<Mobile>();
			var candidateCenters = new List<(CPos Cell, int Score)>();

			if (resourceMapModule != null)
			{
				var len = resourceMapModule.GetIndicesLength();
				for (var i = 0; i < len; i++)
				{
					var idx = resourceMapModule.GetIndice(i);
					if (idx.ResourceCellsCount <= 0 || idx.EnemyBaseCount > 0 || idx.EnemyUnitCount >= 3)
						continue;

					var distSq = (idx.ResourceCellsCenter - mover.Location).LengthSquared;
					var score = idx.ResourceCellsCount * 20 - distSq / 8 - idx.EnemyUnitCount * 200;
					candidateCenters.Add((idx.ResourceCellsCenter, score));
				}
			}

			if (candidateCenters.Count == 0 && resourceLayer != null)
			{
				// Fallback when ResourceMapModule is absent or has no indexed safe patch (e.g., regrown ore): sample map resources.
				var bounds = world.Map.Bounds;
				var stride = Math.Max(2, Math.Min(bounds.Width, bounds.Height) / 16);
				for (var v = bounds.Top; v < bounds.Bottom; v += stride)
				{
					for (var u = bounds.Left; u < bounds.Right; u += stride)
					{
						var c = new MPos(u, v).ToCPos(world.Map);
						if (!world.Map.Contains(c))
							continue;

						var res = resourceLayer.GetResource(c);
						if (string.IsNullOrEmpty(res.Type) || res.Density == 0)
							continue;

						var distSq = (c - mover.Location).LengthSquared;
						candidateCenters.Add((c, 1000 - distSq / 4));
					}
				}
			}

			if (candidateCenters.Count == 0)
				return null;

			candidateCenters.Sort((a, b) => b.Score.CompareTo(a.Score));

			var maxCenters = Math.Min(6, candidateCenters.Count);
			for (var i = 0; i < maxCenters; i++)
			{
				var resCenter = candidateCenters[i].Cell;
				foreach (var cell in world.Map.FindTilesInAnnulus(resCenter, 0, 7))
				{
					if (!world.Map.Contains(cell))
						continue;

					var tooCloseToMiner = false;
					foreach (var existing in existingMiners)
					{
						if ((cell - existing).LengthSquared < 16)
						{
							tooCloseToMiner = true;
							break;
						}
					}

					if (tooCloseToMiner)
						continue;

					if (!world.CanPlaceBuilding(cell + offset, yarefnInfo, yarefnBi, mover))
						continue;

					if (mobile != null && pathFinder != null
						&& !pathFinder.PathMightExistForLocomotorBlockedByImmovable(mobile.Locomotor, mover.Location, cell))
						continue;

					return cell;
				}
			}

			return null;
		}

		void ManageBioReactors(IBot bot)
		{
			// Garrison spare Initiates in Bio Reactors (+100 power each) when excess power is tight.
			if (powerManager != null && powerManager.ExcessPower >= 200)
				return;

			var reactors = new List<(Actor Actor, Cargo Cargo)>();
			foreach (var tp in world.ActorsWithTrait<Cargo>())
			{
				if (tp.Actor.Owner == player && !tp.Actor.IsDead && tp.Actor.IsInWorld
					&& tp.Actor.Info.Name == "yapowr" && !tp.Trait.IsTraitDisabled && tp.Trait.HasSpace(1))
					reactors.Add((tp.Actor, tp.Trait));
			}

			if (reactors.Count == 0)
				return;

			var spareInitiates = new List<Actor>();
			foreach (var tp in world.ActorsWithTrait<Passenger>())
			{
				var a = tp.Actor;
				if (a.Owner == player && !a.IsDead && a.IsInWorld && a.Info.Name == "init"
					&& a.IsIdle && a.AcceptsOrder("EnterTransport"))
					spareInitiates.Add(a);
			}

			// Keep at least 2 Initiates outside for defense/garrisons unless in active low power.
			var reserve = powerManager != null && powerManager.ExcessPower < 0 ? 0 : 2;
			var available = spareInitiates.Count - reserve;
			if (available <= 0)
				return;

			var assigned = 0;
			var maxPerScan = powerManager != null && powerManager.ExcessPower < 0 ? 3 : 1;
			foreach (var (reactor, cargo) in reactors)
			{
				if (assigned >= available || assigned >= maxPerScan)
					break;

				var inf = spareInitiates[assigned];
				var mobile = inf.TraitOrDefault<Mobile>();
				if (mobile != null && pathFinder != null
					&& !Common.Util.AdjacentCells(world, Target.FromActor(reactor))
						.Any(c => pathFinder.PathMightExistForLocomotorBlockedByImmovable(mobile.Locomotor, inf.Location, c)))
					continue;

				bot.QueueOrder(new Order("EnterTransport", inf, Target.FromActor(reactor), false)
				{
					SuppressVisualFeedback = true
				});
				assigned++;
			}
		}

		void ManageBattleFortresses(IBot bot)
		{
			var fortresses = new List<(Actor Actor, Cargo Cargo)>();
			foreach (var tp in world.ActorsWithTrait<Cargo>())
			{
				if (tp.Actor.Owner == player && !tp.Actor.IsDead && tp.Actor.IsInWorld
					&& tp.Actor.Info.Name == "bfrt" && !tp.Trait.IsTraitDisabled && tp.Trait.HasSpace(1))
					fortresses.Add((tp.Actor, tp.Trait));
			}

			if (fortresses.Count == 0)
				return;

			var candidates = new List<Actor>();
			foreach (var tp in world.ActorsWithTrait<Passenger>())
			{
				var a = tp.Actor;
				if (a.Owner == player && !a.IsDead && a.IsInWorld
					&& a.IsIdle && a.AcceptsOrder("EnterTransport")
					&& (a.Info.Name is "ggi" or "e1" or "snipe" or "cleg" or "ghost"))
					candidates.Add(a);
			}

			var spare = candidates.Count - 2;
			if (spare <= 0)
				return;

			var rangeSq = WDist.FromCells(16).LengthSquared;
			var used = new HashSet<Actor>();
			foreach (var (fortress, cargo) in fortresses)
			{
				if (spare <= 0)
					break;

				var freeSlots = cargo.Info.MaxWeight - cargo.PassengerCount;
				if (freeSlots <= 0)
					continue;

				// Prefer GGIs and GIs closest to the Battle Fortress.
				var closest = candidates
					.Where(c => !used.Contains(c)
						&& cargo.HasSpace(c.Trait<Passenger>().Info.Weight)
						&& (c.CenterPosition - fortress.CenterPosition).HorizontalLengthSquared <= rangeSq)
					.OrderBy(c => c.Info.Name == "ggi" ? 0 : (c.Info.Name == "snipe" || c.Info.Name == "cleg" ? 1 : 2))
					.ThenBy(c => (c.CenterPosition - fortress.CenterPosition).HorizontalLengthSquared)
					.Take(Math.Min(freeSlots, 2))
					.ToList();

				foreach (var inf in closest)
				{
					if (spare <= 0)
						break;

					bot.QueueOrder(new Order("EnterTransport", inf, Target.FromActor(fortress), false)
					{
						SuppressVisualFeedback = true
					});
					used.Add(inf);
					spare--;
				}
			}
		}

		void ManageTankBunkers(IBot bot)
		{
			var emptyBunkers = new List<(Actor Actor, Cargo Cargo)>();
			foreach (var tp in world.ActorsWithTrait<Cargo>())
			{
				if (tp.Actor.Owner == player && !tp.Actor.IsDead && tp.Actor.IsInWorld
					&& tp.Actor.Info.Name == "natbnk" && !tp.Trait.IsTraitDisabled && tp.Trait.IsEmpty())
					emptyBunkers.Add((tp.Actor, tp.Trait));
			}

			if (emptyBunkers.Count == 0)
				return;

			var bunkerableTanks = new List<(Actor Actor, Passenger Passenger)>();
			foreach (var tp in world.ActorsWithTrait<Passenger>())
			{
				var a = tp.Actor;
				if (a.Owner == player && !a.IsDead && a.IsInWorld
					&& a.IsIdle && a.AcceptsOrder("EnterTransport")
					&& a.Info.HasTraitInfo<AttackBaseInfo>()
					&& (a.Info.Name is "ltnk" or "ytnk" or "mtnk" or "htnk" or "tnkd" or "ttnk" or "apoc" or "sref" or "mgtk" or "robo"))
					bunkerableTanks.Add((a, tp.Trait));
			}

			// Keep at least 1 mobile tank outside bunkers for mobile defense and attacks.
			var spare = bunkerableTanks.Count - 1;
			if (spare <= 0)
				return;

			var rangeSq = WDist.FromCells(22).LengthSquared;
			var used = new HashSet<Actor>();
			foreach (var (bunker, cargo) in emptyBunkers)
			{
				if (spare <= 0)
					break;

				var tank = bunkerableTanks
					.Where(t => !used.Contains(t.Actor)
						&& cargo.Info.Types.Contains(t.Passenger.Info.CargoType)
						&& cargo.HasSpace(t.Passenger.Info.Weight)
						&& (t.Actor.CenterPosition - bunker.CenterPosition).HorizontalLengthSquared <= rangeSq)
					.MinByOrDefault(t => (t.Actor.CenterPosition - bunker.CenterPosition).HorizontalLengthSquared).Actor;

				if (tank == null)
					continue;

				bot.QueueOrder(new Order("EnterTransport", tank, Target.FromActor(bunker), false)
				{
					SuppressVisualFeedback = true
				});
				used.Add(tank);
				spare--;
			}
		}

		void ManageDesolatorDeployment(IBot bot)
		{
			var deployRange = WDist.FromCells(6);
			var undeployRange = WDist.FromCells(8);
			var friendlySafeRangeSq = WDist.FromCells(4).LengthSquared;

			foreach (var tp in world.ActorsWithTrait<GrantConditionOnDeploy>())
			{
				var actor = tp.Actor;
				var deploy = tp.Trait;
				if (actor.Owner != player || actor.IsDead || !actor.IsInWorld || actor.Info.Name != "deso")
					continue;

				if (deploy.IsTraitDisabled || deploy.IsTraitPaused)
					continue;

				var isDeployed = deploy.DeployState == DeployState.Deployed;
				var scanRange = isDeployed ? undeployRange : deployRange;
				var enemyGroundNearby = false;
				var friendlyInfantryTooClose = false;
				var actorPos = actor.CenterPosition;

				foreach (var a in world.FindActorsInCircle(actorPos, scanRange))
				{
					if (a == actor || a.IsDead)
						continue;

					if (!enemyGroundNearby && a.AppearsHostileTo(actor)
						&& a.Info.HasTraitInfo<MobileInfo>() && !a.Info.HasTraitInfo<AircraftInfo>())
					{
						enemyGroundNearby = true;
					}
					else if (!friendlyInfantryTooClose && a.AppearsFriendlyTo(actor)
						&& (a.CenterPosition - actorPos).HorizontalLengthSquared <= friendlySafeRangeSq
						&& a.GetEnabledTargetTypes().Overlaps(InfantryTargetType))
					{
						friendlyInfantryTooClose = true;
					}

					if (enemyGroundNearby && friendlyInfantryTooClose)
						break;
				}

				if (deploy.DeployState == DeployState.Undeployed && enemyGroundNearby && !friendlyInfantryTooClose)
					bot.QueueOrder(new Order("GrantConditionOnDeploy", actor, false) { SuppressVisualFeedback = true });
				else if (isDeployed && (!enemyGroundNearby || friendlyInfantryTooClose))
					bot.QueueOrder(new Order("GrantConditionOnDeploy", actor, false) { SuppressVisualFeedback = true });
			}
		}

		void ManageGIDeployment(IBot bot)
		{
			var center = baseCenter != CPos.Zero ? baseCenter : player.HomeLocation;
			var basePos = world.Map.CenterOfCell(center);
			var baseRangeSq = WDist.FromCells(18).LengthSquared;
			var giDeployRange = WDist.FromCells(6);
			var giUndeployRange = WDist.FromCells(8);
			var ggiDeployRange = WDist.FromCells(7);
			var ggiUndeployRange = WDist.FromCells(9);

			foreach (var tp in world.ActorsWithTrait<GrantConditionOnDeploy>())
			{
				var actor = tp.Actor;
				var deploy = tp.Trait;
				if (actor.Owner != player || actor.IsDead || !actor.IsInWorld)
					continue;

				var isGI = actor.Info.Name == "e1";
				var isGGI = actor.Info.Name == "ggi";
				if (!isGI && !isGGI)
					continue;

				if (deploy.IsTraitDisabled || deploy.IsTraitPaused)
					continue;

				var isDeployed = deploy.DeployState == DeployState.Deployed;
				if (isGI)
				{
					var nearBase = (actor.CenterPosition - basePos).HorizontalLengthSquared <= baseRangeSq;
					var scanRange = isDeployed ? giUndeployRange : giDeployRange;
					var enemyInRange = false;
					foreach (var a in world.FindActorsInCircle(actor.CenterPosition, scanRange))
					{
						if (!a.IsDead && a.AppearsHostileTo(actor)
							&& a.Info.HasTraitInfo<ITargetableInfo>() && !a.Info.HasTraitInfo<AircraftInfo>())
						{
							enemyInRange = true;
							break;
						}
					}

					if (deploy.DeployState == DeployState.Undeployed && nearBase && actor.IsIdle && enemyInRange)
						bot.QueueOrder(new Order("GrantConditionOnDeploy", actor, false) { SuppressVisualFeedback = true });
					else if (isDeployed && !enemyInRange)
						bot.QueueOrder(new Order("GrantConditionOnDeploy", actor, false) { SuppressVisualFeedback = true });
				}
				else
				{
					// Guardian GI: deploy to fire anti-armor & anti-air Guardian Missiles when vehicles or aircraft are in range.
					var scanRange = isDeployed ? ggiUndeployRange : ggiDeployRange;
					var vehicleOrAirInRange = false;
					foreach (var a in world.FindActorsInCircle(actor.CenterPosition, scanRange))
					{
						if (!a.IsDead && a.AppearsHostileTo(actor)
							&& a.GetEnabledTargetTypes().Overlaps(VehicleOrAirTargetType))
						{
							vehicleOrAirInRange = true;
							break;
						}
					}

					if (deploy.DeployState == DeployState.Undeployed && vehicleOrAirInRange)
						bot.QueueOrder(new Order("GrantConditionOnDeploy", actor, false) { SuppressVisualFeedback = true });
					else if (isDeployed && !vehicleOrAirInRange)
						bot.QueueOrder(new Order("GrantConditionOnDeploy", actor, false) { SuppressVisualFeedback = true });
				}
			}
		}

		void ManageSiegeChoppers(IBot bot)
		{
			var artilleryRange = WDist.FromCells(12);
			var artilleryKeepRange = WDist.FromCells(13);
			var minDangerRangeSq = WDist.FromCells(4).LengthSquared;

			foreach (var tp in world.ActorsWithTrait<GrantConditionOnDeploy>())
			{
				var actor = tp.Actor;
				var deploy = tp.Trait;
				if (actor.Owner != player || actor.IsDead || !actor.IsInWorld || actor.Info.Name != "schp")
					continue;

				if (deploy.IsTraitDisabled || deploy.IsTraitPaused)
					continue;

				var isDeployed = deploy.DeployState == DeployState.Deployed;
				var scanRange = isDeployed ? artilleryKeepRange : artilleryRange;
				var hasArtilleryTarget = false;
				var closeThreat = false;
				var pos = actor.CenterPosition;

				foreach (var a in world.FindActorsInCircle(pos, scanRange))
				{
					if (a.IsDead || !a.AppearsHostileTo(actor) || a.Info.HasTraitInfo<AircraftInfo>() || !a.Info.HasTraitInfo<ITargetableInfo>())
						continue;

					var distSq = (a.CenterPosition - pos).HorizontalLengthSquared;
					if (distSq <= minDangerRangeSq && a.Info.HasTraitInfo<AttackBaseInfo>())
						closeThreat = true;

					if (a.Info.HasTraitInfo<BuildingInfo>() || distSq >= minDangerRangeSq)
						hasArtilleryTarget = true;
				}

				if (deploy.DeployState == DeployState.Undeployed && hasArtilleryTarget && !closeThreat)
				{
					var cell = actor.Location;
					if (world.Map.Contains(cell)
						&& (deploy.Info.AllowedTerrainTypes.Count == 0 || deploy.Info.AllowedTerrainTypes.Contains(world.Map.GetTerrainInfo(cell).Type)))
						bot.QueueOrder(new Order("GrantConditionOnDeploy", actor, false) { SuppressVisualFeedback = true });
				}
				else if (isDeployed && (!hasArtilleryTarget || closeThreat))
				{
					bot.QueueOrder(new Order("GrantConditionOnDeploy", actor, false) { SuppressVisualFeedback = true });
				}
			}
		}

		void ManageTimedDeployAbilities(IBot bot)
		{
			foreach (var tp in world.ActorsWithTrait<GrantTimedConditionOnDeploy>())
			{
				var actor = tp.Actor;
				var timed = tp.Trait;
				if (actor.Owner != player || actor.IsDead || !actor.IsInWorld)
					continue;

				if (timed.IsTraitDisabled || timed.IsTraitPaused || !timed.IsReady)
					continue;

				var name = actor.Info.Name;
				if (name == "yuri")
				{
					// PsiWave vaporizes ALL nearby infantry (including friendlies), so check friendly clearance.
					var hostileInfantry = 0;
					var friendlyInfantry = 0;
					foreach (var a in world.FindActorsInCircle(actor.CenterPosition, WDist.FromCells(3)))
					{
						if (a == actor || a.IsDead || !a.GetEnabledTargetTypes().Overlaps(InfantryTargetType))
							continue;

						if (a.AppearsHostileTo(actor))
							hostileInfantry++;
						else if (a.AppearsFriendlyTo(actor))
							friendlyInfantry++;
					}

					if (hostileInfantry >= 2 && friendlyInfantry == 0)
						bot.QueueOrder(new Order("GrantTimedConditionOnDeploy", actor, false) { SuppressVisualFeedback = true });
				}
				else if (name == "yuripr")
				{
					// SuperPsiWave damages only enemies within 5 cells (safe for friendlies).
					var hostileCount = 0;
					foreach (var a in world.FindActorsInCircle(actor.CenterPosition, WDist.FromCells(5)))
					{
						if (a.IsDead || !a.AppearsHostileTo(actor) || a.Info.HasTraitInfo<AircraftInfo>() || a.Info.HasTraitInfo<BuildingInfo>())
							continue;

						hostileCount++;
						if (hostileCount >= 2)
							break;
					}

					if (hostileCount >= 2)
						bot.QueueOrder(new Order("GrantTimedConditionOnDeploy", actor, false) { SuppressVisualFeedback = true });
				}
				else if (name == "caos")
				{
					// Chaos Gas affects allies too; deploy when >= 2 berserkable enemies and 0 berserkable friendlies are in 3 cells.
					var hostileTargets = 0;
					var friendlyTargets = 0;
					foreach (var a in world.FindActorsInCircle(actor.CenterPosition, WDist.FromCells(3)))
					{
						if (a == actor || a.IsDead || !a.Info.HasTraitInfo<BerserkableInfo>())
							continue;

						if (a.AppearsHostileTo(actor))
							hostileTargets++;
						else if (a.AppearsFriendlyTo(actor))
							friendlyTargets++;
					}

					if (hostileTargets >= 2 && friendlyTargets == 0)
						bot.QueueOrder(new Order("GrantTimedConditionOnDeploy", actor, false) { SuppressVisualFeedback = true });
				}
			}
		}

		void ManageServiceDepotRepairs(IBot bot)
		{
			if (playerResources != null && playerResources.GetCashAndResources() < 400)
				return;

			var depots = new List<Actor>();
			foreach (var tp in world.ActorsWithTrait<RepairsUnits>())
			{
				if (tp.Actor.Owner == player && !tp.Actor.IsDead && tp.Actor.IsInWorld
					&& tp.Actor.Info.HasTraitInfo<BuildingInfo>()
					&& (tp.Actor.Info.Name is "gadept" or "nadept" or "caoutp"))
					depots.Add(tp.Actor);
			}

			if (depots.Count == 0)
				return;

			var rangeSq = WDist.FromCells(22).LengthSquared;
			var sent = 0;
			foreach (var tp in world.ActorsWithTrait<Repairable>())
			{
				if (sent >= 2)
					break;

				var unit = tp.Actor;
				if (unit.Owner != player || unit.IsDead || !unit.IsInWorld || !unit.IsIdle || !unit.AcceptsOrder("Repair"))
					continue;

				var health = unit.TraitOrDefault<IHealth>();
				if (health == null || health.MaxHP <= 0 || health.HP * 100 >= health.MaxHP * 60)
					continue;

				Actor matchingDepot = null;
				var bestDistSq = rangeSq;
				foreach (var depot in depots)
				{
					if (!tp.Trait.Info.RepairActors.Contains(depot.Info.Name))
						continue;

					var distSq = (unit.CenterPosition - depot.CenterPosition).HorizontalLengthSquared;
					if (distSq <= bestDistSq)
					{
						bestDistSq = distSq;
						matchingDepot = depot;
					}
				}

				if (matchingDepot == null)
					continue;

				var mobile = unit.TraitOrDefault<Mobile>();
				var depotPadCell = world.Map.CellContaining(matchingDepot.CenterPosition);
				if (mobile != null && pathFinder != null
					&& !pathFinder.PathMightExistForLocomotorBlockedByImmovable(mobile.Locomotor, unit.Location, depotPadCell))
					continue;

				bot.QueueOrder(new Order("Repair", unit, Target.FromActor(matchingDepot), false)
				{
					SuppressVisualFeedback = true
				});
				sent++;
			}
		}

		void ManageGrinderRecycling(IBot bot)
		{
			var grinders = new List<(Actor Actor, Grinder Grinder)>();
			foreach (var tp in world.ActorsWithTrait<Grinder>())
			{
				if (tp.Actor.Owner == player && !tp.Actor.IsDead && tp.Actor.IsInWorld && !tp.Trait.IsTraitDisabled)
					grinders.Add((tp.Actor, tp.Trait));
			}

			if (grinders.Count == 0)
				return;

			var rangeSq = WDist.FromCells(18).LengthSquared;
			var sent = 0;

			// Recycle nearby mind-controlled enemy units for 100% credits and to free Mastermind/Psychic Tower MC slots.
			foreach (var tp in world.ActorsWithTrait<MindControllable>())
			{
				if (sent >= 2)
					break;

				var unit = tp.Actor;
				if (unit.Owner != player || unit.IsDead || !unit.IsInWorld || tp.Trait.Master == null || tp.Trait.Master.Owner != player)
					continue;

				var grindable = unit.TraitOrDefault<Grindable>();
				if (grindable == null || grindable.IsTraitDisabled || !unit.AcceptsOrder(Grindable.OrderName))
					continue;

				if (!unit.IsIdle && unit.CurrentActivity?.GetType().Name == "EnterGrinder")
					continue;

				Actor bestGrinder = null;
				var bestDistSq = rangeSq;
				foreach (var (grinderActor, grinderTrait) in grinders)
				{
					if (!grinderTrait.CanAccept(grinderActor, unit))
						continue;

					var distSq = (unit.CenterPosition - grinderActor.CenterPosition).HorizontalLengthSquared;
					if (distSq <= bestDistSq)
					{
						bestDistSq = distSq;
						bestGrinder = grinderActor;
					}
				}

				if (bestGrinder == null)
					continue;

				var mobile = unit.TraitOrDefault<Mobile>();
				if (mobile != null && pathFinder != null
					&& !Common.Util.AdjacentCells(world, Target.FromActor(bestGrinder))
						.Any(c => pathFinder.PathMightExistForLocomotorBlockedByImmovable(mobile.Locomotor, unit.Location, c)))
					continue;

				bot.QueueOrder(new Order(Grindable.OrderName, unit, Target.FromActor(bestGrinder), false)
				{
					SuppressVisualFeedback = true
				});
				sent++;
			}
		}

		void ManageSpies(IBot bot)
		{
			if (Info.MaxSpies <= 0)
				return;

			var ownSpies = new List<(Actor Actor, Infiltrates Infiltrates, Disguise Disguise)>();
			foreach (var tp in world.ActorsWithTrait<Infiltrates>())
			{
				if (tp.Actor.Owner == player && !tp.Actor.IsDead && tp.Actor.IsInWorld && !tp.Trait.IsTraitDisabled)
					ownSpies.Add((tp.Actor, tp.Trait, tp.Actor.TraitOrDefault<Disguise>()));
			}

			// 1. Direct existing Spies to disguise as enemy infantry and infiltrate high-value enemy structures.
			foreach (var (spy, infiltrates, disguise) in ownSpies)
			{
				if (disguise != null && !disguise.Disguised)
				{
					Actor disguiseTarget = null;
					var bestDistSq = long.MaxValue;
					foreach (var a in world.ActorsHavingTrait<Mobile>())
					{
						if (a.IsDead || !a.IsInWorld || !a.AppearsHostileTo(player.PlayerActor))
							continue;

						if (a.Info.Name == "dog" || !a.GetEnabledTargetTypes().Overlaps(InfantryTargetType))
							continue;

						var distSq = (a.CenterPosition - spy.CenterPosition).HorizontalLengthSquared;
						if (distSq < bestDistSq)
						{
							bestDistSq = distSq;
							disguiseTarget = a;
						}
					}

					if (disguiseTarget != null)
					{
						bot.QueueOrder(new Order("Disguise", spy, Target.FromActor(disguiseTarget), false)
						{
							SuppressVisualFeedback = true
						});
					}
				}

				if (!spy.IsIdle)
					continue;

				var mobile = spy.TraitOrDefault<Mobile>();
				Actor bestBuilding = null;
				var bestScore = int.MinValue;

				foreach (var b in world.ActorsHavingTrait<Building>())
				{
					if (b.IsDead || !b.IsInWorld || player.RelationshipWith(b.Owner) != PlayerRelationship.Enemy)
						continue;

					var target = Target.FromActor(b);
					if (!infiltrates.CanInfiltrateTarget(spy, target))
						continue;

					if (mobile != null && pathFinder != null
						&& !Common.Util.AdjacentCells(world, target)
							.Any(c => pathFinder.PathMightExistForLocomotorBlockedByImmovable(mobile.Locomotor, spy.Location, c)))
						continue;

					var score = ScoreSpyTarget(b);

					// Penalize targets guarded by enemy Attack Dogs or Psychic Sensors/Towers.
					foreach (var guard in world.FindActorsInCircle(b.CenterPosition, WDist.FromCells(7)))
					{
						if (guard.IsDead || player.RelationshipWith(guard.Owner) != PlayerRelationship.Enemy)
							continue;

						if (guard.Info.Name == "dog" || guard.Info.HasTraitInfo<RevealsDisguiseInfo>())
							score -= 2000;
					}

					if (score > bestScore)
					{
						bestScore = score;
						bestBuilding = b;
					}
				}

				if (bestBuilding != null)
				{
					bot.QueueOrder(new Order("Infiltrate", spy, Target.FromActor(bestBuilding), false)
					{
						SuppressVisualFeedback = true
					});
				}
			}

			// 2. Periodically train a Spy when Battle Lab is online and cash is healthy.
			spyRequestCooldownTicks -= Info.ScanInterval;
			if (spyRequestCooldownTicks > 0 || ownSpies.Count >= Info.MaxSpies)
				return;

			if (playerResources != null && playerResources.GetCashAndResources() < 2000)
				return;

			var unitBuilder = requestUnitProduction.FirstEnabledTraitOrDefault();
			if (unitBuilder == null || ownSpies.Count + unitBuilder.RequestedProductionCount(bot, "spy") >= Info.MaxSpies)
				return;

			var queues = AIUtils.FindQueuesByCategory(player)["Infantry"];
			foreach (var q in queues)
			{
				if (q.BuildableItems().Any(b => b.Name == "spy"))
				{
					unitBuilder.RequestUnitProduction(bot, "spy");
					spyRequestCooldownTicks = 3000;
					return;
				}
			}
		}

		static int ScoreSpyTarget(Actor building)
		{
			return building.Info.Name switch
			{
				"gatech" or "natech" or "yatech" => 4000,
				"gaweat" or "gacsph" or "nairon" or "namisl" or "yagntc" or "yappet" => 3500,
				"garefn" or "narefn" or "yarefn" => 3000,
				"gaweap" or "naweap" or "yaweap" => 2600,
				"nanrct" or "gapowr" or "napowr" or "yapowr" => 2200,
				"gapile" or "nahand" or "yabrck" => 1800,
				_ => 1000
			};
		}

		void RequestSubFactionUnique(IBot bot)
		{
			if (!SubFactionUniqueUnits.TryGetValue(player.Faction.InternalName, out var uniqueActor))
				return;

			var unitBuilder = requestUnitProduction.FirstEnabledTraitOrDefault();
			if (unitBuilder == null || unitBuilder.RequestedProductionCount(bot, uniqueActor) > 0)
				return;

			var queues = AIUtils.FindQueuesByCategory(player);
			foreach (var group in queues)
			{
				foreach (var q in group)
				{
					if (q.BuildableItems().Any(b => b.Name == uniqueActor))
					{
						unitBuilder.RequestUnitProduction(bot, uniqueActor);
						return;
					}
				}
			}
		}
	}
}
