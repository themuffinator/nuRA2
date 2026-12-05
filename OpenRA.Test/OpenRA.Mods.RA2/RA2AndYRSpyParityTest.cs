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
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2AndYRSpyParityTest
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
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-spy-parity-support-" + Guid.NewGuid().ToString("N"));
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

			var modSearchPaths = new[] { Path.Combine(engineDir, "mods") };
			var mods = new InstalledMods(modSearchPaths, []);
			Assert.That(mods.ContainsKey("ra2"), Is.True);
			Assert.That(mods.ContainsKey("yr"), Is.True);

			ra2ModData = new ModData(mods["ra2"], mods);
			Game.ModData = ra2ModData;
			ra2ModData.GetOrCreate<DefaultPlayer>();
			OpenRA.Widgets.ChromeMetrics.Initialize(ra2ModData);
			ra2ModData.MapCache.LoadMaps(ra2ModData);
			Game.Sound.Initialize(ra2ModData.SoundLoaders, ra2ModData.DefaultFileSystem);
			ra2Rules = ra2ModData.DefaultRules;
			ra2MapTemplateDir = SpyParitySim.CreateMapTemplate(ra2ModData, "TEMPERATE");

			yrModData = new ModData(mods["yr"], mods);
			Game.ModData = yrModData;
			yrModData.GetOrCreate<DefaultPlayer>();
			OpenRA.Widgets.ChromeMetrics.Initialize(yrModData);
			yrModData.MapCache.LoadMaps(yrModData);
			Game.Sound.Initialize(yrModData.SoundLoaders, yrModData.DefaultFileSystem);
			yrRules = yrModData.DefaultRules;
			yrMapTemplateDir = SpyParitySim.CreateMapTemplate(yrModData, "DESERT");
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
				if (!string.IsNullOrEmpty(ra2MapTemplateDir) && Directory.Exists(ra2MapTemplateDir))
					Directory.Delete(ra2MapTemplateDir, true);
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

				dir = Directory.GetParent(dir)?.FullName;
			}

			return null;
		}

		[TestCase(TestName = "Rules: RA2 & YR Spy stats, PermaDisguise, AttackCursorOnDisguise, MindControl, audio, and NotHuman exclusion")]
		public void Rules_SpyStatsDisguiseAndDetectors()
		{
			foreach (var (label, rules, isYr) in new[] { ("RA2", ra2Rules, false), ("YR", yrRules, true) })
			{
				var spy = rules.Actors["spy"];
				Assert.That(spy.TraitInfo<HealthInfo>().HP, Is.EqualTo(100), $"{label} Spy HP");
				Assert.That(spy.TraitInfo<ArmorInfo>().Type, Is.EqualTo("Flak"), $"{label} Spy Armor");
				Assert.That(spy.TraitInfo<ValuedInfo>().Cost, Is.EqualTo(1000), $"{label} Spy Cost");
				Assert.That(spy.TraitInfo<MobileInfo>().Speed, Is.EqualTo(60), $"{label} Spy Speed");
				Assert.That(spy.TraitInfo<RevealsShroudInfo>().Range, Is.EqualTo(WDist.FromCells(9)), $"{label} Spy Sight");
				Assert.That(spy.TraitInfo<PassengerInfo>().CustomPipType, Is.EqualTo("blue"), $"{label} Spy retail Pip=blue");
				Assert.That(spy.HasTraitInfo<GainsExperienceInfo>(), Is.False, $"{label} Spy retail Trainable=no");
				Assert.That(spy.HasTraitInfo<ProducibleWithLevelInfo>(), Is.False, $"{label} Spy must not gain Barracks infiltration rank");
				Assert.That(spy.HasTraitInfo<AttackMoveInfo>(), Is.False, $"{label} Spy retail PreventAttackMove=yes");
				Assert.That(spy.HasTraitInfo<GuardInfo>(), Is.False, $"{label} Spy retail CanPassiveAcquire=no");
				Assert.That(spy.HasTraitInfo<MindControllableInfo>(), Is.True, $"{label} Spy must be mind-controllable");
				Assert.That(spy.TraitInfoOrDefault<VoiceAnnouncementInfo>()?.Voice, Is.EqualTo("Build"), $"{label} Spy must announce SpyCreated");

				var disguise = spy.TraitInfo<DisguiseInfo>();
				Assert.That(disguise.Cursor, Is.EqualTo("disguise"), $"{label} Spy disguise cursor");
				Assert.That(disguise.Voice, Is.EqualTo("Attack"), $"{label} Spy disguise voice (SpyAttackCommand)");
				Assert.That(disguise.DisguiseSounds, Does.Contain("vmirat2a.wav"), $"{label} Spy disguise sound (SpyAttack)");
				Assert.That(disguise.DisguisedAlpha, Is.EqualTo(0.55f).Within(0.01f), $"{label} Spy owner translucent alpha");
				Assert.That(disguise.ShowRealTooltipToAllies, Is.True, $"{label} Spy owner tooltip parity");
				Assert.That(disguise.AttackCursorOnDisguise, Is.EqualTo(isYr), $"{label} Spy AttackCursorOnDisguise parity");
				Assert.That(disguise.DefaultDisguiseActors["america"], Is.EqualTo("e1"), $"{label} Allied PermaDisguise=E1");
				Assert.That(disguise.DefaultDisguiseActors["russia"], Is.EqualTo("e2"), $"{label} Soviet PermaDisguise=E2");
				if (isYr)
					Assert.That(disguise.DefaultDisguiseActors["yuri"], Is.EqualTo("init"), "YR Yuri PermaDisguise=INIT");

				var infiltrates = spy.TraitInfo<InfiltratesInfo>();
				Assert.That(infiltrates.Voice, Is.EqualTo("SpecialAttack"), $"{label} Spy infiltrate voice (SpySpecialAttack)");
				Assert.That(infiltrates.ValidRelationships, Is.EqualTo(PlayerRelationship.Enemy), $"{label} Spy infiltrates Enemy only");
				Assert.That(infiltrates.Notification, Is.Null, $"{label} Spy Infiltrates must not double-play EVA over per-building notifications");

				// NotHuman animals and dogs must NOT be valid Disguise targets
				foreach (var nonHuman in new[] { "dog", "cow", "all", "polarb", "josh" })
				{
					var targetTypes = rules.Actors[nonHuman].TraitInfos<TargetableInfo>()
						.SelectMany(t => t.TargetTypes)
						.ToHashSet();
					Assert.That(targetTypes.Contains("Disguise"), Is.False, $"{label} Spy must not be able to disguise as NotHuman '{nonHuman}'");
				}

				// IFV spy mode = machine gun (IFVMode=2)
				Assert.That(rules.Actors["fv"].TraitInfo<CargoInfo>().PassengerConditions["spy"], Is.EqualTo("ifv-mg"));

				// Detectors
				Assert.That(rules.Actors["dog"].HasTraitInfo<IgnoresDisguiseInfo>(), Is.True);
				Assert.That(rules.Actors["yuri"].HasTraitInfo<IgnoresDisguiseInfo>(), Is.True);
				Assert.That(rules.Actors["ptroop"].HasTraitInfo<IgnoresDisguiseInfo>(), Is.True);
				Assert.That(rules.Actors["napsis"].TraitInfo<RevealsDisguiseInfo>().Range, Is.EqualTo(WDist.FromCells(15)));
				if (isYr)
				{
					Assert.That(rules.Actors["yapsyt"].HasTraitInfo<IgnoresDisguiseInfo>(), Is.True, "YR Psychic Tower must ignore Spy disguise across full 7c0 MC range");
					Assert.That(rules.Actors["yapsyt"].TraitInfo<RevealsDisguiseInfo>().Range, Is.EqualTo(WDist.FromCells(5)));
				}
			}
		}

		[TestCase(TestName = "Rules: All RA2 & YR Spyable buildings, notifications, zero-minimum cash steal, and stolen-tech commandos")]
		public void Rules_AllSpyableBuildingsAndStolenTechUnits()
		{
			foreach (var (label, rules, isYr) in new[] { ("RA2", ra2Rules, false), ("YR", yrRules, true) })
			{
				// Power Plants: 1000-tick blackout
				string[] powerPlants = isYr ? ["gapowr", "napowr", "nanrct", "yapowr"] : ["gapowr", "napowr", "nanrct"];
				foreach (var pp in powerPlants)
				{
					var inf = rules.Actors[pp].TraitInfo<InfiltrateForPowerOutageInfo>();
					Assert.That(inf.Duration, Is.EqualTo(1000), $"{label} {pp} blackout duration");
					Assert.That(rules.Actors[pp].HasTraitInfo<AffectedByPowerOutageInfo>(), Is.True, $"{label} {pp} affected by power outage");
				}

				// Refineries: 50% cash steal, NO free minimum cash exploit
				string[] refineries = isYr ? ["garefn", "narefn", "yarefn"] : ["garefn", "narefn"];
				foreach (var rf in refineries)
				{
					var inf = rules.Actors[rf].TraitInfo<InfiltrateForCashInfo>();
					Assert.That(inf.Percentage, Is.EqualTo(50), $"{label} {rf} steal percentage");
					Assert.That(inf.Minimum, Is.EqualTo(0), $"{label} {rf} must not conjure free cash when victim has $0");
				}

				// Radars: reshroud victim only (ShareExploration=false), no spurious support-power reset on amradr
				string[] radars = isYr ? ["gaairc", "amradr", "naradr", "napsis"] : ["gaairc", "amradr", "naradr"];
				foreach (var rad in radars)
				{
					var inf = rules.Actors[rad].TraitInfo<InfiltrateForExplorationInfo>();
					Assert.That(inf.ShareExploration, Is.False, $"{label} {rad} must not share exploration (RA2/YR reshroud-only)");
					Assert.That(inf.SabotageCondition, Is.Null, $"{label} {rad} must not sabotage SpySat (retail SpySat pins map revealed)");
					Assert.That(inf.SuppressNotificationsWhenPrevented, Is.True, $"{label} {rad} suppresses sabotage EVA when SpySat is active");
					Assert.That(rules.Actors[rad].HasTraitInfo<InfiltrateForSupportPowerResetInfo>(), Is.False,
						$"{label} {rad} radar infiltration must not reset support power timer");
				}

				// Barracks & War Factories: permanent veteran proxies
				string[] barracks = isYr ? ["gapile", "nahand", "yabrck"] : ["gapile", "nahand"];
				foreach (var b in barracks)
					Assert.That(rules.Actors[b].TraitInfo<InfiltrateForSupportPowerInfo>().Proxy, Is.EqualTo("barracks.infiltrated"), $"{label} {b}");

				string[] warFactories = isYr ? ["gaweap", "naweap", "yaweap"] : ["gaweap", "naweap"];
				foreach (var wf in warFactories)
					Assert.That(rules.Actors[wf].TraitInfo<InfiltrateForSupportPowerInfo>().Proxy, Is.EqualTo("warfactory.infiltrated"), $"{label} {wf}");

				// Battle Labs: stolen tech proxies
				Assert.That(rules.Actors["gatech"].TraitInfo<InfiltrateForSupportPowerInfo>().Proxy, Is.EqualTo("allies.tech.infiltrated"));
				Assert.That(rules.Actors["natech"].TraitInfo<InfiltrateForSupportPowerInfo>().Proxy, Is.EqualTo("soviets.tech.infiltrated"));
				if (isYr)
					Assert.That(rules.Actors["yatech"].TraitInfo<InfiltrateForSupportPowerInfo>().Proxy, Is.EqualTo("yuri.tech.infiltrated"));

				// Superweapons: reset timer even when disabled/low-power, with both infiltrator & victim notifications
				string[] superweapons = isYr
					? ["gacsph", "gaweat", "nairon", "namisl", "yagntc", "yappet"]
					: ["gacsph", "gaweat", "nairon", "namisl"];
				foreach (var sw in superweapons)
				{
					var inf = rules.Actors[sw].TraitInfo<InfiltrateForSupportPowerResetInfo>();
					Assert.That(inf.ResetDisabledPowers, Is.True, $"{label} {sw} must reset timer even while low-power/paused");
					Assert.That(inf.InfiltrationNotification, Is.EqualTo("BuildingInfiltrated"), $"{label} {sw} infiltrator EVA");
					Assert.That(inf.InfiltratedNotification, Is.EqualTo("BuildingInfiltrated"), $"{label} {sw} victim EVA");
				}

				// Stolen-tech commandos
				var ptroopArms = rules.Actors["ptroop"].TraitInfos<ArmamentInfo>().ToList();
				Assert.That(ptroopArms.Any(a => a.Weapon == "MindControlE"), Is.True, $"{label} Psi-Commando must have elite MindControlE");
				Assert.That(rules.Weapons["mindcontrole"].Range, Is.EqualTo(WDist.FromCells(14)), $"{label} MindControlE range=14c0");
				Assert.That(rules.Actors["civan"].TraitInfo<MobileInfo>().Speed, Is.EqualTo(90), $"{label} Chrono Ivan Speed=6 (90)");
				Assert.That(rules.Actors["civan"].HasTraitInfo<GainsExperienceInfo>(), Is.False, $"{label} Chrono Ivan Trainable=no");
				Assert.That(rules.Actors["civan"].TraitInfo<ValuedInfo>().Cost, Is.EqualTo(isYr ? 1750 : 1000), $"{label} Chrono Ivan cost");
				if (isYr)
					Assert.That(rules.Actors["lunr"].HasTraitInfo<ProducibleWithLevelInfo>(), Is.True, "YR Cosmonaut Trainable=yes");
			}
		}

		[TestCase(TestName = "Simulation: PermaDisguise, owner vs enemy tooltips, NotHuman dog rejection, and Psychic Sensor reveal")]
		public void Sim_DisguisePermaDisguiseTooltipsAndDogRejection()
		{
			using var sim = new SpyParitySim(ra2ModData, ra2MapTemplateDir, factions: ["america", "russia"]);
			var allies = sim.Players[0];
			var soviets = sim.Players[1];

			var spy = sim.Spawn("spy", allies, sim.Cell(14, 14));
			var disguise = spy.Trait<Disguise>();
			var tooltip = spy.TraitsImplementing<ITooltip>().First();
			var dog = sim.Spawn("dog", soviets, sim.Cell(24, 24));
			var conscript = sim.Spawn("e2", soviets, sim.Cell(24, 14));

			// 1. Fresh undisguised Spy: PermaDisguise defaults to Allied GI (e1) for enemies, Spy for owner
			Assert.That(disguise.Disguised, Is.False);
			Assert.That(disguise.DefaultDisguiseActor?.Name, Is.EqualTo("e1"));

			sim.SetLocalPlayer(allies);
			Assert.That(tooltip.Owner, Is.EqualTo(allies));
			Assert.That(tooltip.TooltipInfo.TooltipForPlayerStance(PlayerRelationship.Ally), Is.EqualTo("Spy"));

			sim.SetLocalPlayer(soviets);
			Assert.That(tooltip.Owner, Is.EqualTo(allies));
			Assert.That(tooltip.TooltipInfo.TooltipForPlayerStance(PlayerRelationship.Enemy), Is.EqualTo("G.I."),
				"Enemies must see undisguised Allied Spy's PermaDisguise tooltip as G.I.");

			// 2. Spy CANNOT disguise as Attack Dog (NotHuman=yes)
			Assert.That(disguise.CanDisguiseAs(dog), Is.False, "Spy must not be able to disguise as an Attack Dog");
			var disguiseTargeter = ((IIssueOrder)disguise).Orders.Single();
			var mods = TargetModifiers.None;
			string cursor = null;
			Assert.That(disguiseTargeter.CanTarget(spy, Target.FromActor(dog), ref mods, ref cursor), Is.False,
				"Disguise order targeter must reject Attack Dogs");

			// 3. Spy disguises as enemy Conscript: owner sees Spy (own color), enemy sees Conscript (enemy color)
			Assert.That(disguise.CanDisguiseAs(conscript), Is.True);
			disguise.DisguiseAs(conscript);
			Assert.That(disguise.Disguised, Is.True);

			sim.SetLocalPlayer(allies);
			Assert.That(tooltip.Owner, Is.EqualTo(allies));
			Assert.That(tooltip.TooltipInfo.TooltipForPlayerStance(PlayerRelationship.Ally), Is.EqualTo("Spy"),
				"Owner must see Spy tooltip even while disguised as enemy Conscript");

			sim.SetLocalPlayer(soviets);
			Assert.That(tooltip.Owner, Is.EqualTo(soviets));
			Assert.That(tooltip.TooltipInfo.TooltipForPlayerStance(PlayerRelationship.Enemy), Is.EqualTo("Conscript"),
				"Enemy must see disguised Spy tooltip as their own Conscript");

			// 4. Psychic Sensor strips active disguise AND pierces PermaDisguise while inside sensor range
			sim.Spawn("napowr", soviets, sim.Cell(4, 4));
			sim.Spawn("napsis", soviets, sim.Cell(14, 18));
			sim.Tick(15);

			Assert.That(disguise.Disguised, Is.False, "Psychic Sensor must strip active disguise");
			Assert.That(disguise.IsRevealed, Is.True, "Psychic Sensor must mark Spy as revealed to pierce PermaDisguise");
			sim.SetLocalPlayer(soviets);
			Assert.That(tooltip.TooltipInfo.TooltipForPlayerStance(PlayerRelationship.Enemy), Is.EqualTo("Spy"),
				"While revealed by Psychic Sensor, enemies must see true Spy tooltip instead of PermaDisguise GI");
		}

		[TestCase(TestName = "Simulation: YR AttackCursorOnDisguise allows manual targeting of disguised Spy while idle enemies still ignore it")]
		public void Sim_YRAttackCursorOnDisguiseAndManualLock()
		{
			using var sim = new SpyParitySim(yrModData, yrMapTemplateDir, factions: ["america", "russia"]);
			var allies = sim.Players[0];
			var soviets = sim.Players[1];

			var disguiseTemplate = sim.Spawn("e2", soviets, sim.Cell(6, 20));
			var tank = sim.Spawn("htnk", soviets, sim.Cell(12, 14));
			var spy = sim.Spawn("spy", allies, sim.Cell(15, 14));
			spy.Trait<Disguise>().DisguiseAs(disguiseTemplate);

			// 1. Idle AttackAnything enemy tank STILL does not auto-target disguised Spy in YR
			tank.Trait<AutoTarget>().SetStance(tank, UnitStance.AttackAnything);
			sim.Tick(40);
			Assert.That(spy.IsDead, Is.False);
			Assert.That(spy.Trait<Health>().HP, Is.EqualTo(spy.Trait<Health>().MaxHP),
				"Idle enemy units must still not auto-target disguised Spy in YR");

			// 2. Manual attack cursor IS allowed in YR (AttackCursorOnDisguise=yes)
			var tankTargeter = ((IIssueOrder)tank.Trait<AttackBase>()).Orders.Single();
			var mods = TargetModifiers.None;
			string cursor = null;
			Assert.That(tankTargeter.CanTarget(tank, Target.FromActor(spy), ref mods, ref cursor), Is.True,
				"YR enemy combat unit must get a manual attack cursor on a disguised Spy");

			// 3. Manual Attack order persists and kills the disguised Spy (Rhino Tank 120mm deals 25% vs Flak and Spy goes prone)
			sim.IssuePlayerOrder(soviets, new Order("Attack", tank, Target.FromActor(spy), false));
			sim.Tick(750);
			Assert.That(spy.IsDead, Is.True, "Manual Attack order on YR disguised Spy must engage and kill it");
		}

		[TestCase(TestName = "Simulation: Yuri Clone & YR Psychic Tower see through disguise, mind-control Spy, and reset self-disguise")]
		public void Sim_MindControlOfDisguisedSpyAndGrinder()
		{
			// Part A: RA2 Soviet Yuri Clone sees through Allied Spy's disguise and mind-controls him
			using (var sim = new SpyParitySim(ra2ModData, ra2MapTemplateDir, factions: ["america", "russia"]))
			{
				var allies = sim.Players[0];
				var soviets = sim.Players[1];

				var conscript = sim.Spawn("e2", soviets, sim.Cell(6, 20));
				var yuri = sim.Spawn("yuri", soviets, sim.Cell(14, 14));
				var spy = sim.Spawn("spy", allies, sim.Cell(14, 18));
				spy.Trait<Disguise>().DisguiseAs(conscript);
				Assert.That(spy.Trait<Disguise>().Disguised, Is.True);

				sim.Tick(40);
				Assert.That(spy.Owner, Is.EqualTo(soviets), "Yuri Clone must see through disguise and mind-control Allied Spy");
				Assert.That(spy.Trait<Disguise>().Disguised, Is.False,
					"Mind-controlled Spy must clear disguise when owner changes to the player it was imitating");
				Assert.That(spy.Trait<Disguise>().DefaultDisguiseActor?.Name, Is.EqualTo("e2"),
					"Mind-controlled Soviet Spy's PermaDisguise must update to Soviet Conscript (e2)");
			}

			// Part B: YR Psychic Tower sees through disguised Spy at 6c0 (beyond 5c0 RevealsDisguise, within 7c0 weapon range) and grinds for $500
			using (var sim = new SpyParitySim(yrModData, yrMapTemplateDir, factions: ["america", "yuri"]))
			{
				var allies = sim.Players[0];
				var yuriPlayer = sim.Players[1];

				sim.Spawn("yapowr", yuriPlayer, sim.Cell(4, 4));
				var initiate = sim.Spawn("init", yuriPlayer, sim.Cell(6, 20));
				sim.Spawn("yapsyt", yuriPlayer, sim.Cell(14, 14));
				var spy = sim.Spawn("spy", allies, sim.Cell(14, 20)); // 6 cells away (> 5c0 RevealsDisguise, <= 7c0 MC range)
				spy.Trait<Disguise>().DisguiseAs(initiate);

				sim.Tick(40);
				Assert.That(spy.Owner, Is.EqualTo(yuriPlayer),
					"YR Psychic Tower must ignore disguise and mind-control Spy at 6c0");
				Assert.That(spy.Trait<Disguise>().DefaultDisguiseActor?.Name, Is.EqualTo("init"),
					"Mind-controlled Yuri Spy's PermaDisguise must update to Yuri Initiate (init)");

				// Verify Grinder refunds retail Soylent=500 for mind-controlled Spy
				var grinder = sim.Spawn("yagrnd", yuriPlayer, sim.Cell(18, 20));
				var yuriResources = yuriPlayer.PlayerActor.Trait<PlayerResources>();
				var cashBefore = yuriResources.Cash;
				sim.IssuePlayerOrder(yuriPlayer, new Order(Grindable.OrderName, spy, Target.FromActor(grinder), false));
				sim.Tick(120);
				Assert.That(spy.Disposed, Is.True, "Mind-controlled Spy must enter Yuri Grinder");
				Assert.That(yuriResources.Cash - cashBefore, Is.EqualTo(500), "Yuri Grinder must refund retail Soylent=500 for Spy");
			}
		}

		[TestCase(TestName = "Simulation: All Spy building infiltration effects across RA2 & YR")]
		public void Sim_AllBuildingInfiltrationEffects()
		{
			// Part A: Refinery 50% steal (with cash AND with $0), Power Plant blackout, Radar reshroud-only + SpySat sabotage + no AMRADR paradrop reset, low-power SW reset
			using (var sim = new SpyParitySim(ra2ModData, ra2MapTemplateDir, factions: ["america", "russia"]))
			{
				var allies = sim.Players[0];
				var soviets = sim.Players[1];
				var alliedRes = allies.PlayerActor.Trait<PlayerResources>();
				var sovietRes = soviets.PlayerActor.Trait<PlayerResources>();

				// 1. Refinery infiltration steals exactly 50%
				sovietRes.Cash = 2000;
				alliedRes.Cash = 0;
				var narefn = sim.Spawn("narefn", soviets, sim.Cell(10, 10));
				var spyCash = sim.Spawn("spy", allies, sim.Cell(10, 14));
				sim.IssuePlayerOrder(allies, new Order("Infiltrate", spyCash, Target.FromActor(narefn), false));
				sim.Tick(80);
				Assert.That(spyCash.Disposed, Is.True);
				Assert.That(sovietRes.Cash, Is.EqualTo(1000), "Refinery infiltration must deduct 50% of victim's credits");
				Assert.That(alliedRes.Cash, Is.EqualTo(1000), "Refinery infiltration must transfer stolen 50% to infiltrator");

				// 2. Refinery infiltration when victim has $0 steals $0 (no free $500 exploit)
				sovietRes.Cash = 0;
				alliedRes.Cash = 0;
				var spyZero = sim.Spawn("spy", allies, sim.Cell(10, 14));
				sim.IssuePlayerOrder(allies, new Order("Infiltrate", spyZero, Target.FromActor(narefn), false));
				sim.Tick(80);
				Assert.That(spyZero.Disposed, Is.True);
				Assert.That(alliedRes.Cash, Is.EqualTo(0), "Infiltrating an empty enemy refinery must steal $0, not conjure free money");

				// 3. Power Plant infiltration triggers 1000-tick base blackout
				var napowr = sim.Spawn("napowr", soviets, sim.Cell(18, 10));
				var nairon = sim.Spawn("nairon", soviets, sim.Cell(24, 10));
				sim.Tick(5);
				var sovietPower = soviets.PlayerActor.Trait<PowerManager>();
				Assert.That(sovietPower.PowerProvided, Is.EqualTo(150));

				var spyPower = sim.Spawn("spy", allies, sim.Cell(18, 13));
				sim.IssuePlayerOrder(allies, new Order("Infiltrate", spyPower, Target.FromActor(napowr), false));
				sim.Tick(80);
				Assert.That(spyPower.Disposed, Is.True);
				Assert.That(sovietPower.PowerOutageRemainingTicks, Is.GreaterThan(900), "Power Plant infiltration must trigger 1000-tick blackout");
				Assert.That(sovietPower.PowerProvided, Is.EqualTo(0), "Power outage must drop generator output to 0");
				Assert.That(sovietPower.PowerState, Is.EqualTo(PowerState.Critical), "Base power must drop to Critical during Spy blackout");

				// 4. Superweapon infiltration resets timer EVEN WHILE paused/low-power
				var swMgr = soviets.PlayerActor.Trait<SupportPowerManager>();
				var ironPower = swMgr.GetPowersForActor(nairon).Single();
				Assert.That(ironPower.Active, Is.False, "Iron Curtain must be paused (inactive) while base is in low-power blackout");
				var remainingField = typeof(SupportPowerInstance).GetField("remainingSubTicks", BindingFlags.Instance | BindingFlags.NonPublic);
				remainingField.SetValue(ironPower, 500 * 100); // nearly charged
				Assert.That(ironPower.RemainingTicks, Is.EqualTo(500));

				var spySw = sim.Spawn("spy", allies, sim.Cell(24, 14));
				sim.IssuePlayerOrder(allies, new Order("Infiltrate", spySw, Target.FromActor(nairon), false));
				sim.Tick(80);
				Assert.That(spySw.Disposed, Is.True);
				Assert.That(ironPower.RemainingTicks, Is.EqualTo(ironPower.TotalTicks),
					"Infiltrating a low-power/disabled Superweapon must still reset its timer to full");

				// 5. Radar infiltration reshrouds victim ONLY (does not reveal victim's map to infiltrator)
				var naradr = sim.Spawn("naradr", soviets, sim.Cell(10, 20));
				soviets.Shroud.ExploreAll();
				allies.Shroud.ResetExploration();
				sim.Tick(1);
				var farCell = sim.Cell(30, 30);
				Assert.That(soviets.Shroud.IsExplored(farCell), Is.True);
				Assert.That(allies.Shroud.IsExplored(farCell), Is.False);

				var spyRadar = sim.Spawn("spy", allies, sim.Cell(10, 23));
				sim.IssuePlayerOrder(allies, new Order("Infiltrate", spyRadar, Target.FromActor(naradr), false));
				sim.Tick(80);
				Assert.That(spyRadar.Disposed, Is.True);
				Assert.That(soviets.Shroud.IsExplored(farCell), Is.False, "Radar infiltration must reshroud victim's explored map");
				Assert.That(allies.Shroud.IsExplored(farCell), Is.False, "RA2/YR Radar infiltration must NOT copy victim's exploration to infiltrator");

				// 6. Barracks, War Factory, and Battle Lab infiltration grants permanent single proxies & veteran rank
				var nahand = sim.Spawn("nahand", soviets, sim.Cell(16, 20));
				var naweap = sim.Spawn("naweap", soviets, sim.Cell(20, 20));
				var natech = sim.Spawn("natech", soviets, sim.Cell(26, 20));

				var spyBar1 = sim.Spawn("spy", allies, sim.Cell(16, 23));
				var spyBar2 = sim.Spawn("spy", allies, sim.Cell(17, 23));
				var spyWf = sim.Spawn("spy", allies, sim.Cell(20, 24));
				var spyLab = sim.Spawn("spy", allies, sim.Cell(26, 24));
				sim.IssuePlayerOrder(allies, new Order("Infiltrate", spyBar1, Target.FromActor(nahand), false));
				sim.IssuePlayerOrder(allies, new Order("Infiltrate", spyBar2, Target.FromActor(nahand), false));
				sim.IssuePlayerOrder(allies, new Order("Infiltrate", spyWf, Target.FromActor(naweap), false));
				sim.IssuePlayerOrder(allies, new Order("Infiltrate", spyLab, Target.FromActor(natech), false));
				sim.Tick(120);

				Assert.That(sim.World.Actors.Count(a => !a.IsDead && a.Owner == allies && a.Info.Name == "barracks.infiltrated"), Is.EqualTo(1),
					"Infiltrating Barracks twice must keep a single barracks.infiltrated proxy (no duplicate stacking)");
				Assert.That(sim.World.Actors.Count(a => !a.IsDead && a.Owner == allies && a.Info.Name == "warfactory.infiltrated"), Is.EqualTo(1));
				Assert.That(sim.World.Actors.Count(a => !a.IsDead && a.Owner == allies && a.Info.Name == "soviets.tech.infiltrated"), Is.EqualTo(1));

				// Destroy enemy buildings — stolen tech & veteran bonuses remain permanent
				nahand.Kill(nahand);
				naweap.Kill(naweap);
				natech.Kill(natech);
				sim.Tick(5);

				var vetGi = sim.Spawn("e1", allies, sim.Cell(4, 24));
				var vetTank = sim.Spawn("mtnk", allies, sim.Cell(6, 24));
				var nonVetSpy = sim.Spawn("spy", allies, sim.Cell(4, 26));
				Assert.That(vetGi.Trait<GainsExperience>().Level, Is.EqualTo(1), "Trainable infantry must spawn Veteran (rank 1, not Elite) after Barracks infiltration");
				Assert.That(vetTank.Trait<GainsExperience>().Level, Is.EqualTo(1), "Trainable vehicles must spawn Veteran (rank 1) after War Factory infiltration");
				Assert.That(nonVetSpy.TraitOrDefault<GainsExperience>(), Is.Null, "Non-trainable Spy must not gain veterancy");

				var alliesTech = allies.PlayerActor.Trait<TechTree>();
				sim.Spawn("gapile", allies, sim.Cell(2, 20));
				sim.Tick(2);
				Assert.That(alliesTech.HasPrerequisites(["gapile", "soviets.tech.infiltrated"]), Is.True,
					"Infiltrating Soviet Battle Lab must unlock Psi-Commando prerequisite permanently");
			}

			// Part B: YR deployed Slave Miner (yarefn) 50% steal & Yuri Battle Lab (yatech) tech steal
			using (var sim = new SpyParitySim(yrModData, yrMapTemplateDir, factions: ["america", "yuri"]))
			{
				var allies = sim.Players[0];
				var yuriPlayer = sim.Players[1];
				var alliedRes = allies.PlayerActor.Trait<PlayerResources>();
				var yuriRes = yuriPlayer.PlayerActor.Trait<PlayerResources>();

				yuriRes.Cash = 3000;
				alliedRes.Cash = 0;
				var yarefn = sim.Spawn("yarefn", yuriPlayer, sim.Cell(14, 14));
				var yatech = sim.Spawn("yatech", yuriPlayer, sim.Cell(20, 14));

				var spyRef = sim.Spawn("spy", allies, sim.Cell(14, 18));
				var spyTech = sim.Spawn("spy", allies, sim.Cell(20, 18));
				sim.IssuePlayerOrder(allies, new Order("Infiltrate", spyRef, Target.FromActor(yarefn), false));
				sim.IssuePlayerOrder(allies, new Order("Infiltrate", spyTech, Target.FromActor(yatech), false));
				sim.Tick(100);

				Assert.That(spyRef.Disposed, Is.True, "Spy must infiltrate deployed Yuri Slave Miner (yarefn)");
				Assert.That(yuriRes.Cash, Is.EqualTo(1500), "Infiltrating yarefn must steal 50% of Yuri's credits");
				Assert.That(alliedRes.Cash, Is.EqualTo(1500));
				Assert.That(spyTech.Disposed, Is.True);
				Assert.That(sim.World.Actors.Any(a => !a.IsDead && a.Owner == allies && a.Info.Name == "yuri.tech.infiltrated"), Is.True,
					"Infiltrating Yuri Battle Lab must grant yuri.tech.infiltrated");
			}
		}

		sealed class SpyParitySim : IDisposable
		{
			const string PlayersYaml = @"
PlayerReference@Neutral:
	Name: Neutral
	OwnsWorld: True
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
PlayerReference@Creeps:
	Name: Creeps
	NonCombatant: True
	Faction: america
	Enemies: Multi0, Multi1
";

			static readonly string[] ActorWhitelist =
			[
				"world", "player", "mpspawn",
				"gapowr", "napowr", "yapowr", "gapile", "nahand", "yabrck",
				"garefn", "narefn", "yarefn", "gaweap", "naweap", "yaweap",
				"gaairc", "naradr", "napsis", "gatech", "natech", "yatech",
				"nairon", "yapsyt", "yagrnd",
				"e1", "e2", "init", "dog", "yuri", "spy",
				"mtnk", "htnk",
				"barracks.infiltrated", "warfactory.infiltrated",
				"allies.tech.infiltrated", "soviets.tech.infiltrated", "yuri.tech.infiltrated"
			];

			public readonly World World;
			public readonly Player[] Players;

			public static string CreateMapTemplate(ModData modData, string tileset)
			{
				var dir = Path.Combine(Path.GetTempPath(), "nura2-spy-parity-map-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(dir);

				var ts = modData.DefaultTerrainInfo[tileset];
				var map = new Map(modData, ts, new Size(40, 40))
				{
					Title = "SpyParityTestMap",
					Author = "Test",
					RequiresMod = modData.Manifest.Id,
					Visibility = MapVisibility.Lobby,
					Bounds = new Rectangle(1, 1, 38, 38)
				};

				var playerDefs = MiniYaml.FromString(PlayersYaml, "SpyParityTestPlayers").ToList();
				map.PlayerDefinitions = playerDefs;
				map.ActorDefinitions =
				[
					new MiniYamlNode("Actor0", new MiniYaml("mpspawn", [new MiniYamlNode("Owner", "Neutral"), new MiniYamlNode("Location", "4,4")])),
					new MiniYamlNode("Actor1", new MiniYaml("mpspawn", [new MiniYamlNode("Owner", "Neutral"), new MiniYamlNode("Location", "34,34")]))
				];

				map.RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData));
				map.WeaponDefinitions = new MiniYaml("", BuildHeadlessWeapons(modData));
				map.Save(new Folder(dir));
				return dir;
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

				var whitelist = new HashSet<string>(ActorWhitelist);

				nodes.Add(new MiniYamlNode("^ExistsInWorld", new MiniYaml("", [new MiniYamlNode("-RenderDebugState", "")])));
				nodes.Add(new MiniYamlNode("^GainsExperience", new MiniYaml("",
				[
					new MiniYamlNode("GainsExperience", new MiniYaml("", [new MiniYamlNode("-LevelUpImage", "")]))
				])));

				foreach (var (actorName, actorInfo) in modData.DefaultRules.Actors)
				{
					if (!whitelist.Contains(actorName))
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
									or "Refinery" or "DockHost" or "FreeActor" or "RallyPoint"
									or "SpawnActorOnDeath" or "CashTrickler" or "GivesCashOnCapture"
									or "ShakeOnDeath" or "AmbientSound" or "SlaveMiner")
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
				var overridesByWeapon = new Dictionary<string, List<MiniYamlNode>>();
				foreach (var path in modData.Manifest.Weapons)
				{
					using var stream = modData.DefaultFileSystem.Open(path);
					foreach (var rawWeapon in MiniYaml.FromStream(stream, path))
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
								if (!overridesByWeapon.TryGetValue(rawWeapon.Key, out var list))
									overridesByWeapon[rawWeapon.Key] = list = [];

								list.Add(new MiniYamlNode("Projectile", new MiniYaml(child.Value.Value, projOverrides)));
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
							if (!overridesByWeapon.TryGetValue(weaponNode.Key, out var list))
								overridesByWeapon[weaponNode.Key] = list = [];

							list.Add(new MiniYamlNode(child.Key, new MiniYaml(child.Value.Value,
							[
								new MiniYamlNode("ValidTargets", "HeadlessDisabled")
							])));
						}
						else if (child.Key.StartsWith("Warhead", StringComparison.Ordinal) && child.Value.Value == "LeaveSmudge")
						{
							if (!overridesByWeapon.TryGetValue(weaponNode.Key, out var list))
								overridesByWeapon[weaponNode.Key] = list = [];

							list.Add(new MiniYamlNode(child.Key, new MiniYaml(child.Value.Value,
							[
								new MiniYamlNode("Chance", "0")
							])));
						}
					}
				}

				return overridesByWeapon.Select(kv => new MiniYamlNode(kv.Key, new MiniYaml("", kv.Value))).ToList();
			}

			static readonly FieldInfo GameOrderManagerField =
				typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic);

			readonly OrderManager orderManager;
			readonly OrderManager previousOrderManager;
			readonly List<int> extraNonBotClientIds = [];
			readonly Dictionary<int, List<Order>> queuedClientOrders = [];

			public SpyParitySim(ModData modData, string mapDir, string[] factions)
			{
				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRulesException, Is.Null,
					$"Spy parity test map custom rules failed: {reloaded.InvalidCustomRulesException}");

				orderManager = new OrderManager(new EchoConnection());
				previousOrderManager = (OrderManager)GameOrderManagerField.GetValue(null);
				GameOrderManagerField.SetValue(null, orderManager);

				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 9001;
				lobbyInfo.GlobalSettings.LobbyOptions["exploreshroud"] = new Session.LobbyOptionState { Value = "False", PreferredValue = "False" };
				lobbyInfo.GlobalSettings.LobbyOptions["fog"] = new Session.LobbyOptionState { Value = "False", PreferredValue = "False" };

				lobbyInfo.Clients.Add(new Session.Client
				{
					Index = 1,
					Name = "Host",
					IsAdmin = true,
					Slot = null,
					Faction = "Random",
					Color = Color.White
				});

				for (var i = 0; i < factions.Length; i++)
				{
					var slotName = $"Multi{i}";
					lobbyInfo.Slots[slotName] = new Session.Slot { PlayerReference = slotName, Closed = false };
					var clientIndex = i + 2;
					lobbyInfo.Clients.Add(new Session.Client
					{
						Index = clientIndex,
						Name = $"Player{i + 1}",
						Faction = factions[i],
						Slot = slotName,
						Team = i + 1,
						SpawnPoint = i + 1,
						Color = Color.FromArgb(255, i == 0 ? 64 : 220, 64, i == 0 ? 220 : 64),
						State = Session.ClientState.Ready
					});
					extraNonBotClientIds.Add(clientIndex);
					queuedClientOrders[clientIndex] = [];
				}

				World = new World(reloaded, modData, orderManager, WorldType.Regular);
				orderManager.World = World;
				World.LoadComplete(null);
				orderManager.StartGame();

				foreach (var clientId in extraNonBotClientIds)
					orderManager.ReceiveOrders(clientId, (1, new OrderPacket([])));

				Players = new Player[factions.Length];
				for (var i = 0; i < factions.Length; i++)
				{
					Players[i] = World.Players.Single(p => p.InternalName == $"Multi{i}");
					Players[i].Shroud.ExploreAll();
				}

				Tick(2);
			}

			public void SetLocalPlayer(Player player)
			{
				typeof(World).GetMethod("SetLocalPlayer", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(World, [player]);
				World.RenderPlayer = player;
			}

			public CPos Cell(int x, int y) => new MPos(x, y).ToCPos(World.Map);

			public Actor Spawn(string type, Player owner, CPos loc)
			{
				var actor = World.CreateActor(type, [new OwnerInit(owner), new LocationInit(loc), new FacingInit(WAngle.Zero)]);
				Tick(1);
				return actor;
			}

			public void IssuePlayerOrder(Player player, Order order)
			{
				if (queuedClientOrders.TryGetValue(player.ClientIndex, out var list))
					list.Add(order);
				else
					World.IssueOrder(order);
			}

			public void Tick(int count)
			{
				for (var i = 0; i < count; i++)
				{
					orderManager.TickImmediate();
					var prevNetFrame = orderManager.NetFrameNumber;
					orderManager.TryTick();
					if (orderManager.NetFrameNumber > prevNetFrame)
					{
						foreach (var clientId in extraNonBotClientIds)
						{
							var orders = queuedClientOrders[clientId];
							orderManager.ReceiveOrders(clientId, (orderManager.NetFrameNumber, new OrderPacket(orders)));
							orders.Clear();
						}
					}

					World.Tick();
				}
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
