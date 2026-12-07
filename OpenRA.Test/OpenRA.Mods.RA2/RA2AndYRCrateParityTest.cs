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
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2AndYRCrateParityTest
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
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-crate-parity-test-" + Guid.NewGuid().ToString("N"));
			previousSupportDir = Platform.SetSupportDirForTests(tempSupportDir);

			Log.AddChannel("perf", null);
			Log.AddChannel("debug", null);
			Log.AddChannel("sound", null);
			Log.AddChannel("graphics", null);
			Log.AddChannel("geoip", null);
			Log.AddChannel("irc", null);
			Log.AddChannel("nat", null);
			Log.AddChannel("client", null);
			Log.AddChannel("server", null);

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
			ra2MapTemplateDir = CrateSim.CreateMapTemplate(ra2ModData, "TEMPERATE");
			Game.ModData = yrModData;
			yrMapTemplateDir = CrateSim.CreateMapTemplate(yrModData, "TEMPERATE");
		}

		[OneTimeTearDown]
		public void OneTimeTearDown()
		{
			Game.ModData = null;
			ra2ModData?.Dispose();
			yrModData?.Dispose();
			Platform.SetSupportDirForTests(previousSupportDir);
			Platform.SetEngineDirForTests(previousEngineDir);

			foreach (var dir in new[] { ra2MapTemplateDir, yrMapTemplateDir, tempSupportDir })
			{
				if (dir != null && Directory.Exists(dir))
				{
					try { Directory.Delete(dir, true); }
					catch { }
				}
			}
		}

		[TestCase(TestName = "Rules (RA2 & YR): Crate bonuses, weights, audio, and disabled leftovers match retail [Powerups]")]
		public void Rules_CratePoolMatchesRetailPowerups()
		{
			var expectedRa2Units = new HashSet<string>
			{
				"apoc", "v3", "harv", "cmin", "amcv", "smcv", "mgtk", "tnkd", "ttnk", "sref"
			};
			var expectedYrUnits = new HashSet<string>
			{
				"mgtk", "sref", "bfrt", "amcv", "cmin", "tnkd", "v3", "apoc", "smcv", "harv", "ttnk", "pcv", "smin"
			};

			foreach (var (label, rules, expectedUnits) in new[]
			{
				("RA2", ra2Rules, expectedRa2Units),
				("YR", yrRules, expectedYrUnits)
			})
			{
				var crate = rules.Actors["crate"];
				var crateInfo = crate.TraitInfo<CrateInfo>();
				Assert.That(crateInfo.FallbackOnIneligible, Is.True, $"{label}: Crate must fall back to Money when rolled action is ineligible.");

				// Retail disabled leftovers (ICBM=0, Explosion=0, Darkness=0).
				var allActions = crate.TraitInfos<CrateActionInfo>().ToList();
				Assert.That(allActions.Any(a => a.GetType().Name == "SupportPowerCrateActionInfo"), Is.False,
					$"{label}: Bonus nuke crate (ICBM=0 in retail) must be removed.");
				Assert.That(allActions.Any(a => a.GetType().Name == "ExplodeCrateActionInfo"), Is.False,
					$"{label}: Exploding crate (Explosion=0 in retail) must be removed.");
				Assert.That(crate.TraitInfo<HideMapCrateActionInfo>().SelectionShares, Is.EqualTo(0),
					$"{label}: Darkness crate must have 0 shares.");
				Assert.That(allActions.Any(a => a.GetType().Name is "GiveUnitCrateActionInfo" or "GiveBaseBuilderCrateActionInfo"), Is.False,
					$"{label}: Legacy GiveUnit/GiveBaseBuilder actions must be replaced by RA2GiveUnitCrateAction.");

				// Exact retail [Powerups] active shares (total = 110).
				var totalShares = allActions.Sum(a => a.SelectionShares);
				Assert.That(totalShares, Is.EqualTo(110), $"{label}: Retail active [Powerups] shares sum to 110.");

				// Money=20,MONEY,yes,2000 -> Random(2000, 2900), fallback action.
				var cash = crate.TraitInfo<GiveCashCrateActionInfo>();
				Assert.That(cash.SelectionShares, Is.EqualTo(20));
				Assert.That(cash.Amount, Is.EqualTo(2000));
				Assert.That(cash.MaxAmount, Is.EqualTo(2900));
				Assert.That(cash.IsFallback, Is.True);
				Assert.That(cash.AllowOnWater, Is.True);
				Assert.That(cash.Sound, Is.EqualTo("ubonus.wav"));
				Assert.That(cash.Notification, Is.Null);

				// HealBase=10,HEALALL,yes -> gcraheal.wav, no EVA.
				var heal = crate.TraitInfo<HealActorsCrateActionInfo>();
				Assert.That(heal.SelectionShares, Is.EqualTo(10));
				Assert.That(heal.AllowOnWater, Is.True);
				Assert.That(heal.Sound, Is.EqualTo("gcraheal.wav"));
				Assert.That(heal.Notification, Is.Null);

				// Reveal=10,REVEAL,yes -> bspyon.wav, no EVA, shares with allies.
				var reveal = crate.TraitInfo<RevealMapCrateActionInfo>();
				Assert.That(reveal.SelectionShares, Is.EqualTo(10));
				Assert.That(reveal.IncludeAllies, Is.True);
				Assert.That(reveal.Sound, Is.EqualTo("bspyon.wav"));
				Assert.That(reveal.Notification, Is.Null);

				// Veteran=20,VETERAN,yes,1 -> 3c0, unlimited, gcraprom.wav, no duplicate EVA.
				var vet = crate.TraitInfo<LevelUpCrateActionInfo>();
				Assert.That(vet.SelectionShares, Is.EqualTo(20));
				Assert.That(vet.Levels, Is.EqualTo(1));
				Assert.That(vet.Range, Is.EqualTo(WDist.FromCells(3)));
				Assert.That(vet.MaxExtraCollectors, Is.EqualTo(-1));
				Assert.That(vet.Sound, Is.EqualTo("gcraprom.wav"));
				Assert.That(vet.Notification, Is.Null);

				// Armor=10, Firepower=10 (armed collector only), Speed=10 (no aircraft).
				var condActions = crate.TraitInfos<GrantExternalConditionCrateActionInfo>().ToDictionary(c => c.Condition);
				Assert.That(condActions["crate-damage"].SelectionShares, Is.EqualTo(10));
				Assert.That(condActions["crate-damage"].Range, Is.EqualTo(WDist.FromCells(3)));
				Assert.That(condActions["crate-damage"].MaxExtraCollectors, Is.EqualTo(-1));
				Assert.That(condActions["crate-damage"].Sound, Is.EqualTo("gcraarmo.wav"));
				Assert.That(condActions["crate-damage"].Notification, Is.EqualTo("UnitArmorUpgraded"));

				Assert.That(condActions["crate-firepower"].SelectionShares, Is.EqualTo(10));
				Assert.That(condActions["crate-firepower"].RequireArmedCollector, Is.True);
				Assert.That(condActions["crate-firepower"].Range, Is.EqualTo(WDist.FromCells(3)));
				Assert.That(condActions["crate-firepower"].MaxExtraCollectors, Is.EqualTo(-1));
				Assert.That(condActions["crate-firepower"].Sound, Is.EqualTo("gcrafire.wav"));
				Assert.That(condActions["crate-firepower"].Notification, Is.EqualTo("UnitFirepowerUpgraded"));

				Assert.That(condActions["crate-speed"].SelectionShares, Is.EqualTo(10));
				Assert.That(condActions["crate-speed"].ExcludeAircraft, Is.True);
				Assert.That(condActions["crate-speed"].Range, Is.EqualTo(WDist.FromCells(3)));
				Assert.That(condActions["crate-speed"].MaxExtraCollectors, Is.EqualTo(-1));
				Assert.That(condActions["crate-speed"].Sound, Is.EqualTo("gcraspee.wav"));
				Assert.That(condActions["crate-speed"].Notification, Is.EqualTo("UnitSpeedUpgraded"));

				// Unit=20,<none>,no -> retail CrateGoodie=yes list, no water/beach, gcrafree.wav, no EVA.
				var unit = crate.TraitInfo<RA2GiveUnitCrateActionInfo>();
				Assert.That(unit.SelectionShares, Is.EqualTo(20));
				Assert.That(unit.AllowOnWater, Is.False);
				Assert.That(unit.DisallowedTerrainTypes, Does.Contain("Water"));
				Assert.That(unit.DisallowedTerrainTypes, Does.Contain("Beach"));
				Assert.That(unit.FreeMcv, Is.True);
				Assert.That(unit.FreeMcvMinCash, Is.EqualTo(1500));
				Assert.That(unit.MaxOwnedVehicles, Is.EqualTo(50));
				Assert.That(unit.Sound, Is.EqualTo("gcrafree.wav"));
				Assert.That(unit.Notification, Is.Null);
				Assert.That(unit.Sequence, Is.Null);
				Assert.That(unit.Units.ToHashSet(), Is.EquivalentTo(expectedUnits),
					$"{label}: Unit crate pool must exactly match retail CrateGoodie=yes vehicles.");
			}
		}

		[TestCase(TestName = "Live Simulation (RA2 & YR): Money range, no nuke, water fallback, FreeMCV, FreeHarvester, cross-faction units, armed/aircraft gating")]
		public void LiveSimulation_RetailCrateBonusesBehaveAccurately()
		{
			foreach (var (label, modData, mapDir, isYr) in new[]
			{
				("RA2", ra2ModData, ra2MapTemplateDir, false),
				("YR", yrModData, yrMapTemplateDir, true)
			})
			{
				using var sim = new CrateSim(modData, mapDir);

				// 1. Money crate gives random cash in [2000, 2900] inclusive.
				var cashTank = sim.Spawn("mtnk", sim.Allies, sim.Cell(6, 6));
				var res = sim.Allies.PlayerActor.Trait<PlayerResources>();
				var cashDeltas = new HashSet<int>();
				for (var i = 0; i < 15; i++)
				{
					var before = res.Cash;
					var crate = sim.Spawn("crate", sim.Neutral, sim.Cell(7, 6));
					crate.Trait<GiveCashCrateAction>().Activate(cashTank);
					sim.Tick(2);
					var delta = res.Cash - before;
					Assert.That(delta, Is.InRange(2000, 2900), $"{label}: Money crate delta {delta} must be in [2000, 2900].");
					cashDeltas.Add(delta);
					crate.Dispose();
					sim.Tick(1);
				}

				Assert.That(cashDeltas.Count, Is.GreaterThan(1), $"{label}: Money crate should vary across [2000, 2900].");

				// 2. Unarmed collector (cmin) cannot trigger Firepower crate; armed collector (mtnk) can once only.
				var miner = sim.Spawn("cmin", sim.Allies, sim.Cell(10, 6));
				var fpCrate = sim.Spawn("crate", sim.Neutral, sim.Cell(11, 6));
				var fpAction = fpCrate.TraitsImplementing<GrantExternalConditionCrateAction>()
					.Single(a => ((GrantExternalConditionCrateActionInfo)a.Info).Condition == "crate-firepower");
				Assert.That(fpAction.CanActivate(miner), Is.False, $"{label}: Unarmed Chrono Miner must not trigger Firepower crate.");
				Assert.That(fpAction.CanActivate(cashTank), Is.True, $"{label}: Fresh armed Grizzly Tank must be eligible for Firepower crate.");
				Assert.That(fpAction.TryActivate(cashTank), Is.True);
				sim.Tick(2);
				Assert.That(fpAction.CanActivate(cashTank), Is.False, $"{label}: Already firepower-boosted tank must not stack Firepower crate.");
				fpCrate.Dispose();
				sim.Tick(1);

				// 3. Aircraft Speed exclusion: Kirov within 3c0 of a Speed crate gets no crate-speed, while getting crate-damage.
				var kirov = sim.Spawn("zep", sim.Allies, sim.Cell(14, 6));
				var groundCollector = sim.Spawn("mtnk", sim.Allies, sim.Cell(15, 6));
				var speedCrate = sim.Spawn("crate", sim.Neutral, sim.Cell(15, 7));
				var speedAction = speedCrate.TraitsImplementing<GrantExternalConditionCrateAction>()
					.Single(a => ((GrantExternalConditionCrateActionInfo)a.Info).Condition == "crate-speed");
				var armorAction = speedCrate.TraitsImplementing<GrantExternalConditionCrateAction>()
					.Single(a => ((GrantExternalConditionCrateActionInfo)a.Info).Condition == "crate-damage");

				var kirovBaseSpeed = kirov.Trait<Aircraft>().MovementSpeed;
				Assert.That(speedAction.CanActivate(kirov), Is.False, $"{label}: Aircraft must not trigger Speed crate.");
				speedAction.Activate(groundCollector);
				sim.Tick(2);
				Assert.That(kirov.Trait<Aircraft>().MovementSpeed, Is.EqualTo(kirovBaseSpeed),
					$"{label}: Aircraft within 3c0 must not receive Speed crate bonus.");
				Assert.That(armorAction.CanActivate(kirov), Is.True, $"{label}: Aircraft can still receive Armor crate bonus.");
				speedCrate.Dispose();
				sim.Tick(1);

				// 4. Water crate pickup: Destroyer on Water falls back to Money when Unit rolls and NEVER spawns ships/units.
				var ship = sim.Spawn("dest", sim.Allies, sim.Cell(12, 24));
				var waterCrate = sim.Spawn("crate", sim.Neutral, sim.Cell(13, 24));
				var waterUnitAction = waterCrate.Trait<RA2GiveUnitCrateAction>();
				Assert.That(waterUnitAction.CanActivate(ship), Is.False, $"{label}: Unit crate must be disallowed on Water.");
				waterCrate.Dispose();
				sim.Tick(1);

				// Simulate 40 real water crate pickups via ICrushable/INotifyCrushed: zero ships/units spawned, zero crate.nuke.
				var shipCountBefore = sim.World.Actors.Count(a => a.Owner == sim.Allies && a.Info.Name != "crate");
				var spm = sim.Allies.PlayerActor.Trait<SupportPowerManager>();
				for (var i = 0; i < 40; i++)
				{
					var wc = sim.Spawn("crate", sim.Neutral, sim.Cell(13, 24));
					wc.Trait<INotifyCrushed>().OnCrush(wc, ship, new BitSet<CrushClass>("crate"));
					sim.Tick(2);
				}

				var shipCountAfter = sim.World.Actors.Count(a => a.Owner == sim.Allies && a.Info.Name != "crate");
				Assert.That(shipCountAfter, Is.EqualTo(shipCountBefore),
					$"{label}: Water crates must never spawn ships or land units.");
				Assert.That(spm.Powers.Keys.Any(k => k.Contains("Nuke", StringComparison.OrdinalIgnoreCase)), Is.False,
					$"{label}: Crates must never grant a bonus Nuke support power.");

				// 5. FreeMCV: baseless Soviet player with cash > 1500 and 0 MCVs MUST get forced SMCV on land crate.
				var sovRes = sim.Soviets.PlayerActor.Trait<PlayerResources>();
				sovRes.Cash = 1500;
				var sovTank = sim.Spawn("htnk", sim.Soviets, sim.Cell(20, 6));
				var mcvCrateLowCash = sim.Spawn("crate", sim.Neutral, sim.Cell(21, 6));
				Assert.That(mcvCrateLowCash.Trait<RA2GiveUnitCrateAction>().ShouldForce(sovTank), Is.False,
					$"{label}: FreeMCV requires cash strictly > 1500 (not <= 1500).");
				mcvCrateLowCash.Dispose();
				sim.Tick(1);

				sovRes.Cash = 2000;
				var mcvCrate = sim.Spawn("crate", sim.Neutral, sim.Cell(21, 6));
				Assert.That(mcvCrate.Trait<RA2GiveUnitCrateAction>().ShouldForce(sovTank), Is.True,
					$"{label}: Baseless player with > 1500 cash and 0 MCVs must trigger FreeMCV.");
				mcvCrate.Trait<INotifyCrushed>().OnCrush(mcvCrate, sovTank, new BitSet<CrushClass>("crate"));
				sim.Tick(3);
				Assert.That(sim.World.Actors.Any(a => a.Owner == sim.Soviets && a.Info.Name == "smcv"), Is.True,
					$"{label}: FreeMCV must spawn the collector's faction MCV (smcv).");

				// 5b. YR Yuri baseless FreeMCV spawns pcv.
				if (isYr)
				{
					var yuriRes = sim.Yuri.PlayerActor.Trait<PlayerResources>();
					yuriRes.Cash = 2000;
					var yuriTank = sim.Spawn("ltnk", sim.Yuri, sim.Cell(20, 14));
					var yuriCrate = sim.Spawn("crate", sim.Neutral, sim.Cell(21, 14));
					Assert.That(yuriCrate.Trait<RA2GiveUnitCrateAction>().ShouldForce(yuriTank), Is.True,
						"YR: Baseless Yuri player with > 1500 cash must trigger FreeMCV.");
					yuriCrate.Trait<INotifyCrushed>().OnCrush(yuriCrate, yuriTank, new BitSet<CrushClass>("crate"));
					sim.Tick(3);
					Assert.That(sim.World.Actors.Any(a => a.Owner == sim.Yuri && a.Info.Name == "pcv"), Is.True,
						"YR: Baseless Yuri FreeMCV must spawn pcv.");
				}

				// 6. Free Harvester: player with garefn and 0 harvesters rolling Unit crate gets cmin.
				// Clean existing Allies cmin first, add garefn.
				miner.Dispose();
				sim.Tick(1);
				sim.Spawn("garefn", sim.Allies, sim.Cell(4, 12));
				var harvCrate = sim.Spawn("crate", sim.Neutral, sim.Cell(8, 12));
				Assert.That(harvCrate.Trait<RA2GiveUnitCrateAction>().TryActivate(cashTank), Is.True);
				sim.Tick(3);
				Assert.That(sim.World.Actors.Any(a => a.Owner == sim.Allies && a.Info.Name == "cmin"), Is.True,
					$"{label}: Owning garefn with 0 harvesters must grant free cmin on Unit crate.");
				harvCrate.Dispose();
				sim.Tick(1);

				// 7. Cross-faction CrateGoodie=yes unit rolls (and no non-CrateGoodie units or bonus nukes over 60 land crates).
				HashSet<string> expectedUnitPool = isYr
					? ["mgtk", "sref", "bfrt", "amcv", "cmin", "tnkd", "v3", "apoc", "smcv", "harv", "ttnk", "pcv", "smin"]
					: ["apoc", "v3", "harv", "cmin", "amcv", "smcv", "mgtk", "tnkd", "ttnk", "sref"];

				var spawnedTypes = new HashSet<string>();
				for (var i = 0; i < 30; i++)
				{
					var beforeIds = sim.World.Actors.Where(a => a.Owner == sim.Allies).Select(a => a.ActorID).ToHashSet();
					var uc = sim.Spawn("crate", sim.Neutral, sim.Cell(12, 12));
					Assert.That(uc.Trait<RA2GiveUnitCrateAction>().TryActivate(cashTank), Is.True);
					uc.Dispose();
					sim.Tick(3);
					var allNew = sim.World.Actors.Where(a => a.Owner == sim.Allies && !beforeIds.Contains(a.ActorID)).ToList();
					var spawned = allNew.Where(a => a.Info.Name is not ("v3rocket" or "slav")).ToList();
					Assert.That(spawned.Count, Is.EqualTo(1),
						$"{label}: Unit crate should spawn exactly 1 primary unit, got [{string.Join(", ", spawned.Select(a => a.Info.Name))}].");
					var name = spawned[0].Info.Name;
					Assert.That(expectedUnitPool, Does.Contain(name),
						$"{label}: Unit crate spawned non-CrateGoodie unit `{name}`.");
					spawnedTypes.Add(name);
					foreach (var s in allNew)
						s.Dispose();
					sim.Tick(1);
				}

				Assert.That(spawnedTypes.Count, Is.GreaterThan(2),
					$"{label}: Unit crate should roll varied units from retail CrateGoodie=yes pool.");

				// 8. Full random land crate simulation (60 pickups): never grants Nuke or Explosion, falls back cleanly to Money.
				for (var i = 0; i < 60; i++)
				{
					var lc = sim.Spawn("crate", sim.Neutral, sim.Cell(12, 12));
					lc.Trait<INotifyCrushed>().OnCrush(lc, cashTank, new BitSet<CrushClass>("crate"));
					sim.Tick(2);
				}

				Assert.That(spm.Powers.Keys.Any(k => k.Contains("Nuke", StringComparison.OrdinalIgnoreCase)), Is.False,
					$"{label}: 60 land crate pickups must never grant a bonus Nuke.");

				// 9. > 50 owned vehicles cap makes RA2GiveUnitCrateAction ineligible.
				foreach (var a in sim.World.Actors.Where(a => a.Owner == sim.Allies || a.Owner == sim.Yuri).ToList())
					a.Dispose();
				sim.Tick(2);

				var extraVehicles = new List<Actor>();
				for (var i = 0; i < 51; i++)
				{
					var col = 2 + i % 12 * 2;
					var row = 2 + i / 12 * 2;
					extraVehicles.Add(sim.Spawn("cmin", sim.Soviets, sim.Cell(col, row)));
				}

				var capCrate = sim.Spawn("crate", sim.Neutral, sim.Cell(21, 8));
				Assert.That(capCrate.Trait<RA2GiveUnitCrateAction>().CanActivate(sovTank), Is.False,
					$"{label}: Owning > 50 vehicles must make Unit crate ineligible (falls back to Money).");
				capCrate.Dispose();
				sim.Tick(1);
			}
		}

		static string FindEngineDirectory()
		{
			var dir = TestContext.CurrentContext.TestDirectory;
			while (dir != null)
			{
				if (Directory.Exists(Path.Combine(dir, "mods", "ra2")) && Directory.Exists(Path.Combine(dir, "mods", "yr")))
					return dir;

				dir = Directory.GetParent(dir)?.FullName;
			}

			return null;
		}

		sealed class CrateSim : IDisposable
		{
			const string HeadlessPlayersYaml = """
PlayerReference@Neutral:
	Name: Neutral
	OwnsWorld: True
	NonCombatant: True
	Faction: Random
PlayerReference@Multi0:
	Name: Multi0
	Playable: True
	Faction: Random
	Allies: Multi1, Multi2
PlayerReference@Multi1:
	Name: Multi1
	Playable: True
	Faction: Random
	Allies: Multi0, Multi2
PlayerReference@Multi2:
	Name: Multi2
	Playable: True
	Faction: Random
	Allies: Multi0, Multi1
""";

			static readonly FieldInfo GameOrderManagerField = typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic);

			readonly OrderManager previousOrderManager;
			readonly OrderManager orderManager;

			public readonly World World;
			public readonly Player Neutral;
			public readonly Player Allies;
			public readonly Player Soviets;
			public readonly Player Yuri;

			public CrateSim(ModData modData, string mapDir)
			{
				Game.ModData = modData;
				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Headless crate test map custom rules failed to load: {reloaded.InvalidCustomRulesException}");

				previousOrderManager = (OrderManager)GameOrderManagerField.GetValue(null);
				orderManager = new OrderManager(new EchoConnection());
				GameOrderManagerField.SetValue(null, orderManager);

				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 4242;
				lobbyInfo.GlobalSettings.Map = reloaded.Uid;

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
				Tick(2);
			}

			public CPos Cell(int u, int v) => new MPos(u, v).ToCPos(World.Map);

			public Actor Spawn(string type, Player owner, CPos cell)
			{
				var actor = World.CreateActor(type,
				[
					new LocationInit(cell),
					new OwnerInit(owner),
					new FacingInit(WAngle.Zero)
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

			public static string CreateMapTemplate(ModData modData, string tileset)
			{
				var dir = Path.Combine(Path.GetTempPath(), $"nura2-crate-map-{modData.Manifest.Id}-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(dir);

				var terrainInfo = modData.DefaultTerrainInfo[tileset];
				var map = new Map(modData, terrainInfo, new Size(32, 32));
				map.SetBounds(new PPos(1, 1), new PPos(30, 30));

				var waterTile = FindTileOfType(terrainInfo, "Water");
				foreach (var cell in map.AllCells)
				{
					var mpos = cell.ToMPos(map);
					map.Tiles[cell] = mpos.V >= 21 ? waterTile : new TerrainTile(0, 0);
				}

				var spawn0 = new MPos(6, 6).ToCPos(map);
				var spawn1 = new MPos(22, 6).ToCPos(map);
				var spawn2 = new MPos(6, 18).ToCPos(map);

				map.Title = "Crate Parity Test";
				map.Author = "OpenRA.Test";
				map.RequiresMod = modData.Manifest.Id;
				map.PlayerDefinitions = MiniYaml.FromString(HeadlessPlayersYaml, "players").ToList();
				map.RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData));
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
					"ProductionIconOverlayManager", "PlayerRadarTerrain", "PlaceBeacon", "ConquestVictoryConditions"
				};

				var headlessActorSet = new HashSet<string>
				{
					"world", "player", "mpspawn", "crate",
					"mtnk", "htnk", "ltnk", "dest", "asw", "zep", "garefn", "narefn",
					"apoc", "v3", "v3rocket", "harv", "cmin", "amcv", "smcv", "mgtk", "tnkd", "ttnk", "sref",
					"bfrt", "pcv", "smin", "slav"
				};

				nodes.Add(new MiniYamlNode("^ExistsInWorld", new MiniYaml("", [new MiniYamlNode("-RenderDebugState", "")])));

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
					if (actorName == "crate")
					{
						removals.Add(new MiniYamlNode("GiveCashCrateAction", new MiniYaml("", [new MiniYamlNode("-Sequence", ""), new MiniYamlNode("UseCashTick", "false")])));
						removals.Add(new MiniYamlNode("LevelUpCrateAction", new MiniYaml("", [new MiniYamlNode("-Sequence", "")])));
						removals.Add(new MiniYamlNode("HealActorsCrateAction", new MiniYaml("", [new MiniYamlNode("-Sequence", "")])));
						removals.Add(new MiniYamlNode("RevealMapCrateAction", new MiniYaml("", [new MiniYamlNode("-Sequence", "")])));
						removals.Add(new MiniYamlNode("GrantExternalConditionCrateAction@armor", new MiniYaml("", [new MiniYamlNode("-Sequence", "")])));
						removals.Add(new MiniYamlNode("GrantExternalConditionCrateAction@firepower", new MiniYaml("", [new MiniYamlNode("-Sequence", "")])));
						removals.Add(new MiniYamlNode("GrantExternalConditionCrateAction@speed", new MiniYaml("", [new MiniYamlNode("-Sequence", "")])));
					}

					foreach (var ti in actorInfo.TraitInfos<TraitInfo>())
					{
						var typeName = ti.GetType().Name;
						if (typeName.EndsWith("Info", StringComparison.Ordinal))
							typeName = typeName[..^4];

						if (typeName is "RenderDebugState"
							|| (actorName == "crate" && typeName == "RenderSprites"))
							continue;

						if (actorName == "pcv" && typeName != "RenderVoxels"
							&& modData.DefaultRules.Actors.TryGetValue("amcv", out var amcvInfo)
							&& amcvInfo.TraitInfos<TraitInfo>().Any(p => p.GetType() == ti.GetType() && p.InstanceName == ti.InstanceName))
							continue;

						var strip = actorName switch
						{
							"world" => worldStripTypes.Contains(typeName)
								|| typeName.StartsWith("Palette", StringComparison.Ordinal)
								|| typeName.StartsWith("Weather", StringComparison.Ordinal),
							"player" => playerStripTypes.Contains(typeName),
							_ => typeName.StartsWith("Render", StringComparison.Ordinal)
								|| typeName.StartsWith("With", StringComparison.Ordinal)
								|| typeName is "SelectionDecorations" or "IsometricSelectionDecorations"
									or "LeavesTrails" or "QuantizeFacingsFromSequence" or "AmbientSound"
									or "Explodes" or "ThrowsShrapnel" or "SpawnActorOnDeath" or "FireWarheadsOnDeath"
									or "SinksOnDeath" or "ShakeOnDeath" or "SoundOnDamageTransition" or "DeathSounds"
									or "VoiceAnnouncement" or "FootprintPlaceBuildingPreview"
									or "ActorPreviewPlaceBuildingPreview" or "TimedConditionBar" or "SupportPowerChargeBar"
									or "Refinery" or "DockHost" or "FreeActor"
						};

						if (!strip)
							continue;

						var key = string.IsNullOrEmpty(ti.InstanceName) ? typeName : $"{typeName}@{ti.InstanceName}";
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
