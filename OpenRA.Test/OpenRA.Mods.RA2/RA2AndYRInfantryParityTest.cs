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
using OpenRA.Mods.Cnc.Traits.Render;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Projectiles;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.Common.Traits.Sound;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.RA2.Traits.Render;
using OpenRA.Mods.RA2.Traits.Sound;
using OpenRA.Mods.RA2.Traits.SupportPowers;
using OpenRA.Mods.RA2.Warheads;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2AndYRInfantryParityTest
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
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-infantry-parity-test-" + Guid.NewGuid().ToString("N"));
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
			ra2MapTemplateDir = InfantrySim.CreateMapTemplate(ra2ModData, "TEMPERATE");
			Game.ModData = yrModData;
			yrMapTemplateDir = InfantrySim.CreateMapTemplate(yrModData, "DESERT");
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
					// Ignore transient Windows handle cleanup races.
				}
			}
		}

		[TestCase(TestName = "Infantry Rules (RA2): full retail stats, weapons, veterancy, audio, and special mechanics parity")]
		public void AllRA2InfantryRetailRulesParity()
		{
			// 1. GI (e1): deployed defense, uncrushable while deployed, paraE ROF=5, garrison Prone50Percent, GIVoice igimof
			var e1 = ra2Rules.Actors["e1"];
			Assert.That(e1.TraitInfo<HealthInfo>().HP, Is.EqualTo(125));
			Assert.That(e1.TraitInfo<ValuedInfo>().Cost, Is.EqualTo(200));
			Assert.That(e1.TraitInfo<CrushableInfo>().RequiresCondition?.ToString(), Is.EqualTo("undeployed"));
			Assert.That(e1.TraitInfo<GarrisonerInfo>().MuzzleImage, Is.EqualTo("ucflash"));
			Assert.That(e1.TraitInfos<DamageMultiplierInfo>().Any(d => d.InstanceName == "deployed" && d.Modifier == 50), Is.True);
			Assert.That(e1.TraitInfoOrDefault<WithSpriteTurretInfo>(), Is.Not.Null);
			Assert.That(e1.TraitInfoOrDefault<WithTurretDeployAnimationInfo>(), Is.Not.Null);

			Assert.That(ra2Rules.Weapons["parae"].ReloadDelay, Is.EqualTo(5));
			Assert.That(ra2Rules.Weapons["parae"].Range, Is.EqualTo(WDist.FromCells(7)));
			var ra2OccA = ra2Rules.Weapons["alliedoccupyw"].Warheads.OfType<SpreadDamageWarhead>().First();
			var ra2OccS = ra2Rules.Weapons["sovietoccupyw"].Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(ra2OccA.DamageTypes.Contains("Prone50Percent"), Is.True);
			Assert.That(ra2OccS.DamageTypes.Contains("Prone50Percent"), Is.True);

			// 2. Conscript (e2): M1CarbineE ROF=25
			Assert.That(ra2Rules.Weapons["m1carbinee"].ReloadDelay, Is.EqualTo(25));

			// 3. Flak Trooper (flakt): ROF=20, 1-cell splash 20% edge, ExplosionDeath, AA Elite 8 dmg x2
			var flakGround = ra2Rules.Weapons["flakguygun"];
			var flakGroundDam = flakGround.Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(flakGround.ReloadDelay, Is.EqualTo(20));
			Assert.That(flakGroundDam.Range, Is.EqualTo((WDist[])[WDist.Zero, WDist.FromCells(1), new WDist(1025)]));
			Assert.That(flakGroundDam.Falloff, Is.EqualTo((int[])[100, 20, 0]));
			Assert.That(flakGroundDam.DamageTypes.Contains("ExplosionDeath"), Is.True);

			var flakAaE = ra2Rules.Weapons["flakguyaagune"];
			var flakAaEDam = flakAaE.Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(flakAaE.Burst, Is.EqualTo(2));
			Assert.That(flakAaEDam.Damage, Is.EqualTo(8));
			Assert.That(flakAaEDam.DamageTypes.Contains("ExplosionDeath"), Is.True);

			// 4. Elite Tesla Trooper (shk): ElectricBoltE chains via ElectricBounceWarhead
			var boltE = ra2Rules.Weapons["electricbolte"];
			var bounce = boltE.Warheads.OfType<ElectricBounceWarhead>().FirstOrDefault();
			Assert.That(bounce, Is.Not.Null, "Elite Tesla Trooper ElectricBoltE must bounce lightning to nearby targets.");
			Assert.That(bounce.MaxTargets, Is.EqualTo(2));
			Assert.That(bounce.BounceRange, Is.EqualTo(WDist.FromCells(3)));
			Assert.That(bounce.Damage, Is.EqualTo(30));

			// 5. Sniper (snipe): awp ROF=150, NO veteran ROF bonus (100% vet, 60% elite)
			var snipe = ra2Rules.Actors["snipe"];
			Assert.That(ra2Rules.Weapons["awp"].ReloadDelay, Is.EqualTo(150));
			Assert.That(ra2Rules.Weapons["awpe"].ReloadDelay, Is.EqualTo(60));
			Assert.That(snipe.TraitInfos<ReloadDelayMultiplierInfo>().First(t => t.InstanceName == "VETERAN").Modifier, Is.EqualTo(100));
			Assert.That(snipe.TraitInfos<ReloadDelayMultiplierInfo>().First(t => t.InstanceName == "ELITE").Modifier, Is.EqualTo(60));

			// 6. Desolator (deso): fearless (no TakeCover), deployed-shoot pulse animation
			var deso = ra2Rules.Actors["deso"];
			Assert.That(deso.TraitInfoOrDefault<TakeCoverInfo>(), Is.Null, "Desolator has Fearless=yes and must never go prone.");
			var desoPeriodic = deso.TraitInfo<PeriodicExplosionInfo>();
			Assert.That(desoPeriodic.AttackSequence, Is.EqualTo("deployed-shoot"));
			Assert.That(desoPeriodic.BodyName, Is.EqualTo("deployed"));

			// 7. Non-trainable infantry: spy, ivan, civan, terror, dog, engineer
			foreach (var nonTrainable in new[] { "spy", "ivan", "civan", "terror", "dog", "engineer" })
				Assert.That(ra2Rules.Actors[nonTrainable].TraitInfoOrDefault<GainsExperienceInfo>(), Is.Null,
					$"{nonTrainable} has Trainable=no in retail RA2.");

			// 8. Spy disguise sound, Dog ground-only foot locomotor + DogJaw report
			Assert.That(ra2Rules.Actors["spy"].TraitInfo<DisguiseInfo>().DisguiseSounds, Does.Contain("vmirat2a.wav"));
			Assert.That(ra2Rules.Actors["dog"].TraitInfo<MobileInfo>().Locomotor, Is.EqualTo("foot"));
			Assert.That(ra2Rules.Weapons["dogjaw"].Report, Is.EquivalentTo((string[])["idogatta.wav"]));

			// 9. Terrorist: TerrorBomb ROF=10, 2c0 spread, 50% edge falloff
			var terrorBomb = ra2Rules.Weapons["terrorbomb"];
			var terrorDam = terrorBomb.Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(terrorBomb.ReloadDelay, Is.EqualTo(10));
			Assert.That(terrorDam.Range, Is.EqualTo((WDist[])[WDist.Zero, WDist.FromCells(2), new WDist(2049)]));
			Assert.That(terrorDam.Falloff, Is.EqualTo((int[])[100, 50, 0]));

			// 10. Amphibious enter/leave water sounds on SEAL & Tanya; RA2 Tanya mind-controllable, no BuildLimit, no Vet FASTER
			foreach (var swimmer in new[] { "ghost", "tany" })
			{
				var waterSound = ra2Rules.Actors[swimmer].TraitInfos<WithConditionSoundInfo>().FirstOrDefault(s => s.InstanceName == "Water");
				Assert.That(waterSound, Is.Not.Null, $"{swimmer} must have amphibious enter/leave water sound.");
				Assert.That(waterSound.EnabledSounds, Does.Contain("gexpwasa.wav"));
				Assert.That(waterSound.DisabledSounds, Does.Contain("vnavupa.wav"));
			}

			var ra2Tany = ra2Rules.Actors["tany"];
			Assert.That(ra2Tany.TraitInfoOrDefault<MindControllableInfo>(), Is.Not.Null, "Classic RA2 Tanya is mind-controllable.");
			Assert.That(ra2Tany.TraitInfo<BuildableInfo>().BuildLimit, Is.EqualTo(0), "Classic RA2 Tanya has no BuildLimit.");
			Assert.That(ra2Tany.TraitInfos<SpeedMultiplierInfo>().Any(s => s.InstanceName is "VETERAN" or "ELITE"), Is.False,
				"Tanya has no FASTER veterancy ability.");

			// 11. Chrono Legionnaire & Chrono Ivan speeds; Chrono Commando ChronoMP5 + voice announcement
			Assert.That(ra2Rules.Actors["cleg"].TraitInfo<MobileInfo>().Speed, Is.EqualTo(75));
			Assert.That(ra2Rules.Actors["civan"].TraitInfo<MobileInfo>().Speed, Is.EqualTo(90));
			var ccomand = ra2Rules.Actors["ccomand"];
			Assert.That(ccomand.TraitInfos<ArmamentInfo>().Any(a => a.Weapon == "ChronoMP5"), Is.True);
			Assert.That(ccomand.TraitInfoOrDefault<VoiceAnnouncementInfo>()?.Voice, Is.EqualTo("Build"));
			Assert.That(ccomand.TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo("ChronoCommandoVoice"));
			var chronoMp5Dam = ra2Rules.Weapons["chronomp5"].Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(chronoMp5Dam.Versus["Plate"], Is.EqualTo(75));
			Assert.That(chronoMp5Dam.Versus["Drone"], Is.EqualTo(75));

			// 12. Yuri PsiWave ROF=50, Falloff=100,85; IFV transform sound & RA2 IFV weapons
			Assert.That(ra2Rules.Weapons["psiwave"].ReloadDelay, Is.EqualTo(50));
			Assert.That(ra2Rules.Weapons["psiwave"].Warheads.OfType<SpreadDamageWarhead>().First().Falloff, Is.EqualTo((int[])[100, 85]));

			var fvSound = ra2Rules.Actors["fv"].TraitInfoOrDefault<WithCargoSoundInfo>();
			Assert.That(fvSound, Is.Not.Null);
			Assert.That(fvSound.EnterSounds, Does.Contain("vifvtran.wav"));
			Assert.That(fvSound.ExitSounds, Does.Contain("vifvtran.wav"));
			Assert.That(ra2Rules.Weapons["crm60"].Warheads.OfType<SpreadDamageWarhead>().First().DamageTypes.Contains("Prone50Percent"), Is.True);
			Assert.That(ra2Rules.Weapons["crmp5"].Warheads.OfType<SpreadDamageWarhead>().First().Versus["None"], Is.EqualTo(100));
			var ra2CrNuke = ra2Rules.Weapons["crnuke"].Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(ra2CrNuke.Damage, Is.EqualTo(600));
			Assert.That(ra2CrNuke.Versus["Wood"], Is.EqualTo(100));
			Assert.That(ra2CrNuke.DamageTypes.Contains("FlameDeath"), Is.True);
		}

		[TestCase(TestName = "Infantry Rules (YR): full retail YR infantry stats, visuals, death animations, audio, and balance parity")]
		public void AllYRInfantryRetailRulesParity()
		{
			// 1. Guardian GI (ggi): full deployed visuals/turret/animations, 50% deployed damage, Speed 45, Soylent 150, deploy sound & voice
			var ggi = yrRules.Actors["ggi"];
			Assert.That(ggi.TraitInfo<MobileInfo>().Speed, Is.EqualTo(45));
			Assert.That(ggi.TraitInfo<GrindableInfo>().CustomRefundValue, Is.EqualTo(150));
			Assert.That(ggi.TraitInfos<DamageMultiplierInfo>().Any(d => d.InstanceName == "deployed" && d.Modifier == 50), Is.True);
			Assert.That(ggi.TraitInfoOrDefault<WithSpriteTurretInfo>()?.Sequence, Is.EqualTo("deployed"));
			Assert.That(ggi.TraitInfoOrDefault<WithTurretDeployAnimationInfo>(), Is.Not.Null);
			var ggiAttackAnims = ggi.TraitInfos<WithTurretAttackAnimationInfo>().ToList();
			Assert.That(ggiAttackAnims.Any(a => a.Armament == "deployed" && a.Sequence == "shoot-deployed"), Is.True);
			Assert.That(ggiAttackAnims.Any(a => a.Armament == "deployed-elite" && a.Sequence == "shoot-deployed"), Is.True);
			var ggiDeploy = ggi.TraitInfo<GrantConditionOnDeployInfo>();
			Assert.That(ggiDeploy.DeploySounds, Does.Contain("iggidepa.wav"));
			Assert.That(ggiDeploy.Voice, Is.EqualTo("Deploy"));
			Assert.That(yrRules.Weapons["guardianmissile"].Report, Does.Contain("iggiat2a.wav").And.Contain("iggiat2b.wav"));

			// 2. YR GI, Conscript, & Initiate garrison upgrades + occupant-specific muzzle images + YR SSA/SA balance
			var yrE1 = yrRules.Actors["e1"];
			Assert.That(yrE1.TraitInfos<CrushableInfo>().Any(c => c.CrushClasses.Contains("heavyinfantry")), Is.True);
			Assert.That(yrE1.TraitInfos<ArmamentInfo>().Any(a => a.Weapon == "AlliedOccupyWE"), Is.True);
			var yrE2 = yrRules.Actors["e2"];
			Assert.That(yrE2.TraitInfo<GarrisonerInfo>().MuzzleImage, Is.EqualTo("uccons"));
			Assert.That(yrE2.TraitInfos<ArmamentInfo>().Any(a => a.Weapon == "SovietOccupyWE"), Is.True);
			var yrInit = yrRules.Actors["init"];
			Assert.That(yrInit.TraitInfo<GarrisonerInfo>().MuzzleImage, Is.EqualTo("ucinit"));

			Assert.That(yrRules.Weapons["alliedoccupyw"].Range, Is.EqualTo(WDist.FromCells(6)));
			Assert.That(yrRules.Weapons["alliedoccupywe"].Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(40));
			Assert.That(yrRules.Weapons["sovietoccupyw"].Range, Is.EqualTo(WDist.FromCells(6)));
			Assert.That(yrRules.Weapons["sovietoccupywe"].Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(30));
			Assert.That(yrRules.Weapons["yurioccupyw"].Warheads.OfType<SpreadDamageWarhead>().First().DamageTypes.Contains("Prone50Percent"), Is.True);
			Assert.That(yrRules.Weapons["psychicjab"].Warheads.OfType<CreateEffectWarhead>().First().Image, Is.EqualTo("largefire"));

			Assert.That(yrRules.Weapons["m60"].Warheads.OfType<SpreadDamageWarhead>().First().Versus["Plate"], Is.EqualTo(80));
			Assert.That(yrRules.Weapons["m1carbine"].Warheads.OfType<SpreadDamageWarhead>().First().Versus["Plate"], Is.EqualTo(80));
			var yrParaE = yrRules.Weapons["parae"];
			var yrParaEDam = yrParaE.Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(yrParaE.ReloadDelay, Is.EqualTo(15));
			Assert.That(yrParaE.Range, Is.EqualTo(WDist.FromCells(6)));
			Assert.That(yrParaEDam.Versus["Plate"], Is.EqualTo(100));
			Assert.That(yrParaEDam.DamageTypes.Contains("Prone80Percent"), Is.True);

			// 3. YR Flak Trooper & IFV FlakTWH overrides
			var yrFlak = yrRules.Weapons["flakguygun"].Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(yrFlak.Versus["Flak"], Is.EqualTo(125));
			Assert.That(yrFlak.Versus["Plate"], Is.EqualTo(100));
			Assert.That(yrFlak.Falloff, Is.EqualTo((int[])[100, 100, 0]));

			// 4. YR Tanya Prime: immune to mind control, BuildLimit=1, TanyaPrimeVoice, DoublePistolsE ROF=10 & HollowPoint2
			var yrTany = yrRules.Actors["tany"];
			Assert.That(yrTany.TraitInfoOrDefault<MindControllableInfo>(), Is.Null, "YR Tanya must be ImmuneToPsionics=yes.");
			Assert.That(yrTany.TraitInfo<BuildableInfo>().BuildLimit, Is.EqualTo(1));
			Assert.That(yrTany.TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo("TanyaPrimeVoice"));
			Assert.That(yrRules.Weapons["doublepistols"].ReloadDelay, Is.EqualTo(5));
			Assert.That(yrRules.Weapons["doublepistols"].Warheads.OfType<SpreadDamageWarhead>().First().Versus["None"], Is.EqualTo(100));
			Assert.That(yrRules.Weapons["doublepistolse"].ReloadDelay, Is.EqualTo(10));
			Assert.That(yrRules.Weapons["doublepistolse"].Warheads.OfType<SpreadDamageWarhead>().First().Versus["None"], Is.EqualTo(100));

			// 5. Boris: Build announcement, no FASTER veterancy, secondary flare pose, house-colored laser designator
			var boris = yrRules.Actors["boris"];
			Assert.That(boris.TraitInfoOrDefault<VoiceAnnouncementInfo>()?.Voice, Is.EqualTo("Build"));
			Assert.That(boris.TraitInfos<SpeedMultiplierInfo>().Any(s => s.InstanceName is "VETERAN" or "ELITE"), Is.False);
			Assert.That(boris.TraitInfo<WithInfantryBodyInfo>().AttackSequences["secondary"], Does.Contain("flare"));
			Assert.That(((LaserZapInfo)yrRules.Weapons["borisflare"].Projectile).UsePlayerColor, Is.True);

			// 6. Brute: dual attack animations (shoot / smash), BruteDeath (die10), BruteSmash range 1.1
			var brute = yrRules.Actors["brute"];
			var bruteBody = brute.TraitInfo<WithInfantryBodyInfo>();
			Assert.That(bruteBody.AttackSequences["primary"], Does.Contain("shoot"));
			Assert.That(bruteBody.AttackSequences["secondary"], Does.Contain("smash"));
			Assert.That(yrRules.Weapons["brutepunch"].Warheads.OfType<SpreadDamageWarhead>().First().DamageTypes.Contains("BruteDeath"), Is.True);
			Assert.That(yrRules.Weapons["brutesmash"].Warheads.OfType<SpreadDamageWarhead>().First().DamageTypes.Contains("BruteDeath"), Is.True);
			Assert.That(yrRules.Weapons["brutesmash"].Range, Is.EqualTo(new WDist(1126)));

			// 7. Virus & VirusCloud: no Veteran ROF, VirusDeath, Prone300Percent, swirling txgasg cloud, chain-reaction spawn
			var virus = yrRules.Actors["virus"];
			Assert.That(virus.TraitInfos<ReloadDelayMultiplierInfo>().First(t => t.InstanceName == "VETERAN").Modifier, Is.EqualTo(100));
			Assert.That(yrRules.Weapons["virusgun"].Warheads.OfType<SpreadDamageWarhead>().First().DamageTypes.Contains("VirusDeath"), Is.True);
			var virusCloud = yrRules.Actors["viruscloud"];
			Assert.That(virusCloud.TraitInfo<RenderSpritesInfo>().Image, Is.EqualTo("txgasg"));
			Assert.That(virusCloud.TraitInfoOrDefault<WithSpriteBodyInfo>(), Is.Not.Null);
			Assert.That(virusCloud.TraitInfos<WithIdleOverlayInfo>().Count, Is.EqualTo(2));

			var e1VirusTint = yrE1.TraitInfos<DamagedByTintedCellsInfo>().First(t => t.LayerName == "virus");
			Assert.That(e1VirusTint.DamageTypes.Contains("VirusDeath"), Is.True);
			Assert.That(e1VirusTint.DamageTypes.Contains("Prone300Percent"), Is.True);
			Assert.That(e1VirusTint.SpawnActorOnKill, Is.EqualTo("viruscloud"));
			Assert.That(yrE1.TraitInfo<TakeCoverInfo>().DamageModifiers["Prone300Percent"], Is.EqualTo(300));

			// 8. Yuri Prime (YR): Build announcement, hover loop sound, water wake, no DetectDisguise
			var yrYuriPr = yrRules.Actors["yuripr"];
			Assert.That(yrYuriPr.TraitInfoOrDefault<VoiceAnnouncementInfo>()?.Voice, Is.EqualTo("Build"));
			Assert.That(yrYuriPr.TraitInfos<AmbientSoundInfo>().Any(s => s.SoundFiles.Contains("iyuplo2a.wav")), Is.True);
			Assert.That(yrYuriPr.TraitInfoOrDefault<LeavesTrailsInfo>(), Is.Not.Null);
			Assert.That(yrYuriPr.TraitInfoOrDefault<IgnoresDisguiseInfo>(), Is.Null, "Retail YR YURIPR does not have DetectDisguise=yes.");

			// 9. Yuri Engineer, Lunar Infantry (jumpjet + husk + Soylent 250), Chrono Ivan (Soylent 500 + YR 450 dmg)
			Assert.That(yrRules.Actors["yengineer"].TraitInfo<VoicedInfo>().VoiceSet, Is.EqualTo("YuriEngineerVoice"));

			var lunr = yrRules.Actors["lunr"];
			var lunrAir = lunr.TraitInfoOrDefault<AircraftInfo>();
			Assert.That(lunrAir, Is.Not.Null, "Lunar Infantry must be a JumpJet flying unit.");
			Assert.That(lunrAir.Speed, Is.EqualTo(135));
			Assert.That(lunrAir.CanHover, Is.True);
			Assert.That(lunrAir.CanForceLand, Is.False);
			Assert.That(lunr.TraitInfo<GrindableInfo>().CustomRefundValue, Is.EqualTo(250));
			Assert.That(lunr.TraitInfo<SpawnActorOnDeathInfo>().Actor, Is.EqualTo("lunr.husk"));
			Assert.That(yrRules.Actors.ContainsKey("lunr.husk"), Is.True);

			Assert.That(yrRules.Actors["civan"].TraitInfo<GrindableInfo>().CustomRefundValue, Is.EqualTo(500));
			Assert.That(yrRules.Weapons["ivanbombexplosion"].Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(450));

			// 10. YR IFV modes & turrets + Genetic Mutator GENDEATH/sgenon.wav
			var yrFv = yrRules.Actors["fv"];
			var yrFvCargo = yrFv.TraitInfo<CargoInfo>();
			Assert.That(yrFvCargo.PassengerConditions.ContainsKey("slav"), Is.False);
			Assert.That(yrFvCargo.PassengerConditions.ContainsKey("lunr"), Is.False);
			var fvHitechTurret = yrFv.TraitInfos<WithVoxelTurretInfo>().First(t => t.InstanceName == "hitech");
			Assert.That(fvHitechTurret.RequiresCondition.ToString(), Does.Contain("ifv-ggi").And.Contain("ifv-virus"));
			var fvMgTurret = yrFv.TraitInfos<WithVoxelTurretInfo>().First(t => t.InstanceName == "mg");
			Assert.That(fvMgTurret.RequiresCondition.ToString(), Does.Not.Contain("ifv-virus"));

			Assert.That(yrRules.Weapons["crmp5"].ReloadDelay, Is.EqualTo(10));
			Assert.That(yrRules.Weapons["crmp5"].Range, Is.EqualTo(WDist.FromCells(7)));
			Assert.That(yrRules.Weapons["crelectricbolt"].ReloadDelay, Is.EqualTo(45));
			Assert.That(yrRules.Weapons["crm60"].Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(25));
			Assert.That(yrRules.Weapons["crnuke"].Warheads.OfType<SpreadDamageWarhead>().First().Versus["Wood"], Is.EqualTo(60));
			Assert.That(yrRules.Weapons["crnuke"].Warheads.OfType<CreateEffectWarhead>().First().Explosions, Does.Contain("terrorist_explosion"));

			var mutPower = yrRules.Actors["yagntc"].TraitInfo<GeneticMutatorPowerInfo>();
			Assert.That(mutPower.EffectImage, Is.EqualTo("gendeath"));
			Assert.That(mutPower.OnFireSound, Is.EqualTo("sgenon.wav"));
		}

		[TestCase(TestName = "Simulation (RA2): Elite Tesla Trooper ElectricBoltE chains lightning to 2 nearby enemies without hitting allies")]
		public void Sim_EliteTeslaTrooperChainLightningBounce()
		{
			using var sim = new InfantrySim(ra2ModData, ra2MapTemplateDir);

			var shk = sim.Spawn("shk", sim.Soviets, sim.Cell(6, 10));
			var allyNear = sim.Spawn("e2", sim.Soviets, sim.Cell(9, 12));
			var primaryEnemy = sim.Spawn("mtnk", sim.Allies, sim.Cell(10, 10));
			var bounce1 = sim.Spawn("e1", sim.Allies, sim.Cell(11, 10));
			var bounce2 = sim.Spawn("e1", sim.Allies, sim.Cell(10, 11));
			var farEnemy = sim.Spawn("e1", sim.Allies, sim.Cell(16, 10));

			foreach (var a in new[] { shk, allyNear, primaryEnemy, bounce1, bounce2, farEnemy })
				a.TraitOrDefault<AutoTarget>()?.SetStance(a, UnitStance.HoldFire);

			var hpPrimary0 = primaryEnemy.Trait<IHealth>().HP;
			var hpBounce10 = bounce1.Trait<IHealth>().HP;
			var hpBounce20 = bounce2.Trait<IHealth>().HP;
			var hpAlly0 = allyNear.Trait<IHealth>().HP;
			var hpFar0 = farEnemy.Trait<IHealth>().HP;

			var boltE = sim.World.Map.Rules.Weapons["electricbolte"];
			InfantrySim.FireWeaponAt(boltE, shk, primaryEnemy);
			sim.Tick(2);

			Assert.That(primaryEnemy.Trait<IHealth>().HP, Is.LessThan(hpPrimary0), "Primary enemy must take ElectricBoltE direct hit.");
			Assert.That(bounce1.Trait<IHealth>().HP, Is.LessThan(hpBounce10), "Nearby enemy 1 within 3c0 must take ElectricBounce lightning damage.");
			Assert.That(bounce2.Trait<IHealth>().HP, Is.LessThan(hpBounce20), "Nearby enemy 2 within 3c0 must take ElectricBounce lightning damage.");
			Assert.That(allyNear.Trait<IHealth>().HP, Is.EqualTo(hpAlly0), "Friendly units must not be struck by ElectricBounce.");
			Assert.That(farEnemy.Trait<IHealth>().HP, Is.EqualTo(hpFar0), "Enemies beyond 3c0 BounceRange must not be hit.");
		}

		[TestCase(TestName = "Simulation (YR): Virus gas kills chain-spawn secondary viruscloud while Virus stays poison-immune")]
		public void Sim_VirusGasChainReactionAndPoisonImmunity()
		{
			using var sim = new InfantrySim(yrModData, yrMapTemplateDir);

			var virus = sim.Spawn("virus", sim.Yuri, sim.Cell(10, 10));
			var victim1 = sim.Spawn("e1", sim.Allies, sim.Cell(10, 10));
			var bystander = sim.Spawn("e1", sim.Allies, sim.Cell(11, 10));
			foreach (var a in new[] { virus, victim1, bystander })
				a.TraitOrDefault<AutoTarget>()?.SetStance(a, UnitStance.HoldFire);

			// 1. Direct Virusgun kill on victim1 spawns first viruscloud
			InfantrySim.FireWeaponAt(sim.World.Map.Rules.Weapons["virusgun"], virus, victim1);
			sim.Tick(3);
			Assert.That(victim1.IsDead, Is.True);
			var cloudsAfterFirstKill = sim.World.Actors.Count(a => a.Info.Name == "viruscloud" && !a.Disposed);
			Assert.That(cloudsAfterFirstKill, Is.EqualTo(1), "Direct Virusgun kill must spawn initial viruscloud.");

			// 2. Bystander GI standing in the toxic gas cloud dies from VirusDeath and chain-spawns a SECOND viruscloud!
			var virusHp0 = virus.Trait<IHealth>().HP;
			for (var t = 0; t < 140 && !bystander.IsDead; t++)
				sim.Tick(1);
			sim.Tick(2);

			Assert.That(bystander.IsDead, Is.True, "Enemy infantry standing inside viruscloud must die to toxic gas.");
			var cloudsAfterChainKill = sim.World.Actors.Count(a => a.Info.Name == "viruscloud" && !a.Disposed);
			Assert.That(cloudsAfterChainKill, Is.GreaterThanOrEqualTo(2),
				"Infantry killed by virus gas must chain-spawn a secondary viruscloud (retail VIRUSD SpawnsParticle).");
			Assert.That(virus.Trait<IHealth>().HP, Is.EqualTo(virusHp0),
				"Virus sniper standing inside toxic gas must remain 100% immune to poison.");
		}

		[TestCase(TestName = "Simulation (YR): Deployed GI & GGI take 50% damage, resist tank crush, and get crushed by Battle Fortress")]
		public void Sim_DeployedGIAndGGIDefenseAndCrushParity()
		{
			using var sim = new InfantrySim(yrModData, yrMapTemplateDir);

			var giUndeployed = sim.Spawn("e1", sim.Allies, sim.Cell(6, 10));
			var giDeployed = sim.Spawn("e1", sim.Allies, sim.Cell(8, 10));
			var ggiUndeployed = sim.Spawn("ggi", sim.Allies, sim.Cell(6, 12));
			var ggiDeployed = sim.Spawn("ggi", sim.Allies, sim.Cell(8, 12));
			var attacker = sim.Spawn("e2", sim.Soviets, sim.Cell(14, 14));

			giDeployed.Trait<GrantConditionOnDeploy>().Deploy();
			ggiDeployed.Trait<GrantConditionOnDeploy>().Deploy();
			sim.Tick(20);

			// 1. Deployed GI and GGI both take 50% damage compared to undeployed
			giUndeployed.InflictDamage(attacker, new Damage(40));
			giDeployed.InflictDamage(attacker, new Damage(40));
			ggiUndeployed.InflictDamage(attacker, new Damage(40));
			ggiDeployed.InflictDamage(attacker, new Damage(40));

			Assert.That(giUndeployed.Trait<IHealth>().MaxHP - giUndeployed.Trait<IHealth>().HP, Is.EqualTo(40));
			Assert.That(giDeployed.Trait<IHealth>().MaxHP - giDeployed.Trait<IHealth>().HP, Is.EqualTo(20),
				"Deployed GI must take 50% damage.");
			Assert.That(ggiUndeployed.Trait<IHealth>().MaxHP - ggiUndeployed.Trait<IHealth>().HP, Is.EqualTo(40));
			Assert.That(ggiDeployed.Trait<IHealth>().MaxHP - ggiDeployed.Trait<IHealth>().HP, Is.EqualTo(20),
				"Deployed Guardian GI must take 50% damage.");

			// 2. Deployed GI & GGI are uncrushable by standard tanks (heavytracked) but crushable by Battle Fortress (omnicrusher)
			var mtnk = sim.Spawn("mtnk", sim.Soviets, sim.Cell(12, 10));
			var bfrt = sim.Spawn("bfrt", sim.Soviets, sim.Cell(12, 12));
			var mtnkCrushes = mtnk.Trait<Mobile>().Locomotor.Info.Crushes;
			var bfrtCrushes = bfrt.Trait<Mobile>().Locomotor.Info.Crushes;

			foreach (var deployed in new[] { giDeployed, ggiDeployed })
			{
				var canMtnkCrush = deployed.TraitsImplementing<ICrushable>().Any(c => c.CrushableBy(deployed, mtnk, mtnkCrushes));
				var canBfrtCrush = deployed.TraitsImplementing<ICrushable>().Any(c => c.CrushableBy(deployed, bfrt, bfrtCrushes));
				Assert.That(canMtnkCrush, Is.False, $"{deployed.Info.Name} must not be crushable by Grizzly Tank while deployed.");
				Assert.That(canBfrtCrush, Is.True, $"{deployed.Info.Name} must still be crushable by Battle Fortress (OmniCrusher).");
			}
		}

		[TestCase(TestName = "Simulation (YR): Elite GI/Conscript garrison weapons, Grinder Soylent refunds, and Lunar Infantry jumpjet flight/husk")]
		public void Sim_EliteGarrisonGrinderSoylentAndLunarJumpjet()
		{
			using var sim = new InfantrySim(yrModData, yrMapTemplateDir);

			// 1. Elite GI and Elite Conscript use AlliedOccupyWE (40 dmg) and SovietOccupyWE (30 dmg) inside garrison
			var houseA = sim.Spawn("cahse07", sim.Neutral, sim.Cell(6, 6));
			var eliteGi = sim.Spawn("e1", sim.Allies, sim.Cell(5, 6));
			eliteGi.Trait<GainsExperience>().GiveLevels(2, true);
			sim.Tick(2);
			Assert.That(houseA.Trait<Garrisonable>().Enter(eliteGi), Is.True);
			sim.Tick(1);
			var activeGiGarrisonWeapon = eliteGi.TraitsImplementing<Armament>()
				.First(a => a.Info.Name == "garrison" && !a.IsTraitDisabled).Info.Weapon;
			Assert.That(activeGiGarrisonWeapon, Is.EqualTo("AlliedOccupyWE"));

			var houseS = sim.Spawn("cahse07", sim.Neutral, sim.Cell(14, 6));
			var eliteConscript = sim.Spawn("e2", sim.Soviets, sim.Cell(13, 6));
			eliteConscript.Trait<GainsExperience>().GiveLevels(2, true);
			sim.Tick(2);
			Assert.That(houseS.Trait<Garrisonable>().Enter(eliteConscript), Is.True);
			sim.Tick(1);
			var activeConscriptGarrisonWeapon = eliteConscript.TraitsImplementing<Armament>()
				.First(a => a.Info.Name == "garrison" && !a.IsTraitDisabled).Info.Weapon;
			Assert.That(activeConscriptGarrisonWeapon, Is.EqualTo("SovietOccupyWE"));

			// 2. Grinder exact retail Soylent refunds: ggi=150, civan=500, lunr=250
			var grinder = sim.Spawn("yagrnd", sim.Yuri, sim.Cell(6, 16));
			var yuriRes = sim.Yuri.PlayerActor.Trait<PlayerResources>();
			foreach (var (actorType, expectedSoylent) in new[] { ("ggi", 150), ("civan", 500), ("lunr", 250) })
			{
				var unit = sim.Spawn(actorType, sim.Yuri, sim.Cell(5, 16));
				var before = yuriRes.Cash;
				var refund = grinder.Trait<Grinder>().GrindUnit(grinder, unit);
				sim.Tick(2);
				Assert.That(refund, Is.EqualTo(expectedSoylent), $"Grinder Soylent for {actorType} must equal retail ${expectedSoylent}.");
				Assert.That(yuriRes.Cash, Is.EqualTo(before + expectedSoylent));
			}

			// 3. Lunar Infantry climbs to jumpjet cruise altitude, fires LunarLaser, and spawns crashing lunr.husk on death
			var lunr = sim.Spawn("lunr", sim.Soviets, sim.Cell(16, 16));
			InfantrySim.IssueOrder(new Order("Move", lunr, Target.FromCell(sim.World, sim.Cell(16, 14)), false));
			sim.Tick(70);
			Assert.That(sim.World.Map.DistanceAboveTerrain(lunr.CenterPosition).Length, Is.GreaterThanOrEqualTo(2500),
				"Lunar Infantry must climb to retail jumpjet cruise altitude.");

			var enemy = sim.Spawn("mtnk", sim.Allies, sim.Cell(19, 14));
			enemy.Trait<AutoTarget>().SetStance(enemy, UnitStance.HoldFire);
			var enemyHp0 = enemy.Trait<IHealth>().HP;
			InfantrySim.IssueOrder(new Order("Attack", lunr, Target.FromActor(enemy), false));
			for (var t = 0; t < 60 && enemy.Trait<IHealth>().HP == enemyHp0; t++)
				sim.Tick(1);
			Assert.That(enemy.Trait<IHealth>().HP, Is.LessThan(enemyHp0), "Airborne Lunar Infantry must damage enemy targets with LunarLaser.");

			lunr.Kill(enemy);
			sim.Tick(2);
			Assert.That(sim.World.Actors.Any(a => a.Info.Name == "lunr.husk" && !a.Disposed), Is.True,
				"Destroyed airborne Lunar Infantry must spawn crashing lunr.husk.");
		}

		sealed class InfantrySim : IDisposable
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

			public static string CreateMapTemplate(ModData modData, string tileset)
			{
				var tempDir = Path.Combine(Path.GetTempPath(), "nura2-infantry-sim-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(tempDir);

				var terrainInfo = modData.DefaultTerrainInfo[tileset];
				var map = new Map(modData, terrainInfo, new Size(28, 28));
				map.SetBounds(new PPos(1, 1), new PPos(26, 26));

				foreach (var cell in map.AllCells)
					map.Tiles[cell] = new TerrainTile(0, 0);

				var spawn0 = new MPos(6, 8).ToCPos(map);
				var spawn1 = new MPos(20, 8).ToCPos(map);
				var spawn2 = new MPos(14, 22).ToCPos(map);

				var playersYaml = modData.Manifest.Id == "yr"
					? HeadlessPlayersYaml
					: HeadlessPlayersYaml.Replace("Faction: yuri", "Faction: russia");

				map.PlayerDefinitions = MiniYaml.FromString(playersYaml, "infantry-test-players").ToList();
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
					"e1", "e2", "shk", "ggi", "virus", "viruscloud", "civan", "lunr", "lunr.husk",
					"mtnk", "bfrt", "cahse07", "yagrnd"
				};

				nodes.Add(new MiniYamlNode("^ExistsInWorld", new MiniYaml("", [new MiniYamlNode("-RenderDebugState", "")])));
				nodes.Add(new MiniYamlNode("^GainsExperience", new MiniYaml("",
				[
					new MiniYamlNode("GainsExperience", new MiniYaml("", [new MiniYamlNode("-LevelUpImage", "")]))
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

							if (typeName == "SpawnActorOnDeath" && actorName == "lunr")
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
									or "SpawnActorOnDeath" or "CashTrickler" or "GivesCashOnCapture"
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

			public InfantrySim(ModData modData, string mapTemplateDir)
			{
				Game.ModData = modData;
				var reloaded = new Map(modData, new Folder(mapTemplateDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Headless infantry test map custom rules failed to load: {reloaded.InvalidCustomRulesException}");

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
				var actor = World.CreateActor(actorType,
				[
					new OwnerInit(owner),
					new FactionInit(owner.Faction.InternalName),
					new LocationInit(cell),
					new FacingInit(WAngle.Zero)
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

			public static void FireWeaponAt(WeaponInfo weapon, Actor attacker, Actor target)
			{
				var t = Target.FromActor(target);
				weapon.Impact(t, new WarheadArgs
				{
					Weapon = weapon,
					Source = attacker.CenterPosition,
					SourceActor = attacker,
					WeaponTarget = t,
					ImpactPosition = target.CenterPosition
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
