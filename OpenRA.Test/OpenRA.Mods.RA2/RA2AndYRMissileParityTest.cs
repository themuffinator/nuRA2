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
using OpenRA.Mods.Cnc.Traits.Render;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Projectiles;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.Projectiles;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2AndYRMissileParityTest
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
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-missile-parity-support-" + Guid.NewGuid().ToString("N"));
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

			ra2MapTemplateDir = Path.Combine(tempSupportDir, "ra2-missile-sim-map");
			MissileSim.CreateTemplateMap(ra2ModData, ra2MapTemplateDir);

			yrMapTemplateDir = Path.Combine(tempSupportDir, "yr-missile-sim-map");
			MissileSim.CreateTemplateMap(yrModData, yrMapTemplateDir);
		}

		[OneTimeTearDown]
		public void OneTimeTearDown()
		{
			ra2ModData?.Dispose();
			yrModData?.Dispose();
			Game.ModData = null;

			if (previousSupportDir != null)
				Platform.SetSupportDirForTests(previousSupportDir);

			if (previousEngineDir != null)
				Platform.SetEngineDirForTests(previousEngineDir);

			if (tempSupportDir != null && Directory.Exists(tempSupportDir))
			{
				try
				{
					Directory.Delete(tempSupportDir, true);
				}
				catch (IOException)
				{
				}
				catch (UnauthorizedAccessException)
				{
				}
			}
		}

		static int SignedPitch(WAngle pitch) => pitch.Angle > 512 ? pitch.Angle - 1024 : pitch.Angle;

		[TestCase(TestName = "Missile Rules Parity: RA2 and YR guided missiles, torpedoes, and ballistic missiles match retail visual and flight specs")]
		public void GuidedAndBallisticMissileRulesMatchRetail()
		{
			// 1. All RA2 and YR guided SHP missiles have Shadow=no, direct 3D homing (CruiseAltitude=0), and no terrain cliff detour
			string[] ra2GuidedMissiles =
			[
				"redeye2", "mammothtusk", "maverick", "maverick2", "mavericke", "maverick2e",
				"medusa", "medusae", "hovermissile", "hovermissileaa", "hovermissilee", "hovermissileeaa",
				"hornetbomb", "hornetbombe", "aswbomb", "aswbombe"
			];
			foreach (var name in ra2GuidedMissiles)
			{
				var proj = (MissileInfo)ra2Rules.Weapons[name].Projectile;
				Assert.That(proj.Shadow, Is.False, $"RA2 {name} must have Shadow=false (retail Shadow=no).");
				Assert.That(proj.CruiseAltitude, Is.EqualTo(WDist.Zero), $"RA2 {name} must use direct 3D homing (CruiseAltitude=0).");
				Assert.That(proj.TerrainHeightAware, Is.False, $"RA2 {name} must match retail SubjectToCliffs=no/SubjectToElevation=no.");
			}

			// RedEye2 & MammothTusk use retail DRAGON line contrail (no smokey2 smoke puffs)
			var redEye = (MissileInfo)ra2Rules.Weapons["redeye2"].Projectile;
			var tusk = (MissileInfo)ra2Rules.Weapons["mammothtusk"].Projectile;
			Assert.That(redEye.TrailImage, Is.Null, "Retail AAHeatSeeker (DRAGON) uses line contrail, not smokey2.");
			Assert.That(tusk.TrailImage, Is.Null, "Retail AAHeatSeeker (DRAGON) uses line contrail, not smokey2.");
			Assert.That(redEye.ContrailStartColor, Is.EqualTo(Color.FromArgb(216, 216, 255)));

			// Medusa uses retail CourseLock launch angle, acceleration, and D0D0D0 contrail
			var medusa = (MissileInfo)ra2Rules.Weapons["medusa"].Projectile;
			Assert.That(medusa.Image, Is.EqualTo("medusa"));
			Assert.That(medusa.Arm, Is.EqualTo(1));
			Assert.That(medusa.HomingActivationDelay, Is.GreaterThanOrEqualTo(3));
			Assert.That(medusa.ContrailStartColor, Is.EqualTo(Color.FromArgb(208, 208, 208)));

			// YR guided missiles
			foreach (var name in new[] { "guardianmissile", "guardianmissilee", "crmissilelauncher", "borismigmissile" })
			{
				var proj = (MissileInfo)yrRules.Weapons[name].Projectile;
				Assert.That(proj.Shadow, Is.False, $"YR {name} must have Shadow=false.");
				Assert.That(proj.CruiseAltitude, Is.EqualTo(WDist.Zero), $"YR {name} must use direct 3D homing.");
			}

			Assert.That(((MissileInfo)yrRules.Weapons["guardianmissilee"].Projectile).Speed.Length,
				Is.GreaterThan(((MissileInfo)yrRules.Weapons["guardianmissile"].Projectile).Speed.Length),
				"Retail YR MissileLauncherE speed (40) > rookie MissileLauncher speed (30).");

			// 2. Torpedoes: unremapped voxel (Remapable=no), no shadow, bubble trail
			var subTorp = (VoxelTorpedoInfo)ra2Rules.Weapons["subtorpedo"].Projectile;
			var bsubTorp = (VoxelTorpedoInfo)yrRules.Weapons["boomertorpedo"].Projectile;
			Assert.That(subTorp.IsPlayerPalette, Is.False, "Retail SUBT Remapable=no.");
			Assert.That(subTorp.Shadow, Is.False);
			Assert.That(bsubTorp.IsPlayerPalette, Is.False, "Retail SUBT Remapable=no.");
			Assert.That(bsubTorp.Shadow, Is.False);

			// 3. Ballistic missiles (v3rocket, dmisl, cmisl): retail pitch/raise/trail/shadow/palette parity
			var v3Rocket = ra2Rules.Actors["v3rocket"];
			var v3Info = v3Rocket.TraitInfo<SpawnedBallisticMissileInfo>();
			Assert.That(v3Info.PauseTicks, Is.EqualTo(0));
			Assert.That(v3Info.TiltTicks, Is.EqualTo(60));
			Assert.That(v3Info.PitchInitial, Is.EqualTo(54));
			Assert.That(v3Info.PitchFinal, Is.EqualTo(128));
			Assert.That(v3Info.PitchTurnRate, Is.EqualTo(8));
			Assert.That(v3Info.BodyLength, Is.EqualTo(1024));
			Assert.That(v3Info.LazyCurve, Is.True);
			Assert.That(v3Info.TakeoffImage, Is.EqualTo("v3takoff"));
			Assert.That(v3Info.TrailImage, Is.EqualTo("v3trail"));
			Assert.That(v3Rocket.TraitInfo<WithVoxelBodyInfo>().ShowShadow, Is.False, "Retail V3ROCKET NoShadow=yes.");
			Assert.That(v3Rocket.TraitInfo<RenderVoxelsInfo>().Palette, Is.EqualTo("player"), "Retail V3ROCKET Remapable=no.");

			var dmisl = ra2Rules.Actors["dmisl"];
			var dmislInfo = dmisl.TraitInfo<SpawnedBallisticMissileInfo>();
			Assert.That(dmislInfo.PauseTicks, Is.EqualTo(20));
			Assert.That(dmislInfo.TiltTicks, Is.EqualTo(60));
			Assert.That(dmislInfo.PitchInitial, Is.EqualTo(0));
			Assert.That(dmislInfo.PitchFinal, Is.EqualTo(128));
			Assert.That(dmislInfo.PitchTurnRate, Is.EqualTo(13));
			Assert.That(dmislInfo.BodyLength, Is.EqualTo(512));
			Assert.That(dmislInfo.LazyCurve, Is.False);
			Assert.That(dmislInfo.TakeoffImage, Is.EqualTo("v3takoff"));
			Assert.That(dmislInfo.TrailImage, Is.EqualTo("v3trail"));
			Assert.That(dmisl.TraitInfo<WithVoxelBodyInfo>().ShowShadow, Is.False, "Retail DMISL NoShadow=yes.");

			var cmisl = yrRules.Actors["cmisl"];
			var cmislInfo = cmisl.TraitInfo<SpawnedBallisticMissileInfo>();
			Assert.That(cmislInfo.PauseTicks, Is.EqualTo(20));
			Assert.That(cmislInfo.TiltTicks, Is.EqualTo(100));
			Assert.That(cmislInfo.PitchInitial, Is.EqualTo(256));
			Assert.That(cmislInfo.PitchFinal, Is.EqualTo(256));
			Assert.That(cmislInfo.PitchTurnRate, Is.EqualTo(16));
			Assert.That(cmislInfo.VerticalRaise, Is.True);
			Assert.That(cmislInfo.RaiseRate, Is.EqualTo(4));
			Assert.That(cmislInfo.BodyLength, Is.EqualTo(512));
			Assert.That(cmislInfo.LazyCurve, Is.False);
			Assert.That(cmisl.TraitInfo<WithVoxelBodyInfo>().ShowShadow, Is.False, "Retail CMISL NoShadow=yes.");

			// 4. Sequences exist for retail V3TAKOFF, V3TRAIL, DRAGON, and MEDUSA
			var ra2Seqs = MiniYaml.Merge(ra2ModData.Manifest.Sequences.Select(
				s => MiniYaml.FromStream(ra2ModData.DefaultFileSystem.Open(s), s))).ToDictionary(n => n.Key, n => n.Value);
			Assert.That(ra2Seqs.ContainsKey("v3takoff"), Is.True, "v3takoff sequence must be defined.");
			Assert.That(ra2Seqs.ContainsKey("v3trail"), Is.True, "v3trail sequence must be defined.");
			Assert.That(ra2Seqs["dragon"].ToDictionary()["idle"].ToDictionary()["Facings"].Value, Is.EqualTo("32"));
			Assert.That(ra2Seqs["medusa"].ToDictionary()["idle"].ToDictionary()["Facings"].Value, Is.EqualTo("32"));
		}

		[TestCase(TestName = "Missile Rotation Sim: V3 rocket tilts on launcher, climbs at 45 deg, arcs through level, and pitches nose-down into target")]
		public void Sim_V3Rocket_RotatesPitchAndYawThroughFullFlightArc()
		{
			using var sim = new MissileSim(ra2ModData, ra2MapTemplateDir);
			var v3 = sim.Spawn("v3", sim.Soviets, sim.Cell(6, 12), new WAngle(768)); // Facing East
			var target = sim.Spawn("gapowr", sim.Allies, sim.Cell(18, 12));
			var hpBefore = target.Trait<Health>().HP;

			var spawner = v3.Trait<MissileSpawnerParent>();
			var arm = v3.Trait<Armament>();
			((INotifyAttack)spawner).Attacking(v3, Target.FromActor(target), arm, arm.Barrels[0]);
			sim.Tick(1);

			var rocket = sim.World.Actors.First(a => a.Info.Name == "v3rocket" && !a.Disposed);
			var aircraft = rocket.Trait<Aircraft>();
			var initialPitch = SignedPitch(aircraft.Pitch);
			Assert.That(initialPitch, Is.InRange(50, 58), "V3 rocket must begin tilting near retail PitchInitial (~54 WAngle = 19 deg).");

			// Mid-tilt (~tick 30): pitch should be roughly halfway between 54 and 128
			sim.Tick(30);
			var midTiltPitch = SignedPitch(aircraft.Pitch);
			Assert.That(midTiltPitch, Is.GreaterThan(initialPitch + 20).And.LessThan(120),
				$"V3 rocket must smoothly tilt upward on launcher (got mid-tilt pitch {midTiltPitch}).");

			// After tilt finishes (tick 62): climbing at +45 deg (+128 WAngle)
			sim.Tick(32);
			Assert.That(SignedPitch(aircraft.Pitch), Is.EqualTo(128), "V3 rocket must climb at retail PitchFinal (+45 deg = 128 WAngle).");

			// Track full LazyCurve flight arc: must reach positive climb, pass through near-level, and pitch steeply nose-down before impact
			var sawPositive = false;
			var sawNearLevel = false;
			var minPitch = int.MaxValue;
			for (var t = 0; t < 240 && !rocket.Disposed; t++)
			{
				var p = SignedPitch(aircraft.Pitch);
				if (p >= 64)
					sawPositive = true;
				if (Math.Abs(p) <= 24)
					sawNearLevel = true;
				if (p < minPitch)
					minPitch = p;
				sim.Tick(1);
			}

			Assert.That(rocket.Disposed, Is.True, "V3 rocket must complete its LazyCurve arc and detonate.");
			Assert.That(sawPositive, Is.True, "V3 rocket must pitch nose-up during climb.");
			Assert.That(sawNearLevel, Is.True, "V3 rocket LazyCurve must smoothly pitch through horizontal near apex.");
			Assert.That(minPitch, Is.LessThan(-64), $"V3 rocket must pitch nose-down into target during descent (min pitch was {minPitch}).");
			Assert.That(target.Trait<Health>().HP, Is.LessThan(hpBefore), "V3 rocket must damage target on impact.");
		}

		[TestCase(TestName = "Missile Rotation Sim: Dreadnought missile pauses, tilts, climbs, levels off in cruise, turns yaw, and dives nose-down")]
		public void Sim_DreadnoughtMissile_RotatesPitchAndYawAcrossAllPhases()
		{
			using var sim = new MissileSim(ra2ModData, ra2MapTemplateDir);

			// Spawn Dreadnought facing North (yaw=0) while target is 14 cells East -> forces in-flight yaw turn + full pitch phases
			var dred = sim.Spawn("dred", sim.Soviets, sim.Cell(6, 22), WAngle.Zero);
			var target = sim.Spawn("gapowr", sim.Allies, sim.Cell(20, 22));
			var hpBefore = target.Trait<Health>().HP;

			var spawner = dred.Trait<MissileSpawnerParent>();
			var arm = dred.Trait<Armament>();
			((INotifyAttack)spawner).Attacking(dred, Target.FromActor(target), arm, arm.Barrels[0]);
			sim.Tick(1);

			var dmisl = sim.World.Actors.First(a => a.Info.Name == "dmisl" && !a.Disposed);
			var aircraft = dmisl.Trait<Aircraft>();
			var initialYaw = aircraft.Facing;

			// During PauseTicks (20t): remains flat (pitch == 0)
			sim.Tick(10);
			Assert.That(SignedPitch(aircraft.Pitch), Is.EqualTo(0), "DMisl must remain flat (0 deg) during retail 20-tick pause.");

			// Mid-tilt (~tick 50): tilting smoothly from 0 to 128
			sim.Tick(40);
			var midTilt = SignedPitch(aircraft.Pitch);
			Assert.That(midTilt, Is.InRange(32, 96), $"DMisl must smoothly tilt from 0 to +45 deg during TiltTicks (got {midTilt}).");

			// After tilt (tick 82): climbing at +128
			sim.Tick(32);
			Assert.That(SignedPitch(aircraft.Pitch), Is.EqualTo(128), "DMisl must climb at +45 deg.");

			var sawLevelCruise = false;
			var sawYawRotation = false;
			var minPitch = int.MaxValue;
			for (var t = 0; t < 240 && !dmisl.Disposed; t++)
			{
				var p = SignedPitch(aircraft.Pitch);
				if (p == 0 && t > 10)
					sawLevelCruise = true;
				if (aircraft.Facing != initialYaw)
					sawYawRotation = true;
				if (p < minPitch)
					minPitch = p;
				sim.Tick(1);
			}

			Assert.That(dmisl.Disposed, Is.True, "DMisl must impact and dispose.");
			Assert.That(sawLevelCruise, Is.True, "DMisl must smoothly level off to 0 pitch during cruise.");
			Assert.That(sawYawRotation, Is.True, "DMisl must smoothly rotate yaw toward target in flight.");
			Assert.That(minPitch, Is.LessThan(-64), $"DMisl must pitch nose-down during dive (min pitch was {minPitch}).");
			Assert.That(target.IsDead || target.Disposed || target.Trait<Health>().HP < hpBefore, Is.True, "DMisl must damage or destroy target on impact.");
		}

		[TestCase(TestName = "Missile Rotation Sim: Boomer cruise missile rises vertically at 90 deg, pitches over to cruise, and dives nose-down")]
		public void Sim_BoomerCruiseMissile_VerticalRaiseAndPitchOver()
		{
			using var sim = new MissileSim(yrModData, yrMapTemplateDir);

			var bsub = sim.Spawn("bsub", sim.Yuri, sim.Cell(6, 22), new WAngle(768));
			var target = sim.Spawn("gapowr", sim.Allies, sim.Cell(19, 12));
			var hpBefore = target.Trait<Health>().HP;

			var spawner = bsub.Trait<MissileSpawnerParent>();
			var arm = bsub.TraitsImplementing<Armament>().First(a => a.Info.Name == "secondary");
			((INotifyAttack)spawner).Attacking(bsub, Target.FromActor(target), arm, arm.Barrels[0]);
			sim.Tick(1);

			var cmisl = sim.World.Actors.First(a => a.Info.Name == "cmisl" && !a.Disposed);
			var aircraft = cmisl.Trait<Aircraft>();
			var startZ = cmisl.CenterPosition.Z;

			// During pause + vertical raise: nose points straight up (+90 deg = 256 WAngle) and rises vertically
			Assert.That(SignedPitch(aircraft.Pitch), Is.EqualTo(256), "CMisl must start vertical (+90 deg = 256 WAngle).");
			sim.Tick(70); // 20 pause + 50 raise ticks
			Assert.That(SignedPitch(aircraft.Pitch), Is.EqualTo(256), "CMisl must remain vertical (+90 deg) during submerged vertical raise.");
			Assert.That(cmisl.CenterPosition.Z, Is.GreaterThan(startZ + 120), "CMisl must rise vertically out of launch tube during Raise phase.");

			var sawPitchOverToCruise = false;
			var minPitch = int.MaxValue;
			for (var t = 0; t < 280 && !cmisl.Disposed; t++)
			{
				var p = SignedPitch(aircraft.Pitch);
				if (p >= 0 && p <= 32 && t > 50)
					sawPitchOverToCruise = true;
				if (p < minPitch)
					minPitch = p;
				sim.Tick(1);
			}

			Assert.That(cmisl.Disposed, Is.True, "CMisl must complete flight and detonate.");
			Assert.That(sawPitchOverToCruise, Is.True, "CMisl must smoothly pitch over from +90 deg to level cruise.");
			Assert.That(minPitch, Is.LessThan(-64), $"CMisl must dive nose-down into target (min pitch was {minPitch}).");
			Assert.That(target.Trait<Health>().HP, Is.LessThan(hpBefore), "CMisl must damage land target.");
		}

		[TestCase(TestName = "Missile Rotation Sim: Guided SHP missiles update isometric screen-aligned RenderFacing and torpedoes curve from bow")]
		public void Sim_GuidedMissileAndTorpedo_UpdateRotationToDirectionOfTravel()
		{
			using var sim = new MissileSim(ra2ModData, ra2MapTemplateDir);

			// 1. Aegis Medusa launches steeply upward then rotates RenderFacing smoothly toward airborne Kirov
			var aegis = sim.Spawn("aegis", sim.Allies, sim.Cell(6, 22), new WAngle(768));
			var kirov = sim.Spawn("zep", sim.Soviets, sim.Cell(14, 22), new WAngle(256));
			kirov.TraitOrDefault<AutoTarget>()?.SetStance(kirov, UnitStance.HoldFire);

			var medusaWeapon = sim.World.Map.Rules.Weapons["medusa"];
			var medusaArgs = new ProjectileArgs
			{
				Weapon = medusaWeapon,
				Facing = new WAngle(768),
				Source = aegis.CenterPosition + new WVec(0, 0, 256),
				SourceActor = aegis,
				GuidedTarget = Target.FromActor(kirov),
				PassiveTarget = kirov.CenterPosition,
				DamageModifiers = [],
				InaccuracyModifiers = [],
				RangeModifiers = []
			};
			var medusaProj = (Missile)medusaWeapon.Projectile.Create(medusaArgs);
			sim.World.AddFrameEndTask(w => w.Add(medusaProj));
			sim.Tick(1);

			var medusaFacings = new HashSet<int>();
			var kirovHpBefore = kirov.Trait<Health>().HP;
			for (var t = 0; t < 60 && sim.World.Effects.Contains(medusaProj); t++)
			{
				medusaFacings.Add(medusaProj.RenderFacing.Angle / 32);
				sim.Tick(1);
			}

			Assert.That(medusaFacings.Count, Is.GreaterThanOrEqualTo(2),
				"Aegis Medusa missile must rotate through multiple 32-facing frames as it arcs from vertical launch into target.");
			Assert.That(kirov.Trait<Health>().HP, Is.LessThan(kirovHpBefore), "Medusa missile must hit Kirov.");

			// 2. Guided missile moving diagonally NE in 60x30 isometric world (+4096, -4096, 0; world yaw 896)
			// must align RenderFacing to true 2:1 screen angle (~844, NOT unscaled 896)
			var hoverWeapon = sim.World.Map.Rules.Weapons["hovermissile"];
			var hoverSource = sim.World.Map.CenterOfCell(sim.Cell(6, 14));
			var hoverTarget = hoverSource + new WVec(4096, -4096, 0);
			var ifv = sim.Spawn("fv", sim.Allies, sim.Cell(6, 14), new WAngle(896));
			var hoverProj = (Missile)hoverWeapon.Projectile.Create(new ProjectileArgs
			{
				Weapon = hoverWeapon,
				Facing = new WAngle(896),
				Source = hoverSource,
				SourceActor = ifv,
				GuidedTarget = Target.FromPos(hoverTarget),
				PassiveTarget = hoverTarget,
				DamageModifiers = [],
				InaccuracyModifiers = [],
				RangeModifiers = []
			});
			sim.World.AddFrameEndTask(w => w.Add(hoverProj));
			sim.Tick(4);
			Assert.That(hoverProj.RenderFacing.Angle, Is.InRange(820, 865),
				$"Isometric 2:1 NE missile RenderFacing must match screen-space direction (~844), not unscaled 896 (got {hoverProj.RenderFacing.Angle}).");

			// 3. Typhoon Sub VoxelTorpedo spawns along bow facing and smoothly rotates toward angled target
			var sub = sim.Spawn("sub", sim.Soviets, sim.Cell(6, 26), WAngle.Zero); // Facing North (0)
			var enemyShip = sim.Spawn("dest", sim.Allies, sim.Cell(11, 24), new WAngle(256)); // ~East-Northeast of sub
			enemyShip.TraitOrDefault<AutoTarget>()?.SetStance(enemyShip, UnitStance.HoldFire);
			var torpWeapon = sim.World.Map.Rules.Weapons["subtorpedo"];
			var torpProj = (VoxelTorpedo)torpWeapon.Projectile.Create(new ProjectileArgs
			{
				Weapon = torpWeapon,
				Facing = WAngle.Zero,
				Source = sub.CenterPosition,
				SourceActor = sub,
				GuidedTarget = Target.FromActor(enemyShip),
				PassiveTarget = enemyShip.CenterPosition,
				DamageModifiers = [],
				InaccuracyModifiers = [],
				RangeModifiers = []
			});
			Assert.That(torpProj.Facing, Is.EqualTo(WAngle.Zero), "VoxelTorpedo must launch along submarine bow facing instead of snapping instantly.");
			sim.World.AddFrameEndTask(w => w.Add(torpProj));
			var torpFacings = new HashSet<int> { torpProj.Facing.Angle };
			var shipHpBefore = enemyShip.Trait<Health>().HP;
			sim.Tick(1);
			for (var t = 0; t < 80 && sim.World.Effects.Contains(torpProj); t++)
			{
				torpFacings.Add(torpProj.Facing.Angle);
				sim.Tick(1);
			}

			Assert.That(torpFacings.Count, Is.GreaterThanOrEqualTo(3), "VoxelTorpedo must smoothly curve its facing across multiple ticks.");
			Assert.That(enemyShip.Trait<Health>().HP, Is.LessThan(shipHpBefore), "Curving VoxelTorpedo must hit target ship.");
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

		sealed class MissileSim : IDisposable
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
PlayerReference@Multi1:
	Name: Multi1
	Playable: True
	Faction: russia
PlayerReference@Multi2:
	Name: Multi2
	Playable: True
	Faction: yuri
";

			static readonly FieldInfo GameOrderManagerField =
				typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic);

			readonly OrderManager orderManager;
			readonly OrderManager previousOrderManager;

			public World World { get; }
			public Player Allies { get; }
			public Player Soviets { get; }
			public Player Yuri { get; }

			public static void CreateTemplateMap(ModData modData, string mapDir)
			{
				Directory.CreateDirectory(mapDir);
				var terrainInfo = (ITemplatedTerrainInfo)modData.DefaultTerrainInfo["TEMPERATE"];
				var map = new Map(modData, terrainInfo, new Size(32, 32))
				{
					Title = "Missile Parity Sim",
					Author = "nuRA2 Test",
					Visibility = MapVisibility.Lobby,
					PlayerDefinitions = MiniYaml.FromString(HeadlessPlayersYaml, "players.yaml").ToList(),
					RuleDefinitions = new MiniYaml("", BuildHeadlessRulesOverrides(modData)),
					WeaponDefinitions = new MiniYaml("", BuildHeadlessWeaponOverrides(modData))
				};
				map.SetBounds(new PPos(1, 1), new PPos(30, 30));

				// Top half clear land (y < 18), bottom half water (y >= 18) for both land and naval missile tests
				ushort waterTile = 1;
				foreach (var kv in terrainInfo.Templates)
				{
					if (kv.Value.Size == new int2(1, 1) && kv.Value.Contains(0) && kv.Value[0] != null)
					{
						var ttype = terrainInfo.TerrainTypes[kv.Value[0].TerrainType].Type;
						if (ttype == "Water")
						{
							waterTile = kv.Key;
							break;
						}
					}
				}

				for (var y = 18; y < 32; y++)
					for (var x = 0; x < 32; x++)
						map.Tiles[new MPos(x, y)] = new TerrainTile(waterTile, 0);

				var spawn0 = new MPos(4, 4).ToCPos(map);
				var spawn1 = new MPos(24, 4).ToCPos(map);
				var spawn2 = new MPos(4, 14).ToCPos(map);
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
			}

			static List<MiniYamlNode> BuildHeadlessRulesOverrides(ModData modData)
			{
				var headlessActorSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
				{
					"world", "player", "mpspawn",
					"v3", "v3rocket", "dred", "dmisl", "aegis", "sub", "dest", "asw", "fv", "zep", "gapowr",
					"bsub", "cmisl"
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
					["dmisl"] = "v3rocket",
					["cmisl"] = "dmisl"
				};
				var childRedeclaredKeys = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase)
				{
					["cmisl"] = ["RenderVoxels"]
				};

				int InheritDepth(string name)
				{
					var depth = 0;
					var cur = name;
					while (inheritedParents.TryGetValue(cur, out var p))
					{
						depth++;
						cur = p;
					}

					return depth;
				}

				var orderedActors = modData.DefaultRules.Actors
					.Where(kv => headlessActorSet.Contains(kv.Key))
					.OrderBy(kv => InheritDepth(kv.Key))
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

			static List<MiniYamlNode> BuildHeadlessWeaponOverrides(ModData modData)
			{
				var overridesByWeapon = new Dictionary<string, Dictionary<string, MiniYamlNode>>(StringComparer.OrdinalIgnoreCase);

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
						if (child.Key.StartsWith("Warhead", StringComparison.Ordinal) && child.Value.Value == "CreateEffect")
						{
							if (!overridesByWeapon.TryGetValue(weaponNode.Key, out var map))
								overridesByWeapon[weaponNode.Key] = map = [];
							map[child.Key] = new MiniYamlNode(child.Key, new MiniYaml("CreateEffect",
							[
								new MiniYamlNode("ValidTargets", "HeadlessSkip"),
								new MiniYamlNode("ValidRelationships", "None")
							]));
						}
					}
				}

				return overridesByWeapon
					.Select(kvp => new MiniYamlNode(kvp.Key, new MiniYaml("", kvp.Value.Values.ToList())))
					.ToList();
			}

			public MissileSim(ModData modData, string mapDir)
			{
				Game.ModData = modData;
				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Headless test map custom rules failed to load: {reloaded.InvalidCustomRulesException}");

				previousOrderManager = (OrderManager)GameOrderManagerField.GetValue(null);
				orderManager = new OrderManager(new EchoConnection());
				GameOrderManagerField.SetValue(null, orderManager);

				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 1337;
				lobbyInfo.GlobalSettings.Map = reloaded.Uid;
				lobbyInfo.GlobalSettings.OptionOrDefault("explored", "True");

				string[] factions = modData.Manifest.Id == "yr"
					? ["america", "russia", "yuri"]
					: ["america", "russia"];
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
				Yuri = World.Players.FirstOrDefault(p => p.InternalName == "Multi2");
			}

			public CPos Cell(int x, int y) => new MPos(x, y).ToCPos(World.Map);

			public Actor Spawn(string actorType, Player owner, CPos location, WAngle? facing = null)
			{
				var actor = World.CreateActor(actorType,
				[
					new OwnerInit(owner),
					new LocationInit(location),
					new FacingInit(facing ?? WAngle.Zero),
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
			public float SeekPosition => 0;
			public bool Complete => true;
			public void SetPosition(WPos pos) { }
		}
	}
}
