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
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.Common.Traits.Sound;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.Projectiles;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.RA2.Traits.Render;
using OpenRA.Mods.RA2.Traits.SupportPowers;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2KirovAndSiegeChopperParityTest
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
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-kirov-schp-test-" + Guid.NewGuid().ToString("N"));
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
			ra2MapTemplateDir = ParitySim.CreateMapTemplate(ra2ModData, "TEMPERATE");
			Game.ModData = yrModData;
			yrMapTemplateDir = ParitySim.CreateMapTemplate(yrModData, "DESERT");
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
					// Ignore cleanup races on Windows file handles.
				}
			}
		}

		[TestCase(TestName = "Kirov Airship: full retail RA2 & YR rules, voxel bomb, audio, self-heal, Iron Curtain, and husk parity")]
		public void KirovRetailRulesParity()
		{
			var ra2Zep = ra2Rules.Actors["zep"];
			var yrZep = yrRules.Actors["zep"];
			var ra2Husk = ra2Rules.Actors["zephusk"];

			// Core stats & RA2 vs YR armor parity
			Assert.That(ra2Zep.TraitInfo<ValuedInfo>().Cost, Is.EqualTo(2000));
			Assert.That(ra2Zep.TraitInfo<HealthInfo>().HP, Is.EqualTo(2000));
			Assert.That(ra2Zep.TraitInfo<ArmorInfo>().Type, Is.EqualTo("Light"));
			Assert.That(yrZep.TraitInfo<ArmorInfo>().Type, Is.EqualTo("Medium"));
			Assert.That(ra2Zep.TraitInfo<RevealsShroudInfo>().Range, Is.EqualTo(WDist.FromCells(8)));

			// BalloonHover: never lands, no wobble, slow climb, takes off on creation
			var air = ra2Zep.TraitInfo<AircraftInfo>();
			Assert.That(air.CanHover, Is.True);
			Assert.That(air.CanForceLand, Is.False);
			Assert.That(air.IdleBehavior, Is.EqualTo(IdleBehaviorType.None));
			Assert.That(air.TakeOffOnCreation, Is.True);
			Assert.That(air.AltitudeVelocity.Length, Is.EqualTo(36));
			Assert.That(air.Speed, Is.EqualTo(25));
			Assert.That(ra2Zep.TraitInfoOrDefault<HoversInfo>(), Is.Null, "Retail ZEP has JumpjetNoWobbles=yes.");

			// Self-healing (retail SelfHealUnitAmount=5, SelfHealUnitFrames=75 @15fps = 125 ticks @25fps, up to 50% HP)
			var selfHeal = ra2Zep.TraitInfos<ChangesHealthInfo>().First(c => c.StartIfBelow == 50);
			Assert.That(selfHeal.Step, Is.EqualTo(5));
			Assert.That(selfHeal.Delay, Is.EqualTo(125));

			// Iron Curtainable, Crate stat modifiers, and YR Industrial Plant discount
			Assert.That(ra2Zep.TraitInfos<ExternalConditionInfo>().Any(c => c.Condition == "invulnerability"), Is.True);
			Assert.That(ra2Zep.TraitInfos<ExternalConditionInfo>().Any(c => c.Condition == "crate-firepower"), Is.True);
			Assert.That(yrZep.TraitInfos<ProductionCostMultiplierInfo>().Any(c => c.Multiplier == 75), Is.True);

			// Global build voice announcement ("Kirov reporting!")
			var announcement = ra2Zep.TraitInfo<VoiceAnnouncementInfo>();
			Assert.That(announcement.Voice, Is.EqualTo("Build"));
			Assert.That(announcement.OneShot, Is.True);
			Assert.That(announcement.ValidRelationships.HasRelationship(PlayerRelationship.Enemy), Is.True);

			// Belly fire offset (art.ini PrimaryFireFLH=-50,0,-140)
			foreach (var arm in ra2Zep.TraitInfos<ArmamentInfo>())
				Assert.That(arm.LocalOffset, Does.Contain(new WVec(-50, 0, -140)));

			// BlimpBomb & BlimpBombE: VoxelGravityBomb (zbomb.vxl), exact retail CellSpread=2 / PercentAtMax=.5, ExplosionDeath, Elite sound
			var bomb = ra2Rules.Weapons["blimpbomb"];
			var bombE = ra2Rules.Weapons["blimpbombe"];
			Assert.That(bomb.Range, Is.EqualTo(new WDist(1536)));
			Assert.That(bomb.ReloadDelay, Is.EqualTo(50));
			Assert.That(bomb.Report, Does.Contain("vkiratta.wav"));
			Assert.That(bomb.Projectile, Is.InstanceOf<VoxelGravityBombInfo>());

			var voxelProj = (VoxelGravityBombInfo)bomb.Projectile;
			Assert.That(voxelProj.Image, Is.EqualTo("zbomb"));
			Assert.That(voxelProj.Shadow, Is.False);

			var dam = bomb.Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(dam.Damage, Is.EqualTo(250));
			Assert.That(dam.Range, Is.EqualTo((WDist[])[WDist.Zero, WDist.FromCells(2), new WDist(2049)]));
			Assert.That(dam.Falloff, Is.EqualTo((int[])[100, 50, 0]));
			Assert.That(dam.DamageTypes.Contains("ExplosionDeath"), Is.True);
			Assert.That(dam.ValidTargets.Contains("Wall"), Is.True);

			var eliteEffect = bombE.Warheads.OfType<CreateEffectWarhead>().First();
			Assert.That(eliteEffect.Explosions, Does.Contain("kirovtesla"));
			Assert.That(eliteEffect.ImpactSounds, Does.Contain("vkirbo2a.wav"));
			Assert.That(eliteEffect.ImpactSounds, Does.Contain("vkirbo2b.wav"));

			// Retail RA2/YR Kirov husk crash: no mid-air pop or fireballs, stays level (TiltCrashJumpjet=no),
			// spins slowly in yaw (JumpjetTurnRate=2 -> ~5 WAngle/tick), descends at Climb+Crash (6+12=18 -> Velocity 80, ~70 ticks),
			// trails damaged smallsmoke, plays KirovDie, and detonates with retail 250-dmg BlimpHE TWLT070 + KirovCrash on impact
			Assert.That(ra2Zep.TraitInfoOrDefault<FireWarheadsOnDeathInfo>(), Is.Null,
				"Retail ZEP UnitClass::Crash triggers no mid-air pop explosion when HP hits zero.");

			var huskFall = ra2Husk.TraitInfo<FallsToEarthInfo>();
			Assert.That(huskFall.Velocity.Length, Is.EqualTo(80));
			Assert.That(huskFall.MaximumSpinSpeed, Is.EqualTo(new WAngle(5)));
			Assert.That(huskFall.TargetPitch, Is.EqualTo(WAngle.Zero), "Retail ZEP has TiltCrashJumpjet=no and must stay level while crashing.");
			Assert.That(huskFall.PitchSpeed, Is.EqualTo(WAngle.Zero));
			Assert.That(huskFall.TargetRoll, Is.EqualTo(WAngle.Zero), "Retail ZEP has TiltCrashJumpjet=no and must not roll while crashing.");
			Assert.That(huskFall.RollSpeed, Is.EqualTo(WAngle.Zero));
			Assert.That(huskFall.Moves, Is.True);
			Assert.That(huskFall.Explosion, Is.EqualTo("KirovExplode"));
			Assert.That(huskFall.CrashExplosion, Is.Null, "Retail ZEP does not spawn periodic mid-air fireball bursts while crashing.");
			Assert.That(huskFall.CrashSounds, Does.Contain("vkirdiea.wav"));
			var huskTrails = ra2Husk.TraitInfos<LeavesTrailsInfo>().ToArray();
			Assert.That(huskTrails.Length, Is.EqualTo(1));
			Assert.That(huskTrails[0].Image, Is.EqualTo("smallsmoke"),
				"Retail ZEP crash trail uses SmallGreySSys (smallsmoke), not largefire building flames.");
			Assert.That(huskTrails[0].Offsets.All(o => o.Z > 0), Is.True,
				"Kirov crash smoke must offset above hull centerline so it is not occluded behind the voxel.");

			var kirovExplode = ra2Rules.Weapons["kirovexplode"];
			var kirovCrashDam = kirovExplode.Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(kirovCrashDam.Damage, Is.EqualTo(250));
			Assert.That(kirovCrashDam.Range, Is.EqualTo((WDist[])[WDist.Zero, WDist.FromCells(2), new WDist(2049)]));
			Assert.That(kirovCrashDam.Falloff, Is.EqualTo((int[])[100, 50, 0]));
			Assert.That(kirovCrashDam.ValidTargets.Contains("Wall"), Is.True);

			var kirovCrashEffects = kirovExplode.Warheads.OfType<CreateEffectWarhead>().ToArray();
			Assert.That(kirovCrashEffects.Length, Is.EqualTo(2),
				"KirovExplode must trigger retail BlimpHE TWLT070 on ground and huge_watersplash on water.");
			Assert.That(kirovCrashEffects.All(e => !e.ImpactActors), Is.True,
				"KirovExplode visual warheads must set ImpactActors: false so actors underneath never suppress the explosion.");
			Assert.That(kirovCrashEffects.Any(e => e.ImpactSounds.Contains("vkircraa.wav")), Is.True);
			Assert.That(kirovCrashEffects.Any(e => e.Explosions.Contains("large_twlt")), Is.True);
			Assert.That(kirovCrashEffects.Any(e => e.Explosions.Contains("huge_watersplash") && e.ValidTargets.Contains("Water")), Is.True);
			Assert.That(kirovExplode.Warheads.OfType<ShakeScreenWarhead>().Any(), Is.False);

			var apocCrash = ra2Rules.Weapons["apocexplode"].Warheads.OfType<CreateEffectWarhead>().First();
			var planeCrash = ra2Rules.Weapons["planeexplode"].Warheads.OfType<CreateEffectWarhead>().First();
			Assert.That(apocCrash.ImpactSounds, Does.Not.Contain("vkircraa.wav"));
			Assert.That(planeCrash.ImpactSounds, Does.Not.Contain("vkircraa.wav"));
			Assert.That(planeCrash.ImpactSounds, Does.Contain("vaircraa.wav"));
		}

		[TestCase(TestName = "Soviet Siege Chopper: full retail YR rules, rotors, deploy animation, weapons, audio, roof exit, and crash husk parity")]
		public void SiegeChopperRetailRulesParity()
		{
			var schp = yrRules.Actors["schp"];
			var husk = yrRules.Actors["schphusk"];

			// Core stats, prerequisites (NAWEAP + any Battle Lab TECH), Iron Curtain, crates, Industrial Plant
			Assert.That(schp.TraitInfo<ValuedInfo>().Cost, Is.EqualTo(1400));
			Assert.That(schp.TraitInfo<HealthInfo>().HP, Is.EqualTo(300));
			Assert.That(schp.TraitInfo<ArmorInfo>().Type, Is.EqualTo("Light"));
			Assert.That(schp.TraitInfo<RevealsShroudInfo>().Range, Is.EqualTo(WDist.FromCells(7)));
			Assert.That(schp.TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("tech"));
			Assert.That(schp.TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("~naweap"));
			Assert.That(schp.TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("~!mode.navalwar"));
			Assert.That(schp.TraitInfos<ExternalConditionInfo>().Any(c => c.Condition == "invulnerability"), Is.True);
			Assert.That(schp.TraitInfos<ExternalConditionInfo>().Any(c => c.Condition == "crate-firepower"), Is.True);
			Assert.That(schp.TraitInfos<ProductionCostMultiplierInfo>().Any(c => c.Multiplier == 75), Is.True);

			// Jumpjet flight parity with retail SCHP/SHAD + hover + rotor ambient loop
			var air = schp.TraitInfo<AircraftInfo>();
			Assert.That(air.CruiseAltitude.Length, Is.EqualTo(3072));
			Assert.That(air.Speed, Is.EqualTo(140));
			Assert.That(air.TurnSpeed.Angle, Is.EqualTo(40));
			Assert.That(air.AltitudeVelocity.Length, Is.EqualTo(120));
			Assert.That(air.CanForceLand, Is.False);
			Assert.That(schp.TraitInfoOrDefault<HoversInfo>(), Is.Not.Null);
			Assert.That(schp.TraitInfos<AmbientSoundInfo>().Any(s => s.SoundFiles.Contains("vcholo2a.wav")), Is.True);

			// Animated spinning rotors (WithVoxelHelicopterBody) + SCHPDEPL deploy animation + vchodepa sound + muzzle flashes
			Assert.That(schp.TraitInfoOrDefault<WithVoxelHelicopterBodyInfo>(), Is.Not.Null);
			var deployAnim = schp.TraitInfoOrDefault<WithVoxelDeployAnimationInfo>();
			Assert.That(deployAnim, Is.Not.Null);
			Assert.That(deployAnim.Sequence, Is.EqualTo("deploy"));

			var deploy = schp.TraitInfo<GrantConditionOnDeployInfo>();
			Assert.That(deploy.LandBeforeDeploy, Is.True);
			Assert.That(deploy.UndeployOnMove, Is.True);
			Assert.That(deploy.DeploySounds, Does.Contain("vchodepa.wav"));
			Assert.That(deploy.UndeploySounds, Does.Contain("vchodepa.wav"));
			Assert.That(schp.TraitInfoOrDefault<WithMuzzleOverlayInfo>(), Is.Not.Null);

			// Separate airborne vs deployed attack voice phrases
			Assert.That(schp.TraitInfo<AttackAircraftInfo>().Voice, Is.EqualTo("AttackAir"));
			Assert.That(schp.TraitInfo<AttackTurretedInfo>().Voice, Is.EqualTo("AttackDeployed"));

			// Airborne weapon (BlackHawkCannon / BlackHawkCannonE parity - NOT unit voice lines!)
			var airGun = yrRules.Weapons["siegechoppercannon"];
			var airGunE = yrRules.Weapons["siegechoppercannone"];
			Assert.That(airGun.Report, Does.Contain("vblhatta.wav"));
			Assert.That(airGun.Report, Does.Not.Contain("vchoa1a.wav"));
			Assert.That(airGun.Range, Is.EqualTo(WDist.FromCells(6)));
			Assert.That(airGun.ReloadDelay, Is.EqualTo(40));
			Assert.That(airGun.ValidTargets.Contains("Air"), Is.True);

			var airDamE = airGunE.Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(airDamE.Damage, Is.EqualTo(40));
			Assert.That(airDamE.Versus["Flak"], Is.EqualTo(100));
			Assert.That(airDamE.Versus["Plate"], Is.EqualTo(100));
			Assert.That(airDamE.Versus["Light"], Is.EqualTo(60));
			Assert.That(airDamE.Versus["Medium"], Is.EqualTo(40));
			Assert.That(airDamE.Versus["Heavy"], Is.EqualTo(40));
			Assert.That(airDamE.DamageTypes.Contains("Prone80Percent"), Is.True);

			// Deployed artillery (160mm / 160mmE parity: Blockable=false, CellSpread=1, PercentAtMax=.25, Burst=2 elite)
			var art = yrRules.Weapons["siegechopper160mm"];
			var artE = yrRules.Weapons["siegechopper160mme"];
			Assert.That(art.Range, Is.EqualTo(WDist.FromCells(12)));
			Assert.That(art.ReloadDelay, Is.EqualTo(100));
			Assert.That(art.Report, Does.Contain("vchoat2a.wav"));
			Assert.That(((BulletInfo)art.Projectile).Blockable, Is.False);
			Assert.That(artE.Burst, Is.EqualTo(2));

			var artDam = art.Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(artDam.Damage, Is.EqualTo(90));
			Assert.That(artDam.Range, Is.EqualTo((WDist[])[WDist.Zero, WDist.FromCells(1), new WDist(1025)]));
			Assert.That(artDam.Falloff, Is.EqualTo((int[])[100, 25, 0]));
			Assert.That(artDam.ValidTargets.Contains("Wall"), Is.True);

			// Crashable husk when airborne, immediate ground explosion when deployed
			var spawnHusk = schp.TraitInfo<SpawnActorOnDeathInfo>();
			Assert.That(spawnHusk.Actor, Is.EqualTo("schphusk"));
			Assert.That(husk.TraitInfoOrDefault<WithVoxelHelicopterBodyInfo>(), Is.Not.Null);
			var schpFall = husk.TraitInfo<FallsToEarthInfo>();
			Assert.That(schpFall.Explosion, Is.EqualTo("SiegeChopperCrash"));
			Assert.That(schpFall.CrashSounds, Does.Contain("vchodiea.wav"));
			Assert.That(schpFall.TargetPitch, Is.Not.EqualTo(WAngle.Zero));
			Assert.That(schpFall.CrashExplosion, Is.EqualTo("AirCrashBurst"));

			var crashEffects = yrRules.Weapons["siegechoppercrash"].Warheads.OfType<CreateEffectWarhead>().ToArray();
			Assert.That(crashEffects.Any(e => e.ImpactSounds.Contains("vaircraa.wav")), Is.True);
			Assert.That(crashEffects.All(e => !e.ImpactActors), Is.True);
			Assert.That(crashEffects.Any(e => e.ValidTargets.Contains("Water")), Is.True);

			// War Factory roof hatch opens for schp
			Assert.That(yrRules.Actors["naweap"].TraitInfos<GrantConditionOnProductionInfo>().Any(g => g.Actors.Contains("schp")), Is.True);
			Assert.That(yrRules.Actors["gaweap"].TraitInfos<GrantConditionOnProductionInfo>().Any(g => g.Actors.Contains("schp")), Is.True);
		}

		[TestCase(TestName = "Simulation: Kirov drops VoxelGravityBomb, self-heals, and crashes slowly as zephusk")]
		public void Sim_KirovVoxelBombSelfHealAndHuskCrash()
		{
			using var sim = new ParitySim(ra2ModData, ra2MapTemplateDir);

			var kirov = sim.Spawn("zep", sim.Soviets, sim.Cell(12, 12));
			var targetBld = sim.Spawn("gapowr", sim.Allies, sim.Cell(13, 12));

			// Lift Kirov off to airborne altitude
			ParitySim.IssueOrder(new Order("Move", kirov, Target.FromCell(sim.World, sim.Cell(12, 11)), false));
			sim.Tick(40);
			Assert.That(sim.World.Map.DistanceAboveTerrain(kirov.CenterPosition).Length, Is.GreaterThan(0),
				"Kirov must climb into the air.");

			// Verify rookie self-healing below 50% HP
			var health = kirov.Trait<IHealth>();
			kirov.InflictDamage(targetBld, new Damage(1200));
			var damagedHp = health.HP;
			Assert.That(damagedHp, Is.LessThan(health.MaxHP / 2));
			sim.Tick(260);
			Assert.That(health.HP, Is.GreaterThan(damagedHp),
				"Kirov must self-heal when below 50% HP.");

			// Attack enemy building with VoxelGravityBomb
			var bombTarget = sim.Spawn("gapowr", sim.Allies, sim.Cell(14, 13));
			var initialBldHp = bombTarget.Trait<IHealth>().HP;
			ParitySim.IssueOrder(new Order("Attack", kirov, Target.FromActor(bombTarget), false));
			for (var i = 0; i < 200 && !bombTarget.IsDead && bombTarget.Trait<IHealth>().HP == initialBldHp; i++)
				sim.Tick(1);

			Assert.That(bombTarget.IsDead || bombTarget.Trait<IHealth>().HP < initialBldHp, Is.True,
				"Kirov VoxelGravityBomb must impact and damage target ground structure.");

			// Destroy Kirov in mid-air -> spawns level spinning zephusk that descends at retail Climb+Crash speed and detonates with 250-dmg BlimpHE blast on ground impact
			kirov.Kill(bombTarget);
			sim.Tick(2);
			var husk = sim.World.Actors.FirstOrDefault(a => a.Info.Name == "zephusk" && !a.IsDead);
			Assert.That(husk, Is.Not.Null, "Destroyed airborne Kirov must spawn zephusk.");

			var huskAircraft = husk.Trait<Aircraft>();
			var startPos = husk.CenterPosition;
			var initialFacing = huskAircraft.Facing;
			var prevFacing = initialFacing;
			var sawLevelCrashOnly = true;
			var sawSlowYawSpin = false;
			var maxYawStep = 0;
			var impactTick = -1;
			Actor crashVictim = null;
			var victimInitialHp = 0;
			for (var t = 1; t <= 120; t++)
			{
				if (!husk.IsDead && crashVictim == null
					&& sim.World.Map.DistanceAboveTerrain(husk.CenterPosition).Length <= 600)
				{
					crashVictim = sim.Spawn("gapowr", sim.Allies, sim.World.Map.CellContaining(husk.CenterPosition));
					victimInitialHp = crashVictim.Trait<IHealth>().HP;
					prevFacing = huskAircraft.Facing;
				}

				sim.Tick(1);
				if (!husk.IsDead)
				{
					if (huskAircraft.Pitch != WAngle.Zero || huskAircraft.Roll != WAngle.Zero)
						sawLevelCrashOnly = false;

					var delta = (huskAircraft.Facing - prevFacing).Angle;
					if (delta > 512)
						delta = 1024 - delta;
					if (delta > 0)
						sawSlowYawSpin = true;
					if (delta > maxYawStep)
						maxYawStep = delta;
					prevFacing = huskAircraft.Facing;
				}
				else
				{
					impactTick = t;
					break;
				}
			}

			Assert.That(sawLevelCrashOnly, Is.True, "Crashing zephusk must remain level (Pitch=0, Roll=0; retail TiltCrashJumpjet=no).");
			Assert.That(sawSlowYawSpin, Is.True, "Crashing zephusk must spin slowly in yaw (retail JumpjetLocomotionClass::Process_Crashing).");
			Assert.That(maxYawStep, Is.InRange(1, 5), "Crashing zephusk yaw spin rate must be clamped to retail JumpjetTurnRate=2 (~5 WAngle/tick).");
			Assert.That(impactTick, Is.InRange(1, 85), "Crashing zephusk must reach ground impact in retail timeframe (~70 ticks / 2.78s from cruise altitude).");
			Assert.That((husk.CenterPosition - startPos).HorizontalLength, Is.GreaterThan(0),
				"Crashing zephusk must drift forward gently while spiraling down.");
			Assert.That(crashVictim, Is.Not.Null, "Victim must have been spawned beneath the crashing Kirov before ground impact.");
			Assert.That(crashVictim.IsDead || crashVictim.Trait<IHealth>().HP <= victimInitialHp - 150, Is.True,
				"Kirov ground crash explosion must deal full retail BlimpHE splash damage to ground targets beneath impact.");
		}

		[TestCase(TestName = "Simulation: Siege Chopper deploys, fires 160mm artillery, receives Iron Curtain, undeploys, and spawns husk")]
		public void Sim_SiegeChopperDeployArtilleryIronCurtainAndCrash()
		{
			using var sim = new ParitySim(yrModData, yrMapTemplateDir);

			var schp = sim.Spawn("schp", sim.Soviets, sim.Cell(10, 12));
			var targetBld = sim.Spawn("gapowr", sim.Allies, sim.Cell(17, 12));
			var ironCurtain = sim.Spawn("nairon", sim.Soviets, sim.Cell(4, 4));
			sim.Spawn("napowr", sim.Soviets, sim.Cell(4, 8));

			// Climb into air
			ParitySim.IssueOrder(new Order("Move", schp, Target.FromCell(sim.World, sim.Cell(10, 11)), false));
			sim.Tick(45);
			Assert.That(sim.World.Map.DistanceAboveTerrain(schp.CenterPosition).Length, Is.GreaterThan(0));

			// Deploy: lands -> enters deployed artillery state
			var deploy = schp.Trait<GrantConditionOnDeploy>();
			ParitySim.IssueOrder(new Order("GrantConditionOnDeploy", schp, false));
			for (var i = 0; i < 160 && deploy.DeployState != DeployState.Deployed; i++)
				sim.Tick(1);

			Assert.That(deploy.DeployState, Is.EqualTo(DeployState.Deployed),
				"Siege Chopper must land and complete deploy into deployed artillery mode.");
			Assert.That(sim.World.Map.DistanceAboveTerrain(schp.CenterPosition).Length, Is.EqualTo(0),
				"Deployed Siege Chopper must be resting on the ground.");

			// Deployed Siege Chopper fires 160mm standoff artillery at 10-cell distance
			var bldInitialHp = targetBld.Trait<IHealth>().HP;
			ParitySim.IssueOrder(new Order("Attack", schp, Target.FromActor(targetBld), false));
			for (var i = 0; i < 200 && !targetBld.IsDead && targetBld.Trait<IHealth>().HP == bldInitialHp; i++)
				sim.Tick(1);

			Assert.That(targetBld.IsDead || targetBld.Trait<IHealth>().HP < bldInitialHp, Is.True,
				"Deployed Siege Chopper 160mm artillery must damage distant enemy building.");

			// Deployed Siege Chopper can be Iron Curtained (takes 0 damage while invulnerable)
			var icPower = ironCurtain.Trait<IronCurtainPower>();
			var spm = sim.Soviets.PlayerActor.Trait<SupportPowerManager>();
			icPower.Activate(ironCurtain, new Order("IronCurtain", ironCurtain, Target.FromCell(sim.World, schp.Location), false), spm);
			sim.Tick(2);
			var hpBefore = schp.Trait<IHealth>().HP;
			schp.InflictDamage(targetBld, new Damage(150));
			Assert.That(schp.Trait<IHealth>().HP, Is.EqualTo(hpBefore),
				"Iron Curtained deployed Siege Chopper must be invulnerable.");

			// Undeploy via move order -> lifts off back to air
			ParitySim.IssueOrder(new Order("Move", schp, Target.FromCell(sim.World, sim.Cell(12, 12)), false));
			for (var i = 0; i < 160 && (deploy.DeployState != DeployState.Undeployed
				|| sim.World.Map.DistanceAboveTerrain(schp.CenterPosition).Length == 0); i++)
				sim.Tick(1);

			Assert.That(deploy.DeployState, Is.EqualTo(DeployState.Undeployed),
				"Siege Chopper must undeploy cleanly on move order.");
			Assert.That(sim.World.Map.DistanceAboveTerrain(schp.CenterPosition).Length, Is.GreaterThan(0),
				"Undeployed Siege Chopper must take off into the air.");

			// Shot down while airborne -> spawns schphusk
			var schpAir = sim.Spawn("schp", sim.Soviets, sim.Cell(14, 16));
			ParitySim.IssueOrder(new Order("Move", schpAir, Target.FromCell(sim.World, sim.Cell(14, 15)), false));
			sim.Tick(45);
			Assert.That(sim.World.Map.DistanceAboveTerrain(schpAir.CenterPosition).Length, Is.GreaterThan(0));
			schpAir.Kill(targetBld);
			sim.Tick(2);
			var husk = sim.World.Actors.FirstOrDefault(a => a.Info.Name == "schphusk" && !a.IsDead);
			Assert.That(husk, Is.Not.Null, "Airborne Siege Chopper must spawn crashing schphusk when destroyed.");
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
	Enemies: Multi1
PlayerReference@Multi1:
	Name: Multi1
	Playable: True
	Faction: russia
	Enemies: Multi0
";

			static readonly FieldInfo GameOrderManagerField =
				typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic);

			readonly OrderManager orderManager;
			readonly OrderManager previousOrderManager;

			public World World { get; }
			public Player Allies { get; }
			public Player Soviets { get; }

			public static string CreateMapTemplate(ModData modData, string tileset)
			{
				var tempDir = Path.Combine(Path.GetTempPath(), "nura2-kirov-schp-sim-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(tempDir);

				var terrainInfo = modData.DefaultTerrainInfo[tileset];
				var map = new Map(modData, terrainInfo, new Size(28, 28));
				map.SetBounds(new PPos(1, 1), new PPos(26, 26));

				foreach (var cell in map.AllCells)
					map.Tiles[cell] = new TerrainTile(0, 0);

				var spawn0 = new MPos(6, 8).ToCPos(map);
				var spawn1 = new MPos(20, 8).ToCPos(map);

				map.PlayerDefinitions = MiniYaml.FromString(HeadlessPlayersYaml, "kirov-schp-test-players").ToList();
				map.RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData));
				map.WeaponDefinitions = new MiniYaml("", BuildHeadlessWeapons(modData));
				map.ActorDefinitions =
				[
					new MiniYamlNode("Actor0", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn0.X},{spawn0.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor1", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn1.X},{spawn1.Y}"), new MiniYamlNode("Owner", "Neutral")]))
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
					"gapowr", "napowr", "nairon",
					"e1", "e2",
					"zep", "zephusk", "schp", "schphusk"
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
									or "Explodes" or "FireWarheadsOnDeath"
									or "Refinery" or "DockHost" or "FreeActor" or "RallyPoint"
									or "CashTrickler" or "GivesCashOnCapture"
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

			public ParitySim(ModData modData, string mapDir)
			{
				Game.ModData = modData;
				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Headless test map custom rules failed to load: {reloaded.InvalidCustomRulesException}");

				previousOrderManager = (OrderManager)GameOrderManagerField.GetValue(null);
				orderManager = new OrderManager(new EchoConnection());
				GameOrderManagerField.SetValue(null, orderManager);

				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 999;
				lobbyInfo.GlobalSettings.Map = reloaded.Uid;
				lobbyInfo.GlobalSettings.OptionOrDefault("explored", "True");

				var factions = new[] { "america", "russia" };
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
			}

			public CPos Cell(int x, int y) => new MPos(x, y).ToCPos(World.Map);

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
}
