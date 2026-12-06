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
using OpenRA.Mods.Common.Pathfinder;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.RA2.Expansion;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2AndYRBridgeParityTest
	{
		static readonly FieldInfo GameOrderManagerField =
			typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic);

		static readonly FieldInfo BridgeHutSegmentsField =
			typeof(BridgeHut).GetField("segments", BindingFlags.Instance | BindingFlags.NonPublic);

		string engineDir;
		string previousEngineDir;
		string previousSupportDir;
		string tempSupportDir;
		ModData ra2ModData;
		ModData yrModData;

		[OneTimeSetUp]
		public void OneTimeSetUp()
		{
			engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null);

			previousEngineDir = Platform.SetEngineDirForTests(engineDir);
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-bridge-parity-" + Guid.NewGuid().ToString("N"));
			previousSupportDir = Platform.SetSupportDirForTests(tempSupportDir);

			Log.AddChannel("perf", null);
			Log.AddChannel("debug", null);
			Log.AddChannel("sound", null);
			Log.AddChannel("graphics", null);
			Log.AddChannel("client", null);

			Game.InitializeSettings(Arguments.Empty);
			Game.Sound = new Sound(new HeadlessPlatform(), new SoundSettings());

			_ = typeof(MobileInfo).Assembly;
			_ = typeof(ElevatedBridgeSegmentInfo).Assembly;
			_ = typeof(RA2ExpansionSettings).Assembly;

			var localContentDir = Path.Combine(engineDir, ".home", "Content", "ra2");
			if (Directory.Exists(localContentDir))
				Environment.SetEnvironmentVariable("NURA2_RETAIL_DIR", localContentDir);

			var mods = new InstalledMods([Path.Combine(engineDir, "mods")], []);
			ra2ModData = new ModData(mods["ra2"], mods);
			Game.ModData = ra2ModData;
			ra2ModData.GetOrCreate<DefaultPlayer>();
			OpenRA.Widgets.ChromeMetrics.Initialize(ra2ModData);
			ra2ModData.MapCache.LoadMaps(ra2ModData);

			yrModData = new ModData(mods["yr"], mods);
			Game.ModData = yrModData;
			yrModData.GetOrCreate<DefaultPlayer>();
			OpenRA.Widgets.ChromeMetrics.Initialize(yrModData);
			yrModData.MapCache.LoadMaps(yrModData);
			Game.Sound.Initialize(yrModData.SoundLoaders, yrModData.DefaultFileSystem);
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

		static World LoadHeadlessWorld(ModData modData, Map sourceMap, out OrderManager om, out OrderManager prevOm)
		{
			Game.ModData = modData;

			var mapDir = Path.Combine(Path.GetTempPath(), "nura2-bridge-map-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(mapDir);
			using (var f = new Folder(mapDir))
				sourceMap.Save(f);

			var mapYamlPath = Path.Combine(mapDir, "map.yaml");
			var yaml = MiniYaml.FromFile(mapYamlPath).ToList();
			var rulesNode = yaml.FirstOrDefault(n => n.Key == "Rules");
			if (rulesNode == null)
			{
				rulesNode = new MiniYamlNode("Rules", new MiniYaml(""));
				yaml.Add(rulesNode);
			}

			var worldStrip = new HashSet<string>
			{
				"TerrainRenderer", "VoxelCache", "ModelRenderer", "ResourceRenderer", "ShroudRenderer",
				"TerrainGeometryOverlay", "OrderEffects", "StartGameNotification", "MusicPlaylist",
				"LoadWidgetAtGameStart", "ColorPickerManager", "TimeLimitManager", "ObjectivesPanel",
				"CustomTerrainDebugOverlay", "WarheadDebugOverlay", "PathFinderOverlay",
				"HierarchicalPathFinderOverlay", "MenuPostProcessEffect", "FlashPostProcessEffect",
				"RA2SmudgeLayer", "SmudgeLayer", "WeatherPaletteEffect", "CrateSpawner", "RA2SpawnStartingUnits"
			};

			var worldNode = rulesNode.Value.Nodes.FirstOrDefault(n => n.Key == "World");
			var worldChildren = worldNode != null ? worldNode.Value.Nodes.ToList() : [];
			var seenKeys = new HashSet<string>();
			foreach (var ti in sourceMap.Rules.Actors[SystemActors.World].TraitInfos<TraitInfo>())
			{
				var tn = ti.GetType().Name;
				if (tn.EndsWith("Info", StringComparison.Ordinal))
					tn = tn[..^4];
				var key = string.IsNullOrEmpty(ti.InstanceName) ? tn : $"{tn}@{ti.InstanceName}";
				if (!seenKeys.Add(key))
					continue;

				if (worldStrip.Contains(tn)
					|| tn.Contains("Palette", StringComparison.Ordinal)
					|| tn.Contains("PostProcess", StringComparison.Ordinal))
				{
					if (!worldChildren.Any(n => n.Key == "-" + key))
						worldChildren.Add(new MiniYamlNode("-" + key, ""));
				}
			}

			var newWorldNode = new MiniYamlNode("World", new MiniYaml("", worldChildren));
			var ruleChildren = rulesNode.Value.Nodes.Where(n => n.Key != "World").ToList();
			ruleChildren.Add(newWorldNode);
			ruleChildren.Add(new MiniYamlNode("^ExistsInWorld", new MiniYaml("", [new MiniYamlNode("-RenderDebugState", "")])));

			var playerStrip = new HashSet<string>
			{
				"ProductionIconOverlayManager", "PlayerRadarTerrain", "PlaceBeacon", "ConquestVictoryConditions",
				"ModularBot", "HackyAI", "BaseBuilderBotModule", "UnitBuilderBotModule",
				"HarvesterBotModule", "SquadManagerBotModule", "BuildingRepairBotModule",
				"CaptureManagerBotModule", "GarrisonBotModule", "RA2TacticsBotModule",
				"McvManagerBotModule", "SupportPowerBotModule", "ForfeitBotModule"
			};

			var actorsToStrip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
			{
				"player", "mtnk", "e1", "dest", "asw", "sub", "engineer"
			};

			foreach (var a in sourceMap.ActorDefinitions)
			{
				var type = a.Value?.Value;
				if (!string.IsNullOrEmpty(type) && sourceMap.Rules.Actors.TryGetValue(type.ToLowerInvariant(), out var mapAi)
					&& mapAi.HasTraitInfo<WithTextControlGroupDecorationInfo>())
					actorsToStrip.Add(type);
			}

			foreach (var actorName in actorsToStrip)
			{
				if (!sourceMap.Rules.Actors.TryGetValue(actorName.ToLowerInvariant(), out var ai))
					continue;

				var yamlKey = actorName.Equals("player", StringComparison.OrdinalIgnoreCase) ? "Player" : actorName.ToLowerInvariant();
				var existingNode = ruleChildren.FirstOrDefault(n => n.Key.Equals(yamlKey, StringComparison.OrdinalIgnoreCase));
				var children = existingNode != null ? existingNode.Value.Nodes.ToList() : [];
				var seen = new HashSet<string>();
				foreach (var ti in ai.TraitInfos<TraitInfo>())
				{
					var tn = ti.GetType().Name;
					if (tn.EndsWith("Info", StringComparison.Ordinal))
						tn = tn[..^4];
					var key = string.IsNullOrEmpty(ti.InstanceName) ? tn : $"{tn}@{ti.InstanceName}";
					if (!seen.Add(key))
						continue;

					if (tn == "RenderDebugState")
						continue;

					if (yamlKey == "Player")
					{
						if (playerStrip.Contains(tn) && !children.Any(n => n.Key == "-" + key))
							children.Add(new MiniYamlNode("-" + key, ""));
					}
					else if (tn.StartsWith("With", StringComparison.Ordinal)
						|| tn.StartsWith("Render", StringComparison.Ordinal)
						|| tn is "QuantizeFacingsFromSequence" or "TimedConditionBar"
							or "ProductionBar" or "SupportPowerChargeBar"
							or "FootprintPlaceBuildingPreview" or "ActorPreviewPlaceBuildingPreview"
							or "LeavesTrails" or "TerrainLightSource" or "FrozenUnderFog"
							or "IsometricSelectionDecorations" or "SelectionDecorations"
							or "AmbientSound" or "ShakeOnDeath" or "CashTrickler")
					{
						if (!children.Any(n => n.Key == "-" + key))
							children.Add(new MiniYamlNode("-" + key, ""));
						if (tn == "QuantizeFacingsFromSequence")
							children.Add(new MiniYamlNode("BodyOrientation", new MiniYaml("", [new MiniYamlNode("QuantizedFacings", "0")])));
					}
				}

				if (children.Count > 0)
				{
					if (existingNode != null)
						ruleChildren[ruleChildren.IndexOf(existingNode)] = new MiniYamlNode(yamlKey, new MiniYaml("", children));
					else
						ruleChildren.Add(new MiniYamlNode(yamlKey, new MiniYaml("", children)));
				}
			}

			// Disable CreateEffect warheads in headless worlds (where ScreenMap has no WorldRenderer)
			var weaponsNode = yaml.FirstOrDefault(n => n.Key == "Weapons");
			var weaponChildren = weaponsNode != null ? weaponsNode.Value.Nodes.ToList() : [];
			var headlessDisableEffect = new MiniYaml("CreateEffect",
			[
				new MiniYamlNode("ValidTargets", "HeadlessSkip"),
				new MiniYamlNode("ValidRelationships", "None")
			]);
			weaponChildren.Add(new MiniYamlNode("BridgeExplode", new MiniYaml("",
			[
				new MiniYamlNode("Warhead@1EffGround", headlessDisableEffect),
				new MiniYamlNode("Warhead@2EffWater", headlessDisableEffect)
			])));
			weaponChildren.Add(new MiniYamlNode("UnitExplode", new MiniYaml("", [new MiniYamlNode("Warhead@1Eff", headlessDisableEffect)])));
			weaponChildren.Add(new MiniYamlNode("UnitExplodeSmall", new MiniYaml("", [new MiniYamlNode("Warhead@1Eff", headlessDisableEffect)])));
			weaponChildren.Add(new MiniYamlNode("ShipExplode", new MiniYaml("",
			[
				new MiniYamlNode("Warhead@1Eff", headlessDisableEffect),
				new MiniYamlNode("Warhead@2WaterSplash", headlessDisableEffect)
			])));

			if (weaponsNode != null)
				yaml[yaml.IndexOf(weaponsNode)] = new MiniYamlNode("Weapons", new MiniYaml("", weaponChildren));
			else
				yaml.Add(new MiniYamlNode("Weapons", new MiniYaml("", weaponChildren)));

			yaml[yaml.IndexOf(rulesNode)] = new MiniYamlNode("Rules", new MiniYaml("", ruleChildren));
			yaml.WriteToFile(mapYamlPath);

			var reloaded = new Map(modData, new Folder(mapDir));
			Assert.That(reloaded.InvalidCustomRules, Is.False,
				$"Failed to load map '{sourceMap.Title}': {reloaded.InvalidCustomRulesException}");
			reloaded.Sequences.LoadSprites();

			om = new OrderManager(new EchoConnection());
			prevOm = (OrderManager)GameOrderManagerField.GetValue(null);
			GameOrderManagerField.SetValue(null, om);

			var lobbyInfo = om.LobbyInfo;
			lobbyInfo.GlobalSettings.RandomSeed = 42;
			lobbyInfo.Clients.Add(new Session.Client
			{
				Index = 1,
				Name = "Host",
				IsAdmin = true,
				Slot = null,
				Faction = "Random",
				Color = Color.White
			});

			var playerCount = 0;
			foreach (var kv in reloaded.PlayerDefinitions)
			{
				if (kv.Key.StartsWith("PlayerReference@", StringComparison.Ordinal))
				{
					var name = kv.Value.Nodes.FirstOrDefault(n => n.Key == "Name")?.Value?.Value;
					var playable = kv.Value.Nodes.FirstOrDefault(n => n.Key == "Playable")?.Value?.Value;
					if (playable == "True" && name != null && playerCount < 2)
					{
						lobbyInfo.Slots[name] = new Session.Slot { PlayerReference = name };
						lobbyInfo.Clients.Add(new Session.Client
						{
							Index = playerCount + 2,
							Name = $"P{playerCount + 1}",
							Slot = name,
							Faction = playerCount == 0 ? "america" : "russia",
							Team = playerCount + 1,
							Color = playerCount == 0 ? Color.Blue : Color.Red
						});
						playerCount++;
					}
				}
			}

			var world = new World(reloaded, modData, om, WorldType.Regular);
			om.World = world;
			world.LoadComplete(null);
			world.Tick();
			world.Tick();

			try
			{
				Directory.Delete(mapDir, true);
			}
			catch
			{
			}

			return world;
		}

		[Test]
		public void BridgeRulesAndSequencesParity()
		{
			foreach (var (name, modData) in new[] { ("ra2", ra2ModData), ("yr", yrModData) })
			{
				var worldRules = modData.DefaultRules.Actors[SystemActors.World];
				var flameguy = worldRules.TraitInfos<LocomotorInfo>().FirstOrDefault(l => l.Name == "flameguy");
				Assert.That(flameguy, Is.Not.Null, $"{name}: Locomotor@FLAMEGUY missing");
				Assert.That(flameguy.TerrainSpeeds.ContainsKey("Bridge"), Is.True, $"{name}: Locomotor@FLAMEGUY must be able to cross Bridge terrain");

				var cabhut = modData.DefaultRules.Actors["cabhut"].TraitInfo<BridgeHutInfo>();
				Assert.That(cabhut.RepairPropagationDelay, Is.LessThanOrEqualTo(5), $"{name}: cabhut repair wave should match retail speed");

				foreach (var ramp in new[] { "lobrdg_r_ne", "lobrdg_r_nw", "lobrdg_r_se", "lobrdg_r_sw", "lobrdb_r_ne", "lobrdb_r_nw", "lobrdb_r_se", "lobrdb_r_sw" })
				{
					var ai = modData.DefaultRules.Actors[ramp];
					var bp = ai.TraitInfo<BridgePlaceholderInfo>();
					Assert.That(bp.TerrainType, Is.EqualTo("Bridge"), $"{name}: {ramp} must override ramp terrain to Bridge");
					Assert.That(ai.HasTraitInfo<WithBridgeSpriteBodyInfo>(), Is.True, $"{name}: {ramp} must use WithBridgeSpriteBody for broken-ramp edging");
				}

				foreach (var elev in new[] { "bridge1", "bridge2", "bridgb1", "bridgb2" })
				{
					var ai = modData.DefaultRules.Actors[elev];
					Assert.That(ai.HasTraitInfo<ImmobileInfo>(), Is.False, $"{name}: {elev} must not use Immobile (ground Z)");
					Assert.That(ai.HasTraitInfo<ElevatedBridgeSegmentInfo>(), Is.True, $"{name}: {elev} must use ElevatedBridgeSegment");
				}

				// Verify exact retail broken-end sequence mappings (07/08 for X, 17/16 for Y; 18/17 and 08/09 for low bridges)
				var seqYaml = MiniYaml.Load(modData.DefaultFileSystem, modData.Manifest.Sequences, null)
					.ToDictionary(n => n.Key, n => n.Value);
				foreach (var elevX in new[] { "bridge1", "bridgb1" })
				{
					var nodes = seqYaml[elevX].ToDictionary();
					Assert.That(nodes["adead"].ToDictionary()["Start"].Value, Is.EqualTo("7"), $"{name}: {elevX}.adead must use retail NW broken-end frame 7");
					Assert.That(nodes["bdead"].ToDictionary()["Start"].Value, Is.EqualTo("8"), $"{name}: {elevX}.bdead must use retail SE broken-end frame 8");
				}

				foreach (var elevY in new[] { "bridge2", "bridgb2" })
				{
					var nodes = seqYaml[elevY].ToDictionary();
					Assert.That(nodes["adead"].ToDictionary()["Start"].Value, Is.EqualTo("17"), $"{name}: {elevY}.adead must use retail NE broken-end frame 17");
					Assert.That(nodes["bdead"].ToDictionary()["Start"].Value, Is.EqualTo("16"), $"{name}: {elevY}.bdead must use retail SW broken-end frame 16");
				}

				foreach (var prefix in new[] { "lobrdg", "lobrdb" })
				{
					var aNodes = seqYaml[$"{prefix}_a"].ToDictionary();
					Assert.That(aNodes["adead"].ToDictionary()["TilesetFilenames"].ToDictionary()["TEMPERATE"].Value, Is.EqualTo($"{prefix}18.tem"));
					Assert.That(aNodes["bdead"].ToDictionary()["TilesetFilenames"].ToDictionary()["TEMPERATE"].Value, Is.EqualTo($"{prefix}17.tem"));

					var bNodes = seqYaml[$"{prefix}_b"].ToDictionary();
					Assert.That(bNodes["adead"].ToDictionary()["TilesetFilenames"].ToDictionary()["TEMPERATE"].Value, Is.EqualTo($"{prefix}08.tem"));
					Assert.That(bNodes["bdead"].ToDictionary()["TilesetFilenames"].ToDictionary()["TEMPERATE"].Value, Is.EqualTo($"{prefix}09.tem"));
				}
			}
		}

		[Test]
		public void ElevatedBridgeMovementStoppingZHeightCrushingAndClickingParity()
		{
			var mapPath = Path.Combine(engineDir, "mods", "ra2", "maps", "a-path-beyond-2");
			using var rawMap = new Map(ra2ModData, new Folder(mapPath));
			OrderManager om = null;
			OrderManager prevOm = null;
			World world = null;
			try
			{
				world = LoadHeadlessWorld(ra2ModData, rawMap, out om, out prevOm);
				var playable = world.Players.Where(p => p.Playable && !p.NonCombatant).ToArray();
				var p0 = playable[0];
				var p1 = playable[1];
				var map = world.Map;

				// Elevated bridge on a-path-beyond-2: Orientation Y, Location 166,14, Length 16, Height 6
				var expectedDeckZ = 6 * map.CellHeightStep.Length;
				var appA = new CPos(167, 13);
				var mid0 = new CPos(167, 22, 0);
				var midEb = new CPos(167, 22, CustomMovementLayerType.ElevatedBridge);
				var appB = new CPos(167, 31);

				var picker = world.WorldActor.Trait<IElevatedCellPicker>();
				Assert.That(picker.HasElevatedCells, Is.True);
				Assert.That(picker.LayerIndex, Is.EqualTo(CustomMovementLayerType.ElevatedBridge));
				Assert.That(picker.ContainsCell(mid0), Is.True);
				Assert.That(picker.CenterOfCell(mid0).Z, Is.EqualTo(expectedDeckZ));

				var ebTarget = Target.FromCell(world, midEb);
				Assert.That(ebTarget.TerrainCell, Is.EqualTo(midEb));
				Assert.That(ebTarget.CenterPosition.Z, Is.EqualTo(expectedDeckZ));

				// 1. Tank crosses elevated bridge smoothly without dropping Z
				var tank = world.CreateActor("mtnk", [new LocationInit(appA), new OwnerInit(p0)]);
				world.Tick();
				var mobile = tank.Trait<Mobile>();
				tank.QueueActivity(false, mobile.MoveTo(appB, 0));

				var enteredEb = false;
				var minEbZ = int.MaxValue;
				var maxEbZ = int.MinValue;
				for (var t = 0; t < 400; t++)
				{
					world.Tick();
					if (tank.Location.Layer == CustomMovementLayerType.ElevatedBridge)
					{
						enteredEb = true;
						minEbZ = Math.Min(minEbZ, tank.CenterPosition.Z);
						maxEbZ = Math.Max(maxEbZ, tank.CenterPosition.Z);
					}

					if (tank.Location == appB && tank.IsIdle)
						break;
				}

				Assert.That(enteredEb, Is.True, "Tank must enter ElevatedBridge layer");
				Assert.That(tank.Location, Is.EqualTo(appB), "Tank must reach opposite shore across elevated bridge");
				Assert.That(minEbZ, Is.EqualTo(expectedDeckZ), "Tank Z must never drop below elevated bridge deck while crossing");
				Assert.That(maxEbZ, Is.EqualTo(expectedDeckZ), "Tank Z must stay exact on elevated bridge deck");

				// 2. Clicking / MoveOrderTargeter / ResolveTargetCell / NearestMoveableCell / AttackMove
				var moveTargeter = ((IIssueOrder)mobile).Orders.First();
				var modifiers = TargetModifiers.None;
				string cursorEb = null;
				var canTargetEb = moveTargeter.CanTarget(tank, ebTarget, ref modifiers, ref cursorEb);
				Assert.That(canTargetEb, Is.True);
				Assert.That(cursorEb, Is.EqualTo("move"), "Clicking elevated bridge deck must show move cursor");

				modifiers = TargetModifiers.None;
				string cursorGround = null;
				var canTargetGround = moveTargeter.CanTarget(tank, Target.FromCell(world, mid0), ref modifiers, ref cursorGround);
				Assert.That(canTargetGround, Is.True);
				Assert.That(cursorGround, Is.EqualTo("move"), "Minimap/ground click onto elevated bridge must upgrade to move cursor");

				Assert.That(mobile.ResolveTargetCell(ebTarget), Is.EqualTo(midEb));
				Assert.That(mobile.NearestMoveableCell(midEb), Is.EqualTo(midEb));

				// Naval ship resolves elevated-bridge clicks down to water Layer 0 underneath
				var ship = world.CreateActor("dest", [new LocationInit(new CPos(160, 22)), new OwnerInit(p0)]);
				world.Tick();
				var shipMobile = ship.Trait<Mobile>();
				Assert.That(shipMobile.ResolveTargetCell(ebTarget), Is.EqualTo(mid0), "Naval ship must resolve elevated bridge clicks to water underneath");

				// 3. Ordering tank to move onto midEb and stop preserves deck Z and IsAtGroundLevel
				((IResolveOrder)mobile).ResolveOrder(tank, new Order("Move", tank, ebTarget, false));
				for (var t = 0; t < 300; t++)
				{
					world.Tick();
					if (tank.Location == midEb && tank.IsIdle)
						break;
				}

				Assert.That(tank.Location, Is.EqualTo(midEb), "Tank must stop at clicked elevated bridge cell");
				Assert.That(tank.CenterPosition.Z, Is.EqualTo(expectedDeckZ), "Stopped tank on elevated bridge must remain at deck Z");
				Assert.That(tank.IsAtGroundLevel(), Is.True, "Stopped unit on elevated bridge must count as at ground level for crushing/cargo");

				// 4. AttackMove onto elevated bridge resolves cleanly onto Layer 4
				var attackMove = tank.Trait<AttackMove>();
				var midEb2 = new CPos(167, 20, CustomMovementLayerType.ElevatedBridge);
				attackMove.ResolveOrder(tank, new Order("AttackMove", tank, Target.FromCell(world, midEb2), false));
				for (var t = 0; t < 200; t++)
				{
					world.Tick();
					if (tank.Location == midEb2 && tank.IsIdle)
						break;
				}

				Assert.That(tank.Location, Is.EqualTo(midEb2), "AttackMove must preserve ElevatedBridge layer");
				Assert.That(tank.CenterPosition.Z, Is.EqualTo(expectedDeckZ));

				// 5. Tank crushes enemy infantry on elevated bridge (requires IsAtGroundLevel == true)
				ship.Trait<AutoTarget>().SetStance(ship, UnitStance.HoldFire);
				tank.Trait<AutoTarget>().SetStance(tank, UnitStance.HoldFire);
				var enemyInf = world.CreateActor("e1", [new LocationInit(midEb), new OwnerInit(p1)]);
				enemyInf.Trait<AutoTarget>().SetStance(enemyInf, UnitStance.HoldFire);
				world.Tick();
				Assert.That(enemyInf.IsAtGroundLevel(), Is.True);
				((IResolveOrder)mobile).ResolveOrder(tank, new Order("Move", tank, Target.FromCell(world, midEb), false));
				for (var t = 0; t < 150; t++)
				{
					// Prevent random WarnCrush Nudge from making the test infantry dodge sideways
					if (!enemyInf.IsDead)
						enemyInf.CancelActivity();
					world.Tick();
					if (enemyInf.IsDead)
						break;
				}

				Assert.That(enemyInf.IsDead, Is.True,
					$"Tank must crush enemy infantry standing on an elevated bridge (tank={tank.Location} Z={tank.CenterPosition.Z}, inf={enemyInf.Location} Z={enemyInf.CenterPosition.Z})");
			}
			finally
			{
				world?.Dispose();
				om?.Dispose();
				GameOrderManagerField.SetValue(null, prevOm);
			}
		}

		[Test]
		public void ElevatedBridgeDestructionBrokenEndsNavalUnderPassageAndRepairParity()
		{
			var mapPath = Path.Combine(engineDir, "mods", "ra2", "maps", "a-path-beyond-2");
			using var rawMap = new Map(ra2ModData, new Folder(mapPath));
			OrderManager om = null;
			OrderManager prevOm = null;
			World world = null;
			try
			{
				world = LoadHeadlessWorld(ra2ModData, rawMap, out om, out prevOm);
				var p0 = world.Players.First(p => p.Playable && !p.NonCombatant);
				var map = world.Map;
				var expectedDeckZ = 6 * map.CellHeightStep.Length;

				var mid0 = new CPos(167, 22, 0);
				var midEb = new CPos(167, 22, CustomMovementLayerType.ElevatedBridge);
				var bridgeLayer = world.WorldActor.Trait<BridgeLayer>();
				var picker = world.WorldActor.Trait<IElevatedCellPicker>();

				var segMid = bridgeLayer[mid0];
				var segNorth = bridgeLayer[new CPos(167, 21)];
				var segSouth = bridgeLayer[new CPos(167, 23)];
				Assert.That(segMid, Is.Not.Null);
				Assert.That(segMid.CenterPosition.Z, Is.EqualTo(expectedDeckZ), "ElevatedBridgeSegment CenterPosition.Z must sit at deck height");
				Assert.That(segMid.OccupiesSpace.OccupiedCells().Length, Is.EqualTo(0), "Elevated bridge must not occupy ground/water cells underneath");

				// Naval ship sails cleanly underneath intact elevated bridge
				var ship = world.CreateActor("dest", [new LocationInit(new CPos(160, 22)), new OwnerInit(p0)]);
				world.Tick();
				ship.QueueActivity(false, ship.Trait<Mobile>().MoveTo(new CPos(174, 22), 0));
				var passedUnder = false;
				for (var t = 0; t < 400; t++)
				{
					world.Tick();
					if (ship.Location == mid0)
						passedUnder = true;
					if (ship.Location == new CPos(174, 22) && ship.IsIdle)
						break;
				}

				Assert.That(passedUnder, Is.True, "Destroyer must sail directly underneath intact elevated bridge");
				Assert.That(ship.Location, Is.EqualTo(new CPos(174, 22)));

				// Place tank on bridge deck and ship directly underneath, then blow up center segment
				var tankOnBridge = world.CreateActor("mtnk", [new LocationInit(midEb), new OwnerInit(p0)]);
				var shipUnder = world.CreateActor("dest", [new LocationInit(mid0), new OwnerInit(p0)]);
				world.Tick();

				segMid.Kill(tankOnBridge);
				world.Tick();
				world.Tick();

				Assert.That(tankOnBridge.IsDead, Is.True, "Unit on destroyed elevated bridge segment must die");
				Assert.That(shipUnder.IsDead, Is.False, "Naval ship underneath destroyed elevated bridge must survive");
				Assert.That(picker.ContainsCell(mid0), Is.False, "Destroyed elevated bridge gap must no longer block ground/water clicks");
				Assert.That(bridgeLayer[mid0]?.Info.Name, Is.EqualTo("bridge2_d"), "Dead elevated bridge placeholder must spawn");

				var northSeq = segNorth.Trait<WithBridgeSpriteBody>().DefaultAnimation.CurrentSequence.Name;
				var southSeq = segSouth.Trait<WithBridgeSpriteBody>().DefaultAnimation.CurrentSequence.Name;
				Assert.That(northSeq, Is.AnyOf("adead", "bdead", "abdead"), "Neighbor north of gap must display broken-end sprite");
				Assert.That(southSeq, Is.AnyOf("adead", "bdead", "abdead"), "Neighbor south of gap must display broken-end sprite");

				// Repair via cabhut at (165, 32)
				var hut = world.Actors.First(a => a.Info.Name == "cabhut" && a.Location == new CPos(165, 32));
				Assert.That(hut.Trait<BridgeHut>().BridgeDamageState, Is.EqualTo(DamageState.Dead));

				var eng = world.CreateActor("engineer", [new LocationInit(new CPos(165, 34)), new OwnerInit(p0)]);
				world.Tick();
				eng.Trait<RepairsBridges>().ResolveOrder(eng, new Order("RepairBridge", eng, Target.FromActor(hut), false));

				var repaired = false;
				for (var t = 0; t < 200; t++)
				{
					world.Tick();
					if (picker.ContainsCell(mid0) && bridgeLayer[mid0]?.Info.Name == "bridge2")
					{
						repaired = true;
						break;
					}
				}

				Assert.That(repaired, Is.True, "Engineer entering cabhut must repair elevated bridge promptly");
				world.Tick();
				var restoredNorthSeq = segNorth.Trait<WithBridgeSpriteBody>().DefaultAnimation.CurrentSequence.Name;
				var restoredSouthSeq = segSouth.Trait<WithBridgeSpriteBody>().DefaultAnimation.CurrentSequence.Name;
				Assert.That(restoredNorthSeq, Does.StartWith("idle"), "Neighbor north must revert to intact sprite after repair");
				Assert.That(restoredSouthSeq, Does.StartWith("idle"), "Neighbor south must revert to intact sprite after repair");
			}
			finally
			{
				world?.Dispose();
				om?.Dispose();
				GameOrderManagerField.SetValue(null, prevOm);
			}
		}

		[Test]
		public void LowBridgeMovementDestructionBrokenEndsNavalPassabilityAndRepairParity()
		{
			var mapPath = Path.Combine(engineDir, "mods", "ra2", "maps", "a-path-beyond-2");
			using var rawMap = new Map(ra2ModData, new Folder(mapPath));
			OrderManager om = null;
			OrderManager prevOm = null;
			World world = null;
			try
			{
				world = LoadHeadlessWorld(ra2ModData, rawMap, out om, out prevOm);
				var p0 = world.Players.First(p => p.Playable && !p.NonCombatant);
				var map = world.Map;
				var bridgeLayer = world.WorldActor.Trait<BridgeLayer>();
				var naval = world.WorldActor.TraitsImplementing<Locomotor>().First(l => l.Info.Name == "naval");
				var tracked = world.WorldActor.TraitsImplementing<Locomotor>().First(l => l.Info.Name == "tracked");

				// Low bridge on a-path-beyond-2: lobrdg_r_ne at (131,9), lobrdg_a at (131,10..27), lobrdg_r_sw at (131,28)
				var bridgeTerrainIdx = map.Rules.TerrainInfo.GetTerrainIndex("Bridge");
				Assert.That(map.CustomTerrain[new CPos(132, 9)], Is.EqualTo(bridgeTerrainIdx), "Low bridge NE ramp must override CustomTerrain to Bridge");
				Assert.That(map.CustomTerrain[new CPos(132, 28)], Is.EqualTo(bridgeTerrainIdx), "Low bridge SW ramp must override CustomTerrain to Bridge");

				var midCell = new CPos(132, 19);
				Assert.That(
					tracked.MovementCostForCell(midCell),
					Is.LessThan(PathGraph.MovementCostForUnreachableCell),
					"Tracked units must be able to cross intact low bridge");
				Assert.That(
					naval.MovementCostForCell(midCell),
					Is.EqualTo(PathGraph.MovementCostForUnreachableCell),
					"Naval units must be blocked by intact low bridge");

				// Tank crosses low bridge
				var tank = world.CreateActor("mtnk", [new LocationInit(new CPos(132, 8)), new OwnerInit(p0)]);
				world.Tick();
				tank.QueueActivity(false, tank.Trait<Mobile>().MoveTo(midCell, 0));
				for (var t = 0; t < 350; t++)
				{
					world.Tick();
					if (tank.Location == midCell && tank.IsIdle)
						break;
				}

				Assert.That(tank.Location, Is.EqualTo(midCell), "Tank must cross low bridge ramp and reach middle");

				// Destroy center slice (131, 19) -> tank dies, water opens for naval, neighbors get broken-end sprites
				var segMid = bridgeLayer[new CPos(131, 19)];
				var segNorth = bridgeLayer[new CPos(131, 18)];
				var segSouth = bridgeLayer[new CPos(131, 20)];
				Assert.That(segMid, Is.Not.Null);

				segMid.Kill(tank);
				world.Tick();
				world.Tick();

				Assert.That(tank.IsDead, Is.True, "Tank on destroyed low bridge slice must die");
				Assert.That(
					tracked.MovementCostForCell(midCell),
					Is.EqualTo(PathGraph.MovementCostForUnreachableCell),
					"Destroyed low bridge must block tracked units");
				Assert.That(
					naval.MovementCostForCell(midCell),
					Is.LessThan(PathGraph.MovementCostForUnreachableCell),
					"Destroyed low bridge must open water passage for ships");

				var northSeq = segNorth.Trait<WithBridgeSpriteBody>().DefaultAnimation.CurrentSequence.Name;
				var southSeq = segSouth.Trait<WithBridgeSpriteBody>().DefaultAnimation.CurrentSequence.Name;
				Assert.That(northSeq, Is.EqualTo("bdead"), "Low bridge neighbor north of gap must show SW broken-end sprite (bdead)");
				Assert.That(southSeq, Is.EqualTo("adead"), "Low bridge neighbor south of gap must show NE broken-end sprite (adead)");

				// Destroying the slice adjacent to lobrdg_r_ne (131,10) must switch the NE ramp (131,9) to its broken-ramp sprite
				var neRamp = bridgeLayer[new CPos(131, 9)];
				var sliceNextToRamp = bridgeLayer[new CPos(131, 10)];
				Assert.That(neRamp, Is.Not.Null);
				Assert.That(sliceNextToRamp, Is.Not.Null);
				sliceNextToRamp.Kill(tank);
				world.Tick();
				world.Tick();
				Assert.That(neRamp.Trait<WithBridgeSpriteBody>().DefaultAnimation.CurrentSequence.Name, Is.EqualTo("adead"),
					"Low bridge ramp adjacent to destroyed slice must switch to broken-ramp edging");

				// Repair via cabhut at (135, 29)
				var hut = world.Actors.First(a => a.Info.Name == "cabhut" && a.Location == new CPos(135, 29));
				var eng = world.CreateActor("engineer", [new LocationInit(new CPos(135, 31)), new OwnerInit(p0)]);
				world.Tick();
				eng.Trait<RepairsBridges>().ResolveOrder(eng, new Order("RepairBridge", eng, Target.FromActor(hut), false));

				var repaired = false;
				for (var t = 0; t < 200; t++)
				{
					world.Tick();
					if (tracked.MovementCostForCell(midCell) < PathGraph.MovementCostForUnreachableCell
						&& bridgeLayer[new CPos(131, 19)]?.Info.Name == "lobrdg_a"
						&& bridgeLayer[new CPos(131, 10)]?.Info.Name == "lobrdg_a")
					{
						repaired = true;
						break;
					}
				}

				Assert.That(repaired, Is.True, "Engineer entering cabhut must repair low bridge");
				world.Tick();
				Assert.That(segNorth.Trait<WithBridgeSpriteBody>().DefaultAnimation.CurrentSequence.Name, Does.StartWith("idle"));
				Assert.That(segSouth.Trait<WithBridgeSpriteBody>().DefaultAnimation.CurrentSequence.Name, Does.StartWith("idle"));
				Assert.That(neRamp.Trait<WithBridgeSpriteBody>().DefaultAnimation.CurrentSequence.Name, Is.EqualTo("idle"));
			}
			finally
			{
				world?.Dispose();
				om?.Dispose();
				GameOrderManagerField.SetValue(null, prevOm);
			}
		}

		[Test]
		public void RetailMapsElevatedAndLowBridgeConversionParity()
		{
			var coldWarPreview = yrModData.MapCache.FirstOrDefault(
				m => m.Status == MapStatus.Available && m.Title.Equals("Cold War (Duel)", StringComparison.OrdinalIgnoreCase));
			if (coldWarPreview == null)
				Assert.Ignore("Retail RA2/YR maps not mounted in local .home/Content/ra2.");

			// 1. Cold War (Duel): 100% pre-destroyed central bridge must be reconstructed with both cabhuts linked
			using (var rawMap = coldWarPreview.ToMap())
			{
				OrderManager om = null;
				OrderManager prevOm = null;
				World world = null;
				try
				{
					world = LoadHeadlessWorld(yrModData, rawMap, out om, out prevOm);
					var placeholders = world.WorldActor.Info.TraitInfos<ElevatedBridgePlaceholderInfo>().ToArray();
					Assert.That(placeholders.Length, Is.GreaterThanOrEqualTo(1), "Cold War (Duel) must reconstruct its completely destroyed central elevated bridge");

					foreach (var hut in world.Actors.Where(a => a.Info.Name == "cabhut"))
					{
						var segments = (Dictionary<CPos, IBridgeSegment>)BridgeHutSegmentsField.GetValue(hut.Trait<BridgeHut>());
						Assert.That(segments.Count, Is.GreaterThan(0), $"Cold War (Duel) cabhut at {hut.Location} must be linked to reconstructed bridge segments");
					}

					// Engineer repairs the completely destroyed central bridge (cabhuts at 66,42 and 78,38) and makes it crossable
					var p0 = world.Players.First(p => p.Playable && !p.NonCombatant);
					var hut0 = world.Actors.First(a => a.Info.Name == "cabhut" && a.Trait<BridgeHut>().BridgeDamageState == DamageState.Dead);
					var foot = world.WorldActor.TraitsImplementing<Locomotor>().First(l => l.Info.Name == "foot");
					var engSpawn = Util.AdjacentCells(world, Target.FromActor(hut0))
						.First(c => foot.MovementCostForCell(c) < PathGraph.MovementCostForUnreachableCell);
					var eng = world.CreateActor("engineer", [new LocationInit(engSpawn), new OwnerInit(p0)]);
					world.Tick();
					eng.Trait<RepairsBridges>().ResolveOrder(eng, new Order("RepairBridge", eng, Target.FromActor(hut0), false));

					var picker = world.WorldActor.Trait<IElevatedCellPicker>();
					var mid = new CPos(72, 40);
					var repaired = false;
					for (var t = 0; t < 250; t++)
					{
						world.Tick();
						if (picker.ContainsCell(mid))
						{
							repaired = true;
							break;
						}
					}

					Assert.That(repaired, Is.True,
						$"Reconstructed Cold War (Duel) bridge must become passable when repaired by an engineer (engDead={eng.IsDead}, hutState={hut0.Trait<BridgeHut>().BridgeDamageState}, repairing={hut0.Trait<BridgeHut>().Repairing})");
				}
				finally
				{
					world?.Dispose();
					om?.Dispose();
					GameOrderManagerField.SetValue(null, prevOm);
				}
			}

			// 2. Twin Peaks: both pre-destroyed elevated bridges must merge into 2 full spans (never 4 dangling half-bridges)
			var twinPeaksPreview = yrModData.MapCache.First(
				m => m.Status == MapStatus.Available && m.Title.Equals("Twin Peaks", StringComparison.OrdinalIgnoreCase));
			using (var rawMap = twinPeaksPreview.ToMap())
			{
				OrderManager om = null;
				OrderManager prevOm = null;
				World world = null;
				try
				{
					world = LoadHeadlessWorld(yrModData, rawMap, out om, out prevOm);
					var placeholders = world.WorldActor.Info.TraitInfos<ElevatedBridgePlaceholderInfo>().ToArray();
					Assert.That(placeholders.Length, Is.EqualTo(2), "Twin Peaks must merge pre-destroyed elevated bridges into exactly 2 full spans");

					foreach (var ph in placeholders)
					{
						foreach (var endCell in ph.EndCells())
							Assert.That(world.Map.Height[endCell], Is.EqualTo(ph.Height),
								$"Twin Peaks bridge end {endCell} must meet cliff at deck height {ph.Height}, not canyon floor");
					}

					foreach (var hut in world.Actors.Where(a => a.Info.Name == "cabhut"))
					{
						var segments = (Dictionary<CPos, IBridgeSegment>)BridgeHutSegmentsField.GetValue(hut.Trait<BridgeHut>());
						Assert.That(segments.Count, Is.GreaterThan(0), $"Twin Peaks cabhut at {hut.Location} must be linked");
					}
				}
				finally
				{
					world?.Dispose();
					om?.Dispose();
					GameOrderManagerField.SetValue(null, prevOm);
				}
			}

			// 3. Bay of Pigs: every live & dead elevated bridge segment sits at exact deck Z height (no canyon vertical ripping)
			var bayOfPigsPreview = yrModData.MapCache.First(
				m => m.Status == MapStatus.Available && m.Title.Equals("Bay of Pigs", StringComparison.OrdinalIgnoreCase));
			using (var rawMap = bayOfPigsPreview.ToMap())
			{
				OrderManager om = null;
				OrderManager prevOm = null;
				World world = null;
				try
				{
					world = LoadHeadlessWorld(yrModData, rawMap, out om, out prevOm);
					var elevatedLayer = world.WorldActor.Trait<ElevatedBridgeLayer>();
					foreach (var seg in world.Actors.Where(a => a.TraitOrDefault<ElevatedBridgeSegment>() != null))
					{
						Assert.That(elevatedLayer.TryGetCellCenter(seg.Location, out var deckCenter), Is.True,
							$"Bay of Pigs segment {seg.Info.Name}@{seg.Location} must resolve deck center from ElevatedBridgeLayer");
						Assert.That(seg.CenterPosition.Z, Is.EqualTo(deckCenter.Z),
							$"Bay of Pigs segment {seg.Info.Name}@{seg.Location} CenterPosition.Z must equal deck Z");
					}
				}
				finally
				{
					world?.Dispose();
					om?.Dispose();
					GameOrderManagerField.SetValue(null, prevOm);
				}
			}
		}

		sealed class HeadlessPlatform : IPlatform
		{
			public IPlatformWindow CreateWindow(
				Size size, WindowMode windowMode, float scaleModifier, int vertexBatchSize, int indexBatchSize,
				int videoDisplay, GLProfile profile, string displayController = null)
				=> throw new NotSupportedException();

			public ISoundEngine CreateSound(string device) => new NullSoundEngine();
			public IFont CreateFont(byte[] data) => throw new NotSupportedException();
		}

		sealed class NullSoundEngine : ISoundEngine
		{
			public SoundDevice[] AvailableDevices() => [];
			public ISoundSource AddSoundSourceFromMemory(byte[] data, int channels, int sampleBits, int sampleRate) => null;
			public ISound Play2D(ISoundSource sound, bool loop, bool relative, WPos pos, float volume, bool attenuateVolume) => null;
			public ISound Play2DStream(Stream stream, int channels, int sampleBits, int sampleRate, bool loop, bool relative, WPos pos, float volume) => null;
			public float Volume { get; set; }
			public bool Dummy => true;
			public void PauseSound(ISound sound, bool paused) { }
			public void StopSound(ISound sound) { }
			public void SetAllSoundsPaused(bool paused) { }
			public void StopAllSounds() { }
			public void SetListenerPosition(WPos position) { }
			public void SetSoundVolume(float volume, ISound music, ISound video) { }
			public void SetSoundLooping(bool looping, ISound sound) { }
			public void SetSoundPosition(ISound sound, WPos position) { }
			public void Dispose() { }
		}
	}
}
