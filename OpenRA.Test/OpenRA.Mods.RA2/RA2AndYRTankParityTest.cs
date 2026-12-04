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
using OpenRA.Mods.Common.Projectiles;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.Common.Traits.Sound;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.RA2.Traits.Render;
using OpenRA.Mods.RA2.Traits.Sound;
using OpenRA.Mods.RA2.Warheads;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2AndYRTankParityTest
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
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-tank-parity-support-" + Guid.NewGuid().ToString("N"));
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

			yrMapTemplateDir = TankSim.CreateMapTemplate(yrModData);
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

		[TestCase(TestName = "Tank Parity Rules: All 11 tanks, weapons, voices, movement sounds, weights, and YR balance")]
		public void Rules_AllElevenTanksParity()
		{
			// 1. Prism Tank CometWH & Elite SuperComet 2-tier dispersal in BOTH RA2 and YR
			foreach (var (label, rules) in new[] { ("RA2", ra2Rules), ("YR", yrRules) })
			{
				var comet = rules.Weapons["comet"];
				var cometDam = comet.Warheads.OfType<SpreadDamageWarhead>().First();
				Assert.That(cometDam.Versus["Light"], Is.EqualTo(75), $"{label} CometWH vs Light");
				Assert.That(cometDam.Versus["Medium"], Is.EqualTo(50), $"{label} CometWH vs Medium");
				Assert.That(cometDam.Versus["Heavy"], Is.EqualTo(50), $"{label} CometWH vs Heavy");
				Assert.That(cometDam.Versus["Wood"], Is.EqualTo(200), $"{label} CometWH vs Wood");
				Assert.That(cometDam.Versus["Steel"], Is.EqualTo(200), $"{label} CometWH vs Steel");
				Assert.That(cometDam.Versus["Concrete"], Is.EqualTo(200), $"{label} CometWH vs Concrete");

				var cometDisp = comet.Warheads.OfType<PrismDispersalWarhead>().First();
				Assert.That(cometDisp.Versus["Wood"], Is.EqualTo(200), $"{label} Comet dispersal vs Wood");
				Assert.That(cometDisp.Versus["Heavy"], Is.EqualTo(50), $"{label} Comet dispersal vs Heavy");
				Assert.That(cometDisp.SecondaryMaxTargets, Is.EqualTo(0), $"{label} Rookie Comet has 1 dispersal tier");

				var superComet = rules.Weapons["supercomet"];
				var superDisp = superComet.Warheads.OfType<PrismDispersalWarhead>().First();
				Assert.That(superDisp.MaxTargets, Is.EqualTo(5), $"{label} SuperComet tier-1 max targets");
				Assert.That(superDisp.DispersalRange, Is.EqualTo(WDist.FromCells(5)), $"{label} SuperComet tier-1 range");
				Assert.That(superDisp.Damage, Is.EqualTo(50), $"{label} SuperComet tier-1 damage");
				Assert.That(superDisp.SecondaryMaxTargets, Is.EqualTo(3), $"{label} SuperComet tier-2 max targets");
				Assert.That(superDisp.SecondaryDispersalRange, Is.EqualTo(WDist.FromCells(3)), $"{label} SuperComet tier-2 range");
				Assert.That(superDisp.SecondaryDamage, Is.EqualTo(30), $"{label} SuperComet tier-2 damage");
			}

			// 2. Elite Tesla Tank ElectricBounce (TeslaFragment x2 @ 3c0) & YR ROF overrides
			var ra2TankBoltE = ra2Rules.Weapons["tankbolte"];
			var bounce = ra2TankBoltE.Warheads.OfType<ElectricBounceWarhead>().FirstOrDefault();
			Assert.That(bounce, Is.Not.Null, "Elite Tesla Tank TankBoltE must have ElectricBounce warhead.");
			Assert.That(bounce.MaxTargets, Is.EqualTo(2));
			Assert.That(bounce.BounceRange, Is.EqualTo(WDist.FromCells(3)));
			Assert.That(bounce.Damage, Is.EqualTo(30));
			Assert.That(bounce.Versus["Drone"], Is.EqualTo(200));
			Assert.That(bounce.BounceSounds, Does.Contain("btesat1a.wav"));

			Assert.That(ra2Rules.Weapons["tankbolt"].ReloadDelay, Is.EqualTo(60));
			Assert.That(ra2Rules.Weapons["tankbolte"].ReloadDelay, Is.EqualTo(50));
			Assert.That(yrRules.Weapons["tankbolt"].ReloadDelay, Is.EqualTo(75));
			Assert.That(yrRules.Weapons["tankbolte"].ReloadDelay, Is.EqualTo(60));

			// 3. Tank Destroyer sabot/sabotE speed, spread, and move sound
			var sabot = ra2Rules.Weapons["sabot"];
			Assert.That(((BulletInfo)sabot.Projectile).Speed[0], Is.EqualTo(new WDist(1024)));
			Assert.That(sabot.Warheads.OfType<SpreadDamageWarhead>().First().Spread, Is.EqualTo(new WDist(42)));
			Assert.That(((BulletInfo)ra2Rules.Weapons["sabote"].Projectile).Speed[0], Is.EqualTo(new WDist(1024)));
			Assert.That(ra2Rules.Actors["tnkd"].TraitInfoOrDefault<WithMoveSoundInfo>(), Is.Not.Null);

			// 4. Mirage Tank IRONFX impact, no damaged smoke while disguised, and YR Desert/Lunar/New Urban tree sequences
			var mirageEff = ra2Rules.Weapons["miragegun"].Warheads.OfType<CreateEffectWarhead>().First();
			Assert.That(mirageEff.Explosions, Does.Contain("iron_fx"));
			Assert.That(ra2Rules.Actors["mtnk"].TraitInfos<LeavesTrailsInfo>().Any(t => t.InstanceName == "DAMAGESMOKE"), Is.True);
			Assert.That(ra2Rules.Actors["mgtk"].TraitInfos<LeavesTrailsInfo>().Any(t => t.InstanceName == "DAMAGESMOKE"), Is.False);

			var yrSeqYaml = MiniYaml.Load(yrModData.DefaultFileSystem, yrModData.Manifest.Sequences, null)
				.ToDictionary(n => n.Key, n => n.Value);
			for (var i = 1; i <= 28; i++)
			{
				var treeKey = $"tree{i:00}";
				var idleNode = yrSeqYaml[treeKey].Nodes.First(n => n.Key == "idle");
				var tilesetNode = idleNode.Value.Nodes.First(n => n.Key == "TilesetFilenames");
				var tilesets = tilesetNode.Value.ToDictionary(n => n.Value);
				Assert.That(tilesets["DESERT"], Is.EqualTo($"{treeKey}.des"));
				Assert.That(tilesets["LUNAR"], Is.EqualTo($"{treeKey}.lun"));
				Assert.That(tilesets["URBANN"], Is.EqualTo($"{treeKey}.ubn"));
			}

			// 5. Apocalypse Tank Veteran ROF, death explosion, and Size=6 transport weight
			var apoc = ra2Rules.Actors["apoc"];
			Assert.That(apoc.TraitInfos<ReloadDelayMultiplierInfo>().First(t => t.InstanceName == "VETERAN").Modifier, Is.EqualTo(60));
			Assert.That(apoc.TraitInfo<PassengerInfo>().Weight, Is.EqualTo(6));
			var apocExplode = ra2Rules.Weapons["apocexplode"].Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(apocExplode.Damage, Is.EqualTo(100));
			Assert.That(apocExplode.Versus["Heavy"], Is.EqualTo(100));
			Assert.That(apocExplode.Versus["Concrete"], Is.EqualTo(70));

			// 6. YR v1.001 shared weapon balance & BuildTimeMultiplier overrides
			Assert.That(yrRules.Weapons["105mm"].Warheads.OfType<SpreadDamageWarhead>().First().Versus["Plate"], Is.EqualTo(15));
			Assert.That(yrRules.Weapons["120mm"].Warheads.OfType<SpreadDamageWarhead>().First().Versus["Plate"], Is.EqualTo(15));
			Assert.That(yrRules.Weapons["105mme"].ReloadDelay, Is.EqualTo(50));
			Assert.That(yrRules.Weapons["105mme"].Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(65));
			Assert.That(yrRules.Weapons["120mme"].ReloadDelay, Is.EqualTo(65));
			Assert.That(yrRules.Weapons["120mme"].Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(90));
			var yrTusk = yrRules.Weapons["mammothtusk"].Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(yrTusk.Versus["Flak"], Is.EqualTo(100));
			Assert.That(yrTusk.Versus["Plate"], Is.EqualTo(100));
			Assert.That(yrTusk.Versus["Medium"], Is.EqualTo(70));
			Assert.That(yrRules.Weapons["20mmrapid"].Warheads.OfType<SpreadDamageWarhead>().First().Versus["Drone"], Is.EqualTo(400));
			Assert.That(yrRules.Weapons["20mmrapide"].Range, Is.EqualTo(new WDist(5 * 1024 + 768)));
			Assert.That(((BulletInfo)yrRules.Weapons["20mmrapide"].Projectile).Speed[0], Is.EqualTo(new WDist(682)));

			Assert.That(yrRules.Actors["mtnk"].TraitInfo<BuildableInfo>().BuildDurationModifier, Is.EqualTo(90));
			Assert.That(yrRules.Actors["htnk"].TraitInfo<BuildableInfo>().BuildDurationModifier, Is.EqualTo(90));
			Assert.That(yrRules.Actors["ltnk"].TraitInfo<BuildableInfo>().BuildDurationModifier, Is.EqualTo(90));
			Assert.That(yrRules.Actors["ttnk"].TraitInfo<BuildableInfo>().BuildDurationModifier, Is.EqualTo(78));
			Assert.That(yrRules.Actors["robo"].TraitInfo<BuildableInfo>().BuildDurationModifier, Is.EqualTo(78));

			// 7. YR unique tank voices and WithMoveSound on all 11 tanks
			Assert.That(yrRules.Actors["tnkd"].TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo("TankDestroyerVoice"));
			Assert.That(yrRules.Actors["sref"].TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo("PrismTankVoice"));
			Assert.That(yrRules.Actors["mgtk"].TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo("MirageTankVoice"));
			Assert.That(yrRules.Actors["ttnk"].TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo("TeslaTankVoice"));
			Assert.That(yrRules.Actors["apoc"].TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo("ApocalypseVoice"));
			var roboVoices = yrRules.Actors["robo"].TraitInfos<VoicedInfo>().Select(v => v.VoiceSet).ToArray();
			Assert.That(roboVoices, Does.Contain("RobotTankVoice"));
			Assert.That(roboVoices, Does.Contain("RobotTankOfflineVoice"));

			foreach (var tank in new[] { "mtnk", "tnkd", "sref", "mgtk", "robo", "bfrt", "htnk", "ttnk", "apoc", "ltnk", "ytnk" })
				Assert.That(yrRules.Actors[tank].TraitInfoOrDefault<WithMoveSoundInfo>(), Is.Not.Null, $"{tank} missing WithMoveSound.");

			// 8. Lasher, Gatling, Robot Tank, Battle Fortress, Tank Bunker, Robot Control Center traits
			var ltnk = yrRules.Actors["ltnk"];
			Assert.That(ltnk.TraitInfo<MobileInfo>().Locomotor, Is.EqualTo("heavytracked"));
			Assert.That(ltnk.TraitInfo<TurretedInfo>().TurnSpeed, Is.EqualTo(new WAngle(20)));
			Assert.That(((BulletInfo)yrRules.Weapons["lashercannon"].Projectile).Speed[0], Is.EqualTo(new WDist(1024)));

			var ytnk = yrRules.Actors["ytnk"];
			Assert.That(ytnk.TraitInfo<MobileInfo>().TurnSpeed, Is.EqualTo(new WAngle(40)));
			Assert.That(ytnk.TraitInfoOrDefault<WithVoxelGatlingTurretInfo>(), Is.Not.Null);
			Assert.That(ytnk.TraitInfos<ArmamentInfo>().Select(a => a.Weapon.ToLowerInvariant()),
				Does.Contain("aagattling1e").And.Contain("aagattling2e").And.Contain("aagattling3e"));
			Assert.That(yrRules.Actors["yaggun"].TraitInfoOrDefault<WithVoxelGatlingTurretInfo>(), Is.Not.Null);

			var robo = yrRules.Actors["robo"];
			Assert.That(robo.TraitInfoOrDefault<RobotTankPowerInfo>(), Is.Not.Null);
			Assert.That(robo.TraitInfoOrDefault<HoversInfo>(), Is.Not.Null);
			Assert.That(robo.TraitInfoOrDefault<DeathSoundsInfo>(), Is.Not.Null);
			Assert.That(((BulletInfo)yrRules.Weapons["robogun"].Projectile).Speed[0], Is.EqualTo(new WDist(1024)));
			var hoverLoco = yrRules.Actors["world"].TraitInfos<LocomotorInfo>().First(l => l.Name == "hover");
			Assert.That(hoverLoco.TerrainSpeeds["Rail"].Cost, Is.EqualTo(100));
			Assert.That(hoverLoco.Crushes.Contains("wall"), Is.True);
			Assert.That(yrRules.Actors["garobo"].TraitInfos<WithIdleOverlayInfo>().Any(o => o.Sequence == "active"), Is.True);

			var bfrt = yrRules.Actors["bfrt"];
			Assert.That(bfrt.TraitInfo<MobileInfo>().Speed, Is.EqualTo(60));
			Assert.That(bfrt.TraitInfo<PassengerInfo>().Weight, Is.EqualTo(6));
			Assert.That(bfrt.TraitInfos<ArmamentInfo>().Select(a => a.Weapon.ToLowerInvariant()),
				Does.Contain("20mmrapid").And.Contain("20mmrapide"));
			var bfrtOpen = bfrt.TraitInfo<AttackOpenToppedInfo>();
			Assert.That(bfrtOpen.PassengerFireOffsets.Length, Is.EqualTo(5));
			Assert.That(bfrtOpen.EnterSound, Is.EqualTo("genter1a.wav"));
			Assert.That(bfrtOpen.ExitSound, Is.EqualTo("gexit1a.wav"));

			var natbnk = yrRules.Actors["natbnk"];
			Assert.That(natbnk.TraitInfoOrDefault<WithTankBunkerInfo>(), Is.Not.Null);
			Assert.That(natbnk.TraitInfos<WithIdleOverlayInfo>().Any(o => o.Sequence == "bib"), Is.True);

			// Flat +2c0 RangeBonus on OpenTopped & Tank Bunker; retail TankCrush sound
			Assert.That(yrRules.Actors["e1"].TraitInfos<RangeBonusInfo>().First(r => r.InstanceName == "OPENTOPPED").Bonus,
				Is.EqualTo(WDist.FromCells(2)));
			Assert.That(yrRules.Actors["mtnk"].TraitInfos<RangeBonusInfo>().First(r => r.InstanceName == "TANKBUNKER").Bonus,
				Is.EqualTo(WDist.FromCells(2)));
			Assert.That(yrRules.Actors["mtnk"].TraitInfos<CrushableInfo>().First(c => c.InstanceName == "VEHICLE").CrushSound,
				Is.EqualTo("vcrusha.wav"));
			Assert.That(yrRules.Actors["slav"].TraitInfo<ArmamentInfo>().RequiresCondition?.ToString(), Does.Contain("!in-open-topped"));
			Assert.That(yrRules.Actors["civan"].TraitInfos<ArmamentInfo>().First(a => a.InstanceName == "primary").RequiresCondition?.ToString(),
				Does.Contain("!in-open-topped"));
			Assert.That(yrRules.Actors["shk"].TraitInfos<ArmamentInfo>().First(a => a.InstanceName == "charge").RequiresCondition?.ToString(),
				Does.Contain("!in-open-topped"));
		}

		[TestCase(TestName = "Simulation: Prism CometWH & Elite SuperComet 2-tier dispersal + Elite Tesla ElectricBounce")]
		public void Simulation_PrismTwoTierDispersalAndTeslaElectricBounce()
		{
			using var sim = new TankSim(yrModData, yrMapTemplateDir);

			// 1. Prism Tank CometWH deals 200% to Wood/Concrete buildings and 50% to Heavy tanks
			var prism = sim.Spawn("sref", sim.Allies, sim.Cell(6, 6));
			var enemyWood = sim.Spawn("gapowr", sim.Soviets, sim.Cell(12, 6));
			var enemyHeavy = sim.Spawn("htnk", sim.Soviets, sim.Cell(12, 12));

			var woodBefore = enemyWood.Trait<Health>().HP;
			var heavyBefore = enemyHeavy.Trait<Health>().HP;
			var comet = sim.World.Map.Rules.Weapons["comet"];
			TankSim.FireWeaponAt(comet, prism, enemyWood);
			TankSim.FireWeaponAt(comet, prism, enemyHeavy);
			sim.Tick(1);

			Assert.That(woodBefore - enemyWood.Trait<Health>().HP, Is.EqualTo(200),
				"CometWH must deal 200% (200 dmg) to Wood buildings.");
			Assert.That(heavyBefore - enemyHeavy.Trait<Health>().HP, Is.EqualTo(50),
				"CometWH must deal 50% (50 dmg) to Heavy tanks.");

			// 2. Elite Prism SuperComet 2-tier dispersal:
			// In isometric MPos, +3 U is ~4.24 cells (inside 5c0), and +2 U further is ~2.83 cells from tier1 (inside 3c0)
			// while ~7.07 cells from primary (outside 5c0).
			var elitePrism = sim.Spawn("sref", sim.Allies, sim.Cell(4, 22));
			var primary = sim.Spawn("apoc", sim.Soviets, sim.Cell(10, 22));
			var tier1 = sim.Spawn("apoc", sim.Soviets, sim.Cell(13, 22));
			var tier2 = sim.Spawn("apoc", sim.Soviets, sim.Cell(15, 22));
			var allyNear = sim.Spawn("mtnk", sim.Allies, sim.Cell(11, 22));

			var tier1Before = tier1.Trait<Health>().HP;
			var tier2Before = tier2.Trait<Health>().HP;
			var allyBefore = allyNear.Trait<Health>().HP;

			var superComet = sim.World.Map.Rules.Weapons["supercomet"];
			TankSim.FireWeaponAt(superComet, elitePrism, primary);
			sim.Tick(1);

			Assert.That(tier1.Trait<Health>().HP, Is.LessThan(tier1Before),
				"SuperComet tier-1 dispersal must hit enemy within 5c0.");
			Assert.That(tier2.Trait<Health>().HP, Is.LessThan(tier2Before),
				"SuperComet tier-2 dispersal must chain from tier-1 victim to enemy >5c0 from primary impact.");
			Assert.That(allyNear.Trait<Health>().HP, Is.EqualTo(allyBefore),
				"SuperComet dispersal must never damage allied units.");

			// 3. Elite Tesla Tank TankBoltE ElectricBounce arcs to up to 2 nearby enemies within 3c0
			var eliteTesla = sim.Spawn("ttnk", sim.Soviets, sim.Cell(20, 6));
			var teslaPrimary = sim.Spawn("mtnk", sim.Allies, sim.Cell(24, 6));
			var bounce1 = sim.Spawn("mtnk", sim.Allies, sim.Cell(25, 6));
			var bounce2 = sim.Spawn("mtnk", sim.Allies, sim.Cell(26, 6));
			var bounce3 = sim.Spawn("mtnk", sim.Allies, sim.Cell(24, 8));
			var outOfRange = sim.Spawn("mtnk", sim.Allies, sim.Cell(24, 14));
			var sovietAlly = sim.Spawn("htnk", sim.Soviets, sim.Cell(25, 7));

			var b1Before = bounce1.Trait<Health>().HP;
			var b2Before = bounce2.Trait<Health>().HP;
			var b3Before = bounce3.Trait<Health>().HP;
			var oorBefore = outOfRange.Trait<Health>().HP;
			var sovAllyBefore = sovietAlly.Trait<Health>().HP;

			var tankBoltE = sim.World.Map.Rules.Weapons["tankbolte"];
			TankSim.FireWeaponAt(tankBoltE, eliteTesla, teslaPrimary);
			sim.Tick(1);

			var bouncedCount = new[]
			{
				bounce1.Trait<Health>().HP < b1Before,
				bounce2.Trait<Health>().HP < b2Before,
				bounce3.Trait<Health>().HP < b3Before
			}.Count(hit => hit);

			Assert.That(bouncedCount, Is.EqualTo(2),
				"Elite Tesla Tank ElectricBounce must strike exactly up to 2 nearby hostile targets.");
			Assert.That(outOfRange.Trait<Health>().HP, Is.EqualTo(oorBefore),
				"Targets beyond 3c0 must not be struck by ElectricBounce.");
			Assert.That(sovietAlly.Trait<Health>().HP, Is.EqualTo(sovAllyBefore),
				"ElectricBounce must not harm allied units.");
		}

		[TestCase(TestName = "Simulation: Robot Tank sinks over water when offline, survives on land and reactivates")]
		public void Simulation_RobotTankPowerLossSinksOverWaterAndSurvivesOnLand()
		{
			using var sim = new TankSim(yrModData, yrMapTemplateDir);

			// Provide ample Allied power and a Robot Control Center
			sim.Spawn("gapowr", sim.Allies, sim.Cell(4, 4));
			sim.Spawn("gapowr", sim.Allies, sim.Cell(7, 4));
			var roboControl = sim.Spawn("garobo", sim.Allies, sim.Cell(10, 4));
			sim.Tick(3);

			// Spawn one Robot Tank on Clear land and one hovering over Water (water band is u in 22..28, v in 16..26)
			var landRobo = sim.Spawn("robo", sim.Allies, sim.Cell(14, 10));
			var waterRobo = sim.Spawn("robo", sim.Allies, sim.Cell(25, 20));
			Assert.That(sim.World.Map.GetTerrainInfo(waterRobo.Location).Type, Is.EqualTo("Water"),
				"Test cell must be Water terrain.");

			sim.Tick(5);
			Assert.That(landRobo.IsDead, Is.False, "Online Robot Tank on land must stay alive.");
			Assert.That(waterRobo.IsDead, Is.False, "Online Robot Tank hovering over water must stay alive.");
			Assert.That(landRobo.Trait<Mobile>().IsTraitPaused, Is.False, "Online Robot Tank must be mobile.");

			// Destroy Robot Control Center -> both Robot Tanks go offline; water Robo must sink and die!
			roboControl.Kill(roboControl);
			sim.Tick(5);

			Assert.That(waterRobo.IsDead, Is.True,
				"Robot Tank hovering over Water must immediately sink and die when Robot Control Center is lost.");
			Assert.That(landRobo.IsDead, Is.False,
				"Robot Tank on land must survive offline power loss.");
			Assert.That(landRobo.Trait<Mobile>().IsTraitPaused, Is.True,
				"Offline Robot Tank on land must be paused/immobilized.");

			// Rebuild Robot Control Center -> land Robot Tank reactivates
			sim.Spawn("garobo", sim.Allies, sim.Cell(10, 4));
			sim.Tick(5);
			Assert.That(landRobo.Trait<Mobile>().IsTraitPaused, Is.False,
				"Robot Tank on land must reactivate when a powered Robot Control Center returns.");
		}

		[TestCase(TestName = "Simulation: Battle Fortress flat +2c0 range bonus, passenger Mind Control, and Apocalypse Veteran ROF")]
		public void Simulation_BattleFortressRangeMindControlAndApocVeteranRof()
		{
			using var sim = new TankSim(yrModData, yrMapTemplateDir);

			var bfrt = sim.Spawn("bfrt", sim.Allies, sim.Cell(8, 12));
			var gi = sim.Spawn("e1", sim.Allies, sim.Cell(7, 12));
			var cleg = sim.Spawn("cleg", sim.Allies, sim.Cell(7, 13));
			var yuriClone = sim.Spawn("yuri", sim.Allies, sim.Cell(7, 14));
			var slave = sim.Spawn("slav", sim.Allies, sim.Cell(7, 15));

			var giBaseDeployedRange = gi.TraitsImplementing<Armament>().First(a => a.Info.Name == "deployed" && !a.Info.Weapon.EndsWith('E')).Weapon.Range;
			var clegBaseRange = cleg.TraitsImplementing<Armament>().First(a => !a.IsTraitDisabled).Weapon.Range;
			var yuriBaseRange = yuriClone.TraitsImplementing<Armament>().First(a => !a.IsTraitDisabled).Weapon.Range;

			// Load all four into Battle Fortress
			var cargo = bfrt.Trait<Cargo>();
			foreach (var p in new[] { gi, cleg, yuriClone, slave })
			{
				sim.World.Remove(p);
				cargo.Load(bfrt, p);
			}

			sim.Tick(2);

			// 1. Flat +2c0 RangeBonus (OpenToppedRangeBonus=2)
			var giDeployed = gi.TraitsImplementing<Armament>().First(a => !a.IsTraitDisabled);
			var clegActive = cleg.TraitsImplementing<Armament>().First(a => !a.IsTraitDisabled);
			var yuriActive = yuriClone.TraitsImplementing<Armament>().First(a => !a.IsTraitDisabled);
			Assert.That(giDeployed.MaxRange(), Is.EqualTo(giBaseDeployedRange + WDist.FromCells(2)),
				"GI inside Battle Fortress must receive exact flat +2c0 range bonus.");
			Assert.That(clegActive.MaxRange(), Is.EqualTo(clegBaseRange + WDist.FromCells(2)),
				"Chrono Legionnaire inside Battle Fortress must receive exact flat +2c0 range bonus.");
			Assert.That(yuriActive.MaxRange(), Is.EqualTo(yuriBaseRange + WDist.FromCells(2)),
				"Yuri Clone inside Battle Fortress must receive exact flat +2c0 range bonus.");
			Assert.That(slave.Trait<Armament>().IsTraitDisabled, Is.True,
				"Slave melee shovel must be disabled inside Battle Fortress.");

			// 2. Yuri Clone inside Battle Fortress mind-controls enemy Lasher Tank at extended 7c0 range
			var enemyLasher = sim.Spawn("ltnk", sim.Yuri, sim.Cell(14, 12));
			bfrt.Trait<AttackOpenTopped>().DoAttack(bfrt, Target.FromActor(enemyLasher));
			sim.Tick(2);

			Assert.That(enemyLasher.Owner, Is.EqualTo(sim.Allies),
				"Yuri Clone firing from inside Battle Fortress must successfully mind-control enemy tanks.");
			Assert.That(yuriClone.Trait<MindController>().SlaveCount, Is.EqualTo(1));

			// 3. Battle Fortress Elite rank switches primary gun to 20mmRapidE
			var bfrtExp = bfrt.Trait<GainsExperience>();
			bfrtExp.GiveLevels(bfrtExp.MaxLevel, true);
			sim.Tick(1);
			var activeBfrtArmament = bfrt.TraitsImplementing<Armament>().First(a => !a.IsTraitDisabled);
			Assert.That(activeBfrtArmament.Info.Weapon.ToLowerInvariant(), Is.EqualTo("20mmrapide"),
				"Elite Battle Fortress must switch to 20mmRapidE.");

			// 4. Apocalypse Tank gains Veteran ROF (60%) at level 1, unlike Grizzly (100% at level 1)
			var apoc = sim.Spawn("apoc", sim.Soviets, sim.Cell(14, 22));
			var grizzly = sim.Spawn("mtnk", sim.Allies, sim.Cell(10, 22));
			apoc.Trait<GainsExperience>().GiveLevels(1, true);
			grizzly.Trait<GainsExperience>().GiveLevels(1, true);
			sim.Tick(1);

			var apocReloadMod = apoc.TraitsImplementing<IReloadModifier>()
				.Aggregate(100, (acc, m) => acc * m.GetReloadModifier() / 100);
			var grizzlyReloadMod = grizzly.TraitsImplementing<IReloadModifier>()
				.Aggregate(100, (acc, m) => acc * m.GetReloadModifier() / 100);
			Assert.That(apocReloadMod, Is.EqualTo(60), "Veteran Apocalypse Tank must have 60% reload delay (Veteran ROF).");
			Assert.That(grizzlyReloadMod, Is.EqualTo(100), "Veteran Grizzly Tank must stay at 100% reload delay until Elite.");
		}

		[TestCase(TestName = "Simulation: Tank Bunker flat +2c0 range, eligibility, hull facing preservation, and eject on death")]
		public void Simulation_TankBunkerRangeEligibilityAndEject()
		{
			using var sim = new TankSim(yrModData, yrMapTemplateDir);

			var bunker = sim.Spawn("natbnk", sim.Yuri, sim.Cell(10, 10));
			var lasher = sim.Spawn("ltnk", sim.Yuri, sim.Cell(12, 10));
			var apoc = sim.Spawn("apoc", sim.Yuri, sim.Cell(13, 10));
			var mirage = sim.Spawn("mgtk", sim.Yuri, sim.Cell(14, 10));
			var tnkd = sim.Spawn("tnkd", sim.Yuri, sim.Cell(15, 10));
			var bfrt = sim.Spawn("bfrt", sim.Yuri, sim.Cell(16, 10));

			var bunkerCargo = bunker.Trait<Cargo>();
			Assert.That(bunkerCargo.CanLoad(lasher), Is.True, "Lasher Tank must be able to enter Tank Bunker.");
			Assert.That(bunkerCargo.CanLoad(apoc), Is.False, "Size=6 Apocalypse Tank must not fit in Tank Bunker.");
			Assert.That(bunkerCargo.CanLoad(bfrt), Is.False, "Size=6 Battle Fortress must not fit in Tank Bunker.");
			Assert.That(bunkerCargo.Info.Types.Contains(mirage.Trait<Passenger>().Info.CargoType), Is.False,
				"Mirage Tank must not be eligible for Tank Bunker.");
			Assert.That(bunkerCargo.Info.Types.Contains(tnkd.Trait<Passenger>().Info.CargoType), Is.False,
				"Tank Destroyer must not be eligible for Tank Bunker.");

			var lasherBaseRange = lasher.TraitsImplementing<Armament>().First(a => !a.IsTraitDisabled).Weapon.Range;
			var initialHullFacing = new WAngle(384);
			lasher.Trait<IFacing>().Facing = initialHullFacing;

			sim.World.Remove(lasher);
			bunkerCargo.Load(bunker, lasher);
			sim.Tick(2);

			var lasherArmament = lasher.TraitsImplementing<Armament>().First(a => !a.IsTraitDisabled);
			Assert.That(lasherArmament.MaxRange(), Is.EqualTo(lasherBaseRange + WDist.FromCells(2)),
				"Tank inside Tank Bunker must receive exact flat +2c0 range bonus.");

			// Attacking target in a different direction must rotate turret WITHOUT spinning the tank hull inside the bunker
			var enemyTarget = sim.Spawn("mtnk", sim.Allies, sim.Cell(10, 15));
			bunker.Trait<AttackOpenTopped>().DoAttack(bunker, Target.FromActor(enemyTarget));
			sim.Tick(2);
			Assert.That(lasher.Trait<IFacing>().Facing, Is.EqualTo(initialHullFacing),
				"Bunkered tank hull facing must remain aligned while its turret tracks targets.");

			// Destroying bunker ejects the tank alive
			bunker.Kill(enemyTarget);
			sim.Tick(3);
			Assert.That(lasher.IsDead, Is.False, "Tank must survive Tank Bunker destruction.");
			Assert.That(lasher.IsInWorld, Is.True, "Tank must be ejected back into the world on Tank Bunker destruction.");
		}

		[TestCase(TestName = "Simulation: Gatling Tank elite ramp-up and elite AA weapon selection")]
		public void Simulation_GatlingTankEliteRampUpAndAA()
		{
			using var sim = new TankSim(yrModData, yrMapTemplateDir);

			var gatt = sim.Spawn("ytnk", sim.Yuri, sim.Cell(10, 14));
			var exp = gatt.Trait<GainsExperience>();
			exp.GiveLevels(exp.MaxLevel, true);
			sim.Tick(1);

			// Elite AA weapon at Stage 1 must be AAGattling1E
			var aaStage1 = gatt.TraitsImplementing<Armament>().First(a => a.Info.Name == "secondary" && !a.IsTraitDisabled);
			Assert.That(aaStage1.Info.Weapon.ToLowerInvariant(), Is.EqualTo("aagattling1e"));

			// Elite thresholds are halved (100/200/300): 5 shots * 22 heat = 110 -> Stage 2; 10 shots * 22 = 220 -> Stage 3
			var gatling = gatt.Trait<GatlingWeapon>();
			var notify = (INotifyAttack)gatling;
			for (var i = 0; i < 5; i++)
				notify.Attacking(gatt, Target.Invalid, aaStage1, aaStage1.Barrels[0]);

			Assert.That(gatling.CurrentStage, Is.EqualTo(2), "Elite Gatling Tank must reach Stage 2 at >=100 heat.");
			var aaStage2 = gatt.TraitsImplementing<Armament>().First(a => a.Info.Name == "secondary" && !a.IsTraitDisabled);
			Assert.That(aaStage2.Info.Weapon.ToLowerInvariant(), Is.EqualTo("aagattling2e"));

			for (var i = 0; i < 5; i++)
				notify.Attacking(gatt, Target.Invalid, aaStage2, aaStage2.Barrels[0]);

			Assert.That(gatling.CurrentStage, Is.EqualTo(3), "Elite Gatling Tank must reach Stage 3 at >=200 heat.");
			var aaStage3 = gatt.TraitsImplementing<Armament>().First(a => a.Info.Name == "secondary" && !a.IsTraitDisabled);
			Assert.That(aaStage3.Info.Weapon.ToLowerInvariant(), Is.EqualTo("aagattling3e"));
		}

		sealed class TankSim : IDisposable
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

			public readonly World World;
			public readonly Player Allies;
			public readonly Player Soviets;
			public readonly Player Yuri;

			public static string CreateMapTemplate(ModData modData)
			{
				var mapDir = Path.Combine(Path.GetTempPath(), "nura2-tank-sim-map-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(mapDir);

				var tileset = modData.DefaultTerrainInfo["TEMPERATE"];
				var map = new Map(modData, tileset, new Size(32, 32))
				{
					Title = "Tank Parity Sim",
					Author = "nuRA2 Test",
					Visibility = MapVisibility.Lobby
				};
				map.SetBounds(new PPos(1, 1), new PPos(30, 30));

				var clearTile = FindTileOfType(tileset, "Clear");
				var waterTile = FindTileOfType(tileset, "Water");
				var waterIndex = tileset.GetTerrainIndex("Water");
				foreach (var cell in map.AllCells)
				{
					var mpos = cell.ToMPos(map);
					var isWater = mpos.U >= 22 && mpos.U <= 28 && mpos.V >= 16 && mpos.V <= 26;
					map.Tiles[cell] = isWater ? waterTile : clearTile;
					if (isWater)
						map.CustomTerrain[cell] = waterIndex;
				}

				var spawn0 = new MPos(6, 8).ToCPos(map);
				var spawn1 = new MPos(20, 8).ToCPos(map);
				var spawn2 = new MPos(14, 24).ToCPos(map);

				map.PlayerDefinitions = MiniYaml.FromString(HeadlessPlayersYaml, "tank-parity-players").ToList();
				map.RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData));
				map.WeaponDefinitions = new MiniYaml("", BuildHeadlessWeapons(modData));
				map.ActorDefinitions =
				[
					new MiniYamlNode("Actor0", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn0.X},{spawn0.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor1", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn1.X},{spawn1.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor2", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn2.X},{spawn2.Y}"), new MiniYamlNode("Owner", "Neutral")]))
				];

				using (var folder = new Folder(mapDir))
					map.Save(folder);

				return mapDir;
			}

			static TerrainTile FindTileOfType(ITerrainInfo tileset, string terrainType)
			{
				var targetIndex = tileset.GetTerrainIndex(terrainType);
				if (tileset is DefaultTerrain defaultTerrain)
				{
					foreach (var (templateId, template) in defaultTerrain.Templates)
					{
						for (byte i = 0; i < template.TilesCount; i++)
						{
							if (template[i] != null && template[i].TerrainType == targetIndex)
								return new TerrainTile(templateId, i);
						}
					}
				}

				return tileset.DefaultTerrainTile;
			}

			static List<MiniYamlNode> BuildHeadlessRules(ModData modData)
			{
				var headlessActorSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
				{
					"world", "player", "mpspawn",
					"gapowr", "garobo", "natbnk",
					"e1", "cleg", "yuri", "slav",
					"mtnk", "tnkd", "sref", "mgtk", "robo", "bfrt",
					"htnk", "ttnk", "apoc", "ltnk", "ytnk"
				};

				var worldStripTypes = new HashSet<string>(StringComparer.Ordinal)
				{
					"TerrainRenderer", "VoxelCache", "ModelRenderer", "ResourceRenderer", "ShroudRenderer",
					"CliffBackImpassabilityLayer", "TintPostProcessEffect", "WeatherOverlay", "RadarPings",
					"EditorCursorLayer", "TerrainGeometryOverlay", "OrderEffects", "StartGameNotification",
					"MusicPlaylist", "LoadWidgetAtGameStart", "ScriptLobbyDropdown", "ColorPickerManager",
					"TimeLimitManager", "ObjectivesPanel", "DebugVisualizations", "CustomTerrainDebugOverlay",
					"WarheadDebugOverlay", "PathFinderOverlay", "HierarchicalPathFinderOverlay",
					"MenuPostProcessEffect", "FlashPostProcessEffect", "SmudgeLayer", "WeatherPaletteEffect",
					"CrateSpawner", "RA2SpawnStartingUnits", "CellTriggerOverlay"
				};

				var playerStripTypes = new HashSet<string>(StringComparer.Ordinal)
				{
					"ProductionIconOverlayManager", "PlayerRadarTerrain", "PlaceBeacon", "ConquestVictoryConditions"
				};

				var nodes = new List<MiniYamlNode>
				{
					new("^ExistsInWorld", new MiniYaml("",
					[
						new MiniYamlNode("-RenderDebugState", "")
					])),
					new("^GainsExperience", new MiniYaml("",
					[
						new MiniYamlNode("GainsExperience", new MiniYaml("",
						[
							new MiniYamlNode("-LevelUpImage", "")
						]))
					]))
				};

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

			public TankSim(ModData modData, string mapDir)
			{
				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Tank parity test map custom rules failed to load: {reloaded.InvalidCustomRulesException}");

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
						Color = Color.FromArgb(80 + i * 60, 100, 220 - i * 40)
					});
				}

				World = new World(reloaded, modData, orderManager, WorldType.Regular);
				orderManager.World = World;
				World.LoadComplete(null);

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
