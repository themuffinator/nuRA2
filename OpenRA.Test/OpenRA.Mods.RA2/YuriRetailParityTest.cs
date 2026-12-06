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
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Projectiles;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.Projectiles;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.RA2.Traits.SupportPowers;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class YuriRetailParityTest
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
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-yuri-parity-support-" + Guid.NewGuid().ToString("N"));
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

			yrMapTemplateDir = YuriParitySim.CreateMapTemplate(yrModData);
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

		[TestCase(TestName = "Yuri Parity Rules & Sequences: Buildings, Floating Disc, Yuri/Prime, Genetic Mutator, and Boomer")]
		public void RulesAndSequences_YuriRetailParity()
		{
			var yrSeqs = MiniYaml.Load(yrModData.DefaultFileSystem, yrModData.Manifest.Sequences, null)
				.ToDictionary(n => n.Key, n => n.Value);

			// 1. Floating Disc continuous drain trait, InstantHit hover-over drain, retail DiskLaser ring projectile, 4-frame diskray
			var disk = yrRules.Actors["disk"];
			Assert.That(disk.HasTraitInfo<FloatingDiscDrainInfo>(), Is.True);
			var diskAir = disk.TraitInfo<AircraftInfo>();
			Assert.That(diskAir.Speed, Is.EqualTo(75), "Retail JumpjetSpeed=16 scales to 75 WDist/tick (matching JumpjetSpeed=30 -> 140)");
			Assert.That(diskAir.TurnSpeed.Angle, Is.GreaterThanOrEqualTo(100), "Retail ROT=100 / JumpJetTurnRate=100 pivots on the spot");
			var diskDrain = yrRules.Weapons["diskdrain"];
			Assert.That(diskDrain.ReloadDelay, Is.EqualTo(30), "Retail DrainMoneyFrameDelay = 30");
			Assert.That(diskDrain.Range, Is.LessThanOrEqualTo(new WDist(768)), "Disc must hover directly over target building to drain");
			Assert.That(diskDrain.Projectile, Is.InstanceOf<InstantHitInfo>(), "DiskDrain must not draw a green LaserZap beam");
			var diskLaserWeapon = yrRules.Weapons["disklaser"];
			Assert.That(
				diskLaserWeapon.Report.IsDefaultOrEmpty,
				Is.True,
				"DiskLaser firing audio plays at ring convergence via DiskLaser.FireSound, not at charge start");
			var diskLaserProj = (DiskLaserInfo)diskLaserWeapon.Projectile;
			Assert.That(diskLaserProj.SecondaryBeam, Is.True, "DiskLaser must render retail inner + outer magenta glow");
			Assert.That(diskLaserProj.RingRadius, Is.EqualTo(new WDist(860)), "DiskLaser rim radius hugs the saucer rim cleanly");
			Assert.That(diskLaserProj.ChargeUpSound, Is.EqualTo("vfloat1a.wav"), "Retail DiskLaserChargeUp = FloatingDiscChargeUp");
			Assert.That(diskLaserProj.FireSound, Is.EqualTo("vfloatta.wav"), "Retail DiskLaser.Report = FloatingDiscAttack");
			var diskLaserDam = diskLaserWeapon.Warheads.OfType<OpenRA.Mods.Common.Warheads.SpreadDamageWarhead>().Single();
			Assert.That(diskLaserDam.DamageTypes.Contains("RadiationDeath"), Is.True, "Retail DiskWH InfDeath=7 is RadiationDeath");
			Assert.That(diskLaserDam.DamageTypes.Contains("PenetratesBunker"), Is.True, "Retail DiskWH has PenetratesBunker=yes");
			Assert.That(diskLaserDam.DamageTypes.Contains("ElectroDeath"), Is.False);
			Assert.That(yrRules.Actors["natbnk"].HasTraitInfo<BunkerDamageRedirectInfo>(), Is.True);
			Assert.That(yrSeqs["diskray"].ToDictionary()["idle"].ToDictionary()["Length"].Value, Is.EqualTo("4"));

			// Retail rulesmd.ini v1.001 Drainable=yes structure roster (exact 13 buildings)
			var retailDrainable = new[]
			{
				"gapowr", "napowr", "nanrct", "yapowr", "garefn", "narefn",
				"nasam", "atesla", "gtgcan", "naflak", "tesla", "yaggun", "yapsyt"
			};
			foreach (var name in retailDrainable)
			{
				var tts = yrRules.Actors[name].TraitInfos<TargetableInfo>().SelectMany(t => t.TargetTypes).ToArray();
				Assert.That(tts, Does.Contain("Drainable"), $"Retail Drainable=yes structure {name} must have Drainable target type.");
			}

			foreach (var nonDrainable in new[] { "yarefn", "garobo", "naindp", "gapill", "nalasr", "natbnk" })
			{
				var tts = yrRules.Actors[nonDrainable].TraitInfos<TargetableInfo>().SelectMany(t => t.TargetTypes).ToArray();
				Assert.That(tts, Does.Not.Contain("Drainable"), $"Non-Drainable structure {nonDrainable} must take DiskLaser fire, not drain.");
				Assert.That(tts, Does.Not.Contain("DrainDisable"));
				Assert.That(tts, Does.Not.Contain("DrainCash"));
			}

			// 2. Yuri building animations across all Yuri structures
			var yacnst = yrRules.Actors["yacnst"];
			Assert.That(yacnst.TraitInfos<WithIdleOverlayInfo>().Any(o => o.Sequence == "idle-top"), Is.True);
			Assert.That(yacnst.TraitInfos<WithIdleOverlayInfo>().Any(o => o.Sequence == "idle-normal"), Is.True);
			var yacnstSeq = yrSeqs["yacnst"].ToDictionary();
			Assert.That(yacnstSeq["build"].ToDictionary()["Length"].Value, Is.EqualTo("18"));
			Assert.That(yacnstSeq["damaged-build"].ToDictionary()["Start"].Value, Is.EqualTo("18"));

			var yapowr = yrRules.Actors["yapowr"];
			Assert.That(yapowr.TraitInfos<WithIdleOverlayInfo>().Any(o => o.Sequence == "idle-normal"), Is.True);
			Assert.That(yapowr.TraitInfos<WithIdleOverlayInfo>().Any(o => o.Sequence == "idle-loaded"), Is.True);
			Assert.That(yapowr.TraitInfos<WithIdleOverlayInfo>().Any(o => o.Sequence == "idle-lights"), Is.True);

			var yabrck = yrRules.Actors["yabrck"];
			Assert.That(yabrck.TraitInfos<WithIdleOverlayInfo>().Any(o => o.Sequence == "idle-lights"), Is.True);

			var yaweap = yrRules.Actors["yaweap"];
			Assert.That(yaweap.TraitInfos<WithIdleOverlayInfo>().Any(o => o.Sequence == "idle-lights"), Is.True);
			Assert.That(yaweap.TraitInfos<WithIdleOverlayInfo>().Any(o => o.Sequence == "bib"), Is.True);
			Assert.That(yaweap.TraitInfos<WithExitOverlayInfo>().Any(o => o.Sequence == "build-door"), Is.True);
			Assert.That(yaweap.TraitInfos<WithExitOverlayInfo>().Any(o => o.Sequence == "build-top"), Is.True);
			Assert.That(yaweap.TraitInfos<WithIdleOverlayInfo>().Any(o => o.Sequence == "build-air-open"), Is.True);

			var yagrnd = yrRules.Actors["yagrnd"];
			Assert.That(yagrnd.TraitInfos<WithIdleOverlayInfo>().Any(o => o.Sequence == "idle-gears"), Is.True);
			Assert.That(yagrnd.TraitInfos<WithIdleOverlayInfo>().Any(o => o.Sequence == "idle-arms"), Is.True);
			Assert.That(yagrnd.TraitInfo<GrinderInfo>().GrindSound, Is.EqualTo("bgrinda.wav"));
			var yagrndSeq = yrSeqs["yagrnd"].ToDictionary();
			Assert.That(yagrndSeq["active"].ToDictionary()["Length"].Value, Is.EqualTo("48"));
			Assert.That(yagrndSeq["damaged-active"].ToDictionary()["Start"].Value, Is.EqualTo("48"));

			var yatech = yrRules.Actors["yatech"];
			Assert.That(yatech.TraitInfos<WithIdleOverlayInfo>().Any(o => o.Sequence == "idle-spire"), Is.True);

			var yaggun = yrRules.Actors["yaggun"];
			Assert.That(yaggun.TraitInfo<TurretedInfo>().Offset, Is.Not.EqualTo(WVec.Zero), "Gatling turret must be raised onto pedestal");
			Assert.That(yrSeqs["yaggun"].ToDictionary()["Defaults"].ToDictionary()["ZOffset"].Value, Is.EqualTo("-512"));

			var yapsyt = yrRules.Actors["yapsyt"];
			Assert.That(yapsyt.TraitInfos<WithIdleOverlayInfo>().Any(o => o.Sequence == "idle-tower"), Is.True);
			var yapsytTowerSeq = yrSeqs["yapsyt"].ToDictionary()["idle-tower"].ToDictionary();
			Assert.That(yapsytTowerSeq["Length"].Value, Is.EqualTo("26"));
			Assert.That(yapsytTowerSeq["ShadowStart"].Value, Is.EqualTo("52"));
			Assert.That(yapsytTowerSeq["TilesetFilenames"].ToDictionary()["SNOW"].ToDictionary()["ShadowStart"].Value, Is.EqualTo("78"));

			// 3. Yuri Clone & Yuri Prime rules & sequences
			var superMc = yrRules.Weapons["supermindcontrol"];
			Assert.That(superMc.InvalidTargets.Contains("Structure"), Is.False, "SuperMindControl must allow Yuri Prime to mind-control buildings");
			Assert.That(superMc.InvalidTargets.Contains("Air"), Is.True);
			Assert.That(superMc.Range, Is.EqualTo(WDist.FromCells(7)));

			var yuri = yrRules.Actors["yuri"];
			Assert.That(yuri.TraitInfo<GrantTimedConditionOnDeployInfo>().StartsFullyCharged, Is.True);
			Assert.That(yuri.TraitInfo<GrantTimedConditionOnDeployInfo>().DeployedTicks, Is.EqualTo(15));
			Assert.That(yuri.TraitInfoOrDefault<RevealsDisguiseInfo>(), Is.Not.Null);

			var yuripr = yrRules.Actors["yuripr"];
			Assert.That(yuripr.TraitInfo<GrantTimedConditionOnDeployInfo>().StartsFullyCharged, Is.True);
			Assert.That(yuripr.TraitInfo<GrantTimedConditionOnDeployInfo>().DeployedTicks, Is.EqualTo(15));
			Assert.That(yuripr.TraitInfoOrDefault<TakeCoverInfo>(), Is.Null, "Hovering Yuri Prime must not TakeCover/crawl");
			Assert.That(yuripr.TraitInfoOrDefault<RevealsDisguiseInfo>(), Is.Null);
			Assert.That(yuripr.TraitInfos<ArmamentInfo>().First(a => a.Weapon == "SuperMindControl").MuzzleSequence, Is.EqualTo("muzzle"));
			Assert.That(yrSeqs["yurix"].ToDictionary().ContainsKey("muzzle"), Is.True);
			Assert.That(yrSeqs["yurix"].ToDictionary()["muzzle"].ToDictionary()["Length"].Value, Is.EqualTo("16"));

			// 4. Genetic Mutator retail player-palette GENDEATH + delayed spawn + world green flash
			var mut = yrRules.Actors["yagntc"].TraitInfo<GeneticMutatorPowerInfo>();
			Assert.That(mut.EffectPalette, Is.EqualTo("player"));
			Assert.That(mut.EffectIsPlayerPalette, Is.True);
			Assert.That(mut.MutationDelayTicks, Is.EqualTo(60));
			Assert.That(mut.PaletteEffectType, Is.EqualTo("GeneticMutator"));
			Assert.That(yrSeqs["gendeath"].ToDictionary()["idle"].ToDictionary()["Length"].Value, Is.EqualTo("60"));
			Assert.That(yrRules.Actors["world"].TraitInfos<WeatherPaletteEffectInfo>().Any(p => p.Type == "GeneticMutator"), Is.True);

			// 5. Boomer Submarine & Dolphin balance parity
			var bsub = yrRules.Actors["bsub"];
			Assert.That(bsub.TraitInfo<AutoTargetInfo>().ScanRadius, Is.EqualTo(8), "Boomer must not passively scan land at 20c0");
			Assert.That(bsub.TraitInfo<MissileSpawnerParentInfo>().PreparingCondition, Is.EqualTo("launching-missiles"));
			var bsubTorp = (VoxelTorpedoInfo)yrRules.Weapons["boomertorpedo"].Projectile;
			var subTorp = (VoxelTorpedoInfo)yrRules.Weapons["subtorpedo"].Projectile;
			Assert.That(bsubTorp.Speed, Is.EqualTo(subTorp.Speed), "BoomerTorpedo and SubTorpedo share retail Speed=25");
		}

		[TestCase(TestName = "Yuri Parity Sim: Floating Disc continuous hover drain, instant restore on leave, and Psychic Tower release")]
		public void Sim_FloatingDiscContinuousDrainAndRestore()
		{
			using var sim = new YuriParitySim(yrModData, yrMapTemplateDir);

			var power = sim.Spawn("gapowr", sim.Allies, sim.Cell(10, 10));
			var refinery = sim.Spawn("garefn", sim.Allies, sim.Cell(18, 10));
			var tower = sim.Spawn("yapsyt", sim.Allies, sim.Cell(10, 18));
			var slaveTank = sim.Spawn("ltnk", sim.Soviets, sim.Cell(12, 18));
			slaveTank.Trait<AutoTarget>().SetStance(slaveTank, UnitStance.HoldFire);
			sim.Tick(25);
			Assert.That(slaveTank.Owner, Is.EqualTo(sim.Allies), "Setup: Psychic Tower should mind-control nearby Soviet tank.");

			var alliesPower = sim.Allies.PlayerActor.Trait<PowerManager>();
			var alliesRes = sim.Allies.PlayerActor.Trait<PlayerResources>();
			var yuriRes = sim.Yuri.PlayerActor.Trait<PlayerResources>();
			alliesRes.Cash = 500;
			var yuriCash0 = yuriRes.Cash;

			// 1. Order Floating Disc to drain Allied Power Plant -> triggers Action voice, continuous blackout, restores on Move away
			var disk = sim.Spawn("disk", sim.Yuri, sim.Cell(10, 12), altitude: 5600);
			var drain = disk.Trait<FloatingDiscDrain>();
			var drainPowerOrder = new Order("Attack", disk, Target.FromActor(power), false);
			var voice = disk.TraitsImplementing<IOrderVoice>().Select(v => v.VoicePhraseForOrder(disk, drainPowerOrder)).FirstOrDefault(p => p != null);
			Assert.That(voice, Is.EqualTo("Action"), "Ordering Floating Disc to drain a building must play FloatingDiscSteal (Action) voice.");

			YuriParitySim.IssueOrder(drainPowerOrder);
			sim.Tick(60);
			Assert.That(drain.IsDraining, Is.True, "Disc must actively drain Power Plant when hovered over it.");
			Assert.That(alliesPower.PowerOutageRemainingTicks, Is.GreaterThan(0), "Enemy power grid must be blacked out while Disc hovers.");

			// Move Disc away -> blackout must clear immediately
			YuriParitySim.IssueOrder(new Order("Move", disk, Target.FromCell(sim.World, sim.Cell(4, 4)), false));
			sim.Tick(3);
			Assert.That(drain.IsDraining, Is.False, "Moving Disc away must stop draining immediately.");
			Assert.That(alliesPower.PowerOutageRemainingTicks, Is.EqualTo(0), "Power outage must end immediately when Disc stops draining.");

			// 2. Drain Allied Refinery -> steals 30 credits immediately and another 30 credits after 30 ticks
			// Note: with retail JumpjetSpeed=16 (Speed 75), flying 8 cells takes ~110 ticks.
			YuriParitySim.IssueOrder(new Order("Attack", disk, Target.FromActor(refinery), false));
			var startedRefineryDrain = false;
			for (var t = 0; t < 240; t++)
			{
				sim.Tick(1);
				if (drain.DrainingTarget == refinery)
				{
					startedRefineryDrain = true;
					break;
				}
			}

			Assert.That(startedRefineryDrain, Is.True, "Disc must fly over and start draining Refinery.");
			var cashAfterStart = yuriRes.Cash;
			Assert.That(cashAfterStart, Is.EqualTo(yuriCash0 + 30), "First drain pulse steals 30 credits.");

			// Retail exclusivity (0x6FB884): a second Disc ordered onto the same Refinery must NOT double-drain it.
			var disk2 = sim.Spawn("disk", sim.Yuri, sim.Cell(18, 11), altitude: 5600);
			var drain2 = disk2.Trait<FloatingDiscDrain>();
			YuriParitySim.IssueOrder(new Order("Attack", disk2, Target.FromActor(refinery), false));
			sim.Tick(31);
			Assert.That(drain2.IsDraining, Is.False, "Second Disc must not simultaneously drain an already-drained Refinery.");
			Assert.That(yuriRes.Cash, Is.EqualTo(cashAfterStart + 30), "Continuous drain steals 30 credits every 30 ticks (never 60 from stacking).");

			// Retail auto-target suppression while draining (0x6E9D1C / 0x4D5685): nearby enemy tank must NOT break drain or get shot by AutoTarget.
			var passerby = sim.Spawn("ltnk", sim.Allies, sim.Cell(18, 13));
			passerby.Trait<AutoTarget>().SetStance(passerby, UnitStance.HoldFire);
			var passerbyHp0 = passerby.Trait<IHealth>().HP;
			sim.Tick(35);
			Assert.That(drain.DrainingTarget, Is.EqualTo(refinery), "Draining Disc must stay locked on Refinery despite nearby enemy.");
			Assert.That(passerby.Trait<IHealth>().HP, Is.EqualTo(passerbyHp0), "Draining Disc must not auto-fire DiskLaser at nearby enemies.");
			disk2.Dispose();

			// 3. Drain Psychic Tower -> disables tower and immediately frees its mind-controlled tank
			YuriParitySim.IssueOrder(new Order("Attack", disk, Target.FromActor(tower), false));
			var startedTowerDrain = false;
			for (var t = 0; t < 320; t++)
			{
				sim.Tick(1);
				if (drain.DrainingTarget == tower)
				{
					startedTowerDrain = true;
					break;
				}
			}

			Assert.That(startedTowerDrain, Is.True, "Disc must fly over and drain Psychic Tower.");
			sim.Tick(2);
			Assert.That(slaveTank.Owner, Is.EqualTo(sim.Soviets), "Draining Psychic Tower must immediately free its mind-controlled units.");

			// 4. Manual Attack order on passerby breaks drain and fires DiskLaser ring charge-up (~16 ticks before impact)
			var diskLaserShooter = sim.Spawn("disk", sim.Yuri, sim.Cell(15, 13), altitude: 5600);
			YuriParitySim.IssueOrder(new Order("Attack", diskLaserShooter, Target.FromActor(passerby), false));
			sim.Tick(6);
			Assert.That(passerby.Trait<IHealth>().HP, Is.EqualTo(passerbyHp0), "DiskLaser must charge up around rim before delivering impact.");
			sim.Tick(18);
			Assert.That(passerby.Trait<IHealth>().HP, Is.LessThan(passerbyHp0), "DiskLaser must deal damage once twin rim arcs converge.");

			// 5. PenetratesBunker=yes: DiskLaser shooting occupied Yuri Tank Bunker damages the tank inside, leaving bunker walls unharmed
			var bunker = sim.Spawn("natbnk", sim.Allies, sim.Cell(6, 18));
			var bunkeredTank = sim.Spawn("ltnk", sim.Allies, sim.Cell(6, 20));
			bunkeredTank.Trait<AutoTarget>().SetStance(bunkeredTank, UnitStance.HoldFire);
			bunker.Trait<Cargo>().Load(bunker, bunkeredTank);
			var bunkerHp0 = bunker.Trait<IHealth>().HP;
			var tankHp0 = bunkeredTank.Trait<IHealth>().HP;
			var bunkerShooter = sim.Spawn("disk", sim.Yuri, sim.Cell(6, 15), altitude: 5600);
			YuriParitySim.IssueOrder(new Order("Attack", bunkerShooter, Target.FromActor(bunker), false));
			sim.Tick(28);
			Assert.That(bunker.Trait<IHealth>().HP, Is.EqualTo(bunkerHp0), "DiskWH PenetratesBunker=yes must deal 0 damage to occupied Tank Bunker walls.");
			Assert.That(bunkeredTank.Trait<IHealth>().HP, Is.LessThan(tankHp0), "DiskWH PenetratesBunker=yes must damage the tank inside the bunker directly.");

			// 6. DiskLaser charge cancellation: killing the Disc mid-charge cancels the beam so 0 damage is dealt
			var cancelTarget = sim.Spawn("ltnk", sim.Allies, sim.Cell(24, 18));
			cancelTarget.Trait<AutoTarget>().SetStance(cancelTarget, UnitStance.HoldFire);
			var cancelTargetHp0 = cancelTarget.Trait<IHealth>().HP;
			var doomedDisc = sim.Spawn("disk", sim.Yuri, sim.Cell(24, 15), altitude: 5600);
			YuriParitySim.IssueOrder(new Order("Attack", doomedDisc, Target.FromActor(cancelTarget), false));
			sim.Tick(6);
			doomedDisc.Kill(sim.Allies.PlayerActor);
			sim.Tick(20);
			Assert.That(cancelTarget.Trait<IHealth>().HP, Is.EqualTo(cancelTargetHp0), "Killing Disc during ring charge-up must cancel DiskLaser impact.");

			// 7. FireWhileMoving=no: a Disc ordered to Move across an enemy Power Plant must not start a drive-by drain mid-flight
			var flyer = sim.Spawn("disk", sim.Yuri, sim.Cell(8, 10), altitude: 5600);
			var flyerDrain = flyer.Trait<FloatingDiscDrain>();
			YuriParitySim.IssueOrder(new Order("Move", flyer, Target.FromCell(sim.World, sim.Cell(15, 10)), false));
			var drainedWhileMoving = false;
			for (var t = 0; t < 120; t++)
			{
				sim.Tick(1);
				if (flyerDrain.IsDraining)
					drainedWhileMoving = true;
			}

			Assert.That(drainedWhileMoving, Is.False, "Disc flying over enemy Power Plant on a Move order must not trigger drive-by drain (FireWhileMoving=no).");
		}

		[TestCase(TestName = "Yuri Parity Sim: Yuri Prime building MC, immediate single-pulse deploy, Genetic Mutator delay, and Boomer surfacing")]
		public void Sim_YuriPrimeBuildingMCDeployGeneticMutatorAndBoomer()
		{
			using var sim = new YuriParitySim(yrModData, yrMapTemplateDir);

			// 1. Yuri Prime can mind-control an enemy structure via SuperMindControl
			var enemyPower = sim.Spawn("gapowr", sim.Allies, sim.Cell(12, 6));
			var prime = sim.Spawn("yuripr", sim.Yuri, sim.Cell(8, 6));
			Assert.That(prime.Trait<GrantTimedConditionOnDeploy>().IsReady, Is.True, "Yuri Prime must spawn ready to deploy immediately.");

			YuriParitySim.IssueOrder(new Order("Attack", prime, Target.FromActor(enemyPower), false));
			sim.Tick(30);
			Assert.That(enemyPower.Owner, Is.EqualTo(sim.Yuri), "Yuri Prime SuperMindControl must capture enemy buildings.");

			// 2. Yuri Clone deploys immediately on spawn and fires exactly one PsiWave pulse
			var yuriClone = sim.Spawn("yuri", sim.Yuri, sim.Cell(6, 12));
			var deployTrait = yuriClone.Trait<GrantTimedConditionOnDeploy>();
			Assert.That(deployTrait.IsReady, Is.True, "Yuri Clone must spawn ready to deploy immediately.");
			var enemyGi = sim.Spawn("e1", sim.Allies, sim.Cell(7, 12));
			enemyGi.Trait<AutoTarget>().SetStance(enemyGi, UnitStance.HoldFire);
			YuriParitySim.IssueOrder(new Order("GrantTimedConditionOnDeploy", yuriClone, false));
			sim.Tick(50);
			Assert.That(enemyGi.IsDead, Is.True, "Yuri Clone deploy must kill nearby infantry with PsiWave.");

			// 3. Genetic Mutator dissolves infantry immediately, keeps green effect active, and spawns Brutes after MutationDelayTicks
			var mutator = sim.Spawn("yagntc", sim.Yuri, sim.Cell(4, 18));
			var targetCell = sim.Cell(16, 18);
			var victim = sim.Spawn("e1", sim.Allies, targetCell);
			var mutPalette = sim.World.WorldActor.TraitsImplementing<WeatherPaletteEffect>()
				.Single(p => p.Info.Type == "GeneticMutator");
			Assert.That(mutPalette.IsActive, Is.False);

			mutator.Trait<GeneticMutatorPower>().Activate(mutator,
				new Order("GeneticMutator", mutator, Target.FromCell(sim.World, targetCell), false), null);
			sim.Tick(5);
			Assert.That(victim.IsDead || victim.Disposed, Is.True, "Infantry must dissolve immediately into GENDEATH.");
			Assert.That(mutPalette.IsActive, Is.True, "Genetic Mutator must activate green palette effect.");
			Assert.That(sim.World.Actors.Any(a => a.Info.Name == "brute" && a.Location == targetCell && !a.Disposed), Is.False,
				"Brute must not spawn before GENDEATH finishes.");

			sim.Tick(65);
			Assert.That(sim.World.Actors.Any(a => a.Info.Name == "brute" && a.Owner == sim.Yuri && a.Location == targetCell && !a.Disposed), Is.True,
				"Yuri-owned Brute must emerge once GENDEATH completes.");

			// 4. Boomer Submarine does not passively bombard land at 14 cells, and stays surfaced during full 120-tick missile prep
			var landTarget = sim.Spawn("gapowr", sim.Allies, sim.Cell(8, 24));
			var bsub = sim.Spawn("bsub", sim.Yuri, sim.Cell(22, 24));
			var cloak = bsub.Trait<Cloak>();
			sim.Tick(45);
			Assert.That(cloak.Cloaked, Is.True, "Idle Boomer must submerge cleanly.");
			Assert.That(bsub.Trait<MissileSpawnerParent>().LoadedMissiles, Is.EqualTo(2),
				"Idle Boomer must NOT passively bombard land structures 14 cells away.");

			YuriParitySim.IssueOrder(new Order("Attack", bsub, Target.FromActor(landTarget), false));
			sim.Tick(20);
			Assert.That(bsub.Trait<MissileSpawnerParent>().HasPreparingMissiles, Is.True, "Boomer cruise missiles must enter preparing phase.");
			Assert.That(cloak.Cloaked, Is.False, "Boomer must surface when launching cruise missiles.");

			// Verify Boomer stays surfaced across tick 60 and tick 100 (previously re-cloaked at ~tick 42!)
			sim.Tick(45);
			Assert.That(cloak.Cloaked, Is.False, "Boomer must remain surfaced at tick 65 while cruise missiles are still preparing.");
			sim.Tick(40);
			Assert.That(cloak.Cloaked, Is.False, "Boomer must remain surfaced at tick 105 while cruise missiles are still preparing.");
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

		sealed class YuriParitySim : IDisposable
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

			public static string CreateMapTemplate(ModData modData)
			{
				var mapDir = Path.Combine(Path.GetTempPath(), "nura2-yuri-parity-map-" + Guid.NewGuid().ToString("N"));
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
						map.Tiles[mpos] = u >= 20 && v >= 20 ? waterTile : clearTile;
					}
				}

				var spawn0 = new MPos(4, 4).ToCPos(map);
				var spawn1 = new MPos(10, 4).ToCPos(map);
				var spawn2 = new MPos(4, 10).ToCPos(map);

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
					"gapowr", "garefn", "yapsyt", "yagntc", "yagrnd", "natbnk",
					"e1", "ltnk", "yuri", "yuripr", "brute",
					"disk", "diskhusk", "bsub", "dmisl", "cmisl"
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

				var inheritedParents = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
				{
					["yuripr"] = "yuri",
					["cmisl"] = "dmisl"
				};

				var childRedeclaredKeys = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase)
				{
					["yuripr"] = ["RenderSprites", "LeavesTrails@Water"],
					["cmisl"] = ["RenderVoxels"]
				};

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
							if (worldStripTypes.Contains(typeName) || (typeName.Contains("Palette", StringComparison.Ordinal) && typeName != "WeatherPaletteEffect"))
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

			public YuriParitySim(ModData modData, string mapDir)
			{
				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Yuri parity test map custom rules failed to load: {reloaded.InvalidCustomRulesException}");

				orderManager = new OrderManager(new EchoConnection());
				previousOrderManager = (OrderManager)GameOrderManagerField.GetValue(null);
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

			public CPos Cell(int u, int v) => new MPos(u, v).ToCPos(World.Map);

			public Actor Spawn(string actorType, Player owner, CPos cell, int altitude = 0)
			{
				var td = new TypeDictionary
				{
					new OwnerInit(owner),
					new LocationInit(cell),
					new FacingInit(WAngle.Zero)
				};

				if (altitude > 0)
					td.Add(new CenterPositionInit(World.Map.CenterOfCell(cell) + new WVec(0, 0, altitude)));

				var actor = World.CreateActor(actorType, td);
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
	}
}
