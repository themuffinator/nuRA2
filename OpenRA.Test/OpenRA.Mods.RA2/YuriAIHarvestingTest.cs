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
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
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

			foreach (var dir in new[] { standardMapDir, canalMapDir, farOreMapDir, tempSupportDir })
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
			var resourceTypes = modData.DefaultRules.Actors[SystemActors.World].TraitInfo<ResourceLayerInfo>().ResourceTypes;
			if (!resourceTypes.TryGetValue("Ore", out var oreInfo))
				return;

			var oreTile = new ResourceTile(oreInfo.ResourceIndex, 10);
			for (var dx = -radius; dx <= radius; dx++)
				for (var dy = -radius; dy <= radius; dy++)
					map.Resources[new MPos(centerX + dx, centerY + dy)] = oreTile;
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
