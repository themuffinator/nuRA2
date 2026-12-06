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
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.HitShapes;
using OpenRA.Mods.Common.Projectiles;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Support;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2DamageParityTest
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
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-damage-parity-support-" + Guid.NewGuid().ToString("N"));
			previousSupportDir = Platform.SetSupportDirForTests(tempSupportDir);

			Log.AddChannel("perf", null);
			Log.AddChannel("debug", null);
			Log.AddChannel("sound", null);
			Log.AddChannel("graphics", null);
			Log.AddChannel("client", null);

			Game.InitializeSettings(Arguments.Empty);
			Game.Sound = new Sound(new HeadlessPlatform(), new SoundSettings());

			_ = typeof(MobileInfo).Assembly;
			_ = typeof(RA2ExpansionSettings).Assembly;

			var mods = new InstalledMods([Path.Combine(engineDir, "mods")], []);
			Assert.That(mods.ContainsKey("ra2"), Is.True);
			Assert.That(mods.ContainsKey("yr"), Is.True);

			ra2ModData = new ModData(mods["ra2"], mods);
			Game.ModData = ra2ModData;
			ra2ModData.GetOrCreate<DefaultPlayer>();
			OpenRA.Widgets.ChromeMetrics.Initialize(ra2ModData);
			ra2ModData.MapCache.LoadMaps(ra2ModData);
			Game.Sound.Initialize(ra2ModData.SoundLoaders, ra2ModData.DefaultFileSystem);
			ra2Rules = ra2ModData.DefaultRules;
			ra2MapTemplateDir = DamageSim.CreateMapTemplate(ra2ModData, "TEMPERATE");

			yrModData = new ModData(mods["yr"], mods);
			Game.ModData = yrModData;
			yrModData.GetOrCreate<DefaultPlayer>();
			OpenRA.Widgets.ChromeMetrics.Initialize(yrModData);
			yrModData.MapCache.LoadMaps(yrModData);
			Game.Sound.Initialize(yrModData.SoundLoaders, yrModData.DefaultFileSystem);
			yrRules = yrModData.DefaultRules;
			yrMapTemplateDir = DamageSim.CreateMapTemplate(yrModData, "DESERT");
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
			var dir = TestContext.CurrentContext.TestDirectory;
			while (!string.IsNullOrEmpty(dir))
			{
				if (Directory.Exists(Path.Combine(dir, "mods", "ra2")) && Directory.Exists(Path.Combine(dir, "mods", "yr")))
					return dir;

				dir = Path.GetDirectoryName(dir);
			}

			return null;
		}

		[TestCase(TestName = "Damage Parity Rules: Vertical HitShapes, retail linear CellSpread falloff, verses, and per-cell siege warheads")]
		public void Rules_HitShapesFalloffAndPerCellSiegeParity()
		{
			// 1. Buildings, walls, fences, vehicles, ships, aircraft, and infantry all define non-zero vertical HitShape bounds.
			foreach (var actorName in new[] { "gacnst", "gapill", "nawall", "cafncp" })
			{
				var shape = (RectangleShape)ra2Rules.Actors[actorName].TraitInfo<HitShapeInfo>().Type;
				Assert.That(shape.VerticalTopOffset, Is.GreaterThanOrEqualTo(1024), $"{actorName} must cover retail wall/building vertical height.");
				Assert.That(shape.VerticalBottomOffset, Is.LessThan(0), $"{actorName} must tolerate downward slope offsets.");
			}

			foreach (var actorName in new[] { "mtnk", "htnk", "fv", "dest", "dlph", "sqd", "orca", "e1" })
			{
				var shape = (CircleShape)ra2Rules.Actors[actorName].TraitInfo<HitShapeInfo>().Type;
				Assert.That(shape.VerticalTopOffset, Is.GreaterThan(0), $"{actorName} CircleShape must have vertical thickness.");
				Assert.That(shape.VerticalBottomOffset, Is.LessThan(0), $"{actorName} CircleShape must tolerate negative Z offsets.");
			}

			// 2. Retail linear AP / ApocAP / HE / GrandCannonWH / IvanWH / DemoBombWH / FlakWH / SAMWH falloff.
			foreach (var weaponName in new[] { "105mm", "105mme", "120mm", "120mme", "120mmx", "120mmxe" })
			{
				var wh = ra2Rules.Weapons[weaponName].Warheads.OfType<SpreadDamageWarhead>().First();
				Assert.That(wh.Range, Is.EqualTo((WDist[])[WDist.Zero, new WDist(307), new WDist(308)]), $"RA2 {weaponName} CellSpread=0.3");
				Assert.That(wh.Falloff, Is.EqualTo((int[])[100, 50, 0]), $"RA2 {weaponName} PercentAtMax=0.5");
			}

			foreach (var weaponName in new[] { "lashercannon", "lashercannone", "robogun" })
			{
				var wh = yrRules.Weapons[weaponName].Warheads.OfType<SpreadDamageWarhead>().First();
				Assert.That(wh.Range, Is.EqualTo((WDist[])[WDist.Zero, new WDist(307), new WDist(308)]), $"YR {weaponName} CellSpread=0.3");
				Assert.That(wh.Falloff, Is.EqualTo((int[])[100, 50, 0]), $"YR {weaponName} PercentAtMax=0.5");
			}

			// ApocAP keeps Plate=25 in YR even though AP (105mm/120mm) overrides Plate=15.
			Assert.That(yrRules.Weapons["120mmx"].Warheads.OfType<SpreadDamageWarhead>().First().Versus["Plate"], Is.EqualTo(25));

			// Grand Cannon: retail CellSpread=2.0, PercentAtMax=0.2, per-cell foundation damage (not 8-cell exponential blast).
			var gc = ra2Rules.Weapons["grandcannonweapon"].Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(gc.Range, Is.EqualTo((WDist[])[WDist.Zero, WDist.FromCells(2), new WDist(2049)]));
			Assert.That(gc.Falloff, Is.EqualTo((int[])[100, 20, 0]));
			Assert.That(gc.DamagePerOccupiedCell, Is.True);

			// HoverMissile: retail AAHeatSeeker2 (Inaccuracy=0), HE CellSpread=0.5, PercentAtMax=0.5, YR Flak/Plate=100.
			var ra2HoverProj = (MissileInfo)ra2Rules.Weapons["hovermissile"].Projectile;
			Assert.That(ra2HoverProj.Inaccuracy, Is.EqualTo(WDist.Zero));
			var ra2Hover = ra2Rules.Weapons["hovermissile"].Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(ra2Hover.Range, Is.EqualTo((WDist[])[WDist.Zero, new WDist(512), new WDist(513)]));
			Assert.That(ra2Hover.Falloff, Is.EqualTo((int[])[100, 50, 0]));
			var yrHover = yrRules.Weapons["hovermissile"].Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(yrHover.Versus["Flak"], Is.EqualTo(100));
			Assert.That(yrHover.Versus["Plate"], Is.EqualTo(100));
			Assert.That(yrHover.Versus["Medium"], Is.EqualTo(70));

			// Demobomb: RA2 400 / 8c0 / 25% vs YR 300 / 8c0 / 10%.
			var ra2Demo = ra2Rules.Weapons["demobomb"].Warheads.OfType<SpreadDamageWarhead>().First();
			var yrDemo = yrRules.Weapons["demobomb"].Warheads.OfType<SpreadDamageWarhead>().First();
			Assert.That(ra2Demo.Damage, Is.EqualTo(400));
			Assert.That(ra2Demo.Range, Is.EqualTo((WDist[])[WDist.Zero, WDist.FromCells(8), new WDist(8193)]));
			Assert.That(ra2Demo.Falloff, Is.EqualTo((int[])[100, 25, 0]));
			Assert.That(ra2Demo.DamagePerOccupiedCell, Is.True);
			Assert.That(yrDemo.Damage, Is.EqualTo(300));
			Assert.That(yrDemo.Falloff, Is.EqualTo((int[])[100, 10, 0]));

			// Retail CellSpread >= 1.0 building-damaging siege/AoE weapons apply per-cell foundation damage.
			foreach (var weaponName in new[]
			{
				"blimpbomb", "kirovexplode", "v3impact", "v3eliteimpact", "dredimpact", "dredeliteimpact",
				"grandcannonweapon", "155mm", "hornetbombe", "ivanbombexplosion", "terrorbomb",
				"largebarrelexplode", "lightningstorm", "nukepayload", "crnuke", "demobomb"
			})
			{
				var wh = ra2Rules.Weapons[weaponName].Warheads.OfType<SpreadDamageWarhead>().First();
				Assert.That(wh.DamagePerOccupiedCell, Is.True, $"RA2 {weaponName} must apply DamagePerOccupiedCell.");
			}

			foreach (var weaponName in new[] { "cmislimpact", "cmisleliteimpact", "siegechopper160mm", "floatingdisccrash" })
			{
				var wh = yrRules.Weapons[weaponName].Warheads.OfType<SpreadDamageWarhead>().First();
				Assert.That(wh.DamagePerOccupiedCell, Is.True, $"YR {weaponName} must apply DamagePerOccupiedCell.");
			}
		}

		[TestCase(TestName = "Damage Parity Sim: IFV HoverMissile deals full retail damage and tank shells blocked by walls deal full wall damage")]
		public void Sim_IFVMissileAndWallBlockedBulletDealFullRetailDamage()
		{
			using var sim = new DamageSim(ra2ModData, ra2MapTemplateDir);

			// 1. IFV HoverMissile (25 dmg * 40% vs Steel = 10 dmg per missile) must deal exact full 10 dmg, never 2-3 dmg.
			var ifv = sim.Spawn("fv", sim.Allies, sim.Cell(6, 12));
			var pillbox = sim.Spawn("gapill", sim.Soviets, sim.Cell(10, 12));
			pillbox.TraitOrDefault<AutoTarget>()?.SetStance(pillbox, UnitStance.HoldFire);
			ifv.TraitOrDefault<AutoTarget>()?.SetStance(ifv, UnitStance.HoldFire);

			DamageSim.IssueOrder(new Order("Attack", ifv, Target.FromActor(pillbox), false));
			var pillboxHits = new List<int>();
			var prevHp = pillbox.Trait<Health>().HP;
			for (var t = 0; t < 160 && !pillbox.IsDead && pillboxHits.Count < 4; t++)
			{
				sim.Tick(1);
				var hp = pillbox.IsDead ? 0 : pillbox.Trait<Health>().HP;
				if (hp < prevHp)
				{
					pillboxHits.Add(prevHp - hp);
					prevHp = hp;
				}
			}

			Assert.That(pillboxHits.Count, Is.GreaterThanOrEqualTo(2), "IFV must hit enemy Pillbox with HoverMissile volley.");
			foreach (var dmg in pillboxHits)
				Assert.That(dmg, Is.EqualTo(10), $"IFV HoverMissile direct hit on Steel Pillbox must deal exact 10 dmg (got [{string.Join(", ", pillboxHits)}]).");

			ifv.Dispose();
			pillbox.Dispose();

			// 2. Rhino Tank firing 120mm (90 * 60% = 54 vs Concrete wall) across an intervening wall must deal full 54 dmg to the wall, never 0-1 dmg.
			var rhino = sim.Spawn("htnk", sim.Soviets, sim.Cell(6, 18));
			var wall = sim.Spawn("nawall", sim.Allies, sim.Cell(8, 18));
			var behindTarget = sim.Spawn("gapowr", sim.Allies, sim.Cell(10, 18));
			rhino.TraitOrDefault<AutoTarget>()?.SetStance(rhino, UnitStance.HoldFire);

			var wallHpBefore = wall.Trait<Health>().HP;
			DamageSim.IssueOrder(new Order("Attack", rhino, Target.FromActor(behindTarget), false));
			for (var t = 0; t < 80 && wall.Trait<Health>().HP == wallHpBefore; t++)
				sim.Tick(1);

			var wallDmg = wallHpBefore - wall.Trait<Health>().HP;
			Assert.That(wallDmg, Is.EqualTo(54), $"120mm shell blocked by Concrete wall must deal full 54 direct-hit damage to the wall (got {wallDmg}).");
		}

		[TestCase(TestName = "Damage Parity Sim: Gatling stage transitions never double-fire on the same tick or bypass reload cadence")]
		public void Sim_GatlingNeverDoubleFiresOnStageTransition()
		{
			using var sim = new DamageSim(yrModData, yrMapTemplateDir);

			var gatt = sim.Spawn("ytnk", sim.Yuri, sim.Cell(6, 12));
			var target = sim.Spawn("gacnst", sim.Allies, sim.Cell(9, 12));
			var gatling = gatt.Trait<GatlingWeapon>();

			var hitTicks = new List<(int Tick, int Damage, int Stage)>();
			var prevHp = target.Trait<Health>().HP;
			DamageSim.IssueOrder(new Order("Attack", gatt, Target.FromActor(target), false));

			for (var t = 1; t <= 420 && !target.IsDead; t++)
			{
				sim.Tick(1);
				var hp = target.IsDead ? 0 : target.Trait<Health>().HP;
				if (hp < prevHp)
				{
					hitTicks.Add((t, prevHp - hp, gatling.CurrentStage));
					prevHp = hp;
				}
			}

			Assert.That(gatling.CurrentStage, Is.EqualTo(3), "Sustained Gatling Tank fire must ramp all the way through Stage 3.");
			Assert.That(hitTicks.Count, Is.GreaterThanOrEqualTo(20));

			// Every single shot on Concrete (gacnst) must be a single hit: 1 dmg in Stage 1 (3% of 25 -> min 1), 6 dmg in Stage 2/3 (25% of 25 = 6).
			// A same-tick double-fire would appear as 1+6=7 or 6+6=12 on one tick, and a cadence bypass would fire <= 2 ticks after the prior shot.
			for (var i = 0; i < hitTicks.Count; i++)
			{
				Assert.That(hitTicks[i].Damage, Is.LessThanOrEqualTo(6),
					$"Gatling Tank hit #{i} at T={hitTicks[i].Tick} (Stage {hitTicks[i].Stage}) dealt {hitTicks[i].Damage} dmg (>6 indicates same-tick double-fire).");

				if (i > 0)
				{
					var dt = hitTicks[i].Tick - hitTicks[i - 1].Tick;
					Assert.That(dt, Is.GreaterThanOrEqualTo(4),
						$"Gatling Tank fired again after only {dt} ticks at T={hitTicks[i].Tick} (minimum BurstDelay is 4 ticks).");
				}
			}
		}

		[TestCase(TestName = "Damage Parity Sim: Grand Cannon linear 2c0 cutoff, Kirov multi-cell ConYard damage, and deterministic Random faction")]
		public void Sim_GrandCannonCutoffKirovMultiCellAndDeterministicRandomFaction()
		{
			using (var sim = new DamageSim(ra2ModData, ra2MapTemplateDir))
			{
				// 1. Grand Cannon hitting ground 3 cells away from a building must deal 0 damage (strict 2c0 retail cutoff).
				var gc = sim.Spawn("gtgcan", sim.Allies, sim.Cell(4, 10));
				var farBld = sim.Spawn("gapowr", sim.Soviets, sim.Cell(15, 10));
				var farHpBefore = farBld.Trait<Health>().HP;
				var impactCell = sim.Cell(11, 10);
				var gcWeapon = sim.World.Map.Rules.Weapons["grandcannonweapon"];
				gcWeapon.Impact(Target.FromCell(sim.World, impactCell), gc);
				sim.Tick(2);
				Assert.That(farBld.Trait<Health>().HP, Is.EqualTo(farHpBefore),
					"Grand Cannon 2c0 blast must not bleed damage onto structures 3+ cells away.");

				// 2. Kirov BlimpBomb applies retail DamagePerOccupiedCell across a 4x4 ConYard (~500-950 dmg, destroying it in 2 bombs).
				var kirov = sim.Spawn("zep", sim.Soviets, sim.Cell(6, 18));
				var conyard = sim.Spawn("gacnst", sim.Allies, sim.Cell(12, 18));
				var cyHp0 = conyard.Trait<Health>().HP;
				var blimpBomb = sim.World.Map.Rules.Weapons["blimpbomb"];
				var interiorCell = conyard.Location + new CVec(1, 1);
				blimpBomb.Impact(Target.FromPos(sim.World.Map.CenterOfCell(interiorCell)), kirov);
				sim.Tick(1);

				var oneBombDmg = cyHp0 - (conyard.IsDead ? 0 : conyard.Trait<Health>().HP);
				Assert.That(oneBombDmg, Is.GreaterThanOrEqualTo(450),
					$"Kirov BlimpBomb must deal multi-cell retail damage to 4x4 ConYard (got {oneBombDmg}, old single-cell was 125).");

				if (!conyard.IsDead)
				{
					blimpBomb.Impact(Target.FromPos(sim.World.Map.CenterOfCell(interiorCell)), kirov);
					sim.Tick(1);
				}

				Assert.That(conyard.IsDead, Is.True, "Two Kirov bombs must destroy a full-HP 4x4 Construction Yard as in retail RA2.");
			}

			// 3. Player.ResolveFaction selects deterministically in ordinal order regardless of FrozenSet hash randomization.
			var yrFactions = yrRules.Actors[SystemActors.World].TraitInfos<FactionInfo>().ToList();
			var expected = new List<string>();
			var rngA = new MersenneTwister(77777);
			var rngB = new MersenneTwister(77777);
			var sortedMembers = yrFactions.Single(f => f.InternalName == "Random")
				.RandomFactionMembers.OrderBy(f => f, StringComparer.Ordinal).ToArray();
			for (var i = 0; i < 32; i++)
			{
				expected.Add(sortedMembers[rngA.Next(sortedMembers.Length)]);
				var resolved = Player.ResolveFaction("Random", yrFactions, rngB);
				Assert.That(resolved.InternalName, Is.EqualTo(expected[i]),
					$"Player.ResolveFaction must follow deterministic ordinal order at draw {i}.");
			}
		}

		sealed class DamageSim : IDisposable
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
			public Player Allies { get; }
			public Player Soviets { get; }
			public Player Yuri { get; }

			public static string CreateMapTemplate(ModData modData, string tileset)
			{
				var tempDir = Path.Combine(Path.GetTempPath(), "nura2-damage-sim-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(tempDir);

				var terrainInfo = modData.DefaultTerrainInfo[tileset];
				var map = new Map(modData, terrainInfo, new Size(28, 28));
				map.SetBounds(new PPos(1, 1), new PPos(26, 26));

				foreach (var cell in map.AllCells)
					map.Tiles[cell] = new TerrainTile(0, 0);

				var spawn0 = new MPos(6, 6).ToCPos(map);
				var spawn1 = new MPos(20, 6).ToCPos(map);
				var spawn2 = new MPos(14, 22).ToCPos(map);

				map.PlayerDefinitions = MiniYaml.FromString(HeadlessPlayersYaml, "damage-players").ToList();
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
					"gacnst", "gapowr", "gapill", "gtgcan", "nawall", "cafncp",
					"e1", "e2", "init", "engineer",
					"fv", "htnk", "zep", "ytnk"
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
									or "Explodes" or "FireWarheadsOnDeath"
									or "Refinery" or "DockHost" or "FreeActor" or "RallyPoint"
									or "CashTrickler" or "GivesCashOnCapture" or "SpawnSurvivors"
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
					}
				}

				return overridesByWeapon
					.Select(kvp => new MiniYamlNode(kvp.Key, new MiniYaml("", kvp.Value.Values.ToList())))
					.ToList();
			}

			public DamageSim(ModData modData, string mapDir)
			{
				Game.ModData = modData;
				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Headless test map custom rules failed to load: {reloaded.InvalidCustomRulesException}");

				previousOrderManager = (OrderManager)GameOrderManagerField.GetValue(null);
				orderManager = new OrderManager(new EchoConnection());
				GameOrderManagerField.SetValue(null, orderManager);

				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 4242;
				lobbyInfo.GlobalSettings.Map = reloaded.Uid;
				lobbyInfo.GlobalSettings.OptionOrDefault("explored", "True");

				string[] factions = modData.Manifest.Id == "yr"
					? ["america", "russia", "yuri"]
					: ["america", "russia"];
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
				Yuri = World.Players.FirstOrDefault(p => p.InternalName == "Multi2");
			}

			public CPos Cell(int x, int y) => new MPos(x, y).ToCPos(World.Map);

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
			public float SeekPosition => 0;
			public bool Complete => true;
			public void SetPosition(WPos pos) { }
		}
	}
}
