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
using OpenRA.Mods.Common.Projectiles;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.Common.Traits.Sound;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Activities;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.RA2.Traits.Render;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2AndYRHeroCommandoParityTest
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
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-hero-commando-parity-test-" + Guid.NewGuid().ToString("N"));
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
			ra2MapTemplateDir = HeroSim.CreateMapTemplate(ra2ModData, "TEMPERATE");
			Game.ModData = yrModData;
			yrMapTemplateDir = HeroSim.CreateMapTemplate(yrModData, "DESERT");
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

			TryDeleteDirectory(ra2MapTemplateDir);
			TryDeleteDirectory(yrMapTemplateDir);
			TryDeleteDirectory(tempSupportDir);
		}

		[TestCase(TestName = "Hero Rules (RA2 & YR): SEAL, Tanya, and Boris stats, C4, voices, cursors, sequences, IFV CRMP5, and MiG wiring")]
		public void HeroCommandoRetailRulesAndWiringParity()
		{
			// 1. Navy SEAL (ghost): RA2 & YR stats, Parachutable, C4 plant sound + C4Death, Sapper voice + !in-open-topped
			var ra2Ghost = ra2Rules.Actors["ghost"];
			var yrGhost = yrRules.Actors["ghost"];
			Assert.That(ra2Ghost.TraitInfo<HealthInfo>().HP, Is.EqualTo(125));
			Assert.That(ra2Ghost.TraitInfo<ArmorInfo>().Type, Is.EqualTo("Flak"));
			Assert.That(ra2Ghost.TraitInfo<MobileInfo>().Speed, Is.EqualTo(75));
			Assert.That(ra2Ghost.TraitInfo<MobileInfo>().Locomotor, Is.EqualTo("swimsuit"));
			Assert.That(ra2Ghost.TraitInfoOrDefault<ParachutableInfo>(), Is.Not.Null, "SEAL must be Parachutable.");
			Assert.That(ra2Ghost.TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("~disabled"));
			Assert.That(yrGhost.TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("radar").And.Contain("~gapile"));

			var ra2GhostDemo = ra2Ghost.TraitInfo<DemolitionInfo>();
			Assert.That(ra2GhostDemo.Voice, Is.EqualTo("SpecialAttack"));
			Assert.That(ra2GhostDemo.PlantSounds, Does.Contain("icraatta.wav"));
			Assert.That(ra2GhostDemo.DamageTypes.Contains("C4Death"), Is.True);

			var ra2GhostSapper = ra2Ghost.TraitInfos<ArmamentInfo>().First(a => a.Name == "sapper");
			Assert.That(ra2GhostSapper.Voice, Is.EqualTo("SpecialAttack"));
			Assert.That(ra2GhostSapper.Cursor, Is.EqualTo("c4"));
			var yrGhostSapper = yrGhost.TraitInfos<ArmamentInfo>().First(a => a.Name == "sapper");
			Assert.That(yrGhostSapper.RequiresCondition?.ToString(), Does.Contain("!in-open-topped"));

			// 2. Tanya (tany): RA2 vs YR parity, Parachutable, C4 plant sound + C4Death, YR SelfHealing=20/83/100%, TanyaVehicleC4 ROF=100
			var ra2Tany = ra2Rules.Actors["tany"];
			var yrTany = yrRules.Actors["tany"];
			Assert.That(ra2Tany.TraitInfo<HealthInfo>().HP, Is.EqualTo(125));
			Assert.That(ra2Tany.TraitInfo<MobileInfo>().Speed, Is.EqualTo(75));
			Assert.That(ra2Tany.TraitInfo<ValuedInfo>().Cost, Is.EqualTo(1000));
			Assert.That(ra2Tany.TraitInfo<BuildableInfo>().BuildLimit, Is.EqualTo(0));
			Assert.That(ra2Tany.TraitInfoOrDefault<ParachutableInfo>(), Is.Not.Null, "Tanya must be Parachutable.");
			Assert.That(ra2Tany.TraitInfoOrDefault<MindControllableInfo>(), Is.Not.Null);

			var ra2TanyDemo = ra2Tany.TraitInfo<DemolitionInfo>();
			Assert.That(ra2TanyDemo.Voice, Is.EqualTo("Attack"));
			Assert.That(ra2TanyDemo.PlantSounds, Does.Contain("icraatta.wav"));
			Assert.That(ra2TanyDemo.DamageTypes.Contains("C4Death"), Is.True);

			Assert.That(yrTany.TraitInfo<HealthInfo>().HP, Is.EqualTo(200));
			Assert.That(yrTany.TraitInfo<MobileInfo>().Speed, Is.EqualTo(90));
			Assert.That(yrTany.TraitInfo<ValuedInfo>().Cost, Is.EqualTo(1500));
			Assert.That(yrTany.TraitInfo<BuildableInfo>().BuildLimit, Is.EqualTo(1));
			Assert.That(yrTany.TraitInfoOrDefault<MindControllableInfo>(), Is.Null);
			Assert.That(yrTany.TraitInfoOrDefault<BerserkableInfo>(), Is.Null);
			Assert.That(yrTany.TraitInfos<CrushableInfo>().Any(c => c.CrushClasses.Contains("heavyinfantry")), Is.True);

			var yrTanyHeal = yrTany.TraitInfos<ChangesHealthInfo>().First(c => c.InstanceName == "SELFHEAL");
			Assert.That(yrTanyHeal.Step, Is.EqualTo(20));
			Assert.That(yrTanyHeal.Delay, Is.EqualTo(83));
			Assert.That(yrTanyHeal.StartIfBelow, Is.EqualTo(100));

			var yrTanyVehC4Arm = yrTany.TraitInfos<ArmamentInfo>().First(a => a.Weapon == "TanyaVehicleC4");
			Assert.That(yrTanyVehC4Arm.Cursor, Is.EqualTo("c4"));
			Assert.That(yrTanyVehC4Arm.Voice, Is.EqualTo("Attack"));
			Assert.That(yrTanyVehC4Arm.RequiresCondition?.ToString(), Does.Contain("!in-open-topped"));
			var yrTanyVehC4 = yrRules.Weapons["tanyavehiclec4"];
			Assert.That(yrTanyVehC4.ReloadDelay, Is.EqualTo(100));
			Assert.That(yrTanyVehC4.TargetActorCenter, Is.True, "TanyaVehicleC4 must set TargetActorCenter so InstantHit delivers direct TargetDamage.");
			Assert.That(yrTanyVehC4.InvalidTargets.Contains("Organic"), Is.True);
			var yrTanyVehC4Dam = yrTanyVehC4.Warheads.OfType<TargetDamageWarhead>().FirstOrDefault();
			Assert.That(yrTanyVehC4Dam, Is.Not.Null, "TanyaVehicleC4 must use TargetDamage so moving/hovering vehicles are hit reliably without splash.");
			Assert.That(yrTanyVehC4Dam.Damage, Is.EqualTo(2500));
			Assert.That(yrTanyVehC4Dam.Versus["Light"], Is.EqualTo(100));
			Assert.That(yrTanyVehC4Dam.Versus["Medium"], Is.EqualTo(100));
			Assert.That(yrTanyVehC4Dam.Versus["Heavy"], Is.EqualTo(100));
			Assert.That(yrTanyVehC4Dam.Versus["Drone"], Is.EqualTo(100));
			Assert.That(yrTanyVehC4Dam.Versus["None"], Is.EqualTo(0));

			// Sapper anti-ship weapon, submerged sub ShipC4 targetability, and ShipC4 auto-targeting
			var ra2Sapper = ra2Rules.Weapons["sapper"];
			Assert.That(ra2Sapper.TargetActorCenter, Is.True, "Sapper must set TargetActorCenter so InstantHit delivers TargetDamage to ships.");
			Assert.That(ra2Sapper.Warheads.OfType<TargetDamageWarhead>().First().Damage, Is.EqualTo(2500));
			Assert.That(ra2Sapper.Warheads.OfType<CreateEffectWarhead>().First().ValidTargets.Contains("Underwater"), Is.True);
			Assert.That(ra2Rules.Actors["sub"].TraitInfos<TargetableInfo>()
				.Any(t => t.TargetTypes.Contains("Underwater") && t.TargetTypes.Contains("ShipC4")), Is.True,
				"Detected submerged Typhoon Sub must remain C4-targetable (ShipC4).");
			Assert.That(yrRules.Actors["bsub"].TraitInfos<TargetableInfo>()
				.Any(t => t.TargetTypes.Contains("Underwater") && t.TargetTypes.Contains("ShipC4")), Is.True,
				"Detected submerged Boomer Sub must remain C4-targetable (ShipC4).");
			foreach (var actorName in new[] { "ghost", "tany", "ccomand" })
				Assert.That(ra2Rules.Actors[actorName].TraitInfos<AutoTargetPriorityInfo>().Any(p => p.ValidTargets.Contains("ShipC4")), Is.True,
					$"{actorName} must auto-target ShipC4 targets.");
			Assert.That(ra2Rules.Actors["ptroop"].TraitInfos<AutoTargetPriorityInfo>().Any(p => p.ValidTargets.Contains("ShipC4")), Is.False,
				"Yuri Clone (ptroop) must not inherit ShipC4 auto-targeting.");

			// 3. IFV CRMP5 (SEAL / Tanya / Boris / Chrono Commando): retail SealAttack sound + 100% vs Drone + RA2 vs YR cadence
			var ra2CrMp5 = ra2Rules.Weapons["crmp5"];
			Assert.That(ra2CrMp5.Report, Does.Contain("iseaatta.wav").And.Contain("iseaattb.wav"));
			Assert.That(ra2CrMp5.ReloadDelay, Is.EqualTo(20));
			Assert.That(ra2CrMp5.Range, Is.EqualTo(WDist.FromCells(6)));
			var ra2CrMp5Dam = ra2CrMp5.Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(ra2CrMp5Dam.Versus["None"], Is.EqualTo(100));
			Assert.That(ra2CrMp5Dam.Versus["Drone"], Is.EqualTo(100));
			Assert.That(ra2CrMp5Dam.Versus["Light"], Is.EqualTo(2));

			var yrCrMp5 = yrRules.Weapons["crmp5"];
			Assert.That(yrCrMp5.ReloadDelay, Is.EqualTo(10));
			Assert.That(yrCrMp5.Range, Is.EqualTo(WDist.FromCells(7)));

			// 4. Boris & BPLN MiG: retail stats, SelfHealing=20/83/100%, AirstrikeController, airstrike cursor, Action voice, flare pose, tint, non-trainable MiG
			var boris = yrRules.Actors["boris"];
			Assert.That(boris.TraitInfo<HealthInfo>().HP, Is.EqualTo(200));
			Assert.That(boris.TraitInfo<MobileInfo>().Speed, Is.EqualTo(75));
			Assert.That(boris.TraitInfo<RevealsShroudInfo>().Range, Is.EqualTo(WDist.FromCells(9)));
			Assert.That(boris.TraitInfo<ValuedInfo>().Cost, Is.EqualTo(1500));
			Assert.That(boris.TraitInfo<BuildableInfo>().BuildLimit, Is.EqualTo(1));
			Assert.That(boris.TraitInfoOrDefault<TakeCoverInfo>(), Is.Null);
			Assert.That(boris.TraitInfoOrDefault<MindControllableInfo>(), Is.Null);
			Assert.That(boris.TraitInfoOrDefault<BerserkableInfo>(), Is.Null);

			var borisHeal = boris.TraitInfos<ChangesHealthInfo>().First(c => c.InstanceName == "SELFHEAL");
			Assert.That(borisHeal.Step, Is.EqualTo(20));
			Assert.That(borisHeal.Delay, Is.EqualTo(83));
			Assert.That(borisHeal.StartIfBelow, Is.EqualTo(100));

			var airstrike = boris.TraitInfoOrDefault<AirstrikeControllerInfo>();
			Assert.That(airstrike, Is.Not.Null);
			Assert.That(airstrike.SquadSize, Is.EqualTo(2));
			Assert.That(airstrike.EliteSquadSize, Is.EqualTo(4));
			Assert.That(airstrike.RechargeDelay, Is.EqualTo(100));
			Assert.That(airstrike.EliteRechargeDelay, Is.EqualTo(50));
			Assert.That(airstrike.LaunchSounds, Does.Contain("vmigmoa.wav").And.Contain("vmigmob.wav"));
			Assert.That(airstrike.AttackVoiceSounds, Does.Contain("vmigata.wav").And.Contain("vmigatb.wav"));
			Assert.That(airstrike.AbortSounds, Does.Contain("vmigdib.wav"));
			Assert.That(airstrike.RequiresCondition?.ToString(), Does.Contain("!in-open-topped"));

			foreach (var flareName in new[] { "BorisFlare", "BorisFlareE" })
			{
				var flareArm = boris.TraitInfos<ArmamentInfo>().First(a => a.Weapon == flareName);
				Assert.That(flareArm.Cursor, Is.EqualTo("airstrike"), $"{flareName} must use retail airstrike cursor.");
				Assert.That(flareArm.OutsideRangeCursor, Is.EqualTo("airstrike"));
				Assert.That(flareArm.Voice, Is.EqualTo("Action"), $"{flareName} must play BorisAirstrikeVoice (Action).");
			}

			Assert.That(yrRules.Weapons["borisflare"].Report, Does.Contain("gflare.wav"));
			Assert.That(((LaserZapInfo)yrRules.Weapons["borisflare"].Projectile).UsePlayerColor, Is.True);
			Assert.That(boris.TraitInfos<WithSpriteBodyInfo>().Any(s => s.InstanceName == "FLARE" && s.Sequence == "flare"), Is.True);

			var yrPower = yrRules.Actors["gapowr"];
			Assert.That(yrPower.TraitInfos<ExternalConditionInfo>().Any(e => e.Condition == "airstrike-target"), Is.True);
			Assert.That(yrPower.TraitInfoOrDefault<WithAirstrikeTargetTintInfo>(), Is.Not.Null);

			var bpln = yrRules.Actors["bpln"];
			Assert.That(bpln.TraitInfo<GainsExperienceInfo>().Conditions.Count, Is.EqualTo(0), "BPLN must be Trainable=no while still forwarding XP.");
			Assert.That(bpln.TraitInfoOrDefault<AirstrikeExperienceForwarderInfo>(), Is.Not.Null);
			Assert.That(bpln.TraitInfos<AmbientSoundInfo>().First().SoundFiles, Does.Contain("vblelo1a.wav").And.Contain("vblelo3.wav"));

			// 5. Retail voices & sequences YAML checks
			var ra2SealVoice = ra2Rules.Voices["sealvoice"];
			Assert.That(ra2SealVoice.Voices["SpecialAttack"], Does.Contain("iseaexa").And.Contain("iseaexb").And.Contain("iseaexc"));
			var yrSealVoice = yrRules.Voices["sealvoice"];
			Assert.That(yrSealVoice.Voices["Select"], Does.Contain("iseaexc").And.Not.Contain("iseasec"));
			Assert.That(yrSealVoice.Voices["SpecialAttack"], Does.Contain("iseaexa").And.Contain("iseaexb").And.Not.Contain("iseaexc"));
			var yrTanyaVoice = yrRules.Voices["tanyaprimevoice"];
			Assert.That(yrTanyaVoice.Voices["PsyResist"], Does.Contain("itaprea").And.Contain("itapree"));

			var ra2SeqPath = Path.Combine(engineDir, "mods", "ra2", "sequences", "allied-infantry.yaml");
			var ra2SeqText = File.ReadAllText(ra2SeqPath);
			Assert.That(ra2SeqText, Does.Contain("Start: 514\n\t\tLength: 15").Or.Contain("Start: 514\r\n\t\tLength: 15"));
			Assert.That(ra2SeqText, Does.Contain("Start: 529\n\t\tLength: 15").Or.Contain("Start: 529\r\n\t\tLength: 15"));
			Assert.That(ra2SeqText, Does.Contain("Start: 322\n\t\tLength: 20").Or.Contain("Start: 322\r\n\t\tLength: 20"));
		}

		[TestCase(TestName = "Sim (RA2 & YR): SEAL/Tanya C4, ship Sapper, YR vehicle C4, self-heal, Hero IFV vs Drone, Battle Fortress OpenTransportWeapon=0")]
		public void Sim_SealAndTanyaCombatAndAbilitiesParity()
		{
			// Part 1: Classic RA2 SEAL C4 demolition + Sapper ship C4 + Hero IFV vs Terror Drone
			using (var sim = new HeroSim(ra2ModData, ra2MapTemplateDir))
			{
				var seal = sim.Spawn("ghost", sim.Allies, sim.Cell(10, 10));
				var sovietPower = sim.Spawn("napowr", sim.Soviets, sim.Cell(13, 10));

				var c4Order = new Order("C4", seal, Target.FromActor(sovietPower), false);
				Assert.That(seal.TraitsImplementing<IOrderVoice>().Select(v => v.VoicePhraseForOrder(seal, c4Order)).FirstOrDefault(p => p != null),
					Is.EqualTo("SpecialAttack"));
				HeroSim.ResolveOrder(c4Order);

				sim.TickUntil(() => sovietPower.IsDead, 250);
				Assert.That(sovietPower.IsDead, Is.True, "SEAL must demolish enemy building with C4.");
				Assert.That(seal.IsDead, Is.False, "SEAL must survive C4 demolition.");
				Assert.That(seal.Trait<GainsExperience>().Experience, Is.GreaterThan(0), "SEAL must earn XP from C4 building kill.");

				// SEAL Sapper order voice on ship = SpecialAttack
				var enemyShip = sim.Spawn("dest", sim.Soviets, sim.Cell(18, 10));
				var sapperOrder = new Order("Attack", seal, Target.FromActor(enemyShip), false);
				Assert.That(seal.TraitsImplementing<IOrderVoice>().Select(v => v.VoicePhraseForOrder(seal, sapperOrder)).FirstOrDefault(p => p != null),
					Is.EqualTo("SpecialAttack"));

				// Hero IFV with SEAL inside fires CRMP5 and kills Terror Drone at 100% versus
				var ifv = sim.Spawn("fv", sim.Allies, sim.Cell(8, 16));
				var sealPassenger = sim.Spawn("ghost", sim.Allies, sim.Cell(7, 16));
				ifv.Trait<Cargo>().Load(ifv, sealPassenger);
				sim.Tick(2);
				var drone = sim.Spawn("dron", sim.Soviets, sim.Cell(11, 16));
				HeroSim.ResolveOrder(new Order("Attack", ifv, Target.FromActor(drone), false));
				sim.TickUntil(() => drone.IsDead, 120);
				Assert.That(drone.IsDead, Is.True, "Hero IFV (CRMP5) must destroy Terror Drone at 100% HollowPoint3 versus.");
			}

			// Part 2: YR Tanya Vehicle C4, Tanya & Boris full 100% self-healing, Battle Fortress OpenTransportWeapon=0
			using (var sim = new HeroSim(yrModData, yrMapTemplateDir))
			{
				var tanya = sim.Spawn("tany", sim.Allies, sim.Cell(10, 10));
				var tank = sim.Spawn("htnk", sim.Soviets, sim.Cell(11, 10));
				HeroSim.ResolveOrder(new Order("Attack", tanya, Target.FromActor(tank), false));
				sim.TickUntil(() => tank.IsDead, 80);
				Assert.That(tank.IsDead, Is.True, "YR Tanya must destroy enemy tank with C4.");

				// Self-healing above 50% HP up to 100% for both Tanya and Boris
				var boris = sim.Spawn("boris", sim.Soviets, sim.Cell(20, 10));
				tanya.InflictDamage(tanya, new Damage(70)); // 130/200 (65% > 50%)
				boris.InflictDamage(boris, new Damage(70)); // 130/200 (65% > 50%)
				Assert.That(tanya.Trait<IHealth>().HP, Is.EqualTo(130));
				Assert.That(boris.Trait<IHealth>().HP, Is.EqualTo(130));

				sim.Tick(520); // 125 damage cooldown + 4 * 83 heal ticks = 457 ticks
				Assert.That(tanya.Trait<IHealth>().HP, Is.EqualTo(200), "YR Tanya SelfHealing must restore full 100% HP.");
				Assert.That(boris.Trait<IHealth>().HP, Is.EqualTo(200), "YR Boris SelfHealing must restore full 100% HP.");

				// Battle Fortress OpenTransportWeapon=0: loaded SEAL/Tanya/Boris only fire primary weapons (never C4/Flare)
				var bfrt = sim.Spawn("bfrt", sim.Allies, sim.Cell(8, 18));
				var bfrtSeal = sim.Spawn("ghost", sim.Allies, sim.Cell(7, 18));
				var bfrtTanya = sim.Spawn("tany", sim.Allies, sim.Cell(7, 19));
				var bfrtBoris = sim.Spawn("boris", sim.Allies, sim.Cell(8, 19));
				bfrt.Trait<Cargo>().Load(bfrt, bfrtSeal);
				bfrt.Trait<Cargo>().Load(bfrt, bfrtTanya);
				bfrt.Trait<Cargo>().Load(bfrt, bfrtBoris);
				sim.Tick(2);

				Assert.That(bfrtTanya.TraitsImplementing<Armament>().First(a => a.Info.Weapon == "TanyaVehicleC4").IsTraitDisabled, Is.True);
				Assert.That(bfrtTanya.TraitsImplementing<Armament>().First(a => a.Info.Name == "sapper").IsTraitDisabled, Is.True);
				Assert.That(bfrtSeal.TraitsImplementing<Armament>().First(a => a.Info.Name == "sapper").IsTraitDisabled, Is.True);
				Assert.That(bfrtBoris.TraitsImplementing<Armament>().First(a => a.Info.Weapon == "BorisFlare").IsTraitDisabled, Is.True);
				Assert.That(bfrtBoris.Trait<AirstrikeController>().IsTraitDisabled, Is.True);
			}
		}

		[TestCase(TestName = "Sim (RA2 & YR): C4 vs units — ships, moving targets, submerged subs, amphibious/hover, Organic, Iron Curtain, auto-target")]
		public void Sim_C4VersusUnitsComprehensiveParity()
		{
			// Part 1: Classic RA2 — SEAL & Tanya vs ships (stationary, moving, detected submerged sub, auto-target, Iron Curtain, Organic/land exclusions)
			using (var sim = new HeroSim(ra2ModData, ra2MapTemplateDir))
			{
				// SEAL swims in water and destroys stationary enemy Destroyer + earns XP
				var seal = sim.Spawn("ghost", sim.Allies, sim.Cell(8, 24));
				var enemyDest = sim.Spawn("dest", sim.Soviets, sim.Cell(10, 24));
				HeroSim.ResolveOrder(new Order("Attack", seal, Target.FromActor(enemyDest), false));
				sim.TickUntil(() => enemyDest.IsDead, 120);
				Assert.That(enemyDest.IsDead, Is.True, "RA2 SEAL Sapper C4 must actually destroy enemy Destroyer.");
				Assert.That(seal.Trait<GainsExperience>().Experience, Is.GreaterThan(0), "SEAL must earn XP from ship C4 kill.");

				// SEAL chases and destroys moving enemy Amphibious Transport on water
				var movingLcrf = sim.Spawn("lcrf", sim.Soviets, sim.Cell(11, 25));
				sim.Tick(105); // Allow Sapper 100-tick reload
				HeroSim.ResolveOrder(new Order("Move", movingLcrf, Target.FromCell(sim.World, sim.Cell(14, 25)), false));
				HeroSim.ResolveOrder(new Order("Attack", seal, Target.FromActor(movingLcrf), false));
				sim.TickUntil(() => movingLcrf.IsDead, 160);
				Assert.That(movingLcrf.IsDead, Is.True, "RA2 SEAL Sapper C4 must destroy moving amphibious transport on water.");

				// SEAL destroys detected submerged Typhoon Sub
				var spotterDest = sim.Spawn("dest", sim.Allies, sim.Cell(20, 23));
				var sub = sim.Spawn("sub", sim.Soviets, sim.Cell(20, 25));
				sim.Tick(40); // Let sub cloak underwater
				Assert.That(sub.Trait<Cloak>().Cloaked, Is.True, "Typhoon Sub should submerge when idle.");
				Assert.That(sub.CanBeViewedByPlayer(sim.Allies), Is.True, "Allied Destroyer must detect submerged Typhoon Sub.");
				var sealSub = sim.Spawn("ghost", sim.Allies, sim.Cell(19, 25));
				HeroSim.ResolveOrder(new Order("Attack", sealSub, Target.FromActor(sub), false));
				sim.TickUntil(() => sub.IsDead, 100);
				Assert.That(sub.IsDead, Is.True, "SEAL must C4 and destroy a detected submerged Typhoon Sub.");
				Assert.That(spotterDest.IsDead, Is.False);

				// RA2 Tanya swims to destroy Dreadnought, cannot C4 land tank, and Organic (Giant Squid / Dolphin) cannot be C4'd
				var ra2Tanya = sim.Spawn("tany", sim.Allies, sim.Cell(14, 27));
				var enemyDred = sim.Spawn("dred", sim.Soviets, sim.Cell(15, 27));
				HeroSim.ResolveOrder(new Order("Attack", ra2Tanya, Target.FromActor(enemyDred), false));
				sim.TickUntil(() => enemyDred.IsDead, 100);
				Assert.That(enemyDred.IsDead, Is.True, "RA2 Tanya Sapper C4 must destroy enemy Dreadnought.");

				var landTank = sim.Spawn("htnk", sim.Soviets, sim.Cell(10, 12));
				Assert.That(ra2Tanya.Trait<AttackBase>().HasValidArmamentForTarget(Target.FromActor(landTank), false, false), Is.False,
					"Classic RA2 Tanya must NOT C4 land vehicles.");
				Assert.That(seal.Trait<AttackBase>().HasValidArmamentForTarget(Target.FromActor(landTank), false, false), Is.False,
					"RA2 SEAL must NOT C4 land vehicles.");

				var enemySquid = sim.Spawn("sqd", sim.Soviets, sim.Cell(24, 26));
				var enemyDolphin = sim.Spawn("dlph", sim.Soviets, sim.Cell(25, 26));
				Assert.That(seal.Trait<AttackBase>().HasValidArmamentForTarget(Target.FromActor(enemySquid), false, false), Is.False,
					"Sapper must exclude Organic Giant Squid.");
				Assert.That(seal.Trait<AttackBase>().HasValidArmamentForTarget(Target.FromActor(enemyDolphin), false, false), Is.False,
					"Sapper must exclude Organic Dolphin.");

				// Iron Curtain blocks Sapper damage
				var icShip = sim.Spawn("dest", sim.Soviets, sim.Cell(6, 26));
				icShip.TraitsImplementing<ExternalCondition>()
					.First(c => c.Info.Condition == "invulnerability")
					.GrantCondition(icShip, icShip, 200);
				var sealIc = sim.Spawn("ghost", sim.Allies, sim.Cell(5, 26));
				HeroSim.ResolveOrder(new Order("Attack", sealIc, Target.FromActor(icShip), false));
				sim.Tick(40);
				Assert.That(icShip.IsDead, Is.False, "Iron Curtained ship must survive Sapper C4.");
				Assert.That(icShip.Trait<IHealth>().HP, Is.EqualTo(icShip.Trait<IHealth>().MaxHP));

				// Auto-target ShipC4: idle SEAL in AttackAnything stance automatically C4s nearby enemy ship
				var autoSeal = sim.Spawn("ghost", sim.Allies, sim.Cell(25, 23));
				autoSeal.Trait<AutoTarget>().SetStance(autoSeal, UnitStance.AttackAnything);
				var autoDest = sim.Spawn("dest", sim.Soviets, sim.Cell(27, 23));
				sim.TickUntil(() => autoDest.IsDead, 150);
				Assert.That(autoDest.IsDead, Is.True, "SEAL in AttackAnything stance must auto-target and C4 nearby enemy ships.");
			}

			// Part 2: Yuri's Revenge — Tanya vs stationary & moving vehicles, zero friendly splash, hover/amphibious/drone/bfrt, submerged Boomer, Iron Curtain, auto-target priority
			using (var sim = new HeroSim(yrModData, yrMapTemplateDir))
			{
				// Moving Apocalypse Tank C4 + zero splash to adjacent allied tank
				var tanya = sim.Spawn("tany", sim.Allies, sim.Cell(8, 10));
				var movingApoc = sim.Spawn("apoc", sim.Soviets, sim.Cell(9, 10));
				var friendlyTank = sim.Spawn("htnk", sim.Allies, sim.Cell(9, 11));
				HeroSim.ResolveOrder(new Order("Move", movingApoc, Target.FromCell(sim.World, sim.Cell(13, 10)), false));
				HeroSim.ResolveOrder(new Order("Attack", tanya, Target.FromActor(movingApoc), false));
				sim.TickUntil(() => movingApoc.IsDead, 140);
				Assert.That(movingApoc.IsDead, Is.True, "YR Tanya must C4 and destroy a moving enemy Apocalypse Tank.");
				Assert.That(tanya.Trait<GainsExperience>().Experience, Is.GreaterThan(0), "YR Tanya must earn XP from vehicle C4 kill.");
				Assert.That(friendlyTank.Trait<IHealth>().HP, Is.EqualTo(friendlyTank.Trait<IHealth>().MaxHP),
					"TargetDamage vehicle C4 must not splash damage onto adjacent friendly vehicles.");

				// Hovering Robot Tank over water (with online Robot Control Center so it stays afloat) + Amphibious Transport on land + Terror Drone + Battle Fortress
				var sovietPower = sim.Spawn("gapowr", sim.Soviets, sim.Cell(4, 6));
				var sovietRoboCenter = sim.Spawn("garobo", sim.Soviets, sim.Cell(6, 6));
				Assert.That(sovietPower.IsDead, Is.False);
				Assert.That(sovietRoboCenter.IsDead, Is.False);
				var tanyaRobo = sim.Spawn("tany", sim.Allies, sim.Cell(8, 24));
				var enemyRobo = sim.Spawn("robo", sim.Soviets, sim.Cell(9, 24));
				sim.Tick(2);
				Assert.That(enemyRobo.IsDead, Is.False, "Online Robot Tank must hover over water without sinking.");
				HeroSim.ResolveOrder(new Order("Attack", tanyaRobo, Target.FromActor(enemyRobo), false));
				sim.TickUntil(() => enemyRobo.IsDead, 80);
				Assert.That(enemyRobo.IsDead, Is.True, "YR Tanya must C4 and destroy a hovering Robot Tank on water.");

				var tanyaLandLcrf = sim.Spawn("tany", sim.Allies, sim.Cell(14, 10));
				var landLcrf = sim.Spawn("lcrf", sim.Soviets, sim.Cell(15, 10));
				HeroSim.ResolveOrder(new Order("Attack", tanyaLandLcrf, Target.FromActor(landLcrf), false));
				sim.TickUntil(() => landLcrf.IsDead, 80);
				Assert.That(landLcrf.IsDead, Is.True, "YR Tanya must C4 and destroy an Amphibious Transport on land.");

				var tanyaDrone = sim.Spawn("tany", sim.Allies, sim.Cell(18, 10));
				var enemyDrone = sim.Spawn("dron", sim.Soviets, sim.Cell(19, 10));
				HeroSim.ResolveOrder(new Order("Attack", tanyaDrone, Target.FromActor(enemyDrone), false));
				sim.TickUntil(() => enemyDrone.IsDead, 80);
				Assert.That(enemyDrone.IsDead, Is.True, "YR Tanya must C4 and destroy a Terror Drone (Mechanical 100% vs Drone).");

				var tanyaBfrt = sim.Spawn("tany", sim.Allies, sim.Cell(22, 10));
				var enemyBfrt = sim.Spawn("bfrt", sim.Soviets, sim.Cell(23, 10));
				HeroSim.ResolveOrder(new Order("Attack", tanyaBfrt, Target.FromActor(enemyBfrt), false));
				sim.TickUntil(() => enemyBfrt.IsDead, 80);
				Assert.That(enemyBfrt.IsDead, Is.True, "YR Tanya must C4 and destroy a Battle Fortress.");

				// Detected submerged Yuri Boomer Sub C4
				var spotterDest = sim.Spawn("dest", sim.Allies, sim.Cell(16, 23));
				var boomer = sim.Spawn("bsub", sim.Yuri, sim.Cell(16, 25));
				sim.Tick(40);
				Assert.That(boomer.Trait<Cloak>().Cloaked, Is.True, "Boomer Sub should submerge when idle.");
				Assert.That(boomer.CanBeViewedByPlayer(sim.Allies), Is.True, "Allied Destroyer must detect submerged Boomer Sub.");
				var tanyaBoomer = sim.Spawn("tany", sim.Allies, sim.Cell(15, 25));
				HeroSim.ResolveOrder(new Order("Attack", tanyaBoomer, Target.FromActor(boomer), false));
				sim.TickUntil(() => boomer.IsDead, 100);
				Assert.That(boomer.IsDead, Is.True, "YR Tanya must C4 and destroy a detected submerged Boomer Sub.");
				Assert.That(spotterDest.IsDead, Is.False);

				// YR SEAL destroys enemy ship with Sapper and cannot C4 land vehicles
				var yrSeal = sim.Spawn("ghost", sim.Allies, sim.Cell(22, 24));
				var yrDest = sim.Spawn("dest", sim.Soviets, sim.Cell(23, 24));
				HeroSim.ResolveOrder(new Order("Attack", yrSeal, Target.FromActor(yrDest), false));
				sim.TickUntil(() => yrDest.IsDead, 80);
				Assert.That(yrDest.IsDead, Is.True, "YR SEAL Sapper C4 must destroy enemy Destroyer.");

				var yrLandTank = sim.Spawn("htnk", sim.Soviets, sim.Cell(6, 15));
				Assert.That(yrSeal.Trait<AttackBase>().HasValidArmamentForTarget(Target.FromActor(yrLandTank), false, false), Is.False,
					"YR SEAL must NOT C4 land vehicles.");

				// Iron Curtain blocks YR TanyaVehicleC4
				var icTank = sim.Spawn("htnk", sim.Soviets, sim.Cell(10, 15));
				icTank.TraitsImplementing<ExternalCondition>()
					.First(c => c.Info.Condition == "invulnerability")
					.GrantCondition(icTank, icTank, 200);
				var tanyaIc = sim.Spawn("tany", sim.Allies, sim.Cell(9, 15));
				HeroSim.ResolveOrder(new Order("Attack", tanyaIc, Target.FromActor(icTank), false));
				sim.Tick(40);
				Assert.That(icTank.IsDead, Is.False, "Iron Curtained vehicle must survive TanyaVehicleC4.");
				Assert.That(icTank.Trait<IHealth>().HP, Is.EqualTo(icTank.Trait<IHealth>().MaxHP));

				// Auto-target priority: YR Tanya prioritizes infantry (Priority 2) over vehicles (Priority 1), then C4s the vehicle
				var autoTanya = sim.Spawn("tany", sim.Allies, sim.Cell(18, 15));
				autoTanya.Trait<AutoTarget>().SetStance(autoTanya, UnitStance.AttackAnything);
				var autoInf = sim.Spawn("e2", sim.Soviets, sim.Cell(20, 15));
				var autoVeh = sim.Spawn("htnk", sim.Soviets, sim.Cell(19, 15));
				sim.TickUntil(() => autoInf.IsDead, 40);
				Assert.That(autoInf.IsDead, Is.True, "YR Tanya must engage enemy infantry first (higher priority).");
				sim.TickUntil(() => autoVeh.IsDead, 120);
				Assert.That(autoVeh.IsDead, Is.True, "YR Tanya must then auto-target and C4 the adjacent enemy tank.");
			}
		}

		[TestCase(TestName = "Sim (YR): Boris airstrike single-flight, laser lock, target tint, MiG strike, XP forward, non-trainable MiG, Elite 4-MiG")]
		public void Sim_BorisAirstrikeLifecycleAndEliteParity()
		{
			using var sim = new HeroSim(yrModData, yrMapTemplateDir);

			var boris = sim.Spawn("boris", sim.Soviets, sim.Cell(8, 12));
			var targetBld = sim.Spawn("gapowr", sim.Allies, sim.Cell(14, 12));
			var controller = boris.Trait<AirstrikeController>();

			// Order voice for attacking a building with Boris must be Action (BorisAirstrikeVoice = iboraib)
			var strikeOrder = new Order("Attack", boris, Target.FromActor(targetBld), false);
			Assert.That(boris.TraitsImplementing<IOrderVoice>().Select(v => v.VoicePhraseForOrder(boris, strikeOrder)).FirstOrDefault(p => p != null),
				Is.EqualTo("Action"));

			HeroSim.ResolveOrder(strikeOrder);
			sim.Tick(5);

			Assert.That(controller.IsMissionActive, Is.True, "Boris must activate airstrike mission when targeting a structure.");
			Assert.That(controller.IsDesignating, Is.True, "Boris must maintain continuous laser lock while MiGs are inbound.");
			Assert.That(controller.CurrentTarget, Is.EqualTo(targetBld));
			Assert.That(controller.ActiveMigCount, Is.EqualTo(2), "Normal Boris must summon exactly 2 MiGs.");
			Assert.That(targetBld.Trait<WithAirstrikeTargetTint>().IsTraitDisabled, Is.False,
				"Target building must display pulsing red airstrike tint while painted.");

			// Wait past BorisFlare ReloadDelay (60 ticks) and verify NO duplicate MiG spam!
			sim.Tick(65);
			var migsDuringFlight = sim.World.Actors.Count(a => a.Info.Name == "bpln" && !a.Disposed);
			Assert.That(migsDuringFlight, Is.LessThanOrEqualTo(2), "Boris must NOT spam duplicate MiG flights while one is active.");

			// Let MiGs complete strike and exit map
			sim.TickUntil(() => targetBld.IsDead && !controller.IsMissionActive, 350);
			Assert.That(targetBld.IsDead, Is.True, "MiGs must destroy the designated Power Plant.");
			Assert.That(boris.Trait<GainsExperience>().Experience, Is.GreaterThan(0), "Boris must receive XP from MiG kills.");
			Assert.That(controller.IsDesignating, Is.False, "Laser lock must clear once strike completes.");
			Assert.That(controller.RechargeRemaining, Is.GreaterThan(0), "Airstrike recharge timer must engage after flight exits.");

			// Promote Boris to Elite and verify 4 MiGs & 50-tick recharge
			boris.Trait<GainsExperience>().GiveLevels(2, silent: true);
			sim.Tick(110); // Let recharge finish
			var targetBld2 = sim.Spawn("gapowr", sim.Allies, sim.Cell(14, 14));
			HeroSim.ResolveOrder(new Order("Attack", boris, Target.FromActor(targetBld2), false));
			sim.Tick(5);

			Assert.That(controller.ActiveMigCount, Is.EqualTo(4), "Elite Boris must summon 4 MiGs.");
			var eliteMigs = sim.World.Actors.Where(a => a.Info.Name == "bpln" && !a.Disposed).ToList();
			Assert.That(eliteMigs.All(m => m.Trait<GainsExperience>().Level == 0), Is.True, "BPLN must remain Level 0 (Trainable=no).");
		}

		[TestCase(TestName = "Sim (YR): Boris airstrike live retargeting (ResetTarget) and mission abort on Boris move/death (ClearTarget)")]
		public void Sim_BorisAirstrikeRetargetAndAbortParity()
		{
			// 1. Live retargeting from Building A to Building B while MiGs are inbound
			using (var sim = new HeroSim(yrModData, yrMapTemplateDir))
			{
				var boris = sim.Spawn("boris", sim.Soviets, sim.Cell(10, 12));
				var bldA = sim.Spawn("gapowr", sim.Allies, sim.Cell(15, 10));
				var bldB = sim.Spawn("gapowr", sim.Allies, sim.Cell(15, 15));
				var bldAInitialHp = bldA.Trait<IHealth>().HP;
				var controller = boris.Trait<AirstrikeController>();

				HeroSim.ResolveOrder(new Order("Attack", boris, Target.FromActor(bldA), false));
				sim.Tick(4);
				Assert.That(controller.CurrentTarget, Is.EqualTo(bldA));
				Assert.That(bldA.Trait<WithAirstrikeTargetTint>().IsTraitDisabled, Is.False);
				Assert.That(bldB.Trait<WithAirstrikeTargetTint>().IsTraitDisabled, Is.True);

				// Retarget to Building B before MiGs arrive
				HeroSim.ResolveOrder(new Order("Attack", boris, Target.FromActor(bldB), false));
				sim.Tick(2);
				Assert.That(controller.CurrentTarget, Is.EqualTo(bldB), "Boris must seamlessly retarget active airstrike to Building B.");
				Assert.That(controller.ActiveMigCount, Is.EqualTo(2), "Retargeting must reuse the SAME 2 inbound MiGs.");
				Assert.That(bldA.Trait<WithAirstrikeTargetTint>().IsTraitDisabled, Is.True, "Old target tint must clear immediately.");
				Assert.That(bldB.Trait<WithAirstrikeTargetTint>().IsTraitDisabled, Is.False, "New target tint must activate immediately.");

				sim.TickUntil(() => bldB.IsDead, 300);
				Assert.That(bldB.IsDead, Is.True, "Redirected MiGs must destroy Building B.");
				Assert.That(bldA.IsDead, Is.False, "Building A must survive when MiGs were redirected.");
				Assert.That(bldA.Trait<IHealth>().HP, Is.EqualTo(bldAInitialHp), "Building A must take zero damage after retargeting.");
			}

			// 2. Moving Boris while MiGs are inbound aborts the mission and clears target tint
			using (var sim = new HeroSim(yrModData, yrMapTemplateDir))
			{
				var boris = sim.Spawn("boris", sim.Soviets, sim.Cell(10, 12));
				var bld = sim.Spawn("gapowr", sim.Allies, sim.Cell(15, 12));
				var initialHp = bld.Trait<IHealth>().HP;
				var controller = boris.Trait<AirstrikeController>();

				HeroSim.ResolveOrder(new Order("Attack", boris, Target.FromActor(bld), false));
				sim.Tick(4);
				Assert.That(controller.IsDesignating, Is.True);
				Assert.That(controller.ActiveMigCount, Is.EqualTo(2));

				// Order Boris to move away
				HeroSim.ResolveOrder(new Order("Move", boris, Target.FromCell(sim.World, sim.Cell(6, 12)), false));
				sim.Tick(3);

				Assert.That(controller.IsDesignating, Is.False, "Moving Boris must drop laser lock immediately.");
				Assert.That(bld.Trait<WithAirstrikeTargetTint>().IsTraitDisabled, Is.True, "Aborting must clear red building tint immediately.");
				var activeRuns = sim.World.Actors
					.Where(a => a.Info.Name == "bpln" && !a.Disposed)
					.Select(a => a.CurrentActivity as AirstrikeRun)
					.Where(r => r != null)
					.ToList();
				Assert.That(activeRuns.Count, Is.GreaterThan(0));
				Assert.That(activeRuns.All(r => r.IsAborted), Is.True, "All unfired MiGs must enter Aborted state when Boris moves.");

				sim.TickUntil(() => !controller.IsMissionActive, 300);
				Assert.That(bld.IsDead, Is.False, "Aborted MiGs must NOT bomb the building.");
				Assert.That(bld.Trait<IHealth>().HP, Is.EqualTo(initialHp), "Building must remain at full HP after mission abort.");
			}

			// 3. Killing Boris while MiGs are inbound aborts the mission immediately
			using (var sim = new HeroSim(yrModData, yrMapTemplateDir))
			{
				var boris = sim.Spawn("boris", sim.Soviets, sim.Cell(10, 12));
				var bld = sim.Spawn("gapowr", sim.Allies, sim.Cell(15, 12));
				var initialHp = bld.Trait<IHealth>().HP;
				var controller = boris.Trait<AirstrikeController>();

				HeroSim.ResolveOrder(new Order("Attack", boris, Target.FromActor(bld), false));
				sim.Tick(4);
				Assert.That(controller.ActiveMigCount, Is.EqualTo(2));

				boris.Kill(boris);
				sim.Tick(2);

				Assert.That(bld.Trait<WithAirstrikeTargetTint>().IsTraitDisabled, Is.True, "Boris dying must clear target tint.");
				sim.Tick(200);
				Assert.That(bld.IsDead, Is.False, "MiGs must abort and NOT destroy building when Boris dies before payload release.");
				Assert.That(bld.Trait<IHealth>().HP, Is.EqualTo(initialHp));
			}
		}

		sealed class HeroSim : IDisposable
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

			public World World { get; }
			public Player Neutral { get; }
			public Player Allies { get; }
			public Player Soviets { get; }
			public Player Yuri { get; }

			public static string CreateMapTemplate(ModData modData, string tileset)
			{
				var dir = Path.Combine(Path.GetTempPath(), $"nura2-hero-sim-{modData.Manifest.Id}-" + Guid.NewGuid().ToString("N"));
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

				var spawn0 = new MPos(6, 8).ToCPos(map);
				var spawn1 = new MPos(22, 8).ToCPos(map);
				var spawn2 = new MPos(14, 18).ToCPos(map);

				map.Title = "Hero Commando Parity Test Map";
				map.Author = "OpenRA.Test";
				map.RequiresMod = modData.Manifest.Id;
				map.PlayerDefinitions = MiniYaml.FromString(HeadlessPlayersYaml, "players").ToList();
				map.RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData));
				map.WeaponDefinitions = new MiniYaml("", BuildHeadlessWeaponOverrides(modData));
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

				var aliasedParents = new HashSet<string> { "ghost", "dest", "lcrf", "dred", "dmisl" };
				var headlessActorSet = new HashSet<string>
				{
					"world", "player", "mpspawn", "e1", "e2", "init",
					"ghost", "tany", "boris", "bpln", "fv", "bfrt", "dron", "htnk", "apoc", "robo",
					"dest", "asw", "dred", "dmisl", "lcrf", "sub", "bsub", "cmisl", "dlph", "sqd",
					"napowr", "gapowr", "garobo", "gaweap"
				};

				nodes.Add(new MiniYamlNode("^ExistsInWorld", new MiniYaml("", [new MiniYamlNode("-RenderDebugState", "")])));
				nodes.Add(new MiniYamlNode("^GainsExperience", new MiniYaml("",
				[
					new MiniYamlNode("GainsExperience", new MiniYaml("", [new MiniYamlNode("-LevelUpImage", "")]))
				])));
				nodes.Add(new MiniYamlNode("fv", new MiniYaml("",
				[
					new MiniYamlNode("Cargo", new MiniYaml("",
					[
						new MiniYamlNode("PassengerConditions", new MiniYaml("",
						[
							new MiniYamlNode("ghost.sim", "ifv-hero")
						]))
					]))
				])));

				foreach (var (actorName, actorInfo) in modData.DefaultRules.Actors)
				{
					if (!headlessActorSet.Contains(actorName))
						continue;

					var isAlias = aliasedParents.Contains(actorName);
					var yamlActorKey = actorName switch
					{
						"world" => "World",
						"player" => "Player",
						_ => isAlias ? actorName + ".sim" : actorName
					};

					var removals = new List<MiniYamlNode>();
					if (isAlias)
						removals.Add(new MiniYamlNode("Inherits", actorName));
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
							if (typeName is "RenderDebugState" or "WithAirstrikeTargetTint")
								continue;

							if (typeName.StartsWith("Render", StringComparison.Ordinal)
								|| typeName.StartsWith("With", StringComparison.Ordinal)
								|| typeName is "QuantizeFacingsFromSequence" or "Explodes" or "LeavesTrails"
									or "SelectionDecorations" or "HitShape" or "DrawLineToTarget"
									or "SpawnActorOnDeath" or "CashTrickler" or "GivesCashOnCapture"
									or "ShakeOnDeath" or "AmbientSound" or "SpawnActorsOnSell")
							{
								if (typeName == "HitShape")
									continue;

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

			static List<MiniYamlNode> BuildHeadlessWeaponOverrides(ModData modData)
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

			public HeroSim(ModData modData, string mapTemplateDir)
			{
				Game.ModData = modData;
				var reloaded = new Map(modData, new Folder(mapTemplateDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Headless hero test map custom rules failed to load: {reloaded.InvalidCustomRulesException}");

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
				var resolvedType = World.Map.Rules.Actors.ContainsKey(actorType + ".sim") ? actorType + ".sim" : actorType;
				var actor = World.CreateActor(resolvedType,
				[
					new LocationInit(cell),
					new OwnerInit(owner),
					new FacingInit(WAngle.Zero)
				]);
				Tick(1);
				return actor;
			}

			public static void ResolveOrder(Order order)
			{
				foreach (var t in order.Subject.TraitsImplementing<IResolveOrder>())
					t.ResolveOrder(order.Subject, order);
			}

			public void Tick(int count)
			{
				for (var i = 0; i < count; i++)
					World.Tick();
			}

			public void TickUntil(Func<bool> predicate, int maxTicks)
			{
				for (var i = 0; i < maxTicks && !predicate(); i++)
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
			var current = new DirectoryInfo(AppContext.BaseDirectory);
			while (current != null)
			{
				if (Directory.Exists(Path.Combine(current.FullName, "mods", "ra2"))
					&& Directory.Exists(Path.Combine(current.FullName, "mods", "yr")))
					return current.FullName;

				current = current.Parent;
			}

			return null;
		}

		static void TryDeleteDirectory(string path)
		{
			if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
				return;

			try
			{
				Directory.Delete(path, true);
			}
			catch
			{
			}
		}
	}
}
