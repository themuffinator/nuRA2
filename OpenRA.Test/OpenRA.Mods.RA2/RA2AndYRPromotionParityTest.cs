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
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.RA2.Traits.Render;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2AndYRPromotionParityTest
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
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-promotion-parity-test-" + Guid.NewGuid().ToString("N"));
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

			var mods = new InstalledMods([Path.Combine(engineDir, "mods")], []);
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

			Game.ModData = ra2ModData;
			ra2MapTemplateDir = PromoSim.CreateMapTemplate(ra2ModData, "TEMPERATE");
			Game.ModData = yrModData;
			yrMapTemplateDir = PromoSim.CreateMapTemplate(yrModData, "DESERT");
		}

		[OneTimeTearDown]
		public void OneTimeTearDown()
		{
			Game.Sound?.Dispose();
			ra2ModData?.Dispose();
			yrModData?.Dispose();
			Game.ModData = null;

			Platform.SetSupportDirForTests(previousSupportDir);
			Platform.SetEngineDirForTests(previousEngineDir);

			if (!string.IsNullOrEmpty(tempSupportDir) && Directory.Exists(tempSupportDir))
			{
				try { Directory.Delete(tempSupportDir, true); }
				catch { /* best-effort temp cleanup */ }
			}

			foreach (var dir in new[] { ra2MapTemplateDir, yrMapTemplateDir })
			{
				if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
				{
					try { Directory.Delete(dir, true); }
					catch { /* best-effort temp cleanup */ }
				}
			}
		}

		[TestCase(TestName = "Rules (RA2 & YR): Core promotion wiring, audio, EVA, flash, visibility, and victim XP")]
		public void Rules_CorePromotionWiringAndVisuals()
		{
			foreach (var (label, rules) in new[] { ("RA2", ra2Rules), ("YR", yrRules) })
			{
				var tank = rules.Actors["mtnk"];
				var ge = tank.TraitInfo<GainsExperienceInfo>();
				Assert.That(ge.Conditions[300], Is.EqualTo("rank-veteran"), $"{label}: Veteran threshold must be 300% (VeteranRatio=3.0).");
				Assert.That(ge.Conditions[600], Is.EqualTo("rank-elite"), $"{label}: Elite threshold must be 600% (2x VeteranRatio).");
				Assert.That(ge.LevelUpImage, Is.Null, $"{label}: Retail combat promotion must NOT spawn crate veteran.shp sprite.");
				Assert.That(ge.LevelUpNotification, Is.EqualTo("LevelUp"), $"{label}: Combat promotion must play UpgradeVeteran/Elite sound.");
				Assert.That(ge.LevelUpSpeechNotification, Is.EqualTo("UnitPromoted"), $"{label}: Combat promotion must play EVA UnitPromoted speech.");

				Assert.That(tank.TraitInfos<InaccuracyMultiplierInfo>().Any(m => m.InstanceName == "ELITE"), Is.False,
					$"{label}: Retail RA2/YR has no Elite inaccuracy multiplier.");

				var giveVet = tank.TraitInfos<GivesExperienceMultiplierInfo>().Single(m => m.InstanceName == "VETERAN");
				var giveElite = tank.TraitInfos<GivesExperienceMultiplierInfo>().Single(m => m.InstanceName == "ELITE");
				Assert.That(giveVet.Modifier, Is.EqualTo(200), $"{label}: Killing a Veteran unit must grant 2x XP (retail 0x70231A).");
				Assert.That(giveElite.Modifier, Is.EqualTo(300), $"{label}: Killing an Elite unit must grant 3x XP (retail 0x702329).");

				var vetDec = tank.TraitInfos<WithRankDecorationInfo>().Single(d => d.InstanceName == "VETERAN");
				var eliteDec = tank.TraitInfos<WithRankDecorationInfo>().Single(d => d.InstanceName == "ELITE");
				const PlayerRelationship AllViewers = PlayerRelationship.Ally | PlayerRelationship.Neutral | PlayerRelationship.Enemy;
				Assert.That(vetDec.ValidRelationships, Is.EqualTo(AllViewers), $"{label}: Veteran chevron must be visible to enemies and neutrals.");
				Assert.That(eliteDec.ValidRelationships, Is.EqualTo(AllViewers), $"{label}: Elite chevron must be visible to enemies and neutrals.");
				Assert.That(vetDec.Position, Is.EqualTo("BottomRight"));
				Assert.That(eliteDec.Position, Is.EqualTo("BottomRight"));

				var flash = tank.TraitInfoOrDefault<WithPromotionFlashInfo>();
				Assert.That(flash, Is.Not.Null, $"{label}: Trainable units must have WithPromotionFlash for retail EliteFlashTimer.");
				Assert.That(flash.MinimumLevel, Is.EqualTo(2));
				Assert.That(flash.Duration, Is.EqualTo(250));

				var crate = rules.Actors["crate"].TraitInfo<LevelUpCrateActionInfo>();
				Assert.That(crate.Sequence, Is.EqualTo("levelup"), $"{label}: Veteran crate must still play veteran.shp.");
				Assert.That(crate.Sound, Is.EqualTo("gcraprom.wav"));
				Assert.That(crate.Notification, Is.Null, $"{label}: Veteran crate must not double-play UnitPromoted speech.");
			}
		}

		[TestCase(TestName = "Sequences (RA2 & YR): Rank chevrons map to pips.shp frames 13/14 in RA2 and 14/15 in YR")]
		public void Sequences_RankChevronFramesMatchRetailPipsShp()
		{
			var ra2Misc = MiniYaml.FromFile(Path.Combine(engineDir, "mods", "ra2", "sequences", "misc.yaml"));
			var ra2Rank = ra2Misc.Single(n => n.Key == "rank").Value.Nodes;
			Assert.That(ra2Rank.Single(n => n.Key == "veteran").Value.Nodes.Single(n => n.Key == "Start").Value.Value, Is.EqualTo("13"));
			Assert.That(ra2Rank.Single(n => n.Key == "elite").Value.Nodes.Single(n => n.Key == "Start").Value.Value, Is.EqualTo("14"));

			var yrSeq = MiniYaml.FromFile(Path.Combine(engineDir, "mods", "yr", "sequences", "yr-sequences.yaml"));
			var yrRank = yrSeq.Single(n => n.Key == "rank").Value.Nodes;
			Assert.That(yrRank.Single(n => n.Key == "veteran").Value.Nodes.Single(n => n.Key == "Start").Value.Value, Is.EqualTo("14"));
			Assert.That(yrRank.Single(n => n.Key == "elite").Value.Nodes.Single(n => n.Key == "Start").Value.Value, Is.EqualTo("15"));
		}

		[TestCase(TestName = "Rules (RA2 & YR): Per-unit abilities, non-trainable units, wall zero-XP, IFV sniper, and overlays")]
		public void Rules_PerUnitAbilitiesNonTrainableOverlaysAndIFVSniper()
		{
			// 1. V3 & Apocalypse have Veteran ROF (60); Grizzly & Rhino do not (100)
			foreach (var rules in new[] { ra2Rules, yrRules })
			{
				Assert.That(rules.Actors["v3"].TraitInfos<ReloadDelayMultiplierInfo>().Single(t => t.InstanceName == "VETERAN").Modifier, Is.EqualTo(60));
				Assert.That(rules.Actors["apoc"].TraitInfos<ReloadDelayMultiplierInfo>().Single(t => t.InstanceName == "VETERAN").Modifier, Is.EqualTo(60));
				Assert.That(rules.Actors["mtnk"].TraitInfos<ReloadDelayMultiplierInfo>().Single(t => t.InstanceName == "VETERAN").Modifier, Is.EqualTo(100));
				Assert.That(rules.Actors["htnk"].TraitInfos<ReloadDelayMultiplierInfo>().Single(t => t.InstanceName == "VETERAN").Modifier, Is.EqualTo(100));

				// Hornet only has STRONGER + FIREPOWER
				var hornet = rules.Actors["hornet"];
				Assert.That(hornet.TraitInfos<SpeedMultiplierInfo>().Any(t => t.InstanceName is "VETERAN" or "ELITE"), Is.False);
				Assert.That(hornet.TraitInfos<ReloadDelayMultiplierInfo>().Any(t => t.InstanceName is "VETERAN" or "ELITE"), Is.False);
				Assert.That(hornet.TraitInfos<ChangesHealthInfo>().Any(t => t.InstanceName == "ELITE"), Is.False);

				// Harrier & Black Eagle have no Elite self-heal
				Assert.That(rules.Actors["orca"].TraitInfos<ChangesHealthInfo>().Any(t => t.InstanceName == "ELITE"), Is.False);
				Assert.That(rules.Actors["beag"].TraitInfos<ChangesHealthInfo>().Any(t => t.InstanceName == "ELITE"), Is.False);

				// Non-trainable units, civilians, animals, civ vehicles have no GainsExperience
				string[] nonTrainables =
				[
					"engineer", "sengineer", "dog", "spy", "ivan", "civan", "terror",
					"amcv", "smcv", "cmin", "dron", "dtruck", "lcrf", "sapc",
					"civ1", "civa", "polarb", "car", "bus", "trucka"
				];
				foreach (var nonTrainable in nonTrainables)
					Assert.That(rules.Actors[nonTrainable].TraitInfoOrDefault<GainsExperienceInfo>(), Is.Null, $"{nonTrainable} must be non-trainable.");

				// Walls & fences give zero XP
				foreach (var wall in new[] { "gawall", "nawall", "cafncb" })
					Assert.That(rules.Actors[wall].TraitInfoOrDefault<GivesExperienceInfo>(), Is.Null, $"{wall} must not award kill XP.");

				// IFV Sniper uses CRAWP when not elite and AWPE when elite
				var fv = rules.Actors["fv"];
				var fvSniper = fv.TraitInfos<ArmamentInfo>().Single(a => a.InstanceName == "sniper");
				var fvSniperElite = fv.TraitInfos<ArmamentInfo>().Single(a => a.InstanceName == "sniper-elite");
				Assert.That(fvSniper.Weapon.ToLowerInvariant(), Is.EqualTo("crawp"));
				Assert.That(fvSniper.RequiresCondition.ToString(), Does.Contain("!rank-elite"));
				Assert.That(fvSniperElite.Weapon.ToLowerInvariant(), Is.EqualTo("awpe"));
				Assert.That(fvSniperElite.RequiresCondition.ToString(), Does.Contain("rank-elite"));

				var crawp = rules.Weapons["crawp"];
				Assert.That(crawp.ReloadDelay, Is.EqualTo(100));
				Assert.That(crawp.Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(250));

				// Every ProducibleWithLevel actor has matching WithProductionIconOverlay (cameo chevron)
				foreach (var (name, ai) in rules.Actors)
				{
					var pwl = ai.TraitInfoOrDefault<ProducibleWithLevelInfo>();
					var pio = ai.TraitInfoOrDefault<WithProductionIconOverlayInfo>();
					if (pwl != null)
					{
						Assert.That(pio, Is.Not.Null, $"{name} has ProducibleWithLevel but is missing WithProductionIconOverlay.");
						Assert.That(pio.Types, Does.Contain("Veterancy"));
						Assert.That(pio.Prerequisites, Is.EquivalentTo(pwl.Prerequisites));
					}
					else
					{
						Assert.That(pio, Is.Null, $"{name} has WithProductionIconOverlay without ProducibleWithLevel.");
					}
				}

				// Retail Spy War Factory infiltration applies to non-naval VehicleTypes (incl. shad, zep) and NOT naval ships or AircraftTypes (orca, beag)
				Assert.That(rules.Actors["shad"].TraitInfoOrDefault<ProducibleWithLevelInfo>(), Is.Not.Null);
				Assert.That(rules.Actors["zep"].TraitInfoOrDefault<ProducibleWithLevelInfo>(), Is.Not.Null);
				Assert.That(rules.Actors["dest"].TraitInfoOrDefault<ProducibleWithLevelInfo>(), Is.Null);
				Assert.That(rules.Actors["sub"].TraitInfoOrDefault<ProducibleWithLevelInfo>(), Is.Null);
				Assert.That(rules.Actors["orca"].TraitInfoOrDefault<ProducibleWithLevelInfo>(), Is.Null);
				Assert.That(rules.Actors["beag"].TraitInfoOrDefault<ProducibleWithLevelInfo>(), Is.Null);
			}

			// YR-specific checks: smin/yarefn have no veteran/elite stat multipliers, spyp/robo/mind/caos/pcv/yhvr/yengineer/ydog non-trainable
			foreach (var name in new[] { "smin", "yarefn" })
			{
				var ai = yrRules.Actors[name];
				Assert.That(ai.TraitInfoOrDefault<GainsExperienceInfo>(), Is.Not.Null);
				Assert.That(ai.TraitInfos<FirepowerMultiplierInfo>().Any(t => t.InstanceName is "VETERAN" or "ELITE"), Is.False);
				Assert.That(ai.TraitInfos<DamageMultiplierInfo>().Any(t => t.InstanceName is "VETERAN" or "ELITE"), Is.False);
				Assert.That(ai.TraitInfos<SpeedMultiplierInfo>().Any(t => t.InstanceName is "VETERAN" or "ELITE"), Is.False);
				Assert.That(ai.TraitInfos<ReloadDelayMultiplierInfo>().Any(t => t.InstanceName is "VETERAN" or "ELITE"), Is.False);
				Assert.That(ai.TraitInfos<ChangesHealthInfo>().Any(t => t.InstanceName == "ELITE"), Is.False);
			}

			foreach (var yrNonTrainable in new[] { "spyp", "robo", "mind", "caos", "pcv", "yhvr", "yengineer", "ydog", "yadog" })
				Assert.That(yrRules.Actors[yrNonTrainable].TraitInfoOrDefault<GainsExperienceInfo>(), Is.Null, $"{yrNonTrainable} must be non-trainable in YR.");

			Assert.That(yrRules.Actors["schp"].TraitInfoOrDefault<WithProductionIconOverlayInfo>(), Is.Not.Null);
			Assert.That(yrRules.Actors["disk"].TraitInfoOrDefault<WithProductionIconOverlayInfo>(), Is.Not.Null);
			Assert.That(yrRules.Actors["bfrt"].TraitInfoOrDefault<WithProductionIconOverlayInfo>(), Is.Not.Null);
			Assert.That(yrRules.Actors["bsub"].TraitInfoOrDefault<ProducibleWithLevelInfo>(), Is.Null);
		}

		[TestCase(TestName = "Simulation (RA2): Victim rank XP multiplier (1x/2x/3x), Elite Promotion Flash cadence, and Mirage/Sub rank chevron visibility")]
		public void Sim_RA2_VictimRankXPFlashAndVisibility()
		{
			Game.ModData = ra2ModData;
			using var sim = new PromoSim(ra2ModData, ra2MapTemplateDir);

			// 1. Victim rank XP multiplier: Rookie=1x, Veteran=2x, Elite=3x
			var killer1 = sim.Spawn("mtnk", sim.Allies, sim.Cell(8, 8));
			var killer2 = sim.Spawn("mtnk", sim.Allies, sim.Cell(8, 10));
			var killer3 = sim.Spawn("mtnk", sim.Allies, sim.Cell(8, 12));

			var rookieVictim = sim.Spawn("htnk", sim.Soviets, sim.Cell(12, 8));
			var vetVictim = sim.Spawn("htnk", sim.Soviets, sim.Cell(12, 10));
			vetVictim.Trait<GainsExperience>().GiveLevels(1, silent: true);
			var eliteVictim = sim.Spawn("htnk", sim.Soviets, sim.Cell(12, 12));
			eliteVictim.Trait<GainsExperience>().GiveLevels(2, silent: true);

			var victimCost = ra2Rules.Actors["htnk"].TraitInfo<ValuedInfo>().Cost;
			rookieVictim.Kill(killer1);
			vetVictim.Kill(killer2);
			eliteVictim.Kill(killer3);
			sim.Tick(2);

			var xp1 = killer1.Trait<GainsExperience>().Experience;
			var xp2 = killer2.Trait<GainsExperience>().Experience;
			var xp3 = killer3.Trait<GainsExperience>().Experience;
			Assert.That(xp1, Is.EqualTo(victimCost * 100), "Killing a Rookie unit must award 1x Cost XP.");
			Assert.That(xp2, Is.EqualTo(victimCost * 200), "Killing a Veteran unit must award 2x Cost XP.");
			Assert.That(xp3, Is.EqualTo(victimCost * 300), "Killing an Elite unit must award 3x Cost XP.");

			// 2. Elite Promotion Flash: silent promotion does NOT flash; Veteran does NOT flash; Elite DOES flash for 250 ticks
			var flashTank = sim.Spawn("mtnk", sim.Allies, sim.Cell(16, 8));
			var flash = flashTank.Trait<WithPromotionFlash>();
			var exp = flashTank.Trait<GainsExperience>();

			exp.GiveLevels(1, silent: false);
			Assert.That(exp.Level, Is.EqualTo(1));
			Assert.That(flash.IsFlashing, Is.False, "Promoting to Veteran must NOT trigger EliteFlashTimer.");

			exp.GiveLevels(1, silent: false);
			Assert.That(exp.Level, Is.EqualTo(2));
			Assert.That(flash.IsFlashing, Is.True, "Promoting to Elite must trigger WithPromotionFlash.");
			Assert.That(flash.RemainingTicks, Is.EqualTo(250));

			sim.Tick(250);
			Assert.That(flash.IsFlashing, Is.False, "Promotion flash must expire after Duration ticks.");

			var silentElite = sim.Spawn("mtnk", sim.Allies, sim.Cell(16, 10));
			silentElite.Trait<GainsExperience>().GiveLevels(2, silent: true);
			Assert.That(silentElite.Trait<WithPromotionFlash>().IsFlashing, Is.False, "Silent Elite promotion must NOT flash.");

			// 3. Veteran Crate promoting Veteran -> Elite triggers flash
			var crateTank = sim.Spawn("mtnk", sim.Allies, sim.Cell(16, 14));
			crateTank.Trait<GainsExperience>().GiveLevels(1, silent: true);
			var crate = sim.Spawn("crate", sim.World.Players.First(p => p.NonCombatant), sim.Cell(16, 14));
			crate.Trait<LevelUpCrateAction>().Activate(crateTank);
			sim.Tick(2);
			Assert.That(crateTank.Trait<GainsExperience>().Level, Is.EqualTo(2));
			Assert.That(crateTank.Trait<WithPromotionFlash>().IsFlashing, Is.True, "Veteran Crate promoting Veteran to Elite must trigger Elite flash.");

			// 4. Mirage Tank & Submerged Sub rank chevron visibility (with Soviet shroud explored)
			sim.Soviets.Shroud.ExploreAll();
			sim.Tick(1);

			var mgtk = sim.Spawn("mgtk", sim.Allies, sim.Cell(20, 8));
			mgtk.Trait<GainsExperience>().GiveLevels(2, silent: true);
			sim.Tick(35); // allow Mirage initial delay to engage disguise
			Assert.That(mgtk.Trait<Mirage>().IsVisuallyMiraged, Is.True, "Stationary Mirage Tank should enter disguise.");

			Assert.That(WithRankDecoration.CanViewerSeeRank(mgtk, sim.Allies, mgtk.Trait<Mirage>()), Is.True,
				"Owner must see disguised Mirage Tank's rank chevron.");
			Assert.That(WithRankDecoration.CanViewerSeeRank(mgtk, sim.Soviets, mgtk.Trait<Mirage>()), Is.False,
				"Enemy must NOT see rank chevron on disguised Mirage Tank.");

			// Visible enemy tank MUST show chevron to enemy viewer
			var visibleEnemy = sim.Spawn("htnk", sim.Allies, sim.Cell(20, 12));
			visibleEnemy.Trait<GainsExperience>().GiveLevels(2, silent: true);
			sim.Tick(2);
			Assert.That(WithRankDecoration.CanViewerSeeRank(visibleEnemy, sim.Soviets, null), Is.True,
				"Enemy viewer MUST see rank chevron on visible enemy units.");

			// Submerged enemy submarine MUST hide chevron from enemy viewer
			var sub = sim.Spawn("sub", sim.Allies, sim.Cell(20, 24));
			sub.Trait<GainsExperience>().GiveLevels(2, silent: true);
			sim.Tick(60); // allow submarine to submerge
			Assert.That(sub.Trait<Cloak>().Cloaked, Is.True, "Stationary Typhoon Attack Sub should submerge.");
			Assert.That(WithRankDecoration.CanViewerSeeRank(sub, sim.Allies, null), Is.True,
				"Owner must see submerged submarine's rank chevron.");
			Assert.That(WithRankDecoration.CanViewerSeeRank(sub, sim.Soviets, null), Is.False,
				"Enemy must NOT see rank chevron on submerged submarine.");
		}

		[TestCase(TestName = "Simulation (YR): Battle Fortress open-topped XP forwarding, Tank Bunker passenger XP, and Slave Miner transform rank preservation")]
		public void Sim_YR_BattleFortressXPAndSlaveMinerTransform()
		{
			Game.ModData = yrModData;
			using var sim = new PromoSim(yrModData, yrMapTemplateDir);

			// 1. Infantry inside Battle Fortress killing an enemy credits XP to Battle Fortress (NOT passenger)
			var bfrt = sim.Spawn("bfrt", sim.Allies, sim.Cell(10, 10));
			var gi = sim.Spawn("e1", sim.Allies, sim.Cell(10, 11));
			sim.LoadInto(bfrt, gi);

			var victim1 = sim.Spawn("htnk", sim.Soviets, sim.Cell(13, 10));
			victim1.Kill(gi);
			sim.Tick(2);

			Assert.That(bfrt.Trait<GainsExperience>().Experience, Is.GreaterThan(0),
				"Battle Fortress must receive kill XP when its passenger kills an enemy (retail 0x70232D).");
			Assert.That(gi.Trait<GainsExperience>().Experience, Is.EqualTo(0),
				"Passenger inside trainable Battle Fortress must not receive duplicate kill XP.");

			// 2. Chrono Legionnaire inside Battle Fortress erasing an enemy also credits Battle Fortress
			var cleg = sim.Spawn("cleg", sim.Allies, sim.Cell(10, 12));
			sim.LoadInto(bfrt, cleg);
			var bfrtXpBefore = bfrt.Trait<GainsExperience>().Experience;
			var victim2 = sim.Spawn("e2", sim.Soviets, sim.Cell(13, 11));
			var temporal = victim2.Trait<TemporalErasable>();
			temporal.ApplyTemporalBeam(cleg, temporal.MaxWarp + 100, 10);
			sim.Tick(5);

			Assert.That(bfrt.Trait<GainsExperience>().Experience, Is.GreaterThan(bfrtXpBefore),
				"Battle Fortress must receive temporal erase XP from Chrono Legionnaire passenger.");
			Assert.That(cleg.Trait<GainsExperience>().Experience, Is.EqualTo(0));

			// 3. Tank inside non-trainable Tank Bunker keeps its own XP
			var bunker = sim.Spawn("natbnk", sim.Soviets, sim.Cell(18, 10));
			var rhino = sim.Spawn("htnk", sim.Soviets, sim.Cell(18, 12));
			sim.LoadInto(bunker, rhino);

			var victim3 = sim.Spawn("mtnk", sim.Allies, sim.Cell(21, 10));
			victim3.Kill(rhino);
			sim.Tick(2);

			Assert.That(rhino.Trait<GainsExperience>().Experience, Is.GreaterThan(0),
				"Tank inside non-trainable Tank Bunker must receive its own kill XP.");

			// 4. Slave Miner (smin) -> Deployed Slave Miner (yarefn) preserves Elite rank silently without flash
			var smin = sim.Spawn("smin", sim.Yuri, sim.Cell(14, 16));
			smin.Trait<GainsExperience>().GiveLevels(2, silent: true);
			Assert.That(smin.Trait<GainsExperience>().Level, Is.EqualTo(2));

			var init = new TypeDictionary { new OwnerInit(sim.Yuri), new LocationInit(sim.Cell(14, 18)) };
			foreach (var mod in smin.TraitsImplementing<ITransformActorInitModifier>())
				mod.ModifyTransformActorInit(smin, init);

			var yarefn = sim.World.CreateActor("yarefn", init);
			sim.Tick(2);

			Assert.That(yarefn.Trait<GainsExperience>().Level, Is.EqualTo(2), "Deployed Slave Miner must preserve Elite rank across transform.");
			Assert.That(yarefn.Trait<WithPromotionFlash>().IsFlashing, Is.False, "Transform must preserve Elite rank silently without flashing.");
			Assert.That(yarefn.TraitsImplementing<Armament>().Any(a => !a.IsTraitDisabled && a.Info.Weapon.Equals("20mmRapidE", StringComparison.OrdinalIgnoreCase)),
				Is.True, "Elite deployed Slave Miner must activate 20mmRapidE.");
		}

		static string FindEngineDirectory()
		{
			var dir = new DirectoryInfo(AppContext.BaseDirectory);
			while (dir != null)
			{
				if (Directory.Exists(Path.Combine(dir.FullName, "mods", "ra2"))
					&& Directory.Exists(Path.Combine(dir.FullName, "mods", "yr")))
					return dir.FullName;

				dir = dir.Parent;
			}

			return null;
		}

		sealed class PromoSim : IDisposable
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
	Faction: Random
	Enemies: Multi1, Multi2
PlayerReference@Multi1:
	Name: Multi1
	Playable: True
	Faction: Random
	Enemies: Multi0, Multi2
PlayerReference@Multi2:
	Name: Multi2
	Playable: True
	Faction: Random
	Enemies: Multi0, Multi1
";

			static readonly FieldInfo GameOrderManagerField = typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic);
			readonly OrderManager previousOrderManager;
			readonly OrderManager orderManager;

			public readonly World World;
			public readonly Player Neutral;
			public readonly Player Allies;
			public readonly Player Soviets;
			public readonly Player Yuri;

			public PromoSim(ModData modData, string mapDir)
			{
				Game.ModData = modData;
				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Headless promotion test map custom rules failed to load: {reloaded.InvalidCustomRulesException}");

				previousOrderManager = (OrderManager)GameOrderManagerField.GetValue(null);
				orderManager = new OrderManager(new EchoConnection());
				GameOrderManagerField.SetValue(null, orderManager);

				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 1337;
				lobbyInfo.GlobalSettings.Map = reloaded.Uid;
				lobbyInfo.GlobalSettings.OptionOrDefault("explored", "True");

				string[] factions = modData.Manifest.Id == "yr"
					? ["america", "russia", "yuri"]
					: ["america", "russia", "russia"];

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

				Neutral = World.Players.First(p => p.InternalName == "Neutral");
				Allies = World.Players.First(p => p.InternalName == "Multi0");
				Soviets = World.Players.First(p => p.InternalName == "Multi1");
				Yuri = World.Players.First(p => p.InternalName == "Multi2");
				Tick(2);
			}

			public CPos Cell(int u, int v) => new MPos(u, v).ToCPos(World.Map);

			public Actor Spawn(string type, Player owner, CPos cell)
			{
				var actor = World.CreateActor(type,
				[
					new LocationInit(cell),
					new OwnerInit(owner),
					new FacingInit(WAngle.Zero)
				]);
				Tick(1);
				return actor;
			}

			public void LoadInto(Actor transport, Actor passenger)
			{
				World.Remove(passenger);
				transport.Trait<Cargo>().Load(transport, passenger);
				Tick(2);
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

			public static string CreateMapTemplate(ModData modData, string tileset)
			{
				var dir = Path.Combine(Path.GetTempPath(), $"nura2-promo-map-{modData.Manifest.Id}-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(dir);

				var terrainInfo = modData.DefaultTerrainInfo[tileset];
				var map = new Map(modData, terrainInfo, new Size(32, 32));
				map.SetBounds(new PPos(1, 1), new PPos(30, 30));

				var waterTile = FindTileOfType(terrainInfo, "Water");
				foreach (var cell in map.AllCells)
				{
					var mpos = cell.ToMPos(map);
					map.Tiles[cell] = mpos.V >= 21 ? waterTile : new TerrainTile(0, 0);
				}

				var spawn0 = new MPos(6, 6).ToCPos(map);
				var spawn1 = new MPos(22, 6).ToCPos(map);
				var spawn2 = new MPos(6, 18).ToCPos(map);

				map.Title = "Promotion Parity Test";
				map.Author = "OpenRA.Test";
				map.RequiresMod = modData.Manifest.Id;
				map.PlayerDefinitions = MiniYaml.FromString(HeadlessPlayersYaml, "players").ToList();
				map.RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData));
				map.ActorDefinitions =
				[
					new MiniYamlNode("Actor0", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn0.X},{spawn0.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor1", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn1.X},{spawn1.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor2", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn2.X},{spawn2.Y}"), new MiniYamlNode("Owner", "Neutral")]))
				];

				using (var folder = new Folder(dir))
					map.Save(folder);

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

				var headlessActorSet = new HashSet<string>
				{
					"world", "player", "mpspawn", "e1", "e2", "cleg", "mtnk", "htnk", "mgtk", "sub",
					"crate", "bfrt", "natbnk", "smin", "yarefn", "slav", "tree01"
				};

				nodes.Add(new MiniYamlNode("^ExistsInWorld", new MiniYaml("", [new MiniYamlNode("-RenderDebugState", "")])));

				foreach (var (actorName, actorInfo) in modData.DefaultRules.Actors)
				{
					if (!headlessActorSet.Contains(actorName))
						continue;

					var yamlActorKey = actorName switch
					{
						"world" => "World",
						"player" => "Player",
						"tree01" => "TREE01",
						_ => actorName
					};

					var removals = new List<MiniYamlNode>();
					var seenKeys = new HashSet<string>();
					if (actorName == "crate")
						removals.Add(new MiniYamlNode("LevelUpCrateAction", new MiniYaml("", [new MiniYamlNode("-Sequence", "")])));

					foreach (var ti in actorInfo.TraitInfos<TraitInfo>())
					{
						var typeName = ti.GetType().Name;
						if (typeName.EndsWith("Info", StringComparison.Ordinal))
							typeName = typeName[..^4];

						// Keep WithPromotionFlash so simulation tests verify EliteFlashTimer directly.
						// RenderDebugState is already stripped via ^ExistsInWorld above.
						// Crate requires RenderSpritesInfo even in headless tests.
						if (typeName is "WithPromotionFlash" or "RenderDebugState"
							|| (actorName == "crate" && typeName == "RenderSprites"))
							continue;

						var strip = actorName switch
						{
							"world" => worldStripTypes.Contains(typeName)
								|| typeName.StartsWith("Palette", StringComparison.Ordinal)
								|| typeName.StartsWith("Weather", StringComparison.Ordinal),
							"player" => playerStripTypes.Contains(typeName),
							_ => typeName.StartsWith("Render", StringComparison.Ordinal)
								|| typeName.StartsWith("With", StringComparison.Ordinal)
								|| typeName is "SelectionDecorations" or "IsometricSelectionDecorations"
									or "LeavesTrails" or "QuantizeFacingsFromSequence" or "AmbientSound"
									or "Explodes" or "ThrowsShrapnel" or "SpawnActorOnDeath" or "FireWarheadsOnDeath"
									or "SinksOnDeath" or "ShakeOnDeath" or "SoundOnDamageTransition" or "DeathSounds"
									or "VoiceAnnouncement" or "Voiced" or "FootprintPlaceBuildingPreview"
									or "ActorPreviewPlaceBuildingPreview" or "TimedConditionBar" or "SupportPowerChargeBar"
						};

						if (!strip)
							continue;

						var key = string.IsNullOrEmpty(ti.InstanceName) ? typeName : $"{typeName}@{ti.InstanceName}";
						if (seenKeys.Add(key))
						{
							removals.Add(new MiniYamlNode("-" + key, ""));
							if (typeName == "QuantizeFacingsFromSequence")
								removals.Add(new MiniYamlNode("BodyOrientation", new MiniYaml("", [new MiniYamlNode("QuantizedFacings", "0")])));
						}
					}

					if (removals.Count > 0)
						nodes.Add(new MiniYamlNode(yamlActorKey, new MiniYaml("", removals)));
				}

				return nodes;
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
