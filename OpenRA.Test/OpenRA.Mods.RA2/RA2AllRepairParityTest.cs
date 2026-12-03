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
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.FileSystem;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Projectiles;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2AllRepairParityTest
	{
		string engineDir;
		string previousEngineDir;
		string previousSupportDir;
		string tempSupportDir;
		string yrMapTemplateDir;
		ModData ra2ModData;
		ModData yrModData;
		Ruleset ra2Rules;
		Ruleset yrRules;

		[OneTimeSetUp]
		public void OneTimeSetUp()
		{
			engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null, "Could not locate repository root containing mods/ra2 and mods/yr.");

			previousEngineDir = Platform.SetEngineDirForTests(engineDir);
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-all-repair-parity-support-" + Guid.NewGuid().ToString("N"));
			previousSupportDir = Platform.SetSupportDirForTests(tempSupportDir);

			Log.AddChannel("perf", null);
			Log.AddChannel("debug", null);
			Log.AddChannel("sound", null);
			Log.AddChannel("graphics", null);
			Log.AddChannel("client", null);

			Game.InitializeSettings(Arguments.Empty);
			Game.Sound = new Sound(new HeadlessPlatform(), new SoundSettings());

			_ = typeof(MobileInfo).Assembly;
			_ = typeof(AttackTeslaInfo).Assembly;
			_ = typeof(RA2ExpansionSettings).Assembly;

			var modSearchPaths = new[] { Path.Combine(engineDir, "mods") };
			var mods = new InstalledMods(modSearchPaths, []);
			Assert.That(mods.ContainsKey("ra2"), Is.True);
			Assert.That(mods.ContainsKey("yr"), Is.True);

			ra2ModData = new ModData(mods["ra2"], mods);
			Game.ModData = ra2ModData;
			ra2ModData.GetOrCreate<DefaultPlayer>();
			ra2ModData.MapCache.LoadMaps(ra2ModData);
			ra2Rules = ra2ModData.DefaultRules;

			yrModData = new ModData(mods["yr"], mods);
			Game.ModData = yrModData;
			yrModData.GetOrCreate<DefaultPlayer>();
			OpenRA.Widgets.ChromeMetrics.Initialize(yrModData);
			yrModData.MapCache.LoadMaps(yrModData);
			Game.Sound.Initialize(yrModData.SoundLoaders, yrModData.DefaultFileSystem);
			yrRules = yrModData.DefaultRules;

			yrMapTemplateDir = RepairSim.CreateMapTemplate(yrModData);
		}

		[OneTimeTearDown]
		public void OneTimeTearDown()
		{
			yrModData?.Dispose();
			ra2ModData?.Dispose();
			Game.ModData = null;
			Game.Sound?.Dispose();
			Game.Sound = null;
			Platform.SetSupportDirForTests(previousSupportDir);
			Platform.SetEngineDirForTests(previousEngineDir);

			try
			{
				if (!string.IsNullOrEmpty(yrMapTemplateDir) && Directory.Exists(yrMapTemplateDir))
					Directory.Delete(yrMapTemplateDir, true);
				if (!string.IsNullOrEmpty(tempSupportDir) && Directory.Exists(tempSupportDir))
					Directory.Delete(tempSupportDir, true);
			}
			catch
			{
			}
		}

		static string FindEngineDirectory()
		{
			var dir = TestContext.CurrentContext.TestDirectory;
			while (!string.IsNullOrEmpty(dir))
			{
				if (Directory.Exists(Path.Combine(dir, "mods", "ra2")) && Directory.Exists(Path.Combine(dir, "mods", "yr")))
					return dir;

				dir = Path.GetDirectoryName(dir);
			}

			return null;
		}

		[TestCase(TestName = "Retail Rules: All repair structures, aircraft pads, Repair IFV, self-healing, Hospital, Machine Shop, and Heal Crate")]
		public void Rules_AllRepairRatesCostsAndFlagsMatchRetail()
		{
			foreach (var rules in new[] { ra2Rules, yrRules })
			{
				// Sidebar building click-repair is owner-only (cannot click-repair allied teammates' structures).
				var allyRepair = rules.Actors["player"].TraitInfo<AllyRepairInfo>();
				Assert.That(allyRepair.AllowAllies, Is.False, "Retail RA2/YR does not allow click-repairing allied teammates' buildings.");

				// Service Depots, Tech Outpost, and Shipyards use retail 15% cost, 8 HP/step, 24-tick interval.
				foreach (var depotName in new[] { "gadept", "nadept", "gayard", "nayard", "caoutp" })
				{
					var ru = rules.Actors[depotName].TraitInfo<RepairsUnitsInfo>();
					Assert.That(ru.ValuePercentage, Is.EqualTo(15), $"{depotName} ValuePercentage should match retail RepairPercent=15%.");
					Assert.That(ru.HpPerStep, Is.EqualTo(8), $"{depotName} HpPerStep should match retail RepairStep=8.");
					Assert.That(ru.Interval, Is.EqualTo(24), $"{depotName} Interval should match retail URepairRate=.016 (24 ticks).");
					Assert.That(ru.StartRepairingNotification, Is.EqualTo("Repairing"), $"{depotName} should play Repairing notification.");
					Assert.That(ru.FinishRepairingNotification, Is.EqualTo("UnitRepaired"), $"{depotName} should play UnitRepaired notification.");
					Assert.That(ru.RequiresCondition?.ToString(), Does.Contain("!temporal-frozen"), $"{depotName} must disable repair while temporal-frozen.");
					if (depotName != "caoutp")
						Assert.That(ru.RequiresCondition?.ToString(), Does.Contain("!build-incomplete"), $"{depotName} must disable repair while building.");
				}

				// Hospital proximity heal uses retail IRepairStep=20, IRepairRate=.001 (~2 ticks), free.
				foreach (var hospName in new[] { "cahosp", "cathosp" })
				{
					var ru = rules.Actors[hospName].TraitInfo<RepairsUnitsInfo>();
					Assert.That(ru.ValuePercentage, Is.EqualTo(0), $"{hospName} healing must be free.");
					Assert.That(ru.HpPerStep, Is.EqualTo(20), $"{hospName} HpPerStep should match retail IRepairStep=20.");
					Assert.That(ru.Interval, Is.EqualTo(2), $"{hospName} Interval should match retail IRepairRate=.001 (2 ticks).");
					Assert.That(ru.FinishRepairingNotification, Is.EqualTo("UnitRepaired"));
					Assert.That(ru.RequiresCondition?.ToString(), Does.Contain("!temporal-frozen"));
				}

				// Airforce Command HQ / American Airforce Command HQ repair docked Harriers/Black Eagles for free.
				foreach (var afName in new[] { "gaairc", "amradr" })
				{
					var ru = rules.Actors[afName].TraitInfoOrDefault<RepairsUnitsInfo>();
					Assert.That(ru, Is.Not.Null, $"{afName} must have RepairsUnits for docked aircraft repair.");
					Assert.That(ru.ValuePercentage, Is.EqualTo(0), $"{afName} aircraft pad repair must be free.");
					Assert.That(ru.HpPerStep, Is.EqualTo(8));
					Assert.That(ru.Interval, Is.EqualTo(24));
					Assert.That(ru.RequiresCondition?.ToString(), Does.Contain("!build-incomplete"));
					Assert.That(ru.RequiresCondition?.ToString(), Does.Contain("!temporal-frozen"));
				}

				foreach (var planeName in new[] { "orca", "beag" })
				{
					var plane = rules.Actors[planeName];
					var rep = plane.TraitInfoOrDefault<RepairableInfo>();
					Assert.That(rep, Is.Not.Null, $"{planeName} must be Repairable at Airforce Command HQ.");
					Assert.That(rep.RepairActors, Does.Contain("gaairc"));
					Assert.That(rep.RepairActors, Does.Contain("amradr"));
					Assert.That(
						plane.TraitInfos<ChangesHealthInfo>().Any(c => c.RequiresCondition?.ToString() == "rank-elite"),
						Is.False,
						$"{planeName} must not have Elite SELF_HEAL (retail EliteAbilities=STRONGER,FIREPOWER,ROF).");
				}

				// Repair IFV RepairBullet: instant-hit with exact retail Mechanical warhead Verses table.
				var repairBullet = rules.Weapons["repairbullet"];
				Assert.That(repairBullet.ReloadDelay, Is.EqualTo(80));
				Assert.That(repairBullet.Projectile, Is.TypeOf<InstantHitInfo>(), "RepairBullet must use InstantHit (retail Projectile=Invisible).");
				Assert.That(((InstantHitInfo)repairBullet.Projectile).Blockable, Is.False);
				var repairDam = repairBullet.Warheads.OfType<SpreadDamageWarhead>().First();
				Assert.That(repairDam.Damage, Is.EqualTo(-50));
				Assert.That(repairDam.Versus["Light"], Is.EqualTo(100));
				Assert.That(repairDam.Versus["Medium"], Is.EqualTo(100));
				Assert.That(repairDam.Versus["Heavy"], Is.EqualTo(100));
				Assert.That(repairDam.Versus["Drone"], Is.EqualTo(100));
				Assert.That(repairDam.Versus["Rocket"], Is.EqualTo(100));
				Assert.That(repairDam.Versus["None"], Is.EqualTo(0));
				Assert.That(repairDam.Versus["Flak"], Is.EqualTo(0));
				Assert.That(repairDam.Versus["Plate"], Is.EqualTo(0));
				Assert.That(repairDam.Versus["Wood"], Is.EqualTo(0));
				Assert.That(repairDam.Versus["Steel"], Is.EqualTo(0));
				Assert.That(repairDam.Versus["Concrete"], Is.EqualTo(0));

				// Vehicles with Parasiteable allow full-HP forced repair at depots; non-parasiteable dron does not.
				Assert.That(rules.Actors["mtnk"].TraitInfo<RepairableInfo>().ForceRepairCondition?.ToString(), Is.EqualTo("parasitized"));
				Assert.That(rules.Actors["dron"].TraitInfo<RepairableInfo>().ForceRepairCondition, Is.Null);

				// Giant Squid: rookie SelfHealing capped at 50%, no Elite SELF_HEAL, receives Tech Hospital (Organic=yes).
				var sqd = rules.Actors["sqd"];
				var sqdRookieHeal = sqd.TraitInfos<ChangesHealthInfo>().Single(c => c.RequiresCondition == null);
				Assert.That(sqdRookieHeal.Step, Is.EqualTo(2));
				Assert.That(sqdRookieHeal.Delay, Is.EqualTo(100));
				Assert.That(sqdRookieHeal.StartIfBelow, Is.EqualTo(50));
				Assert.That(
					sqd.TraitInfos<ChangesHealthInfo>().Any(c => c.RequiresCondition?.ToString() == "rank-elite"),
					Is.False,
					"Giant Squid has no Elite SELF_HEAL in retail.");

				// Tech Hospital global infantry + organic (dlph, sqd) heal: Step 20, Delay 83 (retail SelfHealInfantryAmount=20, Frames=50).
				foreach (var organicName in new[] { "e1", "dlph", "sqd" })
				{
					var hospHeal = rules.Actors[organicName].TraitInfos<ChangesHealthInfo>()
						.SingleOrDefault(c => c.RequiresCondition?.ToString() == "hospital-heal");
					Assert.That(hospHeal, Is.Not.Null, $"{organicName} must gain Tech Hospital self-healing.");
					Assert.That(hospHeal.Step, Is.EqualTo(20), $"{organicName} hospital heal step should be 20.");
					Assert.That(hospHeal.Delay, Is.EqualTo(83), $"{organicName} hospital heal delay should be 83 ticks.");
					Assert.That(hospHeal.StartIfBelow, Is.EqualTo(100));
				}

				// Heal Crate heals all owned actors with retail sound and speech notification.
				var healCrate = rules.Actors["crate"].TraitInfoOrDefault<HealActorsCrateActionInfo>();
				Assert.That(healCrate, Is.Not.Null);
				Assert.That(healCrate.Sound, Is.EqualTo("gcraheal.wav"));
				Assert.That(healCrate.Notification, Is.EqualTo("UnitRepaired"));
			}

			// YR-specific parity checks.
			var yayard = yrRules.Actors["yayard"].TraitInfo<RepairsUnitsInfo>();
			Assert.That(yayard.ValuePercentage, Is.EqualTo(15));
			Assert.That(yayard.HpPerStep, Is.EqualTo(8));
			Assert.That(yayard.Interval, Is.EqualTo(24));
			Assert.That(yayard.RequiresCondition?.ToString(), Does.Contain("!build-incomplete"));
			Assert.That(yayard.RequiresCondition?.ToString(), Does.Contain("!temporal-frozen"));

			// Deployed Slave Miner (yarefn) has no rookie SelfHealing=yes in rulesmd.ini.
			Assert.That(
				yrRules.Actors["yarefn"].TraitInfos<ChangesHealthInfo>().Any(c => c.RequiresCondition == null),
				Is.False,
				"Deployed Slave Miner (yarefn) must not have rookie SelfHealing.");

			// Mobile Slave Miner (smin) and Mastermind (mind) rookie SelfHealing caps at 50% with Step 2, Delay 100.
			foreach (var yrSelfHealName in new[] { "smin", "mind" })
			{
				var ch = yrRules.Actors[yrSelfHealName].TraitInfos<ChangesHealthInfo>().Single(c => c.RequiresCondition == null);
				Assert.That(ch.Step, Is.EqualTo(2), $"{yrSelfHealName} rookie self-heal step should be 2.");
				Assert.That(ch.Delay, Is.EqualTo(100), $"{yrSelfHealName} rookie self-heal delay should be 100.");
				Assert.That(ch.StartIfBelow, Is.EqualTo(50), $"{yrSelfHealName} rookie self-heal must cap at 50%.");
			}

			Assert.That(yrRules.Actors["smin"].TraitInfo<RepairableInfo>().ForceRepairCondition, Is.Null);

			// Tech Machine Shop heals VehicleTypes (including zep/schp/disk/ships) at Step 5, Delay 125; NOT AircraftTypes (orca/beag).
			foreach (var mechName in new[] { "mtnk", "dest", "zep", "shad", "schp", "disk" })
			{
				var msHeal = yrRules.Actors[mechName].TraitInfos<ChangesHealthInfo>()
					.SingleOrDefault(c => c.RequiresCondition?.ToString() == "machineshop-heal");
				Assert.That(msHeal, Is.Not.Null, $"{mechName} must receive Tech Machine Shop self-healing.");
				Assert.That(msHeal.Step, Is.EqualTo(5));
				Assert.That(msHeal.Delay, Is.EqualTo(125));
				Assert.That(msHeal.StartIfBelow, Is.EqualTo(100));
			}

			foreach (var planeName in new[] { "orca", "beag" })
			{
				Assert.That(
					yrRules.Actors[planeName].TraitInfos<ChangesHealthInfo>().Any(c => c.RequiresCondition?.ToString() == "machineshop-heal"),
					Is.False,
					$"{planeName} (AircraftType) must not receive Tech Machine Shop self-healing in YR.");
			}
		}

		[TestCase(TestName = "Sim: Sidebar building repair blocks allied teammates and repairs own building at retail rate")]
		public void Sim_SidebarBuildingRepairBlocksAlliesAndRepairsOwnBuilding()
		{
			using var sim = new RepairSim(yrModData, yrMapTemplateDir, alliesAndSovietsAllied: true);

			var ownPower = sim.Spawn("gapowr", sim.Allies, sim.Cell(12, 12));
			var allyPower = sim.Spawn("napowr", sim.Soviets, sim.Cell(18, 12));
			Assert.That(sim.Allies.IsAlliedWith(sim.Soviets), Is.True, "Allies and Soviets must be teammates for this test.");

			ownPower.InflictDamage(sim.Yuri.PlayerActor, new Damage(40));
			allyPower.InflictDamage(sim.Yuri.PlayerActor, new Damage(40));
			sim.Tick(2);

			var allyStartHp = allyPower.Trait<IHealth>().HP;
			var ownStartHp = ownPower.Trait<IHealth>().HP;

			// Allied teammate click-repair must be rejected.
			RepairSim.IssueOrder(new Order("RepairBuilding", sim.Allies.PlayerActor, Target.FromActor(allyPower), false));
			sim.Tick(30);
			Assert.That(allyPower.Trait<RepairableBuilding>().Repairers.Count, Is.EqualTo(0),
				"Allied teammate must not be able to click-repair another player's building.");
			Assert.That(allyPower.Trait<IHealth>().HP, Is.EqualTo(allyStartHp));

			// Owner click-repair succeeds and finishes cleanly at 100% HP.
			var cashBefore = sim.Allies.PlayerActor.Trait<PlayerResources>().Cash;
			RepairSim.IssueOrder(new Order("RepairBuilding", sim.Allies.PlayerActor, Target.FromActor(ownPower), false));
			sim.Tick(150);
			Assert.That(ownPower.Trait<IHealth>().HP, Is.EqualTo(ownPower.Trait<IHealth>().MaxHP));
			Assert.That(ownPower.Trait<RepairableBuilding>().Repairers.Count, Is.EqualTo(0));
			Assert.That(sim.Allies.PlayerActor.Trait<PlayerResources>().Cash, Is.LessThan(cashBefore));
			Assert.That(ownStartHp, Is.LessThan(ownPower.Trait<IHealth>().MaxHP));
		}

		[TestCase(TestName = "Sim: Service Depot repairs vehicles at retail rate, purges full-HP Terror Drone for $0, and disables when frozen")]
		public void Sim_ServiceDepotRepairsVehiclesAndPurgesFullHpParasite()
		{
			using var sim = new RepairSim(yrModData, yrMapTemplateDir);

			var depot = sim.Spawn("gadept", sim.Allies, sim.Cell(14, 14));
			var tank = sim.Spawn("mtnk", sim.Allies, sim.Cell(14, 18));
			var drone = sim.Spawn("dron", sim.Soviets, sim.Cell(22, 18));

			// 1. Damaged vehicle repairs on Service Depot at 8 HP / 24 ticks with 15% proportional cost.
			var health = tank.Trait<IHealth>();
			tank.InflictDamage(sim.Soviets.PlayerActor, new Damage(80));
			sim.Tick(1);
			var cashBefore = sim.Allies.PlayerActor.Trait<PlayerResources>().Cash;
			RepairSim.IssueOrder(new Order("Repair", tank, Target.FromActor(depot), false));
			sim.Tick(400);

			Assert.That(health.HP, Is.EqualTo(health.MaxHP), "Tank should be fully repaired at Service Depot.");
			var cashSpent = cashBefore - sim.Allies.PlayerActor.Trait<PlayerResources>().Cash;
			Assert.That(cashSpent, Is.GreaterThan(0).And.LessThanOrEqualTo(40),
				$"Expected retail ~15% proportional repair cost for 80/300 HP on $700 tank (~$28-30), actual ${cashSpent}.");

			// 2. Full-HP parasitized vehicle can enter Service Depot even with $0 cash and purges the Terror Drone.
			var parasiteable = tank.Trait<Parasiteable>();
			var attached = parasiteable.AttachParasite(
				drone,
				"TerrorDrone",
				damage: 25,
				interval: 200,
				speedMod: 100,
				paralyzeTarget: false,
				surviveHostExternalKill: false,
				dmgTypes: default,
				sound: null,
				effectImage: null,
				effectSequence: null,
				effectPalette: null,
				attachOverlayImage: null,
				attachOverlaySequence: null,
				attachOverlayPalette: null);
			Assert.That(attached, Is.True);
			Assert.That(health.DamageState, Is.EqualTo(DamageState.Undamaged), "Tank must be at 100% HP before depot purge.");
			Assert.That(tank.Trait<Repairable>().ForceRepair, Is.True, "Parasitized condition must enable ForceRepair.");

			// Drain player cash to $0 to verify undamaged parasite purge does not stall on cash.
			var res = sim.Allies.PlayerActor.Trait<PlayerResources>();
			res.TakeCash(res.Cash, true);
			Assert.That(res.Cash, Is.EqualTo(0));

			RepairSim.IssueOrder(new Order("Repair", tank, Target.FromActor(depot), false));
			sim.Tick(160);

			Assert.That(parasiteable.IsParasitized, Is.False, "Service Depot must purge Terror Drone from full-HP vehicle.");
			Assert.That(drone.IsDead, Is.True, "Purged Terror Drone must be killed.");
			Assert.That(tank.Trait<Repairable>().ForceRepair, Is.False);

			// 3. Temporal-frozen Service Depot disables RepairsUnits and is skipped by FindRepairBuilding.
			var freezeToken = depot.GrantCondition("temporal-frozen");
			Assert.That(depot.Trait<RepairsUnits>().IsTraitDisabled, Is.True);
			Assert.That(tank.Trait<Repairable>().FindRepairBuilding(tank), Is.Null);
			depot.RevokeCondition(freezeToken);
			Assert.That(depot.Trait<RepairsUnits>().IsTraitDisabled, Is.False);
			Assert.That(tank.Trait<Repairable>().FindRepairBuilding(tank), Is.EqualTo(depot));
		}

		[TestCase(TestName = "Sim: Airforce Command HQ repairs docked Harrier and Black Eagle for free without looping takeoff")]
		public void Sim_AirforceCommandHQRepairsDockedPlanesForFreeWithoutTakeoffLoop()
		{
			using var sim = new RepairSim(yrModData, yrMapTemplateDir);

			var gaairc = sim.Spawn("gaairc", sim.Allies, sim.Cell(12, 12));
			var amradr = sim.Spawn("amradr", sim.Allies, sim.Cell(20, 12));

			// Drain cash to $0 to verify pad repair is completely free.
			var res = sim.Allies.PlayerActor.Trait<PlayerResources>();
			res.TakeCash(res.Cash, true);
			Assert.That(res.Cash, Is.EqualTo(0));

			var orca = sim.SpawnDockedAircraft("orca", sim.Allies, gaairc);
			var beag = sim.SpawnDockedAircraft("beag", sim.Allies, amradr);

			var orcaHealth = orca.Trait<IHealth>();
			var beagHealth = beag.Trait<IHealth>();
			orca.InflictDamage(sim.Soviets.PlayerActor, new Damage(40));
			beag.InflictDamage(sim.Soviets.PlayerActor, new Damage(40));

			Assert.That(orcaHealth.HP, Is.EqualTo(orcaHealth.MaxHP - 40));
			Assert.That(beagHealth.HP, Is.EqualTo(beagHealth.MaxHP - 40));

			// Wait for 5 repair steps (5 * 8 = 40 HP at 24-tick interval) plus idle margin.
			sim.Tick(220);

			Assert.That(orcaHealth.HP, Is.EqualTo(orcaHealth.MaxHP), "Harrier must be repaired to full HP on gaairc for free.");
			Assert.That(beagHealth.HP, Is.EqualTo(beagHealth.MaxHP), "Black Eagle must be repaired to full HP on amradr for free.");
			Assert.That(orca.Trait<Aircraft>().AtLandAltitude, Is.True, "Repaired Harrier must stay parked on its pad.");
			Assert.That(beag.Trait<Aircraft>().AtLandAltitude, Is.True, "Repaired Black Eagle must stay parked on its pad.");
			Assert.That(orca.IsIdle, Is.True, "Repaired Harrier must settle idle on its pad without looping takeoff.");
			Assert.That(beag.IsIdle, Is.True, "Repaired Black Eagle must settle idle on its pad without looping takeoff.");
		}

		[TestCase(TestName = "Sim: Repair IFV instant-hit heals friendly vehicles, purges Terror Drones, and ignores infantry")]
		public void Sim_RepairIFVHealsVehiclesPurgesDroneAndIgnoresInfantry()
		{
			using var sim = new RepairSim(yrModData, yrMapTemplateDir);

			var ifv = sim.Spawn("fv", sim.Allies, sim.Cell(14, 14));
			var eng = sim.Spawn("engineer", sim.Allies, sim.Cell(14, 15));
			ifv.Trait<Cargo>().Load(ifv, eng);
			sim.Tick(2);

			var tank = sim.Spawn("mtnk", sim.Allies, sim.Cell(15, 14));
			var gi = sim.Spawn("e1", sim.Allies, sim.Cell(13, 14));
			var drone = sim.Spawn("dron", sim.Soviets, sim.Cell(24, 14));

			tank.InflictDamage(sim.Soviets.PlayerActor, new Damage(100));
			gi.InflictDamage(sim.Soviets.PlayerActor, new Damage(50));
			var tankHpDamaged = tank.Trait<IHealth>().HP;
			var giHpDamaged = gi.Trait<IHealth>().HP;

			// Attach Terror Drone to tank as well.
			tank.Trait<Parasiteable>().AttachParasite(
				drone,
				"TerrorDrone",
				damage: 25,
				interval: 200,
				speedMod: 100,
				paralyzeTarget: false,
				surviveHostExternalKill: false,
				dmgTypes: default,
				sound: null,
				effectImage: null,
				effectSequence: null,
				effectPalette: null,
				attachOverlayImage: null,
				attachOverlaySequence: null,
				attachOverlayPalette: null);

			RepairSim.IssueOrder(new Order("Attack", ifv, Target.FromActor(tank), false));
			sim.Tick(200);

			Assert.That(tank.Trait<Parasiteable>().IsParasitized, Is.False, "Repair IFV must purge Terror Drone.");
			Assert.That(drone.IsDead, Is.True, "Repair IFV must kill purged Terror Drone.");
			Assert.That(tank.Trait<IHealth>().HP, Is.GreaterThan(tankHpDamaged), "Repair IFV must heal friendly vehicle.");

			// Infantry (None armor = 0% vs Mechanical warhead) must not be healed by Repair IFV.
			RepairSim.IssueOrder(new Order("ForceAttack", ifv, Target.FromActor(gi), false));
			sim.Tick(120);
			Assert.That(gi.Trait<IHealth>().HP, Is.EqualTo(giHpDamaged), "Repair IFV Mechanical warhead must not heal infantry.");
		}

		[TestCase(TestName = "Sim: Rookie SelfHealing 50% cap, Tech Hospital infantry/organic heal, Tech Machine Shop, and Heal Crate")]
		public void Sim_SelfHealHospitalMachineShopAndHealCrate()
		{
			using var sim = new RepairSim(yrModData, yrMapTemplateDir);

			// 1. Rookie SelfHealing=yes caps at 50% on smin and mind; yarefn does not self-heal.
			var smin = sim.Spawn("smin", sim.Yuri, sim.Cell(10, 10));
			var mind = sim.Spawn("mind", sim.Yuri, sim.Cell(14, 10));
			var yarefn = sim.Spawn("yarefn", sim.Yuri, sim.Cell(18, 10));

			smin.InflictDamage(sim.Soviets.PlayerActor, new Damage(1010)); // 990 / 2000 (just below 50%)
			mind.InflictDamage(sim.Soviets.PlayerActor, new Damage(260));  // 240 / 500 (just below 50%)
			yarefn.InflictDamage(sim.Soviets.PlayerActor, new Damage(1200)); // 800 / 2000
			var yarefnDamagedHp = yarefn.Trait<IHealth>().HP;

			sim.Tick(650);

			Assert.That(smin.Trait<IHealth>().HP, Is.EqualTo(1000), "smin rookie self-heal must cap at 50% (1000/2000).");
			Assert.That(mind.Trait<IHealth>().HP, Is.EqualTo(250), "mind rookie self-heal must cap at 50% (250/500).");
			Assert.That(yarefn.Trait<IHealth>().HP, Is.EqualTo(yarefnDamagedHp), "Deployed yarefn must not self-heal.");

			// 2. Tech Hospital heals infantry (e1) and organic naval (dlph, sqd) globally, plus fast free proximity heal.
			var hosp = sim.Spawn("cahosp", sim.Allies, sim.Cell(10, 20));
			var giFar = sim.Spawn("e1", sim.Allies, sim.Cell(24, 24));
			var giNear = sim.Spawn("e1", sim.Allies, sim.Cell(10, 23));
			var dlph = sim.Spawn("dlph", sim.Allies, sim.Cell(22, 24));

			giFar.InflictDamage(sim.Soviets.PlayerActor, new Damage(60));
			giNear.InflictDamage(sim.Soviets.PlayerActor, new Damage(80));
			dlph.InflictDamage(sim.Soviets.PlayerActor, new Damage(80));

			// Send giNear to hospital for fast proximity heal (20 HP every 2 ticks).
			RepairSim.IssueOrder(new Order("RepairNear", giNear, Target.FromActor(hosp), false));
			sim.Tick(30);
			Assert.That(giNear.Trait<IHealth>().HP, Is.EqualTo(giNear.Trait<IHealth>().MaxHP),
				"Tech Hospital proximity heal must rapidly restore wounded infantry to full HP.");

			// Wait for global hospital-heal ticks (DamageCooldown=125 + 4 * 83 = ~460 ticks).
			sim.Tick(460);
			Assert.That(giFar.Trait<IHealth>().HP, Is.EqualTo(giFar.Trait<IHealth>().MaxHP),
				"Tech Hospital global passive heal must restore infantry to 100% HP.");
			Assert.That(dlph.Trait<IHealth>().HP, Is.EqualTo(dlph.Trait<IHealth>().MaxHP),
				"Tech Hospital global passive heal must restore organic Dolphin to 100% HP.");

			// 3. Tech Machine Shop heals mtnk globally, NOT orca.
			_ = sim.Spawn("camach", sim.Soviets, sim.Cell(22, 10));
			var tank = sim.Spawn("mtnk", sim.Soviets, sim.Cell(24, 14));
			var orca = sim.Spawn("orca", sim.Soviets, sim.Cell(24, 16));
			tank.InflictDamage(sim.Allies.PlayerActor, new Damage(20));
			orca.InflictDamage(sim.Allies.PlayerActor, new Damage(20));
			var tankDamagedHp = tank.Trait<IHealth>().HP;
			var orcaDamagedHp = orca.Trait<IHealth>().HP;

			sim.Tick(300);
			Assert.That(tank.Trait<IHealth>().HP, Is.GreaterThan(tankDamagedHp), "Tech Machine Shop must heal mechanical vehicles.");
			Assert.That(orca.Trait<IHealth>().HP, Is.EqualTo(orcaDamagedHp), "Tech Machine Shop must not heal Harriers (AircraftTypes).");

			// 4. Heal Crate action heals all damaged owned units and structures to 100% HP.
			var bld = sim.Spawn("gapowr", sim.Allies, sim.Cell(22, 18));
			var allyTank = sim.Spawn("mtnk", sim.Allies, sim.Cell(20, 18));
			bld.InflictDamage(sim.Soviets.PlayerActor, new Damage(300));
			allyTank.InflictDamage(sim.Soviets.PlayerActor, new Damage(150));

			var crate = sim.Spawn("crate", sim.Neutral, sim.Cell(20, 20));
			var healAction = crate.Trait<HealActorsCrateAction>();
			healAction.Activate(allyTank);
			sim.Tick(2);

			Assert.That(bld.Trait<IHealth>().HP, Is.EqualTo(bld.Trait<IHealth>().MaxHP), "Heal crate must restore damaged structures to 100% HP.");
			Assert.That(allyTank.Trait<IHealth>().HP, Is.EqualTo(allyTank.Trait<IHealth>().MaxHP), "Heal crate must restore damaged units to 100% HP.");
		}

		sealed class RepairSim : IDisposable
		{
			const string HeadlessPlayersYaml = @"
PlayerReference@Neutral:
	Name: Neutral
	OwnsWorld: True
	NonCombatant: True
	Faction: america
PlayerReference@Creeps:
	Name: Creeps
	NonCombatant: True
	Faction: america
	Enemies: Multi0, Multi1, Multi2
PlayerReference@Multi0:
	Name: Multi0
	Playable: True
	Faction: america
PlayerReference@Multi1:
	Name: Multi1
	Playable: True
	Faction: russia
PlayerReference@Multi2:
	Name: Multi2
	Playable: True
	Faction: yuri
";

			static readonly FieldInfo GameOrderManagerField =
				typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic);

			readonly OrderManager orderManager;
			readonly OrderManager previousOrderManager;

			public readonly World World;
			public readonly Player Neutral;
			public readonly Player Allies;
			public readonly Player Soviets;
			public readonly Player Yuri;

			public static string CreateMapTemplate(ModData modData)
			{
				var mapDir = Path.Combine(Path.GetTempPath(), "nura2-all-repair-parity-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(mapDir);

				var tileset = modData.DefaultTerrainInfo["TEMPERATE"];
				var map = new Map(modData, tileset, new Size(32, 32));
				map.SetBounds(new PPos(1, 1), new PPos(30, 30));

				foreach (var cell in map.AllCells)
					map.Tiles[cell] = new TerrainTile(0, 0);

				var spawn0 = new MPos(6, 8).ToCPos(map);
				var spawn1 = new MPos(20, 8).ToCPos(map);
				var spawn2 = new MPos(14, 22).ToCPos(map);

				map.PlayerDefinitions = MiniYaml.FromString(HeadlessPlayersYaml, "repair-parity-players").ToList();
				map.ActorDefinitions =
				[
					new MiniYamlNode("Actor0", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn0.X},{spawn0.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor1", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn1.X},{spawn1.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor2", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn2.X},{spawn2.Y}"), new MiniYamlNode("Owner", "Neutral")]))
				];

				var rulesNodes = BuildHeadlessActorRules(modData);
				var weaponsNodes = BuildHeadlessWeapons(modData);
				map.RuleDefinitions = new MiniYaml("", rulesNodes);
				map.WeaponDefinitions = new MiniYaml("", weaponsNodes);

				using (var folder = new Folder(mapDir))
					map.Save(folder);

				return mapDir;
			}

			static List<MiniYamlNode> BuildHeadlessActorRules(ModData modData)
			{
				var nodes = new List<MiniYamlNode>();

				var worldStripTypes = new HashSet<string>
				{
					"TerrainRenderer", "VoxelCache", "ModelRenderer", "ResourceRenderer", "ShroudRenderer",
					"TerrainGeometryOverlay", "OrderEffects", "StartGameNotification", "MusicPlaylist",
					"LoadWidgetAtGameStart", "ColorPickerManager", "TimeLimitManager", "ObjectivesPanel",
					"DebugVisualizations", "CustomTerrainDebugOverlay", "WarheadDebugOverlay", "PathFinderOverlay",
					"HierarchicalPathFinderOverlay", "MenuPostProcessEffect", "FlashPostProcessEffect",
					"SmudgeLayer", "WeatherPaletteEffect", "CrateSpawner", "RA2SpawnStartingUnits"
				};

				var playerStripTypes = new HashSet<string>
				{
					"ProductionIconOverlayManager", "PlayerRadarTerrain", "PlaceBeacon", "ConquestVictoryConditions",
					"ModularBot", "HackyAI", "BaseBuilderBotModule", "UnitBuilderBotModule",
					"HarvesterBotModule", "SquadManagerBotModule", "BuildingRepairBotModule",
					"CaptureManagerBotModule", "GarrisonBotModule", "RA2TacticsBotModule",
					"McvManagerBotModule", "SupportPowerBotModule", "ForfeitBotModule"
				};

				var headlessActorSet = new HashSet<string>
				{
					"world", "player", "mpspawn",
					"gapowr", "napowr", "gadept", "nadept", "caoutp", "cahosp", "camach",
					"gaairc", "yarefn",
					"mtnk", "dron", "fv", "engineer", "e1", "orca",
					"dlph", "smin", "mind", "slav", "crate"
				};

				nodes.Add(new MiniYamlNode("^ExistsInWorld", new MiniYaml("",
				[
					new MiniYamlNode("-RenderDebugState", "")
				])));

				nodes.Add(new MiniYamlNode("^GainsExperience", new MiniYaml("",
				[
					new MiniYamlNode("GainsExperience", new MiniYaml("",
					[
						new MiniYamlNode("-LevelUpImage", "")
					]))
				])));

				nodes.Add(new MiniYamlNode("yengineer", new MiniYaml("",
				[
					new MiniYamlNode("-RenderSprites", "")
				])));

				// amradr inherits gaairc and beag inherits orca; strip only the visual traits they re-declare.
				nodes.Add(new MiniYamlNode("amradr", new MiniYaml("",
				[
					new MiniYamlNode("-WithSpriteBody", ""),
					new MiniYamlNode("-QuantizeFacingsFromSequence", ""),
					new MiniYamlNode("-RenderSprites", ""),
					new MiniYamlNode("-SupportPowerChargeBar", "")
				])));

				nodes.Add(new MiniYamlNode("beag", new MiniYaml("",
				[
					new MiniYamlNode("-RenderSprites", ""),
					new MiniYamlNode("-RenderVoxels", ""),
					new MiniYamlNode("-SpawnActorOnDeath", "")
				])));

				nodes.Add(new MiniYamlNode("crate", new MiniYaml("",
				[
					new MiniYamlNode("HealActorsCrateAction", new MiniYaml("",
					[
						new MiniYamlNode("-Sequence", "")
					]))
				])));

				foreach (var (actorName, actorInfo) in modData.DefaultRules.Actors)
				{
					if (!headlessActorSet.Contains(actorName))
						continue;

					var yamlActorKey = actorName switch
					{
						"world" => "World",
						"player" => "Player",
						_ => actorName
					};

					var removals = new List<MiniYamlNode>();
					var seenKeys = new HashSet<string>();
					foreach (var ti in actorInfo.TraitInfos<TraitInfo>())
					{
						var typeName = ti.GetType().Name;
						if (typeName.EndsWith("Info", StringComparison.Ordinal))
							typeName = typeName[..^4];

						var key = string.IsNullOrEmpty(ti.InstanceName) ? typeName : $"{typeName}@{ti.InstanceName}";
						if (!seenKeys.Add(key))
							continue;

						if (actorName == "world")
						{
							if (worldStripTypes.Contains(typeName)
								|| typeName.Contains("Palette", StringComparison.Ordinal)
								|| typeName.Contains("PostProcess", StringComparison.Ordinal))
								removals.Add(new MiniYamlNode("-" + key, ""));
						}
						else if (actorName == "player")
						{
							if (playerStripTypes.Contains(typeName))
								removals.Add(new MiniYamlNode("-" + key, ""));
						}
						else
						{
							if (typeName == "RenderDebugState")
								continue;

							if (actorName == "crate" && typeName is "Crate" or "RenderSprites")
								continue;

							if (typeName.StartsWith("With", StringComparison.Ordinal)
								|| typeName.StartsWith("Render", StringComparison.Ordinal)
								|| typeName is "QuantizeFacingsFromSequence" or "TimedConditionBar"
									or "ProductionBar" or "SupportPowerChargeBar"
									or "FootprintPlaceBuildingPreview" or "ActorPreviewPlaceBuildingPreview"
									or "LeavesTrails" or "TerrainLightSource" or "FrozenUnderFog"
									or "IsometricSelectionDecorations" or "SelectionDecorations"
									or "Disguise" or "Explodes" or "FireWarheadsOnDeath"
									or "Refinery" or "DockHost" or "FreeActor" or "RallyPoint"
									or "SpawnActorOnDeath" or "CashTrickler"
									or "ShakeOnDeath" or "AmbientSound")
							{
								removals.Add(new MiniYamlNode("-" + key, ""));
								if (typeName == "QuantizeFacingsFromSequence")
									removals.Add(new MiniYamlNode("BodyOrientation", new MiniYaml("", [new MiniYamlNode("QuantizedFacings", "0")])));
							}
						}
					}

					if (removals.Count > 0)
						nodes.Add(new MiniYamlNode(yamlActorKey, new MiniYaml("", removals)));
				}

				return nodes;
			}

			static List<MiniYamlNode> BuildHeadlessWeapons(ModData modData)
			{
				var overridesByWeapon = new Dictionary<string, Dictionary<string, MiniYamlNode>>();
				foreach (var weaponFile in modData.Manifest.Weapons)
				{
					foreach (var rawWeapon in MiniYaml.FromStream(modData.DefaultFileSystem.Open(weaponFile), weaponFile))
					{
						foreach (var child in rawWeapon.Value.Nodes)
						{
							if (child.Key != "Projectile")
								continue;

							var projOverrides = new List<MiniYamlNode>();
							foreach (var prop in child.Value.Nodes)
							{
								if (prop.Key is "Image" or "TrailImage")
									projOverrides.Add(new MiniYamlNode("-" + prop.Key, ""));
								else if (prop.Key == "ContrailLength")
									projOverrides.Add(new MiniYamlNode("ContrailLength", "0"));
							}

							if (projOverrides.Count > 0)
							{
								if (!overridesByWeapon.TryGetValue(rawWeapon.Key, out var map))
									overridesByWeapon[rawWeapon.Key] = map = [];

								map["Projectile"] = new MiniYamlNode("Projectile", new MiniYaml(child.Value.Value, projOverrides));
							}
						}
					}
				}

				foreach (var weaponNode in MiniYaml.Load(modData.DefaultFileSystem, modData.Manifest.Weapons, null))
				{
					if (weaponNode.Key.StartsWith('^'))
						continue;

					foreach (var child in weaponNode.Value.Nodes)
					{
						if (!child.Key.StartsWith("Warhead", StringComparison.Ordinal))
							continue;

						if (child.Value.Value == "CreateEffect")
						{
							if (!overridesByWeapon.TryGetValue(weaponNode.Key, out var map))
								overridesByWeapon[weaponNode.Key] = map = [];

							map[child.Key] = new MiniYamlNode(child.Key, new MiniYaml("CreateEffect",
							[
								new MiniYamlNode("ValidTargets", "HeadlessSkip"),
								new MiniYamlNode("ValidRelationships", "None")
							]));
						}
						else if (child.Value.Value == "LeaveSmudge")
						{
							if (!overridesByWeapon.TryGetValue(weaponNode.Key, out var map))
								overridesByWeapon[weaponNode.Key] = map = [];

							map[child.Key] = new MiniYamlNode(child.Key, new MiniYaml("LeaveSmudge",
							[
								new MiniYamlNode("Chance", "-1")
							]));
						}
					}
				}

				return overridesByWeapon.Select(kv => new MiniYamlNode(kv.Key, new MiniYaml("", kv.Value.Values.ToList()))).ToList();
			}

			public CPos Cell(int u, int v)
			{
				return new MPos(u, v).ToCPos(World.Map);
			}

			public RepairSim(ModData modData, string mapDir, bool alliesAndSovietsAllied = false)
			{
				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Repair parity test map custom rules failed to load: {reloaded.InvalidCustomRulesException}");

				orderManager = new OrderManager(new EchoConnection());
				previousOrderManager = (OrderManager)GameOrderManagerField.GetValue(null);
				GameOrderManagerField.SetValue(null, orderManager);
				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 9393;

				lobbyInfo.Clients.Add(new Session.Client
				{
					Index = 1,
					Name = "Host",
					IsAdmin = true,
					Slot = null,
					Faction = "Random",
					Color = Color.White
				});

				var factions = new[] { "america", "russia", "yuri" };
				int[] teams = alliesAndSovietsAllied ? [1, 1, 2] : [1, 2, 3];
				for (var i = 0; i < factions.Length; i++)
				{
					var slotName = $"Multi{i}";
					lobbyInfo.Slots[slotName] = new Session.Slot
					{
						PlayerReference = slotName,
						Closed = false,
						AllowBots = true,
						LockFaction = false,
						LockColor = false
					};

					lobbyInfo.Clients.Add(new Session.Client
					{
						Index = i + 2,
						Name = $"Player {i + 1}",
						Slot = slotName,
						Faction = factions[i],
						Team = teams[i],
						Color = Color.FromArgb(80 + i * 60, 100, 220 - i * 40)
					});
				}

				World = new World(reloaded, modData, orderManager, WorldType.Regular);
				orderManager.World = World;
				World.LoadComplete(null);

				Neutral = World.Players.First(p => p.InternalName == "Neutral");
				Allies = World.Players.First(p => p.InternalName == "Multi0");
				Soviets = World.Players.First(p => p.InternalName == "Multi1");
				Yuri = World.Players.First(p => p.InternalName == "Multi2");
			}

			public Actor Spawn(string actorType, Player owner, CPos location)
			{
				var actor = World.CreateActor(actorType,
				[
					new OwnerInit(owner),
					new LocationInit(location),
					new FacingInit(WAngle.Zero),
				]);
				Tick(1);
				return actor;
			}

			public Actor SpawnDockedAircraft(string actorType, Player owner, Actor airfield)
			{
				var actor = World.CreateActor(actorType,
				[
					new OwnerInit(owner),
					new LocationInit(airfield.Location),
					new FacingInit(WAngle.Zero),
					new SpawnedByMapInit(),
				]);
				Tick(5);
				return actor;
			}

			public static void IssueOrder(Order order)
			{
				foreach (var t in order.Subject.TraitsImplementing<IResolveOrder>())
					t.ResolveOrder(order.Subject, order);
			}

			public void Tick(int count)
			{
				for (var i = 0; i < count; i++)
					World.Tick();
			}

			public void Dispose()
			{
				World?.Dispose();
				orderManager?.Dispose();
				GameOrderManagerField.SetValue(null, previousOrderManager);
			}
		}

		sealed class HeadlessPlatform : IPlatform
		{
			public IPlatformWindow CreateWindow(
				Size size, WindowMode windowMode, float scaleModifier, int vertexBatchSize, int indexBatchSize,
				int videoDisplay, GLProfile profile, string displayController = null)
				=> throw new NotSupportedException();

			public ISoundEngine CreateSound(string device) => new HeadlessSoundEngine();
			public IFont CreateFont(byte[] data) => throw new NotSupportedException();
		}

		sealed class HeadlessSoundEngine : ISoundEngine
		{
			public SoundDevice[] AvailableDevices() => [new SoundDevice("Dummy", "Dummy")];
			public ISoundSource AddSoundSourceFromMemory(byte[] data, int channels, int sampleBits, int sampleRate) => new HeadlessSoundSource();
			public ISound Play2D(ISoundSource sound, bool loop, bool relative, WPos pos, float volume, bool attenuateVolume) => new HeadlessSound();
			public ISound Play2DStream(
				Stream stream, int channels, int sampleBits, int sampleRate, bool loop, bool relative, WPos pos, float volume)
				=> new HeadlessSound();
			public float Volume { get; set; }
			public void PauseSound(ISound sound, bool paused) { }
			public void StopSound(ISound sound) { }
			public void SetAllSoundsPaused(bool paused) { }
			public void StopAllSounds() { }
			public void SetListenerPosition(WPos position) { }
			public void SetSoundVolume(float volume, ISound music, ISound video) { }
			public void SetSoundLooping(bool looping, ISound sound) { }
			public void SetSoundPosition(ISound sound, WPos position) { }
			public bool Dummy => true;
			public void Dispose() { }
		}

		sealed class HeadlessSoundSource : ISoundSource
		{
			public void Dispose() { }
		}

		sealed class HeadlessSound : ISound
		{
			public float Volume { get; set; }
			public float SeekPosition => 0f;
			public bool Complete => true;
			public void SetPosition(WPos pos) { }
		}
	}
}
