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
using OpenRA.Mods.Cnc.Traits.Render;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Projectiles;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.Common.Traits.Sound;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Effects;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.Projectiles;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.RA2.Traits.Sound;
using OpenRA.Mods.RA2.Warheads;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2AndYRNavalParityTest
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
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-naval-parity-support-" + Guid.NewGuid().ToString("N"));
			previousSupportDir = Platform.SetSupportDirForTests(tempSupportDir);

			Log.AddChannel("perf", null);
			Log.AddChannel("debug", null);
			Log.AddChannel("sound", null);
			Log.AddChannel("graphics", null);
			Log.AddChannel("client", null);

			Game.InitializeSettings(Arguments.Empty);
			Game.Sound = new Sound(new HeadlessPlatform(), new SoundSettings());

			_ = typeof(MobileInfo).Assembly;
			_ = typeof(WithVoxelBodyInfo).Assembly;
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

			yrMapTemplateDir = NavalSim.CreateMapTemplate(yrModData);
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

		[TestCase(TestName = "Naval Parity Rules: All 16 naval units, 4 spawns, 3 shipyards, weapons, warheads, sequences, and voices")]
		public void Rules_AllNavalUnitsSpawnsShipyardsAndWeaponsParity()
		{
			// 1. Hover locomotor parity (lcraft non-crusher vs lcraft-crusher)
			var ra2World = ra2Rules.Actors["world"];
			var lcraftLoco = ra2World.TraitInfos<LocomotorInfo>().Single(l => l.Name == "lcraft");
			var lcraftCrusherLoco = ra2World.TraitInfos<LocomotorInfo>().Single(l => l.Name == "lcraft-crusher");
			Assert.That(lcraftLoco.Crushes.Contains("infantry"), Is.False, "LCRF must not crush infantry.");
			Assert.That(lcraftCrusherLoco.Crushes.Contains("infantry"), Is.True, "SAPC and YHVR must crush infantry.");
			Assert.That(lcraftLoco.TerrainSpeeds["Clear"].Speed, Is.EqualTo(50));
			Assert.That(lcraftLoco.TerrainSpeeds["Road"].Speed, Is.EqualTo(75));
			Assert.That(lcraftLoco.TerrainSpeeds["Rail"].Speed, Is.EqualTo(100));
			Assert.That(lcraftLoco.TerrainSpeeds["Water"].Speed, Is.EqualTo(100));

			// 2. Amphibious hover transports: LCRF, SAPC, YHVR
			foreach (var (name, expectedLocomotor, expectedArmor, ra2Voice, yrVoice, yrOnly) in new[]
			{
				("lcrf", "lcraft", "Light", "LandingCraftVoice", "AlliedHoverVoice", false),
				("sapc", "lcraft-crusher", "Heavy", "SovietNavalVoice", "SovietHoverVoice", false),
				("yhvr", "lcraft-crusher", "Heavy", null, "YuriHoverVoice", true)
			})
			{
				if (!yrOnly)
				{
					var ra2Actor = ra2Rules.Actors[name];
					Assert.That(ra2Actor.TraitInfo<HealthInfo>().HP, Is.EqualTo(300), $"RA2 {name} HP");
					Assert.That(ra2Actor.TraitInfo<ArmorInfo>().Type, Is.EqualTo(expectedArmor), $"RA2 {name} armor");
					Assert.That(ra2Actor.TraitInfo<MobileInfo>().Locomotor, Is.EqualTo(expectedLocomotor), $"RA2 {name} locomotor");
					Assert.That(ra2Actor.TraitInfoOrDefault<HoversInfo>(), Is.Not.Null, $"RA2 {name} Hovers");
					Assert.That(ra2Actor.TraitInfo<HoversInfo>().InitialHeight, Is.EqualTo(new WDist(120)));
					var cargoSound = ra2Actor.TraitInfoOrDefault<WithCargoSoundInfo>();
					Assert.That(cargoSound, Is.Not.Null, $"RA2 {name} WithCargoSound");
					Assert.That(cargoSound.EnterSounds, Does.Contain("genter1a.wav"));
					Assert.That(cargoSound.ExitSounds, Does.Contain("gexit1a.wav"));
					Assert.That(ra2Actor.TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo(ra2Voice), $"RA2 {name} voice");
					Assert.That(ra2Actor.TraitInfoOrDefault<SinksOnDeathInfo>(), Is.Null, $"RA2 {name} Weight=1 must not sink");
					Assert.That(ra2Actor.TraitInfoOrDefault<GainsExperienceInfo>(), Is.Null, $"RA2 {name} Trainable=no");
				}

				var yrActor = yrRules.Actors[name];
				Assert.That(yrActor.TraitInfo<MobileInfo>().Locomotor, Is.EqualTo(expectedLocomotor), $"YR {name} locomotor");
				Assert.That(yrActor.TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo(yrVoice), $"YR {name} voice");
				Assert.That(yrActor.TraitInfoOrDefault<GrindableInfo>(), Is.Not.Null, $"YR {name} must be Grindable (Soylent=900)");
				Assert.That(yrActor.TraitInfoOrDefault<HoversInfo>(), Is.Not.Null, $"YR {name} Hovers");
				Assert.That(yrActor.TraitInfoOrDefault<SinksOnDeathInfo>(), Is.Null, $"YR {name} Weight=1 must not sink");
			}

			// Terror Drone and Chaos Drone retail Size=2 -> Passenger Weight=2
			Assert.That(ra2Rules.Actors["dron"].TraitInfo<PassengerInfo>().Weight, Is.EqualTo(2));
			Assert.That(yrRules.Actors["caos"].TraitInfo<PassengerInfo>().Weight, Is.EqualTo(2));

			// 3. Destroyer (DEST), Coast Guard Boat (CDEST), Aegis (AEGIS), Carrier (CARRIER), Dolphin (DLPH)
			var dest = ra2Rules.Actors["dest"];
			Assert.That(dest.TraitInfo<HealthInfo>().HP, Is.EqualTo(600), "DEST Strength=600");
			Assert.That(dest.TraitInfo<ArmorInfo>().Type, Is.EqualTo("Heavy"), "DEST Armor=heavy");
			Assert.That(dest.TraitInfo<ValuedInfo>().Cost, Is.EqualTo(1000), "DEST Cost=1000");
			Assert.That(dest.TraitInfo<MobileInfo>().Speed, Is.EqualTo(90), "DEST Speed=6");
			Assert.That(dest.TraitInfo<MobileInfo>().TurnSpeed, Is.EqualTo(new WAngle(20)), "DEST ROT=5");
			Assert.That(dest.TraitInfo<RevealsShroudInfo>().Range, Is.EqualTo(WDist.FromCells(7)), "DEST Sight=7");
			Assert.That(dest.TraitInfo<DetectCloakedInfo>().Range, Is.EqualTo(WDist.FromCells(8)), "DEST SensorsSight=8");
			Assert.That(dest.TraitInfo<AutoTargetInfo>().ScanRadius, Is.EqualTo(8), "DEST auto-target scan clamped to 8c0");

			var destCarrier = dest.TraitInfo<CarrierParentInfo>();
			Assert.That(destCarrier.RespawnTicks, Is.EqualTo(400), "DEST SpawnRegenRate=400");
			Assert.That(destCarrier.RearmTicks, Is.EqualTo(150), "DEST SpawnReloadRate=150");
			Assert.That(destCarrier.PropagateRankToChildren, Is.False, "Retail ASW Osprey has no veteran/elite abilities");

			var destPrimaryAttack = dest.TraitInfos<AttackFollowInfo>().Single(a => a.Armaments.Contains("primary"));
			var destAswAttack = dest.TraitInfos<AttackFollowInfo>().Single(a => a.Armaments.Contains("asw"));
			Assert.That(destPrimaryAttack.FacingTolerance, Is.EqualTo(new WAngle(128)), "DEST 155mm FireAngle=32 (+-45 deg)");
			Assert.That(destPrimaryAttack.OpportunityFire, Is.True, "DEST OpportunityFire=yes for 155mm");
			Assert.That(destAswAttack.FacingTolerance, Is.EqualTo(new WAngle(512)), "DEST ASWLauncher OmniFire=yes");
			Assert.That(destAswAttack.OpportunityFire, Is.True, "DEST OpportunityFire=yes for ASWLauncher");
			Assert.That(destAswAttack.PauseOnCondition, Is.Not.Null, "DEST ASWLauncher must pause on chronodisable");

			Assert.That(dest.TraitInfoOrDefault<SinksOnDeathInfo>(), Is.Not.Null, "DEST Weight=3 sinks");
			Assert.That(dest.TraitInfo<SinksOnDeathInfo>().EmptySequence, Is.EqualTo("empty"));
			Assert.That(dest.TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo("AlliedNavalVoice"));
			Assert.That(yrRules.Actors["dest"].TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo("AlliedNavalVoice"));
			Assert.That(ra2Rules.Actors["cdest"].TraitInfo<ArmorInfo>().Type, Is.EqualTo("Light"), "CDEST Armor=light");
			Assert.That(ra2Rules.Actors["cdest"].TraitInfoOrDefault<WithMoveSoundInfo>()?.Enabled ?? false, Is.False, "CDEST has no retail MoveSound");
			Assert.That(ra2Rules.Actors["cdest"].TraitInfoOrDefault<VoicedInfo>(), Is.Null, "RA2 CDEST has no voice");
			Assert.That(yrRules.Actors["cdest"].TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo("TugBoatVoice"), "YR CDEST TugBoatSelect");

			var asw = ra2Rules.Actors["asw"];
			Assert.That(asw.TraitInfo<HealthInfo>().HP, Is.EqualTo(30), "ASW Strength=30");
			Assert.That(asw.TraitInfo<ArmorInfo>().Type, Is.EqualTo("Light"), "ASW Armor=light");
			Assert.That(asw.TraitInfo<AircraftInfo>().Speed, Is.EqualTo(180), "ASW Speed=12");
			Assert.That(asw.TraitInfo<AircraftInfo>().TurnSpeed, Is.EqualTo(new WAngle(20)), "ASW ROT=5");
			Assert.That(asw.TraitInfo<AircraftInfo>().Repulsable, Is.False, "ASW spawned aircraft must not be repulsable");
			Assert.That(asw.TraitInfo<AircraftInfo>().TakeoffSounds, Does.Contain("vospstaa.wav"));
			Assert.That(asw.TraitInfo<AircraftInfo>().LandingSounds, Does.Contain("vosplana.wav"));
			Assert.That(asw.TraitInfoOrDefault<DeathSoundsInfo>(), Is.Null, "ASW uses aswhusk CrashSounds only (no double vospdiea)");
			Assert.That(asw.TraitInfos<ArmamentInfo>().Select(a => a.Weapon), Is.EqualTo((string[])["ASWBomb"]),
				"Retail ASW Osprey has only ASWBomb (no non-retail ASWBombE)");
			Assert.That(asw.TraitInfo<GainsExperienceInfo>().Conditions.Count, Is.EqualTo(0),
				"ASW forwards kill XP to parent Destroyer without gaining its own rank perks");
			Assert.That(asw.TraitInfos<FirepowerMultiplierInfo>().Any(m => m.RequiresCondition != null), Is.False);
			Assert.That(asw.TraitInfo<WithAmmoPipsDecorationInfo>().FullSequence, Is.EqualTo("pip-ammo"));

			var weapon155 = ra2Rules.Weapons["155mm"];
			var weapon155E = ra2Rules.Weapons["155mme"];
			Assert.That(weapon155.InvalidTargets.Contains("Submergeable"), Is.True, "DEST NavalTargeting=1");
			Assert.That(weapon155.Range, Is.EqualTo(WDist.FromCells(8)), "155mm Range=8");
			Assert.That(weapon155.ReloadDelay, Is.EqualTo(110), "155mm ROF=110");
			Assert.That(weapon155E.Burst, Is.EqualTo(2), "155mmE Burst=2");
			var bullet155 = (BulletInfo)weapon155.Projectile;
			Assert.That(bullet155.Blockable, Is.False, "155mm Ballistic arcing shell must not be blocked by walls/cliffs");
			Assert.That(bullet155.Speed[0].Length, Is.LessThan(500), "155mm Ballistic shell must use arcing artillery speed");
			Assert.That(bullet155.LaunchAngle[0].Angle, Is.GreaterThanOrEqualTo(80), "155mm Ballistic shell must arc visibly");
			Assert.That(weapon155.Warheads.OfType<DestroyResourceWarhead>().Any(), Is.True, "ARTYHE Tiberium=yes destroys ore");

			var aswLauncher = ra2Rules.Weapons["aswlauncher"];
			Assert.That(aswLauncher.ValidTargets.Contains("Submergeable"), Is.True, "DEST NavalTargeting=1");
			Assert.That(aswLauncher.Range, Is.GreaterThanOrEqualTo(WDist.FromCells(100)), "ASWLauncher Range=-2 (infinite manual targeting)");
			Assert.That(aswLauncher.ReloadDelay, Is.LessThanOrEqualTo(30), "ASWLauncher dummy cadence must not stall CarrierParent RearmTicks=150");

			var aswBomb = ra2Rules.Weapons["aswbomb"];
			var aswBombMissile = (MissileInfo)aswBomb.Projectile;
			Assert.That(aswBombMissile.BoundToTerrainType, Is.Empty, "ASWBomb DepthCharge must not self-detonate over shorelines");
			Assert.That(aswBomb.Warheads.OfType<CreateEffectWarhead>().Count(), Is.EqualTo(1),
				"ASWBomb must emit a single water splash without inheriting duplicate HornetBomb Warhead@3EffWater");

			var ra2Arty = weapon155.Warheads.OfType<SpreadDamageWarhead>().First();
			var yrArty = yrRules.Weapons["155mm"].Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(ra2Arty.ValidTargets.Contains("Wall"), Is.True, "ARTYHE Wall=yes");
			Assert.That(ra2Arty.Falloff, Is.EqualTo((int[])[100, 25, 0]), "ARTYHE PercentAtMax=.25");
			Assert.That(ra2Arty.Versus["Steel"], Is.EqualTo(80), "RA2 ARTYHE vs Steel=80%");
			Assert.That(yrArty.Versus["Steel"], Is.EqualTo(100), "YR ARTYHE vs Steel=100%");

			var aegis = ra2Rules.Actors["aegis"];
			Assert.That(aegis.TraitInfo<HealthInfo>().HP, Is.EqualTo(800), "AEGIS Strength=800");
			Assert.That(aegis.TraitInfo<ArmorInfo>().Type, Is.EqualTo("Light"), "AEGIS Armor=light");
			Assert.That(aegis.TraitInfo<ValuedInfo>().Cost, Is.EqualTo(1200), "AEGIS Cost=1200");
			Assert.That(aegis.TraitInfo<MobileInfo>().Speed, Is.EqualTo(60), "AEGIS Speed=4");
			Assert.That(aegis.TraitInfo<MobileInfo>().TurnSpeed, Is.EqualTo(new WAngle(4)), "AEGIS ROT=1");
			Assert.That(aegis.TraitInfo<RevealsShroudInfo>().Range, Is.EqualTo(WDist.FromCells(8)), "AEGIS Sight=8");
			Assert.That(aegis.TraitInfoOrDefault<SinksOnDeathInfo>(), Is.Not.Null, "AEGIS Weight=4 sinks");

			var aegisAttack = aegis.TraitInfo<AttackFollowInfo>();
			Assert.That(aegisAttack.FacingTolerance, Is.EqualTo(new WAngle(512)), "AEGIS OmniFire=yes");
			Assert.That(aegisAttack.OpportunityFire, Is.True, "AEGIS OpportunityFire=yes");
			Assert.That(aegisAttack.DistributedFire, Is.True, "AEGIS DistributedFire=yes");

			var expectedRadialYaw = new WAngle[] { new(768), new(819), new(870), new(922), new(973), new(0), new(51), new(102), new(154), new(205) };
			var aegisPrimary = aegis.TraitInfos<ArmamentInfo>().Single(a => a.Weapon == "Medusa");
			var aegisElite = aegis.TraitInfos<ArmamentInfo>().Single(a => a.Weapon == "MedusaE");
			Assert.That(aegisPrimary.LocalYaw.ToArray(), Is.EqualTo(expectedRadialYaw), "AEGIS RadialFireSegments=10 180-deg forward fan");
			Assert.That(aegisElite.LocalYaw.ToArray(), Is.EqualTo(expectedRadialYaw), "Elite AEGIS RadialFireSegments=10 180-deg forward fan");
			Assert.That(aegisPrimary.CycleBarrelsAcrossBursts, Is.True);
			Assert.That(aegisElite.CycleBarrelsAcrossBursts, Is.True, "Elite AEGIS Burst=2 must cycle across all 10 radial segments");

			Assert.That(aegis.TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo("AlliedNavalVoice"));
			Assert.That(yrRules.Actors["aegis"].TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo("AegisVoice"));
			Assert.That(ra2Rules.Actors["crate"].TraitInfos<GiveUnitCrateActionInfo>().Any(c => c.Units.Contains("aegis")), Is.False,
				"AEGIS CrateGoodie=no must not spawn from mystery crates");

			var medusaWeapon = ra2Rules.Weapons["medusa"];
			var medusaEliteWeapon = ra2Rules.Weapons["medusae"];
			Assert.That(medusaWeapon.Range, Is.EqualTo(WDist.FromCells(12)), "Medusa Range=12");
			Assert.That(medusaWeapon.ReloadDelay, Is.EqualTo(15), "Medusa ROF=15");
			Assert.That(medusaWeapon.Burst, Is.EqualTo(1));
			Assert.That(medusaEliteWeapon.Range, Is.EqualTo(WDist.FromCells(14)), "MedusaE Range=14");
			Assert.That(medusaEliteWeapon.ReloadDelay, Is.EqualTo(5), "MedusaE ROF=5");
			Assert.That(medusaEliteWeapon.Burst, Is.EqualTo(2), "MedusaE Burst=2");

			var medusaProj = (MissileInfo)medusaWeapon.Projectile;
			Assert.That(medusaProj.Image, Is.EqualTo("medusa"));
			Assert.That(medusaProj.ContrailStartColor, Is.EqualTo(Color.FromArgb(208, 208, 208)));
			var samWh = medusaWeapon.Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(samWh.Falloff, Is.EqualTo((int[])[100, 100, 0]));
			Assert.That(samWh.Damage, Is.EqualTo(100), "Medusa Damage=100");
			var samFx = medusaWeapon.Warheads.OfType<CreateEffectWarhead>().First(w => w.ValidTargets.Contains("Air"));
			Assert.That(samFx.Explosions, Is.EquivalentTo((string[])["tiny_grey_explosion", "small_grey_explosion", "small_explosion"]),
				"SAMWH AnimList=XGRYSML1,XGRYSML2,EXPLOSML");
			Assert.That(samFx.ImpactSounds, Is.EquivalentTo((string[])["gexpifva.wav", "gexpifvb.wav", "gexpifvc.wav"]),
				"SAMWH Report=Explosion13");

			var dlph = ra2Rules.Actors["dlph"];
			Assert.That(dlph.TraitInfo<AttackFrontalInfo>().FacingTolerance, Is.EqualTo(new WAngle(256)), "DLPH FireAngle=64");
			Assert.That(dlph.TraitInfo<AutoTargetInfo>().ScanRadius, Is.EqualTo(4), "DLPH GuardRange=4");
			Assert.That(dlph.TraitInfo<CloakInfo>().CloakDelay, Is.EqualTo(30));
			Assert.That(dlph.TraitInfoOrDefault<WithDeathAnimationInfo>(), Is.Null, "DLPH must not play empty SHP die frames");
			Assert.That(dlph.TraitInfo<FireWarheadsOnDeathInfo>().Weapon, Is.EqualTo("DolphinExplode"));
			Assert.That(dlph.TraitInfo<DetectCloakedInfo>().Range, Is.EqualTo(WDist.FromCells(4)));
			Assert.That(yrRules.Actors["dlph"].TraitInfo<DetectCloakedInfo>().Range, Is.EqualTo(WDist.FromCells(8)));

			var carrier = ra2Rules.Actors["carrier"];
			Assert.That(carrier.TraitInfo<AutoTargetInfo>().ScanRadius, Is.EqualTo(10), "CARRIER GuardRange=10");
			Assert.That(carrier.TraitInfoOrDefault<SinksOnDeathInfo>(), Is.Not.Null, "CARRIER Weight=5 sinks");
			Assert.That(yrRules.Actors["carrier"].TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo("AircraftCarrierVoice"));

			// 4. Soviet Navy: SUB, HYD, SQD, DRED, VLAD
			var sub = ra2Rules.Actors["sub"];
			Assert.That(sub.TraitInfo<AttackFrontalInfo>().FacingTolerance, Is.EqualTo(new WAngle(256)), "SUB FireAngle=64");
			Assert.That(sub.TraitInfo<CloakInfo>().CloakDelay, Is.EqualTo(30));
			Assert.That(sub.TraitInfo<LeavesTrailsInfo>().RequiresCondition?.ToString(), Is.EqualTo("!underwater"));
			Assert.That(sub.TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo("SubVoice"));
			Assert.That(sub.TraitInfoOrDefault<SinksOnDeathInfo>(), Is.Not.Null, "SUB Weight=4 sinks");
			Assert.That(yrRules.Actors["sub"].TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo("TyphoonSubVoice"));
			Assert.That(yrRules.Actors["sub"].TraitInfo<WithMoveSoundInfo>().SoundFiles, Does.Contain("vsqumova.wav"));

			var subTorp = (VoxelTorpedoInfo)ra2Rules.Weapons["subtorpedo"].Projectile;
			var subTorpE = (VoxelTorpedoInfo)ra2Rules.Weapons["subtorpedoe"].Projectile;
			Assert.That(subTorp.Image, Is.EqualTo("subt"));
			Assert.That(subTorp.TrailImage, Is.EqualTo("bbblelrg"));
			Assert.That(subTorp.BoundToTerrainType, Is.EqualTo("Water"));
			Assert.That(subTorpE.Speed.Length, Is.LessThan(subTorp.Speed.Length), "Retail SubTorpedoE speed 18 < rookie 25");
			Assert.That(ra2Rules.Weapons["subtorpedo"].Warheads.OfType<SpreadDamageWarhead>().First().Falloff, Is.EqualTo((int[])[100, 80, 0]));

			var hyd = ra2Rules.Actors["hyd"];
			Assert.That(hyd.TraitInfoOrDefault<SinksOnDeathInfo>(), Is.Null, "HYD Weight=2 must not sink");
			Assert.That(yrRules.Actors["hyd"].TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo("SeaScorpionVoice"));
			Assert.That(ra2Rules.Weapons["flaktrackgun"].ReloadDelay, Is.EqualTo(40), "RA2 FlakTrackGun ROF=40");
			Assert.That(yrRules.Weapons["flaktrackgun"].ReloadDelay, Is.EqualTo(25), "YR FlakTrackGun ROF=25");
			Assert.That(ra2Rules.Weapons["flaktrackgun"].Warheads.OfType<SpreadDamageWarhead>().First().Falloff, Is.EqualTo((int[])[100, 20, 0]));
			Assert.That(yrRules.Weapons["flaktrackgun"].Warheads.OfType<SpreadDamageWarhead>().First().Falloff, Is.EqualTo((int[])[100, 100, 0]));
			Assert.That(yrRules.Weapons["flaktrackgun"].Warheads.OfType<SpreadDamageWarhead>().First().Versus["Flak"], Is.EqualTo(125));
			Assert.That(yrRules.Weapons["flaktrackgun"].Warheads.OfType<SpreadDamageWarhead>().First().Versus["Plate"], Is.EqualTo(100));
			Assert.That(ra2Rules.Weapons["flakweapone"].Range, Is.EqualTo(WDist.FromCells(10)), "FlakWeaponE Range=10");
			Assert.That(ra2Rules.Weapons["flakweapon"].Warheads.OfType<SpreadDamageWarhead>().First().Versus["Medium"], Is.EqualTo(20));
			Assert.That(yrRules.Weapons["flakweapon"].Warheads.OfType<SpreadDamageWarhead>().First().Versus["Medium"], Is.EqualTo(100));

			var sqd = ra2Rules.Actors["sqd"];
			Assert.That(sqd.TraitInfo<MobileInfo>().TurnSpeed, Is.EqualTo(new WAngle(160)), "SQD ROT=40 -> TurnSpeed 160");
			Assert.That(sqd.TraitInfo<CloakInfo>().UncloakOn, Is.EqualTo(UncloakType.Damage), "SquidGrab DecloakToFire=no");
			Assert.That(sqd.TraitInfo<DecloakOnAttackInfo>().Armaments, Does.Contain("punch"), "SquidPunch DecloakToFire=yes");
			Assert.That(yrRules.Actors["sqd"].TraitInfo<WithMoveSoundInfo>().SoundFiles, Does.Contain("vsqumova.wav"));
			var grabWh = ra2Rules.Weapons["squidgrab"].Warheads.OfType<AttachParasiteWarhead>().First();
			Assert.That(grabWh.OverlayImage, Is.EqualTo("sqdg"));
			Assert.That(grabWh.OverlayGrabSequence, Is.EqualTo("grab"));
			Assert.That(grabWh.OverlaySequence, Is.EqualTo("squeeze"));
			Assert.That(grabWh.OverlayPullSequence, Is.EqualTo("pull"));
			Assert.That(grabWh.OverlayIsPlayerPalette, Is.True);
			Assert.That(grabWh.RockHost, Is.True);
			Assert.That(grabWh.LaunchAnimImage, Is.EqualTo("sqdg_jump"));
			var ra2Punch = ra2Rules.Weapons["squidpunch"].Warheads.OfType<SpreadDamageWarhead>().First();
			var yrPunch = yrRules.Weapons["squidpunch"].Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(ra2Punch.Damage, Is.EqualTo(50));
			Assert.That(yrPunch.Damage, Is.EqualTo(100));
			Assert.That(yrPunch.Versus["Flak"], Is.EqualTo(100));
			Assert.That(yrPunch.Versus["Plate"], Is.EqualTo(100));
			Assert.That(yrPunch.Versus["Medium"], Is.EqualTo(70));

			var dred = ra2Rules.Actors["dred"];
			Assert.That(dred.TraitInfoOrDefault<SinksOnDeathInfo>(), Is.Not.Null, "DRED Weight=4 sinks");
			Assert.That(dred.TraitInfo<SinksOnDeathInfo>().EmptySequence, Is.EqualTo("empty"));

			var vlad = ra2Rules.Actors["vlad"];
			Assert.That(vlad.TraitInfoOrDefault<BuildableInfo>(), Is.Null, "VLAD TechLevel=-1");
			Assert.That(vlad.TraitInfo<HealthInfo>().HP, Is.EqualTo(1500));
			Assert.That(vlad.TraitInfo<ValuedInfo>().Cost, Is.EqualTo(2500));
			Assert.That(vlad.TraitInfo<MobileInfo>().Speed, Is.EqualTo(120));
			Assert.That(vlad.TraitInfo<RevealsShroudInfo>().Range, Is.EqualTo(WDist.FromCells(8)));
			Assert.That(vlad.TraitInfo<MissileSpawnerParentInfo>().MaxMissiles, Is.EqualTo(2));
			Assert.That(vlad.TraitInfoOrDefault<SinksOnDeathInfo>(), Is.Not.Null, "VLAD Weight=4 sinks");

			// 5. Yuri Boomer Submarine (BSUB)
			var bsub = yrRules.Actors["bsub"];
			Assert.That(bsub.TraitInfo<HealthInfo>().HP, Is.EqualTo(1200));
			Assert.That(bsub.TraitInfo<MobileInfo>().Speed, Is.EqualTo(75));
			Assert.That(bsub.TraitInfo<MobileInfo>().TurnSpeed, Is.EqualTo(new WAngle(8)), "BSUB ROT=2 -> TurnSpeed 8");
			Assert.That(bsub.TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("radar"));
			Assert.That(bsub.TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("~yayard"));
			Assert.That(bsub.TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("~techlevel.2"));
			Assert.That(bsub.TraitInfoOrDefault<ParasiteableInfo>(), Is.Null, "BSUB Unnatural=yes -> immune to Giant Squid grapple");
			Assert.That(bsub.TraitInfos<TargetableInfo>().Any(t => t.TargetTypes.Contains("GrappleableShip")), Is.False);
			Assert.That(bsub.TraitInfo<LeavesTrailsInfo>().RequiresCondition?.ToString(), Is.EqualTo("!underwater"));
			Assert.That(bsub.TraitInfo<CloakInfo>().CloakDelay, Is.EqualTo(30));
			Assert.That(bsub.TraitInfo<CloakInfo>().UncloakOn, Is.EqualTo(UncloakType.Damage));
			Assert.That(bsub.TraitInfo<DecloakOnAttackInfo>().Armaments, Does.Contain("secondary"), "CruiseLauncher DecloakToFire=yes");
			Assert.That(bsub.TraitInfo<DecloakOnAttackInfo>().Armaments, Does.Not.Contain("primary"), "BoomerTorpedo DecloakToFire=no");
			Assert.That(bsub.TraitInfo<WithMoveSoundInfo>().SoundFiles, Does.Contain("vboostaa.wav"));
			Assert.That(bsub.TraitInfoOrDefault<SinksOnDeathInfo>(), Is.Not.Null, "BSUB Weight=4 sinks");
			var bsubTorp = (VoxelTorpedoInfo)yrRules.Weapons["boomertorpedo"].Projectile;
			var bsubTorpE = (VoxelTorpedoInfo)yrRules.Weapons["boomertorpedoe"].Projectile;
			Assert.That(bsubTorp.Image, Is.EqualTo("subt"));
			Assert.That(bsubTorp.TrailImage, Is.EqualTo("bbblelrg"));
			Assert.That(bsubTorp.BoundToTerrainType, Is.EqualTo("Water"));
			Assert.That(bsubTorpE.Speed.Length, Is.LessThan(bsubTorp.Speed.Length));
			Assert.That(yrRules.Weapons["boomertorpedo"].Warheads.OfType<SpreadDamageWarhead>().First().Falloff, Is.EqualTo((int[])[100, 80, 0]));

			var bsubAttacks = bsub.TraitInfos<AttackFrontalInfo>().ToDictionary(a => a.InstanceName);
			Assert.That(bsubAttacks["torpedo"].Voice, Is.EqualTo("AttackWater"));
			Assert.That(bsubAttacks["torpedo"].FacingTolerance, Is.EqualTo(new WAngle(256)));
			Assert.That(bsubAttacks["cruise"].Voice, Is.EqualTo("AttackLand"));
			Assert.That(bsubAttacks["cruise"].FacingTolerance, Is.EqualTo(new WAngle(512)));

			// 6. Civilian naval (TUG, CRUISE, CDEST)
			Assert.That(ra2Rules.Actors["tug"].TraitInfoOrDefault<GainsExperienceInfo>(), Is.Null);
			Assert.That(ra2Rules.Actors["tug"].TraitInfo<AmbientSoundInfo>().SoundFiles, Does.Contain("gtugboaa.wav"));
			Assert.That(yrRules.Actors["tug"].TraitInfo<ValuedInfo>().Cost, Is.EqualTo(0));
			Assert.That(yrRules.Actors["tug"].TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo("TugBoatVoice"));
			Assert.That(yrRules.Actors["tug"].TraitInfoOrDefault<SinksOnDeathInfo>(), Is.Not.Null);

			Assert.That(ra2Rules.Actors["cruise"].TraitInfoOrDefault<GainsExperienceInfo>(), Is.Null);
			Assert.That(ra2Rules.Actors["cruise"].TraitInfo<AmbientSoundInfo>().SoundFiles, Does.Contain("gship1a.wav"));
			Assert.That(ra2Rules.Actors["cruise"].TraitInfo<WithMoveSoundInfo>().SoundFiles, Does.Contain("vaccstaa.wav"));
			Assert.That(ra2Rules.Actors["cruise"].TraitInfoOrDefault<SinksOnDeathInfo>(), Is.Not.Null, "CRUISE Weight=4 sinks");
			Assert.That(yrRules.Actors["cruise"].TraitInfo<ValuedInfo>().Cost, Is.EqualTo(0));
			Assert.That(yrRules.Actors["cruise"].TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo("CruiseShipVoice"));

			Assert.That(ra2Rules.Actors["cdest"].TraitInfo<ArmorInfo>().Type, Is.EqualTo("Light"));
			Assert.That(ra2Rules.Actors["cdest"].TraitInfoOrDefault<SinksOnDeathInfo>(), Is.Not.Null, "CDEST Weight=3 sinks");
			Assert.That(yrRules.Actors["cdest"].TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo("TugBoatVoice"));

			// 7. All 3 naval shipyards (GAYARD, NAYARD, YAYARD)
			foreach (var (rules, yardName) in new[] { (ra2Rules, "gayard"), (ra2Rules, "nayard"), (yrRules, "yayard") })
			{
				var yard = rules.Actors[yardName];
				Assert.That(yard.TraitInfo<RequiresBuildableAreaInfo>().Adjacent, Is.EqualTo(12), $"{yardName} Adjacent=12");
				Assert.That(yard.TraitInfo<AmbientSoundInfo>().SoundFiles, Does.Contain("awav03a.wav"), $"{yardName} _Amb_WavesLake");
				Assert.That(yard.TraitInfos<WithIdleOverlayInfo>().Any(o => o.Sequence == "idle-crane"), Is.True, $"{yardName} idle-crane");
				Assert.That(yard.TraitInfos<WithIdleOverlayInfo>().Any(o => o.Sequence == "idle-waves"), Is.True, $"{yardName} idle-waves");
				Assert.That(yard.TraitInfoOrDefault<WithRepairOverlayInfo>(), Is.Not.Null, $"{yardName} repair overlay");
				Assert.That(yard.TraitInfos<WithProductionOverlayInfo>().Any(o => o.Sequence == "production"), Is.True, $"{yardName} production overlay");
				Assert.That(yard.TraitInfos<ExitInfo>().Count, Is.GreaterThanOrEqualTo(24), $"{yardName} full perimeter exits");
			}
		}

		[TestCase(TestName = "Naval Parity Sequences & Voices: SHP facings/lengths, voxel models, and all RA2/YR voice sets")]
		public void SequencesAndVoices_ParityAudit()
		{
			var ra2Seqs = MiniYaml.Load(ra2ModData.DefaultFileSystem, ra2ModData.Manifest.Sequences, null).ToDictionary(n => n.Key, n => n.Value);
			var yrSeqs = MiniYaml.Load(yrModData.DefaultFileSystem, yrModData.Manifest.Sequences, null).ToDictionary(n => n.Key, n => n.Value);

			var dlphSeq = ra2Seqs["dlph"].ToDictionary();
			Assert.That(dlphSeq["shoot"].ToDictionary()["Facings"].Value, Is.EqualTo("-8"), "dlph shoot must be Facings: -8");
			Assert.That(dlphSeq["cheer"].ToDictionary()["Start"].Value, Is.EqualTo("104"), "dlph cheer starts at frame 104");
			Assert.That(dlphSeq.ContainsKey("die"), Is.False, "dlph must not reference empty frames 116..129");

			var sqdSeq = ra2Seqs["sqd"].ToDictionary();
			Assert.That(sqdSeq["punch"].ToDictionary()["Length"].Value, Is.EqualTo("16"), "sqd punch has 16 frames per facing");

			var medusaSeq = ra2Seqs["medusa"].ToDictionary();
			Assert.That(medusaSeq["idle"].ToDictionary()["Facings"].Value, Is.EqualTo("32"));

			var sqdgSeq = ra2Seqs["sqdg"].ToDictionary();
			Assert.That(sqdgSeq.ContainsKey("grab"), Is.True);
			Assert.That(sqdgSeq.ContainsKey("squeeze"), Is.True);
			Assert.That(sqdgSeq.ContainsKey("pull"), Is.True);
			Assert.That(ra2Seqs.ContainsKey("sqdg_jump"), Is.True);

			var yayardSeq = yrSeqs["yayard"].ToDictionary();
			Assert.That(yayardSeq["idle"].ToDictionary()["ShadowStart"].Value, Is.EqualTo("3"));
			Assert.That(yayardSeq["damaged-idle"].ToDictionary()["Start"].Value, Is.EqualTo("2"));
			Assert.That(yayardSeq["damaged-idle"].ToDictionary()["ShadowStart"].Value, Is.EqualTo("5"));
			var expectedYardOverlays = new[]
			{
				"idle-crane", "damaged-idle-crane", "idle-waves", "damaged-idle-waves",
				"repair", "damaged-repair", "production", "damaged-production"
			};
			foreach (var overlay in expectedYardOverlays)
				Assert.That(yayardSeq.ContainsKey(overlay), Is.True, $"yayard missing sequence '{overlay}'");

			var ra2Voxels = MiniYaml.Load(ra2ModData.DefaultFileSystem, ra2ModData.Manifest.ModelSequences, null).ToDictionary(n => n.Key, n => n.Value);
			Assert.That(ra2Voxels["vlad"].ToDictionary()["empty"].Value, Is.EqualTo("vladwo"));
			Assert.That(ra2Voxels.ContainsKey("subt"), Is.True);

			var ra2Voices = MiniYaml.Load(ra2ModData.DefaultFileSystem, ra2ModData.Manifest.Voices, null).ToDictionary(n => n.Key, n => n.Value);
			Assert.That(ra2Voices.ContainsKey("LandingCraftVoice"), Is.True);
			Assert.That(ra2Voices.ContainsKey("SubVoice"), Is.True);

			var yrVoices = MiniYaml.Load(yrModData.DefaultFileSystem, yrModData.Manifest.Voices, null).ToDictionary(n => n.Key, n => n.Value);
			foreach (var v in new[]
			{
				"AegisVoice", "AircraftCarrierVoice", "AlliedHoverVoice", "SovietHoverVoice",
				"TyphoonSubVoice", "SeaScorpionVoice", "TugBoatVoice", "CruiseShipVoice", "BoomerVoice", "YuriHoverVoice"
			})
				Assert.That(yrVoices.ContainsKey(v), Is.True, $"YR missing voice set '{v}'");

			var boomerVoiceDict = yrVoices["BoomerVoice"].ToDictionary()["Voices"].ToDictionary();
			Assert.That(boomerVoiceDict["AttackWater"].Value, Does.Contain("vbooa2f"));
			Assert.That(boomerVoiceDict["AttackLand"].Value, Does.Contain("vbooa1f"));
		}

		[TestCase(TestName = "Simulation: Boomer stealth torpedoes, CruiseLauncher surfacing + dual voices, and Squid Unnatural immunity")]
		public void Sim_BoomerStealthDecloakDualVoiceAndSquidImmunity()
		{
			using var sim = new NavalSim(yrModData, yrMapTemplateDir);

			// 1. Spawn Boomer in water and let it submerge cleanly
			var bsub = sim.Spawn("bsub", sim.Yuri, sim.Cell(24, 16));
			var cloak = bsub.Trait<Cloak>();
			sim.Tick(35);
			Assert.That(cloak.Cloaked, Is.True, "Boomer must submerge within 35 ticks.");

			// 2. Attacking an enemy surface ship plays AttackWater voice, fires VoxelTorpedo, and keeps Boomer submerged
			var enemyShip = sim.Spawn("dest", sim.Allies, sim.Cell(24, 21), UnitStance.HoldFire);
			var shipHp0 = enemyShip.Trait<Health>().HP;

			var waterAttackOrder = new Order("Attack", bsub, Target.FromActor(enemyShip), false);
			var waterVoice = bsub.TraitsImplementing<IOrderVoice>()
				.Select(v => v.VoicePhraseForOrder(bsub, waterAttackOrder))
				.FirstOrDefault(p => p != null);
			Assert.That(waterVoice, Is.EqualTo("AttackWater"), "Targeting a ship must select BoomerAttackWaterCommand.");

			bsub.ResolveOrder(waterAttackOrder);
			sim.Tick(60);
			Assert.That(enemyShip.IsDead || enemyShip.Trait<Health>().HP < shipHp0, Is.True,
				"Boomer VoxelTorpedo must damage enemy ship.");
			Assert.That(cloak.Cloaked, Is.True,
				"Boomer firing BoomerTorpedo (DecloakToFire=no) must remain submerged.");

			// 3. Attacking an enemy land structure plays AttackLand voice, launches cmisl, and surfaces (uncloaks) Boomer
			enemyShip.Dispose();
			var landTarget = sim.Spawn("gapowr", sim.Allies, sim.Cell(10, 16));
			var landAttackOrder = new Order("Attack", bsub, Target.FromActor(landTarget), false);
			var landVoice = bsub.TraitsImplementing<IOrderVoice>()
				.Select(v => v.VoicePhraseForOrder(bsub, landAttackOrder))
				.FirstOrDefault(p => p != null);
			Assert.That(landVoice, Is.EqualTo("AttackLand"), "Targeting land must select BoomerAttackLandCommand.");

			var missilesBefore = bsub.Trait<MissileSpawnerParent>().LoadedMissiles;
			bsub.ResolveOrder(landAttackOrder);
			var surfaced = false;
			for (var t = 0; t < 40; t++)
			{
				sim.Tick(1);
				if (!cloak.Cloaked)
				{
					surfaced = true;
					break;
				}
			}

			Assert.That(surfaced, Is.True, "Boomer launching CruiseLauncher (DecloakToFire=yes) must surface/uncloak.");
			Assert.That(bsub.Trait<MissileSpawnerParent>().LoadedMissiles, Is.LessThan(missilesBefore),
				"Boomer must launch cruise missiles at land target regardless of hull facing (OmniFire=yes).");

			// 4. Giant Squid cannot grapple Boomer (Unnatural=yes) and must punch it instead, surfacing to punch
			landTarget.Dispose();
			bsub.CancelActivity();
			var squid = sim.Spawn("sqd", sim.Soviets, sim.Cell(24, 17));
			squid.Trait<AutoTarget>().SetStance(squid, UnitStance.HoldFire);
			var squidCloak = squid.Trait<Cloak>();
			sim.Tick(35);
			Assert.That(squidCloak.Cloaked, Is.True, "Giant Squid should submerge before attacking.");

			var bsubHpBefore = bsub.Trait<Health>().HP;
			squid.ResolveOrder(new Order("Attack", squid, Target.FromActor(bsub), false));
			var squidSurfaced = false;
			for (var t = 0; t < 50; t++)
			{
				sim.Tick(1);
				if (!squidCloak.Cloaked)
					squidSurfaced = true;
			}

			Assert.That(bsub.TraitOrDefault<Parasiteable>(), Is.Null, "Boomer must not be Parasiteable.");
			Assert.That(bsub.Trait<Health>().HP, Is.LessThan(bsubHpBefore),
				"Giant Squid must damage Boomer directly via SquidPunch instead of grappling.");
			Assert.That(squid.IsInWorld, Is.True, "Giant Squid must remain in world (not attached as parasite).");
			Assert.That(squidSurfaced, Is.True, "Giant Squid must surface when executing SquidPunch (DecloakToFire=yes).");
		}

		[TestCase(TestName = "Simulation: Destroyer NavalTargeting=1 vs surfaced sub, VoxelTorpedo, and heavy ship sinking")]
		public void Sim_DestroyerNavalTargetingSubTorpedoAndSinking()
		{
			using var sim = new NavalSim(yrModData, yrMapTemplateDir);

			// 1. Destroyer uses ASW Osprey (NOT 155mm) even against a surfaced/uncloaked submarine (retail NavalTargeting=1)
			var dest = sim.Spawn("dest", sim.Allies, sim.Cell(22, 10));
			var sub = sim.Spawn("sub", sim.Soviets, sim.Cell(22, 15));
			sub.Trait<AutoTarget>().SetStance(sub, UnitStance.HoldFire);

			// Force sub uncloaked (surfaced)
			sub.Trait<Cloak>().Uncloak(200);
			sim.Tick(1);
			Assert.That(sub.Trait<Cloak>().Cloaked, Is.False, "Setup: sub must be surfaced/uncloaked.");

			var destAttacks = dest.TraitsImplementing<AttackFollow>().ToArray();
			var cannonAttack = destAttacks.Single(a => a.Info.Armaments.Contains("primary"));
			var aswAttack = destAttacks.Single(a => a.Info.Armaments.Contains("asw"));
			var subTarget = Target.FromActor(sub);

			Assert.That(cannonAttack.HasAnyValidWeapons(subTarget), Is.False,
				"Destroyer 155mm must NOT target surfaced Submergeable units (retail NavalTargeting=1).");
			Assert.That(aswAttack.HasAnyValidWeapons(subTarget), Is.True,
				"Destroyer ASWLauncher must target surfaced Submergeable units (retail NavalTargeting=1).");

			dest.ResolveOrder(new Order("Attack", dest, subTarget, false));
			sim.Tick(5);
			Assert.That(dest.Trait<CarrierParent>().GetChildrenInsideCount(), Is.EqualTo(0),
				"Destroyer must launch its ASW Osprey against surfaced sub.");

			// 2. Typhoon Sub stays submerged when firing VoxelTorpedo
			dest.Dispose();
			sub.Dispose();
			var stealthSub = sim.Spawn("sub", sim.Soviets, sim.Cell(26, 10));
			var targetShip = sim.Spawn("dest", sim.Allies, sim.Cell(26, 15));
			targetShip.Trait<AutoTarget>().SetStance(targetShip, UnitStance.HoldFire);
			sim.Tick(35);
			Assert.That(stealthSub.Trait<Cloak>().Cloaked, Is.True);

			var targetHp0 = targetShip.Trait<Health>().HP;
			stealthSub.ResolveOrder(new Order("Attack", stealthSub, Target.FromActor(targetShip), false));
			sim.Tick(80);
			Assert.That(targetShip.IsDead || targetShip.Trait<Health>().HP < targetHp0, Is.True,
				"Typhoon Sub VoxelTorpedo must hit enemy ship.");
			Assert.That(stealthSub.Trait<Cloak>().Cloaked, Is.True,
				"Typhoon Sub firing SubTorpedo (DecloakToFire=no) must stay submerged.");

			// 3. Heavy ships (Weight >= 3.0: dest, vlad) spawn SinkingShipEffect on water death; lightweight lcrf (Weight=1) does not
			var sinkingDest = sim.Spawn("dest", sim.Allies, sim.Cell(24, 24));
			var vlad = sim.Spawn("vlad", sim.Soviets, sim.Cell(28, 24));
			var hover = sim.Spawn("lcrf", sim.Allies, sim.Cell(24, 28));

			var sinkCountBefore = sim.World.Effects.OfType<SinkingShipEffect>().Count();
			hover.Kill(sinkingDest);
			sim.Tick(2);
			Assert.That(sim.World.Effects.OfType<SinkingShipEffect>().Count(), Is.EqualTo(sinkCountBefore),
				"LCRF (Weight=1 < 3.0) must NOT spawn SinkingShipEffect.");

			sinkingDest.Kill(vlad);
			vlad.Kill(sinkingDest);
			sim.Tick(2);
			Assert.That(sim.World.Effects.OfType<SinkingShipEffect>().Count(), Is.GreaterThanOrEqualTo(sinkCountBefore + 2),
				"Destroyed DEST (Weight=3) and VLAD (Weight=4) on water must spawn SinkingShipEffect.");
		}

		[TestCase(TestName = "Simulation: Hovercraft crush/Grinder/cargo and Giant Squid grapple + 3D rocking + Dolphin rescue")]
		public void Sim_HovercraftCrusherGrinderAndSquidGrappleDolphinRescue()
		{
			using var sim = new NavalSim(yrModData, yrMapTemplateDir);

			// 1. SAPC crushes enemy infantry on land; LCRF does not
			var sapc = sim.Spawn("sapc", sim.Soviets, sim.Cell(8, 10));
			var victimInf1 = sim.Spawn("e1", sim.Allies, sim.Cell(9, 10));
			victimInf1.Trait<AutoTarget>().SetStance(victimInf1, UnitStance.HoldFire);
			Assert.That(sapc.Trait<Mobile>().CanEnterCell(victimInf1.Location), Is.True,
				"SAPC (lcraft-crusher) must be allowed to enter enemy infantry cell to crush.");
			sapc.ResolveOrder(new Order("Move", sapc, Target.FromCell(sim.World, victimInf1.Location), false));
			for (var t = 0; t < 80 && !victimInf1.IsDead; t++)
			{
				victimInf1.CancelActivity();
				sim.Tick(1);
			}

			Assert.That(victimInf1.IsDead, Is.True, "SAPC (Crusher=yes) must crush enemy infantry on land.");

			var lcrf = sim.Spawn("lcrf", sim.Allies, sim.Cell(8, 14));
			var victimInf2 = sim.Spawn("e1", sim.Soviets, sim.Cell(9, 14));
			victimInf2.Trait<AutoTarget>().SetStance(victimInf2, UnitStance.HoldFire);
			Assert.That(lcrf.Trait<Mobile>().CanEnterCell(victimInf2.Location), Is.False,
				"LCRF (Crusher=no) must not be allowed to crush enemy infantry.");
			lcrf.ResolveOrder(new Order("Move", lcrf, Target.FromCell(sim.World, victimInf2.Location), false));
			sim.Tick(60);
			Assert.That(victimInf2.IsDead, Is.False, "LCRF (Crusher=no) must NOT crush enemy infantry.");

			// 2. YHVR drives into Yuri's Grinder on land and refunds 900 credits (Soylent=900)
			var grinder = sim.Spawn("yagrnd", sim.Yuri, sim.Cell(10, 22));
			var yhvr = sim.Spawn("yhvr", sim.Yuri, sim.Cell(8, 23));
			var yuriRes = sim.Yuri.PlayerActor.Trait<PlayerResources>();
			var cashBefore = yuriRes.Cash + yuriRes.Resources;
			yhvr.ResolveOrder(new Order("EnterGrinder", yhvr, Target.FromActor(grinder), false));
			sim.Tick(160);
			Assert.That(yhvr.IsDead || yhvr.Disposed || !yhvr.IsInWorld, Is.True, "YHVR must enter Grinder.");
			Assert.That(yuriRes.Cash + yuriRes.Resources, Is.EqualTo(cashBefore + 900),
				"Grinding YHVR must refund Soylent=900 credits.");

			// 3. Giant Squid stealth-grapples surface ship, paralyzes & rocks it in 3D, and Dolphin frees it
			var ship = sim.Spawn("dest", sim.Allies, sim.Cell(24, 18));
			ship.Trait<AutoTarget>().SetStance(ship, UnitStance.HoldFire);
			var squid = sim.Spawn("sqd", sim.Soviets, sim.Cell(24, 19));
			var para = ship.Trait<Parasiteable>();

			squid.ResolveOrder(new Order("Attack", squid, Target.FromActor(ship), false));
			sim.Tick(35);
			Assert.That(para.IsParasitized, Is.True, "Giant Squid must grapple Allied Destroyer.");
			Assert.That(((ISpeedModifier)para).GetSpeedModifier(), Is.EqualTo(0), "Grappled ship must be paralyzed.");

			// Verify 3D voxel rocking orientation modifier is active during grapple
			sim.Tick(8);
			var baseRot = new WRot(WAngle.Zero, WAngle.Zero, WAngle.Zero);
			var rockedRot = ((IVoxelOrientationModifier)para).ModifyVoxelOrientation(ship, baseRot);
			Assert.That(rockedRot, Is.Not.EqualTo(baseRot), "Grappled ship must rock visually via IVoxelOrientationModifier.");

			// Allied Dolphin frees the grappled ship without harming an adjacent friendly Dolphin
			var allyDolphin = sim.Spawn("dlph", sim.Allies, sim.Cell(24, 14));
			var bystanderDolphin = sim.Spawn("dlph", sim.Allies, sim.Cell(24, 16));
			var bystanderHp0 = bystanderDolphin.Trait<Health>().HP;
			allyDolphin.ResolveOrder(new Order("Attack", allyDolphin, Target.FromActor(ship), false));
			sim.Tick(50);

			Assert.That(para.IsParasitized, Is.False, "Dolphin SonicZapDetach must free grappled allied ship.");
			Assert.That(bystanderDolphin.Trait<Health>().HP, Is.EqualTo(bystanderHp0),
				"Dolphin sonic wave must not damage friendly Dolphins (TypeImmune=yes).");
		}

		[TestCase(TestName = "Naval Sim: Aegis DistributedFire, OpportunityFire, and Elite 10-segment radial barrels")]
		public void Sim_AegisCruiser_DistributedFireOpportunityFireAndEliteRadialBarrels()
		{
			using var sim = new NavalSim(yrModData, yrMapTemplateDir);
			sim.Allies.Shroud.Disabled = true;

			// 1. DistributedFire: idle Aegis surrounded by 3 airborne Kirovs must spread Medusa hits across all 3 Kirovs
			var aegis = sim.Spawn("aegis", sim.Allies, sim.Cell(24, 16));
			var z1 = sim.SpawnAirborne("zep", sim.Soviets, sim.Cell(22, 12), 5600);
			var z2 = sim.SpawnAirborne("zep", sim.Soviets, sim.Cell(24, 11), 5600);
			var z3 = sim.SpawnAirborne("zep", sim.Soviets, sim.Cell(26, 12), 5600);
			foreach (var z in new[] { z1, z2, z3 })
				z.Trait<AutoTarget>().SetStance(z, UnitStance.HoldFire);

			var hp1 = z1.Trait<Health>().HP;
			var hp2 = z2.Trait<Health>().HP;
			var hp3 = z3.Trait<Health>().HP;

			sim.Tick(110);

			Assert.That(z1.Trait<Health>().HP, Is.LessThan(hp1), "DistributedFire must hit Kirov #1");
			Assert.That(z2.Trait<Health>().HP, Is.LessThan(hp2), "DistributedFire must cycle and hit Kirov #2");
			Assert.That(z3.Trait<Health>().HP, Is.LessThan(hp3), "DistributedFire must cycle and hit Kirov #3");

			foreach (var a in new[] { aegis, z1, z2, z3 })
				a.Dispose();
			sim.Tick(1);

			// 2. Manual Attack lock: explicit player Attack order keeps fire focused on the chosen Kirov
			var manualAegis = sim.Spawn("aegis", sim.Allies, sim.Cell(24, 24));
			var m1 = sim.SpawnAirborne("zep", sim.Soviets, sim.Cell(22, 26), 5600);
			var m2 = sim.SpawnAirborne("zep", sim.Soviets, sim.Cell(26, 26), 5600);
			m1.Trait<AutoTarget>().SetStance(m1, UnitStance.HoldFire);
			m2.Trait<AutoTarget>().SetStance(m2, UnitStance.HoldFire);
			var m1Hp0 = m1.Trait<Health>().HP;
			var m2Hp0 = m2.Trait<Health>().HP;

			manualAegis.ResolveOrder(new Order("Attack", manualAegis, Target.FromActor(m1), false));
			sim.Tick(75);
			Assert.That(m1.Trait<Health>().HP, Is.LessThan(m1Hp0 - 150), "Manual Attack order must focus multiple shots on Kirov #1");
			Assert.That(m2.Trait<Health>().HP, Is.EqualTo(m2Hp0), "Manual Attack order must NOT redistribute shots onto Kirov #2");

			foreach (var a in new[] { manualAegis, m1, m2 })
				a.Dispose();
			sim.Tick(1);

			// 3. OpportunityFire while moving + Elite 10-segment radial barrel cycling
			var eliteAegis = sim.Spawn("aegis", sim.Allies, sim.Cell(20, 14));
			eliteAegis.Trait<GainsExperience>().GiveLevels(2, silent: true);
			var moveStart = eliteAegis.CenterPosition;

			var targetZep = sim.SpawnAirborne("zep", sim.Soviets, sim.Cell(26, 10), 5600);
			targetZep.Trait<AutoTarget>().SetStance(targetZep, UnitStance.HoldFire);
			var targetZepHp0 = targetZep.Trait<Health>().HP;

			eliteAegis.ResolveOrder(new Order("Move", eliteAegis, Target.FromCell(sim.World, sim.Cell(20, 4)), false));
			sim.Tick(45);

			Assert.That((eliteAegis.CenterPosition - moveStart).HorizontalLength, Is.GreaterThan(1024),
				"Aegis Cruiser must keep sailing while OpportunityFire engages air targets.");
			Assert.That(targetZep.IsDead || targetZep.Trait<Health>().HP < targetZepHp0, Is.True,
				"Moving Elite Aegis must fire MedusaE missiles via OpportunityFire.");

			foreach (var a in new[] { eliteAegis, targetZep })
				if (!a.Disposed)
					a.Dispose();
			sim.Tick(1);

			// Directly verify Elite Armament (Burst=2, CycleBarrelsAcrossBursts=true) cycles all 10 unique radial yaws
			var checkAegis = sim.Spawn("aegis", sim.Allies, sim.Cell(29, 24));
			checkAegis.Trait<GainsExperience>().GiveLevels(2, silent: true);
			var checkZep = sim.SpawnAirborne("zep", sim.Soviets, sim.Cell(29, 28), 5600);
			checkZep.Trait<AutoTarget>().SetStance(checkZep, UnitStance.HoldFire);
			var checkArm = checkAegis.TraitsImplementing<Armament>().Single(a => a.Info.Weapon == "MedusaE");
			var currentBarrelField = typeof(Armament).GetField("currentBarrel", BindingFlags.Instance | BindingFlags.NonPublic);
			Assert.That(currentBarrelField, Is.Not.Null);
			var observedIndices = new HashSet<int>();
			checkAegis.ResolveOrder(new Order("Attack", checkAegis, Target.FromActor(checkZep), false));
			for (var t = 0; t < 60 && !checkZep.IsDead; t++)
			{
				sim.Tick(1);
				observedIndices.Add((int)currentBarrelField.GetValue(checkArm) % checkArm.Barrels.Length);
			}

			Assert.That(observedIndices.Count, Is.EqualTo(10),
				$"Elite Aegis MedusaE (Burst=2) must cycle across all 10 RadialFireSegments barrels (saw {observedIndices.Count}).");
		}

		[TestCase(TestName = "Simulation: Destroyer FireAngle=32, OpportunityFire (155mm + ASW), infinite manual ASW, ChronoDisable, XP forwarding, and wall damage")]
		public void Sim_DestroyerFullRetailParity()
		{
			using var sim = new NavalSim(yrModData, yrMapTemplateDir);

			// 1. FireAngle=32 (+-45 deg): Destroyer facing away from a surface ship does NOT shoot backwards;
			// it must pivot its hull into the +-45 deg forward arc before firing 155mm.
			var dest = sim.Spawn("dest", sim.Allies, sim.Cell(24, 14));
			dest.Trait<AutoTarget>().SetStance(dest, UnitStance.HoldFire);
			var targetShip = sim.Spawn("hyd", sim.Soviets, sim.Cell(24, 20));
			targetShip.Trait<AutoTarget>().SetStance(targetShip, UnitStance.HoldFire);
			var targetShipHp0 = targetShip.Trait<Health>().HP;

			// Point Destroyer directly opposite the target (180 degrees away)
			var toTargetYaw = (targetShip.CenterPosition - dest.CenterPosition).Yaw;
			dest.Trait<Mobile>().Facing = toTargetYaw + new WAngle(512);
			var primaryAttack = dest.TraitsImplementing<AttackFollow>().Single(a => a.Info.Armaments.Contains("primary"));
			Assert.That(primaryAttack.TargetInFiringArc(dest, Target.FromActor(targetShip), primaryAttack.Info.FacingTolerance), Is.False,
				"Target behind Destroyer must be outside FireAngle=32 (+-45 deg) firing arc.");

			dest.ResolveOrder(new Order("Attack", dest, Target.FromActor(targetShip), false));
			sim.Tick(5);
			Assert.That(targetShip.Trait<Health>().HP, Is.EqualTo(targetShipHp0),
				"Destroyer must NOT fire 155mm backwards before turning hull into FireAngle=32 arc.");

			sim.Tick(60);
			Assert.That(targetShip.IsDead || targetShip.Trait<Health>().HP < targetShipHp0, Is.True,
				"Destroyer must pivot hull into FireAngle=32 arc and fire 155mm at surface ship.");
			Assert.That(primaryAttack.TargetInFiringArc(dest, Target.FromActor(targetShip), primaryAttack.Info.FacingTolerance), Is.True,
				"Destroyer hull must have turned within FireAngle=32 (+-45 deg) of the surface target.");

			dest.Dispose();
			targetShip.Dispose();
			sim.Tick(1);

			// 2. OpportunityFire while moving: fires 155mm at forward surface target AND launches Osprey at submerged sub without stopping
			var forwardShip = sim.Spawn("hyd", sim.Soviets, sim.Cell(26, 20), UnitStance.HoldFire);
			var submergedSub = sim.Spawn("sub", sim.Soviets, sim.Cell(27, 23), UnitStance.HoldFire);
			sim.Tick(35);
			Assert.That(submergedSub.Trait<Cloak>().Cloaked, Is.True, "Setup: submarine must be submerged.");

			var movingDest = sim.Spawn("dest", sim.Allies, sim.Cell(24, 26));
			var moveStart = movingDest.CenterPosition;
			var forwardShipHp0 = forwardShip.Trait<Health>().HP;
			var subHp0 = submergedSub.Trait<Health>().HP;
			movingDest.Trait<Mobile>().Facing = (forwardShip.CenterPosition - movingDest.CenterPosition).Yaw;
			movingDest.ResolveOrder(new Order("Move", movingDest, Target.FromCell(sim.World, sim.Cell(24, 8)), false));

			var ospreyLaunchedOnMove = false;
			for (var t = 0; t < 110; t++)
			{
				sim.Tick(1);
				if (movingDest.Trait<CarrierParent>().GetChildrenInsideCount() == 0)
					ospreyLaunchedOnMove = true;
			}

			Assert.That((movingDest.CenterPosition - moveStart).HorizontalLength, Is.GreaterThan(2048),
				"Destroyer must continue sailing during OpportunityFire.");
			Assert.That(forwardShip.IsDead || forwardShip.Trait<Health>().HP < forwardShipHp0, Is.True,
				"Moving Destroyer must fire 155mm via OpportunityFire at forward surface targets.");
			Assert.That(ospreyLaunchedOnMove, Is.True,
				"Moving Destroyer must launch its ASW Osprey via OpportunityFire against detected submarines.");
			Assert.That(submergedSub.IsDead || submergedSub.Trait<Health>().HP < subHp0, Is.True,
				"Osprey launched during OpportunityFire must damage the submerged submarine.");

			movingDest.Dispose();
			forwardShip.Dispose();
			submergedSub.Dispose();
			sim.Tick(1);

			// 3. ASWLauncher Range=-2 (infinite manual targeting) vs AutoTarget ScanRadius=8 clamp
			var longRangeDest = sim.Spawn("dest", sim.Allies, sim.Cell(24, 4));
			var spotterDolphin = sim.Spawn("dlph", sim.Allies, sim.Cell(24, 22));
			spotterDolphin.Trait<AutoTarget>().SetStance(spotterDolphin, UnitStance.HoldFire);
			var distantSub = sim.Spawn("sub", sim.Soviets, sim.Cell(24, 24));
			distantSub.Trait<AutoTarget>().SetStance(distantSub, UnitStance.HoldFire);
			distantSub.Trait<Cloak>().Uncloak(200);
			var longRangeStart = longRangeDest.CenterPosition;

			// Idle Destroyer must NOT auto-launch across 20 cells (ScanRadius=8 clamp)
			sim.Tick(20);
			Assert.That(longRangeDest.Trait<CarrierParent>().GetChildrenInsideCount(), Is.EqualTo(1),
				"Idle Destroyer must respect ScanRadius=8 and not auto-launch Osprey at a 20-cell distant submarine.");

			// Manual Attack order on a spotted distant submarine launches Osprey immediately without sailing over
			longRangeDest.ResolveOrder(new Order("Attack", longRangeDest, Target.FromActor(distantSub), false));
			sim.Tick(6);
			Assert.That(longRangeDest.Trait<CarrierParent>().GetChildrenInsideCount(), Is.EqualTo(0),
				"Manual Attack order on a spotted distant sub must launch Osprey immediately (retail ASWLauncher Range=-2).");
			Assert.That((longRangeDest.CenterPosition - longRangeStart).HorizontalLength, Is.LessThan(256),
				"Destroyer must launch Osprey from range instead of sailing over to the distant sub.");

			longRangeDest.Dispose();
			spotterDolphin.Dispose();
			distantSub.Dispose();
			sim.Tick(1);

			// 4. ChronoDisable pauses BOTH 155mm and ASWLauncher
			var chronoDest = sim.Spawn("dest", sim.Allies, sim.Cell(22, 12));
			var chronoSub = sim.Spawn("sub", sim.Soviets, sim.Cell(22, 16));
			chronoSub.Trait<AutoTarget>().SetStance(chronoSub, UnitStance.HoldFire);
			var chronoExt = chronoDest.TraitsImplementing<ExternalCondition>().Single(c => c.Info.Condition == "chronodisable");
			chronoExt.GrantCondition(chronoDest, chronoDest, 120);
			chronoDest.ResolveOrder(new Order("Attack", chronoDest, Target.FromActor(chronoSub), false));
			sim.Tick(20);
			Assert.That(chronoDest.Trait<CarrierParent>().GetChildrenInsideCount(), Is.EqualTo(1),
				"Chrono-disabled Destroyer must NOT launch its ASW Osprey.");

			chronoDest.Dispose();
			chronoSub.Dispose();
			sim.Tick(1);

			// 5. Osprey submarine kill awards XP to parent Destroyer (promoting it to Veteran/Elite)
			// while Osprey stays Level 0 and returns cleanly to Destroyer helipad (loaded condition restored).
			var xpDest = sim.Spawn("dest", sim.Allies, sim.Cell(24, 10));
			var weakSub = sim.Spawn("sub", sim.Soviets, sim.Cell(24, 15));
			weakSub.Trait<AutoTarget>().SetStance(weakSub, UnitStance.HoldFire);
			weakSub.InflictDamage(xpDest, new Damage(weakSub.Trait<Health>().HP - 10));
			var xpBefore = xpDest.Trait<GainsExperience>().Experience;

			xpDest.ResolveOrder(new Order("Attack", xpDest, Target.FromActor(weakSub), false));
			var ospreyActor = (Actor)null;
			for (var t = 0; t < 240; t++)
			{
				sim.Tick(1);
				ospreyActor ??= sim.World.Actors.FirstOrDefault(a => a.Info.Name == "asw" && a.Owner == sim.Allies && a.IsInWorld);
				if (weakSub.IsDead && xpDest.Trait<CarrierParent>().GetChildrenInsideCount() == 1)
					break;
			}

			Assert.That(weakSub.IsDead, Is.True, "Osprey ASWBomb must destroy the damaged submarine.");
			Assert.That(xpDest.Trait<GainsExperience>().Experience, Is.GreaterThan(xpBefore),
				"Osprey kill XP must be forwarded to its parent Destroyer.");
			Assert.That(ospreyActor, Is.Not.Null);
			Assert.That(ospreyActor.Trait<GainsExperience>().Level, Is.EqualTo(0),
				"Retail ASW Osprey must remain Level 0 with no rank perks even after scoring kills.");
			Assert.That(xpDest.Trait<CarrierParent>().GetChildrenInsideCount(), Is.EqualTo(1),
				"Osprey must dock back onto the Destroyer stern helipad after completing its attack.");

			// Promote Destroyer to Elite and verify Osprey still stays Level 0 (no rank propagation)
			xpDest.Trait<GainsExperience>().GiveLevels(2, silent: true);
			sim.Tick(2);
			Assert.That(xpDest.Trait<GainsExperience>().Level, Is.EqualTo(2));
			Assert.That(ospreyActor.Trait<GainsExperience>().Level, Is.EqualTo(0),
				"Promoting Destroyer to Elite must NOT promote its ASW Osprey.");

			// 6. 155mm ARTYHE damages walls (Wall=yes)
			var shoreDest = sim.Spawn("dest", sim.Allies, sim.Cell(19, 12));
			var wall = sim.Spawn("gawall", sim.Soviets, sim.Cell(16, 12));
			var wallHp0 = wall.Trait<Health>().HP;
			shoreDest.Trait<Mobile>().Facing = (wall.CenterPosition - shoreDest.CenterPosition).Yaw;
			shoreDest.ResolveOrder(new Order("ForceAttack", shoreDest, Target.FromActor(wall), false));
			sim.Tick(60);
			Assert.That(wall.IsDead || wall.Trait<Health>().HP < wallHp0, Is.True,
				"Destroyer 155mm (ARTYHE Wall=yes) must damage walls.");
		}

		sealed class NavalSim : IDisposable
		{
			static readonly FieldInfo GameOrderManagerField =
				typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic);

			readonly OrderManager orderManager;
			readonly OrderManager previousOrderManager;

			public World World { get; }
			public Player Allies { get; }
			public Player Soviets { get; }
			public Player Yuri { get; }

			public static string CreateMapTemplate(ModData modData)
			{
				var mapDir = Path.Combine(Path.GetTempPath(), "nura2-naval-parity-map-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(mapDir);

				var tileset = modData.DefaultTerrainInfo["TEMPERATE"];
				var map = new Map(modData, tileset, new Size(34, 34));
				map.SetBounds(new PPos(1, 1), new PPos(32, 32));

				var clearTile = FindTileOfType(tileset, "Clear");
				var waterTile = FindTileOfType(tileset, "Water");
				foreach (var cell in map.AllCells)
					map.Tiles[cell] = clearTile;

				// Left half (x 1..17) is land; right half (x 18..32) is deep water
				for (var x = 18; x < 33; x++)
					for (var y = 1; y < 33; y++)
						map.Tiles[new MPos(x, y)] = waterTile;

				var spawn0 = new MPos(4, 4).ToCPos(map);
				var spawn1 = new MPos(14, 4).ToCPos(map);
				var spawn2 = new MPos(4, 28).ToCPos(map);

				const string PlayersYaml = @"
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

				map.PlayerDefinitions = MiniYaml.FromString(PlayersYaml, "naval-players").ToList();
				map.RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData));
				map.WeaponDefinitions = new MiniYaml("", BuildHeadlessWeapons(modData));
				map.ActorDefinitions =
				[
					new MiniYamlNode("Actor0", new MiniYaml("mpspawn",
						[new MiniYamlNode("Location", $"{spawn0.X},{spawn0.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor1", new MiniYaml("mpspawn",
						[new MiniYamlNode("Location", $"{spawn1.X},{spawn1.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor2", new MiniYaml("mpspawn",
						[new MiniYamlNode("Location", $"{spawn2.X},{spawn2.Y}"), new MiniYamlNode("Owner", "Neutral")]))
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
					"gapowr", "yagrnd", "gayard", "nayard", "yayard", "gawall",
					"e1", "dron", "caos", "zep",
					"lcrf", "dest", "asw", "aswhusk", "aegis", "dlph", "carrier", "hornet",
					"sapc", "sub", "hyd", "sqd", "dred", "vlad", "dmisl",
					"yhvr", "bsub", "cmisl", "tug", "cruise", "cdest"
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
					new("^ExistsInWorld", new MiniYaml("", [new MiniYamlNode("-RenderDebugState", "")])),
					new("^GainsExperience", new MiniYaml("",
					[
						new MiniYamlNode("GainsExperience", new MiniYaml("", [new MiniYamlNode("-LevelUpImage", "")]))
					]))
				};

				var inheritedParents = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
				{
					["vlad"] = "dred",
					["cdest"] = "dest",
					["yhvr"] = "lcrf",
					["cmisl"] = "dmisl"
				};
				var childRedeclaredKeys = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase)
				{
					["vlad"] = ["RenderVoxels", "RenderSprites"],
					["cmisl"] = ["RenderVoxels"],
					["yhvr"] = ["RenderVoxels"]
				};

				// Process base actors before inheriting actors so child actors do not emit duplicate removals
				var orderedActors = modData.DefaultRules.Actors
					.Where(kv => headlessActorSet.Contains(kv.Key))
					.OrderBy(kv => inheritedParents.ContainsKey(kv.Key) ? 1 : 0)
					.ToList();

				var strippedByActor = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
				foreach (var (actorName, actorInfo) in orderedActors)
				{
					var yamlActorKey = actorName switch
					{
						"world" => "World",
						"player" => "Player",
						_ => actorName
					};

					var parentStripped = inheritedParents.TryGetValue(actorName, out var parentName)
						&& strippedByActor.TryGetValue(parentName, out var ps)
						? ps
						: null;

					var removals = new List<MiniYamlNode>();
					var seenKeys = new HashSet<string>();
					var myStripped = new HashSet<string>();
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
								myStripped.Add(key);
								var redeclared = childRedeclaredKeys.TryGetValue(actorName, out var rk) && rk.Contains(key);
								if (parentStripped == null || !parentStripped.Contains(key) || redeclared)
								{
									removals.Add(new MiniYamlNode("-" + key, ""));
									if (typeName == "QuantizeFacingsFromSequence")
										removals.Add(new MiniYamlNode("BodyOrientation", new MiniYaml("", [new MiniYamlNode("QuantizedFacings", "0")])));
								}
							}
						}
					}

					strippedByActor[actorName] = myStripped;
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

			public NavalSim(ModData modData, string mapDir)
			{
				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Naval parity test map custom rules failed to load: {reloaded.InvalidCustomRulesException}");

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

			public Actor Spawn(string actorType, Player owner, CPos location, UnitStance? initialStance = null)
			{
				var actor = World.CreateActor(actorType,
				[
					new OwnerInit(owner),
					new LocationInit(location),
					new FacingInit(WAngle.Zero),
				]);
				if (initialStance.HasValue)
					actor.TraitOrDefault<AutoTarget>()?.SetStance(actor, initialStance.Value);
				Tick(1);
				return actor;
			}

			public Actor SpawnAirborne(string actorType, Player owner, CPos location, int altitude)
			{
				var pos = World.Map.CenterOfCell(location) + new WVec(0, 0, altitude);
				var actor = World.CreateActor(actorType,
				[
					new OwnerInit(owner),
					new CenterPositionInit(pos),
					new FacingInit(WAngle.Zero),
				]);
				Tick(1);
				return actor;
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
