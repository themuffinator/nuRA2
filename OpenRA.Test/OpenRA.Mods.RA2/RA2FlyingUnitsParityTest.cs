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
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.Common.Traits.Sound;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.RA2.Warheads;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2FlyingUnitsParityTest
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
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-flying-parity-test-" + Guid.NewGuid().ToString("N"));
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
			ra2MapTemplateDir = FlyingSim.CreateMapTemplate(ra2ModData, "TEMPERATE");
			Game.ModData = yrModData;
			yrMapTemplateDir = FlyingSim.CreateMapTemplate(yrModData, "DESERT");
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

		[TestCase(TestName = "Flying Units: full retail RA2 & YR rules, weapons, audio, animations, and crash husks across all aircraft")]
		public void AllFlyingUnitsRetailRulesParity()
		{
			// 1. Harrier (orca) & Black Eagle (beag)
			var orca = ra2Rules.Actors["orca"];
			var orcaAir = orca.TraitInfo<AircraftInfo>();
			Assert.That(orcaAir.TakeoffSounds, Does.Contain("vintupa.wav"));
			Assert.That(orcaAir.LandingSounds, Does.Contain("vintdna.wav"));
			Assert.That(orcaAir.Roll.Angle, Is.GreaterThan(0));
			Assert.That(orcaAir.RollSpeed.Angle, Is.GreaterThan(0));
			Assert.That(orca.TraitInfoOrDefault<LeavesTrailsInfo>(), Is.Not.Null);

			var orcaHusk = ra2Rules.Actors["orcahusk"].TraitInfo<FallsToEarthInfo>();
			Assert.That(orcaHusk.CrashSounds, Does.Contain("vintdiea.wav"));
			Assert.That(orcaHusk.TargetPitch, Is.Not.EqualTo(WAngle.Zero));
			Assert.That(orcaHusk.Moves, Is.True);

			var beag = ra2Rules.Actors["beag"];
			Assert.That(beag.TraitInfo<BuildableInfo>().Description, Is.EqualTo("actor-beag.description"));
			var beagHusk = ra2Rules.Actors["beaghusk"].TraitInfo<FallsToEarthInfo>();
			Assert.That(beagHusk.CrashSounds, Does.Contain("vblediea.wav"));

			var maverick = ra2Rules.Weapons["maverick"];
			var maverickDam = maverick.Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(maverickDam.Range, Is.EqualTo((WDist[])[WDist.Zero, new WDist(410), new WDist(411)]));
			Assert.That(maverickDam.Falloff, Is.EqualTo((int[])[100, 100, 0]));
			Assert.That(maverickDam.ValidTargets.Contains("Wall"), Is.True);
			Assert.That(maverickDam.Versus["Concrete"], Is.EqualTo(75));

			// 2. Nighthawk Transport (shad) — RA2 ground-only vs YR AA+AG QuadShell + Iron Curtain + rotor husk
			var ra2Shad = ra2Rules.Actors["shad"];
			Assert.That(ra2Shad.TraitInfos<ExternalConditionInfo>().Any(c => c.Condition == "invulnerability"), Is.True);
			Assert.That(ra2Shad.TraitInfos<ArmamentInfo>().All(a => a.LocalOffset.Contains(new WVec(175, 0, 10))), Is.True);
			Assert.That(ra2Shad.TraitInfoOrDefault<LeavesTrailsInfo>(), Is.Not.Null);

			var shadHusk = ra2Rules.Actors["shadhusk"];
			Assert.That(shadHusk.TraitInfoOrDefault<WithVoxelHelicopterBodyInfo>(), Is.Not.Null);
			Assert.That(shadHusk.TraitInfo<FallsToEarthInfo>().CrashSounds, Does.Contain("vblhdiea.wav"));
			Assert.That(shadHusk.TraitInfo<FallsToEarthInfo>().Explosion, Is.EqualTo("PlaneExplode"));

			Assert.That(ra2Rules.Weapons["blackhawkcannon"].ValidTargets.Contains("Air"), Is.False);
			Assert.That(yrRules.Weapons["blackhawkcannon"].ValidTargets.Contains("Air"), Is.True);
			Assert.That(yrRules.Weapons["blackhawkcannone"].ValidTargets.Contains("Air"), Is.True);
			Assert.That(yrRules.Weapons["blackhawkcannon"].Warheads.OfType<SpreadDamageWarhead>().First().Versus["Plate"], Is.EqualTo(80));
			Assert.That(yrRules.Weapons["blackhawkcannone"].Warheads.OfType<SpreadDamageWarhead>().First().Versus["Plate"], Is.EqualTo(100));

			// 3. Rocketeer (jumpjet) — jetpack loop, no hover wobble, no force-land, RA2 vs YR SSA, RocketeerCrash
			var jumpjet = ra2Rules.Actors["jumpjet"];
			var jjAir = jumpjet.TraitInfo<AircraftInfo>();
			Assert.That(jjAir.CanForceLand, Is.False);
			Assert.That(jjAir.IdleBehavior, Is.EqualTo(IdleBehaviorType.None));
			Assert.That(jumpjet.TraitInfoOrDefault<HoversInfo>(), Is.Null, "Retail JUMPJET has JumpjetNoWobbles=yes.");
			Assert.That(jumpjet.TraitInfos<AmbientSoundInfo>().Any(s => s.SoundFiles.Contains("iroclo2a.wav")), Is.True);

			var jjHuskFall = ra2Rules.Actors["jumpjet.husk"].TraitInfo<FallsToEarthInfo>();
			Assert.That(jjHuskFall.CrashSounds, Does.Contain("irocdiea.wav"));
			Assert.That(jjHuskFall.Explosion, Is.EqualTo("RocketeerCrash"));
			Assert.That(ra2Rules.Weapons["rocketeercrash"].Warheads.OfType<CreateEffectWarhead>().First().ImpactSounds, Does.Contain("iroccraa.wav"));

			var ra220mm = ra2Rules.Weapons["20mm"].Warheads.OfType<SpreadDamageWarhead>().First();
			var yr20mm = yrRules.Weapons["20mm"].Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(ra220mm.Versus["Plate"], Is.EqualTo(70));
			Assert.That(ra220mm.DamageTypes.Contains("Prone50Percent"), Is.True);
			Assert.That(yr20mm.Versus["Plate"], Is.EqualTo(100));
			Assert.That(yr20mm.DamageTypes.Contains("Prone80Percent"), Is.True);

			// 4. Paradrop Cargo Plane (pdplane) — fixed-wing, engine loop, crash husk
			var pdAir = ra2Rules.Actors["pdplane"].TraitInfo<AircraftInfo>();
			Assert.That(pdAir.CanHover, Is.False);
			Assert.That(pdAir.VTOL, Is.False);
			Assert.That(pdAir.CanSlide, Is.False);
			Assert.That(ra2Rules.Actors["pdplane"].TraitInfos<AmbientSoundInfo>().Any(s => s.SoundFiles.Contains("sparlo2a.wav")), Is.True);
			Assert.That(ra2Rules.Actors["pdplanehusk"].TraitInfo<FallsToEarthInfo>().CrashSounds, Does.Contain("sparlo3.wav"));

			// 5. Carrier Hornet (hornet) & Destroyer ASW Osprey (asw)
			Assert.That(ra2Rules.Actors["hornethusk"].TraitInfo<FallsToEarthInfo>().CrashSounds, Does.Contain("vhordiea.wav"));
			Assert.That(ra2Rules.Actors["aswhusk"].TraitInfo<FallsToEarthInfo>().CrashSounds, Does.Contain("vospdiea.wav"));
			Assert.That(ra2Rules.Actors["asw"].TraitInfos<ArmamentInfo>().All(a => a.LocalOffset.Contains(new WVec(0, 32, 0))), Is.True);

			var ra2HornetE = ra2Rules.Weapons["hornetbombe"].Warheads.OfType<SpreadDamageWarhead>().First();
			var yrHornetE = yrRules.Weapons["hornetbombe"].Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(ra2HornetE.Damage, Is.EqualTo(80));
			Assert.That(ra2HornetE.Range, Is.EqualTo((WDist[])[WDist.Zero, WDist.FromCells(1), new WDist(1025)]));
			Assert.That(ra2HornetE.Falloff, Is.EqualTo((int[])[100, 25, 0]));
			Assert.That(ra2HornetE.Versus["Flak"], Is.EqualTo(80));
			Assert.That(ra2HornetE.Versus["Plate"], Is.EqualTo(60));
			Assert.That(ra2HornetE.Versus["Steel"], Is.EqualTo(80));
			Assert.That(yrHornetE.Versus["Steel"], Is.EqualTo(100));

			var aswDam = ra2Rules.Weapons["aswbomb"].Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(aswDam.Versus["Steel"], Is.EqualTo(65));

			// 6. Yuri Floating Disc (disk & diskhusk) — spinning disktur, cruise altitude 5600, Iron Curtain, crates, global voice, hover loop, diskray drain, tilt crash
			var disk = yrRules.Actors["disk"];
			var diskAir = disk.TraitInfo<AircraftInfo>();
			Assert.That(diskAir.CruiseAltitude.Length, Is.EqualTo(5600));
			Assert.That(diskAir.CanForceLand, Is.False);
			Assert.That(diskAir.TakeOffOnCreation, Is.True);
			Assert.That(disk.TraitInfos<ExternalConditionInfo>().Any(c => c.Condition == "invulnerability"), Is.True);
			Assert.That(disk.TraitInfos<ExternalConditionInfo>().Any(c => c.Condition == "crate-firepower"), Is.True);
			Assert.That(disk.TraitInfos<AmbientSoundInfo>().Any(s => s.SoundFiles.Contains("vflolo2a.wav")), Is.True);
			Assert.That(disk.TraitInfoOrDefault<VoiceAnnouncementInfo>()?.Voice, Is.EqualTo("Build"));
			Assert.That(disk.TraitInfoOrDefault<WithVoxelSpinningOverlayInfo>()?.Sequence, Is.EqualTo("turret"));
			Assert.That(disk.TraitInfoOrDefault<SpawnActorOnDeathInfo>()?.Actor, Is.EqualTo("diskhusk"));

			var diskHusk = yrRules.Actors["diskhusk"];
			var diskHuskFall = diskHusk.TraitInfo<FallsToEarthInfo>();
			Assert.That(diskHuskFall.Explosion, Is.EqualTo("FloatingDiscCrash"));
			Assert.That(diskHuskFall.CrashSounds, Does.Contain("vflodiea.wav"));
			Assert.That(diskHuskFall.TargetPitch, Is.Not.EqualTo(WAngle.Zero));
			Assert.That(diskHuskFall.TargetRoll, Is.Not.EqualTo(WAngle.Zero));
			Assert.That(diskHusk.TraitInfoOrDefault<WithVoxelSpinningOverlayInfo>()?.Sequence, Is.EqualTo("turret"));

			var diskDrainEffects = yrRules.Weapons["diskdrain"].Warheads.OfType<CreateEffectWarhead>().ToArray();
			Assert.That(diskDrainEffects.Any(e => e.Image == "diskray"), Is.True);

			var diskCrashDam = yrRules.Weapons["floatingdisccrash"].Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(diskCrashDam.Damage, Is.EqualTo(25));
			Assert.That(diskCrashDam.Range, Is.EqualTo((WDist[])[WDist.Zero, WDist.FromCells(2), new WDist(2049)]));

			// 7. Boris MiG (bpln & bplnhusk) & Soviet Spy Plane (spyp & spyphusk)
			var bpln = yrRules.Actors["bpln"];
			Assert.That(bpln.TraitInfos<AmbientSoundInfo>().Any(s => s.SoundFiles.Contains("vblelo2a.wav")), Is.True);
			Assert.That(bpln.TraitInfoOrDefault<VoicedInfo>()?.VoiceSet, Is.EqualTo("MigVoice"));
			Assert.That(bpln.TraitInfoOrDefault<SpawnActorOnDeathInfo>()?.Actor, Is.EqualTo("bplnhusk"));
			Assert.That(yrRules.Actors["bplnhusk"].TraitInfo<FallsToEarthInfo>().CrashSounds, Does.Contain("vintdiea.wav"));
			Assert.That(yrRules.Weapons["borisflare"].Warheads.OfType<CallAirstrikeWarhead>().First().LaunchSounds, Does.Contain("vmigmoa.wav"));

			var spyp = yrRules.Actors["spyp"];
			Assert.That(spyp.TraitInfoOrDefault<WithVoxelHelicopterBodyInfo>(), Is.Not.Null,
				"Spy Plane must use WithVoxelHelicopterBody so its 2-frame twin propellers animate in flight.");
			Assert.That(spyp.TraitInfos<AmbientSoundInfo>().Any(s => s.SoundFiles.Contains("vspylo2a.wav")), Is.True);
			Assert.That(spyp.TraitInfoOrDefault<SpawnActorOnDeathInfo>()?.Actor, Is.EqualTo("spyphusk"));
			Assert.That(yrRules.Actors["spyphusk"].TraitInfo<FallsToEarthInfo>().CrashSounds, Does.Contain("vspylo3a.wav"));
			Assert.That(yrRules.Actors["naradr"].TraitInfo<AirstrikePowerInfo>().CameraSound, Is.EqualTo("vspysnap.wav"));
		}

		[TestCase(TestName = "Simulation: Harrier build progress starts immediately, tracks pad capacity, darkens at 4/4, and normalizes casing")]
		public void Sim_HarrierBuildProgressAndPadCapacity()
		{
			using var sim = new FlyingSim(ra2ModData, ra2MapTemplateDir);
			sim.Allies.PlayerActor.Trait<PlayerResources>().GiveCash(50000);

			_ = sim.Spawn("gapowr", sim.Allies, sim.Cell(4, 8));
			_ = sim.Spawn("amradr", sim.Allies, sim.Cell(8, 8));
			var queue = sim.Allies.PlayerActor.TraitsImplementing<ClassicProductionQueue>().First(q => q.Info.Type == "Aircraft");
			var orcaInfo = sim.World.Map.Rules.Actors["orca"];
			sim.Tick(2);

			// Initial pad usage: 0/4 owned, buildable
			Assert.That(ProductionQueue.TryGetRearmPadUsage(sim.Allies, orcaInfo, out var owned, out var inQueue, out var totalPads), Is.True);
			Assert.That(owned, Is.EqualTo(0));
			Assert.That(inQueue, Is.EqualTo(0));
			Assert.That(totalPads, Is.EqualTo(4));
			Assert.That(queue.BuildableItems().Any(a => a.Name == "orca"), Is.True);

			// Queue via uppercase "ORCA" -> normalized to canonical "orca" with immediate non-trivial TotalTime/RemainingTime
			FlyingSim.IssueOrder(Order.StartProduction(sim.Allies.PlayerActor, "ORCA", 4));
			sim.Tick(1);
			var queued = queue.AllQueued().ToList();
			Assert.That(queued.Count, Is.EqualTo(4));
			Assert.That(queued[0].Item, Is.EqualTo("orca"), "StartProduction must normalize actor casing so icon progress matching never misses.");
			Assert.That(queued[0].TotalTime, Is.GreaterThan(100), "ProductionItem must initialize with real build duration immediately.");
			Assert.That(queued[0].RemainingTime, Is.GreaterThan(100));

			// Advance a few ticks -> build progress counts down smoothly while staying visible in BuildableItems
			var timeBefore = queued[0].RemainingTime;
			sim.Tick(25);
			Assert.That(queued[0].RemainingTime, Is.LessThan(timeBefore));
			Assert.That(ProductionQueue.TryGetRearmPadUsage(sim.Allies, orcaInfo, out owned, out inQueue, out totalPads), Is.True);
			Assert.That(inQueue, Is.EqualTo(4));
			Assert.That(queue.BuildableItems().Any(a => a.Name == "orca"), Is.True,
				"In-progress queued Harriers remain active in the queue while building.");

			// Let all 4 Harriers finish -> 4/4 pads occupied -> BuildableItems excludes orca so icon darkens cleanly
			for (var i = 0; i < 4000 && sim.World.Actors.Count(a => !a.IsDead && a.Info.Name == "orca") < 4; i++)
				sim.Tick(1);

			sim.Tick(5);
			Assert.That(ProductionQueue.TryGetRearmPadUsage(sim.Allies, orcaInfo, out owned, out inQueue, out totalPads), Is.True);
			Assert.That(owned, Is.EqualTo(4));
			Assert.That(inQueue, Is.EqualTo(0));
			Assert.That(totalPads, Is.EqualTo(4));
			Assert.That(queue.BuildableItems().Any(a => a.Name == "orca"), Is.False,
				"When all airfield pads are occupied and none are queued, Harrier must leave BuildableItems so the sidebar icon darkens.");

			// Adding a second Airforce Command HQ expands capacity to 4/8 and re-enables buildability
			_ = sim.Spawn("amradr", sim.Allies, sim.Cell(14, 8));
			sim.Tick(2);
			Assert.That(ProductionQueue.TryGetRearmPadUsage(sim.Allies, orcaInfo, out owned, out inQueue, out totalPads), Is.True);
			Assert.That(owned, Is.EqualTo(4));
			Assert.That(totalPads, Is.EqualTo(8));
			Assert.That(queue.BuildableItems().Any(a => a.Name == "orca"), Is.True);
		}

		[TestCase(TestName = "Simulation: Floating Disc crashes with pitch/roll tilt & 25-dmg blast; Boris MiG & Spy Plane spawn husks; YR Nighthawk shoots air")]
		public void Sim_FloatingDiscAndOtherFlyersCrashAndCombatParity()
		{
			using var sim = new FlyingSim(yrModData, yrMapTemplateDir);

			// 1. Floating Disc climbs to cruise altitude 5600, then crashes as tilting diskhusk dealing ~25 splash damage on impact
			var disc = sim.Spawn("disk", sim.Soviets, sim.Cell(12, 12));
			FlyingSim.IssueOrder(new Order("Move", disc, Target.FromCell(sim.World, sim.Cell(12, 11)), false));
			sim.Tick(110);
			Assert.That(sim.World.Map.DistanceAboveTerrain(disc.CenterPosition).Length, Is.GreaterThanOrEqualTo(5000),
				"Floating Disc must climb to retail cruise altitude (~5600).");

			var killer = sim.Spawn("gapowr", sim.Allies, sim.Cell(4, 4));
			disc.Kill(killer);
			sim.Tick(2);
			var diskHusk = sim.World.Actors.FirstOrDefault(a => a.Info.Name == "diskhusk" && !a.IsDead);
			Assert.That(diskHusk, Is.Not.Null, "Destroyed airborne Floating Disc must spawn diskhusk.");

			var diskHuskAir = diskHusk.Trait<Aircraft>();
			var sawPitch = false;
			var sawRoll = false;
			Actor victim = null;
			var victimHpBefore = 0;
			for (var t = 0; t < 130 && !diskHusk.IsDead; t++)
			{
				if (victim == null && sim.World.Map.DistanceAboveTerrain(diskHusk.CenterPosition).Length <= 600)
				{
					victim = sim.Spawn("gapowr", sim.Allies, sim.World.Map.CellContaining(diskHusk.CenterPosition));
					victimHpBefore = victim.Trait<IHealth>().HP;
				}

				sim.Tick(1);
				if (!diskHusk.IsDead)
				{
					sawPitch |= diskHuskAir.Pitch != WAngle.Zero;
					sawRoll |= diskHuskAir.Roll != WAngle.Zero;
				}
			}

			Assert.That(sawPitch && sawRoll, Is.True, "Crashing Floating Disc must tilt in pitch and roll (TiltCrashJumpjet=yes).");
			Assert.That(diskHusk.IsDead, Is.True, "Crashing Floating Disc husk must reach ground impact and detonate.");
			Assert.That(victim, Is.Not.Null);
			Assert.That(victim.Trait<IHealth>().HP, Is.LessThan(victimHpBefore),
				"Floating Disc crash impact must deal BlimpBombEffect splash damage.");

			// 2. YR Nighthawk shoots down enemy airborne target (QuadShell AA=yes in YR)
			var shad = sim.Spawn("shad", sim.Allies, sim.Cell(6, 12));
			var enemyKirov = sim.Spawn("zep", sim.Soviets, sim.Cell(9, 12));
			FlyingSim.IssueOrder(new Order("Move", shad, Target.FromCell(sim.World, sim.Cell(6, 11)), false));
			FlyingSim.IssueOrder(new Order("Move", enemyKirov, Target.FromCell(sim.World, sim.Cell(9, 11)), false));
			sim.Tick(40);
			var kirovHpBefore = enemyKirov.Trait<IHealth>().HP;
			FlyingSim.IssueOrder(new Order("Attack", shad, Target.FromActor(enemyKirov), false));
			for (var i = 0; i < 120 && enemyKirov.Trait<IHealth>().HP == kirovHpBefore; i++)
				sim.Tick(1);

			Assert.That(enemyKirov.Trait<IHealth>().HP, Is.LessThan(kirovHpBefore),
				"YR Nighthawk BlackHawkCannon must engage airborne targets (QuadShell AA=yes).");

			// 3. Airborne Boris MiG (bpln) & Spy Plane (spyp) spawn crashing husks on death
			var mig = sim.Spawn("bpln", sim.Soviets, sim.Cell(16, 16), altitude: 3840, tickAfterSpawn: false);
			var spy = sim.Spawn("spyp", sim.Soviets, sim.Cell(18, 16), altitude: 4608, tickAfterSpawn: false);
			var targetPos = sim.World.Map.CenterOfCell(sim.Cell(12, 12));
			mig.TraitOrDefault<AttackBomber>()?.SetTarget(targetPos);
			spy.TraitOrDefault<AttackBomber>()?.SetTarget(targetPos);
			sim.Tick(2);
			mig.Kill(shad);
			spy.Kill(shad);
			sim.Tick(2);
			Assert.That(sim.World.Actors.Any(a => a.Info.Name == "bplnhusk" && !a.IsDead), Is.True,
				"Destroyed Boris MiG must spawn crashing bplnhusk.");
			Assert.That(sim.World.Actors.Any(a => a.Info.Name == "spyphusk" && !a.IsDead), Is.True,
				"Destroyed Soviet Spy Plane must spawn crashing spyphusk.");
		}

		sealed class FlyingSim : IDisposable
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
				var tempDir = Path.Combine(Path.GetTempPath(), "nura2-flying-sim-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(tempDir);

				var terrainInfo = modData.DefaultTerrainInfo[tileset];
				var map = new Map(modData, terrainInfo, new Size(28, 28));
				map.SetBounds(new PPos(1, 1), new PPos(26, 26));

				foreach (var cell in map.AllCells)
					map.Tiles[cell] = new TerrainTile(0, 0);

				var spawn0 = new MPos(6, 8).ToCPos(map);
				var spawn1 = new MPos(20, 8).ToCPos(map);

				map.PlayerDefinitions = MiniYaml.FromString(HeadlessPlayersYaml, "flying-test-players").ToList();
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
					"gapowr", "amradr",
					"orca", "orcahusk", "shad", "shadhusk", "zep", "zephusk",
					"disk", "diskhusk", "bpln", "bplnhusk", "spyp", "spyphusk"
				};

				nodes.Add(new MiniYamlNode("^ExistsInWorld", new MiniYaml("", [new MiniYamlNode("-RenderDebugState", "")])));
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
									or "ShakeOnDeath" or "AmbientSound" or "ParatroopersPower" or "InfiltrateForSupportPowerReset")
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

			public FlyingSim(ModData modData, string mapTemplateDir)
			{
				Game.ModData = modData;
				var reloaded = new Map(modData, new Folder(mapTemplateDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Headless test map custom rules failed to load: {reloaded.InvalidCustomRulesException}");

				previousOrderManager = (OrderManager)GameOrderManagerField.GetValue(null);
				orderManager = new OrderManager(new EchoConnection());
				GameOrderManagerField.SetValue(null, orderManager);

				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 42;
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

			public CPos Cell(int u, int v) => new MPos(u, v).ToCPos(World.Map);

			public Actor Spawn(string actorType, Player owner, CPos cell, int altitude = 0, bool tickAfterSpawn = true)
			{
				var td = new TypeDictionary
				{
					new OwnerInit(owner),
					new FactionInit(owner.Faction.InternalName),
					new LocationInit(cell),
					new FacingInit(WAngle.Zero)
				};

				if (altitude > 0)
				{
					var pos = World.Map.CenterOfCell(cell) + new WVec(0, 0, altitude);
					td.Add(new CenterPositionInit(pos));
				}

				var actor = World.CreateActor(actorType, td);
				if (tickAfterSpawn)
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
