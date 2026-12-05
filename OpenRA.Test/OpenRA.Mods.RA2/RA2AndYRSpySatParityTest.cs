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
using OpenRA.Mods.Common.Traits.Radar;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2AndYRSpySatParityTest
	{
		string engineDir;
		string previousEngineDir;
		string previousSupportDir;
		string tempSupportDir;
		string ra2MapTemplateDir;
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
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-spysat-parity-support-" + Guid.NewGuid().ToString("N"));
			previousSupportDir = Platform.SetSupportDirForTests(tempSupportDir);

			Log.AddChannel("perf", null);
			Log.AddChannel("debug", null);
			Log.AddChannel("sound", null);
			Log.AddChannel("graphics", null);
			Log.AddChannel("client", null);

			Game.InitializeSettings(Arguments.Empty);
			Game.Sound = new Sound(new HeadlessPlatform(), new SoundSettings());

			_ = typeof(MobileInfo).Assembly;
			_ = typeof(DisguiseInfo).Assembly;
			_ = typeof(RA2ExpansionSettings).Assembly;

			var modSearchPaths = new[] { Path.Combine(engineDir, "mods") };
			var mods = new InstalledMods(modSearchPaths, []);
			Assert.That(mods.ContainsKey("ra2"), Is.True);
			Assert.That(mods.ContainsKey("yr"), Is.True);

			ra2ModData = new ModData(mods["ra2"], mods);
			Game.ModData = ra2ModData;
			ra2ModData.GetOrCreate<DefaultPlayer>();
			OpenRA.Widgets.ChromeMetrics.Initialize(ra2ModData);
			ra2ModData.MapCache.LoadMaps(ra2ModData);
			Game.Sound.Initialize(ra2ModData.SoundLoaders, ra2ModData.DefaultFileSystem);
			ra2Rules = ra2ModData.DefaultRules;
			ra2MapTemplateDir = SpySatParitySim.CreateMapTemplate(ra2ModData, "TEMPERATE");

			yrModData = new ModData(mods["yr"], mods);
			Game.ModData = yrModData;
			yrModData.GetOrCreate<DefaultPlayer>();
			OpenRA.Widgets.ChromeMetrics.Initialize(yrModData);
			yrModData.MapCache.LoadMaps(yrModData);
			Game.Sound.Initialize(yrModData.SoundLoaders, yrModData.DefaultFileSystem);
			yrRules = yrModData.DefaultRules;
			yrMapTemplateDir = SpySatParitySim.CreateMapTemplate(yrModData, "TEMPERATE");
		}

		[OneTimeTearDown]
		public void OneTimeTearDown()
		{
			ra2ModData?.Dispose();
			yrModData?.Dispose();
			Platform.SetSupportDirForTests(previousSupportDir);
			Platform.SetEngineDirForTests(previousEngineDir);

			foreach (var dir in new[] { tempSupportDir, ra2MapTemplateDir, yrMapTemplateDir })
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

		[TestCase(TestName = "Rules & Sequences: Spy Satellite Uplink, audio, landmarks, and YR tilesets match retail")]
		public void RulesAndSequences_MatchRetailRA2AndYR()
		{
			foreach (var (label, rules, isYr) in new[] { ("RA2", ra2Rules, false), ("YR", yrRules, true) })
			{
				var player = rules.Actors["player"];
				var watcher = player.TraitInfo<SpySatWatcherInfo>();
				Assert.That(watcher.ActivationSound, Is.EqualTo("SpySatUp"), $"{label} SpySat activation sound notification");
				Assert.That(watcher.DeactivationSound, Is.EqualTo("SpySatDown"), $"{label} SpySat deactivation sound notification");
				Assert.That(watcher.RespectFogOfWar, Is.True, $"{label} SpySat optional Fog of War setting");

				Assert.That(rules.Notifications["sounds"].Notifications.ContainsKey("SpySatUp"), Is.True, $"{label} SpySatUp notification");
				Assert.That(rules.Notifications["sounds"].Notifications.ContainsKey("SpySatDown"), Is.True, $"{label} SpySatDown notification");
				Assert.That(rules.Notifications["sounds"].Notifications["SpySatUp"], Is.EqualTo(new[] { "bspyon" }), $"{label} SpySatUp clip");
				Assert.That(rules.Notifications["sounds"].Notifications["SpySatDown"], Is.EqualTo(new[] { "bspyof" }), $"{label} SpySatDown clip");

				var sat = rules.Actors["gaspysat"];
				Assert.That(sat.TraitInfo<ValuedInfo>().Cost, Is.EqualTo(1500), $"{label} gaspysat cost");
				Assert.That(sat.TraitInfo<HealthInfo>().HP, Is.EqualTo(1000), $"{label} gaspysat HP");
				Assert.That(sat.TraitInfo<ArmorInfo>().Type, Is.EqualTo("Wood"), $"{label} gaspysat armor");
				Assert.That(sat.TraitInfo<RevealsShroudInfo>().Range, Is.EqualTo(WDist.FromCells(5)), $"{label} gaspysat sight");
				Assert.That(sat.TraitInfo<PowerInfo>().Amount, Is.EqualTo(-100), $"{label} gaspysat power");
				Assert.That(sat.TraitInfo<BuildingInfo>().Dimensions, Is.EqualTo(new CVec(2, 2)), $"{label} gaspysat footprint");

				var buildable = sat.TraitInfo<BuildableInfo>();
				Assert.That(buildable.Queue, Does.Contain("Support"), $"{label} gaspysat BuildCat=Combat (Support)");
				Assert.That(buildable.BuildLimit, Is.EqualTo(0), $"{label} gaspysat has no retail BuildLimit");
				Assert.That(buildable.Prerequisites, Does.Contain("gatech"), $"{label} gaspysat requires gatech");
				Assert.That(buildable.Prerequisites, Does.Contain("~structures.allies"), $"{label} gaspysat requires Allied ConYard");
				Assert.That(buildable.Prerequisites, Does.Contain("~techlevel.9"), $"{label} gaspysat TechLevel=9");

				Assert.That(sat.HasTraitInfo<CapturableInfo>(), Is.True, $"{label} gaspysat Capturable=true");
				Assert.That(sat.TraitInfos<ProvidesPrerequisiteInfo>().Any(p => p.Prerequisite == "radar"), Is.False,
					$"{label} gaspysat must not provide radar tech-tree prerequisite");
				Assert.That(sat.HasTraitInfo<RevealsMapInfo>(), Is.False, $"{label} gaspysat uses retail ProvidesSpySat instead of RevealsMap");
				Assert.That(sat.HasTraitInfo<ProvidesSpySatInfo>(), Is.True, $"{label} gaspysat has ProvidesSpySat");
				Assert.That(sat.HasTraitInfo<ProvidesRadarInfo>(), Is.True, $"{label} gaspysat has ProvidesRadar (Radar=yes)");

				var spySatCondition = sat.TraitInfo<ProvidesSpySatInfo>().RequiresCondition?.Expression ?? "";
				Assert.That(spySatCondition, Does.Contain("!temporal-frozen"), $"{label} gaspysat SpySat suspends during temporal erase");
				Assert.That(spySatCondition, Does.Not.Contain("lowpower"), $"{label} gaspysat SpySat reveal does not require power in retail");
				Assert.That(spySatCondition, Does.Not.Contain("sabotaged"), $"{label} gaspysat SpySat cannot be sabotaged by radar spy");

				var radarCondition = sat.TraitInfo<ProvidesRadarInfo>().RequiresCondition?.Expression ?? "";
				Assert.That(radarCondition, Does.Contain("!lowpower"), $"{label} gaspysat Radar minimap requires power");
				Assert.That(radarCondition, Does.Contain("!temporal-frozen"), $"{label} gaspysat Radar minimap suspends during temporal erase");
				Assert.That(radarCondition, Does.Not.Contain("sabotaged"), $"{label} gaspysat Radar minimap is not disabled by spy");

				var dish = sat.TraitInfo<WithIdleOverlayInfo>();
				Assert.That(dish.PauseOnCondition?.Expression, Does.Contain("lowpower"), $"{label} gaspysat dish pauses on low power");
				Assert.That(dish.PauseOnCondition?.Expression, Does.Contain("temporal-frozen"), $"{label} gaspysat dish pauses on temporal freeze");

				var targetTypes = sat.TraitInfo<TargetableInfo>().TargetTypes;
				Assert.That(targetTypes.Contains("SpyInfiltrate"), Is.False, $"{label} gaspysat is not Spyable");
				Assert.That(targetTypes.Contains("Drainable"), Is.False, $"{label} gaspysat is not Drainable");
				Assert.That(targetTypes.Contains("DrainDisable"), Is.False, $"{label} gaspysat is not DrainDisable");

				if (isYr)
					Assert.That(sat.HasTraitInfo<MindControllableInfo>(), Is.False, "YR gaspysat is immune to Yuri Prime Mind Control");

				// Retail civilian SpySat landmarks: World Trade Center (CANEWY05) and Chicago Sears Tower (CACHIG05)
				foreach (var landmark in new[] { "canewy05", "cachig05" })
				{
					var actor = rules.Actors[landmark];
					Assert.That(actor.HasTraitInfo<ProvidesRadarInfo>(), Is.True, $"{label} {landmark} Radar=yes");
					Assert.That(actor.HasTraitInfo<ProvidesSpySatInfo>(), Is.True, $"{label} {landmark} SpySat=yes");
					Assert.That(actor.TraitInfo<ProvidesSpySatInfo>().RequiresCondition?.Expression, Is.EqualTo("garrisoned && !temporal-frozen"),
						$"{label} {landmark} SpySat active while garrisoned and not temporal-frozen");
				}
			}

			// Verify retail dish shadow frames and all 6 tileset buildup files
			var ra2Seq = MiniYaml.FromFile(Path.Combine(engineDir, "mods", "ra2", "sequences", "allied-structures.yaml")).ToList();
			var satSeq = ra2Seq.Single(n => n.Key == "gaspysat").Value.ToDictionary();
			var idleDish = satSeq["idle-dish"].ToDictionary();
			var damagedDish = satSeq["damaged-idle-dish"].ToDictionary();
			var makeSeq = satSeq["make"].ToDictionary();
			Assert.That(idleDish["ShadowStart"].Value, Is.EqualTo("32"), "ggspst_a.shp healthy dish shadows start at frame 32");
			Assert.That(damagedDish["ShadowStart"].Value, Is.EqualTo("48"), "ggspst_a.shp damaged dish shadows start at frame 48");
			Assert.That(makeSeq["Filename"].Value, Is.EqualTo("gtspstmk.shp"), "gaspysat make has fallback buildup filename");

			var yrSeq = MiniYaml.FromFile(Path.Combine(engineDir, "mods", "yr", "sequences", "yr-sequences.yaml")).ToList();
			var yrSatMake = yrSeq.Single(n => n.Key == "gaspysat").Value.ToDictionary()["make"].ToDictionary()["TilesetFilenames"].ToDictionary();
			Assert.That(yrSatMake["DESERT"].Value, Is.EqualTo("gdspstmk.shp"));
			Assert.That(yrSatMake["LUNAR"].Value, Is.EqualTo("glspstmk.shp"));
			Assert.That(yrSatMake["URBANN"].Value, Is.EqualTo("gnspstmk.shp"));
		}

		[TestCase(TestName = "Simulation: SpySat reveal, low-power independence, multi-uplink backup, destroy & sell reshroud")]
		public void Sim_RevealLowPowerBackupDestroyAndSellReshroud()
		{
			using var sim = new SpySatParitySim(ra2ModData, ra2MapTemplateDir, factions: ["america", "russia"]);
			var allies = sim.Players[0];
			var soviets = sim.Players[1];
			var watcher = allies.PlayerActor.Trait<SpySatWatcher>();
			var farCell = sim.Cell(28, 28);
			var nearBaseCell = sim.Cell(6, 6);

			// Friendly base building provides only local sight, farCell is shrouded
			sim.Spawn("gacnst", allies, nearBaseCell);
			sim.Spawn("gapowr", allies, sim.Cell(10, 6));
			sim.Tick(2);
			Assert.That(watcher.Active, Is.False);
			Assert.That(allies.Shroud.IsExplored(nearBaseCell), Is.True);
			Assert.That(allies.Shroud.IsExplored(farCell), Is.False);

			// Build first SpySat -> full map reveals, Radar online
			var sat1 = sim.Spawn("gaspysat", allies, sim.Cell(12, 10));
			sim.Tick(2);
			Assert.That(watcher.Active, Is.True, "First SpySat must activate SpySatWatcher");
			Assert.That(watcher.ActiveProviderCount, Is.EqualTo(1));
			Assert.That(allies.Shroud.IsExplored(farCell), Is.True, "SpySat must reveal far shroud");
			Assert.That(sat1.Trait<ProvidesRadar>().IsTraitDisabled, Is.False, "Powered SpySat must provide Radar minimap");

			// Trigger Low Power via Spy infiltrating Power Plant -> Radar offline, SpySat map reveal STAYS ONLINE
			var spyPower = sim.Spawn("spy", soviets, sim.Cell(10, 9));
			sim.IssuePlayerOrder(soviets, new Order("Infiltrate", spyPower, Target.FromActor(sim.World.Actors.First(a => a.Info.Name == "gapowr")), false));
			sim.Tick(80);
			Assert.That(allies.PlayerActor.Trait<PowerManager>().PowerState, Is.EqualTo(PowerState.Critical));
			Assert.That(sat1.Trait<ProvidesRadar>().IsTraitDisabled, Is.True, "Low power must disable SpySat's Radar minimap");
			Assert.That(watcher.Active, Is.True, "Retail SpySat map reveal must stay active during low power");
			Assert.That(allies.Shroud.IsExplored(farCell), Is.True, "Retail SpySat must keep map revealed during low power");

			// Build second SpySat backup, then destroy first -> no reshroud while backup remains
			var sat2 = sim.Spawn("gaspysat", allies, sim.Cell(16, 10));
			sim.Tick(2);
			Assert.That(watcher.ActiveProviderCount, Is.EqualTo(2));

			sat1.Kill(sat1);
			sim.Tick(3);
			Assert.That(watcher.Active, Is.True, "Destroying 1 of 2 SpySats must keep coverage active");
			Assert.That(watcher.ActiveProviderCount, Is.EqualTo(1));
			Assert.That(allies.Shroud.IsExplored(farCell), Is.True, "Map must stay revealed while second SpySat survives");

			// Destroy last SpySat -> immediately reshrouds map outside friendly sight
			sat2.Kill(sat2);
			sim.Tick(3);
			Assert.That(watcher.Active, Is.False, "Destroying last SpySat must deactivate SpySatWatcher");
			Assert.That(watcher.ActiveProviderCount, Is.EqualTo(0));
			Assert.That(allies.Shroud.IsExplored(farCell), Is.False, "Losing last SpySat must reshroud unexplored map");
			Assert.That(allies.Shroud.IsExplored(nearBaseCell), Is.True, "Friendly ConYard local sight must stay revealed after reshroud");

			// Rebuild SpySat, then click Sell -> must reshroud IMMEDIATELY on sell start (before reverse-make completes)
			var sat3 = sim.Spawn("gaspysat", allies, sim.Cell(12, 10));
			sim.Tick(2);
			Assert.That(watcher.Active, Is.True);
			Assert.That(allies.Shroud.IsExplored(farCell), Is.True);

			sim.IssuePlayerOrder(allies, new Order("Sell", sat3, false));
			sim.Tick(6);
			Assert.That(watcher.Active, Is.False, "Selling last SpySat must immediately deactivate coverage");
			Assert.That(allies.Shroud.IsExplored(farCell), Is.False, "Selling last SpySat must immediately reshroud the map");
		}

		[TestCase(TestName = "Simulation: Owner-only coverage, Engineer capture, Gap Generator override, and Temporal freeze")]
		public void Sim_OwnerOnlyCaptureGapGeneratorAndTemporalFreeze()
		{
			// Players 0 and 1 are Allies; Player 2 is Enemy
			using var sim = new SpySatParitySim(yrModData, yrMapTemplateDir, factions: ["america", "england", "russia"],
				teams: [1, 1, 2]);
			var ally1 = sim.Players[0];
			var ally2 = sim.Players[1];
			var enemy = sim.Players[2];

			var watcher1 = ally1.PlayerActor.Trait<SpySatWatcher>();
			var watcher2 = ally2.PlayerActor.Trait<SpySatWatcher>();
			var watcherEnemy = enemy.PlayerActor.Trait<SpySatWatcher>();
			var farCell = sim.Cell(28, 28);
			var gapCell = sim.Cell(24, 18);

			sim.Spawn("gacnst", ally1, sim.Cell(6, 6));
			sim.Spawn("gacnst", ally2, sim.Cell(6, 26));
			sim.Spawn("nacnst", enemy, sim.Cell(26, 6));
			sim.Spawn("gapowr", enemy, sim.Cell(24, 12));
			sim.Tick(2);

			// 1. Owner-only: ally1 builds SpySat -> ally1 revealed, ally2 NOT revealed
			var sat = sim.Spawn("gaspysat", ally1, sim.Cell(12, 10));
			sim.Tick(2);
			Assert.That(watcher1.Active, Is.True);
			Assert.That(ally1.Shroud.IsExplored(farCell), Is.True);
			Assert.That(watcher2.Active, Is.False, "Retail SpySat is per-house and must not activate for teammates");
			Assert.That(ally2.Shroud.IsExplored(farCell), Is.False, "Retail SpySat must not reveal teammate's map");

			// 2. Enemy Gap Generator overrides SpySat, and instantly re-reveals when destroyed
			var gap = sim.Spawn("gagap", enemy, gapCell);
			sim.Tick(3);
			Assert.That(ally1.Shroud.IsExplored(gapCell), Is.False, "Powered enemy Gap Generator must shroud cells despite active SpySat");

			gap.Kill(gap);
			sim.Tick(3);
			Assert.That(ally1.Shroud.IsExplored(gapCell), Is.True, "Destroying enemy Gap Generator must immediately re-reveal under active SpySat");

			// 3. Chrono Legionnaire temporal freeze suspends SpySat & reshrouds; stopping restores coverage
			var cleg = sim.Spawn("cleg", enemy, sim.Cell(12, 14));
			sim.IssuePlayerOrder(enemy, new Order("Attack", cleg, Target.FromActor(sat), false));
			sim.Tick(12);
			Assert.That(sat.Trait<ProvidesSpySat>().IsTraitDisabled, Is.True, "Chrono Legionnaire beam must disable SpySat");
			Assert.That(watcher1.Active, Is.False, "Temporal-frozen last SpySat must deactivate SpySatWatcher");
			Assert.That(ally1.Shroud.IsExplored(farCell), Is.False, "Temporal-frozen last SpySat must reshroud map");

			cleg.Kill(cleg);
			sim.Tick(25);
			Assert.That(sat.Trait<ProvidesSpySat>().IsTraitDisabled, Is.False, "SpySat must recover after Chrono Legionnaire stops");
			Assert.That(watcher1.Active, Is.True, "SpySatWatcher must reactivate after temporal freeze ends");
			Assert.That(ally1.Shroud.IsExplored(farCell), Is.True, "Map must re-reveal after temporal freeze ends");

			// 4. Enemy Engineer captures SpySat -> old owner reshrouds, capturer gains full reveal
			var eng = sim.Spawn("engineer", enemy, sim.Cell(12, 14));
			sim.IssuePlayerOrder(enemy, new Order("CaptureActor", eng, Target.FromActor(sat), false));
			sim.Tick(100);
			Assert.That(sat.Owner, Is.EqualTo(enemy), "Engineer must capture Capturable=true SpySat");
			Assert.That(watcher1.Active, Is.False, "Previous owner must lose SpySat upon enemy capture");
			Assert.That(ally1.Shroud.IsExplored(farCell), Is.False, "Previous owner's map must reshroud upon capture");
			Assert.That(watcherEnemy.Active, Is.True, "Capturer must gain SpySat coverage upon capture");
			Assert.That(enemy.Shroud.IsExplored(farCell), Is.True, "Capturer's map must reveal upon capture");
		}

		[TestCase(TestName = "Simulation: Radar spy immunity, Darkness crate immunity, Fog of War, and WTC/Sears Tower landmarks")]
		public void Sim_RadarSpyImmunityDarknessCrateFogAndLandmarks()
		{
			// Part A: Radar infiltration immunity, Darkness crate immunity, and World Trade Center / Sears Tower SpySat
			using (var sim = new SpySatParitySim(ra2ModData, ra2MapTemplateDir, factions: ["america", "russia"]))
			{
				var allies = sim.Players[0];
				var soviets = sim.Players[1];
				var watcher = allies.PlayerActor.Trait<SpySatWatcher>();
				var farCell = sim.Cell(28, 28);

				sim.Spawn("gacnst", allies, sim.Cell(6, 6));
				var radar = sim.Spawn("gaairc", allies, sim.Cell(12, 6));
				var sat = sim.Spawn("gaspysat", allies, sim.Cell(12, 12));
				sim.Tick(2);
				Assert.That(watcher.Active, Is.True);
				Assert.That(allies.Shroud.IsExplored(farCell), Is.True);

				// Enemy Spy infiltrates Allied Radar while SpySat is active -> Spy consumed, map STAYS revealed, SpySat NOT sabotaged
				var spy = sim.Spawn("spy", soviets, sim.Cell(12, 10));
				sim.IssuePlayerOrder(soviets, new Order("Infiltrate", spy, Target.FromActor(radar), false));
				sim.Tick(80);
				Assert.That(spy.Disposed, Is.True, "Spy must complete infiltration of enemy Radar");
				Assert.That(watcher.Active, Is.True, "Active SpySat must remain online during Spy radar infiltration");
				Assert.That(allies.Shroud.IsExplored(farCell), Is.True, "Active SpySat must pin map revealed against Spy radar infiltration");

				// Darkness (HideMap) crate must be blocked by active SpySat via IPreventsShroudReset
				var prevReset = allies.PlayerActor.TraitsImplementing<IPreventsShroudReset>()
					.Any(p => p.PreventShroudReset(allies.PlayerActor));
				Assert.That(prevReset, Is.True, "Active SpySat must implement IPreventsShroudReset");

				// Destroy SpySat -> Radar infiltration now reshrouds normally
				sat.Kill(sat);
				sim.Tick(3);
				Assert.That(watcher.Active, Is.False);
				allies.Shroud.ExploreAll();
				sim.Tick(1);
				Assert.That(allies.Shroud.IsExplored(farCell), Is.True);

				var spy2 = sim.Spawn("spy", soviets, sim.Cell(12, 10));
				sim.IssuePlayerOrder(soviets, new Order("Infiltrate", spy2, Target.FromActor(radar), false));
				sim.Tick(80);
				Assert.That(spy2.Disposed, Is.True);
				Assert.That(allies.Shroud.IsExplored(farCell), Is.False, "Without SpySat, Spy radar infiltration must reshroud map");

				// Garrison World Trade Center (canewy05) & Chicago Sears Tower (cachig05) -> each provides retail SpySat
				foreach (var landmarkName in new[] { "canewy05", "cachig05" })
				{
					var landmark = sim.Spawn(landmarkName, sim.Neutral, sim.Cell(18, 18));
					var gi = sim.Spawn("e1", allies, sim.Cell(18, 22));
					sim.Tick(2);
					Assert.That(watcher.Active, Is.False, $"Ungarrisoned {landmarkName} must not activate SpySat");
					Assert.That(allies.Shroud.IsExplored(farCell), Is.False);

					sim.IssuePlayerOrder(allies, new Order("EnterGarrison", gi, Target.FromActor(landmark), false));
					sim.Tick(80);
					Assert.That(watcher.Active, Is.True, $"Garrisoning {landmarkName} must activate retail SpySat");
					Assert.That(allies.Shroud.IsExplored(farCell), Is.True, $"Garrisoning {landmarkName} must reveal entire map");

					sim.IssuePlayerOrder(allies, new Order(Garrisonable.EvacuateOrderID, landmark, false));
					sim.Tick(8);
					Assert.That(watcher.Active, Is.False, $"Evacuating {landmarkName} must deactivate SpySat");
					Assert.That(allies.Shroud.IsExplored(farCell), Is.False, $"Evacuating {landmarkName} must reshroud map");

					landmark.Kill(landmark);
					gi.Kill(gi);
					sim.Tick(3);
				}
			}

			// Part B: Optional Fog of War enabled -> SpySat explores terrain without removing Fog, and reshrouds on loss
			using (var simFog = new SpySatParitySim(ra2ModData, ra2MapTemplateDir, factions: ["america", "russia"], fogEnabled: true))
			{
				var allies = simFog.Players[0];
				var farCell = simFog.Cell(28, 28);
				simFog.Spawn("gacnst", allies, simFog.Cell(6, 6));
				var sat = simFog.Spawn("gaspysat", allies, simFog.Cell(12, 10));
				simFog.Tick(2);
				Assert.That(allies.Shroud.FogEnabled, Is.True);
				Assert.That(allies.Shroud.IsExplored(farCell), Is.True, "With optional Fog enabled, SpySat must explore far shroud");
				Assert.That(allies.Shroud.IsVisible(farCell), Is.False, "With optional Fog enabled, SpySat must respect Fog of War");

				sat.Kill(sat);
				simFog.Tick(3);
				Assert.That(allies.Shroud.IsExplored(farCell), Is.False, "Losing SpySat under optional Fog must still reshroud map");
			}
		}

		sealed class SpySatParitySim : IDisposable
		{
			const string PlayersYaml = @"
PlayerReference@Neutral:
	Name: Neutral
	OwnsWorld: True
	NonCombatant: True
	Faction: Random
PlayerReference@Creeps:
	Name: Creeps
	NonCombatant: True
	Faction: Random
	Enemies: Multi0, Multi1, Multi2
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

			static readonly string[] ActorWhitelist =
			[
				"world", "player", "mpspawn",
				"gacnst", "nacnst", "gapowr", "gaairc", "naradr", "napsis",
				"gaspysat", "gagap", "canewy05", "cachig05",
				"e1", "engineer", "spy", "cleg"
			];

			static readonly FieldInfo GameOrderManagerField =
				typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic);

			readonly OrderManager orderManager;
			readonly OrderManager previousOrderManager;
			readonly List<int> extraNonBotClientIds = [];
			readonly Dictionary<int, List<Order>> queuedClientOrders = [];

			public World World { get; }
			public Player Neutral { get; }
			public Player[] Players { get; }

			public static string CreateMapTemplate(ModData modData, string tileset)
			{
				var dir = Path.Combine(Path.GetTempPath(), "nura2-spysat-tpl-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(dir);

				var ts = modData.DefaultTerrainInfo[tileset];
				var map = new Map(modData, ts, new Size(36, 36))
				{
					Title = "SpySatParityTestMap",
					Author = "Test",
					RequiresMod = modData.Manifest.Id,
					Visibility = MapVisibility.Lobby,
					Bounds = new Rectangle(1, 1, 34, 34),
					PlayerDefinitions = MiniYaml.FromString(PlayersYaml, "SpySatParityTestPlayers").ToList(),
					ActorDefinitions =
					[
						new MiniYamlNode("Actor0", new MiniYaml("mpspawn", [new MiniYamlNode("Owner", "Neutral"), new MiniYamlNode("Location", "4,4")])),
						new MiniYamlNode("Actor1", new MiniYaml("mpspawn", [new MiniYamlNode("Owner", "Neutral"), new MiniYamlNode("Location", "30,30")])),
						new MiniYamlNode("Actor2", new MiniYaml("mpspawn", [new MiniYamlNode("Owner", "Neutral"), new MiniYamlNode("Location", "4,30")]))
					],
					RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData)),
					WeaponDefinitions = new MiniYaml("", BuildHeadlessWeapons(modData))
				};
				map.Save(new Folder(dir));
				return dir;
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
					"SmudgeLayer", "WeatherPaletteEffect", "CrateSpawner", "RA2SpawnStartingUnits"
				};

				var playerStripTypes = new HashSet<string>
				{
					"ProductionIconOverlayManager", "PlayerRadarTerrain", "PlaceBeacon", "ConquestVictoryConditions"
				};

				var whitelist = new HashSet<string>(ActorWhitelist);

				nodes.Add(new MiniYamlNode("^ExistsInWorld", new MiniYaml("", [new MiniYamlNode("-RenderDebugState", "")])));
				nodes.Add(new MiniYamlNode("^GainsExperience", new MiniYaml("",
				[
					new MiniYamlNode("GainsExperience", new MiniYaml("", [new MiniYamlNode("-LevelUpImage", "")]))
				])));

				foreach (var (actorName, actorInfo) in modData.DefaultRules.Actors)
				{
					if (!whitelist.Contains(actorName))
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
									or "Refinery" or "DockHost" or "FreeActor" or "RallyPoint"
									or "SpawnActorOnDeath" or "CashTrickler" or "GivesCashOnCapture"
									or "ShakeOnDeath" or "AmbientSound" or "SlaveMiner")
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
				var overridesByWeapon = new Dictionary<string, List<MiniYamlNode>>();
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

				foreach (var weaponNode in MiniYaml.Load(modData.DefaultFileSystem, modData.Manifest.Weapons, null))
				{
					if (weaponNode.Key.StartsWith('^'))
						continue;

					foreach (var child in weaponNode.Value.Nodes)
					{
						if (child.Key.StartsWith("Warhead", StringComparison.Ordinal) && child.Value.Value == "CreateEffect")
						{
							if (!overridesByWeapon.TryGetValue(weaponNode.Key, out var list))
								overridesByWeapon[weaponNode.Key] = list = [];

							list.Add(new MiniYamlNode(child.Key, new MiniYaml(child.Value.Value,
							[
								new MiniYamlNode("ValidTargets", "HeadlessDisabled")
							])));
						}
						else if (child.Key.StartsWith("Warhead", StringComparison.Ordinal) && child.Value.Value == "LeaveSmudge")
						{
							if (!overridesByWeapon.TryGetValue(weaponNode.Key, out var list))
								overridesByWeapon[weaponNode.Key] = list = [];

							list.Add(new MiniYamlNode(child.Key, new MiniYaml(child.Value.Value,
							[
								new MiniYamlNode("Chance", "0")
							])));
						}
					}
				}

				return overridesByWeapon.Select(kv => new MiniYamlNode(kv.Key, new MiniYaml("", kv.Value))).ToList();
			}

			public SpySatParitySim(ModData modData, string mapDir, string[] factions, int[] teams = null, bool fogEnabled = false)
			{
				Game.ModData = modData;
				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRulesException, Is.Null,
					$"SpySat parity test map custom rules failed: {reloaded.InvalidCustomRulesException}");

				orderManager = new OrderManager(new EchoConnection());
				previousOrderManager = (OrderManager)GameOrderManagerField.GetValue(null);
				GameOrderManagerField.SetValue(null, orderManager);

				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 9001;
				var fogVal = fogEnabled ? "True" : "False";
				lobbyInfo.GlobalSettings.LobbyOptions["explored"] = new Session.LobbyOptionState { Value = "False", PreferredValue = "False" };
				lobbyInfo.GlobalSettings.LobbyOptions["fog"] = new Session.LobbyOptionState { Value = fogVal, PreferredValue = fogVal };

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
					lobbyInfo.Slots[slotName] = new Session.Slot { PlayerReference = slotName, Closed = false };
					var clientIndex = i + 2;
					lobbyInfo.Clients.Add(new Session.Client
					{
						Index = clientIndex,
						Name = $"Player{i + 1}",
						Faction = factions[i],
						Slot = slotName,
						Team = teams != null ? teams[i] : i + 1,
						SpawnPoint = i + 1,
						Color = Color.FromArgb(255, i == 0 ? 64 : 220, 64, i == 0 ? 220 : 64),
						State = Session.ClientState.Ready
					});
					extraNonBotClientIds.Add(clientIndex);
					queuedClientOrders[clientIndex] = [];
				}

				World = new World(reloaded, modData, orderManager, WorldType.Regular);
				orderManager.World = World;
				World.LoadComplete(null);
				orderManager.StartGame();

				foreach (var clientId in extraNonBotClientIds)
					orderManager.ReceiveOrders(clientId, (1, new OrderPacket([])));

				Neutral = World.Players.Single(p => p.InternalName == "Neutral");
				Players = Enumerable.Range(0, factions.Length)
					.Select(i => World.Players.Single(p => p.InternalName == $"Multi{i}"))
					.ToArray();

				Tick(2);
			}

			public CPos Cell(int x, int y) => new MPos(x, y).ToCPos(World.Map);

			public Actor Spawn(string type, Player owner, CPos loc)
			{
				var actor = World.CreateActor(type, [new OwnerInit(owner), new LocationInit(loc), new FacingInit(WAngle.Zero)]);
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

		static string FindEngineDirectory()
		{
			var candidates = new[]
			{
				Directory.GetCurrentDirectory(),
				AppContext.BaseDirectory,
				Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..")),
				Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..")),
				Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."))
			};

			foreach (var candidate in candidates)
			{
				var dir = candidate;
				while (!string.IsNullOrEmpty(dir))
				{
					if (Directory.Exists(Path.Combine(dir, "mods", "ra2")) && Directory.Exists(Path.Combine(dir, "mods", "yr")))
						return dir;
					dir = Path.GetDirectoryName(dir);
				}
			}

			return null;
		}
	}
}
