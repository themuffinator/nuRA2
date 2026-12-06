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
using OpenRA.Mods.RA2.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test.RA2
{
	[TestFixture]
	sealed class RA2AndYRShroudParityTest
	{
		static readonly string EngineDir = ResolveEngineDir();

		string tempSupportDir;
		ModData ra2ModData;
		ModData yrModData;
		Ruleset ra2Rules;
		Ruleset yrRules;
		string ra2MapTemplateDir;
		string yrMapTemplateDir;

		static string ResolveEngineDir()
		{
			var dir = new DirectoryInfo(AppContext.BaseDirectory);
			while (dir != null)
			{
				if (File.Exists(Path.Combine(dir.FullName, "nuRA2.slnx"))
					&& Directory.Exists(Path.Combine(dir.FullName, "mods", "ra2"))
					&& Directory.Exists(Path.Combine(dir.FullName, "mods", "yr")))
					return dir.FullName;

				dir = dir.Parent;
			}

			throw new DirectoryNotFoundException("Could not locate nuRA2 repository root.");
		}

		[OneTimeSetUp]
		public void OneTimeSetUp()
		{
			tempSupportDir = Path.Combine(Path.GetTempPath(), $"nura2-shroud-parity-{Guid.NewGuid():N}");
			Directory.CreateDirectory(tempSupportDir);

			Platform.OverrideEngineDir(EngineDir);
			Platform.SetSupportDirForTests(tempSupportDir);

			Log.AddChannel("perf", null);
			Log.AddChannel("debug", null);
			Log.AddChannel("sound", null);
			Log.AddChannel("graphics", null);
			Log.AddChannel("client", null);

			Game.InitializeSettings(Arguments.Empty);
			Game.Sound = new Sound(new HeadlessPlatform(), new SoundSettings());

			_ = typeof(MobileInfo).Assembly;
			_ = typeof(DisguiseInfo).Assembly;
			_ = typeof(SpySatWatcherInfo).Assembly;

			var modsRoot = Path.Combine(EngineDir, "mods");
			var installedMods = new InstalledMods([modsRoot], []);

			ra2ModData = new ModData(installedMods["ra2"], installedMods);
			Game.ModData = ra2ModData;
			ra2ModData.GetOrCreate<DefaultPlayer>();
			OpenRA.Widgets.ChromeMetrics.Initialize(ra2ModData);
			ra2ModData.MapCache.LoadMaps(ra2ModData);
			Game.Sound.Initialize(ra2ModData.SoundLoaders, ra2ModData.DefaultFileSystem);
			ra2Rules = ra2ModData.DefaultRules;
			ra2MapTemplateDir = ShroudParitySim.CreateMapTemplate(ra2ModData, "TEMPERATE");

			yrModData = new ModData(installedMods["yr"], installedMods);
			Game.ModData = yrModData;
			yrModData.GetOrCreate<DefaultPlayer>();
			OpenRA.Widgets.ChromeMetrics.Initialize(yrModData);
			yrModData.MapCache.LoadMaps(yrModData);
			Game.Sound.Initialize(yrModData.SoundLoaders, yrModData.DefaultFileSystem);
			yrRules = yrModData.DefaultRules;
			yrMapTemplateDir = ShroudParitySim.CreateMapTemplate(yrModData, "TEMPERATE");
		}

		[OneTimeTearDown]
		public void OneTimeTearDown()
		{
			ra2ModData?.Dispose();
			yrModData?.Dispose();

			foreach (var dir in new[] { tempSupportDir, ra2MapTemplateDir, yrMapTemplateDir })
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

		[TestCase(TestName = "Rules & Sequences: Shroud, Gap Generator, RevealOnFire, Chrono MoveToShroud, YR Sight, SpyPlane, Paradrop, and Crates match retail")]
		public void RulesAndSequences_MatchRetailRA2AndYR()
		{
			foreach (var (label, rules, isYr) in new[] { ("RA2", ra2Rules, false), ("YR", yrRules, true) })
			{
				// 1. Core Shroud lobby defaults: Shroud on, Fog of War off
				var shroud = rules.Actors["player"].TraitInfo<ShroudInfo>();
				Assert.That(shroud.FogCheckboxEnabled, Is.False, $"{label} FogOfWar defaults off in retail");
				Assert.That(shroud.ExploredMapCheckboxEnabled, Is.False, $"{label} Shroud defaults on in retail");

				// 2. Chrono infantry MoveToShroud=no via chronofoot locomotor; normal & ptroop can enter shroud
				var worldActor = rules.Actors["world"];
				var chronoLoco = worldActor.TraitInfos<LocomotorInfo>().Single(l => l.Name == "chronofoot");
				Assert.That(chronoLoco.MoveIntoShroud, Is.False, $"{label} chronofoot must set MoveIntoShroud=false");

				foreach (var chronoInf in new[] { "cleg", "ccomand", "civan" })
				{
					var mob = rules.Actors[chronoInf].TraitInfo<MobileInfo>();
					Assert.That(mob.Locomotor, Is.EqualTo("chronofoot"), $"{label} {chronoInf} must use chronofoot (MoveToShroud=no)");
				}

				Assert.That(rules.Actors["e1"].TraitInfo<MobileInfo>().Locomotor, Is.EqualTo("foot"), $"{label} e1 uses normal foot");
				Assert.That(rules.Actors["ptroop"].TraitInfo<MobileInfo>().Locomotor, Is.EqualTo("foot"), $"{label} ptroop must not inherit chronofoot");

				// 3. Gap Generator rules (GapRadiusInCells=10, Powered, Power=-100, Sight=5, !Capturable, !build-incomplete)
				var gagap = rules.Actors["gagap"];
				var creates = gagap.TraitInfo<CreatesShroudInfo>();
				Assert.That(creates.Range, Is.EqualTo(WDist.FromCells(10)), $"{label} gagap GapRadiusInCells=10");
				var createsCond = creates.RequiresCondition?.Expression ?? "";
				Assert.That(createsCond, Does.Contain("!build-incomplete"), $"{label} gagap must not shroud while building or selling");
				Assert.That(createsCond, Does.Contain("!lowpower"), $"{label} gagap shroud requires power");
				Assert.That(createsCond, Does.Contain("!temporal-frozen"), $"{label} gagap shroud suspends when temporal-frozen");

				var circle = gagap.TraitInfo<RenderShroudCircleInfo>();
				Assert.That(circle.EnabledByDefault, Is.True, $"{label} gagap RenderShroudCircle must stay enabled for placement preview");
				var circleCond = circle.RequiresCondition?.Expression ?? "";
				Assert.That(circleCond, Does.Contain("!lowpower"), $"{label} gagap circle hides on low power");
				Assert.That(circleCond, Does.Contain("!temporal-frozen"), $"{label} gagap circle hides when temporal-frozen");
				Assert.That(gagap.TraitInfo<PowerInfo>().Amount, Is.EqualTo(-100), $"{label} gagap Power=-100");
				Assert.That(gagap.TraitInfo<RevealsShroudInfo>().Range, Is.EqualTo(WDist.FromCells(5)), $"{label} gagap Sight=5");
				Assert.That(gagap.HasTraitInfo<CapturableInfo>(), Is.False, $"{label} gagap Capturable=false");

				// 4. RevealOnFire across units/buildings with exact retail excluded silenced weapons
				foreach (var armed in new[] { "e1", "mtnk", "htnk", "fv", "mgtk", "snipe", "dest", "orca", "gapill", "gtgcan", "cacity01" })
				{
					var rof = rules.Actors[armed].TraitInfoOrDefault<RevealOnFireInfo>();
					Assert.That(rof, Is.Not.Null, $"{label} {armed} must have RevealOnFire");
					Assert.That(rof.IncludeAllArmaments, Is.True, $"{label} {armed} RevealOnFire IncludeAllArmaments");
					Assert.That(rof.RevealOnGroundTarget, Is.True, $"{label} {armed} RevealOnFire RevealOnGroundTarget");
					Assert.That(rof.RevealGeneratedShroud, Is.True, $"{label} {armed} RevealOnFire pierces Gap Generator");
					Assert.That(rof.Radius, Is.EqualTo(new WDist(1536)), $"{label} {armed} RevealOnFire radius");
					Assert.That(rof.ExcludedWeapons, Does.Contain("awp"), $"{label} excludes Sniper AWP");
					Assert.That(rof.ExcludedWeapons, Does.Contain("AWPE"), $"{label} excludes Elite/IFV Sniper AWPE");
					Assert.That(rof.ExcludedWeapons, Does.Contain("MirageGun"), $"{label} excludes MirageGun");
					Assert.That(rof.ExcludedWeapons, Does.Contain("MirageGunE"), $"{label} excludes MirageGunE");

					if (isYr)
					{
						Assert.That(rof.ExcludedWeapons, Does.Contain("Virusgun"), "YR excludes Virusgun");
						Assert.That(rof.ExcludedWeapons, Does.Contain("VirusgunE"), "YR excludes VirusgunE");
						Assert.That(rof.ExcludedWeapons, Does.Contain("CRVirusGun"), "YR excludes IFV CRVirusGun");
					}
				}

				// 5. Paratroopers must not spawn a 10c0 scout camera
				var amradrPara = rules.Actors["amradr"].TraitInfo<ParatroopersPowerInfo>();
				Assert.That(amradrPara.CameraActor, Is.Null, $"{label} amradr Paratroopers must not spawn scout camera");
				foreach (var para in rules.Actors["caairp"].TraitInfos<ParatroopersPowerInfo>())
					Assert.That(para.CameraActor, Is.Null, $"{label} caairp {para.OrderName} must not spawn scout camera");

				// 6. Crates: Reveal=10 (shared with allies), Darkness=0
				var crate = rules.Actors["crate"];
				var revealCrate = crate.TraitInfo<RevealMapCrateActionInfo>();
				Assert.That(revealCrate.SelectionShares, Is.EqualTo(10), $"{label} Reveal crate weight=10");
				Assert.That(revealCrate.IncludeAllies, Is.True, $"{label} Reveal crate respects AllyReveal=yes");
				var hideCrate = crate.TraitInfo<HideMapCrateActionInfo>();
				Assert.That(hideCrate.SelectionShares, Is.EqualTo(0), $"{label} Darkness crate weight=0 in retail");
			}

			// 7. YR-specific Sight & SpyPlane parity
			Assert.That(yrRules.Actors["caoutp"].TraitInfo<RevealsShroudInfo>().Range, Is.EqualTo(WDist.FromCells(6)), "YR caoutp Sight=6");
			Assert.That(yrRules.Actors["yaweap"].TraitInfo<RevealsShroudInfo>().Range, Is.EqualTo(WDist.FromCells(4)), "YR yaweap Sight=4");
			Assert.That(yrRules.Actors["pcv"].TraitInfo<RevealsShroudInfo>().Range, Is.EqualTo(WDist.FromCells(8)), "YR pcv Sight=8");
			Assert.That(yrRules.Actors["gafwll"].TraitInfo<RevealsShroudInfo>().Range, Is.EqualTo(WDist.FromCells(1)), "YR gafwll Sight=1");
			Assert.That(yrRules.Actors["bpln"].HasTraitInfo<RevealsShroudInfo>(), Is.False, "YR bpln Sight=0");
			Assert.That(yrRules.Actors["spyp"].HasTraitInfo<RevealsShroudInfo>(), Is.False, "YR spyp Sight=0");
			Assert.That(yrRules.Actors["spyp"].HasTraitInfo<DetectCloakedInfo>(), Is.False, "YR spyp Sensors=no");

			var spyCam = yrRules.Actors["camera.spyplane"];
			Assert.That(spyCam.TraitInfo<RevealsShroudInfo>().Range, Is.EqualTo(WDist.FromCells(10)), "YR SpyPlane snapshot camera range=10c0");
			Assert.That(spyCam.HasTraitInfo<DetectCloakedInfo>(), Is.False, "YR SpyPlane snapshot camera does not detect cloaked");
			var spyPlanePower = yrRules.Actors["naradr"].TraitInfo<AirstrikePowerInfo>();
			Assert.That(spyPlanePower.CameraActor, Is.EqualTo("camera.spyplane"), "YR naradr SpyPlane uses dedicated camera.spyplane");

			// 8. Gap Generator buildup sequences across all 6 theaters
			var ra2Seq = MiniYaml.FromFile(Path.Combine(EngineDir, "mods", "ra2", "sequences", "allied-structures.yaml")).ToList();
			var gapMake = ra2Seq.Single(n => n.Key == "gagap").Value.ToDictionary()["make"].ToDictionary();
			Assert.That(gapMake["Filename"].Value, Is.EqualTo("gtgapmk.shp"), "gagap make has default fallback filename");

			var yrSeq = MiniYaml.FromFile(Path.Combine(EngineDir, "mods", "yr", "sequences", "yr-sequences.yaml")).ToList();
			var yrGapMake = yrSeq.Single(n => n.Key == "gagap").Value.ToDictionary()["make"].ToDictionary()["TilesetFilenames"].ToDictionary();
			Assert.That(yrGapMake["DESERT"].Value, Is.EqualTo("gdgapmk.shp"));
			Assert.That(yrGapMake["LUNAR"].Value, Is.EqualTo("glgapmk.shp"));
			Assert.That(yrGapMake["URBANN"].Value, Is.EqualTo("gngapmk.shp"));
		}

		[TestCase(TestName = "Simulation: Gap Generator lifecycle, overlap, superweapon hiding, low power, temporal freeze, sell, and FrozenActor Shrouded")]
		public void Sim_GapGeneratorLifecycleAndFrozenActorShroud()
		{
			using var sim = new ShroudParitySim(ra2ModData, ra2MapTemplateDir, factions: ["america", "england", "russia"], teams: [1, 1, 2]);
			var allies = sim.Players[0];
			var teammate = sim.Players[1];
			var soviets = sim.Players[2];

			var baseCell = sim.Cell(18, 18);
			var swCell = baseCell + new CVec(2, 0);
			var gapCell1 = baseCell + new CVec(0, 2);
			var gapCell2 = baseCell + new CVec(2, 2);
			var neverExploredCell = baseCell + new CVec(-9, 2);

			// Spawn Allied base with Power + Superweapon (RevealToAll=yes)
			var power = sim.Spawn("gapowr", allies, baseCell);
			sim.Spawn("gapowr", allies, baseCell + new CVec(-3, 0));
			sim.Spawn("gaweat", allies, swCell);
			sim.Tick(3);

			// 1. RevealToAll exposes Weather Control Device to Soviets even without Soviet scouts
			Assert.That(soviets.Shroud.IsExplored(swCell), Is.True, "RevealToAll superweapon must initially be explored by enemy");
			Assert.That(soviets.Shroud.IsExplored(neverExploredCell), Is.False, "Distant cells remain unexplored");

			// Explore baseCell with a Soviet scout then remove scout -> stays explored because FogOfWar=no
			var scout = sim.Spawn("e2", soviets, baseCell + new CVec(0, -3));
			sim.Tick(2);
			Assert.That(soviets.Shroud.IsExplored(baseCell), Is.True);
			scout.Kill(scout);
			sim.Tick(3);
			Assert.That(soviets.Shroud.IsExplored(baseCell), Is.True, "With retail FogOfWar=no, explored cells stay visible after scout leaves");

			// 2. Build Gap Generator -> covers baseCell, swCell (hiding RevealToAll!), NOT allies or teammate
			var gap1 = sim.Spawn("gagap", allies, gapCell1);
			sim.Tick(3);
			Assert.That(soviets.Shroud.IsExplored(baseCell), Is.False, "Active Gap Generator must shroud enemy explored base cell");
			Assert.That(soviets.Shroud.IsExplored(swCell), Is.False, "Active Gap Generator must hide RevealToAll superweapon");
			Assert.That(allies.Shroud.IsExplored(baseCell), Is.True, "Gap Generator must not shroud owner");
			Assert.That(teammate.Shroud.IsExplored(baseCell), Is.True, "Gap Generator must not shroud allied teammate");

			// 3. FrozenActor for enemy building under Gap Generator must be marked Shrouded (blocks tooltip leak)
			var frozenPower = soviets.PlayerActor.Trait<FrozenActorLayer>().FromID(power.ActorID);
			Assert.That(frozenPower, Is.Not.Null);
			Assert.That(frozenPower.Shrouded, Is.True, "FrozenActor under Gap Generator must have Shrouded=true");

			// 4. Enemy unit walking inside Gap Generator reveals its own sight radius, then re-shrouds upon leaving
			var intruder = sim.Spawn("e2", soviets, baseCell + new CVec(0, -1));
			sim.Tick(2);
			Assert.That(soviets.Shroud.IsExplored(baseCell), Is.True, "Enemy unit inside Gap Generator sees its own sight radius");
			intruder.Kill(intruder);
			sim.Tick(3);
			Assert.That(soviets.Shroud.IsExplored(baseCell), Is.False, "Gap Generator re-shrouds once enemy unit leaves");

			// 5. Two overlapping Gap Generators: killing one keeps shrouded, killing second re-reveals explored cells only
			var gap2 = sim.Spawn("gagap", allies, gapCell2);
			sim.Tick(3);
			gap1.Kill(gap1);
			sim.Tick(3);
			Assert.That(soviets.Shroud.IsExplored(baseCell), Is.False, "Second overlapping Gap Generator keeps cell shrouded");

			// 6. Temporal freeze drops remaining Gap Generator shroud; stopping restores it
			var cleg = sim.Spawn("cleg", soviets, gapCell2 + new CVec(0, 3));
			sim.IssuePlayerOrder(soviets, new Order("Attack", cleg, Target.FromActor(gap2), false));
			sim.Tick(30);
			Assert.That(gap2.Trait<CreatesShroud>().IsTraitDisabled, Is.True, "Temporal freeze must disable Gap Generator");
			Assert.That(soviets.Shroud.IsExplored(baseCell), Is.True, "Temporal-frozen Gap Generator must reveal previously explored cells");
			cleg.Kill(cleg);
			sim.Tick(25);
			Assert.That(gap2.Trait<CreatesShroud>().IsTraitDisabled, Is.False, "Gap Generator must recover after temporal freeze ends");
			Assert.That(soviets.Shroud.IsExplored(baseCell), Is.False, "Recovered Gap Generator must re-shroud");

			// 7. Low power drops Gap Generator shroud immediately
			var spy = sim.Spawn("spy", soviets, baseCell + new CVec(2, -2));
			sim.IssuePlayerOrder(soviets, new Order("Infiltrate", spy, Target.FromActor(power), false));
			sim.Tick(80);
			Assert.That(allies.PlayerActor.Trait<PowerManager>().PowerState, Is.EqualTo(PowerState.Critical));
			Assert.That(gap2.Trait<CreatesShroud>().IsTraitDisabled, Is.True, "Low power must disable Gap Generator");
			Assert.That(soviets.Shroud.IsExplored(baseCell), Is.True, "Low-power Gap Generator must drop shroud");
			Assert.That(soviets.Shroud.IsExplored(neverExploredCell), Is.False, "Never-explored cells stay shrouded when Gap Generator drops");

			// 8. Selling Gap Generator immediately drops shroud (restoring power first)
			sim.Spawn("gapowr", allies, baseCell + new CVec(-6, 0));
			sim.Spawn("gapowr", allies, baseCell + new CVec(-6, 3));
			sim.Tick(3);
			if (gap2.Trait<CreatesShroud>().IsTraitDisabled)
			{
				// Wait out power blackout if still active
				sim.Tick(1500);
			}

			Assert.That(gap2.Trait<CreatesShroud>().IsTraitDisabled, Is.False, "Powered Gap Generator active before sell");
			Assert.That(soviets.Shroud.IsExplored(baseCell), Is.False);
			sim.IssuePlayerOrder(allies, new Order("Sell", gap2, false));
			sim.Tick(6);
			Assert.That(gap2.Disposed || gap2.Trait<CreatesShroud>().Range == WDist.Zero, Is.True,
				"Selling Gap Generator must immediately drop its shroud");
			Assert.That(soviets.Shroud.IsExplored(baseCell), Is.True,
				"Selling Gap Generator must immediately reveal covered explored cells");
		}

		[TestCase(TestName = "Simulation: RevealOnFire exposes normal weapons through shroud/Gap and keeps Sniper, Mirage, Virus, and IFV-Sniper hidden")]
		public void Sim_RevealOnFireAndSilencedWeapons()
		{
			using var sim = new ShroudParitySim(yrModData, yrMapTemplateDir, factions: ["america", "england", "russia", "yuri"], teams: [1, 1, 2, 3]);
			var allies = sim.Players[0];
			var allyMate = sim.Players[1];
			var soviets = sim.Players[2];
			var yuri = sim.Players[3];

			// 1. Rhino Tank firing from unexplored shroud reveals itself to victim AND victim's ally
			var victimCell = sim.Cell(10, 16);
			var victim = sim.Spawn("gapowr", allies, victimCell);
			var rhinoCell = victimCell + new CVec(6, 0); // 6 cells from footprint top-left (~5 cells from 2x2 building); outside gapowr Sight=4, within 120mm range 5.75
			var rhino = sim.Spawn("htnk", soviets, rhinoCell);
			sim.Tick(2);
			Assert.That(allies.Shroud.IsExplored(rhinoCell), Is.False, "Rhino starts hidden in shroud");
			Assert.That(allyMate.Shroud.IsExplored(rhinoCell), Is.False, "Rhino starts hidden from ally teammate");

			sim.IssuePlayerOrder(soviets, new Order("Attack", rhino, Target.FromActor(victim), false));
			sim.Tick(35);
			Assert.That(allies.Shroud.IsExplored(rhinoCell), Is.True, "Firing normal weapon (120mm) must reveal attacker through shroud");
			Assert.That(allyMate.Shroud.IsExplored(rhinoCell), Is.True, "RevealOnFire must share reveal with victim's allied teammate");
			rhino.Kill(rhino);
			victim.Kill(victim);
			sim.Tick(2);
			soviets.Shroud.ResetExploration();
			sim.Tick(2);

			// 2. Sniper firing AWP from unexplored shroud stays hidden (RevealOnFire=no)
			var sniperTargetCell = sim.Cell(24, 10);
			var targetInf = sim.Spawn("e2", soviets, sniperTargetCell);
			var sniperCell = sniperTargetCell + new CVec(-8, 0); // 8 cells away; outside e2 Sight=6, within AWP range=14
			var sniper = sim.Spawn("snipe", allies, sniperCell);
			sim.Tick(2);
			Assert.That(soviets.Shroud.IsExplored(sniperCell), Is.False, "Sniper starts hidden in shroud");

			sim.IssuePlayerOrder(allies, new Order("Attack", sniper, Target.FromActor(targetInf), false));
			sim.Tick(30);
			Assert.That(targetInf.IsDead, Is.True, "Sniper must actually fire and kill target");
			Assert.That(soviets.Shroud.IsExplored(sniperCell), Is.False, "Sniper (AWP, RevealOnFire=no) must NOT reveal itself when firing from shroud");
			sniper.Kill(sniper);
			sim.Tick(2);
			soviets.Shroud.ResetExploration();
			sim.Tick(2);

			// 3. Mirage Tank firing MirageGun from unexplored shroud stays hidden (RevealOnFire=no)
			var mirageTargetCell = sim.Cell(24, 18);
			var targetForMirage = sim.Spawn("gapowr", soviets, mirageTargetCell); // Sight=4
			var mirageCell = mirageTargetCell + new CVec(-6, 0); // 6 cells away; outside gapowr Sight=4, within MirageGun range=7
			var mirage = sim.Spawn("mgtk", allies, mirageCell);
			sim.Tick(2);
			Assert.That(soviets.Shroud.IsExplored(mirageCell), Is.False, "Mirage Tank starts hidden in shroud");

			sim.IssuePlayerOrder(allies, new Order("Attack", mirage, Target.FromActor(targetForMirage), false));
			sim.Tick(35);
			Assert.That(targetForMirage.Trait<Health>().HP, Is.LessThan(targetForMirage.Trait<Health>().MaxHP), "Mirage Tank must fire and damage target");
			Assert.That(soviets.Shroud.IsExplored(mirageCell), Is.False, "Mirage Tank (MirageGun, RevealOnFire=no) must NOT reveal itself when firing from shroud");
			mirage.Kill(mirage);
			targetForMirage.Kill(targetForMirage);
			sim.Tick(2);
			soviets.Shroud.ResetExploration();
			sim.Tick(2);

			// 4. YR Virus firing Virusgun from unexplored shroud stays hidden (RevealOnFire=no)
			var virusTargetCell = sim.Cell(24, 24);
			var targetForVirus = sim.Spawn("e2", soviets, virusTargetCell); // Sight=6
			var virusCell = virusTargetCell + new CVec(-8, 0); // 8 cells away; outside e2 Sight=6, within Virusgun range=10
			var virus = sim.Spawn("virus", yuri, virusCell);
			sim.Tick(2);
			Assert.That(soviets.Shroud.IsExplored(virusCell), Is.False, "Virus starts hidden in shroud");

			sim.IssuePlayerOrder(yuri, new Order("Attack", virus, Target.FromActor(targetForVirus), false));
			sim.Tick(35);
			Assert.That(targetForVirus.IsDead || targetForVirus.Trait<Health>().HP < targetForVirus.Trait<Health>().MaxHP, Is.True, "Virus must fire and hit target");
			Assert.That(soviets.Shroud.IsExplored(virusCell), Is.False, "Virus (Virusgun, RevealOnFire=no) must NOT reveal itself when firing from shroud");
			virus.Kill(virus);
			if (!targetForVirus.IsDead)
				targetForVirus.Kill(targetForVirus);
			sim.Tick(2);
			soviets.Shroud.ResetExploration();
			sim.Tick(2);

			// 5. IFV carrying Sniper fires AWPE -> stays hidden (weapon-level RevealOnFire=no works on IFV!)
			var ifvTargetCell = sim.Cell(10, 26);
			var ifvTarget = sim.Spawn("e2", soviets, ifvTargetCell); // Sight=6
			var ifvCell = ifvTargetCell + new CVec(8, 0); // 8 cells away; outside e2 Sight=6, within AWPE range=14
			var ifv = sim.Spawn("fv", allies, ifvCell);
			var passengerSniper = sim.Spawn("snipe", allies, ifvCell + new CVec(1, 0));
			sim.Tick(2);
			sim.IssuePlayerOrder(allies, new Order("EnterTransport", passengerSniper, Target.FromActor(ifv), false));
			sim.Tick(50);
			Assert.That(ifv.Trait<Cargo>().PassengerCount, Is.EqualTo(1), "Sniper must board IFV");
			Assert.That(soviets.Shroud.IsExplored(ifvCell), Is.False, "Sniper IFV starts hidden in shroud");

			sim.IssuePlayerOrder(allies, new Order("Attack", ifv, Target.FromActor(ifvTarget), false));
			sim.Tick(35);
			Assert.That(ifvTarget.IsDead, Is.True, "Sniper IFV must fire AWPE and kill target");
			Assert.That(soviets.Shroud.IsExplored(ifvCell), Is.False, "IFV firing AWPE (RevealOnFire=no) must NOT reveal itself when firing from shroud");
		}

		[TestCase(TestName = "Simulation: Chrono infantry MoveToShroud=no blocks moving into unexplored or Gap shroud while normal infantry enters freely")]
		public void Sim_ChronoMoveToShroudParity()
		{
			using var sim = new ShroudParitySim(ra2ModData, ra2MapTemplateDir, factions: ["america", "russia"]);
			var allies = sim.Players[0];
			var soviets = sim.Players[1];

			var startCell = sim.Cell(8, 16);
			var unexploredCell = sim.Cell(24, 16);
			var exploredCell = startCell + new CVec(4, 0);

			var cleg = sim.Spawn("cleg", allies, startCell);
			var civan = sim.Spawn("civan", allies, startCell + new CVec(0, 2));
			var gi = sim.Spawn("e1", allies, startCell + new CVec(0, -2));
			sim.Tick(2);

			Assert.That(allies.Shroud.IsExplored(unexploredCell), Is.False);
			Assert.That(allies.Shroud.IsExplored(exploredCell), Is.True);

			// Issue Move orders into unexplored shroud
			foreach (var chronoUnit in new[] { cleg, civan })
			{
				var orig = chronoUnit.Location;
				sim.IssuePlayerOrder(allies, new Order("Move", chronoUnit, Target.FromCell(sim.World, unexploredCell), false));
				sim.Tick(15);
				Assert.That(chronoUnit.Location, Is.EqualTo(orig), $"{chronoUnit.Info.Name} must refuse Move order into unexplored shroud");
			}

			// Normal infantry CAN move into unexplored shroud
			var giOrig = gi.Location;
			sim.IssuePlayerOrder(allies, new Order("Move", gi, Target.FromCell(sim.World, unexploredCell), false));
			sim.Tick(25);
			Assert.That(gi.Location, Is.Not.EqualTo(giOrig), "Normal infantry (e1) must be able to move into shroud");

			// Chrono Legionnaire CAN teleport to explored cell
			sim.IssuePlayerOrder(allies, new Order("Move", cleg, Target.FromCell(sim.World, exploredCell), false));
			sim.Tick(5);
			Assert.That(cleg.Location, Is.EqualTo(exploredCell), "Chrono Legionnaire must teleport to explored cell");

			// Now place an enemy Gap Generator covering a previously explored cell -> cleg must refuse moving/teleporting there
			var gapTarget = sim.Cell(24, 24);
			allies.Shroud.ExploreAll();
			sim.Tick(2);
			sim.Spawn("gapowr", soviets, sim.Cell(24, 22));
			sim.Spawn("gagap", soviets, gapTarget);
			sim.Tick(3);
			Assert.That(allies.Shroud.IsExplored(gapTarget), Is.False, "Gap Generator shrouds target cell");

			// Wait out cleg phase delay first
			sim.Tick(60);
			var beforeGapMove = cleg.Location;
			sim.IssuePlayerOrder(allies, new Order("Move", cleg, Target.FromCell(sim.World, gapTarget), false));
			sim.Tick(15);
			Assert.That(cleg.Location, Is.EqualTo(beforeGapMove), "Chrono Legionnaire must refuse moving/teleporting into Gap Generator shroud");
		}

		[TestCase(TestName = "Simulation: YR SpyPlane Sight=0 + 10c0 snapshot, PsychicReveal 15c0, and Reveal/Darkness crates")]
		public void Sim_SpyPlanePsychicRevealAndCrates()
		{
			using var sim = new ShroudParitySim(yrModData, yrMapTemplateDir, factions: ["america", "england", "russia", "yuri"], teams: [1, 1, 2, 3]);
			var allies = sim.Players[0];
			var teammate = sim.Players[1];
			var soviets = sim.Players[2];
			var yuri = sim.Players[3];

			// 1. SpyPlane actor itself has Sight=0 (does NOT reveal unexplored cells along its flight path)
			var spyPlaneCell = sim.Cell(18, 18);
			var spyp = sim.Spawn("spyp", soviets, spyPlaneCell, altitude: 4608);
			sim.Tick(3);
			Assert.That(soviets.Shroud.IsExplored(spyPlaneCell), Is.False, "SpyPlane (spyp) must have Sight=0 and not reveal along flight path");
			spyp.Kill(spyp);

			// 2. SpyPlane snapshot camera reveals 10c0 (and pierces Gap Generator while active), does not detect cloaked
			var snapCenter = sim.Cell(16, 18);
			var within10 = snapCenter + new CVec(9, 0);
			var beyond10 = snapCenter + new CVec(12, 0);
			var spyCam = sim.Spawn("camera.spyplane", soviets, snapCenter);
			sim.Tick(2);
			Assert.That(soviets.Shroud.IsExplored(within10), Is.True, "SpyPlane snapshot camera must reveal within 10 cells");
			Assert.That(soviets.Shroud.IsExplored(beyond10), Is.False, "SpyPlane snapshot camera must not reveal beyond 10 cells");
			spyCam.Dispose();
			sim.Tick(2);

			// 3. Psychic Reveal camera reveals 15c0 and pierces enemy Gap Generator while active
			var gapBase = sim.Cell(16, 18);
			sim.Spawn("gapowr", allies, gapBase + new CVec(-2, 0));
			sim.Spawn("gagap", allies, gapBase);
			sim.Tick(3);
			Assert.That(yuri.Shroud.IsExplored(gapBase), Is.False);
			var psyCam = sim.Spawn("camera.psychicreveal", yuri, gapBase);
			sim.Tick(2);
			Assert.That(yuri.Shroud.IsExplored(gapBase), Is.True, "Psychic Reveal must pierce enemy Gap Generator while active");
			Assert.That(yuri.Shroud.IsExplored(gapBase + new CVec(14, 0)), Is.True, "Psychic Reveal must reach 15c0 radius");
			psyCam.Dispose();
			sim.Tick(2);
			Assert.That(yuri.Shroud.IsExplored(gapBase), Is.False, "Gap Generator must re-shroud once Psychic Reveal expires");

			// 4. RevealMapCrateAction shares reveal with allies and skips when map is already revealed / SpySat active
			var collector = sim.Spawn("mtnk", allies, sim.Cell(6, 6));
			var crate = sim.Spawn("crate", sim.Neutral, sim.Cell(6, 8));
			var farCell = sim.Cell(28, 28);
			sim.Tick(2);
			Assert.That(allies.Shroud.IsExplored(farCell), Is.False);
			Assert.That(teammate.Shroud.IsExplored(farCell), Is.False);

			var revealAction = crate.TraitsImplementing<CrateAction>().OfType<RevealMapCrateAction>().Single();
			var hideAction = crate.TraitsImplementing<CrateAction>().OfType<HideMapCrateAction>().Single();
			Assert.That(revealAction.GetSelectionShares(collector), Is.EqualTo(10), "Reveal crate eligible when map is shrouded");
			Assert.That(hideAction.GetSelectionShares(collector), Is.EqualTo(0), "Darkness crate disabled (shares=0) in retail");

			revealAction.Activate(collector);
			sim.Tick(2);
			Assert.That(allies.Shroud.IsExplored(farCell), Is.True, "Reveal crate must explore entire map for collector");
			Assert.That(teammate.Shroud.IsExplored(farCell), Is.True, "Reveal crate must share reveal with allied teammate (AllyReveal=yes)");
			Assert.That(revealAction.GetSelectionShares(collector), Is.EqualTo(0), "Reveal crate must return 0 shares once map is already revealed");

			// 5. All four playable map edges must be fully exploreable with zero permanently shrouded border cells
			var b = sim.World.Map.Bounds;
			for (var u = b.Left; u < b.Right; u++)
			{
				Assert.That(allies.Shroud.IsExplored(new PPos(u, b.Top)), Is.True, $"Top map edge ({u},{b.Top}) must not remain under shroud");
				Assert.That(allies.Shroud.IsExplored(new PPos(u, b.Bottom - 1)), Is.True, $"Bottom map edge ({u},{b.Bottom - 1}) must not remain under shroud");
			}

			for (var v = b.Top; v < b.Bottom; v++)
			{
				Assert.That(allies.Shroud.IsExplored(new PPos(b.Left, v)), Is.True, $"Left map edge ({b.Left},{v}) must not remain under shroud");
				Assert.That(allies.Shroud.IsExplored(new PPos(b.Right - 1, v)), Is.True, $"Right map edge ({b.Right - 1},{v}) must not remain under shroud");
			}

			Assert.That(allies.Shroud.HasUnexploredCells(), Is.False, "Revealed map must have zero unexplored cells");
		}

		sealed class ShroudParitySim : IDisposable
		{
			const string PlayersYaml = @"
PlayerReference@Neutral:
	Name: Neutral
	OwnsWorld: True
	NonCombatant: True
	Faction: america
PlayerReference@Creeps:
	Name: Creeps
	NonCombatant: True
	Faction: america
	Enemies: Multi0, Multi1, Multi2, Multi3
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
PlayerReference@Multi3:
	Name: Multi3
	Playable: True
	Faction: Random
	Enemies: Creeps
";

			static readonly string[] ActorWhitelist =
			[
				"world", "player", "mpspawn", "crate",
				"camera.spyplane", "camera.psychicreveal",
				"gacnst", "nacnst", "yacnst",
				"gapowr", "napowr", "yapowr",
				"gagap", "gaspysat", "gaweat",
				"e1", "e2", "spy", "snipe", "virus", "cleg", "civan",
				"mtnk", "htnk", "mgtk", "fv",
				"spyp", "spyphusk"
			];

			static readonly FieldInfo GameOrderManagerField = typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic);

			readonly OrderManager orderManager;
			readonly OrderManager previousOrderManager;
			readonly List<int> extraNonBotClientIds = [];
			readonly Dictionary<int, List<Order>> queuedClientOrders = [];

			public World World { get; }
			public Player Neutral { get; }
			public Player[] Players { get; }

			public static string CreateMapTemplate(ModData modData, string tileset)
			{
				var mapDir = Path.Combine(Path.GetTempPath(), $"nura2-shroud-map-{Guid.NewGuid():N}");
				Directory.CreateDirectory(mapDir);

				var ts = modData.DefaultTerrainInfo[tileset];
				var map = new Map(modData, ts, new Size(36, 36))
				{
					Title = "ShroudParityTestMap",
					Author = "nuRA2 Test",
					Visibility = MapVisibility.Lobby,
					Categories = ["Conquest"],
					RequiresMod = modData.Manifest.Id,
					Bounds = new Rectangle(1, 1, 34, 34),
					PlayerDefinitions = MiniYaml.FromString(PlayersYaml, "ShroudParityTestPlayers").ToList(),
					RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData)),
					WeaponDefinitions = new MiniYaml("", BuildHeadlessWeapons(modData)),
					ActorDefinitions =
					[
						new MiniYamlNode("Actor0", new MiniYaml("mpspawn", [new MiniYamlNode("Location", "6,6"), new MiniYamlNode("Owner", "Neutral")])),
						new MiniYamlNode("Actor1", new MiniYaml("mpspawn", [new MiniYamlNode("Location", "28,6"), new MiniYamlNode("Owner", "Neutral")])),
						new MiniYamlNode("Actor2", new MiniYaml("mpspawn", [new MiniYamlNode("Location", "6,28"), new MiniYamlNode("Owner", "Neutral")])),
						new MiniYamlNode("Actor3", new MiniYaml("mpspawn", [new MiniYamlNode("Location", "28,28"), new MiniYamlNode("Owner", "Neutral")]))
					]
				};

				map.Save(new Folder(mapDir));
				return mapDir;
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
					"SmudgeLayer", "RA2SmudgeLayer", "WeatherPaletteEffect", "CrateSpawner", "RA2SpawnStartingUnits"
				};

				var playerStripTypes = new HashSet<string>
				{
					"ProductionIconOverlayManager", "PlayerRadarTerrain", "PlaceBeacon", "ConquestVictoryConditions",
					"GameSaveViewportManager", "DamageNotifier", "HarvesterAttackNotifier"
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

							// Do not remove traits on ccomand that child actor ptroop removes via -Trait
							if (actorName == "ccomand" && key is "WithIdleOverlay@mindcontrol" or "WithColoredOverlay@BERSERK")
								continue;

							// CrateInfo requires RenderSpritesInfo
							if (actorName == "crate" && typeName == "RenderSprites")
								continue;

							if (typeName.StartsWith("With", StringComparison.Ordinal)
								|| typeName.StartsWith("Render", StringComparison.Ordinal)
								|| typeName is "QuantizeFacingsFromSequence" or "TimedConditionBar"
									or "ProductionBar" or "SupportPowerChargeBar"
									or "FootprintPlaceBuildingPreview" or "ActorPreviewPlaceBuildingPreview"
									or "LeavesTrails" or "TerrainLightSource"
									or "IsometricSelectionDecorations" or "SelectionDecorations"
									or "Refinery" or "DockHost" or "FreeActor" or "RallyPoint"
									or "SpawnActorOnDeath" or "CashTrickler" or "GivesCashOnCapture"
									or "ShakeOnDeath" or "AmbientSound" or "SlaveMiner"
									or "RA2BuildingDestroySmudge" or "Mirage" or "MirageTooltip")
							{
								removals.Add(new MiniYamlNode("-" + key, ""));
								if (typeName == "QuantizeFacingsFromSequence")
									removals.Add(new MiniYamlNode("BodyOrientation", new MiniYaml("", [new MiniYamlNode("QuantizedFacings", "0")])));
							}
						}
					}

					if (actorName == "crate")
						removals.Add(new MiniYamlNode("RevealMapCrateAction", new MiniYaml("", [new MiniYamlNode("-Sequence", "")])));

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

			public ShroudParitySim(ModData modData, string mapDir, string[] factions, int[] teams = null, bool fogEnabled = false)
			{
				Game.ModData = modData;
				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRulesException, Is.Null,
					$"Shroud parity test map custom rules failed: {reloaded.InvalidCustomRulesException}");

				orderManager = new OrderManager(new EchoConnection());
				previousOrderManager = (OrderManager)GameOrderManagerField.GetValue(null);
				GameOrderManagerField.SetValue(null, orderManager);

				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 9002;
				var fogVal = fogEnabled ? "True" : "False";
				lobbyInfo.GlobalSettings.LobbyOptions["explored"] = new Session.LobbyOptionState { Value = "False", PreferredValue = "False" };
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

				for (var i = 0; i < factions.Length; i++)
				{
					var slotName = $"Multi{i}";
					var clientIndex = i + 2;
					lobbyInfo.Slots[slotName] = new Session.Slot { PlayerReference = slotName, Closed = false };
					lobbyInfo.Clients.Add(new Session.Client
					{
						Index = clientIndex,
						Name = $"Player{i + 1}",
						Faction = factions[i],
						Slot = slotName,
						Team = teams != null ? teams[i] : i + 1,
						SpawnPoint = i + 1,
						Color = i == 0 ? Color.Blue : i == 1 ? Color.Cyan : i == 2 ? Color.Red : Color.Purple,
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

				Neutral = World.Players.First(p => p.InternalName == "Neutral");
				Players = Enumerable.Range(0, factions.Length)
					.Select(i => World.Players.First(p => p.InternalName == $"Multi{i}"))
					.ToArray();

				Tick(2);
			}

			public CPos Cell(int u, int v)
			{
				return new MPos(u, v).ToCPos(World.Map);
			}

			public Actor Spawn(string actorType, Player owner, CPos cell, int altitude = 0)
			{
				var inits = new TypeDictionary
				{
					new OwnerInit(owner),
					new LocationInit(cell),
					new FacingInit(WAngle.Zero)
				};

				if (altitude > 0)
				{
					var pos = World.Map.CenterOfCell(cell) + new WVec(0, 0, altitude);
					inits.Add(new CenterPositionInit(pos));
				}

				var actor = World.CreateActor(actorType, inits);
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
			public bool Dummy => true;
			public void PauseSound(ISound sound, bool paused) { }
			public void StopSound(ISound sound) { }
			public void SetAllSoundsPaused(bool paused) { }
			public void StopAllSounds() { }
			public void SetListenerPosition(WPos position) { }
			public void SetSoundLooping(bool looping, ISound sound) { }
			public void SetSoundPosition(ISound sound, WPos pos) { }
			public void SetSoundVolume(float volume, ISound music, ISound video) { }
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
