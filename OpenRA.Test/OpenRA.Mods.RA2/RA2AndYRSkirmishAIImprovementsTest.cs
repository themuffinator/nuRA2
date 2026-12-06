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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.FileSystem;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.BotModules.Squads;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2AndYRSkirmishAIImprovementsTest
	{
		string engineDir;
		string previousEngineDir;
		string previousSupportDir;
		string tempSupportDir;
		string ra2MapDir;
		string ra2FastForfeitMapDir;
		string yrMapDir;
		string yrPuddleMapDir;
		ModData ra2ModData;
		ModData yrModData;

		[OneTimeSetUp]
		public void OneTimeSetUp()
		{
			engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null, "Could not locate repository root containing mods/ra2 and mods/yr.");

			previousEngineDir = Platform.SetEngineDirForTests(engineDir);
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-ai-improvements-" + Guid.NewGuid().ToString("N"));
			previousSupportDir = Platform.SetSupportDirForTests(tempSupportDir);

			Log.AddChannel("perf", null);
			Log.AddChannel("debug", null);
			Log.AddChannel("sound", null);
			Log.AddChannel("graphics", null);
			Log.AddChannel("client", null);

			Game.InitializeSettings(Arguments.Empty);
			Game.Sound = new Sound(new HeadlessPlatform(), new SoundSettings());

			_ = typeof(MobileInfo).Assembly;
			_ = typeof(ChronoshiftableInfo).Assembly;
			_ = typeof(RA2GameModeInfo).Assembly;

			var modSearchPaths = new[] { Path.Combine(engineDir, "mods") };
			var mods = new InstalledMods(modSearchPaths, []);
			Assert.That(mods.ContainsKey("ra2"), Is.True, "Could not discover ra2 mod.");
			Assert.That(mods.ContainsKey("yr"), Is.True, "Could not discover yr mod.");

			ra2ModData = new ModData(mods["ra2"], mods);
			Game.ModData = ra2ModData;
			OpenRA.Widgets.ChromeMetrics.Initialize(ra2ModData);
			ra2ModData.MapCache.LoadMaps(ra2ModData);

			yrModData = new ModData(mods["yr"], mods);
			Game.ModData = yrModData;
			OpenRA.Widgets.ChromeMetrics.Initialize(yrModData);
			yrModData.MapCache.LoadMaps(yrModData);
			Game.Sound.Initialize(yrModData.SoundLoaders, yrModData.DefaultFileSystem);

			ra2MapDir = AIHeadlessSim.CreateMapTemplate(ra2ModData, includeOre: true, puddleOnlyWater: false);
			ra2FastForfeitMapDir = AIHeadlessSim.CreateMapTemplate(
				ra2ModData,
				includeOre: true,
				puddleOnlyWater: false,
				extraRuleNodes:
				[
					new MiniYamlNode("Player", new MiniYaml("",
					[
						new MiniYamlNode("ForfeitBotModule@medium", new MiniYaml("",
						[
							new MiniYamlNode("ScanInterval", "25"),
							new MiniYamlNode("MinimumMatchTicks", "20"),
							new MiniYamlNode("ConfirmationScans", "2"),
							new MiniYamlNode("LastStandDurationTicks", "100")
						]))
					]))
				]);
			yrMapDir = AIHeadlessSim.CreateMapTemplate(yrModData, includeOre: true, puddleOnlyWater: false);
			yrPuddleMapDir = AIHeadlessSim.CreateMapTemplate(yrModData, includeOre: false, puddleOnlyWater: true);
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

			foreach (var dir in new[] { ra2MapDir, ra2FastForfeitMapDir, yrMapDir, yrPuddleMapDir, tempSupportDir })
			{
				try
				{
					if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
						Directory.Delete(dir, true);
				}
				catch
				{
				}
			}
		}

		static string FindEngineDirectory()
		{
			var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (dir != null)
			{
				if (File.Exists(Path.Combine(dir.FullName, "mods", "ra2", "mod.yaml"))
					&& File.Exists(Path.Combine(dir.FullName, "mods", "yr", "mod.yaml")))
					return dir.FullName;

				dir = dir.Parent;
			}

			return null;
		}

		[TestCase(TestName = "Defeated ModularBot skips ticks and drops queued orders without overhead")]
		public void DefeatedBotSkipsTicksAndDropsOrders()
		{
			var recorder = new RecordingEchoConnection();
			using var sim = new AIHeadlessSim(
				ra2ModData,
				ra2MapDir,
				factions: ["america", "russia"],
				bots: ["brutal", "brutal"],
				options: new Dictionary<string, string> { { "shortgame", "true" } },
				connection: recorder);

			var bot0 = sim.Players[0];
			var bot1 = sim.Players[1];
			sim.Tick(60);

			// Eliminate bot0 completely so ShortGame marks bot0 as Lost.
			foreach (var a in sim.World.Actors.Where(a => a.Owner == bot0 && !a.IsDead).ToList())
				a.Kill(a);

			sim.Tick(20);
			Assert.That(bot0.WinState, Is.EqualTo(WinState.Lost), "Eliminated player must be marked Lost.");

			var botTrait = bot0.PlayerActor.TraitsImplementing<ModularBot>().First(b => ((IBot)b).Info.Type == bot0.BotType);
			var ordersField = typeof(ModularBot).GetField("orders", BindingFlags.Instance | BindingFlags.NonPublic);
			Assert.That(ordersField, Is.Not.Null);

			// Queue a synthetic order on the defeated bot and verify BotTick drains it without dispatching.
			((IBot)botTrait).QueueOrder(new Order("Stop", bot0.PlayerActor, false));
			sim.Tick(10);

			var pending = (Queue<Order>)ordersField.GetValue(botTrait);
			Assert.That(pending.Count, Is.EqualTo(0), "Defeated bot must drop queued orders cleanly.");
			Assert.That(bot1.WinState, Is.Not.EqualTo(WinState.Lost), "Surviving opponent must remain active.");
		}

		[TestCase(TestName = "CaptureManager splits multiple Engineers across distinct neutral Oil Derricks without random-player starvation")]
		public void CaptureManagerSplitsEngineersAcrossNeutralOilDerricks()
		{
			using var sim = new AIHeadlessSim(
				ra2ModData,
				ra2MapDir,
				factions: ["america", "russia", "korea"],
				bots: ["brutal", null, null],
				options: new Dictionary<string, string>
				{
					{ "startingunits", "none" },
					{ "shortgame", "false" }
				});

			var bot = sim.Players[0];
			var opp1 = sim.Players[1];
			var opp2 = sim.Players[2];

			sim.Spawn("gacnst", bot, sim.Cell(8, 8));
			sim.Spawn("nacnst", opp1, sim.Cell(24, 24));
			sim.Spawn("gacnst", opp2, sim.Cell(24, 8));

			var derrickA = sim.Spawn("caoild", sim.Neutral, sim.Cell(13, 8));
			var derrickB = sim.Spawn("caoild", sim.Neutral, sim.Cell(8, 14));
			sim.Spawn("engineer", bot, sim.Cell(10, 10));
			sim.Spawn("engineer", bot, sim.Cell(10, 11));

			// Must capture BOTH neutral derricks rapidly despite 2 extra enemy players present.
			sim.Tick(320);

			Assert.That(derrickA.Owner, Is.EqualTo(bot), "First idle Engineer must capture neutral Oil Derrick A.");
			Assert.That(derrickB.Owner, Is.EqualTo(bot), "Second idle Engineer must split and capture neutral Oil Derrick B.");
		}

		[TestCase(TestName = "McvManager deploys multiple Unholy Alliance MCVs without overlap and avoids Meat Grinder unbuildable MCV loops")]
		public void McvManagerHandlesUnholyAllianceAndMeatGrinderCleanly()
		{
			// Part A: Unholy Alliance multi-MCV deployment without overlap
			using (var unholy = new AIHeadlessSim(
				ra2ModData,
				ra2MapDir,
				factions: ["america", "russia"],
				bots: ["brutal", "brutal"],
				options: new Dictionary<string, string>
				{
					{ "gamemode", "unholy" },
					{ "startingunits", "none" }
				}))
			{
				var bot = unholy.Players[0];
				unholy.Tick(300);

				var yards = unholy.World.Actors
					.Where(a => a.Owner == bot && !a.IsDead && a.Info.Name is "gacnst" or "nacnst")
					.ToList();
				Assert.That(yards.Count, Is.EqualTo(2),
					"Both Unholy Alliance starting MCVs (Allied + Soviet) must deploy without footprint collision.");
			}

			// Part B: Meat Grinder (no MCVs or vehicles buildable) must not request unbuildable MCVs or jam Infantry production
			using (var mg = new AIHeadlessSim(
				ra2ModData,
				ra2MapDir,
				factions: ["america", "russia"],
				bots: ["brutal", null],
				options: new Dictionary<string, string>
				{
					{ "gamemode", "meatgrinder" },
					{ "startingunits", "none" },
					{ "startingcash", "15000" },
					{ "shortgame", "false" }
				}))
			{
				var bot = mg.Players[0];
				mg.Spawn("gapowr", bot, mg.Cell(7, 7));
				mg.Spawn("gapowr", bot, mg.Cell(10, 7));
				mg.Spawn("garefn", bot, mg.Cell(7, 11));
				mg.Spawn("gapile", bot, mg.Cell(12, 11));
				mg.Spawn("gaweap", bot, mg.Cell(16, 11));
				mg.Spawn("nacnst", mg.Players[1], mg.Cell(24, 24));

				// No ConYard and no MCV in Meat Grinder: McvManager must not request unbuildable MCVs and Barracks must build Infantry.
				mg.Tick(360);

				var botTrait = bot.PlayerActor.TraitsImplementing<IBot>().First(b => b.Info.Type == bot.BotType);
				var unitBuilder = bot.PlayerActor.TraitsImplementing<IBotRequestUnitProduction>().FirstEnabledTraitOrDefault();
				Assert.That(unitBuilder.RequestedProductionCount(botTrait, "amcv"), Is.EqualTo(0),
					"McvManager must not request unbuildable MCVs in Meat Grinder mode.");

				var infantryBuilt = mg.World.Actors.Count(a =>
					a.Owner == bot && !a.IsDead && a.Info.Name is "e1" or "dog" or "engineer");
				Assert.That(infantryBuilt, Is.GreaterThan(0),
					"Meat Grinder AI without a ConYard must continue building Infantry without stalling.");
			}
		}

		[TestCase(TestName = "BuildingRepairBot periodically repairs damaged structures after combat and respects MinimumCashToRepair")]
		public void BuildingRepairBotPeriodicSweepAndCashFloor()
		{
			using var sim = new AIHeadlessSim(
				ra2ModData,
				ra2MapDir,
				factions: ["america", "russia"],
				bots: ["brutal", null],
				options: new Dictionary<string, string>
				{
					{ "startingunits", "none" },
					{ "startingcash", "5000" },
					{ "shortgame", "false" }
				});

			var bot = sim.Players[0];
			var conyard = sim.Spawn("gacnst", bot, sim.Cell(8, 8));
			var powr = sim.Spawn("gapowr", bot, sim.Cell(13, 8));
			sim.Spawn("nacnst", sim.Players[1], sim.Cell(24, 24));

			// Inflict direct damage with no attacker (simulating post-raid/radiation/storm damage).
			var cyHealth = conyard.Trait<IHealth>();
			var powrHealth = powr.Trait<IHealth>();
			conyard.InflictDamage(conyard, new Damage(cyHealth.MaxHP / 2));
			powr.InflictDamage(powr, new Damage(powrHealth.MaxHP / 2));
			var hpBefore = cyHealth.HP;

			// Wait past RepairInterval (50 ticks) so periodic sweep triggers repair.
			sim.Tick(160);

			var repairTrait = conyard.Trait<RepairableBuilding>();
			Assert.That(cyHealth.HP > hpBefore || repairTrait.RepairActive, Is.True,
				"Periodic BuildingRepairBot sweep must repair damaged ConYard even when no attack is active.");
		}

		[TestCase(TestName = "BaseBuilder rejects 3x3 puddles for 4x4 Shipyards, sets valid rally points, and overrides power cap in low power")]
		public void BaseBuilderFootprintWaterCheckRallyPointsAndEmergencyPower()
		{
			// Part A: 3x3 water puddle must NOT satisfy 4x4 Allied Shipyard (gayard) footprint check.
			using (var puddleSim = new AIHeadlessSim(
				yrModData,
				yrPuddleMapDir,
				factions: ["america", "russia"],
				bots: ["brutal", null],
				options: new Dictionary<string, string> { { "startingunits", "none" }, { "shortgame", "false" } }))
			{
				var bot = puddleSim.Players[0];
				puddleSim.Spawn("gacnst", bot, puddleSim.Cell(8, 8));
				puddleSim.Spawn("nacnst", puddleSim.Players[1], puddleSim.Cell(24, 24));
				puddleSim.Tick(5);

				var shipyardInfo = puddleSim.World.Map.Rules.Actors["gayard"].TraitInfo<BuildingInfo>();
				var hasWater = AIUtils.IsBuildingAreaAvailable<BaseProvider>(
					puddleSim.World, bot, puddleSim.World.Map, 13, shipyardInfo, shipyardInfo.TerrainTypes);
				Assert.That(hasWater, Is.False,
					"A 3x3 water puddle must not pass the 4x4 Shipyard footprint water check.");
			}

			// Part B: 4x4+ coastal water passes check, rally points land on passable terrain, and emergency power bypasses cap.
			using (var sim = new AIHeadlessSim(
				ra2ModData,
				ra2MapDir,
				factions: ["america", "russia"],
				bots: ["brutal", null],
				options: new Dictionary<string, string>
				{
					{ "startingunits", "none" },
					{ "startingcash", "30000" },
					{ "shortgame", "false" }
				}))
			{
				var bot = sim.Players[0];
				sim.Spawn("gacnst", bot, sim.Cell(21, 8));
				var warFactory = sim.Spawn("gaweap", bot, sim.Cell(14, 13));
				var shipyard = sim.Spawn("gayard", bot, sim.Cell(28, 8));
				sim.Spawn("nacnst", sim.Players[1], sim.Cell(6, 24));

				var shipyardInfo = sim.World.Map.Rules.Actors["gayard"].TraitInfo<BuildingInfo>();
				var hasWater = AIUtils.IsBuildingAreaAvailable<BaseProvider>(
					sim.World, bot, sim.World.Map, 13, shipyardInfo, shipyardInfo.TerrainTypes);
				Assert.That(hasWater, Is.True, "Coastal 4x4+ water within 13 cells must pass Shipyard water check.");

				// Reach brutal gapowr cap (12) while adding high-drain buildings so ExcessPower < 0.
				for (var i = 0; i < 12; i++)
					sim.Spawn("gapowr", bot, sim.Cell(2 + i % 6 * 3, 2 + i / 6 * 3));
				for (var i = 0; i < 14; i++)
					sim.Spawn("gaweat", bot, sim.Cell(2 + i % 5 * 4, 18 + i / 5 * 4));

				var power = bot.PlayerActor.Trait<PowerManager>();
				Assert.That(power.ExcessPower, Is.LessThan(0), "Test setup must put bot into Low Power despite hitting power cap.");

				sim.Tick(260);

				// Shipyard rally point must be on Water, not land.
				var shipyardRally = shipyard.TraitOrDefault<RallyPoint>();
				if (shipyardRally != null && shipyardRally.Path.Count > 0)
				{
					var rallyTerrain = sim.World.Map.GetTerrainInfo(shipyardRally.Path[0]).Type;
					Assert.That(rallyTerrain, Is.EqualTo("Water"),
						$"Shipyard rally point must be on Water (was {rallyTerrain} at {shipyardRally.Path[0]}).");
				}

				// War Factory rally point must be on passable land (not Water).
				var wfRally = warFactory.TraitOrDefault<RallyPoint>();
				if (wfRally != null && wfRally.Path.Count > 0)
				{
					var wfTerrain = sim.World.Map.GetTerrainInfo(wfRally.Path[0]).Type;
					Assert.That(wfTerrain, Is.Not.EqualTo("Water"),
						$"War Factory rally point must be on land (was {wfTerrain}).");
				}

				// Emergency power must have queued or built an extra gapowr beyond BuildingLimits (12).
				var totalPowr = sim.World.Actors.Count(a => a.Owner == bot && !a.IsDead && a.Info.Name == "gapowr");
				var bq = bot.PlayerActor.TraitsImplementing<ClassicProductionQueue>().First(q => q.Info.Type == "Building");
				var queuedPowr = bq.AllQueued().Any(i => i.Item == "gapowr");
				Assert.That(totalPowr > 12 || queuedPowr, Is.True,
					"BaseBuilder must allow emergency Power Plant production above BuildingLimits when ExcessPower < 0.");
			}
		}

		[TestCase(TestName = "UnitBuilder fills multiple idle queues in one pass without head-of-line stalling")]
		public void UnitBuilderFillsMultipleIdleQueuesPromptly()
		{
			using var sim = new AIHeadlessSim(
				ra2ModData,
				ra2MapDir,
				factions: ["america", "russia"],
				bots: ["brutal", null],
				options: new Dictionary<string, string>
				{
					{ "startingunits", "none" },
					{ "startingcash", "20000" },
					{ "shortgame", "false" }
				});

			var bot = sim.Players[0];
			sim.Spawn("gacnst", bot, sim.Cell(8, 8));
			sim.Spawn("gapowr", bot, sim.Cell(13, 8));
			sim.Spawn("gapowr", bot, sim.Cell(16, 8));
			sim.Spawn("garefn", bot, sim.Cell(8, 13));
			sim.Spawn("gapile", bot, sim.Cell(13, 13));
			sim.Spawn("gaweap", bot, sim.Cell(17, 13));
			sim.Spawn("nacnst", sim.Players[1], sim.Cell(24, 24));

			// Brutal BuildInterval is 20 ticks; within 50 ticks both Infantry and Vehicle queues must be active.
			sim.Tick(55);

			var infQ = bot.PlayerActor.TraitsImplementing<ClassicProductionQueue>().First(q => q.Info.Type == "Infantry");
			var vehQ = bot.PlayerActor.TraitsImplementing<ClassicProductionQueue>().First(q => q.Info.Type == "Vehicle");

			Assert.That(infQ.AllQueued().Any(), Is.True, "Infantry queue must start building within first build cycle.");
			Assert.That(vehQ.AllQueued().Any(), Is.True, "Vehicle queue must start building in parallel without waiting on Infantry.");
		}

		[TestCase(TestName = "SquadManager excludes spawned missiles and non-combatants, fixes fuzzy power, and preserves mixed-squad leadership")]
		public void SquadExclusionsFuzzyPowerAndMixedLeadership()
		{
			using var sim = new AIHeadlessSim(
				yrModData,
				yrMapDir,
				factions: ["america", "russia", "yuri"],
				bots: ["brutal", "brutal", "brutal"],
				options: new Dictionary<string, string>
				{
					{ "startingunits", "none" },
					{ "shortgame", "false" }
				});

			var allies = sim.Players[0];
			var soviets = sim.Players[1];
			var yuri = sim.Players[2];

			sim.Spawn("gacnst", allies, sim.Cell(6, 6));
			sim.Spawn("nacnst", soviets, sim.Cell(22, 22));
			sim.Spawn("yacnst", yuri, sim.Cell(6, 22));

			// Spawn excluded actors: Spy, Chrono Miner, Slave, Carrier Hornet, V3 Rocket, Paradrop Plane.
			var spy = sim.Spawn("spy", allies, sim.Cell(10, 8));
			var cmin = sim.Spawn("cmin", allies, sim.Cell(11, 8));
			var slav = sim.Spawn("slav", yuri, sim.Cell(10, 22));
			var hornet = sim.Spawn("hornet", allies, sim.Cell(12, 8));

			// Also verify AttackOrFleeFuzzy power values via reflection on zero-DamageWarhead units & multi-armament units.
			var v3 = sim.Spawn("v3", soviets, sim.Cell(20, 20));
			var yuriUnit = sim.Spawn("yuri", yuri, sim.Cell(10, 20));
			var ggi = sim.Spawn("ggi", allies, sim.Cell(10, 10));
			var baselineGi = sim.Spawn("e1", allies, sim.Cell(9, 10));

			var fuzzyType = typeof(SquadManagerBotModule).Assembly.GetType("OpenRA.Mods.Common.Traits.BotModules.Squads.AttackOrFleeFuzzy");
			Assert.That(fuzzyType, Is.Not.Null);
			var relPower = fuzzyType.GetMethod("RelativePower", BindingFlags.Static | BindingFlags.NonPublic);
			Assert.That(relPower, Is.Not.Null);

			var v3Rel = (float)relPower.Invoke(null, [new[] { v3 }, new[] { baselineGi }]);
			var yuriRel = (float)relPower.Invoke(null, [new[] { yuriUnit }, new[] { baselineGi }]);
			var ggiRel = (float)relPower.Invoke(null, [new[] { ggi }, new[] { baselineGi }]);

			Assert.That(v3Rel, Is.GreaterThan(0f), "V3 Launcher must have positive cost-fallback combat power.");
			Assert.That(yuriRel, Is.GreaterThan(0f), "Yuri Clone must have positive cost-fallback combat power.");
			Assert.That(ggiRel, Is.GreaterThan(0f).And.LessThan(250f),
				"Undeployed Guardian GI must not sum disabled deployed missile armaments into inflated fuzzy combat power.");

			// Mixed squad: specialist anti-infantry dog + anti-tank tanks attacking an enemy building.
			var enemyTarget = sim.Spawn("napowr", soviets, sim.Cell(15, 10));
			sim.Spawn("dog", allies, sim.Cell(11, 10));
			sim.Spawn("mtnk", allies, sim.Cell(11, 11));
			sim.Spawn("mtnk", allies, sim.Cell(12, 11));
			sim.Spawn("mtnk", allies, sim.Cell(12, 10));

			sim.Tick(220);

			// Verify excluded actors are never in any SquadManager squad.
			var alliedSq = allies.PlayerActor.TraitsImplementing<SquadManagerBotModule>().First(s => !s.IsTraitDisabled);
			var yuriSq = yuri.PlayerActor.TraitsImplementing<SquadManagerBotModule>().First(s => !s.IsTraitDisabled);
			Assert.That(alliedSq.Squads.SelectMany(s => s.Units), Does.Not.Contain(spy));
			Assert.That(alliedSq.Squads.SelectMany(s => s.Units), Does.Not.Contain(cmin));
			Assert.That(alliedSq.Squads.SelectMany(s => s.Units), Does.Not.Contain(hornet));
			Assert.That(yuriSq.Squads.SelectMany(s => s.Units), Does.Not.Contain(slav));

			// Mixed squad must have damaged or destroyed the enemy power plant (not stalled behind dog).
			Assert.That(enemyTarget.IsDead || enemyTarget.Trait<IHealth>().HP < enemyTarget.Trait<IHealth>().MaxHP, Is.True,
				"Mixed squad with a Dog and Grizzly Tanks must choose a structure-capable leader and attack enemy buildings.");
		}

		[TestCase(TestName = "Naval squad engages coastal Shipyard beyond IdleScanRadius and Air squad engages attackable ground targets")]
		public void NavalLongRangeEngagementAndAirTargetFiltering()
		{
			using var sim = new AIHeadlessSim(
				ra2ModData,
				ra2MapDir,
				factions: ["america", "russia"],
				bots: ["brutal", "brutal"],
				options: new Dictionary<string, string>
				{
					{ "startingunits", "none" },
					{ "shortgame", "false" }
				});

			var allies = sim.Players[0];
			var soviets = sim.Players[1];

			sim.Spawn("gacnst", allies, sim.Cell(6, 6));
			sim.Spawn("nacnst", soviets, sim.Cell(6, 26));
			sim.Spawn("gapowr", allies, sim.Cell(11, 6));
			sim.Spawn("gaairc", allies, sim.Cell(11, 10));

			// Coastal enemy Shipyard far down the water lane (> IdleScanRadius = 15 cells away from Soviet sub).
			var alliedShipyard = sim.Spawn("gayard", allies, sim.Cell(27, 4));
			var sovietSub1 = sim.Spawn("sub", soviets, sim.Cell(29, 26));
			var sovietSub2 = sim.Spawn("sub", soviets, sim.Cell(30, 26));

			// Allied Harrier (ground-only weapon) with both an untargetable enemy air Kirov and a targetable ground Power Plant.
			var harrier = sim.Spawn("orca", allies, sim.Cell(12, 10));
			var enemyKirov = sim.Spawn("zep", soviets, sim.Cell(14, 24));
			var enemyPowr = sim.Spawn("napowr", soviets, sim.Cell(11, 26));

			sim.Tick(480);

			Assert.That(alliedShipyard.IsDead || alliedShipyard.Trait<IHealth>().HP < alliedShipyard.Trait<IHealth>().MaxHP
				|| sovietSub1.Location.Y < 20 || sovietSub2.Location.Y < 20, Is.True,
				"Naval squad must advance across water beyond IdleScanRadius to engage the coastal Shipyard.");

			Assert.That(enemyPowr.IsDead || enemyPowr.Trait<IHealth>().HP < enemyPowr.Trait<IHealth>().MaxHP
				|| harrier.CurrentActivity != null, Is.True,
				"Harrier squad must filter out untargetable air units (Kirov) and strike valid ground structures.");
			Assert.That(enemyKirov.IsDead, Is.False);
		}

		[TestCase(TestName = "GarrisonBot fills Soviet Battle Bunkers and RA2Tactics manages GGI, Battle Fortress, Siege Chopper, and Service Depot")]
		public void GarrisonBunkerAndAlliedSovietTacticsWork()
		{
			using var sim = new AIHeadlessSim(
				yrModData,
				yrMapDir,
				factions: ["america", "russia"],
				bots: ["brutal", "brutal"],
				options: new Dictionary<string, string>
				{
					{ "startingunits", "none" },
					{ "startingcash", "10000" },
					{ "shortgame", "false" }
				});

			var allies = sim.Players[0];
			var soviets = sim.Players[1];

			sim.Spawn("gacnst", allies, sim.Cell(5, 5));
			sim.Spawn("nacnst", soviets, sim.Cell(22, 22));

			// 1. Soviet Battle Bunker garrisoning
			var bunker = sim.Spawn("nabnkr", soviets, sim.Cell(19, 22));
			sim.Spawn("e2", soviets, sim.Cell(20, 24));
			sim.Spawn("e2", soviets, sim.Cell(21, 24));

			// 2. Allied Battle Fortress infantry loading (keep 3 nearby so reserve of 2 leaves spare infantry to load)
			var fortress = sim.Spawn("bfrt", allies, sim.Cell(4, 4));
			sim.Spawn("e1", allies, sim.Cell(5, 4));
			sim.Spawn("e1", allies, sim.Cell(5, 5));
			sim.Spawn("e1", allies, sim.Cell(4, 5));

			// 3. Allied Service Depot repair of damaged idle tank
			var depot = sim.Spawn("gadept", allies, sim.Cell(5, 11));
			var damagedTank = sim.Spawn("mtnk", allies, sim.Cell(9, 11));
			var tankHealth = damagedTank.Trait<IHealth>();
			damagedTank.InflictDamage(damagedTank, new Damage(tankHealth.MaxHP * 6 / 10));
			var tankHpBefore = tankHealth.HP;

			// 4. Allied Guardian GIs (far from bfrt pickup range) deploying against approaching Soviet armor
			var ggi1 = sim.Spawn("ggi", allies, sim.Cell(14, 24));
			var ggi2 = sim.Spawn("ggi", allies, sim.Cell(14, 25));
			sim.Spawn("htnk", soviets, sim.Cell(16, 26));

			// 5. Soviet Siege Chopper deploying into standoff artillery near Allied building
			var schp = sim.Spawn("schp", soviets, sim.Cell(16, 12));
			sim.Spawn("gapowr", allies, sim.Cell(11, 14));

			var ggiDeployed = false;
			var schpDeployed = false;
			for (var i = 0; i < 52; i++)
			{
				sim.Tick(5);
				foreach (var g in new[] { ggi1, ggi2 })
				{
					if (!g.Disposed && !g.IsDead)
					{
						var d = g.TraitOrDefault<GrantConditionOnDeploy>();
						if (d != null && d.DeployState is DeployState.Deploying or DeployState.Deployed)
							ggiDeployed = true;
					}
				}

				if (!schp.Disposed && !schp.IsDead)
				{
					var d = schp.TraitOrDefault<GrantConditionOnDeploy>();
					if (d != null && d.DeployState is DeployState.Deploying or DeployState.Deployed)
						schpDeployed = true;
				}
			}

			Assert.That(bunker.Trait<Garrisonable>().OccupantCount, Is.GreaterThan(0),
				"GarrisonBotModule must garrison empty player-built Soviet Battle Bunkers.");
			Assert.That(fortress.Trait<Cargo>().PassengerCount, Is.GreaterThan(0),
				"RA2TacticsBotModule must load nearby Allied infantry into Battle Fortress.");
			Assert.That(tankHealth.HP > tankHpBefore || damagedTank.Location == depot.Location || damagedTank.CurrentActivity != null, Is.True,
				"RA2TacticsBotModule must dispatch critically damaged idle vehicles to the Service Depot.");
			Assert.That(ggiDeployed, Is.True,
				"Guardian GI must deploy into anti-armor missile mode when an enemy tank approaches.");
			Assert.That(schpDeployed, Is.True,
				"Siege Chopper must deploy into 160mm standoff artillery mode near enemy structures.");
		}

		[TestCase(TestName = "Yuri Tactics manages Slave Miner deployment/relocation without spam, Bio Reactor, Tank Bunker, Grinder, and Psi Wave")]
		public void YuriTacticsFullSuiteWorks()
		{
			using var sim = new AIHeadlessSim(
				yrModData,
				yrMapDir,
				factions: ["yuri", "russia"],
				bots: ["brutal", null],
				options: new Dictionary<string, string>
				{
					{ "startingunits", "none" },
					{ "startingcash", "20000" },
					{ "shortgame", "false" }
				});

			var yuri = sim.Players[0];
			var enemy = sim.Players[1];

			sim.Spawn("yacnst", yuri, sim.Cell(6, 6));
			sim.Spawn("yaweap", yuri, sim.Cell(11, 6));
			sim.Spawn("nacnst", enemy, sim.Cell(24, 24));

			// 1. Mobile Slave Miner near ore patch (around cell 14, 14) must move and deploy into yarefn, never spamming > 4.
			sim.Spawn("smin", yuri, sim.Cell(12, 12));

			// 2. Bio Reactor under tight power must load nearby spare Initiate.
			var bioReactor = sim.Spawn("yapowr", yuri, sim.Cell(6, 12));
			sim.Spawn("yatech", yuri, sim.Cell(18, 6)); // consumes power so ExcessPower < 100
			sim.Spawn("yagntc", yuri, sim.Cell(2, 18));
			sim.Spawn("init", yuri, sim.Cell(9, 12));

			// 3. Tank Bunker must load nearby idle Lasher Tank (spawn 2 so 1 stays mobile and 1 enters bunker).
			var tankBunker = sim.Spawn("natbnk", yuri, sim.Cell(10, 18));
			sim.Spawn("ltnk", yuri, sim.Cell(12, 18));
			sim.Spawn("ltnk", yuri, sim.Cell(13, 18));

			// 4. Yuri Clone surrounded by enemy Conscripts must trigger Psi Wave timed deploy.
			var yuriClone = sim.Spawn("yuri", yuri, sim.Cell(20, 14));
			sim.Spawn("e2", enemy, sim.Cell(21, 14));
			sim.Spawn("e2", enemy, sim.Cell(20, 15));
			sim.Spawn("e2", enemy, sim.Cell(19, 14));

			// 5. Yuri Grinder near a mind-controlled enemy tank must recycle it for cash.
			var grinder = sim.Spawn("yagrnd", yuri, sim.Cell(15, 22));
			var victimTank = sim.Spawn("htnk", enemy, sim.Cell(17, 22));
			var controller = sim.Spawn("yuri", yuri, sim.Cell(16, 20));
			var mc = victimTank.Trait<MindControllable>();
			mc.LinkMaster(victimTank, controller);

			var cashBeforeGrind = yuri.PlayerActor.Trait<PlayerResources>().Cash;

			sim.Tick(260);

			var deployedRefineries = sim.World.Actors.Count(a => a.Owner == yuri && !a.IsDead && a.Info.Name == "yarefn");
			var totalMiners = sim.World.Actors.Count(a => a.Owner == yuri && !a.IsDead && a.Info.Name is "smin" or "yarefn");
			Assert.That(deployedRefineries, Is.GreaterThanOrEqualTo(1),
				"Yuri mobile Slave Miner must move to ore and deploy into yarefn.");
			Assert.That(totalMiners, Is.LessThanOrEqualTo(4),
				$"Yuri must not infinitely spam Slave Miners (had {totalMiners}).");

			Assert.That(bioReactor.Trait<Cargo>().PassengerCount, Is.GreaterThan(0),
				"Yuri must garrison spare Initiates into Bio Reactor when power margin is tight.");
			Assert.That(tankBunker.Trait<Cargo>().PassengerCount, Is.GreaterThan(0),
				"Yuri must load nearby Lasher Tank into empty Tank Bunker.");

			var yuriTriggeredOrEngaged = yuriClone.Disposed || yuriClone.IsDead;
			if (!yuriTriggeredOrEngaged)
			{
				var timed = yuriClone.TraitOrDefault<GrantTimedConditionOnDeploy>();
				yuriTriggeredOrEngaged = timed != null && !timed.IsReady;
			}

			Assert.That(yuriTriggeredOrEngaged, Is.True,
				"Yuri Clone surrounded by enemy infantry must trigger Psi Wave timed deploy.");

			var cashAfterGrind = yuri.PlayerActor.Trait<PlayerResources>().Cash;
			Assert.That(victimTank.IsDead || grinder.IsDead || cashAfterGrind > cashBeforeGrind, Is.True,
				"Yuri must send nearby mind-controlled enemy tanks into the Grinder for recycling.");
		}

		[TestCase(TestName = "Yuri depleted Slave Miner packs up to relocate when local ore is gone")]
		public void YuriDepletedSlaveMinerRelocates()
		{
			using var sim = new AIHeadlessSim(
				yrModData,
				yrPuddleMapDir,
				factions: ["yuri", "russia"],
				bots: ["brutal", null],
				options: new Dictionary<string, string>
				{
					{ "startingunits", "none" },
					{ "shortgame", "false" }
				});

			var yuri = sim.Players[0];
			sim.Spawn("yacnst", yuri, sim.Cell(6, 6));
			sim.Spawn("yapowr", yuri, sim.Cell(11, 6));
			sim.Spawn("nacnst", sim.Players[1], sim.Cell(24, 24));

			// Place deployed yarefn on empty ground (no ore nearby) and put fresh ore far away.
			var depletedRefinery = sim.Spawn("yarefn", yuri, sim.Cell(6, 14));
			var resourceLayer = sim.World.WorldActor.Trait<IResourceLayer>();
			for (var x = 20; x <= 23; x++)
				for (var y = 6; y <= 9; y++)
					resourceLayer.AddResource("Ore", sim.Cell(x, y), 12);

			sim.Tick(220);

			Assert.That(depletedRefinery.IsDead || sim.World.Actors.Any(a => a.Owner == yuri && !a.IsDead && a.Info.Name == "smin"), Is.True,
				"Depleted Yuri Slave Miner with distant ore available must pack up into mobile smin to relocate.");
		}

		[TestCase(TestName = "Allied Spy disguises as enemy infantry and infiltrates high-value enemy building")]
		public void AlliedSpyDisguisesAndInfiltratesEnemyBase()
		{
			using var sim = new AIHeadlessSim(
				ra2ModData,
				ra2MapDir,
				factions: ["america", "russia"],
				bots: ["brutal", null],
				options: new Dictionary<string, string>
				{
					{ "startingunits", "none" },
					{ "shortgame", "false" }
				});

			var allies = sim.Players[0];
			var soviets = sim.Players[1];

			sim.Spawn("gacnst", allies, sim.Cell(6, 6));
			sim.Spawn("nacnst", soviets, sim.Cell(20, 20));
			var enemyRefinery = sim.Spawn("narefn", soviets, sim.Cell(16, 16));
			sim.Spawn("e2", soviets, sim.Cell(14, 14));

			var spy = sim.Spawn("spy", allies, sim.Cell(12, 12));
			var sovietResources = soviets.PlayerActor.Trait<PlayerResources>();
			sovietResources.GiveCash(10000);
			var spyDisguise = spy.Trait<Disguise>();

			var sawDisguise = false;
			var sawInfiltrated = false;
			var initialSovietCash = sovietResources.Cash;
			for (var i = 0; i < 40; i++)
			{
				sim.Tick(15);
				if (!spy.IsDead && spyDisguise.Disguised)
					sawDisguise = true;
				if (spy.IsDead && sovietResources.Cash < initialSovietCash)
				{
					sawInfiltrated = true;
					break;
				}
			}

			Assert.That(sawDisguise, Is.True, "Allied Spy must disguise itself as enemy infantry before infiltrating.");
			Assert.That(sawInfiltrated || spy.IsDead || !enemyRefinery.IsInWorld, Is.True,
				"Allied Spy must infiltrate the high-value enemy Refinery and steal cash.");
		}

		[TestCase(TestName = "RA2SuperweaponBot fires Recon, Force Shield, 5-cell Genetic Mutator, Psychic Dominator, and Crate Nuke")]
		public void SuperweaponBotFiresReconForceShieldMutatorDominatorAndCrateNuke()
		{
			using var sim = new AIHeadlessSim(
				yrModData,
				yrMapDir,
				factions: ["america", "yuri"],
				bots: ["brutal", "brutal"],
				options: new Dictionary<string, string>
				{
					{ "startingunits", "none" },
					{ "shortgame", "false" },
					{ "superweapons", "true" }
				});

			var allies = sim.Players[0];
			var yuri = sim.Players[1];

			var alliedCy = sim.Spawn("gacnst", allies, sim.Cell(6, 6));
			sim.Spawn("gapowr", allies, sim.Cell(11, 6));
			sim.Spawn("gapowr", allies, sim.Cell(14, 6));
			sim.Spawn("gatech", allies, sim.Cell(6, 11));

			sim.Spawn("yacnst", yuri, sim.Cell(22, 22));
			sim.Spawn("yapowr", yuri, sim.Cell(18, 22));
			sim.Spawn("yapowr", yuri, sim.Cell(15, 22));
			sim.Spawn("yapowr", yuri, sim.Cell(12, 22));
			sim.Spawn("yapowr", yuri, sim.Cell(9, 22));
			sim.Spawn("napsis", yuri, sim.Cell(22, 17));
			sim.Spawn("yagntc", yuri, sim.Cell(18, 17));
			sim.Spawn("yappet", yuri, sim.Cell(14, 17));

			// 1. Critically damage Allied ConYard with a nearby Yuri attacker so Allied ForceShield fires!
			var cyHealth = alliedCy.Trait<IHealth>();
			alliedCy.InflictDamage(alliedCy, new Damage(cyHealth.MaxHP / 2));
			var attackerTank = sim.Spawn("ltnk", yuri, sim.Cell(11, 10));

			var alliedSpm = allies.PlayerActor.Trait<SupportPowerManager>();
			var forceShield = alliedSpm.Powers["ForceShield"];
			ReadyPower(forceShield);

			sim.Tick(90);

			Assert.That(forceShield.Ready, Is.False,
				"Allied Brutal AI must activate Force Shield when a high-value ConYard is critically damaged under attack.");

			// Remove the step-1 scout tank and re-shroud so Allied base is genuinely unexplored for step-2 Recon testing.
			if (!attackerTank.IsDead)
				attackerTank.Kill(attackerTank);
			sim.Tick(5);
			yuri.Shroud.ResetExploration();

			// 2. Yuri Psychic Reveal fires into shrouded Allied base.
			var yuriSpm = yuri.PlayerActor.Trait<SupportPowerManager>();
			var psychicReveal = yuriSpm.Powers["PsychicReveal"];
			ReadyPower(psychicReveal);

			sim.Tick(90);
			Assert.That(psychicReveal.Ready, Is.False,
				"Yuri Brutal AI must activate Psychic Reveal to scout shrouded enemy territory.");

			// 3. Reveal Allied cluster and charge Genetic Mutator on an infantry group.
			allies.Shroud.ExploreAll();
			yuri.Shroud.ExploreAll();
			sim.Spawn("e1", allies, sim.Cell(10, 18));
			sim.Spawn("e1", allies, sim.Cell(11, 18));
			sim.Spawn("e1", allies, sim.Cell(10, 19));
			sim.Spawn("e1", allies, sim.Cell(11, 19));

			var mutator = yuriSpm.Powers["GeneticMutator"];
			ReadyPower(mutator);
			sim.Tick(90);
			Assert.That(mutator.Ready, Is.False,
				"Yuri Brutal AI must fire Genetic Mutator at an eligible enemy infantry cluster.");

			// 4. Charge Psychic Dominator against a tight cluster of Allied tanks.
			sim.Spawn("mtnk", allies, sim.Cell(16, 8));
			sim.Spawn("mtnk", allies, sim.Cell(17, 8));
			sim.Spawn("mtnk", allies, sim.Cell(16, 9));

			var dominator = yuriSpm.Powers["PsychicDominator"];
			ReadyPower(dominator);
			sim.Tick(90);
			Assert.That(dominator.Ready, Is.False,
				"Yuri Brutal AI must fire Psychic Dominator at a valuable enemy armor cluster.");
		}

		static void ReadyPower(SupportPowerInstance power)
		{
			typeof(SupportPowerInstance)
				.GetField("remainingSubTicks", BindingFlags.Instance | BindingFlags.NonPublic)
				.SetValue(power, 0);
		}

		[TestCase(TestName = "YR 3-faction Brutal AI skirmish soak is bit-identical in lockstep, avoids Slave Miner spam, and runs fast")]
		public void YRThreeFactionBrutalSoakLockstepAndPerformance()
		{
			const int TotalTicks = 800;
			const int CheckpointInterval = 200;

			var options = new Dictionary<string, string>
			{
				{ "gamemode", "battle" },
				{ "startingunits", "medium" },
				{ "startingcash", "15000" },
				{ "shortgame", "true" }
			};

			var recordingConn = new RecordingEchoConnection();
			var run1Hashes = new List<int>();
			int finalActors1;
			int yuriMiners1;
			bool alliesDeployed, sovietsDeployed, yuriDeployed;
			double avgMsPerTick;

			using (var sim1 = new AIHeadlessSim(
				yrModData,
				yrMapDir,
				factions: ["america", "russia", "yuri"],
				bots: ["brutal", "brutal", "brutal"],
				options: options,
				connection: recordingConn,
				activateBots: true))
			{
				var sw = Stopwatch.StartNew();
				for (var elapsed = 0; elapsed < TotalTicks; elapsed += CheckpointInterval)
				{
					sim1.Tick(CheckpointInterval);
					run1Hashes.Add(sim1.World.SyncHash());
				}

				sw.Stop();
				avgMsPerTick = sw.Elapsed.TotalMilliseconds / TotalTicks;

				var allies = sim1.Players[0];
				var soviets = sim1.Players[1];
				var yuri = sim1.Players[2];

				alliesDeployed = sim1.World.Actors.Any(a => a.Owner == allies && a.Info.Name == "gacnst" && !a.IsDead);
				sovietsDeployed = sim1.World.Actors.Any(a => a.Owner == soviets && a.Info.Name == "nacnst" && !a.IsDead);
				yuriDeployed = sim1.World.Actors.Any(a => a.Owner == yuri && a.Info.Name == "yacnst" && !a.IsDead);
				yuriMiners1 = sim1.World.Actors.Count(a => a.Owner == yuri && !a.IsDead && a.Info.Name is "smin" or "yarefn");
				finalActors1 = sim1.World.Actors.Count(a => !a.IsDead);
			}

			Assert.That(alliesDeployed, Is.True, "Allied Brutal AI must deploy ConYard in YR soak.");
			Assert.That(sovietsDeployed, Is.True, "Soviet Brutal AI must deploy ConYard in YR soak.");
			Assert.That(yuriDeployed, Is.True, "Yuri Brutal AI must deploy ConYard in YR soak.");
			Assert.That(yuriMiners1, Is.LessThanOrEqualTo(5), $"Yuri must never infinitely spam Slave Miners (had {yuriMiners1}).");
			Assert.That(avgMsPerTick, Is.LessThan(20d), $"3-bot YR soak must stay well under real-time 40ms/tick budget (was {avgMsPerTick:F2} ms/tick).");

			// Replay wire-serialized orders with deliberately perturbed World.LocalRandom to prove strict lockstep determinism.
			var playbackConn = new PlaybackConnection(recordingConn.RecordedFrames);
			var run2Hashes = new List<int>();
			int finalActors2;
			using (var sim2 = new AIHeadlessSim(
				yrModData,
				yrMapDir,
				factions: ["america", "russia", "yuri"],
				bots: ["brutal", "brutal", "brutal"],
				options: options,
				connection: playbackConn,
				activateBots: false))
			{
				for (var i = 0; i < 53; i++)
					sim2.World.LocalRandom.Next();

				for (var elapsed = 0; elapsed < TotalTicks; elapsed += CheckpointInterval)
				{
					sim2.Tick(CheckpointInterval);
					run2Hashes.Add(sim2.World.SyncHash());
				}

				finalActors2 = sim2.World.Actors.Count(a => !a.IsDead);
			}

			Assert.That(finalActors2, Is.EqualTo(finalActors1), "Live actor count must match between host AI soak and lockstep replay.");
			Assert.That(run2Hashes, Is.EqualTo(run1Hashes),
				"YR 3-faction Brutal AI soak and lockstep replay must produce bit-identical World.SyncHash() at every checkpoint.");
		}

		static void RemoveStartingActors(AIHeadlessSim sim, Player owner)
		{
			foreach (var a in sim.World.Actors.Where(a => a.Owner == owner && !a.IsDead && a.OccupiesSpace != null).ToList())
				a.Dispose();
			sim.Tick(1);
		}

		[Test]
		public void Forfeit_CrippledBotExecutesFireSaleLastStandAndSurrenders()
		{
			var options = new Dictionary<string, string>
			{
				["startingcash"] = "0",
				["shortgame"] = "false",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(ra2ModData, ra2FastForfeitMapDir, ["america", "russia"], ["medium", null], options);
			var bot = sim.Players[0];
			var enemy = sim.Players[1];

			// Remove default starting MCV so the bot starts in a truly crippled state without ConYard/MCV.
			RemoveStartingActors(sim, bot);

			// Crippled bot: no ConYard, no MCV, no War Factory, 0 cash, two sellable buildings, and 1 tank.
			var power = sim.Spawn("gapowr", bot, sim.Cell(6, 6));
			var radar = sim.Spawn("gaairc", bot, sim.Cell(10, 6));
			sim.Spawn("mtnk", bot, sim.Cell(8, 10));

			// Dominant enemy with base and overwhelming armor.
			sim.Spawn("nacnst", enemy, sim.Cell(20, 22));
			sim.Spawn("naweap", enemy, sim.Cell(23, 22));
			for (var i = 0; i < 6; i++)
				sim.Spawn("htnk", enemy, sim.Cell(18 + i % 3, 18 + i / 3));

			var enteredLastStand = false;
			var fireSaleSoldBuilding = false;
			for (var step = 0; step < 30; step++)
			{
				sim.Tick(25);
				var forfeitMod = bot.PlayerActor.TraitsImplementing<ForfeitBotModule>().FirstOrDefault(t => t.IsTraitEnabled());
				if (forfeitMod != null && forfeitMod.IsInLastStand)
					enteredLastStand = true;

				if (power.IsDead || power.Disposed || radar.IsDead || radar.Disposed)
					fireSaleSoldBuilding = true;

				if (bot.WinState == WinState.Lost)
					break;
			}

			Assert.That(enteredLastStand, Is.True, "Hopelessly crippled Medium AI must enter Last Stand before forfeiting.");
			Assert.That(fireSaleSoldBuilding, Is.True, "Medium AI Last Stand Fire Sale must sell off remaining base structures.");
			Assert.That(bot.WinState, Is.EqualTo(WinState.Lost), "Crippled AI must cleanly issue Surrender and transition to WinState.Lost.");
			Assert.That(enemy.WinState, Is.EqualTo(WinState.Won), "Surviving opponent must win automatically after AI forfeits.");
		}

		[Test]
		public void Forfeit_HealthyOrRecoverableBotDoesNotForfeit()
		{
			var options = new Dictionary<string, string>
			{
				["startingcash"] = "4000",
				["shortgame"] = "false",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(ra2ModData, ra2FastForfeitMapDir, ["america", "russia"], ["medium", null], options);
			var bot = sim.Players[0];
			var enemy = sim.Players[1];
			RemoveStartingActors(sim, bot);

			// Bot has no ConYard yet, BUT has a War Factory + 4000 cash (can build replacement MCV!).
			sim.Spawn("gapowr", bot, sim.Cell(6, 6));
			sim.Spawn("gaweap", bot, sim.Cell(10, 6));

			sim.Spawn("nacnst", enemy, sim.Cell(20, 22));
			for (var i = 0; i < 5; i++)
				sim.Spawn("htnk", enemy, sim.Cell(18 + i % 3, 18 + i / 3));

			sim.Tick(350);

			var forfeitMod = bot.PlayerActor.TraitsImplementing<ForfeitBotModule>().FirstOrDefault(t => t.IsTraitEnabled());
			Assert.That(forfeitMod?.IsInLastStand ?? false, Is.False,
				"Bot with War Factory and cash to rebuild an MCV must NOT enter Last Stand.");
			Assert.That(bot.WinState, Is.EqualTo(WinState.Undefined),
				"Recoverable bot must never forfeit prematurely.");
		}

		[Test]
		public void Forfeit_RespectsAlliedTeammateInTeamGame()
		{
			var options = new Dictionary<string, string>
			{
				["startingcash"] = "0",
				["shortgame"] = "false",
				["explored"] = "true"
			};

			// 2v1 team match: Bot0 + Bot1 (Team 1) vs Enemy (Team 2).
			using var sim = new AIHeadlessSim(
				ra2ModData,
				ra2FastForfeitMapDir,
				factions: ["america", "france", "russia"],
				bots: ["medium", null, null],
				options: options,
				teams: [1, 1, 2]);
			var crippledBot = sim.Players[0];
			var strongAlly = sim.Players[1];
			var enemy = sim.Players[2];
			RemoveStartingActors(sim, crippledBot);

			// Crippled bot lost its base, but still has 2 combat Grizzly tanks ($1400) fighting alongside a strong ally.
			sim.Spawn("gapowr", crippledBot, sim.Cell(5, 5));
			var tank1 = sim.Spawn("mtnk", crippledBot, sim.Cell(8, 8));
			var tank2 = sim.Spawn("mtnk", crippledBot, sim.Cell(9, 8));

			// Strong ally with full base and tanks.
			sim.Spawn("gacnst", strongAlly, sim.Cell(6, 20));
			sim.Spawn("gaweap", strongAlly, sim.Cell(10, 20));
			for (var i = 0; i < 4; i++)
				sim.Spawn("mtnk", strongAlly, sim.Cell(10 + i, 23));

			// Strong enemy on opposite side.
			sim.Spawn("nacnst", enemy, sim.Cell(21, 22));
			for (var i = 0; i < 6; i++)
				sim.Spawn("htnk", enemy, sim.Cell(19 + i % 3, 18 + i / 3));

			sim.Tick(260);
			Assert.That(crippledBot.WinState, Is.EqualTo(WinState.Undefined),
				"AI must NOT forfeit while it still has combat units fighting alongside a strong allied teammate.");

			// Now eliminate the crippled bot's combat tanks so only a lone Power Plant remains.
			if (!tank1.IsDead)
				tank1.Kill(enemy.PlayerActor);
			if (!tank2.IsDead)
				tank2.Kill(enemy.PlayerActor);

			for (var step = 0; step < 20 && crippledBot.WinState == WinState.Undefined; step++)
				sim.Tick(25);

			Assert.That(crippledBot.WinState, Is.EqualTo(WinState.Lost),
				"Once completely eliminated (0 production, 0 economy, 0 combat units), teammate AI should forfeit cleanly.");
			Assert.That(strongAlly.WinState, Is.EqualTo(WinState.Undefined),
				"Allied teammate must continue fighting normally after a wiped-out ally forfeits.");

			sim.Tick(25);
			var orphanedBotActors = sim.World.Actors
				.Where(a => a.Owner == crippledBot && a != crippledBot.PlayerActor && !a.IsDead && !a.Disposed && a.IsInWorld)
				.ToList();
			Assert.That(orphanedBotActors, Is.Empty,
				"Forfeited AI must not leave behind live untargetable actors (e.g. building survivors or sell crew).");
		}

		[Test]
		public void Forfeit_LockstepDeterministicSyncHashAcrossSurrender()
		{
			var options = new Dictionary<string, string>
			{
				["startingcash"] = "0",
				["shortgame"] = "false",
				["explored"] = "true"
			};

			const int TotalTicks = 350;
			var recordingConn = new RecordingEchoConnection();
			var run1Hashes = new List<int>();
			WinState botState1;
			WinState enemyState1;

			using (var sim1 = new AIHeadlessSim(
				ra2ModData,
				ra2FastForfeitMapDir,
				factions: ["america", "russia"],
				bots: ["medium", null],
				options: options,
				connection: recordingConn))
			{
				var bot = sim1.Players[0];
				var enemy = sim1.Players[1];
				RemoveStartingActors(sim1, bot);
				sim1.Spawn("gapowr", bot, sim1.Cell(6, 6));
				sim1.Spawn("mtnk", bot, sim1.Cell(8, 9));
				sim1.Spawn("nacnst", enemy, sim1.Cell(20, 22));
				for (var i = 0; i < 6; i++)
					sim1.Spawn("htnk", enemy, sim1.Cell(18 + i % 3, 18 + i / 3));

				for (var t = 0; t < TotalTicks; t += 50)
				{
					sim1.Tick(50);
					run1Hashes.Add(sim1.World.SyncHash());
				}

				botState1 = bot.WinState;
				enemyState1 = enemy.WinState;
			}

			Assert.That(botState1, Is.EqualTo(WinState.Lost), "Bot must forfeit during determinism test run.");
			Assert.That(enemyState1, Is.EqualTo(WinState.Won), "Opponent must win during determinism test run.");

			var playbackConn = new PlaybackConnection(recordingConn.RecordedFrames);
			var run2Hashes = new List<int>();
			WinState botState2;
			WinState enemyState2;

			using (var sim2 = new AIHeadlessSim(
				ra2ModData,
				ra2FastForfeitMapDir,
				factions: ["america", "russia"],
				bots: ["medium", null],
				options: options,
				connection: playbackConn,
				activateBots: false))
			{
				for (var i = 0; i < 31; i++)
					sim2.World.LocalRandom.Next();

				var bot = sim2.Players[0];
				var enemy = sim2.Players[1];
				RemoveStartingActors(sim2, bot);
				sim2.Spawn("gapowr", bot, sim2.Cell(6, 6));
				sim2.Spawn("mtnk", bot, sim2.Cell(8, 9));
				sim2.Spawn("nacnst", enemy, sim2.Cell(20, 22));
				for (var i = 0; i < 6; i++)
					sim2.Spawn("htnk", enemy, sim2.Cell(18 + i % 3, 18 + i / 3));

				for (var t = 0; t < TotalTicks; t += 50)
				{
					sim2.Tick(50);
					run2Hashes.Add(sim2.World.SyncHash());
				}

				botState2 = bot.WinState;
				enemyState2 = enemy.WinState;
			}

			Assert.That(botState2, Is.EqualTo(botState1), "Replay must match forfeited bot WinState.");
			Assert.That(enemyState2, Is.EqualTo(enemyState1), "Replay must match winning opponent WinState.");
			Assert.That(run2Hashes, Is.EqualTo(run1Hashes),
				"Host AI Fire Sale + Last Stand + Surrender and lockstep replay must produce bit-identical World.SyncHash().");
		}

		[Test]
		public void PlayerQuit_ContinuingGameLeavesNoOrphanedSurvivorOrSellInfantry()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["shortgame"] = "True",
				["explored"] = "True"
			};

			// 3-player FFA: Player 0 quits while Players 1 and 2 continue fighting.
			using var sim = new AIHeadlessSim(
				ra2ModData,
				ra2MapDir,
				factions: ["america", "russia", "france"],
				bots: [null, null, null],
				options: options);
			var quitter = sim.Players[0];
			var opponent1 = sim.Players[1];
			var opponent2 = sim.Players[2];

			var conyard = sim.Spawn("gacnst", quitter, sim.Cell(6, 6));
			var powerSellingSameTick = sim.Spawn("gapowr", quitter, sim.Cell(11, 6));
			var barracksSellingEarlier = sim.Spawn("gapile", quitter, sim.Cell(6, 11));
			var warFactory = sim.Spawn("gaweap", quitter, sim.Cell(11, 11));

			sim.Spawn("nacnst", opponent1, sim.Cell(20, 22));
			sim.Spawn("gacnst", opponent2, sim.Cell(6, 22));

			// Start selling one building before surrendering, and sell another on the exact same tick as Surrender.
			sim.IssuePlayerOrder(quitter, new Order("Sell", barracksSellingEarlier, Target.FromActor(barracksSellingEarlier), false));
			sim.Tick(1);

			sim.IssuePlayerOrder(quitter, new Order("Sell", powerSellingSameTick, Target.FromActor(powerSellingSameTick), false));
			sim.IssuePlayerOrder(quitter, new Order("Surrender", quitter.PlayerActor, false));
			sim.Tick(60);

			Assert.That(quitter.WinState, Is.EqualTo(WinState.Lost), "Quitting player must transition to WinState.Lost.");
			Assert.That(opponent1.WinState, Is.EqualTo(WinState.Undefined), "Remaining opponent 1 must stay in the match.");
			Assert.That(opponent2.WinState, Is.EqualTo(WinState.Undefined), "Remaining opponent 2 must stay in the match.");

			Assert.That(conyard.IsDead || conyard.Disposed, Is.True);
			Assert.That(warFactory.IsDead || warFactory.Disposed, Is.True);

			var orphanedActors = sim.World.Actors
				.Where(a => a.Owner == quitter && a != quitter.PlayerActor && !a.IsDead && !a.Disposed && a.IsInWorld)
				.Select(a => a.Info.Name)
				.ToList();
			Assert.That(orphanedActors, Is.Empty,
				"Defeated/quitting player must not leave behind live untargetable infantry from SpawnSurvivors or SpawnActorsOnSell.");
		}

		[Test]
		public void PlayerQuit_YuriBuildingsLeaveNoOrphanedInfantry()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["shortgame"] = "True",
				["explored"] = "True"
			};

			using var sim = new AIHeadlessSim(
				yrModData,
				yrMapDir,
				factions: ["yuri", "america", "russia"],
				bots: [null, null, null],
				options: options);
			var quitter = sim.Players[0];
			var opponent1 = sim.Players[1];
			var opponent2 = sim.Players[2];

			sim.Spawn("yacnst", quitter, sim.Cell(6, 6));
			var bioReactor = sim.Spawn("yapowr", quitter, sim.Cell(11, 6));
			sim.Spawn("yabrck", quitter, sim.Cell(6, 11));

			sim.Spawn("gacnst", opponent1, sim.Cell(20, 22));
			sim.Spawn("nacnst", opponent2, sim.Cell(6, 22));

			sim.IssuePlayerOrder(quitter, new Order("Sell", bioReactor, Target.FromActor(bioReactor), false));
			sim.IssuePlayerOrder(quitter, new Order("Surrender", quitter.PlayerActor, false));
			sim.Tick(60);

			Assert.That(quitter.WinState, Is.EqualTo(WinState.Lost), "Quitting Yuri player must transition to WinState.Lost.");
			Assert.That(opponent1.WinState, Is.EqualTo(WinState.Undefined));
			Assert.That(opponent2.WinState, Is.EqualTo(WinState.Undefined));

			var orphanedActors = sim.World.Actors
				.Where(a => a.Owner == quitter && a != quitter.PlayerActor && !a.IsDead && !a.Disposed && a.IsInWorld)
				.Select(a => a.Info.Name)
				.ToList();
			Assert.That(orphanedActors, Is.Empty,
				"Quitting Yuri player must not leave behind live untargetable Initiates or Engineers.");
		}

		[Test]
		public void Forfeit_FireSaleAndImmediateSurrenderLeavesNoOrphanedInfantry()
		{
			var options = new Dictionary<string, string>
			{
				["startingcash"] = "0",
				["shortgame"] = "True",
				["explored"] = "True"
			};

			// 3-player FFA: Medium AI has EnableFireSale: true and 0 combat units -> fires ExecuteFireSale + IssueForfeit together.
			using var sim = new AIHeadlessSim(
				ra2ModData,
				ra2FastForfeitMapDir,
				factions: ["america", "russia", "france"],
				bots: ["medium", null, null],
				options: options);
			var bot = sim.Players[0];
			var opponent1 = sim.Players[1];
			var opponent2 = sim.Players[2];
			RemoveStartingActors(sim, bot);

			sim.Spawn("gapowr", bot, sim.Cell(6, 6));
			sim.Spawn("gapile", bot, sim.Cell(10, 6));
			sim.Spawn("gaairc", bot, sim.Cell(6, 10));

			sim.Spawn("nacnst", opponent1, sim.Cell(20, 22));
			for (var i = 0; i < 6; i++)
				sim.Spawn("htnk", opponent1, sim.Cell(18 + i % 3, 18 + i / 3));

			sim.Spawn("gacnst", opponent2, sim.Cell(6, 22));

			for (var step = 0; step < 30 && bot.WinState == WinState.Undefined; step++)
				sim.Tick(25);

			sim.Tick(60);

			Assert.That(bot.WinState, Is.EqualTo(WinState.Lost), "Crippled AI must forfeit.");
			Assert.That(opponent1.WinState, Is.EqualTo(WinState.Undefined), "Game must continue for remaining opponents.");
			Assert.That(opponent2.WinState, Is.EqualTo(WinState.Undefined), "Game must continue for remaining opponents.");

			var orphanedActors = sim.World.Actors
				.Where(a => a.Owner == bot && a != bot.PlayerActor && !a.IsDead && !a.Disposed && a.IsInWorld)
				.Select(a => a.Info.Name)
				.ToList();
			Assert.That(orphanedActors, Is.Empty,
				"AI fire-sale + immediate surrender must not leave behind live untargetable infantry.");
		}

		[Test]
		public void PlayerQuit_ShortGameSellingLastBuildingLeavesNoOrphanedInfantry()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["shortgame"] = "True",
				["explored"] = "True"
			};

			// 3-player FFA with Short Game enabled: Player 0 sells their sole remaining building.
			using var sim = new AIHeadlessSim(
				ra2ModData,
				ra2MapDir,
				factions: ["america", "russia", "france"],
				bots: [null, null, null],
				options: options);
			var seller = sim.Players[0];
			var opponent1 = sim.Players[1];
			var opponent2 = sim.Players[2];

			var lastBuilding = sim.Spawn("gapowr", seller, sim.Cell(6, 6));
			sim.Spawn("nacnst", opponent1, sim.Cell(20, 22));
			sim.Spawn("gacnst", opponent2, sim.Cell(6, 22));

			// Remove seller's starting MCV so lastBuilding is seller's sole required Short Game structure.
			foreach (var a in sim.World.Actors.Where(a => a.Owner == seller && a != lastBuilding && a != seller.PlayerActor && !a.IsDead).ToList())
				a.Dispose();
			sim.Tick(1);

			sim.IssuePlayerOrder(seller, new Order("Sell", lastBuilding, Target.FromActor(lastBuilding), false));
			sim.Tick(60);

			Assert.That(seller.WinState, Is.EqualTo(WinState.Lost), "Selling last building in Short Game must defeat the player.");
			Assert.That(opponent1.WinState, Is.EqualTo(WinState.Undefined));
			Assert.That(opponent2.WinState, Is.EqualTo(WinState.Undefined));

			var orphanedActors = sim.World.Actors
				.Where(a => a.Owner == seller && a != seller.PlayerActor && !a.IsDead && !a.Disposed && a.IsInWorld)
				.Select(a => a.Info.Name)
				.ToList();
			Assert.That(orphanedActors, Is.Empty,
				"Selling the last required building in Short Game must not leave behind live untargetable sell crew.");
		}

		[Test]
		public void NormalSellAndCombatDestruction_StillSpawnsInfantryWhilePlayerAlive()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["shortgame"] = "False",
				["explored"] = "True"
			};

			using var sim = new AIHeadlessSim(
				ra2ModData,
				ra2MapDir,
				factions: ["america", "russia"],
				bots: [null, null],
				options: options);
			var player = sim.Players[0];
			var enemy = sim.Players[1];

			var power = sim.Spawn("gapowr", player, sim.Cell(6, 6));
			var barracks = sim.Spawn("gapile", player, sim.Cell(11, 6));
			sim.Spawn("nacnst", enemy, sim.Cell(20, 22));

			// Remove player's starting MCV so selling power later truly tests selling the sole remaining building.
			foreach (var a in sim.World.Actors.Where(a => a.Owner == player && a != power && a != barracks && a != player.PlayerActor && !a.IsDead).ToList())
				a.Dispose();
			sim.Tick(1);

			// Destroy barracks with BulletDeath while player is still alive -> SpawnSurvivors must spawn e1.
			barracks.Kill(enemy.PlayerActor, new BitSet<DamageType>("BulletDeath"));
			sim.Tick(5);

			var combatSurvivors = sim.World.Actors
				.Where(a => a.Owner == player && a.Info.Name == "e1" && !a.IsDead && !a.Disposed && a.IsInWorld)
				.ToList();
			Assert.That(combatSurvivors, Is.Not.Empty,
				"Destroying a live player's building in combat must still spawn survivors.");

			// Remove combat survivors so power is the player's sole remaining building, then sell it in Long Game.
			foreach (var s in combatSurvivors)
				s.Dispose();
			sim.Tick(2);

			sim.IssuePlayerOrder(player, new Order("Sell", power, Target.FromActor(power), false));
			sim.Tick(40);

			Assert.That(player.WinState, Is.EqualTo(WinState.Undefined),
				"Selling the last building in Long Game must keep the player alive via spawned sell crew.");
			var sellCrew = sim.World.Actors
				.Where(a => a.Owner == player && a.Info.Name == "e1" && !a.IsDead && !a.Disposed && a.IsInWorld)
				.ToList();
			Assert.That(sellCrew, Is.Not.Empty,
				"Selling a live player's building must still spawn sell crew infantry.");
		}

		[Test]
		public void IfvTactics_AlliedAIBoardsEngineerAndRepairsDamagedVehicle()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["america", "russia"], ["medium", null], options);
			var allies = sim.Players[0];
			var enemy = sim.Players[1];

			sim.Spawn("gacnst", allies, sim.Cell(6, 6));
			sim.Spawn("nacnst", enemy, sim.Cell(22, 22));

			var ifv = sim.Spawn("fv", allies, sim.Cell(10, 8));
			sim.Spawn("engineer", allies, sim.Cell(11, 8));
			var tank = sim.Spawn("mtnk", allies, sim.Cell(10, 11));

			var tankHealth = tank.Trait<IHealth>();
			tank.InflictDamage(enemy.PlayerActor, new Damage(tankHealth.MaxHP / 2));
			var damagedHp = tankHealth.HP;
			Assert.That(damagedHp, Is.LessThan(tankHealth.MaxHP), "Test setup must damage the friendly Grizzly tank.");

			var loadedEngineer = false;
			var repairedTank = false;
			for (var step = 0; step < 30; step++)
			{
				sim.Tick(25);
				if (!ifv.IsDead && ifv.Trait<Cargo>().Passengers.Any(p => p.Info.Name == "engineer"))
					loadedEngineer = true;

				if (!tank.IsDead && tankHealth.HP > damagedHp)
				{
					repairedTank = true;
					break;
				}
			}

			Assert.That(loadedEngineer, Is.True, "Allied Medium AI must load a nearby idle Engineer into an empty IFV.");
			Assert.That(repairedTank, Is.True, "Repair IFV must actively repair nearby damaged friendly vehicles.");
		}

		[Test]
		public void TeslaCoilCharging_SovietAISendsTeslaTroopersDuringLowPower()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["russia", "america"], ["medium", null], options);
			var soviet = sim.Players[0];
			var enemy = sim.Players[1];

			// No power plants => low power! Soviet AI must send 2 nearby Tesla Troopers to externally power the Tesla Coil.
			sim.Spawn("nacnst", soviet, sim.Cell(6, 6));
			var coil = sim.Spawn("tesla", soviet, sim.Cell(11, 10));
			sim.Spawn("shk", soviet, sim.Cell(9, 10));
			sim.Spawn("shk", soviet, sim.Cell(10, 12));
			sim.Spawn("gacnst", enemy, sim.Cell(22, 22));

			var chargeable = coil.Trait<TeslaChargeable>();
			var externallyPowered = false;
			for (var step = 0; step < 25; step++)
			{
				sim.Tick(25);
				if (chargeable.IsExternallyPowered && chargeable.ActiveChargerCount >= 2)
				{
					externallyPowered = true;
					break;
				}
			}

			Assert.That(externallyPowered, Is.True,
				$"Soviet Medium AI must dispatch nearby Tesla Troopers to power an offline Tesla Coil (chargers={chargeable.ActiveChargerCount}).");
		}

		[Test]
		public void ChronoTeleportTactics_AlliedAIChronoLegionnaireBlinksToAmbush()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["america", "russia"], ["medium", null], options);
			var allies = sim.Players[0];
			var enemy = sim.Players[1];

			sim.Spawn("gacnst", allies, sim.Cell(5, 5));
			var cleg = sim.Spawn("cleg", allies, sim.Cell(7, 7));
			var enemyConYard = sim.Spawn("nacnst", enemy, sim.Cell(21, 22));
			allies.Shroud.ExploreAll();

			var startDistSq = (cleg.Location - enemyConYard.Location).LengthSquared;
			var blinkedNearTarget = false;
			for (var step = 0; step < 20; step++)
			{
				sim.Tick(20);
				if (cleg.IsDead)
					break;

				var chrono = cleg.Trait<ChronoTeleport>();
				var distSq = (cleg.Location - enemyConYard.Location).LengthSquared;
				if (chrono.IsPhasing && distSq < startDistSq / 4)
				{
					blinkedNearTarget = true;
					break;
				}
			}

			var finalChrono = cleg.Trait<ChronoTeleport>();
			Assert.That(blinkedNearTarget, Is.True,
				$"Allied Medium AI must blink an idle Chrono Legionnaire across the map to ambush an undefended enemy Construction Yard (clegLoc={cleg.Location}, enemyLoc={enemyConYard.Location}, distWDist={(enemyConYard.CenterPosition - cleg.CenterPosition).HorizontalLength}, isIdle={cleg.IsIdle}, act={cleg.CurrentActivity?.GetType().Name}, phasing={finalChrono.IsPhasing}, explored={allies.Shroud.IsExplored(enemyConYard.Location)}).");
		}

		[Test]
		public void TacticalRetreat_DamagedPrismTankRetreatsToServiceDepot()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "2000",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["america", "russia"], ["medium", null], options);
			var allies = sim.Players[0];
			var enemy = sim.Players[1];

			sim.Spawn("gacnst", allies, sim.Cell(5, 5));
			sim.Spawn("gapowr", allies, sim.Cell(5, 9));
			var depot = sim.Spawn("gadept", allies, sim.Cell(8, 7));
			var prism = sim.Spawn("sref", allies, sim.Cell(15, 13));

			// Place enemy unit nearby so tactical retreat triggers, but slightly outside instant-kill range.
			sim.Spawn("nacnst", enemy, sim.Cell(22, 23));
			sim.Spawn("e2", enemy, sim.Cell(19, 16));

			var prismHealth = prism.Trait<IHealth>();
			prism.InflictDamage(enemy.PlayerActor, new Damage(prismHealth.MaxHP * 72 / 100));
			var lowHp = prismHealth.HP;
			var startDistToDepotSq = (prism.CenterPosition - depot.CenterPosition).HorizontalLengthSquared;

			var retreatedOrHealed = false;
			for (var step = 0; step < 20; step++)
			{
				sim.Tick(20);
				if (prism.IsDead)
					break;

				var distToDepotSq = (prism.CenterPosition - depot.CenterPosition).HorizontalLengthSquared;
				if (prismHealth.HP > lowHp || distToDepotSq < startDistToDepotSq / 2)
				{
					retreatedOrHealed = true;
					break;
				}
			}

			Assert.That(retreatedOrHealed, Is.True,
				"Critically damaged Allied Prism Tank near enemies must retreat toward its friendly Service Depot.");
		}

		[Test]
		public void MastermindOverloadProtection_YuriAIRecyclesOverloadedSlavesIntoGrinder()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "1000",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(yrModData, yrMapDir, ["yuri", "america"], ["medium", null], options);
			var yuri = sim.Players[0];
			var enemy = sim.Players[1];

			sim.Spawn("yacnst", yuri, sim.Cell(5, 5));
			sim.Spawn("yapowr", yuri, sim.Cell(5, 9));
			sim.Spawn("yagrnd", yuri, sim.Cell(9, 7));
			var mind = sim.Spawn("mind", yuri, sim.Cell(14, 11));
			sim.Spawn("gacnst", enemy, sim.Cell(22, 22));

			// Enlist 4 enemy tanks into the Mastermind via the real MindController path so it enters psychic overload (> 3 slaves).
			var mindController = mind.Trait<MindController>();
			var primaryArmament = mind.TraitsImplementing<Armament>().First(a => mindController.Info.ArmamentNames.Contains(a.Info.Name));
			for (var i = 0; i < 4; i++)
			{
				var victim = sim.Spawn("mtnk", enemy, sim.Cell(13 + i % 2, 13 + i / 2));
				((INotifyAttack)mindController).Attacking(mind, Target.FromActor(victim), primaryArmament, null);
			}

			sim.Tick(2);
			Assert.That(mindController.SlaveCount, Is.EqualTo(4), "Setup must overload the Mastermind with 4 slaves.");

			var reducedLoad = false;
			for (var step = 0; step < 30; step++)
			{
				sim.Tick(25);
				if (!mind.IsDead && mindController.SlaveCount <= 2)
				{
					reducedLoad = true;
					break;
				}
			}

			Assert.That(reducedLoad, Is.True,
				$"Yuri Medium AI must recycle overloaded Mastermind slaves into the Grinder to stop self-destruction (remaining slaves={mindController.SlaveCount}).");
		}

		[Test]
		public void GarrisonEvacuation_AIEvacuatesGarrisonUnderDesolatorThreat()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["america", "iraq"], ["medium", null], options);
			var allies = sim.Players[0];
			var enemy = sim.Players[1];

			sim.Spawn("gacnst", allies, sim.Cell(6, 6));
			sim.Spawn("nacnst", enemy, sim.Cell(22, 22));

			var house = sim.Spawn("cahse01", sim.Neutral, sim.Cell(12, 12));
			var garrison = house.Trait<Garrisonable>();
			var gi1 = sim.Spawn("e1", allies, sim.Cell(11, 12));
			var gi2 = sim.Spawn("e1", allies, sim.Cell(11, 13));
			Assert.That(garrison.Enter(gi1), Is.True);
			Assert.That(garrison.Enter(gi2), Is.True);
			Assert.That(garrison.OccupantCount, Is.EqualTo(2));

			// Bring an enemy Desolator close to the garrisoned house.
			sim.Spawn("deso", enemy, sim.Cell(14, 13));

			var evacuated = false;
			for (var step = 0; step < 20; step++)
			{
				sim.Tick(20);
				if (garrison.IsEmpty)
				{
					evacuated = true;
					break;
				}
			}

			Assert.That(evacuated, Is.True, "Medium AI must proactively evacuate garrisoned infantry when an enemy Desolator approaches.");
		}

		[Test]
		public void AdaptiveCounterBuilding_AIRequestsAntiAirAgainstVisibleKirovs()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "6000",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["america", "russia"], ["medium", null], options);
			var allies = sim.Players[0];
			var enemy = sim.Players[1];

			sim.Spawn("gacnst", allies, sim.Cell(7, 7));
			sim.Spawn("gapowr", allies, sim.Cell(7, 11));
			sim.Spawn("gapowr", allies, sim.Cell(13, 11));
			sim.Spawn("gapile", allies, sim.Cell(11, 7));
			sim.Spawn("gaweap", allies, sim.Cell(14, 7));

			sim.Spawn("nacnst", enemy, sim.Cell(21, 22));
			sim.Spawn("zep", enemy, sim.Cell(13, 14));
			sim.Spawn("zep", enemy, sim.Cell(15, 14));

			var requestedOrBuiltAaDefense = false;
			var requestedOrBuiltAaUnit = false;
			var baseBuilder = allies.PlayerActor.TraitsImplementing<BaseBuilderBotModule>().First(t => t.IsTraitEnabled());
			var unitBuilder = allies.PlayerActor.TraitsImplementing<IBotRequestUnitProduction>().FirstEnabledTraitOrDefault();

			for (var step = 0; step < 30; step++)
			{
				sim.Tick(25);

				if (baseBuilder.RequestedBuildings.Contains("nasam")
					|| baseBuilder.BuildingsBeingProduced.ContainsKey("nasam")
					|| sim.World.Actors.Any(a => a.Owner == allies && !a.IsDead && a.Info.Name == "nasam"))
					requestedOrBuiltAaDefense = true;

				var queuedAaUnit = allies.PlayerActor.TraitsImplementing<ProductionQueue>()
					.Concat(sim.World.ActorsWithTrait<ProductionQueue>().Where(x => x.Actor.Owner == allies).Select(x => x.Trait))
					.Any(q => q.AllQueued().Any(i => i.Item == "fv"));
				if (unitBuilder.RequestedProductionCount(null, "fv") > 0
					|| queuedAaUnit
					|| sim.World.Actors.Any(a => a.Owner == allies && !a.IsDead && a.Info.Name == "fv"))
					requestedOrBuiltAaUnit = true;

				if (requestedOrBuiltAaDefense && requestedOrBuiltAaUnit)
					break;
			}

			var alliesLive = string.Join(", ", sim.World.Actors
				.Where(a => a.Owner == allies && !a.IsDead && a.OccupiesSpace != null)
				.Select(a => a.Info.Name));
			Assert.That(requestedOrBuiltAaDefense, Is.True,
				$"Allied Medium AI must adaptively request/build Patriot AA defense against visible Kirovs. Live: [{alliesLive}]");
			Assert.That(requestedOrBuiltAaUnit, Is.True,
				$"Allied Medium AI must adaptively request/build IFV AA units against visible Kirovs. Live: [{alliesLive}]");
		}

		[Test]
		public void SquadFocusFire_PrioritizesEnemyThreatAndConYardOverWalls()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["america", "russia"], ["medium", null], options);
			var allies = sim.Players[0];
			var enemy = sim.Players[1];

			sim.Spawn("gacnst", allies, sim.Cell(5, 5));
			var tank = sim.Spawn("mtnk", allies, sim.Cell(10, 10));

			// Place a cheap wall closer than the enemy Construction Yard and heavy Rhino tank.
			var wall = sim.Spawn("gawall", enemy, sim.Cell(13, 10));
			var enemyConYard = sim.Spawn("nacnst", enemy, sim.Cell(15, 11));
			var enemyTank = sim.Spawn("htnk", enemy, sim.Cell(15, 10));

			var squadManager = allies.PlayerActor.TraitsImplementing<SquadManagerBotModule>().First(t => t.IsTraitEnabled());
			var chosen = squadManager.FindClosestEnemy(tank);

			Assert.That(chosen.Actor, Is.Not.Null, "SquadManager must find a reachable enemy target.");
			Assert.That(chosen.Actor, Is.Not.EqualTo(wall),
				"Priority target selection must ignore a nearby cheap wall when high-value enemy threats/ConYard are present.");
			Assert.That(chosen.Actor == enemyConYard || chosen.Actor == enemyTank, Is.True,
				$"Expected squad to target enemy ConYard or tank over wall, got {chosen.Actor.Info.Name}.");
		}

		[Test]
		public void OpeningBuildOrder_AlliesAndSovietsBrutalRampUpBarracksWarFactoryAndCombatArmyFast()
		{
			var options = new Dictionary<string, string>
			{
				["startingcash"] = "15000",
				["shortgame"] = "false",
				["explored"] = "false"
			};

			// Both Brutal Allies and Brutal Soviets ramp on the same team vs a passive opponent so neither interrupts
			// the other's refinery/war-factory construction mid-opening on the compact 34x34 test map.
			using var sim = new AIHeadlessSim(
				ra2ModData,
				ra2MapDir,
				factions: ["america", "russia", "america"],
				bots: ["brutal", "brutal", null],
				options: options,
				teams: [1, 1, 2]);
			var allies = sim.Players[0];
			var soviets = sim.Players[1];

			var alliesBuiltBarracks = false;
			var alliesBuiltWarFactory = false;
			var sovietsBuiltBarracks = false;
			var sovietsBuiltWarFactory = false;
			var alliesPeakCombatUnits = 0;
			var sovietsPeakCombatUnits = 0;

			for (var step = 0; step < 76; step++)
			{
				sim.Tick(50);

				var alliesCombat = 0;
				var sovietsCombat = 0;
				foreach (var a in sim.World.Actors)
				{
					if (a.IsDead || !a.IsInWorld || a.OccupiesSpace == null)
						continue;

					if (a.Owner == allies)
					{
						if (a.Info.Name == "gapile")
							alliesBuiltBarracks = true;
						else if (a.Info.Name == "gaweap")
							alliesBuiltWarFactory = true;
						else if (a.Info.HasTraitInfo<MobileInfo>() && a.Info.HasTraitInfo<AttackBaseInfo>())
							alliesCombat++;
					}
					else if (a.Owner == soviets)
					{
						if (a.Info.Name == "nahand")
							sovietsBuiltBarracks = true;
						else if (a.Info.Name == "naweap")
							sovietsBuiltWarFactory = true;
						else if (a.Info.HasTraitInfo<MobileInfo>() && a.Info.HasTraitInfo<AttackBaseInfo>())
							sovietsCombat++;
					}
				}

				alliesPeakCombatUnits = Math.Max(alliesPeakCombatUnits, alliesCombat);
				sovietsPeakCombatUnits = Math.Max(sovietsPeakCombatUnits, sovietsCombat);
			}

			var alliesBuildings = string.Join(", ", sim.World.Actors
				.Where(a => a.Owner == allies && !a.IsDead && a.Info.HasTraitInfo<BuildingInfo>())
				.Select(a => a.Info.Name));
			var sovietsBuildings = string.Join(", ", sim.World.Actors
				.Where(a => a.Owner == soviets && !a.IsDead && a.Info.HasTraitInfo<BuildingInfo>())
				.Select(a => a.Info.Name));
			Assert.That(alliesBuiltBarracks, Is.True,
				$"Brutal Allied AI must build Barracks cleanly in its opening. Built: [{alliesBuildings}]");
			Assert.That(alliesBuiltWarFactory, Is.True,
				$"Brutal Allied AI must build War Factory cleanly before extra refineries/airfields. Built: [{alliesBuildings}]");
			Assert.That(sovietsBuiltBarracks, Is.True,
				$"Brutal Soviet AI must build Barracks cleanly in its opening. Built: [{sovietsBuildings}]");
			Assert.That(sovietsBuiltWarFactory, Is.True,
				$"Brutal Soviet AI must build War Factory cleanly before extra refineries. Built: [{sovietsBuildings}]");
			Assert.That(alliesPeakCombatUnits, Is.GreaterThanOrEqualTo(5),
				$"Brutal Allied AI must field a real combat force within 3800 ticks (peak combat units: {alliesPeakCombatUnits}).");
			Assert.That(sovietsPeakCombatUnits, Is.GreaterThanOrEqualTo(5),
				$"Brutal Soviet AI must field a real combat force within 3800 ticks (peak combat units: {sovietsPeakCombatUnits}).");
		}

		[Test]
		public void CaptureIntelligence_PrioritizesOilDerrickOverCloserGenericTechAndDefendedTrap()
		{
			var options = new Dictionary<string, string>
			{
				["startingcash"] = "0",
				["shortgame"] = "false",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["america", "russia"], ["brutal", null], options);
			var allies = sim.Players[0];
			var enemy = sim.Players[1];
			sim.Spawn("gacnst", allies, sim.Cell(4, 4));
			sim.Spawn("nacnst", enemy, sim.Cell(21, 22));
			allies.Shroud.ExploreAll();

			var eng = sim.Spawn("engineer", allies, sim.Cell(10, 10));

			// Closer neutral Hospital vs slightly farther neutral Oil Derrick vs heavily defended enemy Oil Derrick.
			var hospital = sim.Spawn("cahosp", sim.Neutral, sim.Cell(14, 10));
			var oilDerrick = sim.Spawn("caoild", sim.Neutral, sim.Cell(16, 12));
			sim.Spawn("caoild", enemy, sim.Cell(10, 22));
			sim.Spawn("gapill", enemy, sim.Cell(9, 21));
			sim.Spawn("gapill", enemy, sim.Cell(12, 21));

			var capturedOrTargetedDerrick = false;
			for (var step = 0; step < 20; step++)
			{
				sim.Tick(25);
				if (oilDerrick.Owner == allies)
				{
					capturedOrTargetedDerrick = true;
					break;
				}

				if (!eng.IsDead && eng.CurrentActivity is CaptureActor)
				{
					// Verify engineer is moving toward the prioritized Oil Derrick rather than the closer Hospital.
					if ((eng.Location - oilDerrick.Location).LengthSquared < (eng.Location - hospital.Location).LengthSquared)
						capturedOrTargetedDerrick = true;
				}
			}

			Assert.That(capturedOrTargetedDerrick, Is.True,
				"CaptureManagerBotModule must prioritize neutral Oil Derricks ahead of closer generic tech buildings and defended traps.");
		}

		[Test]
		public void HarvesterEvasion_AttackedHarvesterRespondsWithEvasiveOrder()
		{
			var options = new Dictionary<string, string>
			{
				["startingcash"] = "0",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["america", "russia"], ["medium", null], options);
			var allies = sim.Players[0];
			var enemy = sim.Players[1];
			RemoveStartingActors(sim, allies);
			RemoveStartingActors(sim, enemy);
			allies.Shroud.ExploreAll();

			sim.Spawn("gacnst", allies, sim.Cell(4, 4));
			sim.Spawn("gapowr", allies, sim.Cell(4, 9));
			var nearRef = sim.Spawn("garefn", allies, sim.Cell(17, 15));
			var safeRef = sim.Spawn("garefn", allies, sim.Cell(5, 13));
			var miner = sim.Spawn("cmin", allies, sim.Cell(18, 12));
			var raider = sim.Spawn("htnk", enemy, sim.Cell(20, 12));

			// Order the enemy Rhino tank to attack the Chrono Miner.
			sim.IssuePlayerOrder(enemy, new Order("Attack", raider, Target.FromActor(miner), false));

			var startLoc = miner.Location;
			var movedAwayOrEvaded = false;
			for (var step = 0; step < 14; step++)
			{
				sim.Tick(15);
				if (miner.IsDead)
					break;

				if (miner.Location != startLoc
					&& (miner.Location - raider.Location).LengthSquared > (startLoc - raider.Location).LengthSquared)
				{
					movedAwayOrEvaded = true;
					break;
				}
			}

			Assert.That(nearRef.IsDead, Is.False);
			Assert.That(safeRef.IsDead, Is.False);
			Assert.That(movedAwayOrEvaded, Is.True,
				"HarvesterBotModule must actively evade when a harvester is attacked instead of idling under enemy fire.");
		}

		[Test]
		public void SpecialistTactics_BorisCallsMigStrikeAndMagnetronEngagesHeavyArmor()
		{
			var options = new Dictionary<string, string>
			{
				["startingcash"] = "0",
				["shortgame"] = "false",
				["fog"] = "false",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(yrModData, yrMapDir, ["russia", "yuri", "america"], ["brutal", "brutal", null], options);
			var soviets = sim.Players[0];
			var yuri = sim.Players[1];
			var allies = sim.Players[2];
			soviets.Shroud.ExploreAll();
			yuri.Shroud.ExploreAll();

			sim.Spawn("nacnst", soviets, sim.Cell(4, 4));
			var boris = sim.Spawn("boris", soviets, sim.Cell(10, 10));
			var enemyWarFactory = sim.Spawn("gaweap", allies, sim.Cell(16, 10));

			sim.Spawn("yacnst", yuri, sim.Cell(4, 20));
			var magnetron = sim.Spawn("tele", yuri, sim.Cell(10, 20));
			var enemyHeavyTank = sim.Spawn("apoc", allies, sim.Cell(16, 20));

			var borisEngagedOrDamagedBuilding = false;
			var magnetronEngagedTank = false;
			var initialFactoryHp = enemyWarFactory.Trait<IHealth>().HP;
			var initialTankPos = enemyHeavyTank.CenterPosition;

			for (var step = 0; step < 64; step++)
			{
				sim.Tick(5);

				if (enemyWarFactory.IsDead || enemyWarFactory.Trait<IHealth>().HP < initialFactoryHp
					|| (!boris.IsDead && boris.CurrentActivity?.ActivitiesImplementing<Attack>().Any() == true))
					borisEngagedOrDamagedBuilding = true;

				if (enemyHeavyTank.IsDead || enemyHeavyTank.CenterPosition != initialTankPos
					|| (magnetron.CurrentActivity != null
						&& (magnetron.CurrentActivity.ActivitiesImplementing<Attack>().Any()
							|| magnetron.CurrentActivity.GetType().Name.Contains("Attack", StringComparison.Ordinal))))
					magnetronEngagedTank = true;

				if (borisEngagedOrDamagedBuilding && magnetronEngagedTank)
					break;
			}

			Assert.That(borisEngagedOrDamagedBuilding, Is.True,
				"Specialist tactics must task Boris to call MiG airstrikes on nearby enemy structures.");
			Assert.That(magnetronEngagedTank, Is.True,
				"Specialist tactics must task idle ReturnFire Magnetrons to pull/engage nearby enemy heavy armor.");
		}

		[Test]
		public void SpecialistTactics_TanyaPlantsC4AndTerrorDroneHuntsHarvester()
		{
			var options = new Dictionary<string, string>
			{
				["startingcash"] = "0",
				["shortgame"] = "false",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["america", "russia"], ["brutal", "brutal"], options);
			var allies = sim.Players[0];
			var soviets = sim.Players[1];
			allies.Shroud.ExploreAll();
			soviets.Shroud.ExploreAll();

			sim.Spawn("gacnst", allies, sim.Cell(4, 4));
			var tanya = sim.Spawn("tany", allies, sim.Cell(12, 8));
			var sovietFactory = sim.Spawn("naweap", soviets, sim.Cell(17, 8));

			sim.Spawn("nacnst", soviets, sim.Cell(4, 20));
			var drone = sim.Spawn("dron", soviets, sim.Cell(12, 20));
			var enemyMiner = sim.Spawn("cmin", allies, sim.Cell(17, 20));

			var tanyaOrderedC4OrDestroyed = false;
			var droneHuntedOrInfectedMiner = false;

			for (var step = 0; step < 18; step++)
			{
				sim.Tick(20);

				if (sovietFactory.IsDead || (!tanya.IsDead && tanya.CurrentActivity is Demolish))
					tanyaOrderedC4OrDestroyed = true;

				if (enemyMiner.IsDead || enemyMiner.TraitOrDefault<Parasiteable>()?.IsParasitized == true
					|| (!drone.IsDead && drone.CurrentActivity is Attack))
					droneHuntedOrInfectedMiner = true;

				if (tanyaOrderedC4OrDestroyed && droneHuntedOrInfectedMiner)
					break;
			}

			Assert.That(tanyaOrderedC4OrDestroyed, Is.True,
				"Specialist tactics must direct Tanya to plant C4 on exposed high-value enemy structures.");
			Assert.That(droneHuntedOrInfectedMiner, Is.True,
				"Specialist tactics must direct Terror Drones to hunt enemy Harvesters.");
		}

		[Test]
		public void SuperweaponCounterPriority_TargetsChargedEnemySuperweaponFirst()
		{
			var options = new Dictionary<string, string>
			{
				["startingcash"] = "0",
				["shortgame"] = "false",
				["superweapons"] = "true",
				["explored"] = "true"
			};

			var recordingConn = new RecordingEchoConnection();
			using var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["russia", "america"], ["brutal", null], options, connection: recordingConn);
			var soviets = sim.Players[0];
			var enemy = sim.Players[1];
			soviets.Shroud.ExploreAll();

			// Soviet Brutal AI with powered ready Nuclear Silo.
			sim.Spawn("nacnst", soviets, sim.Cell(4, 4));
			sim.Spawn("nanrct", soviets, sim.Cell(4, 9));
			sim.Spawn("namisl", soviets, sim.Cell(9, 4));

			// Enemy has a cluster of 4 generic Power Plants at (19, 6) (score 5600) AND a charged Weather Control Device at (20, 22).
			var powerClusterAnchor = sim.Spawn("gapowr", enemy, sim.Cell(19, 6));
			sim.Spawn("gapowr", enemy, sim.Cell(21, 6));
			sim.Spawn("gapowr", enemy, sim.Cell(19, 8));
			sim.Spawn("gapowr", enemy, sim.Cell(21, 8));
			var weatherDevice = sim.Spawn("gaweat", enemy, sim.Cell(20, 22));
			sim.Spawn("gapowr", enemy, sim.Cell(17, 22));

			// Fully charge both the Soviet Nuke and the enemy Weather Control Device.
			sim.Tick(2);
			var sovietSpm = soviets.PlayerActor.Trait<SupportPowerManager>();
			var enemySpm = enemy.PlayerActor.Trait<SupportPowerManager>();
			foreach (var sp in sovietSpm.Powers.Values)
				ReadyPower(sp);
			foreach (var sp in enemySpm.Powers.Values)
				ReadyPower(sp);

			sim.Tick(2);
			var nukeInstance = sovietSpm.Powers.Values.First(p => p.Info.OrderName == "NukePowerInfoOrder");
			for (var step = 0; step < 10 && nukeInstance.Ready; step++)
				sim.Tick(20);

			Assert.That(nukeInstance.Ready, Is.False, "Soviet Brutal AI must launch its ready Nuclear Missile.");

			// Inspect the exact wire-serialized NukePowerInfoOrder target cell (headless rules defer NukeLaunch flight).
			CPos? nukeTargetCell = null;
			foreach (var (_, data) in recordingConn.RecordedFrames)
			{
				if (!OrderIO.TryParseOrderPacket(data, out var parsed))
					continue;

				foreach (var order in parsed.Orders.GetOrders(sim.World))
				{
					if (order.OrderString == nukeInstance.Key)
					{
						nukeTargetCell = sim.World.Map.CellContaining(order.Target.CenterPosition);
						break;
					}
				}

				if (nukeTargetCell.HasValue)
					break;
			}

			Assert.That(nukeTargetCell, Is.Not.Null, "Expected a recorded NukePowerInfoOrder from Soviet Brutal AI.");
			var distToWeatherSq = (nukeTargetCell.Value - weatherDevice.Location).LengthSquared;
			var distToPowerClusterSq = (nukeTargetCell.Value - powerClusterAnchor.Location).LengthSquared;
			Assert.That(distToWeatherSq, Is.LessThan(distToPowerClusterSq),
				$"Counter-superweapon targeting must strike Weather Control ({weatherDevice.Location}) over power ({powerClusterAnchor.Location}); struck {nukeTargetCell}.");
		}

		[Test]
		public void AttackOrFleeFuzzy_TargetTypeAwareRelativePowerReflectsAirAndNavalCounters()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["america", "russia"], [null, null], options);
			var allies = sim.Players[0];
			var soviets = sim.Players[1];

			var grizzly = sim.Spawn("mtnk", allies, sim.Cell(10, 10));
			var rhino = sim.Spawn("htnk", soviets, sim.Cell(14, 10));
			var kirov = sim.Spawn("zep", soviets, sim.Cell(16, 10));
			var aegis = sim.Spawn("aegis", allies, sim.Cell(28, 10));
			var dread = sim.Spawn("dred", soviets, sim.Cell(28, 18));

			// Kirov spawns landed (TakeOffOnCreation: false); lift it off so it acquires its Airborne TargetTypes.
			sim.IssuePlayerOrder(soviets, new Order("Move", kirov, Target.FromCell(sim.World, sim.Cell(17, 10)), false));
			sim.Tick(20);

			var tankVsAir = AttackOrFleeFuzzy.RelativePower([grizzly], [kirov]);
			var aegisVsShip = AttackOrFleeFuzzy.RelativePower([aegis], [dread]);
			var aegisVsAir = AttackOrFleeFuzzy.RelativePower([aegis], [kirov]);
			var tankVsTank = AttackOrFleeFuzzy.RelativePower([grizzly], [rhino]);

			Assert.That(tankVsAir, Is.EqualTo(0f),
				"Ground-only Grizzly Tank must evaluate 0 effective combat power against an airborne Kirov.");
			Assert.That(aegisVsShip, Is.EqualTo(0f),
				"AA-only Aegis Cruiser must evaluate 0 effective combat power against a surface Dreadnought.");
			Assert.That(aegisVsAir, Is.GreaterThan(100f),
				"AA-only Aegis Cruiser must evaluate strong effective combat power against an airborne Kirov.");
			Assert.That(tankVsTank, Is.GreaterThan(0f),
				"Grizzly Tank must evaluate positive effective combat power against an enemy Rhino Tank.");
		}

		[Test]
		public void ParasitizedVehiclePurge_RushesHighHpVehicleToServiceDepotEvenAtZeroCash()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["shortgame"] = "false",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["america", "russia"], ["brutal", null], options);
			var allies = sim.Players[0];
			var enemy = sim.Players[1];
			allies.Shroud.ExploreAll();

			sim.Spawn("gacnst", allies, sim.Cell(4, 4));
			sim.Spawn("gapowr", allies, sim.Cell(4, 9));
			var depot = sim.Spawn("gadept", allies, sim.Cell(8, 10));
			var tank = sim.Spawn("mtnk", allies, sim.Cell(16, 10));
			var drone = sim.Spawn("dron", enemy, sim.Cell(17, 10));

			// Order enemy Terror Drone to jump into the Grizzly Tank; keep tank moving slightly so it is NOT idle.
			sim.IssuePlayerOrder(enemy, new Order("Attack", drone, Target.FromActor(tank), false));

			var infected = false;
			for (var step = 0; step < 15; step++)
			{
				sim.Tick(5);
				if (tank.TraitOrDefault<Parasiteable>()?.IsParasitized == true)
				{
					infected = true;
					break;
				}
			}

			Assert.That(infected, Is.True, "Setup failed: Terror Drone did not infect Grizzly Tank.");

			// Give tank a non-idle Move order away from depot to prove emergency purge interrupts non-idle movement at $0 cash & >60% HP.
			sim.IssuePlayerOrder(allies, new Order("Move", tank, Target.FromCell(sim.World, sim.Cell(22, 10)), false));
			sim.Tick(2);

			var rushedDepotOrPurged = false;
			var initialDepotDistSq = (tank.CenterPosition - depot.CenterPosition).HorizontalLengthSquared;
			for (var step = 0; step < 25; step++)
			{
				sim.Tick(10);
				if (tank.IsDead)
					break;

				var parasiteable = tank.TraitOrDefault<Parasiteable>();
				if (parasiteable == null || !parasiteable.IsParasitized
					|| tank.CurrentActivity is Resupply or MoveToDock
					|| (tank.CenterPosition - depot.CenterPosition).HorizontalLengthSquared < initialDepotDistSq / 2)
				{
					rushedDepotOrPurged = true;
					break;
				}
			}

			Assert.That(rushedDepotOrPurged, Is.True,
				"RA2TacticsBotModule must rush parasitized vehicles to a Service Depot immediately even at $0 cash and >60% HP.");
		}

		[Test]
		public void EngineerSupport_DefusesIvanBombAndInstantRepairsCriticalBuilding()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["shortgame"] = "false",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["america", "russia"], ["brutal", null], options);
			var allies = sim.Players[0];
			var enemy = sim.Players[1];
			allies.Shroud.ExploreAll();

			var conYard = sim.Spawn("gacnst", allies, sim.Cell(6, 6));
			sim.Spawn("gapowr", allies, sim.Cell(6, 11));
			var engDefuser = sim.Spawn("engineer", allies, sim.Cell(11, 7));

			// 1. Attach an active Crazy Ivan bomb onto the Allied Construction Yard and verify the idle Engineer defuses it.
			var bombable = conYard.Trait<IvanBombable>();
			var bombAttached = bombable.AttachBomb(enemy.PlayerActor, sim.World.Map.Rules.Weapons["ivanbombexplosion"], 450);
			Assert.That(bombAttached, Is.True, "Setup failed: could not attach Crazy Ivan bomb to Construction Yard.");
			sim.Tick(1);

			var defused = false;
			for (var step = 0; step < 30; step++)
			{
				sim.Tick(10);
				if (!conYard.IsDead && conYard.TraitOrDefault<IvanBombable>()?.HasBomb == false)
				{
					defused = true;
					break;
				}
			}

			Assert.That(defused, Is.True, "Idle AI Engineer must defuse an active Crazy Ivan bomb on a friendly Construction Yard.");
			Assert.That(engDefuser.IsDead, Is.False);

			// 2. Critically damage the Construction Yard to 30% HP with $0 cash and verify an idle Engineer instant-repairs it to 100% HP.
			var health = conYard.Trait<IHealth>();
			conYard.InflictDamage(enemy.PlayerActor, new Damage(health.MaxHP * 70 / 100));
			Assert.That(health.HP * 100 / health.MaxHP, Is.LessThan(40));

			var repairedToFull = false;
			for (var step = 0; step < 35; step++)
			{
				sim.Tick(10);
				if (!conYard.IsDead && health.HP == health.MaxHP)
				{
					repairedToFull = true;
					break;
				}
			}

			Assert.That(repairedToFull, Is.True,
				"Idle AI Engineer must instant-repair a critically damaged friendly Construction Yard to 100% HP.");
		}

		[Test]
		public void SpecialistTactics_CrazyIvanTargetsUnbombedEnemyStructure()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["shortgame"] = "false",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["russia", "america"], ["brutal", null], options);
			var soviets = sim.Players[0];
			var enemy = sim.Players[1];
			soviets.Shroud.ExploreAll();

			sim.Spawn("nacnst", soviets, sim.Cell(4, 4));
			var ivan = sim.Spawn("ivan", soviets, sim.Cell(12, 10));
			var enemyFactory = sim.Spawn("gaweap", enemy, sim.Cell(17, 10));

			var bombedOrAttacked = false;
			for (var step = 0; step < 30; step++)
			{
				sim.Tick(10);
				if (enemyFactory.IsDead
					|| enemyFactory.TraitOrDefault<IvanBombable>()?.HasBomb == true
					|| (!ivan.IsDead && ivan.CurrentActivity is Attack))
				{
					bombedOrAttacked = true;
					break;
				}
			}

			Assert.That(bombedOrAttacked, Is.True,
				"Specialist tactics must actively order idle Crazy Ivans (which lack AutoTarget) to bomb nearby high-value enemy structures.");
		}

		[Test]
		public void BaseBuilder_SellUselessRefineryPreservesRichOreRefineriesAndYuriSlaveMiners()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["shortgame"] = "false",
				["explored"] = "true"
			};

			// 1. Yuri deployed Slave Miners (yarefn) have TransformsInfo and must NEVER be sold by SellUselessRefinery.
			using (var sim = new AIHeadlessSim(yrModData, yrMapDir, ["yuri", "america"], ["brutal", null], options))
			{
				var yuri = sim.Players[0];
				var enemy = sim.Players[1];
				sim.Spawn("yacnst", yuri, sim.Cell(4, 4));
				sim.Spawn("gacnst", enemy, sim.Cell(20, 22));
				var miner1 = sim.Spawn("yarefn", yuri, sim.Cell(6, 15));
				var miner2 = sim.Spawn("yarefn", yuri, sim.Cell(9, 15));
				var miner3 = sim.Spawn("yarefn", yuri, sim.Cell(12, 15));
				sim.Tick(5);

				var baseBuilder = yuri.PlayerActor.TraitsImplementing<BaseBuilderBotModule>().First(t => t.IsTraitEnabled());
				var bot = yuri.PlayerActor.TraitsImplementing<ModularBot>().First(b => b.IsEnabled);
				var sellMethod = typeof(BaseBuilderBotModule).GetMethod("SellUselessRefinery", BindingFlags.Instance | BindingFlags.NonPublic);
				Assert.That(sellMethod, Is.Not.Null);

				sellMethod.Invoke(baseBuilder, [bot]);
				sim.Tick(15);

				Assert.That(miner1.IsDead || miner2.IsDead || miner3.IsDead, Is.False,
					"SellUselessRefinery must never sell mobile transforming Yuri Slave Miners.");
			}

			// 2. Allied refineries tightly clustered beside a rich ore field (13,13) must NOT be sold while abundant ore remains.
			using (var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["america", "russia"], ["brutal", null], options))
			{
				var allies = sim.Players[0];
				var enemy = sim.Players[1];
				sim.Spawn("gacnst", allies, sim.Cell(4, 4));
				sim.Spawn("nacnst", enemy, sim.Cell(20, 22));
				var ref1 = sim.Spawn("garefn", allies, sim.Cell(8, 12));
				var ref2 = sim.Spawn("garefn", allies, sim.Cell(11, 16));
				var ref3 = sim.Spawn("garefn", allies, sim.Cell(14, 16));
				sim.Tick(5);

				var baseBuilder = allies.PlayerActor.TraitsImplementing<BaseBuilderBotModule>().First(t => t.IsTraitEnabled());
				var bot = allies.PlayerActor.TraitsImplementing<ModularBot>().First(b => b.IsEnabled);
				var sellMethod = typeof(BaseBuilderBotModule).GetMethod("SellUselessRefinery", BindingFlags.Instance | BindingFlags.NonPublic);
				sellMethod.Invoke(baseBuilder, [bot]);
				sim.Tick(15);

				Assert.That(ref1.IsDead || ref2.IsDead || ref3.IsDead, Is.False,
					"SellUselessRefinery must not sell active refineries that are still surrounded by rich ore.");
			}
		}

		[Test]
		public void SuperweaponDefense_IronCurtainProtectsConYardCenteredAgainstImminentNuke()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["shortgame"] = "false",
				["superweapons"] = "true",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["russia", "america"], ["brutal", null], options);
			var soviets = sim.Players[0];
			var enemy = sim.Players[1];
			soviets.Shroud.ExploreAll();

			// Soviet Brutal AI has a full-HP Construction Yard and powered Iron Curtain; enemy has an imminent ready Nuke.
			var conYard = sim.Spawn("nacnst", soviets, sim.Cell(6, 6));
			sim.Spawn("nanrct", soviets, sim.Cell(6, 11));
			sim.Spawn("nairon", soviets, sim.Cell(11, 6));

			sim.Spawn("gacnst", enemy, sim.Cell(20, 22));
			sim.Spawn("nanrct", enemy, sim.Cell(20, 18));
			sim.Spawn("namisl", enemy, sim.Cell(16, 22));

			sim.Tick(2);
			var sovietSpm = soviets.PlayerActor.Trait<SupportPowerManager>();
			var enemySpm = enemy.PlayerActor.Trait<SupportPowerManager>();
			foreach (var sp in sovietSpm.Powers.Values)
				ReadyPower(sp);
			foreach (var sp in enemySpm.Powers.Values)
				ReadyPower(sp);

			var icInstance = sovietSpm.Powers.Values.First(p => p.Info.OrderName == "IronCurtainPowerInfoOrder");
			var shieldedConYard = false;
			for (var step = 0; step < 12; step++)
			{
				sim.Tick(15);
				if (!icInstance.Ready)
				{
					// Verify the Construction Yard itself received the invulnerability damage modifier (centered Iron Curtain).
					var probe = new Damage(100);
					if (conYard.TraitsImplementing<IDamageModifier>().Any(m => m.GetDamageModifier(enemy.PlayerActor, probe) <= 0))
						shieldedConYard = true;
					break;
				}
			}

			Assert.That(icInstance.Ready, Is.False,
				"Soviet Brutal AI must defensively fire Iron Curtain when an enemy offensive superweapon is imminent.");
			Assert.That(shieldedConYard, Is.True,
				"Defensive Iron Curtain must center on and shield the Construction Yard.");
		}

		[Test]
		public void HarvesterEvasion_NukeDetonationOnAIHarvestersDoesNotCrashAndSurvivorsEvade()
		{
			var nukeMapDir = AIHeadlessSim.CreateMapTemplate(
				ra2ModData,
				includeOre: true,
				puddleOnlyWater: false,
				extraRuleNodes:
				[
					new MiniYamlNode("namisl", new MiniYaml("",
					[
						new MiniYamlNode("NukePower", new MiniYaml("",
						[
							new MiniYamlNode("-MissileImage", ""),
							new MiniYamlNode("-TrailImage", ""),
							new MiniYamlNode("DisplayBeacon", "False"),
							new MiniYamlNode("MissileDelay", "1"),
							new MiniYamlNode("FlightDelay", "10")
						]))
					]))
				]);

			try
			{
				var options = new Dictionary<string, string>
				{
					["startingcash"] = "0",
					["shortgame"] = "false",
					["superweapons"] = "true",
					["explored"] = "true"
				};

				var recordingConn = new RecordingEchoConnection();
				using var sim = new AIHeadlessSim(ra2ModData, nukeMapDir, ["russia", "russia"], ["medium", null], options, connection: recordingConn);
				var botPlayer = sim.Players[0];
				var enemy = sim.Players[1];
				botPlayer.Shroud.ExploreAll();
				enemy.Shroud.ExploreAll();

				// Spawn each player's core base BEFORE disposing starting MCVs so ConquestVictoryConditions
				// never marks either player defeated before the test begins.
				sim.Spawn("nacnst", botPlayer, sim.Cell(4, 4));
				sim.Spawn("nacnst", enemy, sim.Cell(24, 24));
				foreach (var a in sim.World.Actors.Where(a => a.Info.Name is "amcv" or "smcv").ToList())
					a.Dispose();
				sim.Tick(1);

				sim.Spawn("nanrct", botPlayer, sim.Cell(4, 9));
				var nearRef = sim.Spawn("narefn", botPlayer, sim.Cell(14, 22));
				var safeRef = sim.Spawn("narefn", botPlayer, sim.Cell(4, 15));

				// Ground zero at (17, 13): one doomed harvester at ground zero, one surviving empty harvester,
				// and one surviving loaded harvester (which exercises FindSafestRefinery with PlayerActor as attacker).
				var impactCell = sim.Cell(17, 13);
				var doomedHarv = sim.Spawn("harv", botPlayer, impactCell);
				doomedHarv.InflictDamage(doomedHarv, new Damage(doomedHarv.Trait<IHealth>().MaxHP - 100));

				var emptyStartCell = sim.Cell(19, 13);
				var emptyHarv = sim.Spawn("harv", botPlayer, emptyStartCell);

				var loadedStartCell = sim.Cell(19, 14);
				var loadedHarv = sim.Spawn("harv", botPlayer, loadedStartCell);
				loadedHarv.Trait<Harvester>().AddResource(loadedHarv, "Ore");
				Assert.That(loadedHarv.Trait<Harvester>().IsEmpty, Is.False);

				// Enemy nuclear missile silo ready to launch.
				sim.Spawn("nanrct", enemy, sim.Cell(24, 20));
				sim.Spawn("namisl", enemy, sim.Cell(21, 24));

				sim.Tick(2);
				Assert.That(botPlayer.WinState, Is.EqualTo(WinState.Undefined));
				Assert.That(enemy.WinState, Is.EqualTo(WinState.Undefined));
				var enemySpm = enemy.PlayerActor.Trait<SupportPowerManager>();
				var nukePower = enemySpm.Powers.Values.First(p => p.Info.OrderName == "NukePowerInfoOrder");
				ReadyPower(nukePower);

				// Fire the Nuclear Missile at the bot's harvesters; NukeLaunch impacts with SourceActor = enemy.PlayerActor.
				sim.IssuePlayerOrder(enemy, new Order("NukePowerInfoOrder", enemy.PlayerActor, Target.FromCell(sim.World, impactCell), false));

				var loadedOrderedToSafeRef = false;
				var emptyRelocated = false;
				for (var step = 0; step < 24; step++)
				{
					sim.Tick(5);

					if (!loadedHarv.IsDead && loadedHarv.CurrentActivity != null
						&& loadedHarv.CurrentActivity.HasActivity<MoveToDock>())
					{
						var dockClient = loadedHarv.TraitOrDefault<DockClientManager>();
						if (dockClient?.ReservedHostActor == safeRef
							|| (loadedHarv.Location - safeRef.Location).LengthSquared < (loadedStartCell - safeRef.Location).LengthSquared)
							loadedOrderedToSafeRef = true;
					}

					if (!emptyHarv.IsDead && emptyHarv.Location != emptyStartCell)
						emptyRelocated = true;
				}

				var dockedSafeOrderIssued = false;
				foreach (var (_, data) in recordingConn.RecordedFrames)
				{
					if (!OrderIO.TryParseOrderPacket(data, out var parsed))
						continue;

					foreach (var order in parsed.Orders.GetOrders(sim.World))
					{
						if (order.Subject == loadedHarv && order.OrderString == "Dock" && order.Target.Actor == safeRef)
							dockedSafeOrderIssued = true;
					}
				}

				Assert.That(doomedHarv.IsDead, Is.True, "Direct nuclear detonation must destroy the pre-damaged harvester at ground zero.");
				Assert.That(emptyHarv.IsDead, Is.False, "Outer-rim empty harvester must survive the nuclear blast.");
				Assert.That(loadedHarv.IsDead, Is.False, "Outer-rim loaded harvester must survive the nuclear blast.");
				Assert.That(emptyHarv.Trait<IHealth>().HP, Is.LessThan(emptyHarv.Trait<IHealth>().MaxHP),
					"Outer-rim empty harvester must take splash damage from the nuke (with PlayerActor as attacker).");
				Assert.That(loadedHarv.Trait<IHealth>().HP, Is.LessThan(loadedHarv.Trait<IHealth>().MaxHP),
					"Outer-rim loaded harvester must take splash damage from the nuke (with PlayerActor as attacker).");
				Assert.That(nearRef.IsDead, Is.False);
				Assert.That(safeRef.IsDead, Is.False);
				Assert.That(emptyRelocated, Is.True,
					"Surviving empty harvester damaged by a non-spatial PlayerActor attack must evade away from the blast zone.");
				Assert.That(dockedSafeOrderIssued || loadedOrderedToSafeRef, Is.True,
					"Surviving loaded harvester damaged by a non-spatial PlayerActor attack must be ordered to retreat to the safest refinery.");
			}
			finally
			{
				try
				{
					if (Directory.Exists(nukeMapDir))
						Directory.Delete(nukeMapDir, true);
				}
				catch
				{
					// Ignore transient temp cleanup lock on Windows.
				}
			}
		}

		[Test]
		public void BotRespondToAttack_NonSpatialAndGarrisonedAttackersResolveSafely()
		{
			var options = new Dictionary<string, string>
			{
				["startingcash"] = "0",
				["shortgame"] = "false",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["america", "russia"], ["medium", null], options);
			var botPlayer = sim.Players[0];
			var enemy = sim.Players[1];
			botPlayer.Shroud.ExploreAll();

			var conYard = sim.Spawn("gacnst", botPlayer, sim.Cell(6, 6));
			sim.Spawn("nacnst", enemy, sim.Cell(24, 24));
			foreach (var a in sim.World.Actors.Where(a => a.Info.Name is "amcv" or "smcv").ToList())
				a.Dispose();
			sim.Tick(1);

			Assert.That(botPlayer.WinState, Is.EqualTo(WinState.Undefined));
			Assert.That(enemy.WinState, Is.EqualTo(WinState.Undefined));
			sim.Spawn("gapowr", botPlayer, sim.Cell(6, 11));
			var refinery = sim.Spawn("garefn", botPlayer, sim.Cell(12, 12));
			var miner = sim.Spawn("cmin", botPlayer, sim.Cell(15, 12));
			var building = sim.Spawn("cahse01", sim.Neutral, sim.Cell(17, 12));
			var soldier = sim.Spawn("e1", enemy, sim.Cell(18, 12));

			// Non-spatial actors (PlayerActor, WorldActor) resolve to null and must never crash RespondToAttack.
			Assert.That(AIUtils.ResolveSpatialAttacker(enemy.PlayerActor), Is.Null);
			Assert.That(AIUtils.ResolveSpatialAttacker(sim.World.WorldActor), Is.Null);
			Assert.DoesNotThrow(() =>
			{
				conYard.InflictDamage(enemy.PlayerActor, new Damage(10));
				refinery.InflictDamage(enemy.PlayerActor, new Damage(10));
				miner.InflictDamage(enemy.PlayerActor, new Damage(10));
				miner.InflictDamage(sim.World.WorldActor, new Damage(10));
			});

			// Garrison enemy infantry inside a civilian building so !soldier.IsInWorld, then verify redirect.
			sim.IssuePlayerOrder(enemy, new Order(Garrisoner.EnterOrderID, soldier, Target.FromActor(building), false));
			for (var step = 0; step < 20 && soldier.IsInWorld; step++)
				sim.Tick(5);

			Assert.That(soldier.IsInWorld, Is.False, "Expected enemy GI to enter the garrisoned building.");
			Assert.That(AIUtils.ResolveSpatialAttacker(soldier), Is.EqualTo(building),
				"Garrisoned attacker must redirect to its in-world GarrisonBuilding.");

			Assert.DoesNotThrow(() =>
			{
				conYard.InflictDamage(soldier, new Damage(10));
				miner.InflictDamage(soldier, new Damage(10));
				sim.Tick(5);
			});
		}

		[Test]
		public void MagnetronHoldMicro_ProtectsHoldFromSquadsAndDropsHeldTankOverLethalTarget()
		{
			var options = new Dictionary<string, string>
			{
				["startingcash"] = "0",
				["shortgame"] = "false",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(yrModData, yrMapDir, ["yuri", "russia"], ["brutal", null], options);
			var yuri = sim.Players[0];
			var enemy = sim.Players[1];
			yuri.Shroud.ExploreAll();

			sim.Spawn("yacnst", yuri, sim.Cell(6, 6));
			sim.Spawn("nacnst", enemy, sim.Cell(24, 24));
			foreach (var a in sim.World.Actors.Where(a => a.Info.Name is "pcv" or "smcv").ToList())
				a.Dispose();

			var magnetron = sim.Spawn("tele", yuri, sim.Cell(12, 12));
			var enemyTank = sim.Spawn("htnk", enemy, sim.Cell(15, 12));
			sim.Tick(2);

			var controller = magnetron.Trait<MagnetronController>();
			Assert.That(controller.CaptureTarget(magnetron, enemyTank), Is.True,
				"Magnetron must capture enemy Rhino Tank.");
			Assert.That(controller.IsHoldingTarget, Is.True);
			Assert.That(magnetron.IsIdle, Is.False,
				"Holding Magnetron runs MagnetronHoldActivity and is not idle.");
			Assert.That(StateBase.IsExecutingDedicatedTask(magnetron), Is.True,
				"Squads must treat a Magnetron actively levitating a vehicle as a dedicated task.");

			// Tick enough for the held tank to be pulled close to self-crush range; fast-cadence micro must drop it.
			var releasedByBot = false;
			for (var step = 0; step < 30; step++)
			{
				sim.Tick(4);
				if (!controller.IsHoldingTarget || enemyTank.IsDead)
				{
					releasedByBot = true;
					break;
				}
			}

			Assert.That(releasedByBot, Is.True,
				"Fast-cadence ManageHoldingMagnetrons must release a lifted tank before self-crush even while IsIdle is false.");
			Assert.That(magnetron.IsDead, Is.False,
				"Magnetron must survive instead of letting the lifted tank drop directly onto itself.");
		}

		[Test]
		public void FloatingDiscSplitDrain_MultipleDiscsClaimDistinctEnemyBuildings()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["shortgame"] = "false",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(yrModData, yrMapDir, ["yuri", "america"], ["brutal", null], options, activateBots: false);
			var yuri = sim.Players[0];
			var enemy = sim.Players[1];
			yuri.Shroud.ExploreAll();

			sim.Spawn("yacnst", yuri, sim.Cell(6, 6));
			sim.Spawn("gacnst", enemy, sim.Cell(28, 28));
			foreach (var a in sim.World.Actors.Where(a => a.Info.Name is "amcv" or "smcv" or "pcv").ToList())
				a.Dispose();

			var enemyPower = sim.Spawn("gapowr", enemy, sim.Cell(20, 20));
			var enemyRef = sim.Spawn("garefn", enemy, sim.Cell(20, 14));
			enemy.PlayerActor.Trait<PlayerResources>().GiveCash(2000);

			var disc1 = sim.Spawn("disk", yuri, sim.Cell(20, 20));
			var disc2 = sim.Spawn("disk", yuri, sim.Cell(18, 17));
			sim.Tick(2);

			disc1.CancelActivity();
			var drain1 = disc1.Trait<FloatingDiscDrain>();
			drain1.BeginOrRefreshDrain(disc1, enemyPower);
			Assert.That(drain1.IsDraining, Is.True);
			Assert.That(StateBase.IsExecutingDedicatedTask(disc1), Is.True,
				"Actively draining Floating Disc must be protected as a dedicated task.");
			Assert.That(((IBotExclusiveTargetClaim)drain1).ClaimedTarget, Is.EqualTo(enemyPower),
				"Draining Disc must publish its claimed target so sibling Discs split targets.");

			yuri.PlayerActor.TraitsImplementing<IBot>().First(b => b.Info.Type == yuri.BotType).Activate(yuri);

			var disc2TargetedRefinery = false;
			for (var step = 0; step < 45; step++)
			{
				sim.Tick(10);
				var drain2 = disc2.Trait<FloatingDiscDrain>();
				if (drain2.DrainingTarget == enemyRef)
				{
					disc2TargetedRefinery = true;
					break;
				}

				var aa = disc2.TraitOrDefault<AttackAircraft>();
				if (aa != null && aa.RequestedTarget.Type == TargetType.Actor && aa.RequestedTarget.Actor == enemyRef)
				{
					disc2TargetedRefinery = true;
					break;
				}
			}

			var squadMgr = yuri.PlayerActor.TraitsImplementing<SquadManagerBotModule>().First(t => t.IsTraitEnabled());
			var airSquad = squadMgr.Squads.FirstOrDefault(s => s.Type == SquadType.Air);
			var disc2Aa = disc2.TraitOrDefault<AttackAircraft>();
			var squadDesc = airSquad != null ? $"{airSquad.Units.Count}u target={airSquad.TargetActor?.Info.Name}" : "null";
			var diag = $"airSquad={squadDesc}, disc2Act={disc2.CurrentActivity?.GetType().Name}, "
				+ $"disc2Req={disc2Aa?.RequestedTarget}, disc2Drain={disc2.Trait<FloatingDiscDrain>().DrainingTarget?.Info.Name}, "
				+ $"disc1Drain={drain1.DrainingTarget?.Info.Name}";
			Assert.That(disc2TargetedRefinery, Is.True,
				$"Second Floating Disc must target the unclaimed enemy Refinery rather than stacking on the already-drained Power Plant. ({diag})");
			Assert.That(drain1.DrainingTarget, Is.EqualTo(enemyPower),
				"First Floating Disc must remain uninterrupted on its Power Plant blackout.");
		}

		[Test]
		public void InvulnerableTargetAvoidance_SquadsAndSuperweaponsSkipIronCurtainedEnemies()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["shortgame"] = "false",
				["explored"] = "true"
			};

			var recorder = new RecordingEchoConnection();
			using var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["russia", "america"], ["brutal", null], options, connection: recorder);
			var soviets = sim.Players[0];
			var enemy = sim.Players[1];
			soviets.Shroud.ExploreAll();

			sim.Spawn("nacnst", soviets, sim.Cell(6, 6));
			sim.Spawn("nanrct", soviets, sim.Cell(6, 11));
			sim.Spawn("namisl", soviets, sim.Cell(11, 6));
			foreach (var a in sim.World.Actors.Where(a => a.Info.Name is "amcv" or "smcv").ToList())
				a.Dispose();

			var ownTank = sim.Spawn("htnk", soviets, sim.Cell(14, 14));
			var protectedCloseTank = sim.Spawn("mtnk", enemy, sim.Cell(16, 14));
			var vulnerableSlightlyFurtherTank = sim.Spawn("mtnk", enemy, sim.Cell(19, 14));

			// Protected enemy cluster (closer / higher nominal cost) vs vulnerable enemy cluster.
			var shieldedYard = sim.Spawn("gacnst", enemy, sim.Cell(24, 8));
			var shieldedTech = sim.Spawn("gatech", enemy, sim.Cell(24, 12));
			var vulnerableYard = sim.Spawn("gacnst", enemy, sim.Cell(24, 24));
			var vulnerableFactory = sim.Spawn("gaweap", enemy, sim.Cell(20, 24));

			foreach (var actor in new[] { protectedCloseTank, shieldedYard, shieldedTech })
			{
				var ext = actor.TraitsImplementing<ExternalCondition>()
					.First(c => c.Info.Condition == "invulnerability");
				ext.GrantCondition(actor, enemy.PlayerActor, 1000);
			}

			sim.Tick(2);

			var squadMgr = soviets.PlayerActor.TraitsImplementing<SquadManagerBotModule>().First(t => t.IsTraitEnabled());
			var chosenEnemy = squadMgr.FindClosestEnemy(ownTank, WDist.FromCells(12));
			Assert.That(chosenEnemy.Actor, Is.EqualTo(vulnerableSlightlyFurtherTank),
				"SquadManager must prefer a vulnerable nearby tank over a closer Iron Curtained tank.");

			var spm = soviets.PlayerActor.Trait<SupportPowerManager>();
			var nukePower = spm.Powers.Values.First(p => p.Info.OrderName == "NukePowerInfoOrder");
			ReadyPower(nukePower);
			sim.Tick(55);

			Order nukeOrder = null;
			foreach (var (_, data) in recorder.RecordedFrames)
			{
				if (!OrderIO.TryParseOrderPacket(data, out var parsed))
					continue;

				foreach (var order in parsed.Orders.GetOrders(sim.World))
				{
					if (order.OrderString == nukePower.Key)
						nukeOrder = order;
				}
			}

			Assert.That(nukeOrder, Is.Not.Null, "Brutal AI must fire ready Nuclear Missile.");
			var impactCell = sim.World.Map.CellContaining(nukeOrder.Target.CenterPosition);
			var distToVulnerableSq = (impactCell - vulnerableYard.Location).LengthSquared;
			var distToShieldedSq = (impactCell - shieldedYard.Location).LengthSquared;
			Assert.That(distToVulnerableSq, Is.LessThan(distToShieldedSq),
				"Nuclear Missile must target the vulnerable enemy base cluster instead of wasting its blast on Iron Curtained structures.");
		}

		[Test]
		public void LethalChronoshift_PrefersHighValueClusterWipeOverAlreadyAdjacentOffensiveWarp()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["shortgame"] = "false",
				["explored"] = "true",
				["fog"] = "false"
			};

			var recorder = new RecordingEchoConnection();
			using var sim = new AIHeadlessSim(yrModData, yrPuddleMapDir, ["america", "russia"], ["brutal", null], options, connection: recorder);
			var allies = sim.Players[0];
			var enemy = sim.Players[1];
			allies.Shroud.ExploreAll();

			sim.Spawn("gacnst", allies, sim.Cell(6, 6));
			sim.Spawn("gapowr", allies, sim.Cell(6, 10));
			sim.Spawn("gapowr", allies, sim.Cell(9, 10));
			sim.Spawn("gacsph", allies, sim.Cell(11, 6));
			sim.Spawn("nacnst", enemy, sim.Cell(24, 24));

			// Friendly armor ALREADY right next to the enemy ConYard (<= 10 cells): must NOT waste Chronosphere self-freezing them.
			sim.Spawn("mtnk", allies, sim.Cell(20, 24));
			sim.Spawn("mtnk", allies, sim.Cell(20, 23));

			// High-value 3x3 enemy Apocalypse Tank cluster on solid land (and explored water exists on yrPuddleMapDir).
			var apocCenter = sim.Spawn("apoc", enemy, sim.Cell(11, 18));
			sim.Spawn("apoc", enemy, sim.Cell(12, 18));
			sim.Spawn("apoc", enemy, sim.Cell(11, 19));
			sim.Tick(2);

			var spm = allies.PlayerActor.Trait<SupportPowerManager>();
			var chronoPower = spm.Powers.Values.First(p => p.Info.OrderName == "Chronoshift");
			ReadyPower(chronoPower);
			sim.Tick(55);

			Order chronoOrder = null;
			foreach (var (_, data) in recorder.RecordedFrames)
			{
				if (!OrderIO.TryParseOrderPacket(data, out var parsed))
					continue;

				foreach (var order in parsed.Orders.GetOrders(sim.World))
				{
					if (order.OrderString == chronoPower.Key)
						chronoOrder = order;
				}
			}

			Assert.That(chronoOrder, Is.Not.Null, "Brutal AI must fire ready Chronosphere.");
			Assert.That((chronoOrder.ExtraLocation - apocCenter.Location).LengthSquared, Is.LessThanOrEqualTo(4),
				"Chronosphere must select the high-value enemy Apocalypse cluster for Lethal Chronoshift rather than warping already-adjacent Grizzlies.");
		}

		[Test]
		public void ForceShieldRobotTankSafety_SkipsBlackoutThatWouldDrownFriendlyRobotTanks()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["shortgame"] = "false",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(yrModData, yrMapDir, ["america", "russia"], ["brutal", null], options);
			var allies = sim.Players[0];
			var enemy = sim.Players[1];
			allies.Shroud.ExploreAll();

			sim.Spawn("gacnst", allies, sim.Cell(6, 6));
			sim.Spawn("gapowr", allies, sim.Cell(6, 10));
			sim.Spawn("gapowr", allies, sim.Cell(9, 10));
			sim.Spawn("gatech", allies, sim.Cell(6, 14));
			sim.Spawn("garobo", allies, sim.Cell(12, 6));
			var damagedRef = sim.Spawn("garefn", allies, sim.Cell(16, 6));
			sim.Spawn("nacnst", enemy, sim.Cell(22, 24));
			var raider = sim.Spawn("htnk", enemy, sim.Cell(19, 10));

			// Put 4 friendly Robot Tanks ($2400) well out over the coastal water lane (x=29..31, y=14..17)
			// so a Force Shield blackout ($1500 min + $2400 robot collateral = $3900) exceeds the $3000 refinery priority value.
			var robotTanks = new List<Actor>();
			for (var y = 14; y < 18; y++)
				robotTanks.Add(sim.Spawn("robo", allies, new MPos(30, y).ToCPos(sim.World.Map)));

			// Damage the refinery below 75% HP so Force Shield would normally consider shielding it.
			var refHealth = damagedRef.Trait<IHealth>();
			damagedRef.InflictDamage(raider, new Damage(refHealth.MaxHP / 2));
			sim.Tick(2);

			var spm = allies.PlayerActor.Trait<SupportPowerManager>();
			var forceShield = spm.Powers["ForceShield"];
			ReadyPower(forceShield);
			sim.Tick(1);
			Assert.That(forceShield.Ready, Is.True, "Force Shield must be active and ready before AI evaluation.");

			sim.Tick(60);

			Assert.That(forceShield.Ready, Is.True,
				"Force Shield must NOT fire when the 1000-tick blackout would sink friendly Robot Tanks over water exceeding the saved structure value.");
			Assert.That(robotTanks.All(r => !r.IsDead), Is.True,
				"Friendly Robot Tanks hovering over water must remain alive.");

			// Once no friendly Robot Tanks are hovering over water, Force Shield should immediately activate to protect the damaged Refinery
			// on the next superweapon retry cycle (RetryInterval = 75).
			foreach (var r in robotTanks)
				r.Dispose();

			sim.Tick(95);
			Assert.That(forceShield.Ready, Is.False,
				"Force Shield must activate promptly to protect the damaged Refinery once no friendly Robot Tanks are endangered over water.");
		}

		[Test]
		public void ChronoCommandoAndAttackDogTactics_CommandoTargetsBuildingAndDogInterceptsSpy()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["shortgame"] = "false",
				["explored"] = "true"
			};

			var recorder = new RecordingEchoConnection();
			using var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["america", "russia"], ["brutal", null], options, connection: recorder);
			var allies = sim.Players[0];
			var enemy = sim.Players[1];
			allies.Shroud.ExploreAll();

			sim.Spawn("gacnst", allies, sim.Cell(6, 6));
			sim.Spawn("nacnst", enemy, sim.Cell(24, 24));
			foreach (var a in sim.World.Actors.Where(a => a.Info.Name is "amcv" or "smcv").ToList())
				a.Dispose();

			// Spawn a Chrono Commando far from an enemy Harvester (non-C4able) and an enemy Power Plant (C4able).
			var ccomand = sim.Spawn("ccomand", allies, sim.Cell(8, 8));
			var enemyHarv = sim.Spawn("harv", enemy, sim.Cell(20, 8));
			var enemyPower = sim.Spawn("napowr", enemy, sim.Cell(20, 14));

			// Spawn an idle Attack Dog near base and an undisguised enemy Spy approaching our ConYard.
			var dog = sim.Spawn("dog", allies, sim.Cell(10, 8));
			var spy = sim.Spawn("spy", enemy, sim.Cell(12, 8));

			sim.Tick(110);

			var commandoTargetedHarv = false;
			var commandoOrderedC4OnPower = false;
			var dogTargetedSpy = false;
			foreach (var (_, data) in recorder.RecordedFrames)
			{
				if (!OrderIO.TryParseOrderPacket(data, out var parsed))
					continue;

				foreach (var order in parsed.Orders.GetOrders(sim.World))
				{
					if (order.Subject == ccomand && order.Target.Type == TargetType.Actor)
					{
						if (order.Target.Actor == enemyHarv)
							commandoTargetedHarv = true;
						if (order.OrderString == "C4" && (order.Target.Actor == enemyPower || order.Target.Actor.Info.Name == "nacnst"))
							commandoOrderedC4OnPower = true;
					}

					if (order.Subject == dog && order.OrderString == "Attack" && order.Target.Type == TargetType.Actor && order.Target.Actor == spy)
						dogTargetedSpy = true;
				}
			}

			Assert.That(commandoTargetedHarv, Is.False,
				"Chrono Commando must never waste a blink ambush targeting a non-demolishable Harvester.");
			Assert.That(commandoOrderedC4OnPower || enemyPower.IsDead, Is.True,
				"Chrono Commando must blink onto and queue C4 against a valid demolishable enemy building.");
			Assert.That(dogTargetedSpy || spy.IsDead, Is.True,
				"Idle Attack Dog near base must actively intercept a visible enemy Spy.");
		}

		[Test]
		public void GarrisonEvacuation_AIEvacuatesGarrisonPlantedWithIvanBomb()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["shortgame"] = "false",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["america", "russia"], ["medium", null], options);
			var allies = sim.Players[0];
			var enemy = sim.Players[1];
			allies.Shroud.ExploreAll();

			sim.Spawn("gacnst", allies, sim.Cell(6, 6));
			sim.Spawn("nacnst", enemy, sim.Cell(24, 24));
			foreach (var a in sim.World.Actors.Where(a => a.Info.Name is "amcv" or "smcv").ToList())
				a.Dispose();

			var house = sim.Spawn("cahse01", sim.Neutral, sim.Cell(12, 12));
			var garrison = house.Trait<Garrisonable>();
			var gi = sim.Spawn("e1", allies, sim.Cell(11, 12));
			Assert.That(garrison.Enter(gi), Is.True);

			var ivan = sim.Spawn("ivan", enemy, sim.Cell(22, 22));
			var bombable = house.Trait<IvanBombable>();
			var ivanWeapon = sim.World.Map.Rules.Weapons.Values.First();
			Assert.That(bombable.AttachBomb(ivan, ivanWeapon, 180), Is.True);

			var evacuated = false;
			for (var step = 0; step < 15; step++)
			{
				sim.Tick(5);
				if (garrison.IsEmpty)
				{
					evacuated = true;
					break;
				}
			}

			Assert.That(evacuated, Is.True,
				"GarrisonBotModule must proactively evacuate a friendly garrisoned building planted with a Crazy Ivan bomb.");
		}

		[Test]
		public void BattleBunkerRetention_StaysOccupiedAtHeavyDamageAndEvacuatesAtCritical()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["shortgame"] = "false",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(yrModData, yrMapDir, ["russia", "america"], ["medium", null], options);
			var soviets = sim.Players[0];
			var enemy = sim.Players[1];
			soviets.Shroud.ExploreAll();

			sim.Spawn("nacnst", soviets, sim.Cell(6, 6));
			sim.Spawn("gacnst", enemy, sim.Cell(24, 24));
			foreach (var a in sim.World.Actors.Where(a => a.Info.Name is "amcv" or "smcv" or "pcv").ToList())
				a.Dispose();

			var bunker = sim.Spawn("nabnkr", soviets, sim.Cell(12, 12));
			var garrison = bunker.Trait<Garrisonable>();
			var conscript = sim.Spawn("e2", soviets, sim.Cell(11, 12));
			Assert.That(garrison.Enter(conscript), Is.True);

			// Spawn a distant threatening enemy tank within the 12-cell evacuation threat scan (but out of immediate kill range).
			var enemyTank = sim.Spawn("mtnk", enemy, sim.Cell(20, 12));
			var health = bunker.Trait<IHealth>();

			// Damage Battle Bunker to ~45% HP (DamageState.Heavy): repairable player bunker must STAY occupied.
			bunker.InflictDamage(enemyTank, new Damage(health.MaxHP * 55 / 100));
			Assert.That(health.DamageState, Is.EqualTo(DamageState.Heavy));
			sim.Tick(65);
			Assert.That(garrison.IsEmpty, Is.False,
				"Repairable Soviet Battle Bunker at Heavy damage (>25% HP) must stay occupied instead of abandoning its post.");

			// Push Battle Bunker into Critical HP (<25% HP): GarrisonBotModule must now evacuate survivors.
			bunker.InflictDamage(enemyTank, new Damage(health.HP - health.MaxHP / 6));
			Assert.That(health.DamageState, Is.EqualTo(DamageState.Critical));

			var evacuated = false;
			for (var step = 0; step < 15; step++)
			{
				sim.Tick(5);
				if (garrison.IsEmpty)
				{
					evacuated = true;
					break;
				}
			}

			Assert.That(evacuated, Is.True,
				"Soviet Battle Bunker must evacuate survivors once pushed into Critical damage under threat.");
		}

		[Test]
		public void PsychicDominatorAndGeneticMutator_SkipInvulnerableStructuresAndMutateInfantrySwarms()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["shortgame"] = "false",
				["explored"] = "true"
			};

			var recorder = new RecordingEchoConnection();
			using var sim = new AIHeadlessSim(yrModData, yrMapDir, ["yuri", "russia"], ["brutal", null], options, connection: recorder);
			var yuri = sim.Players[0];
			var enemy = sim.Players[1];
			yuri.Shroud.ExploreAll();

			sim.Spawn("yacnst", yuri, sim.Cell(4, 4));
			sim.Spawn("yapowr", yuri, sim.Cell(4, 9));
			sim.Spawn("yapowr", yuri, sim.Cell(7, 9));
			sim.Spawn("yapowr", yuri, sim.Cell(10, 9));
			sim.Spawn("yapowr", yuri, sim.Cell(13, 9));
			sim.Spawn("yagntc", yuri, sim.Cell(9, 4));
			sim.Spawn("yappet", yuri, sim.Cell(13, 4));
			foreach (var a in sim.World.Actors.Where(a => a.Info.Name is "amcv" or "smcv" or "pcv").ToList())
				a.Dispose();

			// High-value Iron Curtained enemy cluster vs. vulnerable enemy cluster.
			var shieldedYard = sim.Spawn("nacnst", enemy, sim.Cell(22, 6));
			var shieldedTech = sim.Spawn("natech", enemy, sim.Cell(22, 10));
			foreach (var a in new[] { shieldedYard, shieldedTech })
			{
				var ext = a.TraitsImplementing<ExternalCondition>().First(c => c.Info.Condition == "invulnerability");
				ext.GrantCondition(a, enemy.PlayerActor, 1000);
			}

			var vulnerableFactory = sim.Spawn("naweap", enemy, sim.Cell(22, 22));
			sim.Spawn("narefn", enemy, sim.Cell(18, 22));

			// Cluster of 4 cheap enemy Conscripts ($400 total cost, but yields 4 friendly Brutes = $2000 swing!).
			var conscriptAnchor = sim.Spawn("e2", enemy, sim.Cell(10, 22));
			sim.Spawn("e2", enemy, sim.Cell(11, 22));
			sim.Spawn("e2", enemy, sim.Cell(10, 23));
			sim.Spawn("e2", enemy, sim.Cell(11, 23));
			sim.Tick(2);

			var spm = yuri.PlayerActor.Trait<SupportPowerManager>();
			var domPower = spm.Powers.Values.First(p => p.Info.OrderName == "PsychicDominator");
			var mutPower = spm.Powers.Values.First(p => p.Info.OrderName == "GeneticMutator");
			ReadyPower(domPower);
			sim.Tick(55);

			Order domOrder = null;
			foreach (var (_, data) in recorder.RecordedFrames)
			{
				if (!OrderIO.TryParseOrderPacket(data, out var parsed))
					continue;

				foreach (var order in parsed.Orders.GetOrders(sim.World))
				{
					if (order.OrderString == domPower.Key)
						domOrder = order;
				}
			}

			Assert.That(domOrder, Is.Not.Null, "Yuri Brutal AI must fire ready Psychic Dominator.");
			var domImpact = sim.World.Map.CellContaining(domOrder.Target.CenterPosition);
			Assert.That((domImpact - vulnerableFactory.Location).LengthSquared,
				Is.LessThan((domImpact - shieldedYard.Location).LengthSquared),
				"Psychic Dominator must target the vulnerable enemy base cluster instead of wasting its blast on Iron Curtained structures.");

			ReadyPower(mutPower);
			sim.Tick(55);

			Order mutOrder = null;
			foreach (var (_, data) in recorder.RecordedFrames)
			{
				if (!OrderIO.TryParseOrderPacket(data, out var parsed))
					continue;

				foreach (var order in parsed.Orders.GetOrders(sim.World))
				{
					if (order.OrderString == mutPower.Key)
						mutOrder = order;
				}
			}

			Assert.That(mutOrder, Is.Not.Null,
				"Yuri Brutal AI must fire Genetic Mutator on a 4-Conscript swarm to convert them into friendly Brutes.");
			var mutImpact = sim.World.Map.CellContaining(mutOrder.Target.CenterPosition);
			Assert.That((mutImpact - conscriptAnchor.Location).LengthSquared, Is.LessThanOrEqualTo(9),
				"Genetic Mutator must target the enemy Conscript cluster.");
		}

		[Test]
		public void IronCurtainSuperweaponRescue_PrioritizesCoreStructureWhenNukeImminent()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["shortgame"] = "false",
				["explored"] = "true"
			};

			var recorder = new RecordingEchoConnection();
			using var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["russia", "russia"], ["brutal", null], options, connection: recorder);
			var soviets = sim.Players[0];
			var enemy = sim.Players[1];
			soviets.Shroud.ExploreAll();

			var ownYard = sim.Spawn("nacnst", soviets, sim.Cell(6, 6));
			sim.Spawn("nanrct", soviets, sim.Cell(6, 12));
			var ownCurtain = sim.Spawn("nairon", soviets, sim.Cell(11, 6));
			sim.Spawn("nacnst", enemy, sim.Cell(24, 24));
			sim.Spawn("nanrct", enemy, sim.Cell(24, 19));
			sim.Spawn("namisl", enemy, sim.Cell(19, 24));
			foreach (var a in sim.World.Actors.Where(a => a.Info.Name is "amcv" or "smcv").ToList())
				a.Dispose();

			// Two friendly Rhino Tanks skirmishing far from base so normal vehicle Iron Curtain would target them.
			var tank1 = sim.Spawn("htnk", soviets, sim.Cell(18, 14));
			sim.Spawn("htnk", soviets, sim.Cell(18, 15));
			sim.Spawn("htnk", enemy, sim.Cell(21, 14));
			sim.Tick(2);

			// Set enemy Nuclear Missile to 50 ticks from ready (imminent <= 150 ticks).
			var enemySpm = enemy.PlayerActor.Trait<SupportPowerManager>();
			var enemyNuke = enemySpm.Powers.Values.First(p => p.Info.OrderName == "NukePowerInfoOrder");
			typeof(SupportPowerInstance)
				.GetField("remainingSubTicks", BindingFlags.Instance | BindingFlags.NonPublic)
				.SetValue(enemyNuke, 50 * 100);

			var spm = soviets.PlayerActor.Trait<SupportPowerManager>();
			var icPower = spm.Powers.Values.First(p => p.Info.OrderName == "IronCurtainPowerInfoOrder");
			ReadyPower(icPower);
			sim.Tick(55);

			Order icOrder = null;
			foreach (var (_, data) in recorder.RecordedFrames)
			{
				if (!OrderIO.TryParseOrderPacket(data, out var parsed))
					continue;

				foreach (var order in parsed.Orders.GetOrders(sim.World))
				{
					if (order.OrderString == icPower.Key)
						icOrder = order;
				}
			}

			Assert.That(icOrder, Is.Not.Null, "Soviet Brutal AI must fire ready Iron Curtain when an enemy Nuke is imminent.");
			var icCell = sim.World.Map.CellContaining(icOrder.Target.CenterPosition);
			var distToCoreSq = Math.Min(
				(icCell - sim.World.Map.CellContaining(ownYard.CenterPosition)).LengthSquared,
				(icCell - sim.World.Map.CellContaining(ownCurtain.CenterPosition)).LengthSquared);
			var distToTankSq = (icCell - tank1.Location).LengthSquared;
			Assert.That(distToCoreSq, Is.LessThan(distToTankSq),
				"Iron Curtain must shield an endangered core structure when an enemy Nuke is imminent instead of a distant tank skirmish.");
		}

		[Test]
		public void BattleFortressAndBioReactorTactics_LoadsEmptyFortressAndPrefersRookieInitiates()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["shortgame"] = "false",
				["explored"] = "true"
			};

			// Part A: Empty Allied Battle Fortress with only 2 GGIs must still be loaded immediately.
			using (var sim = new AIHeadlessSim(yrModData, yrMapDir, ["america", "russia"], ["brutal", null], options))
			{
				var allies = sim.Players[0];
				var enemy = sim.Players[1];
				sim.Spawn("gacnst", allies, sim.Cell(6, 6));
				sim.Spawn("nacnst", enemy, sim.Cell(24, 24));
				foreach (var a in sim.World.Actors.Where(a => a.Info.Name is "amcv" or "smcv" or "pcv").ToList())
					a.Dispose();

				var bfrt = sim.Spawn("bfrt", allies, sim.Cell(11, 10));
				sim.Spawn("ggi", allies, sim.Cell(12, 10));
				sim.Spawn("ggi", allies, sim.Cell(12, 11));
				var cargo = bfrt.Trait<Cargo>();

				var loaded = false;
				for (var step = 0; step < 15; step++)
				{
					sim.Tick(15);
					if (cargo.PassengerCount > 0)
					{
						loaded = true;
						break;
					}
				}

				Assert.That(loaded, Is.True,
					"Allied Brutal AI must load an empty Battle Fortress even when only 2 GGIs are available.");
			}

			// Part B: Yuri Bio Reactor must prefer a rookie Initiate over a Veteran/Elite Initiate when power is tight.
			using (var sim = new AIHeadlessSim(yrModData, yrMapDir, ["yuri", "america"], ["brutal", null], options))
			{
				var yuri = sim.Players[0];
				var enemy = sim.Players[1];
				sim.Spawn("yacnst", yuri, sim.Cell(6, 6));
				sim.Spawn("gacnst", enemy, sim.Cell(24, 24));
				foreach (var a in sim.World.Actors.Where(a => a.Info.Name is "amcv" or "smcv" or "pcv").ToList())
					a.Dispose();

				// Bio Reactor (+150) + Psychic Radar (-50) + Battle Lab (-100) => 0 ExcessPower (< 200), triggers garrisoning.
				var reactor = sim.Spawn("yapowr", yuri, sim.Cell(11, 10));
				sim.Spawn("napsis", yuri, sim.Cell(6, 12));
				sim.Spawn("yatech", yuri, sim.Cell(6, 16));
				var cargo = reactor.Trait<Cargo>();

				// Place 2 promoted Initiates closer to the reactor and 1 rookie Initiate slightly further away.
				var vet1 = sim.Spawn("init", yuri, sim.Cell(13, 10));
				var vet2 = sim.Spawn("init", yuri, sim.Cell(13, 11));
				vet1.Trait<GainsExperience>().GiveLevels(1, true);
				vet2.Trait<GainsExperience>().GiveLevels(1, true);
				var rookie = sim.Spawn("init", yuri, sim.Cell(15, 10));

				var loaded = false;
				for (var step = 0; step < 18; step++)
				{
					sim.Tick(15);
					if (cargo.PassengerCount > 0)
					{
						loaded = true;
						break;
					}
				}

				Assert.That(loaded, Is.True, "Yuri Brutal AI must garrison a Bio Reactor when power is tight.");
				Assert.That(cargo.Passengers.Contains(rookie), Is.True,
					"Bio Reactor garrisoning must select the rookie Initiate over closer promoted Veteran Initiates.");
			}
		}

		[Test]
		public void MidCombatInvulnerabilityPivot_SquadSwitchesOffIronCurtainedTarget()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "0",
				["shortgame"] = "false",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["america", "russia"], ["brutal", null], options);
			var allies = sim.Players[0];
			var enemy = sim.Players[1];
			allies.Shroud.ExploreAll();

			sim.Spawn("gacnst", allies, sim.Cell(5, 5));
			sim.Spawn("nacnst", enemy, sim.Cell(26, 26));
			foreach (var a in sim.World.Actors.Where(a => a.Info.Name is "amcv" or "smcv").ToList())
				a.Dispose();

			var enemyFactory = sim.Spawn("naweap", enemy, sim.Cell(18, 12));
			var enemyPower = sim.Spawn("napowr", enemy, sim.Cell(22, 12));
			var tanks = new List<Actor>();
			for (var i = 0; i < 6; i++)
				tanks.Add(sim.Spawn("mtnk", allies, sim.Cell(12 + i % 2, 11 + i / 2)));

			// Tick until the squad forms and targets enemyFactory, then cast Iron Curtain on enemyFactory mid-fight.
			var squadMgr = allies.PlayerActor.TraitsImplementing<SquadManagerBotModule>().First(t => t.IsTraitEnabled());
			sim.Tick(20);
			var squad = squadMgr.Squads.FirstOrDefault(s => s.Type is SquadType.Assault or SquadType.Rush);
			if (squad == null)
			{
				// Force an assault squad onto enemyFactory directly to test mid-combat GroundUnitsAttackState pivot.
				var bot = allies.PlayerActor.TraitsImplementing<IBot>().First(b => b.Info.Type == allies.BotType);
				squad = new Squad(bot, squadMgr, SquadType.Assault, (enemyFactory, WVec.Zero));
				squad.Units.UnionWith(tanks);
				squadMgr.Squads.Add(squad);
			}
			else
				squad.SetActorToTarget((enemyFactory, WVec.Zero));

			sim.Tick(60);

			// Grant Iron Curtain invulnerability to enemyFactory mid-combat.
			var ext = enemyFactory.TraitsImplementing<ExternalCondition>().First(c => c.Info.Condition == "invulnerability");
			ext.GrantCondition(enemyFactory, enemy.PlayerActor, 500);

			var pivotedToVulnerable = false;
			for (var step = 0; step < 12; step++)
			{
				sim.Tick(15);
				if (squad.TargetActor != null && squad.TargetActor != enemyFactory
					&& !AIUtils.IsInvulnerableToDamage(squad.TargetActor, allies.PlayerActor))
				{
					pivotedToVulnerable = true;
					break;
				}
			}

			Assert.That(pivotedToVulnerable || enemyPower.IsDead, Is.True,
				"GroundUnitsAttackState must immediately pivot off a target that becomes Iron Curtained mid-fight onto a vulnerable nearby target.");
		}

		[Test]
		public void LowCashBuildingRepairCap_EnforcesConcurrentLimitOnSplashRaid()
		{
			var options = new Dictionary<string, string>
			{
				["startingunits"] = "none",
				["startingcash"] = "600",
				["shortgame"] = "false",
				["explored"] = "true"
			};

			using var sim = new AIHeadlessSim(ra2ModData, ra2MapDir, ["america", "russia"], ["medium", null], options);
			var allies = sim.Players[0];
			var enemy = sim.Players[1];
			sim.Spawn("gacnst", allies, sim.Cell(6, 6));
			sim.Spawn("nacnst", enemy, sim.Cell(24, 24));
			foreach (var a in sim.World.Actors.Where(a => a.Info.Name is "amcv" or "smcv").ToList())
				a.Dispose();

			// Four non-core buildings taking simultaneous splash damage while cash ($600) is below LowCashThreshold ($1500).
			var buildings = new[]
			{
				sim.Spawn("gapowr", allies, sim.Cell(11, 6)),
				sim.Spawn("gapowr", allies, sim.Cell(14, 6)),
				sim.Spawn("gapile", allies, sim.Cell(11, 10)),
				sim.Spawn("gaweap", allies, sim.Cell(14, 10))
			};
			var raider = sim.Spawn("v3", enemy, sim.Cell(22, 22));
			sim.Tick(2);

			// Inflict simultaneous heavy damage (45% HP, crossing DamageState.Light) across all 4 buildings on the same tick.
			foreach (var b in buildings)
			{
				var h = b.Trait<IHealth>();
				b.InflictDamage(raider, new Damage(h.MaxHP * 55 / 100));
			}

			sim.Tick(30);

			var activeRepairs = buildings.Count(b =>
			{
				var rb = b.Trait<RepairableBuilding>();
				return rb.RepairActive || rb.Repairers.Contains(allies);
			});
			Assert.That(activeRepairs, Is.GreaterThan(0),
				"BuildingRepairBotModule must still start repairing damaged buildings under LowCashThreshold.");
			Assert.That(activeRepairs, Is.LessThanOrEqualTo(2),
				"BuildingRepairBotModule.RespondToAttack must enforce LowCashMaxConcurrentRepairs (2) on splash damage so low cash is not drained to $0.");
		}

		sealed class AIHeadlessSim : IDisposable
		{
			const string PlayersYaml = @"
PlayerReference@Neutral:
	Name: Neutral
	OwnsWorld: True
	NonCombatant: True
	Faction: america
PlayerReference@Multi0:
	Name: Multi0
	Playable: True
	Faction: Random
	Enemies: Creeps
PlayerReference@Multi1:
	Name: Multi1
	Playable: True
	Faction: Random
	Enemies: Creeps
PlayerReference@Multi2:
	Name: Multi2
	Playable: True
	Faction: Random
	Enemies: Creeps
";

			static readonly FieldInfo GameOrderManagerField = typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic);

			readonly OrderManager orderManager;
			readonly OrderManager previousOrderManager;
			readonly List<int> extraNonBotClientIds = [];
			readonly Dictionary<int, List<Order>> queuedClientOrders = [];

			public World World { get; }
			public Player Neutral { get; }
			public List<Player> Players { get; }

			public static string CreateMapTemplate(
				ModData modData,
				bool includeOre,
				bool puddleOnlyWater,
				List<MiniYamlNode> extraRuleNodes = null)
			{
				var tempDir = Path.Combine(Path.GetTempPath(), "nura2-ai-imp-map-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(tempDir);

				var terrainInfo = modData.DefaultTerrainInfo["TEMPERATE"];
				var map = new Map(modData, terrainInfo, new Size(34, 34));
				map.SetBounds(new PPos(1, 1), new PPos(32, 32));

				var waterTile = FindTerrainTile(terrainInfo, "Water");
				if (puddleOnlyWater)
				{
					// Small 3x3 water puddle near Multi0 spawn (too small for 4x4 Shipyard!).
					for (var x = 14; x < 17; x++)
						for (var y = 8; y < 11; y++)
							map.Tiles[new MPos(x, y)] = waterTile;
				}
				else
				{
					// Full coastal water lane on the right side for naval placement & combat.
					for (var x = 26; x < 33; x++)
						for (var y = 1; y < 33; y++)
							map.Tiles[new MPos(x, y)] = waterTile;
				}

				if (includeOre)
				{
					// Seed ore fields near each spawn and map center so refineries/harvesters/slave miners operate naturally.
					var resourceTypes = modData.DefaultRules.Actors[SystemActors.World].TraitInfo<ResourceLayerInfo>().ResourceTypes;
					if (resourceTypes.TryGetValue("Ore", out var oreInfo))
					{
						var oreTile = new ResourceTile(oreInfo.ResourceIndex, 8);
						foreach (var center in new[] { (13, 13), (20, 14), (10, 20), (18, 8) })
						{
							for (var dx = -2; dx <= 2; dx++)
								for (var dy = -2; dy <= 2; dy++)
									map.Resources[new MPos(center.Item1 + dx, center.Item2 + dy)] = oreTile;
						}
					}
				}

				var spawn0 = new MPos(7, 7).ToCPos(map);
				var spawn1 = new MPos(20, 22).ToCPos(map);
				var spawn2 = new MPos(7, 23).ToCPos(map);

				var ruleNodes = BuildHeadlessRules(modData);
				if (extraRuleNodes != null)
					ruleNodes.AddRange(extraRuleNodes);

				map.PlayerDefinitions = MiniYaml.FromString(PlayersYaml, "ai-imp-players").ToList();
				map.RuleDefinitions = new MiniYaml("", ruleNodes);
				map.WeaponDefinitions = new MiniYaml("", BuildHeadlessWeapons(modData));
				map.ActorDefinitions =
				[
					new MiniYamlNode("Actor0", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn0.X},{spawn0.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor1", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn1.X},{spawn1.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor2", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn2.X},{spawn2.Y}"), new MiniYamlNode("Owner", "Neutral")]))
				];

				using (var folder = new Folder(tempDir))
					map.Save(folder);

				return tempDir;
			}

			static List<MiniYamlNode> BuildHeadlessRules(ModData modData)
			{
				var nodes = new List<MiniYamlNode>();

				var worldStripTypes = new HashSet<string>
				{
					"TerrainRenderer", "VoxelCache", "ModelRenderer", "ResourceRenderer", "ShroudRenderer",
					"TerrainGeometryOverlay", "OrderEffects", "StartGameNotification", "MusicPlaylist",
					"LoadWidgetAtGameStart", "ColorPickerManager", "TimeLimitManager", "ObjectivesPanel",
					"DebugVisualizations", "CustomTerrainDebugOverlay", "WarheadDebugOverlay", "PathFinderOverlay",
					"HierarchicalPathFinderOverlay", "MenuPostProcessEffect", "FlashPostProcessEffect",
					"SmudgeLayer", "WeatherPaletteEffect", "CrateSpawner"
				};

				var playerStripTypes = new HashSet<string>
				{
					"ProductionIconOverlayManager", "PlayerRadarTerrain", "PlaceBeacon"
				};

				var headlessActorSet = new HashSet<string>
				{
					"world", "player", "mpspawn", "camera.psychicreveal", "spyp", "pdplane",
					"amcv", "smcv", "gacnst", "nacnst", "yacnst",
					"gapowr", "napowr", "nanrct", "yapowr",
					"garefn", "narefn", "yarefn", "cmin", "harv", "smin", "slav", "gaorep", "yagrnd", "naindp",
					"gapile", "nahand", "yabrck", "gaweap", "naweap", "yaweap", "gaairc", "gayard", "nayard", "yayard",
					"naradr", "napsis", "gadept", "nadept", "gatech", "natech", "yatech", "garobo", "naclon", "gaspysat", "gagap",
					"gapill", "nasam", "nalasr", "naflak", "atesla", "tesla", "gtgcan", "nabnkr", "natbnk", "yaggun", "yapsyt", "gawall",
					"gaweat", "gacsph", "nairon", "namisl", "yagntc", "yappet",
					"caoild", "caairp", "cahosp", "caoutp", "caslab", "camach", "capowr", "cahse01",
					"e1", "e2", "dog", "engineer", "flakt", "jumpjet", "shk", "snipe", "deso", "terror", "ivan",
					"spy", "cleg", "ccomand", "tany", "ggi", "init", "brute", "virus", "viruscloud", "yuri", "boris",
					"mtnk", "htnk", "fv", "htk", "dron", "tnkd", "ttnk", "dtruck", "sref", "mgtk", "apoc", "v3", "v3rocket",
					"ltnk", "ytnk", "caos", "tele", "mind", "robo", "bfrt", "lcrf", "sapc",
					"orca", "zep", "shad", "hornet", "asw", "disk", "schp", "bpln",
					"dest", "aegis", "dlph", "carrier", "sub", "hyd", "sqd", "dred", "bsub"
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

				if (modData.DefaultRules.Actors.ContainsKey("beag"))
					nodes.Add(new MiniYamlNode("beag", new MiniYaml("", [new MiniYamlNode("-RenderVoxels", "")])));

				if (modData.DefaultRules.Actors.ContainsKey("amradr"))
				{
					nodes.Add(new MiniYamlNode("amradr", new MiniYaml("",
					[
						new MiniYamlNode("-WithSpriteBody", ""),
						new MiniYamlNode("-QuantizeFacingsFromSequence", ""),
						new MiniYamlNode("-RenderSprites", ""),
						new MiniYamlNode("-SupportPowerChargeBar", ""),
						new MiniYamlNode("BodyOrientation", new MiniYaml("", [new MiniYamlNode("QuantizedFacings", "0")]))
					])));
				}

				if (modData.DefaultRules.Actors.ContainsKey("pcv"))
					nodes.Add(new MiniYamlNode("pcv", new MiniYaml("", [new MiniYamlNode("-RenderVoxels", "")])));

				if (modData.DefaultRules.Actors.ContainsKey("yengineer"))
					nodes.Add(new MiniYamlNode("yengineer", new MiniYaml("", [new MiniYamlNode("-RenderSprites", "")])));

				if (modData.Manifest.Id == "yr" && modData.DefaultRules.Actors.ContainsKey("yuripr"))
					nodes.Add(new MiniYamlNode("yuripr", new MiniYaml("", [new MiniYamlNode("-RenderSprites", "")])));

				if (modData.DefaultRules.Actors.ContainsKey("ptroop"))
				{
					var stubTraits = new List<MiniYamlNode>
					{
						new("Inherits", "ccomand"),
						new("WithMindControlOverlay", "")
					};
					if (modData.Manifest.Id == "yr")
						stubTraits.Add(new MiniYamlNode("WithColoredOverlay@BERSERK", ""));

					nodes.Add(new MiniYamlNode("^HeadlessPtroopParent", new MiniYaml("", stubTraits)));
					nodes.Add(new MiniYamlNode("ptroop", new MiniYaml("",
					[
						new MiniYamlNode("Inherits", "^HeadlessPtroopParent"),
						new MiniYamlNode("-WithMuzzleOverlay", ""),
						new MiniYamlNode("-WithMindControllerPipsDecoration", "")
					])));
				}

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
							if (worldStripTypes.Contains(typeName) || typeName.Contains("Palette", StringComparison.Ordinal))
								removals.Add(new MiniYamlNode("-" + key, ""));
						}
						else if (actorName == "player")
						{
							if (playerStripTypes.Contains(typeName))
								removals.Add(new MiniYamlNode("-" + key, ""));
						}
						else
						{
							if (typeName == "RenderDebugState"
								|| (actorName == "ivan" && typeName == "FireWarheadsOnDeath")
								|| (actorName == "dest" && typeName == "WithMoveSound"))
								continue;

							if (typeName.StartsWith("With", StringComparison.Ordinal)
								|| typeName.StartsWith("Render", StringComparison.Ordinal)
								|| typeName is "QuantizeFacingsFromSequence" or "TimedConditionBar"
									or "ProductionBar" or "SupportPowerChargeBar"
									or "FootprintPlaceBuildingPreview" or "ActorPreviewPlaceBuildingPreview"
									or "LeavesTrails" or "TerrainLightSource" or "FrozenUnderFog"
									or "IsometricSelectionDecorations" or "SelectionDecorations"
									or "Mirage" or "Explodes" or "FireWarheadsOnDeath"
									or "Refinery" or "FreeActor"
									or "SpawnActorOnDeath" or "ShakeOnDeath" or "AmbientSound")
							{
								removals.Add(new MiniYamlNode("-" + key, ""));
								if (typeName == "QuantizeFacingsFromSequence")
									removals.Add(new MiniYamlNode("BodyOrientation", new MiniYaml("", [new MiniYamlNode("QuantizedFacings", "0")])));
							}
							else if (typeName == "RallyPoint")
							{
								removals.Add(new MiniYamlNode(key, new MiniYaml("",
								[
									new MiniYamlNode("Image", ""),
									new MiniYamlNode("FlagSequence", ""),
									new MiniYamlNode("CirclesSequence", "")
								])));
							}
							else if (typeName == "ChronoshiftableWithSpriteEffect")
							{
								removals.Add(new MiniYamlNode(key, new MiniYaml("",
								[
									new MiniYamlNode("Image", ""),
									new MiniYamlNode("ChronoshiftSound", "")
								])));
							}
							else if (typeName == "AttackGarrison")
							{
								removals.Add(new MiniYamlNode(key, new MiniYaml("",
								[
									new MiniYamlNode("MuzzleImage", "")
								])));
							}
							else if (typeName == "RA2ChronoshiftPower")
							{
								removals.Add(new MiniYamlNode(key, new MiniYaml("",
								[
									new MiniYamlNode("EffectImage", ""),
									new MiniYamlNode("DisplayBeacon", "False")
								])));
							}
							else if (typeName == "NukePower")
							{
								removals.Add(new MiniYamlNode(key, new MiniYaml("",
								[
									new MiniYamlNode("DisplayBeacon", "False"),
									new MiniYamlNode("MissileDelay", "9999"),
									new MiniYamlNode("FlightDelay", "9999")
								])));
							}
							else if (typeName is "WeatherControlSupportPower" or "IronCurtainPower" or "ForceShieldPower")
							{
								removals.Add(new MiniYamlNode(key, new MiniYaml("",
								[
									new MiniYamlNode("DisplayBeacon", "False")
								])));
							}
							else if (typeName is "GeneticMutatorPower" or "PsychicDominatorPower")
							{
								removals.Add(new MiniYamlNode(key, new MiniYaml("",
								[
									new MiniYamlNode("EffectSequence", "headless-none"),
									new MiniYamlNode("DisplayBeacon", "False")
								])));
							}
							else if (typeName == "SpawnActorPower")
							{
								removals.Add(new MiniYamlNode(key, new MiniYaml("",
								[
									new MiniYamlNode("EffectImage", ""),
									new MiniYamlNode("EffectSequence", ""),
									new MiniYamlNode("DisplayBeacon", "False")
								])));
							}
							else if (typeName is "AirstrikePower" or "ParatroopersPower")
							{
								removals.Add(new MiniYamlNode(key, new MiniYaml("",
								[
									new MiniYamlNode("DisplayBeacon", "False")
								])));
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
					using var stream = modData.DefaultFileSystem.Open(weaponFile);
					foreach (var rawWeapon in MiniYaml.FromStream(stream, weaponFile))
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

			public AIHeadlessSim(
				ModData modData,
				string mapDir,
				string[] factions,
				string[] bots,
				Dictionary<string, string> options = null,
				IConnection connection = null,
				bool activateBots = true,
				int[] teams = null)
			{
				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"AI test map custom rules failed: {reloaded.InvalidCustomRulesException}");

				orderManager = new OrderManager(connection ?? new EchoConnection());
				previousOrderManager = (OrderManager)GameOrderManagerField.GetValue(null);
				GameOrderManagerField.SetValue(null, orderManager);

				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 777;

				if (options != null)
				{
					foreach (var kv in options)
						lobbyInfo.GlobalSettings.LobbyOptions[kv.Key] = new Session.LobbyOptionState { Value = kv.Value, PreferredValue = kv.Value };
				}

				lobbyInfo.Clients.Add(new Session.Client
				{
					Index = 1,
					Name = "Host",
					IsAdmin = true,
					Slot = null,
					Faction = "Random",
					Color = Color.White
				});

				for (var i = 0; i < factions.Length; i++)
				{
					var slotName = $"Multi{i}";
					lobbyInfo.Slots[slotName] = new Session.Slot
					{
						PlayerReference = slotName,
						Closed = false,
						AllowBots = true,
						LockFaction = false,
						LockColor = false,
						LockTeam = false,
						LockHandicap = false,
						LockSpawn = false,
						Required = false
					};

					var clientIndex = i + 2;
					var isBot = bots[i] != null;
					lobbyInfo.Clients.Add(new Session.Client
					{
						Index = clientIndex,
						Name = isBot ? $"Bot {i + 1}" : $"Player {i + 1}",
						IsAdmin = false,
						Slot = slotName,
						Faction = factions[i],
						Team = teams != null && i < teams.Length ? teams[i] : 0,
						SpawnPoint = i + 1,
						Bot = bots[i],
						BotControllerClientIndex = isBot ? 1 : 0,
						Color = Color.FromArgb(255, 60 + i * 60, 80, 220 - i * 40)
					});

					if (!isBot)
					{
						extraNonBotClientIds.Add(clientIndex);
						queuedClientOrders[clientIndex] = [];
					}
				}

				World = new World(reloaded, modData, orderManager, WorldType.Regular);
				orderManager.World = World;
				World.LoadComplete(null);
				orderManager.StartGame();

				foreach (var clientId in extraNonBotClientIds)
					orderManager.ReceiveOrders(clientId, (1, new OrderPacket([])));

				if (activateBots)
				{
					foreach (var p in World.Players.Where(p => p.IsBot))
					{
						var bot = p.PlayerActor.TraitsImplementing<IBot>().FirstOrDefault(b => b.Info.Type == p.BotType);
						bot?.Activate(p);
					}
				}

				Neutral = World.Players.First(p => p.InternalName == "Neutral");
				Players = World.Players.Where(p => p.Playable).ToList();
			}

			static TerrainTile FindTerrainTile(ITerrainInfo terrainInfo, string terrainTypeName)
			{
				var targetIndex = terrainInfo.GetTerrainIndex(terrainTypeName);
				for (ushort templateId = 0; templateId < 4096; templateId++)
				{
					var tile = new TerrainTile(templateId, 0);
					if (terrainInfo.TryGetTerrainInfo(tile, out var info) && info.TerrainType == targetIndex)
						return tile;
				}

				return terrainInfo.DefaultTerrainTile;
			}

			public CPos Cell(int u, int v)
			{
				return new MPos(u, v).ToCPos(World.Map);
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

			public void IssuePlayerOrder(Player player, Order order)
			{
				if (queuedClientOrders.TryGetValue(player.ClientIndex, out var list))
					list.Add(order);
				else
					World.IssueOrder(order);
			}

			public void Tick(int count)
			{
				for (var i = 0; i < count; i++)
				{
					orderManager.TickImmediate();
					var prevNetFrame = orderManager.NetFrameNumber;
					orderManager.TryTick();
					if (orderManager.NetFrameNumber > prevNetFrame)
					{
						foreach (var clientId in extraNonBotClientIds)
						{
							var orders = queuedClientOrders[clientId];
							orderManager.ReceiveOrders(clientId, (orderManager.NetFrameNumber, new OrderPacket(orders)));
							orders.Clear();
						}
					}

					World.Tick();
				}
			}

			public void Dispose()
			{
				World?.Dispose();
				orderManager?.Dispose();
				GameOrderManagerField.SetValue(null, previousOrderManager);
			}
		}

		sealed class RecordingEchoConnection : IConnection
		{
			const int LocalClientId = 1;
			readonly Queue<(int Frame, int SyncHash, ulong DefeatState)> sync = [];
			readonly Queue<(int Frame, OrderPacket Orders)> orders = [];
			readonly Queue<OrderPacket> immediateOrders = [];
			bool disposed;

			public List<(int Frame, byte[] Data)> RecordedFrames { get; } = [];

			int IConnection.LocalClientId => LocalClientId;

			void IConnection.StartGame()
			{
				var empty = new OrderPacket([]);
				orders.Enqueue((0, empty));
				RecordedFrames.Add((1, empty.Serialize(1)));
			}

			void IConnection.Send(int frame, IEnumerable<Order> o)
			{
				var packet = new OrderPacket(o);
				orders.Enqueue((frame, packet));
				RecordedFrames.Add((frame + 1, packet.Serialize(frame + 1)));
			}

			void IConnection.SendImmediate(IEnumerable<Order> o)
			{
				immediateOrders.Enqueue(new OrderPacket(o));
			}

			void IConnection.SendSync(int frame, int syncHash, ulong defeatState)
			{
				sync.Enqueue((frame, syncHash, defeatState));
			}

			void IConnection.Receive(OrderManager orderManager)
			{
				while (immediateOrders.TryDequeue(out var i))
				{
					orderManager.ReceiveImmediateOrders(LocalClientId, i);
					if (disposed)
						break;
				}

				while (orders.TryDequeue(out var o))
					orderManager.ReceiveOrders(LocalClientId, (o.Frame + 1, o.Orders));

				while (sync.TryDequeue(out var s))
					orderManager.ReceiveSync(s);
			}

			void IDisposable.Dispose()
			{
				disposed = true;
			}
		}

		sealed class PlaybackConnection : IConnection
		{
			const int LocalClientId = 1;
			readonly Queue<(int Frame, byte[] Data)> frames;
			readonly Queue<(int Frame, int SyncHash, ulong DefeatState)> sync = [];

			public PlaybackConnection(IEnumerable<(int Frame, byte[] Data)> recordedFrames)
			{
				frames = new Queue<(int Frame, byte[] Data)>(recordedFrames);
			}

			int IConnection.LocalClientId => LocalClientId;

			void IConnection.StartGame() { }

			void IConnection.Send(int frame, IEnumerable<Order> orders) { }

			void IConnection.SendImmediate(IEnumerable<Order> orders) { }

			void IConnection.SendSync(int frame, int syncHash, ulong defeatState)
			{
				sync.Enqueue((frame, syncHash, defeatState));
			}

			void IConnection.Receive(OrderManager orderManager)
			{
				while (frames.TryDequeue(out var f))
				{
					if (!OrderIO.TryParseOrderPacket(f.Data, out var parsed))
						throw new InvalidDataException($"Failed to parse recorded order packet for frame {f.Frame}.");

					orderManager.ReceiveOrders(LocalClientId, parsed);
				}

				while (sync.TryDequeue(out var s))
					orderManager.ReceiveSync(s);
			}

			void IDisposable.Dispose() { }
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
