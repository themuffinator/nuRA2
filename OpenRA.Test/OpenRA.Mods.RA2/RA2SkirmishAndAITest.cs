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
using OpenRA.Mods.RA2.Traits.BotModules;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2SkirmishAndAITest
	{
		string engineDir;
		string previousEngineDir;
		string previousSupportDir;
		string tempSupportDir;
		string mapTemplateDir;
		ModData modData;
		Ruleset rules;

		[OneTimeSetUp]
		public void OneTimeSetUp()
		{
			engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null, "Could not locate repository root containing mods/ra2.");

			previousEngineDir = Platform.SetEngineDirForTests(engineDir);
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-skirmish-support-" + Guid.NewGuid().ToString("N"));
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

			modData = new ModData(mods["ra2"], mods);
			Game.ModData = modData;
			OpenRA.Widgets.ChromeMetrics.Initialize(modData);
			modData.MapCache.LoadMaps(modData);
			Game.Sound.Initialize(modData.SoundLoaders, modData.DefaultFileSystem);

			rules = modData.DefaultRules;
			mapTemplateDir = SkirmishSim.CreateMapTemplate(modData);
		}

		[OneTimeTearDown]
		public void OneTimeTearDown()
		{
			modData?.Dispose();
			Game.ModData = null;
			Game.Sound?.Dispose();
			Game.Sound = null;
			Platform.SetSupportDirForTests(previousSupportDir);
			Platform.SetEngineDirForTests(previousEngineDir);

			try
			{
				if (!string.IsNullOrEmpty(mapTemplateDir) && Directory.Exists(mapTemplateDir))
					Directory.Delete(mapTemplateDir, true);
				if (!string.IsNullOrEmpty(tempSupportDir) && Directory.Exists(tempSupportDir))
					Directory.Delete(tempSupportDir, true);
			}
			catch
			{
			}
		}

		static string FindEngineDirectory()
		{
			var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (dir != null)
			{
				if (File.Exists(Path.Combine(dir.FullName, "mods", "ra2", "mod.yaml")))
					return dir.FullName;

				dir = dir.Parent;
			}

			return null;
		}

		[TestCase(TestName = "All 7 classic RA2 skirmish game modes and 12 lobby options are exposed with authentic defaults")]
		public void ClassicRA2LobbyOptionsAndGameModesConfigured()
		{
			var worldInfo = rules.Actors[SystemActors.World];
			var playerInfo = rules.Actors[SystemActors.Player];

			var gameModeInfo = worldInfo.TraitInfoOrDefault<RA2GameModeInfo>();
			Assert.That(gameModeInfo, Is.Not.Null, "World must define RA2GameMode.");
			Assert.That(gameModeInfo.DefaultMode, Is.EqualTo("battle"));

			Assert.That(worldInfo.TraitInfoOrDefault<RA2CreateMapPlayersInfo>(), Is.Not.Null);
			Assert.That(worldInfo.TraitInfoOrDefault<RA2SpawnStartingUnitsInfo>(), Is.Not.Null);
			Assert.That(worldInfo.TraitInfoOrDefault<DestroyableBridgesInfo>(), Is.Not.Null);
			Assert.That(worldInfo.TraitInfo<DestroyableBridgesInfo>().CheckboxEnabled, Is.True);

			var mapOptions = worldInfo.TraitInfo<MapOptionsInfo>();
			Assert.That(mapOptions.ShortGameCheckboxEnabled, Is.True);
			Assert.That(mapOptions.TechLevel, Is.EqualTo("unrestricted"));

			var buildRadius = worldInfo.TraitInfo<MapBuildRadiusInfo>();
			Assert.That(buildRadius.AllyBuildRadiusCheckboxEnabled, Is.True);

			var resources = playerInfo.TraitInfo<PlayerResourcesInfo>();
			Assert.That(resources.DefaultCash, Is.EqualTo(10000));
			Assert.That(resources.SelectableCash, Does.Contain(5000));
			Assert.That(resources.SelectableCash, Does.Contain(10000));
			Assert.That(resources.SelectableCash, Does.Contain(50000));

			var checkboxes = playerInfo.TraitInfos<LobbyPrerequisiteCheckboxInfo>().ToDictionary(c => c.ID);
			Assert.That(checkboxes.ContainsKey("superweapons"), Is.True);
			Assert.That(checkboxes["superweapons"].Enabled, Is.True);
			Assert.That(checkboxes.ContainsKey("factundeploy"), Is.True);
			Assert.That(checkboxes["factundeploy"].Enabled, Is.True);
			Assert.That(checkboxes.ContainsKey("multiengineer"), Is.True);
			Assert.That(checkboxes["multiengineer"].Enabled, Is.False);

			// All 10 authentic RA2 Tech Levels must be present.
			var techLevels = playerInfo.TraitInfos<ProvidesTechPrerequisiteInfo>().Select(t => t.Id).ToArray();
			Assert.That(techLevels, Is.EqualTo((string[])["1", "2", "3", "4", "5", "6", "7", "8", "9", "unrestricted"]));

			// Check actual MapPreview lobby options list includes all 7 modes.
			var mapPreview = modData.MapCache.First(m => m.Status == MapStatus.Available && m.Visibility == MapVisibility.Lobby);
			var allOptions = mapPreview.PlayerActorInfo.TraitInfos<ILobbyOptions>()
				.Concat(mapPreview.WorldActorInfo.TraitInfos<ILobbyOptions>())
				.SelectMany(t => t.LobbyOptions(mapPreview))
				.ToDictionary(o => o.Id);

			Assert.That(allOptions.Keys, Does.Contain("gamemode"));
			Assert.That(allOptions["gamemode"].Values.Keys, Is.EquivalentTo(
				(string[])["battle", "freeforall", "meatgrinder", "navalwar", "megawealth", "unholy", "landrush"]));
			Assert.That(allOptions.Keys, Does.Contain("startingcash"));
			Assert.That(allOptions.Keys, Does.Contain("startingunits"));
			Assert.That(allOptions["startingunits"].Values.Keys, Is.EqualTo(
				(string[])["0", "1", "2", "3", "4", "5", "6", "7", "8", "9", "10"]));
			Assert.That(allOptions["startingunits"].DefaultValue, Is.EqualTo("10"));
			Assert.That(allOptions.Keys, Does.Contain("techlevel"));
			Assert.That(allOptions.Keys, Does.Contain("gamespeed"));
			Assert.That(allOptions.Keys, Does.Contain("shortgame"));
			Assert.That(allOptions.Keys, Does.Contain("crates"));
			Assert.That(allOptions.Keys, Does.Contain("superweapons"));
			Assert.That(allOptions.Keys, Does.Contain("factundeploy"));
			Assert.That(allOptions.Keys, Does.Contain("multiengineer"));
			Assert.That(allOptions.Keys, Does.Contain("allybuild"));
			Assert.That(allOptions.Keys, Does.Contain("destroyablebridges"));
		}

		[TestCase(TestName = "Easy, Medium, and Brutal RA2 AI tiers cover naval, air, superweapons, garrisons, and all 9 sub-faction uniques")]
		public void SkirmishAITiersAndRosterCoverageConfigured()
		{
			var playerInfo = rules.Actors[SystemActors.Player];
			var bots = playerInfo.TraitInfos<IBotInfo>().ToArray();
			Assert.That(bots.Select(b => b.Type), Is.EqualTo((string[])["easy", "medium", "brutal"]));

			var baseBuilders = playerInfo.TraitInfos<BaseBuilderBotModuleInfo>().ToArray();
			Assert.That(baseBuilders.Length, Is.EqualTo(3));
			foreach (var bb in baseBuilders)
			{
				Assert.That(bb.CheckForWaterRadius, Is.GreaterThanOrEqualTo(13), "Shipyard Adjacent is 13; AI must scan at least 13 cells for water.");
				Assert.That(bb.BuildingFractions.Keys, Does.Contain("gayard"));
				Assert.That(bb.BuildingFractions.Keys, Does.Contain("nayard"));
				Assert.That(bb.BuildingFractions.Keys, Does.Contain("gaairc"));
				Assert.That(bb.BuildingFractions.Keys, Does.Contain("amradr"));
				Assert.That(bb.BuildingFractions.Keys, Does.Contain("gtgcan"));
				Assert.That(bb.BuildingFractions.Keys, Does.Contain("gaweat"));
				Assert.That(bb.BuildingFractions.Keys, Does.Contain("gacsph"));
				Assert.That(bb.BuildingFractions.Keys, Does.Contain("nairon"));
				Assert.That(bb.BuildingFractions.Keys, Does.Contain("namisl"));
			}

			var unitBuilders = playerInfo.TraitInfos<UnitBuilderBotModuleInfo>().ToArray();
			Assert.That(unitBuilders.Length, Is.EqualTo(3));
			foreach (var ub in unitBuilders)
			{
				// All 9 sub-faction unique units/aircraft + naval + air + heavy armor must be represented
				string[] requiredRoster =
				[
					"tnkd", "snipe", "beag", "terror", "dtruck", "deso", "ttnk",
					"orca", "zep", "jumpjet", "dest", "carrier", "sub", "dred",
					"v3", "sref", "mgtk", "apoc", "cleg"
				];
				foreach (var actor in requiredRoster)
					Assert.That(ub.UnitsToBuild.ContainsKey(actor), Is.True, $"AI UnitBuilder missing '{actor}'.");
			}

			var squads = playerInfo.TraitInfos<SquadManagerBotModuleInfo>().ToArray();
			Assert.That(squads.Length, Is.EqualTo(3));
			Assert.That(squads[0].SquadSize, Is.LessThan(squads[1].SquadSize));
			Assert.That(squads[1].SquadSize, Is.LessThan(squads[2].SquadSize));
			foreach (var sq in squads)
			{
				Assert.That(sq.NavalUnitsTypes, Does.Contain("dred"));
				Assert.That(sq.AirUnitsTypes, Does.Contain("beag"));
				Assert.That(sq.AirUnitsTypes, Does.Contain("orca"));
				Assert.That(sq.AirUnitsTypes, Does.Contain("zep"));
				Assert.That(sq.ExcludeFromSquadsTypes, Does.Contain("engineer"));
			}

			Assert.That(playerInfo.TraitInfos<GarrisonBotModuleInfo>().Count, Is.EqualTo(3));
			Assert.That(playerInfo.TraitInfos<RA2SuperweaponBotModuleInfo>().Count, Is.EqualTo(3));
			Assert.That(playerInfo.TraitInfos<RA2TacticsBotModuleInfo>().Count, Is.EqualTo(3));
			Assert.That(playerInfo.TraitInfos<CaptureManagerBotModuleInfo>().Count, Is.EqualTo(3));

			var bonuses = playerInfo.TraitInfos<RA2AIBonusInfo>().ToArray();
			Assert.That(bonuses.Any(b => b.RefineryBonusPercent == 50 && b.PeriodicBonusCash == 0), Is.True,
				"Medium AI virtual purifier bonus expected.");
			Assert.That(bonuses.Any(b => b.RefineryBonusPercent == 100 && b.PeriodicBonusCash == 400), Is.True,
				"Brutal AI virtual purifier + MultiplayerAICM bonus expected.");
		}

		[TestCase(TestName = "Free-for-All mode forbids player alliances even when lobby slots share a team")]
		public void FreeForAllEnforcesNoAlliances()
		{
			// Battle mode with Team 1 shared -> Allied
			using (var battle = new SkirmishSim(modData, mapTemplateDir,
				options: new Dictionary<string, string> { { "gamemode", "battle" } },
				factions: ["america", "russia", "korea"],
				teams: [1, 1, 2]))
			{
				Assert.That(battle.Players[0].IsAlliedWith(battle.Players[1]), Is.True);
				Assert.That(battle.Players[0].RelationshipWith(battle.Players[2]), Is.EqualTo(PlayerRelationship.Enemy));
			}

			// Free-for-All mode with Team 1 shared -> Everyone is Enemy
			using (var ffa = new SkirmishSim(modData, mapTemplateDir,
				options: new Dictionary<string, string> { { "gamemode", "freeforall" } },
				factions: ["america", "russia", "korea"],
				teams: [1, 1, 1]))
			{
				Assert.That(ffa.Players[0].RelationshipWith(ffa.Players[1]), Is.EqualTo(PlayerRelationship.Enemy));
				Assert.That(ffa.Players[0].RelationshipWith(ffa.Players[2]), Is.EqualTo(PlayerRelationship.Enemy));
				Assert.That(ffa.Players[1].RelationshipWith(ffa.Players[2]), Is.EqualTo(PlayerRelationship.Enemy));
			}
		}

		[TestCase(TestName = "Unholy Alliance spawns both Allied and Soviet MCVs and allows cross-faction tech")]
		public void UnholyAllianceSpawnsBothMcvsAndCrossFactionTech()
		{
			using var sim = new SkirmishSim(modData, mapTemplateDir,
				options: new Dictionary<string, string> { { "gamemode", "unholy" }, { "startingunits", "none" } },
				factions: ["america", "russia"]);

			var allied = sim.Players[0];
			var soviet = sim.Players[1];

			var alliedActors = sim.World.Actors.Where(a => a.Owner == allied && !a.IsDead).Select(a => a.Info.Name).ToList();
			var sovietActors = sim.World.Actors.Where(a => a.Owner == soviet && !a.IsDead).Select(a => a.Info.Name).ToList();

			Assert.That(alliedActors, Does.Contain("amcv"));
			Assert.That(alliedActors, Does.Contain("smcv"));
			Assert.That(sovietActors, Does.Contain("amcv"));
			Assert.That(sovietActors, Does.Contain("smcv"));

			// Give Allied player both ConYards + Soviet Power + Soviet Refinery -> Allied Radar/Airforce HQ unlocks cross-faction!
			sim.Spawn("gacnst", allied, sim.Cell(6, 6));
			sim.Spawn("nacnst", allied, sim.Cell(11, 6));
			sim.Spawn("napowr", allied, sim.Cell(6, 11));
			sim.Spawn("narefn", allied, sim.Cell(11, 11));
			sim.Tick(2);

			var tt = allied.PlayerActor.Trait<TechTree>();
			Assert.That(tt.HasPrerequisites(rules.Actors["gapile"].TraitInfo<BuildableInfo>().Prerequisites), Is.True);
			Assert.That(tt.HasPrerequisites(rules.Actors["nahand"].TraitInfo<BuildableInfo>().Prerequisites), Is.True);
			Assert.That(tt.HasPrerequisites(rules.Actors["amradr"].TraitInfo<BuildableInfo>().Prerequisites), Is.True,
				"In Unholy Alliance, Soviet Refinery should satisfy Allied Airforce Command HQ refinery requirement.");
		}

		[TestCase(TestName = "Meat Grinder blocks air, naval, Battle Labs, advanced defenses, and superweapons while keeping ground units")]
		public void MeatGrinderEnforcesBasicGroundRules()
		{
			using var sim = new SkirmishSim(modData, mapTemplateDir,
				options: new Dictionary<string, string> { { "gamemode", "meatgrinder" } },
				factions: ["korea", "russia"]);

			var allied = sim.Players[0];
			var soviet = sim.Players[1];
			GiveFullBase(sim, allied, isAllied: true);
			GiveFullBase(sim, soviet, isAllied: false);

			var alliedTT = allied.PlayerActor.Trait<TechTree>();
			var sovietTT = soviet.PlayerActor.Trait<TechTree>();

			// Allowed ground units & defenses
			foreach (var ok in new[] { "e1", "mtnk", "fv", "gapill", "nasam" })
				Assert.That(alliedTT.HasPrerequisites(rules.Actors[ok].TraitInfo<BuildableInfo>().Prerequisites), Is.True, $"{ok} should be allowed in Meat Grinder.");
			foreach (var ok in new[] { "e2", "htnk", "htk", "dron", "ttnk", "nalasr", "naflak" })
				Assert.That(sovietTT.HasPrerequisites(rules.Actors[ok].TraitInfo<BuildableInfo>().Prerequisites), Is.True, $"{ok} should be allowed in Meat Grinder.");

			// Blocked in Meat Grinder
			string[] bannedAllied = ["amcv", "jumpjet", "orca", "beag", "cleg", "spy", "tany", "mgtk", "sref", "gatech", "gayard", "atesla", "gaweat", "gacsph"];
			foreach (var banned in bannedAllied)
				Assert.That(alliedTT.HasPrerequisites(rules.Actors[banned].TraitInfo<BuildableInfo>().Prerequisites), Is.False,
					$"{banned} must be blocked in Meat Grinder.");

			string[] bannedSoviet = ["smcv", "v3", "apoc", "ivan", "yuri", "zep", "natech", "nayard", "tesla", "nairon", "namisl"];
			foreach (var banned in bannedSoviet)
				Assert.That(sovietTT.HasPrerequisites(rules.Actors[banned].TraitInfo<BuildableInfo>().Prerequisites), Is.False,
					$"{banned} must be blocked in Meat Grinder.");
		}

		[TestCase(TestName = "Naval War blocks main battle tanks, aircraft, and superweapons while keeping ships and shipyards")]
		public void NavalWarEnforcesNavalRules()
		{
			using var sim = new SkirmishSim(modData, mapTemplateDir,
				options: new Dictionary<string, string> { { "gamemode", "navalwar" } },
				factions: ["korea", "russia"]);

			var allied = sim.Players[0];
			var soviet = sim.Players[1];
			GiveFullBase(sim, allied, isAllied: true);
			GiveFullBase(sim, soviet, isAllied: false);

			var alliedTT = allied.PlayerActor.Trait<TechTree>();
			var sovietTT = soviet.PlayerActor.Trait<TechTree>();

			foreach (var ok in new[] { "gayard", "dest", "aegis", "dlph", "carrier", "lcrf", "fv", "e1" })
				Assert.That(alliedTT.HasPrerequisites(rules.Actors[ok].TraitInfo<BuildableInfo>().Prerequisites), Is.True, $"{ok} should be allowed in Naval War.");
			foreach (var ok in new[] { "nayard", "sub", "hyd", "sqd", "dred", "sapc", "htk", "e2" })
				Assert.That(sovietTT.HasPrerequisites(rules.Actors[ok].TraitInfo<BuildableInfo>().Prerequisites), Is.True, $"{ok} should be allowed in Naval War.");

			foreach (var banned in new[] { "mtnk", "sref", "mgtk", "jumpjet", "orca", "beag", "shad", "cleg", "gaweat", "gacsph" })
				Assert.That(alliedTT.HasPrerequisites(rules.Actors[banned].TraitInfo<BuildableInfo>().Prerequisites), Is.False, $"{banned} must be blocked in Naval War.");
			foreach (var banned in new[] { "htnk", "apoc", "v3", "zep", "nairon", "namisl" })
				Assert.That(sovietTT.HasPrerequisites(rules.Actors[banned].TraitInfo<BuildableInfo>().Prerequisites), Is.False, $"{banned} must be blocked in Naval War.");
		}

		[TestCase(TestName = "Megawealth disables refineries/harvesters, grants starting Engineers, unlocks tech from Barracks, and keeps AI building")]
		public void MegawealthRulesStartingEngineersAndBarracksUnlock()
		{
			using var sim = new SkirmishSim(modData, mapTemplateDir,
				options: new Dictionary<string, string> { { "gamemode", "megawealth" }, { "startingunits", "none" } },
				factions: ["america", "russia"],
				bots: [null, "medium"]);

			var allied = sim.Players[0];
			var soviet = sim.Players[1];

			// Both players start with an MCV and at least 1 Engineer in Megawealth
			Assert.That(sim.World.Actors.Count(a => a.Owner == allied && a.Info.Name == "engineer"), Is.GreaterThanOrEqualTo(1));
			Assert.That(sim.World.Actors.Count(a => a.Owner == soviet && a.Info.Name == "engineer"), Is.GreaterThanOrEqualTo(1));

			// Build ConYard + Power + Barracks (NO refinery!)
			sim.Spawn("gacnst", allied, sim.Cell(6, 6));
			sim.Spawn("gapowr", allied, sim.Cell(11, 6));
			sim.Spawn("gapile", allied, sim.Cell(14, 6));
			sim.Tick(2);

			var tt = allied.PlayerActor.Trait<TechTree>();
			Assert.That(tt.HasPrerequisites(rules.Actors["garefn"].TraitInfo<BuildableInfo>().Prerequisites), Is.False,
				"Refinery must be disabled in Megawealth.");
			Assert.That(tt.HasPrerequisites(rules.Actors["gaorep"].TraitInfo<BuildableInfo>().Prerequisites), Is.False,
				"Ore Purifier must be disabled in Megawealth.");
			Assert.That(tt.HasPrerequisites(rules.Actors["gaweap"].TraitInfo<BuildableInfo>().Prerequisites), Is.True,
				"War Factory must unlock from Barracks in Megawealth.");
			Assert.That(tt.HasPrerequisites(rules.Actors["gayard"].TraitInfo<BuildableInfo>().Prerequisites), Is.True,
				"Shipyard must unlock from Barracks in Megawealth.");
			Assert.That(tt.HasPrerequisites(rules.Actors["amradr"].TraitInfo<BuildableInfo>().Prerequisites), Is.True,
				"Airforce HQ must unlock from Barracks in Megawealth.");

			// Verify AI BaseBuilder does NOT pause unit production waiting for an unbuildable refinery
			var sovietBaseBuilder = soviet.PlayerActor.TraitsImplementing<BaseBuilderBotModule>().First(b => !b.IsTraitDisabled);
			Assert.That(((IBotRequestPauseUnitProduction)sovietBaseBuilder).PauseUnitProduction, Is.False,
				"AI unit production must not stall waiting for refineries in Megawealth.");
		}

		[TestCase(TestName = "Land Rush replaces starting infantry/tanks with scouting Attack Dogs")]
		public void LandRushSpawnsMcvAndScoutingDogs()
		{
			using var sim = new SkirmishSim(modData, mapTemplateDir,
				options: new Dictionary<string, string> { { "gamemode", "landrush" }, { "startingunits", "4" } },
				factions: ["america", "russia"]);

			var alliedUnits = sim.World.Actors.Where(a => a.Owner == sim.Players[0] && !a.IsDead).Select(a => a.Info.Name).ToList();
			Assert.That(alliedUnits.Count(n => n == "amcv"), Is.EqualTo(1));
			Assert.That(alliedUnits.Count(n => n == "dog"), Is.EqualTo(4));
			Assert.That(alliedUnits, Does.Not.Contain("e1"));
			Assert.That(alliedUnits, Does.Not.Contain("mtnk"));
		}

		[TestCase(TestName = "Starting Units option matches retail 0-10 Unit Count budget algorithm and AllowedToStartInMultiplayer pool")]
		public void RetailStartingUnitsOptionMatchesRetailBudgetAndPool()
		{
			// Unit Count 0 -> MCV Only
			using (var sim0 = new SkirmishSim(modData, mapTemplateDir,
				options: new Dictionary<string, string> { { "gamemode", "battle" }, { "startingunits", "0" } },
				factions: ["america", "russia"]))
			{
				var allied = sim0.World.Actors
					.Where(a => a.Owner == sim0.Players[0] && a != sim0.Players[0].PlayerActor && !a.IsDead)
					.Select(a => a.Info.Name)
					.ToList();
				var soviet = sim0.World.Actors
					.Where(a => a.Owner == sim0.Players[1] && a != sim0.Players[1].PlayerActor && !a.IsDead)
					.Select(a => a.Info.Name)
					.ToList();
				Assert.That(allied, Is.EqualTo((string[])["amcv"]));
				Assert.That(soviet, Is.EqualTo((string[])["smcv"]));
			}

			// Unit Count 10 (retail default) -> avgCost = (700+900+200+100)/4 = 475, budget = 4750:
			// Allies: 5 MTNK (3500 >= 2/3*4750) + 7 E1 (1400 -> 4900 >= 4750)
			// Soviets: 4 HTNK (3600 >= 2/3*4750) + 12 E2 (1200 -> 4800 >= 4750)
			using (var sim10 = new SkirmishSim(modData, mapTemplateDir,
				options: new Dictionary<string, string> { { "gamemode", "battle" }, { "startingunits", "10" } },
				factions: ["america", "russia"]))
			{
				var allied = sim10.World.Actors.Where(a => a.Owner == sim10.Players[0] && !a.IsDead).Select(a => a.Info.Name).ToList();
				var soviet = sim10.World.Actors.Where(a => a.Owner == sim10.Players[1] && !a.IsDead).Select(a => a.Info.Name).ToList();

				Assert.That(allied.Count(n => n == "amcv"), Is.EqualTo(1));
				Assert.That(allied.Count(n => n == "mtnk"), Is.EqualTo(5));
				Assert.That(allied.Count(n => n == "e1"), Is.EqualTo(7));
				Assert.That(allied, Does.Not.Contain("dog"));
				Assert.That(allied, Does.Not.Contain("engineer"));
				Assert.That(allied, Does.Not.Contain("fv"));

				Assert.That(soviet.Count(n => n == "smcv"), Is.EqualTo(1));
				Assert.That(soviet.Count(n => n == "htnk"), Is.EqualTo(4));
				Assert.That(soviet.Count(n => n == "e2"), Is.EqualTo(12));
				Assert.That(soviet, Does.Not.Contain("dog"));
				Assert.That(soviet, Does.Not.Contain("engineer"));
				Assert.That(soviet, Does.Not.Contain("htk"));
			}

			// Tech Level 1 with Unit Count 5 -> no TL-2 tanks, pure basic infantry (e1/e2)
			using (var simTl1 = new SkirmishSim(modData, mapTemplateDir,
				options: new Dictionary<string, string> { { "gamemode", "battle" }, { "startingunits", "5" }, { "techlevel", "1" } },
				factions: ["america", "russia"]))
			{
				var allied = simTl1.World.Actors.Where(a => a.Owner == simTl1.Players[0] && !a.IsDead).Select(a => a.Info.Name).ToList();
				var soviet = simTl1.World.Actors.Where(a => a.Owner == simTl1.Players[1] && !a.IsDead).Select(a => a.Info.Name).ToList();
				Assert.That(allied, Does.Not.Contain("mtnk"));
				Assert.That(allied.Count(n => n == "e1"), Is.EqualTo(12)); // ceil(2375/200)
				Assert.That(soviet, Does.Not.Contain("htnk"));
				Assert.That(soviet.Count(n => n == "e2"), Is.EqualTo(24)); // ceil(2375/100)
			}
		}

		[TestCase(TestName = "Superweapons, MCV Repacks, Tech Level, and Build Off Ally ConYard lobby options enforce rules")]
		public void CoreLobbyOptionsEnforceBehavior()
		{
			// Superweapons OFF + MCV Repacks OFF + Tech Level 2 + Ally Build OFF
			using (var sim = new SkirmishSim(modData, mapTemplateDir,
				options: new Dictionary<string, string>
				{
					{ "superweapons", "False" },
					{ "factundeploy", "False" },
					{ "techlevel", "2" },
					{ "allybuild", "False" }
				},
				factions: ["america", "england"],
				teams: [1, 1]))
			{
				var p1 = sim.Players[0];
				var p2 = sim.Players[1];
				GiveFullBase(sim, p1, isAllied: true);
				var p2ConYard = sim.Spawn("gacnst", p2, sim.Cell(20, 20));
				sim.Tick(2);

				var tt = p1.PlayerActor.Trait<TechTree>();
				Assert.That(tt.HasPrerequisites(rules.Actors["mtnk"].TraitInfo<BuildableInfo>().Prerequisites), Is.True, "TL 2 allows Grizzly Tank.");
				Assert.That(tt.HasPrerequisites(rules.Actors["gaairc"].TraitInfo<BuildableInfo>().Prerequisites), Is.False, "TL 2 blocks TL 3 Airforce HQ.");
				Assert.That(tt.HasPrerequisites(rules.Actors["gaweat"].TraitInfo<BuildableInfo>().Prerequisites), Is.False, "Superweapons OFF blocks Weather Controller.");
				Assert.That(tt.HasPrerequisites(rules.Actors["gacsph"].TraitInfo<BuildableInfo>().Prerequisites), Is.False, "Superweapons OFF blocks Chronosphere.");

				// MCV Repacks OFF disables Transforms on Construction Yard
				var transforms = p2ConYard.Trait<Transforms>();
				Assert.That(transforms.IsTraitDisabled, Is.True, "MCV Repacks OFF must disable Construction Yard Transforms.");

				// Build Off Ally OFF prevents P1 from building next to P2's ConYard
				var powrInfo = rules.Actors["gapowr"];
				var powrBuilding = powrInfo.TraitInfo<BuildingInfo>();
				var nextToAlly = p2ConYard.Location + new CVec(5, 0);
				Assert.That(powrBuilding.IsCloseEnoughToBase(sim.World, p1, powrInfo, nextToAlly), Is.False,
					"Build Off Ally ConYard OFF must block placing buildings adjacent to ally ConYard.");
			}

			// Ally Build ON + MCV Repacks ON + Superweapons ON
			using (var simOn = new SkirmishSim(modData, mapTemplateDir,
				options: new Dictionary<string, string>
				{
					{ "superweapons", "True" },
					{ "factundeploy", "True" },
					{ "techlevel", "unrestricted" },
					{ "allybuild", "True" }
				},
				factions: ["america", "england"],
				teams: [1, 1]))
			{
				var p1 = simOn.Players[0];
				var p2 = simOn.Players[1];
				GiveFullBase(simOn, p1, isAllied: true);
				var p2ConYard = simOn.Spawn("gacnst", p2, simOn.Cell(20, 20));
				simOn.Tick(2);

				var tt = p1.PlayerActor.Trait<TechTree>();
				Assert.That(tt.HasPrerequisites(rules.Actors["gaweat"].TraitInfo<BuildableInfo>().Prerequisites), Is.True);
				Assert.That(p2ConYard.Trait<Transforms>().IsTraitDisabled, Is.False);

				var powrInfo = rules.Actors["gapowr"];
				var powrBuilding = powrInfo.TraitInfo<BuildingInfo>();
				var nextToAlly = p2ConYard.Location + new CVec(5, 0);
				Assert.That(powrBuilding.IsCloseEnoughToBase(simOn.World, p1, powrInfo, nextToAlly), Is.True,
					"Build Off Ally ConYard ON must allow placing buildings adjacent to ally ConYard.");
			}
		}

		[TestCase(TestName = "Multi-Engineer requires 3 Engineers for full-HP enemy buildings while keeping 1-Engineer neutral capture")]
		public void MultiEngineerLobbyOptionEnforcesSabotageAndCapture()
		{
			using var sim = new SkirmishSim(modData, mapTemplateDir,
				options: new Dictionary<string, string> { { "multiengineer", "True" }, { "startingunits", "0" } },
				factions: ["america", "russia"]);

			var allied = sim.Players[0];
			var soviet = sim.Players[1];
			var neutral = sim.Neutral;

			// 1. Neutral Oil Derrick is captured immediately by 1 Engineer
			var derrick = sim.Spawn("caoild", neutral, sim.Cell(8, 8));
			var engNeutral = sim.Spawn("engineer", allied, sim.Cell(7, 8));
			sim.IssuePlayerOrder(allied, new Order("CaptureActor", engNeutral, Target.FromActor(derrick), false));
			sim.Tick(60);
			Assert.That(derrick.Owner, Is.EqualTo(allied), "Neutral tech buildings must still capture with 1 Engineer in Multi-Engineer.");

			// 2. Full-HP enemy Power Plant takes 2 sabotage hits (down to red health, alive) and captures on 3rd Engineer
			var enemyPower = sim.Spawn("napowr", soviet, sim.Cell(15, 8));
			var maxHp = enemyPower.Trait<IHealth>().MaxHP;

			var eng1 = sim.Spawn("engineer", allied, sim.Cell(14, 8));
			sim.IssuePlayerOrder(allied, new Order("CaptureActor", eng1, Target.FromActor(enemyPower), false));
			sim.Tick(60);
			Assert.That(enemyPower.Owner, Is.EqualTo(soviet), "1st Engineer should sabotage, not capture.");
			Assert.That(enemyPower.IsDead, Is.False);
			Assert.That(enemyPower.Trait<IHealth>().HP, Is.LessThan(maxHp));

			var eng2 = sim.Spawn("engineer", allied, sim.Cell(14, 8));
			sim.IssuePlayerOrder(allied, new Order("CaptureActor", eng2, Target.FromActor(enemyPower), false));
			sim.Tick(60);
			Assert.That(enemyPower.Owner, Is.EqualTo(soviet), "2nd Engineer should bring enemy building into red health.");
			Assert.That(enemyPower.IsDead, Is.False);
			Assert.That(enemyPower.Trait<IHealth>().HP * 100, Is.LessThanOrEqualTo(maxHp * 25));

			var eng3 = sim.Spawn("engineer", allied, sim.Cell(14, 8));
			sim.IssuePlayerOrder(allied, new Order("CaptureActor", eng3, Target.FromActor(enemyPower), false));
			sim.Tick(60);
			Assert.That(enemyPower.Owner, Is.EqualTo(allied), "3rd Engineer must capture the red-health enemy building.");
			Assert.That(enemyPower.IsDead, Is.False);
		}

		[TestCase(TestName = "Destroyable Bridges lobby option protects low bridges, elevated bridges, and bridge huts when disabled")]
		public void DestroyableBridgesProtectsBridgesWhenDisabled()
		{
			using (var protectedSim = new SkirmishSim(modData, mapTemplateDir,
				options: new Dictionary<string, string> { { "destroyablebridges", "False" } }))
			{
				var lowBridge = protectedSim.Spawn("sim_low_bridge", protectedSim.Neutral, protectedSim.Cell(10, 12));
				var highBridge = protectedSim.Spawn("bridge1", protectedSim.Neutral, protectedSim.Cell(14, 12));
				var hut = protectedSim.Spawn("cabhut", protectedSim.Neutral, protectedSim.Cell(9, 12));

				var lowBefore = lowBridge.Trait<IHealth>().HP;
				var highBefore = highBridge.Trait<IHealth>().HP;

				lowBridge.InflictDamage(protectedSim.World.WorldActor, new Damage(1000));
				highBridge.InflictDamage(protectedSim.World.WorldActor, new Damage(1000));
				protectedSim.Tick(2);

				Assert.That(lowBridge.IsDead, Is.False);
				Assert.That(lowBridge.Trait<IHealth>().HP, Is.EqualTo(lowBefore), "Low bridge must take 0 damage when Destroyable Bridges is OFF.");
				Assert.That(highBridge.IsDead, Is.False);
				Assert.That(highBridge.Trait<IHealth>().HP, Is.EqualTo(highBefore), "Elevated bridge must take 0 damage when Destroyable Bridges is OFF.");
				Assert.That(hut.GetEnabledTargetTypes().Contains("C4"), Is.False, "Bridge hut must not be C4-targetable when Destroyable Bridges is OFF.");
			}

			using (var destructibleSim = new SkirmishSim(modData, mapTemplateDir,
				options: new Dictionary<string, string> { { "destroyablebridges", "True" } }))
			{
				var highBridge = destructibleSim.Spawn("bridge1", destructibleSim.Neutral, destructibleSim.Cell(14, 12));
				highBridge.InflictDamage(destructibleSim.World.WorldActor, new Damage(2000));
				destructibleSim.Tick(2);
				Assert.That(highBridge.IsDead, Is.True, "Bridge must remain destructible when Destroyable Bridges is ON.");
			}
		}

		[TestCase(TestName = "RA2 AI difficulty economy bonuses, urban garrisoning, and superweapon decisions operate credibly")]
		public void SkirmishAIEconomyGarrisonAndSuperweaponBehaviors()
		{
			using var sim = new SkirmishSim(modData, mapTemplateDir,
				options: new Dictionary<string, string> { { "gamemode", "battle" }, { "startingunits", "none" }, { "cheats", "True" } },
				factions: ["america", "russia"],
				bots: ["brutal", "medium"]);

			var alliedBot = sim.Players[0];
			var sovietBot = sim.Players[1];

			// 1. Verify RA2AIBonus ore delivery bonus: Brutal (+100%) vs Medium (+50%)
			var brutalBonus = alliedBot.PlayerActor.TraitsImplementing<RA2AIBonus>().First(b => !b.IsTraitDisabled);
			var mediumBonus = sovietBot.PlayerActor.TraitsImplementing<RA2AIBonus>().First(b => !b.IsTraitDisabled);
			var brutalCashBefore = alliedBot.PlayerActor.Trait<PlayerResources>().Cash;
			var mediumCashBefore = sovietBot.PlayerActor.Trait<PlayerResources>().Cash;

			((INotifyResourceAccepted)brutalBonus).OnResourceAccepted(alliedBot.PlayerActor, alliedBot.PlayerActor, "Ore", 10, 500);
			((INotifyResourceAccepted)mediumBonus).OnResourceAccepted(sovietBot.PlayerActor, sovietBot.PlayerActor, "Ore", 10, 500);

			Assert.That(alliedBot.PlayerActor.Trait<PlayerResources>().Cash - brutalCashBefore, Is.EqualTo(500), "Brutal AI receives +100% refinery bonus.");
			Assert.That(sovietBot.PlayerActor.Trait<PlayerResources>().Cash - mediumCashBefore, Is.EqualTo(250), "Medium AI receives +50% refinery bonus.");

			// 2. Verify GarrisonBotModule sends idle GIs into a nearby civilian building
			var house = sim.Spawn("cahse01", sim.Neutral, sim.Cell(11, 8));
			for (var i = 0; i < 6; i++)
				sim.Spawn("e1", alliedBot, sim.Cell(9, 7 + i % 3));

			// Advance enough ticks for Brutal GarrisonBotModule scan + walking into house
			sim.Tick(260);
			Assert.That(house.Trait<Garrisonable>().OccupantCount, Is.GreaterThan(0),
				"Brutal AI GarrisonBotModule must send GIs into nearby strategic civilian buildings.");

			// 3. Verify RA2SuperweaponBotModule fires ready Nuclear Missile & Chronosphere without exceptions
			var enemyBase = sim.Spawn("gacnst", alliedBot, sim.Cell(6, 16));
			sim.Spawn("gaweap", alliedBot, sim.Cell(9, 16));
			sim.Spawn("gapowr", alliedBot, sim.Cell(6, 20));
			sim.Spawn("nanrct", sovietBot, sim.Cell(22, 24));
			sim.Spawn("namisl", sovietBot, sim.Cell(26, 24));
			sim.Tick(2);

			var sovietPowers = sovietBot.PlayerActor.Trait<SupportPowerManager>();
			var nukeInstance = sovietPowers.Powers.Values.First(p => p.Info.OrderName == "NukePowerInfoOrder");
			sim.World.IssueOrder(new Order("DevFastCharge", sovietBot.PlayerActor, false));

			// Wait until ready, then confirm RA2SuperweaponBotModule launches it (RemainingTicks resets > 0)
			var nukeReadyObserved = false;
			var nukeFired = false;
			for (var step = 0; step < 300; step++)
			{
				sim.Tick(1);
				if (!nukeReadyObserved && nukeInstance.Ready)
					nukeReadyObserved = true;
				else if (nukeReadyObserved && !nukeInstance.Ready)
				{
					nukeFired = true;
					break;
				}
			}

			Assert.That(nukeReadyObserved, Is.True, "Nuclear Missile should charge under DevFastCharge.");
			Assert.That(nukeFired, Is.True, "Medium AI RA2SuperweaponBotModule must launch ready Nuclear Missile at enemy base.");

			// 4. Verify Iron Curtain activates on friendly armored cluster near enemies
			var tankCell = sim.Cell(18, 16);
			var t1 = sim.Spawn("apoc", sovietBot, tankCell);
			var t2 = sim.Spawn("htnk", sovietBot, tankCell + new CVec(1, 0));
			sim.Spawn("mtnk", alliedBot, tankCell + new CVec(-8, 0));
			sim.Spawn("nairon", sovietBot, sim.Cell(26, 20));
			sim.Tick(2);

			var ironInstance = sovietPowers.Powers.Values.First(p => p.Info.OrderName == "IronCurtainPowerInfoOrder");
			var ironReadyObserved = false;
			var ironFired = false;
			for (var step = 0; step < 300; step++)
			{
				sim.Tick(1);
				if (!ironReadyObserved && ironInstance.Ready)
					ironReadyObserved = true;
				else if (ironReadyObserved && !ironInstance.Ready)
				{
					ironFired = true;
					break;
				}
			}

			Assert.That(ironReadyObserved, Is.True, "Iron Curtain should charge under DevFastCharge.");
			Assert.That(ironFired, Is.True, "AI must activate Iron Curtain on friendly armored cluster near enemies.");

			// 5. Verify Chronosphere 2-point warp activates for Brutal Allied AI
			sim.Spawn("gacsph", alliedBot, sim.Cell(10, 20));
			sim.Spawn("gapowr", alliedBot, sim.Cell(14, 20));
			sim.Spawn("gapowr", alliedBot, sim.Cell(16, 20));
			var chronoTank1 = sim.Spawn("mtnk", alliedBot, sim.Cell(10, 12));
			var chronoTank2 = sim.Spawn("sref", alliedBot, sim.Cell(11, 12));
			alliedBot.Shroud.ExploreAll();
			sim.World.IssueOrder(new Order("DevFastCharge", alliedBot.PlayerActor, false));
			sim.Tick(2);

			var alliedPowers = alliedBot.PlayerActor.Trait<SupportPowerManager>();
			var chronoInstance = alliedPowers.Powers.Values.First(p => p.Info.OrderName == "Chronoshift");
			var chronoReadyObserved = false;
			var chronoFired = false;
			for (var step = 0; step < 300; step++)
			{
				sim.Tick(1);
				if (!chronoReadyObserved && chronoInstance.Ready)
					chronoReadyObserved = true;
				else if (chronoReadyObserved && !chronoInstance.Ready)
				{
					chronoFired = true;
					break;
				}
			}

			Assert.That(chronoReadyObserved, Is.True, "Chronosphere should charge under DevFastCharge.");
			Assert.That(chronoFired, Is.True, "Brutal AI must fire 2-point Chronosphere warp.");
			Assert.That(t1.IsDead, Is.False);
			Assert.That(t2.IsDead, Is.False);
			Assert.That(chronoTank1.Disposed, Is.False);
			Assert.That(chronoTank2.Disposed, Is.False);
			Assert.That(enemyBase.Disposed, Is.False);
		}

		[TestCase(TestName = "Multi-pad Airforce Command HQ lets UnitBuilderBotModule produce full 4-plane wings")]
		public void MultiPadAirforceHQLetsAIBuildFullWing()
		{
			using var sim = new SkirmishSim(modData, mapTemplateDir,
				options: new Dictionary<string, string> { { "gamemode", "battle" }, { "startingunits", "none" } },
				factions: ["korea", "russia"],
				bots: ["brutal", null]);

			var korea = sim.Players[0];
			GiveFullBase(sim, korea, isAllied: true);

			// Spawn 2 existing Black Eagles (out of 4 pads on the 1 gaairc from GiveFullBase)
			sim.Spawn("beag", korea, sim.Cell(12, 12));
			sim.Spawn("beag", korea, sim.Cell(13, 12));
			sim.Tick(5);

			var airQueue = korea.PlayerActor.TraitsImplementing<ProductionQueue>().First(q => q.Info.Type == "Aircraft");
			var beagInfo = sim.World.Map.Rules.Actors["beag"];
			Assert.That(airQueue.CanBuild(beagInfo), Is.True, "Korea with 1 gaairc and 2 Black Eagles still has 2 open pads.");

			// Run ticks so Brutal AI queues additional aircraft onto remaining pads
			sim.Tick(120);

			// Verify AI UnitBuilderBotModule produces additional aircraft onto remaining pads
			var totalBlackEagles = sim.World.Actors.Count(a => a.Owner == korea && a.Info.Name == "beag")
				+ airQueue.AllQueued().Count(i => i.Item == "beag");
			Assert.That(totalBlackEagles, Is.GreaterThanOrEqualTo(3),
				"AI UnitBuilderBotModule must recognize 4 Reservable pads on gaairc instead of capping at 1 aircraft per building.");
		}

		[TestCase(TestName = "Short Game defeats a player with only combat units remaining while Long Game keeps them alive")]
		public void ShortGameVersusLongGameVictoryConditions()
		{
			// Short Game ON: losing all buildings & MCVs defeats player even with tanks remaining
			using (var shortSim = new SkirmishSim(modData, mapTemplateDir,
				options: new Dictionary<string, string> { { "shortgame", "True" }, { "startingunits", "none" } },
				factions: ["america", "russia"]))
			{
				var allied = shortSim.Players[0];
				shortSim.Spawn("mtnk", allied, shortSim.Cell(12, 12));
				foreach (var mcv in shortSim.World.Actors.Where(a => a.Owner == allied && a.Info.Name == "amcv").ToList())
					mcv.Kill(shortSim.World.WorldActor);

				shortSim.Tick(5);
				Assert.That(allied.WinState, Is.EqualTo(WinState.Lost), "Short Game ON must defeat a player once all buildings and MCVs are destroyed.");
			}

			// Short Game OFF (Long Game): surviving combat tank keeps player alive after losing MCV/buildings
			using (var longSim = new SkirmishSim(modData, mapTemplateDir,
				options: new Dictionary<string, string> { { "shortgame", "False" }, { "startingunits", "none" } },
				factions: ["america", "russia"]))
			{
				var allied = longSim.Players[0];
				longSim.Spawn("mtnk", allied, longSim.Cell(12, 12));
				foreach (var mcv in longSim.World.Actors.Where(a => a.Owner == allied && a.Info.Name == "amcv").ToList())
					mcv.Kill(longSim.World.WorldActor);

				longSim.Tick(5);
				Assert.That(allied.WinState, Is.EqualTo(WinState.Undefined), "Short Game OFF must keep a player alive while combat units remain.");
			}
		}

		[TestCase(TestName = "End-to-end Megawealth AI deploys MCV, captures Oil Derrick, builds base, and trains units")]
		public void SkirmishAIBaseBuildingAndUnitProductionLifecycle()
		{
			using var sim = new SkirmishSim(modData, mapTemplateDir,
				options: new Dictionary<string, string>
				{
					{ "gamemode", "megawealth" },
					{ "startingunits", "none" },
					{ "startingcash", "15000" }
				},
				factions: ["america", "russia"],
				bots: ["brutal", "easy"]);

			var alliedBot = sim.Players[0];
			var sovietBot = sim.Players[1];

			// Place a neutral Oil Derrick near the American starting location
			var derrick = sim.Spawn("caoild", sim.Neutral, sim.Cell(12, 8));

			// Run 1500 ticks (60 game seconds) of autonomous AI operation
			sim.Tick(1500);

			Assert.That(sim.World.Actors.Any(a => a.Owner == alliedBot && a.Info.Name == "gacnst" && !a.IsDead), Is.True,
				"Brutal Allied AI must deploy its starting MCV into a Construction Yard.");
			Assert.That(sim.World.Actors.Any(a => a.Owner == sovietBot && a.Info.Name == "nacnst" && !a.IsDead), Is.True,
				"Easy Soviet AI must deploy its starting MCV into a Construction Yard.");
			Assert.That(derrick.Owner, Is.EqualTo(alliedBot),
				"Brutal AI must send its starting Megawealth Engineer to capture nearby neutral Oil Derricks.");
			Assert.That(sim.World.Actors.Any(a => a.Owner == alliedBot && a.Info.Name == "gapowr" && !a.IsDead), Is.True,
				"Brutal Allied AI must construct Power Plants.");
			Assert.That(sim.World.Actors.Any(a => a.Owner == alliedBot && a.Info.Name == "gapile" && !a.IsDead), Is.True,
				"Brutal Allied AI must construct a Barracks.");

			var alliedActors = sim.World.Actors.Where(a => a.Owner == alliedBot && !a.IsDead).Select(a => a.Info.Name).ToList();
			var alliedMilitaryCount = alliedActors.Count(n => n is "e1" or "dog" or "mtnk" or "fv" or "gaweap" or "amradr");
			Assert.That(alliedMilitaryCount, Is.GreaterThan(0),
				$"Brutal Allied AI must advance past Barracks to War Factory / unit production in Megawealth (actors: {string.Join(", ", alliedActors)}).");
		}

		[TestCase(TestName = "GOV-03: All bundled RA2 system maps parse cleanly with valid bounds, tileset, players, and actors")]
		public void AllBundledSystemMapsLoadCleanly()
		{
			var systemMaps = modData.MapCache
				.Where(m => m.Class == MapClassification.System)
				.OrderBy(m => m.Title, StringComparer.Ordinal)
				.ToList();

			Assert.That(systemMaps.Count, Is.GreaterThanOrEqualTo(28),
				"Expected at least 28 bundled RA2 system maps under mods/ra2/maps/.");

			var failures = new List<string>();
			foreach (var preview in systemMaps)
			{
				if (preview.Status != MapStatus.Available)
				{
					failures.Add($"{preview.Uid}: status={preview.Status}");
					continue;
				}

				try
				{
					using var map = preview.ToMap();
					if (map.InvalidCustomRules)
						failures.Add($"{preview.Title}: InvalidCustomRules ({map.InvalidCustomRulesException?.Message})");
					if (map.Bounds.Width <= 0 || map.Bounds.Height <= 0)
						failures.Add($"{preview.Title}: invalid Bounds {map.Bounds}");
					if (string.IsNullOrWhiteSpace(map.Tileset))
						failures.Add($"{preview.Title}: empty Tileset");
					if (map.PlayerDefinitions.Count == 0)
						failures.Add($"{preview.Title}: empty PlayerDefinitions");
				}
				catch (Exception ex)
				{
					failures.Add($"{preview.Title}: {ex.GetType().Name}: {ex.Message}");
				}
			}

			Assert.That(failures, Is.Empty, $"Bundled system map load failures:\n{string.Join("\n", failures)}");
		}

		[TestCase(TestName = "GOV-03: Lockstep replay of a 750-tick AI-vs-AI skirmish soak produces identical SyncHash despite divergent LocalRandom")]
		public void DeterministicAiVsAiSkirmishSoakMatchesSyncHash()
		{
			const int TotalTicks = 750;
			const int CheckpointInterval = 150;

			var soakOptions = new Dictionary<string, string>
			{
				{ "gamemode", "battle" },
				{ "startingunits", "medium" },
				{ "startingcash", "10000" }
			};

			// Run 1: Host simulation with active Allied & Soviet Medium AI bots, recording wire-serialized order packets.
			var recordingConn = new RecordingEchoConnection();
			var run1Hashes = new List<int>();
			bool deployedAllied1, deployedSoviet1;
			int actors1;
			using (var sim1 = new SkirmishSim(modData, mapTemplateDir,
				options: soakOptions,
				factions: ["america", "russia"],
				bots: ["medium", "medium"],
				connection: recordingConn,
				activateBots: true))
			{
				for (var elapsed = 0; elapsed < TotalTicks; elapsed += CheckpointInterval)
				{
					sim1.Tick(CheckpointInterval);
					run1Hashes.Add(sim1.World.SyncHash());
				}

				var alliedBot = sim1.Players[0];
				var sovietBot = sim1.Players[1];
				deployedAllied1 = sim1.World.Actors.Any(a => a.Owner == alliedBot && a.Info.Name == "gacnst" && !a.IsDead);
				deployedSoviet1 = sim1.World.Actors.Any(a => a.Owner == sovietBot && a.Info.Name == "nacnst" && !a.IsDead);
				actors1 = sim1.World.Actors.Count(a => !a.IsDead);
			}

			Assert.That(deployedAllied1, Is.True, "Allied Medium AI must deploy Construction Yard during soak.");
			Assert.That(deployedSoviet1, Is.True, "Soviet Medium AI must deploy Construction Yard during soak.");
			Assert.That(recordingConn.RecordedFrames, Is.Not.Empty, "Soak must record wire-serialized AI order packets.");

			// Run 2: Peer/replay simulation replaying Run 1's exact wire order stream without local bots and
			// with deliberately perturbed World.LocalRandom to catch any accidental LocalRandom simulation leakage.
			var playbackConn = new PlaybackConnection(recordingConn.RecordedFrames);
			var run2Hashes = new List<int>();
			int actors2;
			using (var sim2 = new SkirmishSim(modData, mapTemplateDir,
				options: soakOptions,
				factions: ["america", "russia"],
				bots: ["medium", "medium"],
				connection: playbackConn,
				activateBots: false))
			{
				for (var i = 0; i < 37; i++)
					sim2.World.LocalRandom.Next();

				for (var elapsed = 0; elapsed < TotalTicks; elapsed += CheckpointInterval)
				{
					sim2.Tick(CheckpointInterval);
					run2Hashes.Add(sim2.World.SyncHash());
				}

				actors2 = sim2.World.Actors.Count(a => !a.IsDead);
			}

			Assert.That(actors2, Is.EqualTo(actors1), "Final live actor count must match between host AI soak and lockstep replay.");
			Assert.That(run2Hashes, Is.EqualTo(run1Hashes),
				"Host AI skirmish soak and lockstep replay must produce bit-identical World.SyncHash() at every checkpoint.");
		}

		static void GiveFullBase(SkirmishSim sim, Player p, bool isAllied)
		{
			var origin = isAllied ? sim.Cell(4, 4) : sim.Cell(20, 4);
			if (isAllied)
			{
				sim.Spawn("gacnst", p, origin);
				sim.Spawn("gapowr", p, origin + new CVec(5, 0));
				sim.Spawn("gapowr", p, origin + new CVec(8, 0));
				sim.Spawn("gapile", p, origin + new CVec(0, 5));
				sim.Spawn("garefn", p, origin + new CVec(4, 5));
				sim.Spawn("gaweap", p, origin + new CVec(9, 5));
				sim.Spawn("gaairc", p, origin + new CVec(0, 9));
				sim.Spawn("gadept", p, origin + new CVec(4, 9));
				sim.Spawn("gatech", p, origin + new CVec(8, 9));
				sim.Spawn("gayard", p, sim.Cell(28, 6));
			}
			else
			{
				sim.Spawn("nacnst", p, origin);
				sim.Spawn("napowr", p, origin + new CVec(5, 0));
				sim.Spawn("napowr", p, origin + new CVec(8, 0));
				sim.Spawn("nahand", p, origin + new CVec(0, 5));
				sim.Spawn("narefn", p, origin + new CVec(4, 5));
				sim.Spawn("naweap", p, origin + new CVec(9, 5));
				sim.Spawn("naradr", p, origin + new CVec(0, 9));
				sim.Spawn("nadept", p, origin + new CVec(4, 9));
				sim.Spawn("natech", p, origin + new CVec(8, 9));
				sim.Spawn("nayard", p, sim.Cell(28, 16));
			}

			sim.Tick(2);
		}

		[TestCase(TestName = "Building queue handles serial progression, tail cancel, pause guards, exact refund, and placement safely")]
		public void BuildingQueueSerialProgressionPauseCancelAndPlacement()
		{
			using var sim = new SkirmishSim(modData, mapTemplateDir, factions: ["america", "russia"], activateBots: false);
			var p0 = sim.Players[0];
			var p1 = sim.Players[1];
			var origin = sim.Cell(10, 10);
			var conyard = sim.Spawn("gacnst", p0, origin);
			sim.Spawn("nacnst", p1, sim.Cell(36, 36));
			sim.Tick(2);

			var pr = p0.PlayerActor.Trait<PlayerResources>();
			var startingCash = pr.Cash;
			var buildingQueue = p0.PlayerActor.TraitsImplementing<ClassicProductionQueue>()
				.Single(q => q.Info.Type == "Building");

			Assert.That(buildingQueue.Enabled, Is.True);
			Assert.That(buildingQueue.Info.LimitedAudio, Is.EqualTo("NoBuild"));

			// Queue 2 Power Plants and advance partway through the first one.
			sim.IssuePlayerOrder(p0, Order.StartProduction(p0.PlayerActor, "gapowr", 2, true));
			sim.Tick(25);

			var queued = buildingQueue.AllQueued().ToList();
			Assert.That(queued, Has.Count.EqualTo(2));
			Assert.That(queued[0].Started, Is.True);
			Assert.That(queued[1].Started, Is.False);
			var firstItem = queued[0];
			var spentBeforeTailCancel = startingCash - pr.Cash;
			Assert.That(spentBeforeTailCancel, Is.GreaterThan(0));

			// Cancelling 1 removes the unstarted tail copy without disturbing the active first copy.
			sim.IssuePlayerOrder(p0, Order.CancelProduction(p0.PlayerActor, "gapowr", 1));
			sim.Tick(6);

			queued = buildingQueue.AllQueued().ToList();
			Assert.That(queued, Has.Count.EqualTo(1));
			Assert.That(queued[0], Is.SameAs(firstItem));
			Assert.That(queued[0].Paused, Is.False);

			// Pausing the active item halts its progress; resuming lets it finish.
			sim.IssuePlayerOrder(p0, Order.PauseProduction(p0.PlayerActor, "gapowr", true));
			sim.Tick(6);
			Assert.That(firstItem.Paused, Is.True);
			var remainingWhilePaused = firstItem.RemainingTime;
			sim.Tick(15);
			Assert.That(firstItem.RemainingTime, Is.EqualTo(remainingWhilePaused));

			sim.IssuePlayerOrder(p0, Order.PauseProduction(p0.PlayerActor, "gapowr", false));
			sim.Tick(6);
			Assert.That(firstItem.Paused, Is.False);

			// Queue a second Power Plant behind it and finish the first one.
			sim.IssuePlayerOrder(p0, Order.StartProduction(p0.PlayerActor, "gapowr", 1, true));
			sim.Tick(firstItem.RemainingTime + 15);

			Assert.That(firstItem.Done, Is.True);
			Assert.That(buildingQueue.AllQueued().Count(), Is.EqualTo(2));
			Assert.That(buildingQueue.AllQueued().Last().Started, Is.False);

			// Completed buildings cannot be paused.
			sim.IssuePlayerOrder(p0, Order.PauseProduction(p0.PlayerActor, "gapowr", true));
			sim.Tick(6);
			Assert.That(firstItem.Paused, Is.False);

			// Cross-player PlaceBuilding spoofing using p0's PlayerActor ID must be rejected.
			var placeCell = conyard.Location + new CVec(5, 0);
			sim.IssuePlayerOrder(p1, new Order("PlaceBuilding", p1.PlayerActor, Target.FromCell(sim.World, placeCell), false)
			{
				TargetString = "gapowr",
				ExtraData = p0.PlayerActor.ActorID,
				ExtraLocation = CPos.Zero
			});
			sim.Tick(6);
			Assert.That(buildingQueue.AllQueued().First(), Is.SameAs(firstItem));

			// Legitimate placement creates the Power Plant and immediately starts the next queued Power Plant.
			sim.IssuePlayerOrder(p0, new Order("PlaceBuilding", p0.PlayerActor, Target.FromCell(sim.World, placeCell), false)
			{
				TargetString = "gapowr",
				ExtraData = p0.PlayerActor.ActorID,
				ExtraLocation = CPos.Zero
			});
			sim.Tick(8);

			Assert.That(sim.World.Actors.Count(a => a.Owner == p0 && a.Info.Name == "gapowr" && !a.IsDead), Is.EqualTo(1));
			queued = buildingQueue.AllQueued().ToList();
			Assert.That(queued, Has.Count.EqualTo(1));
			Assert.That(queued[0].Started, Is.True);
			Assert.That(queued[0].Done, Is.False);

			// Queueing Barracks behind Power Plant: unstarted Barracks cannot be pre-paused.
			sim.IssuePlayerOrder(p0, Order.StartProduction(p0.PlayerActor, "gapile", 1, true));
			sim.Tick(6);
			sim.IssuePlayerOrder(p0, Order.PauseProduction(p0.PlayerActor, "gapile", true));
			sim.Tick(6);
			Assert.That(buildingQueue.AllQueued().Single(i => i.Item == "gapile").Paused, Is.False);

			// Cancelling all remaining queued buildings refunds 100% of spent cash for cancelled items.
			var expectedCashAfterCancel = startingCash - sim.World.Map.Rules.Actors["gapowr"].TraitInfo<ValuedInfo>().Cost;
			sim.IssuePlayerOrder(p0, Order.CancelProduction(p0.PlayerActor, "gapile", 1));
			sim.IssuePlayerOrder(p0, Order.CancelProduction(p0.PlayerActor, "gapowr", 1));
			sim.Tick(6);

			Assert.That(buildingQueue.AllQueued(), Is.Empty);
			Assert.That(pr.Cash, Is.EqualTo(expectedCashAfterCancel));
		}

		[TestCase(TestName = "Building queues enforce BuildLimit, multi-ConYard SpeedUp, LimitedAudio, and full refund on ConYard loss")]
		public void BuildingQueueBuildLimitConYardLossAndSpeedUp()
		{
			using var sim = new SkirmishSim(modData, mapTemplateDir, factions: ["america", "russia"], activateBots: false);
			var p0 = sim.Players[0];
			GiveFullBase(sim, p0, isAllied: true);
			var origin = sim.Cell(4, 4);

			var pr = p0.PlayerActor.Trait<PlayerResources>();
			pr.GiveCash(20000);
			var cashBefore = pr.Cash;

			var queues = p0.PlayerActor.TraitsImplementing<ClassicProductionQueue>().ToDictionary(q => q.Info.Type);
			foreach (var q in queues.Values)
				Assert.That(q.Info.LimitedAudio, Is.EqualTo("NoBuild"), $"Queue {q.Info.Type} must define LimitedAudio.");

			var buildingQueue = queues["Building"];
			var supportQueue = queues["Support"];

			// BuildLimit: 1 on Weather Control Device (gaweat) caps Shift-queueing (5) to 1 and blocks further queuing.
			var gaweatInfo = sim.World.Map.Rules.Actors["gaweat"];
			Assert.That(supportQueue.CanQueue(gaweatInfo, out _, out _), Is.True);
			sim.IssuePlayerOrder(p0, Order.StartProduction(p0.PlayerActor, "gaweat", 5, true));
			sim.Tick(8);

			Assert.That(supportQueue.AllQueued().Count(i => i.Item == "gaweat"), Is.EqualTo(1));
			Assert.That(supportQueue.CanQueue(gaweatInfo, out var blockedAudio, out _), Is.False);
			Assert.That(blockedAudio, Is.EqualTo("NoBuild"));

			// Adding a second Construction Yard speeds up building time (86% per ClassicProductionQueue.SpeedUp).
			var gapowrInfo = sim.World.Map.Rules.Actors["gapowr"];
			var gapowrBi = gapowrInfo.TraitInfo<BuildableInfo>();
			var singleConyardTime = buildingQueue.GetBuildTime(gapowrInfo, gapowrBi);
			var secondConyard = sim.Spawn("gacnst", p0, origin + new CVec(14, 0));
			sim.Tick(2);
			var dualConyardTime = buildingQueue.GetBuildTime(gapowrInfo, gapowrBi);
			Assert.That(dualConyardTime, Is.LessThan(singleConyardTime));
			Assert.That(dualConyardTime, Is.EqualTo(singleConyardTime * 86 / 100));

			// Queue a Power Plant too, then kill both Construction Yards: both queues disable and refund 100%.
			sim.IssuePlayerOrder(p0, Order.StartProduction(p0.PlayerActor, "gapowr", 1, true));
			sim.Tick(15);
			Assert.That(pr.Cash, Is.LessThan(cashBefore));

			var firstConyard = sim.World.Actors.First(a => a.Owner == p0 && a.Info.Name == "gacnst" && a != secondConyard);
			firstConyard.Kill(firstConyard);
			secondConyard.Kill(secondConyard);
			sim.Tick(6);

			Assert.That(buildingQueue.Enabled, Is.False);
			Assert.That(supportQueue.Enabled, Is.False);
			Assert.That(buildingQueue.AllQueued(), Is.Empty);
			Assert.That(supportQueue.AllQueued(), Is.Empty);
			Assert.That(pr.Cash, Is.EqualTo(cashBefore));
		}

		sealed class SkirmishSim : IDisposable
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

			public static string CreateMapTemplate(ModData modData)
			{
				var tempDir = Path.Combine(Path.GetTempPath(), "nura2-skirmish-test-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(tempDir);

				var terrainInfo = modData.DefaultTerrainInfo["TEMPERATE"];
				var map = new Map(modData, terrainInfo, new Size(34, 34));
				map.SetBounds(new PPos(1, 1), new PPos(32, 32));

				var waterTile = FindTerrainTile(terrainInfo, "Water");
				for (var x = 26; x < 33; x++)
					for (var y = 1; y < 33; y++)
						map.Tiles[new MPos(x, y)] = waterTile;

				var spawn0 = new MPos(8, 8).ToCPos(map);
				var spawn1 = new MPos(20, 8).ToCPos(map);
				var spawn2 = new MPos(14, 22).ToCPos(map);

				map.PlayerDefinitions = MiniYaml.FromString(PlayersYaml, "skirmish-players").ToList();
				map.RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData));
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

				// Strip visual-only traits from World, Player, and actors so headless NUnit tests
				// run with zero GPU/sprite dependencies (works in CI without retail .mix files).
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
					"world", "player", "mpspawn",
					"amcv", "smcv", "gacnst", "nacnst", "gapowr", "napowr", "nanrct", "gapile", "nahand",
					"garefn", "narefn", "gaweap", "naweap", "gaairc", "amradr", "naradr",
					"gadept", "nadept", "gatech", "natech", "gayard", "nayard",
					"gapill", "nasam", "nalasr", "naflak", "atesla", "tesla", "gtgcan",
					"gacsph", "gaweat", "nairon", "namisl",
					"e1", "e2", "dog", "engineer", "flakt", "jumpjet", "shk", "snipe", "deso", "terror",
					"mtnk", "htnk", "fv", "htk", "dron", "tnkd", "ttnk", "dtruck", "sref", "mgtk", "apoc",
					"cmin", "harv", "orca", "cahse01", "caoild",
					"bridge1", "bridge1_d", "cabhut"
				};

				// amradr inherits gaairc and beag inherits orca; strip only their own re-declared visual traits.
				headlessActorSet.Remove("amradr");
				headlessActorSet.Remove("beag");

				nodes.Add(new MiniYamlNode("^ExistsInWorld", new MiniYaml("",
				[
					new MiniYamlNode("-RenderDebugState", "")
				])));

				nodes.Add(new MiniYamlNode("beag", new MiniYaml("",
				[
					new MiniYamlNode("-RenderVoxels", "")
				])));

				nodes.Add(new MiniYamlNode("amradr", new MiniYaml("",
				[
					new MiniYamlNode("-WithSpriteBody", ""),
					new MiniYamlNode("-QuantizeFacingsFromSequence", ""),
					new MiniYamlNode("-RenderSprites", ""),
					new MiniYamlNode("-SupportPowerChargeBar", ""),
					new MiniYamlNode("BodyOrientation", new MiniYaml("", [new MiniYamlNode("QuantizedFacings", "0")]))
				])));

				nodes.Add(new MiniYamlNode("sim_low_bridge", new MiniYaml("",
				[
					new MiniYamlNode("Inherits", "lobrdb_a"),
					new MiniYamlNode("-RenderSprites", ""),
					new MiniYamlNode("-WithBridgeSpriteBody", ""),
					new MiniYamlNode("-SpawnActorOnDeath", ""),
					new MiniYamlNode("-FireWarheadsOnDeath", ""),
					new MiniYamlNode("-ShakeOnDeath", "")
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
									or "Disguise" or "Mirage" or "Explodes" or "FireWarheadsOnDeath"
									or "Refinery" or "DockHost" or "FreeActor" or "RallyPoint"
									or "SpawnActorOnDeath" or "CashTrickler" or "GivesCashOnCapture"
									or "ShakeOnDeath" or "AmbientSound")
							{
								removals.Add(new MiniYamlNode("-" + key, ""));
								if (typeName == "QuantizeFacingsFromSequence")
									removals.Add(new MiniYamlNode("BodyOrientation", new MiniYaml("", [new MiniYamlNode("QuantizedFacings", "0")])));
							}
							else if (typeName == "ChronoshiftableWithSpriteEffect")
							{
								removals.Add(new MiniYamlNode(key, new MiniYaml("", [new MiniYamlNode("Image", ""), new MiniYamlNode("ChronoshiftSound", "")])));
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
							else if (typeName is "WeatherControlSupportPower" or "IronCurtainPower")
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
				var overridesByWeapon = new Dictionary<string, List<MiniYamlNode>>();

				// Remove projectile Image/TrailImage only on the exact weapon/template nodes that declare them,
				// so MiniYaml inheritance never attempts a duplicate removal.
				foreach (var path in modData.Manifest.Weapons)
				{
					using var stream = modData.DefaultFileSystem.Open(path);
					foreach (var rawWeapon in MiniYaml.FromStream(stream, path))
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
								if (!overridesByWeapon.TryGetValue(rawWeapon.Key, out var list))
									overridesByWeapon[rawWeapon.Key] = list = [];

								list.Add(new MiniYamlNode("Projectile", new MiniYaml(child.Value.Value, projOverrides)));
							}
						}
					}
				}

				// Disable CreateEffect warheads on every concrete weapon by restricting ValidTargets so
				// SpriteEffect animations never query unloaded retail sprite sequences.
				foreach (var weaponNode in MiniYaml.Load(modData.DefaultFileSystem, modData.Manifest.Weapons, null))
				{
					if (weaponNode.Key.StartsWith('^'))
						continue;

					foreach (var child in weaponNode.Value.Nodes)
					{
						if (child.Key.StartsWith("Warhead", StringComparison.Ordinal) && child.Value.Value is "CreateEffect" or "LeaveSmudge")
						{
							if (!overridesByWeapon.TryGetValue(weaponNode.Key, out var list))
								overridesByWeapon[weaponNode.Key] = list = [];

							list.Add(new MiniYamlNode(child.Key, new MiniYaml(child.Value.Value,
							[
								new MiniYamlNode("ValidTargets", "HeadlessDisabled")
							])));
						}
					}
				}

				return overridesByWeapon.Select(kv => new MiniYamlNode(kv.Key, new MiniYaml("", kv.Value))).ToList();
			}

			public SkirmishSim(
				ModData modData,
				string mapDir,
				Dictionary<string, string> options = null,
				string[] factions = null,
				int[] teams = null,
				string[] bots = null,
				IConnection connection = null,
				bool activateBots = true)
			{
				factions ??= ["america", "russia"];
				teams ??= new int[factions.Length];
				bots ??= new string[factions.Length];

				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Skirmish test map custom rules failed: {reloaded.InvalidCustomRulesException}");

				orderManager = new OrderManager(connection ?? new EchoConnection());
				previousOrderManager = (OrderManager)GameOrderManagerField.GetValue(null);
				GameOrderManagerField.SetValue(null, orderManager);

				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 42;

				if (options != null)
				{
					foreach (var kv in options)
						lobbyInfo.GlobalSettings.LobbyOptions[kv.Key] = new Session.LobbyOptionState { Value = kv.Value, PreferredValue = kv.Value };
				}

				// Always run client 1 as a host spectator so World.LocalPlayer is null (no viewport required
				// in headless tests) while client 1 remains the admin & bot controller.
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
						Team = i < teams.Length ? teams[i] : 0,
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

				// Enable bots directly in headless test (normally driven by OrderManager client sync)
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
