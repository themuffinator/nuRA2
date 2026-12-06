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
using OpenRA.GameRules;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.FileSystem;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.RA2.Traits.SupportPowers;
using OpenRA.Mods.RA2.Warheads;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class YRExpansionTest
	{
		string engineDir;
		string previousEngineDir;
		string previousSupportDir;
		string tempSupportDir;
		string yrMapTemplateDir;
		string yrSoakMapDir;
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
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-yr-test-support-" + Guid.NewGuid().ToString("N"));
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
			_ = typeof(RA2ExpansionSettings).Assembly;

			var modSearchPaths = new[] { Path.Combine(engineDir, "mods") };
			var mods = new InstalledMods(modSearchPaths, []);
			Assert.That(mods.ContainsKey("ra2"), Is.True, "Could not discover ra2 mod.");
			Assert.That(mods.ContainsKey("yr"), Is.True, "Could not discover yr mod.");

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
			yrMapTemplateDir = YRHeadlessSim.CreateMapTemplate(yrModData, spawnStartingUnits: false);
			yrSoakMapDir = YRHeadlessSim.CreateMapTemplate(yrModData, spawnStartingUnits: true);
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
				if (!string.IsNullOrEmpty(yrSoakMapDir) && Directory.Exists(yrSoakMapDir))
					Directory.Delete(yrSoakMapDir, true);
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
				if (File.Exists(Path.Combine(dir.FullName, "mods", "ra2", "mod.yaml"))
					&& File.Exists(Path.Combine(dir.FullName, "mods", "yr", "mod.yaml")))
					return dir.FullName;

				dir = dir.Parent;
			}

			return null;
		}

		[TestCase(TestName = "YR-01: Pure RA2 and Yuri's Revenge manifests maintain zero cross-contamination and clean mode settings")]
		public void ManifestIsolationAndModeSettings()
		{
			Assert.That(RA2ExpansionManager.IsYurisRevenge(ra2ModData), Is.False);
			Assert.That(RA2ExpansionManager.IsYurisRevenge(yrModData), Is.True);
			Assert.That(yrModData.Manifest.Metadata.Hidden, Is.True);

			var ra2Loader = ra2ModData.FileSystemLoader as RA2FileSystemLoader;
			var yrLoader = yrModData.FileSystemLoader as RA2FileSystemLoader;
			Assert.That(ra2Loader, Is.Not.Null);
			Assert.That(yrLoader, Is.Not.Null);
			Assert.That(ra2Loader.IsYurisRevenge, Is.False);
			Assert.That(yrLoader.IsYurisRevenge, Is.True);
			Assert.That(yrLoader.MountExpandMdArchives, Is.True);

			var ra2Factions = ra2Rules.Actors[SystemActors.World].TraitInfos<FactionInfo>().Select(f => f.InternalName).ToHashSet();
			var yrFactions = yrRules.Actors[SystemActors.World].TraitInfos<FactionInfo>().Select(f => f.InternalName).ToHashSet();
			Assert.That(ra2Factions.Contains("yuri"), Is.False);
			Assert.That(yrFactions.Contains("yuri"), Is.True);

			var yrExclusiveActors = new[] { "yacnst", "yapowr", "yabrck", "yagrnd", "yagntc", "yappet", "boris", "bfrt", "ggi", "robo", "schp", "caslab", "lunr" };
			foreach (var actor in yrExclusiveActors)
			{
				Assert.That(ra2Rules.Actors.ContainsKey(actor), Is.False, $"Pure RA2 should not contain YR actor `{actor}`.");
				Assert.That(yrRules.Actors.ContainsKey(actor), Is.True, $"Yuri's Revenge should define actor `{actor}`.");
			}

			Assert.That(ra2ModData.DefaultTerrainInfo.ContainsKey("DESERT"), Is.False);
			Assert.That(ra2ModData.DefaultTerrainInfo.ContainsKey("LUNAR"), Is.False);
			Assert.That(ra2ModData.DefaultTerrainInfo.ContainsKey("URBANN"), Is.False);
			Assert.That(yrModData.DefaultTerrainInfo.ContainsKey("DESERT"), Is.True);
			Assert.That(yrModData.DefaultTerrainInfo.ContainsKey("LUNAR"), Is.True);
			Assert.That(yrModData.DefaultTerrainInfo.ContainsKey("URBANN"), Is.True);

			Assert.That(RA2ExpansionManager.NormalizeMode(null), Is.EqualTo("ra2"));
			Assert.That(RA2ExpansionManager.NormalizeMode("unknown"), Is.EqualTo("ra2"));
			Assert.That(RA2ExpansionManager.NormalizeMode("YR"), Is.EqualTo("yr"));

			RA2ExpansionManager.SavePreferredMode(yrModData, enableYurisRevenge: true);
			Assert.That(RA2ExpansionManager.GetPreferredMode(yrModData), Is.EqualTo("yr"));
			RA2ExpansionManager.SavePreferredMode(yrModData, enableYurisRevenge: false);
			Assert.That(RA2ExpansionManager.GetPreferredMode(yrModData), Is.EqualTo("ra2"));
		}

		[TestCase(TestName = "YR-01: Random country picks uniformly across all playable countries (1/9 in RA2, 1/10 in YR)")]
		public void RandomCountryMatchesRetailUniformSelection()
		{
			var expectedRa2Countries = new[] { "america", "germany", "england", "france", "korea", "cuba", "libya", "iraq", "russia" };
			var expectedYrCountries = new[] { "america", "germany", "england", "france", "korea", "cuba", "libya", "iraq", "russia", "yuri" };

			var ra2Factions = ra2Rules.Actors[SystemActors.World].TraitInfos<FactionInfo>().ToList();
			var yrFactions = yrRules.Actors[SystemActors.World].TraitInfos<FactionInfo>().ToList();

			var ra2Random = ra2Factions.Single(f => f.InternalName == "Random");
			var yrRandom = yrFactions.Single(f => f.InternalName == "Random");

			Assert.That(ra2Random.RandomFactionMembers, Is.EquivalentTo(expectedRa2Countries));
			Assert.That(yrRandom.RandomFactionMembers, Is.EquivalentTo(expectedYrCountries));

			// Verify ResolveFaction picks each country uniformly (~1/9 in RA2, ~1/10 in YR) rather than weighting by side (which gave Yuri 1/3).
			const int Samples = 10000;

			var ra2Rng = new Support.MersenneTwister(12345);
			var ra2Counts = expectedRa2Countries.ToDictionary(c => c, _ => 0);
			for (var i = 0; i < Samples; i++)
			{
				var resolved = Player.ResolveFaction("Random", ra2Factions, ra2Rng);
				Assert.That(ra2Counts.ContainsKey(resolved.InternalName), Is.True, $"Unexpected RA2 random country: {resolved.InternalName}");
				ra2Counts[resolved.InternalName]++;
			}

			foreach (var (country, count) in ra2Counts)
				Assert.That(count, Is.InRange(950, 1300), $"Expected uniform ~1/9 share for RA2 country `{country}`, got {count}/{Samples}.");

			var yrRng = new Support.MersenneTwister(12345);
			var yrCounts = expectedYrCountries.ToDictionary(c => c, _ => 0);
			for (var i = 0; i < Samples; i++)
			{
				var resolved = Player.ResolveFaction("Random", yrFactions, yrRng);
				Assert.That(yrCounts.ContainsKey(resolved.InternalName), Is.True, $"Unexpected YR random country: {resolved.InternalName}");
				yrCounts[resolved.InternalName]++;
			}

			foreach (var (country, count) in yrCounts)
				Assert.That(count, Is.InRange(850, 1150), $"Expected uniform ~1/10 share for YR country `{country}`, got {count}/{Samples}.");

			// Side-specific random options still pick strictly within their respective sides.
			var sideRng = new Support.MersenneTwister(54321);
			for (var i = 0; i < 200; i++)
			{
				Assert.That(Player.ResolveFaction("random-allies", yrFactions, sideRng).Side, Is.EqualTo("Allies"));
				Assert.That(Player.ResolveFaction("random-soviets", yrFactions, sideRng).Side, Is.EqualTo("Soviets"));
			}
		}

		[TestCase(TestName = "YR-01: Integrated expansion toggle control exists in Main Menu, Campaign, and Skirmish Lobby chrome")]
		public void ExpansionToggleChromeExistsInMenus()
		{
			foreach (var chromePath in new[] { "ra2|chrome/mainmenu.yaml", "ra2|chrome/campaign.yaml", "ra2|chrome/lobby.yaml" })
			{
				using var stream = yrModData.DefaultFileSystem.Open(chromePath);
				using var reader = new StreamReader(stream);
				var content = reader.ReadToEnd();
				Assert.That(content, Does.Contain("EXPANSION_TOGGLE"), $"{chromePath} should contain EXPANSION_TOGGLE container.");
				Assert.That(content, Does.Contain("EXPANSION_RA2_BUTTON"), $"{chromePath} should contain EXPANSION_RA2_BUTTON button.");
				Assert.That(content, Does.Contain("EXPANSION_YR_BUTTON"), $"{chromePath} should contain EXPANSION_YR_BUTTON button.");
			}
		}

		[TestCase(TestName = "YR-02: Complete Yuri faction roster, structures, voices, music, and Yuri HUD chrome assets are configured")]
		public void CompleteYuriFactionRosterAndAudioConfigured()
		{
			var yuriActors = new[]
			{
				"init", "yengineer", "brute", "virus", "viruscloud", "yuri", "yuripr", "slav",
				"pcv", "smin", "ltnk", "ytnk", "caos", "tele", "mind", "disk", "bsub", "yhvr",
				"yacnst", "yapowr", "yabrck", "yarefn", "yaweap", "yayard", "yagrnd", "napsis",
				"yatech", "naclon", "gafwll", "natbnk", "yaggun", "yapsyt", "yagntc", "yappet"
			};
			foreach (var actor in yuriActors)
				Assert.That(yrRules.Actors.ContainsKey(actor), Is.True, $"Missing Yuri actor `{actor}`.");

			var yuriClonePrereqs = yrRules.Actors["yuri"].TraitInfo<BuildableInfo>().Prerequisites;
			Assert.That(yuriClonePrereqs.Any(p => p.Contains("infantry.yuri", StringComparison.OrdinalIgnoreCase)), Is.True);
			Assert.That(yrRules.Actors["yabrck"].TraitInfos<ProvidesPrerequisiteInfo>().Any(p => p.Prerequisite == "infantry.yuri"), Is.True);
			Assert.That(yuriClonePrereqs.Any(p => p.Contains("nahand", StringComparison.OrdinalIgnoreCase)), Is.False);

			var cloningPrereqs = yrRules.Actors["naclon"].TraitInfo<BuildableInfo>().Prerequisites;
			Assert.That(cloningPrereqs.Any(p => p.Contains("yuri", StringComparison.OrdinalIgnoreCase)), Is.True);
			Assert.That(cloningPrereqs.Any(p => p.Contains("soviet", StringComparison.OrdinalIgnoreCase)), Is.False);

			foreach (var track in new[] { "brainfre", "drok", "deceiver", "phatatta", "bully", "defend", "tactics", "trancelv", "credits", "score" })
				Assert.That(yrRules.Music.ContainsKey(track), Is.True, $"Missing YR soundtrack track `{track}`.");
			Assert.That(yrRules.Music["credits"].Filename, Is.EqualTo("optionx.wav"));
			Assert.That(yrRules.Music["score"].Filename, Is.EqualTo("scorex.wav"));

			var yuriVoices = new[]
			{
				"InitiateVoice", "BruteVoice", "VirusVoice", "YuriCloneVoice", "YuriPrimeVoice",
				"SlaveVoice", "MastermindVoice", "FloatingDiscVoice", "BoomerVoice"
			};
			foreach (var voice in yuriVoices)
				Assert.That(yrRules.Voices.ContainsKey(voice.ToLowerInvariant()), Is.True, $"Missing YR voice set `{voice}`.");
		}

		[TestCase(TestName = "YR-02: Bio Reactor scales power from +150 to +650 with 5 garrisoned Initiates")]
		public void BioReactorScalesPowerWithOccupants()
		{
			using var sim = new YRHeadlessSim(yrModData, yrMapTemplateDir);
			var reactor = sim.Spawn("yapowr", sim.Yuri, sim.Cell(6, 6));
			var powerManager = sim.Yuri.PlayerActor.Trait<PowerManager>();
			Assert.That(powerManager.PowerProvided, Is.EqualTo(150));

			var cargo = reactor.Trait<Cargo>();
			for (var i = 1; i <= 5; i++)
			{
				var init = sim.Spawn("init", sim.Yuri, sim.Cell(5, 5));
				cargo.Load(reactor, init);
				sim.Tick(2);
				Assert.That(powerManager.PowerProvided, Is.EqualTo(150 + i * 100), $"Bio Reactor power should scale to {150 + i * 100} with {i} occupants.");
			}
		}

		[TestCase(TestName = "YR-02: Grinder recycles friendly units for a 100% build-cost credit refund")]
		public void GrinderRefundsFullUnitCost()
		{
			using var sim = new YRHeadlessSim(yrModData, yrMapTemplateDir);
			var grinder = sim.Spawn("yagrnd", sim.Yuri, sim.Cell(8, 8));
			var tank = sim.Spawn("ltnk", sim.Yuri, sim.Cell(7, 8));
			var resources = sim.Yuri.PlayerActor.Trait<PlayerResources>();
			var expectedRefund = yrRules.Actors["ltnk"].TraitInfo<ValuedInfo>().Cost;
			var beforeCash = resources.Cash;

			grinder.Trait<Grinder>().GrindUnit(grinder, tank);
			sim.Tick(2);

			Assert.That(tank.Disposed || tank.IsDead, Is.True, "Grinded unit should be removed from world.");
			Assert.That(resources.Cash, Is.EqualTo(beforeCash + expectedRefund), "Grinder should refund 100% of unit build cost.");
		}

		[TestCase(TestName = "YR-02: Deployed Slave Miner spawns 5 autonomous Slaves and frees them to liberator on death")]
		public void SlaveMinerSpawnsAndFreesSlaves()
		{
			using var sim = new YRHeadlessSim(yrModData, yrMapTemplateDir);
			var miner = sim.Spawn("yarefn", sim.Yuri, sim.Cell(8, 8));
			sim.Tick(5);

			var slaveMiner = miner.Trait<SlaveMiner>();
			Assert.That(slaveMiner.ActiveSlaveCount, Is.EqualTo(5), "Deployed Slave Miner should spawn 5 Slaves.");
			var slaves = slaveMiner.Slaves.ToArray();
			Assert.That(slaves.All(s => s.Owner == sim.Yuri), Is.True);

			var killer = sim.Spawn("mtnk", sim.Allies, sim.Cell(4, 8));
			miner.Kill(killer);
			sim.Tick(3);

			Assert.That(slaves.All(s => !s.IsDead && s.Owner == sim.Allies), Is.True,
				"Destroying a Slave Miner should free surviving Slaves to the liberating player.");
		}

		[TestCase(TestName = "YR-02: Gatling Tank ramps across 3 firing stages and cools back down")]
		public void GatlingWeaponRampsAndCoolsDown()
		{
			using var sim = new YRHeadlessSim(yrModData, yrMapTemplateDir);
			var tank = sim.Spawn("ytnk", sim.Yuri, sim.Cell(6, 6));
			var gatling = tank.Trait<GatlingWeapon>();
			var target = sim.Spawn("mtnk", sim.Allies, sim.Cell(9, 6));

			Assert.That(gatling.CurrentStage, Is.EqualTo(1));
			var armament = tank.TraitsImplementing<Armament>().First();

			for (var i = 0; i < 12; i++)
			{
				((INotifyAttack)gatling).Attacking(tank, Target.FromActor(target), armament, null);
				sim.Tick(1);
			}

			Assert.That(gatling.CurrentStage, Is.GreaterThanOrEqualTo(2), "Sustained fire should ramp Gatling weapon past Stage 1.");

			for (var i = 0; i < 20; i++)
			{
				((INotifyAttack)gatling).Attacking(tank, Target.FromActor(target), armament, null);
				sim.Tick(1);
			}

			Assert.That(gatling.CurrentStage, Is.EqualTo(3), "Continued fire should reach maximum Stage 3.");

			// Remove the target so the tank stops auto-firing and cools down.
			target.Dispose();
			sim.Tick(120);
			Assert.That(gatling.CurrentStage, Is.EqualTo(1), "Idle Gatling weapon should cool back down to Stage 1.");
		}

		[TestCase(TestName = "YR-02: Chaos Drone inflicts Berserk on ground troops while Chaos Drone and Robot Tank stay immune")]
		public void ChaosDroneInflictsBerserkWithImmunities()
		{
			using var sim = new YRHeadlessSim(yrModData, yrMapTemplateDir);
			var chaos = sim.Spawn("caos", sim.Yuri, sim.Cell(6, 6));
			var victim = sim.Spawn("e1", sim.Allies, sim.Cell(7, 6));
			var robot = sim.Spawn("robo", sim.Allies, sim.Cell(7, 7));

			var chaosWeapon = sim.World.Map.Rules.Weapons["chaosattack"];
			YRHeadlessSim.FireWeaponAt(chaosWeapon, chaos, victim);
			sim.Tick(2);

			Assert.That(victim.Trait<Berserkable>().IsBerserk, Is.True, "Standard infantry should become berserk from Chaos Gas.");
			Assert.That(robot.TraitOrDefault<Berserkable>(), Is.Null, "Robot Tank should be immune to Berserk gas.");
			Assert.That(chaos.TraitOrDefault<Berserkable>(), Is.Null, "Chaos Drone should be immune to Berserk gas.");
		}

		[TestCase(TestName = "YR-02: Magnetron lifts/pulls enemy vehicles, Virus spawns poison cloud on kill, and Floating Disc drains cash/power")]
		public void MagnetronVirusAndFloatingDiscMechanics()
		{
			using var sim = new YRHeadlessSim(yrModData, yrMapTemplateDir);
			var magnetron = sim.Spawn("tele", sim.Yuri, sim.Cell(5, 6));
			var enemyTank = sim.Spawn("mtnk", sim.Allies, sim.Cell(11, 6));
			var startDist = (enemyTank.CenterPosition - magnetron.CenterPosition).HorizontalLength;

			YRHeadlessSim.FireWeaponAt(sim.World.Map.Rules.Weapons["magneticbeam"], magnetron, enemyTank);
			sim.Tick(20);
			var afterDist = (enemyTank.CenterPosition - magnetron.CenterPosition).HorizontalLength;
			Assert.That(afterDist, Is.LessThan(startDist), "Magnetron beam should pull enemy vehicles closer.");
			Assert.That(enemyTank.CenterPosition.Z, Is.GreaterThan(sim.World.Map.CenterOfCell(enemyTank.Location).Z),
				"Magnetron beam should levitate enemy vehicles into the air.");

			var virus = sim.Spawn("virus", sim.Yuri, sim.Cell(4, 10));
			var targetInf = sim.Spawn("e1", sim.Allies, sim.Cell(8, 10));
			YRHeadlessSim.FireWeaponAt(sim.World.Map.Rules.Weapons["virusgun"], virus, targetInf);
			sim.Tick(3);
			Assert.That(targetInf.IsDead, Is.True);
			Assert.That(sim.World.Actors.Any(a => a.Info.Name == "viruscloud" && !a.Disposed), Is.True,
				"Virus killing infantry should spawn a lingering viruscloud.");

			var disc = sim.Spawn("disk", sim.Yuri, sim.Cell(6, 14));
			var enemyRef = sim.Spawn("garefn", sim.Allies, sim.Cell(8, 14));
			var alliesRes = sim.Allies.PlayerActor.Trait<PlayerResources>();
			var yuriRes = sim.Yuri.PlayerActor.Trait<PlayerResources>();
			alliesRes.GiveCash(1000);
			var yuriBefore = yuriRes.Cash;
			var alliesBefore = alliesRes.Cash;

			YRHeadlessSim.FireWeaponAt(sim.World.Map.Rules.Weapons["diskdrain"], disc, enemyRef);
			sim.Tick(2);
			Assert.That(alliesRes.Cash, Is.LessThan(alliesBefore), "Floating Disc should steal cash from enemy refinery.");
			Assert.That(yuriRes.Cash, Is.GreaterThan(yuriBefore), "Floating Disc owner should receive stolen cash.");
		}

		[TestCase(TestName = "YR-02: Mastermind overload, Yuri Prime building capture, Genetic Mutator, and Psychic Dominator work cleanly")]
		public void PsychicAndGeneticSuperweaponsAndMastermind()
		{
			using var sim = new YRHeadlessSim(yrModData, yrMapTemplateDir);

			var mastermind = sim.Spawn("mind", sim.Yuri, sim.Cell(5, 5));
			var mindCtrl = mastermind.Trait<MindController>();
			var mcArmament = mastermind.TraitsImplementing<Armament>().First();
			var targets = new[]
			{
				sim.Spawn("mtnk", sim.Allies, sim.Cell(7, 4)),
				sim.Spawn("mtnk", sim.Allies, sim.Cell(7, 5)),
				sim.Spawn("mtnk", sim.Allies, sim.Cell(7, 6)),
				sim.Spawn("mtnk", sim.Allies, sim.Cell(7, 7))
			};

			foreach (var t in targets)
			{
				((INotifyAttack)mindCtrl).Attacking(mastermind, Target.FromActor(t), mcArmament, null);
				sim.Tick(1);
			}

			Assert.That(targets.All(t => t.Owner == sim.Yuri), Is.True, "Mastermind should mind-control all 4 enemy vehicles.");

			var hpBefore = mastermind.Trait<Health>().HP;
			sim.Tick(80);
			Assert.That(mastermind.Trait<Health>().HP, Is.LessThan(hpBefore),
				"Mastermind controlling more than 3 units should take psychic overload damage.");

			var yuriPrimeMc = yrRules.Actors["yuripr"].TraitInfo<MindControllerInfo>();
			Assert.That(yuriPrimeMc.InvalidTargetTypes.Contains("Structure"), Is.False, "Yuri Prime should be allowed to mind-control buildings.");
			Assert.That(yuriPrimeMc.InvalidTargetTypes.Contains("Air"), Is.True, "Yuri Prime must not mind-control airborne aircraft.");

			var mutatorBldg = sim.Spawn("yagntc", sim.Yuri, sim.Cell(4, 14));
			var victimInf = sim.Spawn("e1", sim.Allies, sim.Cell(11, 14));
			var mutateOrder = new Order("GeneticMutator", mutatorBldg, Target.FromCell(sim.World, sim.Cell(11, 14)), false);
			mutatorBldg.Trait<GeneticMutatorPower>().Activate(mutatorBldg, mutateOrder, null);
			sim.Tick(3);
			Assert.That(victimInf.IsDead || victimInf.Disposed, Is.True, "Genetic Mutator should immediately dissolve mutated infantry into GENDEATH.");
			sim.Tick(65);
			Assert.That(sim.World.Actors.Any(a => a.Info.Name == "brute" && a.Owner == sim.Yuri && !a.Disposed), Is.True,
				"Genetic Mutator should spawn a Yuri-owned Brute once GENDEATH completes.");

			var dominator = sim.Spawn("yappet", sim.Yuri, sim.Cell(4, 18));
			var enemyUnit = sim.Spawn("htnk", sim.Soviets, sim.Cell(11, 18));
			var domOrder = new Order("PsychicDominator", dominator, Target.FromCell(sim.World, sim.Cell(11, 18)), false);
			dominator.Trait<PsychicDominatorPower>().Activate(dominator, domOrder, null);
			sim.Tick(90);
			Assert.That(enemyUnit.Owner, Is.EqualTo(sim.Yuri), "Psychic Dominator should permanently mind-control surviving enemy units.");
		}

		[TestCase(TestName = "YR-03: Allied, Soviet, Tech additions, Force Shield, Industrial Plant, and v1.001 balance parity")]
		public void AlliedSovietTechAdditionsAndBalanceParity()
		{
			Assert.That(yrRules.Actors["tany"].TraitInfo<ValuedInfo>().Cost, Is.EqualTo(1500));
			Assert.That(yrRules.Actors["tany"].TraitInfo<HealthInfo>().HP, Is.EqualTo(200));
			Assert.That(yrRules.Actors["terror"].TraitInfo<HealthInfo>().HP, Is.EqualTo(75));
			Assert.That(yrRules.Actors["dtruck"].TraitInfo<MobileInfo>().Speed, Is.EqualTo(75));
			Assert.That(yrRules.Actors["zep"].TraitInfo<ArmorInfo>().Type, Is.EqualTo("Medium"));
			Assert.That(yrRules.Actors["civan"].TraitInfo<ValuedInfo>().Cost, Is.EqualTo(1750));

			Assert.That(yrRules.Actors["ggi"].HasTraitInfo<GrantConditionOnDeployInfo>(), Is.True);
			Assert.That(yrRules.Actors["robo"].TraitInfo<MobileInfo>().Locomotor, Is.EqualTo("hover"));
			Assert.That(yrRules.Actors["bfrt"].HasTraitInfo<AttackOpenToppedInfo>(), Is.True);
			Assert.That(yrRules.Actors["bfrt"].TraitInfo<CargoInfo>().MaxWeight, Is.EqualTo(5));
			Assert.That(yrRules.Actors["boris"].TraitInfos<ArmamentInfo>().Any(a => a.Weapon == "BorisFlare"), Is.True);
			Assert.That(yrRules.Weapons["borisflare"].Warheads.OfType<CallAirstrikeWarhead>().Any(), Is.True);
			Assert.That(yrRules.Actors["schp"].HasTraitInfo<GrantConditionOnDeployInfo>(), Is.True);
			Assert.That(yrRules.Actors["nabnkr"].TraitInfo<GarrisonableInfo>().MaxOccupants, Is.EqualTo(5));
			Assert.That(yrRules.Actors["naindp"].TraitInfos<ProvidesPrerequisiteInfo>().Any(p => p.Prerequisite == "industrialplant"), Is.True);
			Assert.That(yrRules.Actors["naradr"].HasTraitInfo<AirstrikePowerInfo>(), Is.True);

			Assert.That(yrRules.Actors["gatech"].HasTraitInfo<ForceShieldPowerInfo>(), Is.True);
			Assert.That(yrRules.Actors["natech"].HasTraitInfo<ForceShieldPowerInfo>(), Is.True);
			Assert.That(yrRules.Actors["yatech"].HasTraitInfo<ForceShieldPowerInfo>(), Is.True);

			using var sim = new YRHeadlessSim(yrModData, yrMapTemplateDir);
			var secretLab = sim.Spawn("caslab", sim.Neutral, sim.Cell(6, 6));
			Assert.That(secretLab.Trait<TechSecretLab>().GrantedPrerequisite, Is.Null);
			secretLab.ChangeOwner(sim.Yuri);
			sim.Tick(2);
			Assert.That(secretLab.Trait<TechSecretLab>().GrantedPrerequisite, Is.Not.Null.And.Not.Empty,
				"Capturing Tech Secret Lab should unlock a deterministic secret prerequisite.");

			var battleLab = sim.Spawn("gatech", sim.Allies, sim.Cell(6, 12));
			var targetBldg = sim.Spawn("gapowr", sim.Allies, sim.Cell(9, 12));
			var attacker = sim.Spawn("htnk", sim.Soviets, sim.Cell(11, 12));
			var shieldOrder = new Order("ForceShield", battleLab, Target.FromCell(sim.World, sim.Cell(9, 12)), false);
			battleLab.Trait<ForceShieldPower>().Activate(battleLab, shieldOrder, null);
			sim.Tick(2);

			var shieldHpBefore = targetBldg.Trait<Health>().HP;
			targetBldg.InflictDamage(attacker, new Damage(500));
			Assert.That(targetBldg.Trait<Health>().HP, Is.EqualTo(shieldHpBefore),
				"Force Shield should prevent damage to shielded structures.");
		}

		[TestCase(TestName = "YR-04: Desert, Lunar, and New Urban theaters, YR maps, and multi-faction AI lockstep soak pass cleanly")]
		public void YRTheatersMapsAndDeterministicYuriAISoak()
		{
			var availableTitles = yrModData.MapCache
				.Where(m => m.Status == MapStatus.Available)
				.Select(m => m.Title)
				.ToHashSet();

			Assert.That(availableTitles.Contains("Desert Oasis"), Is.True, "Missing Desert theater skirmish map in MapCache.");
			Assert.That(availableTitles.Contains("Sea of Tranquility"), Is.True, "Missing Lunar theater skirmish map in MapCache.");
			Assert.That(availableTitles.Contains("Metro Crossroads"), Is.True, "Missing New Urban theater skirmish map in MapCache.");

			var yrMapsDir = Path.Combine(engineDir, "mods", "yr", "maps");
			using var desertFolder = new Folder(Path.Combine(yrMapsDir, "desert-oasis"));
			using var lunarFolder = new Folder(Path.Combine(yrMapsDir, "lunar-crater"));
			using var urbanFolder = new Folder(Path.Combine(yrMapsDir, "new-urban-metro"));

			var desertMap = new Map(yrModData, desertFolder);
			var lunarMap = new Map(yrModData, lunarFolder);
			var urbanMap = new Map(yrModData, urbanFolder);
			Assert.That(desertMap.Tileset, Is.EqualTo("DESERT"));
			Assert.That(lunarMap.Tileset, Is.EqualTo("LUNAR"));
			Assert.That(urbanMap.Tileset, Is.EqualTo("URBANN"));
			Assert.That(desertMap.InvalidCustomRules, Is.False);
			Assert.That(lunarMap.InvalidCustomRules, Is.False);
			Assert.That(urbanMap.InvalidCustomRules, Is.False);

			var hashRun1 = RunDeterministicYuriSoak(out var yuriSpawnedPcv);
			var hashRun2 = RunDeterministicYuriSoak(out _);

			Assert.That(yuriSpawnedPcv, Is.True, "Yuri skirmish player should spawn its Yuri MCV (pcv) or Construction Yard (yacnst).");
			Assert.That(hashRun1, Is.EqualTo(hashRun2), "Two identical 3-faction YR AI runs must produce identical deterministic sync hashes.");
		}

		[TestCase(TestName = "Round 3: Psychic Dominator, Genetic Mutator subcells, SlaveMiner, Grinder cargo, Battle Fortress, Health clamp")]
		public void Round3YRMechanicsAndCombatInvariants()
		{
			using var sim = new YRHeadlessSim(yrModData, yrMapTemplateDir);

			// 1. Health clamps int.MinValue heal-overflow safely to MaxHP instead of killing the actor
			var healTank = sim.Spawn("mtnk", sim.Allies, sim.Cell(4, 4));
			var healHealth = healTank.Trait<Health>();
			healTank.InflictDamage(healTank, new Damage(50));
			Assert.That(healHealth.HP, Is.LessThan(healHealth.MaxHP));
			healTank.InflictDamage(healTank, new Damage(int.MinValue));
			Assert.That(healTank.IsDead, Is.False, "int.MinValue heal must not overflow and kill the actor.");
			Assert.That(healHealth.HP, Is.EqualTo(healHealth.MaxHP));

			// 2. Psychic Dominator captures normal enemies cleanly (surviving follow-up shockwave) and skips Iron-Curtained units
			var dominator = sim.Spawn("yappet", sim.Yuri, sim.Cell(4, 18));
			var normalVictim = sim.Spawn("mtnk", sim.Allies, sim.Cell(11, 18));
			var icVictim = sim.Spawn("mtnk", sim.Allies, sim.Cell(12, 18));
			normalVictim.TraitOrDefault<AutoTarget>()?.SetStance(normalVictim, UnitStance.HoldFire);
			icVictim.TraitOrDefault<AutoTarget>()?.SetStance(icVictim, UnitStance.HoldFire);
			var icToken = icVictim.GrantCondition("invulnerability");
			sim.Tick(1);

			var domOrder = new Order("PsychicDominator", dominator, Target.FromCell(sim.World, sim.Cell(11, 18)), false);
			dominator.Trait<PsychicDominatorPower>().Activate(dominator, domOrder, null);
			sim.Tick(90);

			Assert.That(normalVictim.IsDead, Is.False, "Newly captured unit in Psychic Dominator core must survive follow-up shockwave.");
			Assert.That(normalVictim.Owner, Is.EqualTo(sim.Yuri), "Psychic Dominator must permanently capture eligible unit.");
			Assert.That(icVictim.Owner, Is.EqualTo(sim.Allies), "Iron-Curtained unit must not be captured by Psychic Dominator.");
			icVictim.RevokeCondition(icToken);

			// 3. Genetic Mutator mutates multiple infantry on the same cell into distinct subcells and skips temporally frozen infantry
			var mutator = sim.Spawn("yagntc", sim.Yuri, sim.Cell(4, 12));
			var sharedCell = sim.Cell(12, 12);
			var inf1 = sim.World.CreateActor("e1",
				[new OwnerInit(sim.Allies), new LocationInit(sharedCell), new SubCellInit(SubCell.First), new FacingInit(WAngle.Zero)]);
			var inf2 = sim.World.CreateActor("e1",
				[new OwnerInit(sim.Allies), new LocationInit(sharedCell), new SubCellInit(SubCell.First + 1), new FacingInit(WAngle.Zero)]);
			var inf3 = sim.World.CreateActor("e1",
				[new OwnerInit(sim.Allies), new LocationInit(sharedCell), new SubCellInit(SubCell.First + 2), new FacingInit(WAngle.Zero)]);
			var protectedInf = sim.Spawn("e1", sim.Allies, sim.Cell(13, 12));
			protectedInf.Trait<TemporalErasable>().ApplyTemporalBeam(mutator, 1, 20);
			sim.Tick(1);

			var mutOrder = new Order("GeneticMutator", mutator, Target.FromCell(sim.World, sharedCell), false);
			mutator.Trait<GeneticMutatorPower>().Activate(mutator, mutOrder, null);
			sim.Tick(3);

			Assert.That(inf1.Disposed || inf1.IsDead, Is.True);
			Assert.That(inf2.Disposed || inf2.IsDead, Is.True);
			Assert.That(inf3.Disposed || inf3.IsDead, Is.True);
			Assert.That(protectedInf.IsDead || protectedInf.Disposed, Is.False, "Temporally frozen infantry must not be mutated.");
			Assert.That(protectedInf.Owner, Is.EqualTo(sim.Allies));

			sim.Tick(58);
			var brutesAtCell = sim.World.Actors
				.Where(a => a.Info.Name == "brute" && !a.Disposed && a.Owner == sim.Yuri && a.Location == sharedCell)
				.ToArray();
			Assert.That(brutesAtCell.Length, Is.EqualTo(3), "All 3 infantry on the shared cell should mutate into 3 Brutes.");
			var distinctSubCells = brutesAtCell.Select(b => b.Trait<Mobile>().FromSubCell).Distinct().Count();
			Assert.That(distinctSubCells, Is.EqualTo(3), "Mutated Brutes on the same cell must occupy distinct subcells.");

			// 4. Slave Miner owner change transfers existing slaves cleanly instead of wiping them
			var miner = sim.Spawn("yarefn", sim.Yuri, sim.Cell(18, 6));
			sim.Tick(5);
			var slaveMiner = miner.Trait<SlaveMiner>();
			Assert.That(slaveMiner.ActiveSlaveCount, Is.EqualTo(5));
			var slaves = slaveMiner.Slaves.ToArray();
			miner.ChangeOwner(sim.Allies);
			sim.Tick(3);
			Assert.That(slaveMiner.ActiveSlaveCount, Is.EqualTo(5), "Captured Slave Miner must retain its 5 active slaves.");
			Assert.That(slaves.All(s => !s.IsDead && !s.Disposed && s.Owner == sim.Allies), Is.True,
				"Captured Slave Miner slaves must transfer cleanly to the new owner.");

			// 5. Grinder refunds loaded transport (100% vehicle) + infantry passenger (50% retail Soylent)
			var grinder = sim.Spawn("yagrnd", sim.Yuri, sim.Cell(18, 14));
			var bfrt = sim.Spawn("bfrt", sim.Yuri, sim.Cell(17, 14));
			var passenger = sim.Spawn("e1", sim.Yuri, sim.Cell(16, 14));
			bfrt.Trait<Cargo>().Load(bfrt, passenger);
			sim.Tick(1);

			var yuriRes = sim.Yuri.PlayerActor.Trait<PlayerResources>();
			var expectedCost = yrRules.Actors["bfrt"].TraitInfo<ValuedInfo>().Cost + yrRules.Actors["e1"].TraitInfo<ValuedInfo>().Cost / 2;
			var cashBefore = yuriRes.Cash;
			var refunded = grinder.Trait<Grinder>().GrindUnit(grinder, bfrt);
			sim.Tick(2);
			Assert.That(refunded, Is.EqualTo(expectedCost), "Grinder must refund full vehicle cost plus 50% Soylent for loaded infantry.");
			Assert.That(yuriRes.Cash, Is.EqualTo(cashBefore + expectedCost));

			// 6. GatlingWeapon stays at Heat == 0 when idle from spawn (does not ramp spontaneously)
			var gatt = sim.Spawn("ytnk", sim.Yuri, sim.Cell(18, 20));
			gatt.TraitOrDefault<AutoTarget>()?.SetStance(gatt, UnitStance.HoldFire);
			sim.Tick(15);
			Assert.That(gatt.Trait<GatlingWeapon>().Heat, Is.EqualTo(0), "Idle Gatling Tank must remain at 0 heat.");

			// 7. Battle Fortress AttackOpenTopped does not double-tick passenger armaments
			var bfrt2 = sim.Spawn("bfrt", sim.Allies, sim.Cell(8, 22));
			var gi = sim.Spawn("e1", sim.Allies, sim.Cell(7, 22));
			var targetTank = sim.Spawn("ltnk", sim.Yuri, sim.Cell(10, 22));
			bfrt2.TraitOrDefault<AutoTarget>()?.SetStance(bfrt2, UnitStance.HoldFire);
			targetTank.TraitOrDefault<AutoTarget>()?.SetStance(targetTank, UnitStance.HoldFire);
			bfrt2.Trait<Cargo>().Load(bfrt2, gi);
			sim.Tick(1);

			// Inside Battle Fortress (in-open-topped), retail GI switches to its deployed para armament (OpenTransportWeapon=1)
			var giArmament = gi.TraitsImplementing<Armament>().First(a => a.Info.Name == "deployed" && !a.IsTraitDisabled);
			bfrt2.Trait<AttackOpenTopped>().DoAttack(bfrt2, Target.FromActor(targetTank));
			var reloadAfterShot = giArmament.FireDelay;
			Assert.That(reloadAfterShot, Is.GreaterThan(1), "Passenger armament should enter reload after firing out of Battle Fortress.");
			sim.Tick(1);
			Assert.That(giArmament.FireDelay, Is.EqualTo(reloadAfterShot - 1),
				"Passenger armament must tick down by exactly 1 per tick (not double-ticked by AttackOpenTopped).");
		}

		int RunDeterministicYuriSoak(out bool yuriSpawnedBase)
		{
			using var sim = new YRHeadlessSim(yrModData, yrSoakMapDir, activateBots: true);
			sim.Tick(150);

			yuriSpawnedBase = sim.World.Actors.Any(a =>
				a.Owner == sim.Yuri
				&& (a.Info.Name == "pcv" || a.Info.Name == "yacnst")
				&& !a.Disposed);

			return sim.World.SyncHash();
		}

		[TestCase(TestName = "Round 4 YR parity & trait fixes: warfactory prereq, bsub/yayard/yarefn/schp/bpln, LaserZap warheads, Garrisonable, AttackGarrison")]
		public void Round4YRRulesAndGameplayFixes()
		{
			// 1. gaweap & naweap provide warfactory prerequisite (fixes tnkd, ttnk, dtruck buildability).
			foreach (var factory in new[] { "gaweap", "naweap", "yaweap" })
			{
				var prereqs = yrRules.Actors[factory].TraitInfos<ProvidesPrerequisiteInfo>()
					.Select(p => p.Prerequisite)
					.ToArray();
				Assert.That(prereqs, Does.Contain("warfactory"), $"{factory} must provide the `warfactory` prerequisite.");
			}

			// 2. Retail YR v1.001: garobo & naindp go offline on low power (not directly Drainable by Disc); yarefn supports Spy cash infiltration.
			foreach (var poweredSupport in new[] { "garobo", "naindp" })
			{
				Assert.That(
					yrRules.Actors[poweredSupport].TraitInfos<ExternalConditionInfo>().Any(e => e.Condition == "disk-disabled"),
					Is.True,
					$"{poweredSupport} must define ExternalCondition for `disk-disabled`.");
				var targetTypes = yrRules.Actors[poweredSupport].TraitInfos<TargetableInfo>()
					.SelectMany(t => t.TargetTypes)
					.ToArray();
				Assert.That(targetTypes, Does.Not.Contain("DrainDisable"), $"{poweredSupport} is not directly Drainable in retail rulesmd.ini.");
			}

			Assert.That(
				yrRules.Actors["yarefn"].HasTraitInfo<InfiltrateForCashInfo>(),
				Is.True,
				"yarefn (Yuri Slave Miner refinery) must support Spy cash infiltration.");

			// 3. yayard repairs ships & has WaterStructure; ^Ship includes yayard in RepairableNear.
			Assert.That(yrRules.Actors["yayard"].HasTraitInfo<RepairsUnitsInfo>(), Is.True);
			var yayardTargets = yrRules.Actors["yayard"].TraitInfos<TargetableInfo>()
				.SelectMany(t => t.TargetTypes)
				.ToArray();
			Assert.That(yayardTargets, Does.Contain("WaterStructure"));
			var bsubRepair = yrRules.Actors["bsub"].TraitInfoOrDefault<RepairableNearInfo>();
			Assert.That(bsubRepair, Is.Not.Null);
			Assert.That(bsubRepair.RepairActors, Does.Contain("yayard"));

			// 4. Boomer sub has Cloak (underwater) + Targetable@underwater + DetectCloaked.
			var bsubCloak = yrRules.Actors["bsub"].TraitInfoOrDefault<CloakInfo>();
			Assert.That(bsubCloak, Is.Not.Null);
			Assert.That(bsubCloak.CloakedCondition, Is.EqualTo("underwater"));
			Assert.That(yrRules.Actors["bsub"].HasTraitInfo<DetectCloakedInfo>(), Is.True);
			Assert.That(
				yrRules.Actors["bsub"].TraitInfos<TargetableInfo>().Any(t => t.TargetTypes.Contains("Underwater")),
				Is.True);

			// 5. Boris MiG has 2-shot AmmoPool, Siege Chopper lands before deploy, Mastermind shows 3 MC pips.
			var bplnAmmo = yrRules.Actors["bpln"].TraitInfoOrDefault<AmmoPoolInfo>();
			Assert.That(bplnAmmo, Is.Not.Null);
			Assert.That(bplnAmmo.Ammo, Is.EqualTo(2));

			var schpDeploy = yrRules.Actors["schp"].TraitInfoOrDefault<GrantConditionOnDeployInfo>();
			Assert.That(schpDeploy, Is.Not.Null);
			Assert.That(schpDeploy.LandBeforeDeploy, Is.True);

			var mindPips = yrRules.Actors["mind"].TraitInfoOrDefault<WithMindControllerPipsDecorationInfo>();
			Assert.That(mindPips, Is.Not.Null);
			Assert.That(mindPips.PipCount, Is.EqualTo(3));

			// 6. Headless runtime checks for LaserZap warheads, MindControllable same-tick revoke, Garrisonable capture, AttackGarrison tick.
			using var sim = new YRHeadlessSim(yrModData, yrMapTemplateDir);

			// 6a. MagnetronPullWarhead & DrainTargetWarhead must work when invoked via LaserZap (Target.FromPos + WeaponTarget).
			var mag = sim.Spawn("tele", sim.Yuri, sim.Cell(8, 8));
			var victimTank = sim.Spawn("mtnk", sim.Allies, sim.Cell(11, 8));
			var magWeapon = sim.World.Map.Rules.Weapons["magneticbeam"];
			var initialTankPos = victimTank.CenterPosition;
			magWeapon.Impact(Target.FromPos(victimTank.CenterPosition), new WarheadArgs
			{
				Weapon = magWeapon,
				Source = mag.CenterPosition,
				SourceActor = mag,
				WeaponTarget = Target.FromActor(victimTank),
				ImpactPosition = victimTank.CenterPosition,
			});
			sim.Tick(4);
			Assert.That(victimTank.CenterPosition, Is.Not.EqualTo(initialTankPos),
				"MagnetronPullWarhead must resolve Target.FromPos via args.WeaponTarget just like LaserZap emits.");

			var disk = sim.Spawn("disk", sim.Yuri, sim.Cell(16, 16));
			var refinery = sim.Spawn("garefn", sim.Allies, sim.Cell(18, 16));
			var alliesCash = sim.Allies.PlayerActor.Trait<PlayerResources>();
			var yuriCash = sim.Yuri.PlayerActor.Trait<PlayerResources>();
			alliesCash.ChangeCash(1000);
			var yuriCashBefore = yuriCash.Cash;
			var drainWeapon = sim.World.Map.Rules.Weapons["diskdrain"];
			drainWeapon.Impact(Target.FromPos(refinery.CenterPosition), new WarheadArgs
			{
				Weapon = drainWeapon,
				Source = disk.CenterPosition,
				SourceActor = disk,
				WeaponTarget = Target.FromActor(refinery),
				ImpactPosition = refinery.CenterPosition,
			});
			sim.Tick(2);
			Assert.That(yuriCash.Cash, Is.GreaterThan(yuriCashBefore),
				"DrainTargetWarhead must resolve Target.FromPos via args.WeaponTarget so Floating Disc LaserZap drains cash.");

			// 6b. MindControllable same-tick capture + revoke must cleanly restore original owner.
			var mcTarget = sim.Spawn("mtnk", sim.Allies, sim.Cell(4, 22));
			var yuriCtrl = sim.Spawn("yuri", sim.Yuri, sim.Cell(24, 4));
			var mc = mcTarget.Trait<MindControllable>();
			mc.LinkMaster(mcTarget, yuriCtrl);
			mc.RevokeMindControl(mcTarget);
			sim.Tick(2);
			Assert.That(mcTarget.Owner, Is.EqualTo(sim.Allies),
				"Same-tick MindControllable capture + revoke must leave the actor owned by its original owner.");
			Assert.That(mc.Master, Is.Null);

			// 6c. Captured Soviet Battle Bunker must keep captor's ownership after occupants evacuate.
			var bunker = sim.Spawn("nabnkr", sim.Soviets, sim.Cell(10, 18));
			var garrison = bunker.Trait<Garrisonable>();
			bunker.ChangeOwner(sim.Allies);
			sim.Tick(1);
			var gi = sim.Spawn("e1", sim.Allies, sim.Cell(12, 18));
			Assert.That(garrison.Enter(gi), Is.True);
			sim.Tick(1);
			garrison.Evacuate();
			sim.Tick(2);
			Assert.That(bunker.Owner, Is.EqualTo(sim.Allies),
				"Captured non-neutral Garrisonable bunker must retain captor ownership after evacuation.");

			// 6d. AttackGarrison must not double-tick occupant armaments (FireDelay decrements by 1 per tick, not 2).
			var giArm = gi.TraitsImplementing<Armament>().First(a => a.Info.Name == "garrison");
			var fireDelayField = typeof(Armament).GetProperty("FireDelay", BindingFlags.Instance | BindingFlags.Public);
			Assert.That(garrison.Enter(gi), Is.True);
			sim.Tick(1);
			var setFireDelay = fireDelayField.GetSetMethod(true);
			if (setFireDelay != null)
			{
				setFireDelay.Invoke(giArm, [10]);
				sim.Tick(1);
				Assert.That((int)fireDelayField.GetValue(giArm), Is.EqualTo(9),
					"Garrisoned occupant armament FireDelay must decrement once per tick (not double-ticked by AttackGarrison).");
			}
		}

		[TestCase(TestName = "YR Aircraft: Boris MiG airstrike, Siege Chopper, and Floating Disc attack cleanly in simulation")]
		public void YRAircraftCombatSimulation()
		{
			using var sim = new YRHeadlessSim(yrModData, yrMapTemplateDir);

			// 1. Boris MiG airstrike (CallAirstrikeWarhead -> bpln -> BorisMigMissile) hits enemy structure.
			var boris = sim.Spawn("boris", sim.Soviets, sim.Cell(8, 12));
			var targetBld = sim.Spawn("gapowr", sim.Allies, sim.Cell(14, 12));
			var bldInitialHp = targetBld.Trait<IHealth>().HP;
			YRHeadlessSim.FireWeaponAt(sim.World.Map.Rules.Weapons["borisflare"], boris, targetBld);

			for (var i = 0; i < 200 && !targetBld.IsDead && targetBld.Trait<IHealth>().HP == bldInitialHp; i++)
				sim.Tick(1);

			Assert.That(targetBld.IsDead || targetBld.Trait<IHealth>().HP < bldInitialHp, Is.True,
				"Boris MiG airstrike (BorisMigMissile) must hit and damage targeted structure.");

			// 2. Siege Chopper (schp) airborne cannon damages enemy ground unit.
			var schp = sim.Spawn("schp", sim.Soviets, sim.Cell(8, 18));
			var alliedTank = sim.Spawn("mtnk", sim.Allies, sim.Cell(11, 18));
			var tankInitialHp = alliedTank.Trait<IHealth>().HP;
			schp.Trait<AttackAircraft>().AttackTarget(Target.FromActor(alliedTank), AttackSource.Default, false, true);

			for (var i = 0; i < 150 && !alliedTank.IsDead && alliedTank.Trait<IHealth>().HP == tankInitialHp; i++)
				sim.Tick(1);

			Assert.That(alliedTank.IsDead || alliedTank.Trait<IHealth>().HP < tankInitialHp, Is.True,
				"Siege Chopper airborne cannon must damage enemy tank.");

			// 3. Floating Disc (disk) laser damages enemy ground unit.
			var disk = sim.Spawn("disk", sim.Yuri, sim.Cell(18, 18));
			var sovietTank = sim.Spawn("htnk", sim.Soviets, sim.Cell(21, 18));
			var sovietTankInitialHp = sovietTank.Trait<IHealth>().HP;
			disk.Trait<AttackAircraft>().AttackTarget(Target.FromActor(sovietTank), AttackSource.Default, false, true);

			for (var i = 0; i < 150 && !sovietTank.IsDead && sovietTank.Trait<IHealth>().HP == sovietTankInitialHp; i++)
				sim.Tick(1);

			Assert.That(sovietTank.IsDead || sovietTank.Trait<IHealth>().HP < sovietTankInitialHp, Is.True,
				"Floating Disc laser must damage enemy tank.");
		}

		sealed class YRHeadlessSim : IDisposable
		{
			const string HeadlessPlayersYaml = @"
PlayerReference@Neutral:
	Name: Neutral
	OwnsWorld: True
	NonCombatant: True
	Faction: america
PlayerReference@Multi0:
	Name: Multi0
	Playable: True
	Faction: america
	Enemies: Multi1, Multi2
PlayerReference@Multi1:
	Name: Multi1
	Playable: True
	Faction: russia
	Enemies: Multi0, Multi2
PlayerReference@Multi2:
	Name: Multi2
	Playable: True
	Faction: yuri
	Enemies: Multi0, Multi1
";

			static readonly FieldInfo GameOrderManagerField =
				typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic);

			readonly OrderManager orderManager;
			readonly OrderManager previousOrderManager;

			public World World { get; }
			public Player Neutral { get; }
			public Player Allies { get; }
			public Player Soviets { get; }
			public Player Yuri { get; }

			public static string CreateMapTemplate(ModData modData, bool spawnStartingUnits)
			{
				var tempDir = Path.Combine(Path.GetTempPath(), "nura2-yr-sim-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(tempDir);

				var terrainInfo = modData.DefaultTerrainInfo["DESERT"];
				var map = new Map(modData, terrainInfo, new Size(28, 28));
				map.SetBounds(new PPos(1, 1), new PPos(26, 26));

				foreach (var cell in map.AllCells)
					map.Tiles[cell] = new TerrainTile(0, 0);

				var spawn0 = new MPos(6, 8).ToCPos(map);
				var spawn1 = new MPos(20, 8).ToCPos(map);
				var spawn2 = new MPos(14, 22).ToCPos(map);

				map.PlayerDefinitions = MiniYaml.FromString(HeadlessPlayersYaml, "yr-test-players").ToList();
				map.RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData, spawnStartingUnits));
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

			static List<MiniYamlNode> BuildHeadlessRules(ModData modData, bool spawnStartingUnits)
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

				if (!spawnStartingUnits)
					worldStripTypes.Add("RA2SpawnStartingUnits");

				var playerStripTypes = new HashSet<string>
				{
					"ProductionIconOverlayManager", "PlayerRadarTerrain", "PlaceBeacon"
				};

				if (!spawnStartingUnits)
					playerStripTypes.Add("ConquestVictoryConditions");

				var headlessActorSet = new HashSet<string>
				{
					"world", "player", "mpspawn",
					"amcv", "smcv", "gacnst", "nacnst", "yacnst",
					"gapowr", "napowr", "yapowr", "garefn", "narefn", "yarefn",
					"gapile", "nahand", "yabrck", "gaweap", "naweap", "yaweap", "nabnkr",
					"gatech", "natech", "yatech", "yagrnd", "yagntc", "yappet",
					"caslab", "camach", "capowr",
					"e1", "e2", "init", "brute", "virus", "viruscloud", "yuri", "slav", "boris",
					"mtnk", "htnk", "ltnk", "ytnk", "caos", "tele", "mind", "disk", "robo", "smin", "bfrt", "bpln", "schp"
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

				nodes.Add(new MiniYamlNode("pcv", new MiniYaml("",
				[
					new MiniYamlNode("-RenderVoxels", "")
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
							else if (typeName is "GeneticMutatorPower" or "PsychicDominatorPower" or "ForceShieldPower")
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

			public YRHeadlessSim(ModData modData, string mapDir, bool activateBots = false)
			{
				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"YR headless test map custom rules failed to load: {reloaded.InvalidCustomRulesException}");

				orderManager = new OrderManager(new EchoConnection());
				previousOrderManager = (OrderManager)GameOrderManagerField.GetValue(null);
				GameOrderManagerField.SetValue(null, orderManager);
				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 4242;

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
						Team = i + 1,
						Bot = activateBots ? "medium" : null,
						BotControllerClientIndex = activateBots ? 1 : 0,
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

			public static void FireWeaponAt(WeaponInfo weapon, Actor attacker, Actor target)
			{
				var t = Target.FromActor(target);
				var modifiers = attacker.TraitsImplementing<IFirepowerModifier>()
					.Select(m => m.GetFirepowerModifier())
					.ToArray();
				weapon.Impact(t, new WarheadArgs
				{
					Weapon = weapon,
					Source = attacker.CenterPosition,
					SourceActor = attacker,
					WeaponTarget = t,
					ImpactPosition = target.CenterPosition,
					DamageModifiers = modifiers,
				});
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
