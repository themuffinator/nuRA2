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
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.Projectiles;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.RA2.Warheads;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2AndYRMagnetronParityTest
	{
		string engineDir;
		string previousEngineDir;
		string previousSupportDir;
		string tempSupportDir;
		string yrMapTemplateDir;
		ModData yrModData;
		Ruleset yrRules;

		[OneTimeSetUp]
		public void OneTimeSetUp()
		{
			engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null, "Could not locate repository root containing mods/yr.");

			previousEngineDir = Platform.SetEngineDirForTests(engineDir);
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-magnetron-parity-" + Guid.NewGuid().ToString("N"));
			previousSupportDir = Platform.SetSupportDirForTests(tempSupportDir);

			Log.AddChannel("perf", null);
			Log.AddChannel("debug", null);
			Log.AddChannel("sound", null);
			Log.AddChannel("graphics", null);
			Log.AddChannel("client", null);

			Game.InitializeSettings(Arguments.Empty);
			Game.Sound = new Sound(new HeadlessPlatform(), new SoundSettings());

			_ = typeof(MobileInfo).Assembly;
			_ = typeof(RA2ExpansionSettings).Assembly;

			var modSearchPaths = new[] { Path.Combine(engineDir, "mods") };
			var mods = new InstalledMods(modSearchPaths, []);
			Assert.That(mods.ContainsKey("yr"), Is.True);

			yrModData = new ModData(mods["yr"], mods);
			Game.ModData = yrModData;
			yrModData.GetOrCreate<DefaultPlayer>();
			OpenRA.Widgets.ChromeMetrics.Initialize(yrModData);
			yrModData.MapCache.LoadMaps(yrModData);
			Game.Sound.Initialize(yrModData.SoundLoaders, yrModData.DefaultFileSystem);
			yrRules = yrModData.DefaultRules;

			yrMapTemplateDir = MagnetronParitySim.CreateMapTemplate(yrModData);
		}

		[OneTimeTearDown]
		public void OneTimeTearDown()
		{
			yrModData?.Dispose();
			Game.ModData = null;
			Game.Sound?.Dispose();
			Game.Sound = null;
			Platform.SetSupportDirForTests(previousSupportDir);
			Platform.SetEngineDirForTests(previousEngineDir);

			if (!string.IsNullOrEmpty(yrMapTemplateDir) && Directory.Exists(yrMapTemplateDir))
				Directory.Delete(yrMapTemplateDir, true);

			if (!string.IsNullOrEmpty(tempSupportDir) && Directory.Exists(tempSupportDir))
				Directory.Delete(tempSupportDir, true);
		}

		[TestCase(TestName = "Magnetron Rules: Retail v1.001 stats, weapons, voices, crate exclusion, and Organic immunity")]
		public void MagnetronRetailRulesWeaponsAndAudioParity()
		{
			var tele = yrRules.Actors["tele"];

			Assert.That(tele.TraitInfo<HealthInfo>().HP, Is.EqualTo(150), "Retail TELE Strength=150");
			Assert.That(tele.TraitInfo<ArmorInfo>().Type, Is.EqualTo("Light"), "Retail TELE Armor=light");
			Assert.That(tele.TraitInfo<ValuedInfo>().Cost, Is.EqualTo(1000), "Retail TELE Cost=1000");
			Assert.That(tele.TraitInfo<MobileInfo>().Speed, Is.EqualTo(75), "Retail TELE Speed=5 -> 75");
			Assert.That(tele.TraitInfo<RevealsShroudInfo>().Range, Is.EqualTo(WDist.FromCells(10)), "Retail TELE Sight=10");
			Assert.That(tele.TraitInfo<PassengerInfo>().Weight, Is.EqualTo(6), "Retail TELE Size=6");
			Assert.That(tele.TraitInfo<PassengerInfo>().CargoType, Is.EqualTo("Vehicle"), "Retail TELE Bunkerable=no");
			Assert.That(tele.TraitInfo<AutoTargetInfo>().InitialStance, Is.EqualTo(UnitStance.ReturnFire), "Retail CanPassiveAquire=no");
			Assert.That(tele.TraitInfo<AutoTargetInfo>().RequiresCondition, Is.Not.Null, "AutoTarget disables while holding a target");
			Assert.That(tele.TraitInfos<FirepowerMultiplierInfo>().Any(f => f.InstanceName is "VETERAN" or "ELITE"), Is.False,
				"Retail TELE has no Veteran/Elite FIREPOWER ability");
			Assert.That(tele.TraitInfos<DamageMultiplierInfo>().Any(d => d.Modifier == 44), Is.True, "Retail TELE double STRONGER (Vet+Elite) -> 44%");
			Assert.That(tele.TraitInfoOrDefault<MagnetronControllerInfo>(), Is.Not.Null, "TELE must have MagnetronController");

			// Retail CrateGoodie=no: Magnetron must not spawn from random unit crates.
			var crate = yrRules.Actors["crate"];
			Assert.That(crate.TraitInfos<GiveUnitCrateActionInfo>().Any(c => c.Units.Contains("tele")), Is.False,
				"Retail TELE CrateGoodie=no must exclude Magnetron from GiveUnitCrateAction");

			// Weapons: MagneticBeam, MagneticBeamE (v1.001 Range=12!), MagneShake (vmagat2a.wav!)
			var magBeam = yrRules.Weapons["magneticbeam"];
			Assert.That(magBeam.Range, Is.EqualTo(WDist.FromCells(12)), "Retail MagneticBeam Range=12");
			Assert.That(magBeam.MinRange, Is.EqualTo(WDist.FromCells(3)), "Retail MagneticBeam MinimumRange=3");
			Assert.That(magBeam.ReloadDelay, Is.EqualTo(20), "Retail MagneticBeam ROF=20");
			Assert.That(magBeam.Report, Does.Contain("vmagatta.wav"), "Retail MagneticBeam Report=MagnetronAttack");
			Assert.That(magBeam.Projectile, Is.TypeOf<MagneticBeamInfo>(), "MagneticBeam must use MagneticBeam projectile (IsMagBeam=yes)");
			var magPull = magBeam.Warheads.OfType<MagnetronPullWarhead>().Single();
			Assert.That(magPull.ValidRelationships.HasRelationship(PlayerRelationship.Ally), Is.True,
				"Retail MagneticBeam can force-lift friendly vehicles");

			var magBeamE = yrRules.Weapons["magneticbeame"];
			Assert.That(magBeamE.Range, Is.EqualTo(WDist.FromCells(12)), "Retail YR v1.001 MagneticBeamE Range=12");
			Assert.That(magBeamE.MinRange, Is.EqualTo(WDist.FromCells(3)), "Retail MagneticBeamE MinimumRange=3");
			Assert.That(magBeamE.ReloadDelay, Is.EqualTo(20), "Retail MagneticBeamE ROF=20");

			var magneShake = yrRules.Weapons["magneshake"];
			Assert.That(magneShake.Range, Is.EqualTo(WDist.FromCells(10)), "Retail MagneShake Range=10");
			Assert.That(magneShake.ReloadDelay, Is.EqualTo(110), "Retail MagneShake ROF=110");
			Assert.That(magneShake.Report, Does.Contain("vmagat2a.wav"), "Retail MagneShake Report=MagnetronMagneShake (vmagat2a.wav)");
			Assert.That(magneShake.Projectile, Is.TypeOf<MagneticBeamInfo>(), "MagneShake must use MagneticBeam projectile (IsMagBeam=yes)");
			var shakeProj = (MagneticBeamInfo)magneShake.Projectile;
			Assert.That(shakeProj.Color, Is.EqualTo(Color.FromArgb(255, 255, 200, 255)), "Retail MagnaBeamColor=255,200,255");
			var shakeDmg = magneShake.Warheads.OfType<SpreadDamageWarhead>().Single();
			Assert.That(shakeDmg.Damage, Is.EqualTo(80), "Retail MagneShake Damage=80");
			Assert.That(shakeDmg.Versus["Wood"], Is.EqualTo(100));
			Assert.That(shakeDmg.Versus["Steel"], Is.EqualTo(100));
			Assert.That(shakeDmg.Versus["Concrete"], Is.EqualTo(100));
			Assert.That(shakeDmg.Versus["Medium"], Is.EqualTo(100));
			Assert.That(shakeDmg.Versus["Heavy"], Is.EqualTo(0));
			Assert.That(shakeDmg.Versus["Light"], Is.EqualTo(0));
			Assert.That(shakeDmg.Versus["None"], Is.EqualTo(0));

			// Organic=yes units (Dolphin, Giant Squid) and infantry/aircraft must not be liftable; vehicles and mechanical ships must be.
			Assert.That(yrRules.Actors["mtnk"].TraitInfoOrDefault<MagnetronLiftableInfo>(), Is.Not.Null);
			Assert.That(yrRules.Actors["dest"].TraitInfoOrDefault<MagnetronLiftableInfo>(), Is.Not.Null);
			Assert.That(yrRules.Actors["bsub"].TraitInfoOrDefault<MagnetronLiftableInfo>(), Is.Not.Null);
			Assert.That(yrRules.Actors["dron"].TraitInfoOrDefault<MagnetronLiftableInfo>(), Is.Not.Null);
			Assert.That(yrRules.Actors["dlph"].TraitInfoOrDefault<MagnetronLiftableInfo>(), Is.Null, "Retail Dolphin Organic=yes");
			Assert.That(yrRules.Actors["sqd"].TraitInfoOrDefault<MagnetronLiftableInfo>(), Is.Null, "Retail Giant Squid Organic=yes");
			Assert.That(yrRules.Actors["e1"].TraitInfoOrDefault<MagnetronLiftableInfo>(), Is.Null, "Infantry cannot be lifted");
			Assert.That(yrRules.Actors["jumpjet"].TraitInfoOrDefault<MagnetronLiftableInfo>(), Is.Null, "Jumpjet aircraft cannot be lifted");
			Assert.That(yrRules.Actors["disk"].TraitInfoOrDefault<MagnetronLiftableInfo>(), Is.Null, "Floating Disc cannot be lifted");
			Assert.That(yrRules.Actors["schp"].TraitInfoOrDefault<MagnetronLiftableInfo>(), Is.Null, "Siege Chopper cannot be lifted");

			// Retail VoiceSecondaryWeaponAttack=MagnetronMagneShakeVoice (vmagatc, vmagate, vmagatf)
			var voiceSet = yrRules.Voices["magnetronvoice"];
			Assert.That(voiceSet.Voices.ContainsKey("AttackSecondary"), Is.True, "MagnetronVoice must define AttackSecondary");
		}

		[TestCase(TestName = "Magnetron Sim: Telekinetic lift, continuous pull, order lockout, and ZERO-damage safe landing on empty ground")]
		public void MagnetronLiftPullAndSafeGroundLanding()
		{
			using var sim = new MagnetronParitySim(yrModData, yrMapTemplateDir);
			var mag = sim.Spawn("tele", sim.Yuri, sim.Cell(2, 10));
			var tank = sim.Spawn("mtnk", sim.Allies, sim.Cell(10, 10));
			var building = sim.Spawn("gapowr", sim.Allies, sim.Cell(10, 14));

			// Verify secondary attack voice triggers when ordered to attack a building
			var magController = mag.Trait<MagnetronController>();
			var voice = ((IOrderVoice)magController).VoicePhraseForOrder(mag, new Order("Attack", mag, Target.FromActor(building), false));
			Assert.That(voice, Is.EqualTo("AttackSecondary"), "Ordering Magnetron to attack a structure must play MagneShake secondary voice");

			var initialHp = tank.Trait<IHealth>().HP;
			var initialDist = (tank.CenterPosition - mag.CenterPosition).HorizontalLength;
			var groundZ = sim.World.Map.CenterOfCell(tank.Location).Z;

			MagnetronParitySim.FireWeaponAt(sim.World.Map.Rules.Weapons["magneticbeam"], mag, tank);
			sim.Tick(25);

			var lift = tank.Trait<MagnetronLiftable>();
			Assert.That(magController.HeldTarget, Is.EqualTo(tank), "Magnetron must hold the lifted vehicle");
			Assert.That(lift.Phase, Is.EqualTo(MagnetronLiftPhase.Pulling), "Vehicle should climb and transition into pulling phase");
			Assert.That(tank.CenterPosition.Z, Is.GreaterThan(groundZ + 1000), "Vehicle must be visibly levitated high above terrain");
			Assert.That((tank.CenterPosition - mag.CenterPosition).HorizontalLength, Is.LessThan(initialDist - 512),
				"Vehicle must be pulled continuously closer to the Magnetron");
			Assert.That(tank.AreActionsBlocked(), Is.True, "Lifted vehicle must have actions blocked while airborne");

			// Moving or stopping the Magnetron immediately drops the lifted vehicle over empty passable ground.
			MagnetronParitySim.IssueOrder(new Order("Stop", mag, false));
			Assert.That(magController.HeldTarget, Is.Null, "Stop order must immediately release lifted target");
			Assert.That(lift.Phase, Is.EqualTo(MagnetronLiftPhase.Falling), "Released airborne vehicle must enter Falling phase");

			sim.Tick(35);

			Assert.That(tank.IsDead, Is.False, "Vehicle dropped onto empty passable ground must survive");
			Assert.That(lift.Phase, Is.EqualTo(MagnetronLiftPhase.None), "Vehicle must return to normal ground state after landing");
			Assert.That(tank.Trait<IHealth>().HP, Is.EqualTo(initialHp),
				"Retail parity: vehicle dropped onto empty passable ground takes ZERO damage");
			Assert.That(tank.CenterPosition.Z, Is.EqualTo(sim.World.Map.CenterOfCell(tank.Location).Z),
				"Landed vehicle must rest cleanly at ground elevation");
			Assert.That(tank.AreActionsBlocked(), Is.False, "Landed vehicle must regain full control");

			// Re-lift and verify direct CancelActivity() (e.g. Lua actor.Stop()) also drops immediately.
			Assert.That(magController.CaptureTarget(mag, tank), Is.True);
			sim.Tick(5);
			Assert.That(magController.HeldTarget, Is.EqualTo(tank));
			mag.CancelActivity();
			sim.Tick(1);
			Assert.That(magController.HeldTarget, Is.Null, "CancelActivity() / script Stop() must immediately release lifted target");
			sim.Tick(35);
			Assert.That(tank.IsDead, Is.False);
			Assert.That(lift.Phase, Is.EqualTo(MagnetronLiftPhase.None));
		}

		[TestCase(TestName = "Magnetron Sim: Kinetic drop-bomb deals CurrentStrengthDamage to vehicles/buildings, squishes infantry, and self-crushes on full pull")]
		public void MagnetronKineticBombCurrentStrengthAndInfantrySquish()
		{
			using var sim = new MagnetronParitySim(yrModData, yrMapTemplateDir);

			// 1. CurrentStrengthDamage=yes: drop a damaged Rhino (150/400 HP) onto a full-HP Grizzly (300 HP) -> Grizzly takes 150 dmg (survives at 150 HP), Rhino explodes!
			var mag1 = sim.Spawn("tele", sim.Yuri, sim.Cell(2, 8));
			var rhino = sim.Spawn("htnk", sim.Allies, sim.Cell(10, 8));
			var grizzlyBelow = sim.Spawn("mtnk", sim.Allies, sim.Cell(6, 8));
			rhino.InflictDamage(mag1, new Damage(250)); // 400 -> 150 HP
			Assert.That(rhino.Trait<IHealth>().HP, Is.EqualTo(150));

			MagnetronParitySim.FireWeaponAt(sim.World.Map.Rules.Weapons["magneticbeam"], mag1, rhino);

			// Wait until Rhino floats directly over grizzlyBelow's cell, then drop it!
			var droppedOverGrizzly = false;
			for (var t = 0; t < 120; t++)
			{
				sim.Tick(1);
				if (sim.World.Map.CellContaining(rhino.CenterPosition) == grizzlyBelow.Location && rhino.CenterPosition.Z > 500)
				{
					MagnetronParitySim.IssueOrder(new Order("Stop", mag1, false));
					droppedOverGrizzly = true;
					break;
				}
			}

			Assert.That(droppedOverGrizzly, Is.True, "Rhino should pass directly over Grizzly cell during pull");
			sim.Tick(35);

			Assert.That(rhino.IsDead, Is.True, "Falling Rhino crashing onto another vehicle must explode");
			Assert.That(grizzlyBelow.IsDead, Is.False, "300 HP Grizzly hit by 150-current-HP Rhino must survive (CurrentStrengthDamage=yes)");
			Assert.That(grizzlyBelow.Trait<IHealth>().HP, Is.EqualTo(150),
				"Grizzly underneath must take exactly 150 damage (current HP * FallingDamageMultiplier=1.0)");

			// 2. Dropping a tank onto Infantry on passable ground squishes the infantry while the tank lands safely!
			var mag2 = sim.Spawn("tele", sim.Yuri, sim.Cell(2, 14));
			var tank2 = sim.Spawn("mtnk", sim.Allies, sim.Cell(10, 14));
			var gi = sim.Spawn("e1", sim.Allies, sim.Cell(6, 14));
			MagnetronParitySim.FireWeaponAt(sim.World.Map.Rules.Weapons["magneticbeam"], mag2, tank2);

			var droppedOverInf = false;
			for (var t = 0; t < 120; t++)
			{
				sim.Tick(1);
				if (sim.World.Map.CellContaining(tank2.CenterPosition) == gi.Location && tank2.CenterPosition.Z > 500)
				{
					MagnetronParitySim.IssueOrder(new Order("Stop", mag2, false));
					droppedOverInf = true;
					break;
				}
			}

			Assert.That(droppedOverInf, Is.True);
			sim.Tick(35);

			Assert.That(gi.IsDead, Is.True, "Infantry underneath falling vehicle must be squished");
			Assert.That(tank2.IsDead, Is.False, "Vehicle squishing infantry on passable ground must survive safely");

			// 3. Full pull without stopping drops the 300-HP tank onto the 150-HP Magnetron itself, destroying BOTH!
			var mag3 = sim.Spawn("tele", sim.Yuri, sim.Cell(2, 20));
			var tank3 = sim.Spawn("mtnk", sim.Allies, sim.Cell(8, 20));
			MagnetronParitySim.FireWeaponAt(sim.World.Map.Rules.Weapons["magneticbeam"], mag3, tank3);
			sim.Tick(120);

			Assert.That(tank3.IsDead, Is.True, "Tank pulled all the way onto Magnetron must crash and explode");
			Assert.That(mag3.IsDead, Is.True, "Retail behavior: letting a 300-HP tank drop directly onto a 150-HP Magnetron crushes the Magnetron");
		}

		[TestCase(TestName = "Magnetron Sim: Water drowning for ground tanks, naval ships crushed on land, and amphibious transports survive water")]
		public void MagnetronWaterSinkAndNavalOnLandParity()
		{
			using var sim = new MagnetronParitySim(yrModData, yrMapTemplateDir);

			// Map cells u=[12..19] are Water; u=[2..11] and u=[20..29] are Clear land.
			// 1. Ground tank pulled from right shore (u=21) over water (u=16) and dropped -> drowns cleanly!
			var mag = sim.Spawn("tele", sim.Yuri, sim.Cell(10, 10));
			var tank = sim.Spawn("mtnk", sim.Allies, sim.Cell(21, 10));
			var magXpBefore = mag.Trait<GainsExperience>().Level;

			MagnetronParitySim.FireWeaponAt(sim.World.Map.Rules.Weapons["magneticbeam"], mag, tank);
			var droppedOverWater = false;
			for (var t = 0; t < 160; t++)
			{
				sim.Tick(1);
				var cell = sim.World.Map.CellContaining(tank.CenterPosition);
				if (sim.World.Map.GetTerrainInfo(cell).Type == "Water" && tank.CenterPosition.Z > 500)
				{
					MagnetronParitySim.IssueOrder(new Order("Stop", mag, false));
					droppedOverWater = true;
					break;
				}
			}

			Assert.That(droppedOverWater, Is.True, "Tank should be pulled out over water");
			sim.Tick(35);
			Assert.That(tank.IsDead, Is.True, "Non-amphibious ground tank dropped into water must drown/sink");

			// 2. Naval Destroyer pulled from water (u=14) onto land (u=10) and dropped -> crashes & explodes on land!
			var mag2 = sim.Spawn("tele", sim.Yuri, sim.Cell(7, 16));
			var destroyer = sim.Spawn("dest", sim.Allies, sim.Cell(14, 16));
			MagnetronParitySim.FireWeaponAt(sim.World.Map.Rules.Weapons["magneticbeam"], mag2, destroyer);

			var droppedOnLand = false;
			for (var t = 0; t < 160; t++)
			{
				sim.Tick(1);
				var cell = sim.World.Map.CellContaining(destroyer.CenterPosition);
				if (sim.World.Map.GetTerrainInfo(cell).Type != "Water" && cell != mag2.Location && destroyer.CenterPosition.Z > 500)
				{
					MagnetronParitySim.IssueOrder(new Order("Stop", mag2, false));
					droppedOnLand = true;
					break;
				}
			}

			Assert.That(droppedOnLand, Is.True, "Destroyer should be pulled onto land");
			sim.Tick(35);
			Assert.That(destroyer.IsDead, Is.True, "Naval ship dropped onto impassable land must crash and explode");

			// 3. Amphibious Hover Transport (lcrf) dropped over water -> lands safely with ZERO damage!
			var mag3 = sim.Spawn("tele", sim.Yuri, sim.Cell(10, 22));
			var hover = sim.Spawn("lcrf", sim.Allies, sim.Cell(16, 22));
			var hoverHpBefore = hover.Trait<IHealth>().HP;
			MagnetronParitySim.FireWeaponAt(sim.World.Map.Rules.Weapons["magneticbeam"], mag3, hover);
			sim.Tick(20);
			MagnetronParitySim.IssueOrder(new Order("Stop", mag3, false));
			sim.Tick(35);

			Assert.That(hover.IsDead, Is.False, "Amphibious transport dropped onto water must survive");
			Assert.That(hover.Trait<IHealth>().HP, Is.EqualTo(hoverHpBefore), "Amphibious transport dropped onto water takes ZERO damage");
		}

		[TestCase(TestName = "Magnetron Sim: Exclusions (Iron Curtain, double-lift), Mag-vs-Mag drop, Squid detach, friendly lift, MagneShake")]
		public void MagnetronExclusionsEdgeCasesAndMagneShake()
		{
			using var sim = new MagnetronParitySim(yrModData, yrMapTemplateDir);

			// 1. Iron Curtained tank cannot be lifted
			var mag = sim.Spawn("tele", sim.Yuri, sim.Cell(3, 6));
			var icTank = sim.Spawn("mtnk", sim.Allies, sim.Cell(9, 6));
			icTank.TraitsImplementing<ExternalCondition>().First(e => e.Info.Condition == "invulnerability").GrantCondition(icTank, mag, 200);
			MagnetronParitySim.FireWeaponAt(sim.World.Map.Rules.Weapons["magneticbeam"], mag, icTank);
			sim.Tick(5);
			Assert.That(icTank.Trait<MagnetronLiftable>().IsLiftedOrFalling, Is.False, "Iron Curtained tank must not be liftable");

			// 2. Second Magnetron cannot grab an already-lifted vehicle
			var magA = sim.Spawn("tele", sim.Yuri, sim.Cell(3, 10));
			var magB = sim.Spawn("tele", sim.Yuri, sim.Cell(3, 11));
			var target = sim.Spawn("mtnk", sim.Allies, sim.Cell(9, 10));
			MagnetronParitySim.FireWeaponAt(sim.World.Map.Rules.Weapons["magneticbeam"], magA, target);
			sim.Tick(5);
			Assert.That(magA.Trait<MagnetronController>().HeldTarget, Is.EqualTo(target));
			MagnetronParitySim.FireWeaponAt(sim.World.Map.Rules.Weapons["magneticbeam"], magB, target);
			sim.Tick(5);
			Assert.That(magB.Trait<MagnetronController>().HeldTarget, Is.Null, "Second Magnetron must not steal an already-lifted vehicle");
			Assert.That(magA.Trait<MagnetronController>().HeldTarget, Is.EqualTo(target));

			// 3. Magnetron C lifting Magnetron A immediately forces Magnetron A to drop its held target!
			var magC = sim.Spawn("tele", sim.Allies, sim.Cell(8, 14));
			MagnetronParitySim.FireWeaponAt(sim.World.Map.Rules.Weapons["magneticbeam"], magC, magA);
			sim.Tick(2);
			Assert.That(magC.Trait<MagnetronController>().HeldTarget, Is.EqualTo(magA), "Magnetron C should lift Magnetron A");
			Assert.That(magA.Trait<MagnetronController>().HeldTarget, Is.Null, "Lifted Magnetron A must immediately release its target");
			Assert.That(target.Trait<MagnetronLiftable>().Phase, Is.EqualTo(MagnetronLiftPhase.Falling), "Dropped target must begin falling");

			// 4. Friendly force-lift works and sets friendly vehicle down safely with ZERO damage
			var friendlyMag = sim.Spawn("tele", sim.Yuri, sim.Cell(3, 18));
			var friendlyTank = sim.Spawn("ltnk", sim.Yuri, sim.Cell(9, 18));
			var friendlyHp = friendlyTank.Trait<IHealth>().HP;
			MagnetronParitySim.FireWeaponAt(sim.World.Map.Rules.Weapons["magneticbeam"], friendlyMag, friendlyTank);
			sim.Tick(20);
			Assert.That(friendlyMag.Trait<MagnetronController>().HeldTarget, Is.EqualTo(friendlyTank), "Magnetron must be able to force-lift friendly vehicles");
			MagnetronParitySim.IssueOrder(new Order("Stop", friendlyMag, false));
			sim.Tick(35);
			Assert.That(friendlyTank.IsDead, Is.False);
			Assert.That(friendlyTank.Trait<IHealth>().HP, Is.EqualTo(friendlyHp), "Friendly vehicle set down on passable ground takes ZERO damage");

			// 5. YR v1.001: Lifting a ship grappled by a Giant Squid immediately detaches the Squid alive!
			var squidMag = sim.Spawn("tele", sim.Yuri, sim.Cell(10, 25));
			var ship = sim.Spawn("dest", sim.Allies, sim.Cell(15, 25));
			var squid = sim.Spawn("sqd", sim.Soviets, sim.Cell(16, 25));
			var para = ship.Trait<Parasiteable>();
			var attached = para.AttachParasite(squid, "GiantSquid", 20, 15, 0, true, true, default, null, null, null, null, null, null, null);
			Assert.That(attached, Is.True);
			Assert.That(para.IsParasitized, Is.True);
			MagnetronParitySim.FireWeaponAt(sim.World.Map.Rules.Weapons["magneticbeam"], squidMag, ship);
			sim.Tick(2);
			Assert.That(para.IsParasitized, Is.False, "YR v1.001: lifting a grappled ship must immediately detach the Giant Squid");
			Assert.That(squid.IsDead, Is.False, "Detached Giant Squid must remain alive");

			// 6. MagneShake damages enemy structures by 80 HP and does NOT damage vehicles
			var shakeMag = sim.Spawn("tele", sim.Yuri, sim.Cell(4, 24));
			var powerPlant = sim.Spawn("gapowr", sim.Allies, sim.Cell(8, 24));
			var ppHpBefore = powerPlant.Trait<IHealth>().HP;
			MagnetronParitySim.FireWeaponAt(sim.World.Map.Rules.Weapons["magneshake"], shakeMag, powerPlant);
			sim.Tick(2);
			Assert.That(powerPlant.Trait<IHealth>().HP, Is.EqualTo(ppHpBefore - 80), "MagneShake must deal exactly 80 damage to buildings");
		}

		static string FindEngineDirectory()
		{
			var dir = new DirectoryInfo(AppContext.BaseDirectory);
			while (dir != null)
			{
				if (Directory.Exists(Path.Combine(dir.FullName, "mods", "yr")))
					return dir.FullName;

				dir = dir.Parent;
			}

			var cwd = new DirectoryInfo(Directory.GetCurrentDirectory());
			if (Directory.Exists(Path.Combine(cwd.FullName, "mods", "yr")))
				return cwd.FullName;

			return null;
		}

		sealed class MagnetronParitySim : IDisposable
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
PlayerReference@Multi0:
	Name: Multi0
	Playable: True
	Faction: Random
	Enemies: Creeps
PlayerReference@Multi1:
	Name: Multi1
	Playable: True
	Faction: Random
	Enemies: Creeps
PlayerReference@Multi2:
	Name: Multi2
	Playable: True
	Faction: Random
	Enemies: Creeps
";

			static readonly FieldInfo GameOrderManagerField = typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic);

			readonly OrderManager orderManager;
			readonly OrderManager previousOrderManager;

			public readonly World World;
			public readonly Player Allies;
			public readonly Player Soviets;
			public readonly Player Yuri;

			public static string CreateMapTemplate(ModData modData)
			{
				var mapDir = Path.Combine(Path.GetTempPath(), "nura2-magnetron-map-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(mapDir);

				var tileset = modData.DefaultTerrainInfo["TEMPERATE"];
				var clearTile = FindTileOfType(tileset, "Clear");
				var waterTile = FindTileOfType(tileset, "Water");

				var map = new Map(modData, tileset, new Size(32, 32));
				map.SetBounds(new PPos(1, 1), new PPos(30, 30));
				for (var v = 0; v < 32; v++)
				{
					for (var u = 0; u < 32; u++)
					{
						var mpos = new MPos(u, v);
						map.Tiles[mpos] = u is >= 12 and <= 19 && v is >= 2 and < 30 ? waterTile : clearTile;
					}
				}

				var spawn0 = new MPos(4, 4).ToCPos(map);
				var spawn1 = new MPos(26, 4).ToCPos(map);
				var spawn2 = new MPos(4, 26).ToCPos(map);

				map.PlayerDefinitions = MiniYaml.FromString(HeadlessPlayersYaml, "HeadlessPlayersYaml").ToList();
				map.RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData));
				map.WeaponDefinitions = new MiniYaml("", BuildHeadlessWeapons(modData));
				map.ActorDefinitions =
				[
					new MiniYamlNode("Actor0", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn0.X},{spawn0.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor1", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn1.X},{spawn1.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor2", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn2.X},{spawn2.Y}"), new MiniYamlNode("Owner", "Neutral")]))
				];
				map.Save(new Folder(mapDir));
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
					"gapowr", "e1", "mtnk", "htnk", "ltnk", "tele", "dest", "asw", "lcrf", "sqd", "dlph"
				};

				var worldStripTypes = new HashSet<string>(StringComparer.Ordinal)
				{
					"TerrainRenderer", "VoxelCache", "ModelRenderer", "ResourceRenderer", "ShroudRenderer",
					"CliffBackImpassabilityLayer", "TintPostProcessEffect", "WeatherOverlay", "RadarPings",
					"EditorCursorLayer", "TerrainGeometryOverlay", "OrderEffects", "StartGameNotification",
					"MusicPlaylist", "LoadWidgetAtGameStart", "ScriptLobbyDropdown", "ColorPickerManager",
					"TimeLimitManager", "ObjectivesPanel", "DebugVisualizations", "CustomTerrainDebugOverlay",
					"WarheadDebugOverlay", "PathFinderOverlay", "HierarchicalPathFinderOverlay",
					"MenuPostProcessEffect", "FlashPostProcessEffect", "SmudgeLayer",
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

				foreach (var (actorName, actorInfo) in modData.DefaultRules.Actors.Where(kv => headlessActorSet.Contains(kv.Key)))
				{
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

						var strip = actorName switch
						{
							"world" => worldStripTypes.Contains(typeName),
							"player" => playerStripTypes.Contains(typeName),
							_ => ShouldStripActorRenderTrait(typeName)
						};

						if (!strip || typeName == "RenderDebugState")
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

			static bool ShouldStripActorRenderTrait(string typeName)
			{
				return typeName.StartsWith("Render", StringComparison.Ordinal)
					|| typeName.StartsWith("With", StringComparison.Ordinal)
					|| typeName is "LeavesTrails" or "SelectionDecorations"
						or "QuantizeFacingsFromSequence" or "CustomSelectionSize"
						or "TimedConditionBar" or "SupportPowerChargeBar"
						or "SinksOnDeath" or "AmbientSound"
						or "ThrowsShrapnel" or "SpawnActorOnDeath" or "Debris";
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

			public MagnetronParitySim(ModData modData, string mapTemplateDir)
			{
				var reloaded = new Map(modData, new Folder(mapTemplateDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Magnetron parity test map custom rules failed to load: {reloaded.InvalidCustomRulesException}");

				previousOrderManager = (OrderManager)GameOrderManagerField.GetValue(null);
				orderManager = new OrderManager(new EchoConnection());
				GameOrderManagerField.SetValue(null, orderManager);
				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 1337;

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
				for (var i = 0; i < 3; i++)
				{
					lobbyInfo.Slots.Add($"Multi{i}", new Session.Slot
					{
						PlayerReference = $"Multi{i}",
						AllowBots = true,
						LockFaction = false,
						LockColor = false,
						LockTeam = false,
						LockSpawn = false
					});

					lobbyInfo.Clients.Add(new Session.Client
					{
						Index = i + 2,
						Name = $"Player{i}",
						Slot = $"Multi{i}",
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

			public CPos Cell(int u, int v) => new MPos(u, v).ToCPos(World.Map);

			public Actor Spawn(string actorType, Player owner, CPos cell)
			{
				var actor = World.CreateActor(actorType,
				[
					new OwnerInit(owner),
					new LocationInit(cell),
					new FacingInit(WAngle.Zero)
				]);
				Tick(1);
				return actor;
			}

			public static void FireWeaponAt(WeaponInfo weapon, Actor attacker, Actor target)
			{
				var args = new WarheadArgs
				{
					Weapon = weapon,
					Source = attacker.CenterPosition,
					SourceActor = attacker,
					WeaponTarget = Target.FromActor(target),
					ImpactPosition = target.CenterPosition,
					ImpactOrientation = new WRot(WAngle.Zero, WAngle.Zero, WAngle.Zero),
				};

				weapon.Impact(Target.FromActor(target), args);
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
	}
}
