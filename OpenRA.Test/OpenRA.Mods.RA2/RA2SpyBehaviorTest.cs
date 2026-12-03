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
	sealed class RA2SpyBehaviorTest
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
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-spy-support-" + Guid.NewGuid().ToString("N"));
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
			_ = typeof(RA2GameModeInfo).Assembly;

			var modSearchPaths = new[] { Path.Combine(engineDir, "mods") };
			var mods = new InstalledMods(modSearchPaths, []);
			Assert.That(mods.ContainsKey("ra2"), Is.True, "Could not discover ra2 mod.");

			modData = new ModData(mods["ra2"], mods);
			Game.ModData = modData;
			OpenRA.Widgets.ChromeMetrics.Initialize(modData);
			modData.MapCache.LoadMaps(modData);
			Game.Sound.Initialize(modData.SoundLoaders, modData.DefaultFileSystem);

			mapTemplateDir = SpySim.CreateMapTemplate(modData);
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

		[TestCase(TestName = "Spy: Idle enemy units and defenses do not auto-target a disguised Spy")]
		public void DisguisedSpyNotAttackedByIdleEnemyUnits()
		{
			var nonDetectors = new[]
			{
				"e1", "e2", "flakt", "shk", "ivan", "deso", "snipe", "tany", "cleg",
				"mtnk", "htnk", "fv", "htk", "sref", "apoc", "ttnk", "tnkd",
				"gapill", "nalasr", "tesla", "atesla", "gtgcan"
			};

			var attackersThatFired = new List<string>();
			foreach (var unitType in nonDetectors)
			{
				using var sim = new SpySim(modData, mapTemplateDir, factions: ["america", "russia"]);
				var allies = sim.Players[0];
				var soviets = sim.Players[1];

				// Provide ample power so defenses are online
				sim.Spawn("napowr", soviets, sim.Cell(4, 4));
				sim.Spawn("napowr", soviets, sim.Cell(4, 8));
				sim.Spawn("gapowr", soviets, sim.Cell(4, 12));
				sim.Spawn("gapowr", soviets, sim.Cell(4, 16));

				var disguiseTemplate = sim.Spawn("e2", soviets, sim.Cell(6, 20));
				var enemyUnit = sim.Spawn(unitType, soviets, sim.Cell(14, 14));
				var spy = sim.Spawn("spy", allies, sim.Cell(14, 16));
				spy.Trait<Disguise>().DisguiseAs(disguiseTemplate);

				// Test AttackAnything stance (the most aggressive idle stance, also used by AI)
				enemyUnit.TraitOrDefault<AutoTarget>()?.SetStance(enemyUnit, UnitStance.AttackAnything);

				var initialHp = spy.Trait<Health>().HP;
				sim.Tick(60);

				var attacked = spy.IsDead || spy.Trait<Health>().HP < initialHp || !enemyUnit.IsIdle;
				if (attacked)
				{
					var hp = spy.TraitOrDefault<Health>()?.HP;
					var act = enemyUnit.CurrentActivity?.GetType().Name;
					attackersThatFired.Add($"{unitType}(dead={spy.IsDead},hp={hp},idle={enemyUnit.IsIdle},act={act})");
				}
			}

			Assert.That(attackersThatFired, Is.Empty, "Non-detector idle units attacked disguised Spy: " + string.Join(", ", attackersThatFired));
		}

		[TestCase(TestName = "Spy: Attack Dogs and Psychic Sensor detect disguised Spies")]
		public void DetectorsExposeAndAttackDisguisedSpy()
		{
			using (var sim = new SpySim(modData, mapTemplateDir, factions: ["america", "russia"]))
			{
				var allies = sim.Players[0];
				var soviets = sim.Players[1];

				var disguiseTemplate = sim.Spawn("e2", soviets, sim.Cell(6, 20));
				var dog = sim.Spawn("dog", soviets, sim.Cell(14, 14));
				var spy = sim.Spawn("spy", allies, sim.Cell(14, 16));
				spy.Trait<Disguise>().DisguiseAs(disguiseTemplate);

				sim.Tick(80);
				Assert.That(spy.IsDead, Is.True, $"Enemy Attack Dog must detect and kill disguised Spy (dog activity: {dog.CurrentActivity?.GetType().Name})");
			}

			using (var sim = new SpySim(modData, mapTemplateDir, factions: ["america", "russia"]))
			{
				var allies = sim.Players[0];
				var soviets = sim.Players[1];

				sim.Spawn("napowr", soviets, sim.Cell(4, 4));
				sim.Spawn("napsis", soviets, sim.Cell(14, 14));
				var disguiseTemplate = sim.Spawn("e2", soviets, sim.Cell(6, 20));
				var spy = sim.Spawn("spy", allies, sim.Cell(14, 18));
				spy.Trait<Disguise>().DisguiseAs(disguiseTemplate);

				sim.Tick(20);
				Assert.That(spy.Trait<Disguise>().Disguised, Is.False, "Psychic Sensor must strip disguise from enemy Spy");
			}
		}

		[TestCase(TestName = "Spy: Enemy AI bot squads do not target a disguised Spy")]
		public void DisguisedSpyNotTargetedByBotSquads()
		{
			using var sim = new SpySim(modData, mapTemplateDir, factions: ["america", "russia"], bots: [null, "medium"]);
			var allies = sim.Players[0];
			var aiSoviets = sim.Players[1];

			var disguiseTemplate = sim.Spawn("e2", aiSoviets, sim.Cell(6, 20));
			var spy = sim.Spawn("spy", allies, sim.Cell(16, 16));
			spy.Trait<Disguise>().DisguiseAs(disguiseTemplate);

			// Spawn idle AI units near the disguised spy
			var aiUnits = new List<Actor>
			{
				sim.Spawn("e2", aiSoviets, sim.Cell(14, 14)),
				sim.Spawn("e2", aiSoviets, sim.Cell(15, 14)),
				sim.Spawn("htnk", aiSoviets, sim.Cell(16, 14)),
				sim.Spawn("htnk", aiSoviets, sim.Cell(17, 14)),
				sim.Spawn("deso", aiSoviets, sim.Cell(15, 15)),
				sim.Spawn("shk", aiSoviets, sim.Cell(17, 15)),
				sim.Spawn("orca", aiSoviets, sim.Cell(12, 12)),
			};

			// Also verify SquadManagerBotModule.IsPreferredEnemyUnit directly
			var squadManager = aiSoviets.PlayerActor.TraitsImplementing<SquadManagerBotModule>().FirstEnabledTraitOrDefault();
			Assert.That(squadManager, Is.Not.Null);
			Assert.That(squadManager.IsPreferredEnemyUnit(spy), Is.False, "Bot SquadManager must not treat a disguised Spy as a preferred enemy unit");

			sim.Tick(250);
			Assert.That(spy.IsDead, Is.False, "AI bot units must not kill a disguised Spy");
			Assert.That(spy.Trait<Health>().HP, Is.EqualTo(spy.Trait<Health>().MaxHP), "AI bot units must not damage a disguised Spy");
		}

		[TestCase(TestName = "Spy: Disguising after being targeted causes idle enemy units and defenses to disengage")]
		public void EnemyDisengagesWhenSpyDisguises()
		{
			using var sim = new SpySim(modData, mapTemplateDir, factions: ["america", "russia"]);
			var allies = sim.Players[0];
			var soviets = sim.Players[1];

			sim.Spawn("napowr", soviets, sim.Cell(4, 4));
			sim.Spawn("napowr", soviets, sim.Cell(4, 8));

			var disguiseTemplate = sim.Spawn("e2", soviets, sim.Cell(6, 20));
			var tank = sim.Spawn("htnk", soviets, sim.Cell(10, 14));
			var soldier = sim.Spawn("e2", soviets, sim.Cell(11, 16));
			var tesla = sim.Spawn("tesla", soviets, sim.Cell(10, 12));
			var spy = sim.Spawn("spy", allies, sim.Cell(14, 14)); // within range of tank, soldier, and tesla

			tank.Trait<AutoTarget>().SetStance(tank, UnitStance.AttackAnything);
			soldier.Trait<AutoTarget>().SetStance(soldier, UnitStance.AttackAnything);

			// Issue direct non-forced attack orders as if idle units just acquired the undisguised spy
			tank.Trait<AttackBase>().AttackTarget(Target.FromActor(spy), AttackSource.AutoTarget, false, true);
			soldier.Trait<AttackBase>().AttackTarget(Target.FromActor(spy), AttackSource.AutoTarget, false, true);
			tesla.Trait<AttackBase>().AttackTarget(Target.FromActor(spy), AttackSource.AutoTarget, false, false);
			sim.Tick(2);

			// Now disguise spy while under active targeting/charge
			spy.Trait<Disguise>().DisguiseAs(disguiseTemplate);
			var hpWhenDisguised = spy.Trait<Health>().HP;

			sim.Tick(80);
			Assert.That(spy.IsDead, Is.False, "Enemy units and Tesla Coil must not kill Spy after it disguises");
			Assert.That(spy.Trait<Health>().HP, Is.EqualTo(hpWhenDisguised),
				"Enemy units and defenses must disengage once Spy disguises");
		}

		[TestCase(TestName = "Spy: Hover attack cursor does not expose disguised Spy to normal units, but dogs see it")]
		public void AttackOrderTargeterRespectsDisguise()
		{
			using var sim = new SpySim(modData, mapTemplateDir, factions: ["america", "russia"]);
			var allies = sim.Players[0];
			var soviets = sim.Players[1];

			var disguiseTemplate = sim.Spawn("e2", soviets, sim.Cell(6, 20));
			var tank = sim.Spawn("htnk", soviets, sim.Cell(12, 14));
			var dog = sim.Spawn("dog", soviets, sim.Cell(12, 16));
			var spy = sim.Spawn("spy", allies, sim.Cell(14, 14));
			spy.Trait<Disguise>().DisguiseAs(disguiseTemplate);

			var target = Target.FromActor(spy);
			var tankTargeter = ((IIssueOrder)tank.Trait<AttackBase>()).Orders.Single();
			var dogTargeter = ((IIssueOrder)dog.Trait<AttackBase>()).Orders.Single();

			var normalModifiers = TargetModifiers.None;
			string cursor = null;
			Assert.That(tankTargeter.CanTarget(tank, target, ref normalModifiers, ref cursor), Is.False,
				"Normal combat unit must not get an unforced attack cursor over a disguised Spy");

			var forceModifiers = TargetModifiers.ForceAttack;
			cursor = null;
			Assert.That(tankTargeter.CanTarget(tank, target, ref forceModifiers, ref cursor), Is.True,
				"Normal combat unit must still be able to force-attack a disguised Spy with Ctrl");

			var dogModifiers = TargetModifiers.None;
			cursor = null;
			Assert.That(dogTargeter.CanTarget(dog, target, ref dogModifiers, ref cursor), Is.True,
				"Attack Dog with IgnoresDisguise must get an unforced attack cursor over a disguised Spy");
		}

		[TestCase(TestName = "Spy: Enemy vehicles do not crush disguised Spies and idle enemy units yield to them")]
		public void DisguisedSpyNotCrushedByEnemyVehicles()
		{
			using var sim = new SpySim(modData, mapTemplateDir, factions: ["america", "russia"]);
			var allies = sim.Players[0];
			var soviets = sim.Players[1];

			var disguiseTemplate = sim.Spawn("e2", soviets, sim.Cell(6, 20));
			var tank = sim.Spawn("htnk", soviets, sim.Cell(12, 14));
			var spy = sim.Spawn("spy", allies, sim.Cell(14, 14));
			spy.Trait<Disguise>().DisguiseAs(disguiseTemplate);

			var crushClasses = tank.Trait<Mobile>().Info.LocomotorInfo.Crushes;
			Assert.That(spy.Crushables.Any(c => c.CrushableBy(spy, tank, crushClasses)), Is.False,
				"Disguised Spy must not be crushable by vehicles of the player it is disguised as");

			// Command the tank to drive across the spy's cell — it must path around rather than crush
			sim.IssuePlayerOrder(soviets, new Order("Move", tank, Target.FromCell(sim.World, sim.Cell(16, 14)), false));
			sim.Tick(80);
			Assert.That(spy.IsDead, Is.False, "Enemy tank must not crush a disguised Spy");
		}

		[TestCase(TestName = "Spy: Infiltrates busy War Factory promptly even when bib/exit is occupied by enemy tanks")]
		public void SpyInfiltratesBusyWarFactoryWithoutStalling()
		{
			using var sim = new SpySim(modData, mapTemplateDir, factions: ["america", "russia"]);
			var allies = sim.Players[0];
			var soviets = sim.Players[1];

			var wfLoc = sim.Cell(14, 14);
			var wf = sim.Spawn("naweap", soviets, wfLoc);
			var disguiseTemplate = sim.Spawn("e2", soviets, sim.Cell(6, 20));

			// Block the War Factory exit cell (4,1) and rally cell (5,1) with idle enemy tanks
			sim.Spawn("htnk", soviets, wfLoc + new CVec(4, 1));
			sim.Spawn("htnk", soviets, wfLoc + new CVec(5, 1));

			// Approach from the front-right through the congested exit area
			var spy = sim.Spawn("spy", allies, wfLoc + new CVec(6, 1));
			spy.Trait<Disguise>().DisguiseAs(disguiseTemplate);

			sim.IssuePlayerOrder(allies, new Order("Infiltrate", spy, Target.FromActor(wf), false));
			sim.Tick(200);

			Assert.That(spy.Disposed, Is.True, "Disguised Spy must enter busy War Factory cleanly");
			Assert.That(sim.World.Actors.Any(a => a.Owner == allies && a.Info.Name == "warfactory.infiltrated"), Is.True,
				"Infiltrating busy War Factory must grant warfactory.infiltrated prerequisite");

			// Also verify an already-adjacent Spy enters promptly without MoveCooldownHelper stalling (<= 25 ticks)
			var spy2 = sim.Spawn("spy", allies, wfLoc + new CVec(4, 0));
			spy2.Trait<Disguise>().DisguiseAs(disguiseTemplate);
			sim.IssuePlayerOrder(allies, new Order("Infiltrate", spy2, Target.FromActor(wf), false));
			sim.Tick(25);
			Assert.That(spy2.Disposed, Is.True,
				"Adjacent Spy must enter War Factory immediately without MoveCooldownHelper stall");
		}

		[TestCase(TestName = "Spy: Infiltrates Allied and Soviet War Factories cleanly from all approach directions")]
		public void SpyInfiltratesWarFactoriesFromAllDirections()
		{
			var factories = new[] { "gaweap", "naweap" };
			var approachOffsets = new[]
			{
				new CVec(-3, 0),
				new CVec(-3, 1),
				new CVec(-3, 2),
				new CVec(0, -3),
				new CVec(2, -3),
				new CVec(4, -3),
				new CVec(7, 0),
				new CVec(7, 1),
				new CVec(7, 2),
				new CVec(0, 5),
				new CVec(2, 5),
				new CVec(4, 5),

				// Also starting directly on bib and adjacent cells
				new CVec(4, 0),
				new CVec(4, 1),
				new CVec(4, 2),
				new CVec(-1, 1),
				new CVec(2, -1),
				new CVec(2, 3),
			};

			var failures = new List<string>();
			foreach (var wfType in factories)
			{
				foreach (var offset in approachOffsets)
				{
					using var sim = new SpySim(modData, mapTemplateDir, factions: ["america", "russia"]);
					var allies = sim.Players[0];
					var soviets = sim.Players[1];

					var wfLoc = sim.Cell(14, 14);
					var wf = sim.Spawn(wfType, soviets, wfLoc);
					var spyLoc = wfLoc + offset;
					var spy = sim.Spawn("spy", allies, spyLoc);

					sim.IssuePlayerOrder(allies, new Order("Infiltrate", spy, Target.FromActor(wf), false));
					sim.Tick(200);

					var hasProxy = sim.World.Actors.Any(a => a.Owner == allies && a.Info.Name == "warfactory.infiltrated");
					if (!spy.Disposed || !hasProxy)
					{
						var act = spy.CurrentActivity?.GetType().Name;
						failures.Add($"{wfType}@{offset}: disposed={spy.Disposed}, loc={spy.Location}, pos={spy.CenterPosition}, act={act}, proxy={hasProxy}");
					}
				}
			}

			Assert.That(failures, Is.Empty, "Spy failed to infiltrate war factory:\n" + string.Join("\n", failures));
		}

		sealed class SpySim : IDisposable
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
";

			static readonly FieldInfo GameOrderManagerField = typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic);

			readonly OrderManager orderManager;
			readonly OrderManager previousOrderManager;
			readonly List<int> extraNonBotClientIds = [];
			readonly Dictionary<int, List<Order>> queuedClientOrders = [];

			public World World { get; }
			public List<Player> Players { get; }

			public static string CreateMapTemplate(ModData modData)
			{
				var tempDir = Path.Combine(Path.GetTempPath(), "nura2-spy-test-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(tempDir);

				var terrainInfo = modData.DefaultTerrainInfo["TEMPERATE"];
				var map = new Map(modData, terrainInfo, new Size(34, 34));
				map.SetBounds(new PPos(1, 1), new PPos(32, 32));

				var spawn0 = new MPos(8, 8).ToCPos(map);
				var spawn1 = new MPos(24, 24).ToCPos(map);

				map.PlayerDefinitions = MiniYaml.FromString(PlayersYaml, "spy-players").ToList();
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
					"gapowr", "napowr", "gapile", "nahand", "garefn", "narefn", "gaweap", "naweap", "napsis",
					"gapill", "nalasr", "tesla", "atesla", "gtgcan",
					"e1", "e2", "dog", "flakt", "shk", "ivan", "deso", "snipe", "tany", "cleg", "spy",
					"mtnk", "htnk", "fv", "htk", "sref", "apoc", "ttnk", "tnkd", "orca",
					"warfactory.infiltrated", "barracks.infiltrated"
				};

				nodes.Add(new MiniYamlNode("^ExistsInWorld", new MiniYaml("",
				[
					new MiniYamlNode("-RenderDebugState", "")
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
									or "Mirage" or "Explodes"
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
						if (child.Key.StartsWith("Warhead", StringComparison.Ordinal) && child.Value.Value is "CreateEffect" or "LeaveSmudge")
						{
							if (!overridesByWeapon.TryGetValue(weaponNode.Key, out var list))
								overridesByWeapon[weaponNode.Key] = list = [];

							list.Add(new MiniYamlNode(child.Key, new MiniYaml(child.Value.Value,
							[
								new MiniYamlNode("ValidTargets", "HeadlessDisabled")
							])));
						}
					}
				}

				return overridesByWeapon.Select(kv => new MiniYamlNode(kv.Key, new MiniYaml("", kv.Value))).ToList();
			}

			public SpySim(ModData modData, string mapDir, string[] factions = null, string[] bots = null)
			{
				factions ??= ["america", "russia"];
				bots ??= new string[factions.Length];

				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Spy test map custom rules failed: {reloaded.InvalidCustomRulesException}");

				orderManager = new OrderManager(new EchoConnection());
				previousOrderManager = (OrderManager)GameOrderManagerField.GetValue(null);
				GameOrderManagerField.SetValue(null, orderManager);

				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 42;
				lobbyInfo.GlobalSettings.LobbyOptions["startingunits"] = new Session.LobbyOptionState { Value = "none", PreferredValue = "none" };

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
					lobbyInfo.Slots[slotName] = new Session.Slot
					{
						PlayerReference = slotName,
						Closed = false,
						AllowBots = true,
					};

					var clientIndex = i + 2;
					var isBot = bots[i] != null;
					lobbyInfo.Clients.Add(new Session.Client
					{
						Index = clientIndex,
						Name = isBot ? $"Bot {i + 1}" : $"Player {i + 1}",
						IsAdmin = false,
						Slot = slotName,
						Faction = factions[i],
						SpawnPoint = i + 1,
						Bot = bots[i],
						BotControllerClientIndex = isBot ? 1 : 0,
						Color = Color.FromArgb(255, 60 + i * 60, 80, 220 - i * 40)
					});

					if (!isBot)
					{
						extraNonBotClientIds.Add(clientIndex);
						queuedClientOrders[clientIndex] = [];
					}
				}

				World = new World(reloaded, modData, orderManager, WorldType.Regular);
				orderManager.World = World;
				World.LoadComplete(null);
				orderManager.StartGame();

				foreach (var clientId in extraNonBotClientIds)
					orderManager.ReceiveOrders(clientId, (1, new OrderPacket([])));

				foreach (var p in World.Players.Where(p => p.IsBot))
				{
					var bot = p.PlayerActor.TraitsImplementing<IBot>().FirstOrDefault(b => b.Info.Type == p.BotType);
					bot?.Activate(p);
				}

				Players = World.Players.Where(p => p.Playable).ToList();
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
