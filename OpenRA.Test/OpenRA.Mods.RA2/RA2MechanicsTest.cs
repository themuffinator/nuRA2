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
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.RA2.Traits.SupportPowers;
using OpenRA.Mods.RA2.Warheads;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2MechanicsTest
	{
		string engineDir;
		string previousEngineDir;
		string previousSupportDir;
		string tempSupportDir;
		string headlessMapDir;
		ModData modData;
		Ruleset rules;

		[OneTimeSetUp]
		public void OneTimeSetUp()
		{
			engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null, "Could not locate repository root containing mods/ra2.");

			previousEngineDir = Platform.SetEngineDirForTests(engineDir);
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-mechanics-support-" + Guid.NewGuid().ToString("N"));
			previousSupportDir = Platform.SetSupportDirForTests(tempSupportDir);

			Log.AddChannel("perf", null);
			Log.AddChannel("debug", null);
			Log.AddChannel("sound", null);
			Log.AddChannel("graphics", null);
			Log.AddChannel("client", null);

			Game.InitializeSettings(Arguments.Empty);
			Game.Sound = new Sound(new HeadlessPlatform(), new SoundSettings());

			// Ensure referenced mod assemblies are loaded in the default ALC before ObjectCreator resolves them
			_ = typeof(MobileInfo).Assembly;
			_ = typeof(ChronoshiftableInfo).Assembly;
			_ = typeof(TemporalErasableInfo).Assembly;

			var modSearchPaths = new[] { Path.Combine(engineDir, "mods") };
			var mods = new InstalledMods(modSearchPaths, []);
			Assert.That(mods.ContainsKey("ra2"), Is.True, "Could not discover ra2 mod.");

			modData = new ModData(mods["ra2"], mods);
			Game.ModData = modData;
			OpenRA.Widgets.ChromeMetrics.Initialize(modData);
			modData.MapCache.LoadMaps(modData);
			Game.Sound.Initialize(modData.SoundLoaders, modData.DefaultFileSystem);

			rules = modData.DefaultRules;
			headlessMapDir = HeadlessSim.CreateMapTemplate(modData);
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
				if (!string.IsNullOrEmpty(headlessMapDir) && Directory.Exists(headlessMapDir))
					Directory.Delete(headlessMapDir, true);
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

		ActorInfo Actor(string name)
		{
			Assert.That(rules.Actors.TryGetValue(name, out var info), Is.True, $"Missing actor '{name}' in compiled RA2 ruleset.");
			return info;
		}

		GameRules.WeaponInfo Weapon(string name)
		{
			Assert.That(rules.Weapons.TryGetValue(name.ToLowerInvariant(), out var info), Is.True, $"Missing weapon '{name}' in compiled RA2 ruleset.");
			return info;
		}

		// Part 1: Compiled ModData Ruleset Parity Tests (All Factions & Roster)
		[TestCase(TestName = "All RA2 traits with VerifySync members implement ISync")]
		public void AllRA2TraitsWithVerifySyncImplementISync()
		{
			var ra2Assembly = typeof(TemporalErasable).Assembly;
			var violations = new List<string>();

			foreach (var type in ra2Assembly.GetTypes())
			{
				if (type.IsAbstract || type.IsInterface)
					continue;

				const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
				var hasSyncMember = type.GetFields(Flags).Any(f => f.IsDefined(typeof(VerifySyncAttribute), true))
					|| type.GetProperties(Flags).Any(p => p.IsDefined(typeof(VerifySyncAttribute), true));

				if (hasSyncMember && !typeof(ISync).IsAssignableFrom(type))
					violations.Add(type.FullName);
			}

			Assert.That(violations, Is.Empty, $"Traits with [VerifySync] must implement ISync: {string.Join(", ", violations)}");
		}

		[TestCase(TestName = "All 9 RA2 sub-factions unlock their unique units and structures")]
		public void AllNineSubFactionsConfigured()
		{
			// Allies: USA (amradr), Korea (beag), France (gtgcan), Germany (tnkd), Great Britain (snipe)
			Assert.That(Actor("amradr").TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("~structures.america"));
			Assert.That(Actor("amradr").TraitInfo<ParatroopersPowerInfo>().ChargeInterval, Is.EqualTo(6000));

			Assert.That(Actor("beag").TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("~aircraft.korea"));
			Assert.That(Actor("beag").TraitInfo<HealthInfo>().HP, Is.EqualTo(200));
			Assert.That(Actor("beag").TraitInfos<ArmamentInfo>().Select(a => a.Weapon), Is.EquivalentTo((string[])["Maverick2", "Maverick2E"]));

			Assert.That(Actor("gtgcan").TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("~structures.france"));
			Assert.That(Actor("tnkd").TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("~vehicles.germany"));
			Assert.That(Actor("tnkd").TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("radar"));
			Assert.That(Actor("snipe").TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("~infantry.england"));

			// Soviets: Russia (ttnk), Iraq (deso), Libya (dtruck), Cuba (terror)
			Assert.That(Actor("ttnk").TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("~vehicles.russia"));
			Assert.That(Actor("deso").TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("~infantry.iraq"));
			Assert.That(Actor("deso").TraitInfos<ChangesHealthInfo>().Any(c => c.StartIfBelow == 50), Is.True, "Desolator should self-heal as rookie");

			Assert.That(Actor("dtruck").TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("~vehicles.libya"));
			Assert.That(Actor("dtruck").TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("radar"));
			Assert.That(Actor("dtruck").TraitInfo<MobileInfo>().Locomotor, Is.EqualTo("wheeled"));
			Assert.That(Weapon("demobomb").Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(400));

			Assert.That(Actor("terror").TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("~infantry.cuba"));
			Assert.That(Actor("terror").TraitInfo<HealthInfo>().HP, Is.EqualTo(50));
			Assert.That(Weapon("TerrorBomb").Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(225));
		}

		[TestCase(TestName = "Allied core units, spy infiltration rewards, stolen tech, and superweapons match RA2 rules")]
		public void AlliedRosterAndAbilitiesConfigured()
		{
			// GI deploy sandbags + damage reduction + deployed weapon
			var gi = Actor("e1");
			Assert.That(gi.TraitInfoOrDefault<GrantConditionOnDeployInfo>(), Is.Not.Null);
			Assert.That(gi.TraitInfos<DamageMultiplierInfo>().Any(d => d.Modifier == 50), Is.True, "Deployed GI must take 50% damage");
			Assert.That(gi.TraitInfos<ArmamentInfo>().Select(a => a.Weapon), Does.Contain("para").And.Contain("paraE"));

			// Tanya: C4, swimming, non-cloneable, elite dual pistols
			var tany = Actor("tany");
			Assert.That(tany.TraitInfoOrDefault<DemolitionInfo>(), Is.Not.Null);
			Assert.That(tany.TraitInfo<MobileInfo>().Locomotor, Is.EqualTo("swimsuit"));
			Assert.That(tany.TraitInfoOrDefault<CloneableInfo>(), Is.Null, "Hero Tanya must not be cloneable");

			// Chrono Legionnaire: ChronoTeleport, TemporalEraseWarhead, survives Chronosphere
			var cleg = Actor("cleg");
			Assert.That(cleg.TraitInfoOrDefault<ChronoTeleportInfo>(), Is.Not.Null);
			Assert.That(cleg.TraitInfo<ChronoshiftableInfo>().ExplodeInstead, Is.False);
			Assert.That(Weapon("NeutronRifle").Warheads.OfType<TemporalEraseWarhead>().First().PowerPerTick, Is.EqualTo(8));
			Assert.That(Weapon("NeutronRifleE").Warheads.OfType<TemporalEraseWarhead>().First().PowerPerTick, Is.EqualTo(16));

			// Spy: 100 HP, Flak armor, Disguise, per-building infiltration effects + stolen tech units
			var spy = Actor("spy");
			Assert.That(spy.TraitInfo<HealthInfo>().HP, Is.EqualTo(100));
			Assert.That(spy.TraitInfo<ArmorInfo>().Type, Is.EqualTo("Flak"));
			Assert.That(spy.TraitInfo<DisguiseInfo>().Cursor, Is.EqualTo("disguise"));
			Assert.That(spy.TraitInfoOrDefault<InfiltratesInfo>(), Is.Not.Null);

			Assert.That(Actor("gapowr").TraitInfo<InfiltrateForPowerOutageInfo>().Duration, Is.EqualTo(1000));
			Assert.That(Actor("napowr").TraitInfo<InfiltrateForPowerOutageInfo>().Duration, Is.EqualTo(1000));
			Assert.That(Actor("nanrct").TraitInfo<InfiltrateForPowerOutageInfo>().Duration, Is.EqualTo(1000));
			Assert.That(Actor("gaairc").TraitInfoOrDefault<InfiltrateForExplorationInfo>(), Is.Not.Null);
			Assert.That(Actor("naradr").TraitInfoOrDefault<InfiltrateForExplorationInfo>(), Is.Not.Null);
			Assert.That(Actor("garefn").TraitInfoOrDefault<InfiltrateForCashInfo>(), Is.Not.Null);
			Assert.That(Actor("narefn").TraitInfoOrDefault<InfiltrateForCashInfo>(), Is.Not.Null);
			Assert.That(Actor("gapile").TraitInfo<InfiltrateForSupportPowerInfo>().Proxy, Is.EqualTo("barracks.infiltrated"));
			Assert.That(Actor("gaweap").TraitInfo<InfiltrateForSupportPowerInfo>().Proxy, Is.EqualTo("warfactory.infiltrated"));
			Assert.That(Actor("gatech").TraitInfo<InfiltrateForSupportPowerInfo>().Proxy, Is.EqualTo("allies.tech.infiltrated"));
			Assert.That(Actor("gaweat").TraitInfoOrDefault<InfiltrateForSupportPowerResetInfo>(), Is.Not.Null);
			Assert.That(Actor("gacsph").TraitInfoOrDefault<InfiltrateForSupportPowerResetInfo>(), Is.Not.Null);

			// Stolen tech units
			Assert.That(Actor("ccomand").TraitInfoOrDefault<ChronoTeleportInfo>(), Is.Not.Null);
			Assert.That(Actor("ccomand").TraitInfo<ArmorInfo>().Type, Is.EqualTo("None"));
			Assert.That(Actor("ccomand").TraitInfo<ChronoshiftableInfo>().ExplodeInstead, Is.False);
			Assert.That(Actor("civan").TraitInfoOrDefault<ChronoTeleportInfo>(), Is.Not.Null);
			Assert.That(Actor("civan").TraitInfo<ChronoshiftableInfo>().ExplodeInstead, Is.False);
			Assert.That(Actor("ptroop").TraitInfoOrDefault<ChronoTeleportInfo>(), Is.Null);
			Assert.That(Actor("ptroop").TraitInfo<ChronoshiftableInfo>().ExplodeInstead, Is.True);
			Assert.That(Actor("yuripr").TraitInfoOrDefault<CloneableInfo>(), Is.Null, "Yuri Prime must not be cloneable");

			// Prism Tank & Prism Tower
			Assert.That(Actor("sref").TraitInfo<ArmorInfo>().Type, Is.EqualTo("Light"));
			Assert.That(Weapon("Comet").Warheads.OfType<PrismDispersalWarhead>().First().MaxTargets, Is.EqualTo(5));
			Assert.That(Weapon("SuperComet").Warheads.OfType<PrismDispersalWarhead>().First().MaxTargets, Is.EqualTo(5));

			var prismTower = Actor("atesla").TraitInfo<PrismSupportInfo>();
			Assert.That(prismTower.MaxSupportTowers, Is.EqualTo(8));
			Assert.That(prismTower.SupportBonusPercent, Is.EqualTo(150));
			Assert.That(prismTower.SupportCooldown, Is.EqualTo(60));
			Assert.That(prismTower.SupportRange, Is.EqualTo(WDist.FromCells(8)));

			// Mirage Tank, Chrono Miner, Carrier, Destroyer, Dolphin
			Assert.That(Actor("mgtk").TraitInfoOrDefault<MirageInfo>(), Is.Not.Null);
			Assert.That(Actor("cmin").TraitInfoOrDefault<ChronoResourceDeliveryInfo>(), Is.Not.Null);
			var carrier = Actor("carrier").TraitInfo<CarrierParentInfo>();
			Assert.That(carrier.Actors.Length, Is.EqualTo(3));
			Assert.That(carrier.RespawnTicks, Is.EqualTo(600));
			Assert.That(Actor("dest").TraitInfoOrDefault<CarrierParentInfo>(), Is.Not.Null);

			var dlph = Actor("dlph");
			Assert.That(dlph.TraitInfos<ArmamentInfo>().Select(a => a.Weapon), Is.EquivalentTo((string[])["SonicZap", "SonicZapE", "SonicZapDetach"]));
			Assert.That(dlph.TraitInfoOrDefault<TemporalErasableInfo>(), Is.Not.Null);
			Assert.That(dlph.TraitInfoOrDefault<IvanBombableInfo>(), Is.Not.Null);
			Assert.That(dlph.TraitInfos<TargetableInfo>().Any(t => t.TargetTypes.Contains("Organic")), Is.True);

			// Chronosphere & Weather Control Device
			var chrono = Actor("gacsph").TraitInfo<RA2ChronoshiftPowerInfo>();
			Assert.That(chrono.ChargeInterval, Is.EqualTo(10500));
			Assert.That(chrono.KillOnInvalidTerrain, Is.True);

			var weather = Actor("gaweat").TraitInfo<WeatherControlSupportPowerInfo>();
			Assert.That(weather.Deferment, Is.EqualTo(250));
			Assert.That(Weapon("LightningStorm").Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(250));
		}

		[TestCase(TestName = "IFV passenger weapon matrix covers all RA2 infantry variants")]
		public void IFVPassengerWeaponMatrixComplete()
		{
			var fv = Actor("fv");
			var weapons = fv.TraitInfos<ArmamentInfo>().Select(a => a.Weapon).ToHashSet();

			Assert.That(weapons, Does.Contain("HoverMissile"));
			Assert.That(weapons, Does.Contain("HoverMissileE"));
			Assert.That(weapons, Does.Contain("CRM60"));
			Assert.That(weapons, Does.Contain("RepairBullet"));
			Assert.That(weapons, Does.Contain("CRMP5"));
			Assert.That(weapons, Does.Contain("AWPE"));
			Assert.That(weapons, Does.Contain("CRRadBeamWeapon"));
			Assert.That(weapons, Does.Contain("CRFlakGuyGun"));
			Assert.That(weapons, Does.Contain("CRNeutronRifle"));
			Assert.That(weapons, Does.Contain("CRMindControl"));

			var deathWeapons = fv.TraitInfos<FireWarheadsOnDeathInfo>().Select(d => d.Weapon).ToHashSet();
			Assert.That(deathWeapons, Does.Contain("CRNuke"));
			Assert.That(deathWeapons, Does.Contain("CRTerrorBomb"));

			// Verify key IFV weapon warhead/target behavior
			Assert.That(Weapon("CRM60").Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(20));
			Assert.That(Weapon("CRFlakGuyGun").ValidTargets.Contains("Ground"), Is.True);
			Assert.That(Weapon("CRFlakGuyGunAA").ValidTargets.Contains("Air"), Is.True);
			Assert.That(Weapon("CRNeutronRifle").Warheads.OfType<TemporalEraseWarhead>().First().PowerPerTick, Is.EqualTo(5));
			Assert.That(Weapon("RepairBullet").Warheads.OfType<RemoveParasiteWarhead>().First().ParasiteTypes, Does.Contain("TerrorDrone"));
			Assert.That(Weapon("CRNuke").Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(600));
			Assert.That(Weapon("CRTerrorBomb").Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(250));
			Assert.That(Weapon("CRMindControl").Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(200));
		}

		[TestCase(TestName = "Soviet core units, V3, Dreadnought, parasites, Cloning Vats, and superweapons match RA2 rules")]
		public void SovietRosterAndAbilitiesConfigured()
		{
			// Flak Trooper, Flak Track, Sea Scorpion elite weapons
			Assert.That(Actor("flakt").TraitInfos<ArmamentInfo>().Select(a => a.Weapon),
				Does.Contain("FlakGuyGun").And.Contain("FlakGuyAAGun").And.Contain("FlakGuyAAGunE"));
			Assert.That(Actor("htk").TraitInfos<ArmamentInfo>().Select(a => a.Weapon),
				Does.Contain("FlakTrackGunE").And.Contain("FlakTrackAAGunE"));
			Assert.That(Actor("hyd").TraitInfo<ValuedInfo>().Cost, Is.EqualTo(600));
			Assert.That(Actor("hyd").TraitInfo<HealthInfo>().HP, Is.EqualTo(400));
			Assert.That(Actor("hyd").TraitInfos<ArmamentInfo>().Select(a => a.Weapon),
				Does.Contain("FlakTrackGunE").And.Contain("FlakWeaponE"));

			// Crazy Ivan
			var ivanBomb = Weapon("IvanBomber").Warheads.OfType<AttachIvanBombWarhead>().First();
			Assert.That(ivanBomb.FuseDelay, Is.EqualTo(450));
			Assert.That(ivanBomb.ValidRelationships, Is.EqualTo(PlayerRelationship.Ally | PlayerRelationship.Neutral | PlayerRelationship.Enemy));
			Assert.That(Weapon("IvanBombExplosion").Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(400));
			Assert.That(Weapon("IvanBombExplosionE").Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(600));

			// Yuri
			var yuri = Actor("yuri");
			Assert.That(yuri.TraitInfoOrDefault<MindControllerInfo>(), Is.Not.Null);
			Assert.That(yuri.TraitInfoOrDefault<IgnoresDisguiseInfo>(), Is.Not.Null);
			Assert.That(yuri.TraitInfoOrDefault<ProducibleWithLevelInfo>(), Is.Not.Null);

			// Terror Drone
			var dron = Actor("dron");
			Assert.That(dron.TraitInfoOrDefault<ParasiteableInfo>(), Is.Null, "Terror Drone cannot be infected by another Terror Drone");
			Assert.That(dron.TraitInfos<ArmamentInfo>().Select(a => a.Weapon), Is.EquivalentTo((string[])["DroneJump", "DroneInfect"]));
			Assert.That(Weapon("DroneInfect").Warheads.OfType<AttachParasiteWarhead>().First().ParasiteType, Is.EqualTo("TerrorDrone"));

			// Apocalypse Tank & Kirov rookie self-heal + stats
			Assert.That(Actor("apoc").TraitInfos<ChangesHealthInfo>().Any(c => c.StartIfBelow == 50), Is.True);
			Assert.That(Weapon("MammothTusk").Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(50));
			Assert.That(Actor("zep").TraitInfos<ChangesHealthInfo>().Any(c => c.StartIfBelow == 50), Is.True);
			Assert.That(Weapon("BlimpBomb").Range, Is.EqualTo(new WDist(1536)));

			// V3 Launcher + v3rocket
			var v3 = Actor("v3");
			Assert.That(v3.TraitInfo<ValuedInfo>().Cost, Is.EqualTo(800));
			Assert.That(v3.TraitInfo<HealthInfo>().HP, Is.EqualTo(150));
			Assert.That(v3.TraitInfo<ArmorInfo>().Type, Is.EqualTo("Light"));
			var v3Spawner = v3.TraitInfo<MissileSpawnerParentInfo>();
			Assert.That(v3Spawner.MissileActor, Is.EqualTo("v3rocket"));
			Assert.That(v3Spawner.MaxMissiles, Is.EqualTo(1));
			Assert.That(v3Spawner.RegenTicks, Is.EqualTo(400));
			Assert.That(v3Spawner.ImpactWeapon, Is.EqualTo("V3Impact"));
			Assert.That(v3Spawner.EliteImpactWeapon, Is.EqualTo("V3EliteImpact"));

			var v3Rocket = Actor("v3rocket");
			Assert.That(v3Rocket.TraitInfo<HealthInfo>().HP, Is.EqualTo(50));
			Assert.That(v3Rocket.TraitInfo<ArmorInfo>().Type, Is.EqualTo("Rocket"));
			Assert.That(v3Rocket.TraitInfoOrDefault<SpawnedBallisticMissileInfo>(), Is.Not.Null);
			Assert.That(v3Rocket.TraitInfos<TargetableInfo>().Any(t => t.TargetTypes.Contains("Air") && t.TargetTypes.Contains("Missile")), Is.True);

			// Dreadnought + dmisl
			var dred = Actor("dred");
			Assert.That(dred.TraitInfo<ValuedInfo>().Cost, Is.EqualTo(2000));
			Assert.That(dred.TraitInfo<HealthInfo>().HP, Is.EqualTo(800));
			Assert.That(dred.TraitInfo<ArmorInfo>().Type, Is.EqualTo("Heavy"));
			var dredSpawner = dred.TraitInfo<MissileSpawnerParentInfo>();
			Assert.That(dredSpawner.MissileActor, Is.EqualTo("dmisl"));
			Assert.That(dredSpawner.MaxMissiles, Is.EqualTo(2));
			Assert.That(dredSpawner.RegenTicks, Is.EqualTo(80));
			Assert.That(dredSpawner.ImpactWeapon, Is.EqualTo("DredImpact"));
			Assert.That(dredSpawner.EliteImpactWeapon, Is.EqualTo("DredEliteImpact"));
			Assert.That(Actor("dmisl").TraitInfoOrDefault<SpawnedBallisticMissileInfo>(), Is.Not.Null);

			// Giant Squid
			var sqd = Actor("sqd");
			Assert.That(sqd.TraitInfos<ArmamentInfo>().Select(a => a.Weapon),
				Is.EquivalentTo((string[])["SquidGrab", "SquidGrabE", "SquidPunch", "SquidPunchE"]));
			Assert.That(sqd.TraitInfos<TargetableInfo>().Any(t => t.TargetTypes.Contains("Organic")), Is.True);

			// Cloning Vats, Psychic Sensor, Nuclear Silo, Iron Curtain
			Assert.That(Actor("naclon").TraitInfoOrDefault<ClonesProducedUnitsInfo>(), Is.Not.Null);
			Assert.That(Actor("napsis").TraitInfo<PowerInfo>().Amount, Is.EqualTo(-50));
			Assert.That(Actor("napsis").TraitInfo<DetectCloakedInfo>().Range, Is.EqualTo(WDist.FromCells(15)));
			Assert.That(Actor("napsis").TraitInfo<RevealsDisguiseInfo>().Range, Is.EqualTo(WDist.FromCells(15)));
			Assert.That(Actor("namisl").TraitInfoOrDefault<NukePowerInfo>(), Is.Not.Null);
			Assert.That(Weapon("atomic").Warheads.OfType<CreateTintedCellsWarhead>().Count(), Is.EqualTo(1));

			var ironCurtain = Actor("nairon").TraitInfo<IronCurtainPowerInfo>();
			Assert.That(ironCurtain.Duration, Is.EqualTo(750));
			Assert.That(ironCurtain.KillTargetTypes.Contains("Infantry"), Is.True);
			Assert.That(ironCurtain.KillTargetTypes.Contains("Organic"), Is.True);
		}

		[TestCase(TestName = "Shared mechanics: veterancy, MCV transform, engineer, garrison clearing, and tech buildings")]
		public void SharedMechanicsConfigured()
		{
			// 3-tier veterancy (300/600) and fixed elite self-heal condition
			var tank = Actor("mtnk");
			var exp = tank.TraitInfo<GainsExperienceInfo>();
			Assert.That(exp.Conditions.ContainsKey(300), Is.True);
			Assert.That(exp.Conditions.ContainsKey(600), Is.True);
			var eliteHeal = tank.TraitInfos<ChangesHealthInfo>().Single(c => c.RequiresCondition != null && c.RequiresCondition.ToString() == "rank-elite");
			Assert.That(eliteHeal.Step, Is.GreaterThan(0));

			// Vehicles receive radiation damage with armor Versus table
			var rad = tank.TraitInfo<DamagedByTintedCellsInfo>();
			Assert.That(rad.InvalidTargets.Contains("ImmuneToRadiation"), Is.True);
			Assert.That(rad.Versus["Light"], Is.EqualTo(50));
			Assert.That(rad.Versus["Medium"], Is.EqualTo(10));
			Assert.That(rad.Versus["Heavy"], Is.EqualTo(10));
			Assert.That(rad.Versus["Drone"], Is.EqualTo(0));

			// MCV unpack/repack
			Assert.That(Actor("amcv").TraitInfo<TransformsInfo>().IntoActor, Is.EqualTo("gacnst"));
			Assert.That(Actor("gacnst").TraitInfo<TransformsInfo>().IntoActor, Is.EqualTo("amcv"));
			Assert.That(Actor("smcv").TraitInfo<TransformsInfo>().IntoActor, Is.EqualTo("nacnst"));
			Assert.That(Actor("nacnst").TraitInfo<TransformsInfo>().IntoActor, Is.EqualTo("smcv"));

			// Engineer capture/repair/bridge-repair/bomb-defusal; Attack Dog does NOT clear garrisons in retail RA2
			var eng = Actor("engineer");
			Assert.That(eng.TraitInfos<CapturesInfo>().Count, Is.GreaterThanOrEqualTo(1));
			Assert.That(eng.TraitInfoOrDefault<RepairsBridgesInfo>(), Is.Not.Null);
			Assert.That(eng.TraitInfoOrDefault<DefusesIvanBombInfo>(), Is.Not.Null);
			Assert.That(Actor("dog").TraitInfoOrDefault<ClearsGarrisonInfo>(), Is.Null);

			// Tech buildings: Oil Derrick, Airport, Hospital (global infantry heal), Outpost
			Assert.That(Actor("caoild").TraitInfoOrDefault<CashTricklerInfo>(), Is.Not.Null);
			Assert.That(Actor("caairp").TraitInfos<ParatroopersPowerInfo>().All(p => p.ChargeInterval == 6000), Is.True);
			Assert.That(Actor("cahosp").TraitInfos<ProvidesPrerequisiteInfo>().Any(p => p.Prerequisite == "hospital"), Is.True);
			Assert.That(Actor("e1").TraitInfos<GrantConditionOnPrerequisiteInfo>().Any(g => g.Condition == "hospital-heal"), Is.True);
			Assert.That(Actor("caoutp").TraitInfoOrDefault<RepairsUnitsInfo>(), Is.Not.Null);
			Assert.That(Actor("caoutp").TraitInfoOrDefault<AutoTargetInfo>(), Is.Not.Null);
			Assert.That(Actor("caoutp").TraitInfo<RevealsShroudInfo>().Range, Is.EqualTo(WDist.FromCells(8)));
		}

		// Part 2: Live Headless OpenRA World Simulation Tests (Tick-by-Tick)
		[TestCase(TestName = "Simulation: Temporal Erase freezes, blocks damage, stacks, resets on break, and erases without death warheads")]
		public void Sim_TemporalErase_FreezesBlocksDamageStacksAndErasesWithoutDeathWarheads()
		{
			using var sim = new HeadlessSim(modData, headlessMapDir);
			var cleg1 = sim.Spawn("sim_cleg", sim.Allies, sim.Cell(4, 8));
			var cleg2 = sim.Spawn("sim_cleg", sim.Allies, sim.Cell(4, 10));
			var victim = sim.Spawn("sim_dtruck", sim.Soviets, sim.Cell(6, 8));
			var bystander = sim.Spawn("sim_tank", sim.Soviets, sim.Cell(6, 10));

			var erasable = victim.Trait<TemporalErasable>();
			var victimHp = victim.Trait<Health>();
			var bystanderHp = bystander.Trait<Health>();
			var cleg1Xp = cleg1.Trait<GainsExperience>();

			// Single beam freezes and blocks conventional damage
			var rifle = sim.World.Map.Rules.Weapons["neutronrifle"];
			HeadlessSim.FireWeaponAt(rifle, cleg1, victim);
			sim.Tick(1);

			Assert.That(erasable.IsErasing, Is.True);
			Assert.That(((IDamageModifier)erasable).GetDamageModifier(cleg1, new Damage(100)), Is.EqualTo(0));
			Assert.That(((ISpeedModifier)erasable).GetSpeedModifier(), Is.EqualTo(0));

			var hpBefore = victimHp.HP;
			victim.InflictDamage(cleg1, new Damage(500));
			Assert.That(victimHp.HP, Is.EqualTo(hpBefore), "Temporally frozen actor must be immune to conventional damage");

			// Stopping beams resets erasure progress and unfreezes target
			sim.Tick(25);
			Assert.That(erasable.IsErasing, Is.False);
			Assert.That(erasable.WarpRemaining, Is.EqualTo(erasable.MaxWarp));
			Assert.That(((IDamageModifier)erasable).GetDamageModifier(cleg1, new Damage(100)), Is.EqualTo(100));

			// Two Chrono Legionnaires stack erasure speed and erase victim cleanly without detonating demobomb
			var singleRateWarp = erasable.MaxWarp;
			HeadlessSim.FireWeaponAt(rifle, cleg1, victim);
			sim.Tick(1);
			var dropSingle = singleRateWarp - erasable.WarpRemaining;

			HeadlessSim.FireWeaponAt(rifle, cleg1, victim);
			HeadlessSim.FireWeaponAt(rifle, cleg2, victim);
			var beforeStack = erasable.WarpRemaining;
			sim.Tick(1);
			var dropStacked = beforeStack - erasable.WarpRemaining;
			Assert.That(dropStacked, Is.EqualTo(dropSingle * 2), "Two temporal beams must stack erasure rate");

			// Keep beams active until erased
			for (var t = 0; t < 300 && !victim.Disposed; t++)
			{
				if (t % 10 == 0)
				{
					HeadlessSim.FireWeaponAt(rifle, cleg1, victim);
					HeadlessSim.FireWeaponAt(rifle, cleg2, victim);
				}

				sim.Tick(1);
			}

			Assert.That(victim.Disposed, Is.True, "Victim must be disposed when warp resistance hits zero");
			Assert.That(erasable.IsTemporallyErased, Is.True);
			Assert.That(bystanderHp.HP, Is.EqualTo(bystanderHp.MaxHP), "Temporal erasure must NOT trigger Demolition Truck's FireWarheadsOnDeath");
			Assert.That(cleg1Xp.Experience, Is.GreaterThan(0), "Temporal erasure must award experience to erasing Chrono Legionnaire");
		}

		[TestCase(TestName = "Simulation: ChronoTeleport warps across explored terrain with distance-scaled phase delay")]
		public void Sim_ChronoTeleport_WarpsAcrossExploredMapAndAppliesPhaseDelay()
		{
			using var sim = new HeadlessSim(modData, headlessMapDir);
			var start = sim.Cell(4, 8);
			var dest = sim.Cell(10, 8);
			var cleg = sim.Spawn("sim_cleg", sim.Allies, start);
			HeadlessSim.ExploreAll(sim.Allies);
			sim.Tick(1);

			var order = new Order("ChronoTeleport", cleg, Target.FromCell(sim.World, dest), false);
			((IResolveOrder)cleg.Trait<ChronoTeleport>()).ResolveOrder(cleg, order);
			sim.Tick(2);

			Assert.That(cleg.Location, Is.EqualTo(dest), "Chrono Legionnaire must warp directly to destination cell");
			Assert.That(cleg.Trait<Mobile>().IsTraitPaused, Is.True, "Chrono Legionnaire must be phased-out (chronodisable) after warp");

			var expectedDelay = Math.Clamp(16 + (dest - start).Length * 6, 16, 250);
			sim.Tick(expectedDelay + 5);
			Assert.That(cleg.Trait<Mobile>().IsTraitPaused, Is.False, "Chrono Legionnaire must unfreeze once phase delay expires");
		}

		[TestCase(TestName = "Simulation: Prism Tower chains allied towers (+150% per helper) and applies support cooldown")]
		public void Sim_PrismTower_ChainsAlliedTowersAndScalesFirepower()
		{
			using var sim = new HeadlessSim(modData, headlessMapDir);
			var primary = sim.Spawn("sim_prismtower", sim.Allies, sim.Cell(6, 10));
			var helper1 = sim.Spawn("sim_prismtower", sim.Allies, sim.Cell(6, 14));
			var helper2 = sim.Spawn("sim_prismtower", sim.Allies, sim.Cell(8, 10));
			var target = sim.Spawn("sim_tank", sim.Soviets, sim.Cell(6, 6));

			var primarySupport = primary.Trait<PrismSupport>();
			var armament = primary.Trait<Armament>();
			var barrel = armament.Barrels[0];
			var t = Target.FromActor(target);

			// 1 primary + 2 allied helpers -> 100% + 2*150% = 400% firepower
			((INotifyAttack)primarySupport).PreparingAttack(primary, t, armament, barrel);
			Assert.That(primarySupport.LastSupportCount, Is.EqualTo(2));
			Assert.That(((IFirepowerModifier)primarySupport).GetFirepowerModifier(), Is.EqualTo(400));
			Assert.That(helper1.Trait<PrismSupport>().IsAvailableForSupport, Is.False);
			Assert.That(helper2.Trait<PrismSupport>().IsAvailableForSupport, Is.False);

			// Complete attack resets bonus; helpers on cooldown cannot chain again immediately
			((INotifyAttack)primarySupport).Attacking(primary, t, armament, barrel);
			Assert.That(((IFirepowerModifier)primarySupport).GetFirepowerModifier(), Is.EqualTo(100));

			((INotifyAttack)primarySupport).PreparingAttack(primary, t, armament, barrel);
			Assert.That(primarySupport.LastSupportCount, Is.EqualTo(0), "Towers on support cooldown must not chain again until cooldown finishes");
			Assert.That(((IFirepowerModifier)primarySupport).GetFirepowerModifier(), Is.EqualTo(100));

			// After 60-tick cooldown, helpers can chain again
			sim.Tick(65);
			Assert.That(helper1.Trait<PrismSupport>().IsAvailableForSupport, Is.True);
			((INotifyAttack)primarySupport).PreparingAttack(primary, t, armament, barrel);
			Assert.That(primarySupport.LastSupportCount, Is.EqualTo(2));
			Assert.That(((IFirepowerModifier)primarySupport).GetFirepowerModifier(), Is.EqualTo(400));
		}

		[TestCase(TestName = "Simulation: Prism Tank Comet dispersal damages nearby enemies without harming allies")]
		public void Sim_PrismTank_DispersalBeamsHitNearbyEnemiesNotAllies()
		{
			using var sim = new HeadlessSim(modData, headlessMapDir);
			var prism = sim.Spawn("sim_tank", sim.Allies, sim.Cell(3, 10));
			var allyNear = sim.Spawn("sim_infantry", sim.Allies, sim.Cell(8, 12));
			var primaryEnemy = sim.Spawn("sim_tank", sim.Soviets, sim.Cell(8, 10));
			var secondary1 = sim.Spawn("sim_infantry", sim.Soviets, sim.Cell(9, 10));
			var secondary2 = sim.Spawn("sim_infantry", sim.Soviets, sim.Cell(8, 8));

			var comet = sim.World.Map.Rules.Weapons["comet"];
			HeadlessSim.FireWeaponAt(comet, prism, primaryEnemy);
			sim.Tick(2);

			Assert.That(primaryEnemy.Trait<Health>().HP, Is.LessThan(primaryEnemy.Trait<Health>().MaxHP), "Primary target must take Comet damage");
			Assert.That(secondary1.Trait<Health>().HP, Is.LessThan(secondary1.Trait<Health>().MaxHP), "Secondary enemy 1 must take dispersal beam damage");
			Assert.That(secondary2.Trait<Health>().HP, Is.LessThan(secondary2.Trait<Health>().MaxHP), "Secondary enemy 2 must take dispersal beam damage");
			Assert.That(allyNear.Trait<Health>().HP, Is.EqualTo(allyNear.Trait<Health>().MaxHP), "Allied units must not be hit by Prism dispersal beams");
		}

		[TestCase(TestName = "Simulation: Crazy Ivan bombs attach to friendly and enemy actors, detonate on timer/death, and defuse cleanly")]
		public void Sim_CrazyIvan_TimedBombTravelsDetonatesAndEngineerDefuses()
		{
			using var sim = new HeadlessSim(modData, headlessMapDir);
			var ivan = sim.Spawn("sim_infantry", sim.Soviets, sim.Cell(4, 10));
			var friendlyTank = sim.Spawn("sim_tank", sim.Soviets, sim.Cell(6, 10));
			var enemyTank = sim.Spawn("sim_tank", sim.Allies, sim.Cell(10, 10));

			var bombWeapon = sim.World.Map.Rules.Weapons["ivanbomber"];

			// Attach bomb to friendly unit and let Engineer defuse it
			HeadlessSim.FireWeaponAt(bombWeapon, ivan, friendlyTank);
			sim.Tick(1);
			var friendlyBomb = friendlyTank.Trait<IvanBombable>();
			Assert.That(friendlyBomb.HasBomb, Is.True, "Crazy Ivan must be able to bomb friendly units");
			Assert.That(friendlyBomb.RemainingTicks, Is.InRange(440, 450));

			var hpBeforeDefuse = friendlyTank.Trait<Health>().HP;
			friendlyBomb.Defuse(ivan);
			sim.Tick(5);
			Assert.That(friendlyBomb.HasBomb, Is.False);
			Assert.That(friendlyTank.Trait<Health>().HP, Is.EqualTo(hpBeforeDefuse), "Defusing an Ivan bomb must not detonate it");

			// Attach bomb to enemy unit and let timer expire
			HeadlessSim.FireWeaponAt(bombWeapon, ivan, enemyTank);
			sim.Tick(1);
			Assert.That(enemyTank.Trait<IvanBombable>().HasBomb, Is.True);

			var enemyHpBefore = enemyTank.Trait<Health>().HP;
			sim.Tick(460);
			Assert.That(enemyTank.IsDead || enemyTank.Trait<Health>().HP < enemyHpBefore, Is.True, "Expired Ivan bomb must detonate and damage host");
		}

		[TestCase(TestName = "Simulation: Terror Drone infects vehicle, slows/damages, purges on repair, and re-emerges on kill")]
		public void Sim_TerrorDrone_InfectsVehicleDamagesPurgesOnRepairAndEmergesOnKill()
		{
			using var sim = new HeadlessSim(modData, headlessMapDir);
			var drone1 = sim.Spawn("sim_drone", sim.Soviets, sim.Cell(4, 8));
			var tank1 = sim.Spawn("sim_tank", sim.Allies, sim.Cell(6, 8));
			var engineerIfv = sim.Spawn("sim_tank", sim.Allies, sim.Cell(8, 8));
			var infectWeapon = sim.World.Map.Rules.Weapons["droneinfect"];

			// Infect tank1
			HeadlessSim.FireWeaponAt(infectWeapon, drone1, tank1);
			sim.Tick(2);

			var host1 = tank1.Trait<Parasiteable>();
			Assert.That(host1.IsParasitized, Is.True);
			Assert.That(host1.ParasiteType, Is.EqualTo("TerrorDrone"));
			Assert.That(drone1.IsInWorld, Is.False, "Attached Terror Drone must enter host and leave world");
			Assert.That(((ISpeedModifier)host1).GetSpeedModifier(), Is.EqualTo(50), "Infected vehicle must be slowed to 50%");

			var hpAfterInitialBite = tank1.Trait<Health>().HP;
			Assert.That(hpAfterInitialBite, Is.LessThan(tank1.Trait<Health>().MaxHP), "Initial Terror Drone bite must damage vehicle");

			// External repair (RepairBullet RemoveParasiteWarhead / negative damage) kills drone and cures vehicle
			var repairWeapon = sim.World.Map.Rules.Weapons["repairbullet"];
			HeadlessSim.FireWeaponAt(repairWeapon, engineerIfv, tank1);
			sim.Tick(2);

			Assert.That(host1.IsParasitized, Is.False, "Repair must purge Terror Drone");
			Assert.That(drone1.IsDead || drone1.Disposed, Is.True, "Purged Terror Drone must be killed");

			// Second scenario: drone finishes off a fragile vehicle and re-emerges alive
			var drone2 = sim.Spawn("sim_drone", sim.Soviets, sim.Cell(4, 14));
			var weakTank = sim.Spawn("sim_tank", sim.Allies, sim.Cell(6, 14));
			weakTank.InflictDamage(drone2, new Damage(weakTank.Trait<Health>().MaxHP - 40));

			HeadlessSim.FireWeaponAt(infectWeapon, drone2, weakTank);
			sim.Tick(5);

			Assert.That(weakTank.IsDead, Is.True, "Terror Drone must destroy damaged vehicle");
			Assert.That(drone2.IsDead, Is.False, "Terror Drone must survive killing its host");
			Assert.That(drone2.IsInWorld, Is.True, "Terror Drone must re-emerge into world after killing host");
		}

		[TestCase(TestName = "Simulation: Giant Squid grapples and paralyzes ship, Dolphin SonicZapDetach frees ship safely")]
		public void Sim_GiantSquid_GrapplesParalyzesShipAndDolphinDetaches()
		{
			using var sim = new HeadlessSim(modData, headlessMapDir);
			var squid = sim.Spawn("sim_squid", sim.Soviets, sim.Cell(16, 10));
			var ship = sim.Spawn("sim_ship", sim.Allies, sim.Cell(17, 10));
			var dolphin = sim.Spawn("sim_dolphin", sim.Allies, sim.Cell(18, 10));

			var grabWeapon = sim.World.Map.Rules.Weapons["squidgrab"];
			HeadlessSim.FireWeaponAt(grabWeapon, squid, ship);
			sim.Tick(2);

			var host = ship.Trait<Parasiteable>();
			Assert.That(host.IsParasitized, Is.True);
			Assert.That(host.ParasiteType, Is.EqualTo("GiantSquid"));
			Assert.That(((ISpeedModifier)host).GetSpeedModifier(), Is.EqualTo(0), "Grappled ship must be paralyzed");
			Assert.That(squid.IsInWorld, Is.False);

			var shipHpBeforeDetach = ship.Trait<Health>().HP;
			var squidHpBeforeDetach = squid.Trait<Health>().HP;

			// Allied Dolphin fires SonicZapDetach to free allied ship
			var detachWeapon = sim.World.Map.Rules.Weapons["soniczapdetach"];
			HeadlessSim.FireWeaponAt(detachWeapon, dolphin, ship);
			sim.Tick(2);

			Assert.That(host.IsParasitized, Is.False, "SonicZapDetach must release Giant Squid from allied ship");
			Assert.That(ship.Trait<Health>().HP, Is.EqualTo(shipHpBeforeDetach), "SonicZapDetach must not harm the allied ship");
			Assert.That(squid.IsInWorld, Is.True, "Released Giant Squid must return to world");
			Assert.That(squid.Trait<Health>().HP, Is.EqualTo(squidHpBeforeDetach - 50), "Released Giant Squid must take 50 sonic damage");
		}

		[TestCase(TestName = "Simulation: V3 and Dreadnought spawn interceptable ballistic missiles, regenerate post-impact, and upgrade when Elite")]
		public void Sim_V3AndDreadnought_SpawnInterceptableMissilesAndUpgradeOnElite()
		{
			using var sim = new HeadlessSim(modData, headlessMapDir);
			var v3 = sim.Spawn("sim_v3", sim.Soviets, sim.Cell(4, 12));
			var target = sim.Spawn("sim_tank", sim.Allies, sim.Cell(10, 12));
			var spawner = v3.Trait<MissileSpawnerParent>();
			var arm = v3.Trait<Armament>();

			Assert.That(spawner.LoadedMissiles, Is.EqualTo(1));

			// Launch V3 rocket and let it complete tilt (60t) + flight to target
			((INotifyAttack)spawner).Attacking(v3, Target.FromActor(target), arm, arm.Barrels[0]);
			sim.Tick(1);
			Assert.That(spawner.LoadedMissiles, Is.EqualTo(0));

			var rocket = sim.World.Actors.FirstOrDefault(a => a.Info.Name == "sim_v3rocket");
			Assert.That(rocket, Is.Not.Null, "V3 launch must spawn an interceptable missile actor in world");

			var targetHpBefore = target.Trait<Health>().HP;
			sim.Tick(260);
			Assert.That(rocket.Disposed, Is.True, "Rocket must dispose after detonating");
			Assert.That(target.Trait<Health>().HP, Is.LessThan(targetHpBefore), "V3 impact must damage target");
			Assert.That(spawner.LoadedMissiles, Is.EqualTo(0), "V3 must not finish 400-tick post-impact regen yet");

			// Wait for V3 post-impact regeneration (400 ticks)
			sim.Tick(405);
			Assert.That(spawner.LoadedMissiles, Is.EqualTo(1), "V3 missile must regenerate after post-impact RegenTicks");

			// Launch second rocket and shoot it down mid-flight -> target takes ZERO damage
			var targetHpBeforeIntercept = target.Trait<Health>().HP;
			((INotifyAttack)spawner).Attacking(v3, Target.FromActor(target), arm, arm.Barrels[0]);
			sim.Tick(70);
			var rocket2 = sim.World.Actors.First(a => a.Info.Name == "sim_v3rocket" && !a.Disposed);
			rocket2.Kill(target);
			sim.Tick(200);
			Assert.That(target.Trait<Health>().HP, Is.EqualTo(targetHpBeforeIntercept), "Shot-down V3 rocket must not detonate on target");

			// Dreadnought launches 2 missiles: must NOT regenerate while missiles are preparing/in-flight,
			// and must regenerate each slot 80 ticks AFTER its missile detonates or is destroyed.
			var dred = sim.Spawn("sim_dred", sim.Soviets, sim.Cell(18, 12));
			var dredSpawner = dred.Trait<MissileSpawnerParent>();
			var dredArm = dred.Trait<Armament>();
			Assert.That(dredSpawner.LoadedMissiles, Is.EqualTo(2));
			((INotifyAttack)dredSpawner).Attacking(dred, Target.FromActor(target), dredArm, dredArm.Barrels[0]);
			((INotifyAttack)dredSpawner).Attacking(dred, Target.FromActor(target), dredArm, dredArm.Barrels[0]);
			sim.Tick(1);
			Assert.That(dredSpawner.LoadedMissiles, Is.EqualTo(0));
			Assert.That(sim.World.Actors.Count(a => a.Info.Name == "sim_dmisl" && !a.Disposed), Is.EqualTo(2));

			// Still preparing/flying past 85 ticks -> retail SpawnManager does NOT regenerate until detonation
			sim.Tick(90);
			Assert.That(dredSpawner.LoadedMissiles, Is.EqualTo(0),
				"Dreadnought must not regenerate missile slots while missiles are still preparing or in flight");

			// Let missiles finish flight and detonate, then wait 80-tick post-impact regen
			sim.Tick(130);
			Assert.That(sim.World.Actors.Count(a => a.Info.Name == "sim_dmisl" && !a.Disposed), Is.EqualTo(0));
			sim.Tick(85);
			Assert.That(dredSpawner.LoadedMissiles, Is.EqualTo(2),
				"Dreadnought must regenerate both missile slots 80 ticks after their missiles detonate");
		}

		[TestCase(TestName = "Simulation: Dreadnought retail parity (blast radius, launch abort, VeteranROF non-scaling, and AA interception)")]
		public void Sim_Dreadnought_RetailParity_SplashRadiusTimingAndAAInterception()
		{
			// 1. Verify real RA2 rules and weapon parity values
			var dredImpact = Weapon("DredImpact").Warheads.OfType<SpreadDamageWarhead>().First();
			var dredEliteImpact = Weapon("DredEliteImpact").Warheads.OfType<SpreadDamageWarhead>().First();
			var v3Impact = Weapon("V3Impact").Warheads.OfType<SpreadDamageWarhead>().First();
			var v3EliteImpact = Weapon("V3EliteImpact").Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(dredImpact.Range[^1], Is.LessThanOrEqualTo(new WDist(1537)), "DMISLWH max splash radius must match retail 1.5 cells");
			Assert.That(dredEliteImpact.Range[^1], Is.LessThanOrEqualTo(new WDist(3073)), "DMISLEWH max splash radius must match retail 3.0 cells");
			Assert.That(v3Impact.Range[^1], Is.LessThanOrEqualTo(new WDist(1025)), "V3WH max splash radius must match retail 1.0 cell");
			Assert.That(v3EliteImpact.Range[^1], Is.LessThanOrEqualTo(new WDist(2049)), "V3EWH max splash radius must match retail 2.0 cells");

			var dmislBallistic = Actor("dmisl").TraitInfo<SpawnedBallisticMissileInfo>();
			Assert.That(dmislBallistic.PauseTicks, Is.EqualTo(20));
			Assert.That(dmislBallistic.TiltTicks, Is.EqualTo(60));
			Assert.That(dmislBallistic.Speed, Is.EqualTo(205));
			Assert.That(dmislBallistic.CruiseAltitude, Is.EqualTo(3072));
			Assert.That(Actor("dred").TraitInfo<AutoTargetInfo>().ScanRadius, Is.EqualTo(10));

			var patriotMissile = (OpenRA.Mods.Common.Projectiles.MissileInfo)Weapon("RedEye2").Projectile;
			var medusaMissile = (OpenRA.Mods.Common.Projectiles.MissileInfo)Weapon("Medusa").Projectile;
			var medusaEliteMissile = (OpenRA.Mods.Common.Projectiles.MissileInfo)Weapon("MedusaE").Projectile;
			Assert.That(Weapon("RedEye2").ReloadDelay, Is.EqualTo(55));
			Assert.That(patriotMissile.Speed.Length, Is.GreaterThanOrEqualTo(400));
			Assert.That(patriotMissile.LockOnProbability, Is.EqualTo(100));
			Assert.That(medusaMissile.Speed.Length, Is.GreaterThanOrEqualTo(480));
			Assert.That(medusaMissile.LockOnProbability, Is.EqualTo(100));
			Assert.That(medusaEliteMissile.Speed.Length, Is.GreaterThanOrEqualTo(600));

			using var sim = new HeadlessSim(modData, headlessMapDir);

			// 2. Blast radius check: DredImpact hits at 1c but NOT at 3c; DredEliteImpact hits at 2c but NOT at 4c
			var shooter = sim.Spawn("sim_dred", sim.Soviets, sim.Cell(18, 4));
			var impactCell = sim.Cell(6, 6);
			var nearTarget = sim.Spawn("sim_tank", sim.Allies, sim.Cell(7, 6));
			var farTarget = sim.Spawn("sim_tank", sim.Allies, sim.Cell(9, 6));
			var nearHp = nearTarget.Trait<Health>().HP;
			var farHp = farTarget.Trait<Health>().HP;
			var dredWeapon = sim.World.Map.Rules.Weapons["dredimpact"];
			dredWeapon.Impact(Target.FromCell(sim.World, impactCell), new WarheadArgs
			{
				Weapon = dredWeapon,
				Source = sim.World.Map.CenterOfCell(impactCell),
				SourceActor = shooter,
				WeaponTarget = Target.FromCell(sim.World, impactCell),
				ImpactPosition = sim.World.Map.CenterOfCell(impactCell)
			});
			Assert.That(nearTarget.Trait<Health>().HP, Is.LessThan(nearHp), "DredImpact must damage unit 1 cell away");
			Assert.That(farTarget.Trait<Health>().HP, Is.EqualTo(farHp), "DredImpact must NOT damage unit 3 cells away (retail CellSpread=1.5)");

			var eliteNear = sim.Spawn("sim_tank", sim.Allies, sim.Cell(8, 10));
			var eliteFar = sim.Spawn("sim_tank", sim.Allies, sim.Cell(10, 10));
			var eliteNearHp = eliteNear.Trait<Health>().HP;
			var eliteFarHp = eliteFar.Trait<Health>().HP;
			var eliteImpactCell = sim.Cell(6, 10);
			var dredEliteWeapon = sim.World.Map.Rules.Weapons["dredeliteimpact"];
			dredEliteWeapon.Impact(Target.FromCell(sim.World, eliteImpactCell), new WarheadArgs
			{
				Weapon = dredEliteWeapon,
				Source = sim.World.Map.CenterOfCell(eliteImpactCell),
				SourceActor = shooter,
				WeaponTarget = Target.FromCell(sim.World, eliteImpactCell),
				ImpactPosition = sim.World.Map.CenterOfCell(eliteImpactCell)
			});
			Assert.That(eliteNear.Trait<Health>().HP, Is.LessThan(eliteNearHp), "DredEliteImpact must damage unit 2 cells away");
			Assert.That(eliteFar.Trait<Health>().HP, Is.EqualTo(eliteFarHp), "DredEliteImpact must NOT damage unit 4 cells away (retail CellSpread=3.0)");

			// 3. Killing launcher during Pause+Tilt aborts unlaunched missile cleanly
			var abortDred = sim.Spawn("sim_dred", sim.Soviets, sim.Cell(19, 14));
			var abortTarget = sim.Spawn("sim_tank", sim.Allies, sim.Cell(6, 14));
			var abortTargetHp = abortTarget.Trait<Health>().HP;
			var abortSpawner = abortDred.Trait<MissileSpawnerParent>();
			var abortArm = abortDred.Trait<Armament>();
			((INotifyAttack)abortSpawner).Attacking(abortDred, Target.FromActor(abortTarget), abortArm, abortArm.Barrels[0]);
			sim.Tick(20);
			abortDred.Kill(abortTarget);
			sim.Tick(220);
			Assert.That(abortTarget.Trait<Health>().HP, Is.EqualTo(abortTargetHp),
				"Missile still preparing on deck must abort without detonating when its Dreadnought is destroyed");

			// 4. Elite Dreadnought SpawnRegenRate stays at full 80 ticks (VeteranROF does NOT shorten RegenTicks)
			var eliteDred = sim.Spawn("sim_dred", sim.Soviets, sim.Cell(19, 17));
			eliteDred.Trait<GainsExperience>().GiveLevels(2, true);
			var eliteSpawner = eliteDred.Trait<MissileSpawnerParent>();
			var eliteArm = eliteDred.Trait<Armament>();
			((INotifyAttack)eliteSpawner).Attacking(eliteDred, Target.FromActor(abortTarget), eliteArm, eliteArm.Barrels[0]);
			sim.Tick(2);
			var eliteMissile = sim.World.Actors.First(a => a.Info.Name == "sim_dmisl" && !a.Disposed);
			eliteMissile.Kill(abortTarget);
			sim.Tick(60);
			Assert.That(eliteSpawner.LoadedMissiles, Is.EqualTo(1),
				"Elite Dreadnought must NOT regenerate before full 80-tick retail SpawnRegenRate");
			sim.Tick(25);
			Assert.That(eliteSpawner.LoadedMissiles, Is.EqualTo(2),
				"Elite Dreadnought must finish regenerating after 80 ticks");

			// 5. Aegis Cruiser (Medusa) reliably intercepts a full 2-missile Dreadnought salvo in flight
			var aegisDred = sim.Spawn("sim_dred", sim.Soviets, sim.Cell(20, 19));
			var aegis = sim.Spawn("sim_aegis", sim.Allies, sim.Cell(14, 19));
			var protectedTarget = sim.Spawn("sim_tank", sim.Allies, sim.Cell(4, 19));
			var protectedHp = protectedTarget.Trait<Health>().HP;
			var aegisDredSpawner = aegisDred.Trait<MissileSpawnerParent>();
			var aegisDredArm = aegisDred.Trait<Armament>();
			((INotifyAttack)aegisDredSpawner).Attacking(aegisDred, Target.FromActor(protectedTarget), aegisDredArm, aegisDredArm.Barrels[0]);
			sim.Tick(12);
			((INotifyAttack)aegisDredSpawner).Attacking(aegisDred, Target.FromActor(protectedTarget), aegisDredArm, aegisDredArm.Barrels[0]);
			sim.Tick(260);
			Assert.That(aegis.IsDead, Is.False);
			Assert.That(protectedTarget.Trait<Health>().HP, Is.EqualTo(protectedHp),
				"Aegis Cruiser with retail Medusa speed/homing must shoot down both Dreadnought missiles before impact");

			// 6. Patriot Missile (RedEye2) intercepts incoming Dreadnought missile in flight
			var patDred = sim.Spawn("sim_dred", sim.Soviets, sim.Cell(20, 2));
			var patriot = sim.Spawn("sim_patriot", sim.Allies, sim.Cell(10, 2));
			var patTarget = sim.Spawn("sim_tank", sim.Allies, sim.Cell(3, 2));
			var patTargetHp = patTarget.Trait<Health>().HP;
			var patSpawner = patDred.Trait<MissileSpawnerParent>();
			var patArm = patDred.Trait<Armament>();
			((INotifyAttack)patSpawner).Attacking(patDred, Target.FromActor(patTarget), patArm, patArm.Barrels[0]);
			sim.Tick(260);
			Assert.That(patriot.IsDead, Is.False);
			Assert.That(patTarget.Trait<Health>().HP, Is.EqualTo(patTargetHp),
				"Patriot Missile with retail RedEye2 speed/homing must intercept incoming Dreadnought missile before impact");
		}

		[TestCase(TestName = "Simulation: Iron Curtain protects vehicles, purges Terror Drones, and fries infantry and organic sea creatures")]
		public void Sim_IronCurtain_ProtectsVehiclesPurgesDroneAndFriesInfantryAndOrganic()
		{
			using var sim = new HeadlessSim(modData, headlessMapDir);
			var device = sim.Spawn("sim_ironcurtain", sim.Soviets, sim.Cell(3, 6));
			var center = sim.Cell(7, 10);
			var tank = sim.Spawn("sim_tank", sim.Soviets, center);
			var drone = sim.Spawn("sim_drone", sim.Allies, center + new CVec(-1, 0));
			var friendlyInf = sim.Spawn("sim_infantry", sim.Soviets, center + new CVec(0, 1));
			var enemyInf = sim.Spawn("sim_infantry", sim.Allies, center + new CVec(1, 0));
			var waterCell = sim.Cell(17, 10);
			var dolphin = sim.Spawn("sim_dolphin", sim.Allies, waterCell);

			// Infect tank with enemy Terror Drone first
			HeadlessSim.FireWeaponAt(sim.World.Map.Rules.Weapons["droneinfect"], drone, tank);
			sim.Tick(2);
			Assert.That(tank.Trait<Parasiteable>().IsParasitized, Is.True);

			// Activate Iron Curtain centered on tank
			var power = device.Trait<IronCurtainPower>();
			var manager = sim.Soviets.PlayerActor.Trait<SupportPowerManager>();
			power.Activate(device, new Order("IronCurtain", device, Target.FromCell(sim.World, center), false), manager);
			sim.Tick(2);

			// Tank is invulnerable and drone is purged
			Assert.That(tank.Trait<Parasiteable>().IsParasitized, Is.False, "Iron Curtain must purge Terror Drone");
			var tankHp = tank.Trait<Health>().HP;
			tank.InflictDamage(enemyInf, new Damage(500));
			Assert.That(tank.Trait<Health>().HP, Is.EqualTo(tankHp), "Iron Curtained tank must take 0 damage");

			// Friendly and enemy infantry inside 3x3 are fried
			Assert.That(friendlyInf.IsDead, Is.True, "Iron Curtain must fry friendly infantry");
			Assert.That(enemyInf.IsDead, Is.True, "Iron Curtain must fry enemy infantry");

			// Organic sea creature (Dolphin) is also fried
			power.Activate(device, new Order("IronCurtain", device, Target.FromCell(sim.World, waterCell), false), manager);
			sim.Tick(2);
			Assert.That(dolphin.IsDead, Is.True, "Iron Curtain must fry organic Dolphin");
		}

		[TestCase(TestName = "Simulation: Chronosphere warps tanks, kills infantry, spares Chrono infantry, and drowns invalid terrain")]
		public void Sim_Chronosphere_WarpsTankKillsInfantryAndDrownsInvalidTerrain()
		{
			using var sim = new HeadlessSim(modData, headlessMapDir);
			HeadlessSim.ExploreAll(sim.Allies);

			var sphere = sim.Spawn("sim_chronosphere", sim.Allies, sim.Cell(3, 6));
			var power = sphere.Trait<RA2ChronoshiftPower>();
			var manager = sim.Allies.PlayerActor.Trait<SupportPowerManager>();

			// 1) Tank + regular infantry + Chrono Legionnaire shifted from srcCenter to dstCenter (clear land)
			var srcCenter = sim.Cell(5, 10);
			var dstCenter = sim.Cell(9, 10);
			var tank = sim.Spawn("sim_tank", sim.Allies, srcCenter);
			var gi = sim.Spawn("sim_infantry", sim.Allies, srcCenter + new CVec(0, 1));
			var cleg = sim.Spawn("sim_cleg", sim.Allies, srcCenter + new CVec(1, 0));

			power.Activate(sphere, new Order("Chronoshift", sphere, Target.FromCell(sim.World, dstCenter), false) { ExtraLocation = srcCenter }, manager);
			sim.Tick(2);

			Assert.That(tank.Location, Is.EqualTo(dstCenter), "Tank must warp to destination");
			Assert.That(tank.IsDead, Is.False);
			Assert.That(gi.IsDead, Is.True, "Regular infantry must die when Chronoshifted");
			Assert.That(cleg.IsDead, Is.False, "Chrono Legionnaire must survive Chronosphere");
			Assert.That(cleg.Location, Is.EqualTo(dstCenter + new CVec(1, 0)));

			// 2) Tank shifted into Water drowns immediately
			var waterDst = sim.Cell(18, 10);
			power.Activate(sphere, new Order("Chronoshift", sphere, Target.FromCell(sim.World, waterDst), false) { ExtraLocation = dstCenter }, manager);
			sim.Tick(2);
			Assert.That(tank.IsDead, Is.True, "Ground vehicle Chronoshifted into Water must be destroyed");

			// 3) Ship shifted onto Clear land is destroyed
			var shipSrc = sim.Cell(18, 14);
			var landDst = sim.Cell(6, 14);
			var ship = sim.Spawn("sim_ship", sim.Soviets, shipSrc);
			power.Activate(sphere, new Order("Chronoshift", sphere, Target.FromCell(sim.World, landDst), false) { ExtraLocation = shipSrc }, manager);
			sim.Tick(2);
			Assert.That(ship.IsDead, Is.True, "Ship Chronoshifted onto dry land must be destroyed");
		}

		[TestCase(TestName = "Simulation: Weather Control waits Deferment, darkens WeatherPaletteEffect, and strikes target")]
		public void Sim_WeatherControl_DefermentDarkensPaletteAndStrikes()
		{
			using var sim = new HeadlessSim(modData, headlessMapDir);
			var weather = sim.Spawn("sim_weather", sim.Allies, sim.Cell(3, 6));
			var targetCell = sim.Cell(8, 12);
			var target = sim.Spawn("sim_tank", sim.Soviets, targetCell);
			var power = weather.Trait<WeatherControlSupportPower>();
			var manager = sim.Allies.PlayerActor.Trait<SupportPowerManager>();
			var palette = sim.World.WorldActor.Trait<WeatherPaletteEffect>();

			power.Activate(weather, new Order("WeatherControl", weather, Target.FromCell(sim.World, targetCell), false), manager);
			sim.Tick(2);

			Assert.That(power.IsStormActive, Is.True);
			Assert.That(palette.IsActive, Is.True, "WeatherPaletteEffect must activate immediately on launch");

			// During deferment (20 ticks in test config), target takes no damage yet
			var hpBefore = target.Trait<Health>().HP;
			sim.Tick(10);
			Assert.That(target.Trait<Health>().HP, Is.EqualTo(hpBefore), "No lightning strikes should land during Deferment");

			// After deferment (20 ticks) + bolt delay (56 ticks) passes, lightning strikes deal damage
			sim.Tick(90);
			Assert.That(target.IsDead || target.Trait<Health>().HP < hpBefore, Is.True, "Lightning strikes must damage targets after Deferment");
		}

		[TestCase(TestName = "Simulation: Urban garrisoning claims building, resists radiation inside, evacuates on critical damage or destruction")]
		public void Sim_Garrison_EnterEvacuateRadiationAndDogClear()
		{
			using var sim = new HeadlessSim(modData, headlessMapDir);
			var b1Cell = sim.Cell(6, 10);
			var building = sim.Spawn("sim_garrison", sim.Neutral, b1Cell);
			var gi1 = sim.Spawn("sim_gi", sim.Allies, sim.Cell(5, 10));
			var gi2 = sim.Spawn("sim_gi", sim.Allies, sim.Cell(5, 11));
			var garrison = building.Trait<Garrisonable>();

			// Simultaneous multi-unit entry on same tick -> building changes owner to Allies
			Assert.That(garrison.Enter(gi1), Is.True);
			sim.World.AddFrameEndTask(w => w.Remove(gi1));
			Assert.That(garrison.Enter(gi2), Is.True);
			sim.World.AddFrameEndTask(w => w.Remove(gi2));
			sim.Tick(2);

			Assert.That(garrison.OccupantCount, Is.EqualTo(2));
			Assert.That(building.Owner, Is.EqualTo(sim.Allies));
			Assert.That(gi1.IsInWorld, Is.False);

			// Retail parity: radiation on a garrisoned building does NOT kill or evict occupants inside
			var radLayer = sim.World.WorldActor.Trait<TintedCellsLayer>();
			radLayer.IncreaseLevel(b1Cell, 500, 500);
			sim.Tick(4);
			Assert.That(garrison.OccupantCount, Is.EqualTo(2), "Retail RA2/YR radiation must not kill occupants inside a garrisoned building");
			Assert.That(gi1.IsDead || gi2.IsDead, Is.False);

			// Manual evacuation returns occupants alive and reverts building to Neutral
			garrison.Evacuate();
			sim.Tick(2);
			Assert.That(garrison.OccupantCount, Is.EqualTo(0));
			Assert.That(building.Owner, Is.EqualTo(sim.Neutral), "Abandoned garrison must revert to Neutral");

			// Re-garrison a fresh building to verify KillOccupants API (e.g. custom mod Assaulter)
			var building2 = sim.Spawn("sim_garrison", sim.Neutral, sim.Cell(9, 10));
			var gi3 = sim.Spawn("sim_gi", sim.Allies, sim.Cell(8, 10));
			var dog = sim.Spawn("sim_dog", sim.Soviets, sim.Cell(10, 10));
			var garrison2 = building2.Trait<Garrisonable>();
			Assert.That(garrison2.Enter(gi3), Is.True);
			sim.World.AddFrameEndTask(w => w.Remove(gi3));
			sim.Tick(2);
			Assert.That(garrison2.OccupantCount, Is.EqualTo(1));

			garrison2.KillOccupants(dog, new BitSet<DamageType>("BulletDeath"));
			sim.Tick(2);
			Assert.That(garrison2.OccupantCount, Is.EqualTo(0));
			Assert.That(gi3.IsDead, Is.True);

			// Critical building damage auto-evacuates occupants alive
			var building3 = sim.Spawn("sim_garrison", sim.Neutral, sim.Cell(9, 14));
			var gi4 = sim.Spawn("sim_gi", sim.Allies, sim.Cell(8, 14));
			var garrison3 = building3.Trait<Garrisonable>();
			Assert.That(garrison3.Enter(gi4), Is.True);
			sim.World.AddFrameEndTask(w => w.Remove(gi4));
			sim.Tick(2);

			building3.InflictDamage(dog, new Damage(building3.Trait<Health>().MaxHP - 50));
			sim.Tick(2);
			Assert.That(garrison3.OccupantCount, Is.EqualTo(0), "Critical damage must auto-evacuate garrison occupants");
			Assert.That(gi4.IsDead, Is.False, "Evacuated occupants must survive critical damage");
			Assert.That(gi4.IsInWorld, Is.True);
		}

		[TestCase(TestName = "Simulation: Psychic Sensor strips enemy Spy disguise while leaving allies disguised")]
		public void Sim_PsychicSensor_RevealsDisguisedSpy()
		{
			using var sim = new HeadlessSim(modData, headlessMapDir);
			var sensor = sim.Spawn("sim_sensor", sim.Soviets, sim.Cell(5, 10));
			var enemySpy = sim.Spawn("sim_spy", sim.Allies, sim.Cell(8, 10));
			var alliedSpy = sim.Spawn("sim_spy", sim.Soviets, sim.Cell(8, 12));
			var disguiseTarget = sim.Spawn("sim_gi", sim.Soviets, sim.Cell(4, 10));

			enemySpy.Trait<Disguise>().DisguiseAs(disguiseTarget);
			alliedSpy.Trait<Disguise>().DisguiseAs(disguiseTarget);
			Assert.That(enemySpy.Trait<Disguise>().Disguised, Is.True);
			Assert.That(alliedSpy.Trait<Disguise>().Disguised, Is.True);

			sim.Tick(15);
			Assert.That(enemySpy.Trait<Disguise>().Disguised, Is.False, "Psychic Sensor must strip disguise from hostile Spy within range");
			Assert.That(alliedSpy.Trait<Disguise>().Disguised, Is.True, "Psychic Sensor must not strip disguise from friendly Spy");
		}

		[TestCase(TestName = "Simulation: Radiation damages infantry and vehicles by armor multiplier while sparing immune actors")]
		public void Sim_Radiation_DamagesInfantryAndVehiclesRespectingArmorAndImmunity()
		{
			using var sim = new HeadlessSim(modData, headlessMapDir);
			var c1 = sim.Cell(4, 14);
			var c2 = sim.Cell(5, 14);
			var c3 = sim.Cell(6, 14);
			var c4 = sim.Cell(7, 14);
			var inf = sim.Spawn("sim_infantry", sim.Allies, c1);
			var heavyTank = sim.Spawn("sim_tank", sim.Allies, c2);
			var drone = sim.Spawn("sim_drone", sim.Soviets, c3);
			var desolator = sim.Spawn("sim_deso", sim.Soviets, c4);

			var radLayer = sim.World.WorldActor.Trait<TintedCellsLayer>();
			radLayer.IncreaseLevel(c1, 500, 500);
			radLayer.IncreaseLevel(c2, 500, 500);
			radLayer.IncreaseLevel(c3, 500, 500);
			radLayer.IncreaseLevel(c4, 500, 500);

			sim.Tick(20);

			var infLoss = inf.IsDead ? 100 : inf.Trait<Health>().MaxHP - inf.Trait<Health>().HP;
			var tankLoss = heavyTank.Trait<Health>().MaxHP - heavyTank.Trait<Health>().HP;
			var droneLoss = drone.Trait<Health>().MaxHP - drone.Trait<Health>().HP;
			var desoLoss = desolator.Trait<Health>().MaxHP - desolator.Trait<Health>().HP;

			Assert.That(infLoss, Is.GreaterThan(tankLoss), "Infantry (100% armor mod) must take more radiation damage than Heavy tank (10%)");
			Assert.That(tankLoss, Is.GreaterThan(0), "Vehicles must take radiation damage in RA2");
			Assert.That(droneLoss, Is.EqualTo(0), "Terror Drone (Drone: 0) must be immune to radiation");
			Assert.That(desoLoss, Is.EqualTo(0), "Desolator (ImmuneToRadiation) must be immune to radiation");
		}

		[TestCase(TestName = "Simulation: 3-tier veterancy progresses at 300/600 and elite self-heal only runs at rank-elite")]
		public void Sim_Veterancy_EliteSelfHealAndRankProgression()
		{
			using var sim = new HeadlessSim(modData, headlessMapDir);
			var tank = sim.Spawn("sim_tank", sim.Allies, sim.Cell(5, 16));
			var attacker = sim.Spawn("sim_infantry", sim.Soviets, sim.Cell(6, 16));
			var exp = tank.Trait<GainsExperience>();
			var hp = tank.Trait<Health>();

			// Damage tank and promote to Veteran (Level 1 = 300% of Cost=100 -> 30000 XP)
			tank.InflictDamage(attacker, new Damage(50));
			exp.GiveExperience(30000, silent: true);
			Assert.That(exp.Level, Is.EqualTo(1));

			var hpAtVeteran = hp.HP;
			sim.Tick(250);
			Assert.That(hp.HP, Is.EqualTo(hpAtVeteran), "Veteran tank must NOT trigger elite self-heal");

			// Promote to Elite (Level 2 = 600% of Cost=100 -> +30000 XP)
			exp.GiveExperience(30000, silent: true);
			Assert.That(exp.Level, Is.EqualTo(2));

			sim.Tick(250);
			Assert.That(hp.HP, Is.GreaterThan(hpAtVeteran), "Elite tank MUST self-heal via ChangesHealth@ELITE");
		}

		[TestCase(TestName = "Simulation: CarrierParent replenishes destroyed child aircraft during ITick without crashing TraitDictionary")]
		public void Sim_CarrierParent_ReplenishDuringTickDoesNotCrash()
		{
			using var sim = new HeadlessSim(modData, headlessMapDir);
			var carrier = sim.Spawn("sim_carrier", sim.Allies, sim.Cell(18, 10));
			var carrierParent = carrier.Trait<CarrierParent>();
			Assert.That(carrierParent.GetChildrenInsideCount(), Is.EqualTo(3), "Carrier should start with 3 child aircraft inside");

			var childEntriesField = typeof(BaseSpawnerParent).GetField("ChildEntries", BindingFlags.Instance | BindingFlags.NonPublic);
			Assert.That(childEntriesField, Is.Not.Null);
			var childEntries = (BaseSpawnerChildEntry[])childEntriesField.GetValue(carrierParent);
			Assert.That(childEntries, Is.Not.Null);
			Assert.That(childEntries.Length, Is.EqualTo(3));

			// Destroy one child aircraft so CarrierParent schedules regeneration on ITick.
			var firstChild = childEntries[0].Actor;
			Assert.That(firstChild, Is.Not.Null);
			firstChild.Kill(carrier);
			sim.Tick(1);
			Assert.That(carrierParent.GetChildrenInsideCount(), Is.EqualTo(2));

			// Advance past RespawnTicks (15) so CarrierParent.Tick -> Replenish -> World.CreateActor(false, ...) executes mid-ITick.
			Assert.DoesNotThrow(() => sim.Tick(25));
			Assert.That(carrierParent.GetChildrenInsideCount(), Is.EqualTo(3), "Carrier must replenish destroyed child aircraft cleanly during ITick");
		}

		// Minimal Zero-Asset Headless Simulation Harness
		sealed class HeadlessSim : IDisposable
		{
			const string HeadlessPlayersYaml = @"
PlayerReference@Neutral:
	Name: Neutral
	OwnsWorld: True
	NonCombatant: True
	Faction: allies
PlayerReference@Allies:
	Name: Allies
	Playable: False
	Faction: america
	Enemies: Soviets
PlayerReference@Soviets:
	Name: Soviets
	Playable: False
	Faction: russia
	Enemies: Allies
";

			const string HeadlessRulesYaml = @"
World:
	-TerrainRenderer:
	-VoxelCache:
	-ModelRenderer:
	-ResourceRenderer:
	-ShroudRenderer:
	-TerrainGeometryOverlay:
	-OrderEffects:
	-RadarPings:
	-StartGameNotification:
	-MusicPlaylist:
	-CrateSpawner:
	-RA2SpawnStartingUnits:
	-SpawnMapActors:
	-LoadWidgetAtGameStart:
	-ColorPickerManager:
	-TimeLimitManager:
	-ObjectivesPanel:
	-DebugVisualizations:
	-CustomTerrainDebugOverlay:
	-WarheadDebugOverlay:
	-RA2SmudgeLayer:
	-PathFinderOverlay:
	-HierarchicalPathFinderOverlay:
	-MenuPostProcessEffect:
	-FlashPostProcessEffect@NUKE:
	-PaletteFromFile@terrain-temperate:
	-PaletteFromFile@terrain-snow:
	-PaletteFromFile@terrain-urban:
	-PlayerColorPalette:
	-PaletteFromFile@playertem:
	-PaletteFromFile@temperatecity:
	-PaletteFromFile@snowcity:
	-PaletteFromFile@urbancity:
	-PaletteFromFile@temperateliberty:
	-PaletteFromFile@snowliberty:
	-PaletteFromFile@urbanliberty:
	-PaletteFromFile@outpost-rubble:
	-PaletteFromFile@playerurb:
	-PaletteFromFile@playersno:
	-PaletteFromPaletteWithAlpha@terrainalpha:
	-PaletteFromFile@chrome:
	-PaletteFromFile@ts-chrome:
	-PaletteFromPng@cameo-chevron:
	-PaletteFromFile@pips:
	-PaletteFromFile@ra:
	-PaletteFromFile@effect:
	-PaletteFromPaletteWithAlpha@effect50alpha:
	-PaletteFromFile@mousepal:
	-PaletteFromFile@ts-mousepal:
	-ColorPickerPalette@colorpicker:
	-PaletteFromFile@resource:
	-PaletteFromRGBA@shadow:
	-PaletteFromPlayerPaletteWithAlpha@cloak:
	-PaletteFromRGBA@invuln:
	-PaletteFromRGBA@highlight:
	-PaletteFromRGBA@moveflash:
	-PaletteFromRGBA@disabled:
	-TSShroudPalette@shroud:
	-VoxelNormalsPalette@normals:
	-VoxelNormalsPalette@ts-normals:
	-PaletteFromPaletteWithAlpha@effect75alpha:

Player:
	-ConquestVictoryConditions:
	-ProductionIconOverlayManager:
	-PlayerRadarTerrain:
	-PlaceBeacon:

sim_tank:
	Inherits@EXP: ^GainsExperience
	Inherits@IC: ^IronCurtainable
	Inherits@CD: ^ChronoDisable
	Inherits@RAD: ^DamagedByRadiation
	-WithRankDecoration@VETERAN:
	-WithRankDecoration@ELITE:
	-WithPromotionFlash:
	-WithColoredOverlay@ironcurtain:
	-TimedConditionBar:
	-TimedConditionBar@ChronoDisable:
	Valued:
		Cost: 100
	GivesExperience:
	Health:
		HP: 300
	Armor:
		Type: Heavy
	BodyOrientation:
		QuantizedFacings: 0
	HitShape:
	Mobile:
		Speed: 80
		TurnSpeed: 20
		Locomotor: tracked
	Targetable:
		TargetTypes: Ground, Vehicle, Repair, ParasiteVehicle
	TemporalErasable:
		FreezeCondition: chronodisable
		ScaleFactor: 1
		EraseSound:
		EraseEffectImage:
	IvanBombable:
		TickSound:
		BombImage:
	Parasiteable:
		AcceptedTypes: TerrorDrone
		ParasitizedCondition: parasitized
		PurgeOnRepair: true
	ChronoshiftableWithSpriteEffect:
		Image:
		ChronoshiftSound:
		ReturnToOrigin: false

sim_dtruck:
	Inherits: sim_tank
	Health:
		HP: 150
	Armor:
		Type: Light
	TemporalErasable:
		ScaleFactor: 10
	FireWarheadsOnDeath:
		Weapon: demobomb
		EmptyWeapon: demobomb

sim_infantry:
	Inherits@EXP: ^GainsExperience
	Inherits@CD: ^ChronoDisable
	Inherits@RAD: ^DamagedByRadiation
	-WithRankDecoration@VETERAN:
	-WithRankDecoration@ELITE:
	-WithPromotionFlash:
	-TimedConditionBar@ChronoDisable:
	Valued:
		Cost: 100
	GivesExperience:
	Health:
		HP: 100
	Armor:
		Type: None
	BodyOrientation:
		QuantizedFacings: 0
	HitShape:
	Mobile:
		Speed: 60
		Locomotor: foot
	Targetable:
		TargetTypes: Ground, Infantry
	TemporalErasable:
		FreezeCondition: chronodisable
		ScaleFactor: 1
		EraseSound:
		EraseEffectImage:
	IvanBombable:
		TickSound:
		BombImage:
	ChronoshiftableWithSpriteEffect:
		Image:
		ChronoshiftSound:
		ExplodeInstead: true
		ReturnToOrigin: false

sim_deso:
	Inherits: sim_infantry
	Targetable:
		TargetTypes: Ground, Infantry, ImmuneToRadiation

sim_cleg:
	Inherits: sim_infantry
	ChronoTeleport:
		TeleportSound:
		EffectImage:
		PhaseCondition: chronodisable
		MinPhaseDelay: 16
		PhaseDelayPerCell: 6
		MaxPhaseDelay: 250
	ChronoshiftableWithSpriteEffect:
		ExplodeInstead: false

sim_gi:
	Inherits: sim_infantry
	Interactable:
	Tooltip:
		Name: GI
	Garrisoner:
		GarrisonedCondition: in-garrison
	Armament@garrison:
		Name: garrison
		Weapon: AlliedOccupyW
		RequiresCondition: in-garrison
	AttackFrontal:
		Armaments: garrison

sim_dog:
	Inherits: sim_infantry
	ClearsGarrison:

sim_spy:
	Inherits: sim_infantry
	Interactable:
	Tooltip:
		Name: Spy
	Disguise:
		DisguisedCondition: disguise

sim_drone:
	Inherits@RAD: ^DamagedByRadiation
	Health:
		HP: 100
	Armor:
		Type: Drone
	BodyOrientation:
		QuantizedFacings: 0
	HitShape:
	Mobile:
		Speed: 120
		Locomotor: wheeled
	Targetable:
		TargetTypes: Ground, Vehicle

sim_ship:
	Inherits@IC: ^IronCurtainable
	Inherits@CD: ^ChronoDisable
	-WithColoredOverlay@ironcurtain:
	-TimedConditionBar:
	-TimedConditionBar@ChronoDisable:
	Health:
		HP: 600
	Armor:
		Type: Heavy
	BodyOrientation:
		QuantizedFacings: 0
	HitShape:
	Mobile:
		Speed: 90
		Locomotor: naval
	Targetable:
		TargetTypes: Ground, Water, GrappleableShip, GrappledShip
	Parasiteable:
		AcceptedTypes: GiantSquid
		ParasitizedCondition: parasitized
		PurgeOnRepair: false
	ChronoshiftableWithSpriteEffect:
		Image:
		ChronoshiftSound:
		ReturnToOrigin: false

sim_squid:
	Health:
		HP: 200
	Armor:
		Type: Light
	BodyOrientation:
		QuantizedFacings: 0
	HitShape:
	Mobile:
		Speed: 120
		Locomotor: naval
	Targetable:
		TargetTypes: Ground, Water, Organic

sim_dolphin:
	Health:
		HP: 200
	Armor:
		Type: Light
	BodyOrientation:
		QuantizedFacings: 0
	HitShape:
	Mobile:
		Speed: 120
		Locomotor: naval
	Targetable:
		TargetTypes: Ground, Water, Organic

sim_prismtower:
	Building:
		Dimensions: 1,1
		Footprint: x
	Health:
		HP: 600
	Armor:
		Type: Steel
	BodyOrientation:
		QuantizedFacings: 0
	HitShape:
	Targetable:
		TargetTypes: Ground, Building, Defense
	Armament:
		Weapon: PrismShot
	AttackOmni:
	PrismSupport:
		SupportRange: 8c0
		MaxSupportTowers: 8
		SupportBonusPercent: 150
		SupportCooldown: 60
		CooldownCondition: prism-cooldown
		SupportSound:

sim_v3:
	Inherits@EXP: ^GainsExperience
	-WithRankDecoration@VETERAN:
	-WithRankDecoration@ELITE:
	-WithPromotionFlash:
	Valued:
		Cost: 800
	Health:
		HP: 150
	Armor:
		Type: Light
	BodyOrientation:
		QuantizedFacings: 0
	HitShape:
	Mobile:
		Speed: 60
		Locomotor: heavytracked
	Targetable:
		TargetTypes: Ground, Vehicle
	Armament:
		Weapon: V3Launcher
		RequiresCondition: loaded
	MissileSpawnerParent:
		MissileActor: sim_v3rocket
		ImpactWeapon: V3Impact
		EliteImpactWeapon: V3EliteImpact
		MaxMissiles: 1
		RegenTicks: 400
		LaunchSound:
		LoadedCondition: loaded
	AttackFrontal:

sim_v3rocket:
	Health:
		HP: 50
	Armor:
		Type: Rocket
	BodyOrientation:
		QuantizedFacings: 0
	HitShape:
	Aircraft:
		CruiseAltitude: 3072
		MinAirborneAltitude: 128
		IdleBehavior: None
		Repulsable: false
		TakeOffOnCreation: false
		TurnSpeed: 60
		Speed: 154
	Targetable:
		TargetTypes: Air, Missile
		RequiresCondition: in-flight
	SpawnedBallisticMissile:
		Speed: 154
		Acceleration: 2
		PauseTicks: 0
		TiltTicks: 60
		CruiseAltitude: 3072
		LazyCurve: true
		TrailImage:
	FireWarheadsOnDeath:
		Weapon: V3AmmunitionExplode
		EmptyWeapon: V3AmmunitionExplode

sim_dred:
	Inherits@EXP: ^GainsExperience
	-WithRankDecoration@VETERAN:
	-WithRankDecoration@ELITE:
	-WithPromotionFlash:
	Valued:
		Cost: 2000
	Health:
		HP: 800
	Armor:
		Type: Heavy
	BodyOrientation:
		QuantizedFacings: 0
	HitShape:
	Mobile:
		Speed: 60
		Locomotor: naval
	Targetable:
		TargetTypes: Ground, Water
	Armament:
		Weapon: DredLauncher
		RequiresCondition: loaded
	MissileSpawnerParent:
		MissileActor: sim_dmisl
		ImpactWeapon: DredImpact
		EliteImpactWeapon: DredEliteImpact
		MaxMissiles: 2
		RegenTicks: 80
		LaunchSound:
		LoadedCondition: loaded
	AttackFrontal:

sim_dmisl:
	Inherits: sim_v3rocket
	Aircraft:
		CruiseAltitude: 3072
		Speed: 205
	SpawnedBallisticMissile:
		Speed: 205
		Acceleration: 3
		PauseTicks: 20
		TiltTicks: 60
		CruiseAltitude: 3072
		LazyCurve: false
		TrailImage:

sim_aegis:
	Inherits@AUTOTARGET: ^AutoTargetAir
	Health:
		HP: 800
	Armor:
		Type: Light
	BodyOrientation:
		QuantizedFacings: 0
	HitShape:
	Mobile:
		Speed: 60
		Locomotor: naval
	Targetable:
		TargetTypes: Ground, Water
	Armament:
		Weapon: Medusa
	AttackFollow:
		FacingTolerance: 512

sim_patriot:
	Inherits@AUTOTARGET: ^AutoTargetAir
	Building:
		Dimensions: 1,1
		Footprint: x
	Health:
		HP: 900
	Armor:
		Type: Steel
	BodyOrientation:
		QuantizedFacings: 0
	HitShape:
	Turreted:
		TurnSpeed: 64
	Targetable:
		TargetTypes: Ground, Building, Defense
	Armament:
		Weapon: RedEye2
	AttackTurreted:

sim_carrier:
	Health:
		HP: 800
	Armor:
		Type: Heavy
	BodyOrientation:
		QuantizedFacings: 0
	HitShape:
	Mobile:
		Speed: 60
		Locomotor: naval
	Targetable:
		TargetTypes: Ground, Water
	CarrierParent:
		Actors: sim_hornet, sim_hornet, sim_hornet
		RespawnTicks: 15
		RearmTicks: 10
		LoadedCondition: loaded

sim_hornet:
	Health:
		HP: 100
	Armor:
		Type: Light
	BodyOrientation:
		QuantizedFacings: 0
	HitShape:
	Aircraft:
		CruiseAltitude: 2560
		Speed: 200
		TurnSpeed: 60
		IdleBehavior: None
		TakeOffOnCreation: false
	Targetable:
		TargetTypes: Air
	CarrierChild:

sim_ironcurtain:
	Building:
		Dimensions: 1,1
		Footprint: x
	Health:
		HP: 750
	Armor:
		Type: Steel
	BodyOrientation:
		QuantizedFacings: 0
	HitShape:
	IronCurtainPower:
		OrderName: IronCurtain
		ChargeInterval: 10
		Duration: 750
		Dimensions: 3,3
		Footprint: xxx xxx xxx
		Condition: invulnerability
		KillTargetTypes: Infantry, Organic
		KillDamageTypes: ElectroDeath
		OnFireSound:
		LaunchSound:

sim_chronosphere:
	Building:
		Dimensions: 1,1
		Footprint: x
	Health:
		HP: 750
	Armor:
		Type: Steel
	BodyOrientation:
		QuantizedFacings: 0
	HitShape:
	RA2ChronoshiftPower:
		OrderName: Chronoshift
		ChargeInterval: 10
		Dimensions: 3,3
		Footprint: xxx xxx xxx
		Duration: 0
		KillOnInvalidTerrain: true
		EffectImage:
		LaunchSound:

sim_weather:
	Building:
		Dimensions: 1,1
		Footprint: x
	Health:
		HP: 750
	Armor:
		Type: Steel
	BodyOrientation:
		QuantizedFacings: 0
	HitShape:
	WeatherControlSupportPower:
		OrderName: WeatherControl
		ChargeInterval: 10
		Weapon: LightningStorm
		PaletteEffectType: LightningStorm
		Deferment: 20
		Duration: 60
		HitDelay: 5
		ScatterDelay: 5
		ScatterCount: 1
		LaunchSound:

sim_garrison:
	Building:
		Dimensions: 1,1
		Footprint: x
	Health:
		HP: 600
	Armor:
		Type: Concrete
	BodyOrientation:
		QuantizedFacings: 0
	HitShape:
	Targetable:
		TargetTypes: Ground, Building
	Garrisonable:
		MaxOccupants: 4
		EvacuateDamageStates: Critical
		GarrisonedCondition: garrisoned
		EnterSound:
		ExitSound:
		GarrisonedNotification:
		AbandonedNotification:
	AttackGarrison:
		ArmamentName: garrison

sim_sensor:
	Building:
		Dimensions: 1,1
		Footprint: x
	Health:
		HP: 500
	Armor:
		Type: Steel
	BodyOrientation:
		QuantizedFacings: 0
	HitShape:
	RevealsDisguise:
		Range: 15c0
		ScanInterval: 5
";

			const string HeadlessWeaponsYaml = @"
NeutronRifle:
	-Warhead@Stars:
Comet:
	-Warhead@2Eff:
	-Warhead@3EffWater:
IvanBombExplosion:
	-Warhead@2Eff:
DroneInfect:
	Warhead@Parasite: AttachParasite
		-TickSound:
		-TickEffectImage:
SquidGrab:
	Warhead@Parasite: AttachParasite
		-TickSound:
		-OverlayImage:
V3Impact:
	-Warhead@2Eff:
	-Warhead@3EffWater:
V3EliteImpact:
	-Warhead@2Eff:
DredEliteImpact:
	-Warhead@2Eff:
V3AmmunitionExplode:
	-Warhead@1Eff:
RedEye2:
	Projectile: Missile
		-Image:
	-Warhead@2Eff:
	-Warhead@3EffWater:
Medusa:
	Projectile: Missile
		-Image:
	-Warhead@2Eff:
	-Warhead@3EffWater:
LightningStorm:
	-Warhead@1Eff:
	-Warhead@3Eff:
	-Warhead@4Eff:
demobomb:
	-Warhead@3Eff_impact:
";

			readonly OrderManager orderManager;

			public World World { get; }
			public Player Neutral { get; }
			public Player Allies { get; }
			public Player Soviets { get; }

			public static string CreateMapTemplate(ModData modData)
			{
				var tempDir = Path.Combine(Path.GetTempPath(), "nura2-test-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(tempDir);

				var terrainInfo = modData.DefaultTerrainInfo["TEMPERATE"];
				var map = new Map(modData, terrainInfo, new Size(24, 24));
				map.SetBounds(new PPos(1, 1), new PPos(22, 22));

				var waterTile = FindTerrainTile(terrainInfo, "Water");
				for (var x = 14; x < 23; x++)
					for (var y = 1; y < 23; y++)
						map.Tiles[new MPos(x, y)] = waterTile;

				map.PlayerDefinitions = MiniYaml.FromString(HeadlessPlayersYaml, "test-players").ToList();
				map.RuleDefinitions = new MiniYaml("", MiniYaml.FromString(HeadlessRulesYaml, "test-rules").ToList());
				map.WeaponDefinitions = new MiniYaml("", MiniYaml.FromString(HeadlessWeaponsYaml, "test-weapons").ToList());

				using (var folder = new Folder(tempDir))
					map.Save(folder);

				return tempDir;
			}

			public CPos Cell(int u, int v)
			{
				return new MPos(u, v).ToCPos(World.Map);
			}

			public HeadlessSim(ModData modData, string mapDir)
			{
				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Headless test map custom rules failed to load: {reloaded.InvalidCustomRulesException}");

				orderManager = new OrderManager(new EchoConnection());
				World = new World(reloaded, modData, orderManager, WorldType.Regular);
				orderManager.World = World;
				World.LoadComplete(null);

				Neutral = World.Players.First(p => p.InternalName == "Neutral");
				Allies = World.Players.First(p => p.InternalName == "Allies");
				Soviets = World.Players.First(p => p.InternalName == "Soviets");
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

			public static void ExploreAll(Player player)
			{
				player.Shroud.ExploreAll();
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
