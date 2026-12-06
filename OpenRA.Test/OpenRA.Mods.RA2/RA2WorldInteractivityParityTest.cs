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
using System.Text;
using NUnit.Framework;
using OpenRA.FileSystem;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Projectiles;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Radar;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.FileFormats;
using OpenRA.Mods.RA2.Maps;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.RA2.Traits.SupportPowers;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2WorldInteractivityParityTest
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
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-world-interactivity-support-" + Guid.NewGuid().ToString("N"));
			previousSupportDir = Platform.SetSupportDirForTests(tempSupportDir);

			Log.AddChannel("perf", null);
			Log.AddChannel("debug", null);
			Log.AddChannel("sound", null);
			Log.AddChannel("graphics", null);
			Log.AddChannel("client", null);

			Game.InitializeSettings(Arguments.Empty);
			Game.Sound = new Sound(new HeadlessPlatform(), new SoundSettings());

			_ = typeof(MobileInfo).Assembly;
			_ = typeof(AttackTeslaInfo).Assembly;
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

			yrMapTemplateDir = WorldSim.CreateMapTemplate(yrModData);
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

				dir = Directory.GetParent(dir)?.FullName;
			}

			return null;
		}

		[TestCase(TestName = "Bridges, distance-4 huts, Ivan bombs, and indestructible mode match retail parity")]
		public void BridgeHutsDistance4IvanBombAndIndestructibleParity()
		{
			// Rules check: cabhut supports Chebyshev distance 4 offsets and IvanBombable
			var hutInfo = yrRules.Actors["cabhut"].TraitInfo<BridgeHutInfo>();
			Assert.That(hutInfo.NeighbourOffsets.Any(o => Math.Max(Math.Abs(o.X), Math.Abs(o.Y)) == 4), Is.True,
				"cabhut must include Chebyshev distance-4 fallback offsets for official retail maps.");
			Assert.That(yrRules.Actors["cabhut"].HasTraitInfo<IvanBombableInfo>(), Is.True,
				"cabhut must accept Crazy Ivan timed bombs.");

			var ivanWeapon = yrRules.Weapons["ivanbomber"];
			Assert.That(ivanWeapon.ValidTargets.Contains("BridgeHut"), Is.True,
				"IvanBomber must be able to target BridgeHut.");

			// Live simulation: elevated bridge span at BridgeOrigin + (0..3, 0), hut at Chebyshev distance 4 (-4, 0)
			using var sim = new WorldSim(yrModData, yrMapTemplateDir, destroyableBridges: true);
			var bridgeLayer = sim.World.WorldActor.Trait<ElevatedBridgeLayer>();
			Assert.That(bridgeLayer.IsEnabled, Is.True);

			var origin = sim.BridgeOrigin;
			var segs = new List<Actor>();
			for (var dx = 0; dx < 4; dx++)
				segs.Add(sim.Spawn("bridge1", sim.Neutral, origin + new CVec(dx, 0)));

			var hut = sim.Spawn("cabhut", sim.Neutral, origin + new CVec(-4, 0));
			sim.Tick(5);

			var demolishable = (IDemolishable)hut.Trait<BridgeHut>();
			Assert.That(demolishable.IsValidTarget(hut, sim.Soviets.PlayerActor), Is.True,
				"Distance-4 BridgeHut must link to the elevated bridge span and allow demolition while live.");

			// Attach Crazy Ivan bomb to cabhut and verify Engineer defusal cancels demolition
			var ivan = sim.Spawn("ivan", sim.Soviets, origin + new CVec(-4, 2));
			var bombable = hut.Trait<IvanBombable>();
			var ivanExplosion = yrRules.Weapons["ivanbombexplosion"];
			Assert.That(bombable.AttachBomb(ivan, ivanExplosion, 10), Is.True);
			Assert.That(bombable.HasBomb, Is.True);
			var eng = sim.Spawn("engineer", sim.Allies, origin + new CVec(-4, 3));
			Assert.That(bombable.Defuse(eng), Is.True);
			Assert.That(bombable.HasBomb, Is.False);

			// Re-attach short-fuse Ivan bomb and tick until detonation demolishes the bridge
			Assert.That(bombable.AttachBomb(ivan, ivanExplosion, 3), Is.True);
			sim.Tick(40);

			Assert.That(segs.All(s => s.IsDead), Is.True,
				"Crazy Ivan bomb detonating on cabhut must demolish the connected bridge segments.");
			Assert.That(demolishable.IsValidTarget(hut, sim.Soviets.PlayerActor), Is.False,
				"BridgeHut must not be a valid demolition target once all connected bridge segments are dead.");
			Assert.That(bombable.AttachBomb(ivan, ivanExplosion, 10), Is.False,
				"IvanBombable must refuse attaching a bomb to a cabhut whose bridge is already completely destroyed.");

			// Verify ElevatedBridgeLayer marked the destroyed cells impassable
			var impassableIndex = sim.World.Map.Rules.TerrainInfo.GetTerrainIndex("Impassable");
			var bridgeIndex = sim.World.Map.Rules.TerrainInfo.GetTerrainIndex("Bridge");
			Assert.That(((ICustomMovementLayer)bridgeLayer).GetTerrainIndex(origin + new CVec(1, 0)), Is.EqualTo(impassableIndex));

			// Engineer repairs the bridge via the distance-4 BridgeHut -> live bridge1 segments restored & passable
			hut.Trait<BridgeHut>().Repair(eng);
			sim.Tick(120);

			var restored = sim.World.Actors.Where(a => !a.IsDead && a.Info.Name == "bridge1").ToList();
			Assert.That(restored.Count, Is.EqualTo(4), "Repairing via distance-4 cabhut must restore all 4 bridge1 segments.");
			Assert.That(((ICustomMovementLayer)bridgeLayer).GetTerrainIndex(origin + new CVec(1, 0)), Is.EqualTo(bridgeIndex));

			// Indestructible Bridges lobby option disabled: cabhut refuses demolition and Ivan bomb
			using var protectedSim = new WorldSim(yrModData, yrMapTemplateDir, destroyableBridges: false);
			var pOrigin = protectedSim.BridgeOrigin;
			protectedSim.Spawn("bridge1", protectedSim.Neutral, pOrigin);
			var protectedHut = protectedSim.Spawn("cabhut", protectedSim.Neutral, pOrigin + new CVec(-2, 0));
			protectedSim.Tick(5);

			var protectedDemolishable = (IDemolishable)protectedHut.Trait<BridgeHut>();
			Assert.That(protectedDemolishable.IsValidTarget(protectedHut, protectedSim.Soviets.PlayerActor), Is.False,
				"BridgeHut demolition must be blocked when DestroyableBridges is disabled.");
			var protectedIvan = protectedSim.Spawn("ivan", protectedSim.Soviets, pOrigin + new CVec(-2, 2));
			Assert.That(protectedHut.Trait<IvanBombable>().AttachBomb(protectedIvan, ivanExplosion, 10), Is.False,
				"IvanBombable must refuse attaching a bomb when DestroyableBridges is disabled.");
		}

		[TestCase(TestName = "Pre-destroyed elevated bridge gaps start impassable and restore cleanly on repair")]
		public void PreDestroyedElevatedBridgeGapRepair()
		{
			using var sim = new WorldSim(yrModData, yrMapTemplateDir, destroyableBridges: true);
			var bridgeLayer = (ICustomMovementLayer)sim.World.WorldActor.Trait<ElevatedBridgeLayer>();
			var impassableIndex = sim.World.Map.Rules.TerrainInfo.GetTerrainIndex("Impassable");
			var bridgeIndex = sim.World.Map.Rules.TerrainInfo.GetTerrainIndex("Bridge");
			var origin = sim.BridgeOrigin;

			sim.Spawn("bridge1", sim.Neutral, origin);
			sim.Spawn("bridge1_d", sim.Neutral, origin + new CVec(1, 0));
			sim.Spawn("bridge1_d", sim.Neutral, origin + new CVec(2, 0));
			sim.Spawn("bridge1", sim.Neutral, origin + new CVec(3, 0));
			var hut = sim.Spawn("cabhut", sim.Neutral, origin + new CVec(-2, 0));
			sim.Tick(5);

			Assert.That(bridgeLayer.GetTerrainIndex(origin), Is.EqualTo(bridgeIndex));
			Assert.That(bridgeLayer.GetTerrainIndex(origin + new CVec(1, 0)), Is.EqualTo(impassableIndex));
			Assert.That(bridgeLayer.GetTerrainIndex(origin + new CVec(2, 0)), Is.EqualTo(impassableIndex));
			Assert.That(bridgeLayer.GetTerrainIndex(origin + new CVec(3, 0)), Is.EqualTo(bridgeIndex));

			var eng = sim.Spawn("engineer", sim.Allies, origin + new CVec(-2, 2));
			hut.Trait<BridgeHut>().Repair(eng);
			sim.Tick(120);

			Assert.That(bridgeLayer.GetTerrainIndex(origin + new CVec(1, 0)), Is.EqualTo(bridgeIndex));
			Assert.That(bridgeLayer.GetTerrainIndex(origin + new CVec(2, 0)), Is.EqualTo(bridgeIndex));
		}

		[TestCase(TestName = "Garrison weapons, flashes, radar landmarks, Eiffel Tower, Mayan Pyramid, and Easter Island Statues match retail")]
		public void GarrisoningAndInteractiveLandmarksParity()
		{
			// Garrison muzzle flashes and YR weapons
			Assert.That(yrRules.Actors["e1"].TraitInfo<GarrisonerInfo>().MuzzleImage, Is.EqualTo("ucflash"));
			Assert.That(yrRules.Actors["e2"].TraitInfo<GarrisonerInfo>().MuzzleImage, Is.EqualTo("uccons"));
			Assert.That(yrRules.Actors["init"].TraitInfo<GarrisonerInfo>().MuzzleImage, Is.EqualTo("ucinit"));

			var yuriOccupy = yrRules.Weapons["yurioccupyw"];
			Assert.That(yuriOccupy.InvalidTargets.Contains("Wall"), Is.True,
				"YuriOccupyW must exclude walls (retail SSABFlame has Wall=no).");
			Assert.That(((InstantHitInfo)yuriOccupy.Projectile).Blockable, Is.False,
				"YuriOccupyW must fire unblocked from garrisoned windows.");
			Assert.That(yrRules.Weapons["alliedoccupywe"].Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(40));
			Assert.That(yrRules.Weapons["sovietoccupywe"].Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(30));
			Assert.That(yrRules.Weapons["yurioccupywe"].Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(73));

			// Radar landmarks & weaponized landmarks
			Assert.That(ra2Rules.Actors["canewy05"].HasTraitInfo<ProvidesRadarInfo>(), Is.True);
			Assert.That(ra2Rules.Actors["cachig05"].HasTraitInfo<ProvidesRadarInfo>(), Is.True);
			Assert.That(ra2Rules.Actors["capars01"].HasTraitInfo<TeslaChargeableInfo>(), Is.True);
			Assert.That(ra2Rules.Weapons["eiffelbolt"].Range, Is.EqualTo(WDist.FromCells(20)));
			Assert.That(ra2Rules.Weapons["eiffelbolt"].Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(2000));
			Assert.That(ra2Rules.Actors["camex01"].TraitInfos<ArmamentInfo>().Any(a => a.Weapon == "MayanPrism"), Is.True);
			Assert.That(ra2Rules.Actors.ContainsKey("mayan"), Is.True);
			Assert.That(ra2Rules.Weapons["mayanprism"].Range, Is.EqualTo(WDist.FromCells(12)));
			Assert.That(ra2Rules.Weapons["mayanprism"].Warheads.OfType<SpreadDamageWarhead>().First().Damage, Is.EqualTo(1000));
			Assert.That(yrRules.Actors["caeast01"].HasTraitInfo<CapturableInfo>(), Is.True);
			Assert.That(yrRules.Actors["caeast01"].HasTraitInfo<TeslaChargeableInfo>(), Is.True);
			Assert.That(yrRules.Actors["caeast02"].HasTraitInfo<TeslaChargeableInfo>(), Is.True);
			Assert.That(yrRules.Actors["caeast02"].HasTraitInfo<CapturableInfo>(), Is.False);

			// Live simulation: garrisoning WTC grants radar; Eiffel Tower charges with 3 Tesla Troopers and reverts when uncharged
			using var sim = new WorldSim(yrModData, yrMapTemplateDir, destroyableBridges: true);

			var wtc = sim.Spawn("canewy05", sim.Neutral, sim.Cell(6, 20));
			var gi = sim.Spawn("e1", sim.Allies, sim.Cell(6, 23));
			sim.Tick(2);

			var radar = wtc.Trait<ProvidesRadar>();
			Assert.That(radar.IsTraitDisabled, Is.True, "Unoccupied World Trade Center must not provide radar.");
			Assert.That(wtc.Trait<Garrisonable>().Enter(gi), Is.True);
			sim.Tick(2);
			Assert.That(wtc.Owner, Is.EqualTo(sim.Allies));
			Assert.That(radar.IsTraitDisabled, Is.False, "Garrisoned World Trade Center must provide radar to occupying player.");

			// Garrisoned occupant earns XP and promotes inside building
			var exp = gi.Trait<GainsExperience>();
			var beforeXp = exp.Experience;
			var enemyTarget = sim.Spawn("e2", sim.Soviets, sim.Cell(10, 20));
			enemyTarget.Kill(gi);
			sim.Tick(2);
			Assert.That(exp.Experience, Is.GreaterThan(beforeXp),
				"Garrisoned infantry must earn veterancy XP from kills while inside a building.");

			wtc.Trait<Garrisonable>().Evacuate();
			sim.Tick(2);
			Assert.That(radar.IsTraitDisabled, Is.True, "Evacuated World Trade Center must stop providing radar.");

			// Eiffel Tower neutral charging parity (requires 3 Soviet Tesla Troopers)
			var eiffel = sim.Spawn("capars01", sim.Neutral, sim.Cell(16, 18));
			var shk1 = sim.Spawn("shk", sim.Soviets, sim.Cell(10, 18));
			var shk2 = sim.Spawn("shk", sim.Soviets, sim.Cell(10, 19));
			sim.Tick(2);

			var charge = eiffel.Trait<TeslaChargeable>();
			charge.ApplyCharge(shk1, 20);
			charge.ApplyCharge(shk2, 20);
			sim.Tick(2);
			Assert.That(charge.IsExternallyPowered, Is.False, "Two Tesla Troopers must not be enough to power the Eiffel Tower.");
			Assert.That(eiffel.Owner, Is.EqualTo(sim.Neutral));

			var shk3 = sim.Spawn("shk", sim.Soviets, sim.Cell(10, 20));
			charge.ApplyCharge(shk3, 20);
			sim.Tick(2);
			Assert.That(charge.IsExternallyPowered, Is.True, "Three Tesla Troopers must power the Eiffel Tower.");
			Assert.That(eiffel.Owner, Is.EqualTo(sim.Soviets),
				"Powered Neutral Eiffel Tower must temporarily transfer ownership to the charging player.");

			// Once chargers expire, Eiffel Tower powers down and reverts to Neutral
			sim.Tick(25);
			Assert.That(charge.IsExternallyPowered, Is.False);
			Assert.That(eiffel.Owner, Is.EqualTo(sim.Neutral),
				"Eiffel Tower must revert to Neutral once Tesla Trooper charging stops.");
		}

		[TestCase(TestName = "Tech rubble/overlays, explosive barrels, ammo crates, CanC4=no, trees, and ore drills match retail")]
		public void TechBuildingsExplosivePropsAndTerrainPropsParity()
		{
			// YR Tech buildings have rubble & flag/active overlays
			foreach (var tech in new[] { "caslab", "camach", "capowr" })
			{
				Assert.That(yrRules.Actors.ContainsKey(tech + ".rubble"), Is.True, $"Missing {tech}.rubble actor.");
				Assert.That(yrRules.Actors[tech].TraitInfo<SpawnActorOnDeathInfo>().Actor, Is.EqualTo(tech + ".rubble"));
			}

			// CanC4=no props
			foreach (var noC4 in new[] { "camisc01", "camisc02", "camisc06", "ammocrat" })
			{
				var ai = ra2Rules.Actors[noC4];
				Assert.That(ai.HasTraitInfo<DemolishableInfo>(), Is.False, $"{noC4} must not be C4-demolishable (CanC4=no).");
				Assert.That(ai.TraitInfos<TargetableInfo>().Any(t => t.TargetTypes.Contains("C4")), Is.False,
					$"{noC4} must not expose C4 target type.");
			}

			// Prop stat fixes
			Assert.That(ra2Rules.Actors["camsc12"].TraitInfo<HealthInfo>().HP, Is.EqualTo(100));
			Assert.That(ra2Rules.Actors["camsc12"].TraitInfo<ArmorInfo>().Type, Is.EqualTo("Wood"));
			Assert.That(ra2Rules.Actors["carus02a"].TraitInfo<ArmorInfo>().Type, Is.EqualTo("Steel"));
			Assert.That(ra2Rules.Actors["carus02b"].TraitInfo<ArmorInfo>().Type, Is.EqualTo("Steel"));

			// Trees require force-fire & are not auto-targeted; Ore Drills emit green terrain light
			var treeTarget = ra2Rules.Actors["tree01"].TraitInfo<TargetableInfo>();
			Assert.That(treeTarget.RequiresForceFire, Is.True, "Trees must require force-fire (TreeTargeting=no).");
			Assert.That(treeTarget.TargetTypes.Contains("NoAutoTarget"), Is.True);

			var drillLight = ra2Rules.Actors["tibtre01"].TraitInfoOrDefault<TerrainLightSourceInfo>();
			Assert.That(drillLight, Is.Not.Null, "Ore Drills must emit retail green terrain glow.");
			Assert.That(drillLight.GreenTint, Is.GreaterThan(0.05f));

			// Barrel & Oil Derrick explosion retail RA2 vs YR versus & 4-cell spread
			var ra2BarrelDam = ra2Rules.Weapons["largebarrelexplode"].Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(ra2BarrelDam.Damage, Is.EqualTo(200));
			Assert.That(ra2BarrelDam.Range.Length, Is.GreaterThanOrEqualTo(2));
			Assert.That(ra2BarrelDam.Range[1], Is.EqualTo(WDist.FromCells(4)));
			Assert.That(ra2BarrelDam.Versus["Wood"], Is.EqualTo(200));
			Assert.That(ra2BarrelDam.Versus["Steel"], Is.EqualTo(90));
			Assert.That(ra2BarrelDam.Versus["Concrete"], Is.EqualTo(50));

			var yrBarrelDam = yrRules.Weapons["largebarrelexplode"].Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(yrBarrelDam.Versus["Steel"], Is.EqualTo(200));
			Assert.That(yrBarrelDam.Versus["Concrete"], Is.EqualTo(200));

			// Live simulation: destroying an ammo crate triggers 4-cell staggered chain reaction to a barrel 3 cells away
			using var sim = new WorldSim(yrModData, yrMapTemplateDir, destroyableBridges: true);
			var blastOrigin = sim.Cell(12, 24);
			var ammo = sim.Spawn("ammocrat", sim.Neutral, blastOrigin);
			var barrel = sim.Spawn("camisc01", sim.Neutral, blastOrigin + new CVec(3, 0));
			sim.Tick(2);

			ammo.Kill(sim.Allies.PlayerActor);
			sim.Tick(2);
			Assert.That(barrel.IsDead, Is.False, "DelayKill stagger (5 ticks) should keep distant barrel alive briefly before blast arrives.");
			sim.Tick(10);
			Assert.That(barrel.IsDead, Is.True, "Ammo crate 4-cell blast must chain-detonate barrel 3 cells away.");
		}

		[TestCase(TestName = "Crates, animals, armed civilians, neutral vehicles, and YR world actors match retail parity")]
		public void CratesWildlifeCiviliansNeutralVehiclesAndYRActorsParity()
		{
			// Crates: unlimited units in 3-cell radius
			var crateInfo = ra2Rules.Actors["crate"];
			Assert.That(crateInfo.TraitInfo<LevelUpCrateActionInfo>().MaxExtraCollectors, Is.EqualTo(-1));
			foreach (var action in crateInfo.TraitInfos<GrantExternalConditionCrateActionInfo>())
				Assert.That(action.MaxExtraCollectors, Is.EqualTo(-1));

			// Wildlife & armed civilians & neutral vehicles
			Assert.That(ra2Rules.Actors["cow"].HasTraitInfo<MindControllableInfo>(), Is.True);
			Assert.That(ra2Rules.Actors["cow"].HasTraitInfo<ScaredyCatInfo>(), Is.True);
			var biteDam = ra2Rules.Weapons["alligatorbite"].Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(biteDam.Versus["None"], Is.EqualTo(200));
			Assert.That(biteDam.Versus["Heavy"], Is.EqualTo(1));

			foreach (var armedCiv in new[] { "civa", "civb", "civc", "ctech", "vladimir", "pentgen", "ssrv" })
			{
				Assert.That(ra2Rules.Actors[armedCiv].TraitInfos<ArmamentInfo>().Any(a => a.Weapon == "Pistola"), Is.True,
					$"{armedCiv} must be armed with Pistola.");
			}

			Assert.That(ra2Rules.Actors["car"].HasTraitInfo<MustBeDestroyedInfo>(), Is.False);
			Assert.That(ra2Rules.Actors["car"].TraitInfo<ValuedInfo>().Cost, Is.EqualTo(0));
			Assert.That(ra2Rules.Actors["bus"].TraitInfo<CargoInfo>().MaxWeight, Is.EqualTo(5));
			Assert.That(ra2Rules.Actors["limo"].TraitInfo<CargoInfo>().MaxWeight, Is.EqualTo(5));
			Assert.That(ra2Rules.Actors["propa"].TraitInfo<CargoInfo>().MaxWeight, Is.EqualTo(5));
			Assert.That(yrRules.Actors["ddbx"].TraitInfo<CargoInfo>().MaxWeight, Is.EqualTo(5));

			// Verify representative missing RA2 & YR world actors exist
			Assert.That(ra2Rules.Actors.ContainsKey("ctech"), Is.True);
			Assert.That(ra2Rules.Actors.ContainsKey("tstlamp"), Is.True);
			Assert.That(ra2Rules.Actors.ContainsKey("mayan"), Is.True);

			string[] requiredYRActors =
			[
				"tree29", "tree36", "lunrk1", "lunrk6", "cabarr01", "cabarr02", "cabunk03", "cabunk04",
				"camorr01", "camorr10", "cala01", "cala02", "cala15", "calond01", "calond02", "calond06",
				"caegyp01", "caegyp06", "casanf01", "casanf18", "caseat01", "caseat02", "casydn01", "casydn03",
				"caurb01", "caurb03", "capark04", "capark06", "casin03e", "casin03s", "camsc12a",
				"caeast01", "caeast02", "napsyb", "napsya", "catran01", "catran03", "camoon01",
				"catime01", "catime02", "yapppt", "yacomd", "yarock",
				"jeep", "bcab", "ycab", "ddbx", "ambu", "ftrk", "civp", "doly", "cblc",
				"caml", "dnoa", "dnob", "stln", "clnt", "arnd", "eins", "rmnv", "mumy", "wwlf"
			];
			foreach (var actorName in requiredYRActors)
				Assert.That(yrRules.Actors.ContainsKey(actorName), Is.True, $"Missing YR world actor '{actorName}'.");

			// Live simulation: crate 3-cell radius levels up ALL 6 clustered tanks (no 4-extra cap)
			using var sim = new WorldSim(yrModData, yrMapTemplateDir, destroyableBridges: true);
			var crateCell = sim.Cell(10, 34);
			var crate = sim.Spawn("crate", sim.Neutral, crateCell);
			var tanks = new[]
			{
				sim.Spawn("mtnk", sim.Allies, crateCell + new CVec(0, 1)),
				sim.Spawn("mtnk", sim.Allies, crateCell + new CVec(-1, 0)),
				sim.Spawn("mtnk", sim.Allies, crateCell + new CVec(1, 0)),
				sim.Spawn("mtnk", sim.Allies, crateCell + new CVec(0, -1)),
				sim.Spawn("mtnk", sim.Allies, crateCell + new CVec(-1, 1)),
				sim.Spawn("mtnk", sim.Allies, crateCell + new CVec(1, 1)),
			};
			sim.Tick(2);

			crate.Trait<LevelUpCrateAction>().Activate(tanks[0]);
			sim.Tick(3);
			Assert.That(tanks.All(t => t.Trait<GainsExperience>().Level >= 1), Is.True,
				"LevelUpCrateAction must promote ALL eligible friendly units within 3 cells (6/6, not capped at 5).");

			// Live simulation: Genetic Mutator mutates human civ1 into Brute while leaving cow/caml/dnoa untouched
			var mutator = sim.Spawn("yagntc", sim.Yuri, sim.Cell(20, 12));
			var mutCell = sim.Cell(18, 36);
			var civ = sim.Spawn("civ1", sim.Neutral, mutCell);
			var cow = sim.Spawn("cow", sim.Neutral, mutCell + new CVec(1, 0));
			var camel = sim.Spawn("caml", sim.Neutral, mutCell + new CVec(0, 1));
			var trex = sim.Spawn("dnoa", sim.Neutral, mutCell + new CVec(1, 1));
			sim.Tick(2);

			var mutatorPower = mutator.Trait<GeneticMutatorPower>();
			var spm = sim.Yuri.PlayerActor.Trait<SupportPowerManager>();
			mutatorPower.Activate(mutator, new Order(mutatorPower.Info.OrderName, sim.Yuri.PlayerActor, Target.FromCell(sim.World, mutCell), false), spm);
			sim.Tick(5);

			Assert.That(civ.IsDead || civ.Disposed, Is.True, "Genetic Mutator must dissolve human civilian immediately into GENDEATH.");
			Assert.That(cow.IsDead, Is.False, "Genetic Mutator must not mutate non-human Cow.");
			Assert.That(camel.IsDead, Is.False, "Genetic Mutator must not mutate non-human Camel.");
			Assert.That(trex.IsDead, Is.False, "Genetic Mutator must not mutate non-human T-Rex.");

			sim.Tick(60);
			Assert.That(sim.World.Actors.Any(a => !a.IsDead && a.Info.Name == "brute" && a.Owner == sim.Yuri), Is.True,
				"Genetic Mutator must spawn Yuri Brute once the 60-tick GENDEATH sequence finishes.");

			// Live simulation: Mind Control works on Cow and fails on MindControl-immune T-Rex
			var yuri = sim.Spawn("yuri", sim.Yuri, mutCell + new CVec(2, 0));
			sim.Tick(2);
			Assert.That(cow.TraitOrDefault<MindControllable>(), Is.Not.Null);
			cow.Trait<MindControllable>().LinkMaster(cow, yuri);
			sim.Tick(2);
			Assert.That(cow.Owner, Is.EqualTo(sim.Yuri), "Yuri must be able to mind-control a Cow.");
			Assert.That(trex.TraitOrDefault<MindControllable>(), Is.Null, "T-Rex must remain immune to psionics.");
		}

		[TestCase(TestName = "Official RA2 and YR retail maps convert with zero unknown actors, zero unknown overlays, and valid elevated bridges")]
		public void OfficialRetailMapsConvertWithZeroUnknownsAndElevatedBridges()
		{
			var localContentDir = Path.Combine(engineDir, ".home", "Content", "ra2");
			if (!File.Exists(Path.Combine(localContentDir, "multi.mix"))
				|| !File.Exists(Path.Combine(localContentDir, "multimd.mix")))
				Assert.Ignore("Local retail multi.mix / multimd.mix not present under .home/Content/ra2.");

			var prevRetailEnv = Environment.GetEnvironmentVariable("NURA2_RETAIL_DIR");
			var scanSupportDir = Path.Combine(Path.GetTempPath(), "nura2-retail-scan-" + Guid.NewGuid().ToString("N"));
			var prevSupport = Platform.SetSupportDirForTests(scanSupportDir);
			ModData localRa2 = null;
			ModData localYr = null;

			try
			{
				Environment.SetEnvironmentVariable("NURA2_RETAIL_DIR", localContentDir);
				var mods = new InstalledMods([Path.Combine(engineDir, "mods")], []);

				localRa2 = new ModData(mods["ra2"], mods);
				Game.ModData = localRa2;
				var (ra2Converted, ra2High, ra2Placeholders, ra2DeadGaps, ra2UnknownActors, ra2UnknownOverlays, ra2OtherLogs) =
					ScanArchive(localRa2, Path.Combine(localContentDir, "multi.mix"), "missions.pkt");
				TestContext.Out.WriteLine(
					$"RA2 retail scan: {ra2Converted} maps, {ra2High} high-bridge maps, " +
					$"{ra2Placeholders} placeholders, {ra2DeadGaps} pre-destroyed gap cells.");
				Assert.That(ra2Converted, Is.GreaterThanOrEqualTo(80));
				Assert.That(ra2UnknownActors, Is.Empty, "RA2 official maps had unknown actors.");
				Assert.That(ra2UnknownOverlays, Is.Empty, "RA2 official maps had unknown overlays.");
				Assert.That(ra2OtherLogs, Is.Empty, "RA2 official maps logged unexpected conversion warnings.");
				Assert.That(ra2High, Is.GreaterThanOrEqualTo(18));
				Assert.That(ra2DeadGaps, Is.GreaterThan(0), "Expected pre-destroyed bridge gap reconstruction (e.g. Isle of War).");

				localYr = new ModData(mods["yr"], mods);
				Game.ModData = localYr;
				var (yrConverted, yrHigh, yrPlaceholders, yrDeadGaps, yrUnknownActors, yrUnknownOverlays, yrOtherLogs) =
					ScanArchive(localYr, Path.Combine(localContentDir, "multimd.mix"), "missionsmd.pkt");
				TestContext.Out.WriteLine(
					$"YR retail scan: {yrConverted} maps, {yrHigh} high-bridge maps, " +
					$"{yrPlaceholders} placeholders, {yrDeadGaps} pre-destroyed gap cells.");
				Assert.That(yrConverted, Is.GreaterThanOrEqualTo(150));
				Assert.That(yrUnknownActors, Is.Empty, "YR official maps had unknown actors.");
				Assert.That(yrUnknownOverlays, Is.Empty, "YR official maps had unknown overlays.");
				Assert.That(yrOtherLogs, Is.Empty, "YR official maps logged unexpected conversion warnings.");
				Assert.That(yrHigh, Is.GreaterThanOrEqualTo(45));
				Assert.That(yrDeadGaps, Is.GreaterThan(0), "Expected pre-destroyed YR bridge gap reconstruction.");

				// Verify Bay of Pigs and Isle of War open into valid Maps with ElevatedBridgePlaceholder rules
				localYr.MapCache.LoadMaps(localYr);
				foreach (var mapTitle in new[] { "Bay of Pigs", "Isle of War" })
				{
					var preview = localYr.MapCache.FirstOrDefault(m => m.Status == MapStatus.Available && m.Title == mapTitle);
					Assert.That(preview, Is.Not.Null, $"Expected retail YR map '{mapTitle}' to load.");
					using var opened = preview.ToMap();
					Assert.That(opened.InvalidCustomRules, Is.False,
						$"Map '{mapTitle}' had invalid custom rules: {opened.InvalidCustomRulesException}");
					var placeholders = opened.Rules.Actors[SystemActors.World].TraitInfos<ElevatedBridgePlaceholderInfo>().ToList();
					Assert.That(placeholders.Count, Is.GreaterThan(0),
						$"Map '{mapTitle}' must emit World ElevatedBridgePlaceholder traits.");
				}
			}
			finally
			{
				localYr?.Dispose();
				localRa2?.Dispose();
				Game.ModData = yrModData;
				Environment.SetEnvironmentVariable("NURA2_RETAIL_DIR", prevRetailEnv);
				Platform.SetSupportDirForTests(prevSupport);
				try
				{
					if (Directory.Exists(scanSupportDir))
						Directory.Delete(scanSupportDir, true);
				}
				catch
				{
				}
			}
		}

		static (
			int Converted,
			int HighBridgeMaps,
			int Placeholders,
			int DeadGapCells,
			List<string> UnknownActors,
			List<string> UnknownOverlays,
			List<string> OtherLogs)
			ScanArchive(ModData modData, string archivePath, string pktName)
		{
			var unknownActors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var unknownOverlays = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var otherLogs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var converted = 0;
			var highBridgeMaps = 0;
			var placeholders = 0;
			var deadGapCells = 0;

			Assert.That(modData.DefaultFileSystem.TryOpen(pktName, out var pktStream), Is.True, $"Missing {pktName}.");
			var catalog = PktMapCatalog.Parse(pktStream, null);

			using var fs = File.OpenRead(archivePath);
			Assert.That(modData.ModFiles.TryParsePackage(fs, archivePath, out var mapPkg), Is.True, $"Failed to open {archivePath}.");
			using (mapPkg)
			{
				foreach (var item in catalog)
				{
					string[] cands =
					[
						item.MapId + ".map", item.MapId + ".yrm", item.MapId + ".mpr",
						item.MapId.ToLowerInvariant() + ".map", item.MapId.ToLowerInvariant() + ".yrm", item.MapId.ToLowerInvariant() + ".mpr"
					];
					var actual = cands.FirstOrDefault(mapPkg.Contains);
					if (actual == null)
						continue;

					using var stream = mapPkg.GetStream(actual);
					if (stream == null)
						continue;

					var logs = new List<string>();
					var result = RA2MapConverter.Convert(modData, stream, actual, new RA2MapConversionOptions(LogDiagnostic: logs.Add));
					converted++;

					foreach (var msg in logs)
					{
						if (msg.Contains("unknown actor type:", StringComparison.OrdinalIgnoreCase))
							unknownActors.Add(msg);
						else if (msg.Contains("unknown overlay", StringComparison.OrdinalIgnoreCase)
							|| msg.Contains("unsupported overlay", StringComparison.OrdinalIgnoreCase))
							unknownOverlays.Add(msg);
						else if (!msg.Contains("out-of-bounds", StringComparison.OrdinalIgnoreCase))
							otherLogs.Add($"{actual}: {msg}");
					}

					var yamlText = Encoding.UTF8.GetString(result.MapYamlBytes);
					var eb = yamlText.Split("ElevatedBridgePlaceholder@").Length - 1;
					if (eb > 0)
					{
						highBridgeMaps++;
						placeholders += eb;
					}

					deadGapCells += yamlText.Split(": bridge1_d").Length - 1
						+ yamlText.Split(": bridge2_d").Length - 1
						+ yamlText.Split(": bridgb1_d").Length - 1
						+ yamlText.Split(": bridgb2_d").Length - 1;
				}
			}

			return (converted, highBridgeMaps, placeholders, deadGapCells, unknownActors.ToList(), unknownOverlays.ToList(), otherLogs.ToList());
		}

		sealed class WorldSim : IDisposable
		{
			static readonly FieldInfo GameOrderManagerField =
				typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic);

			readonly OrderManager orderManager;
			readonly OrderManager previousOrderManager;

			public World World { get; }
			public Player Allies { get; }
			public Player Soviets { get; }
			public Player Yuri { get; }
			public Player Neutral { get; }
			public CPos BridgeOrigin => new MPos(14, 28).ToCPos(World.Map);

			public WorldSim(ModData modData, string mapTemplateDir, bool destroyableBridges)
			{
				Game.ModData = modData;

				var reloaded = new Map(modData, new Folder(mapTemplateDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"World interactivity test map custom rules failed to load: {reloaded.InvalidCustomRulesException}");

				orderManager = new OrderManager(new EchoConnection());
				previousOrderManager = (OrderManager)GameOrderManagerField.GetValue(null);
				GameOrderManagerField.SetValue(null, orderManager);

				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 42;
				lobbyInfo.GlobalSettings.LobbyOptions[DestroyableBridgesInfo.LobbyOptionId] = new Session.LobbyOptionState
				{
					Value = destroyableBridges ? "True" : "False",
					PreferredValue = destroyableBridges ? "True" : "False"
				};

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

				Neutral = World.Players.Single(p => p.InternalName == "Neutral");
				Allies = World.Players.Single(p => p.InternalName == "Multi0");
				Soviets = World.Players.Single(p => p.InternalName == "Multi1");
				Yuri = World.Players.Single(p => p.InternalName == "Multi2");
			}

			public static string CreateMapTemplate(ModData modData)
			{
				var mapDir = Path.Combine(Path.GetTempPath(), "nura2-world-interactivity-map-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(mapDir);

				var terrainInfo = (ITemplatedTerrainInfo)modData.DefaultTerrainInfo["TEMPERATE"];
				var map = new Map(modData, terrainInfo, new Size(32, 64))
				{
					Title = "World Interactivity Parity Test Map",
					Author = "Test",
					Bounds = new Rectangle(1, 1, 30, 62),
					Visibility = MapVisibility.Lobby
				};
				map.PlayerDefinitions = new MapPlayers(map.Rules, 3).ToMiniYaml();

				var spawn0 = new MPos(5, 10).ToCPos(map);
				var spawn1 = new MPos(24, 10).ToCPos(map);
				var spawn2 = new MPos(14, 48).ToCPos(map);
				map.ActorDefinitions =
				[
					new MiniYamlNode("Actor0", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn0.X},{spawn0.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor1", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn1.X},{spawn1.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor2", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn2.X},{spawn2.Y}"), new MiniYamlNode("Owner", "Neutral")]))
				];

				var rulesNodes = BuildHeadlessActorRules(modData, map);
				var weaponsNodes = BuildHeadlessWeapons(modData);
				map.RuleDefinitions = new MiniYaml("", rulesNodes);
				map.WeaponDefinitions = new MiniYaml("", weaponsNodes);

				using (var folder = new Folder(mapDir))
					map.Save(folder);

				return mapDir;
			}

			static List<MiniYamlNode> BuildHeadlessActorRules(ModData modData, Map map)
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
					"ProductionIconOverlayManager", "PlayerRadarTerrain", "PlaceBeacon", "ConquestVictoryConditions",
					"ModularBot", "HackyAI", "BaseBuilderBotModule", "UnitBuilderBotModule",
					"HarvesterBotModule", "SquadManagerBotModule", "BuildingRepairBotModule",
					"CaptureManagerBotModule", "GarrisonBotModule", "RA2TacticsBotModule",
					"McvManagerBotModule", "SupportPowerBotModule", "ForfeitBotModule"
				};

				var headlessActorSet = new HashSet<string>
				{
					"world", "player", "mpspawn",
					"cabhut", "bridge1", "bridge1_d",
					"canewy05", "capars01", "capars01.rubble", "camex01",
					"camisc01", "ammocrat",
					"crate", "yagntc",
					"e1", "e2", "init", "engineer", "ivan", "shk", "yuri", "brute",
					"civ1", "cow", "caml", "dnoa", "mtnk"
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

				nodes.Add(new MiniYamlNode("crate", new MiniYaml("",
				[
					new MiniYamlNode("LevelUpCrateAction", new MiniYaml("", [new MiniYamlNode("-Sequence", "")])),
					new MiniYamlNode("HealActorsCrateAction", new MiniYaml("", [new MiniYamlNode("-Sequence", "")])),
					new MiniYamlNode("GrantExternalConditionCrateAction@armor", new MiniYaml("", [new MiniYamlNode("-Sequence", "")])),
					new MiniYamlNode("GrantExternalConditionCrateAction@firepower", new MiniYaml("", [new MiniYamlNode("-Sequence", "")])),
					new MiniYamlNode("GrantExternalConditionCrateAction@speed", new MiniYaml("", [new MiniYamlNode("-Sequence", "")]))
				])));

				// Add an ElevatedBridgePlaceholder covering BridgeOrigin + (-1..4, -1..1) (segments at 0..3, 0)
				var bridgeStart = new MPos(14, 28).ToCPos(map);
				var worldChildren = new List<MiniYamlNode>
				{
					new("ElevatedBridgePlaceholder@eb0", new MiniYaml("",
					[
						new("Location", FieldSaver.FormatValue(bridgeStart + new CVec(-1, -1))),
						new("Orientation", "X"),
						new("Length", "5"),
						new("Height", "4"),
						new("TerrainType", "Bridge")
					]))
				};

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
							if (worldStripTypes.Contains(typeName)
								|| typeName.Contains("Palette", StringComparison.Ordinal)
								|| typeName.Contains("PostProcess", StringComparison.Ordinal))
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

							if (actorName == "crate" && typeName is "Crate" or "RenderSprites")
								continue;

							if (actorName is "camisc01" or "ammocrat" && typeName == "FireWarheadsOnDeath")
								continue;

							if (actorName is "bridge1" && typeName == "SpawnActorOnDeath")
								continue;

							if (typeName.StartsWith("With", StringComparison.Ordinal)
								|| typeName.StartsWith("Render", StringComparison.Ordinal)
								|| typeName is "QuantizeFacingsFromSequence" or "TimedConditionBar"
									or "ProductionBar" or "SupportPowerChargeBar"
									or "FootprintPlaceBuildingPreview" or "ActorPreviewPlaceBuildingPreview"
									or "LeavesTrails" or "TerrainLightSource" or "FrozenUnderFog"
									or "IsometricSelectionDecorations" or "SelectionDecorations"
									or "Disguise" or "Explodes"
									or "Refinery" or "DockHost" or "FreeActor" or "RallyPoint"
									or "SpawnActorOnDeath" or "CashTrickler"
									or "ShakeOnDeath" or "AmbientSound")
							{
								removals.Add(new MiniYamlNode("-" + key, ""));
								if (typeName == "QuantizeFacingsFromSequence")
									removals.Add(new MiniYamlNode("BodyOrientation", new MiniYaml("", [new MiniYamlNode("QuantizedFacings", "0")])));
							}
						}
					}

					if (actorName == "world")
						removals.AddRange(worldChildren);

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

			public CPos Cell(int u, int v) => new MPos(u, v).ToCPos(World.Map);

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
