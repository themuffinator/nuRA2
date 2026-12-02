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

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2AircraftTest
	{
		string engineDir;
		string previousEngineDir;
		string previousSupportDir;
		string tempSupportDir;
		string mapTemplateDir;
		ModData modData;

		[OneTimeSetUp]
		public void OneTimeSetUp()
		{
			engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null, "Could not locate repository root containing mods/ra2.");

			previousEngineDir = Platform.SetEngineDirForTests(engineDir);
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-aircraft-support-" + Guid.NewGuid().ToString("N"));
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

			var modSearchPaths = new[] { Path.Combine(engineDir, "mods") };
			var mods = new InstalledMods(modSearchPaths, []);
			Assert.That(mods.ContainsKey("ra2"), Is.True, "Could not discover ra2 mod.");

			modData = new ModData(mods["ra2"], mods);
			Game.ModData = modData;
			OpenRA.Widgets.ChromeMetrics.Initialize(modData);
			modData.MapCache.LoadMaps(modData);
			Game.Sound.Initialize(modData.SoundLoaders, modData.DefaultFileSystem);

			mapTemplateDir = AircraftSim.CreateMapTemplate(modData);
		}

		[OneTimeTearDown]
		public void OneTimeTearDown()
		{
			modData?.Dispose();
			Game.ModData = null;
			Game.Sound?.Dispose();
			Game.Sound = null;
			Platform.SetSupportDirForTests(previousSupportDir);
			Platform.SetEngineDirForTests(previousEngineDir);

			try
			{
				if (!string.IsNullOrEmpty(mapTemplateDir) && Directory.Exists(mapTemplateDir))
					Directory.Delete(mapTemplateDir, true);
				if (!string.IsNullOrEmpty(tempSupportDir) && Directory.Exists(tempSupportDir))
					Directory.Delete(tempSupportDir, true);
			}
			catch
			{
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

		[TestCase(TestName = "Aircraft: Harriers dock on 4 distinct pads across single and dual Airforce Command HQs")]
		public void HarriersDockOnDistinctPadsAcrossMultipleAirfields()
		{
			using var sim = new AircraftSim(modData, mapTemplateDir, factions: ["america", "russia"]);
			var allies = sim.Players[0];
			allies.PlayerActor.Trait<PlayerResources>().GiveCash(50000);

			sim.Spawn("gapowr", allies, sim.Cell(4, 4));
			sim.Spawn("garefn", allies, sim.Cell(4, 10));
			var airfield1 = sim.Spawn("amradr", allies, sim.Cell(8, 8));

			// Build 4 Harriers via ClassicProductionQueue on 1 airfield (test both even/odd pads and real queue).
			var queue = allies.PlayerActor.TraitsImplementing<ClassicProductionQueue>().Single(q => q.Info.Type == "Aircraft");
			var orcaInfo = sim.World.Map.Rules.Actors["orca"];
			Assert.That(queue.CanQueue(orcaInfo, out _, out _), Is.True);

			sim.IssuePlayerOrder(allies, Order.StartProduction(allies.PlayerActor, "orca", 4));
			sim.TickUntil(() => sim.World.Actors.Count(a => !a.IsDead && a.Info.Name == "orca") == 4, 6000);
			sim.Tick(10);

			var firstFour = sim.World.Actors.Where(a => !a.IsDead && a.Info.Name == "orca").ToList();
			Assert.That(firstFour.Count, Is.EqualTo(4), "Should have produced 4 Harriers.");
			Assert.That(queue.CanQueue(orcaInfo, out _, out _), Is.False, "5th Harrier must be capped by 4 pads.");

			var res1 = airfield1.Trait<Reservable>();
			var positions1 = firstFour.Select(h => h.CenterPosition).Distinct().ToList();
			var cells1 = firstFour.Select(h => h.Location).Distinct().ToList();
			var exits1 = firstFour.Select(h => res1.GetReservedExit(h)?.Info.InstanceName).Where(e => e != null).Distinct().ToList();

			Assert.That(positions1.Count, Is.EqualTo(4), "All 4 Harriers must dock on 4 distinct world positions.");
			Assert.That(cells1.Count, Is.EqualTo(4), "All 4 Harriers must occupy 4 distinct pad cells.");
			Assert.That(exits1.Count, Is.EqualTo(4), "All 4 Harriers must reserve 4 distinct exits.");
			Assert.That(firstFour.All(h => sim.World.Map.DistanceAboveTerrain(h.CenterPosition) == WDist.Zero), Is.True,
				"All 4 Harriers must be landed on the airfield.");

			// Build a 2nd airfield and produce 4 more Harriers; airfield1's parked Harriers must NOT be evicted.
			var airfield2 = sim.Spawn("amradr", allies, sim.Cell(8, 16));
			Assert.That(queue.CanQueue(orcaInfo, out _, out _), Is.True, "2nd airfield should unlock 4 more pads.");

			sim.IssuePlayerOrder(allies, Order.StartProduction(allies.PlayerActor, "orca", 4));
			sim.TickUntil(() => sim.World.Actors.Count(a => !a.IsDead && a.Info.Name == "orca") == 8, 6000);
			sim.Tick(10);

			var allEight = sim.World.Actors.Where(a => !a.IsDead && a.Info.Name == "orca").ToList();
			Assert.That(allEight.Count, Is.EqualTo(8));
			Assert.That(allEight.Select(h => h.CenterPosition).Distinct().Count(), Is.EqualTo(8),
				"All 8 Harriers across 2 airfields must sit on 8 distinct pad positions with zero overlap.");
			Assert.That(allEight.All(h => sim.World.Map.DistanceAboveTerrain(h.CenterPosition) == WDist.Zero), Is.True,
				"Building on the 2nd airfield must not evict parked Harriers on the 1st airfield.");
			Assert.That(allEight.Count(h => h.Trait<Aircraft>().ReservedActor == airfield1), Is.EqualTo(4));
			Assert.That(allEight.Count(h => h.Trait<Aircraft>().ReservedActor == airfield2), Is.EqualTo(4));
		}

		[TestCase(TestName = "Aircraft: Harriers attack enemy structures and tanks, return to separate pads, rearm, and re-attack")]
		public void HarriersAttackRearmAndReattack()
		{
			using var sim = new AircraftSim(modData, mapTemplateDir, factions: ["america", "russia"]);
			var allies = sim.Players[0];
			var soviets = sim.Players[1];

			var airfield = sim.Spawn("amradr", allies, sim.Cell(8, 8));
			var prod = airfield.Trait<Production>();
			var orcaInfo = sim.World.Map.Rules.Actors["orca"];

			for (var i = 0; i < 4; i++)
			{
				var inits = new TypeDictionary { new OwnerInit(allies), new FactionInit(allies.Faction.InternalName) };
				Assert.That(prod.Produce(airfield, orcaInfo, "Aircraft", inits, 0), Is.True);
				sim.Tick(2);
			}

			var harriers = sim.World.Actors.Where(a => !a.IsDead && a.Info.Name == "orca").ToList();
			Assert.That(harriers.Count, Is.EqualTo(4));
			Assert.That(harriers.Select(h => h.CenterPosition).Distinct().Count(), Is.EqualTo(4));

			var targetBuilding = sim.Spawn("napowr", soviets, sim.Cell(20, 14));
			var initialBldHp = targetBuilding.Trait<IHealth>().HP;

			// Sortie 1: 4 Harriers x 150 dmg = 600 dmg against 750 HP napowr -> 150 HP remaining.
			foreach (var h in harriers)
				sim.IssuePlayerOrder(allies, new Order("Attack", h, Target.FromActor(targetBuilding), false));

			sim.TickUntil(() => harriers.All(h =>
				h.Trait<AmmoPool>().HasFullAmmo
				&& sim.World.Map.DistanceAboveTerrain(h.CenterPosition) == WDist.Zero
				&& h.CurrentActivity == null)
				&& targetBuilding.Trait<IHealth>().HP < initialBldHp, 450);

			Assert.That(targetBuilding.IsDead, Is.False);
			Assert.That(targetBuilding.Trait<IHealth>().HP, Is.EqualTo(initialBldHp - 600),
				"All 4 Harrier Maverick missiles must connect for 150 damage each.");
			Assert.That(harriers.Select(h => h.CenterPosition).Distinct().Count(), Is.EqualTo(4),
				"All 4 Harriers must land back on 4 distinct pads after returning to base.");

			// Sortie 2: Re-attack finishes off the damaged building and also hits a tank.
			var targetTank = sim.Spawn("htnk", soviets, sim.Cell(18, 12));
			var initialTankHp = targetTank.Trait<IHealth>().HP;
			sim.IssuePlayerOrder(allies, new Order("Attack", harriers[0], Target.FromActor(targetBuilding), false));
			sim.IssuePlayerOrder(allies, new Order("Attack", harriers[1], Target.FromActor(targetTank), false));

			sim.TickUntil(() => targetBuilding.IsDead && targetTank.Trait<IHealth>().HP < initialTankHp, 250);
			Assert.That(targetBuilding.IsDead, Is.True, "Second sortie must destroy remaining 150 HP napowr.");
			Assert.That(targetTank.Trait<IHealth>().HP, Is.EqualTo(initialTankHp - 150),
				"Harrier Maverick missile must hit enemy tank for 150 damage.");
		}

		[TestCase(TestName = "Aircraft: Elite Harrier and Korean Black Eagle (regular & elite) hit reliably at max range")]
		public void EliteHarrierAndBlackEagleAttack()
		{
			using var sim = new AircraftSim(modData, mapTemplateDir, factions: ["korea", "russia"]);
			var korea = sim.Players[0];
			var soviets = sim.Players[1];

			var airfield = sim.Spawn("gaairc", korea, sim.Cell(8, 8));
			var prod = airfield.Trait<Production>();
			var beagInfo = sim.World.Map.Rules.Actors["beag"];
			var orcaInfo = sim.World.Map.Rules.Actors["orca"];

			// Produce 2 Black Eagles + 1 Elite Harrier + 1 Elite Black Eagle on 4 distinct pads.
			for (var i = 0; i < 3; i++)
			{
				var inits = new TypeDictionary { new OwnerInit(korea), new FactionInit(korea.Faction.InternalName) };
				Assert.That(prod.Produce(airfield, beagInfo, "Aircraft", inits, 0), Is.True);
				sim.Tick(2);
			}

			{
				var inits = new TypeDictionary { new OwnerInit(korea), new FactionInit(korea.Faction.InternalName) };
				Assert.That(prod.Produce(airfield, orcaInfo, "Aircraft", inits, 0), Is.True);
				sim.Tick(2);
			}

			var planes = sim.World.Actors.Where(a => !a.IsDead && (a.Info.Name == "beag" || a.Info.Name == "orca")).ToList();
			Assert.That(planes.Count, Is.EqualTo(4));
			Assert.That(planes.Select(p => p.CenterPosition).Distinct().Count(), Is.EqualTo(4),
				"Mixed Black Eagles and Harriers must dock on 4 distinct pads.");

			var regBeag = planes[0];
			var eliteBeag = planes[1];
			var eliteOrca = planes[3];
			eliteBeag.Trait<GainsExperience>().GiveLevels(2, silent: true);
			eliteOrca.Trait<GainsExperience>().GiveLevels(2, silent: true);
			sim.Tick(2);

			var bldForRegBeag = sim.Spawn("napowr", soviets, sim.Cell(18, 10));
			var bldForEliteBeag = sim.Spawn("napowr", soviets, sim.Cell(20, 14));
			var bldForEliteOrca = sim.Spawn("napowr", soviets, sim.Cell(20, 18));

			sim.IssuePlayerOrder(korea, new Order("Attack", regBeag, Target.FromActor(bldForRegBeag), false));
			sim.IssuePlayerOrder(korea, new Order("Attack", eliteBeag, Target.FromActor(bldForEliteBeag), false));
			sim.IssuePlayerOrder(korea, new Order("Attack", eliteOrca, Target.FromActor(bldForEliteOrca), false));

			sim.TickUntil(() => bldForEliteBeag.IsDead && bldForEliteOrca.IsDead && bldForRegBeag.Trait<IHealth>().HP <= 550, 300);

			Assert.That(bldForRegBeag.Trait<IHealth>().HP, Is.EqualTo(550), "Regular Black Eagle Maverick2 must deal 200 damage.");
			Assert.That(bldForEliteBeag.IsDead, Is.True, "Elite Black Eagle (2x400 dmg) must destroy 750 HP power plant.");
			Assert.That(bldForEliteOrca.IsDead, Is.True, "Elite Harrier (4x300 dmg at 9c0 range) must destroy 750 HP power plant.");
		}

		[TestCase(TestName = "Aircraft: Carrier Hornets and Destroyer ASW Ospreys hit targets and return immediately without stalling")]
		public void CarrierHornetsAndDestroyerAswHitAndReturn()
		{
			using var sim = new AircraftSim(modData, mapTemplateDir, factions: ["america", "russia"]);
			var allies = sim.Players[0];
			var soviets = sim.Players[1];

			// Water strip is at MPos X = 26..32. Place carrier & destroyer in water and targets nearby.
			var carrier = sim.Spawn("carrier", allies, sim.Cell(28, 10));
			var dest = sim.Spawn("dest", allies, sim.Cell(28, 20));
			var enemyBuilding = sim.Spawn("napowr", soviets, sim.Cell(21, 10));
			var enemySub = sim.Spawn("sub", soviets, sim.Cell(28, 25));

			var initialBldHp = enemyBuilding.Trait<IHealth>().HP;
			var initialSubHp = enemySub.Trait<IHealth>().HP;

			sim.IssuePlayerOrder(allies, new Order("Attack", carrier, Target.FromActor(enemyBuilding), false));
			sim.IssuePlayerOrder(allies, new Order("Attack", dest, Target.FromActor(enemySub), false));

			sim.TickUntil(() =>
				(enemyBuilding.IsDead || enemyBuilding.Trait<IHealth>().HP < initialBldHp)
				&& (enemySub.IsDead || enemySub.Trait<IHealth>().HP < initialSubHp), 300);

			Assert.That(enemyBuilding.IsDead || enemyBuilding.Trait<IHealth>().HP < initialBldHp, Is.True,
				"Carrier Hornets must hit enemy structures with HornetBomb.");
			Assert.That(enemySub.IsDead || enemySub.Trait<IHealth>().HP < initialSubHp, Is.True,
				"Destroyer ASW Osprey must hit enemy submarine with ASWBomb.");

			// Cancel ship attacks and verify launched aircraft return cleanly inside their parent ships.
			sim.IssuePlayerOrder(allies, new Order("Stop", carrier, false));
			sim.IssuePlayerOrder(allies, new Order("Stop", dest, false));

			var carrierParent = carrier.Trait<CarrierParent>();
			var destParent = dest.Trait<CarrierParent>();
			sim.TickUntil(() => carrierParent.GetChildrenInsideCount() == 3 && destParent.GetChildrenInsideCount() == 1, 250);

			Assert.That(carrierParent.GetChildrenInsideCount(), Is.EqualTo(3), "All 3 Hornets must dock back into Carrier.");
			Assert.That(destParent.GetChildrenInsideCount(), Is.EqualTo(1), "ASW Osprey must dock back into Destroyer immediately.");
		}

		[TestCase(TestName = "Aircraft: Nighthawk, Kirov, Rocketeer, and ground-to-air Patriot SAM all deal damage cleanly")]
		public void NighthawkKirovRocketeerAndPatriotSamCombat()
		{
			using var sim = new AircraftSim(modData, mapTemplateDir, factions: ["america", "russia"]);
			var allies = sim.Players[0];
			var soviets = sim.Players[1];

			// Give Allies power so Patriot SAM is online.
			sim.Spawn("gapowr", allies, sim.Cell(4, 4));
			sim.Spawn("gapowr", allies, sim.Cell(4, 7));

			var nighthawk = sim.Spawn("shad", allies, sim.Cell(10, 8));
			var rocketeer = sim.Spawn("jumpjet", allies, sim.Cell(10, 12));
			var kirov = sim.Spawn("zep", soviets, sim.Cell(14, 16));

			var enemyInfantry = sim.Spawn("e2", soviets, sim.Cell(12, 8));
			var alliedBuilding = sim.Spawn("gapowr", allies, sim.Cell(15, 16));
			var patriot = sim.Spawn("nasam", allies, sim.Cell(10, 16));

			var initialInfHp = enemyInfantry.Trait<IHealth>().HP;
			var initialAlliedBldHp = alliedBuilding.Trait<IHealth>().HP;
			var initialKirovHp = kirov.Trait<IHealth>().HP;

			sim.IssuePlayerOrder(allies, new Order("Attack", nighthawk, Target.FromActor(enemyInfantry), false));
			sim.IssuePlayerOrder(allies, new Order("Attack", rocketeer, Target.FromActor(kirov), false));
			sim.IssuePlayerOrder(soviets, new Order("Attack", kirov, Target.FromActor(alliedBuilding), false));
			sim.IssuePlayerOrder(allies, new Order("Attack", patriot, Target.FromActor(kirov), false));

			sim.TickUntil(() =>
				(enemyInfantry.IsDead || enemyInfantry.Trait<IHealth>().HP < initialInfHp)
				&& (alliedBuilding.IsDead || alliedBuilding.Trait<IHealth>().HP < initialAlliedBldHp)
				&& kirov.Trait<IHealth>().HP < initialKirovHp - 100, 300);

			Assert.That(enemyInfantry.IsDead || enemyInfantry.Trait<IHealth>().HP < initialInfHp, Is.True,
				"Nighthawk BlackHawkCannon must damage ground targets.");
			Assert.That(alliedBuilding.IsDead || alliedBuilding.Trait<IHealth>().HP < initialAlliedBldHp, Is.True,
				"Kirov BlimpBomb must damage ground structures.");
			Assert.That(kirov.Trait<IHealth>().HP, Is.LessThan(initialKirovHp - 100),
				"Rocketeer and ground-launched Patriot SAM (RedEye2) must climb and hit airborne Kirov.");
		}

		sealed class AircraftSim : IDisposable
		{
			const string PlayersYaml = @"
PlayerReference@Neutral:
	Name: Neutral
	OwnsWorld: True
	NonCombatant: True
	Faction: allies
PlayerReference@Multi0:
	Name: Multi0
	Playable: True
	Faction: Random
	Enemies: Multi1
PlayerReference@Multi1:
	Name: Multi1
	Playable: True
	Faction: Random
	Enemies: Multi0
";

			static readonly FieldInfo GameOrderManagerField =
				typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic);

			readonly OrderManager orderManager;
			readonly OrderManager previousOrderManager;
			readonly Dictionary<int, List<Order>> queuedClientOrders = [];
			readonly List<int> extraNonBotClientIds = [];

			public World World { get; }
			public List<Player> Players { get; }

			public static string CreateMapTemplate(ModData modData)
			{
				var tempDir = Path.Combine(Path.GetTempPath(), "nura2-aircraft-map-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(tempDir);

				var terrainInfo = modData.DefaultTerrainInfo["TEMPERATE"];
				var map = new Map(modData, terrainInfo, new Size(34, 34));
				map.SetBounds(new PPos(1, 1), new PPos(32, 32));

				var waterTile = FindTerrainTile(terrainInfo, "Water");
				for (var x = 26; x < 33; x++)
					for (var y = 1; y < 33; y++)
						map.Tiles[new MPos(x, y)] = waterTile;

				var spawn0 = new MPos(8, 8).ToCPos(map);
				var spawn1 = new MPos(22, 16).ToCPos(map);

				map.PlayerDefinitions = MiniYaml.FromString(PlayersYaml, "aircraft-players").ToList();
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
					"gacnst", "nacnst", "gapowr", "napowr", "garefn", "narefn",
					"gaairc", "amradr", "gaweap", "naweap", "gadept", "nadept", "nasam",
					"orca", "beag", "shad", "zep", "hornet", "asw", "jumpjet",
					"htnk", "mtnk", "e1", "e2", "carrier", "dest", "sub"
				};

				headlessActorSet.Remove("amradr");
				headlessActorSet.Remove("beag");

				nodes.Add(new MiniYamlNode("^ExistsInWorld", new MiniYaml("", [new MiniYamlNode("-RenderDebugState", "")])));
				nodes.Add(new MiniYamlNode("^GainsExperience", new MiniYaml("",
				[
					new MiniYamlNode("GainsExperience", new MiniYaml("",
					[
						new MiniYamlNode("-LevelUpImage", "")
					]))
				])));
				nodes.Add(new MiniYamlNode("beag", new MiniYaml("", [new MiniYamlNode("-RenderVoxels", "")])));
				nodes.Add(new MiniYamlNode("amradr", new MiniYaml("",
				[
					new MiniYamlNode("-WithSpriteBody", ""),
					new MiniYamlNode("-QuantizeFacingsFromSequence", ""),
					new MiniYamlNode("-RenderSprites", ""),
					new MiniYamlNode("-SupportPowerChargeBar", ""),
					new MiniYamlNode("BodyOrientation", new MiniYaml("", [new MiniYamlNode("QuantizedFacings", "0")]))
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
									or "Disguise" or "Mirage" or "Explodes" or "FireWarheadsOnDeath"
									or "Refinery" or "DockHost" or "FreeActor"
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

			public AircraftSim(ModData modData, string mapDir, string[] factions)
			{
				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Aircraft test map custom rules failed: {reloaded.InvalidCustomRulesException}");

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
						Color = i == 0 ? Color.Blue : Color.Red,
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

				Players = World.Players.Where(p => p.Playable).ToList();
				foreach (var p in Players)
					p.Shroud.ExploreAll();

				Tick(2);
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

			public void TickUntil(Func<bool> predicate, int maxTicks)
			{
				for (var i = 0; i < maxTicks; i++)
				{
					if (predicate())
						return;

					Tick(1);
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
