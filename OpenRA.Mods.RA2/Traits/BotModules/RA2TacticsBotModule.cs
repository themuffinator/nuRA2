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
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Pathfinder;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits.BotModules
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Coordinates RA2 and Yuri's Revenge AI tactics: adaptive counter-building, Engineer requests, " +
		"GI/GGI/Desolator/Siege Chopper deployment, Yuri/Chaos timed abilities, Yuri Slave Miner lifecycle, " +
		"Bio Reactor/Battle Fortress/Tank Bunker/IFV crew loading, Repair IFV support, Tesla Trooper coil charging, " +
		"Chrono Legionnaire blinking, Mastermind overload protection, glass-cannon tactical retreat, Service Depot repairs, " +
		"Grinder recycling, Spy raids, emergency salvage, and sub-faction unique production.")]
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

		[Desc("Allow Allied AI to load Engineers/specialists into empty IFVs and dispatch Repair IFVs to damaged vehicles.")]
		public readonly bool EnableIfvTactics = true;

		[Desc("Allow Soviet AI to send nearby Tesla Troopers to power or overcharge friendly Tesla Coils.")]
		public readonly bool EnableTeslaCoilCharging = true;

		[Desc("Allow Allied Chrono Legionnaires and Chrono Commandos to teleport-ambush high-value targets and blink away when wounded.")]
		public readonly bool EnableChronoTeleportTactics = true;

		[Desc("Pull critically wounded glass-cannon and hero units back toward friendly base, Service Depots, or Hospitals.")]
		public readonly bool EnableTacticalRetreat = true;

		[Desc("Analyze visible enemy forces and dynamically request counter units and base defenses.")]
		public readonly bool EnableAdaptiveCounters = true;

		[Desc("Ticks between adaptive counter-building responses.")]
		public readonly int CounterResponseInterval = 375;

		[Desc("Send heavily damaged idle friendly vehicles near base to Service Depots for repair.")]
		public readonly bool EnableServiceDepotRepair = true;

		[Desc("Send nearby mind-controlled enemy units into friendly Yuri Grinders for credits and slot recovery.")]
		public readonly bool EnableGrinderRecycling = true;

		[Desc("Allow Allied AI to train, disguise, and infiltrate enemy high-value structures with Spies.")]
		public readonly bool EnableSpyInfiltration = false;

		[Desc("Maximum simultaneous active Spies for infiltration raids.")]
		public readonly int MaxSpies = 1;

		[Desc("Allow emergency salvage selling of doomed non-essential structures right before destruction.")]
		public readonly bool EnableEmergencySalvage = false;

		[Desc("Enable specialist combat micro for C4 commandos, Boris, Yuri Prime, Terror Drones, Magnetrons, and Demo units.")]
		public readonly bool EnableSpecialistTactics = true;

		[Desc("Ticks between sub-faction unique unit production nudges (0 disables).")]
		public readonly int SubFactionRequestInterval = 1200;

		public override object Create(ActorInitializer init) { return new RA2TacticsBotModule(init.Self, this); }
	}

	public sealed class RA2TacticsBotModule : ConditionalTrait<RA2TacticsBotModuleInfo>,
		IBotTick, IBotPositionsUpdated, IBotRespondToAttack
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

		static readonly string[] AntiAirDefenseTypes = ["nasam", "naflak", "yaggun"];
		static readonly string[] AntiAirUnitTypes = ["fv", "ggi", "htk", "flakt", "ytnk"];
		static readonly string[] AntiArmorDefenseTypes = ["atesla", "tesla", "gtgcan", "yapsyt"];
		static readonly string[] AntiArmorUnitTypes = ["tnkd", "ggi", "apoc", "htnk", "mtnk", "ltnk", "yuri"];
		static readonly string[] AntiInfantryDefenseTypes = ["gapill", "nalasr", "yaggun"];
		static readonly string[] AntiInfantryUnitTypes = ["snipe", "deso", "virus", "htk", "ytnk", "dog"];
		static readonly string[] AntiSubUnitTypes = ["dest", "dlph", "sub", "bsub"];

		static readonly BitSet<TargetableType> InfantryTargetType = new("Infantry");
		static readonly BitSet<TargetableType> VehicleOrAirTargetType = new("Vehicle", "Air");
		static readonly BitSet<TargetableType> RepairTargetType = new("Repair");
		static readonly BitSet<TargetableType> MindControlTargetType = new("MindControl");
		static readonly BitSet<TargetableType> ParasiteVehicleTargetType = new("ParasiteVehicle");

		readonly World world;
		readonly Player player;

		// Reusable single-pass snapshot buffers to eliminate per-scan GC allocations.
		readonly List<(Actor Actor, SlaveMiner Miner)> ownDeployedMiners = [];
		readonly List<Actor> ownMobileMiners = [];
		readonly List<(Actor Actor, GrantConditionOnDeploy Deploy)> ownDesolators = [];
		readonly List<(Actor Actor, GrantConditionOnDeploy Deploy)> ownDeployableGIs = [];
		readonly List<(Actor Actor, GrantConditionOnDeploy Deploy)> ownSiegeChoppers = [];
		readonly List<(Actor Actor, GrantTimedConditionOnDeploy Timed)> ownTimedDeployers = [];
		readonly List<(Actor Actor, Cargo Cargo)> ownBioReactors = [];
		readonly List<(Actor Actor, Cargo Cargo)> ownBattleFortresses = [];
		readonly List<(Actor Actor, Cargo Cargo)> ownTankBunkers = [];
		readonly List<(Actor Actor, Cargo Cargo)> ownEmptyIfvs = [];
		readonly List<Actor> ownRepairIfvs = [];
		readonly List<(Actor Actor, TeslaChargeable Chargeable)> ownTeslaCoils = [];
		readonly List<Actor> ownTeslaTroopers = [];
		readonly List<(Actor Actor, MindController Controller)> ownMasterminds = [];
		readonly List<(Actor Actor, ChronoTeleport Chrono)> ownChronoUnits = [];
		readonly List<(Actor Actor, IHealth Health)> ownRetreatCandidates = [];
		readonly List<(Actor Actor, Repairable Repairable, IHealth Health, bool IsParasitized)> ownDamagedVehicles = [];
		readonly List<Actor> ownDepots = [];
		readonly List<Actor> ownHospitals = [];
		readonly List<(Actor Actor, Grinder Grinder)> ownGrinders = [];
		readonly List<(Actor Actor, MindControllable MindControllable)> ownMindControlledSlaves = [];
		readonly List<(Actor Actor, Infiltrates Infiltrates, Disguise Disguise)> ownSpies = [];
		readonly List<(Actor Actor, Passenger Passenger)> ownIdlePassengers = [];
		readonly List<Actor> ownSalvageCandidates = [];
		readonly List<Actor> ownC4Commandos = [];
		readonly List<Actor> ownBorisUnits = [];
		readonly List<(Actor Actor, MindController Controller)> ownYuriPrimes = [];
		readonly List<Actor> ownTerrorDrones = [];
		readonly List<Actor> ownMagnetrons = [];
		readonly List<Actor> ownDemoUnits = [];
		readonly List<Actor> ownIvanBombers = [];
		readonly List<Actor> ownIdleDogs = [];
		readonly List<Actor> ownIdleEngineers = [];
		readonly List<Actor> ownBombedActors = [];
		readonly List<(Actor Actor, int Score)> ownCriticalRepairBuildings = [];
		readonly List<WPos> ownBaseAnchors = [];
		readonly List<Actor> enemyBuildings = [];
		readonly List<Actor> enemyInfantry = [];
		readonly List<Actor> visibleEnemyTargets = [];
		readonly List<Actor> visibleEnemyVehicles = [];
		readonly List<Actor> visibleEnemyInfantry = [];
		readonly HashSet<Actor> usedActors = [];
		readonly HashSet<CPos> reservedDeploySpots = [];
		readonly HashSet<CPos> ownFactoryExitCells = [];
		readonly List<CPos> minerPerimeterBuffer = [];
		readonly List<CPos> minerFootprintBuffer = [];
		readonly Dictionary<Actor, CPos> pendingMinerDeployTargets = [];
		readonly List<(CPos Cell, int Score)> candidateMinerCenters = [];
		readonly Dictionary<Actor, int> retreatCooldownUntil = [];
		readonly List<Actor> staleCooldownKeys = [];
		readonly HashSet<Actor> salvagedBuildings = [];
		readonly Dictionary<string, List<ProductionQueue>> queuesByCategoryBuffer = [];

		IBotRequestUnitProduction[] requestUnitProduction;
		IBotRequestBuildingProduction[] requestBuildingProduction;
		IBotRequestPauseBaseBuilding[] pauseBaseBuilding;
		PlayerResources playerResources;
		PowerManager powerManager;
		IResourceLayer resourceLayer;
		IPathFinder pathFinder;
		ResourceMapBotModule resourceMapModule;
		Locomotor slaveLocomotor;
		Locomotor slaveMinerLocomotor;
		bool minerLocomotorsResolved;
		bool shortGame;

		CPos baseCenter;
		int scanTicks;
		int magnetronHoldTicks;
		int subFactionTicks;
		int spyRequestCooldownTicks;
		int counterCooldownTicks;
		int slaveMinerRequestCooldownTicks;
		int scanCount;
		int lastAirRaidExpediteTick = int.MinValue / 2;
		bool firstTick = true;
		bool hasOwnMagnetrons;

		// Single-pass summary counters refreshed each tactical scan.
		bool hasNeutralTech;
		bool hasNavalYard;
		bool anyParasitizedVehicle;
		int ownEngineerCount;
		int ownRequiredShortGameBuildings;
		int ownAntiAirCount;
		int ownAntiArmorCount;
		int ownAntiInfantryCount;
		int ownAntiSubCount;
		int visibleEnemyAirThreat;
		int visibleEnemyArmorThreat;
		int visibleEnemyInfantryThreat;
		int visibleEnemySubThreat;

		public RA2TacticsBotModule(Actor self, RA2TacticsBotModuleInfo info)
			: base(info)
		{
			world = self.World;
			player = self.Owner;
		}

		protected override void Created(Actor self)
		{
			requestUnitProduction = self.TraitsImplementing<IBotRequestUnitProduction>().ToArray();
			requestBuildingProduction = self.TraitsImplementing<IBotRequestBuildingProduction>().ToArray();
			pauseBaseBuilding = self.TraitsImplementing<IBotRequestPauseBaseBuilding>().ToArray();
			playerResources = self.Owner.PlayerActor.TraitOrDefault<PlayerResources>();
			powerManager = self.Owner.PlayerActor.TraitOrDefault<PowerManager>();
			resourceLayer = world.WorldActor.TraitOrDefault<IResourceLayer>();
			pathFinder = world.WorldActor.TraitOrDefault<IPathFinder>();
			shortGame = world.WorldActor.TraitOrDefault<MapOptions>()?.ShortGame ?? false;
			base.Created(self);
		}

		protected override void TraitEnabled(Actor self)
		{
			scanTicks = world.LocalRandom.Next(0, Math.Max(1, Info.ScanInterval));
			subFactionTicks = Info.SubFactionRequestInterval > 0
				? world.LocalRandom.Next(Info.SubFactionRequestInterval / 2, Info.SubFactionRequestInterval)
				: 0;
			spyRequestCooldownTicks = 2500;
			slaveMinerRequestCooldownTicks = 0;
			counterCooldownTicks = Info.CounterResponseInterval > 0
				? world.LocalRandom.Next(0, Math.Max(1, Info.ScanInterval))
				: 0;
		}

		void IBotPositionsUpdated.UpdatedBaseCenter(CPos newLocation)
		{
			baseCenter = newLocation;
		}

		void IBotPositionsUpdated.UpdatedDefenseCenter(CPos newLocation) { }

		void IBotRespondToAttack.RespondToAttack(IBot bot, Actor self, AttackInfo e)
		{
			if (!Info.EnableAdaptiveCounters || player.WinState != WinState.Undefined || IsLastStandActive())
				return;

			if (world.WorldTick - lastAirRaidExpediteTick < Math.Max(Info.ScanInterval, Info.CounterResponseInterval))
				return;

			var attacker = AIUtils.ResolveSpatialAttacker(e.Attacker);
			if (attacker == null || !attacker.AppearsHostileTo(self) || !AIUtils.GetActorMetadata(attacker.Info).IsAircraft)
				return;

			// Expedite the next tactical counter scan when enemy aircraft strike our base
			// so AA defenses and AA units are queued before key factories are bombed out.
			lastAirRaidExpediteTick = world.WorldTick;
			scanTicks = Math.Min(scanTicks, 1);
			counterCooldownTicks = 0;
		}

		bool IsLastStandActive()
		{
			if (pauseBaseBuilding == null)
				return false;

			for (var i = 0; i < pauseBaseBuilding.Length; i++)
				if (pauseBaseBuilding[i].PauseBaseBuilding)
					return true;

			return false;
		}

		void IBotTick.BotTick(IBot bot)
		{
			if (player.WinState != WinState.Undefined)
				return;

			if (firstTick)
			{
				resourceMapModule = player.PlayerActor.TraitsImplementing<ResourceMapBotModule>().FirstOrDefault(t => t.IsTraitEnabled());
				firstTick = false;
			}

			// Fast-cadence micro for Magnetrons actively levitating enemy vehicles so lifted targets are dropped
			// the moment they pass over lethal terrain/structures or approach self-crush range.
			if (Info.EnableSpecialistTactics && hasOwnMagnetrons && --magnetronHoldTicks <= 0)
			{
				magnetronHoldTicks = 8;
				ManageHoldingMagnetrons(bot);
			}

			if (--scanTicks > 0)
				return;

			scanTicks = Math.Max(1, Info.ScanInterval);
			scanCount++;

			var lastStand = IsLastStandActive();
			CollectTacticalSnapshot();

			if (!lastStand)
			{
				ManageTechEngineers(bot);
				if (ownIdleEngineers.Count > 0 && (ownBombedActors.Count > 0 || ownCriticalRepairBuildings.Count > 0))
					ManageEngineerSupport(bot);
			}

			if (Info.EnableSlaveMinerManagement && !lastStand)
				ManageSlaveMiners(bot);

			if (Info.EnableDesolatorDeploy && ownDesolators.Count > 0)
				ManageDesolatorDeployment(bot);

			if (Info.EnableGIDeploy && ownDeployableGIs.Count > 0)
				ManageGIDeployment(bot);

			if (Info.EnableSiegeChopperDeploy && ownSiegeChoppers.Count > 0)
				ManageSiegeChoppers(bot);

			if (Info.EnableTimedDeployAbilities && ownTimedDeployers.Count > 0)
				ManageTimedDeployAbilities(bot);

			if (Info.EnableBioReactorGarrison && ownBioReactors.Count > 0 && !lastStand)
				ManageBioReactors(bot);

			if (Info.EnableBattleFortressLoading && ownBattleFortresses.Count > 0)
				ManageBattleFortresses(bot);

			if (Info.EnableTankBunkerLoading && ownTankBunkers.Count > 0 && !lastStand)
				ManageTankBunkers(bot);

			if (Info.EnableIfvTactics && (ownEmptyIfvs.Count > 0 || ownRepairIfvs.Count > 0))
				ManageIfvTactics(bot);

			if (Info.EnableTeslaCoilCharging && ownTeslaCoils.Count > 0 && ownTeslaTroopers.Count > 0)
				ManageTeslaCoilCharging(bot);

			if (Info.EnableChronoTeleportTactics && ownChronoUnits.Count > 0)
				ManageChronoTeleportTactics(bot);

			if (Info.EnableSpecialistTactics)
				ManageSpecialistTactics(bot);

			if (Info.EnableTacticalRetreat && ownRetreatCandidates.Count > 0 && !lastStand)
				ManageTacticalRetreat(bot);

			if (Info.EnableServiceDepotRepair && (anyParasitizedVehicle || (scanCount & 1) == 0)
				&& ownDepots.Count > 0 && ownDamagedVehicles.Count > 0 && !lastStand)
				ManageServiceDepotRepairs(bot);

			if (Info.EnableGrinderRecycling && (ownGrinders.Count > 0 || ownMasterminds.Count > 0))
				ManageGrinderAndMastermindSafety(bot);

			if (Info.EnableSpyInfiltration && !lastStand)
				ManageSpies(bot);

			if (Info.EnableEmergencySalvage && ownSalvageCandidates.Count > 0 && !lastStand)
				ManageEmergencySalvage(bot);

			if (Info.EnableAdaptiveCounters && !lastStand)
			{
				counterCooldownTicks -= Info.ScanInterval;
				if (counterCooldownTicks <= 0)
				{
					counterCooldownTicks = Math.Max(Info.ScanInterval, Info.CounterResponseInterval);
					ManageAdaptiveCounters(bot);
				}
			}

			if (Info.SubFactionRequestInterval > 0 && !lastStand)
			{
				subFactionTicks -= Info.ScanInterval;
				if (subFactionTicks <= 0)
				{
					subFactionTicks = Info.SubFactionRequestInterval;
					RequestSubFactionUnique(bot);
				}
			}
		}

		void CollectTacticalSnapshot()
		{
			ownDeployedMiners.Clear();
			ownMobileMiners.Clear();
			ownDesolators.Clear();
			ownDeployableGIs.Clear();
			ownSiegeChoppers.Clear();
			ownTimedDeployers.Clear();
			ownBioReactors.Clear();
			ownBattleFortresses.Clear();
			ownTankBunkers.Clear();
			ownEmptyIfvs.Clear();
			ownRepairIfvs.Clear();
			ownTeslaCoils.Clear();
			ownTeslaTroopers.Clear();
			ownMasterminds.Clear();
			ownChronoUnits.Clear();
			ownRetreatCandidates.Clear();
			ownDamagedVehicles.Clear();
			ownDepots.Clear();
			ownHospitals.Clear();
			ownGrinders.Clear();
			ownMindControlledSlaves.Clear();
			ownSpies.Clear();
			ownIdlePassengers.Clear();
			ownSalvageCandidates.Clear();
			ownC4Commandos.Clear();
			ownBorisUnits.Clear();
			ownYuriPrimes.Clear();
			ownTerrorDrones.Clear();
			ownMagnetrons.Clear();
			ownDemoUnits.Clear();
			ownIvanBombers.Clear();
			ownIdleDogs.Clear();
			ownIdleEngineers.Clear();
			ownBombedActors.Clear();
			ownCriticalRepairBuildings.Clear();
			ownBaseAnchors.Clear();
			ownFactoryExitCells.Clear();
			enemyBuildings.Clear();
			enemyInfantry.Clear();
			visibleEnemyTargets.Clear();
			visibleEnemyVehicles.Clear();
			visibleEnemyInfantry.Clear();

			hasNeutralTech = false;
			hasNavalYard = false;
			hasOwnMagnetrons = false;
			anyParasitizedVehicle = false;
			ownEngineerCount = 0;
			ownRequiredShortGameBuildings = 0;
			ownAntiAirCount = 0;
			ownAntiArmorCount = 0;
			ownAntiInfantryCount = 0;
			ownAntiSubCount = 0;
			visibleEnemyAirThreat = 0;
			visibleEnemyArmorThreat = 0;
			visibleEnemyInfantryThreat = 0;
			visibleEnemySubThreat = 0;

			foreach (var a in world.Actors)
			{
				if (a.IsDead || !a.IsInWorld || a.Owner == null || a.OccupiesSpace == null)
					continue;

				var name = a.Info.Name;
				if (a.Owner == player)
				{
					CollectOwnActor(a, name);
					continue;
				}

				if (a.Owner.NonCombatant)
				{
					if (!hasNeutralTech && Info.TechBuildingTypes.Contains(name) && a.Info.HasTraitInfo<CapturableInfo>())
						hasNeutralTech = true;

					continue;
				}

				if (player.RelationshipWith(a.Owner) != PlayerRelationship.Enemy)
					continue;

				CollectEnemyActor(a, name);
			}
		}

		void CollectOwnActor(Actor a, string name)
		{
			var isBuilding = a.Info.HasTraitInfo<BuildingInfo>();
			if (a.TraitOrDefault<IvanBombable>()?.HasBomb == true)
				ownBombedActors.Add(a);

			if (isBuilding)
			{
				foreach (var exit in a.Info.TraitInfos<ExitInfo>())
					ownFactoryExitCells.Add(a.Location + exit.ExitCell);

				if (a.Info.HasTraitInfo<BaseBuildingInfo>() || a.Info.HasTraitInfo<RefineryInfo>())
					ownBaseAnchors.Add(a.CenterPosition);

				if (a.Info.TraitInfoOrDefault<MustBeDestroyedInfo>()?.RequiredForShortGame == true)
					ownRequiredShortGameBuildings++;

				if (name is "gayard" or "nayard" or "yayard")
					hasNavalYard = true;

				if (name is "nasam" or "naflak" or "yaggun")
					ownAntiAirCount += 2;

				if (name is "gapill" or "nalasr" or "yaggun")
					ownAntiInfantryCount += 2;

				if (name is "atesla" or "tesla" or "gtgcan" or "yapsyt")
					ownAntiArmorCount += 2;

				if (name == "yarefn")
				{
					var miner = a.TraitOrDefault<SlaveMiner>();
					if (miner != null)
						ownDeployedMiners.Add((a, miner));
				}
				else if (name == "yapowr")
				{
					var cargo = a.TraitOrDefault<Cargo>();
					if (cargo != null && !cargo.IsTraitDisabled && cargo.HasSpace(1))
						ownBioReactors.Add((a, cargo));
				}
				else if (name == "natbnk")
				{
					var cargo = a.TraitOrDefault<Cargo>();
					if (cargo != null && !cargo.IsTraitDisabled && cargo.IsEmpty())
						ownTankBunkers.Add((a, cargo));
				}
				else if (name == "tesla")
				{
					var chargeable = a.TraitOrDefault<TeslaChargeable>();
					if (chargeable != null && !chargeable.IsTraitDisabled && !chargeable.IsTraitPaused)
						ownTeslaCoils.Add((a, chargeable));
				}
				else if (name is "gadept" or "nadept" or "caoutp")
				{
					if (a.Info.HasTraitInfo<RepairsUnitsInfo>())
						ownDepots.Add(a);
				}
				else if (name is "cahosp" or "cathosp")
				{
					if (a.Info.HasTraitInfo<RepairsUnitsInfo>())
						ownHospitals.Add(a);
				}
				else if (name == "yagrnd")
				{
					var grinder = a.TraitOrDefault<Grinder>();
					if (grinder != null && !grinder.IsTraitDisabled)
						ownGrinders.Add((a, grinder));
				}

				if (a.Info.HasTraitInfo<InstantlyRepairableInfo>())
				{
					var bh = a.TraitOrDefault<IHealth>();
					if (bh != null && bh.MaxHP > 0 && bh.HP < bh.MaxHP)
					{
						var hpPct = bh.HP * 100 / bh.MaxHP;
						var isCore = a.Info.HasTraitInfo<BaseBuildingInfo>() || a.Info.HasTraitInfo<SupportPowerInfo>();
						var isGarrison = !a.Info.HasTraitInfo<RepairableBuildingInfo>() && a.Info.HasTraitInfo<GarrisonableInfo>();
						var isKeyInfra = a.Info.HasTraitInfo<ProductionInfo>() || a.Info.HasTraitInfo<RefineryInfo>()
							|| name is "gatech" or "natech" or "yatech" or "garobo" or "gaorep" or "naindp" or "yagrnd" or "naclon";
						if ((isCore && hpPct < 65) || (isGarrison && hpPct < 65) || (isKeyInfra && hpPct < 45))
						{
							var repairScore = (isCore ? 4000 : isGarrison ? 2800 : 2000) + (100 - hpPct) * 15;
							ownCriticalRepairBuildings.Add((a, repairScore));
						}
					}
				}

				if (Info.EnableEmergencySalvage
					&& !salvagedBuildings.Contains(a)
					&& !a.Info.HasTraitInfo<BaseBuildingInfo>()
					&& !a.Info.HasTraitInfo<SupportPowerInfo>())
				{
					var health = a.TraitOrDefault<IHealth>();
					if (health != null && health.MaxHP > 0 && health.HP * 100 <= health.MaxHP * 15)
					{
						var sellable = a.TraitOrDefault<Sellable>();
						if (sellable != null && !sellable.IsTraitDisabled && a.AcceptsOrder("Sell"))
							ownSalvageCandidates.Add(a);
					}
				}

				return;
			}

			if ((!string.IsNullOrEmpty(Info.EngineerType) && name == Info.EngineerType)
				|| (!string.IsNullOrEmpty(Info.YuriEngineerType) && name == Info.YuriEngineerType))
				ownEngineerCount++;

			if (a.IsIdle && (a.AcceptsOrder(DefusesIvanBomb.DefuseOrderID) || a.AcceptsOrder("InstantRepair")))
				ownIdleEngineers.Add(a);

			if (name == "smin")
				ownMobileMiners.Add(a);

			// Count own role capabilities for adaptive counter-building.
			switch (name)
			{
				case "fv" or "ggi" or "flakt" or "htk" or "ytnk" or "aegis" or "hyd":
					ownAntiAirCount++;
					break;
			}

			switch (name)
			{
				case "ggi" or "tnkd" or "mtnk" or "htnk" or "apoc" or "ltnk" or "sref" or "yuri" or "mind" or "ttnk":
					ownAntiArmorCount++;
					break;
			}

			switch (name)
			{
				case "dog" or "ydog" or "yadog" or "snipe" or "deso" or "virus" or "htk" or "ytnk":
					ownAntiInfantryCount++;
					break;
			}

			switch (name)
			{
				case "dest" or "dlph" or "sub" or "bsub":
					ownAntiSubCount++;
					break;
			}

			if (name == "deso")
			{
				var deploy = a.TraitOrDefault<GrantConditionOnDeploy>();
				if (deploy != null && !deploy.IsTraitDisabled && !deploy.IsTraitPaused)
					ownDesolators.Add((a, deploy));
			}
			else if (name is "e1" or "ggi")
			{
				var deploy = a.TraitOrDefault<GrantConditionOnDeploy>();
				if (deploy != null && !deploy.IsTraitDisabled && !deploy.IsTraitPaused)
					ownDeployableGIs.Add((a, deploy));
			}
			else if (name == "schp")
			{
				var deploy = a.TraitOrDefault<GrantConditionOnDeploy>();
				if (deploy != null && !deploy.IsTraitDisabled && !deploy.IsTraitPaused)
					ownSiegeChoppers.Add((a, deploy));
			}
			else if (name is "yuri" or "yuripr" or "caos")
			{
				var timed = a.TraitOrDefault<GrantTimedConditionOnDeploy>();
				if (timed != null && !timed.IsTraitDisabled && !timed.IsTraitPaused && timed.IsReady)
					ownTimedDeployers.Add((a, timed));
			}
			else if (name == "bfrt")
			{
				var cargo = a.TraitOrDefault<Cargo>();
				if (cargo != null && !cargo.IsTraitDisabled && cargo.HasSpace(1))
					ownBattleFortresses.Add((a, cargo));
			}
			else if (name == "fv")
			{
				var cargo = a.TraitOrDefault<Cargo>();
				if (cargo != null && !cargo.IsTraitDisabled)
				{
					if (cargo.IsEmpty())
						ownEmptyIfvs.Add((a, cargo));
					else
					{
						foreach (var p in cargo.Passengers)
						{
							if (p.Info.Name is "engineer" or "yengineer")
							{
								ownRepairIfvs.Add(a);
								break;
							}
						}
					}
				}
			}
			else if (name == "shk")
			{
				ownTeslaTroopers.Add(a);
			}
			else if (name == "mind")
			{
				var mc = a.TraitOrDefault<MindController>();
				if (mc != null && !mc.IsTraitDisabled)
					ownMasterminds.Add((a, mc));
			}
			else if (name is "cleg" or "ccomand" or "civan")
			{
				var chrono = a.TraitOrDefault<ChronoTeleport>();
				if (chrono != null && chrono.CanTeleport)
					ownChronoUnits.Add((a, chrono));
			}

			if (name == "tele")
				hasOwnMagnetrons = true;

			if (Info.EnableSpecialistTactics)
			{
				// C4 commandos cannot shoot buildings; allow them to break off a squad AttackMove
				// to plant C4 on nearby exposed enemy structures when not already demolishing or shooting infantry.
				if (name is "tany" or "ghost" or "ccomand" && a.AcceptsOrder("C4")
					&& (a.IsIdle || (a.CurrentActivity.HasActivity<AttackMoveActivity>() && !a.CurrentActivity.HasActivity<Attack>())))
					ownC4Commandos.Add(a);
				else if (a.IsIdle)
				{
					if (name == "boris" && a.AcceptsOrder("Attack"))
						ownBorisUnits.Add(a);
					else if (name == "yuripr" && a.AcceptsOrder("Attack"))
					{
						var mc = a.TraitOrDefault<MindController>();
						if (mc != null && !mc.IsTraitDisabled)
							ownYuriPrimes.Add((a, mc));
					}
					else if (name == "dron" && a.AcceptsOrder("Attack"))
						ownTerrorDrones.Add(a);
					else if (name == "tele" && a.AcceptsOrder("Attack"))
						ownMagnetrons.Add(a);
					else if (name is "dtruck" or "terror" && a.AcceptsOrder("Attack"))
						ownDemoUnits.Add(a);
					else if (name is "ivan" or "civan" && a.AcceptsOrder("Attack"))
						ownIvanBombers.Add(a);
					else if (name is "dog" or "ydog" or "yadog" && a.AcceptsOrder("Attack"))
						ownIdleDogs.Add(a);
				}
			}

			var infiltrates = a.TraitOrDefault<Infiltrates>();
			if (infiltrates != null && !infiltrates.IsTraitDisabled)
				ownSpies.Add((a, infiltrates, a.TraitOrDefault<Disguise>()));

			var mcSlave = a.TraitOrDefault<MindControllable>();
			if (mcSlave != null && mcSlave.Master != null && mcSlave.Master.Owner == player)
				ownMindControlledSlaves.Add((a, mcSlave));

			if (a.IsIdle && a.AcceptsOrder("EnterTransport"))
			{
				var passenger = a.TraitOrDefault<Passenger>();
				if (passenger != null)
					ownIdlePassengers.Add((a, passenger));
			}

			var unitHealth = a.TraitOrDefault<IHealth>();
			var isParasitized = a.TraitOrDefault<Parasiteable>()?.IsParasitized == true;
			if (unitHealth != null && unitHealth.MaxHP > 0 && (unitHealth.HP < unitHealth.MaxHP || isParasitized))
			{
				var repairable = a.TraitOrDefault<Repairable>();
				if (repairable != null && (isParasitized || unitHealth.HP * 100 < unitHealth.MaxHP * 85))
				{
					ownDamagedVehicles.Add((a, repairable, unitHealth, isParasitized));
					if (isParasitized)
						anyParasitizedVehicle = true;
				}

				if (unitHealth.HP * 100 <= unitHealth.MaxHP * 35
					&& (name is "sref" or "v3" or "mgtk" or "tele" or "mind" or "tany" or "boris" or "yuripr" or "ghost" or "cleg" or "ccomand"))
					ownRetreatCandidates.Add((a, unitHealth));
			}
		}

		void CollectEnemyActor(Actor a, string name)
		{
			if (a.Info.HasTraitInfo<BuildingInfo>())
			{
				enemyBuildings.Add(a);
				if (a.CanBeViewedByPlayer(player) || player.Shroud.IsExplored(a.Location))
					visibleEnemyTargets.Add(a);

				return;
			}

			if (a.Info.HasTraitInfo<MobileInfo>() && name is not ("dog" or "ydog" or "yadog") && a.GetEnabledTargetTypes().Overlaps(InfantryTargetType))
				enemyInfantry.Add(a);

			// Only count fog-visible enemy combat units for adaptive counter-building (no maphacking).
			if (!a.CanBeViewedByPlayer(player))
				return;

			visibleEnemyTargets.Add(a);

			if (!a.Info.HasTraitInfo<AircraftInfo>() && a.Info.HasTraitInfo<MobileInfo>())
			{
				if (a.GetEnabledTargetTypes().Overlaps(InfantryTargetType))
					visibleEnemyInfantry.Add(a);
				else
					visibleEnemyVehicles.Add(a);
			}

			switch (name)
			{
				case "zep":
					visibleEnemyAirThreat += 4;
					break;
				case "disk":
					visibleEnemyAirThreat += 3;
					break;
				case "schp" or "beag" or "orca":
					visibleEnemyAirThreat += 2;
					break;
				case "jumpjet":
					visibleEnemyAirThreat++;
					break;
				case "apoc" or "bfrt" or "mind":
					visibleEnemyArmorThreat += 3;
					break;
				case "sref" or "mgtk" or "tnkd" or "ttnk" or "tele":
					visibleEnemyArmorThreat += 2;
					break;
				case "mtnk" or "htnk" or "ltnk" or "robo":
					visibleEnemyArmorThreat++;
					break;
				case "bsub":
					visibleEnemySubThreat += 3;
					break;
				case "sub" or "sqd":
					visibleEnemySubThreat += 2;
					break;
				default:
					if (a.GetEnabledTargetTypes().Overlaps(InfantryTargetType))
						visibleEnemyInfantryThreat += name is "tany" or "boris" or "yuripr" or "deso" or "yuri" or "cleg" ? 2 : 1;
					break;
			}
		}

		void ManageTechEngineers(IBot bot)
		{
			if (!hasNeutralTech || (string.IsNullOrEmpty(Info.EngineerType) && string.IsNullOrEmpty(Info.YuriEngineerType)))
				return;

			var unitBuilder = requestUnitProduction.FirstEnabledTraitOrDefault();
			if (unitBuilder == null)
				return;

			var isMegawealth = world.WorldActor.TraitOrDefault<RA2GameMode>()?.IsMegawealth == true;
			var desiredEngineers = isMegawealth ? Info.MegawealthEngineerTarget : Info.StandardEngineerTarget;
			if (desiredEngineers <= 0)
				return;

			var requested = (!string.IsNullOrEmpty(Info.EngineerType) ? unitBuilder.RequestedProductionCount(bot, Info.EngineerType) : 0)
				+ (!string.IsNullOrEmpty(Info.YuriEngineerType) && Info.YuriEngineerType != Info.EngineerType
					? unitBuilder.RequestedProductionCount(bot, Info.YuriEngineerType)
					: 0);
			if (ownEngineerCount + requested >= desiredEngineers)
				return;

			AIUtils.PopulateQueuesByCategory(player, queuesByCategoryBuffer);
			if (!queuesByCategoryBuffer.TryGetValue("Infantry", out var queues))
				return;

			for (var i = 0; i < queues.Count; i++)
			{
				foreach (var b in queues[i].BuildableItems())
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

		bool CanReachAnyAdjacentCell(Mobile mobile, Actor origin, Actor target)
		{
			if (mobile == null || pathFinder == null)
				return true;

			foreach (var c in Common.Util.AdjacentCells(world, Target.FromActor(target)))
				if (pathFinder.PathMightExistForLocomotorBlockedByImmovable(mobile.Locomotor, origin.Location, c))
					return true;

			return false;
		}

		void ManageEngineerSupport(IBot bot)
		{
			usedActors.Clear();

			// 1. Urgent priority: defuse Crazy Ivan bombs attached to friendly structures or units.
			if (ownBombedActors.Count > 0)
			{
				var defuseRangeSq = WDist.FromCells(20).LengthSquared;
				for (var b = 0; b < ownBombedActors.Count; b++)
				{
					var bombed = ownBombedActors[b];
					Actor bestEng = null;
					var bestDistSq = defuseRangeSq;

					for (var e = 0; e < ownIdleEngineers.Count; e++)
					{
						var eng = ownIdleEngineers[e];
						if (usedActors.Contains(eng) || !eng.AcceptsOrder(DefusesIvanBomb.DefuseOrderID))
							continue;

						var distSq = (eng.CenterPosition - bombed.CenterPosition).HorizontalLengthSquared;
						if (distSq > bestDistSq)
							continue;

						var mobile = eng.TraitOrDefault<Mobile>();
						if (!CanReachAnyAdjacentCell(mobile, eng, bombed))
							continue;

						bestDistSq = distSq;
						bestEng = eng;
					}

					if (bestEng != null)
					{
						bot.QueueOrder(new Order(DefusesIvanBomb.DefuseOrderID, bestEng, Target.FromActor(bombed), false)
						{
							SuppressVisualFeedback = true
						});
						usedActors.Add(bestEng);
					}
				}
			}

			// 2. Instant-repair critically damaged core buildings or friendly-garrisoned civilian buildings (not click-repairable).
			if (ownCriticalRepairBuildings.Count == 0)
				return;

			ownCriticalRepairBuildings.Sort((a, b) => b.Score.CompareTo(a.Score));
			var repairRangeSq = WDist.FromCells(24).LengthSquared;
			var repaired = 0;

			for (var b = 0; b < ownCriticalRepairBuildings.Count && repaired < 2; b++)
			{
				var building = ownCriticalRepairBuildings[b].Actor;
				var irTarget = building.Info.TraitInfoOrDefault<InstantlyRepairableInfo>();
				if (irTarget == null)
					continue;

				Actor bestEng = null;
				var bestDistSq = repairRangeSq;

				for (var e = 0; e < ownIdleEngineers.Count; e++)
				{
					var eng = ownIdleEngineers[e];
					if (usedActors.Contains(eng) || !eng.AcceptsOrder("InstantRepair"))
						continue;

					var canRepairType = false;
					foreach (var ir in eng.TraitsImplementing<InstantlyRepairs>())
					{
						if (!ir.IsTraitDisabled && irTarget.Types.Overlaps(ir.Info.Types))
						{
							canRepairType = true;
							break;
						}
					}

					if (!canRepairType)
						continue;

					var distSq = (eng.CenterPosition - building.CenterPosition).HorizontalLengthSquared;
					if (distSq > bestDistSq)
						continue;

					var mobile = eng.TraitOrDefault<Mobile>();
					if (!CanReachAnyAdjacentCell(mobile, eng, building))
						continue;

					bestDistSq = distSq;
					bestEng = eng;
				}

				if (bestEng != null)
				{
					bot.QueueOrder(new Order("InstantRepair", bestEng, Target.FromActor(building), false)
					{
						SuppressVisualFeedback = true
					});
					usedActors.Add(bestEng);
					repaired++;
				}
			}
		}

		void ManageSlaveMiners(IBot bot)
		{
			if (slaveMinerRequestCooldownTicks > 0)
				slaveMinerRequestCooldownTicks = Math.Max(0, slaveMinerRequestCooldownTicks - Info.ScanInterval);

			if (resourceLayer == null || resourceLayer.IsEmpty)
				return;

			if (world.WorldActor.TraitOrDefault<RA2GameMode>()?.IsMegawealth == true)
				return;

			if (!world.Map.Rules.Actors.TryGetValue("yarefn", out var yarefnInfo))
				return;

			var yarefnBi = yarefnInfo.TraitInfoOrDefault<BuildingInfo>();
			if (yarefnBi == null)
				return;

			EnsureSlaveMinerLocomotors();

			// Track deployed miners and active in-flight mobile miner destinations so miners spread across ore patches.
			staleCooldownKeys.Clear();
			foreach (var kvp in pendingMinerDeployTargets)
			{
				var a = kvp.Key;
				if (a == null || a.IsDead || a.Disposed || !a.IsInWorld || a.IsIdle)
					staleCooldownKeys.Add(a);
			}

			for (var i = 0; i < staleCooldownKeys.Count; i++)
				pendingMinerDeployTargets.Remove(staleCooldownKeys[i]);
			staleCooldownKeys.Clear();

			reservedDeploySpots.Clear();
			for (var i = 0; i < ownDeployedMiners.Count; i++)
				reservedDeploySpots.Add(ownDeployedMiners[i].Actor.Location);

			foreach (var targetCell in pendingMinerDeployTargets.Values)
				reservedDeploySpots.Add(targetCell);

			// 1. Deploy idle mobile Slave Miners (smin) near safe, reachable ore/gem patches without blocking factory exits.
			for (var i = 0; i < ownMobileMiners.Count; i++)
			{
				var smin = ownMobileMiners[i];
				if (!smin.IsIdle)
					continue;

				var transformsInfo = smin.Info.TraitInfoOrDefault<TransformsInfo>();
				if (transformsInfo == null)
					continue;

				var inPlaceTopLeft = smin.Location + transformsInfo.Offset;
				if (!OverlapsFactoryExit(inPlaceTopLeft, yarefnBi)
					&& !IsTooCloseToReservedMiner(inPlaceTopLeft)
					&& world.CanPlaceBuilding(inPlaceTopLeft, yarefnInfo, yarefnBi, smin)
					&& FindClosestReachableOreDistSq(smin, inPlaceTopLeft, yarefnBi, 6, out var inPlaceWalkable) <= 5 * 5
					&& inPlaceWalkable >= 2)
				{
					bot.QueueOrder(new Order("DeployTransform", smin, false) { SuppressVisualFeedback = true });
					reservedDeploySpots.Add(inPlaceTopLeft);
					continue;
				}

				var candidate = FindSafeSlaveMinerDeployCell(smin, yarefnInfo, yarefnBi, transformsInfo.Offset, maxOreDist: 6)
					?? FindSafeSlaveMinerDeployCell(smin, yarefnInfo, yarefnBi, transformsInfo.Offset, maxOreDist: 11);
				if (candidate != null)
				{
					var deployCell = candidate.Value.Cell;
					var deployTopLeft = deployCell + transformsInfo.Offset;
					minerFootprintBuffer.Clear();
					minerFootprintBuffer.AddRange(yarefnBi.Tiles(deployTopLeft));
					foreach (var clearOrder in AIUtils.ClearBlockersOrders(minerFootprintBuffer, player, smin))
						bot.QueueOrder(clearOrder);

					if (deployCell != smin.Location)
					{
						bot.QueueOrder(new Order("Move", smin, Target.FromCell(world, deployCell), false) { SuppressVisualFeedback = true });
						bot.QueueOrder(new Order("DeployTransform", smin, true) { SuppressVisualFeedback = true });
						pendingMinerDeployTargets[smin] = deployTopLeft;
					}
					else
						bot.QueueOrder(new Order("DeployTransform", smin, false) { SuppressVisualFeedback = true });

					reservedDeploySpots.Add(deployTopLeft);
				}
			}

			// 2. Relocate deployed Slave Miners whose local ore is depleted, unreachable, hemmed in, or far from base placement.
			for (var i = 0; i < ownDeployedMiners.Count; i++)
			{
				var (minerActor, minerTrait) = ownDeployedMiners[i];
				var transforms = minerActor.TraitOrDefault<Transforms>();
				if (transforms == null || transforms.IsTraitDisabled)
					continue;

				if (minerActor.CurrentActivity != null && minerActor.CurrentActivity.HasActivity<Transform>())
					continue;

				var closestOreDistSq = FindClosestReachableOreDistSq(
					minerActor, minerActor.Location, yarefnBi, minerTrait.Info.ScanRadius, out var walkablePerimeter);
				var isDepletedOrBlocked = closestOreDistSq == int.MaxValue || walkablePerimeter < 2;
				var isFarFromOre = !isDepletedOrBlocked && closestOreDistSq > 6 * 6;
				if (!isDepletedOrBlocked && !isFarFromOre)
					continue;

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

				var removedSelf = reservedDeploySpots.Remove(minerActor.Location);
				(CPos Cell, int OreDistSq)? candidate;
				if (isDepletedOrBlocked)
				{
					candidate = FindSafeSlaveMinerDeployCell(minerActor, yarefnInfo, yarefnBi, CVec.Zero, maxOreDist: 6)
						?? FindSafeSlaveMinerDeployCell(minerActor, yarefnInfo, yarefnBi, CVec.Zero, maxOreDist: 11);
				}
				else
				{
					candidate = FindSafeSlaveMinerDeployCell(minerActor, yarefnInfo, yarefnBi, CVec.Zero, maxOreDist: 4);
					if (candidate != null
						&& ((candidate.Value.Cell - minerActor.Location).LengthSquared < 9
							|| candidate.Value.OreDistSq + 9 > closestOreDistSq))
						candidate = null;
				}

				if (candidate != null)
				{
					bot.QueueOrder(new Order("DeployTransform", minerActor, false) { SuppressVisualFeedback = true });
					break;
				}

				if (removedSelf)
					reservedDeploySpots.Add(minerActor.Location);
			}

			// 3. Maintain target Slave Miner count via Vehicle production when Yuri has yaweap.
			var unitBuilder = requestUnitProduction.FirstEnabledTraitOrDefault();
			if (unitBuilder == null || Info.TargetSlaveMiners <= 0)
				return;

			AIUtils.PopulateQueuesByCategory(player, queuesByCategoryBuffer);

			var queuedBaseMiners = 0;
			if (queuesByCategoryBuffer.TryGetValue("Building", out var buildingQueues))
			{
				for (var q = 0; q < buildingQueues.Count; q++)
				{
					foreach (var item in buildingQueues[q].AllQueued())
						if (item.Item == "yarefn")
							queuedBaseMiners++;
				}
			}

			if (requestBuildingProduction != null)
			{
				for (var i = 0; i < requestBuildingProduction.Length; i++)
					queuedBaseMiners = Math.Max(queuedBaseMiners, requestBuildingProduction[i].RequestedBuildingCount(bot, "yarefn"));
			}

			var requestedMobileMiners = unitBuilder.RequestedProductionCount(bot, "smin");
			if (requestedMobileMiners > 0)
				return;

			var totalMiners = ownDeployedMiners.Count + ownMobileMiners.Count + queuedBaseMiners + requestedMobileMiners;
			if (totalMiners >= Info.TargetSlaveMiners)
				return;

			if (totalMiners > 0 && slaveMinerRequestCooldownTicks > 0)
				return;

			var minCash = totalMiners == 0 ? 0 : (totalMiners == 1 ? 750 : 1200);
			if (minCash > 0 && playerResources != null && playerResources.GetCashAndResources() < minCash)
				return;

			if (!queuesByCategoryBuffer.TryGetValue("Vehicle", out var vehicleQueues))
				return;

			for (var i = 0; i < vehicleQueues.Count; i++)
			{
				foreach (var b in vehicleQueues[i].BuildableItems())
				{
					if (b.Name == "smin")
					{
						unitBuilder.RequestUnitProduction(bot, "smin");
						slaveMinerRequestCooldownTicks = totalMiners == 0 ? 0 : (totalMiners == 1 ? 250 : 450);
						return;
					}
				}
			}
		}

		void EnsureSlaveMinerLocomotors()
		{
			if (minerLocomotorsResolved)
				return;

			minerLocomotorsResolved = true;
			string slavLocoName = null;
			string sminLocoName = null;
			if (world.Map.Rules.Actors.TryGetValue("slav", out var slavInfo))
				slavLocoName = slavInfo.TraitInfoOrDefault<MobileInfo>()?.Locomotor;

			if (world.Map.Rules.Actors.TryGetValue("smin", out var sminInfo))
				sminLocoName = sminInfo.TraitInfoOrDefault<MobileInfo>()?.Locomotor;

			foreach (var l in world.WorldActor.TraitsImplementing<Locomotor>())
			{
				if (slavLocoName != null && l.Info.Name == slavLocoName)
					slaveLocomotor = l;

				if (sminLocoName != null && l.Info.Name == sminLocoName)
					slaveMinerLocomotor = l;
			}
		}

		bool OverlapsFactoryExit(CPos topLeft, BuildingInfo bi)
		{
			if (ownFactoryExitCells.Count == 0)
				return false;

			foreach (var tile in bi.Tiles(topLeft))
				if (ownFactoryExitCells.Contains(tile))
					return true;

			return false;
		}

		bool IsTooCloseToReservedMiner(CPos topLeft)
		{
			foreach (var existing in reservedDeploySpots)
				if ((topLeft - existing).LengthSquared < 16)
					return true;

			return false;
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

		int FindClosestReachableOreDistSq(Actor mover, CPos topLeft, BuildingInfo yarefnBi, int scanRadius, out int walkablePerimeterCount)
		{
			walkablePerimeterCount = 0;
			if (resourceLayer == null)
				return int.MaxValue;

			minerPerimeterBuffer.Clear();
			var dims = yarefnBi.Dimensions;
			for (var dy = -1; dy <= dims.Y; dy++)
			{
				for (var dx = -1; dx <= dims.X; dx++)
				{
					if (dx >= 0 && dx < dims.X && dy >= 0 && dy < dims.Y)
						continue;

					var cell = topLeft + new CVec(dx, dy);
					if (!world.Map.Contains(cell))
						continue;

					if (slaveLocomotor != null
						&& slaveLocomotor.MovementCostToEnterCell(mover, cell, BlockedByActor.Immovable, mover) == PathGraph.MovementCostForUnreachableCell)
						continue;

					minerPerimeterBuffer.Add(cell);
				}
			}

			walkablePerimeterCount = minerPerimeterBuffer.Count;
			if (walkablePerimeterCount == 0)
				return int.MaxValue;

			var maxX = topLeft.X + dims.X - 1;
			var maxY = topLeft.Y + dims.Y - 1;
			var searchRadius = scanRadius + Math.Max(dims.X, dims.Y);
			var maxDistSq = scanRadius * scanRadius;
			var bestDistSq = int.MaxValue;

			foreach (var cell in world.Map.FindTilesInCircle(topLeft, searchRadius))
			{
				var res = resourceLayer.GetResource(cell);
				if (string.IsNullOrEmpty(res.Type) || res.Density == 0)
					continue;

				var dx = cell.X < topLeft.X ? topLeft.X - cell.X : (cell.X > maxX ? cell.X - maxX : 0);
				var dy = cell.Y < topLeft.Y ? topLeft.Y - cell.Y : (cell.Y > maxY ? cell.Y - maxY : 0);
				var distSq = dx * dx + dy * dy;
				if (distSq > maxDistSq || distSq >= bestDistSq)
					continue;

				if (slaveLocomotor != null
					&& slaveLocomotor.MovementCostToEnterCell(mover, cell, BlockedByActor.Immovable, mover) == PathGraph.MovementCostForUnreachableCell)
					continue;

				if (pathFinder != null && slaveLocomotor != null)
				{
					var nearestPerimeter = minerPerimeterBuffer[0];
					var nearestPerimDistSq = (nearestPerimeter - cell).LengthSquared;
					for (var p = 1; p < minerPerimeterBuffer.Count; p++)
					{
						var pd = (minerPerimeterBuffer[p] - cell).LengthSquared;
						if (pd < nearestPerimDistSq)
						{
							nearestPerimDistSq = pd;
							nearestPerimeter = minerPerimeterBuffer[p];
						}
					}

					if (!pathFinder.PathMightExistForLocomotorBlockedByImmovable(slaveLocomotor, nearestPerimeter, cell))
						continue;
				}

				bestDistSq = distSq;
			}

			return bestDistSq;
		}

		CPos GetMinerPathStartCell(Actor mover, BuildingInfo yarefnBi, Locomotor moverLocomotor)
		{
			if (mover.TraitOrDefault<Mobile>() != null || moverLocomotor == null)
				return mover.Location;

			var topLeft = mover.Location;
			var dims = yarefnBi.Dimensions;
			for (var dy = -1; dy <= dims.Y; dy++)
			{
				for (var dx = -1; dx <= dims.X; dx++)
				{
					if (dx >= 0 && dx < dims.X && dy >= 0 && dy < dims.Y)
						continue;

					var cell = topLeft + new CVec(dx, dy);
					if (world.Map.Contains(cell)
						&& moverLocomotor.MovementCostToEnterCell(mover, cell, BlockedByActor.Immovable, mover) != PathGraph.MovementCostForUnreachableCell)
						return cell;
				}
			}

			return mover.Location;
		}

		(CPos Cell, int OreDistSq)? FindSafeSlaveMinerDeployCell(Actor mover, ActorInfo yarefnInfo, BuildingInfo yarefnBi, CVec offset, int maxOreDist)
		{
			var moverLocomotor = mover.TraitOrDefault<Mobile>()?.Locomotor ?? slaveMinerLocomotor;
			var startCell = GetMinerPathStartCell(mover, yarefnBi, moverLocomotor);
			candidateMinerCenters.Clear();

			if (resourceMapModule != null)
			{
				var len = resourceMapModule.GetIndicesLength();
				for (var pass = 0; pass < 2 && candidateMinerCenters.Count == 0; pass++)
				{
					for (var i = 0; i < len; i++)
					{
						var idx = resourceMapModule.GetIndice(i);
						if (idx.ResourceCellsCount <= 0 || idx.EnemyBaseCount > 0)
							continue;

						if (pass == 0 && idx.EnemyUnitCount >= 3)
							continue;

						var (_, nearbyEnemyUnits, nearbyEnemyBases) = resourceMapModule.GetNearbyIndicesThreat(i);
						var friendlyMinersNear = 0;
						foreach (var spot in reservedDeploySpots)
							if ((idx.ResourceCellsCenter - spot).LengthSquared <= 100)
								friendlyMinersNear++;

						var distSq = (idx.ResourceCellsCenter - mover.Location).LengthSquared;
						var score = idx.ResourceCellsCount * 20
							- distSq / 8
							- idx.EnemyUnitCount * 200
							- nearbyEnemyBases * 600
							- nearbyEnemyUnits * 40
							- friendlyMinersNear * 450;
						candidateMinerCenters.Add((idx.ResourceCellsCenter, score));
					}
				}
			}

			if (candidateMinerCenters.Count == 0 && resourceLayer != null)
			{
				var bounds = world.Map.Bounds;
				var stride = Math.Max(1, Math.Min(bounds.Width, bounds.Height) / 32);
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

						var friendlyMinersNear = 0;
						foreach (var spot in reservedDeploySpots)
							if ((c - spot).LengthSquared <= 100)
								friendlyMinersNear++;

						var distSq = (c - mover.Location).LengthSquared;
						candidateMinerCenters.Add((c, 1000 - distSq / 4 - friendlyMinersNear * 450));
					}
				}
			}

			if (candidateMinerCenters.Count == 0)
				return null;

			candidateMinerCenters.Sort((a, b) => b.Score.CompareTo(a.Score));

			var maxOreDistSq = maxOreDist * maxOreDist;
			var fastOreRadius = maxOreDist + Math.Max(yarefnBi.Dimensions.X, yarefnBi.Dimensions.Y);
			var maxCenters = Math.Min(8, candidateMinerCenters.Count);
			for (var i = 0; i < maxCenters; i++)
			{
				var resCenter = candidateMinerCenters[i].Cell;
				CPos? bestCell = null;
				var bestOreDistSq = int.MaxValue;
				var bestCellScore = int.MinValue;

				foreach (var cell in world.Map.FindTilesInAnnulus(resCenter, 0, 11))
				{
					if (!world.Map.Contains(cell))
						continue;

					var topLeft = cell + offset;
					if (OverlapsFactoryExit(topLeft, yarefnBi))
						continue;

					if (IsTooCloseToReservedMiner(topLeft))
						continue;

					if (!world.CanPlaceBuilding(topLeft, yarefnInfo, yarefnBi, mover))
						continue;

					if (!HasOreWithinRadius(topLeft, fastOreRadius))
						continue;

					if (moverLocomotor != null && pathFinder != null
						&& !pathFinder.PathMightExistForLocomotorBlockedByImmovable(moverLocomotor, startCell, cell))
						continue;

					var oreDistSq = FindClosestReachableOreDistSq(mover, topLeft, yarefnBi, maxOreDist, out var walkablePerimeter);
					if (walkablePerimeter < 2 || oreDistSq > maxOreDistSq)
						continue;

					var cellScore = -oreDistSq * 40 - (cell - mover.Location).LengthSquared + walkablePerimeter * 8;
					if (cellScore > bestCellScore)
					{
						bestCellScore = cellScore;
						bestCell = cell;
						bestOreDistSq = oreDistSq;
					}
				}

				if (bestCell != null)
					return (bestCell.Value, bestOreDistSq);
			}

			return null;
		}

		void ManageBioReactors(IBot bot)
		{
			if (powerManager != null && powerManager.ExcessPower >= 200)
				return;

			var totalInitiates = 0;
			for (var i = 0; i < ownIdlePassengers.Count; i++)
				if (ownIdlePassengers[i].Actor.Info.Name == "init")
					totalInitiates++;

			var reserve = powerManager != null && powerManager.ExcessPower < 0 ? 0 : 2;
			var available = totalInitiates - reserve;
			if (available <= 0)
				return;

			var assigned = 0;
			var maxPerScan = powerManager != null && powerManager.ExcessPower < 0 ? 3
				: (powerManager != null && powerManager.ExcessPower < 100 ? 2 : 1);
			usedActors.Clear();

			for (var r = 0; r < ownBioReactors.Count && assigned < available && assigned < maxPerScan; r++)
			{
				var (reactor, _) = ownBioReactors[r];
				Actor bestInit = null;
				var bestLevel = int.MaxValue;
				var bestDistSq = long.MaxValue;
				for (var i = 0; i < ownIdlePassengers.Count; i++)
				{
					var cand = ownIdlePassengers[i].Actor;
					if (cand.Info.Name != "init" || usedActors.Contains(cand))
						continue;

					// Prefer rookie Initiates over Veteran/Elite Initiates since rank gives no extra Bio Reactor power.
					var level = cand.TraitOrDefault<GainsExperience>()?.Level ?? 0;
					var distSq = (cand.CenterPosition - reactor.CenterPosition).HorizontalLengthSquared;
					if (level < bestLevel || (level == bestLevel && distSq < bestDistSq))
					{
						bestLevel = level;
						bestDistSq = distSq;
						bestInit = cand;
					}
				}

				if (bestInit == null)
					break;

				var mobile = bestInit.TraitOrDefault<Mobile>();
				if (!CanReachAnyAdjacentCell(mobile, bestInit, reactor))
					continue;

				bot.QueueOrder(new Order("EnterTransport", bestInit, Target.FromActor(reactor), false)
				{
					SuppressVisualFeedback = true
				});
				usedActors.Add(bestInit);
				assigned++;
			}
		}

		void ManageBattleFortresses(IBot bot)
		{
			var eligibleCount = 0;
			for (var i = 0; i < ownIdlePassengers.Count; i++)
			{
				if (GetBattleFortressCrewPriority(ownIdlePassengers[i].Actor.Info.Name) >= 0)
					eligibleCount++;
			}

			if (eligibleCount == 0)
				return;

			var anyEmptyFortress = false;
			for (var f = 0; f < ownBattleFortresses.Count; f++)
			{
				if (ownBattleFortresses[f].Cargo.PassengerCount == 0)
				{
					anyEmptyFortress = true;
					break;
				}
			}

			// Never leave a Battle Fortress completely empty when nearby infantry can crew it;
			// once all fortresses have an initial crew, keep 2 infantry in reserve for ground squads.
			var spare = anyEmptyFortress ? eligibleCount : eligibleCount - 2;
			if (spare <= 0)
				return;

			var rangeSq = WDist.FromCells(16).LengthSquared;
			usedActors.Clear();

			for (var f = 0; f < ownBattleFortresses.Count && spare > 0; f++)
			{
				var (fortress, cargo) = ownBattleFortresses[f];
				var freeSlots = Math.Min(cargo.Info.MaxWeight - cargo.PassengerCount, 2);
				for (var slot = 0; slot < freeSlots && spare > 0; slot++)
				{
					Actor bestInf = null;
					var bestPriority = int.MaxValue;
					var bestDistSq = rangeSq;
					for (var i = 0; i < ownIdlePassengers.Count; i++)
					{
						var (cand, passenger) = ownIdlePassengers[i];
						var prio = GetBattleFortressCrewPriority(cand.Info.Name);
						if (prio < 0)
							continue;

						if (usedActors.Contains(cand) || !cargo.HasSpace(passenger.Info.Weight))
							continue;

						var distSq = (cand.CenterPosition - fortress.CenterPosition).HorizontalLengthSquared;
						if (distSq > rangeSq)
							continue;

						if (prio < bestPriority || (prio == bestPriority && distSq < bestDistSq))
						{
							bestPriority = prio;
							bestDistSq = distSq;
							bestInf = cand;
						}
					}

					if (bestInf == null)
						break;

					bot.QueueOrder(new Order("EnterTransport", bestInf, Target.FromActor(fortress), false)
					{
						SuppressVisualFeedback = true
					});
					usedActors.Add(bestInf);
					spare--;
				}
			}
		}

		static int GetBattleFortressCrewPriority(string name)
		{
			return name switch
			{
				"ggi" => 0,
				"cleg" or "snipe" or "deso" or "virus" => 1,
				"tany" or "ghost" or "shk" or "flakt" => 2,
				"e1" => 3,
				_ => -1
			};
		}

		void ManageTankBunkers(IBot bot)
		{
			var eligibleCount = 0;
			for (var i = 0; i < ownIdlePassengers.Count; i++)
			{
				var cand = ownIdlePassengers[i].Actor;
				if (AIUtils.GetActorMetadata(cand.Info).HasWeapon
					&& cand.Info.Name is "ltnk" or "ytnk" or "mtnk" or "htnk" or "tnkd" or "ttnk" or "apoc" or "sref" or "mgtk" or "robo"
					&& cand.TraitOrDefault<Parasiteable>()?.IsParasitized != true)
					eligibleCount++;
			}

			var spare = eligibleCount - 1;
			if (spare <= 0)
				return;

			var rangeSq = WDist.FromCells(22).LengthSquared;
			usedActors.Clear();

			for (var b = 0; b < ownTankBunkers.Count && spare > 0; b++)
			{
				var (bunker, cargo) = ownTankBunkers[b];
				Actor bestTank = null;
				var bestScore = int.MinValue;

				for (var i = 0; i < ownIdlePassengers.Count; i++)
				{
					var (cand, passenger) = ownIdlePassengers[i];
					if (usedActors.Contains(cand)
						|| !AIUtils.GetActorMetadata(cand.Info).HasWeapon
						|| cand.Info.Name is not ("ltnk" or "ytnk" or "mtnk" or "htnk" or "tnkd" or "ttnk" or "apoc" or "sref" or "mgtk" or "robo")
						|| cand.TraitOrDefault<Parasiteable>()?.IsParasitized == true)
						continue;

					if (!cargo.Info.Types.Contains(passenger.Info.CargoType) || !cargo.HasSpace(passenger.Info.Weight))
						continue;

					var distSq = (cand.CenterPosition - bunker.CenterPosition).HorizontalLengthSquared;
					if (distSq > rangeSq)
						continue;

					var mobile = cand.TraitOrDefault<Mobile>();
					if (!CanReachAnyAdjacentCell(mobile, cand, bunker))
						continue;

					var cost = AIUtils.GetActorMetadata(cand.Info).Cost;
					var roleBonus = cand.Info.Name is "apoc" or "sref" or "htnk" or "ttnk" or "ytnk" ? 400 : 0;
					var score = (cost > 0 ? cost : 600) + roleBonus - (int)(distSq / (1024L * 1024L)) * 25;
					if (score > bestScore)
					{
						bestScore = score;
						bestTank = cand;
					}
				}

				if (bestTank == null)
					continue;

				bot.QueueOrder(new Order("EnterTransport", bestTank, Target.FromActor(bunker), false)
				{
					SuppressVisualFeedback = true
				});
				usedActors.Add(bestTank);
				spare--;
			}
		}

		void ManageIfvTactics(IBot bot)
		{
			// 1. Dispatch active Repair IFVs to heal nearby damaged friendly vehicles.
			if (ownRepairIfvs.Count > 0 && ownDamagedVehicles.Count > 0)
			{
				var repairRangeSq = WDist.FromCells(18).LengthSquared;
				usedActors.Clear();

				for (var i = 0; i < ownRepairIfvs.Count; i++)
				{
					var repairIfv = ownRepairIfvs[i];
					if (!repairIfv.IsIdle)
						continue;

					Actor bestPatient = null;
					var bestScore = long.MinValue;
					for (var v = 0; v < ownDamagedVehicles.Count; v++)
					{
						var (vehicle, _, health, isParasitized) = ownDamagedVehicles[v];
						if (vehicle == repairIfv || usedActors.Contains(vehicle) || vehicle.Info.HasTraitInfo<AircraftInfo>()
							|| !vehicle.GetEnabledTargetTypes().Overlaps(RepairTargetType))
							continue;

						var distSq = (vehicle.CenterPosition - repairIfv.CenterPosition).HorizontalLengthSquared;
						if (distSq > repairRangeSq)
							continue;

						var value = vehicle.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 400;
						var missingPct = 100 - health.HP * 100 / Math.Max(1, health.MaxHP);
						var parasiteBonus = isParasitized ? 3000L : 0L;
						var score = value + missingPct * 15L + parasiteBonus - distSq / (1024L * 1024L) * 10L;
						if (score > bestScore)
						{
							bestScore = score;
							bestPatient = vehicle;
						}
					}

					if (bestPatient != null)
					{
						bot.QueueOrder(new Order("Attack", repairIfv, Target.FromActor(bestPatient), false)
						{
							SuppressVisualFeedback = true
						});
						usedActors.Add(bestPatient);
					}
				}
			}

			// 2. Load empty idle IFVs with nearby Engineers (Repair IFV) or specialist combat crews.
			if (ownEmptyIfvs.Count == 0 || ownIdlePassengers.Count == 0)
				return;

			var boardRangeSq = WDist.FromCells(16).LengthSquared;
			var emptyIfvsRemaining = ownEmptyIfvs.Count;
			var needRepairIfv = ownRepairIfvs.Count == 0 && (ownDamagedVehicles.Count > 0 || ownEngineerCount >= 2 || !hasNeutralTech);
			var keepEmptyForAir = visibleEnemyAirThreat >= 3 ? 1 : 0;
			usedActors.Clear();

			for (var i = 0; i < ownEmptyIfvs.Count; i++)
			{
				if (emptyIfvsRemaining <= keepEmptyForAir)
					break;

				var (ifv, cargo) = ownEmptyIfvs[i];
				if (!ifv.IsIdle)
					continue;

				Actor chosenPassenger = null;
				var chosenPriority = int.MaxValue;
				var chosenDistSq = boardRangeSq;

				for (var p = 0; p < ownIdlePassengers.Count; p++)
				{
					var (cand, passenger) = ownIdlePassengers[p];
					if (usedActors.Contains(cand)
						|| !cargo.Info.Types.Contains(passenger.Info.CargoType)
						|| !cargo.HasSpace(passenger.Info.Weight))
						continue;

					var name = cand.Info.Name;
					int prio;
					if (needRepairIfv && name is "engineer" or "yengineer")
						prio = 0;
					else if (name is "snipe" or "cleg")
						prio = 1;
					else if (name == "ggi")
						prio = 2;
					else
						continue;

					var distSq = (cand.CenterPosition - ifv.CenterPosition).HorizontalLengthSquared;
					if (distSq > boardRangeSq)
						continue;

					if (prio < chosenPriority || (prio == chosenPriority && distSq < chosenDistSq))
					{
						chosenPriority = prio;
						chosenDistSq = distSq;
						chosenPassenger = cand;
					}
				}

				if (chosenPassenger == null)
					continue;

				bot.QueueOrder(new Order("EnterTransport", chosenPassenger, Target.FromActor(ifv), false)
				{
					SuppressVisualFeedback = true
				});
				usedActors.Add(chosenPassenger);
				emptyIfvsRemaining--;
				if (chosenPassenger.Info.Name is "engineer" or "yengineer")
					needRepairIfv = false;
			}
		}

		void ManageTeslaCoilCharging(IBot bot)
		{
			var isLowPower = powerManager != null && powerManager.PowerState != PowerState.Normal;
			var chargeRangeSq = WDist.FromCells(16).LengthSquared;
			var threatRadius = WDist.FromCells(14);
			usedActors.Clear();

			for (var c = 0; c < ownTeslaCoils.Count; c++)
			{
				var (coil, chargeable) = ownTeslaCoils[c];
				var desiredChargers = 0;

				if (isLowPower)
					desiredChargers = chargeable.Info.ChargersToPower;
				else
				{
					var enemyApproaching = false;
					foreach (var a in world.FindActorsInCircle(coil.CenterPosition, threatRadius))
					{
						if (!a.IsDead && a.AppearsHostileTo(coil) && !a.Info.HasTraitInfo<AircraftInfo>() && a.Info.HasTraitInfo<ITargetableInfo>())
						{
							enemyApproaching = true;
							break;
						}
					}

					if (enemyApproaching)
						desiredChargers = chargeable.Info.ChargersToOverchargeOnline;
				}

				if (desiredChargers == 0)
				{
					// Release troopers that were charging this coil once power is normal and no enemies remain nearby.
					for (var t = 0; t < ownTeslaTroopers.Count; t++)
					{
						var trooper = ownTeslaTroopers[t];
						if (trooper.CurrentActivity is Attack attack && attack.CurrentTarget.Type == TargetType.Actor
							&& attack.CurrentTarget.Actor == coil)
						{
							bot.QueueOrder(new Order("Stop", trooper, false)
							{
								SuppressVisualFeedback = true
							});
						}
					}

					continue;
				}

				var needed = desiredChargers - chargeable.ActiveChargerCount;
				if (needed <= 0)
					continue;

				for (var n = 0; n < needed; n++)
				{
					Actor bestTrooper = null;
					var bestDistSq = chargeRangeSq;

					for (var t = 0; t < ownTeslaTroopers.Count; t++)
					{
						var trooper = ownTeslaTroopers[t];
						if (usedActors.Contains(trooper) || !trooper.IsIdle || !trooper.AcceptsOrder("Attack"))
							continue;

						var distSq = (trooper.CenterPosition - coil.CenterPosition).HorizontalLengthSquared;
						if (distSq <= bestDistSq)
						{
							bestDistSq = distSq;
							bestTrooper = trooper;
						}
					}

					if (bestTrooper == null)
						break;

					bot.QueueOrder(new Order("Attack", bestTrooper, Target.FromActor(coil), false)
					{
						SuppressVisualFeedback = true
					});
					usedActors.Add(bestTrooper);
				}
			}
		}

		void ManageChronoTeleportTactics(IBot bot)
		{
			var safeHome = baseCenter != CPos.Zero ? baseCenter : player.HomeLocation;
			var dangerRadius = WDist.FromCells(8);
			var minBlinkDistSq = WDist.FromCells(9).LengthSquared;
			var defenseCheckRadius = WDist.FromCells(7);

			for (var i = 0; i < ownChronoUnits.Count; i++)
			{
				var (unit, chrono) = ownChronoUnits[i];
				if (!chrono.CanTeleport)
					continue;

				var health = unit.TraitOrDefault<IHealth>();
				var hpPct = health != null && health.MaxHP > 0 ? health.HP * 100 / health.MaxHP : 100;

				// 1. Emergency defensive blink back to base when critically injured under nearby fire.
				if (hpPct <= 35 && safeHome != CPos.Zero && (unit.Location - safeHome).LengthSquared > 36)
				{
					var enemyClose = false;
					foreach (var a in world.FindActorsInCircle(unit.CenterPosition, dangerRadius))
					{
						if (!a.IsDead && a.AppearsHostileTo(unit) && a.Info.HasTraitInfo<AttackBaseInfo>())
						{
							enemyClose = true;
							break;
						}
					}

					if (enemyClose && player.Shroud.IsExplored(safeHome))
					{
						bot.QueueOrder(new Order(ChronoTeleport.TeleportOrderID, unit, Target.FromCell(world, safeHome), false)
						{
							SuppressVisualFeedback = true
						});
						continue;
					}
				}

				// 2. Offensive ambush blink for healthy idle Chrono Legionnaires / Commandos / Ivans onto exposed high-value targets.
				if (!unit.IsIdle || hpPct < 75 || visibleEnemyTargets.Count == 0)
					continue;

				var isChronoCommando = unit.Info.Name == "ccomand";
				var isChronoIvan = unit.Info.Name == "civan";
				var safeLongJumpDistSq = WDist.FromCells(26).LengthSquared;
				Actor bestTarget = null;
				var bestScore = int.MinValue;
				for (var t = 0; t < visibleEnemyTargets.Count; t++)
				{
					var target = visibleEnemyTargets[t];
					if (target.IsDead || !target.IsInWorld || !player.Shroud.IsExplored(target.Location))
						continue;

					var jumpDistSq = (target.CenterPosition - unit.CenterPosition).HorizontalLengthSquared;
					if (jumpDistSq < minBlinkDistSq)
						continue;

					if (target.Info.HasTraitInfo<AircraftInfo>())
						continue;

					if (isChronoCommando)
					{
						var canC4 = false;
						foreach (var d in target.TraitsImplementing<IDemolishable>())
						{
							if (d.IsValidTarget(target, unit))
							{
								canC4 = true;
								break;
							}
						}

						if (!canC4)
							continue;
					}
					else if (isChronoIvan)
					{
						var bombable = target.TraitOrDefault<IvanBombable>();
						if (bombable == null || bombable.IsTraitDisabled || bombable.HasBomb)
							continue;
					}
					else if (AIUtils.IsInvulnerableToDamage(target, unit) && target.TraitOrDefault<TemporalErasable>()?.IsErasing != true)
					{
						// Skip Iron Curtained / Force Shielded targets (allow Chrono Legionnaires to stack on already-erasing targets).
						continue;
					}

					var score = ScoreChronoTarget(target);
					if (score <= 0)
						continue;

					var nearbyDefenses = 0;
					var nearbyCombatUnits = 0;
					foreach (var guard in world.FindActorsInCircle(target.CenterPosition, defenseCheckRadius))
					{
						if (guard.IsDead || !guard.AppearsHostileTo(unit))
							continue;

						if (guard.Info.HasTraitInfo<BuildingInfo>() && guard.Info.HasTraitInfo<AttackBaseInfo>())
							nearbyDefenses++;
						else if (guard.Info.HasTraitInfo<MobileInfo>() && guard.Info.HasTraitInfo<AttackBaseInfo>())
							nearbyCombatUnits++;
					}

					if (nearbyDefenses > 1)
						continue;

					// Long cross-map jumps incur a lengthy post-teleport phase-in freeze; only commit when landing zone is clear.
					if (jumpDistSq > safeLongJumpDistSq && (nearbyDefenses > 0 || nearbyCombatUnits > 0))
						continue;

					score -= nearbyDefenses * 800 + nearbyCombatUnits * 250;
					if (score > bestScore)
					{
						bestScore = score;
						bestTarget = target;
					}
				}

				if (bestTarget == null)
					continue;

				var pos = unit.TraitOrDefault<IPositionable>();
				if (pos == null)
					continue;

				CPos? landingCell = null;
				var bestLandingScore = int.MinValue;
				foreach (var tile in world.Map.FindTilesInAnnulus(bestTarget.Location, 2, 4))
				{
					if (!world.Map.Contains(tile) || !player.Shroud.IsExplored(tile))
						continue;

					if (!pos.CanEnterCell(tile) || pos.GetAvailableSubCell(tile) == SubCell.Invalid)
						continue;

					var tilePos = world.Map.CenterOfCell(tile);
					var tileThreat = 0;
					foreach (var nearby in world.FindActorsInCircle(tilePos, WDist.FromCells(5)))
					{
						if (!nearby.IsDead && nearby.AppearsHostileTo(unit) && nearby.Info.HasTraitInfo<AttackBaseInfo>())
							tileThreat += nearby.Info.Name is "dog" or "ydog" or "yadog" ? 3 : 1;
					}

					var tileScore = -tileThreat * 500 - (tile - unit.Location).LengthSquared / 4;
					if (tileScore > bestLandingScore)
					{
						bestLandingScore = tileScore;
						landingCell = tile;
						if (tileThreat == 0)
							break;
					}
				}

				if (landingCell == null)
					continue;

				bot.QueueOrder(new Order(ChronoTeleport.TeleportOrderID, unit, Target.FromCell(world, landingCell.Value), false)
				{
					SuppressVisualFeedback = true
				});

				// Chrono Commandos demolish structures via C4 rather than their anti-infantry weapon.
				var useC4 = false;
				if (unit.AcceptsOrder("C4"))
				{
					foreach (var d in bestTarget.TraitsImplementing<IDemolishable>())
					{
						if (d.IsValidTarget(bestTarget, unit))
						{
							useC4 = true;
							break;
						}
					}
				}

				bot.QueueOrder(new Order(useC4 ? "C4" : "Attack", unit, Target.FromActor(bestTarget), true)
				{
					SuppressVisualFeedback = true
				});
			}
		}

		void ManageSpecialistTactics(IBot bot)
		{
			if (ownC4Commandos.Count > 0 && enemyBuildings.Count > 0)
				ManageC4Commandos(bot);

			if (ownBorisUnits.Count > 0 && enemyBuildings.Count > 0)
				ManageBorisStructureStrikes(bot);

			if (ownYuriPrimes.Count > 0 && enemyBuildings.Count > 0)
				ManageYuriPrimeBuildingCapture(bot);

			if (ownTerrorDrones.Count > 0 && visibleEnemyVehicles.Count > 0)
				ManageTerrorDroneHunting(bot);

			if (ownMagnetrons.Count > 0 && (visibleEnemyVehicles.Count > 0 || enemyBuildings.Count > 0))
				ManageMagnetronTargeting(bot);

			if (ownDemoUnits.Count > 0 && (enemyBuildings.Count > 0 || visibleEnemyVehicles.Count > 0))
				ManageDemoUnitTargeting(bot);

			if (ownIvanBombers.Count > 0 && (enemyBuildings.Count > 0 || visibleEnemyVehicles.Count > 0))
				ManageIvanBombers(bot);

			if (ownIdleDogs.Count > 0 && visibleEnemyInfantry.Count > 0)
				ManageAttackDogInterception(bot);
		}

		void ManageHoldingMagnetrons(IBot bot)
		{
			var selfCrushGuardSq = new WDist(2560).LengthSquared;
			var foundAnyMagnetron = false;

			foreach (var tp in world.ActorsWithTrait<MagnetronController>())
			{
				var mag = tp.Actor;
				if (mag.Owner != player || mag.IsDead || !mag.IsInWorld)
					continue;

				foundAnyMagnetron = true;
				var controller = tp.Trait;
				if (!controller.IsHoldingTarget)
					continue;

				var held = controller.HeldTarget;
				if (held == null || held.IsDead || held.Disposed || !held.IsInWorld)
					continue;

				var tooCloseToSelf = (held.CenterPosition - mag.CenterPosition).HorizontalLengthSquared <= selfCrushGuardSq;
				var heldCell = world.Map.CellContaining(held.CenterPosition);
				var overLethalCell = false;
				var overFriendly = false;

				if (world.Map.Contains(heldCell))
				{
					var heldMobile = held.TraitOrDefault<Mobile>();
					if (heldMobile != null && !heldMobile.CanEnterCell(heldCell, ignoreActor: held, check: BlockedByActor.None))
						overLethalCell = true;

					foreach (var occ in world.ActorMap.GetActorsAt(heldCell))
					{
						if (occ == held || occ == mag || occ.IsDead || occ.Disposed)
							continue;

						if (occ.Owner.IsAlliedWith(player))
							overFriendly = true;
						else if (occ.Owner.RelationshipWith(player) == PlayerRelationship.Enemy
							&& (AIUtils.GetActorMetadata(occ.Info).IsBuilding || occ.GetEnabledTargetTypes().Contains("Vehicle")))
							overLethalCell = true;
					}
				}

				if (tooCloseToSelf || (overLethalCell && !overFriendly))
					bot.QueueOrder(new Order("Stop", mag, false) { SuppressVisualFeedback = true });
			}

			hasOwnMagnetrons = foundAnyMagnetron;
		}

		void ManageAttackDogInterception(IBot bot)
		{
			var basePerimeterSq = WDist.FromCells(18).LengthSquared;
			var interceptRangeSq = WDist.FromCells(20).LengthSquared;
			var center = baseCenter != CPos.Zero ? baseCenter : player.HomeLocation;
			var centerPos = world.Map.CenterOfCell(center);
			usedActors.Clear();

			for (var i = 0; i < ownIdleDogs.Count; i++)
			{
				var dog = ownIdleDogs[i];
				var mobile = dog.TraitOrDefault<Mobile>();
				Actor bestVictim = null;
				var bestScore = int.MinValue;

				for (var e = 0; e < visibleEnemyInfantry.Count; e++)
				{
					var target = visibleEnemyInfantry[e];
					if (target.IsDead || !target.IsInWorld || usedActors.Contains(target))
						continue;

					if (target.Info.Name is "dog" or "ydog" or "yadog" || target.Info.HasTraitInfo<AircraftInfo>())
						continue;

					if (AIUtils.IsInvulnerableToDamage(target, dog))
						continue;

					var distToDogSq = (target.CenterPosition - dog.CenterPosition).HorizontalLengthSquared;
					if (distToDogSq > interceptRangeSq)
						continue;

					var targetMeta = AIUtils.GetActorMetadata(target.Info);
					var isSpy = target.Info.HasTraitInfo<InfiltratesInfo>() || target.Info.HasTraitInfo<DisguiseInfo>();
					var isHighThreat = isSpy || targetMeta.IsCapturer || targetMeta.IsDemolisher
						|| target.Info.Name is "tany" or "boris" or "yuripr" or "ghost" or "cleg" or "ccomand" or "ivan" or "civan" or "snipe" or "virus";

					var nearOwnBase = (target.CenterPosition - centerPos).HorizontalLengthSquared <= basePerimeterSq;
					if (!nearOwnBase)
					{
						for (var aIdx = 0; aIdx < ownBaseAnchors.Count; aIdx++)
						{
							if ((target.CenterPosition - ownBaseAnchors[aIdx]).HorizontalLengthSquared <= basePerimeterSq)
							{
								nearOwnBase = true;
								break;
							}
						}
					}

					if (!isHighThreat && !nearOwnBase)
						continue;

					if (mobile != null && pathFinder != null
						&& !pathFinder.PathMightExistForLocomotorBlockedByImmovable(mobile.Locomotor, dog.Location, target.Location))
						continue;

					var score = (isSpy ? 4500 : isHighThreat ? 2800 : 1200)
						+ (nearOwnBase ? 1000 : 0)
						- (int)(distToDogSq / (1024L * 1024L)) * 120;
					if (score > bestScore)
					{
						bestScore = score;
						bestVictim = target;
					}
				}

				if (bestVictim != null)
				{
					bot.QueueOrder(new Order("Attack", dog, Target.FromActor(bestVictim), false)
					{
						SuppressVisualFeedback = true
					});
					usedActors.Add(bestVictim);
				}
			}
		}

		void ManageC4Commandos(IBot bot)
		{
			var rangeSq = WDist.FromCells(14).LengthSquared;
			var defenseRadius = WDist.FromCells(6);

			for (var i = 0; i < ownC4Commandos.Count; i++)
			{
				var commando = ownC4Commandos[i];
				var mobile = commando.TraitOrDefault<Mobile>();
				Actor bestBuilding = null;
				var bestScore = int.MinValue;

				for (var b = 0; b < enemyBuildings.Count; b++)
				{
					var target = enemyBuildings[b];
					if (target.IsDead || !target.IsInWorld || !player.Shroud.IsExplored(target.Location)
						|| AIUtils.IsInvulnerableToDamage(target, player.PlayerActor))
						continue;

					var distSq = (target.CenterPosition - commando.CenterPosition).HorizontalLengthSquared;
					if (distSq > rangeSq)
						continue;

					var canDemolish = false;
					foreach (var d in target.TraitsImplementing<IDemolishable>())
					{
						if (d.IsValidTarget(target, commando))
						{
							canDemolish = true;
							break;
						}
					}

					if (!canDemolish)
						continue;

					if (!CanReachAnyAdjacentCell(mobile, commando, target))
						continue;

					var closeDefenses = 0;
					foreach (var nearby in world.FindActorsInCircle(target.CenterPosition, defenseRadius))
					{
						if (!nearby.IsDead && nearby.AppearsHostileTo(commando)
							&& (nearby.Info.Name is "dog" or "ydog" or "yadog" || (nearby.Info.HasTraitInfo<BuildingInfo>() && nearby.Info.HasTraitInfo<AttackBaseInfo>())))
							closeDefenses++;
					}

					if (closeDefenses >= 2)
						continue;

					var score = ScoreSpecialistBuildingTarget(target) - (int)(distSq / (1024L * 1024L)) * 120 - closeDefenses * 900;
					if (score > bestScore)
					{
						bestScore = score;
						bestBuilding = target;
					}
				}

				if (bestBuilding != null)
				{
					bot.QueueOrder(new Order("C4", commando, Target.FromActor(bestBuilding), false)
					{
						SuppressVisualFeedback = true
					});
				}
			}
		}

		void ManageBorisStructureStrikes(IBot bot)
		{
			var rangeSq = WDist.FromCells(16).LengthSquared;
			for (var i = 0; i < ownBorisUnits.Count; i++)
			{
				var boris = ownBorisUnits[i];
				Actor bestBuilding = null;
				var bestScore = int.MinValue;

				for (var b = 0; b < enemyBuildings.Count; b++)
				{
					var target = enemyBuildings[b];
					if (target.IsDead || !target.IsInWorld || !player.Shroud.IsExplored(target.Location)
						|| AIUtils.IsInvulnerableToDamage(target, player.PlayerActor))
						continue;

					var distSq = (target.CenterPosition - boris.CenterPosition).HorizontalLengthSquared;
					if (distSq > rangeSq)
						continue;

					var score = ScoreSpecialistBuildingTarget(target) - (int)(distSq / (1024L * 1024L)) * 90;
					if (score > bestScore)
					{
						bestScore = score;
						bestBuilding = target;
					}
				}

				if (bestBuilding != null)
				{
					bot.QueueOrder(new Order("Attack", boris, Target.FromActor(bestBuilding), false)
					{
						SuppressVisualFeedback = true
					});
				}
			}
		}

		void ManageYuriPrimeBuildingCapture(IBot bot)
		{
			var rangeSq = WDist.FromCells(20).LengthSquared;
			for (var i = 0; i < ownYuriPrimes.Count; i++)
			{
				var (yuriPrime, controller) = ownYuriPrimes[i];

				// Do not drop an already mind-controlled high-value structure just to chase a weaker target.
				if (controller.SlaveCount > 0)
					continue;

				Actor bestBuilding = null;
				var bestScore = int.MinValue;

				for (var b = 0; b < enemyBuildings.Count; b++)
				{
					var target = enemyBuildings[b];
					if (target.IsDead || !target.IsInWorld || !player.Shroud.IsExplored(target.Location)
						|| AIUtils.IsInvulnerableToDamage(target, player.PlayerActor))
						continue;

					if (!target.GetEnabledTargetTypes().Overlaps(MindControlTargetType))
						continue;

					var distSq = (target.CenterPosition - yuriPrime.CenterPosition).HorizontalLengthSquared;
					if (distSq > rangeSq)
						continue;

					var score = ScoreSpecialistBuildingTarget(target) - (int)(distSq / (1024L * 1024L)) * 80;
					if (score > bestScore)
					{
						bestScore = score;
						bestBuilding = target;
					}
				}

				if (bestBuilding != null)
				{
					bot.QueueOrder(new Order("Attack", yuriPrime, Target.FromActor(bestBuilding), false)
					{
						SuppressVisualFeedback = true
					});
				}
			}
		}

		void ManageTerrorDroneHunting(IBot bot)
		{
			var rangeSq = WDist.FromCells(16).LengthSquared;
			usedActors.Clear();

			for (var i = 0; i < ownTerrorDrones.Count; i++)
			{
				var drone = ownTerrorDrones[i];
				var mobile = drone.TraitOrDefault<Mobile>();
				Actor bestVehicle = null;
				var bestScore = int.MinValue;

				for (var v = 0; v < visibleEnemyVehicles.Count; v++)
				{
					var target = visibleEnemyVehicles[v];
					if (target.IsDead || !target.IsInWorld || usedActors.Contains(target)
						|| AIUtils.IsInvulnerableToDamage(target, drone))
						continue;

					if (!target.GetEnabledTargetTypes().Overlaps(ParasiteVehicleTargetType))
						continue;

					var parasiteable = target.TraitOrDefault<Parasiteable>();
					if (parasiteable == null || parasiteable.IsParasitized)
						continue;

					var distSq = (target.CenterPosition - drone.CenterPosition).HorizontalLengthSquared;
					if (distSq > rangeSq)
						continue;

					if (mobile != null && pathFinder != null
						&& !pathFinder.PathMightExistForLocomotorBlockedByImmovable(mobile.Locomotor, drone.Location, target.Location))
						continue;

					var cost = target.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 500;
					var bonus = target.Info.HasTraitInfo<HarvesterInfo>() || target.Info.Name == "smin" ? 2200 : 0;
					var score = cost + bonus - (int)(distSq / (1024L * 1024L)) * 80;
					if (score > bestScore)
					{
						bestScore = score;
						bestVehicle = target;
					}
				}

				if (bestVehicle != null)
				{
					bot.QueueOrder(new Order("Attack", drone, Target.FromActor(bestVehicle), false)
					{
						SuppressVisualFeedback = true
					});
					usedActors.Add(bestVehicle);
				}
			}
		}

		void ManageMagnetronTargeting(IBot bot)
		{
			// Magnetrons default to ReturnFire stance; actively task idle Magnetrons onto high-value armor or structures.
			// Active holds are handled at fast cadence by ManageHoldingMagnetrons.
			var rangeSq = WDist.FromCells(16).LengthSquared;
			var minLiftRangeSq = WDist.FromCells(3).LengthSquared;
			for (var i = 0; i < ownMagnetrons.Count; i++)
			{
				var mag = ownMagnetrons[i];
				var controller = mag.TraitOrDefault<MagnetronController>();
				if (controller != null && controller.IsHoldingTarget)
					continue;

				Actor bestTarget = null;
				var bestScore = int.MinValue;

				for (var v = 0; v < visibleEnemyVehicles.Count; v++)
				{
					var target = visibleEnemyVehicles[v];
					if (target.IsDead || !target.IsInWorld || AIUtils.IsInvulnerableToDamage(target, mag))
						continue;

					var liftable = target.TraitOrDefault<MagnetronLiftable>();
					if (liftable == null || !liftable.CanBeLiftedBy(target, mag))
						continue;

					var distSq = (target.CenterPosition - mag.CenterPosition).HorizontalLengthSquared;
					if (distSq > rangeSq || distSq < minLiftRangeSq)
						continue;

					var cost = AIUtils.GetActorMetadata(target.Info).Cost;
					var score = (cost > 0 ? cost : 500) + 800 - (int)(distSq / (1024L * 1024L)) * 75;
					if (score > bestScore)
					{
						bestScore = score;
						bestTarget = target;
					}
				}

				if (bestTarget == null)
				{
					for (var b = 0; b < enemyBuildings.Count; b++)
					{
						var target = enemyBuildings[b];
						if (target.IsDead || !target.IsInWorld || !player.Shroud.IsExplored(target.Location)
							|| AIUtils.IsInvulnerableToDamage(target, mag))
							continue;

						var distSq = (target.CenterPosition - mag.CenterPosition).HorizontalLengthSquared;
						if (distSq > rangeSq)
							continue;

						var score = ScoreSpecialistBuildingTarget(target) - (int)(distSq / (1024L * 1024L)) * 90;
						if (score > bestScore)
						{
							bestScore = score;
							bestTarget = target;
						}
					}
				}

				if (bestTarget != null)
				{
					bot.QueueOrder(new Order("Attack", mag, Target.FromActor(bestTarget), false)
					{
						SuppressVisualFeedback = true
					});
				}
			}
		}

		void ManageDemoUnitTargeting(IBot bot)
		{
			var rangeSq = WDist.FromCells(18).LengthSquared;
			var clusterRadius = WDist.FromCells(4);

			for (var i = 0; i < ownDemoUnits.Count; i++)
			{
				var demo = ownDemoUnits[i];
				var mobile = demo.TraitOrDefault<Mobile>();
				Actor bestTarget = null;
				var bestScore = 1000;

				for (var b = 0; b < enemyBuildings.Count; b++)
				{
					var target = enemyBuildings[b];
					if (target.IsDead || !target.IsInWorld || !player.Shroud.IsExplored(target.Location)
						|| AIUtils.IsInvulnerableToDamage(target, player.PlayerActor))
						continue;

					var distSq = (target.CenterPosition - demo.CenterPosition).HorizontalLengthSquared;
					if (distSq > rangeSq)
						continue;

					if (!CanReachAnyAdjacentCell(mobile, demo, target))
						continue;

					var clusterValue = ScoreSpecialistBuildingTarget(target);
					foreach (var nearby in world.FindActorsInCircle(target.CenterPosition, clusterRadius))
					{
						if (nearby != target && !nearby.IsDead && nearby.AppearsHostileTo(demo))
							clusterValue += (nearby.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 200) / 2;
					}

					var score = clusterValue - (int)(distSq / (1024L * 1024L)) * 75;
					if (score > bestScore)
					{
						bestScore = score;
						bestTarget = target;
					}
				}

				if (bestTarget != null)
				{
					bot.QueueOrder(new Order("Attack", demo, Target.FromActor(bestTarget), false)
					{
						SuppressVisualFeedback = true
					});
				}
			}
		}

		void ManageIvanBombers(IBot bot)
		{
			// Crazy Ivan and Chrono Ivan lack AutoTarget; actively task idle bombers onto unbombed high-value targets.
			var rangeSq = WDist.FromCells(16).LengthSquared;
			usedActors.Clear();

			for (var i = 0; i < ownIvanBombers.Count; i++)
			{
				var ivan = ownIvanBombers[i];
				var mobile = ivan.TraitOrDefault<Mobile>();
				Actor bestTarget = null;
				var bestScore = int.MinValue;

				for (var b = 0; b < enemyBuildings.Count; b++)
				{
					var target = enemyBuildings[b];
					if (target.IsDead || !target.IsInWorld || usedActors.Contains(target) || !player.Shroud.IsExplored(target.Location))
						continue;

					var bombable = target.TraitOrDefault<IvanBombable>();
					if (bombable == null || bombable.IsTraitDisabled || bombable.HasBomb)
						continue;

					var distSq = (target.CenterPosition - ivan.CenterPosition).HorizontalLengthSquared;
					if (distSq > rangeSq)
						continue;

					if (!CanReachAnyAdjacentCell(mobile, ivan, target))
						continue;

					var score = ScoreSpecialistBuildingTarget(target) - (int)(distSq / (1024L * 1024L)) * 100;
					if (score > bestScore)
					{
						bestScore = score;
						bestTarget = target;
					}
				}

				for (var v = 0; v < visibleEnemyVehicles.Count; v++)
				{
					var target = visibleEnemyVehicles[v];
					if (target.IsDead || !target.IsInWorld || usedActors.Contains(target))
						continue;

					var bombable = target.TraitOrDefault<IvanBombable>();
					if (bombable == null || bombable.IsTraitDisabled || bombable.HasBomb)
						continue;

					var distSq = (target.CenterPosition - ivan.CenterPosition).HorizontalLengthSquared;
					if (distSq > rangeSq)
						continue;

					if (mobile != null && pathFinder != null
						&& !pathFinder.PathMightExistForLocomotorBlockedByImmovable(mobile.Locomotor, ivan.Location, target.Location))
						continue;

					var cost = target.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 500;
					var bonus = target.Info.HasTraitInfo<HarvesterInfo>() || target.Info.Name == "smin" ? 2600 : 600;
					var score = cost + bonus - (int)(distSq / (1024L * 1024L)) * 100;
					if (score > bestScore)
					{
						bestScore = score;
						bestTarget = target;
					}
				}

				if (bestTarget != null)
				{
					bot.QueueOrder(new Order("Attack", ivan, Target.FromActor(bestTarget), false)
					{
						SuppressVisualFeedback = true
					});
					usedActors.Add(bestTarget);
				}
			}
		}

		static int ScoreSpecialistBuildingTarget(Actor building)
		{
			var cost = building.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 300;
			if (building.Info.HasTraitInfo<SupportPowerInfo>())
				return cost + 3000;

			if (building.Info.HasTraitInfo<BaseBuildingInfo>())
				return cost + 2400;

			if (building.Info.HasTraitInfo<ProductionInfo>() || building.Info.HasTraitInfo<RefineryInfo>())
				return cost + 1400;

			if (building.Info.HasTraitInfo<AttackBaseInfo>())
				return cost + 1200;

			if (building.Info.HasTraitInfo<PowerInfo>())
				return cost + 800;

			return cost;
		}

		static int ScoreChronoTarget(Actor target)
		{
			if (target.Info.HasTraitInfo<SupportPowerInfo>())
				return 4000;

			if (target.Info.HasTraitInfo<BaseBuildingInfo>())
				return 3600;

			if (target.Info.HasTraitInfo<HarvesterInfo>() || target.Info.Name == "smin")
				return 3200;

			if (target.Info.HasTraitInfo<RefineryInfo>())
				return 2800;

			var cost = target.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 0;
			return cost >= 1200 ? 2200 + cost / 2 : 0;
		}

		void ManageTacticalRetreat(IBot bot)
		{
			staleCooldownKeys.Clear();
			foreach (var kv in retreatCooldownUntil)
			{
				if (kv.Key == null || kv.Key.IsDead || kv.Key.Disposed || world.WorldTick >= kv.Value)
					staleCooldownKeys.Add(kv.Key);
			}

			for (var i = 0; i < staleCooldownKeys.Count; i++)
				retreatCooldownUntil.Remove(staleCooldownKeys[i]);

			var dangerRadius = WDist.FromCells(10);
			var supportRangeSq = WDist.FromCells(26).LengthSquared;
			var home = baseCenter != CPos.Zero ? baseCenter : player.HomeLocation;
			var hasRepairCash = playerResources == null || playerResources.GetCashAndResources() >= 300;
			var retreated = 0;

			for (var i = 0; i < ownRetreatCandidates.Count && retreated < 3; i++)
			{
				var (unit, unitHealth) = ownRetreatCandidates[i];
				if (retreatCooldownUntil.ContainsKey(unit) || !unit.AcceptsOrder("Move"))
					continue;

				// Do not abort active dedicated tasks (e.g. C4 planting, Magnetron hold, Chrono blink) unless critically low HP.
				if (unitHealth.HP * 100 >= unitHealth.MaxHP * 20 && IsUnitOnDedicatedTask(unit))
					continue;

				var enemyNear = false;
				foreach (var a in world.FindActorsInCircle(unit.CenterPosition, dangerRadius))
				{
					if (!a.IsDead && a.AppearsHostileTo(unit) && a.Info.HasTraitInfo<AttackBaseInfo>())
					{
						enemyNear = true;
						break;
					}
				}

				if (!enemyNear)
					continue;

				var repairable = unit.TraitOrDefault<Repairable>();
				var mobile = unit.TraitOrDefault<Mobile>();

				// Prefer retreating damaged vehicles directly to a friendly Service Depot.
				if (hasRepairCash && repairable != null && ownDepots.Count > 0 && unit.AcceptsOrder("Repair"))
				{
					Actor bestDepot = null;
					var bestDistSq = supportRangeSq;
					for (var d = 0; d < ownDepots.Count; d++)
					{
						var depot = ownDepots[d];
						if (!repairable.Info.RepairActors.Contains(depot.Info.Name))
							continue;

						var distSq = (unit.CenterPosition - depot.CenterPosition).HorizontalLengthSquared;
						if (distSq <= bestDistSq)
						{
							bestDistSq = distSq;
							bestDepot = depot;
						}
					}

					if (bestDepot != null
						&& (mobile == null || pathFinder == null
							|| pathFinder.PathMightExistForLocomotorBlockedByImmovable(mobile.Locomotor, unit.Location, world.Map.CellContaining(bestDepot.CenterPosition))))
					{
						bot.QueueOrder(new Order("Repair", unit, Target.FromActor(bestDepot), false)
						{
							SuppressVisualFeedback = true
						});
						retreatCooldownUntil[unit] = world.WorldTick + 250;
						retreated++;
						continue;
					}
				}

				// Prefer retreating wounded hero infantry to a captured Tech Hospital.
				if (repairable != null && ownHospitals.Count > 0 && unit.AcceptsOrder("Repair"))
				{
					Actor bestHospital = null;
					var bestDistSq = supportRangeSq;
					for (var h = 0; h < ownHospitals.Count; h++)
					{
						var hosp = ownHospitals[h];
						if (!repairable.Info.RepairActors.Contains(hosp.Info.Name))
							continue;

						var distSq = (unit.CenterPosition - hosp.CenterPosition).HorizontalLengthSquared;
						if (distSq <= bestDistSq)
						{
							bestDistSq = distSq;
							bestHospital = hosp;
						}
					}

					if (bestHospital != null && CanReachAnyAdjacentCell(mobile, unit, bestHospital))
					{
						bot.QueueOrder(new Order("Repair", unit, Target.FromActor(bestHospital), false)
						{
							SuppressVisualFeedback = true
						});
						retreatCooldownUntil[unit] = world.WorldTick + 250;
						retreated++;
						continue;
					}
				}

				if (home != CPos.Zero && (unit.Location - home).LengthSquared > 36)
				{
					bot.QueueOrder(new Order("Move", unit, Target.FromCell(world, home), false)
					{
						SuppressVisualFeedback = true
					});
					retreatCooldownUntil[unit] = world.WorldTick + 200;
					retreated++;
				}
			}
		}

		void ManageDesolatorDeployment(IBot bot)
		{
			var deployRange = WDist.FromCells(6);
			var undeployRange = WDist.FromCells(8);
			var friendlySafeRangeSq = WDist.FromCells(4).LengthSquared;

			for (var i = 0; i < ownDesolators.Count; i++)
			{
				var (actor, deploy) = ownDesolators[i];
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

			for (var i = 0; i < ownDeployableGIs.Count; i++)
			{
				var (actor, deploy) = ownDeployableGIs[i];
				var isGI = actor.Info.Name == "e1";
				var isDeployed = deploy.DeployState == DeployState.Deployed;

				if (isGI)
				{
					var nearBase = (actor.CenterPosition - basePos).HorizontalLengthSquared <= baseRangeSq;
					if (!nearBase)
					{
						for (var aIdx = 0; aIdx < ownBaseAnchors.Count; aIdx++)
						{
							if ((actor.CenterPosition - ownBaseAnchors[aIdx]).HorizontalLengthSquared <= baseRangeSq)
							{
								nearBase = true;
								break;
							}
						}
					}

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

			for (var i = 0; i < ownSiegeChoppers.Count; i++)
			{
				var (actor, deploy) = ownSiegeChoppers[i];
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

				var health = actor.TraitOrDefault<IHealth>();
				var criticallyDamaged = health != null && health.MaxHP > 0 && health.HP * 100 < health.MaxHP * 40;

				if (deploy.DeployState == DeployState.Undeployed && hasArtilleryTarget && !closeThreat && !criticallyDamaged)
				{
					var cell = actor.Location;
					if (world.Map.Contains(cell)
						&& !world.ActorMap.AnyActorsAt(cell)
						&& (deploy.Info.AllowedTerrainTypes.Count == 0 || deploy.Info.AllowedTerrainTypes.Contains(world.Map.GetTerrainInfo(cell).Type)))
						bot.QueueOrder(new Order("GrantConditionOnDeploy", actor, false) { SuppressVisualFeedback = true });
				}
				else if (isDeployed && (!hasArtilleryTarget || closeThreat || criticallyDamaged))
				{
					bot.QueueOrder(new Order("GrantConditionOnDeploy", actor, false) { SuppressVisualFeedback = true });
				}
			}
		}

		void ManageTimedDeployAbilities(IBot bot)
		{
			for (var i = 0; i < ownTimedDeployers.Count; i++)
			{
				var (actor, _) = ownTimedDeployers[i];
				var name = actor.Info.Name;
				if (name == "yuri")
				{
					var hostileInfantry = 0;
					var highValueHostile = false;
					var friendlyInfantry = 0;
					foreach (var a in world.FindActorsInCircle(actor.CenterPosition, WDist.FromCells(3)))
					{
						if (a == actor || a.IsDead || !a.GetEnabledTargetTypes().Overlaps(InfantryTargetType))
							continue;

						if (a.AppearsHostileTo(actor))
						{
							if (AIUtils.IsInvulnerableToDamage(a, actor))
								continue;

							hostileInfantry++;
							if (AIUtils.GetActorMetadata(a.Info).Cost >= 600)
								highValueHostile = true;
						}
						else if (a.AppearsFriendlyTo(actor))
							friendlyInfantry++;
					}

					if ((hostileInfantry >= 2 || highValueHostile) && friendlyInfantry == 0)
						bot.QueueOrder(new Order("GrantTimedConditionOnDeploy", actor, false) { SuppressVisualFeedback = true });
				}
				else if (name == "yuripr")
				{
					var hostileCount = 0;
					var hostileValue = 0;
					var friendlyValue = 0;
					foreach (var a in world.FindActorsInCircle(actor.CenterPosition, WDist.FromCells(5)))
					{
						if (a == actor || a.IsDead)
							continue;

						var meta = AIUtils.GetActorMetadata(a.Info);
						if (meta.IsAircraft || meta.IsBuilding)
							continue;

						var cost = meta.Cost > 0 ? meta.Cost : 200;
						if (a.AppearsHostileTo(actor))
						{
							if (AIUtils.IsInvulnerableToDamage(a, actor))
								continue;

							hostileCount++;
							hostileValue += cost;
						}
						else if (a.AppearsFriendlyTo(actor))
							friendlyValue += cost;
					}

					if (hostileCount >= 2 && hostileValue > friendlyValue * 3)
						bot.QueueOrder(new Order("GrantTimedConditionOnDeploy", actor, false) { SuppressVisualFeedback = true });
				}
				else if (name == "caos")
				{
					var hostileTargets = 0;
					var hostileValue = 0;
					var friendlyValue = 0;
					foreach (var a in world.FindActorsInCircle(actor.CenterPosition, WDist.FromCells(3)))
					{
						if (a == actor || a.IsDead || !a.Info.HasTraitInfo<BerserkableInfo>())
							continue;

						var cost = AIUtils.GetActorMetadata(a.Info).Cost;
						var val = cost > 0 ? cost : 300;
						if (a.AppearsHostileTo(actor))
						{
							hostileTargets++;
							hostileValue += val;
						}
						else if (a.AppearsFriendlyTo(actor))
							friendlyValue += val;
					}

					if (hostileTargets >= 2 && (friendlyValue == 0 || (hostileValue >= 1000 && hostileValue > friendlyValue * 3)))
						bot.QueueOrder(new Order("GrantTimedConditionOnDeploy", actor, false) { SuppressVisualFeedback = true });
				}
			}
		}

		static bool IsUnitOnDedicatedTask(Actor unit)
		{
			foreach (var task in unit.TraitsImplementing<IBotDedicatedTask>())
				if (task.IsExecutingDedicatedTask)
					return true;

			if (unit.IsIdle)
				return false;

			var activity = unit.CurrentActivity;
			while (activity != null)
			{
				var name = activity.GetType().Name;
				if (name is "Demolish" or "ChronoTeleportActivity" or "MagnetronHoldActivity" or "CaptureActor" or "InstantRepair"
					or "Infiltrate" or "EnterGrinder" or "EnterGarrison" or "RideTransport" or "DefuseIvanBombActivity")
					return true;

				activity = activity.NextActivity;
			}

			return false;
		}

		static bool IsHeadingToDepot(Actor unit)
		{
			return !unit.IsIdle && unit.CurrentActivity.HasActivity<Resupply, MoveToDock>();
		}

		void ManageServiceDepotRepairs(IBot bot)
		{
			var hasRepairCash = playerResources == null || playerResources.GetCashAndResources() >= 400;
			var normalRangeSq = WDist.FromCells(22).LengthSquared;
			var parasiteRangeSq = WDist.FromCells(32).LengthSquared;
			var sentNormal = 0;
			var sentParasitized = 0;

			// Pass 0: Emergency purge of Terror-Drone-parasitized vehicles (free even at $0 cash / 100% HP, interrupts current move).
			// Pass 1: Routine repair of heavily damaged idle vehicles near base when cash permits.
			for (var pass = 0; pass < 2; pass++)
			{
				var urgentParasitePass = pass == 0;
				if (!urgentParasitePass && !hasRepairCash)
					break;

				var rangeSq = urgentParasitePass ? parasiteRangeSq : normalRangeSq;
				for (var i = 0; i < ownDamagedVehicles.Count; i++)
				{
					if (urgentParasitePass ? sentParasitized >= 3 : sentNormal >= 2)
						break;

					var (unit, repairable, health, isParasitized) = ownDamagedVehicles[i];
					if (urgentParasitePass != isParasitized)
						continue;

					if (!unit.AcceptsOrder("Repair") || IsHeadingToDepot(unit))
						continue;

					if (!urgentParasitePass && (!unit.IsIdle || health.HP * 100 >= health.MaxHP * 60))
						continue;

					Actor matchingDepot = null;
					var bestDistSq = rangeSq;
					for (var d = 0; d < ownDepots.Count; d++)
					{
						var depot = ownDepots[d];
						if (!repairable.Info.RepairActors.Contains(depot.Info.Name))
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
					if (urgentParasitePass)
						sentParasitized++;
					else
						sentNormal++;
				}
			}
		}

		void ManageGrinderAndMastermindSafety(IBot bot)
		{
			var anyMastermindOverloaded = false;
			var home = baseCenter != CPos.Zero ? baseCenter : player.HomeLocation;

			for (var m = 0; m < ownMasterminds.Count; m++)
			{
				var (mindActor, controller) = ownMasterminds[m];
				if (controller.IsOverloaded || controller.SlaveCount >= 3)
					anyMastermindOverloaded = true;

				// If a Mastermind is actively suffering psychic overload without a Grinder to relieve it,
				// pull it back slightly so it does not auto-control more victims and explode.
				if (controller.IsOverloaded && ownGrinders.Count == 0 && home != CPos.Zero
					&& !retreatCooldownUntil.ContainsKey(mindActor)
					&& (mindActor.Location - home).LengthSquared > 25)
				{
					var health = mindActor.TraitOrDefault<IHealth>();
					if (health != null && health.MaxHP > 0 && health.HP * 100 < health.MaxHP * 85)
					{
						bot.QueueOrder(new Order("Move", mindActor, Target.FromCell(world, home), false)
						{
							SuppressVisualFeedback = true
						});
						retreatCooldownUntil[mindActor] = world.WorldTick + 180;
					}
				}
			}

			if (ownGrinders.Count == 0 || ownMindControlledSlaves.Count == 0)
				return;

			var rangeSq = WDist.FromCells(anyMastermindOverloaded ? 28 : 18).LengthSquared;
			var maxSend = anyMastermindOverloaded ? 4 : 2;
			var sent = 0;

			for (var pass = 0; pass < 2 && sent < maxSend; pass++)
			{
				var wantOverloaded = pass == 0;

				// Pass 0 prioritizes slaves belonging to an overloaded Mastermind; Pass 1 recycles remaining slaves.
				for (var i = 0; i < ownMindControlledSlaves.Count && sent < maxSend; i++)
				{
					var (unit, mcTrait) = ownMindControlledSlaves[i];
					var masterIsOverloaded = mcTrait.Master != null
						&& mcTrait.Master.TraitOrDefault<MindController>() is { } masterMc
						&& (masterMc.IsOverloaded || masterMc.SlaveCount >= 3);

					if (wantOverloaded != masterIsOverloaded)
						continue;

					var grindable = unit.TraitOrDefault<Grindable>();
					if (grindable == null || grindable.IsTraitDisabled || !unit.AcceptsOrder(Grindable.OrderName))
						continue;

					if (!unit.IsIdle && unit.CurrentActivity?.GetType().Name == "EnterGrinder")
						continue;

					Actor bestGrinder = null;
					var bestDistSq = rangeSq;
					for (var g = 0; g < ownGrinders.Count; g++)
					{
						var (grinderActor, grinderTrait) = ownGrinders[g];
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
					if (!CanReachAnyAdjacentCell(mobile, unit, bestGrinder))
						continue;

					bot.QueueOrder(new Order(Grindable.OrderName, unit, Target.FromActor(bestGrinder), false)
					{
						SuppressVisualFeedback = true
					});
					sent++;
				}
			}
		}

		void ManageSpies(IBot bot)
		{
			if (Info.MaxSpies <= 0)
				return;

			for (var i = 0; i < ownSpies.Count; i++)
			{
				var (spy, infiltrates, disguise) = ownSpies[i];
				if (disguise != null && !disguise.Disguised && enemyInfantry.Count > 0)
				{
					Actor disguiseTarget = null;
					var bestDistSq = long.MaxValue;
					for (var e = 0; e < enemyInfantry.Count; e++)
					{
						var inf = enemyInfantry[e];
						if (!disguise.CanDisguiseAs(inf))
							continue;

						var distSq = (inf.CenterPosition - spy.CenterPosition).HorizontalLengthSquared;
						if (distSq < bestDistSq)
						{
							bestDistSq = distSq;
							disguiseTarget = inf;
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

				if (!spy.IsIdle || enemyBuildings.Count == 0)
					continue;

				var mobile = spy.TraitOrDefault<Mobile>();
				Actor bestBuilding = null;
				var bestScore = int.MinValue;

				for (var bIdx = 0; bIdx < enemyBuildings.Count; bIdx++)
				{
					var b = enemyBuildings[bIdx];
					var target = Target.FromActor(b);
					if (!infiltrates.CanInfiltrateTarget(spy, target))
						continue;

					if (!CanReachAnyAdjacentCell(mobile, spy, b))
						continue;

					var score = ScoreSpyTarget(b);
					foreach (var guard in world.FindActorsInCircle(b.CenterPosition, WDist.FromCells(7)))
					{
						if (guard.IsDead || player.RelationshipWith(guard.Owner) != PlayerRelationship.Enemy)
							continue;

						if (guard.Info.Name is "dog" or "ydog" or "yadog"
							|| guard.Info.HasTraitInfo<RevealsDisguiseInfo>()
							|| guard.Info.HasTraitInfo<IgnoresDisguiseInfo>())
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

			spyRequestCooldownTicks -= Info.ScanInterval;
			if (spyRequestCooldownTicks > 0 || ownSpies.Count >= Info.MaxSpies)
				return;

			if (playerResources != null && playerResources.GetCashAndResources() < 2000)
				return;

			var unitBuilder = requestUnitProduction.FirstEnabledTraitOrDefault();
			if (unitBuilder == null || ownSpies.Count + unitBuilder.RequestedProductionCount(bot, "spy") >= Info.MaxSpies)
				return;

			AIUtils.PopulateQueuesByCategory(player, queuesByCategoryBuffer);
			if (!queuesByCategoryBuffer.TryGetValue("Infantry", out var queues))
				return;

			for (var i = 0; i < queues.Count; i++)
			{
				foreach (var b in queues[i].BuildableItems())
				{
					if (b.Name == "spy")
					{
						unitBuilder.RequestUnitProduction(bot, "spy");
						spyRequestCooldownTicks = 3000;
						return;
					}
				}
			}
		}

		void ManageEmergencySalvage(IBot bot)
		{
			var dangerRadius = WDist.FromCells(8);
			for (var i = 0; i < ownSalvageCandidates.Count; i++)
			{
				var b = ownSalvageCandidates[i];
				var isShortGameRequired = b.Info.TraitInfoOrDefault<MustBeDestroyedInfo>()?.RequiredForShortGame == true;
				if (shortGame && isShortGameRequired && ownRequiredShortGameBuildings <= 1)
					continue;

				var underActiveThreat = false;
				foreach (var a in world.FindActorsInCircle(b.CenterPosition, dangerRadius))
				{
					if (!a.IsDead && a.AppearsHostileTo(b) && a.Info.HasTraitInfo<AttackBaseInfo>())
					{
						underActiveThreat = true;
						break;
					}
				}

				if (!underActiveThreat)
					continue;

				bot.QueueOrder(new Order("Sell", b, Target.FromActor(b), false)
				{
					SuppressVisualFeedback = true
				});
				salvagedBuildings.Add(b);
				return;
			}
		}

		void ManageAdaptiveCounters(IBot bot)
		{
			if (playerResources != null && playerResources.GetCashAndResources() < 800)
				return;

			var unitBuilder = requestUnitProduction.FirstEnabledTraitOrDefault();
			var buildingBuilder = requestBuildingProduction.FirstEnabledTraitOrDefault();
			if (unitBuilder == null && buildingBuilder == null)
				return;

			AIUtils.PopulateQueuesByCategory(player, queuesByCategoryBuffer);

			// 1. Urgent Anti-Air response against visible Kirovs, Rocketeers, Floating Discs, or air wings.
			if (visibleEnemyAirThreat >= 3 && visibleEnemyAirThreat > ownAntiAirCount)
			{
				TryRequestFirstBuildableBuilding(bot, buildingBuilder, queuesByCategoryBuffer, AntiAirDefenseTypes);
				TryRequestFirstBuildableUnit(bot, unitBuilder, queuesByCategoryBuffer, AntiAirUnitTypes);
				return;
			}

			// 2. Anti-Submarine response on naval maps when enemy subs/squids/boomers threaten.
			if (hasNavalYard && visibleEnemySubThreat >= 2 && visibleEnemySubThreat > ownAntiSubCount)
			{
				TryRequestFirstBuildableUnit(bot, unitBuilder, queuesByCategoryBuffer, AntiSubUnitTypes);
				return;
			}

			// 3. Anti-Armor response when enemy fields heavy tank pushes.
			if (visibleEnemyArmorThreat >= 6 && visibleEnemyArmorThreat > ownAntiArmorCount * 2)
			{
				TryRequestFirstBuildableBuilding(bot, buildingBuilder, queuesByCategoryBuffer, AntiArmorDefenseTypes);
				TryRequestFirstBuildableUnit(bot, unitBuilder, queuesByCategoryBuffer, AntiArmorUnitTypes);
				return;
			}

			// 4. Anti-Infantry response against massed enemy infantry.
			if (visibleEnemyInfantryThreat >= 8 && visibleEnemyInfantryThreat > ownAntiInfantryCount * 2)
			{
				TryRequestFirstBuildableBuilding(bot, buildingBuilder, queuesByCategoryBuffer, AntiInfantryDefenseTypes);
				TryRequestFirstBuildableUnit(bot, unitBuilder, queuesByCategoryBuffer, AntiInfantryUnitTypes);
			}
		}

		static void TryRequestFirstBuildableUnit(
			IBot bot, IBotRequestUnitProduction unitBuilder, Dictionary<string, List<ProductionQueue>> queues, string[] candidates)
		{
			if (unitBuilder == null)
				return;

			for (var i = 0; i < candidates.Length; i++)
			{
				var name = candidates[i];
				if (unitBuilder.RequestedProductionCount(bot, name) > 0)
					return;

				foreach (var group in queues.Values)
				{
					for (var qIdx = 0; qIdx < group.Count; qIdx++)
					{
						foreach (var b in group[qIdx].BuildableItems())
						{
							if (b.Name == name)
							{
								unitBuilder.RequestUnitProduction(bot, name);
								return;
							}
						}
					}
				}
			}
		}

		static void TryRequestFirstBuildableBuilding(
			IBot bot, IBotRequestBuildingProduction buildingBuilder, Dictionary<string, List<ProductionQueue>> queues, string[] candidates)
		{
			if (buildingBuilder == null)
				return;

			for (var i = 0; i < candidates.Length; i++)
			{
				var name = candidates[i];
				if (buildingBuilder.RequestedBuildingCount(bot, name) > 0)
					return;

				foreach (var group in queues.Values)
				{
					for (var qIdx = 0; qIdx < group.Count; qIdx++)
					{
						foreach (var b in group[qIdx].BuildableItems())
						{
							if (b.Name == name)
							{
								buildingBuilder.RequestBuildingProduction(bot, name);
								return;
							}
						}
					}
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

			AIUtils.PopulateQueuesByCategory(player, queuesByCategoryBuffer);
			foreach (var group in queuesByCategoryBuffer.Values)
			{
				for (var qIdx = 0; qIdx < group.Count; qIdx++)
				{
					foreach (var b in group[qIdx].BuildableItems())
					{
						if (b.Name == uniqueActor)
						{
							unitBuilder.RequestUnitProduction(bot, uniqueActor);
							return;
						}
					}
				}
			}
		}
	}
}
