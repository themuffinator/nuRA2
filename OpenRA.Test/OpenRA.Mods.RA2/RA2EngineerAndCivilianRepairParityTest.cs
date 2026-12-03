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
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2EngineerAndCivilianRepairParityTest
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
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-engineer-parity-support-" + Guid.NewGuid().ToString("N"));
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

			yrMapTemplateDir = EngineerSim.CreateMapTemplate(yrModData);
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

				dir = Path.GetDirectoryName(dir);
			}

			return null;
		}

		static (string OrderID, string Cursor) ResolveTopOrder(Actor self, Actor target, TargetModifiers modifiers = TargetModifiers.None)
		{
			var bestPriority = int.MinValue;
			string bestOrder = null;
			string bestCursor = null;

			foreach (var issue in self.TraitsImplementing<IIssueOrder>())
			{
				foreach (var orderTargeter in issue.Orders)
				{
					if (orderTargeter.OrderPriority < bestPriority)
						continue;

					var mods = modifiers;
					var cursor = string.Empty;
					if (orderTargeter.CanTarget(self, Target.FromActor(target), ref mods, ref cursor)
						&& orderTargeter.OrderPriority > bestPriority)
					{
						bestPriority = orderTargeter.OrderPriority;
						bestOrder = orderTargeter.OrderID;
						bestCursor = cursor;
					}
				}
			}

			return (bestOrder, bestCursor);
		}

		[TestCase(TestName = "Retail Rules: Engineer traits, ClickRepairable, RepairableBuilding rates, and civilian repairability")]
		public void Rules_EngineerAndCivilianRepairFlagsMatchRetail()
		{
			foreach (var rules in new[] { ra2Rules, yrRules })
			{
				// Engineers are non-trainable (Trainable=no) and carry repair sounds on instant repair and bridge repair.
				var eng = rules.Actors["engineer"];
				Assert.That(eng.TraitInfoOrDefault<GainsExperienceInfo>(), Is.Null, "Engineer must not gain experience (Trainable=no).");
				Assert.That(eng.TraitInfo<RepairsBridgesInfo>().RepairSound, Is.EqualTo("urepair.wav"));
				var instantRepairs = eng.TraitInfos<InstantlyRepairsInfo>().ToList();
				Assert.That(instantRepairs.Count, Is.EqualTo(2));
				Assert.That(instantRepairs.All(r => r.RepairSound == "urepair.wav"), Is.True);

				// Base buildings use retail RepairPercent=15, RepairStep=8, RepairInterval=24.
				var gapowrRepair = rules.Actors["gapowr"].TraitInfo<RepairableBuildingInfo>();
				Assert.That(gapowrRepair.RepairPercent, Is.EqualTo(15));
				Assert.That(gapowrRepair.RepairStep, Is.EqualTo(8));
				Assert.That(gapowrRepair.RepairInterval, Is.EqualTo(24));

				// Garrisonable civilian buildings: ClickRepairable=no (no RepairableBuilding), Engineer-repairable via garrisonable-civilian type.
				foreach (var civGarr in new[] { "cahse01", "cahse07", "cacity01", "calab" })
				{
					var info = rules.Actors[civGarr];
					Assert.That(
						info.TraitInfoOrDefault<RepairableBuildingInfo>(),
						Is.Null,
						$"{civGarr} must not be sidebar click-repairable (ClickRepairable=no).");
					var ir = info.TraitInfoOrDefault<InstantlyRepairableInfo>();
					Assert.That(ir, Is.Not.Null, $"{civGarr} must be repairable by Engineers.");
					Assert.That(ir.Types.Contains("garrisonable-civilian"), Is.True, $"{civGarr} must use garrisonable-civilian repair type.");
				}

				// Non-garrisonable civilian props/barrels: neither click-repairable nor engineer-repairable.
				foreach (var prop in new[] { "camisc01", "camisc02", "camisc03", "camisc04" })
				{
					var info = rules.Actors[prop];
					Assert.That(info.TraitInfoOrDefault<RepairableBuildingInfo>(), Is.Null, $"{prop} must not be click-repairable.");
					Assert.That(info.TraitInfoOrDefault<InstantlyRepairableInfo>(), Is.Null, $"{prop} must not be engineer-repairable.");
				}

				// Tech buildings: both sidebar click-repairable once owned and engineer-repairable via 'building' type only (not neutral civilian).
				foreach (var tech in new[] { "caoild", "caairp", "cahosp", "caoutp" })
				{
					var info = rules.Actors[tech];
					Assert.That(info.TraitInfoOrDefault<RepairableBuildingInfo>(), Is.Not.Null, $"{tech} must be click-repairable once owned.");
					var ir = info.TraitInfoOrDefault<InstantlyRepairableInfo>();
					Assert.That(ir, Is.Not.Null, $"{tech} must be engineer-repairable once owned.");
					Assert.That(ir.Types.Contains("building"), Is.True, $"{tech} must use 'building' repair type so neutral capture is never shadowed.");
					Assert.That(ir.Types.Contains("garrisonable-civilian"), Is.False);
				}
			}

			// YR specifics: Yuri Engineer is non-trainable; Battle Bunker is ClickRepairable=yes; Slave Miner is ClickRepairable=no & Engineer-repairable.
			var yeng = yrRules.Actors["yengineer"];
			Assert.That(yeng.TraitInfoOrDefault<GainsExperienceInfo>(), Is.Null, "Yuri Engineer must not gain experience (Trainable=no).");
			Assert.That(yeng.TraitInfos<InstantlyRepairsInfo>().Count, Is.EqualTo(2));

			Assert.That(yrRules.Actors["nabnkr"].TraitInfoOrDefault<RepairableBuildingInfo>(), Is.Not.Null, "Soviet Battle Bunker must be click-repairable.");
			Assert.That(
				yrRules.Actors["nabnkr"].TraitInfoOrDefault<InstantlyRepairableInfo>(),
				Is.Not.Null,
				"Soviet Battle Bunker must be engineer-repairable.");

			Assert.That(
				yrRules.Actors["yarefn"].TraitInfoOrDefault<RepairableBuildingInfo>(),
				Is.Null,
				"Deployed Slave Miner must not be click-repairable (ClickRepairable=no).");
			Assert.That(
				yrRules.Actors["yarefn"].TraitInfoOrDefault<InstantlyRepairableInfo>(),
				Is.Not.Null,
				"Deployed Slave Miner must be engineer-repairable (Repairable=yes).");
		}

		[TestCase(TestName = "Sim: Civilian building cannot be click-repaired, but Engineers repair neutral and friendly-garrisoned civilian buildings")]
		public void Sim_CivilianBuildingRepairParity()
		{
			using var sim = new EngineerSim(yrModData, yrMapTemplateDir);

			var house = sim.Spawn("cahse07", sim.Neutral, sim.Cell(10, 10));
			var houseHealth = house.Trait<IHealth>();
			var garrison = house.Trait<Garrisonable>();
			var maxHp = houseHealth.MaxHP;

			// 1. Garrison with Allied GI, then damage to 50% HP.
			var gi = sim.Spawn("e1", sim.Allies, sim.Cell(9, 10));
			Assert.That(garrison.Enter(gi), Is.True);
			sim.Tick(2);
			Assert.That(house.Owner, Is.EqualTo(sim.Allies));
			Assert.That(garrison.OccupantCount, Is.EqualTo(1));

			house.InflictDamage(sim.World.WorldActor, new Damage(maxHp / 2));
			Assert.That(houseHealth.HP, Is.LessThan(maxHp));

			// Sidebar RepairBuilding order must have no effect because ClickRepairable=no.
			Assert.That(house.TraitOrDefault<RepairableBuilding>(), Is.Null);

			// Allied Engineer repairs friendly-garrisoned civilian building to 100% HP and keeps GI inside!
			var engFriendly = sim.Spawn("engineer", sim.Allies, sim.Cell(8, 10));
			var (orderId, cursor) = ResolveTopOrder(engFriendly, house);
			Assert.That(orderId, Is.EqualTo("InstantRepair"));
			Assert.That(cursor, Is.EqualTo("goldwrench"));

			EngineerSim.IssueOrder(new Order("InstantRepair", engFriendly, Target.FromActor(house), false));
			sim.Tick(60);

			Assert.That(houseHealth.HP, Is.EqualTo(maxHp), "Engineer must restore friendly-garrisoned civilian building to 100% HP.");
			Assert.That(garrison.OccupantCount, Is.EqualTo(1), "Garrisoned infantry must remain inside after Engineer repair.");
			Assert.That(engFriendly.Disposed, Is.True, "Engineer must be consumed after repairing.");

			// 2. Damage into Critical (<25% HP) so GI evacuates and house reverts to Neutral and blocks re-garrisoning.
			house.InflictDamage(sim.World.WorldActor, new Damage(maxHp * 80 / 100));
			sim.Tick(3);
			Assert.That(garrison.OccupantCount, Is.EqualTo(0), "Critical damage must evacuate occupants.");
			Assert.That(house.Owner, Is.EqualTo(sim.Neutral), "Evacuated civilian building must revert to Neutral.");
			Assert.That(garrison.CanEnter(gi), Is.False, "Red-health civilian building must reject re-garrisoning.");

			// Engineer repairs NEUTRAL damaged garrisonable civilian building back to 100% HP!
			var engNeutral = sim.Spawn("engineer", sim.Allies, sim.Cell(8, 10));
			var (neutralOrder, neutralCursor) = ResolveTopOrder(engNeutral, house);
			Assert.That(neutralOrder, Is.EqualTo("InstantRepair"), "Engineer must be able to repair damaged neutral garrisonable civilian building.");
			Assert.That(neutralCursor, Is.EqualTo("goldwrench"));

			EngineerSim.IssueOrder(new Order("InstantRepair", engNeutral, Target.FromActor(house), false));
			sim.Tick(60);

			Assert.That(houseHealth.HP, Is.EqualTo(maxHp), "Engineer must restore neutral civilian building to 100% HP.");
			Assert.That(house.Owner, Is.EqualTo(sim.Neutral), "Repairing neutral civilian building must keep it Neutral.");
			Assert.That(engNeutral.Disposed, Is.True);
			Assert.That(garrison.CanEnter(gi), Is.True, "Repaired civilian building must be garrisonable again.");

			// 3. Undamaged neutral civilian building shows blocked repair cursor and cannot be repaired.
			var engUndamaged = sim.Spawn("engineer", sim.Allies, sim.Cell(8, 12));
			var (undamOrder, undamCursor) = ResolveTopOrder(engUndamaged, house);
			Assert.That(undamOrder, Is.EqualTo("InstantRepair"));
			Assert.That(undamCursor, Is.EqualTo("goldwrench-blocked"));

			// 4. Enemy-garrisoned damaged civilian building cannot be repaired or captured by Allied Engineer.
			var enemyConscript = sim.Spawn("e2", sim.Soviets, sim.Cell(12, 10));
			Assert.That(garrison.Enter(enemyConscript), Is.True);
			sim.Tick(2);
			house.InflictDamage(sim.World.WorldActor, new Damage(maxHp / 2));
			var (enemyOrder, _) = ResolveTopOrder(engUndamaged, house);
			Assert.That(enemyOrder, Is.Null, "Engineer must not repair or capture an enemy-garrisoned civilian building.");

			// 5. Non-garrisonable civilian prop cannot be repaired by Engineer even when damaged.
			var dumpster = sim.Spawn("camisc03", sim.Neutral, sim.Cell(16, 10));
			dumpster.InflictDamage(sim.World.WorldActor, new Damage(50));
			var (propOrder, _) = ResolveTopOrder(engUndamaged, dumpster);
			Assert.That(propOrder, Is.Null, "Engineer must not repair non-garrisonable civilian props.");
		}

		[TestCase(TestName = "Sim: Damaged neutral Tech Building is captured before repair; Battle Bunker is click-repairable")]
		public void Sim_TechBuildingCapturePrecedenceAndBattleBunkerClickRepair()
		{
			using var sim = new EngineerSim(yrModData, yrMapTemplateDir);

			// 1. Damaged neutral Oil Derrick must be CAPTURED, never repaired instead of captured!
			var derrick = sim.Spawn("caoild", sim.Neutral, sim.Cell(10, 10));
			var derrickHealth = derrick.Trait<IHealth>();
			derrick.InflictDamage(sim.World.WorldActor, new Damage(derrickHealth.MaxHP / 2));

			var eng1 = sim.Spawn("engineer", sim.Allies, sim.Cell(8, 10));
			var (orderId, _) = ResolveTopOrder(eng1, derrick);
			Assert.That(orderId, Is.EqualTo("CaptureActor"), "Engineer targeting a damaged neutral Tech Building must capture it, not repair it.");

			EngineerSim.IssueOrder(new Order("CaptureActor", eng1, Target.FromActor(derrick), false));
			sim.Tick(60);
			Assert.That(derrick.Owner, Is.EqualTo(sim.Allies));
			Assert.That(derrickHealth.HP, Is.LessThan(derrickHealth.MaxHP), "Capturing a damaged Tech Building must not auto-heal it.");

			// 2. Once owned, a 2nd Engineer can repair the damaged Oil Derrick to 100% HP.
			var eng2 = sim.Spawn("engineer", sim.Allies, sim.Cell(8, 10));
			var (repOrder, repCursor) = ResolveTopOrder(eng2, derrick);
			Assert.That(repOrder, Is.EqualTo("InstantRepair"));
			Assert.That(repCursor, Is.EqualTo("goldwrench"));

			EngineerSim.IssueOrder(new Order("InstantRepair", eng2, Target.FromActor(derrick), false));
			sim.Tick(60);
			Assert.That(derrickHealth.HP, Is.EqualTo(derrickHealth.MaxHP));

			// 3. Soviet Battle Bunker (nabnkr) CAN be click-repaired with RepairableBuilding, and instant repair stops active sidebar repair.
			var bunker = sim.Spawn("nabnkr", sim.Soviets, sim.Cell(18, 10));
			var bunkerHealth = bunker.Trait<IHealth>();
			var bunkerRepair = bunker.Trait<RepairableBuilding>();
			sim.Soviets.PlayerActor.Trait<PlayerResources>().GiveCash(5000);
			bunker.InflictDamage(sim.World.WorldActor, new Damage(bunkerHealth.MaxHP / 2));

			bunkerRepair.RepairBuilding(bunker, sim.Soviets);
			sim.Tick(1);
			Assert.That(bunkerRepair.Repairers.Count, Is.EqualTo(1));

			var sovEng = sim.Spawn("engineer", sim.Soviets, sim.Cell(16, 10));
			EngineerSim.IssueOrder(new Order("InstantRepair", sovEng, Target.FromActor(bunker), false));
			sim.Tick(60);
			Assert.That(bunkerHealth.HP, Is.EqualTo(bunkerHealth.MaxHP));
			Assert.That(bunkerRepair.Repairers.Count, Is.EqualTo(0), "Instant repair to full HP must immediately stop active sidebar RepairableBuilding.");
		}

		[TestCase(TestName = "Sim: Engineer repairs damaged Grinder, enters undamaged Grinder, heals self at Hospital, and repairs Slave Miner")]
		public void Sim_EngineerGrinderHospitalAndSlaveMinerInteractions()
		{
			using var sim = new EngineerSim(yrModData, yrMapTemplateDir);

			// 1. Yuri Grinder: damaged -> Engineer repairs; undamaged -> Engineer enters for $250 refund!
			var grinder = sim.Spawn("yagrnd", sim.Yuri, sim.Cell(10, 10));
			var grinderHealth = grinder.Trait<IHealth>();
			grinder.InflictDamage(sim.World.WorldActor, new Damage(grinderHealth.MaxHP / 2));

			var yengRepair = sim.Spawn("yengineer", sim.Yuri, sim.Cell(8, 10));
			var (dmgGrinderOrder, dmgGrinderCursor) = ResolveTopOrder(yengRepair, grinder);
			Assert.That(dmgGrinderOrder, Is.EqualTo("InstantRepair"), "Engineer must repair a damaged friendly Grinder.");
			Assert.That(dmgGrinderCursor, Is.EqualTo("goldwrench"));

			EngineerSim.IssueOrder(new Order("InstantRepair", yengRepair, Target.FromActor(grinder), false));
			sim.Tick(60);
			Assert.That(grinderHealth.HP, Is.EqualTo(grinderHealth.MaxHP));

			// Now Grinder is undamaged: Engineer must be able to enter Grinder for $250 cash refund!
			var yuriRes = sim.Yuri.PlayerActor.Trait<PlayerResources>();
			var cashBefore = yuriRes.Cash;
			var yengGrind = sim.Spawn("yengineer", sim.Yuri, sim.Cell(8, 10));
			var (fullGrinderOrder, fullGrinderCursor) = ResolveTopOrder(yengGrind, grinder);
			Assert.That(fullGrinderOrder, Is.EqualTo(Grindable.OrderName), "Engineer targeting an undamaged friendly Grinder must enter it to be recycled.");
			Assert.That(fullGrinderCursor, Is.EqualTo("enter"));

			EngineerSim.IssueOrder(new Order(Grindable.OrderName, yengGrind, Target.FromActor(grinder), false));
			sim.Tick(80);
			Assert.That(yengGrind.Disposed, Is.True);
			Assert.That(yuriRes.Cash, Is.EqualTo(cashBefore + 250), "Grinding a Yuri Engineer must refund 50% ($250).");

			// 2. Wounded Engineer targeting friendly Hospital gets RepairNear (heal self) rather than InstantRepair!
			var hosp = sim.Spawn("cahosp", sim.Allies, sim.Cell(20, 10));
			hosp.InflictDamage(sim.World.WorldActor, new Damage(200));

			var woundedEng = sim.Spawn("engineer", sim.Allies, sim.Cell(18, 10));
			woundedEng.InflictDamage(sim.World.WorldActor, new Damage(30));
			var (woundedOrder, _) = ResolveTopOrder(woundedEng, hosp);
			Assert.That(woundedOrder, Is.EqualTo("RepairNear"), "Wounded Engineer targeting a friendly Hospital must heal himself.");

			var healthyEng = sim.Spawn("engineer", sim.Allies, sim.Cell(18, 12));
			var (healthyOrder, healthyCursor) = ResolveTopOrder(healthyEng, hosp);
			Assert.That(healthyOrder, Is.EqualTo("InstantRepair"), "Full-health Engineer targeting a damaged friendly Hospital must repair the Hospital.");
			Assert.That(healthyCursor, Is.EqualTo("goldwrench"));

			// 3. Deployed Yuri Slave Miner (yarefn): repairable by Yuri Engineer.
			var slaveMiner = sim.Spawn("yarefn", sim.Yuri, sim.Cell(10, 18));
			var smHealth = slaveMiner.Trait<IHealth>();
			slaveMiner.InflictDamage(sim.World.WorldActor, new Damage(500));

			var yengSm = sim.Spawn("yengineer", sim.Yuri, sim.Cell(8, 18));
			var (smOrder, smCursor) = ResolveTopOrder(yengSm, slaveMiner);
			Assert.That(smOrder, Is.EqualTo("InstantRepair"));
			Assert.That(smCursor, Is.EqualTo("goldwrench"));

			EngineerSim.IssueOrder(new Order("InstantRepair", yengSm, Target.FromActor(slaveMiner), false));
			sim.Tick(60);
			Assert.That(smHealth.HP, Is.EqualTo(smHealth.MaxHP));
		}

		[TestCase(TestName = "Sim: Ivan Bomb defusal takes highest priority over repair/capture, and Bridge Repair fixes destroyed bridges")]
		public void Sim_IvanBombPriorityAndBridgeRepair()
		{
			using var sim = new EngineerSim(yrModData, yrMapTemplateDir);

			// 1. Damaged friendly Power Plant with an Ivan bomb attached -> Engineer defuses bomb FIRST (without being consumed)!
			var power = sim.Spawn("gapowr", sim.Allies, sim.Cell(10, 10));
			power.InflictDamage(sim.World.WorldActor, new Damage(200));
			var ivan = sim.Spawn("ivan", sim.Soviets, sim.Cell(12, 10));
			var bombable = power.Trait<IvanBombable>();
			var ivanDetWeapon = yrRules.Weapons["ivanbombexplosion"];
			Assert.That(bombable.AttachBomb(ivan, ivanDetWeapon, 200), Is.True);
			Assert.That(bombable.HasBomb, Is.True);

			var eng = sim.Spawn("engineer", sim.Allies, sim.Cell(9, 10));
			var (defuseOrder, defuseCursor) = ResolveTopOrder(eng, power);
			Assert.That(defuseOrder, Is.EqualTo(DefusesIvanBomb.DefuseOrderID), "Ivan bomb defusal must take highest priority over building repair.");
			Assert.That(defuseCursor, Is.EqualTo("remove-bomb"));

			EngineerSim.IssueOrder(new Order(DefusesIvanBomb.DefuseOrderID, eng, Target.FromActor(power), false));
			sim.Tick(40);
			Assert.That(bombable.HasBomb, Is.False, "Engineer must defuse the Ivan bomb.");
			Assert.That(eng.Disposed, Is.False, "Defusing an Ivan bomb must not consume the Engineer.");

			// Now that the bomb is gone, the same Engineer sees InstantRepair on the damaged Power Plant.
			var (afterOrder, afterCursor) = ResolveTopOrder(eng, power);
			Assert.That(afterOrder, Is.EqualTo("InstantRepair"));
			Assert.That(afterCursor, Is.EqualTo("goldwrench"));

			// 2. Elevated Bridge destruction + BridgeHut repair via Engineer.
			var bridgeSeg = sim.Spawn("bridge1", sim.Neutral, sim.Cell(16, 16));
			var hut = sim.Spawn("cabhut", sim.Neutral, sim.Cell(14, 16));
			sim.Tick(3);

			bridgeSeg.Kill(sim.World.WorldActor);
			sim.Tick(5);

			var bridgeHut = hut.Trait<BridgeHut>();
			Assert.That(bridgeHut.BridgeDamageState, Is.EqualTo(DamageState.Dead), "BridgeHut must detect destroyed elevated bridge segment.");

			var bridgeEng = sim.Spawn("engineer", sim.Allies, sim.Cell(13, 16));
			var (bridgeOrder, bridgeCursor) = ResolveTopOrder(bridgeEng, hut);
			Assert.That(bridgeOrder, Is.EqualTo("RepairBridge"));
			Assert.That(bridgeCursor, Is.EqualTo("goldwrench"));

			EngineerSim.IssueOrder(new Order("RepairBridge", bridgeEng, Target.FromActor(hut), false));
			sim.Tick(80);
			Assert.That(bridgeEng.Disposed, Is.True, "Bridge repair must consume the Engineer.");
			Assert.That(bridgeHut.BridgeDamageState, Is.EqualTo(DamageState.Undamaged), "BridgeHut must restore the destroyed elevated bridge.");
		}

		[TestCase(TestName = "Sim: Multi-Engineer sabotage preserves 12% HP floor on low-HP enemy buildings and takes 3 Engineers from full HP")]
		public void Sim_MultiEngineerSabotageFloorAndCapture()
		{
			using var sim = new EngineerSim(yrModData, yrMapTemplateDir, multiEngineer: true);

			// 1. 30% HP enemy building (300/1000 HP): sabotage must drop it to 12% floor (120 HP), NOT 1 HP!
			var barracks = sim.Spawn("nahand", sim.Soviets, sim.Cell(10, 10));
			var health = barracks.Trait<IHealth>();
			var maxHp = health.MaxHP;
			barracks.InflictDamage(sim.World.WorldActor, new Damage(maxHp * 70 / 100));

			var eng1 = sim.Spawn("engineer", sim.Allies, sim.Cell(8, 10));
			EngineerSim.IssueOrder(new Order("CaptureActor", eng1, Target.FromActor(barracks), false));
			sim.Tick(60);

			Assert.That(barracks.Owner, Is.EqualTo(sim.Soviets), "30% HP enemy building must be sabotaged, not captured on first Engineer.");
			Assert.That(health.HP, Is.EqualTo(maxHp * 12 / 100), "Multi-Engineer sabotage must stop at the 12% HP floor instead of dropping to 1 HP.");

			// 2nd Engineer captures immediately because HP <= 25%.
			var eng2 = sim.Spawn("engineer", sim.Allies, sim.Cell(8, 10));
			EngineerSim.IssueOrder(new Order("CaptureActor", eng2, Target.FromActor(barracks), false));
			sim.Tick(60);
			Assert.That(barracks.Owner, Is.EqualTo(sim.Allies), "2nd Engineer must capture enemy building now in red health.");
		}

		sealed class EngineerSim : IDisposable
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
	Enemies: Multi0, Multi1, Multi2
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

			static readonly FieldInfo GameOrderManagerField = typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic);

			readonly OrderManager orderManager;
			readonly OrderManager previousOrderManager;

			public World World { get; }
			public Player Neutral { get; }
			public Player Allies { get; }
			public Player Soviets { get; }
			public Player Yuri { get; }

			public static string CreateMapTemplate(ModData modData)
			{
				var dir = Path.Combine(Path.GetTempPath(), "nura2-engineer-map-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(dir);

				var tileset = modData.DefaultTerrainInfo["TEMPERATE"];
				var map = new Map(modData, tileset, new Size(32, 32));
				map.SetBounds(new PPos(1, 1), new PPos(30, 30));

				foreach (var cell in map.AllCells)
					map.Tiles[cell] = new TerrainTile(0, 0);

				var spawn0 = new MPos(6, 8).ToCPos(map);
				var spawn1 = new MPos(20, 8).ToCPos(map);
				var spawn2 = new MPos(14, 22).ToCPos(map);

				map.PlayerDefinitions = MiniYaml.FromString(HeadlessPlayersYaml, "engineer-parity-players").ToList();
				map.RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData));
				map.WeaponDefinitions = new MiniYaml("", BuildHeadlessWeapons(modData));
				map.ActorDefinitions =
				[
					new MiniYamlNode("Actor0", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn0.X},{spawn0.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor1", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn1.X},{spawn1.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor2", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn2.X},{spawn2.Y}"), new MiniYamlNode("Owner", "Neutral")]))
				];

				using (var folder = new Folder(dir))
					map.Save(folder);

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
					"ProductionIconOverlayManager", "PlayerRadarTerrain", "PlaceBeacon", "ConquestVictoryConditions",
					"ModularBot", "HackyAI", "BaseBuilderBotModule", "UnitBuilderBotModule",
					"HarvesterBotModule", "SquadManagerBotModule", "BuildingRepairBotModule",
					"CaptureManagerBotModule", "GarrisonBotModule", "RA2TacticsBotModule",
					"McvManagerBotModule", "SupportPowerBotModule", "ForfeitBotModule"
				};

				var headlessActorSet = new HashSet<string>
				{
					"world", "player", "mpspawn",
					"cahse07", "camisc03", "caoild", "cahosp", "nabnkr", "nahand", "gapowr", "yagrnd", "yarefn",
					"bridge1", "bridge1_d", "cabhut",
					"engineer", "e1", "e2", "ivan", "slav"
				};

				var bridgeActorNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
				{
					"lobrdb_a", "lobrdb_b", "lobrdg_a", "lobrdg_b", "bridge1", "bridge2"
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

				// yengineer inherits engineer (whose visual traits are stripped below) and re-declares RenderSprites.
				nodes.Add(new MiniYamlNode("yengineer", new MiniYaml("",
				[
					new MiniYamlNode("-RenderSprites", "")
				])));

				foreach (var (actorName, actorInfo) in modData.DefaultRules.Actors)
				{
					if (!headlessActorSet.Contains(actorName))
						continue;
					var yamlActorKey = actorName switch
					{
						"world" => "World",
						"player" => "Player",
						"editorworld" => "EditorWorld",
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

							if (typeName == "SpawnActorOnDeath" && bridgeActorNames.Contains(actorName))
								continue;

							if (typeName == "FireWarheadsOnDeath" && actorName == "ivan")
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
								removals.Add(new MiniYamlNode("-" + key, ""));
								if (typeName == "QuantizeFacingsFromSequence")
									removals.Add(new MiniYamlNode("BodyOrientation", new MiniYaml("", [new MiniYamlNode("QuantizedFacings", "0")])));
							}
							else if (typeName is "GeneticMutatorPower" or "PsychicDominatorPower" or "ForceShieldPower")
							{
								removals.Add(new MiniYamlNode(key, new MiniYaml("",
								[
									new MiniYamlNode("EffectSequence", "headless-none"),
									new MiniYamlNode("DisplayBeacon", "False")
								])));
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

				return overridesByWeapon.Select(kv => new MiniYamlNode(kv.Key, new MiniYaml("", kv.Value.Values.ToList()))).ToList();
			}

			public CPos Cell(int u, int v)
			{
				return new MPos(u, v).ToCPos(World.Map);
			}

			public EngineerSim(ModData modData, string mapDir, bool multiEngineer = false)
			{
				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Engineer parity test map custom rules failed to load: {reloaded.InvalidCustomRulesException}");

				orderManager = new OrderManager(new EchoConnection());
				previousOrderManager = (OrderManager)GameOrderManagerField.GetValue(null);
				GameOrderManagerField.SetValue(null, orderManager);
				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 9292;
				var multiVal = multiEngineer ? "True" : "False";
				lobbyInfo.GlobalSettings.LobbyOptions["multiengineer"] = new Session.LobbyOptionState { Value = multiVal, PreferredValue = multiVal };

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

				Neutral = World.Players.First(p => p.InternalName == "Neutral");
				Allies = World.Players.First(p => p.InternalName == "Multi0");
				Soviets = World.Players.First(p => p.InternalName == "Multi1");
				Yuri = World.Players.First(p => p.InternalName == "Multi2");
			}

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

			public static void IssueOrder(Order order)
			{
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
