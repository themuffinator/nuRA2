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
using OpenRA.Mods.Cnc.Traits.Render;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.RA2.Traits.Sound;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class YuriAIHarvestingTest
	{
		string engineDir;
		string previousEngineDir;
		string previousSupportDir;
		string tempSupportDir;
		string standardMapDir;
		string canalMapDir;
		string farOreMapDir;
		string humanParityMapDir;
		ModData yrModData;

		[OneTimeSetUp]
		public void OneTimeSetUp()
		{
			engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null, "Could not locate repository root containing mods/yr.");

			previousEngineDir = Platform.SetEngineDirForTests(engineDir);
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-yuri-harvest-" + Guid.NewGuid().ToString("N"));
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
			Assert.That(mods.ContainsKey("yr"), Is.True, "Could not discover yr mod.");

			yrModData = new ModData(mods["yr"], mods);
			Game.ModData = yrModData;
			OpenRA.Widgets.ChromeMetrics.Initialize(yrModData);
			_ = yrModData.GetOrCreate<DefaultPlayer>();
			yrModData.MapCache.LoadMaps(yrModData);
			Game.Sound.Initialize(yrModData.SoundLoaders, yrModData.DefaultFileSystem);

			standardMapDir = CreateMap(yrModData, map =>
			{
				SeedOrePatch(yrModData, map, 12, 11, 2);
				SeedOrePatch(yrModData, map, 19, 10, 2);
				SeedOrePatch(yrModData, map, 10, 20, 2);
			});

			canalMapDir = CreateMap(yrModData, map =>
			{
				// Vertical water canal at x = 13..15 splitting left and right halves completely.
				var terrainInfo = yrModData.DefaultTerrainInfo["TEMPERATE"];
				var waterTile = FindTerrainTile(terrainInfo, "Water");
				for (var x = 13; x <= 15; x++)
					for (var y = 1; y <= 32; y++)
						map.Tiles[new MPos(x, y)] = waterTile;

				// Unreachable ore across the canal (x=17..20, y=6..10) within geometric radius 14 of (8,8).
				SeedOrePatch(yrModData, map, 18, 8, 2);

				// Reachable ore on the same (left) bank further south (x=5..9, y=22..26).
				SeedOrePatch(yrModData, map, 7, 24, 2);
			});

			farOreMapDir = CreateMap(yrModData, map => SeedOrePatch(yrModData, map, 19, 18, 2));

			humanParityMapDir = CreateMap(yrModData, map =>
			{
				SeedResourcePatch(yrModData, map, 22, 10, 2, "Ore");
				SeedResourcePatch(yrModData, map, 10, 24, 2, "Gems");
			});
		}

		[OneTimeTearDown]
		public void OneTimeTearDown()
		{
			yrModData?.Dispose();
			Game.ModData = null;
			Game.Sound?.Dispose();
			Game.Sound = null;
			Platform.SetSupportDirForTests(previousSupportDir);
			Platform.SetEngineDirForTests(previousEngineDir);

			foreach (var dir in new[] { standardMapDir, canalMapDir, farOreMapDir, humanParityMapDir, tempSupportDir })
			{
				try
				{
					if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
						Directory.Delete(dir, true);
				}
				catch
				{
					// Ignore transient Windows temp cleanup locks.
				}
			}
		}

		[TestCase(TestName = "Slave workers path around an obstructing building between yarefn and ore without freezing")]
		public void SlaveWorkersPathAroundObstructingBuildingToDeliverOre()
		{
			using var sim = new HeadlessSim(
				yrModData,
				farOreMapDir,
				factions: ["yuri", "russia"],
				bots: [null, null],
				options: new Dictionary<string, string>
				{
					{ "startingunits", "none" },
					{ "startingcash", "0" },
					{ "shortgame", "false" }
				});

			var yuri = sim.Players[0];
			var enemy = sim.Players[1];
			sim.Spawn("yacnst", yuri, sim.Cell(6, 6));
			sim.Spawn("nacnst", enemy, sim.Cell(28, 28));

			// Place yarefn at (13, 18), a large obstructing yaweap directly between it and the ore patch at (19, 18).
			// Previously, returning Slaves targeted impassable yarefn.Location and froze permanently against yaweap.
			var miner = sim.Spawn("yarefn", yuri, sim.Cell(12, 18));
			sim.Spawn("yaweap", yuri, sim.Cell(14, 17));

			var resources = yuri.PlayerActor.Trait<PlayerResources>();
			var slaveMiner = miner.Trait<SlaveMiner>();

			sim.Tick(20);
			Assert.That(slaveMiner.ActiveSlaveCount, Is.EqualTo(5), "Deployed Slave Miner must spawn 5 Slaves.");

			var earnedSnapshots = new List<int>();
			for (var step = 0; step < 10; step++)
			{
				sim.Tick(120);
				earnedSnapshots.Add(resources.Earned);
			}

			Assert.That(resources.Earned, Is.GreaterThanOrEqualTo(400),
				$"Slaves must route around obstructing yaweap and deliver steady credits (snapshots: {string.Join(", ", earnedSnapshots)}).");
			Assert.That(earnedSnapshots[^1], Is.GreaterThan(earnedSnapshots[4]),
				$"Harvesting must continue steadily rather than stalling after initial trips (snapshots: {string.Join(", ", earnedSnapshots)}).");
		}

		[TestCase(TestName = "Yuri AI relocates Slave Miner when nearby ore lies across impassable water")]
		public void YuriAIRelocatesSlaveMinerWhenLocalOreIsAcrossImpassableWater()
		{
			using var sim = new HeadlessSim(
				yrModData,
				canalMapDir,
				factions: ["yuri", "russia"],
				bots: ["medium", null],
				options: new Dictionary<string, string>
				{
					{ "startingunits", "none" },
					{ "startingcash", "0" },
					{ "shortgame", "false" }
				});

			var yuri = sim.Players[0];
			var enemy = sim.Players[1];
			sim.Spawn("yacnst", yuri, sim.Cell(4, 4));
			sim.Spawn("yapowr", yuri, sim.Cell(4, 9));
			sim.Spawn("nacnst", enemy, sim.Cell(27, 27));

			// Deploy yarefn at (9, 7): ore at (18, 8) is only ~9 cells away geometrically (< ScanRadius 14),
			// but completely unreachable across the water canal at x=13..15.
			var initialMiner = sim.Spawn("yarefn", yuri, sim.Cell(9, 7));
			var resources = yuri.PlayerActor.Trait<PlayerResources>();

			var sawUndeploy = false;
			for (var step = 0; step < 30; step++)
			{
				sim.Tick(40);
				if (initialMiner.Disposed || sim.World.Actors.Any(a => a.Owner == yuri && !a.IsDead && a.Info.Name == "smin"))
					sawUndeploy = true;

				if (sawUndeploy && resources.Earned >= 200)
					break;
			}

			Assert.That(sawUndeploy, Is.True,
				"Yuri AI must detect that ore across the water canal is unreachable and pack up yarefn into smin.");
			Assert.That(resources.Earned, Is.GreaterThanOrEqualTo(200),
				$"Relocated Slave Miner must reach the southern left-bank ore field, redeploy, and harvest credits (earned={resources.Earned}).");
		}

		[TestCase(TestName = "Yuri AI relocates far base Slave Miner closer to ore without stalling or duplicating yarefn")]
		public void YuriAIRelocatesFarBaseSlaveMinerWithoutStallingOrDuplicatingRefinery()
		{
			using var sim = new HeadlessSim(
				yrModData,
				farOreMapDir,
				factions: ["yuri", "russia"],
				bots: ["medium", null],
				options: new Dictionary<string, string>
				{
					{ "startingunits", "none" },
					{ "startingcash", "4000" },
					{ "shortgame", "false" }
				});

			var yuri = sim.Players[0];
			var enemy = sim.Players[1];
			sim.Spawn("yacnst", yuri, sim.Cell(4, 4));
			sim.Spawn("yapowr", yuri, sim.Cell(4, 9));
			sim.Spawn("nacnst", enemy, sim.Cell(28, 28));

			// Place yarefn inside the NW base ~12 cells away from the ore patch at (19, 18).
			var initialMiner = sim.Spawn("yarefn", yuri, sim.Cell(9, 6));
			var baseBuilder = yuri.PlayerActor.TraitsImplementing<BaseBuilderBotModule>().First(t => t.IsTraitEnabled());
			var pauseTrait = (IBotRequestPauseUnitProduction)baseBuilder;
			var resources = yuri.PlayerActor.Trait<PlayerResources>();

			var sawMobileRelocation = false;
			var stalledWhileMobile = false;
			var duplicatedBaseRefinery = false;

			for (var step = 0; step < 35; step++)
			{
				sim.Tick(30);

				var mobileCount = sim.World.Actors.Count(a => a.Owner == yuri && !a.IsDead && a.Info.Name == "smin");
				var deployedCount = sim.World.Actors.Count(a => a.Owner == yuri && !a.IsDead && a.Info.Name == "yarefn");
				var hasWarFactory = sim.World.Actors.Any(a => a.Owner == yuri && !a.IsDead && a.Info.Name == "yaweap");

				if (mobileCount > 0)
				{
					sawMobileRelocation = true;
					if (!baseBuilder.HasMinimalRefineryCount() || pauseTrait.PauseUnitProduction)
						stalledWhileMobile = true;
				}

				if (!hasWarFactory && mobileCount + deployedCount > 1)
					duplicatedBaseRefinery = true;

				if (sawMobileRelocation && deployedCount >= 1 && resources.Earned >= 300)
					break;
			}

			Assert.That(sawMobileRelocation, Is.True,
				"Yuri AI must pack up a base yarefn placed far (>6 cells) from ore to drive closer to the ore field.");
			Assert.That(stalledWhileMobile, Is.False,
				"BaseBuilderBotModule must count mobile smin toward refinery count so relocation never stalls unit production.");
			Assert.That(duplicatedBaseRefinery, Is.False,
				"BaseBuilderBotModule must not queue a duplicate stationary yarefn while the existing Slave Miner is relocating.");
			Assert.That(resources.Earned, Is.GreaterThanOrEqualTo(300),
				$"Relocated Slave Miner must redeploy beside the ore field and harvest steadily (earned={resources.Earned}).");
		}

		[TestCase(TestName = "Yuri Medium AI opening scales Slave Miners cleanly, harvests steadily, and remains lockstep-deterministic")]
		public void YuriAIMediumSkirmishOpeningScalesMinersAndHarvestsDeterministically()
		{
			var recorder = new RecordingEchoConnection();
			var (earned, totalMiners, slaves, hasWarFactory, syncHash1) = RunOpeningAndMeasure(
				seed: 12345, connection: recorder, activateBots: true);
			var (replayedEarned, _, _, _, syncHash2) = RunOpeningAndMeasure(
				seed: 12345, connection: new PlaybackConnection(recorder.RecordedFrames), activateBots: false);

			Assert.That(earned, Is.GreaterThanOrEqualTo(6000),
				$"Yuri Medium AI opening must harvest steadily across 5500 ticks (earned={earned}, miners={totalMiners}, slaves={slaves}).");
			Assert.That(totalMiners, Is.InRange(2, 3),
				$"Yuri Medium AI must scale to 2-3 Slave Miners without stalling at 1 or exceeding TargetSlaveMiners=3 (had {totalMiners}).");
			Assert.That(hasWarFactory, Is.True, "Yuri Medium AI must build a War Factory (yaweap) cleanly.");
			Assert.That(slaves, Is.GreaterThanOrEqualTo(10), "Yuri Medium AI must maintain active Slave workers across its Slave Miners.");
			Assert.That(replayedEarned, Is.EqualTo(earned),
				"Replayed Yuri harvesting earnings must match bit-for-bit.");
			Assert.That(syncHash1, Is.EqualTo(syncHash2),
				"Yuri SlaveWorker and AI harvesting must remain strictly deterministic in lockstep.");
		}

		(int Earned, int TotalMiners, int Slaves, bool HasWarFactory, int SyncHash) RunOpeningAndMeasure(
			int seed, IConnection connection, bool activateBots)
		{
			using var sim = new HeadlessSim(
				yrModData,
				standardMapDir,
				factions: ["yuri", "russia"],
				bots: ["medium", null],
				options: new Dictionary<string, string>
				{
					{ "startingunits", "none" },
					{ "startingcash", "10000" },
					{ "shortgame", "false" }
				},
				seed: seed,
				connection: connection,
				activateBots: activateBots);

			var yuri = sim.Players[0];
			var enemy = sim.Players[1];
			sim.Spawn("nacnst", enemy, sim.Cell(28, 28));

			sim.Tick(5500);

			var resources = yuri.PlayerActor.Trait<PlayerResources>();
			var totalMiners = sim.World.Actors.Count(a => a.Owner == yuri && !a.IsDead && a.Info.Name is "yarefn" or "smin");
			var slaves = sim.World.Actors.Count(a => a.Owner == yuri && !a.IsDead && a.Info.Name == "slav");
			var hasWarFactory = sim.World.Actors.Any(a => a.Owner == yuri && !a.IsDead && a.Info.Name == "yaweap");
			return (resources.Earned, totalMiners, slaves, hasWarFactory, sim.World.SyncHash());
		}

		[TestCase(TestName = "Slave Miner & Slave rules configure retail visuals, multi-bale storage, voices, and audio")]
		public void RetailSlaveMinerRulesVisualsAndAudioConfigured()
		{
			var rules = yrModData.DefaultRules;

			var smin = rules.Actors["smin"];
			var sminCarrier = smin.TraitInfo<SlaveCarrierInfo>();
			Assert.That(sminCarrier.SearchOnCreation, Is.True);
			Assert.That(sminCarrier.LongScanRadius, Is.EqualTo(48));
			Assert.That(sminCarrier.RespawnTicks, Is.EqualTo(500));
			Assert.That(smin.HasTraitInfo<WithMoveSoundInfo>(), Is.True);
			Assert.That(smin.HasTraitInfo<WithMuzzleOverlayInfo>(), Is.True);
			Assert.That(smin.TraitInfo<TransformsInfo>().TransformSounds, Does.Contain("vsladepa.wav"));

			var yarefn = rules.Actors["yarefn"];
			var minerInfo = yarefn.TraitInfo<SlaveMinerInfo>();
			Assert.That(minerInfo.ShortScanRadius, Is.EqualTo(8));
			Assert.That(minerInfo.ScanRadius, Is.EqualTo(14));
			Assert.That(minerInfo.LongScanRadius, Is.EqualTo(48));
			Assert.That(minerInfo.ScanCorrection, Is.EqualTo(3));
			Assert.That(minerInfo.KickFrameDelay, Is.EqualTo(150));
			Assert.That(yarefn.HasTraitInfo<WithVoxelTurretInfo>(), Is.True, "Deployed Slave Miner must render its smintur voxel turret.");
			Assert.That(yarefn.HasTraitInfo<WithMuzzleOverlayInfo>(), Is.True);
			Assert.That(yarefn.TraitInfos<WithIdleOverlayInfo>().Any(o => o.Sequence == "active"), Is.True,
				"Deployed Slave Miner must render its active idle overlay.");
			Assert.That(yarefn.TraitInfo<TransformsInfo>().TransformSounds, Does.Contain("vslade2a.wav"));

			var slav = rules.Actors["slav"];
			Assert.That(slav.TraitInfo<StoresResourcesInfo>().Capacity, Is.EqualTo(4), "Slave must store up to 4 resource bales per trip.");
			Assert.That(slav.HasTraitInfo<WithStoresResourcesPipsDecorationInfo>(), Is.True, "Slave must render resource pips when selected.");
			Assert.That(slav.TraitInfos<WithInfantryBodyInfo>().Any(b => b.StandSequences.Contains("shovel")), Is.True,
				"Slave must have shovel mining animation body.");
			Assert.That(slav.TraitInfos<WithInfantryBodyInfo>().Any(b => b.MoveSequence == "carry-run"), Is.True,
				"Slave must have carry-run animation body.");
			Assert.That(slav.TraitInfos<VoicedInfo>().Any(v => v.VoiceSet == "SlaveVoice"), Is.True);
			Assert.That(slav.TraitInfos<VoicedInfo>().Any(v => v.VoiceSet == "SlaveFreedVoice"), Is.True);
			Assert.That(rules.Weapons["slaveshovel"].Report, Does.Contain("isl1atta.wav"));
		}

		[TestCase(TestName = "Human mobile Slave Miner auto-seeks ore, deploys, and harvests multi-bale loads with shovel/carry states")]
		public void HumanMobileSlaveMinerAutoDeploysAndHarvestsMultiBaleLoads()
		{
			using var sim = new HeadlessSim(
				yrModData,
				humanParityMapDir,
				factions: ["yuri", "russia"],
				bots: [null, null],
				options: new Dictionary<string, string>
				{
					{ "startingunits", "none" },
					{ "startingcash", "0" },
					{ "shortgame", "false" }
				});

			var yuri = sim.Players[0];
			var enemy = sim.Players[1];
			sim.Spawn("yacnst", yuri, sim.Cell(4, 4));
			sim.Spawn("nacnst", enemy, sim.Cell(28, 28));

			// Spawn mobile smin away from ore (at 12, 10; ore patch is at 22, 10).
			sim.Spawn("smin", yuri, sim.Cell(12, 10));
			var resources = yuri.PlayerActor.Trait<PlayerResources>();

			var sawDeployed = false;
			var sawMiningCondition = false;
			var sawCarryingMultipleBales = false;

			for (var step = 0; step < 60; step++)
			{
				sim.Tick(25);

				if (sim.World.Actors.Any(a => a.Owner == yuri && !a.IsDead && a.Info.Name == "yarefn"))
					sawDeployed = true;

				foreach (var slave in sim.World.Actors.Where(a => a.Owner == yuri && !a.IsDead && a.Info.Name == "slav"))
				{
					var worker = slave.Trait<SlaveWorker>();
					if (worker.IsMining)
						sawMiningCondition = true;
					if (worker.CarriedBales >= 2 && worker.IsCarrying)
						sawCarryingMultipleBales = true;
				}

				if (sawDeployed && sawMiningCondition && sawCarryingMultipleBales && resources.Earned >= 400)
					break;
			}

			Assert.That(sawDeployed, Is.True, "Human mobile smin must automatically drive to ore and deploy into yarefn.");
			Assert.That(sawMiningCondition, Is.True, "Slaves must enter Mining state (shovel animation) while harvesting.");
			Assert.That(sawCarryingMultipleBales, Is.True, "Slaves must gather multi-bale loads (up to 4 bales = $100 Ore).");
			Assert.That(resources.Earned, Is.GreaterThanOrEqualTo(400),
				$"Human Slave Miner must deliver steady credits (earned={resources.Earned}).");
		}

		[TestCase(TestName = "Human deployed Slave Miner placed far from ore auto-packs, relocates, and keeps Slaves alive across transform")]
		public void HumanDeployedSlaveMinerAutoRelocatesAndPreservesSlaves()
		{
			using var sim = new HeadlessSim(
				yrModData,
				humanParityMapDir,
				factions: ["yuri", "russia"],
				bots: [null, null],
				options: new Dictionary<string, string>
				{
					{ "startingunits", "none" },
					{ "startingcash", "0" },
					{ "shortgame", "false" }
				});

			var yuri = sim.Players[0];
			var enemy = sim.Players[1];
			sim.Spawn("yacnst", yuri, sim.Cell(4, 4));
			sim.Spawn("nacnst", enemy, sim.Cell(28, 28));

			// Place yarefn at (6, 9): nearest ore at (22, 10) is ~16 cells away (> ScanRadius 14).
			var initialMiner = sim.Spawn("yarefn", yuri, sim.Cell(6, 9));
			sim.Tick(5);

			var initialSlaves = initialMiner.Trait<SlaveMiner>().Slaves.ToArray();
			Assert.That(initialSlaves.Length, Is.EqualTo(5), "Initial deployed Slave Miner must spawn 5 Slaves.");

			var resources = yuri.PlayerActor.Trait<PlayerResources>();
			var sawPackedMobile = false;
			var slavesPersistedWhileMobile = false;
			var sawRedeployed = false;

			for (var step = 0; step < 80; step++)
			{
				sim.Tick(25);

				var mobileMiner = sim.World.Actors.FirstOrDefault(a => a.Owner == yuri && !a.IsDead && a.Info.Name == "smin");
				if (mobileMiner != null)
				{
					sawPackedMobile = true;
					var linkedToMobile = initialSlaves.Count(s => !s.IsDead && !s.Disposed && s.Trait<SlaveWorker>().ParentMiner == mobileMiner);
					if (linkedToMobile == 5)
						slavesPersistedWhileMobile = true;
				}

				if (sawPackedMobile && sim.World.Actors.Any(a => a.Owner == yuri && !a.IsDead && a.Info.Name == "yarefn"))
					sawRedeployed = true;

				if (sawRedeployed && resources.Earned >= 400)
					break;
			}

			Assert.That(sawPackedMobile, Is.True, "Human deployed yarefn far from ore must automatically pack up into smin.");
			Assert.That(slavesPersistedWhileMobile, Is.True, "Undeploying yarefn into smin must keep its 5 Slaves alive and linked to smin.");
			Assert.That(sawRedeployed, Is.True, "Relocating smin must automatically redeploy into yarefn beside the ore patch.");
			Assert.That(resources.Earned, Is.GreaterThanOrEqualTo(400),
				$"Relocated Slave Miner must deliver credits after redeploying (earned={resources.Earned}).");
		}

		[TestCase(TestName = "Player Harvest, Move, and Smart Deploy orders work on both deployed yarefn and mobile smin")]
		public void PlayerHarvestMoveAndSmartDeployOrdersWork()
		{
			using var sim = new HeadlessSim(
				yrModData,
				humanParityMapDir,
				factions: ["yuri", "russia"],
				bots: [null, null],
				options: new Dictionary<string, string>
				{
					{ "startingunits", "none" },
					{ "startingcash", "0" },
					{ "shortgame", "false" }
				});

			var yuri = sim.Players[0];
			var enemy = sim.Players[1];
			sim.Spawn("yacnst", yuri, sim.Cell(4, 4));
			sim.Spawn("nacnst", enemy, sim.Cell(28, 28));

			// 1. Smart Deploy: place smin directly on top of an Ore tile (22, 10) where CanPlaceBuilding is false.
			var sminOnOre = sim.Spawn("smin", yuri, sim.Cell(22, 10));
			Assert.That(sminOnOre.Trait<Transforms>().CanDeploy(), Is.False, "smin standing on Ore cannot deploy in place.");
			HeadlessSim.IssueOrder(new Order("Stop", sminOnOre, false));
			sim.Tick(2);
			HeadlessSim.IssueOrder(new Order("DeployTransform", sminOnOre, false));

			Actor deployedMiner = null;
			for (var i = 0; i < 40; i++)
			{
				sim.Tick(15);
				deployedMiner = sim.World.Actors.FirstOrDefault(a => a.Owner == yuri && !a.IsDead && a.Info.Name == "yarefn");
				if (deployedMiner != null)
					break;
			}

			Assert.That(deployedMiner, Is.Not.Null, "Smart Deploy must step smin off Ore to an adjacent clear 2x2 cell and deploy.");

			// 2. Order deployed yarefn to harvest the distant Gems patch at (10, 24).
			sim.Tick(25);
			HeadlessSim.IssueOrder(new Order("SlaveMinerHarvest", deployedMiner, Target.FromCell(sim.World, sim.Cell(10, 24)), false));

			Actor redeployedAtGems = null;
			for (var i = 0; i < 80; i++)
			{
				sim.Tick(25);
				var current = sim.World.Actors.FirstOrDefault(a => a.Owner == yuri && !a.IsDead && a.Info.Name == "yarefn" && a != deployedMiner);
				if (current != null && (current.Location - sim.Cell(10, 24)).LengthSquared <= 64)
				{
					redeployedAtGems = current;
					break;
				}
			}

			Assert.That(redeployedAtGems, Is.Not.Null,
				"Ordering deployed yarefn to harvest a Gems patch must pack it up, drive to Gems, and redeploy there.");

			// 3. Order deployed yarefn to Move to empty ground at (16, 16) and stay mobile (manual hold).
			sim.Tick(25);
			HeadlessSim.IssueOrder(new Order("SlaveMinerMove", redeployedAtGems, Target.FromCell(sim.World, sim.Cell(16, 16)), false));

			Actor parkedSmin = null;
			for (var i = 0; i < 60; i++)
			{
				sim.Tick(20);
				var smin = sim.World.Actors.FirstOrDefault(a => a.Owner == yuri && !a.IsDead && a.Info.Name == "smin");
				if (smin != null && smin.IsIdle && (smin.Location - sim.Cell(16, 16)).LengthSquared <= 9)
				{
					parkedSmin = smin;
					break;
				}
			}

			Assert.That(parkedSmin, Is.Not.Null, "Ordering deployed yarefn to Move must pack it up and drive to the target cell.");
			sim.Tick(60);
			Assert.That(parkedSmin.IsDead || parkedSmin.Disposed, Is.False,
				"Manually moved mobile smin must stay mobile rather than immediately auto-redeploying.");
		}

		[TestCase(TestName = "Slave death respawn timers persist across undeploy/redeploy and Slaves rally to defend their miner")]
		public void SlaveRespawnPersistenceAndDefenseRallyWork()
		{
			using var sim = new HeadlessSim(
				yrModData,
				humanParityMapDir,
				factions: ["yuri", "russia"],
				bots: [null, null],
				options: new Dictionary<string, string>
				{
					{ "startingunits", "none" },
					{ "startingcash", "0" },
					{ "shortgame", "false" }
				});

			var yuri = sim.Players[0];
			var enemy = sim.Players[1];
			sim.Spawn("yacnst", yuri, sim.Cell(4, 4));
			sim.Spawn("nacnst", enemy, sim.Cell(28, 28));

			// Place yarefn right next to the Ore patch at (18, 10) so it stays deployed.
			var yarefn = sim.Spawn("yarefn", yuri, sim.Cell(18, 10));
			sim.Tick(25);
			var miner = yarefn.Trait<SlaveMiner>();
			Assert.That(miner.ActiveSlaveCount, Is.EqualTo(5));

			// Kill 2 of the 5 slaves.
			var killer = sim.Spawn("e2", enemy, sim.Cell(16, 10));
			miner.Slaves[0].Kill(killer);
			miner.Slaves[1].Kill(killer);
			sim.Tick(3);
			Assert.That(miner.ActiveSlaveCount, Is.EqualTo(3));

			// Verify slaves rally to defend when enemy attacks the Slave Miner.
			yarefn.InflictDamage(killer, new Damage(10));
			sim.Tick(3);
			Assert.That(miner.CurrentThreat, Is.EqualTo(killer), "Damaging Slave Miner must alert its Slaves to the ground attacker.");

			// Remove threat, then undeploy and redeploy immediately: must NOT cheat 5 slaves back!
			killer.Dispose();
			sim.Tick(5);
			HeadlessSim.IssueOrder(new Order("DeployTransform", yarefn, false));
			sim.Tick(35);

			var smin = sim.World.Actors.FirstOrDefault(a => a.Owner == yuri && !a.IsDead && a.Info.Name == "smin");
			Assert.That(smin, Is.Not.Null, "yarefn should undeploy into smin.");
			Assert.That(smin.Trait<SlaveCarrier>().TotalSurvivingSlaves, Is.EqualTo(3),
				"Undeploying yarefn with 3 surviving Slaves must preserve exact count of 3 without cheating dead Slaves back.");

			HeadlessSim.IssueOrder(new Order("DeployTransform", smin, false));
			sim.Tick(35);

			var redeployed = sim.World.Actors.FirstOrDefault(a => a.Owner == yuri && !a.IsDead && a.Info.Name == "yarefn");
			Assert.That(redeployed, Is.Not.Null, "smin should redeploy back into yarefn.");
			Assert.That(redeployed.Trait<SlaveMiner>().ActiveSlaveCount, Is.EqualTo(3),
				"Redeployed yarefn must still have 3 live Slaves until the 500-tick respawn timers finish.");

			// Advance past the 500-tick respawn timer and verify both lost Slaves regenerate.
			sim.Tick(520);
			Assert.That(redeployed.Trait<SlaveMiner>().ActiveSlaveCount, Is.EqualTo(5),
				"Lost Slave slots must regenerate back to 5 after the 500-tick respawn timers expire.");

			// Destroy yarefn with an enemy unit and verify all 5 Slaves are liberated and controllable.
			var liberatorTank = sim.Spawn("htnk", enemy, sim.Cell(14, 10));
			redeployed.Kill(liberatorTank);
			sim.Tick(5);

			var freedSlaves = sim.World.Actors.Where(a => a.Info.Name == "slav" && !a.IsDead && !a.Disposed).ToArray();
			Assert.That(freedSlaves.Length, Is.EqualTo(5));
			Assert.That(freedSlaves.All(s => s.Owner == enemy && s.Trait<SlaveWorker>().IsFreed && s.AcceptsOrder("Move")), Is.True,
				"Freed Slaves must switch to the liberating enemy player and accept player orders.");
		}

		[TestCase(TestName = "Human Slave Miner autonomous harvesting remains strictly lockstep deterministic")]
		public void HumanSlaveMinerHarvestingIsDeterministic()
		{
			var (earned1, hash1) = RunHumanDeterministicHarvest(seed: 4242);
			var (earned2, hash2) = RunHumanDeterministicHarvest(seed: 4242);

			Assert.That(earned1, Is.GreaterThanOrEqualTo(400));
			Assert.That(earned2, Is.EqualTo(earned1), "Slave Miner earnings must be identical across identical runs.");
			Assert.That(hash2, Is.EqualTo(hash1), "Slave Miner simulation sync hash must be strictly deterministic.");
		}

		[TestCase(TestName = "Slave Miner damaged or killed by non-spatial PlayerActor does not throw and still liberates Slaves")]
		public void SlaveMinerDamagedByNonSpatialPlayerActorDoesNotThrow()
		{
			using var sim = new HeadlessSim(
				yrModData,
				humanParityMapDir,
				factions: ["yuri", "russia"],
				bots: [null, null],
				options: new Dictionary<string, string>
				{
					{ "startingunits", "none" },
					{ "startingcash", "0" },
					{ "shortgame", "false" }
				},
				seed: 4243);

			var yuri = sim.Players[0];
			var enemy = sim.Players[1];
			sim.Spawn("yacnst", yuri, sim.Cell(4, 4));
			sim.Spawn("nacnst", enemy, sim.Cell(28, 28));

			var yarefn = sim.Spawn("yarefn", yuri, sim.Cell(10, 10));
			var smin = sim.Spawn("smin", yuri, sim.Cell(15, 10));
			sim.Tick(5);

			var miner = yarefn.Trait<SlaveMiner>();
			var carrier = smin.Trait<SlaveCarrier>();
			Assert.That(miner.ActiveSlaveCount, Is.EqualTo(5));

			// PlayerActor has OccupiesSpace == null (e.g. IvanBombable detonation after bomber dies, or support powers).
			Assert.DoesNotThrow(() => yarefn.InflictDamage(enemy.PlayerActor, new Damage(50)));
			Assert.DoesNotThrow(() => smin.InflictDamage(enemy.PlayerActor, new Damage(50)));
			Assert.DoesNotThrow(() => miner.Slaves[0].InflictDamage(enemy.PlayerActor, new Damage(10)));
			Assert.That(miner.CurrentThreat, Is.Null);
			Assert.That(carrier.CurrentThreat, Is.Null);

			Assert.DoesNotThrow(() => yarefn.Kill(enemy.PlayerActor));
			sim.Tick(5);

			var freedSlaves = sim.World.Actors.Where(a => a.Info.Name == "slav" && !a.IsDead && !a.Disposed).ToArray();
			Assert.That(freedSlaves.Length, Is.EqualTo(5));
			Assert.That(freedSlaves.All(s => s.Owner == enemy && s.Trait<SlaveWorker>().IsFreed), Is.True,
				"Slaves must still be liberated to the enemy player when killed by a non-spatial PlayerActor.");
		}

		(int Earned, int SyncHash) RunHumanDeterministicHarvest(int seed)
		{
			using var sim = new HeadlessSim(
				yrModData,
				humanParityMapDir,
				factions: ["yuri", "russia"],
				bots: [null, null],
				options: new Dictionary<string, string>
				{
					{ "startingunits", "none" },
					{ "startingcash", "0" },
					{ "shortgame", "false" }
				},
				seed: seed);

			var yuri = sim.Players[0];
			var enemy = sim.Players[1];
			sim.Spawn("yacnst", yuri, sim.Cell(4, 4));
			sim.Spawn("nacnst", enemy, sim.Cell(28, 28));
			sim.Spawn("smin", yuri, sim.Cell(12, 10));
			sim.Tick(800);
			return (yuri.PlayerActor.Trait<PlayerResources>().Earned, sim.World.SyncHash());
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

		static void SeedOrePatch(ModData modData, Map map, int centerX, int centerY, int radius)
		{
			SeedResourcePatch(modData, map, centerX, centerY, radius, "Ore");
		}

		static void SeedResourcePatch(ModData modData, Map map, int centerX, int centerY, int radius, string resourceName)
		{
			var resourceTypes = modData.DefaultRules.Actors[SystemActors.World].TraitInfo<ResourceLayerInfo>().ResourceTypes;
			if (!resourceTypes.TryGetValue(resourceName, out var resInfo))
				return;

			var resTile = new ResourceTile(resInfo.ResourceIndex, 10);
			for (var dx = -radius; dx <= radius; dx++)
				for (var dy = -radius; dy <= radius; dy++)
					map.Resources[new MPos(centerX + dx, centerY + dy)] = resTile;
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

		static string CreateMap(ModData modData, Action<Map> configureMap)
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
";

			var tempDir = Path.Combine(Path.GetTempPath(), "nura2-yuri-map-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(tempDir);

			var terrainInfo = modData.DefaultTerrainInfo["TEMPERATE"];
			var map = new Map(modData, terrainInfo, new Size(34, 34));
			map.SetBounds(new PPos(1, 1), new PPos(32, 32));
			configureMap(map);

			var spawn0 = new MPos(6, 6).ToCPos(map);
			var spawn1 = new MPos(27, 27).ToCPos(map);

			map.PlayerDefinitions = MiniYaml.FromString(PlayersYaml, "yuri-harvest-players").ToList();
			map.RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData));
			map.WeaponDefinitions = new MiniYaml("", BuildHeadlessWeapons(modData));
			map.ActorDefinitions =
			[
				new MiniYamlNode("Actor0", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn0.X},{spawn0.Y}"), new MiniYamlNode("Owner", "Neutral")])),
				new MiniYamlNode("Actor1", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn1.X},{spawn1.Y}"), new MiniYamlNode("Owner", "Neutral")]))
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
				"world", "player", "mpspawn", "camera.psychicreveal",
				"amcv", "smcv", "gacnst", "nacnst", "yacnst",
				"gapowr", "napowr", "nanrct", "yapowr",
				"garefn", "narefn", "yarefn", "cmin", "harv", "smin", "slav", "yagrnd",
				"gapile", "nahand", "yabrck", "gaweap", "naweap", "yaweap", "gayard", "nayard", "yayard",
				"napsis", "yatech", "naclon", "yaggun", "yapsyt", "natbnk", "yagntc", "yappet",
				"init", "brute", "virus", "viruscloud", "yuri", "engineer",
				"ltnk", "ytnk", "caos", "tele", "mind", "disk", "bsub", "e2", "htnk"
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

			if (modData.DefaultRules.Actors.ContainsKey("pcv"))
				nodes.Add(new MiniYamlNode("pcv", new MiniYaml("", [new MiniYamlNode("-RenderVoxels", "")])));

			if (modData.DefaultRules.Actors.ContainsKey("yengineer"))
				nodes.Add(new MiniYamlNode("yengineer", new MiniYaml("", [new MiniYamlNode("-RenderSprites", "")])));

			if (modData.DefaultRules.Actors.ContainsKey("yuripr"))
				nodes.Add(new MiniYamlNode("yuripr", new MiniYaml("", [new MiniYamlNode("-RenderSprites", "")])));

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
						if (typeName == "RenderDebugState")
							continue;

						if (typeName.StartsWith("With", StringComparison.Ordinal)
							|| typeName.StartsWith("Render", StringComparison.Ordinal)
							|| typeName is "QuantizeFacingsFromSequence" or "TimedConditionBar"
								or "ProductionBar" or "SupportPowerChargeBar"
								or "FootprintPlaceBuildingPreview" or "ActorPreviewPlaceBuildingPreview"
								or "LeavesTrails" or "TerrainLightSource" or "FrozenUnderFog"
								or "IsometricSelectionDecorations" or "SelectionDecorations"
								or "Explodes" or "FireWarheadsOnDeath"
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
						else if (typeName is "GeneticMutatorPower" or "PsychicDominatorPower")
						{
							removals.Add(new MiniYamlNode(key, new MiniYaml("",
							[
								new MiniYamlNode("EffectSequence", "headless-none"),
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

		sealed class HeadlessSim : IDisposable
		{
			static readonly FieldInfo GameOrderManagerField = typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic);

			readonly OrderManager orderManager;
			readonly OrderManager previousOrderManager;
			readonly List<int> nonBotClientIds = [];

			public World World { get; }
			public List<Player> Players { get; }

			public HeadlessSim(
				ModData modData,
				string mapDir,
				string[] factions,
				string[] bots,
				Dictionary<string, string> options = null,
				int seed = 777,
				IConnection connection = null,
				bool activateBots = true)
			{
				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Test map custom rules failed: {reloaded.InvalidCustomRulesException}");

				orderManager = new OrderManager(connection ?? new EchoConnection());
				previousOrderManager = (OrderManager)GameOrderManagerField.GetValue(null);
				GameOrderManagerField.SetValue(null, orderManager);

				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = seed;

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
						AllowBots = true
					};

					var clientIndex = i + 2;
					var isBot = bots[i] != null;
					lobbyInfo.Clients.Add(new Session.Client
					{
						Index = clientIndex,
						Name = isBot ? $"Bot {i + 1}" : $"Player {i + 1}",
						Slot = slotName,
						Faction = factions[i],
						SpawnPoint = i + 1,
						Bot = bots[i],
						BotControllerClientIndex = isBot ? 1 : 0,
						Color = Color.FromArgb(255, 60 + i * 60, 80, 220 - i * 40)
					});

					if (!isBot)
						nonBotClientIds.Add(clientIndex);
				}

				World = new World(reloaded, modData, orderManager, WorldType.Regular);
				orderManager.World = World;
				World.LoadComplete(null);
				orderManager.StartGame();

				foreach (var clientId in nonBotClientIds)
					orderManager.ReceiveOrders(clientId, (1, new OrderPacket([])));

				if (activateBots)
				{
					foreach (var p in World.Players.Where(p => p.IsBot))
					{
						var bot = p.PlayerActor.TraitsImplementing<IBot>().FirstOrDefault(b => b.Info.Type == p.BotType);
						bot?.Activate(p);
					}
				}

				Players = World.Players.Where(p => p.Playable).ToList();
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

			public static void IssueOrder(Order order)
			{
				foreach (var t in order.Subject.TraitsImplementing<IResolveOrder>())
					t.ResolveOrder(order.Subject, order);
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
						foreach (var clientId in nonBotClientIds)
							orderManager.ReceiveOrders(clientId, (orderManager.NetFrameNumber, new OrderPacket([])));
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
				Size size,
				WindowMode windowMode,
				float scaleModifier,
				int batchSize,
				int videoDisplay,
				int glSwapInterval,
				GLProfile profile,
				string renderer)
				=> throw new NotSupportedException();

			public ISoundEngine CreateSound(string device) => new NullSoundEngine();

			public IFont CreateFont(byte[] data) => throw new NotSupportedException();

			sealed class NullSoundEngine : ISoundEngine
			{
				public SoundDevice[] AvailableDevices() => [new SoundDevice("null", "Null")];
				public ISoundSource AddSoundSourceFromMemory(byte[] data, int channels, int sampleBits, int sampleRate) => null;
				public ISound Play2D(ISoundSource sound, bool loop, bool relative, WPos pos, float volume, bool attenuateVolume) => null;
				public ISound Play2DStream(Stream stream, int channels, int sampleBits, int sampleRate, bool loop, bool relative, WPos pos, float volume) => null;
				public float Volume { get; set; }
				public bool Dummy => true;
				public void PauseSound(ISound sound, bool paused) { }
				public void StopSound(ISound sound) { }
				public void SetAllSoundsPaused(bool paused) { }
				public void StopAllSounds() { }
				public void SetListenerPosition(WPos position) { }
				public void SetSoundVolume(float volume, ISound sound, ISound video) { }
				public void SetSoundLooping(bool looping, ISound sound) { }
				public void SetSoundPosition(ISound sound, WPos position) { }
				public void Dispose() { }
			}
		}
	}
}
