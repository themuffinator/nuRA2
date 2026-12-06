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
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Projectiles;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.RA2.Traits.Render;
using OpenRA.Mods.RA2.Traits.SupportPowers;
using OpenRA.Mods.RA2.Warheads;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2AndYRPsychicParityTest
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
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-psychic-parity-" + Guid.NewGuid().ToString("N"));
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
			Assert.That(mods.ContainsKey("ra2"), Is.True);
			Assert.That(mods.ContainsKey("yr"), Is.True);

			ra2ModData = new ModData(mods["ra2"], mods);
			Game.ModData = ra2ModData;
			ra2Rules = ra2ModData.DefaultRules;

			yrModData = new ModData(mods["yr"], mods);
			Game.ModData = yrModData;
			yrModData.GetOrCreate<DefaultPlayer>();
			OpenRA.Widgets.ChromeMetrics.Initialize(yrModData);
			yrModData.MapCache.LoadMaps(yrModData);
			Game.Sound.Initialize(yrModData.SoundLoaders, yrModData.DefaultFileSystem);
			yrRules = yrModData.DefaultRules;

			yrMapTemplateDir = PsychicParitySim.CreateMapTemplate(yrModData);
		}

		[OneTimeTearDown]
		public void OneTimeTearDown()
		{
			ra2ModData?.Dispose();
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

		[TestCase(TestName = "Psychic Rules: Retail RA2 & YR mind control, visuals, overload, cursors, sensor, Dominator, and Chaos Drone parity")]
		public void Rules_PsychicMechanicsVisualsAndCursorsParity()
		{
			// 1. Base RA2 vs YR Mind Control weapons, cooldowns, overlays, and sounds
			foreach (var (rules, label) in new[] { (ra2Rules, "RA2"), (yrRules, "YR") })
			{
				var mcWeapon = rules.Weapons["mindcontrol"];
				Assert.That(mcWeapon.Projectile, Is.TypeOf<InstantHitInfo>(),
					$"{label} MindControl must use InstantHit (visual arc owned by WithMindControlArc).");

				var yuri = rules.Actors["yuri"];
				Assert.That(yuri.TraitInfo<GrantTimedConditionOnDeployInfo>().CooldownTicks, Is.EqualTo(150),
					$"{label} Yuri deploy PsiWave cooldown must match retail ROF=150.");
				Assert.That(yuri.TraitInfo<AttackFrontalInfo>().Cursor, Is.EqualTo("mindcontrol"),
					$"{label} Yuri must use mindcontrol cursor.");
				Assert.That(yuri.TraitInfo<WithMindControlArcInfo>().UsePlayerColor, Is.True,
					$"{label} Yuri mind control arc must use player color.");
				Assert.That(yuri.TraitInfo<MindControllerInfo>().CaptureAnimImage, Is.EqualTo("mindcontrol-anim"),
					$"{label} Yuri capture burst animation image.");
				Assert.That(yuri.TraitInfo<MindControllerInfo>().CaptureAnimSequence, Is.EqualTo("burst"),
					$"{label} Yuri capture burst animation sequence.");

				var yuripr = rules.Actors["yuripr"];
				Assert.That(yuripr.TraitInfo<GrantTimedConditionOnDeployInfo>().CooldownTicks, Is.EqualTo(75),
					$"{label} Yuri Prime deploy cooldown must be 75 ticks.");
				Assert.That(yuripr.TraitInfo<WithMindControlArcInfo>().Offset, Is.EqualTo(new WVec(0, 0, 1088)),
					$"{label} Yuri Prime arc origin offset.");

				var ptroop = rules.Actors["ptroop"];
				Assert.That(ptroop.TraitInfoOrDefault<MindControllableInfo>(), Is.Null,
					$"{label} Psi-Corps Trooper is immune to mind control.");
				Assert.That(ptroop.TraitInfoOrDefault<WithMindControlOverlayInfo>(), Is.Null,
					$"{label} Psi-Corps Trooper must not carry mind control overlay.");
				Assert.That(ptroop.TraitInfo<RevealsDisguiseInfo>().Range, Is.EqualTo(WDist.FromCells(8)),
					$"{label} Psi-Corps Trooper reveals spy disguises at 8c0.");
				Assert.That(ptroop.TraitInfo<AttackFrontalInfo>().Cursor, Is.EqualTo("mindcontrol"),
					$"{label} Psi-Corps Trooper uses mindcontrol cursor.");

				// Retail Dolphin is mind-controllable; Giant Squid is ImmuneToPsionics=yes
				Assert.That(rules.Actors["dlph"].TraitInfoOrDefault<MindControllableInfo>(), Is.Not.Null,
					$"{label} Dolphin must be mind-controllable.");
				Assert.That(rules.Actors["sqd"].TraitInfoOrDefault<MindControllableInfo>(), Is.Null,
					$"{label} Giant Squid must be immune to mind control.");

				// Base unit mind-control overlay
				var e1 = rules.Actors["e1"];
				var e1Overlay = e1.TraitInfoOrDefault<WithMindControlOverlayInfo>();
				Assert.That(e1Overlay, Is.Not.Null, $"{label} mind-controllable units must use WithMindControlOverlay.");
				Assert.That(e1Overlay.Image, Is.EqualTo("mindcontrol-anim"));
				Assert.That(e1Overlay.NormalSequence, Is.EqualTo("normal"));
				Assert.That(e1Overlay.PermanentSequence, Is.EqualTo("permanent"));

				// Psychic Sensor retail fields
				var sensor = rules.Actors["napsis"].TraitInfo<PsychicSensorInfo>();
				Assert.That(sensor.Range, Is.EqualTo(WDist.FromCells(15)));
				Assert.That(sensor.AlertSound, Is.EqualTo("bpsydet.wav"));
				Assert.That(sensor.DetectMovementOrders, Is.True);
				Assert.That(sensor.RenderConcentricRings, Is.True);
			}

			// Base RA2 must not reference YR-only gmindcle.wav; YR must include gmindcle.wav
			Assert.That(ra2Rules.Actors["e1"].TraitInfo<MindControllableInfo>().RevokeControlSounds, Is.Empty,
				"Base RA2 must not reference YR-only gmindcle.wav.");
			Assert.That(yrRules.Actors["e1"].TraitInfo<MindControllableInfo>().RevokeControlSounds, Does.Contain("gmindcle.wav"),
				"YR MindControllable must play gmindcle.wav on revoke.");

			// 2. YR Mastermind exact 4-tier overload + 5 brain-jar FLH offsets + overload pip
			var mind = yrRules.Actors["mind"];
			var mindMc = mind.TraitInfo<MindControllerInfo>();
			Assert.That(mindMc.OverloadCounts, Is.EqualTo(new[] { 3, 6, 10, 50 }));
			Assert.That(mindMc.OverloadDamages, Is.EqualTo(new[] { 0, 50, 100, 500 }));
			Assert.That(mindMc.OverloadIntervals, Is.EqualTo(new[] { 30, 60, 60, 60 }));
			Assert.That(mindMc.OverloadSound, Is.EqualTo("vmasdib.wav"));
			Assert.That(mindMc.OverloadSparkCount, Is.EqualTo(5));
			Assert.That(mind.TraitInfo<AttackFollowInfo>().Cursor, Is.EqualTo("mindcontrol"));
			var mindArc = mind.TraitInfo<WithMindControlArcInfo>();
			Assert.That(mindArc.UsePlayerColor, Is.True);
			Assert.That(mindArc.AlternateOffsets.Length, Is.EqualTo(5));
			var mindPips = mind.TraitInfo<WithMindControllerPipsDecorationInfo>();
			Assert.That(mindPips.ShowOverloadPip, Is.True);
			Assert.That(mindPips.OverloadSequence, Is.EqualTo("pip-red"));
			Assert.That(mindPips.OverloadFlashSequence, Is.EqualTo("pip-gray"));

			// 3. YR Psychic Tower (yapsyt)
			var tower = yrRules.Actors["yapsyt"];
			Assert.That(tower.TraitInfoOrDefault<MindControllableInfo>(), Is.Null);
			Assert.That(tower.TraitInfoOrDefault<WithMindControlOverlayInfo>(), Is.Null);
			Assert.That(tower.TraitInfo<MindControllerInfo>().Capacity, Is.EqualTo(3));
			Assert.That(tower.TraitInfo<MindControllerInfo>().DiscardOldest, Is.False);
			Assert.That(tower.TraitInfo<AttackOmniInfo>().Cursor, Is.EqualTo("mindcontrol"));
			Assert.That(tower.TraitInfo<WithMindControlArcInfo>().UsePlayerColor, Is.True);
			Assert.That(tower.TraitInfo<WithMindControlArcInfo>().Offset, Is.EqualTo(new WVec(0, 0, 2048)));
			var towerPips = tower.TraitInfo<WithMindControllerPipsDecorationInfo>();
			Assert.That(towerPips.RequiresSelection, Is.False, "Retail YAPSYT PipsDrawForAll=yes.");
			Assert.That(towerPips.ValidRelationships, Is.EqualTo(PlayerRelationship.Ally | PlayerRelationship.Neutral | PlayerRelationship.Enemy));

			// 4. YR Battle Fortress passenger arc uses player color
			Assert.That(yrRules.Actors["bfrt"].TraitInfo<WithMindControlArcInfo>().UsePlayerColor, Is.True);

			// 5. YR Building MindControl & Immunities
			foreach (var bld in new[] { "gapowr", "napowr", "yapowr" })
			{
				var info = yrRules.Actors[bld];
				var mc = info.TraitInfo<MindControllableInfo>();
				Assert.That(mc.PermanentCondition, Is.EqualTo("permanently-controlled"));
				Assert.That(mc.PauseOnCondition?.ToString(), Does.Contain("build-incomplete"));
				Assert.That(info.TraitInfoOrDefault<WithMindControlOverlayInfo>(), Is.Not.Null, $"{bld} must show mind-control ring overlay.");
			}

			var immuneBuildings = new[]
			{
				"gaweat", "gacsph", "gaorep", "gaspysat", "nairon", "namisl", "naclon",
				"naindp", "nabnkr", "yarefn", "yagntc", "yappet", "yapsyt"
			};
			foreach (var immuneBld in immuneBuildings)
			{
				var info = yrRules.Actors[immuneBld];
				Assert.That(info.TraitInfoOrDefault<MindControllableInfo>(), Is.Null, $"{immuneBld} must be immune to mind control.");
				Assert.That(info.TraitInfoOrDefault<WithMindControlOverlayInfo>(), Is.Null, $"{immuneBld} must not have mind control overlay.");
			}

			// 6. Psychic Dominator & Psychic Reveal rules, visuals, cursors, and audio
			var yappet = yrRules.Actors["yappet"];
			var pdom = yappet.TraitInfo<PsychicDominatorPowerInfo>();
			Assert.That(pdom.Cursor, Is.EqualTo("psychic-dominator"));
			Assert.That(pdom.ImpactDelay, Is.EqualTo(25));
			Assert.That(pdom.DefermentEffectOffset, Is.EqualTo(new WVec(0, 0, 750)));
			Assert.That(pdom.ShockwaveRingRadius, Is.EqualTo(WDist.FromCells(7)));
			var pdomOverlay = yappet.TraitInfo<WithSuperweaponChargeOverlayInfo>();
			Assert.That(pdomOverlay.ReadyLoopSounds, Is.EqualTo(new[] { "spsylo1a.wav", "spsylo2a.wav", "spsylo2b.wav", "spsylo2c.wav", "spsylo3a.wav" }));

			var pdomBlast = yrRules.Weapons["psychicdominatorblast"];
			var pdomDam = pdomBlast.Warheads.OfType<SpreadDamageWarhead>().Single();
			Assert.That(pdomDam.DamagePerOccupiedCell, Is.True);
			Assert.That(pdomBlast.Warheads.OfType<CreateEffectWarhead>().Any(), Is.False,
				"PsychicDominatorBlast must not play non-retail large_explosion / gexp14a.wav.");

			var napsisYr = yrRules.Actors["napsis"];
			Assert.That(napsisYr.TraitInfo<SpawnActorPowerInfo>().Cursor, Is.EqualTo("psychic-reveal"));
			Assert.That(napsisYr.TraitInfo<PsychicSensorInfo>().PauseOnCondition?.ToString(), Does.Contain("disk-disabled"));

			// Verify retail YR mouse.sha cursors are loaded in mod manifest
			Assert.That(yrModData.Manifest.Cursors, Does.Contain("yr|cursors.yaml"));

			// 7. SuperPsiWave retail warhead verses & AffectsAllies=no
			var superPsi = yrRules.Weapons["superpsiwave"].Warheads.OfType<SpreadDamageWarhead>().Single();
			Assert.That(superPsi.ValidRelationships, Is.EqualTo(PlayerRelationship.Enemy | PlayerRelationship.Neutral));
			Assert.That(superPsi.Versus["None"], Is.EqualTo(100));
			Assert.That(superPsi.Versus["Heavy"], Is.EqualTo(50));
			Assert.That(superPsi.Versus["Wood"], Is.EqualTo(0));

			// 8. Chaos Drone & Berserk retail rules
			var caos = yrRules.Actors["caos"];
			Assert.That(caos.TraitInfos<TargetableInfo>().Any(t => t.TargetTypes.Contains("BerserkFriendly")), Is.True,
				"Chaos Drone must carry BerserkFriendly so berserk units ignore it.");
			var caosDeploy = caos.TraitInfo<GrantTimedConditionOnDeployInfo>();
			Assert.That(caosDeploy.DeployedTicks, Is.EqualTo(15));
			Assert.That(caosDeploy.CooldownTicks, Is.EqualTo(30));
			Assert.That(caosDeploy.StartsFullyCharged, Is.True);

			var chaosWeapon = yrRules.Weapons["chaosattack"];
			var berserkWh = chaosWeapon.Warheads.OfType<InflictBerserkWarhead>().Single();
			Assert.That(berserkWh.Duration, Is.EqualTo(600));
			Assert.That(berserkWh.AffectsAllies, Is.False);
			Assert.That(berserkWh.Versus["None"], Is.EqualTo(100));
			Assert.That(berserkWh.Versus["Heavy"], Is.EqualTo(50));
			Assert.That(berserkWh.Versus["Wood"], Is.EqualTo(0));
			var chaosEff = chaosWeapon.Warheads.OfType<CreateEffectWarhead>().Single();
			Assert.That(chaosEff.Explosions, Does.Contain("cdgas"));

			Assert.That(yrRules.Actors["dest"].TraitInfoOrDefault<BerserkableInfo>(), Is.Not.Null, "Ships can be berserked.");
			Assert.That(yrRules.Actors["dlph"].TraitInfoOrDefault<BerserkableInfo>(), Is.Not.Null, "Dolphin can be berserked.");
			Assert.That(yrRules.Actors["sqd"].TraitInfoOrDefault<BerserkableInfo>(), Is.Null, "Giant Squid is immune to berserk.");
		}

		[TestCase(TestName = "Psychic Sim: Cannot steal mind-controlled targets, selling immunity, Dolphin MC, and Psychic Tower capacity/power")]
		public void Sim_MindControlRetailEdgeCases()
		{
			using var sim = new PsychicParitySim(yrModData, yrMapTemplateDir);

			var yuri1 = sim.Spawn("yuri", sim.Yuri, sim.Cell(4, 5));
			var yuri2 = sim.Spawn("yuri", sim.Soviets, sim.Cell(8, 5));
			var victim = sim.Spawn("mtnk", sim.Allies, sim.Cell(6, 5));

			var mc1 = yuri1.Trait<MindController>();
			var mc2 = yuri2.Trait<MindController>();
			var arm1 = yuri1.TraitsImplementing<Armament>().First();
			var arm2 = yuri2.TraitsImplementing<Armament>().First();

			// Yuri 1 captures Allied tank
			((INotifyAttack)mc1).Attacking(yuri1, Target.FromActor(victim), arm1, null);
			sim.Tick(2);
			Assert.That(victim.Owner, Is.EqualTo(sim.Yuri), "First controller must capture enemy tank.");
			Assert.That(victim.Trait<MindControllable>().IsMindControlled, Is.True);

			// Retail CaptureManagerClass::CanCapture: another controller CANNOT steal an already mind-controlled unit
			((INotifyAttack)mc2).Attacking(yuri2, Target.FromActor(victim), arm2, null);
			sim.Tick(2);
			Assert.That(victim.Owner, Is.EqualTo(sim.Yuri), "Already mind-controlled unit must stay under original controller.");
			Assert.That(mc2.SlaveCount, Is.EqualTo(0), "Second controller must not steal an already mind-controlled unit.");

			// Dolphin can be mind-controlled; Giant Squid cannot
			var dolphin = sim.Spawn("dlph", sim.Allies, sim.Cell(14, 5));
			var squid = sim.Spawn("sqd", sim.Soviets, sim.Cell(15, 5));
			((INotifyAttack)mc2).Attacking(yuri2, Target.FromActor(dolphin), arm2, null);
			sim.Tick(2);
			Assert.That(dolphin.Owner, Is.EqualTo(sim.Soviets), "Dolphin must be mind-controllable.");
			((INotifyAttack)mc1).Attacking(yuri1, Target.FromActor(squid), arm1, null);
			sim.Tick(2);
			Assert.That(squid.Owner, Is.EqualTo(sim.Soviets), "Giant Squid must be immune to mind control.");

			// Yuri Prime building capture & selling immunity
			var yuriPrime = sim.Spawn("yuripr", sim.Yuri, sim.Cell(4, 14));
			var ypMc = yuriPrime.Trait<MindController>();
			var ypArm = yuriPrime.TraitsImplementing<Armament>().First(a => a.Info.Name == "primary");
			var enemyPower = sim.Spawn("gapowr", sim.Allies, sim.Cell(6, 14));
			sim.Tick(2);

			// Simulate selling in progress: capture attempt must be rejected
			var powerMc = enemyPower.Trait<MindControllable>();
			((INotifySold)powerMc).Selling(enemyPower);
			Assert.That(powerMc.IsSelling, Is.True);
			((INotifyAttack)ypMc).Attacking(yuriPrime, Target.FromActor(enemyPower), ypArm, null);
			sim.Tick(2);
			Assert.That(enemyPower.Owner, Is.EqualTo(sim.Allies), "Buildings being sold must reject mind control.");

			// Fresh non-selling building IS captured by Yuri Prime, and Sold revokes control
			var enemyPower2 = sim.Spawn("gapowr", sim.Allies, sim.Cell(6, 18));
			sim.Tick(2);
			((INotifyAttack)ypMc).Attacking(yuriPrime, Target.FromActor(enemyPower2), ypArm, null);
			sim.Tick(2);
			Assert.That(enemyPower2.Owner, Is.EqualTo(sim.Yuri), "Yuri Prime must capture completed enemy building.");
			Assert.That(ypMc.SlaveCount, Is.EqualTo(1));

			// Killing Yuri Prime must return the captured Power Plant to Allies
			yuriPrime.Kill(yuriPrime);
			sim.Tick(2);
			Assert.That(enemyPower2.Owner, Is.EqualTo(sim.Allies), "Killing Yuri Prime must restore building ownership.");

			// Psychic Tower 3-slot cap (DiscardOldest=false) & low-power release
			var yuriPower = sim.Spawn("yapowr", sim.Yuri, sim.Cell(20, 20));
			var tower = sim.Spawn("yapsyt", sim.Yuri, sim.Cell(23, 20));
			var towerMc = tower.Trait<MindController>();
			var towerArm = tower.TraitsImplementing<Armament>().First();
			sim.Tick(3);

			var tanks = new[]
			{
				sim.Spawn("mtnk", sim.Allies, sim.Cell(25, 18)),
				sim.Spawn("mtnk", sim.Allies, sim.Cell(25, 19)),
				sim.Spawn("mtnk", sim.Allies, sim.Cell(25, 20)),
				sim.Spawn("mtnk", sim.Allies, sim.Cell(25, 21))
			};

			foreach (var t in tanks)
			{
				((INotifyAttack)towerMc).Attacking(tower, Target.FromActor(t), towerArm, null);
				sim.Tick(1);
			}

			Assert.That(towerMc.SlaveCount, Is.EqualTo(3), "Psychic Tower must cap at 3 slaves.");
			Assert.That(tanks[0].Owner, Is.EqualTo(sim.Yuri));
			Assert.That(tanks[1].Owner, Is.EqualTo(sim.Yuri));
			Assert.That(tanks[2].Owner, Is.EqualTo(sim.Yuri));
			Assert.That(tanks[3].Owner, Is.EqualTo(sim.Allies), "Psychic Tower must not discard oldest to capture a 4th slave.");

			// Destroying power drops tower into low power and releases all 3 slaves
			yuriPower.Kill(yuriPower);
			sim.Tick(5);
			Assert.That(towerMc.SlaveCount, Is.EqualTo(0), "Low power must force Psychic Tower to release all slaves.");
			Assert.That(tanks.All(t => t.Owner == sim.Allies), Is.True);
		}

		[TestCase(TestName = "Psychic Sim: Mastermind retail 4-tier overload damage, 30/60 timing, pip flash, and safe release")]
		public void Sim_MastermindFourTierOverload()
		{
			using var sim = new PsychicParitySim(yrModData, yrMapTemplateDir);

			var mastermind = sim.Spawn("mind", sim.Yuri, sim.Cell(5, 10));
			mastermind.Trait<AutoTarget>().SetStance(mastermind, UnitStance.HoldFire);
			var mc = mastermind.Trait<MindController>();
			var arm = mastermind.TraitsImplementing<Armament>().First();
			var health = mastermind.Trait<Health>();

			var slaves = Enumerable.Range(0, 7)
				.Select(i =>
				{
					var s = sim.Spawn("mtnk", sim.Allies, sim.Cell(8 + i % 3, 8 + i / 3));
					s.Trait<AutoTarget>().SetStance(s, UnitStance.HoldFire);
					return s;
				})
				.ToArray();

			// Capture 3 units: safe capacity, no overload damage
			for (var i = 0; i < 3; i++)
			{
				((INotifyAttack)mc).Attacking(mastermind, Target.FromActor(slaves[i]), arm, null);
				sim.Tick(1);
			}

			Assert.That(mc.SlaveCount, Is.EqualTo(3));
			Assert.That(mc.IsOverloaded, Is.False);
			var initialHp = health.HP;
			sim.Tick(100);
			Assert.That(health.HP, Is.EqualTo(initialHp), "Mastermind with 3 slaves must never take overload damage.");

			// Capture 4th unit (tier 1: 4..6 slaves -> initial 30-tick delay, then 50 dmg every 60 ticks)
			((INotifyAttack)mc).Attacking(mastermind, Target.FromActor(slaves[3]), arm, null);
			Assert.That(mc.IsOverloaded, Is.True);

			// Tick 29: still before initial 30-tick pulse
			sim.Tick(29);
			Assert.That(health.HP, Is.EqualTo(initialHp), "First overload pulse must wait for initial 30-tick delay.");

			// Tick 30: first 50-damage pulse fires and flashes overload pip for 10 ticks
			sim.Tick(1);
			Assert.That(health.HP, Is.EqualTo(initialHp - 50), "Tier 1 overload (4 slaves) must inflict 50 damage.");
			Assert.That(mc.IsOverloadPipFlashing, Is.True, "Overload pulse must trigger 10-tick overload pip flash.");

			sim.Tick(11);
			Assert.That(mc.IsOverloadPipFlashing, Is.False, "Overload pip flash must clear after 10 ticks.");

			// Capture 3 more slaves -> 7 slaves (tier 2: 7..10 -> 100 damage on next pulse)
			for (var i = 4; i < 7; i++)
				((INotifyAttack)mc).Attacking(mastermind, Target.FromActor(slaves[i]), arm, null);

			Assert.That(mc.SlaveCount, Is.EqualTo(7));
			var hpBeforeTier2 = health.HP;
			sim.Tick(50);
			Assert.That(health.HP, Is.EqualTo(hpBeforeTier2 - 100), "Tier 2 overload (7 slaves) must inflict 100 damage.");

			// Kill 4 slaves to return to safe capacity (3): overload stops
			for (var i = 3; i < 7; i++)
				slaves[i].Kill(slaves[i]);

			sim.Tick(2);
			Assert.That(mc.SlaveCount, Is.EqualTo(3));
			Assert.That(mc.IsOverloaded, Is.False);
			var hpAfterRelease = health.HP;
			sim.Tick(70);
			Assert.That(health.HP, Is.GreaterThanOrEqualTo(hpAfterRelease), "Overload must stop once back at <= 3 slaves.");
		}

		[TestCase(TestName = "Psychic Sim: Psychic Dominator 25-tick impact, permanent capture, MC override, re-control immunity, and survival")]
		public void Sim_PsychicDominatorRetailBehavior()
		{
			using var sim = new PsychicParitySim(yrModData, yrMapTemplateDir);

			var dominator = sim.Spawn("yappet", sim.Yuri, sim.Cell(3, 3));
			var sovietYuri = sim.Spawn("yuri", sim.Soviets, sim.Cell(20, 12));
			var alliedTank = sim.Spawn("htnk", sim.Allies, sim.Cell(22, 12));
			var alliedBldg = sim.Spawn("gapowr", sim.Allies, sim.Cell(24, 14));

			// Soviet Yuri temporarily mind-controls the Allied tank first
			var sovMc = sovietYuri.Trait<MindController>();
			((INotifyAttack)sovMc).Attacking(sovietYuri, Target.FromActor(alliedTank), sovietYuri.TraitsImplementing<Armament>().First(), null);
			sim.Tick(2);
			Assert.That(alliedTank.Owner, Is.EqualTo(sim.Soviets));
			Assert.That(sovMc.SlaveCount, Is.EqualTo(1));

			var bldgHpBefore = alliedBldg.Trait<Health>().HP;

			// Fire Psychic Dominator on the tank's cell (22, 12)
			var domOrder = new Order("PsychicDominator", dominator, Target.FromCell(sim.World, sim.Cell(22, 12)), false);
			dominator.Trait<PsychicDominatorPower>().Activate(dominator, domOrder, null);

			// Tick 20: before retail 25-tick impact delay
			sim.Tick(20);
			Assert.That(alliedTank.Owner, Is.EqualTo(sim.Soviets), "Psychic Dominator must not impact before 25-tick delay.");

			// Tick +10 (total 30): impact has fired at tick 25
			sim.Tick(10);
			Assert.That(alliedTank.IsDead, Is.False, "Captured unit in Dominator core must survive blast.");
			Assert.That(alliedTank.Owner, Is.EqualTo(sim.Yuri), "Psychic Dominator must permanently capture unit, overriding temporary MC.");
			Assert.That(sovMc.SlaveCount, Is.EqualTo(0), "Overridden temporary mind controller must be cleanly unlinked.");

			var tankMc = alliedTank.Trait<MindControllable>();
			Assert.That(tankMc.IsPermanentlyDominated, Is.True);
			Assert.That(tankMc.IsMindControlled, Is.True);
			Assert.That(alliedBldg.IsDead || alliedBldg.Trait<Health>().HP < bldgHpBefore, Is.True,
				"Psychic Dominator blast must damage enemy buildings within 7-cell radius.");

			// Another mind controller CANNOT re-capture a permanently dominated unit
			((INotifyAttack)sovMc).Attacking(sovietYuri, Target.FromActor(alliedTank), sovietYuri.TraitsImplementing<Armament>().First(), null);
			sim.Tick(2);
			Assert.That(alliedTank.Owner, Is.EqualTo(sim.Yuri), "Permanently dominated unit cannot be mind-controlled again.");
			Assert.That(sovMc.SlaveCount, Is.EqualTo(0));

			// Destroying the Psychic Dominator building does NOT revoke permanent control
			dominator.Kill(dominator);
			sim.Tick(5);
			Assert.That(alliedTank.Owner, Is.EqualTo(sim.Yuri), "Permanent domination must persist after Psychic Dominator destruction.");
		}

		[TestCase(TestName = "Psychic Sim: Psychic Sensor detects both hostile attacks and movement orders inside 15c0 and pauses on low power")]
		public void Sim_PsychicSensorAttackAndMovementPrecognition()
		{
			using var sim = new PsychicParitySim(yrModData, yrMapTemplateDir);

			var power = sim.Spawn("yapowr", sim.Yuri, sim.Cell(3, 3));
			var sensorActor = sim.Spawn("napsis", sim.Yuri, sim.Cell(10, 10));
			var sensor = sensorActor.Trait<PsychicSensor>();
			var yuriVictim = sim.Spawn("ltnk", sim.Yuri, sim.Cell(10, 14));
			var enemyAttacker = sim.Spawn("mtnk", sim.Allies, sim.Cell(24, 14));
			var enemyMover = sim.Spawn("mtnk", sim.Allies, sim.Cell(24, 10));
			sim.Tick(3);

			// 1. Movement order into sensor's 15-cell radius is detected
			enemyMover.QueueActivity(false, new Move(enemyMover, sim.Cell(11, 10)));
			sim.Tick(8);
			var threatsField = typeof(PsychicSensor).GetField("threats", BindingFlags.Instance | BindingFlags.NonPublic);
			Assert.That(threatsField, Is.Not.Null);
			var threatsList = (System.Collections.ICollection)threatsField.GetValue(sensor);
			Assert.That(threatsList.Count, Is.GreaterThanOrEqualTo(1),
				"Psychic Sensor must detect enemy movement orders targeting within 15c0.");

			// 2. Attack order targeting Yuri unit inside sensor radius is also detected
			enemyAttacker.Trait<AttackBase>().AttackTarget(Target.FromActor(yuriVictim), AttackSource.Default, false, false);
			sim.Tick(8);
			threatsList = (System.Collections.ICollection)threatsField.GetValue(sensor);
			Assert.That(threatsList.Count, Is.GreaterThanOrEqualTo(2),
				"Psychic Sensor must detect both enemy attack and movement orders simultaneously.");

			// 3. Low power pauses Psychic Sensor and clears threats
			power.Kill(power);
			sim.Tick(6);
			threatsList = (System.Collections.ICollection)threatsField.GetValue(sensor);
			Assert.That(threatsList.Count, Is.EqualTo(0), "Low power must pause Psychic Sensor and clear detected threats.");
		}

		[TestCase(TestName = "Psychic Sim: Chaos Drone armor-scaled berserk (600t inf / 300t veh), ally immunity, and BerserkFriendly exclusion")]
		public void Sim_ChaosDroneArmorScaledBerserkAndImmunities()
		{
			using var sim = new PsychicParitySim(yrModData, yrMapTemplateDir);

			var chaos = sim.Spawn("caos", sim.Yuri, sim.Cell(8, 8));
			var allyInf = sim.Spawn("init", sim.Yuri, sim.Cell(9, 8));
			var enemyInf = sim.Spawn("e1", sim.Allies, sim.Cell(10, 8));
			var enemyTank = sim.Spawn("mtnk", sim.Allies, sim.Cell(8, 10));
			var otherTarget = sim.Spawn("e1", sim.Allies, sim.Cell(10, 10));
			sim.Tick(2);

			// Detonate ChaosAttack directly at the Chaos Drone's position
			var chaosWeapon = sim.World.Map.Rules.Weapons["chaosattack"];
			chaosWeapon.Impact(Target.FromPos(chaos.CenterPosition), chaos);
			sim.Tick(1);

			// 1. Ally immunity (retail AffectsAllies=no / IsAlliedWith check)
			Assert.That(allyInf.Trait<Berserkable>().IsBerserk, Is.False,
				"Chaos Drone gas must NOT berserk allied units.");

			// 2. Armor-scaled duration: Infantry (100% verse) = 600 ticks, Tank (50% verse) = 300 ticks
			var infBerserk = enemyInf.Trait<Berserkable>();
			var tankBerserk = enemyTank.Trait<Berserkable>();
			Assert.That(infBerserk.IsBerserk, Is.True);
			Assert.That(tankBerserk.IsBerserk, Is.True);
			Assert.That(infBerserk.RemainingTicks, Is.InRange(590, 600),
				"Infantry (100% verse) must receive full 600-tick berserk duration.");
			Assert.That(tankBerserk.RemainingTicks, Is.InRange(290, 300),
				"Armored vehicle (50% verse) must receive half (300-tick) berserk duration.");

			// 3. Berserk units ignore Chaos Drone (BerserkFriendly) and attack nearby valid units instead
			var chaosHpBefore = chaos.Trait<Health>().HP;
			var otherHpBefore = otherTarget.Trait<Health>().HP;
			sim.Tick(45);
			Assert.That(chaos.Trait<Health>().HP, Is.EqualTo(chaosHpBefore),
				"Berserk units must ignore Chaos Drone (BerserkFriendly=yes).");
			Assert.That(otherTarget.IsDead || otherTarget.Trait<Health>().HP < otherHpBefore
				|| enemyInf.IsDead || enemyInf.Trait<Health>().HP < enemyInf.Trait<Health>().MaxHP,
				Is.True,
				"Berserk units must attack other nearby units (including their former allies).");
		}

		static string FindEngineDirectory()
		{
			var candidates = new[]
			{
				TestContext.CurrentContext.TestDirectory,
				Directory.GetCurrentDirectory(),
				AppContext.BaseDirectory
			};

			foreach (var start in candidates.Where(c => !string.IsNullOrEmpty(c)))
			{
				var dir = new DirectoryInfo(start);
				while (dir != null)
				{
					if (Directory.Exists(Path.Combine(dir.FullName, "mods", "ra2"))
						&& Directory.Exists(Path.Combine(dir.FullName, "mods", "yr")))
						return dir.FullName;

					dir = dir.Parent;
				}
			}

			return null;
		}

		sealed class PsychicParitySim : IDisposable
		{
			const string HeadlessPlayersYaml = @"
PlayerReference@Neutral:
	Name: Neutral
	OwnsWorld: True
	NonCombatant: True
	Faction: Random
PlayerReference@Creeps:
	Name: Creeps
	NonCombatant: True
	Faction: Random
	Enemies: Multi0, Multi1, Multi2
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
				var mapDir = Path.Combine(Path.GetTempPath(), "nura2-psychic-map-" + Guid.NewGuid().ToString("N"));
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
						map.Tiles[mpos] = u is >= 13 and <= 17 && v is >= 2 and <= 10 ? waterTile : clearTile;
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
					"gapowr", "yapowr", "napsis", "yapsyt", "yappet",
					"e1", "init", "yuri", "yuripr", "mtnk", "htnk", "ltnk", "mind", "caos", "dlph", "sqd"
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

				var removedByActor = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
				var orderedActors = modData.DefaultRules.Actors
					.Where(kv => headlessActorSet.Contains(kv.Key))
					.OrderBy(kv => kv.Key == "yuripr" ? 1 : 0);

				foreach (var (actorName, actorInfo) in orderedActors)
				{
					var yamlActorKey = actorName switch
					{
						"world" => "World",
						"player" => "Player",
						_ => actorName
					};

					var removals = new List<MiniYamlNode>();
					var seenKeys = new HashSet<string>();
					removedByActor[actorName] = seenKeys;
					var parentRemoved = actorName == "yuripr" && removedByActor.TryGetValue("yuri", out var yr) ? yr : null;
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
						if (parentRemoved != null && parentRemoved.Contains(key)
							&& typeName is not ("RenderSprites" or "WithMindControlArc"))
							continue;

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
						or "IsometricSelectionDecorations"
						or "QuantizeFacingsFromSequence" or "CustomSelectionSize"
						or "TimedConditionBar" or "SupportPowerChargeBar"
						or "SinksOnDeath" or "AmbientSound"
						or "ThrowsShrapnel" or "SpawnActorOnDeath" or "Debris"
						or "RA2BuildingDestroySmudge" or "ShakeOnDeath"
						or "SpawnSurvivors" or "SpawnActorsOnSell";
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

			public PsychicParitySim(ModData modData, string mapTemplateDir)
			{
				var reloaded = new Map(modData, new Folder(mapTemplateDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Psychic parity test map custom rules failed to load: {reloaded.InvalidCustomRulesException}");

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
				return actor;
			}

			public void Tick(int count)
			{
				for (var i = 0; i < count; i++)
					World.Tick();
			}

			public void Dispose()
			{
				World.Dispose();
				orderManager.Dispose();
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
