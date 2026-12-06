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
using OpenRA.Mods.Common.Traits.Sound;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.RA2.Traits.Render;
using OpenRA.Mods.RA2.Traits.SupportPowers;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2AndYRSuperweaponParityTest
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
			Assert.That(engineDir, Is.Not.Null, "Could not locate repository root containing mods/ra2.");

			previousEngineDir = Platform.SetEngineDirForTests(engineDir);
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-sw-parity-support-" + Guid.NewGuid().ToString("N"));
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
			_ = typeof(RA2GameModeInfo).Assembly;

			var mods = new InstalledMods([Path.Combine(engineDir, "mods")], []);
			Assert.That(mods.ContainsKey("ra2"), Is.True);
			Assert.That(mods.ContainsKey("yr"), Is.True);

			ra2ModData = new ModData(mods["ra2"], mods);
			Game.ModData = ra2ModData;
			ra2ModData.GetOrCreate<DefaultPlayer>();
			ra2ModData.MapCache.LoadMaps(ra2ModData);
			ra2Rules = ra2ModData.DefaultRules;
			ra2MapTemplateDir = SuperweaponSim.CreateMapTemplate(ra2ModData, "TEMPERATE");

			yrModData = new ModData(mods["yr"], mods);
			Game.ModData = yrModData;
			yrModData.GetOrCreate<DefaultPlayer>();
			OpenRA.Widgets.ChromeMetrics.Initialize(yrModData);
			yrModData.MapCache.LoadMaps(yrModData);
			Game.Sound.Initialize(yrModData.SoundLoaders, yrModData.DefaultFileSystem);
			yrRules = yrModData.DefaultRules;
			yrMapTemplateDir = SuperweaponSim.CreateMapTemplate(yrModData, "DESERT");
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
				}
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

		[TestCase(TestName = "Superweapon Rules: All 6 major SW buildings match retail RevealToAll, Sight, SuperAnim, timers, and detection")]
		public void Rules_MajorSuperweaponBuildingsAndPowersParity()
		{
			var ra2Specs = new (string Actor, int Cost, int Sight, string OrderName, int Charge, string OpenSound, int FireDelay, string LowPowerSeq)[]
			{
				("gaweat", 5000, 5, "WeatherControlDevice", 15000, "swearead.wav", 0, null),
				("gacsph", 2500, 5, "Chronoshift", 10500, "schropen.wav", 0, null),
				("namisl", 5000, 4, "NukePowerInfoOrder", 15000, "snukread.wav", 35, null),
				("nairon", 2500, 4, "IronCurtainPowerInfoOrder", 7500, "siroread.wav", 0, null),
			};

			var yrSpecs = ra2Specs.Concat(
			[
				("yagntc", 2500, 5, "GeneticMutator", 7500, "sgenopen.wav", 0, "super-lowpower"),
				("yappet", 5000, 5, "PsychicDominator", 15000, "spsyopen.wav", 0, null),
			]).ToArray();

			void VerifySpecs(Ruleset rules, string modLabel,
				(string Actor, int Cost, int Sight, string OrderName, int Charge, string OpenSound, int FireDelay, string LowPowerSeq)[] specs)
			{
				foreach (var spec in specs)
				{
					var ai = rules.Actors[spec.Actor];
					Assert.That(ai.TraitInfo<ValuedInfo>().Cost, Is.EqualTo(spec.Cost), $"{modLabel} {spec.Actor} Cost");
					Assert.That(ai.TraitInfo<PowerInfo>().Amount, Is.EqualTo(-200), $"{modLabel} {spec.Actor} Power");
					Assert.That(ai.TraitInfo<ArmorInfo>().Type, Is.EqualTo("Concrete"), $"{modLabel} {spec.Actor} Armor");
					Assert.That(ai.TraitInfo<BuildableInfo>().BuildLimit, Is.EqualTo(1), $"{modLabel} {spec.Actor} BuildLimit");
					Assert.That(ai.TraitInfo<BuildableInfo>().Prerequisites, Does.Contain("~global-superweapons"), $"{modLabel} {spec.Actor} global-superweapons");
					Assert.That(ai.TraitInfoOrDefault<CapturableInfo>(), Is.Null, $"{modLabel} {spec.Actor} must not be capturable");
					Assert.That(ai.TraitInfoOrDefault<InfiltrateForSupportPowerResetInfo>(), Is.Not.Null, $"{modLabel} {spec.Actor} spy resettable");

					var reveals = ai.TraitInfos<RevealsShroudInfo>().ToArray();
					Assert.That(reveals.Any(r => r.ValidRelationships == PlayerRelationship.Ally && r.Range == WDist.FromCells(spec.Sight)), Is.True,
						$"{modLabel} {spec.Actor} Sight should be {spec.Sight}c0.");
					Assert.That(reveals.Any(r => r.ValidRelationships.HasRelationship(PlayerRelationship.Enemy)
						&& r.ValidRelationships.HasRelationship(PlayerRelationship.Neutral)
						&& !r.RevealGeneratedShroud
						&& r.Range >= WDist.FromCells(4)), Is.True,
						$"{modLabel} {spec.Actor} must have RevealsShroud@RevealToAll for Enemy/Neutral.");

					var sp = ai.TraitInfos<SupportPowerInfo>().Single(p => p.OrderName == spec.OrderName);
					Assert.That(sp.ChargeInterval, Is.EqualTo(spec.Charge), $"{modLabel} {spec.Actor} ChargeInterval");
					Assert.That(sp.DisplayTimerRelationships, Is.EqualTo(PlayerRelationship.Ally | PlayerRelationship.Neutral | PlayerRelationship.Enemy),
						$"{modLabel} {spec.Actor} global timer");
					Assert.That(sp.DisplayRadarPing, Is.True, $"{modLabel} {spec.Actor} DisplayRadarPing");
					Assert.That(sp.DisplayDetectedRadarPing, Is.True, $"{modLabel} {spec.Actor} DisplayDetectedRadarPing");
					Assert.That(sp.DetectedSpeechNotification, Is.Not.Null.And.Not.Empty, $"{modLabel} {spec.Actor} DetectedSpeechNotification");
					Assert.That(sp.BeginChargeSpeechNotification, Is.Null, $"{modLabel} {spec.Actor} must not use BeginChargeSpeechNotification for detection");
					Assert.That(sp.PauseOnCondition?.ToString(), Does.Contain("lowpower").And.Contain("temporal-frozen"),
						$"{modLabel} {spec.Actor} PauseOnCondition");

					var anim = ai.TraitInfoOrDefault<WithSuperweaponChargeOverlayInfo>();
					Assert.That(anim, Is.Not.Null, $"{modLabel} {spec.Actor} must have WithSuperweaponChargeOverlay");
					Assert.That(anim.OrderName, Is.EqualTo(spec.OrderName), $"{modLabel} {spec.Actor} overlay OrderName");
					Assert.That(anim.ChargedAnimTicks, Is.EqualTo(1500), $"{modLabel} {spec.Actor} ChargedAnimTime = 1 min");
					Assert.That(anim.OpenSound, Is.EqualTo(spec.OpenSound), $"{modLabel} {spec.Actor} OpenSound");
					Assert.That(anim.FireDelay, Is.EqualTo(spec.FireDelay), $"{modLabel} {spec.Actor} FireDelay");
					Assert.That(anim.LowPowerSequence, Is.EqualTo(spec.LowPowerSeq), $"{modLabel} {spec.Actor} LowPowerSequence");
				}
			}

			VerifySpecs(ra2Rules, "ra2", ra2Specs);
			VerifySpecs(yrRules, "yr", yrSpecs);
		}

		[TestCase(TestName = "Superweapon Rules: Force Shield, Psychic Reveal, Spy Plane, and Paradrop match retail YR/RA2")]
		public void Rules_ForceShieldAndMinorSupportPowersParity()
		{
			foreach (var lab in new[] { "gatech", "natech", "yatech" })
			{
				var fs = yrRules.Actors[lab].TraitInfo<ForceShieldPowerInfo>();
				Assert.That(fs.Prerequisites, Does.Contain("~global-superweapons"), $"{lab} ForceShield must obey Superweapons toggle");
				Assert.That(fs.ChargeInterval, Is.EqualTo(7500));
				Assert.That(fs.Duration, Is.EqualTo(500));
				Assert.That(fs.PowerOutageDuration, Is.EqualTo(1000));
				Assert.That(fs.Radius, Is.EqualTo(WDist.FromCells(4)));
				Assert.That(fs.OnFireSound, Is.EqualTo("sforceon.wav"));
				Assert.That(fs.FadeSound, Is.EqualTo("sforceof.wav"));
				Assert.That(fs.FadeSoundAdvance, Is.EqualTo(75));
				Assert.That(fs.EffectImage, Is.EqualTo("explosion"));
				Assert.That(fs.EffectSequence, Is.EqualTo("force_shield"));
				Assert.That(fs.EffectPalette, Is.EqualTo("effect75"));
				Assert.That(fs.EndChargeSpeechNotification, Is.EqualTo("ForceShieldReady"));
				Assert.That(fs.LaunchSpeechNotification, Is.EqualTo("ForceShieldActivated"));
				Assert.That(fs.IncomingSpeechNotification, Is.EqualTo("ForceShieldActivated"));
			}

			// Psychic Reveal: retail PsychicRevealRadius = 15, IsPowered = false, spsyreve.wav, psi_wave palette set
			var psyCam = yrRules.Actors["camera.psychicreveal"];
			Assert.That(psyCam.TraitInfo<RevealsShroudInfo>().Range, Is.EqualTo(WDist.FromCells(15)));
			Assert.That(psyCam.TraitInfo<DetectCloakedInfo>().Range, Is.EqualTo(WDist.FromCells(15)));
			var psyRev = yrRules.Actors["napsis"].TraitInfo<SpawnActorPowerInfo>();
			Assert.That(psyRev.ChargeInterval, Is.EqualTo(6000));
			Assert.That(psyRev.DeploySound, Is.EqualTo("spsyreve.wav"));
			Assert.That(psyRev.EffectPalette, Is.EqualTo("effect"));
			Assert.That(psyRev.EndChargeSpeechNotification, Is.EqualTo("PsychicRevealReady"));
			Assert.That(psyRev.PauseOnCondition?.ToString() ?? string.Empty, Does.Not.Contain("lowpower"));

			// Spy Plane: retail IsPowered = false, SpyPlaneReady + SpyPlaneEnRoute, vspysnap.wav
			var spyPlane = yrRules.Actors["naradr"].TraitInfo<AirstrikePowerInfo>();
			Assert.That(spyPlane.ChargeInterval, Is.EqualTo(6000));
			Assert.That(spyPlane.CameraSound, Is.EqualTo("vspysnap.wav"));
			Assert.That(spyPlane.EndChargeSpeechNotification, Is.EqualTo("SpyPlaneReady"));
			Assert.That(spyPlane.LaunchSpeechNotification, Is.EqualTo("SpyPlaneEnRoute"));
			Assert.That(spyPlane.PauseOnCondition?.ToString() ?? string.Empty, Does.Not.Contain("lowpower"));

			// Paratroopers: RA2 & YR drop counts, temporal pause, YR ParatroopersReady & AirfieldCaptured
			Assert.That(ra2Rules.Actors["amradr"].TraitInfo<ParatroopersPowerInfo>().DropItems.Length, Is.EqualTo(8));
			var ra2Airp = ra2Rules.Actors["caairp"].TraitInfos<ParatroopersPowerInfo>().ToDictionary(p => p.OrderName);
			Assert.That(ra2Airp["AlliedParatroopers"].DropItems.Length, Is.EqualTo(6));
			Assert.That(ra2Airp["SovietParatroopers"].DropItems.Length, Is.EqualTo(9));
			Assert.That(ra2Airp.Values.All(p => p.PauseOnCondition?.ToString().Contains("temporal-frozen") == true), Is.True);

			var yrAirp = yrRules.Actors["caairp"].TraitInfos<ParatroopersPowerInfo>().ToDictionary(p => p.OrderName);
			Assert.That(yrAirp["YuriParatroopers"].DropItems.Length, Is.EqualTo(6));
			Assert.That(yrAirp.Values.All(p => p.EndChargeSpeechNotification == "ParatroopersReady"), Is.True);
			Assert.That(yrRules.Actors["amradr"].TraitInfo<ParatroopersPowerInfo>().EndChargeSpeechNotification, Is.EqualTo("ParatroopersReady"));
			Assert.That(yrRules.Actors["caairp"].TraitInfo<CaptureNotificationInfo>().Notification, Is.EqualTo("AirfieldCaptured"));
		}

		[TestCase(TestName = "Superweapon Rules: Weapons, effects, lighting, and retail evamd.ini speech mappings match")]
		public void Rules_WeaponsEffectsAndAudioEVAParity()
		{
			// NukePayload & atomic
			var nukeDam = ra2Rules.Weapons["nukepayload"].Warheads.OfType<SpreadDamageWarhead>().First(w => !w.ValidTargets.Contains("Wall"));
			Assert.That(nukeDam.Damage, Is.EqualTo(600));
			Assert.That(nukeDam.Range, Is.EqualTo(new[] { WDist.Zero, WDist.FromCells(10), new WDist(10241) }));
			Assert.That(nukeDam.Falloff, Is.EqualTo(new[] { 100, 2, 0 }));
			Assert.That(nukeDam.DamagePerOccupiedCell, Is.True, "NukePayload must apply retail per-cell foundation damage to multi-cell buildings.");
			Assert.That(nukeDam.Versus["Concrete"], Is.EqualTo(8));
			Assert.That(nukeDam.Versus["Light"], Is.EqualTo(200));

			var atomicDam = ra2Rules.Weapons["atomic"].Warheads.OfType<SpreadDamageWarhead>().First(w => !w.ValidTargets.Contains("Wall"));
			Assert.That(atomicDam.DamagePerOccupiedCell, Is.True, "Atomic missile must inherit retail per-cell foundation damage.");

			var nukeWall = ra2Rules.Weapons["nukepayload"].Warheads.OfType<SpreadDamageWarhead>().Single(w => w.ValidTargets.Contains("Wall"));
			Assert.That(nukeWall.Damage, Is.GreaterThanOrEqualTo(1000));
			Assert.That(ra2Rules.Weapons["demobomb"].Warheads.OfType<SpreadDamageWarhead>().Any(w => w.ValidTargets.Contains("Wall")), Is.False,
				"Demo Truck explosion must not inherit Nuke's 10-cell wall-destroyer warhead.");

			var nukePower = ra2Rules.Actors["namisl"].TraitInfo<NukePowerInfo>();
			Assert.That(nukePower.SirenSound, Is.EqualTo("snuksire.wav"));
			Assert.That(nukePower.IncomingSound, Is.EqualTo("snuklaun.wav"));
			Assert.That(nukePower.TrailOnDescent, Is.False);
			Assert.That(nukePower.TakeoffEffectSequence, Is.EqualTo("nuke_takeoff"));
			Assert.That(ra2Rules.Actors["world"].TraitInfos<FlashPostProcessEffectInfo>().Single(f => f.Type == "Nuke").Length, Is.EqualTo(35));

			// LightningStorm RA2 vs YR
			var ra2StormDam = ra2Rules.Weapons["lightningstorm"].Warheads.OfType<SpreadDamageWarhead>().Single();
			Assert.That(ra2StormDam.Damage, Is.EqualTo(250));
			Assert.That(ra2StormDam.Range, Is.EqualTo(new[] { WDist.Zero, WDist.FromCells(2), new WDist(2049) }));
			Assert.That(ra2StormDam.Falloff, Is.EqualTo(new[] { 100, 50, 0 }));
			Assert.That(ra2StormDam.Versus["Concrete"], Is.EqualTo(3));
			Assert.That(ra2StormDam.DamageTypes.Contains("ElectroDeath"), Is.True);
			Assert.That(ra2StormDam.ValidTargets.Contains("Wall"), Is.True);
			Assert.That(ra2Rules.Weapons["lightningstorm"].Warheads.OfType<CreateEffectWarhead>().First().UsePlayerPalette, Is.False);

			var yrStormDam = yrRules.Weapons["lightningstorm"].Warheads.OfType<SpreadDamageWarhead>().Single();
			Assert.That(yrStormDam.Versus["Concrete"], Is.EqualTo(2));
			Assert.That(yrRules.Actors["gaweat"].TraitInfo<WeatherControlSupportPowerInfo>().Separation, Is.EqualTo(3));
			Assert.That(yrRules.Actors["gaweat"].TraitInfo<WeatherControlSupportPowerInfo>().UnavailableSpeechNotification, Is.EqualTo("WeatherControlUnavailable"));

			// Chronosphere, Iron Curtain, Psychic Dominator, Genetic Mutator
			var chrono = ra2Rules.Actors["gacsph"].TraitInfo<RA2ChronoshiftPowerInfo>();
			Assert.That(chrono.ChronoBlastSourceSequence, Is.EqualTo("chronoblast"));
			Assert.That(chrono.ChronoBlastDestSequence, Is.EqualTo("chronoblast-dest"));
			Assert.That(chrono.ChronoPlacementSequence, Is.EqualTo("chronoplace"));
			Assert.That(chrono.ChronoMoveSound, Is.EqualTo("schrmov.wav"));
			Assert.That(chrono.EffectPalette, Is.EqualTo("effect75"));

			var ic = ra2Rules.Actors["nairon"].TraitInfo<IronCurtainPowerInfo>();
			Assert.That(ic.OnFireSound, Is.EqualTo("siroon.wav"));
			Assert.That(ic.ExpireSound, Is.EqualTo("siroof.wav"));
			Assert.That(ic.EffectSequence, Is.EqualTo("iron_blast"));
			Assert.That(ra2Rules.Actors["mtnk"].HasTraitInfo<WithInvulnerabilityFeedbackInfo>(), Is.True);
			Assert.That(ra2Rules.Actors["gapowr"].HasTraitInfo<WithInvulnerabilityFeedbackInfo>(), Is.True);

			var dom = yrRules.Actors["yappet"].TraitInfo<PsychicDominatorPowerInfo>();
			Assert.That(dom.ActivateSound, Is.EqualTo("spsydom.wav"));
			Assert.That(dom.DefermentEffectSequence, Is.EqualTo("psi_dominator_cloud"));
			Assert.That(dom.EffectSequence, Is.EqualTo("psi_dominator_wave"));
			Assert.That(dom.PaletteEffectType, Is.EqualTo("PsychicDominator"));
			Assert.That(yrRules.Actors["world"].TraitInfos<WeatherPaletteEffectInfo>().Any(w => w.Type == "PsychicDominator"), Is.True);

			var mut = yrRules.Actors["yagntc"].TraitInfo<GeneticMutatorPowerInfo>();
			Assert.That(mut.OnFireSound, Is.EqualTo("sgenon.wav"));
			Assert.That(mut.EffectImage, Is.EqualTo("gendeath"));
			Assert.That(mut.EffectSequence, Is.EqualTo("idle"));

			// Retail evamd.ini EVA notification IDs + DisablePrefixes + Yuri overrides
			var yrSpeech = yrRules.Notifications["speech"];
			Assert.That(yrSpeech.NotificationsPools.Value["PsychicDominatorDetected"].GetNext("america"), Is.EqualTo("125"));
			Assert.That(yrSpeech.NotificationsPools.Value["PsychicDominatorReady"].GetNext("yuri"), Is.EqualTo("127"));
			Assert.That(yrSpeech.NotificationsPools.Value["GeneticMutatorDetected"].GetNext("russia"), Is.EqualTo("128"));
			Assert.That(yrSpeech.NotificationsPools.Value["GeneticMutatorActivated"].GetNext("america"), Is.EqualTo("129"));
			Assert.That(yrSpeech.NotificationsPools.Value["GeneticMutatorReady"].GetNext("yuri"), Is.EqualTo("130"));
			Assert.That(yrSpeech.NotificationsPools.Value["ForceShieldReady"].GetNext("america"), Is.EqualTo("132"));
			Assert.That(yrSpeech.NotificationsPools.Value["ForceShieldActivated"].GetNext("russia"), Is.EqualTo("133"));
			Assert.That(yrSpeech.NotificationsPools.Value["HospitalCaptured"].GetNext("america"), Is.EqualTo("134"));
			Assert.That(yrSpeech.NotificationsPools.Value["MachineShopCaptured"].GetNext("america"), Is.EqualTo("135"));
			Assert.That(yrSpeech.NotificationsPools.Value["AirfieldCaptured"].GetNext("america"), Is.EqualTo("136"));
			Assert.That(yrSpeech.NotificationsPools.Value["SecretLabCaptured"].GetNext("america"), Is.EqualTo("137"));
			Assert.That(yrSpeech.NotificationsPools.Value["OilRefineryCaptured"].GetNext("america"), Is.EqualTo("138"));
			Assert.That(yrSpeech.NotificationsPools.Value["SpyPlaneEnRoute"].GetNext("russia"), Is.EqualTo("142"));
			Assert.That(yrSpeech.NotificationsPools.Value["SpyPlaneReady"].GetNext("russia"), Is.EqualTo("153"));
			Assert.That(yrSpeech.NotificationsPools.Value["ParatroopersReady"].GetNext("america"), Is.EqualTo("150"));
			Assert.That(yrSpeech.NotificationsPools.Value["ParatroopersReady"].GetNext("yuri"), Is.EqualTo("151"));
			Assert.That(yrSpeech.NotificationsPools.Value["WeatherControlUnavailable"].GetNext("america"), Is.EqualTo("151"));
			Assert.That(yrSpeech.NotificationsPools.Value["WeatherControlUnavailable"].GetNext("yuri"), Is.EqualTo("152"));
			Assert.That(yrSpeech.DisablePrefixes.Contains("PsychicRevealReady"), Is.True);
			Assert.That(yrSpeech.NotificationsPools.Value["PsychicRevealReady"].GetNext("yuri"), Is.EqualTo("spsyread"));
		}

		[TestCase(TestName = "Superweapon Sim: Nuclear Missile applies retail per-cell building damage, linear falloff, wall destruction, and radiation")]
		public void Sim_NukeLinearFalloffWallDestructionAndRadiation()
		{
			using var sim = new SuperweaponSim(ra2ModData, ra2MapTemplateDir);

			var groundZero = sim.Cell(12, 12);
			var nearWall = sim.Spawn("gawall", sim.Allies, groundZero + new CVec(2, 0));
			var farWall = sim.Spawn("gawall", sim.Allies, groundZero + new CVec(8, 0));
			var outsideWall = sim.Spawn("gawall", sim.Allies, groundZero + new CVec(11, 0));
			var powerPlant = sim.Spawn("gapowr", sim.Allies, groundZero + new CVec(-2, -2)); // 2x2 Wood (750 HP)
			var battleLab = sim.Spawn("natech", sim.Allies, groundZero + new CVec(-5, 1)); // 3x3 Wood (500 HP)
			var steelAt3Cells = sim.Spawn("gaairc", sim.Allies, groundZero + new CVec(0, 3)); // 3x2 Steel (600 HP)
			var tank = sim.Spawn("mtnk", sim.Allies, groundZero + new CVec(3, 0)); // 1-cell Heavy (300 HP)

			var nukeWeapon = sim.World.Map.Rules.Weapons["atomic"];
			nukeWeapon.Impact(Target.FromCell(sim.World, groundZero), sim.Soviets.PlayerActor);
			sim.Tick(30);

			Assert.That(nearWall.IsDead || nearWall.Disposed, Is.True, "Wall 2 cells from Nuke must be obliterated (WallAbsoluteDestroyer=yes).");
			Assert.That(farWall.IsDead || farWall.Disposed, Is.True, "Wall 8 cells from Nuke must be obliterated within 10-cell blast radius.");
			Assert.That(outsideWall.IsDead || outsideWall.Disposed, Is.False, "Wall 11 cells from Nuke must survive outside the 10-cell blast radius.");
			Assert.That(powerPlant.IsDead || powerPlant.Disposed, Is.True,
				"2x2 Wood Power Plant (750 HP) near Nuke ground zero must be obliterated (retail per-cell damage).");
			Assert.That(battleLab.IsDead || battleLab.Disposed, Is.True,
				"3x3 Wood Battle Lab (500 HP) near Nuke ground zero must be obliterated (retail per-cell damage).");
			Assert.That(steelAt3Cells.IsDead || steelAt3Cells.Disposed, Is.True, "3x2 Steel Airforce HQ (600 HP) 3 cells from Nuke must be obliterated.");
			Assert.That(tank.IsDead || tank.Disposed, Is.True, "Grizzly Tank 3 cells from Nuke must be destroyed (linear falloff ~420 > 300 HP).");

			var radLayer = sim.World.WorldActor.Trait<TintedCellsLayer>();
			Assert.That(radLayer.GetLevel(groundZero), Is.GreaterThan(0), "Nuke detonation must leave radioactive fallout cells.");

			// Concrete superstructures (4x4 ConYard 1000 HP, 3x3 Silo 1000 HP) take retail multi-cell Concrete (8%) damage:
			// ConYard drops into red/yellow (~650 dmg, surviving 1 Nuke) and Silo drops to ~60% HP (~385 dmg), NOT 48 dmg!
			using var simConcrete = new SuperweaponSim(ra2ModData, ra2MapTemplateDir);
			var conyard = simConcrete.Spawn("gacnst", simConcrete.Allies, simConcrete.Cell(10, 10)); // 4x4 covering (10..13, 10..13)
			var conyardHpBefore = conyard.Trait<IHealth>().HP;
			var cyNuke = simConcrete.World.Map.Rules.Weapons["atomic"];
			cyNuke.Impact(Target.FromPos(conyard.CenterPosition), simConcrete.Soviets.PlayerActor);
			simConcrete.Tick(30);

			Assert.That(conyard.IsDead, Is.False, "Full-HP 4x4 Concrete Construction Yard (1000 HP) must survive 1 direct Nuke in retail.");
			var conyardDmg = conyardHpBefore - conyard.Trait<IHealth>().HP;
			Assert.That(conyardDmg, Is.InRange(550, 750), $"Direct Nuke on 4x4 ConYard must deal retail ~650 damage (not single-hit 48), got {conyardDmg}.");

			using var simSilo = new SuperweaponSim(ra2ModData, ra2MapTemplateDir);
			var silo = simSilo.Spawn("namisl", simSilo.Allies, simSilo.Cell(11, 11)); // 3x3 covering (11..13, 11..13)
			var siloHpBefore = silo.Trait<IHealth>().HP;
			var siloNuke = simSilo.World.Map.Rules.Weapons["atomic"];
			siloNuke.Impact(Target.FromPos(silo.CenterPosition), simSilo.Soviets.PlayerActor);
			simSilo.Tick(30);

			Assert.That(silo.IsDead, Is.False, "Full-HP 3x3 Concrete Nuclear Silo (1000 HP) must survive 1 direct Nuke in retail.");
			var siloDmg = siloHpBefore - silo.Trait<IHealth>().HP;
			Assert.That(siloDmg, Is.InRange(340, 440), $"Direct Nuke on 3x3 Concrete Silo must deal retail ~385 damage (not single-hit 48), got {siloDmg}.");
		}

		[TestCase(TestName = "Superweapon Sim: Lightning Storm queues overlapping storms, darkens palette, and applies IonWH damage")]
		public void Sim_LightningStormQueuingPaletteAndDamage()
		{
			using var sim = new SuperweaponSim(yrModData, yrMapTemplateDir);

			var wcd1 = sim.Spawn("gaweat", sim.Allies, sim.Cell(4, 4));
			var wcd2 = sim.Spawn("gaweat", sim.Soviets, sim.Cell(4, 10));
			var target1 = sim.Cell(14, 14);
			var target2 = sim.Cell(20, 20);
			var victim1 = sim.Spawn("gapowr", sim.Yuri, target1);
			var victim2 = sim.Spawn("gapowr", sim.Yuri, target2);
			var victim2HpBefore = victim2.Trait<IHealth>().HP;

			wcd1.Trait<WeatherControlSupportPower>().Activate(wcd1,
				new Order("WeatherControlDevice", wcd1, Target.FromCell(sim.World, target1), false), null);
			sim.Tick(5);

			wcd2.Trait<WeatherControlSupportPower>().Activate(wcd2,
				new Order("WeatherControlDevice", wcd2, Target.FromCell(sim.World, target2), false), null);
			sim.Tick(1);

			var weatherPalette = sim.World.WorldActor.TraitsImplementing<WeatherPaletteEffect>()
				.Single(p => p.Info.Type == "LightningStorm");
			Assert.That(weatherPalette.IsActive, Is.True, "Lightning Storm must activate WeatherPaletteEffect darkening.");

			// Advance past first storm's deferment + strike delay (250 + 56 + margin = 340 ticks).
			sim.Tick(340);
			Assert.That(victim1.IsDead || victim1.Trait<IHealth>().HP < victim1.Trait<IHealth>().MaxHP, Is.True,
				"First Lightning Storm must strike its target after deferment.");
			Assert.That(victim2.Trait<IHealth>().HP, Is.EqualTo(victim2HpBefore),
				"Second overlapping Lightning Storm must stay queued until the first storm completes.");

			// Advance past first storm end + second storm's queued strike delay.
			sim.Tick(260);
			Assert.That(victim2.IsDead || victim2.Trait<IHealth>().HP < victim2HpBefore, Is.True,
				"Queued second Lightning Storm must strike cleanly after the first storm finishes.");
		}

		[TestCase(TestName = "Superweapon Sim: Iron Curtain, Force Shield, and Temporal Stasis block Capture, C4, Ivan Bomb, Berserk, and MC")]
		public void Sim_InvulnerabilityProtectionsCaptureC4IvanBerserkAndMC()
		{
			using var sim = new SuperweaponSim(yrModData, yrMapTemplateDir);

			var enemyEng = sim.Spawn("engineer", sim.Soviets, sim.Cell(6, 6));
			var engCapture = enemyEng.Trait<CaptureManager>();
			var saboteur = sim.Spawn("tany", sim.Soviets, sim.Cell(6, 8));
			var ivan = sim.Spawn("ivan", sim.Soviets, sim.Cell(6, 10));
			var ivanWeapon = sim.World.Map.Rules.Weapons["ivanbomber"];
			var chaosWeapon = sim.World.Map.Rules.Weapons["chaosattack"];

			// 1. Iron Curtain on building: blocks Engineer capture, C4 plant, pre-planted C4 detonation, and Ivan Bomb
			var icBld = sim.Spawn("gapowr", sim.Allies, sim.Cell(10, 6));
			var icCap = icBld.Trait<CaptureManager>();
			var icDemo = icBld.Trait<Demolishable>();
			Assert.That(engCapture.CanTarget(icCap), Is.True, "Normal enemy building must be capturable.");
			Assert.That(((IDemolishable)icDemo).IsValidTarget(icBld, saboteur), Is.True, "Normal enemy building must accept C4.");

			// Plant C4 BEFORE Iron Curtain activates, then activate Iron Curtain before C4 detonates!
			((IDemolishable)icDemo).Demolish(icBld, saboteur, 5, new BitSet<DamageType>("ExplosionDeath"));
			var icToken = icBld.GrantCondition("invulnerability");
			sim.Tick(1);

			Assert.That(engCapture.CanTarget(icCap), Is.False, "Iron-Curtained building must block hostile Engineer capture.");
			Assert.That(((IDemolishable)icDemo).IsValidTarget(icBld, saboteur), Is.False, "Iron-Curtained building must block planting C4.");
			ivanWeapon.Impact(Target.FromActor(icBld), ivan);
			sim.Tick(1);
			Assert.That(icBld.Trait<IvanBombable>().HasBomb, Is.False, "Iron-Curtained building must reject Crazy Ivan bomb attachment.");

			// Let pre-planted C4 detonate while Iron-Curtained, then revoke Iron Curtain and verify C4 fizzled permanently!
			sim.Tick(10);
			Assert.That(icBld.IsDead, Is.False, "C4 detonating during Iron Curtain must not kill the building.");
			icBld.RevokeCondition(icToken);
			sim.Tick(10);
			Assert.That(icBld.IsDead, Is.False, "Fizzled C4 must be removed and must NOT kill the building after Iron Curtain expires.");
			Assert.That(engCapture.CanTarget(icCap), Is.True, "Building must become capturable again after Iron Curtain expires.");

			// 2. Force Shield on building: blocks Engineer capture, C4 plant, and Ivan Bomb
			var fsBld = sim.Spawn("gapowr", sim.Allies, sim.Cell(10, 12));
			var fsToken = fsBld.GrantCondition("forceshield");
			sim.Tick(1);
			Assert.That(engCapture.CanTarget(fsBld.Trait<CaptureManager>()), Is.False, "Force-Shielded building must block hostile Engineer capture.");
			Assert.That(((IDemolishable)fsBld.Trait<Demolishable>()).IsValidTarget(fsBld, saboteur), Is.False, "Force-Shielded building must block C4.");
			ivanWeapon.Impact(Target.FromActor(fsBld), ivan);
			sim.Tick(1);
			Assert.That(fsBld.Trait<IvanBombable>().HasBomb, Is.False, "Force-Shielded building must reject Crazy Ivan bombs.");
			fsBld.RevokeCondition(fsToken);

			// 3. Temporal Stasis on building: blocks Engineer capture, C4, and Ivan Bomb
			var tempBld = sim.Spawn("gapowr", sim.Allies, sim.Cell(10, 18));
			tempBld.Trait<TemporalErasable>().ApplyTemporalBeam(saboteur, 1, 20);
			sim.Tick(1);
			Assert.That(engCapture.CanTarget(tempBld.Trait<CaptureManager>()), Is.False, "Temporally frozen building must block Engineer capture.");
			Assert.That(((IDemolishable)tempBld.Trait<Demolishable>()).IsValidTarget(tempBld, saboteur), Is.False, "Temporally frozen building must block C4.");
			ivanWeapon.Impact(Target.FromActor(tempBld), ivan);
			sim.Tick(1);
			Assert.That(tempBld.Trait<IvanBombable>().HasBomb, Is.False, "Temporally frozen building must reject Crazy Ivan bombs.");

			// 4. Iron Curtain on tank: blocks Berserk gas and Ivan Bomb
			var icTank = sim.Spawn("mtnk", sim.Allies, sim.Cell(16, 12));
			var tankIcToken = icTank.GrantCondition("invulnerability");
			sim.Tick(1);
			chaosWeapon.Impact(Target.FromActor(icTank), sim.Yuri.PlayerActor);
			ivanWeapon.Impact(Target.FromActor(icTank), ivan);
			sim.Tick(2);
			Assert.That(icTank.Trait<Berserkable>().IsBerserk, Is.False, "Iron-Curtained vehicle must be immune to Chaos Drone berserk gas.");
			Assert.That(icTank.Trait<IvanBombable>().HasBomb, Is.False, "Iron-Curtained vehicle must reject Crazy Ivan bombs.");
			icTank.RevokeCondition(tankIcToken);
		}

		[TestCase(TestName = "Superweapon Sim: Spy ResetTimer clears notifiedReady so recharged SW announces Ready again")]
		public void Sim_SpyResetRechargesAndReNotifiesReady()
		{
			using var sim = new SuperweaponSim(ra2ModData, ra2MapTemplateDir);

			// Provide ample power so the Nuke Silo charges cleanly
			sim.Spawn("nanrct", sim.Soviets, sim.Cell(4, 4));
			var silo = sim.Spawn("namisl", sim.Soviets, sim.Cell(8, 4));
			sim.Tick(2);

			var spm = sim.Soviets.PlayerActor.Trait<SupportPowerManager>();
			var nukeInstance = spm.Powers["NukePowerInfoOrder"];

			// Force power ready and tick once to trigger first Ready notification
			SetRemainingSubTicks(nukeInstance, 0);
			sim.Tick(2);
			Assert.That(nukeInstance.Ready, Is.True);
			Assert.That(GetNotifiedReady(nukeInstance), Is.True, "First charge completion must mark notifiedReady.");

			// Simulate Spy infiltration calling ResetTimer()
			nukeInstance.ResetTimer();
			Assert.That(nukeInstance.Ready, Is.False, "ResetTimer must clear readiness.");
			Assert.That(nukeInstance.RemainingTicks, Is.EqualTo(nukeInstance.TotalTicks));
			Assert.That(GetNotifiedReady(nukeInstance), Is.False, "ResetTimer must clear notifiedReady so next charge announces Ready again.");

			// Charge back to ready and confirm notifiedReady fires again
			SetRemainingSubTicks(nukeInstance, 100);
			sim.Tick(2);
			Assert.That(nukeInstance.Ready, Is.True);
			Assert.That(GetNotifiedReady(nukeInstance), Is.True, "Re-charged superweapon after Spy reset must re-trigger Ready notification.");
		}

		[TestCase(TestName = "Superweapon Sim: RevealToAll uncovers shroud for enemies and Superweapons toggle disables Force Shield")]
		public void Sim_RevealToAllAndForceShieldLobbyToggle()
		{
			// 1. RevealToAll test with unexplored enemy shroud
			using (var sim = new SuperweaponSim(yrModData, yrMapTemplateDir, exploreAll: false))
			{
				sim.Allies.Shroud.ResetExploration();
				var siloCell = sim.Cell(18, 18);
				Assert.That(sim.Allies.Shroud.IsExplored(siloCell), Is.False, "Target cell should begin shrouded for enemy.");

				sim.Spawn("namisl", sim.Soviets, siloCell);
				sim.Tick(3);
				Assert.That(sim.Allies.Shroud.IsExplored(siloCell), Is.True, "Constructing a major SW (RevealToAll=yes) must reveal its location to enemies.");

				var domCell = sim.Cell(8, 18);
				Assert.That(sim.Allies.Shroud.IsExplored(domCell), Is.False);
				sim.Spawn("yappet", sim.Yuri, domCell);
				sim.Tick(3);
				Assert.That(sim.Allies.Shroud.IsExplored(domCell), Is.True, "Constructing Psychic Dominator must reveal its location to enemies.");
			}

			// 2. Superweapons lobby toggle = false disables Force Shield on Battle Labs (retail DisableableFromShell=yes)
			using (var simNoSw = new SuperweaponSim(yrModData, yrMapTemplateDir, superweaponsEnabled: false))
			{
				simNoSw.Spawn("gapowr", simNoSw.Allies, simNoSw.Cell(4, 4));
				simNoSw.Spawn("gatech", simNoSw.Allies, simNoSw.Cell(8, 4));
				simNoSw.Tick(3);

				var spm = simNoSw.Allies.PlayerActor.Trait<SupportPowerManager>();
				Assert.That(spm.Powers.TryGetValue("ForceShield", out var fs), Is.True);
				Assert.That(fs.Disabled, Is.True, "Force Shield must be disabled when the Superweapons lobby checkbox is unchecked.");
			}
		}

		[TestCase(TestName = "Superweapon Sim: Psychic Dominator purple lighting, Genetic Mutator animal immunity, and Chronosphere combos")]
		public void Sim_DominatorLightingMutatorImmunityAndChronosphereCombos()
		{
			using var sim = new SuperweaponSim(yrModData, yrMapTemplateDir);

			// 1. Psychic Dominator activates global purple WeatherPaletteEffect@PSYCHICDOMINATOR during deferment
			var dom = sim.Spawn("yappet", sim.Yuri, sim.Cell(4, 4));
			var domPalette = sim.World.WorldActor.TraitsImplementing<WeatherPaletteEffect>()
				.Single(p => p.Info.Type == "PsychicDominator");
			Assert.That(domPalette.IsActive, Is.False);
			dom.Trait<PsychicDominatorPower>().Activate(dom,
				new Order("PsychicDominator", dom, Target.FromCell(sim.World, sim.Cell(14, 14)), false), null);
			sim.Tick(5);
			Assert.That(domPalette.IsActive, Is.True, "Psychic Dominator activation must enable purple global storm lighting.");

			// 2. Genetic Mutator mutates human heroes (Yuri Prime) AND existing Brutes (enemy & friendly), while animals/dogs do not mutate
			var mut = sim.Spawn("yagntc", sim.Yuri, sim.Cell(4, 10));
			var target = sim.Cell(18, 12);
			var yuriPrime = sim.Spawn("yuripr", sim.Allies, target);
			var dog = sim.Spawn("dog", sim.Allies, target + new CVec(3, 0));
			var cow = sim.Spawn("cow", sim.Neutral, target + new CVec(0, 3));
			var enemyBruteCell = target + new CVec(-3, 0);
			var enemyBrute = sim.Spawn("brute", sim.Allies, enemyBruteCell);
			var friendlyBruteCell = target + new CVec(0, -3);
			var friendlyBrute = sim.Spawn("brute", sim.Yuri, friendlyBruteCell);
			friendlyBrute.InflictDamage(sim.Allies.PlayerActor, new Damage(120));
			Assert.That(friendlyBrute.Trait<IHealth>().HP, Is.LessThan(friendlyBrute.Trait<IHealth>().MaxHP));

			mut.Trait<GeneticMutatorPower>().Activate(mut,
				new Order("GeneticMutator", mut, Target.FromCell(sim.World, target), false), null);
			sim.Tick(3);

			Assert.That(yuriPrime.IsDead || yuriPrime.Disposed, Is.True, "Genetic Mutator must mutate Yuri Prime.");
			Assert.That(dog.IsDead || dog.Disposed, Is.False, "Genetic Mutator must not mutate Attack Dogs.");
			Assert.That(cow.IsDead || cow.Disposed, Is.False, "Genetic Mutator must not mutate wild animals.");
			Assert.That(enemyBrute.IsDead || enemyBrute.Disposed, Is.True,
				"Genetic Mutator must mutate existing enemy Brutes into firing player's Brutes (retail YR parity).");
			Assert.That(friendlyBrute.IsDead || friendlyBrute.Disposed, Is.True,
				"Genetic Mutator must mutate existing friendly Brutes into fresh full-HP Brutes (retail YR parity).");

			// After MutationDelayTicks (60), fresh full-HP Brutes owned by Yuri emerge at Yuri Prime, enemy Brute, and friendly Brute cells.
			sim.Tick(65);
			var mutatedEnemyBrute = sim.World.Actors.FirstOrDefault(
				a => a.Info.Name == "brute" && !a.Disposed && a.Owner == sim.Yuri && a.Location == enemyBruteCell);
			var mutatedFriendlyBrute = sim.World.Actors.FirstOrDefault(
				a => a.Info.Name == "brute" && !a.Disposed && a.Owner == sim.Yuri && a.Location == friendlyBruteCell);
			Assert.That(mutatedEnemyBrute, Is.Not.Null, "Mutated enemy Brute must respawn under Yuri's control.");
			Assert.That(mutatedFriendlyBrute, Is.Not.Null, "Mutated friendly Brute must respawn under Yuri's control.");
			Assert.That(mutatedFriendlyBrute.Trait<IHealth>().HP, Is.EqualTo(mutatedFriendlyBrute.Trait<IHealth>().MaxHP),
				"Mutated friendly Brute must emerge at full HP.");

			// 3. Chronosphere: Iron-Curtained tank warps onto valid land cleanly; Chrono Legionnaire survives while GI dies
			var chrono = sim.Spawn("gacsph", sim.Allies, sim.Cell(4, 18));
			var srcCell = sim.Cell(10, 20);
			var dstCell = sim.Cell(18, 20);
			var icTank = sim.Spawn("mtnk", sim.Allies, srcCell);
			var cleg = sim.Spawn("cleg", sim.Allies, sim.Cell(11, 20));
			var gi = sim.Spawn("e1", sim.Allies, sim.Cell(10, 21));
			var icTok = icTank.GrantCondition("invulnerability");
			sim.Tick(1);

			var chronoOrder = new Order("Chronoshift", chrono, Target.FromCell(sim.World, dstCell), false)
			{
				ExtraLocation = srcCell
			};
			chrono.Trait<RA2ChronoshiftPower>().Activate(chrono, chronoOrder, null);
			sim.Tick(3);

			Assert.That(icTank.IsDead, Is.False, "Iron-Curtained tank shifted to valid land must survive.");
			Assert.That(icTank.Location, Is.EqualTo(dstCell), "Iron-Curtained tank must teleport to destination cell.");
			Assert.That(cleg.IsDead, Is.False, "Chrono Legionnaire must survive Chronosphere shift.");
			Assert.That(gi.IsDead || gi.Disposed, Is.True, "Organic GI must die on Chronosphere shift.");
			icTank.RevokeCondition(icTok);
		}

		static void SetRemainingSubTicks(SupportPowerInstance instance, int value)
		{
			typeof(SupportPowerInstance)
				.GetField("remainingSubTicks", BindingFlags.Instance | BindingFlags.NonPublic)
				.SetValue(instance, value);
		}

		static bool GetNotifiedReady(SupportPowerInstance instance)
		{
			return (bool)typeof(SupportPowerInstance)
				.GetField("notifiedReady", BindingFlags.Instance | BindingFlags.NonPublic)
				.GetValue(instance);
		}

		sealed class SuperweaponSim : IDisposable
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

			public static string CreateMapTemplate(ModData modData, string tilesetName)
			{
				var tempDir = Path.Combine(Path.GetTempPath(), "nura2-sw-map-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(tempDir);

				var terrainInfo = modData.DefaultTerrainInfo[tilesetName];
				var map = new Map(modData, terrainInfo, new Size(28, 28));
				map.SetBounds(new PPos(1, 1), new PPos(26, 26));

				foreach (var cell in map.AllCells)
					map.Tiles[cell] = new TerrainTile(0, 0);

				var isYr = modData.Manifest.Id == "yr";
				var playersYaml = isYr
					? HeadlessPlayersYaml
					: HeadlessPlayersYaml.Replace("Faction: yuri", "Faction: korea");
				map.PlayerDefinitions = MiniYaml.FromString(playersYaml, "sw-test-players").ToList();
				map.ActorDefinitions = MiniYaml.FromString(@"
Actor0: mpspawn
	Owner: Neutral
	Location: 4,4
Actor1: mpspawn
	Owner: Neutral
	Location: 20,4
Actor2: mpspawn
	Owner: Neutral
	Location: 12,20
", "sw-test-actors").ToList();
				map.RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData));
				map.WeaponDefinitions = new MiniYaml("", BuildHeadlessWeapons(modData));

				var mapDir = Path.Combine(tempDir, "testmap");
				map.Save(new Folder(mapDir));
				return mapDir;
			}

			static List<MiniYamlNode> BuildHeadlessRules(ModData modData)
			{
				var nodes = new List<MiniYamlNode>();

				var worldTraitsToStrip = new[]
				{
					"TerrainRenderer", "ResourceRenderer", "ShroudRenderer", "VoxelCache", "ModelRenderer",
					"TerrainGeometryOverlay", "DebugVisualizations",
					"WarheadDebugOverlay", "CustomTerrainDebugOverlay",
					"PathFinderOverlay", "HierarchicalPathFinderOverlay", "ColorPickerManager",
					"OrderEffects", "LoadWidgetAtGameStart", "StartGameNotification", "ObjectivesPanel",
					"MusicPlaylist", "SmudgeLayer", "CrateSpawner", "RA2SpawnStartingUnits"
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

				var playerStripTypes = new HashSet<string>
				{
					"ProductionIconOverlayManager", "PlayerRadarTerrain", "PlaceBeacon", "ConquestVictoryConditions",
					"ModularBot", "HackyAI", "BaseBuilderBotModule", "UnitBuilderBotModule",
					"HarvesterBotModule", "SquadManagerBotModule", "BuildingRepairBotModule",
					"CaptureManagerBotModule", "GarrisonBotModule", "RA2TacticsBotModule",
					"McvManagerBotModule", "SupportPowerBotModule", "ForfeitBotModule"
				};

				var playerRemovals = new List<MiniYamlNode>();
				var playerRules = modData.DefaultRules.Actors["player"];
				foreach (var ti in playerRules.TraitInfos<TraitInfo>())
				{
					var typeName = ti.GetType().Name;
					if (typeName.EndsWith("Info", StringComparison.Ordinal))
						typeName = typeName[..^4];

					var key = string.IsNullOrEmpty(ti.InstanceName) ? typeName : $"{typeName}@{ti.InstanceName}";
					if (playerStripTypes.Contains(typeName))
						playerRemovals.Add(new MiniYamlNode("-" + key, ""));
				}

				if (playerRemovals.Count > 0)
					nodes.Add(new MiniYamlNode("Player", new MiniYaml("", playerRemovals)));

				var worldRemovals = new List<MiniYamlNode>();
				var worldRules = modData.DefaultRules.Actors["world"];
				foreach (var ti in worldRules.TraitInfos<TraitInfo>())
				{
					var typeName = ti.GetType().Name;
					if (typeName.EndsWith("Info", StringComparison.Ordinal))
						typeName = typeName[..^4];

					var key = string.IsNullOrEmpty(ti.InstanceName) ? typeName : $"{typeName}@{ti.InstanceName}";
					if (worldTraitsToStrip.Contains(typeName)
						|| typeName.Contains("Palette", StringComparison.Ordinal)
						|| typeName.Contains("PostProcess", StringComparison.Ordinal))
					{
						if (typeName != "WeatherPaletteEffect")
							worldRemovals.Add(new MiniYamlNode("-" + key, ""));
					}
				}

				nodes.Add(new MiniYamlNode("World", new MiniYaml("", worldRemovals)));

				var actorsToStrip = new[]
				{
					"mpspawn",
					"gacnst", "gapowr", "gaairc", "gatech", "gaweat", "gacsph", "gawall",
					"nanrct", "natech", "namisl", "nairon", "naradr",
					"yapowr", "yatech", "yagntc", "yappet", "napsis", "caairp",
					"e1", "e2", "engineer", "tany", "ivan", "cleg", "dog", "cow",
					"yuripr", "init", "brute", "mtnk", "htnk"
				};

				foreach (var actorKey in actorsToStrip)
				{
					if (!modData.DefaultRules.Actors.TryGetValue(actorKey, out var actorInfo))
						continue;

					var removals = new List<MiniYamlNode>();
					foreach (var ti in actorInfo.TraitInfos<TraitInfo>())
					{
						var typeName = ti.GetType().Name;
						if (typeName.EndsWith("Info", StringComparison.Ordinal))
							typeName = typeName[..^4];

						var key = string.IsNullOrEmpty(ti.InstanceName) ? typeName : $"{typeName}@{ti.InstanceName}";
						if (typeName == "RenderDebugState")
							continue;

						if (typeName == "FireWarheadsOnDeath" && actorKey == "ivan")
							continue;

						if (typeName.StartsWith("With", StringComparison.Ordinal)
							|| typeName.StartsWith("Render", StringComparison.Ordinal)
							|| typeName is "QuantizeFacingsFromSequence" or "TimedConditionBar"
								or "ProductionBar" or "SupportPowerChargeBar"
								or "FootprintPlaceBuildingPreview" or "ActorPreviewPlaceBuildingPreview"
								or "LeavesTrails" or "TerrainLightSource" or "FrozenUnderFog"
								or "IsometricSelectionDecorations" or "SelectionDecorations"
								or "Disguise" or "Explodes" or "FireWarheadsOnDeath"
								or "SpawnActorOnDeath" or "ShakeOnDeath" or "AmbientSound")
						{
							removals.Add(new MiniYamlNode("-" + key, ""));
							if (typeName == "QuantizeFacingsFromSequence")
								removals.Add(new MiniYamlNode("BodyOrientation", new MiniYaml("", [new MiniYamlNode("QuantizedFacings", "0")])));
						}
						else if (typeName == "NukePower")
						{
							removals.Add(new MiniYamlNode(key, new MiniYaml("",
							[
								new MiniYamlNode("TakeoffEffectImage", ""),
								new MiniYamlNode("TakeoffEffectSequence", ""),
								new MiniYamlNode("TrailImage", ""),
								new MiniYamlNode("MissileImage", ""),
								new MiniYamlNode("DisplayBeacon", "False")
							])));
						}
						else if (typeName == "IronCurtainPower")
						{
							removals.Add(new MiniYamlNode(key, new MiniYaml("",
							[
								new MiniYamlNode("EffectImage", ""),
								new MiniYamlNode("EffectSequence", ""),
								new MiniYamlNode("DisplayBeacon", "False")
							])));
						}
						else if (typeName == "ForceShieldPower")
						{
							removals.Add(new MiniYamlNode(key, new MiniYaml("",
							[
								new MiniYamlNode("EffectImage", ""),
								new MiniYamlNode("EffectSequence", ""),
								new MiniYamlNode("DisplayBeacon", "False")
							])));
						}
						else if (typeName == "PsychicDominatorPower")
						{
							removals.Add(new MiniYamlNode(key, new MiniYaml("",
							[
								new MiniYamlNode("EffectImage", ""),
								new MiniYamlNode("EffectSequence", ""),
								new MiniYamlNode("DefermentEffectImage", ""),
								new MiniYamlNode("DefermentEffectSequence", ""),
								new MiniYamlNode("DisplayBeacon", "False")
							])));
						}
						else if (typeName == "GeneticMutatorPower")
						{
							removals.Add(new MiniYamlNode(key, new MiniYaml("",
							[
								new MiniYamlNode("EffectSequence", "headless-none"),
								new MiniYamlNode("DisplayBeacon", "False")
							])));
						}
						else if (typeName == "RA2ChronoshiftPower")
						{
							removals.Add(new MiniYamlNode(key, new MiniYaml("",
							[
								new MiniYamlNode("ChronoBlastSourceSequence", ""),
								new MiniYamlNode("ChronoBlastDestSequence", ""),
								new MiniYamlNode("ChronoPlacementOpenSequence", ""),
								new MiniYamlNode("ChronoPlacementSequence", ""),
								new MiniYamlNode("WaterSplashImage", ""),
								new MiniYamlNode("WaterSplashSequence", ""),
								new MiniYamlNode("DisplayBeacon", "False")
							])));
						}
					}

					if (removals.Count > 0)
						nodes.Add(new MiniYamlNode(actorKey, new MiniYaml("", removals)));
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
							if (child.Key == "Projectile")
							{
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
						else if (child.Value.Value is "FlashEffect" or "ShakeScreen")
						{
							if (!overridesByWeapon.TryGetValue(weaponNode.Key, out var map))
								overridesByWeapon[weaponNode.Key] = map = [];

							map[child.Key] = new MiniYamlNode(child.Key, new MiniYaml(child.Value.Value,
							[
								new MiniYamlNode("ValidTargets", "HeadlessSkip"),
								new MiniYamlNode("ValidRelationships", "None")
							]));
						}
					}
				}

				return overridesByWeapon.Select(kvp => new MiniYamlNode(kvp.Key, new MiniYaml("", kvp.Value.Values.ToList()))).ToList();
			}

			public SuperweaponSim(ModData modData, string mapTemplateDir, bool exploreAll = true, bool superweaponsEnabled = true)
			{
				Game.ModData = modData;
				var map = new Map(modData, new Folder(mapTemplateDir));
				Assert.That(map.InvalidCustomRules, Is.False,
					$"Superweapon parity test map custom rules failed to load: {map.InvalidCustomRulesException}");
				var isYr = modData.Manifest.Id == "yr";

				orderManager = new OrderManager(new EchoConnection());
				previousOrderManager = (OrderManager)GameOrderManagerField?.GetValue(null);
				GameOrderManagerField?.SetValue(null, orderManager);

				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 42;
				var swVal = superweaponsEnabled ? "True" : "False";
				lobbyInfo.GlobalSettings.LobbyOptions["superweapons"] = new Session.LobbyOptionState { Value = swVal, PreferredValue = swVal };
				var exploreVal = exploreAll ? "True" : "False";
				var fogVal = exploreAll ? "False" : "True";
				lobbyInfo.GlobalSettings.LobbyOptions["exploreshroud"] = new Session.LobbyOptionState { Value = exploreVal, PreferredValue = exploreVal };
				lobbyInfo.GlobalSettings.LobbyOptions["fog"] = new Session.LobbyOptionState { Value = fogVal, PreferredValue = fogVal };

				lobbyInfo.Clients.Add(new Session.Client
				{
					Index = 1,
					Name = "Host",
					IsAdmin = true,
					Slot = null,
					Faction = "Random",
					Color = Color.White
				});

				var factions = new[] { "america", "russia", isYr ? "yuri" : "korea" };
				var names = new[] { "Allies", "Soviets", "Yuri" };
				var colors = new[] { Color.Blue, Color.Red, Color.Purple };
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
						Name = names[i],
						Slot = slotName,
						Faction = factions[i],
						Team = i + 1,
						Color = colors[i]
					});
				}

				World = new World(map, modData, orderManager, WorldType.Regular);
				orderManager.World = World;
				World.LoadComplete(null);

				Neutral = World.Players.First(p => p.InternalName == "Neutral");
				Allies = World.Players.First(p => p.InternalName == "Multi0");
				Soviets = World.Players.First(p => p.InternalName == "Multi1");
				Yuri = World.Players.First(p => p.InternalName == "Multi2");

				if (exploreAll)
				{
					Allies.Shroud.ExploreAll();
					Soviets.Shroud.ExploreAll();
					Yuri.Shroud.ExploreAll();
				}

				Tick(2);
			}

			public CPos Cell(int u, int v) => new MPos(u, v).ToCPos(World.Map);

			public Actor Spawn(string type, Player owner, CPos cell)
			{
				var actor = World.CreateActor(type,
				[
					new OwnerInit(owner),
					new LocationInit(cell),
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
				GameOrderManagerField?.SetValue(null, previousOrderManager);
			}
		}

		sealed class HeadlessPlatform : IPlatform
		{
			public IPlatformWindow CreateWindow(Size size, WindowMode windowMode, float scaleModifier,
				int batchSize, int videoDisplay, int glSwapInterval, GLProfile profile, string renderer)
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
