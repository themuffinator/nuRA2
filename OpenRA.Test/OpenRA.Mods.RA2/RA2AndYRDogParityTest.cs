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
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.RA2.Traits.SupportPowers;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2AndYRDogParityTest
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
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-dog-parity-test-" + Guid.NewGuid().ToString("N"));
			previousSupportDir = Platform.SetSupportDirForTests(tempSupportDir);

			Log.AddChannel("perf", null);
			Log.AddChannel("debug", null);
			Log.AddChannel("sound", null);
			Log.AddChannel("graphics", null);
			Log.AddChannel("client", null);

			Game.InitializeSettings(Arguments.Empty);
			Game.Sound = new Sound(new HeadlessPlatform(), new SoundSettings());

			_ = typeof(MobileInfo).Assembly;
			_ = typeof(AttackLeapInfo).Assembly;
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
			ra2MapTemplateDir = DogSim.CreateMapTemplate(ra2ModData, "TEMPERATE");
			Game.ModData = yrModData;
			yrMapTemplateDir = DogSim.CreateMapTemplate(yrModData, "DESERT");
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

			foreach (var dir in new[] { ra2MapTemplateDir, yrMapTemplateDir, tempSupportDir })
			{
				try
				{
					if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
						Directory.Delete(dir, true);
				}
				catch
				{
					// Ignore transient Windows handle cleanup races.
				}
			}
		}

		[TestCase(TestName = "Dog Rules (RA2 & YR): retail stats, DogJaw, leap visuals, disguise-only detection, NotHuman deaths, and YR Unnatural/Yuri dogs")]
		public void Rules_RA2AndYR_FullDogRetailParity()
		{
			foreach (var (label, rules) in new[] { ("RA2", ra2Rules), ("YR", yrRules) })
			{
				var dog = rules.Actors["dog"];

				// Core stats: HP=100, Cost=200, Speed=120 (retail 8), Sight=9c0, Armor=None, Foot locomotor, ScanRadius=5, green pip
				Assert.That(dog.TraitInfo<HealthInfo>().HP, Is.EqualTo(100), $"{label} dog HP");
				Assert.That(dog.TraitInfo<ValuedInfo>().Cost, Is.EqualTo(200), $"{label} dog Cost");
				Assert.That(dog.TraitInfo<MobileInfo>().Speed, Is.EqualTo(120), $"{label} dog Speed");
				Assert.That(dog.TraitInfo<MobileInfo>().Locomotor, Is.EqualTo("foot"), $"{label} dog Locomotor");
				Assert.That(dog.TraitInfo<RevealsShroudInfo>().Range, Is.EqualTo(WDist.FromCells(9)), $"{label} dog Sight");
				Assert.That(dog.TraitInfo<ArmorInfo>().Type, Is.EqualTo("None"), $"{label} dog Armor");
				Assert.That(dog.TraitInfo<PassengerInfo>().CustomPipType, Is.EqualTo("green"), $"{label} dog Pip");
				Assert.That(dog.TraitInfo<AutoTargetInfo>().InitialStance, Is.EqualTo(UnitStance.AttackAnything), $"{label} dog InitialStance");
				Assert.That(dog.TraitInfo<AutoTargetInfo>().ScanRadius, Is.EqualTo(5), $"{label} dog ScanRadius");

				// Disguise-only detection (DetectDisguise=yes, NO Sensors=yes)
				Assert.That(dog.HasTraitInfo<IgnoresDisguiseInfo>(), Is.True, $"{label} dog must ignore Spy/Mirage disguise");
				Assert.That(dog.TraitInfoOrDefault<DetectCloakedInfo>(), Is.Null, $"{label} dog has no Sensors=yes and must not detect cloaked submarines");
				Assert.That(dog.TraitInfos<TargetableInfo>().Any(t => t.TargetTypes.Contains("Disguise")), Is.False,
					$"{label} NotHuman dog must not be a valid Spy disguise target");

				// Psionic immunity, non-trainable, non-crawling, non-garrison-clearing, NotHuman death handling
				Assert.That(dog.TraitInfoOrDefault<MindControllableInfo>(), Is.Null, $"{label} dog ImmuneToPsionics=yes");
				Assert.That(dog.TraitInfoOrDefault<GainsExperienceInfo>(), Is.Null, $"{label} dog Trainable=no");
				Assert.That(dog.TraitInfoOrDefault<TakeCoverInfo>(), Is.Null, $"{label} dog Crawls=no");
				Assert.That(dog.TraitInfoOrDefault<ClearsGarrisonInfo>(), Is.Null, $"{label} dog must not clear garrisons");
				Assert.That(dog.TraitInfos<WithDeathAnimationInfo>().Any(t => t.InstanceName == "effect"), Is.False,
					$"{label} NotHuman dog must not use human effect death animations");
				Assert.That(dog.TraitInfoOrDefault<SpawnActorOnDeathInfo>(), Is.Null, $"{label} NotHuman dog must not spawn FLAMEGUY");
				var normalDeath = dog.TraitInfos<WithDeathAnimationInfo>().Single(t => t.InstanceName == "normal");
				Assert.That(normalDeath.DeathTypes.ContainsKey("FlameDeath"), Is.True, $"{label} dog must animate FlameDeath");

				// AttackLeap + FireUp wind-up + 32-facing jump sprite + SubjectToWalls=yes
				var leap = dog.TraitInfo<AttackLeapInfo>();
				Assert.That(leap.Speed, Is.EqualTo(new WDist(256)), $"{label} dog leap speed");
				Assert.That(leap.WindupTicks, Is.EqualTo(6), $"{label} dog FireUp=6 wind-up");
				Assert.That(leap.WindupCondition, Is.EqualTo("leap-windup"), $"{label} dog wind-up condition");
				Assert.That(leap.SubjectToWalls, Is.True, $"{label} dog SubjectToWalls=yes");
				Assert.That(leap.PauseOnCondition?.ToString(), Does.Contain("chronodisable"), $"{label} dog must pause leap when Chrono-frozen");

				var infBody = dog.TraitInfo<WithInfantryBodyInfo>();
				Assert.That(infBody.RequiresCondition?.ToString(), Is.EqualTo("!attacking && !leap-windup"));
				var windupBody = dog.TraitInfos<WithFacingSpriteBodyInfo>().SingleOrDefault(b => b.InstanceName == "windup");
				Assert.That(windupBody, Is.Not.Null, $"{label} dog must render FireUp wind-up sprite");
				Assert.That(windupBody.Sequence, Is.EqualTo("shoot"));
				Assert.That(windupBody.RequiresCondition?.ToString(), Is.EqualTo("leap-windup"));
				var leapBody = dog.TraitInfos<WithFacingSpriteBodyInfo>().SingleOrDefault(b => b.InstanceName == "leap");
				Assert.That(leapBody, Is.Not.Null, $"{label} dog must render 32-facing jump sprite (adogp/dogp)");
				Assert.That(leapBody.Sequence, Is.EqualTo("jump"));
				Assert.That(leapBody.RequiresCondition?.ToString(), Is.EqualTo("attacking"));

				// DogJaw weapon parity: Range=1.5 (1c512), ROF=30, instant-kill ParasiteDog, NavalTargeting=6
				var jaw = rules.Weapons["dogjaw"];
				Assert.That(jaw.Range, Is.EqualTo(new WDist(1536)), $"{label} DogJaw Range=1.5");
				Assert.That(jaw.ReloadDelay, Is.EqualTo(30), $"{label} DogJaw ROF=30");
				Assert.That(jaw.Report, Is.EquivalentTo((string[])["idogatta.wav"]));
				Assert.That(jaw.InvalidTargets.Contains("Water"), Is.True, $"{label} DogJaw NavalTargeting=6");
				Assert.That(jaw.InvalidTargets.Contains("Underwater"), Is.True);
				var jawDam = jaw.Warheads.OfType<TargetDamageWarhead>().Single();
				Assert.That(jawDam.Damage, Is.GreaterThanOrEqualTo(10000), $"{label} ParasiteDog must guarantee 1-shot kill on eligible infantry");
				Assert.That(jawDam.Versus["None"], Is.EqualTo(100));
				Assert.That(jawDam.Versus["Flak"], Is.EqualTo(100));
				Assert.That(jawDam.Versus["Plate"], Is.EqualTo(100));
				Assert.That(jawDam.Versus["Drone"], Is.EqualTo(0));
				Assert.That(jawDam.Versus["Light"], Is.EqualTo(0));

				// DroneJump retains ROF=60 and Range=1.83 independently of DogJaw
				var droneJump = rules.Weapons["dronejump"];
				Assert.That(droneJump.ReloadDelay, Is.EqualTo(60), $"{label} DroneJump ROF=60");
				Assert.That(droneJump.Range, Is.EqualTo(new WDist(1873)), $"{label} DroneJump Range=1.83");
			}

			// Classic RA2 vs YR differences
			Assert.That(ra2Rules.Weapons["dogjaw"].InvalidTargets.Contains("Unnatural"), Is.False,
				"Classic RA2 dogs can kill Yuri Prime (no Unnatural flag in RA2).");
			Assert.That(yrRules.Weapons["dogjaw"].InvalidTargets.Contains("Unnatural"), Is.True,
				"YR Natural=yes dogs must not target Unnatural=yes Brutes or Yuri Prime.");
			Assert.That(yrRules.Weapons["dronejump"].InvalidTargets.Contains("Unnatural"), Is.False,
				"YR Terror Drones are not Natural=yes and must still leap-kill Brutes and Yuri Prime.");

			foreach (var unnatural in new[] { "brute", "yuripr", "mumy" })
			{
				Assert.That(yrRules.Actors[unnatural].TraitInfos<TargetableInfo>().Any(t => t.TargetTypes.Contains("Unnatural")), Is.True,
					$"YR {unnatural} must be tagged Unnatural.");
			}

			// YR Yuri captured-barracks dogs (yadog / ydog) + Berserk & Genetic Mutator immunity
			var yrDog = yrRules.Actors["dog"];
			Assert.That(yrDog.TraitInfoOrDefault<BerserkableInfo>(), Is.Null, "YR dog is immune to Chaos Drone berserk.");
			Assert.That(yrDog.TraitInfo<GrindableInfo>().RefundPercentage, Is.EqualTo(50), "YR Allied/Soviet dog Soylent=100 (50% of 200).");

			var yadog = yrRules.Actors["yadog"];
			Assert.That(yadog.TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("~gapile"));
			Assert.That(yadog.TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("~faction.yuri"));
			Assert.That(yadog.TraitInfo<RenderSpritesInfo>().Image, Is.EqualTo("adog"));
			Assert.That(yadog.TraitInfo<GrindableInfo>().CustomRefundValue, Is.EqualTo(50), "YR YADOG Soylent=50.");

			var ydog = yrRules.Actors["ydog"];
			Assert.That(ydog.TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("~nahand"));
			Assert.That(ydog.TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("~faction.yuri"));
			Assert.That(ydog.TraitInfo<RenderSpritesInfo>().Image, Is.EqualTo("dog"));
			Assert.That(ydog.TraitInfo<GrindableInfo>().CustomRefundValue, Is.EqualTo(50), "YR YDOG Soylent=50.");

			var mutator = yrRules.Actors["yagntc"].TraitInfo<GeneticMutatorPowerInfo>();
			Assert.That(mutator.ImmuneActors.Contains("dog"), Is.True);
			Assert.That(mutator.ImmuneActors.Contains("ydog"), Is.True);
			Assert.That(mutator.ImmuneActors.Contains("yadog"), Is.True);

			// Verify raw YAML sequences for adog and dog (die1/die2 offsets, FireUp shoot, and 32-facing dogp.shp)
			var alliedSeq = MiniYaml.FromFile(Path.Combine(engineDir, "mods", "ra2", "sequences", "allied-infantry.yaml"))
				.Single(n => n.Key == "adog").Value.ToDictionary();
			Assert.That(alliedSeq["die1"].ToDictionary()["Start"].Value, Is.EqualTo("86"));
			Assert.That(alliedSeq["die1"].ToDictionary()["Length"].Value, Is.EqualTo("15"));
			Assert.That(alliedSeq["die2"].ToDictionary()["Start"].Value, Is.EqualTo("101"));
			Assert.That(alliedSeq["die2"].ToDictionary()["Length"].Value, Is.EqualTo("15"));
			Assert.That(alliedSeq["shoot"].ToDictionary()["Start"].Value, Is.EqualTo("116"));
			Assert.That(alliedSeq["shoot"].ToDictionary()["Length"].Value, Is.EqualTo("6"));
			Assert.That(alliedSeq["shoot"].ToDictionary()["Facings"].Value, Is.EqualTo("8"));
			Assert.That(alliedSeq["jump"].ToDictionary()["Facings"].Value, Is.EqualTo("32"));

			var sovietSeq = MiniYaml.FromFile(Path.Combine(engineDir, "mods", "ra2", "sequences", "soviet-infantry.yaml"))
				.Single(n => n.Key == "dog").Value.ToDictionary();
			Assert.That(sovietSeq["jump"].ToDictionary()["Facings"].Value, Is.EqualTo("32"),
				"Soviet dogp.shp has 32 non-empty facings (frames 32..63 are empty).");
		}

		[TestCase(TestName = "Simulation (RA2): Dog wind-up, airborne leap, 1-shot kill vs elite 200HP hero, ROF=30, spy kill, and RA2 Yuri Prime kill")]
		public void Sim_RA2_LeapWindup_OneShotElite_ROF_AndSpy()
		{
			using var sim = new DogSim(ra2ModData, ra2MapTemplateDir);

			// 1. Allied dog vs enemy Elite 200HP Yuri Prime in Classic RA2 (effective HP ~300 with 67% veteran/elite damage taken)
			var dog = sim.Spawn("dog", sim.Allies, sim.Cell(10, 10));
			var yuriPrime = sim.Spawn("yuripr", sim.Soviets, sim.Cell(11, 10));
			yuriPrime.Trait<GainsExperience>().GiveLevels(2, true);
			Assert.That(yuriPrime.Trait<Health>().MaxHP, Is.EqualTo(200));

			var sawWindup = false;
			var sawAirborne = false;
			DogSim.IssueOrder(new Order("Attack", dog, Target.FromActor(yuriPrime), false));
			for (var i = 0; i < 40 && !yuriPrime.IsDead; i++)
			{
				sim.Tick(1);
				if (dog.IsDead)
					break;

				var conds = dog.GetConditionsForTest();
				if (conds.Contains("leap-windup"))
					sawWindup = true;
				if (conds.Contains("attacking"))
					sawAirborne = true;
			}

			Assert.That(sawWindup, Is.True, "Dog must play FireUp wind-up condition (leap-windup) before launching.");
			Assert.That(sawAirborne, Is.True, "Dog must grant attacking condition during airborne jump.");
			Assert.That(yuriPrime.IsDead, Is.True, "Classic RA2 Attack Dog must 1-shot even an Elite 200HP Yuri Prime.");

			// 2. ROF=30 cooldown: second unarmed target right next to dog must NOT die in < 15 ticks, then MUST die once ROF=30 finishes
			var eng2 = sim.Spawn("engineer", sim.Soviets, dog.Location + new CVec(1, 0));
			sim.Tick(15);
			Assert.That(eng2.IsDead, Is.False, "Dog must respect retail ROF=30 reload delay between leaps.");
			sim.Tick(40);
			Assert.That(eng2.IsDead, Is.True, "Dog must leap and kill second infantry after ROF=30 reload completes.");
			dog.Dispose();
			sim.Tick(1);

			// 3. Disguised Spy auto-detection and kill within 5-cell scan radius
			var guardDog = sim.Spawn("dog", sim.Soviets, sim.Cell(14, 16));
			var friendlyGi = sim.Spawn("e1", sim.Soviets, sim.Cell(10, 16));
			var spy = sim.Spawn("spy", sim.Allies, sim.Cell(12, 16));
			spy.Trait<Disguise>().DisguiseAs(friendlyGi);
			Assert.That(spy.Trait<Disguise>().Disguised, Is.True);

			sim.Tick(80);
			Assert.That(spy.IsDead, Is.True, "Attack Dog must detect and kill a disguised enemy Spy within 5-cell scan radius.");
		}

		[TestCase(TestName = "Simulation (RA2): SubjectToWalls blocks leap over walls, NavalTargeting=6 skips swimming SEAL, and no DetectCloaked vs submerged sub")]
		public void Sim_RA2_WallBlocking_WaterSafety_AndNoSubDetection()
		{
			using var sim = new DogSim(ra2ModData, ra2MapTemplateDir);

			// 1. Target enclosed in a closed 3x3 CPos wall ring (plus diagonal corner test within 1.5-cell range)
			var wallCenter = sim.Cell(10, 10);
			var trappedGi = sim.Spawn("e1", sim.Soviets, wallCenter);
			for (var dx = -1; dx <= 1; dx++)
			{
				for (var dy = -1; dy <= 1; dy++)
				{
					if (dx == 0 && dy == 0)
						continue;

					sim.Spawn("gawall", sim.Allies, wallCenter + new CVec(dx, dy));
				}
			}

			var dog = sim.Spawn("dog", sim.Allies, wallCenter + new CVec(0, 2));
			DogSim.IssueOrder(new Order("Attack", dog, Target.FromActor(trappedGi), false));
			sim.Tick(80);
			Assert.That(trappedGi.IsDead, Is.False, "Attack Dog must not leap over blocking walls (retail SubjectToWalls=yes).");
			Assert.That(dog.Location, Is.Not.EqualTo(trappedGi.Location), "Dog must remain outside the walled enclosure.");

			// Diagonal corner check: GI at (6, 16) walled on (7, 16) and (6, 17); dog at (7, 17) is 1.414 cells away (in range!)
			var diagCenter = sim.Cell(6, 16);
			var diagGi = sim.Spawn("e1", sim.Soviets, diagCenter);
			sim.Spawn("gawall", sim.Allies, diagCenter + new CVec(1, 0));
			sim.Spawn("gawall", sim.Allies, diagCenter + new CVec(0, 1));
			var diagDog = sim.Spawn("dog", sim.Allies, diagCenter + new CVec(1, 1));
			Assert.That((diagDog.CenterPosition - diagGi.CenterPosition).HorizontalLength, Is.LessThanOrEqualTo(1536),
				"Diagonal dog must be within 1.5-cell leap range.");
			DogSim.IssueOrder(new Order("Attack", diagDog, Target.FromActor(diagGi), false));
			sim.Tick(15);
			Assert.That(diagGi.IsDead, Is.False, "Dog must not leap diagonally through a closed wall corner.");

			// 2. Swimming Tanya on Water within 1.5 cells of shoreline dog must NOT be targeted or strand the dog on Water
			// Map has Clear land for u < 20 and Water for u >= 20
			var shoreDog = sim.Spawn("dog", sim.Soviets, sim.Cell(19, 10));
			var swimmingTanya = sim.Spawn("tany", sim.Allies, sim.Cell(20, 10));
			sim.Tick(2);
			Assert.That(swimmingTanya.GetEnabledTargetTypes().Contains("Water"), Is.True, "Tanya on Water cell must carry Water target type.");

			DogSim.IssueOrder(new Order("Attack", shoreDog, Target.FromActor(swimmingTanya), false));
			sim.Tick(40);
			Assert.That(swimmingTanya.IsDead, Is.False, "Attack Dog (NavalTargeting=6) must not leap-kill a swimming Tanya.");
			Assert.That(sim.World.Map.GetTerrainInfo(shoreDog.Location).Type, Is.Not.EqualTo("Water"),
				"Ground-only Attack Dog must never be stranded on a Water cell.");
			swimmingTanya.Dispose();
			shoreDog.Dispose();
			sim.Tick(1);

			// 3. Submerged Typhoon Attack Sub within 4 cells of shoreline dog must remain cloaked (dogs have NO Sensors=yes)
			var sub = sim.Spawn("sub", sim.Allies, sim.Cell(22, 16));
			var spyDog = sim.Spawn("dog", sim.Soviets, sim.Cell(19, 16));
			sim.Tick(40);
			var cloak = sub.Trait<Cloak>();
			Assert.That(cloak.Cloaked, Is.True, "Typhoon Sub must submerge cleanly.");
			Assert.That(cloak.IsVisible(sub, sim.Soviets), Is.False,
				"Attack Dog has DetectDisguise=yes only (no Sensors=yes) and must NOT reveal submerged submarines.");
			Assert.That(spyDog.IsDead, Is.False);
		}

		[TestCase(TestName = "Simulation (YR): Unnatural blocks Brute/Yuri Prime, Terror Drone kills Brute, Yuri yadog/ydog, IFV mode 0, EdibleByLeap recovery")]
		public void Sim_YR_Unnatural_YuriDogs_IFV_AndEdibleRecovery()
		{
			using var sim = new DogSim(yrModData, yrMapTemplateDir);

			// 1. YR Attack Dog CANNOT target or kill Brute or Yuri Prime (Natural=yes vs Unnatural=yes)
			var dog = sim.Spawn("dog", sim.Allies, sim.Cell(8, 8));
			var brute = sim.Spawn("brute", sim.Yuri, sim.Cell(9, 8));
			var yuriPrime = sim.Spawn("yuripr", sim.Yuri, sim.Cell(8, 9));
			var dogAttack = dog.Trait<AttackLeap>();
			Assert.That(dogAttack.HasAnyValidWeapons(Target.FromActor(brute)), Is.False, "YR Dog must have no valid weapon vs Unnatural Brute.");
			Assert.That(dogAttack.HasAnyValidWeapons(Target.FromActor(yuriPrime)), Is.False, "YR Dog must have no valid weapon vs Unnatural Yuri Prime.");

			DogSim.IssueOrder(new Order("Attack", dog, Target.FromActor(brute), false));
			sim.Tick(30);
			Assert.That(brute.IsDead, Is.False, "YR Attack Dog must not kill a Brute.");

			// 2. YR Terror Drone is NOT Natural=yes and MUST still leap-kill a Brute
			var drone = sim.Spawn("dron", sim.Soviets, sim.Cell(10, 8));
			DogSim.IssueOrder(new Order("Attack", drone, Target.FromActor(brute), false));
			sim.Tick(40);
			Assert.That(brute.IsDead, Is.True, "YR Terror Drone must still be able to leap-kill an enemy Brute.");

			// 3. Yuri barracks tech tree: yabrck unlocks NO dog; gapile unlocks yadog (adog); nahand unlocks ydog (dog)
			sim.Spawn("yabrck", sim.Yuri, sim.Cell(4, 14));
			sim.Tick(2);
			var yuriTech = sim.Yuri.PlayerActor.Trait<TechTree>();
			Assert.That(CanBuild(yrRules, yuriTech, "dog"), Is.False, "Yuri with only yabrck must not build dog.");
			Assert.That(CanBuild(yrRules, yuriTech, "yadog"), Is.False, "Yuri with only yabrck must not build yadog.");
			Assert.That(CanBuild(yrRules, yuriTech, "ydog"), Is.False, "Yuri with only yabrck must not build ydog.");

			sim.Spawn("gapile", sim.Yuri, sim.Cell(8, 14));
			sim.Tick(2);
			Assert.That(CanBuild(yrRules, yuriTech, "yadog"), Is.True, "Yuri capturing Allied Barracks (gapile) must unlock yadog.");
			Assert.That(CanBuild(yrRules, yuriTech, "ydog"), Is.False, "Yuri with only gapile must not unlock Soviet ydog.");
			Assert.That(CanBuild(yrRules, yuriTech, "dog"), Is.False, "Yuri must use yadog/ydog rather than base dog.");

			sim.Spawn("nahand", sim.Yuri, sim.Cell(12, 14));
			sim.Tick(2);
			Assert.That(CanBuild(yrRules, yuriTech, "ydog"), Is.True, "Yuri capturing Soviet Barracks (nahand) must unlock ydog.");

			// Allies with gapile unlock dog (not yadog/ydog)
			sim.Spawn("gapile", sim.Allies, sim.Cell(4, 18));
			sim.Tick(2);
			var alliedTech = sim.Allies.PlayerActor.Trait<TechTree>();
			Assert.That(CanBuild(yrRules, alliedTech, "dog"), Is.True, "Allies with gapile must unlock dog.");
			Assert.That(CanBuild(yrRules, alliedTech, "yadog"), Is.False, "Allies must not see Yuri-only yadog.");
			Assert.That(CanBuild(yrRules, alliedTech, "ydog"), Is.False, "Allies must not see Yuri-only ydog.");

			// 4. IFVMode=0: Dog can enter an Allied IFV and leaves it in default HoverMissile mode
			var ifv = sim.Spawn("fv", sim.Allies, sim.Cell(14, 18));
			var passengerDog = sim.Spawn("dog", sim.Allies, sim.Cell(15, 18));
			DogSim.IssueOrder(new Order("EnterTransport", passengerDog, Target.FromActor(ifv), false));
			sim.Tick(30);
			var cargo = ifv.Trait<Cargo>();
			Assert.That(cargo.PassengerCount, Is.EqualTo(1), "Attack Dog (Size=1) must be able to enter an Allied IFV.");
			var ifvPrimary = ifv.TraitsImplementing<Armament>().Single(a => a.Info.InstanceName == "primary");
			Assert.That(ifvPrimary.IsTraitDisabled, Is.False, "Dog inside IFV (IFVMode=0) must keep default HoverMissile armament.");

			// 5. EdibleByLeap recovery: if Dog A cancels mid-windup, EdibleByLeap releases so Dog B can still leap-kill the target
			var targetEng = sim.Spawn("engineer", sim.Soviets, sim.Cell(14, 6));
			var dogA = sim.Spawn("dog", sim.Allies, sim.Cell(13, 6));
			DogSim.IssueOrder(new Order("Attack", dogA, Target.FromActor(targetEng), false));
			sim.Tick(3);
			Assert.That(targetEng.IsDead, Is.False, "Target survives while Dog A is still in FireUp wind-up.");

			// Pull Dog A away mid-windup so Leap cancels and releases EdibleByLeap
			DogSim.IssueOrder(new Order("Move", dogA, Target.FromCell(sim.World, sim.Cell(6, 6)), false));
			sim.Tick(5);

			var dogB = sim.Spawn("dog", sim.Allies, sim.Cell(15, 6));
			DogSim.IssueOrder(new Order("Attack", dogB, Target.FromActor(targetEng), false));
			sim.Tick(30);
			Assert.That(targetEng.IsDead, Is.True, "EdibleByLeap must release leaper after Leap ends so Dog B can kill the target.");
		}

		static bool CanBuild(Ruleset rules, TechTree techTree, string actorName)
		{
			var buildable = rules.Actors[actorName].TraitInfo<BuildableInfo>();
			return techTree.HasPrerequisites(buildable.Prerequisites);
		}

		sealed class DogSim : IDisposable
		{
			static readonly FieldInfo GameOrderManagerField =
				typeof(Game).GetField("OrderManager", BindingFlags.NonPublic | BindingFlags.Static);

			readonly OrderManager previousOrderManager;
			readonly OrderManager orderManager;

			public readonly World World;
			public readonly Player Neutral;
			public readonly Player Allies;
			public readonly Player Soviets;
			public readonly Player Yuri;

			public static string CreateMapTemplate(ModData modData, string tileset)
			{
				var dir = Path.Combine(Path.GetTempPath(), $"nura2-dog-sim-{modData.Manifest.Id}-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(dir);

				var ts = modData.DefaultTerrainInfo[tileset];
				var map = new Map(modData, ts, new Size(28, 28))
				{
					Title = "Dog Parity Sim",
					Author = "Test",
					Visibility = MapVisibility.Lobby,
					Bounds = new Rectangle(1, 1, 26, 26)
				};

				var clearTile = FindTileByTerrain(ts, "Clear");
				var waterTile = FindTileByTerrain(ts, "Water");
				for (var u = 0; u < 28; u++)
				{
					for (var v = 0; v < 28; v++)
					{
						var mpos = new MPos(u, v);
						map.Tiles[mpos] = u >= 20 ? waterTile : clearTile;
					}
				}

				map.PlayerDefinitions =
				[
					new MiniYamlNode("PlayerReference@Neutral", new MiniYaml("",
					[
						new MiniYamlNode("Name", "Neutral"),
						new MiniYamlNode("OwnsWorld", "True"),
						new MiniYamlNode("NonCombatant", "True"),
						new MiniYamlNode("Faction", "america")
					])),
					new MiniYamlNode("PlayerReference@Multi0", new MiniYaml("",
					[
						new MiniYamlNode("Name", "Multi0"),
						new MiniYamlNode("Playable", "True"),
						new MiniYamlNode("Faction", "america"),
						new MiniYamlNode("Enemies", "Multi1, Multi2")
					])),
					new MiniYamlNode("PlayerReference@Multi1", new MiniYaml("",
					[
						new MiniYamlNode("Name", "Multi1"),
						new MiniYamlNode("Playable", "True"),
						new MiniYamlNode("Faction", "russia"),
						new MiniYamlNode("Enemies", "Multi0, Multi2")
					])),
					new MiniYamlNode("PlayerReference@Multi2", new MiniYaml("",
					[
						new MiniYamlNode("Name", "Multi2"),
						new MiniYamlNode("Playable", "True"),
						new MiniYamlNode("Faction", modData.Manifest.Id == "yr" ? "yuri" : "russia"),
						new MiniYamlNode("Enemies", "Multi0, Multi1")
					]))
				];

				map.RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData));
				map.WeaponDefinitions = new MiniYaml("", BuildHeadlessWeapons(modData));
				var spawn0 = new MPos(4, 4).ToCPos(map);
				var spawn1 = new MPos(14, 4).ToCPos(map);
				var spawn2 = new MPos(4, 22).ToCPos(map);
				map.ActorDefinitions =
				[
					new MiniYamlNode("Actor0", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn0.X},{spawn0.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor1", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn1.X},{spawn1.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor2", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn2.X},{spawn2.Y}"), new MiniYamlNode("Owner", "Neutral")]))
				];
				map.Save(new Folder(dir));
				return dir;
			}

			static TerrainTile FindTileByTerrain(ITerrainInfo ts, string terrainName)
			{
				var typeIdx = ts.GetTerrainIndex(terrainName);
				if (ts is OpenRA.Mods.Common.Terrain.DefaultTerrain dt)
				{
					foreach (var kvp in dt.Templates)
					{
						for (byte i = 0; i < kvp.Value.TilesCount; i++)
						{
							if (kvp.Value[i] != null && kvp.Value[i].TerrainType == typeIdx)
								return new TerrainTile(kvp.Key, i);
						}
					}
				}

				throw new InvalidOperationException($"Could not locate a {terrainName} tile in tileset {ts.Id}.");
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
					"SmudgeLayer", "WeatherPaletteEffect", "CrateSpawner", "RA2SpawnStartingUnits", "ScreenShaker",
					"TintPostProcessEffect", "CloudSpawner", "SpawnMapActors", "MapBuildRadius"
				};
				var playerStripTypes = new HashSet<string>
				{
					"ProductionIconOverlayManager", "PlaceBeacon", "PlayerRadarTerrain", "ConquestVictoryConditions"
				};

				var headlessActorSet = new HashSet<string>
				{
					"world", "player", "mpspawn", "dog", "e1", "e2", "engineer", "spy", "tany", "yuripr",
					"brute", "dron", "sub", "gawall", "fv", "gapile", "nahand", "yabrck"
				};

				nodes.Add(new MiniYamlNode("^ExistsInWorld", new MiniYaml("", [new MiniYamlNode("-RenderDebugState", "")])));
				nodes.Add(new MiniYamlNode("^GainsExperience", new MiniYaml("",
				[
					new MiniYamlNode("GainsExperience", new MiniYaml("", [new MiniYamlNode("-LevelUpImage", "")]))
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
									or "Explodes" or "FireWarheadsOnDeath"
									or "Refinery" or "DockHost" or "FreeActor" or "RallyPoint"
									or "SpawnActorOnDeath" or "CashTrickler" or "GivesCashOnCapture"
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

				return overridesByWeapon
					.Select(kvp => new MiniYamlNode(kvp.Key, new MiniYaml("", kvp.Value.Values.ToList())))
					.ToList();
			}

			public DogSim(ModData modData, string mapTemplateDir)
			{
				Game.ModData = modData;
				var reloaded = new Map(modData, new Folder(mapTemplateDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Headless dog test map custom rules failed to load: {reloaded.InvalidCustomRulesException}");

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
			}

			public CPos Cell(int u, int v) => new MPos(u, v).ToCPos(World.Map);

			public Actor Spawn(string actorType, Player owner, CPos cell)
			{
				var actor = World.CreateActor(actorType,
				[
					new OwnerInit(owner),
					new FactionInit(owner.Faction.InternalName),
					new LocationInit(cell),
					new FacingInit(WAngle.Zero)
				]);
				Tick(1);
				return actor;
			}

			public static void IssueOrder(Order order)
			{
				if (order.Subject != null && !order.Subject.IsDead && !order.Subject.Disposed)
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
	}

	static class DogTestActorExtensions
	{
		static readonly FieldInfo ConditionCacheField =
			typeof(Actor).GetField("readOnlyConditionCache", BindingFlags.NonPublic | BindingFlags.Instance);

		public static HashSet<string> GetConditionsForTest(this Actor actor)
		{
			var result = new HashSet<string>();
			if (ConditionCacheField?.GetValue(actor) is IReadOnlyDictionary<string, int> cache)
			{
				foreach (var kvp in cache)
				{
					if (kvp.Value > 0)
						result.Add(kvp.Key);
				}
			}

			return result;
		}
	}
}
