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
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2CombatAndTargetingParityTest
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
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-combat-parity-support-" + Guid.NewGuid().ToString("N"));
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
			ra2MapTemplateDir = CombatSim.CreateMapTemplate(ra2ModData, "TEMPERATE");

			yrModData = new ModData(mods["yr"], mods);
			Game.ModData = yrModData;
			yrModData.GetOrCreate<DefaultPlayer>();
			OpenRA.Widgets.ChromeMetrics.Initialize(yrModData);
			yrModData.MapCache.LoadMaps(yrModData);
			Game.Sound.Initialize(yrModData.SoundLoaders, yrModData.DefaultFileSystem);
			yrRules = yrModData.DefaultRules;
			yrMapTemplateDir = CombatSim.CreateMapTemplate(yrModData, "DESERT");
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

				dir = Path.GetDirectoryName(dir);
			}

			return null;
		}

		[TestCase(TestName = "Combat Parity Rules: AutoTarget priorities, Mirage cursor flags, Demo Truck ally exclusion, and RA2/YR unit targeting")]
		public void Rules_CombatAndTargetingParity()
		{
			// 1. Standard units auto-target threats (Priority 2) above structures including WaterStructure (Priority 1)
			var mtnkPriorities = ra2Rules.Actors["mtnk"].TraitInfos<AutoTargetPriorityInfo>().ToDictionary(p => p.InstanceName);
			Assert.That(mtnkPriorities["DEFAULT"].Priority, Is.EqualTo(2));
			Assert.That(mtnkPriorities["STRUCTURES"].Priority, Is.EqualTo(1));
			Assert.That(mtnkPriorities["STRUCTURES"].ValidTargets.Contains("Structure"), Is.True);
			Assert.That(mtnkPriorities["STRUCTURES"].ValidTargets.Contains("WaterStructure"), Is.True);
			Assert.That(mtnkPriorities["STRUCTURES"].InvalidTargets.Contains("NoAutoTarget"), Is.True);

			// 2. Demo Truck, Terrorist, and Demo IFV exclude Ally from ForceTargetRelationships; dtruck/terror have no Guard
			var dtruckArm = ra2Rules.Actors["dtruck"].TraitInfos<ArmamentInfo>().Single(a => a.InstanceName == "PRIMARY");
			Assert.That(dtruckArm.ForceTargetRelationships.HasRelationship(PlayerRelationship.Ally), Is.False);
			Assert.That(dtruckArm.ForceTargetRelationships.HasRelationship(PlayerRelationship.Enemy), Is.True);
			Assert.That(dtruckArm.ForceTargetRelationships.HasRelationship(PlayerRelationship.Neutral), Is.True);
			Assert.That(ra2Rules.Actors["dtruck"].TraitInfoOrDefault<GuardInfo>(), Is.Null);

			var terrorArm = ra2Rules.Actors["terror"].TraitInfos<ArmamentInfo>().Single(a => a.InstanceName == "PRIMARY");
			Assert.That(terrorArm.ForceTargetRelationships.HasRelationship(PlayerRelationship.Ally), Is.False);
			Assert.That(ra2Rules.Actors["terror"].TraitInfoOrDefault<GuardInfo>(), Is.Null);

			var fvDemoArm = ra2Rules.Actors["fv"].TraitInfos<ArmamentInfo>().Single(a => a.InstanceName == "demo");
			Assert.That(fvDemoArm.ForceTargetRelationships.HasRelationship(PlayerRelationship.Ally), Is.False);

			// YR Tank Bunker retail parity: turretless dtruck, mgtk, tnkd are not BunkerableVehicle
			foreach (var nonBunkerable in new[] { "dtruck", "mgtk", "tnkd" })
				Assert.That(yrRules.Actors[nonBunkerable].TraitInfo<PassengerInfo>().CargoType, Is.EqualTo("Vehicle"),
					$"{nonBunkerable} has Turret=no in retail and must not be BunkerableVehicle.");

			// 3. Mirage Tank AttackCursorOnDisguise matches RA2 (false) vs YR (true) and retail blink times
			var ra2Mirage = ra2Rules.Actors["mgtk"].TraitInfo<MirageInfo>();
			var yrMirage = yrRules.Actors["mgtk"].TraitInfo<MirageInfo>();
			Assert.That(ra2Mirage.AttackCursorOnDisguise, Is.False);
			Assert.That(yrMirage.AttackCursorOnDisguise, Is.True);
			Assert.That(ra2Mirage.FireBlinkTicks, Is.EqualTo(15));
			Assert.That(ra2Mirage.EliteFireBlinkTicks, Is.EqualTo(5));
			Assert.That(ra2Rules.Actors["mgtk"].TraitInfo<AutoTargetInfo>().AllowMovement, Is.False);

			// 4. OpportunityFire parity: moving-fire units vs stop-to-fire units
			Assert.That(ra2Rules.Actors["mtnk"].TraitInfo<AttackTurretedInfo>().OpportunityFire, Is.True);
			Assert.That(ra2Rules.Actors["htnk"].TraitInfo<AttackTurretedInfo>().OpportunityFire, Is.True);
			Assert.That(ra2Rules.Actors["dest"].TraitInfos<AttackFollowInfo>().All(a => a.OpportunityFire), Is.True);
			Assert.That(ra2Rules.Actors["aegis"].TraitInfo<AttackFollowInfo>().OpportunityFire, Is.True);
			Assert.That(yrRules.Actors["mind"].TraitInfo<AttackFollowInfo>().OpportunityFire, Is.True);
			foreach (var stopToFire in new[] { "sref", "apoc", "fv", "htk", "ttnk" })
				Assert.That(ra2Rules.Actors[stopToFire].TraitInfo<AttackTurretedInfo>().OpportunityFire, Is.False,
					$"{stopToFire} must stop to fire (OpportunityFire=false) to match retail RA2.");

			// 5. Passive acquire & GuardRange / ScanRadius / SensorsSight parity
			Assert.That(ra2Rules.Actors["sub"].TraitInfo<AutoTargetInfo>().InitialStance, Is.EqualTo(UnitStance.Defend));
			Assert.That(ra2Rules.Actors["sub"].TraitInfo<DetectCloakedInfo>().Range, Is.EqualTo(WDist.FromCells(4)));
			Assert.That(yrRules.Actors["sub"].TraitInfo<DetectCloakedInfo>().Range, Is.EqualTo(WDist.FromCells(7)));
			Assert.That(ra2Rules.Actors["dlph"].TraitInfo<DetectCloakedInfo>().Range, Is.EqualTo(WDist.FromCells(4)));
			Assert.That(yrRules.Actors["dlph"].TraitInfo<DetectCloakedInfo>().Range, Is.EqualTo(WDist.FromCells(8)));
			Assert.That(ra2Rules.Actors["sqd"].TraitInfo<DetectCloakedInfo>().Range, Is.EqualTo(WDist.FromCells(4)));
			Assert.That(yrRules.Actors["sqd"].TraitInfo<DetectCloakedInfo>().Range, Is.EqualTo(WDist.FromCells(8)));
			Assert.That(ra2Rules.Actors["sqd"].TraitInfo<AutoTargetInfo>().InitialStance, Is.EqualTo(UnitStance.AttackAnything));
			Assert.That(ra2Rules.Actors["sqd"].TraitInfo<AutoTargetInfo>().ScanRadius, Is.EqualTo(5));
			Assert.That(ra2Rules.Actors["zep"].TraitInfo<AutoTargetInfo>().InitialStance, Is.EqualTo(UnitStance.Defend));
			Assert.That(ra2Rules.Actors["zep"].TraitInfo<AutoTargetInfo>().ScanRadius, Is.EqualTo(7));
			Assert.That(ra2Rules.Weapons["blimpbomb"].MinRange, Is.EqualTo(WDist.Zero));
			Assert.That(ra2Rules.Weapons["20mm"].MinRange, Is.EqualTo(WDist.Zero));
			Assert.That(ra2Rules.Actors["dron"].TraitInfo<AutoTargetInfo>().ScanRadius, Is.EqualTo(5));
			Assert.That(ra2Rules.Actors["dog"].TraitInfo<AutoTargetInfo>().ScanRadius, Is.EqualTo(5));
			Assert.That(ra2Rules.Actors["orca"].TraitInfo<AutoTargetInfo>().InitialStance, Is.EqualTo(UnitStance.HoldFire));
			Assert.That(ra2Rules.Actors["beag"].TraitInfo<AutoTargetInfo>().InitialStance, Is.EqualTo(UnitStance.HoldFire));
			Assert.That(ra2Rules.Actors["shad"].TraitInfo<AutoTargetInfo>().InitialStance, Is.EqualTo(UnitStance.ReturnFire));
			Assert.That(ra2Rules.Actors["v3"].TraitInfo<AutoTargetInfo>().InitialStance, Is.EqualTo(UnitStance.ReturnFire));
			Assert.That(ra2Rules.Actors["dred"].TraitInfo<AutoTargetInfo>().InitialStance, Is.EqualTo(UnitStance.ReturnFire));
			Assert.That(ra2Rules.Actors["carrier"].TraitInfo<AutoTargetInfo>().InitialStance, Is.EqualTo(UnitStance.ReturnFire));
			Assert.That(ra2Rules.Actors["yuripr"].TraitInfo<AutoTargetInfo>().InitialStance, Is.EqualTo(UnitStance.ReturnFire));
			Assert.That(yrRules.Actors["yuripr"].TraitInfo<AutoTargetInfo>().InitialStance, Is.EqualTo(UnitStance.Defend));
			Assert.That(yrRules.Actors["tele"].TraitInfo<AutoTargetInfo>().InitialStance, Is.EqualTo(UnitStance.ReturnFire));
			Assert.That(yrRules.Actors["brute"].TraitInfo<AutoTargetInfo>().InitialStance, Is.EqualTo(UnitStance.AttackAnything));
			Assert.That(yrRules.Actors["brute"].TraitInfo<AutoTargetInfo>().ScanRadius, Is.EqualTo(4));
			Assert.That(yrRules.Actors["slav"].TraitInfo<AutoTargetInfo>().RequiresCondition?.ToString(), Is.EqualTo("freed"));

			// 6. Specific unit/weapon fixes (GGI, Tanya, Boomer, Boris, Brute, Desolator, Chaos, Mastermind, Psychic Tower, Tech Outpost)
			Assert.That(yrRules.Actors["ggi"].TraitInfo<AttackTurretedInfo>().Armaments, Does.Contain("deployed"));
			Assert.That(yrRules.Actors["tany"].TraitInfo<AttackFrontalInfo>().Armaments, Does.Contain("secondary"));
			Assert.That(ra2Rules.Weapons["mp5"].ValidTargets.Contains("Infantry"), Is.True);
			Assert.That(ra2Rules.Weapons["doublepistols"].ValidTargets.Contains("Infantry"), Is.True);
			Assert.That(ra2Rules.Weapons["doublepistols"].ValidTargets.Contains("Ground"), Is.False);
			Assert.That(ra2Rules.Weapons["radbeamweapon"].InvalidTargets.Contains("Structure"), Is.True);
			Assert.That(ra2Rules.Weapons["radbeamweapon"].InvalidTargets.Contains("ImmuneToRadiation"), Is.True);
			Assert.That(yrRules.Weapons["cruiselauncher"].InvalidTargets.Contains("Water"), Is.True);
			Assert.That(yrRules.Weapons["cruiselauncher"].InvalidTargets.Contains("Underwater"), Is.True);
			Assert.That(yrRules.Weapons["borisakm"].InvalidTargets.Contains("Structure"), Is.True);
			Assert.That(yrRules.Weapons["brutepunch"].InvalidTargets.Contains("Vehicle"), Is.True);
			Assert.That(yrRules.Actors["caos"].TraitInfoOrDefault<AttackFrontalInfo>(), Is.Not.Null);
			Assert.That(yrRules.Actors["caos"].TraitInfoOrDefault<AttackOmniInfo>(), Is.Null);
			Assert.That(yrRules.Actors["yapsyt"].TraitInfo<AutoTargetPriorityInfo>().RequiresCondition?.ToString(), Is.EqualTo("mindcontrol-active < 3"));
			Assert.That(ra2Rules.Actors["caoutp"].TraitInfos<ArmamentInfo>().Any(a => a.Weapon == "HoverMissileAA"), Is.True);
		}

		[TestCase(TestName = "Simulation: Auto-attack hits multi-cell structures, prioritizes threats over buildings, retaliates, and attack-moves")]
		public void Sim_AutoAttack_MultiCell_Priority_Retaliation_AndAttackMove()
		{
			using var sim = new CombatSim(ra2ModData, ra2MapTemplateDir, ["america", "russia"]);
			var allies = sim.Players[0];
			var soviets = sim.Players[1];

			// 1. Multi-cell 4x4 ConYard edge is within 5c0 weapon range of human Grizzly in Defend stance,
			//    even though CenterPosition is > 5c0 away.
			var conyard = sim.Spawn("nacnst", soviets, sim.Cell(18, 10));
			var edgePos = conyard.GetTargetablePositions().MinBy(p => (p - sim.World.Map.CenterOfCell(sim.Cell(12, 10))).HorizontalLengthSquared);
			var tank = sim.Spawn("mtnk", allies, sim.Cell(13, 11));
			var distCenter = (conyard.CenterPosition - tank.CenterPosition).HorizontalLength;
			var distEdge = (edgePos - tank.CenterPosition).HorizontalLength;
			Assert.That(distEdge, Is.LessThanOrEqualTo(WDist.FromCells(5).Length), "Test setup: edge must be within 5c0.");
			Assert.That(distCenter, Is.GreaterThan(WDist.FromCells(5).Length), "Test setup: center must exceed 5c0.");

			var cyHp0 = conyard.Trait<Health>().HP;
			sim.Tick(40);
			Assert.That(conyard.Trait<Health>().HP, Is.LessThan(cyHp0),
				"Idle human unit in Defend stance must auto-attack enemy multi-cell structures whose edge is within weapon range.");

			// 2. Threat prioritization: when both enemy structure and enemy combat unit are in range, target combat unit first
			conyard.Dispose();
			tank.Dispose();
			var powerPlant = sim.Spawn("napowr", soviets, sim.Cell(14, 14));
			var enemyTank = sim.Spawn("htnk", soviets, sim.Cell(15, 14));
			enemyTank.Trait<AutoTarget>().SetStance(enemyTank, UnitStance.HoldFire);
			var alliedTank = sim.Spawn("mtnk", allies, sim.Cell(12, 14));

			var powHp0 = powerPlant.Trait<Health>().HP;
			var enemyTankHp0 = enemyTank.Trait<Health>().HP;
			sim.Tick(40);
			Assert.That(enemyTank.Trait<Health>().HP, Is.LessThan(enemyTankHp0),
				"Combat threat must be prioritized over adjacent enemy structure.");
			Assert.That(powerPlant.Trait<Health>().HP, Is.EqualTo(powHp0),
				"Unit must shoot enemy tank before passive power plant.");

			// 3. Idle units ignore enemy walls and neutral civilian buildings
			powerPlant.Dispose();
			enemyTank.Dispose();
			var wall = sim.Spawn("nawall", soviets, sim.Cell(13, 14));
			var civ = sim.Spawn("cahse07", sim.Neutral, sim.Cell(14, 14));
			var wallHp0 = wall.Trait<Health>().HP;
			var civHp0 = civ.Trait<Health>().HP;
			sim.Tick(40);
			Assert.That(wall.Trait<Health>().HP, Is.EqualTo(wallHp0), "Idle unit must not auto-attack enemy walls (NoAutoTarget).");
			Assert.That(civ.Trait<Health>().HP, Is.EqualTo(civHp0), "Idle unit must not auto-attack neutral civilian buildings.");

			// 4. Retaliation movement: Grizzly (range 5) hit by Prism Tank (range 10) moves into range to retaliate;
			//    Mirage Tank (AllowMovement=false) does NOT move when hit from outside its range.
			wall.Dispose();
			civ.Dispose();
			alliedTank.Dispose();
			var sniperTank = sim.Spawn("sref", soviets, sim.Cell(22, 20));
			sniperTank.Trait<AutoTarget>().SetStance(sniperTank, UnitStance.HoldFire);
			var defender = sim.Spawn("mtnk", allies, sim.Cell(14, 20));
			var mirageDef = sim.Spawn("mgtk", allies, sim.Cell(12, 24));
			var defenderStart = defender.CenterPosition;
			var mirageStart = mirageDef.CenterPosition;

			defender.InflictDamage(sniperTank, new Damage(20));
			mirageDef.InflictDamage(sniperTank, new Damage(20));
			sim.Tick(25);

			Assert.That((defender.CenterPosition - defenderStart).HorizontalLength, Is.GreaterThan(512),
				"Mobile unit retaliating against out-of-range visible attacker must move into firing range.");
			Assert.That(mirageDef.CenterPosition, Is.EqualTo(mirageStart),
				"Mirage Tank (CanApproachTarget=no) must not break position to retaliate.");

			// 5. Terror Drone scans 5 cells and moves to infect vehicles OR leap on infantry (multi-AttackBase parity)
			sniperTank.Dispose();
			defender.Dispose();
			mirageDef.Dispose();
			var drone = sim.Spawn("dron", soviets, sim.Cell(6, 20));
			var targetVehicle = sim.Spawn("mtnk", allies, sim.Cell(9, 20));
			targetVehicle.Trait<AutoTarget>().SetStance(targetVehicle, UnitStance.HoldFire);
			sim.Tick(80);
			Assert.That(targetVehicle.Trait<Parasiteable>().IsParasitized || targetVehicle.Trait<Health>().HP < targetVehicle.Trait<Health>().MaxHP,
				Is.True, "Terror Drone must scan 5 cells and move to infect nearby enemy vehicle.");

			var drone2 = sim.Spawn("dron", soviets, sim.Cell(14, 20));
			var targetInf = sim.Spawn("e1", allies, sim.Cell(17, 20));
			targetInf.Trait<AutoTarget>().SetStance(targetInf, UnitStance.HoldFire);
			sim.Tick(80);
			Assert.That(targetInf.IsDead || targetInf.Trait<Health>().HP < targetInf.Trait<Health>().MaxHP,
				Is.True, "Terror Drone must auto-attack enemy infantry via AttackLeap without AttackFrontal@infect canceling it.");

			// 6. Allied Destroyer auto-attacks surface targets via AttackFollow without AttackFrontal@Spawner canceling it
			var allyDest = sim.Spawn("dest", allies, sim.Cell(28, 10));
			var enemyDest = sim.Spawn("dest", soviets, sim.Cell(28, 16));
			enemyDest.Trait<AutoTarget>().SetStance(enemyDest, UnitStance.HoldFire);
			var enemyDestHp0 = enemyDest.Trait<Health>().HP;
			sim.Tick(60);
			Assert.That(enemyDest.Trait<Health>().HP, Is.LessThan(enemyDestHp0),
				"Allied Destroyer must auto-attack surface enemies with 155mm without AttackFrontal@Spawner canceling it.");
			allyDest.Dispose();
			enemyDest.Dispose();

			// 7. Attack-Move advances into weapon range and engages enemies within ScanRadius
			var amTank = sim.Spawn("mtnk", allies, sim.Cell(5, 24));
			var amEnemy = sim.Spawn("htnk", soviets, sim.Cell(10, 24));
			amEnemy.Trait<AutoTarget>().SetStance(amEnemy, UnitStance.HoldFire);
			var amEnemyHp0 = amEnemy.Trait<Health>().HP;
			sim.IssuePlayerOrder(allies, new Order("AttackMove", amTank, Target.FromCell(sim.World, sim.Cell(18, 24)), false));
			sim.Tick(120);
			Assert.That(amEnemy.Trait<Health>().HP, Is.LessThan(amEnemyHp0),
				$"Attack-Move must stop to engage enemies encountered along the path. loc={amTank.Location}, act={amTank.CurrentActivity?.GetType().Name}");
			amTank.Dispose();
			amEnemy.Dispose();
		}

		[TestCase(TestName = "Simulation: Mirage Tank stealth, RA2/YR cursor, persistent lock, and own Spy safety")]
		public void Sim_MirageTankAndOwnDisguisedSpyTargeting()
		{
			// Part A: Classic RA2 (AttackCursorOnDisguise=false)
			using (var sim = new CombatSim(ra2ModData, ra2MapTemplateDir, ["america", "russia"]))
			{
				var allies = sim.Players[0];
				var soviets = sim.Players[1];

				var mirage = sim.Spawn("mgtk", allies, sim.Cell(16, 14));
				var mirageTrait = mirage.Trait<Mirage>();
				var sovietTank = sim.Spawn("htnk", soviets, sim.Cell(11, 14));
				var sovietTank2 = sim.Spawn("htnk", soviets, sim.Cell(11, 16));
				var ownTank = sim.Spawn("mtnk", allies, sim.Cell(16, 18));

				// Wait until Mirage enters tree disguise
				sim.Tick(35);
				Assert.That(mirageTrait.IsMirage, Is.True);
				Assert.That(mirageTrait.IsVisuallyMiraged, Is.True);

				// 1. Disguised Mirage is NOT auto-targeted and shooting does NOT trigger enemy auto-retaliation
				var mirageHp0 = mirage.Trait<Health>().HP;
				sovietTank.InflictDamage(mirage, new Damage(50));
				sim.Tick(25);
				Assert.That(mirage.Trait<Health>().HP, Is.EqualTo(mirageHp0),
					"Disguised Mirage Tank must not be auto-targeted or auto-retaliated against.");

				// 2. Classic RA2 hover cursor: hidden when motionless, VISIBLE while fire-blinking, VISIBLE with Ctrl
				var targeter = ((IIssueOrder)sovietTank.Trait<AttackBase>()).Orders.Single();
				var mirageTarget = Target.FromActor(mirage);
				var modsNone = TargetModifiers.None;
				string cursor = null;
				Assert.That(targeter.CanTarget(sovietTank, mirageTarget, ref modsNone, ref cursor), Is.False,
					"RA2 motionless hidden Mirage must not leak unforced attack cursor.");

				var modsForce = TargetModifiers.ForceAttack;
				cursor = null;
				Assert.That(targeter.CanTarget(sovietTank, mirageTarget, ref modsForce, ref cursor), Is.True,
					"RA2 Ctrl+force-attack must target disguised Mirage Tank.");

				// Trigger fire-blink (visual blink while IsMirage stays true; elite uses 5-tick blink vs regular 15)
				var mirageArm = mirage.TraitsImplementing<Armament>().First(a => a.Info.InstanceName == "primary");
				var mirageEliteArm = mirage.TraitsImplementing<Armament>().First(a => a.Info.InstanceName == "elite");
				((INotifyAttack)mirageTrait).Attacking(mirage, Target.FromActor(sovietTank), mirageEliteArm, mirageEliteArm.Barrels[0]);
				Assert.That(mirageTrait.IsVisuallyMiraged, Is.False);
				sim.Tick(6);
				Assert.That(mirageTrait.IsVisuallyMiraged, Is.True, "Elite Mirage fire-blink must last 5 ticks.");

				((INotifyAttack)mirageTrait).Attacking(mirage, Target.FromActor(sovietTank), mirageArm, mirageArm.Barrels[0]);
				Assert.That(mirageTrait.IsMirage, Is.True);
				Assert.That(mirageTrait.IsVisuallyMiraged, Is.False);

				modsNone = TargetModifiers.None;
				cursor = null;
				Assert.That(targeter.CanTarget(sovietTank, mirageTarget, ref modsNone, ref cursor), Is.True,
					"Fire-blinking Mirage Tank must display unforced attack cursor in RA2.");

				// 3. Manual Attack order stays locked onto Mirage Tank even after fire-blink expires and it re-disguises!
				sim.IssuePlayerOrder(soviets, new Order("Attack", sovietTank, mirageTarget, false));
				sim.IssuePlayerOrder(soviets, new Order("Attack", sovietTank2, mirageTarget, false));
				sim.Tick(120);
				Assert.That(mirage.IsDead || mirage.Trait<Health>().HP < mirageHp0, Is.True,
					"Manual player Attack orders must stay locked on and damage/kill Mirage Tank across re-disguise.");

				// 4. Own disguised Spy (disguised as enemy) must NEVER get an unforced attack cursor from own units
				var enemyInf = sim.Spawn("e2", soviets, sim.Cell(24, 24));
				var ownSpy = sim.Spawn("spy", allies, sim.Cell(18, 18));
				ownSpy.Trait<Disguise>().DisguiseAs(enemyInf);
				sim.Tick(2);

				var ownTargeter = ((IIssueOrder)ownTank.Trait<AttackBase>()).Orders.Single();
				modsNone = TargetModifiers.None;
				cursor = null;
				Assert.That(ownTargeter.CanTarget(ownTank, Target.FromActor(ownSpy), ref modsNone, ref cursor), Is.False,
					"Own unit must never get an unforced attack cursor on its own disguised Spy.");
				var ownSpyHp0 = ownSpy.Trait<Health>().HP;
				sim.Tick(30);
				Assert.That(ownSpy.Trait<Health>().HP, Is.EqualTo(ownSpyHp0),
					"Own unit must never auto-attack its own disguised Spy.");
			}

			// Part B: Yuri's Revenge (AttackCursorOnDisguise=true)
			using (var sim = new CombatSim(yrModData, yrMapTemplateDir, ["america", "russia"]))
			{
				var allies = sim.Players[0];
				var soviets = sim.Players[1];

				var mirage = sim.Spawn("mgtk", allies, sim.Cell(16, 14));
				var mirageTrait = mirage.Trait<Mirage>();
				var sovietTank = sim.Spawn("htnk", soviets, sim.Cell(11, 14));

				sim.Tick(35);
				Assert.That(mirageTrait.IsMirage, Is.True);
				Assert.That(mirageTrait.IsVisuallyMiraged, Is.True);

				// Still hidden from auto-target
				var mirageHp0 = mirage.Trait<Health>().HP;
				sim.Tick(25);
				Assert.That(mirage.Trait<Health>().HP, Is.EqualTo(mirageHp0),
					"YR disguised Mirage Tank must still remain hidden from enemy auto-target.");

				// Hover cursor IS visible on disguised Mirage in YR (AttackCursorOnDisguise=yes)
				var targeter = ((IIssueOrder)sovietTank.Trait<AttackBase>()).Orders.Single();
				var modsNone = TargetModifiers.None;
				string cursor = null;
				Assert.That(targeter.CanTarget(sovietTank, Target.FromActor(mirage), ref modsNone, ref cursor), Is.True,
					"YR disguised Mirage Tank must show unforced attack cursor on hover.");

				// Left-click attack destroys it
				sim.IssuePlayerOrder(soviets, new Order("Attack", sovietTank, Target.FromActor(mirage), false));
				sim.Tick(120);
				Assert.That(mirage.IsDead || mirage.Trait<Health>().HP < mirageHp0, Is.True,
					"YR manual Attack order on disguised Mirage Tank must stay locked on and damage it.");
			}
		}

		[TestCase(TestName = "Simulation: Demo Truck cannot target friendly units (including Ctrl fallback), attacks enemies and ground")]
		public void Sim_DemoTruckCannotTargetFriendlyUnits()
		{
			using var sim = new CombatSim(ra2ModData, ra2MapTemplateDir, ["libya", "america"]);
			var libya = sim.Players[0];
			var allies = sim.Players[1];
			sim.SetLocalPlayer(libya);

			var dtruck = sim.Spawn("dtruck", libya, sim.Cell(10, 14));
			var friendlyTank = sim.Spawn("htnk", libya, sim.Cell(11, 14));
			var enemyTank = sim.Spawn("mtnk", allies, sim.Cell(15, 14));
			enemyTank.Trait<AutoTarget>().SetStance(enemyTank, UnitStance.HoldFire);
			var enemyInf = sim.Spawn("e1", allies, sim.Cell(24, 24));
			var ownSpy = sim.Spawn("spy", libya, sim.Cell(10, 16));
			ownSpy.Trait<Disguise>().DisguiseAs(enemyInf);
			sim.Tick(2);

			var dtruckTargeter = ((IIssueOrder)dtruck.Trait<AttackBase>()).Orders.Single();

			// 1. Cannot target friendly tank (normal OR ForceAttack)
			var modsNone = TargetModifiers.None;
			string cursor = null;
			Assert.That(dtruckTargeter.CanTarget(dtruck, Target.FromActor(friendlyTank), ref modsNone, ref cursor), Is.False);

			var modsForce = TargetModifiers.ForceAttack;
			cursor = null;
			Assert.That(dtruckTargeter.CanTarget(dtruck, Target.FromActor(friendlyTank), ref modsForce, ref cursor), Is.False,
				"Demo Truck must reject ForceAttack directly on friendly units.");

			// 2. UnitOrderGenerator must NOT fall through to terrain ForceAttack under a friendly unit (both Modern & Classic overloads)
			var orderGen = new TestUnitOrderGenerator(sim.World);
			var ctrlInput = new MouseInput { Modifiers = Modifiers.Ctrl };
			var modernOrderId = orderGen.TestOrderIdModern(dtruck, [Target.FromActor(friendlyTank)], friendlyTank.Location, ctrlInput);
			Assert.That(modernOrderId, Is.Null, "Demo Truck Ctrl+Click over friendly unit must not fall through to cell ForceAttack (Modern).");

			var classicOrderId = orderGen.TestOrderIdClassic(dtruck, Target.FromActor(friendlyTank), friendlyTank.Location, ctrlInput);
			Assert.That(classicOrderId, Is.Null, "Demo Truck Ctrl+Click over friendly unit must not fall through to cell ForceAttack (Classic).");

			// 3. Cannot target own disguised Spy (normal OR ForceAttack)
			modsNone = TargetModifiers.None;
			cursor = null;
			Assert.That(dtruckTargeter.CanTarget(dtruck, Target.FromActor(ownSpy), ref modsNone, ref cursor), Is.False,
				"Demo Truck must not target own disguised Spy.");

			// 4. Even a raw ForceAttack order on a friendly tank must NOT detonate the Demo Truck
			var friendlyHp0 = friendlyTank.Trait<Health>().HP;
			sim.IssuePlayerOrder(libya, new Order("ForceAttack", dtruck, Target.FromActor(friendlyTank), false));
			sim.Tick(20);
			Assert.That(dtruck.IsDead, Is.False, "Demo Truck must not detonate on a friendly unit.");
			Assert.That(friendlyTank.Trait<Health>().HP, Is.EqualTo(friendlyHp0), "Friendly unit must take zero damage.");

			// 5. ForceAttack on empty ground cell STILL works
			var emptyCell = sim.Cell(10, 12);
			var emptyCellOrderId = orderGen.TestOrderIdModern(dtruck, [], emptyCell, ctrlInput);
			Assert.That(emptyCellOrderId, Is.EqualTo("ForceAttack"), "Demo Truck Ctrl+Click on empty ground must still be allowed.");

			// 6. Normal attack on enemy unit works and detonates
			modsNone = TargetModifiers.None;
			cursor = null;
			Assert.That(dtruckTargeter.CanTarget(dtruck, Target.FromActor(enemyTank), ref modsNone, ref cursor), Is.True,
				"Demo Truck must be able to target enemy units normally.");
			var enemyHp0 = enemyTank.Trait<Health>().HP;
			sim.IssuePlayerOrder(libya, new Order("Attack", dtruck, Target.FromActor(enemyTank), false));
			sim.Tick(160);
			Assert.That(dtruck.IsDead, Is.True, "Demo Truck must detonate upon reaching enemy tank.");
			Assert.That(enemyTank.IsDead || enemyTank.Trait<Health>().HP < enemyHp0, Is.True,
				"Demo Truck detonation must damage enemy tank.");
		}

		[TestCase(TestName = "Simulation: YR combat fixes (GGI, Tanya C4, Boomer, Boris flare, Mastermind/Chaos, Psychic Tower)")]
		public void Sim_YRCombatFixes()
		{
			using var sim = new CombatSim(yrModData, yrMapTemplateDir, ["america", "russia", "yuri"]);
			var allies = sim.Players[0];
			var soviets = sim.Players[1];
			var yuri = sim.Players[2];

			// 1. Deployed Guardian GI fires GuardianMissile at enemy tank
			var ggi = sim.Spawn("ggi", allies, sim.Cell(6, 6));
			var ggiTarget = sim.Spawn("htnk", soviets, sim.Cell(11, 6));
			ggiTarget.Trait<AutoTarget>().SetStance(ggiTarget, UnitStance.HoldFire);
			ggi.Trait<GrantConditionOnDeploy>().Deploy();
			sim.Tick(5);
			var ggiTargetHp0 = ggiTarget.Trait<Health>().HP;
			sim.Tick(60);
			Assert.That(ggiTarget.Trait<Health>().HP, Is.LessThan(ggiTargetHp0),
				"Deployed Guardian GI must fire GuardianMissile at enemy vehicles.");
			ggi.Dispose();
			ggiTarget.Dispose();

			// 2. YR Tanya C4s enemy vehicles and does not auto-target vehicles with DoublePistols
			var tanya = sim.Spawn("tany", allies, sim.Cell(6, 10));
			var sovietTank = sim.Spawn("htnk", soviets, sim.Cell(9, 10));
			sovietTank.Trait<AutoTarget>().SetStance(sovietTank, UnitStance.HoldFire);
			sim.Tick(20);
			Assert.That(sovietTank.Trait<Health>().HP, Is.EqualTo(sovietTank.Trait<Health>().MaxHP),
				"Idle Tanya must not auto-C4 or waste pistol shots on enemy tanks.");
			sim.IssuePlayerOrder(allies, new Order("Attack", tanya, Target.FromActor(sovietTank), false));
			sim.Tick(100);
			Assert.That(sovietTank.IsDead, Is.True, "Manually ordered YR Tanya must C4 and destroy enemy vehicles.");
			tanya.Dispose();

			// 3. Boomer Submarine attacks enemy ship with torpedoes while CruiseLauncher is loaded (no MinRange > MaxRange deadlock)
			var bsub = sim.Spawn("bsub", yuri, sim.Cell(28, 10));
			var enemyShip = sim.Spawn("dest", allies, sim.Cell(28, 15));
			enemyShip.Trait<AutoTarget>().SetStance(enemyShip, UnitStance.HoldFire);
			var shipHp0 = enemyShip.Trait<Health>().HP;
			sim.IssuePlayerOrder(yuri, new Order("Attack", bsub, Target.FromActor(enemyShip), false));
			sim.Tick(60);
			Assert.That(enemyShip.IsDead || enemyShip.Trait<Health>().HP < shipHp0, Is.True,
				"Boomer Submarine must fire torpedoes at enemy ships even while cruise missiles are loaded.");
			bsub.Dispose();
			enemyShip.Dispose();

			// 4. Boris calls MiGs on enemy structure from ~10 cells away without walking into 7-cell AKM range
			var boris = sim.Spawn("boris", soviets, sim.Cell(6, 16));
			var borisStart = boris.Location;
			var enemyBld = sim.Spawn("gapowr", allies, sim.Cell(13, 16));
			sim.IssuePlayerOrder(soviets, new Order("Attack", boris, Target.FromActor(enemyBld), false));
			sim.Tick(25);
			Assert.That(boris.Location, Is.EqualTo(borisStart),
				"Boris must call MiGs from 12c0 range instead of walking into 7c0 AKM range.");
			Assert.That(sim.World.Actors.Any(a => a.Info.Name == "bpln" && a.Owner == soviets), Is.True,
				"Boris must spawn MiGs via BorisFlare when ordered to attack a building.");
			boris.Dispose();
			enemyBld.Dispose();

			// 5. Mastermind and Chaos Drone move into range when ordered to attack out-of-range enemies
			var mind = sim.Spawn("mind", yuri, sim.Cell(6, 20));
			var chaos = sim.Spawn("caos", yuri, sim.Cell(6, 22));
			var mindVictim = sim.Spawn("mtnk", allies, sim.Cell(15, 20));
			var chaosVictim = sim.Spawn("e1", allies, sim.Cell(12, 22));
			mindVictim.Trait<AutoTarget>().SetStance(mindVictim, UnitStance.HoldFire);
			chaosVictim.Trait<AutoTarget>().SetStance(chaosVictim, UnitStance.HoldFire);
			var mindStart = mind.CenterPosition;
			var chaosStart = chaos.CenterPosition;
			sim.IssuePlayerOrder(yuri, new Order("Attack", mind, Target.FromActor(mindVictim), false));
			sim.IssuePlayerOrder(yuri, new Order("Attack", chaos, Target.FromActor(chaosVictim), false));
			sim.Tick(40);
			Assert.That((mind.CenterPosition - mindStart).HorizontalLength, Is.GreaterThan(512),
				"Mastermind must move into range to mind-control out-of-range enemy.");
			Assert.That((chaos.CenterPosition - chaosStart).HorizontalLength, Is.GreaterThan(512),
				"Chaos Drone must move into range to gas out-of-range enemy.");
			mind.Dispose();
			chaos.Dispose();
			mindVictim.Dispose();
			chaosVictim.Dispose();

			// 6. Psychic Tower auto-mind-controls 3 units and does not target a 4th when at capacity
			sim.Spawn("yapowr", yuri, sim.Cell(4, 24));
			sim.Spawn("yapowr", yuri, sim.Cell(4, 27));
			var tower = sim.Spawn("yapsyt", yuri, sim.Cell(14, 24));
			var victims = new[]
			{
				sim.Spawn("mtnk", allies, sim.Cell(16, 23)),
				sim.Spawn("mtnk", allies, sim.Cell(16, 24)),
				sim.Spawn("mtnk", allies, sim.Cell(16, 25)),
				sim.Spawn("mtnk", allies, sim.Cell(16, 26)),
			};
			foreach (var v in victims)
				v.Trait<AutoTarget>().SetStance(v, UnitStance.HoldFire);

			sim.Tick(360);
			var mc = tower.Trait<MindController>();
			Assert.That(mc.SlaveCount, Is.EqualTo(3), "Psychic Tower must auto-mind-control up to 3 enemies.");
			Assert.That(tower.Trait<AutoTarget>().ScanForTarget(tower, false, false, true).Type, Is.EqualTo(TargetType.Invalid),
				"Full Psychic Tower (3/3) must stop auto-acquiring a 4th target.");
		}

		sealed class TestUnitOrderGenerator : UnitOrderGenerator
		{
			public TestUnitOrderGenerator(World world)
				: base(world) { }

			public string TestOrderIdModern(Actor self, IReadOnlyList<Target> actorTargets, CPos xy, MouseInput mi)
			{
				return OrderForUnit(self, actorTargets, xy, mi)?.Order.OrderID;
			}

			public string TestOrderIdClassic(Actor self, Target target, CPos xy, MouseInput mi)
			{
				return OrderForUnit(self, target, xy, mi)?.Order.OrderID;
			}
		}

		sealed class CombatSim : IDisposable
		{
			static readonly FieldInfo GameOrderManagerField =
				typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic);

			readonly OrderManager orderManager;
			readonly OrderManager previousOrderManager;
			readonly Dictionary<int, List<Order>> queuedClientOrders = [];
			readonly List<int> extraNonBotClientIds = [];

			public World World { get; }
			public Player Neutral { get; }
			public List<Player> Players { get; }

			public static string CreateMapTemplate(ModData modData, string tileset)
			{
				var tempDir = Path.Combine(Path.GetTempPath(), "nura2-combat-parity-map-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(tempDir);

				var terrainInfo = modData.DefaultTerrainInfo[tileset];
				var map = new Map(modData, terrainInfo, new Size(34, 34));
				map.SetBounds(new PPos(1, 1), new PPos(32, 32));

				foreach (var cell in map.AllCells)
					map.Tiles[cell] = new TerrainTile(0, 0);

				var waterTile = FindTerrainTile(terrainInfo, "Water");
				for (var x = 26; x < 33; x++)
					for (var y = 1; y < 33; y++)
						map.Tiles[new MPos(x, y)] = waterTile;

				var spawn0 = new MPos(6, 6).ToCPos(map);
				var spawn1 = new MPos(20, 6).ToCPos(map);
				var spawn2 = new MPos(12, 24).ToCPos(map);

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
	Enemies: Multi1, Multi2
PlayerReference@Multi1:
	Name: Multi1
	Playable: True
	Faction: Random
	Enemies: Multi0, Multi2
PlayerReference@Multi2:
	Name: Multi2
	Playable: True
	Faction: Random
	Enemies: Multi0, Multi1
";

				map.PlayerDefinitions = MiniYaml.FromString(PlayersYaml, "combat-players").ToList();
				map.RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData));
				map.WeaponDefinitions = new MiniYaml("", BuildHeadlessWeapons(modData));
				map.ActorDefinitions =
				[
					new MiniYamlNode("Actor0", new MiniYaml("mpspawn",
						[new MiniYamlNode("Location", $"{spawn0.X},{spawn0.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor1", new MiniYaml("mpspawn",
						[new MiniYamlNode("Location", $"{spawn1.X},{spawn1.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor2", new MiniYaml("mpspawn",
						[new MiniYamlNode("Location", $"{spawn2.X},{spawn2.Y}"), new MiniYamlNode("Owner", "Neutral")]))
				];

				using (var folder = new Folder(tempDir))
					map.Save(folder);

				return tempDir;
			}

			static TerrainTile FindTerrainTile(ITerrainInfo terrainInfo, string terrainTypeName)
			{
				var targetIndex = terrainInfo.GetTerrainIndex(terrainTypeName);
				for (ushort templateId = 0; templateId < 4096; templateId++)
				{
					var tile = new TerrainTile(templateId, 0);
					if (terrainInfo.TryGetTerrainInfo(tile, out var info) && info.TerrainType == targetIndex)
						return tile;
				}

				return terrainInfo.DefaultTerrainTile;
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
					"gacnst", "nacnst", "gapowr", "napowr", "yapowr", "nawall", "cahse07", "yapsyt",
					"e1", "e2", "spy", "tany", "deso", "terror", "ggi", "boris", "bpln",
					"mtnk", "htnk", "sref", "mgtk", "dtruck", "dron", "dest", "asw", "bsub", "cmisl", "mind", "caos"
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

							if (typeName.StartsWith("With", StringComparison.Ordinal)
								|| typeName.StartsWith("Render", StringComparison.Ordinal)
								|| typeName is "QuantizeFacingsFromSequence" or "TimedConditionBar"
									or "ProductionBar" or "SupportPowerChargeBar"
									or "FootprintPlaceBuildingPreview" or "ActorPreviewPlaceBuildingPreview"
									or "LeavesTrails" or "TerrainLightSource" or "FrozenUnderFog"
									or "IsometricSelectionDecorations" or "SelectionDecorations"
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

			public CombatSim(ModData modData, string mapDir, string[] factions)
			{
				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Combat test map custom rules failed: {reloaded.InvalidCustomRulesException}");

				orderManager = new OrderManager(new EchoConnection());
				previousOrderManager = (OrderManager)GameOrderManagerField.GetValue(null);
				GameOrderManagerField.SetValue(null, orderManager);

				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 42;
				lobbyInfo.GlobalSettings.LobbyOptions["exploreshroud"] = new Session.LobbyOptionState { Value = "True", PreferredValue = "True" };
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
						Name = $"Player{i}",
						Slot = slotName,
						Faction = factions[i],
						Color = Color.FromArgb(255, 60 + i * 60, 80, 220 - i * 40),
						Team = i + 1,
						SpawnPoint = i + 1,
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
				Players = World.Players.Where(p => p.Playable).ToList();
				foreach (var p in Players)
					p.Shroud.ExploreAll();

				Tick(2);
			}

			public void SetLocalPlayer(Player player)
			{
				typeof(World).GetMethod("SetLocalPlayer", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(World, [player]);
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
