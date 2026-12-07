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
using System.Text;
using NUnit.Framework;
using OpenRA.FileSystem;
using OpenRA.GameRules;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.RA2.Campaigns;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.Scripting;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2CampaignTest
	{
		static readonly FieldInfo GameOrderManagerField = typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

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

		[Test]
		public void CampaignCatalogHasCompleteCanonicalMissionLists()
		{
			Assert.That(RA2CampaignCatalog.BaseRA2Missions.Length, Is.EqualTo(26));
			Assert.That(RA2CampaignCatalog.GetTrackMissions(false, RA2CampaignTrack.BootCamp).Length, Is.EqualTo(2));
			Assert.That(RA2CampaignCatalog.GetTrackMissions(false, RA2CampaignTrack.Allied).Length, Is.EqualTo(12));
			Assert.That(RA2CampaignCatalog.GetTrackMissions(false, RA2CampaignTrack.Soviet).Length, Is.EqualTo(12));

			Assert.That(RA2CampaignCatalog.YurisRevengeMissions.Length, Is.EqualTo(14));
			Assert.That(RA2CampaignCatalog.GetTrackMissions(true, RA2CampaignTrack.Allied).Length, Is.EqualTo(7));
			Assert.That(RA2CampaignCatalog.GetTrackMissions(true, RA2CampaignTrack.Soviet).Length, Is.EqualTo(7));

			Assert.That(RA2CampaignCatalog.YurisRevengeCoopMissions.Length, Is.EqualTo(10));

			// Verify next-mission chaining across all tracks has no broken links
			var all = RA2CampaignCatalog.BaseRA2Missions
				.Concat(RA2CampaignCatalog.YurisRevengeMissions)
				.Concat(RA2CampaignCatalog.YurisRevengeCoopMissions)
				.ToList();

			var filenames = new HashSet<string>(all.Select(m => m.MapFilename), StringComparer.OrdinalIgnoreCase);
			Assert.That(filenames.Count, Is.EqualTo(50));

			foreach (var entry in all)
			{
				if (!string.IsNullOrEmpty(entry.NextMapFilename))
					Assert.That(filenames.Contains(entry.NextMapFilename), Is.True, $"Broken NextMapFilename `{entry.NextMapFilename}` on `{entry.MapFilename}`.");
			}
		}

		[Test]
		public void CampaignDataParsesWestwoodSectionsWaypointsColorsAndVariables()
		{
			const string SampleIni =
				"[Basic]\r\n" +
				"Name=Test Operation\r\n" +
				"Player=Americans\r\n" +
				"FreeRadar=yes\r\n" +
				"Intro=A01_F00e\r\n" +
				"Brief=A01_F01e\r\n" +
				"Win=A01_F02e\r\n" +
				"Lose=ALOSE\r\n" +
				"[Map]\r\n" +
				"Size=0,0,50,50\r\n" +
				"LocalSize=2,4,46,42\r\n" +
				"[SpecialFlags]\r\n" +
				"InitialVeteran=yes\r\n" +
				"[Countries]\r\n" +
				"0=Americans\r\n" +
				"1=Russians\r\n" +
				"[Houses]\r\n" +
				"0=Americans\r\n" +
				"1=Russians\r\n" +
				"[Americans]\r\n" +
				"Country=Americans\r\n" +
				"Color=Blue\r\n" +
				"Credits=50\r\n" +
				"PlayerControl=yes\r\n" +
				"Allies=Americans\r\n" +
				"[Russians]\r\n" +
				"Country=Russians\r\n" +
				"Color=DarkRed\r\n" +
				"Credits=100\r\n" +
				"IQ=5\r\n" +
				"Edge=North\r\n" +
				"NodeCount=1\r\n" +
				"000=NAPOWR,020,020\r\n" +
				"[Waypoints]\r\n" +
				"0=20020\r\n" +
				"98=25025\r\n" +
				"[VariableNames]\r\n" +
				"0=BridgeDown,0\r\n" +
				"1=IntroDone,1\r\n" +
				"[Tags]\r\n" +
				"01000001=2,Test Tag,01000002\r\n" +
				"[Triggers]\r\n" +
				"01000002=Americans,<none>,Test Trigger,0,1,1,1,0\r\n" +
				"[Events]\r\n" +
				"01000002=2,13,0,5,60,2,1,NAPOWR\r\n" +
				"[Actions]\r\n" +
				"01000002=2,80,0,01000005,0,0,0,0,A,56,0,0,0,0,0,0,A\r\n" +
				"[CellTags]\r\n" +
				"20020=01000001\r\n" +
				"[TaskForces]\r\n" +
				"0=01000003\r\n" +
				"[01000003]\r\n" +
				"Name=Strike Team\r\n" +
				"0=2,E1\r\n" +
				"1=1,MTNK\r\n" +
				"[ScriptTypes]\r\n" +
				"0=01000004\r\n" +
				"[01000004]\r\n" +
				"Name=Advance Script\r\n" +
				"0=3,0\r\n" +
				"1=0,0\r\n" +
				"[TeamTypes]\r\n" +
				"0=01000005\r\n" +
				"[01000005]\r\n" +
				"Name=Alpha Team\r\n" +
				"House=Americans\r\n" +
				"TaskForce=01000003\r\n" +
				"Script=01000004\r\n" +
				"Waypoint=A\r\n" +
				"VeteranLevel=2\r\n" +
				"Full=yes\r\n" +
				"[AITriggerTypes]\r\n" +
				"01000006=Counterattack,01000005,Russians,1,0,GAPOWR,0100000003000000000000000000000000000000000000000000000000000000,50,10,90,0,0,0,0,<none>,1,1,1\r\n" +
				"[AITriggerTypesEnable]\r\n" +
				"01000006=yes\r\n";

			using var ms = new MemoryStream(Encoding.Latin1.GetBytes(SampleIni), writable: false);
			var ini = new IniFile(ms);
			var tables = RA2CampaignRetailTables.GetOrLoad(null, isYurisRevenge: false);
			var data = CampaignMissionData.Parse(ini, tables, MapGridType.RectangularIsometric);

			Assert.That(data.Basic.Name, Is.EqualTo("Test Operation"));
			Assert.That(data.Basic.PlayerHouse, Is.EqualTo("Americans"));
			Assert.That(data.Basic.FreeRadar, Is.True);
			Assert.That(data.Basic.IntroMovie, Is.EqualTo("A01_F00e"));
			Assert.That(data.SpecialFlags.InitialVeteran, Is.True);

			Assert.That(data.Houses.Length, Is.EqualTo(2));
			Assert.That(data.HousesByName["Americans"].Credits, Is.EqualTo(5000));
			Assert.That(data.HousesByName["Russians"].BaseNodes.Length, Is.EqualTo(1));
			Assert.That(data.HousesByName["Russians"].BaseNodes[0].BuildingType, Is.EqualTo("napowr"));

			Assert.That(data.Waypoints.ContainsKey(0), Is.True);
			Assert.That(data.Waypoints.ContainsKey(98), Is.True);
			Assert.That(CampaignMissionData.ParseWaypointCode("A"), Is.EqualTo(0));
			Assert.That(CampaignMissionData.ParseWaypointCode("Z"), Is.EqualTo(25));
			Assert.That(CampaignMissionData.ParseWaypointCode("AA"), Is.EqualTo(26));
			Assert.That(CampaignMissionData.ParseWaypointCode("AB"), Is.EqualTo(27));

			Assert.That(data.Variables.Length, Is.EqualTo(2));
			Assert.That(data.Variables[1].InitialValue, Is.True);

			Assert.That(data.Tags.ContainsKey("01000001"), Is.True);
			Assert.That(data.Tags["01000001"].Persistence, Is.EqualTo(2));
			Assert.That(data.Triggers.ContainsKey("01000002"), Is.True);
			Assert.That(data.Triggers["01000002"].Events.Length, Is.EqualTo(2));
			Assert.That(data.Triggers["01000002"].Events[0].TypeId, Is.EqualTo(13));
			Assert.That(data.Triggers["01000002"].Events[1].TypeId, Is.EqualTo(60));
			Assert.That(data.Triggers["01000002"].Events[1].StringParam, Is.EqualTo("NAPOWR"));
			Assert.That(data.Triggers["01000002"].Actions.Length, Is.EqualTo(2));
			Assert.That(data.Triggers["01000002"].Actions[0].TypeId, Is.EqualTo(80));
			Assert.That(data.Triggers["01000002"].Actions[0].WaypointIndex, Is.EqualTo(0));
			Assert.That(data.Triggers["01000002"].Actions[1].TypeId, Is.EqualTo(56));

			Assert.That(data.CellTags.Count, Is.EqualTo(1));
			Assert.That(data.TaskForces["01000003"].Entries.Length, Is.EqualTo(2));
			Assert.That(data.Scripts["01000004"].Steps.Length, Is.EqualTo(2));
			Assert.That(data.TeamTypes["01000005"].VeteranLevel, Is.EqualTo(2));
			Assert.That(data.TeamTypes["01000005"].Waypoint, Is.EqualTo(0));
			Assert.That(data.AITriggers.Length, Is.EqualTo(1));
			Assert.That(data.AITriggers[0].Comparator, Is.EqualTo(3));
			Assert.That(data.AITriggers[0].Threshold, Is.EqualTo(1));
			Assert.That(data.AITriggers[0].InitiallyEnabled, Is.True);

			// Verify Westwood HSV -> RGB conversion produces saturated blue and red
			var blue = RA2CampaignRetailTables.WestwoodHsvToRgb(160, 220, 220);
			Assert.That(blue.B, Is.GreaterThan(blue.R));
			var red = RA2CampaignRetailTables.WestwoodHsvToRgb(0, 220, 220);
			Assert.That(red.R, Is.GreaterThan(red.B));
		}

		[Test]
		public void CampaignThemeResolutionAndVideoMusicDeferral()
		{
			var tables = RA2CampaignRetailTables.GetOrLoad(null, isYurisRevenge: false);
			var rulesMusic = new Dictionary<string, MusicInfo>(StringComparer.OrdinalIgnoreCase)
			{
				["eaglehun"] = new("eaglehun", new MiniYaml("Eagle Hunter", [new("Extension", "wav")])),
				["indeep"] = new("indeep", new MiniYaml("In Deep", [new("Extension", "wav")])),
				["blowitup"] = new("blowitup", new MiniYaml("Blow It Up", [new("Extension", "wav")])),
				["200meter"] = new("200meter", new MiniYaml("200 Meters", [new("Extension", "wav")])),
				["industro"] = new("industro", new MiniYaml("Industro Funk", [new("Extension", "wav")])),
				["brainfre"] = new("brainfre", new MiniYaml("Brain Freeze", [new("Extension", "wav")])),
				["defend"] = new("defend", new MiniYaml("Defend the Base", [new("Extension", "wav")])),
				["trancelv"] = new("trancelv", new MiniYaml("Trance L. Vania", [new("Extension", "wav")])),
				["destroy"] = new("destroy", new MiniYaml("Destroy", [new("Extension", "wav")])),
			};

			// Multi-word Westwood theme names must resolve even without theme.ini loaded
			var expected = new (string Query, string ExpectedKey)[]
			{
				("EagleHunter", "eaglehun"),
				("InDeep", "indeep"),
				("BlowItUp", "blowitup"),
				("200Meters", "200meter"),
				("IndustroFunk", "industro"),
				("BrainFreeze", "brainfre"),
				("DefendTheBase", "defend"),
				("TranceLVania", "trancelv"),
				("Destroy", "destroy"),
				("eaglehun.wav", "eaglehun"),
			};

			foreach (var (query, expectedKey) in expected)
			{
				Assert.That(
					tables.TryResolveMusicTrack(query, rulesMusic, out var key, out var info, out var stopReq, out var pickAnother),
					Is.True,
					$"Expected theme `{query}` to resolve.");
				Assert.That(stopReq, Is.False);
				Assert.That(pickAnother, Is.False);
				Assert.That(key, Is.EqualTo(expectedKey).IgnoreCase);
				Assert.That(info, Is.SameAs(rulesMusic[expectedKey]));
			}

			// Special Westwood theme sentinels
			Assert.That(tables.TryResolveMusicTrack("No theme", rulesMusic, out _, out _, out var stopNoTheme, out _), Is.True);
			Assert.That(stopNoTheme, Is.True);
			Assert.That(tables.TryResolveMusicTrack("-1", rulesMusic, out _, out _, out var stopNeg1, out _), Is.True);
			Assert.That(stopNeg1, Is.True);
			Assert.That(tables.TryResolveMusicTrack("-2", rulesMusic, out _, out _, out var stopNeg2, out var pickAnother2), Is.True);
			Assert.That(stopNeg2, Is.False);
			Assert.That(pickAnother2, Is.True);

			// Verify Action 20 (PlayMusic) defers while a campaign video is active instead of playing over the video
			var engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null);

			var prevEngineDir = Platform.SetEngineDirForTests(engineDir);
			var tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-camp-music-" + Guid.NewGuid().ToString("N"));
			var prevSupportDir = Platform.SetSupportDirForTests(tempSupportDir);
			var prevRetailEnv = Environment.GetEnvironmentVariable("NURA2_RETAIL_DIR");
			Environment.SetEnvironmentVariable("NURA2_RETAIL_DIR", null);

			ModData modData = null;
			try
			{
				SetupHeadlessEnvironment();
				var mods = new InstalledMods([Path.Combine(engineDir, "mods")], []);
				modData = new ModData(mods["ra2"], mods);
				Game.ModData = modData;
				OpenRA.Widgets.ChromeMetrics.Initialize(modData);
				modData.MapCache.LoadMaps(modData);
				Game.Sound.Initialize(modData.SoundLoaders, modData.DefaultFileSystem);

				const string MusicTriggerIni =
					"[Basic]\r\n" +
					"Name=Music Deferral Test\r\n" +
					"Player=Americans\r\n" +
					"Theme=EagleHunter\r\n" +
					"[Map]\r\n" +
					"Size=0,0,24,24\r\n" +
					"LocalSize=2,2,20,20\r\n" +
					"[Countries]\r\n" +
					"0=Americans\r\n" +
					"[Houses]\r\n" +
					"0=Americans\r\n" +
					"[Americans]\r\n" +
					"Country=Americans\r\n" +
					"Color=Blue\r\n" +
					"Credits=10\r\n" +
					"PlayerControl=yes\r\n" +
					"Allies=Americans\r\n" +
					"[Waypoints]\r\n" +
					"98=12012\r\n" +
					"[Tags]\r\n" +
					"01000001=0,PlayMusicTag,01000002\r\n" +
					"[Triggers]\r\n" +
					"01000002=Americans,<none>,PlayMusicTrig,0,1,1,1,0\r\n" +
					"[Events]\r\n" +
					"01000002=1,13,0,1\r\n" +
					"[Actions]\r\n" +
					"01000002=1,20,8,InDeep,0,0,0,0,A\r\n";

				var terrainInfo = (ITemplatedTerrainInfo)modData.DefaultTerrainInfo["TEMPERATE"];
				var grid = modData.GetOrCreate<MapGrid>();
				var mapSize = new Size(48, 96);
				var bounds = new Rectangle(4, 10, 40, 76);
				var tiles = new CellLayer<TerrainTile>(grid.Type, mapSize);
				var height = new CellLayer<byte>(grid.Type, mapSize);
				var resources = new CellLayer<ResourceTile>(grid.Type, mapSize);
				tiles.Clear(terrainInfo.DefaultTerrainTile);

				const string RulesYaml =
					"World:\r\n" +
					"\tRA2CampaignRuntime:\r\n" +
					"\t\tMissionFilename: music_test.map\r\n" +
					"\t\tTheme: EagleHunter\r\n" +
					"\t-RA2SpawnStartingUnits:\r\n" +
					"\t-CrateSpawner:\r\n" +
					"\t-TimeLimitManager:\r\n" +
					"\t-MapStartingLocations:\r\n";

				var players = new List<MiniYamlNode>
				{
					new("PlayerReference@Neutral", FieldSaver.SaveDifferences(new PlayerReference
					{
						Name = "Neutral",
						OwnsWorld = true,
						NonCombatant = true,
						Playable = false,
						Faction = "Random"
					}, new PlayerReference())),
					new("PlayerReference@Americans", FieldSaver.SaveDifferences(new PlayerReference
					{
						Name = "Americans",
						Playable = true,
						Required = true,
						AllowBots = false,
						Faction = "america",
						Color = Color.Blue
					}, new PlayerReference()))
				};

				var mapYamlNodes = new List<MiniYamlNode>
				{
					new("MapFormat", "12"),
					new("RequiresMod", modData.Manifest.Id),
					new("Title", "Music Deferral Test"),
					new("Author", "nuRA2 Tests"),
					new("Tileset", "TEMPERATE"),
					new("MapSize", FieldSaver.FormatValue(new int2(mapSize.Width, mapSize.Height))),
					new("Bounds", FieldSaver.FormatValue(bounds)),
					new("Visibility", "MissionSelector"),
					new("Categories", "Allied Campaign"),
					new("Players", new MiniYaml("", players)),
					new("Actors", new MiniYaml("", [])),
					new("Rules", "rules.yaml")
				};

				var files = new Dictionary<string, byte[]>
				{
					["map.yaml"] = Encoding.UTF8.GetBytes(mapYamlNodes.WriteToString()),
					["map.bin"] = EncodeMinimalMapBin(mapSize, tiles, height, resources),
					["rules.yaml"] = Encoding.UTF8.GetBytes(RulesYaml),
					["campaign.ini"] = Encoding.Latin1.GetBytes(MusicTriggerIni)
				};

				using var rawPkg = new InMemoryReadOnlyPackage("music_test.map", files);
				using var rawMap = new Map(modData, rawPkg);
				using var headlessPkg = BuildHeadlessMapPackage(modData, rawMap, stripSyntheticActorSprites: true);
				using var map = new Map(modData, headlessPkg);

				var (world, orderManager, prevOm) = StartHeadlessCampaignWorld(modData, map, "normal");
				try
				{
					var runtime = world.WorldActor.Trait<RA2CampaignRuntime>();
					Assert.That(runtime.IsLoaded, Is.True);

					// Simulate an active campaign video while Action 20 (PlayMusic InDeep) fires
					runtime.NotifyVideoStarted();
					Assert.That(runtime.IsVideoPlaying, Is.True);

					TickWorld(world, orderManager, 40);
					Assert.That(runtime.FiredTriggerCount, Is.EqualTo(1));

					// Action 20 must have been deferred rather than interrupting the video
					Assert.That(runtime.NotifyVideoFinishedAndConsumePendingTheme(out var deferredTheme), Is.True);
					Assert.That(deferredTheme, Is.EqualTo("InDeep"));
					Assert.That(runtime.IsVideoPlaying, Is.False);
				}
				finally
				{
					world.Dispose();
					orderManager.Dispose();
					GameOrderManagerField.SetValue(null, prevOm);
				}
			}
			finally
			{
				modData?.Dispose();
				Game.ModData = null;
				Game.Sound?.Dispose();
				Game.Sound = null;
				Environment.SetEnvironmentVariable("NURA2_RETAIL_DIR", prevRetailEnv);
				Platform.SetSupportDirForTests(prevSupportDir);
				Platform.SetEngineDirForTests(prevEngineDir);
				try
				{
					if (Directory.Exists(tempSupportDir))
						Directory.Delete(tempSupportDir, true);
				}
				catch
				{
				}
			}
		}

		[Test]
		public void CampaignProgressPersistsCompletionAndUnlocks()
		{
			var tempDir = Path.Combine(Path.GetTempPath(), "nura2-camp-progress-" + Guid.NewGuid().ToString("N"));
			var prevSupport = Platform.SetSupportDirForTests(tempDir);
			try
			{
				var progress = RA2CampaignProgress.Load();
				Assert.That(progress.IsCompleted("all01t.map"), Is.False);
				Assert.That(progress.IsUnlocked(false, RA2CampaignCatalog.FindByMapFilename("all01t.map")), Is.True);
				Assert.That(progress.IsUnlocked(false, RA2CampaignCatalog.FindByMapFilename("all02s.map")), Is.False);

				progress.RecordLaunched("all01t.map", RA2CampaignDifficulty.Hard);
				progress.MarkCompleted("all01t.map", RA2CampaignDifficulty.Hard);
				progress.Save();

				var reloaded = RA2CampaignProgress.Load();
				Assert.That(reloaded.LastPlayedMission, Is.EqualTo("all01t.map"));
				Assert.That(reloaded.LastDifficulty, Is.EqualTo(RA2CampaignDifficulty.Hard));
				Assert.That(reloaded.IsCompleted("all01t.map"), Is.True);
				Assert.That(reloaded.GetHighestCompletedDifficulty("all01t.map"), Is.EqualTo(RA2CampaignDifficulty.Hard));
				Assert.That(reloaded.IsUnlocked(false, RA2CampaignCatalog.FindByMapFilename("all02s.map")), Is.True);
				Assert.That(reloaded.IsUnlocked(false, RA2CampaignCatalog.FindByMapFilename("all03u.map")), Is.False);
			}
			finally
			{
				Platform.SetSupportDirForTests(prevSupport);
				try
				{
					if (Directory.Exists(tempDir))
						Directory.Delete(tempDir, true);
				}
				catch
				{
				}
			}
		}

		[Test]
		public void SyntheticCampaignRuntimeExecutesTriggersVariablesTimersReinforcementsAndWinLossDeterministically()
		{
			var engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null);

			var prevEngineDir = Platform.SetEngineDirForTests(engineDir);
			var tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-camp-synth-" + Guid.NewGuid().ToString("N"));
			var prevSupportDir = Platform.SetSupportDirForTests(tempSupportDir);

			ModData modData = null;
			try
			{
				SetupHeadlessEnvironment();
				var mods = new InstalledMods([Path.Combine(engineDir, "mods")], []);
				modData = new ModData(mods["ra2"], mods);
				Game.ModData = modData;
				OpenRA.Widgets.ChromeMetrics.Initialize(modData);
				modData.MapCache.LoadMaps(modData);
				Game.Sound.Initialize(modData.SoundLoaders, modData.DefaultFileSystem);

				// 1. Victory mission: AnyEvent -> SetLocal 0, DisplayText, ReinforceTeamAtWaypoint, ChronoReinforce, BuildAt, EnableTrigger -> LocalIsSet -> Win
				const string WinCampaignIni =
					"[Basic]\r\n" +
					"Name=Synthetic Win Test\r\n" +
					"Player=Americans\r\n" +
					"FreeRadar=yes\r\n" +
					"[Map]\r\n" +
					"Size=0,0,48,48\r\n" +
					"LocalSize=2,4,44,40\r\n" +
					"[Countries]\r\n" +
					"0=Americans\r\n" +
					"1=Russians\r\n" +
					"[Houses]\r\n" +
					"0=Americans\r\n" +
					"1=Russians\r\n" +
					"[Americans]\r\n" +
					"Country=Americans\r\n" +
					"PlayerControl=yes\r\n" +
					"Credits=20\r\n" +
					"[Russians]\r\n" +
					"Country=Russians\r\n" +
					"Credits=20\r\n" +
					"[Waypoints]\r\n" +
					"0=20020\r\n" +
					"1=24024\r\n" +
					"[VariableNames]\r\n" +
					"0=ReinforcementsArrived,0\r\n" +
					"[TaskForces]\r\n" +
					"0=TF01\r\n" +
					"[TF01]\r\n" +
					"Name=Test Squad\r\n" +
					"0=2,E1\r\n" +
					"[ScriptTypes]\r\n" +
					"0=SC01\r\n" +
					"[SC01]\r\n" +
					"Name=Move Squad\r\n" +
					"0=3,1\r\n" +
					"[TeamTypes]\r\n" +
					"0=TM01\r\n" +
					"[TM01]\r\n" +
					"Name=Alpha Reinforcements\r\n" +
					"House=Americans\r\n" +
					"TaskForce=TF01\r\n" +
					"Script=SC01\r\n" +
					"Waypoint=A\r\n" +
					"[Tags]\r\n" +
					"TG01=0,Start Tag,TR01\r\n" +
					"TG02=0,Win Tag,TR02\r\n" +
					"[Triggers]\r\n" +
					"TR01=Americans,<none>,Start Trigger,0,1,1,1,0\r\n" +
					"TR02=Americans,<none>,Win Trigger,1,1,1,1,0\r\n" +
					"[Events]\r\n" +
					"TR01=1,8,0,0\r\n" +
					"TR02=2,36,0,0,13,0,2\r\n" +
					"[Actions]\r\n" +
					"TR01=6,11,0,Objective 1: Secure the LZ,0,0,0,0,A," +
					"80,0,TM01,0,0,0,0,A,107,0,TM01,0,0,0,0,B," +
					"125,0,GAPOWR,0,0,0,0,B,56,0,0,0,0,0,0,A,53,0,TR02,0,0,0,0,A\r\n" +
					"TR02=1,1,0,0,0,0,0,0,A\r\n";

				var (hash1, fired1, won1, units1, banner1) = RunSyntheticCampaign(modData, WinCampaignIni, ticks: 70, difficulty: "normal");
				var (hash2, fired2, won2, units2, banner2) = RunSyntheticCampaign(modData, WinCampaignIni, ticks: 70, difficulty: "normal");

				Assert.That(won1, Is.EqualTo(WinState.Won), "Expected synthetic campaign Win action to mark player victorious.");
				Assert.That(fired1, Is.GreaterThanOrEqualTo(2), "Expected both TR01 and enabled TR02 to fire.");
				Assert.That(units1, Is.GreaterThanOrEqualTo(5), "Expected 4 reinforced E1 + 1 BuildAt GAPOWR.");
				Assert.That(banner1, Does.Contain("Objective 1"));

				// Strict determinism verification across two independent runs
				Assert.That(hash2, Is.EqualTo(hash1), "Campaign runtime SyncStateHash must be 100% deterministic.");
				Assert.That(fired2, Is.EqualTo(fired1));
				Assert.That(won2, Is.EqualTo(won1));
				Assert.That(units2, Is.EqualTo(units1));
				Assert.That(banner2, Is.EqualTo(banner1));

				// 2. Defeat mission: MissionTimerSet (2s) + TimerStart + SetTimerText -> MissionTimerExpired -> Lose
				const string LoseCampaignIni =
					"[Basic]\r\n" +
					"Name=Synthetic Lose Test\r\n" +
					"Player=Americans\r\n" +
					"[Map]\r\n" +
					"Size=0,0,48,48\r\n" +
					"LocalSize=2,4,44,40\r\n" +
					"[Countries]\r\n" +
					"0=Americans\r\n" +
					"[Houses]\r\n" +
					"0=Americans\r\n" +
					"[Americans]\r\n" +
					"Country=Americans\r\n" +
					"PlayerControl=yes\r\n" +
					"[Tags]\r\n" +
					"TG01=0,Init Timer,TR01\r\n" +
					"TG02=0,Expire Lose,TR02\r\n" +
					"[Triggers]\r\n" +
					"TR01=Americans,<none>,Start Timer,0,1,1,1,0\r\n" +
					"TR02=Americans,<none>,Timer Expired,0,1,1,1,0\r\n" +
					"[Events]\r\n" +
					"TR01=1,8,0,0\r\n" +
					"TR02=1,14,0,0\r\n" +
					"[Actions]\r\n" +
					"TR01=3,103,0,Countdown,0,0,0,0,A,27,0,2,0,0,0,0,A,23,0,0,0,0,0,0,A\r\n" +
					"TR02=1,2,0,0,0,0,0,0,A\r\n";

				var (_, loseFired, loseState, _, _) = RunSyntheticCampaign(modData, LoseCampaignIni, ticks: 80, difficulty: "normal");
				Assert.That(loseFired, Is.GreaterThanOrEqualTo(2));
				Assert.That(loseState, Is.EqualTo(WinState.Lost), "Expected MissionTimerExpired + Lose action to defeat player.");
			}
			finally
			{
				modData?.Dispose();
				Game.ModData = null;
				Game.Sound?.Dispose();
				Game.Sound = null;
				Platform.SetSupportDirForTests(prevSupportDir);
				Platform.SetEngineDirForTests(prevEngineDir);
				try
				{
					if (Directory.Exists(tempSupportDir))
						Directory.Delete(tempSupportDir, true);
				}
				catch
				{
				}
			}
		}

		[Test]
		public void CampaignRetailTriggerEventActionAndScriptParity()
		{
			var engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null);

			var prevEngineDir = Platform.SetEngineDirForTests(engineDir);
			var tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-camp-parity-" + Guid.NewGuid().ToString("N"));
			var prevSupportDir = Platform.SetSupportDirForTests(tempSupportDir);

			ModData modData = null;
			try
			{
				SetupHeadlessEnvironment();
				var mods = new InstalledMods([Path.Combine(engineDir, "mods")], []);
				modData = new ModData(mods["ra2"], mods);
				Game.ModData = modData;
				OpenRA.Widgets.ChromeMetrics.Initialize(modData);
				modData.MapCache.LoadMaps(modData);
				Game.Sound.Initialize(modData.SoundLoaders, modData.DefaultFileSystem);

				// 1. Progress GlobalVariables persistence
				var progress = RA2CampaignProgress.Load();
				progress.SetGlobalVariables("ra2-allied", [3, 7, 12]);
				progress.Save();
				var reloadedProgress = RA2CampaignProgress.Load();
				int[] expectedGlobals = [3, 7, 12];
				Assert.That(reloadedProgress.GetGlobalVariables("ra2-allied"), Is.EquivalentTo(expectedGlobals));

				// 2. Superweapon key matching parity (A129/A132/S55/S56/C5/C6)
				Assert.That(RA2CampaignRuntime.MatchesSuperWeaponKey("NukeSpecial", "NukePowerInfoOrder"), Is.True);
				Assert.That(RA2CampaignRuntime.MatchesSuperWeaponKey("NukeSpecial", "CrateNukePower"), Is.False);
				Assert.That(RA2CampaignRuntime.MatchesSuperWeaponKey("IronCurtainSpecial", "IronCurtainPowerInfoOrder"), Is.True);
				Assert.That(RA2CampaignRuntime.MatchesSuperWeaponKey("LightningStormSpecial", "WeatherControlDevice"), Is.True);
				Assert.That(RA2CampaignRuntime.MatchesSuperWeaponKey("ChronoSphereSpecial", "Chronoshift"), Is.True);
				Assert.That(RA2CampaignRuntime.MatchesSuperWeaponKey("NukeSpecial", "IronCurtainPowerInfoOrder"), Is.False);

				// 3. Chained triggers (AttachedTriggerId) share Tag without force-firing, E14 does NOT false-fire before timer start,
				//    E44 exact attacker + MindControl without E41, E01 entered, E60/E61 global, E25 house 0 vs enemy,
				//    A016 AllowWinBlocks counter, A061/A062 power toggle, A081 WakeupGroup, A101 ShroudAroundWaypoint,
				//    A106 SetTechLevel, A115 FlashCameo, A128 TeleportAllUnits, A135/136/137, A139 RadarOutage,
				//    S17 ChangeScript, S34 RevealAroundTeam, S41 Unpanic, S42 ChangeFacing.
				const string ParityIni =
					"[Basic]\r\n" +
					"Name=Retail Parity Test\r\n" +
					"Player=Americans\r\n" +
					"FreeRadar=yes\r\n" +
					"HomeCell=98\r\n" +
					"[Map]\r\n" +
					"Size=0,0,48,48\r\n" +
					"LocalSize=2,4,44,40\r\n" +
					"[Countries]\r\n" +
					"0=Americans\r\n" +
					"1=Russians\r\n" +
					"[Houses]\r\n" +
					"0=Americans\r\n" +
					"1=Russians\r\n" +
					"[Americans]\r\n" +
					"Country=Americans\r\n" +
					"PlayerControl=yes\r\n" +
					"Credits=20\r\n" +
					"[Russians]\r\n" +
					"Country=Russians\r\n" +
					"Credits=20\r\n" +
					"[Waypoints]\r\n" +
					"0=20020\r\n" +
					"1=28028\r\n" +
					"98=20020\r\n" +
					"[VariableNames]\r\n" +
					"0=ChainedDamaged,0\r\n" +
					"1=ChainedKilled,0\r\n" +
					"2=TimerExpiredFalseFire,0\r\n" +
					"3=AttackedByRussians,0\r\n" +
					"4=EnteredMonument,0\r\n" +
					"5=ScriptSwitchedOk,0\r\n" +
					"6=GlobalTechExists,0\r\n" +
					"7=BuiltUnitFalseFire,0\r\n" +
					"[TaskForces]\r\n" +
					"0=TF01\r\n" +
					"[TF01]\r\n" +
					"Name=Script Switch Squad\r\n" +
					"0=1,E1\r\n" +
					"[ScriptTypes]\r\n" +
					"0=SC00\r\n" +
					"1=SC01\r\n" +
					"[SC00]\r\n" +
					"Name=Initial Script\r\n" +
					"0=34,6\r\n" +
					"1=19,0\r\n" +
					"2=41,0\r\n" +
					"3=42,2\r\n" +
					"4=17,1\r\n" +
					"[SC01]\r\n" +
					"Name=Target Script\r\n" +
					"0=39,5\r\n" +
					"[TeamTypes]\r\n" +
					"0=TM01\r\n" +
					"[TM01]\r\n" +
					"Name=Script Team\r\n" +
					"House=Americans\r\n" +
					"TaskForce=TF01\r\n" +
					"Script=SC00\r\n" +
					"Waypoint=A\r\n" +
					"[Tags]\r\n" +
					"TG_CHAIN=0,Chain Tag,TR_DMG\r\n" +
					"TG_TIMER=0,Timer Tag,TR_TIMER\r\n" +
					"TG_ENTER=0,Enter Tag,TR_ENTER\r\n" +
					"TG_AW1=0,AllowWin1 Tag,TR_AW1\r\n" +
					"TG_AW2=0,AllowWin2 Tag,TR_AW2\r\n" +
					"TG_PWR=0,Power Tag,TR_PWR_OFF\r\n" +
					"TG_ACT=0,Actions Tag,TR_ACTIONS\r\n" +
					"TG_TECH=0,Tech Exists Tag,TR_TECH\r\n" +
					"TG_BUILD=0,Build FalseFire Tag,TR_BUILD\r\n" +
					"[Triggers]\r\n" +
					"TR_DMG=Americans,TR_KILL,OnDamaged,0,1,1,1,0\r\n" +
					"TR_KILL=Americans,TR_ATK,OnKilled,0,1,1,1,0\r\n" +
					"TR_ATK=Americans,<none>,OnAttackedByRussians,0,1,1,1,0\r\n" +
					"TR_TIMER=Americans,<none>,OnTimerExpired,0,1,1,1,0\r\n" +
					"TR_ENTER=Americans,<none>,OnEntered,0,1,1,1,0\r\n" +
					"TR_AW1=Americans,<none>,AllowWin1,0,1,1,1,0\r\n" +
					"TR_AW2=Americans,<none>,AllowWin2,1,1,1,1,0\r\n" +
					"TR_PWR_OFF=Americans,<none>,PowerOff,0,1,1,1,0\r\n" +
					"TR_PWR_ON=Americans,<none>,PowerOn,1,1,1,1,0\r\n" +
					"TR_ACTIONS=Americans,<none>,RunActions,0,1,1,1,0\r\n" +
					"TR_TECH=Americans,<none>,CheckGlobalTech,0,1,1,1,0\r\n" +
					"TR_BUILD=Americans,<none>,CheckBuildE1,0,1,1,1,0\r\n" +
					"[Events]\r\n" +
					"TR_DMG=1,41,0,0\r\n" +
					"TR_KILL=1,48,0,0\r\n" +
					"TR_ATK=1,44,0,1\r\n" +
					"TR_TIMER=1,14,0,0\r\n" +
					"TR_ENTER=1,1,0,0\r\n" +
					"TR_AW1=1,8,0,0\r\n" +
					"TR_AW2=1,13,0,999\r\n" +
					"TR_PWR_OFF=1,13,0,1\r\n" +
					"TR_PWR_ON=1,8,0,0\r\n" +
					"TR_ACTIONS=1,8,0,0\r\n" +
					"TR_TECH=1,60,2,1,GAPOWR\r\n" +
					"TR_BUILD=1,21,0,0\r\n" +
					"[Actions]\r\n" +
					"TR_DMG=1,56,0,0,0,0,0,0,A\r\n" +
					"TR_KILL=1,56,0,1,0,0,0,0,A\r\n" +
					"TR_ATK=1,56,0,3,0,0,0,0,A\r\n" +
					"TR_TIMER=1,56,0,2,0,0,0,0,A\r\n" +
					"TR_ENTER=1,56,0,4,0,0,0,0,A\r\n" +
					"TR_AW1=1,16,0,0,0,0,0,0,A\r\n" +
					"TR_AW2=1,16,0,0,0,0,0,0,A\r\n" +
					"TR_PWR_OFF=1,61,0,0,0,0,0,0,A\r\n" +
					"TR_PWR_ON=1,62,0,0,0,0,0,0,A\r\n" +
					"TR_ACTIONS=8,80,0,TM01,0,0,0,0,A,139,0,45,0,0,0,0,A,115,0,GAPOWR,0,0,0,0,60," +
					"137,0,0,0,0,0,0,B,135,0,0,0,0,0,0,B,35,0,9,0,0,0,0,A,106,0,E1,0,0,0,0,11,81,0,5,0,0,0,0,A\r\n" +
					"TR_TECH=1,56,0,6,0,0,0,0,A\r\n" +
					"TR_BUILD=1,56,0,7,0,0,0,0,A\r\n";

				RunSyntheticCampaignWithCallback(modData, ParityIni, "normal", (world, orderManager, runtime) =>
				{
					var americans = world.Players.First(p => p.InternalName == "Americans");
					var russians = world.Players.First(p => p.InternalName == "Russians");
					var cellA = new CPos(24, 24);
					var cellB = new CPos(28, 28);

					// Spawn a tagged subject actor for chained triggers (TR_DMG -> TR_KILL -> TR_ATK)
					var subject = world.CreateActor("e1", [new OwnerInit(americans), new LocationInit(cellA)]);
					runtime.AttachTag(subject, "TG_CHAIN");

					// Spawn a Russian power plant so global E60 (TechTypeExists GAPOWR) fires across houses
					var enemyPower = world.CreateActor("gapowr", [new OwnerInit(russians), new LocationInit(cellB), new SkipMakeAnimsInit()]);
					runtime.AttachTag(enemyPower, "TG_PWR");

					// Spawn a monument building for E01 (EnteredBy)
					var monument = world.CreateActor("gapowr", [new OwnerInit(americans), new LocationInit(new CPos(20, 28)), new SkipMakeAnimsInit()]);
					runtime.AttachTag(monument, "TG_ENTER");

					// Verify initial AllowWinBlocksRemaining == 2 (TR_AW1 + TR_AW2)
					Assert.That(runtime.AllowWinBlocksRemaining, Is.EqualTo(2));

					// Tick 15 ticks: TR_ACTIONS, TR_AW1, TR_TECH fire; TR_TIMER (E14) MUST NOT fire!
					TickWorld(world, orderManager, 15);
					Assert.That(runtime.GetLocalVariable(2), Is.False, "E14 MissionTimerExpired must NOT fire before any timer starts.");
					Assert.That(runtime.GetLocalVariable(6), Is.True, "E60 TechTypeExists must count across all houses.");
					Assert.That(runtime.GetLocalVariable(7), Is.False, "Script-spawned reinforcement E1 must NOT trigger E21 BuildInfantryType.");
					Assert.That(runtime.AllowWinBlocksRemaining, Is.EqualTo(1), "Firing 1 of 2 AllowWin triggers must leave 1 block remaining.");
					Assert.That(runtime.MissionEnded, Is.False);
					Assert.That(runtime.RadarBlackoutTicks, Is.GreaterThan(0), "A139 CreateRadarOutage must set RadarBlackoutTicks.");
					Assert.That(runtime.FlashingCameoActor, Is.EqualTo("gapowr"), "A115 FlashCameo must set FlashingCameoActor.");
					Assert.That(runtime.GetHouseBaseCenter("Americans"), Is.Not.Null, "A137 SetBaseCenter must record house base center.");
					Assert.That(runtime.GetHousePreferredTargetCell("Americans"), Is.Not.Null, "A135 SetPreferredTargetCell must record target cell.");
					Assert.That(runtime.GetHousePreferredTargetType("Americans"), Is.EqualTo(9), "A035 SetPreferredTarget must record QuarryType.");

					// S17 ChangeScript executed on TM01 -> SC01 -> S39 SetLocal(5)
					TickWorld(world, orderManager, 40);
					Assert.That(runtime.GetLocalVariable(5), Is.True, "S17 ChangeScript(1) must switch team to SC01 and set Local 5.");

					// A061 TurnOffBuilding fired at 1s (tick 25) -> enemyPower should now have 0 power output
					var russianPm = russians.PlayerActor.Trait<PowerManager>();
					Assert.That(russianPm.PowerProvided, Is.EqualTo(0), "A061 TurnOffBuilding must power down attached power plant.");

					// Test MindControl -> E44 AttackedByHouse(Russians) WITHOUT triggering E41 FirstDamaged or E48 Killed!
					runtime.NotifyActorAttackedBy(subject, russians);
					TickWorld(world, orderManager, 2);
					Assert.That(runtime.GetLocalVariable(3), Is.True, "Chained TR_ATK (E44) must share TG_CHAIN and fire on MindControl.");
					Assert.That(runtime.GetLocalVariable(0), Is.False, "MindControl E44 must NOT trigger E41 FirstDamaged.");
					Assert.That(runtime.GetLocalVariable(1), Is.False, "Firing chained TR_ATK must NOT force-fire TR_KILL.");

					// Now inflict non-lethal damage -> TR_DMG fires, TR_KILL MUST NOT be force-fired!
					subject.InflictDamage(world.WorldActor, new Damage(10));
					TickWorld(world, orderManager, 2);
					Assert.That(runtime.GetLocalVariable(0), Is.True, "TR_DMG (E41) must fire on damage.");
					Assert.That(runtime.GetLocalVariable(1), Is.False, "Chained TR_KILL (E48) must NOT be force-fired when TR_DMG fires.");

					// Now kill subject -> chained TR_KILL fires independently!
					subject.Kill(world.WorldActor);
					TickWorld(world, orderManager, 2);
					Assert.That(runtime.GetLocalVariable(1), Is.True, "Chained TR_KILL (E48) must fire when attached actor is killed.");

					// Test E01 EnteredBy via NotifyActorEntered (Garrison/Capture/Engineer Repair)
					var eng = world.CreateActor("e1", [new OwnerInit(americans), new LocationInit(cellA)]);
					runtime.NotifyActorEntered(monument, eng);
					TickWorld(world, orderManager, 2);
					Assert.That(runtime.GetLocalVariable(4), Is.True, "E01 EnteredBy must fire on NotifyActorEntered.");

					// Test A101 ShroudAroundCell unexplores explored cells (pick an empty in-bounds cell with no friendly vision)
					var shroudCell = new MPos(34, 60).ToCPos(world.Map);
					Assert.That(world.Map.Contains(shroudCell), Is.True);
					Assert.That(americans.Shroud.IsExplored(shroudCell), Is.False);
					runtime.RevealAroundCell(shroudCell, 4);
					TickWorld(world, orderManager, 1);
					Assert.That(americans.Shroud.IsExplored(shroudCell), Is.True);
					runtime.ShroudAroundCell(shroudCell, 4);
					TickWorld(world, orderManager, 1);
					Assert.That(americans.Shroud.IsExplored(shroudCell), Is.False, "A101 ShroudAroundCell must reshroud cells.");

					// Test TryTeleportActorToCell (A128 / S56)
					var teleportDest = new MPos(24, 48).ToCPos(world.Map);
					Assert.That(runtime.TryTeleportActorToCell(eng, teleportDest, playChronoEffects: false), Is.True);
					Assert.That(eng.Location, Is.EqualTo(teleportDest));
				});
			}
			finally
			{
				modData?.Dispose();
				Game.ModData = null;
				Game.Sound?.Dispose();
				Game.Sound = null;
				Platform.SetSupportDirForTests(prevSupportDir);
				Platform.SetEngineDirForTests(prevEngineDir);
				try
				{
					if (Directory.Exists(tempSupportDir))
						Directory.Delete(tempSupportDir, true);
				}
				catch
				{
				}
			}
		}

		[Test]
		public void HighlightingCheerAndShroudScriptingParityWorks()
		{
			var engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null);

			var prevEngineDir = Platform.SetEngineDirForTests(engineDir);
			var tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-camp-hcs-" + Guid.NewGuid().ToString("N"));
			var prevSupportDir = Platform.SetSupportDirForTests(tempSupportDir);

			ModData modData = null;
			try
			{
				SetupHeadlessEnvironment();
				var mods = new InstalledMods([Path.Combine(engineDir, "mods")], []);
				modData = new ModData(mods["ra2"], mods);
				Game.ModData = modData;
				OpenRA.Widgets.ChromeMetrics.Initialize(modData);
				modData.MapCache.LoadMaps(modData);
				Game.Sound.Initialize(modData.SoundLoaders, modData.DefaultFileSystem);
				var defaultTables = RA2CampaignRetailTables.GetOrLoad(null, isYurisRevenge: false);
				Assert.That(defaultTables.RevealTriggerRadius, Is.EqualTo(9));
				Assert.That(defaultTables.FlashFrameTime, Is.EqualTo(7));

				const string CustomRadiusIni =
					"[Map]\r\nSize=0,0,48,96\r\n" +
					"[General]\r\nRevealTriggerRadius=14\r\n" +
					"[Basic]\r\nName=Radius Test\r\nPlayer=Americans\r\n";
				using (var ms = new MemoryStream(Encoding.Latin1.GetBytes(CustomRadiusIni)))
				{
					var parsed = CampaignMissionData.Parse(new IniFile(ms), defaultTables, MapGridType.RectangularIsometric);
					Assert.That(parsed.RevealTriggerRadius, Is.EqualTo(14));
				}

				// 2. Build a two-island map separated by a wide Water channel (V = 42..52)
				// and test A104 (completed team flash), A115 (cameo flash + IProductionIconFlashProvider),
				// A131 (building flash), A017 (RevealTriggerRadius=9), A018 (connected-zone BFS flood-fill),
				// A051 (ReshroudMap + discovery reset), S34 (multi-member reveal), and Lua shroud/cheer/flash APIs.
				const string ParityHcsIni =
					"[Map]\r\n" +
					"Size=0,0,48,96\r\n" +
					"LocalSize=4,10,40,76\r\n" +
					"[Basic]\r\n" +
					"Name=Highlight Cheer Shroud Parity\r\n" +
					"Player=Americans\r\n" +
					"[Houses]\r\n" +
					"0=Americans\r\n" +
					"1=Russians\r\n" +
					"[Americans]\r\n" +
					"Country=Americans\r\n" +
					"Allies=Americans\r\n" +
					"[Russians]\r\n" +
					"Country=Russians\r\n" +
					"Allies=Russians\r\n" +
					"[Waypoints]\r\n" +
					"0=24024\r\n" +
					"1=68024\r\n" +
					"[TaskForces]\r\n" +
					"0=TF_DONE\r\n" +
					"1=TF_SCOUT\r\n" +
					"[TF_DONE]\r\n" +
					"Name=DoneTeam\r\n" +
					"0=2,E1\r\n" +
					"[TF_SCOUT]\r\n" +
					"Name=ScoutTeam\r\n" +
					"0=2,E1\r\n" +
					"[ScriptTypes]\r\n" +
					"0=SC_DONE\r\n" +
					"1=SC_REVEAL\r\n" +
					"[SC_DONE]\r\n" +
					"Name=QuickNoOp\r\n" +
					"0=24,0\r\n" +
					"[SC_REVEAL]\r\n" +
					"Name=RevealMulti\r\n" +
					"0=34,4\r\n" +
					"[TeamTypes]\r\n" +
					"0=TM_DONE\r\n" +
					"1=TM_SCOUT\r\n" +
					"[TM_DONE]\r\n" +
					"Name=CompletedFlashTeam\r\n" +
					"House=Americans\r\n" +
					"TaskForce=TF_DONE\r\n" +
					"Script=SC_DONE\r\n" +
					"Waypoint=A\r\n" +
					"Reinforce=yes\r\n" +
					"[TM_SCOUT]\r\n" +
					"Name=ScoutRevealTeam\r\n" +
					"House=Americans\r\n" +
					"TaskForce=TF_SCOUT\r\n" +
					"Script=SC_REVEAL\r\n" +
					"Waypoint=B\r\n" +
					"Reinforce=yes\r\n" +
					"[Tags]\r\n" +
					"TG_INIT=0,Init,TR_INIT\r\n" +
					"TG_FLASH=0,FlashCompleted,TR_FLASH\r\n" +
					"TG_DISC=2,Rediscover,TR_DISC\r\n" +
					"[Triggers]\r\n" +
					"TR_INIT=Americans,<none>,Init,0,1,1,1,0\r\n" +
					"TR_FLASH=Americans,<none>,FlashAfterDone,0,1,1,1,0\r\n" +
					"TR_DISC=Americans,<none>,DiscoverTarget,0,1,1,1,0\r\n" +
					"[Events]\r\n" +
					"TR_INIT=1,8,0,0\r\n" +
					"TR_FLASH=1,13,0,2\r\n" +
					"TR_DISC=1,4,0,0\r\n" +
					"[Actions]\r\n" +
					"TR_INIT=3,80,0,TM_DONE,0,0,0,0,A,115,0,GAPOWR,0,0,0,0,60,131,0,GAPOWR,0,0,0,0,60\r\n" +
					"TR_FLASH=1,104,0,TM_DONE,0,0,0,0,90\r\n" +
					"TR_DISC=1,56,0,0,0,0,0,0,A\r\n";

				RunSyntheticCampaignWithCallback(
					modData,
					ParityHcsIni,
					"normal",
					(world, orderManager, runtime) =>
					{
						var americans = world.Players.First(p => p.InternalName == "Americans");
						var russians = world.Players.First(p => p.InternalName == "Russians");

						// Place a building on Island A to verify A131 FlashBuildingsOfType
						var islandACell = new MPos(20, 24).ToCPos(world.Map);
						var islandBCell = new MPos(20, 68).ToCPos(world.Map);
						var powerPlant = world.CreateActor("gapowr", [new OwnerInit(americans), new LocationInit(islandACell), new SkipMakeAnimsInit()]);

						// Place a tagged Russian building deep on Island B (shrouded initially) for A051 re-discovery testing
						var enemyTarget = world.CreateActor("gapowr", [new OwnerInit(russians), new LocationInit(islandBCell), new SkipMakeAnimsInit()]);
						runtime.AttachTag(enemyTarget, "TG_DISC");

						// Tick 5: TR_INIT fires (spawns TM_DONE, fires A115 FlashCameo GAPOWR for 60 retail frames = 100 ticks, fires A131 on gapowr)
						TickWorld(world, orderManager, 5);
						Assert.That(runtime.IsActorFlashing(powerPlant), Is.True, "A131 must flash matching buildings.");
						Assert.That(runtime.IsProductionIconFlashing("gapowr"), Is.True, "A115 must activate IProductionIconFlashProvider for gapowr.");
						Assert.That(runtime.FlashingCameoTicks, Is.GreaterThanOrEqualTo(90), "A115 60 retail frames must scale to 100 OpenRA ticks (15 FPS -> 25 TPS).");

						// Verify ProductionIconFlashManager on Player works independently for Lua/non-campaign maps
						var playerFlashMgr = americans.PlayerActor.Trait<ProductionIconFlashManager>();
						playerFlashMgr.Flash("e1", 10);
						Assert.That(playerFlashMgr.IsProductionIconFlashing("e1"), Is.True);

						// Advance 60 ticks so TM_DONE finishes its S24 NoOp script and is removed from activeTeams,
						// then TR_FLASH fires at 2s (tick 50) and MUST still flash TM_DONE's living members!
						TickWorld(world, orderManager, 60);
						Assert.That(playerFlashMgr.IsProductionIconFlashing("e1"), Is.False, "Player cameo flash timer must expire cleanly.");

						var americanInfantry = world.Actors.Where(a => !a.IsDead && a.IsInWorld && a.Owner == americans && a.Info.Name == "e1").ToList();
						Assert.That(americanInfantry.Count, Is.EqualTo(2), "TM_DONE must have spawned 2 E1 members.");
						Assert.That(americanInfantry.All(runtime.IsActorFlashing), Is.True,
							"A104 FlashTeam must flash living team members even after their movement script has completed.");

						// Test A018 RevealZoneForPlayer: flood-fill Island A without leaking across the water channel to Island B!
						americans.Shroud.ResetExploration();
						TickWorld(world, orderManager, 1);
						Assert.That(americans.Shroud.IsExplored(islandBCell), Is.False, "Island B must start shrouded.");

						var islandAFarEdge = new MPos(10, 34).ToCPos(world.Map);
						var zoneCells = RA2CampaignRuntime.RevealZoneForPlayer(world, americans, islandACell);
						TickWorld(world, orderManager, 1);
						Assert.That(zoneCells, Is.GreaterThan(50), "RevealZoneForPlayer must flood-fill the entire Island A land zone.");
						Assert.That(americans.Shroud.IsExplored(islandAFarEdge), Is.True, "Far corner of Island A must be revealed by RevealZone.");
						Assert.That(americans.Shroud.IsExplored(islandBCell), Is.False, "RevealZone on Island A must NOT leak across the water channel to Island B.");

						// Test A051 ReshroudMap + re-discovery: reveal Island B -> E04 fires (Local 0 = true),
						// clear Local 0, reshroud map -> re-reveal Island B -> E04 fires AGAIN cleanly!
						RA2CampaignRuntime.RevealCircleForPlayer(world, americans, islandBCell, 3);
						TickWorld(world, orderManager, 2);
						Assert.That(runtime.GetLocalVariable(0), Is.True, "E04 DiscoveredByPlayer must fire when Island B building is revealed.");

						runtime.SetLocalVariable(0, false);
						runtime.ReshroudHumanPlayerMap();
						TickWorld(world, orderManager, 2);
						Assert.That(americans.Shroud.IsExplored(islandBCell), Is.False, "ReshroudHumanPlayerMap must unexplore Island B.");
						Assert.That(runtime.GetLocalVariable(0), Is.False);

						RA2CampaignRuntime.RevealCircleForPlayer(world, americans, islandBCell, 3);
						TickWorld(world, orderManager, 2);
						Assert.That(runtime.GetLocalVariable(0), Is.True, "Re-discovering a reshrouded tagged actor must fire E04 again.");

						// Test Lua scripting properties directly (RA2ShroudPlayerProperties + RA2CampaignPlayerProperties)
						var shroudProps = new RA2ShroudPlayerProperties(null, americans);
						shroudProps.ReshroudMap();
						TickWorld(world, orderManager, 1);
						Assert.That(americans.Shroud.IsExplored(islandBCell), Is.False);
						shroudProps.RevealShroud(islandBCell, 4);
						TickWorld(world, orderManager, 1);
						Assert.That(americans.Shroud.IsExplored(islandBCell), Is.True);
						shroudProps.ShroudArea(islandBCell, 4);
						TickWorld(world, orderManager, 1);
						Assert.That(americans.Shroud.IsExplored(islandBCell), Is.False);
						shroudProps.RevealAll();
						TickWorld(world, orderManager, 1);
						Assert.That(americans.Shroud.IsExplored(islandBCell), Is.True);

						var campProps = new RA2CampaignPlayerProperties(null, americans);
						campProps.FlashCameo("gapile", 30);
						Assert.That(playerFlashMgr.IsProductionIconFlashing("gapile"), Is.True);
						Assert.That(runtime.IsProductionIconFlashing("gapile"), Is.True);
					},
					customizeTerrain: (terrainInfo, tiles, height) =>
					{
						// Paint a wide Water channel (MPos V = 42..52) separating Island A (top) and Island B (bottom)
						var waterTemplate = terrainInfo.Templates.Values
							.First(t => t.TilesCount > 0 && t[0] != null
								&& terrainInfo.TerrainTypes[t[0].TerrainType].Type.Equals("Water", StringComparison.OrdinalIgnoreCase));
						var waterTile = new TerrainTile(waterTemplate.Id, 0);
						for (var u = 0; u < tiles.Size.Width; u++)
						{
							for (var v = 42; v <= 52; v++)
								tiles[new MPos(u, v)] = waterTile;
						}
					});
			}
			finally
			{
				modData?.Dispose();
				Game.ModData = null;
				Game.Sound?.Dispose();
				Game.Sound = null;
				Platform.SetSupportDirForTests(prevSupportDir);
				Platform.SetEngineDirForTests(prevEngineDir);
				try
				{
					if (Directory.Exists(tempSupportDir))
						Directory.Delete(tempSupportDir, true);
				}
				catch
				{
				}
			}
		}

		[Test]
		public void RetailTechnoIndicesAndInfantryCheerAnimationsHaveFullParity()
		{
			var engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null);

			var retailDir = Path.Combine(engineDir, ".home", "Content", "ra2");
			if (!File.Exists(Path.Combine(retailDir, "ra2.mix")) || !File.Exists(Path.Combine(retailDir, "ra2md.mix")))
				Assert.Ignore("Local retail RA2/YR archives are not present; skipping.");

			var prevEngineDir = Platform.SetEngineDirForTests(engineDir);
			var tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-camp-cheer-" + Guid.NewGuid().ToString("N"));
			var prevSupportDir = Platform.SetSupportDirForTests(tempSupportDir);
			var prevRetailEnv = Environment.GetEnvironmentVariable("NURA2_RETAIL_DIR");
			Environment.SetEnvironmentVariable("NURA2_RETAIL_DIR", retailDir);

			ModData ra2ModData = null;
			ModData yrModData = null;
			try
			{
				SetupHeadlessEnvironment();
				var mods = new InstalledMods([Path.Combine(engineDir, "mods")], []);
				ra2ModData = new ModData(mods["ra2"], mods);
				Game.ModData = ra2ModData;
				OpenRA.Widgets.ChromeMetrics.Initialize(ra2ModData);
				ra2ModData.MapCache.LoadMaps(ra2ModData);
				Game.Sound.Initialize(ra2ModData.SoundLoaders, ra2ModData.DefaultFileSystem);
				var ra2Tables = RA2CampaignRetailTables.GetOrLoad(ra2ModData, isYurisRevenge: false);
				Assert.That(ra2Tables.RevealTriggerRadius, Is.EqualTo(9));
				Assert.That(ra2Tables.ResolveTechnoType("0"), Is.EqualTo("gapowr"));
				Assert.That(ra2Tables.ResolveTechnoType("1"), Is.EqualTo("garefn"));
				Assert.That(ra2Tables.ResolveTechnoType("3"), Is.EqualTo("gapile"));
				Assert.That(ra2Tables.ResolveTechnoType("11"), Is.EqualTo("nahand"));
				Assert.That(ra2Tables.ResolveTechnoType("320"), Is.EqualTo("aegis"));
				Assert.That(ra2Tables.ResolveTechnoType("324"), Is.EqualTo("sqd"));
				Assert.That(ra2Tables.ResolveTechnoType("364"), Is.EqualTo("e1"));
				Assert.That(ra2Tables.ResolveTechnoType("367"), Is.EqualTo("engineer"));
				Assert.That(ra2Tables.ResolveTechnoType("391"), Is.EqualTo("sengineer"));
				Assert.That(ra2Tables.ResolveTechnoType("BFRT"), Is.EqualTo("bfrt"));

				// 2. Verify all key RA2 infantry sequences define valid cheer (and swim-cheer) animations,
				// and test live WithInfantryBody.TryPlayCheerAnimation, CheerManager AllToCheer order,
				// deployed GI skip, and A113 Cheer on a headless simulation with real infantry sprites intact
				const string CheerMissionIni =
					"[Map]\r\n" +
					"Size=0,0,48,96\r\n" +
					"LocalSize=4,10,40,76\r\n" +
					"[Basic]\r\n" +
					"Name=Cheer Test\r\n" +
					"Player=Americans\r\n" +
					"[Houses]\r\n" +
					"0=Americans\r\n" +
					"1=Russians\r\n" +
					"[Americans]\r\n" +
					"Country=Americans\r\n" +
					"Allies=Americans\r\n" +
					"[Russians]\r\n" +
					"Country=Russians\r\n" +
					"Allies=Russians\r\n" +
					"[Tags]\r\n" +
					"TG_CHEER=0,DoCheer,TR_CHEER\r\n" +
					"[Triggers]\r\n" +
					"TR_CHEER=Americans,<none>,CheerAt1s,0,1,1,1,0\r\n" +
					"[Events]\r\n" +
					"TR_CHEER=1,13,0,1\r\n" +
					"[Actions]\r\n" +
					"TR_CHEER=1,113,0,0,0,0,0,0,A\r\n";

				var ra2ExpectedCheerImages = new[]
				{
					"e1", "e2", "engineer", "seal", "tany", "ccomand", "ptroop",
					"jumpjet", "cleg", "yuri", "yuripr", "deso", "flakt", "ivan", "spy", "snipe", "shk"
				};

				RunSyntheticCampaignWithCallback(
					ra2ModData,
					CheerMissionIni,
					"normal",
					(world, orderManager, runtime) =>
					{
						foreach (var img in ra2ExpectedCheerImages)
						{
							Assert.That(world.Map.Sequences.HasSequence(img, "cheer"), Is.True,
								$"RA2 infantry image `{img}` must define a `cheer` sequence.");
							var seq = world.Map.Sequences.GetSequence(img, "cheer");
							Assert.That(seq.Length, Is.GreaterThan(0), $"RA2 `{img}.cheer` must have frames.");
						}

						Assert.That(world.Map.Sequences.HasSequence("seal", "swim-cheer"), Is.True);
						Assert.That(world.Map.Sequences.HasSequence("tany", "swim-cheer"), Is.True);

						var americans = world.Players.First(p => p.InternalName == "Americans");
						var russians = world.Players.First(p => p.InternalName == "Russians");
						var standingCell = new MPos(20, 24).ToCPos(world.Map);
						var enemyCell = new MPos(34, 70).ToCPos(world.Map);
						_ = world.CreateActor("gapowr", [new OwnerInit(americans), new LocationInit(new MPos(14, 24).ToCPos(world.Map)), new SkipMakeAnimsInit()]);
						_ = world.CreateActor("gapowr", [new OwnerInit(russians), new LocationInit(new MPos(28, 70).ToCPos(world.Map)), new SkipMakeAnimsInit()]);
						var standingGi = world.CreateActor("e1", [new OwnerInit(americans), new LocationInit(standingCell), new OpenRA.Mods.Common.SubCellInit(world.ActorMap.FreeSubCell(standingCell))]);
						var enemyGi = world.CreateActor("e1", [new OwnerInit(russians), new LocationInit(enemyCell), new OpenRA.Mods.Common.SubCellInit(world.ActorMap.FreeSubCell(enemyCell))]);
						foreach (var at in standingGi.TraitsImplementing<AutoTarget>())
							at.SetStance(standingGi, UnitStance.HoldFire);
						foreach (var at in enemyGi.TraitsImplementing<AutoTarget>())
							at.SetStance(enemyGi, UnitStance.HoldFire);

						var body = standingGi.TraitsImplementing<WithInfantryBody>().First();
						var animField = typeof(WithInfantryBody).GetField("DefaultAnimation", BindingFlags.Instance | BindingFlags.NonPublic);
						Assert.That(animField, Is.Not.Null);
						var anim = (OpenRA.Graphics.Animation)animField.GetValue(body);

						void AdvanceAnim(int ticks)
						{
							for (var i = 0; i < ticks; i++)
								anim.Tick();
						}

						// Direct Actor.Cheer() via Lua property plays cheer sequence
						var cheerProps = new RA2CheerActorProperties(null, standingGi);
						Assert.That(cheerProps.Cheer(), Is.True, "Idle standing E1 must start cheering.");
						Assert.That(anim.CurrentSequence.Name, Is.EqualTo("cheer"));

						// Advance animation until cheer completes and returns to stand (before 1s = tick 25)
						AdvanceAnim(40);
						Assert.That(anim.CurrentSequence.Name, Is.EqualTo("stand"),
							$"Before TickWorld: act={standingGi.CurrentActivity?.GetType().Name}, mv={standingGi.Trait<Mobile>().CurrentMovementTypes}");
						TickWorld(world, orderManager, 20);
						Assert.That(anim.CurrentSequence.Name, Is.EqualTo("stand"),
							$"After TickWorld(20): act={standingGi.CurrentActivity?.GetType().Name}, mv={standingGi.Trait<Mobile>().CurrentMovementTypes}");

						// Tick past 1s (tick 25) -> A113 Cheer trigger fires and makes standing E1 cheer!
						TickWorld(world, orderManager, 8);
						Assert.That(anim.CurrentSequence.Name, Is.EqualTo("cheer"), "A113 Cheer must animate player's infantry.");

						// Finish cheer + wait out cooldown, then verify deterministic AllToCheer order on CheerManager
						AdvanceAnim(40);
						TickWorld(world, orderManager, 80);
						Assert.That(anim.CurrentSequence.Name, Is.Not.EqualTo("cheer"));
						var cheerMgr = americans.PlayerActor.Trait<CheerManager>();
						var prevCheerTick = cheerMgr.LastCheerTick;
						world.IssueOrder(new Order(CheerManager.OrderName, americans.PlayerActor, false));
						TickWorld(world, orderManager, 8);
						Assert.That(cheerMgr.LastCheerTick, Is.GreaterThan(prevCheerTick), "AllToCheer order must resolve on CheerManager.");
						Assert.That(anim.CurrentSequence.Name, Is.EqualTo("cheer"), "AllToCheer order must trigger infantry cheer.");

						// Also verify deployed GI skips cheer (WithInfantryBody disabled while deployed)
						AdvanceAnim(40);
						var deploy = standingGi.Trait<GrantConditionOnDeploy>();
						deploy.Deploy();
						TickWorld(world, orderManager, 20);
						Assert.That(CheerManager.TryCheerActor(standingGi), Is.False, "Deployed GI must not play standing cheer animation.");
					},
					stripSyntheticActorSprites: false,
					loadSprites: true);

				// 3. Verify YR tables & YR-specific infantry cheer sequences
				yrModData = new ModData(mods["yr"], mods);
				Game.ModData = yrModData;
				OpenRA.Widgets.ChromeMetrics.Initialize(yrModData);
				yrModData.MapCache.LoadMaps(yrModData);
				Game.Sound.Initialize(yrModData.SoundLoaders, yrModData.DefaultFileSystem);
				var yrTables = RA2CampaignRetailTables.GetOrLoad(yrModData, isYurisRevenge: true);
				Assert.That(yrTables.RevealTriggerRadius, Is.EqualTo(9));
				Assert.That(yrTables.ResolveTechnoType("GAROBO"), Is.EqualTo("garobo"));
				RunSyntheticCampaignWithCallback(
					yrModData,
					CheerMissionIni,
					"normal",
					(world, orderManager, runtime) =>
					{
						foreach (var img in new[] { "init", "brute", "ggi", "boris", "virus", "yurix" })
						{
							Assert.That(world.Map.Sequences.HasSequence(img, "cheer"), Is.True,
								$"YR infantry image `{img}` must define a `cheer` sequence.");
							var seq = world.Map.Sequences.GetSequence(img, "cheer");
							Assert.That(seq.Length, Is.GreaterThan(0), $"YR `{img}.cheer` must have frames.");
						}
					},
					stripSyntheticActorSprites: false,
					loadSprites: true);
			}
			finally
			{
				yrModData?.Dispose();
				ra2ModData?.Dispose();
				Game.ModData = null;
				Game.Sound?.Dispose();
				Game.Sound = null;
				Environment.SetEnvironmentVariable("NURA2_RETAIL_DIR", prevRetailEnv);
				Platform.SetSupportDirForTests(prevSupportDir);
				Platform.SetEngineDirForTests(prevEngineDir);
				try
				{
					if (Directory.Exists(tempSupportDir))
						Directory.Delete(tempSupportDir, true);
				}
				catch
				{
				}
			}
		}

		[Test]
		public void RetailBaseRA2CampaignsLoadAll26MissionsCleanly()
		{
			var engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null);

			var retailDir = Path.Combine(engineDir, ".home", "Content", "ra2");
			if (!File.Exists(Path.Combine(retailDir, "maps01.mix")) || !File.Exists(Path.Combine(retailDir, "maps02.mix")))
				Assert.Ignore("Local retail RA2 campaign archives (maps01.mix, maps02.mix) are not present; skipping.");

			var prevEngineDir = Platform.SetEngineDirForTests(engineDir);
			var tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-camp-ra2-" + Guid.NewGuid().ToString("N"));
			var prevSupportDir = Platform.SetSupportDirForTests(tempSupportDir);
			var prevRetailEnv = Environment.GetEnvironmentVariable("NURA2_RETAIL_DIR");
			Environment.SetEnvironmentVariable("NURA2_RETAIL_DIR", retailDir);

			ModData ra2ModData = null;
			try
			{
				SetupHeadlessEnvironment();
				var mods = new InstalledMods([Path.Combine(engineDir, "mods")], []);
				ra2ModData = new ModData(mods["ra2"], mods);
				Game.ModData = ra2ModData;

				var sw = Stopwatch.StartNew();
				ra2ModData.MapCache.LoadMaps(ra2ModData);
				sw.Stop();

				var missionsByFile = ra2ModData.MapCache
					.Where(m => m.Status == MapStatus.Available && m.Visibility.HasFlag(MapVisibility.MissionSelector))
					.ToDictionary(m => Path.GetFileName(m.Path), StringComparer.OrdinalIgnoreCase);

				TestContext.Out.WriteLine($"Base RA2: loaded {missionsByFile.Count} campaign missions in {sw.ElapsedMilliseconds} ms.");

				// Verify retail global tables (ai.ini, sound.ini [SoundList], rules.ini weapons/animations) loaded
				var retailTables = RA2CampaignRetailTables.GetOrLoad(ra2ModData, isYurisRevenge: false);
				Assert.That(retailTables.SoundList.Length, Is.GreaterThan(50), "Expected ordered [SoundList] from retail sound.ini.");
				Assert.That(retailTables.WeaponTypes.Length, Is.GreaterThan(20), "Expected weapon definitions from retail rules.ini.");
				Assert.That(retailTables.GlobalTaskForces.Count, Is.GreaterThan(50), "Expected global TaskForces from retail ai.ini.");
				Assert.That(retailTables.GlobalScripts.Count, Is.GreaterThan(20), "Expected global ScriptTypes from retail ai.ini.");
				Assert.That(retailTables.GlobalTeamTypes.Count, Is.GreaterThan(50), "Expected global TeamTypes from retail ai.ini.");
				Assert.That(retailTables.GlobalAITriggers.Count, Is.GreaterThan(50), "Expected global AITriggerTypes from retail ai.ini.");

				foreach (var entry in RA2CampaignCatalog.BaseRA2Missions)
				{
					Assert.That(missionsByFile.TryGetValue(entry.MapFilename, out var preview), Is.True,
						$"Missing base RA2 campaign mission `{entry.MapFilename}` ({entry.DefaultTitle}).");

					var png = preview.Preview;
					Assert.That(png, Is.Not.Null, $"Mission `{entry.MapFilename}` failed to render preview PNG.");
					Assert.That(png.Width, Is.GreaterThan(0));
					Assert.That(png.Height, Is.GreaterThan(0));

					using var map = preview.ToMap();
					Assert.That(map.InvalidCustomRules, Is.False,
						$"Mission `{entry.MapFilename}` had invalid custom rules: {map.InvalidCustomRulesException}");
					Assert.That(map.Package.Contains("campaign.ini"), Is.True, $"Mission `{entry.MapFilename}` missing campaign.ini.");

					var runtimeInfo = map.Rules.Actors[SystemActors.World].TraitInfoOrDefault<RA2CampaignRuntimeInfo>();
					Assert.That(runtimeInfo, Is.Not.Null, $"Mission `{entry.MapFilename}` missing RA2CampaignRuntime.");
					Assert.That(runtimeInfo.MissionFilename, Is.EqualTo(entry.MapFilename).IgnoreCase);

					var missionData = map.Rules.Actors[SystemActors.World].TraitInfoOrDefault<MissionDataInfo>();
					Assert.That(missionData, Is.Not.Null, $"Mission `{entry.MapFilename}` missing MissionData.");
					Assert.That(string.IsNullOrWhiteSpace(missionData.Briefing), Is.False);

					if (!string.IsNullOrEmpty(runtimeInfo.Theme))
					{
						var playlistInfo = map.Rules.Actors[SystemActors.World].TraitInfoOrDefault<MusicPlaylistInfo>();
						Assert.That(playlistInfo, Is.Not.Null, $"Mission `{entry.MapFilename}` missing MusicPlaylist.");
						Assert.That(string.IsNullOrEmpty(playlistInfo.StartingMusic), Is.False,
							$"Mission `{entry.MapFilename}` Theme `{runtimeInfo.Theme}` failed to resolve to MusicPlaylist.StartingMusic.");
						Assert.That(map.Rules.Music.ContainsKey(playlistInfo.StartingMusic), Is.True,
							$"Mission `{entry.MapFilename}` StartingMusic `{playlistInfo.StartingMusic}` missing from rules.");
					}

					if (entry.MapFilename.Equals("all12s.map", StringComparison.OrdinalIgnoreCase))
					{
						Assert.That(string.IsNullOrEmpty(missionData.WinVideo), Is.False, "Expected WinVideo (A13_f01e) on all12s.map.");
						Assert.That(string.IsNullOrEmpty(missionData.PostWinVideo), Is.False, "Expected PostWinVideo (A13_f02e) on all12s.map.");
					}

					var playablePlayers = map.PlayerDefinitions
						.Select(n => FieldLoader.Load<PlayerReference>(n.Value))
						.Where(p => p.Playable)
						.ToList();
					Assert.That(playablePlayers.Count, Is.EqualTo(1), $"Mission `{entry.MapFilename}` must have exactly 1 playable human player.");
					string[] expectedFactions = entry.Track == RA2CampaignTrack.Soviet
						? ["russia", "cuba", "libya", "iraq"]
						: ["america", "korea", "france", "germany", "england"];
					Assert.That(expectedFactions, Does.Contain(playablePlayers[0].Faction),
						$"Mission `{entry.MapFilename}` ({entry.Track}) playable `{playablePlayers[0].Name}` had wrong faction `{playablePlayers[0].Faction}`.");

					foreach (var actorInfo in map.Rules.Actors.Values)
						Assert.DoesNotThrow(() => actorInfo.TraitsInConstructOrder(), $"Actor `{actorInfo.Name}` broken on `{entry.MapFilename}`.");
				}
			}
			finally
			{
				ra2ModData?.Dispose();
				Game.ModData = null;
				Game.Sound?.Dispose();
				Game.Sound = null;
				Environment.SetEnvironmentVariable("NURA2_RETAIL_DIR", prevRetailEnv);
				Platform.SetSupportDirForTests(prevSupportDir);
				Platform.SetEngineDirForTests(prevEngineDir);
				try
				{
					if (Directory.Exists(tempSupportDir))
						Directory.Delete(tempSupportDir, true);
				}
				catch
				{
				}
			}
		}

		[Test]
		public void RetailYurisRevengeCampaignsAndCoopLoadAll24MissionsCleanly()
		{
			var engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null);

			var retailDir = Path.Combine(engineDir, ".home", "Content", "ra2");
			if (!File.Exists(Path.Combine(retailDir, "mapsmd03.mix")) || !File.Exists(Path.Combine(retailDir, "multimd.mix")))
				Assert.Ignore("Local retail YR campaign archives (mapsmd03.mix, multimd.mix) are not present; skipping.");

			var prevEngineDir = Platform.SetEngineDirForTests(engineDir);
			var tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-camp-yr-" + Guid.NewGuid().ToString("N"));
			var prevSupportDir = Platform.SetSupportDirForTests(tempSupportDir);
			var prevRetailEnv = Environment.GetEnvironmentVariable("NURA2_RETAIL_DIR");
			Environment.SetEnvironmentVariable("NURA2_RETAIL_DIR", retailDir);

			ModData yrModData = null;
			try
			{
				SetupHeadlessEnvironment();
				var mods = new InstalledMods([Path.Combine(engineDir, "mods")], []);
				yrModData = new ModData(mods["yr"], mods);
				Game.ModData = yrModData;

				var sw = Stopwatch.StartNew();
				yrModData.MapCache.LoadMaps(yrModData);
				sw.Stop();

				var byFile = yrModData.MapCache
					.Where(m => m.Status == MapStatus.Available)
					.GroupBy(m => Path.GetFileName(m.Path), StringComparer.OrdinalIgnoreCase)
					.ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

				TestContext.Out.WriteLine($"Yuri's Revenge: indexed {byFile.Count} maps in {sw.ElapsedMilliseconds} ms.");

				var yrRetailTables = RA2CampaignRetailTables.GetOrLoad(yrModData, isYurisRevenge: true);
				Assert.That(yrRetailTables.SoundList.Length, Is.GreaterThan(50), "Expected ordered [SoundList] from retail soundmd.ini.");
				Assert.That(yrRetailTables.GlobalTeamTypes.Count, Is.GreaterThan(50), "Expected global TeamTypes from retail aimd.ini.");
				Assert.That(yrRetailTables.GlobalAITriggers.Count, Is.GreaterThan(50), "Expected global AITriggerTypes from retail aimd.ini.");

				// Verify all 14 YR single-player campaign missions
				foreach (var entry in RA2CampaignCatalog.YurisRevengeMissions)
				{
					Assert.That(byFile.TryGetValue(entry.MapFilename, out var preview), Is.True,
						$"Missing YR campaign mission `{entry.MapFilename}` ({entry.DefaultTitle}).");
					Assert.That(preview.Visibility.HasFlag(MapVisibility.MissionSelector), Is.True);

					var png = preview.Preview;
					Assert.That(png, Is.Not.Null, $"YR mission `{entry.MapFilename}` failed preview PNG.");

					using var map = preview.ToMap();
					Assert.That(map.InvalidCustomRules, Is.False,
						$"YR mission `{entry.MapFilename}` had invalid custom rules: {map.InvalidCustomRulesException}");
					Assert.That(map.Package.Contains("campaign.ini"), Is.True);
					var runtimeInfo = map.Rules.Actors[SystemActors.World].TraitInfoOrDefault<RA2CampaignRuntimeInfo>();
					Assert.That(runtimeInfo, Is.Not.Null);

					if (!string.IsNullOrEmpty(runtimeInfo.Theme))
					{
						var playlistInfo = map.Rules.Actors[SystemActors.World].TraitInfoOrDefault<MusicPlaylistInfo>();
						Assert.That(playlistInfo, Is.Not.Null, $"YR mission `{entry.MapFilename}` missing MusicPlaylist.");
						Assert.That(string.IsNullOrEmpty(playlistInfo.StartingMusic), Is.False,
							$"YR mission `{entry.MapFilename}` Theme `{runtimeInfo.Theme}` failed to resolve to MusicPlaylist.StartingMusic.");
						Assert.That(map.Rules.Music.ContainsKey(playlistInfo.StartingMusic), Is.True,
							$"YR mission `{entry.MapFilename}` StartingMusic `{playlistInfo.StartingMusic}` missing from rules.");
					}

					// Verify YR map-local cloned actors are registered cleanly on missions that use them
					if (entry.MapFilename.Equals("all01umd.map", StringComparison.OrdinalIgnoreCase))
						Assert.That(map.Rules.Actors.ContainsKey("capowr01"), Is.True, "Expected map-local custom actor capowr01 on all01umd.map.");
					if (entry.MapFilename.Equals("sov01umd.map", StringComparison.OrdinalIgnoreCase))
						Assert.That(map.Rules.Actors.ContainsKey("dnoaa"), Is.True, "Expected map-local custom actor dnoaa on sov01umd.map.");
					if (entry.MapFilename.Equals("sov06lmd.map", StringComparison.OrdinalIgnoreCase))
						Assert.That(map.Rules.Actors.ContainsKey("calunr01"), Is.True, "Expected Lunar Lander calunr01 on sov06lmd.map.");

					var playablePlayers = map.PlayerDefinitions
						.Select(n => FieldLoader.Load<PlayerReference>(n.Value))
						.Where(p => p.Playable)
						.ToList();
					Assert.That(playablePlayers.Count, Is.EqualTo(1), $"YR mission `{entry.MapFilename}` must have exactly 1 playable human player.");
					string[] expectedFactions = entry.Track == RA2CampaignTrack.Soviet
						? ["russia", "cuba", "libya", "iraq"]
						: ["america", "korea", "france", "germany", "england"];
					Assert.That(expectedFactions, Does.Contain(playablePlayers[0].Faction),
						$"YR mission `{entry.MapFilename}` ({entry.Track}) playable `{playablePlayers[0].Name}` had wrong faction `{playablePlayers[0].Faction}`.");

					foreach (var actorInfo in map.Rules.Actors.Values)
						Assert.DoesNotThrow(() => actorInfo.TraitsInConstructOrder(), $"Actor `{actorInfo.Name}` broken on `{entry.MapFilename}`.");
				}

				// Verify all 10 YR cooperative campaign missions
				foreach (var entry in RA2CampaignCatalog.YurisRevengeCoopMissions)
				{
					Assert.That(byFile.TryGetValue(entry.MapFilename, out var preview), Is.True,
						$"Missing YR co-op mission `{entry.MapFilename}` ({entry.DefaultTitle}).");
					Assert.That(preview.Visibility.HasFlag(MapVisibility.Lobby), Is.True,
						$"Co-op mission `{entry.MapFilename}` must be selectable in Skirmish/Multiplayer lobby.");
					Assert.That(preview.Categories, Does.Contain(RA2CampaignCatalog.CooperativeCategory));

					var png = preview.Preview;
					Assert.That(png, Is.Not.Null);

					using var map = preview.ToMap();
					Assert.That(map.InvalidCustomRules, Is.False,
						$"YR co-op `{entry.MapFilename}` had invalid custom rules: {map.InvalidCustomRulesException}");
					var runtimeInfo = map.Rules.Actors[SystemActors.World].TraitInfoOrDefault<RA2CampaignRuntimeInfo>();
					Assert.That(runtimeInfo, Is.Not.Null);
					Assert.That(runtimeInfo.IsCooperative, Is.True);

					foreach (var actorInfo in map.Rules.Actors.Values)
						Assert.DoesNotThrow(() => actorInfo.TraitsInConstructOrder(), $"Actor `{actorInfo.Name}` broken on `{entry.MapFilename}`.");
				}
			}
			finally
			{
				yrModData?.Dispose();
				Game.ModData = null;
				Game.Sound?.Dispose();
				Game.Sound = null;
				Environment.SetEnvironmentVariable("NURA2_RETAIL_DIR", prevRetailEnv);
				Platform.SetSupportDirForTests(prevSupportDir);
				Platform.SetEngineDirForTests(prevEngineDir);
				try
				{
					if (Directory.Exists(tempSupportDir))
						Directory.Delete(tempSupportDir, true);
				}
				catch
				{
				}
			}
		}

		[Test]
		public void RetailCampaignSimulationSoakAndDeterminismCheck()
		{
			var engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null);

			var retailDir = Path.Combine(engineDir, ".home", "Content", "ra2");
			if (!File.Exists(Path.Combine(retailDir, "maps01.mix"))
				|| !File.Exists(Path.Combine(retailDir, "maps02.mix"))
				|| !File.Exists(Path.Combine(retailDir, "mapsmd03.mix")))
				Assert.Ignore("Local retail campaign archives are not present; skipping simulation soak test.");

			var prevEngineDir = Platform.SetEngineDirForTests(engineDir);
			var tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-camp-soak-" + Guid.NewGuid().ToString("N"));
			var prevSupportDir = Platform.SetSupportDirForTests(tempSupportDir);
			var prevRetailEnv = Environment.GetEnvironmentVariable("NURA2_RETAIL_DIR");
			Environment.SetEnvironmentVariable("NURA2_RETAIL_DIR", retailDir);

			ModData ra2ModData = null;
			ModData yrModData = null;
			try
			{
				SetupHeadlessEnvironment();
				var mods = new InstalledMods([Path.Combine(engineDir, "mods")], []);

				ra2ModData = new ModData(mods["ra2"], mods);
				Game.ModData = ra2ModData;
				OpenRA.Widgets.ChromeMetrics.Initialize(ra2ModData);
				ra2ModData.MapCache.LoadMaps(ra2ModData);
				Game.Sound.Initialize(ra2ModData.SoundLoaders, ra2ModData.DefaultFileSystem);

				// Soak RA2 Boot Camp, Allied 1 (twice for determinism), and Soviet 1
				var (all01HashA, all01FiredA, all01Total) = SoakRetailMission(ra2ModData, "all01t.map", ticks: 260);
				var (all01HashB, all01FiredB, _) = SoakRetailMission(ra2ModData, "all01t.map", ticks: 260);
				TestContext.Out.WriteLine($"all01t.map: {all01FiredA}/{all01Total} triggers fired in 260 ticks (hash={all01HashA}).");
				Assert.That(all01Total, Is.GreaterThan(10));
				Assert.That(all01FiredA, Is.GreaterThan(0), "Expected opening triggers on all01t.map to fire.");
				Assert.That(all01HashB, Is.EqualTo(all01HashA), "all01t.map SyncStateHash must match identically across runs.");
				Assert.That(all01FiredB, Is.EqualTo(all01FiredA));

				var (_, trn01Fired, trn01Total) = SoakRetailMission(ra2ModData, "trn01t.map", ticks: 200);
				TestContext.Out.WriteLine($"trn01t.map: {trn01Fired}/{trn01Total} triggers fired in 200 ticks.");
				Assert.That(trn01Fired, Is.GreaterThan(0));

				var (_, sov01Fired, sov01Total) = SoakRetailMission(ra2ModData, "sov01t.map", ticks: 200);
				TestContext.Out.WriteLine($"sov01t.map: {sov01Fired}/{sov01Total} triggers fired in 200 ticks.");
				Assert.That(sov01Fired, Is.GreaterThan(0));

				ra2ModData.Dispose();
				ra2ModData = null;

				// Soak YR Allied 1, Soviet 1, and Co-op 1
				yrModData = new ModData(mods["yr"], mods);
				Game.ModData = yrModData;
				OpenRA.Widgets.ChromeMetrics.Initialize(yrModData);
				yrModData.MapCache.LoadMaps(yrModData);
				Game.Sound.Initialize(yrModData.SoundLoaders, yrModData.DefaultFileSystem);

				var (_, yrAll01Fired, yrAll01Total) = SoakRetailMission(yrModData, "all01umd.map", ticks: 200);
				TestContext.Out.WriteLine($"all01umd.map: {yrAll01Fired}/{yrAll01Total} triggers fired in 200 ticks.");
				Assert.That(yrAll01Fired, Is.GreaterThan(0));

				var (_, yrSov01Fired, yrSov01Total) = SoakRetailMission(yrModData, "sov01umd.map", ticks: 200);
				TestContext.Out.WriteLine($"sov01umd.map: {yrSov01Fired}/{yrSov01Total} triggers fired in 200 ticks.");
				Assert.That(yrSov01Fired, Is.GreaterThan(0));

				var (_, coopFired, coopTotal) = SoakRetailMission(yrModData, "c1a01md.map", ticks: 150);
				TestContext.Out.WriteLine($"c1a01md.map (Co-op): {coopFired}/{coopTotal} triggers fired in 150 ticks.");
				Assert.That(coopTotal, Is.GreaterThanOrEqualTo(0));
			}
			finally
			{
				yrModData?.Dispose();
				ra2ModData?.Dispose();
				Game.ModData = null;
				Game.Sound?.Dispose();
				Game.Sound = null;
				Environment.SetEnvironmentVariable("NURA2_RETAIL_DIR", prevRetailEnv);
				Platform.SetSupportDirForTests(prevSupportDir);
				Platform.SetEngineDirForTests(prevEngineDir);
				try
				{
					if (Directory.Exists(tempSupportDir))
						Directory.Delete(tempSupportDir, true);
				}
				catch
				{
				}
			}
		}

		static (int SyncHash, int FiredCount, int TotalTriggers) SoakRetailMission(ModData modData, string mapFilename, int ticks)
		{
			var preview = modData.MapCache.First(m =>
				m.Status == MapStatus.Available
				&& string.Equals(Path.GetFileName(m.Path), mapFilename, StringComparison.OrdinalIgnoreCase));

			using var rawMap = preview.ToMap();
			Assert.That(rawMap.InvalidCustomRules, Is.False, $"Map `{mapFilename}` had invalid custom rules: {rawMap.InvalidCustomRulesException}");

			using var headlessPkg = BuildHeadlessMapPackage(modData, rawMap, stripSyntheticActorSprites: false);
			using var map = new Map(modData, headlessPkg);
			Assert.That(map.InvalidCustomRules, Is.False, $"Headless map `{mapFilename}` had invalid custom rules: {map.InvalidCustomRulesException}");
			map.Sequences.LoadSprites();

			var (world, orderManager, prevOm) = StartHeadlessCampaignWorld(modData, map, "normal");
			try
			{
				var runtime = world.WorldActor.TraitOrDefault<RA2CampaignRuntime>();
				Assert.That(runtime, Is.Not.Null);
				Assert.That(runtime.IsLoaded, Is.True);

				TickWorld(world, orderManager, ticks);
				return (runtime.SyncStateHash, runtime.FiredTriggerCount, runtime.TotalTriggerCount);
			}
			finally
			{
				world.Dispose();
				orderManager.Dispose();
				GameOrderManagerField.SetValue(null, prevOm);
			}
		}

		static (int SyncHash, int FiredCount, WinState HumanWinState, int HumanActors, string BannerText) RunSyntheticCampaign(
			ModData modData,
			string campaignIni,
			int ticks,
			string difficulty)
		{
			var result = (0, 0, WinState.Undefined, 0, "");
			RunSyntheticCampaignWithCallback(modData, campaignIni, difficulty, (world, orderManager, runtime) =>
			{
				TickWorld(world, orderManager, ticks);
				var human = world.Players.First(p => p.InternalName == "Americans");
				var humanActors = world.Actors.Count(a => !a.IsDead && a.IsInWorld && a.Owner == human);
				result = (runtime.SyncStateHash, runtime.FiredTriggerCount, human.WinState, humanActors, runtime.ActiveBannerText ?? "");
			});

			return result;
		}

		static void RunSyntheticCampaignWithCallback(
			ModData modData,
			string campaignIni,
			string difficulty,
			Action<World, OrderManager, RA2CampaignRuntime> scenario,
			Action<ITemplatedTerrainInfo, CellLayer<TerrainTile>, CellLayer<byte>> customizeTerrain = null,
			bool stripSyntheticActorSprites = true,
			bool loadSprites = false)
		{
			const string RulesYaml =
				"World:\r\n" +
				"\t-MapStartingLocations:\r\n" +
				"\t-RA2SpawnStartingUnits:\r\n" +
				"\t-CrateSpawner:\r\n" +
				"\t-TimeLimitManager:\r\n" +
				"\tRA2CampaignRuntime:\r\n" +
				"\t\tMissionFilename: synthetic.map\r\n" +
				"\t\tFreeRadar: true\r\n" +
				"\tScriptLobbyDropdown@difficulty:\r\n" +
				"\t\tID: difficulty\r\n" +
				"\t\tLabel: dropdown-difficulty.label\r\n" +
				"\t\tValues:\r\n" +
				"\t\t\teasy: options-difficulty.easy\r\n" +
				"\t\t\tnormal: options-difficulty.normal\r\n" +
				"\t\t\thard: options-difficulty.hard\r\n" +
				"\t\tDefault: normal\r\n" +
				"Player:\r\n" +
				"\tRA2CampaignPlayerHook:\r\n";

			var terrainInfo = (ITemplatedTerrainInfo)modData.DefaultTerrainInfo["TEMPERATE"];
			var grid = modData.GetOrCreate<MapGrid>();
			var mapSize = new Size(48, 96);
			var tiles = new CellLayer<TerrainTile>(grid.Type, mapSize);
			var height = new CellLayer<byte>(grid.Type, mapSize);
			var resources = new CellLayer<ResourceTile>(grid.Type, mapSize);
			tiles.Clear(terrainInfo.DefaultTerrainTile);
			customizeTerrain?.Invoke(terrainInfo, tiles, height);

			var bounds = new Rectangle(4, 10, 40, 76);
			var players = new List<MiniYamlNode>
			{
				new("PlayerReference@Neutral", FieldSaver.SaveDifferences(new PlayerReference
				{
					Name = "Neutral",
					OwnsWorld = true,
					NonCombatant = true,
					Playable = false,
					Faction = "Random"
				}, new PlayerReference())),
				new("PlayerReference@Americans", FieldSaver.SaveDifferences(new PlayerReference
				{
					Name = "Americans",
					Playable = true,
					Required = true,
					AllowBots = false,
					LockFaction = true,
					LockColor = true,
					LockSpawn = true,
					LockTeam = true,
					Faction = "america",
					Color = Color.Blue,
					Enemies = ["Russians"]
				}, new PlayerReference())),
				new("PlayerReference@Russians", FieldSaver.SaveDifferences(new PlayerReference
				{
					Name = "Russians",
					Playable = false,
					AllowBots = false,
					LockFaction = true,
					LockColor = true,
					LockSpawn = true,
					LockTeam = true,
					Faction = "russia",
					Color = Color.Red,
					Enemies = ["Americans"]
				}, new PlayerReference())),
			};

			var bin = EncodeMinimalMapBin(mapSize, tiles, height, resources);
			var mapYamlNodes = new List<MiniYamlNode>
			{
				new("MapFormat", "12"),
				new("RequiresMod", modData.Manifest.Id),
				new("Title", "Synthetic Campaign Test"),
				new("Author", "nuRA2 Tests"),
				new("Tileset", "TEMPERATE"),
				new("MapSize", FieldSaver.FormatValue(new int2(mapSize.Width, mapSize.Height))),
				new("Bounds", FieldSaver.FormatValue(bounds)),
				new("Visibility", "MissionSelector"),
				new("Categories", "Allied Campaign"),
				new("Players", new MiniYaml("", players)),
				new("Actors", new MiniYaml("", [])),
				new("Rules", "rules.yaml")
			};

			var files = new Dictionary<string, byte[]>
			{
				["map.yaml"] = Encoding.UTF8.GetBytes(mapYamlNodes.WriteToString()),
				["map.bin"] = bin,
				["rules.yaml"] = Encoding.UTF8.GetBytes(RulesYaml),
				["campaign.ini"] = Encoding.Latin1.GetBytes(campaignIni)
			};

			using var rawPkg = new InMemoryReadOnlyPackage("synthetic.map", files);
			using var rawMap = new Map(modData, rawPkg);
			Assert.That(rawMap.InvalidCustomRules, Is.False, $"Synthetic map invalid rules: {rawMap.InvalidCustomRulesException}");

			using var headlessPkg = BuildHeadlessMapPackage(modData, rawMap, stripSyntheticActorSprites: stripSyntheticActorSprites);
			using var map = new Map(modData, headlessPkg);
			Assert.That(map.InvalidCustomRules, Is.False, $"Headless synthetic map invalid rules: {map.InvalidCustomRulesException}");
			if (loadSprites)
				map.Sequences.LoadSprites();

			var (world, orderManager, prevOm) = StartHeadlessCampaignWorld(modData, map, difficulty);
			try
			{
				var runtime = world.WorldActor.Trait<RA2CampaignRuntime>();
				Assert.That(runtime.IsLoaded, Is.True);
				scenario(world, orderManager, runtime);
			}
			finally
			{
				world.Dispose();
				orderManager.Dispose();
				GameOrderManagerField.SetValue(null, prevOm);
			}
		}

		static InMemoryReadOnlyPackage BuildHeadlessMapPackage(ModData modData, Map sourceMap, bool stripSyntheticActorSprites)
		{
			var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
			foreach (var name in sourceMap.Package.Contents)
			{
				using var s = sourceMap.Package.GetStream(name);
				if (s == null)
					continue;
				using var ms = new MemoryStream();
				s.CopyTo(ms);
				files[name] = ms.ToArray();
			}

			// Strip GPU/shader-only traits from World and Player so headless NUnit tests can simulate real maps
			var stripWorld = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
			{
				"TerrainRenderer", "VoxelCache", "ModelRenderer", "ResourceRenderer", "ShroudRenderer",
				"TerrainGeometryOverlay", "OrderEffects", "StartGameNotification", "MusicPlaylist",
				"LoadWidgetAtGameStart", "ColorPickerManager", "DebugVisualizations", "CustomTerrainDebugOverlay",
				"WarheadDebugOverlay", "PathFinderOverlay", "HierarchicalPathFinderOverlay",
				"MenuPostProcessEffect", "FlashPostProcessEffect", "SmudgeLayer", "WeatherPaletteEffect"
			};
			var stripPlayer = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
			{
				"ProductionIconOverlayManager", "PlayerRadarTerrain", "PlaceBeacon"
			};

			var sb = new StringBuilder();
			var worldInfo = sourceMap.Rules.Actors[SystemActors.World];
			sb.AppendLine("World:");
			foreach (var ti in worldInfo.TraitInfos<TraitInfo>())
			{
				var n = ti.GetType().Name;
				if (n.EndsWith("Info", StringComparison.Ordinal))
					n = n[..^4];
				if (stripWorld.Contains(n))
				{
					var suffix = string.IsNullOrEmpty(ti.InstanceName) ? "" : "@" + ti.InstanceName;
					sb.Append("\t-").Append(n).Append(suffix).AppendLine(":");
				}
			}

			var playerInfo = sourceMap.Rules.Actors[SystemActors.Player];
			sb.AppendLine("Player:");
			foreach (var ti in playerInfo.TraitInfos<TraitInfo>())
			{
				var n = ti.GetType().Name;
				if (n.EndsWith("Info", StringComparison.Ordinal))
					n = n[..^4];
				if (stripPlayer.Contains(n))
				{
					var suffix = string.IsNullOrEmpty(ti.InstanceName) ? "" : "@" + ti.InstanceName;
					sb.Append("\t-").Append(n).Append(suffix).AppendLine(":");
				}
			}

			// Strip traits that access Game.Renderer.Fonts in their constructors for headless simulation
			sb.AppendLine("^ExistsInWorld:");
			sb.AppendLine("\t-RenderDebugState:");
			foreach (var baseActor in new[] { "^Building", "^Infantry", "^Vehicle", "^Aircraft", "dlph", "sqd" })
			{
				sb.Append(baseActor).AppendLine(":");
				sb.AppendLine("\t-WithTextControlGroupDecoration:");
			}

			// Strip voxel renderers on concrete actors so headless simulation does not need ModelRenderer/GPU
			var voxelInheritSkipAll = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "cdest", "dmisl", "amradr" };
			var voxelInheritOnlySelfRender = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
			{
				"amcv.colorpicker", "pcv", "beag", "cmisl", "vlad", "yhvr"
			};
			var directProductionIconOverlayActors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var rulePath in modData.Manifest.Rules)
			{
				foreach (var node in MiniYaml.FromStream(modData.DefaultFileSystem.Open(rulePath), rulePath))
				{
					if (node.Value.Nodes.Any(c => c.Key == "WithProductionIconOverlay" || c.Key.StartsWith("WithProductionIconOverlay@", StringComparison.Ordinal)))
						directProductionIconOverlayActors.Add(node.Key.ToLowerInvariant());
				}
			}

			foreach (var kv in sourceMap.Rules.Actors)
			{
				if (kv.Key.StartsWith('^') || kv.Key is "world" or "player")
					continue;
				if (voxelInheritSkipAll.Contains(kv.Key))
					continue;

				var voxelTraits = kv.Value.TraitInfos<TraitInfo>()
					.Where(t =>
					{
						var n = t.GetType().Name;
						if (n.EndsWith("Info", StringComparison.Ordinal))
							n = n[..^4];
						if (n == "WithProductionIconOverlay")
							return directProductionIconOverlayActors.Contains(kv.Key);
						if (voxelInheritOnlySelfRender.Contains(kv.Key))
							return n is "RenderVoxels" or "WithTextDecoration";
						return n is "RenderVoxels" or "WithTextDecoration" || n.StartsWith("WithVoxel", StringComparison.Ordinal);
					})
					.ToList();

				if (voxelTraits.Count > 0)
				{
					sb.Append(kv.Key).AppendLine(":");
					foreach (var t in voxelTraits)
					{
						var n = t.GetType().Name;
						if (n.EndsWith("Info", StringComparison.Ordinal))
							n = n[..^4];
						var suffix = string.IsNullOrEmpty(t.InstanceName) ? "" : "@" + t.InstanceName;
						sb.Append("\t-").Append(n).Append(suffix).AppendLine(":");
					}
				}
			}

			// Strip sprite render traits on synthetic test actors (e1, gapowr) so synthetic tests never need LoadSprites
			if (stripSyntheticActorSprites)
			{
				foreach (var kv in sourceMap.Rules.Actors)
				{
					if (kv.Key is "e1" or "gapowr")
					{
						sb.Append(kv.Key).AppendLine(":");
						foreach (var t in kv.Value.TraitInfos<TraitInfo>())
						{
							var n = t.GetType().Name;
							if (n.EndsWith("Info", StringComparison.Ordinal))
								n = n[..^4];
							if (n is "RenderDebugState" or "WithTextControlGroupDecoration" or "WithProductionIconOverlay")
								continue;
							if (n.StartsWith("With", StringComparison.Ordinal)
								|| n.StartsWith("Render", StringComparison.Ordinal)
								|| n is "QuantizeFacingsFromSequence" or "DrawLineToTarget" or "SelectionDecorations" or "SupportPowerChargeBar")
							{
								var suffix = string.IsNullOrEmpty(t.InstanceName) ? "" : "@" + t.InstanceName;
								sb.Append("\t-").Append(n).Append(suffix).AppendLine(":");
							}
						}

						sb.AppendLine("\tBodyOrientation:");
						sb.AppendLine("\t\tQuantizedFacings: 0");
					}
				}
			}

			files["headless-strip.yaml"] = Encoding.UTF8.GetBytes(sb.ToString());

			if (files.TryGetValue("map.yaml", out var mapYamlBytes))
			{
				var nodes = MiniYaml.FromString(Encoding.UTF8.GetString(mapYamlBytes), "map.yaml").ToList();
				var rulesIdx = nodes.FindIndex(n => n.Key == "Rules");
				if (rulesIdx >= 0)
				{
					var cur = nodes[rulesIdx].Value.Value?.Trim();
					var next = string.IsNullOrEmpty(cur) ? "headless-strip.yaml" : cur + ", headless-strip.yaml";
					nodes[rulesIdx] = new MiniYamlNode("Rules", new MiniYaml(next, nodes[rulesIdx].Value.Nodes));
				}
				else
				{
					nodes.Add(new MiniYamlNode("Rules", "headless-strip.yaml"));
				}

				files["map.yaml"] = Encoding.UTF8.GetBytes(nodes.WriteToString());
			}

			return new InMemoryReadOnlyPackage(sourceMap.Package.Name, files);
		}

		static byte[] EncodeMinimalMapBin(
			Size mapSize,
			CellLayer<TerrainTile> tiles,
			CellLayer<byte> height,
			CellLayer<ResourceTile> resources)
		{
			using var ms = new MemoryStream();
			using var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
			w.Write((byte)2); // format version 2
			w.Write((ushort)mapSize.Width);
			w.Write((ushort)mapSize.Height);

			const int HeaderSize = 17;
			var tileBytes = mapSize.Width * mapSize.Height * 3;
			var heightOffset = (uint)(HeaderSize + tileBytes);
			var resOffset = (uint)(heightOffset + mapSize.Width * mapSize.Height);

			w.Write((uint)HeaderSize);
			w.Write(heightOffset);
			w.Write(resOffset);

			for (var x = 0; x < mapSize.Width; x++)
			{
				for (var y = 0; y < mapSize.Height; y++)
				{
					var t = tiles[new MPos(x, y)];
					w.Write(t.Type);
					w.Write(t.Index);
				}
			}

			for (var x = 0; x < mapSize.Width; x++)
				for (var y = 0; y < mapSize.Height; y++)
					w.Write(height[new MPos(x, y)]);

			for (var x = 0; x < mapSize.Width; x++)
			{
				for (var y = 0; y < mapSize.Height; y++)
				{
					var r = resources[new MPos(x, y)];
					w.Write(r.Type);
					w.Write(r.Index);
				}
			}

			return ms.ToArray();
		}

		static (World World, OrderManager OrderManager, OrderManager PreviousOrderManager) StartHeadlessCampaignWorld(
			ModData modData,
			Map map,
			string difficulty)
		{
			var conn = new HeadlessEchoConnection();
			var orderManager = new OrderManager(conn);

			var lobby = new Session();
			lobby.GlobalSettings.Map = map.Uid;
			lobby.GlobalSettings.RandomSeed = 424242;
			lobby.GlobalSettings.GameUid = "campaign-test";
			lobby.GlobalSettings.LobbyOptions["difficulty"] = new Session.LobbyOptionState { Value = difficulty };

			var mapPlayers = new MapPlayers(map.PlayerDefinitions);
			var slotIdx = 0;
			foreach (var pr in mapPlayers.Players.Values)
			{
				if (!pr.Playable)
					continue;

				var slot = new Session.Slot
				{
					PlayerReference = pr.Name,
					AllowBots = pr.AllowBots,
					LockFaction = pr.LockFaction,
					LockColor = pr.LockColor,
					LockTeam = pr.LockTeam,
					LockSpawn = pr.LockSpawn,
					Required = pr.Required
				};
				lobby.Slots[pr.Name] = slot;

				if (slotIdx == 0)
				{
					lobby.Clients.Add(new Session.Client
					{
						Index = 1,
						Name = "Commander",
						Slot = pr.Name,
						Faction = pr.Faction,
						Color = pr.Color,
						Team = pr.Team,
						SpawnPoint = pr.Spawn,
						State = Session.ClientState.Ready,
						IsAdmin = true
					});
				}
				else if (pr.AllowBots)
				{
					lobby.Clients.Add(new Session.Client
					{
						Index = slotIdx + 1,
						Name = $"AI {slotIdx}",
						Slot = pr.Name,
						Bot = "normal",
						Faction = pr.Faction,
						Color = pr.Color,
						Team = pr.Team,
						SpawnPoint = pr.Spawn,
						State = Session.ClientState.Ready
					});
				}

				slotIdx++;
			}

			orderManager.LobbyInfo = lobby;
			var prevOm = (OrderManager)GameOrderManagerField.GetValue(null);
			GameOrderManagerField.SetValue(null, orderManager);

			var world = new World(map, modData, orderManager, WorldType.Regular);
			orderManager.World = world;
			world.LoadComplete(null);
			orderManager.StartGame();

			return (world, orderManager, prevOm);
		}

		static void TickWorld(World world, OrderManager orderManager, int ticks)
		{
			for (var i = 0; i < ticks; i++)
			{
				orderManager.TickImmediate();
				orderManager.TryTick();
				world.Tick();
			}
		}

		static void SetupHeadlessEnvironment()
		{
			Log.AddChannel("perf", null);
			Log.AddChannel("debug", null);
			Log.AddChannel("sound", null);
			Log.AddChannel("graphics", null);
			Log.AddChannel("client", null);

			Game.InitializeSettings(Arguments.Empty);
			Game.Sound?.Dispose();
			Game.Sound = new Sound(new HeadlessPlatform(), new SoundSettings());

			_ = typeof(MobileInfo).Assembly;
			_ = typeof(OpenRA.Mods.Cnc.Traits.Render.RenderVoxelsInfo).Assembly;
			_ = typeof(RA2ExpansionSettings).Assembly;
		}

		sealed class InMemoryReadOnlyPackage : IReadOnlyPackage
		{
			readonly Dictionary<string, byte[]> files;

			public string Name { get; }
			public IEnumerable<string> Contents => files.Keys;

			public InMemoryReadOnlyPackage(string name, Dictionary<string, byte[]> files)
			{
				Name = name;
				this.files = new Dictionary<string, byte[]>(files, StringComparer.OrdinalIgnoreCase);
			}

			public bool Contains(string filename) => files.ContainsKey(filename);
			public Stream GetStream(string filename) => files.TryGetValue(filename, out var bytes) ? new MemoryStream(bytes, writable: false) : null;
			public IReadOnlyPackage OpenPackage(string filename, OpenRA.FileSystem.FileSystem context) => null;
			public void Dispose() { }
		}

		sealed class HeadlessEchoConnection : IConnection
		{
			const int LocalClientId = 1;
			readonly Queue<(int Frame, int SyncHash, ulong DefeatState)> sync = [];
			readonly Queue<(int Frame, OrderPacket Orders)> orders = [];
			readonly Queue<OrderPacket> immediateOrders = [];

			int IConnection.LocalClientId => LocalClientId;

			void IConnection.StartGame() => orders.Enqueue((0, new OrderPacket([])));
			void IConnection.Send(int frame, IEnumerable<Order> o) => orders.Enqueue((frame, new OrderPacket(o)));
			void IConnection.SendImmediate(IEnumerable<Order> o) => immediateOrders.Enqueue(new OrderPacket(o));
			void IConnection.SendSync(int frame, int syncHash, ulong defeatState) => sync.Enqueue((frame, syncHash, defeatState));

			void IConnection.Receive(OrderManager orderManager)
			{
				while (immediateOrders.TryDequeue(out var i))
					orderManager.ReceiveImmediateOrders(LocalClientId, i);
				while (orders.TryDequeue(out var o))
					orderManager.ReceiveOrders(LocalClientId, (o.Frame + 1, o.Orders));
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
			public ISound Play2DStream(Stream stream, int channels, int sampleBits, int sampleRate, bool loop, bool relative, WPos pos, float volume)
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
