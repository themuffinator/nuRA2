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
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.RA2.Traits.SupportPowers;
using OpenRA.Mods.RA2.Warheads;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2RetailParityRoundTest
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
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-parity-round-support-" + Guid.NewGuid().ToString("N"));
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

			yrMapTemplateDir = ParitySim.CreateMapTemplate(yrModData);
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

		[TestCase(TestName = "Retail Parity Rules: Economy, sell survivors, capture flags, prerequisites, and single-application veterancy")]
		public void Rules_EconomySellCapturePrerequisitesAndVeterancy()
		{
			// Refineries sell for $300 (50% of CustomSellValue 600), matching retail RA2 (Refinery - Harvester)
			Assert.That(ra2Rules.Actors["garefn"].TraitInfo<CustomSellValueInfo>().Value, Is.EqualTo(600));
			Assert.That(ra2Rules.Actors["narefn"].TraitInfo<CustomSellValueInfo>().Value, Is.EqualTo(600));

			// Oil Derrick capture bonus is one-shot only
			Assert.That(ra2Rules.Actors["caoild"].TraitInfo<GivesCashOnCaptureInfo>().OnlyOnce, Is.True);

			// SpawnSurvivors does not double-spawn on sell by default
			Assert.That(ra2Rules.Actors["gacnst"].TraitInfo<SpawnSurvivorsInfo>().SpawnOnSell, Is.False);
			Assert.That(yrRules.Actors["yacnst"].TraitInfo<SpawnSurvivorsInfo>().SpawnOnSell, Is.False);

			// Uncrewed defenses & naval yards spawn 0 survivors on sell and do not block Short Game
			var uncrewed = new[] { "gapill", "nasam", "atesla", "gtgcan", "nalasr", "naflak", "tesla", "gayard", "nayard" };
			foreach (var name in uncrewed)
			{
				var info = ra2Rules.Actors[name];
				Assert.That(info.TraitInfos<SpawnActorsOnSellInfo>(), Is.Empty, $"{name} must not spawn crew on sell.");
				Assert.That(info.TraitInfoOrDefault<GivesBuildableAreaInfo>(), Is.Null, $"{name} must not grant buildable area.");
				Assert.That(info.TraitInfo<MustBeDestroyedInfo>().RequiredForShortGame, Is.False,
					$"{name} must not be required for Short Game.");
			}

			// Gap Generator grants buildable area and is required for Short Game
			Assert.That(ra2Rules.Actors["gagap"].TraitInfoOrDefault<GivesBuildableAreaInfo>(), Is.Not.Null);
			Assert.That(ra2Rules.Actors["gagap"].TraitInfo<MustBeDestroyedInfo>().RequiredForShortGame, Is.True);

			// Uncapturable retail structures
			foreach (var name in new[] { "gayard", "gaorep", "gaweat", "gacsph", "nayard", "naclon", "nairon", "namisl" })
				Assert.That(ra2Rules.Actors[name].TraitInfoOrDefault<CapturableInfo>(), Is.Null, $"{name} must not be capturable.");

			foreach (var name in new[] { "yayard", "yagrnd", "yagntc", "yappet", "naindp", "yarefn" })
				Assert.That(yrRules.Actors[name].TraitInfoOrDefault<CapturableInfo>(), Is.Null, $"{name} must not be capturable in YR.");

			// Yuri Barracks must not unlock Allied/Soviet Attack Dog or Engineer
			Assert.That(yrRules.Actors["dog"].TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("~nonyuri.barracks"));
			Assert.That(yrRules.Actors["engineer"].TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("~nonyuri.barracks"));
			Assert.That(yrRules.Actors["yabrck"].TraitInfos<ProvidesPrerequisiteInfo>().Any(p => p.Prerequisite == "nonyuri.barracks"), Is.False);

			// Single-application retail veterancy multipliers (110% firepower, 67% damage taken, 120% speed, 60% ROF)
			var e1 = ra2Rules.Actors["e1"];
			Assert.That(e1.TraitInfos<FirepowerMultiplierInfo>().First(t => t.InstanceName == "VETERAN").Modifier, Is.EqualTo(110));
			Assert.That(e1.TraitInfos<FirepowerMultiplierInfo>().First(t => t.InstanceName == "ELITE").Modifier, Is.EqualTo(110));
			Assert.That(e1.TraitInfos<DamageMultiplierInfo>().First(t => t.InstanceName == "VETERAN").Modifier, Is.EqualTo(67));
			Assert.That(e1.TraitInfos<DamageMultiplierInfo>().First(t => t.InstanceName == "ELITE").Modifier, Is.EqualTo(67));
			Assert.That(e1.TraitInfos<SpeedMultiplierInfo>().First(t => t.InstanceName == "VETERAN").Modifier, Is.EqualTo(120));
			Assert.That(e1.TraitInfos<ReloadDelayMultiplierInfo>().First(t => t.InstanceName == "VETERAN").Modifier, Is.EqualTo(60));

			var mtnk = ra2Rules.Actors["mtnk"];
			Assert.That(mtnk.TraitInfos<ReloadDelayMultiplierInfo>().First(t => t.InstanceName == "VETERAN").Modifier, Is.EqualTo(100));
			Assert.That(mtnk.TraitInfos<ReloadDelayMultiplierInfo>().First(t => t.InstanceName == "ELITE").Modifier, Is.EqualTo(60));

			// Grinder Soylent=50% on infantry vs 100% on vehicles
			Assert.That(yrRules.Actors["e1"].TraitInfo<GrindableInfo>().RefundPercentage, Is.EqualTo(50));
			Assert.That(yrRules.Actors["init"].TraitInfo<GrindableInfo>().RefundPercentage, Is.EqualTo(50));
			Assert.That(yrRules.Actors["ltnk"].TraitInfo<GrindableInfo>().RefundPercentage, Is.EqualTo(100));
		}

		[TestCase(TestName = "Retail Parity Rules: RA2 combat, naval, AA, anti-ship Sapper C4, Prism, Tesla, and Chrono")]
		public void Rules_RA2CombatNavalAAPrismTeslaAndChrono()
		{
			// Tesla Coil single charge + active TeslaChargeable + RA2 vs YR ROF
			Assert.That(ra2Rules.Actors["tesla"].TraitInfo<AttackTeslaInfo>().MaxCharges, Is.EqualTo(1));
			Assert.That(ra2Rules.Actors["tesla"].TraitInfo<AttackTeslaInfo>().ReloadDelay, Is.EqualTo(120));
			Assert.That(ra2Rules.Actors["tesla"].TraitInfoOrDefault<TeslaChargeableInfo>(), Is.Not.Null);
			Assert.That(ra2Rules.Weapons["assaultbolt"].Warheads.OfType<ChargeTeslaWarhead>().Any(), Is.True);
			Assert.That(ra2Rules.Actors["shk"].TraitInfoOrDefault<ProximityExternalConditionInfo>(), Is.Null);
			Assert.That(yrRules.Actors["tesla"].TraitInfo<AttackTeslaInfo>().ReloadDelay, Is.EqualTo(80));
			Assert.That(yrRules.Actors["atesla"].TraitInfo<AttackTeslaInfo>().ReloadDelay, Is.EqualTo(45));

			// Psychic Sensor attack precognition & underwater detection
			var napsis = ra2Rules.Actors["napsis"];
			Assert.That(napsis.TraitInfoOrDefault<PsychicSensorInfo>(), Is.Not.Null);
			Assert.That(napsis.TraitInfo<DetectCloakedInfo>().DetectionTypes.Contains("Underwater"), Is.True);

			// Tanya, SEAL, Chrono Commando anti-ship Sapper C4; Squid excluded
			foreach (var sapper in new[] { "tany", "ghost", "ccomand" })
				Assert.That(ra2Rules.Actors[sapper].TraitInfos<ArmamentInfo>().Any(a => a.Weapon == "Sapper"), Is.True,
					$"{sapper} must have Sapper anti-ship armament.");

			Assert.That(ra2Rules.Actors["ptroop"].TraitInfos<ArmamentInfo>().Any(a => a.Weapon == "Sapper"), Is.False);
			Assert.That(ra2Rules.Actors["lcrf"].TraitInfos<TargetableInfo>().Any(t => t.TargetTypes.Contains("ShipC4")), Is.True);
			Assert.That(ra2Rules.Actors["sapc"].TraitInfos<TargetableInfo>().Any(t => t.TargetTypes.Contains("ShipC4")), Is.True);
			Assert.That(ra2Rules.Actors["sub"].TraitInfos<TargetableInfo>().Any(t => t.TargetTypes.Contains("ShipC4")), Is.True);
			Assert.That(ra2Rules.Actors["sqd"].TraitInfos<TargetableInfo>().Any(t => t.TargetTypes.Contains("ShipC4")), Is.False);

			// Aegis Medusa & MedusaE, IFV AirRangeBonus + YR IFV modes
			Assert.That(ra2Rules.Weapons["medusa"].ReloadDelay, Is.EqualTo(15));
			Assert.That(ra2Rules.Weapons["medusa"].Burst, Is.EqualTo(1));
			Assert.That(ra2Rules.Weapons["medusae"].ReloadDelay, Is.EqualTo(5));
			Assert.That(ra2Rules.Weapons["medusae"].Burst, Is.EqualTo(2));
			Assert.That(ra2Rules.Actors["aegis"].TraitInfos<ArmamentInfo>().Any(a => a.Weapon == "MedusaE"), Is.True);

			Assert.That(ra2Rules.Weapons["hovermissile"].Range, Is.EqualTo(WDist.FromCells(6)));
			Assert.That(ra2Rules.Weapons["hovermissileaa"].Range, Is.EqualTo(WDist.FromCells(10)));
			Assert.That(ra2Rules.Weapons["crflakguygun"].Range, Is.EqualTo(WDist.FromCells(7)));
			Assert.That(ra2Rules.Weapons["crflakguygunaa"].Range, Is.EqualTo(WDist.FromCells(11)));

			var yrFvCargo = yrRules.Actors["fv"].TraitInfo<CargoInfo>();
			foreach (var p in new[] { "ggi", "init", "virus", "yuripr", "boris", "yengineer" })
				Assert.That(yrFvCargo.PassengerConditions.ContainsKey(p), Is.True, $"YR IFV missing PassengerCondition for {p}.");

			// Prism Tank zero friendly fire + retail RA2 v1.006 & YR v1.001 CometWH warhead versus
			var ra2Comet = ra2Rules.Weapons["comet"].Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(ra2Comet.Spread, Is.EqualTo(new WDist(64)));
			Assert.That(ra2Comet.ValidRelationships, Is.EqualTo(PlayerRelationship.Enemy | PlayerRelationship.Neutral));
			Assert.That(ra2Comet.Versus["Heavy"], Is.EqualTo(50));
			Assert.That(ra2Comet.Versus["Wood"], Is.EqualTo(200));
			Assert.That(ra2Comet.Versus["Concrete"], Is.EqualTo(200));
			var yrComet = yrRules.Weapons["comet"].Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(yrComet.Versus["Heavy"], Is.EqualTo(50));
			Assert.That(yrComet.Versus["Wood"], Is.EqualTo(200));
			Assert.That(yrComet.Versus["Concrete"], Is.EqualTo(200));

			// Chrono Legionnaire MaxPhaseDelay=750 & Chrono Commando Demolition gated by !chronodisable
			Assert.That(ra2Rules.Actors["cleg"].TraitInfo<ChronoTeleportInfo>().MaxPhaseDelay, Is.EqualTo(750));
			Assert.That(ra2Rules.Actors["ccomand"].TraitInfo<DemolitionInfo>().RequiresCondition?.ToString(), Is.EqualTo("!chronodisable"));

			// Retail garrison parity: neither FlameDeath nor RadiationDeath clears occupants inside garrisoned buildings
			var civBld = ra2Rules.Actors["cahse07"].TraitInfo<GarrisonableInfo>();
			Assert.That(civBld.ClearDamageTypes.Contains("FlameDeath"), Is.False);
			Assert.That(civBld.ClearDamageTypes.Contains("RadiationDeath"), Is.False);
			Assert.That(civBld.RadiationClearThreshold, Is.EqualTo(0));

			// Ship Parasiteable SuppressionThreshold=250
			Assert.That(ra2Rules.Actors["dest"].TraitInfo<ParasiteableInfo>().SuppressionThreshold, Is.EqualTo(250));
		}

		[TestCase(TestName = "Retail Parity Rules: Yuri's Revenge mechanics, immunities, weapons, and v1.001 balance")]
		public void Rules_YurisRevengeMechanicsAndBalance()
		{
			// Psychic Dominator Blast (1000 dmg, 6% concrete, 0% units) & Structure/Air capture exclusion
			var domBlast = yrRules.Weapons["psychicdominatorblast"].Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(domBlast.Damage, Is.EqualTo(1000));
			Assert.That(domBlast.Spread, Is.EqualTo(WDist.FromCells(7)));
			Assert.That(domBlast.Versus["Concrete"], Is.EqualTo(6));
			Assert.That(domBlast.Versus["Heavy"], Is.EqualTo(0));
			var domPower = yrRules.Actors["yappet"].TraitInfo<PsychicDominatorPowerInfo>();
			Assert.That(domPower.ExcludedCaptureTargetTypes.Contains("Structure"), Is.True);
			Assert.That(domPower.ExcludedCaptureTargetTypes.Contains("Air"), Is.True);

			// Genetic Mutator radius 5c0 and hero infantry are mutable
			var mutPower = yrRules.Actors["yagntc"].TraitInfo<GeneticMutatorPowerInfo>();
			Assert.That(mutPower.Radius, Is.EqualTo(WDist.FromCells(5)));
			Assert.That(mutPower.ImmuneActors, Does.Not.Contain("tany"));
			Assert.That(mutPower.ImmuneActors, Does.Not.Contain("boris"));
			Assert.That(mutPower.ImmuneActors, Does.Not.Contain("yuripr"));

			// Psychic Tower: MC-immune, reveals disguises, releases on lowpower/disk-disabled/temporal-frozen
			var yapsyt = yrRules.Actors["yapsyt"];
			Assert.That(yapsyt.TraitInfoOrDefault<MindControllableInfo>(), Is.Null);
			Assert.That(yapsyt.TraitInfo<RevealsDisguiseInfo>().Range, Is.EqualTo(WDist.FromCells(5)));
			Assert.That(yapsyt.TraitInfo<MindControllerInfo>().RequiresCondition?.ToString(), Does.Contain("!lowpower"));

			// Battle Fortress open-topped condition & OmniCrushResistant MCVs/SMIN/BFRT
			Assert.That(yrRules.Actors["bfrt"].TraitInfo<AttackOpenToppedInfo>().PassengerCondition, Is.EqualTo("in-open-topped"));
			foreach (var resistant in new[] { "amcv", "smcv", "pcv", "smin", "bfrt" })
				Assert.That(yrRules.Actors[resistant].TraitInfos<CrushableInfo>().Any(c => c.CrushClasses.Contains("vehicle")),
					Is.False, $"{resistant} must be OmniCrushResistant.");

			// Guardian GI cannot garrison and uses heavyinfantry crush when deployed
			Assert.That(yrRules.Actors["ggi"].TraitInfoOrDefault<GarrisonerInfo>(), Is.Null);
			Assert.That(yrRules.Actors["ggi"].TraitInfos<CrushableInfo>().Any(c => c.CrushClasses.Contains("heavyinfantry")), Is.True);

			// Tank Bunker accepts BunkerableVehicle only and shoots air
			Assert.That(yrRules.Actors["natbnk"].TraitInfo<CargoInfo>().Types, Does.Contain("BunkerableVehicle"));
			Assert.That(yrRules.Actors["natbnk"].TraitInfo<CargoInfo>().Types, Does.Not.Contain("Vehicle"));
			Assert.That(yrRules.Actors["mtnk"].TraitInfo<PassengerInfo>().CargoType, Is.EqualTo("BunkerableVehicle"));
			Assert.That(yrRules.Actors["v3"].TraitInfo<PassengerInfo>().CargoType, Is.EqualTo("Vehicle"));
			Assert.That(yrRules.Actors["tele"].TraitInfo<PassengerInfo>().CargoType, Is.EqualTo("Vehicle"));

			// Floating Disc Drainable vs Laser separation
			var diskDrain = yrRules.Weapons["diskdrain"];
			var diskLaser = yrRules.Weapons["disklaser"];
			Assert.That(diskDrain.ValidTargets.Contains("Drainable"), Is.True);
			Assert.That(diskLaser.InvalidTargets.Contains("Drainable"), Is.True);
			Assert.That(yrRules.Actors["yapowr"].TraitInfos<TargetableInfo>().Any(t => t.TargetTypes.Contains("Drainable")), Is.True);

			// Boomer spawns interceptable cmisl ballistic missiles
			var bsubSpawner = yrRules.Actors["bsub"].TraitInfoOrDefault<MissileSpawnerParentInfo>();
			Assert.That(bsubSpawner, Is.Not.Null);
			Assert.That(bsubSpawner.MissileActor, Is.EqualTo("cmisl"));
			Assert.That(yrRules.Actors.ContainsKey("cmisl"), Is.True);
			Assert.That(yrRules.Weapons["cmislimpact"].Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(200));
			Assert.That(yrRules.Weapons["cmisleliteimpact"].Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(250));

			// Gatling ground ROF=16 across all 3 stages & RateDown=50
			Assert.That(yrRules.Weapons["aggattling1"].ReloadDelay, Is.EqualTo(16));
			Assert.That(yrRules.Weapons["aggattling2"].ReloadDelay, Is.EqualTo(16));
			Assert.That(yrRules.Weapons["aggattling3"].ReloadDelay, Is.EqualTo(16));
			Assert.That(yrRules.Actors["ytnk"].TraitInfo<GatlingWeaponInfo>().RateDown, Is.EqualTo(50));
			Assert.That(yrRules.Actors["yaggun"].TraitInfo<GatlingWeaponInfo>().RateDown, Is.EqualTo(50));

			// Boris Flare/FlareE, MiG 750 dmg, XP forwarder
			Assert.That(yrRules.Weapons["borisflare"].ReloadDelay, Is.EqualTo(60));
			Assert.That(yrRules.Weapons["borisflaree"].Warheads.OfType<CallAirstrikeWarhead>().First().SquadSize, Is.EqualTo(4));
			Assert.That(yrRules.Weapons["borismigmissile"].Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(750));
			Assert.That(yrRules.Actors["bpln"].TraitInfoOrDefault<AirstrikeExperienceForwarderInfo>(), Is.Not.Null);

			// Robot Tank radiation-immune & non-trainable; Virus self-poison immune; Secret Lab includes infantry.yuri
			Assert.That(yrRules.Actors["robo"].TraitInfos<TargetableInfo>().Any(t => t.TargetTypes.Contains("ImmuneToRadiation")), Is.True);
			Assert.That(yrRules.Actors["robo"].TraitInfoOrDefault<GainsExperienceInfo>(), Is.Null);
			Assert.That(yrRules.Actors["virus"].TraitInfos<TargetableInfo>().Any(t => t.TargetTypes.Contains("ImmuneToPoison")), Is.True);
			Assert.That(yrRules.Actors["init"].TraitInfos<TargetableInfo>().Any(t => t.TargetTypes.Contains("ImmuneToPoison")), Is.False);
			Assert.That(yrRules.Actors["caslab"].TraitInfo<TechSecretLabInfo>().SecretPrerequisites, Does.Contain("infantry.yuri"));

			// YR v1.001 AA vs Kirov (Medium armor) overrides & Siege Chopper prereq/AA/IndustrialPlant
			Assert.That(yrRules.Weapons["flaktrackaagun"].Warheads.OfType<SpreadDamageWarhead>().First().Versus["Medium"], Is.EqualTo(100));
			Assert.That(yrRules.Weapons["flakweapon"].Warheads.OfType<SpreadDamageWarhead>().First().Versus["Medium"], Is.EqualTo(100));
			Assert.That(yrRules.Weapons["flakguyaagun"].Warheads.OfType<SpreadDamageWarhead>().First().Versus["Medium"], Is.EqualTo(80));
			Assert.That(yrRules.Weapons["mammothtusk"].Warheads.OfType<SpreadDamageWarhead>().First().Versus["Medium"], Is.EqualTo(70));
			Assert.That(yrRules.Weapons["siegechoppercannon"].ValidTargets.Contains("Air"), Is.True);
			Assert.That(yrRules.Actors["schp"].TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("tech"));
			Assert.That(yrRules.Actors["natech"].TraitInfos<ProvidesPrerequisiteInfo>().Any(p => p.Prerequisite == "tech"), Is.True);
			Assert.That(yrRules.Actors["gatech"].TraitInfos<ProvidesPrerequisiteInfo>().Any(p => p.Prerequisite == "tech"), Is.True);
			Assert.That(yrRules.Actors["yatech"].TraitInfos<ProvidesPrerequisiteInfo>().Any(p => p.Prerequisite == "tech"), Is.True);
			Assert.That(yrRules.Actors["schp"].TraitInfos<ProductionCostMultiplierInfo>().Count, Is.GreaterThan(0));
			Assert.That(yrRules.Actors["zep"].TraitInfos<ProductionCostMultiplierInfo>().Count, Is.GreaterThan(0));
			Assert.That(yrRules.Actors["disk"].TraitInfos<ProductionCostMultiplierInfo>().Count, Is.GreaterThan(0));
		}

		[TestCase(TestName = "Simulation: Tesla Coil active charging (1 online overcharge, 2 offline power, 3 offline overcharge)")]
		public void Sim_TeslaCoil_ActiveChargingByTeslaTroopers()
		{
			using var sim = new ParitySim(yrModData, yrMapTemplateDir);
			var power = sim.Spawn("napowr", sim.Soviets, sim.Cell(6, 6));
			var coil = sim.Spawn("tesla", sim.Soviets, sim.Cell(10, 10));
			var shk1 = sim.Spawn("shk", sim.Soviets, sim.Cell(10, 12));
			var shk2 = sim.Spawn("shk", sim.Soviets, sim.Cell(11, 12));
			var shk3 = sim.Spawn("shk", sim.Soviets, sim.Cell(12, 12));

			var chargeable = coil.Trait<TeslaChargeable>();
			var chargeWeapon = sim.World.Map.Rules.Weapons["assaultbolt"];

			// Online: 1 Tesla Trooper overcharges the coil immediately
			ParitySim.FireWeaponAt(chargeWeapon, shk1, coil);
			sim.Tick(1);
			Assert.That(chargeable.ActiveChargerCount, Is.EqualTo(1));
			Assert.That(chargeable.IsOvercharged, Is.True, "1 Tesla Trooper must overcharge an online Tesla Coil.");

			// Remove power plant -> low power; 1 Trooper is NOT enough to power or overcharge offline
			power.Kill(power);
			sim.Tick(2);
			ParitySim.FireWeaponAt(chargeWeapon, shk1, coil);
			sim.Tick(1);
			Assert.That(chargeable.IsExternallyPowered, Is.False, "1 Trooper must not power an offline Tesla Coil.");
			Assert.That(chargeable.IsOvercharged, Is.False, "1 Trooper must not overcharge an offline Tesla Coil.");

			// 2 Troopers offline -> externally powered, not yet overcharged
			ParitySim.FireWeaponAt(chargeWeapon, shk2, coil);
			sim.Tick(1);
			Assert.That(chargeable.ActiveChargerCount, Is.EqualTo(2));
			Assert.That(chargeable.IsExternallyPowered, Is.True, "2 Troopers must power an offline Tesla Coil.");
			Assert.That(chargeable.IsOvercharged, Is.False, "2 Troopers must not overcharge an offline Tesla Coil.");

			// 3 Troopers offline -> externally powered AND overcharged
			ParitySim.FireWeaponAt(chargeWeapon, shk3, coil);
			sim.Tick(1);
			Assert.That(chargeable.ActiveChargerCount, Is.EqualTo(3));
			Assert.That(chargeable.IsExternallyPowered, Is.True);
			Assert.That(chargeable.IsOvercharged, Is.True, "3 Troopers must power and overcharge an offline Tesla Coil.");
		}

		[TestCase(TestName = "Simulation: Oil Derrick grants $1000 only once; Temporal freeze blocks power/heal and disposes garrison")]
		public void Sim_OilDerrickOneShot_AndTemporalBuildingFreezeAndErase()
		{
			using var sim = new ParitySim(yrModData, yrMapTemplateDir);

			// 1. Oil Derrick gives $1000 only on first capture, not on recapture
			var derrick = sim.Spawn("caoild", sim.Neutral, sim.Cell(6, 6));
			var alliesRes = sim.Allies.PlayerActor.Trait<PlayerResources>();
			var sovietsRes = sim.Soviets.PlayerActor.Trait<PlayerResources>();
			var alliesCash0 = alliesRes.Cash;
			var sovietsCash0 = sovietsRes.Cash;
			var alliesEng = sim.Spawn("e1", sim.Allies, sim.Cell(5, 6));
			var sovietsEng = sim.Spawn("e2", sim.Soviets, sim.Cell(5, 7));
			var cashOnCapture = derrick.Trait<GivesCashOnCapture>();

			((INotifyCapture)cashOnCapture).OnCapture(derrick, alliesEng, sim.Neutral, sim.Allies, default);
			derrick.ChangeOwner(sim.Allies);
			sim.Tick(2);
			Assert.That(alliesRes.Cash, Is.EqualTo(alliesCash0 + 1000), "First capture of Oil Derrick must grant $1000.");

			((INotifyCapture)cashOnCapture).OnCapture(derrick, sovietsEng, sim.Allies, sim.Soviets, default);
			derrick.ChangeOwner(sim.Soviets);
			sim.Tick(2);
			Assert.That(sovietsRes.Cash, Is.EqualTo(sovietsCash0), "Recapturing Oil Derrick must not re-award the $1000 bonus.");

			((INotifyCapture)cashOnCapture).OnCapture(derrick, alliesEng, sim.Soviets, sim.Allies, default);
			derrick.ChangeOwner(sim.Allies);
			sim.Tick(2);
			Assert.That(alliesRes.Cash, Is.EqualTo(alliesCash0 + 1000), "Re-capturing Oil Derrick must not re-award $1000.");

			// 2. Temporally frozen power plant stops providing power and blocks healing
			var powerPlant = sim.Spawn("gapowr", sim.Allies, sim.Cell(12, 8));
			var pm = sim.Allies.PlayerActor.Trait<PowerManager>();
			sim.Tick(2);
			var powerProvidedOnline = pm.PowerProvided;
			Assert.That(powerProvidedOnline, Is.GreaterThan(0));

			var cleg = sim.Spawn("cleg", sim.Soviets, sim.Cell(15, 8));
			var tempWeapon = sim.World.Map.Rules.Weapons["neutronrifle"];
			ParitySim.FireWeaponAt(tempWeapon, cleg, powerPlant);
			sim.Tick(2);

			Assert.That(powerPlant.Trait<TemporalErasable>().IsFrozen, Is.True);
			Assert.That(pm.PowerProvided, Is.EqualTo(0), "Temporally frozen power plant must stop supplying power.");
			Assert.That(powerPlant.Trait<Sellable>().IsTraitDisabled, Is.True, "Temporally frozen building cannot be sold.");

			// Healing a temporally frozen actor must be blocked
			var hp = powerPlant.Trait<Health>();
			var damagedBefore = hp.HP;
			powerPlant.InflictDamage(powerPlant, new Damage(-100));
			Assert.That(hp.HP, Is.EqualTo(damagedBefore), "Temporally frozen actor must not be healed.");

			// 3. Erasing a garrisoned Battle Bunker disposes its occupants without ejecting survivors
			var bunker = sim.Spawn("nabnkr", sim.Soviets, sim.Cell(18, 14));
			var occupant = sim.Spawn("e2", sim.Soviets, sim.Cell(18, 16));
			Assert.That(bunker.Trait<Garrisonable>().Enter(occupant), Is.True);
			sim.Tick(1);
			bunker.Trait<TemporalErasable>().ApplyTemporalBeam(cleg, 1000000, 10);
			sim.Tick(3);
			Assert.That(bunker.Disposed, Is.True);
			Assert.That(occupant.Disposed || occupant.IsDead, Is.True,
				"Temporally erasing a garrisoned building must dispose its occupants.");
		}

		[TestCase(TestName = "Simulation: Psychic Sensor detects attacks & reveals Mirage; Mirage visual blink vs logical stealth")]
		public void Sim_PsychicSensorAndMirageStealth()
		{
			using var sim = new ParitySim(yrModData, yrMapTemplateDir);

			var sensor = sim.Spawn("napsis", sim.Yuri, sim.Cell(10, 10));
			var yuriPower = sim.Spawn("yapowr", sim.Yuri, sim.Cell(7, 10));
			Assert.That(yuriPower, Is.Not.Null);
			var victim = sim.Spawn("ltnk", sim.Yuri, sim.Cell(12, 10));
			var attacker = sim.Spawn("mtnk", sim.Allies, sim.Cell(16, 10));

			// Issue enemy attack order targeting Yuri unit within 15c0 of Psychic Sensor
			attacker.QueueActivity(false, attacker.Trait<AttackBase>().GetAttackActivity(
				attacker, AttackSource.Default, Target.FromActor(victim), true, false));
			sim.Tick(8);

			Assert.That(sensor.Trait<PsychicSensor>().ActiveThreatCount, Is.GreaterThanOrEqualTo(1),
				"Psychic Sensor must detect enemy attackers targeting allied units within 15 cells.");

			// Mirage Tank far from Psychic Sensor cloaks, blinks visually on fire while keeping logical stealth,
			// and is exposed when adjacent enemy infantry or Psychic Sensor scans it.
			var mirage = sim.Spawn("mgtk", sim.Allies, sim.Cell(24, 24));
			var mirageTrait = mirage.Trait<Mirage>();
			sim.Tick(35);
			Assert.That(mirageTrait.IsMirage, Is.True, "Stationary Mirage Tank must enter mirage disguise.");
			Assert.That(mirageTrait.IsVisuallyMiraged, Is.True);

			// Firing flashes visually without breaking logical stealth
			var mirageArm = mirage.TraitsImplementing<Armament>().First();
			((INotifyAttack)mirageTrait).Attacking(mirage, Target.FromActor(victim), mirageArm, mirageArm.Barrels[0]);
			Assert.That(mirageTrait.IsMirage, Is.True, "Firing must not break logical Mirage stealth.");
			Assert.That(mirageTrait.IsVisuallyMiraged, Is.False, "Firing must visually flash the Mirage Tank.");

			sim.Tick(20);
			Assert.That(mirageTrait.IsVisuallyMiraged, Is.True, "Mirage Tank must visually re-cloak after FireBlinkTicks.");

			// Adjacent enemy infantry exposes Mirage Tank visually
			var enemyInf = sim.Spawn("e2", sim.Soviets, sim.Cell(24, 23));
			sim.Tick(8);
			Assert.That(mirageTrait.IsVisuallyMiraged, Is.False, "Adjacent enemy infantry must visually reveal Mirage Tank.");
			enemyInf.Dispose();
			sim.Tick(25);
			Assert.That(mirageTrait.IsVisuallyMiraged, Is.True);

			// Psychic Sensor reveals Mirage Tank within 15 cells
			var sensorNear = sim.Spawn("napsis", sim.Yuri, sim.Cell(20, 20));
			Assert.That(sensorNear, Is.Not.Null);
			sim.Tick(15);
			Assert.That(mirageTrait.IsMirage, Is.False, "Psychic Sensor must reveal enemy Mirage Tanks in range.");
		}

		[TestCase(TestName = "Simulation: Psychic Dominator permanent MC immunity, Mutator hero transform, Tower low-power release, Squid suppression")]
		public void Sim_MindControlMutatorTowerPowerAndSquidSuppression()
		{
			using var sim = new ParitySim(yrModData, yrMapTemplateDir);

			// 1. Psychic Dominator permanently dominates victim; another MindController cannot re-control it
			var dom = sim.Spawn("yappet", sim.Yuri, sim.Cell(4, 4));
			var tank = sim.Spawn("mtnk", sim.Allies, sim.Cell(12, 6));
			dom.Trait<PsychicDominatorPower>().Activate(dom, new Order("PsychicDominator", dom, Target.FromCell(sim.World, sim.Cell(12, 6)), false), null);
			sim.Tick(85);

			Assert.That(tank.Owner, Is.EqualTo(sim.Yuri));
			Assert.That(tank.Trait<MindControllable>().IsPermanentlyDominated, Is.True);

			var enemyYuri = sim.Spawn("yuri", sim.Soviets, sim.Cell(14, 6));
			var yuriMc = enemyYuri.Trait<MindController>();
			var yuriArm = enemyYuri.Trait<Armament>();
			((INotifyAttack)yuriMc).Attacking(enemyYuri, Target.FromActor(tank), yuriArm, yuriArm.Barrels[0]);
			sim.Tick(2);
			Assert.That(tank.Owner, Is.EqualTo(sim.Yuri), "Permanently dominated unit must be immune to subsequent mind control.");

			// 2. Genetic Mutator mutates hero infantry (Tanya & Boris) within 5-cell circular radius
			var mut = sim.Spawn("yagntc", sim.Yuri, sim.Cell(4, 10));
			var tanya = sim.Spawn("tany", sim.Allies, sim.Cell(12, 12));
			var boris = sim.Spawn("boris", sim.Soviets, sim.Cell(14, 12));
			var brutesBefore = sim.World.Actors.Count(a => a.Info.Name == "brute" && a.Owner == sim.Yuri && !a.Disposed);
			mut.Trait<GeneticMutatorPower>().Activate(mut, new Order("GeneticMutator", mut, Target.FromCell(sim.World, sim.Cell(12, 12)), false), null);
			sim.Tick(3);
			Assert.That(tanya.IsDead || tanya.Disposed, Is.True, "Genetic Mutator must mutate Tanya.");
			Assert.That(boris.IsDead || boris.Disposed, Is.True, "Genetic Mutator must mutate Boris.");
			sim.Tick(60);
			var brutesAfter = sim.World.Actors.Count(a => a.Info.Name == "brute" && a.Owner == sim.Yuri && !a.Disposed);
			Assert.That(brutesAfter, Is.EqualTo(brutesBefore + 2));

			// 3. Psychic Tower releases mind-controlled victim when losing power
			// (dom -200, mut -200, tower -100 = -500 drained; spawn 4 Bio Reactors = +600 power so Yuri is online first)
			var yPows = new[]
			{
				sim.Spawn("yapowr", sim.Yuri, sim.Cell(18, 4)),
				sim.Spawn("yapowr", sim.Yuri, sim.Cell(18, 7)),
				sim.Spawn("yapowr", sim.Yuri, sim.Cell(18, 10)),
				sim.Spawn("yapowr", sim.Yuri, sim.Cell(18, 13)),
			};
			var tower = sim.Spawn("yapsyt", sim.Yuri, sim.Cell(21, 6));
			var victimTank = sim.Spawn("htnk", sim.Soviets, sim.Cell(23, 6));
			var towerMc = tower.Trait<MindController>();
			var towerArm = tower.Trait<Armament>();
			((INotifyAttack)towerMc).Attacking(tower, Target.FromActor(victimTank), towerArm, towerArm.Barrels[0]);
			sim.Tick(2);
			Assert.That(victimTank.Owner, Is.EqualTo(sim.Yuri));

			foreach (var p in yPows)
				p.Kill(p);
			sim.Tick(3);
			Assert.That(victimTank.Owner, Is.EqualTo(sim.Soviets),
				"Psychic Tower must release mind-controlled victims on low power.");

			// 4. Giant Squid Parasiteable releases victim once external suppression damage reaches 250
			var ship = sim.Spawn("dest", sim.Allies, sim.Cell(14, 20));
			var squid = sim.Spawn("sqd", sim.Soviets, sim.Cell(14, 21));
			var shipPara = ship.Trait<Parasiteable>();
			Assert.That(shipPara.AttachParasite(
				squid, "GiantSquid", 10, 15, 0, true, true, default, null, null, null, null, null, null, null), Is.True);
			Assert.That(shipPara.IsParasitized, Is.True);
			ship.InflictDamage(ship, new Damage(260));
			sim.Tick(2);
			Assert.That(shipPara.IsParasitized, Is.False,
				"External non-parasite damage >= 250 must force Giant Squid to detach.");
		}

		[TestCase(TestName = "Simulation: Mobile Slave Miner liberation, Ore Purifier Slave bonus, Boris XP forwarding, Virus poison immunity")]
		public void Sim_SlaveLiberationPurifierBonusBorisXpAndVirusImmunity()
		{
			using var sim = new ParitySim(yrModData, yrMapTemplateDir);

			// 1. Mobile Slave Miner destroyed by enemy releases Slaves to the liberating enemy player
			var mobileMiner = sim.Spawn("smin", sim.Yuri, sim.Cell(8, 8));
			var killer = sim.Spawn("mtnk", sim.Allies, sim.Cell(10, 8));
			var alliesSlavesBefore = sim.World.Actors.Count(a => a.Info.Name == "slav" && a.Owner == sim.Allies && !a.Disposed);
			mobileMiner.Kill(killer);
			sim.Tick(3);
			var alliesSlavesAfter = sim.World.Actors.Count(a => a.Info.Name == "slav" && a.Owner == sim.Allies && !a.Disposed);
			Assert.That(alliesSlavesAfter - alliesSlavesBefore, Is.EqualTo(5),
				"Destroying a mobile Slave Miner must liberate its 5 Slaves to the enemy killer.");

			// 2. Boris MiG XP forwarding: BorisFlare spawns MiGs wired to forward XP back to Boris
			var boris = sim.Spawn("boris", sim.Soviets, sim.Cell(6, 18));
			var strikeTarget = sim.Spawn("gapowr", sim.Allies, sim.Cell(12, 18));
			ParitySim.FireWeaponAt(sim.World.Map.Rules.Weapons["borisflare"], boris, strikeTarget);
			sim.Tick(3);
			var mig = sim.World.Actors.First(a => a.Info.Name == "bpln" && a.Owner == sim.Soviets && !a.Disposed);
			var borisXp = boris.Trait<GainsExperience>();
			var xpBefore = borisXp.Experience;
			mig.Trait<GainsExperience>().GiveExperience(250);
			Assert.That(borisXp.Experience, Is.GreaterThan(xpBefore),
				"Experience gained by Boris's MiGs must be forwarded back to Boris.");

			// 3. Virus is immune to her own viruscloud while enemy infantry take damage
			var virusUnit = sim.Spawn("virus", sim.Yuri, sim.Cell(18, 18));
			var enemyInf = sim.Spawn("e1", sim.Allies, sim.Cell(18, 19));
			var cloud = sim.Spawn("viruscloud", sim.Yuri, sim.Cell(18, 18));
			Assert.That(cloud, Is.Not.Null);
			var virusHp0 = virusUnit.Trait<Health>().HP;
			var enemyHp0 = enemyInf.Trait<Health>().HP;
			sim.Tick(50);
			Assert.That(virusUnit.Trait<Health>().HP, Is.EqualTo(virusHp0),
				"Virus must be immune to poison clouds.");
			Assert.That(enemyInf.IsDead || enemyInf.Trait<Health>().HP < enemyHp0, Is.True,
				"Enemy infantry must take poison cloud damage.");

			// 4. Allied Ore Purifier +25% bonus applies when Yuri Slave deposits ore for an owner with gaorep
			var yarefn = sim.Spawn("yarefn", sim.Allies, sim.Cell(20, 8));
			var purifier = sim.Spawn("gaorep", sim.Allies, sim.Cell(23, 8));
			var power = sim.Spawn("gapowr", sim.Allies, sim.Cell(23, 12));
			Assert.That(yarefn, Is.Not.Null);
			Assert.That(purifier, Is.Not.Null);
			Assert.That(power, Is.Not.Null);
			sim.Tick(3);
			var alliesRes = sim.Allies.PlayerActor.Trait<PlayerResources>();
			var cash0 = alliesRes.Cash;
			const int Amount = 25;
			alliesRes.GiveCash(Amount);
			foreach (var tp in sim.World.ActorsWithTrait<INotifyResourceAccepted>())
				if (tp.Actor.Owner == sim.Allies)
					tp.Trait.OnResourceAccepted(tp.Actor, yarefn, "Ore", 1, Amount);
			Assert.That(alliesRes.Cash, Is.GreaterThan(cash0 + Amount),
				"Allied Ore Purifier must award +25% bonus on Slave Miner deliveries.");
		}

		sealed class ParitySim : IDisposable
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

			public static string CreateMapTemplate(ModData modData)
			{
				var tempDir = Path.Combine(Path.GetTempPath(), "nura2-parity-sim-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(tempDir);

				var terrainInfo = modData.DefaultTerrainInfo["DESERT"];
				var map = new Map(modData, terrainInfo, new Size(28, 28));
				map.SetBounds(new PPos(1, 1), new PPos(26, 26));

				foreach (var cell in map.AllCells)
					map.Tiles[cell] = new TerrainTile(0, 0);

				var spawn0 = new MPos(6, 8).ToCPos(map);
				var spawn1 = new MPos(20, 8).ToCPos(map);
				var spawn2 = new MPos(14, 22).ToCPos(map);

				map.PlayerDefinitions = MiniYaml.FromString(HeadlessPlayersYaml, "parity-players").ToList();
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
					"world", "player", "mpspawn",
					"gapowr", "napowr", "yapowr", "gaorep", "yarefn", "nabnkr",
					"tesla", "napsis", "yapsyt", "yagntc", "yappet", "caoild",
					"e1", "e2", "shk", "cleg", "tany", "boris", "yuri", "init", "brute", "virus", "viruscloud", "slav",
					"mtnk", "htnk", "ltnk", "mgtk", "smin", "bpln", "dest", "asw", "sqd"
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

			public ParitySim(ModData modData, string mapDir)
			{
				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Parity test map custom rules failed to load: {reloaded.InvalidCustomRulesException}");

				orderManager = new OrderManager(new EchoConnection());
				previousOrderManager = (OrderManager)GameOrderManagerField.GetValue(null);
				GameOrderManagerField.SetValue(null, orderManager);
				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 9191;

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
