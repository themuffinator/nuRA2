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
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.RA2.Traits.Render;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2AndYRGarrisonParityTest
	{
		static readonly FieldInfo GameOrderManagerField =
			typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic);

		string previousEngineDir;
		string previousSupportDir;
		string tempSupportDir;
		string ra2MapDir;
		string yrMapDir;
		ModData ra2ModData;
		ModData yrModData;
		Ruleset ra2Rules;
		Ruleset yrRules;

		static string FindRepoRoot()
		{
			var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (dir != null)
			{
				if (File.Exists(Path.Combine(dir.FullName, "nuRA2.slnx"))
					&& Directory.Exists(Path.Combine(dir.FullName, "mods", "ra2"))
					&& Directory.Exists(Path.Combine(dir.FullName, "mods", "yr")))
					return dir.FullName;

				dir = dir.Parent;
			}

			throw new InvalidOperationException("Unable to locate nuRA2 repository root.");
		}

		[OneTimeSetUp]
		public void OneTimeSetUp()
		{
			var engineDir = FindRepoRoot();
			previousEngineDir = Platform.SetEngineDirForTests(engineDir);
			tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-garrison-parity-" + Guid.NewGuid().ToString("N"));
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
			_ = typeof(GarrisonableInfo).Assembly;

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
			ra2MapDir = CreateFlatTestMap(ra2ModData, "ra2-garrison");
			Game.ModData = yrModData;
			yrMapDir = CreateFlatTestMap(yrModData, "yr-garrison");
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

			foreach (var dir in new[] { ra2MapDir, yrMapDir, tempSupportDir })
			{
				try
				{
					if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
						Directory.Delete(dir, true);
				}
				catch
				{
					// Ignore transient Windows handle cleanup races.
				}
			}
		}

		static string CreateFlatTestMap(ModData modData, string prefix)
		{
			var dir = Path.Combine(Path.GetTempPath(), $"nura2-{prefix}-{Guid.NewGuid():N}");
			Directory.CreateDirectory(dir);

			var terrainInfo = modData.DefaultTerrainInfo["TEMPERATE"];
			var map = new Map(modData, terrainInfo, new Size(40, 40))
			{
				Title = "Garrison Parity Test",
				Author = "nuRA2",
				RequiresMod = modData.Manifest.Id,
				Visibility = MapVisibility.Lobby,
				PlayerDefinitions =
				[
					new MiniYamlNode("PlayerReference@Neutral", new MiniYaml("",
					[
						new MiniYamlNode("Name", "Neutral"),
						new MiniYamlNode("OwnsWorld", "True"),
						new MiniYamlNode("NonCombatant", "True"),
						new MiniYamlNode("Faction", "america")
					])),
					new MiniYamlNode("PlayerReference@Multi0", new MiniYaml("",
					[
						new MiniYamlNode("Name", "Multi0"),
						new MiniYamlNode("Playable", "True"),
						new MiniYamlNode("Faction", "america")
					])),
					new MiniYamlNode("PlayerReference@Multi1", new MiniYaml("",
					[
						new MiniYamlNode("Name", "Multi1"),
						new MiniYamlNode("Playable", "True"),
						new MiniYamlNode("Faction", "russia")
					])),
					new MiniYamlNode("PlayerReference@Multi2", new MiniYaml("",
					[
						new MiniYamlNode("Name", "Multi2"),
						new MiniYamlNode("Playable", "True"),
						new MiniYamlNode("Faction", modData.Manifest.Id == "yr" ? "yuri" : "russia")
					]))
				]
			};

			map.SetBounds(new PPos(1, 1), new PPos(38, 38));
			foreach (var cell in map.AllCells)
				map.Tiles[cell] = new TerrainTile(0, 0);

			map.RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData));
			map.WeaponDefinitions = new MiniYaml("", BuildHeadlessWeapons(modData));

			var spawn0 = new MPos(6, 6).ToCPos(map);
			var spawn1 = new MPos(32, 6).ToCPos(map);
			var spawn2 = new MPos(20, 32).ToCPos(map);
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

			var headlessActors = new HashSet<string>
			{
				"world", "player", "mpspawn",
				"e1", "e2", "init", "yuri", "cleg", "tany", "htnk", "mtnk", "zep", "gawall",
				"cahse07", "cafrmb", "canewy01", "nabnkr", "napowr", "gapowr", "gacnst", "yarefn", "smin", "slav"
			};

			nodes.Add(new MiniYamlNode("^ExistsInWorld", new MiniYaml("", [new MiniYamlNode("-RenderDebugState", "")])));
			nodes.Add(new MiniYamlNode("^GainsExperience", new MiniYaml("",
			[
				new MiniYamlNode("GainsExperience", new MiniYaml("", [new MiniYamlNode("-LevelUpImage", "")]))
			])));

			var rawActors = MiniYaml.Load(modData.DefaultFileSystem, modData.Manifest.Rules, null);
			var yamlKeyByLower = new Dictionary<string, string>(StringComparer.Ordinal);
			foreach (var raw in rawActors)
				yamlKeyByLower[raw.Key.ToLowerInvariant()] = raw.Key;

			foreach (var actorName in headlessActors)
			{
				if (!modData.DefaultRules.Actors.TryGetValue(actorName, out var actorInfo))
					continue;

				var yamlActorKey = yamlKeyByLower.TryGetValue(actorName, out var exact) ? exact : actorName;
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
			var overridesByWeapon = new Dictionary<string, Dictionary<string, MiniYamlNode>>(StringComparer.OrdinalIgnoreCase);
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

		sealed class GarrisonSim : IDisposable
		{
			readonly OrderManager orderManager;
			readonly OrderManager previousOrderManager;
			public World World { get; }
			public Player Neutral { get; }
			public Player Allies { get; }
			public Player Soviets { get; }
			public Player Yuri { get; }

			public GarrisonSim(ModData modData, string mapDir)
			{
				Game.ModData = modData;
				var reloaded = new Map(modData, new Folder(mapDir));
				previousOrderManager = (OrderManager)GameOrderManagerField.GetValue(null);
				orderManager = new OrderManager(new EchoConnection());
				GameOrderManagerField.SetValue(null, orderManager);

				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 42;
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
			}

			public CPos Cell(int x, int y) => new MPos(x, y).ToCPos(World.Map);

			public Actor Spawn(string type, Player owner, CPos cell)
			{
				var actor = World.CreateActor(type,
				[
					new OwnerInit(owner),
					new FactionInit(owner.Faction.InternalName),
					new LocationInit(cell),
					new FacingInit(WAngle.Zero)
				]);
				Tick(1);
				return actor;
			}

			public void GarrisonImmediately(Actor building, params Actor[] units)
			{
				var garrison = building.Trait<Garrisonable>();
				foreach (var u in units)
				{
					Assert.That(garrison.Enter(u), Is.True, $"Expected {u.Info.Name} to enter {building.Info.Name}.");
					World.AddFrameEndTask(w =>
					{
						if (!u.Disposed && u.IsInWorld)
							w.Remove(u);
					});
				}

				Tick(1);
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

		[TestCase(TestName = "Retail Parity Rules (RA2 & YR): Garrison multipliers, Battle Bunker stats, muzzle offsets, and pip visibility")]
		public void Rules_GarrisonRetailParity()
		{
			// Classic RA2: 1.0x damage, 1.0x ROF, weapon range (7c0), no radiation clear, enemy-visible pips
			var ra2House = ra2Rules.Actors["cahse07"];
			var ra2Garr = ra2House.TraitInfo<GarrisonableInfo>();
			var ra2Atk = ra2House.TraitInfo<AttackGarrisonInfo>();
			var ra2Pips = ra2House.TraitInfo<WithGarrisonPipsDecorationInfo>();

			Assert.That(ra2Garr.MaxOccupants, Is.EqualTo(5));
			Assert.That(ra2Garr.RedHealthPercent, Is.EqualTo(25));
			Assert.That(ra2Garr.AutoEvacuateOnCriticalDamage, Is.True);
			Assert.That(ra2Garr.RadiationClearThreshold, Is.EqualTo(0));
			Assert.That(ra2Garr.ClearDamageTypes.IsEmpty, Is.True);
			Assert.That(ra2Garr.ExitSound, Is.Null);
			Assert.That(ra2Atk.DamageMultiplier, Is.EqualTo(100));
			Assert.That(ra2Atk.RofMultiplier, Is.EqualTo(100));
			Assert.That(ra2Atk.OccupyWeaponRange, Is.EqualTo(WDist.Zero));
			Assert.That(ra2Atk.MuzzlePixelOffsets.Length, Is.EqualTo(10));
			Assert.That(ra2Pips.ShowToAllPlayers, Is.True);
			Assert.That(ra2Pips.ValidRelationships.HasRelationship(PlayerRelationship.Enemy), Is.True);

			// Yuri's Revenge civilian building: 1.2x damage, 1.2x ROF, 5c0 + half-footprint range
			var yrHouse = yrRules.Actors["cahse07"];
			var yrAtk = yrHouse.TraitInfo<AttackGarrisonInfo>();
			Assert.That(yrAtk.DamageMultiplier, Is.EqualTo(120));
			Assert.That(yrAtk.RofMultiplier, Is.EqualTo(120));
			Assert.That(yrAtk.OccupyWeaponRange, Is.EqualTo(WDist.FromCells(5)));
			Assert.That(yrAtk.MuzzlePixelOffsets.Length, Is.EqualTo(10));

			// Yuri's Revenge Soviet Battle Bunker (nabnkr): 600 HP, Steel, no non-retail 80% armor buff,
			// no red-HP auto-evacuation, no EVA_StructureAbandoned, 5 retail muzzle slots
			var bunker = yrRules.Actors["nabnkr"];
			var bunkerGarr = bunker.TraitInfo<GarrisonableInfo>();
			var bunkerAtk = bunker.TraitInfo<AttackGarrisonInfo>();
			var bunkerPips = bunker.TraitInfo<WithGarrisonPipsDecorationInfo>();

			Assert.That(bunker.TraitInfo<HealthInfo>().HP, Is.EqualTo(600));
			Assert.That(bunker.TraitInfo<ArmorInfo>().Type, Is.EqualTo("Steel"));
			Assert.That(bunker.TraitInfos<DamageMultiplierInfo>().Any(d => d.Modifier == 80), Is.False,
				"Retail NABNKR does not have a 20% garrisoned damage reduction.");
			Assert.That(bunkerGarr.MaxOccupants, Is.EqualTo(5));
			Assert.That(bunkerGarr.AutoEvacuateOnCriticalDamage, Is.False);
			Assert.That(string.IsNullOrEmpty(bunkerGarr.AbandonedNotification), Is.True);
			Assert.That(bunkerGarr.RadiationClearThreshold, Is.EqualTo(0));
			Assert.That(bunkerGarr.ClearDamageTypes.IsEmpty, Is.True);
			Assert.That(bunkerAtk.DamageMultiplier, Is.EqualTo(120));
			Assert.That(bunkerAtk.RofMultiplier, Is.EqualTo(120));
			Assert.That(bunkerAtk.OccupyWeaponRange, Is.EqualTo(WDist.FromCells(5)));
			Assert.That(bunkerAtk.MuzzlePixelOffsets.ToArray(), Is.EqualTo(new[] { 5, 18, -14, 15, 21, 9, -21, 10, 11, 17 }));

			// Verify WithGarrisonAnimation & damaged-garrison sequence definition on nabnkr
			Assert.That(bunker.TraitInfoOrDefault<WithGarrisonAnimationInfo>(), Is.Not.Null);
			var yrSeqs = MiniYaml.Load(yrModData.DefaultFileSystem, yrModData.Manifest.Sequences, null);
			var nabnkrSeq = yrSeqs.FirstOrDefault(n => n.Key.Equals("nabnkr", StringComparison.OrdinalIgnoreCase));
			Assert.That(nabnkrSeq, Is.Not.Null);
			Assert.That(nabnkrSeq.Value.Nodes.Any(n => n.Key == "garrison"), Is.True);
			Assert.That(nabnkrSeq.Value.Nodes.Any(n => n.Key == "damaged-garrison"), Is.True);

			// Only retail occupiers have Garrisoner
			var ra2Garrisoners = ra2Rules.Actors.Values
				.Where(a => !a.Name.StartsWith('^') && a.HasTraitInfo<GarrisonerInfo>())
				.Select(a => a.Name)
				.Order()
				.ToArray();
			Assert.That(ra2Garrisoners, Is.EqualTo(new[] { "e1", "e2" }));

			var yrGarrisoners = yrRules.Actors.Values
				.Where(a => !a.Name.StartsWith('^') && a.HasTraitInfo<GarrisonerInfo>())
				.Select(a => a.Name)
				.Order()
				.ToArray();
			Assert.That(yrGarrisoners, Is.EqualTo(new[] { "e1", "e2", "init" }));

			// Every retail RA2 garrisonable building has even retail MuzzlePixelOffsets pairs
			foreach (var ai in ra2Rules.Actors.Values.Where(a => !a.Name.StartsWith('^') && a.HasTraitInfo<GarrisonableInfo>()))
			{
				var ag = ai.TraitInfo<AttackGarrisonInfo>();
				Assert.That(ag.MuzzlePixelOffsets.Length, Is.GreaterThanOrEqualTo(2), $"RA2 {ai.Name} missing retail MuzzlePixelOffsets.");
				Assert.That(ag.MuzzlePixelOffsets.Length % 2, Is.EqualTo(0), $"RA2 {ai.Name} MuzzlePixelOffsets must be x,y pairs.");
			}
		}

		[TestCase(TestName = "Simulation (YR): Round-robin cadence, 1.2x damage/ROF, dynamic range, and in-garrison Elite promotion")]
		public void Sim_YR_RoundRobinMultipliersRangeAndExperience()
		{
			using var sim = new GarrisonSim(yrModData, yrMapDir);

			// 1. Dynamic retail range by footprint: 1x1=5c0, 2x2=6c0, 4x4=7c0
			var shed1x1 = sim.Spawn("cafrmb", sim.Neutral, sim.Cell(6, 6));
			var bunker2x2 = sim.Spawn("nabnkr", sim.Soviets, sim.Cell(12, 6));
			var tower4x4 = sim.Spawn("canewy01", sim.Neutral, sim.Cell(20, 6));

			var giShed = sim.Spawn("e1", sim.Allies, sim.Cell(5, 6));
			var giBunker = sim.Spawn("e2", sim.Soviets, sim.Cell(11, 6));
			var giTower = sim.Spawn("e1", sim.Allies, sim.Cell(19, 6));

			sim.GarrisonImmediately(shed1x1, giShed);
			sim.GarrisonImmediately(bunker2x2, giBunker);
			sim.GarrisonImmediately(tower4x4, giTower);

			Assert.That(shed1x1.Trait<AttackGarrison>().GetMaximumRange(), Is.EqualTo(WDist.FromCells(5)));
			Assert.That(bunker2x2.Trait<AttackGarrison>().GetMaximumRange(), Is.EqualTo(WDist.FromCells(6)));
			Assert.That(tower4x4.Trait<AttackGarrison>().GetMaximumRange(), Is.EqualTo(WDist.FromCells(7)));

			// 2. Round-robin firing & exact YR 1.2x damage + 1.2x ROF
			var house = sim.Spawn("cahse07", sim.Neutral, sim.Cell(12, 20));
			var gi1 = sim.Spawn("e1", sim.Allies, sim.Cell(11, 20));
			var gi2 = sim.Spawn("e1", sim.Allies, sim.Cell(11, 21));
			sim.GarrisonImmediately(house, gi1, gi2);

			// Armor Heavy: SSAB = 25%; UCPara = 30 * 1.2 * 0.25 = 9 dmg
			var targetTank = sim.Spawn("htnk", sim.Soviets, sim.Cell(15, 20));
			var initialHp = targetTank.Trait<Health>().HP;

			var attack = house.Trait<AttackGarrison>();
			Assert.That(attack.FiringOccupantIndex, Is.EqualTo(0));
			attack.DoAttack(house, Target.FromActor(targetTank));

			// Exactly ONE occupant fired (not both simultaneously!), advancing round-robin index 0 -> 1
			Assert.That(attack.FiringOccupantIndex, Is.EqualTo(1), "Round-robin must advance to occupant 1 after single shot.");

			// YR ROF: floor(floor(15 / 2) / 1.2) = floor(7 / 1.2) = 5 ticks
			Assert.That(attack.ReloadTicks, Is.EqualTo(5), "2 GIs in YR must share floor(floor(15/2)/1.2) = 5 tick reload.");
			sim.Tick(1);
			Assert.That(initialHp - targetTank.Trait<Health>().HP, Is.EqualTo(9),
				"Single GI shot in YR garrison must deal 30 * 1.2 * 25% = 9 damage against Heavy armor.");

			// Cannot fire again while reloading
			var hpAfterFirstShot = targetTank.Trait<Health>().HP;
			attack.DoAttack(house, Target.FromActor(targetTank));
			sim.Tick(1);
			Assert.That(targetTank.Trait<Health>().HP, Is.EqualTo(hpAfterFirstShot));

			// After remaining 3 ticks (total 5 ticks since shot), occupant 1 fires and wraps FiringOccupantIndex 1 -> 0
			sim.Tick(3);
			Assert.That(attack.ReloadTicks, Is.EqualTo(0));
			attack.DoAttack(house, Target.FromActor(targetTank));
			Assert.That(attack.FiringOccupantIndex, Is.EqualTo(0), "Round-robin must wrap back to occupant 0.");
			sim.Tick(1);
			Assert.That(hpAfterFirstShot - targetTank.Trait<Health>().HP, Is.EqualTo(9));

			// 3. Occupant earns XP and promotes to Elite inside garrison, switching to AlliedOccupyWE (40 * 1.2 * 25% = 12 vs Heavy)
			var xpHouse = sim.Spawn("cahse07", sim.Neutral, sim.Cell(25, 25));
			var soloGi = sim.Spawn("e1", sim.Allies, sim.Cell(24, 25));
			sim.GarrisonImmediately(xpHouse, soloGi);
			var soloAtk = xpHouse.Trait<AttackGarrison>();
			var giXp = soloGi.Trait<GainsExperience>();

			var doomedTank = sim.Spawn("mtnk", sim.Soviets, sim.Cell(28, 25));
			doomedTank.InflictDamage(xpHouse, new Damage(doomedTank.Trait<Health>().HP - 1));
			soloAtk.DoAttack(xpHouse, Target.FromActor(doomedTank));
			sim.Tick(2);
			Assert.That(doomedTank.IsDead, Is.True);
			Assert.That(giXp.Experience, Is.GreaterThan(0), "Firing occupant must receive kill XP while inside garrison.");

			// Promote to Elite while still inside and verify Elite weapon damage (40 * 1.2 * 25% = 12, NOT stacked 110%!)
			giXp.GiveLevels(2, silent: true);
			sim.Tick(15);
			var probeTank = sim.Spawn("htnk", sim.Soviets, sim.Cell(28, 26));
			var probeHp = probeTank.Trait<Health>().HP;
			soloAtk.DoAttack(xpHouse, Target.FromActor(probeTank));
			sim.Tick(1);
			Assert.That(probeHp - probeTank.Trait<Health>().HP, Is.EqualTo(12),
				"Elite GI in YR garrison must switch to AlliedOccupyWE (40 * 1.2 * 25% = 12 vs Heavy without stacking veteran 110%).");
		}

		[TestCase(TestName = "Simulation (YR): Battle Bunker red-HP persistence, damaged-garrison frame, sell evacuation, and destruction evacuation")]
		public void Sim_YR_BattleBunkerAndDestructionParity()
		{
			using var sim = new GarrisonSim(yrModData, yrMapDir);

			// 1. Soviet Battle Bunker (nabnkr) stays garrisoned below 25% HP, blocks new entry at <= 25%, evacuates on sell
			var bunker = sim.Spawn("nabnkr", sim.Soviets, sim.Cell(10, 10));
			var c1 = sim.Spawn("e2", sim.Soviets, sim.Cell(9, 10));
			var c2 = sim.Spawn("e2", sim.Soviets, sim.Cell(9, 11));
			sim.GarrisonImmediately(bunker, c1);
			var bunkerGarr = bunker.Trait<Garrisonable>();

			// Damage to 40% HP (Yellow/Heavy): stays occupied
			bunker.InflictDamage(sim.World.WorldActor, new Damage(360));
			sim.Tick(2);
			Assert.That(bunkerGarr.OccupantCount, Is.EqualTo(1));
			Assert.That(bunker.GetDamageState(), Is.EqualTo(DamageState.Heavy));

			// Damage to 20% HP (Red/Critical): Battle Bunker does NOT auto-evacuate, but blocks new entry
			bunker.InflictDamage(sim.World.WorldActor, new Damage(120));
			sim.Tick(3);
			Assert.That(bunkerGarr.OccupantCount, Is.EqualTo(1), "Battle Bunker must NOT auto-evacuate occupants at red HP.");
			Assert.That(bunkerGarr.CanEnter(c2), Is.False, "Red-HP Battle Bunker must still block new occupants from entering.");

			// Selling a garrisoned Battle Bunker evacuates occupants alive
			bunker.Trait<Sellable>().Sell(bunker);
			sim.Tick(3);
			Assert.That(bunkerGarr.OccupantCount, Is.EqualTo(0));
			Assert.That(c1.IsDead, Is.False, "Occupants must evacuate alive when Soviet Battle Bunker is sold.");
			Assert.That(c1.IsInWorld, Is.True);

			// 2. Civilian building evacuates at EXACT 25% HP (225/900) and reverts to Neutral
			var civExact = sim.Spawn("cahse07", sim.Neutral, sim.Cell(18, 10));
			var giExact = sim.Spawn("e1", sim.Allies, sim.Cell(17, 10));
			sim.GarrisonImmediately(civExact, giExact);
			var civHp = civExact.Trait<Health>();
			var exact25Damage = civHp.MaxHP - civHp.MaxHP * 25 / 100;
			civExact.InflictDamage(sim.World.WorldActor, new Damage(exact25Damage));
			sim.Tick(2);
			Assert.That(civExact.Trait<Garrisonable>().OccupantCount, Is.EqualTo(0),
				"Civilian building at exact 25% HP (ConditionRed) must auto-evacuate.");
			Assert.That(civExact.Owner, Is.EqualTo(sim.Neutral));
			Assert.That(giExact.IsDead, Is.False);
			Assert.That(giExact.IsInWorld, Is.True);

			// 3. Destroying a garrisoned building in one shot EVACUATES occupants alive (retail EmptyOccupants on destruction)
			var civDestroyed = sim.Spawn("cahse07", sim.Neutral, sim.Cell(24, 10));
			var giSurvive = sim.Spawn("e1", sim.Allies, sim.Cell(23, 10));
			sim.GarrisonImmediately(civDestroyed, giSurvive);
			civDestroyed.Kill(sim.World.WorldActor);
			sim.Tick(3);
			Assert.That(civDestroyed.IsDead, Is.True);
			Assert.That(giSurvive.IsDead, Is.False, "Destroying a garrisoned building with free perimeter cells must evacuate occupants alive.");
			Assert.That(giSurvive.IsInWorld, Is.True);
		}

		[TestCase(TestName = "Simulation (YR): Mind-control rejection, temporal freeze/erasure, surrounded kill, radiation immunity, and owner loss")]
		public void Sim_YR_EdgeCasesAndRetailRestrictions()
		{
			using var sim = new GarrisonSim(yrModData, yrMapDir);

			// 1. Mind-controlled infantry CANNOT enter a garrisonable building
			var house = sim.Spawn("cahse07", sim.Neutral, sim.Cell(10, 20));
			var gi = sim.Spawn("e1", sim.Allies, sim.Cell(9, 20));
			var yuri = sim.Spawn("yuri", sim.Yuri, sim.Cell(8, 20));
			gi.Trait<MindControllable>().LinkMaster(gi, yuri);
			sim.Tick(1);
			Assert.That(house.Trait<Garrisonable>().CanTargetForGarrison(gi), Is.False,
				"Mind-controlled infantry must not be allowed to target a building for garrison.");
			Assert.That(house.Trait<Garrisonable>().Enter(gi), Is.False,
				"Mind-controlled infantry must not be allowed to enter a garrisonable building.");

			// 2. Desolator radiation on building cells does NOT kill garrisoned infantry
			var radHouse = sim.Spawn("cahse07", sim.Neutral, sim.Cell(16, 20));
			var giRad = sim.Spawn("e1", sim.Allies, sim.Cell(15, 20));
			sim.GarrisonImmediately(radHouse, giRad);
			var radLayer = sim.World.WorldActor.TraitsImplementing<TintedCellsLayer>()
				.First(l => l.Info.Name == "radioactivity");
			foreach (var kv in radHouse.OccupiesSpace.OccupiedCells())
				radLayer.IncreaseLevel(kv.Cell, 500, 500);
			sim.Tick(10);
			Assert.That(radHouse.Trait<Garrisonable>().OccupantCount, Is.EqualTo(1),
				"Radiation must not clear occupants inside a garrisoned building.");
			Assert.That(giRad.IsDead, Is.False);

			// 3. Temporal freeze blocks entering AND evacuating; completing temporal erasure kills occupants without survivors
			var chrono = sim.Spawn("cleg", sim.Soviets, sim.Cell(18, 20));
			var giExtra = sim.Spawn("e1", sim.Allies, sim.Cell(15, 21));
			var temporal = radHouse.Trait<TemporalErasable>();
			temporal.ApplyTemporalBeam(chrono, 1, 20);
			sim.Tick(1);
			Assert.That(temporal.IsFrozen, Is.True);
			Assert.That(radHouse.Trait<Garrisonable>().CanEnter(giExtra), Is.False,
				"Temporally frozen building must reject new occupants.");
			Assert.That(((IIssueDeployOrder)radHouse.Trait<Garrisonable>()).CanIssueDeployOrder(radHouse, false), Is.False,
				"Temporally frozen building must reject evacuation.");

			// Finish temporal erasure -> occupant disposed without escaping
			temporal.ApplyTemporalBeam(chrono, temporal.MaxWarp + 100, 10);
			sim.Tick(3);
			Assert.That(radHouse.Disposed, Is.True);
			Assert.That(giRad.Disposed || giRad.IsDead, Is.True,
				"Chrono Legionnaire erasing a garrisoned building must erase all occupants with zero survivors.");

			// 4. Completely surrounded building (no passable perimeter cells) kills trapped occupants on evacuate
			var boxedHouse = sim.Spawn("cafrmb", sim.Neutral, sim.Cell(28, 28));
			var giTrapped = sim.Spawn("e1", sim.Allies, sim.Cell(27, 28));
			sim.GarrisonImmediately(boxedHouse, giTrapped);
			foreach (var adj in Util.AdjacentCells(sim.World, Target.FromActor(boxedHouse)))
				sim.Spawn("gawall", sim.Allies, adj);
			sim.Tick(1);
			boxedHouse.Trait<Garrisonable>().Evacuate();
			sim.Tick(2);
			Assert.That(boxedHouse.Trait<Garrisonable>().OccupantCount, Is.EqualTo(0));
			Assert.That(giTrapped.IsDead, Is.True,
				"Retail EmptyOccupants must kill trapped occupants when every perimeter cell is blocked.");

			// 5. Defeated occupying player cleans up civilian garrison and restores Neutral ownership
			var lostHouse = sim.Spawn("cahse07", sim.Neutral, sim.Cell(24, 20));
			var giLost = sim.Spawn("e1", sim.Allies, sim.Cell(23, 20));
			sim.GarrisonImmediately(lostHouse, giLost);
			Assert.That(lostHouse.Owner, Is.EqualTo(sim.Allies));
			sim.Allies.WinState = WinState.Lost;
			sim.Tick(2);
			Assert.That(lostHouse.Trait<Garrisonable>().OccupantCount, Is.EqualTo(0));
			Assert.That(lostHouse.Owner, Is.EqualTo(sim.Neutral),
				"Civilian building occupied by a defeated player must revert to Neutral.");
		}

		[TestCase(TestName = "Simulation (RA2): Classic 1.0x damage, 1.0x round-robin ROF, and 7c0 weapon range")]
		public void Sim_RA2_ClassicRoundRobinAndRange()
		{
			using var sim = new GarrisonSim(ra2ModData, ra2MapDir);

			var house = sim.Spawn("cahse07", sim.Neutral, sim.Cell(12, 16));
			var gi1 = sim.Spawn("e1", sim.Allies, sim.Cell(11, 16));
			var gi2 = sim.Spawn("e1", sim.Allies, sim.Cell(11, 17));
			sim.GarrisonImmediately(house, gi1, gi2);

			var attack = house.Trait<AttackGarrison>();
			Assert.That(attack.GetMaximumRange(), Is.EqualTo(WDist.FromCells(7)),
				"Classic RA2 garrison weapon range must remain 7c0.");

			var targetTank = sim.Spawn("htnk", sim.Soviets, sim.Cell(15, 16));
			var initialHp = targetTank.Trait<Health>().HP;
			attack.DoAttack(house, Target.FromActor(targetTank));

			// Classic RA2: 1.0x damage (30 * 25% = 7 vs Heavy), 1.0x ROF (15 / 2 = 7 ticks), round-robin 0 -> 1
			Assert.That(attack.FiringOccupantIndex, Is.EqualTo(1));
			Assert.That(attack.ReloadTicks, Is.EqualTo(7));
			sim.Tick(1);
			Assert.That(initialHp - targetTank.Trait<Health>().HP, Is.EqualTo(7),
				"Classic RA2 GI garrison shot must deal 30 * 25% = 7 damage vs Heavy (1.0x multiplier).");
		}

		[TestCase(TestName = "Simulation (YR): Garrisoned combat parity (mixed fire, ground force-fire, wall/air filter, Force Shield, Iron Curtain, C4, Sight)")]
		public void Sim_YR_GarrisonedBuildingCombatParity()
		{
			// 1. Rules parity: retail Sight (no 8c0 garrisoned override), ForceShieldable civilian buildings,
			// nabnkr Adjacent=2, and all 3 occupy weapons exclude walls (SSAB/SSABFlame Wall=no) + initfire/water splash
			var ra2House = ra2Rules.Actors["cahse07"];
			var ra2Skyscraper = ra2Rules.Actors["canewy01"];
			Assert.That(ra2House.TraitInfos<RevealsShroudInfo>().Count, Is.EqualTo(1),
				"Retail civilian buildings must not carry a non-retail 8c0 RevealsShroud@garrisoned override.");
			Assert.That(ra2House.TraitInfo<RevealsShroudInfo>().Range, Is.EqualTo(WDist.FromCells(6)));
			Assert.That(ra2Skyscraper.TraitInfo<RevealsShroudInfo>().Range, Is.EqualTo(WDist.FromCells(4)));

			var yrHouse = yrRules.Actors["cahse07"];
			Assert.That(yrHouse.TraitInfos<ExternalConditionInfo>().Any(e => e.Condition == "forceshield"), Is.True,
				"YR garrisonable civilian buildings must be ForceShieldable when friendly.");
			Assert.That(yrRules.Actors["nabnkr"].TraitInfo<RequiresBuildableAreaInfo>().Adjacent, Is.EqualTo(2),
				"Retail NABNKR Adjacent must be 2.");

			foreach (var weaponName in new[] { "alliedoccupyw", "alliedoccupywe", "sovietoccupyw", "sovietoccupywe", "yurioccupyw", "yurioccupywe" })
			{
				var w = yrRules.Weapons[weaponName];
				Assert.That(w.InvalidTargets.Contains("Wall"), Is.True, $"YR '{weaponName}' must exclude Wall (SSAB/SSABFlame Wall=no).");
				Assert.That(w.ValidTargets.Contains("Air"), Is.False, $"YR '{weaponName}' must not target Air.");
				Assert.That(w.ValidTargets.Contains("Water"), Is.True, $"YR '{weaponName}' must allow targeting surfaced naval targets.");
			}

			var yuriOccEff = yrRules.Weapons["yurioccupyw"].Warheads.OfType<CreateEffectWarhead>().ToList();
			Assert.That(yuriOccEff.Any(e => e.Image == "initfire" && e.ValidTargets.Contains("Ground")), Is.True,
				"YuriOccupyW must use retail INITFIRE (initfire) on Ground.");
			Assert.That(yuriOccEff.Any(e => e.Explosions.Contains("small_watersplash") && e.ValidTargets.Contains("Water")), Is.True,
				"YuriOccupyW must use small_watersplash on Water.");

			// 2. Live YR simulation: mixed garrison (GI + Conscript + Initiate), manual attack, force-fire ground, wall/air rejection
			using var sim = new GarrisonSim(yrModData, yrMapDir);
			var house = sim.Spawn("cahse07", sim.Neutral, sim.Cell(14, 16));
			var gi = sim.Spawn("e1", sim.Allies, sim.Cell(13, 16));
			var conscript = sim.Spawn("e2", sim.Allies, sim.Cell(13, 17));
			var initiate = sim.Spawn("init", sim.Allies, sim.Cell(13, 18));
			sim.GarrisonImmediately(house, gi, conscript, initiate);

			var attack = house.Trait<AttackGarrison>();
			house.Trait<AutoTarget>().SetStance(house, UnitStance.HoldFire);
			var tank = sim.Spawn("htnk", sim.Soviets, sim.Cell(16, 16));
			var tankHealth = tank.Trait<Health>();

			// Mixed garrison round-robin:
			// Shot 0 = GI (30 * 1.2 * 25% = 9 vs Heavy, ROF = floor(floor(15/3) / 1.2) = 4)
			var hp0 = tankHealth.HP;
			attack.DoAttack(house, Target.FromActor(tank));
			Assert.That(attack.FiringOccupantIndex, Is.EqualTo(1));
			Assert.That(attack.ReloadTicks, Is.EqualTo(4));
			sim.Tick(4);
			Assert.That(hp0 - tankHealth.HP, Is.EqualTo(9), "Mixed garrison slot 0 (GI) must deal 9 dmg vs Heavy.");

			// Shot 1 = Conscript (20 * 1.2 * 25% = 6 vs Heavy, ROF = floor(floor(20/3) / 1.2) = 5)
			var hp1 = tankHealth.HP;
			attack.DoAttack(house, Target.FromActor(tank));
			Assert.That(attack.FiringOccupantIndex, Is.EqualTo(2));
			Assert.That(attack.ReloadTicks, Is.EqualTo(5));
			sim.Tick(5);
			Assert.That(hp1 - tankHealth.HP, Is.EqualTo(6), "Mixed garrison slot 1 (Conscript) must deal 6 dmg vs Heavy.");

			// Shot 2 = Initiate (63 * 1.2 * 25% = 18 vs Heavy, ROF = floor(floor(15/3) / 1.2) = 4)
			var hp2 = tankHealth.HP;
			attack.DoAttack(house, Target.FromActor(tank));
			Assert.That(attack.FiringOccupantIndex, Is.EqualTo(0));
			Assert.That(attack.ReloadTicks, Is.EqualTo(4));
			sim.Tick(4);
			Assert.That(hp2 - tankHealth.HP, Is.EqualTo(18), "Mixed garrison slot 2 (Initiate) must deal 18 dmg vs Heavy.");

			// 3. Target filtering: walls and airborne units must be rejected even with mixed GI/Conscript/Initiate garrison
			var wall = sim.Spawn("gawall", sim.Soviets, sim.Cell(16, 15));
			var kirov = sim.Spawn("zep", sim.Soviets, sim.Cell(16, 17));
			kirov.Trait<IPositionable>().SetCenterPosition(kirov, kirov.CenterPosition + new WVec(0, 0, 2048));
			sim.Tick(2);
			Assert.That(kirov.GetEnabledTargetTypes().Contains("Air"), Is.True,
				"Kirov at cruise altitude must have Air target type.");
			Assert.That(attack.HasAnyValidWeapons(Target.FromActor(wall)), Is.False,
				"Garrisoned building (even with Yuri Initiates) must not attack Walls.");
			Assert.That(attack.HasAnyValidWeapons(Target.FromActor(kirov)), Is.False,
				"Garrisoned building must not attack Air units.");

			// 4. Force-fire on empty ground cell works and cycles FiringOccupantIndex
			var groundCell = sim.Cell(15, 18);
			var slotBeforeGround = attack.FiringOccupantIndex;
			var groundTarget = Target.FromCell(sim.World, groundCell);
			Assert.That(attack.HasAnyValidWeapons(groundTarget), Is.True,
				"Garrisoned building must allow force-firing on Ground cells.");
			attack.DoAttack(house, groundTarget);
			Assert.That(attack.FiringOccupantIndex, Is.EqualTo((slotBeforeGround + 1) % 3),
				"Force-firing on Ground must fire and advance FiringOccupantIndex.");
			sim.Tick(5);

			// 5. Force Shield and Iron Curtain protect a friendly garrisoned civilian building without harming occupants
			var fsExt = house.TraitsImplementing<ExternalCondition>().First(e => e.Info.Condition == "forceshield");
			fsExt.GrantCondition(house, house, 30);
			var houseHpBeforeFs = house.Trait<Health>().HP;
			house.InflictDamage(tank, new Damage(200));
			Assert.That(house.Trait<Health>().HP, Is.EqualTo(houseHpBeforeFs),
				"Force Shield must protect a friendly garrisoned civilian building from damage.");
			sim.Tick(31);

			var icExt = house.TraitsImplementing<ExternalCondition>().First(e => e.Info.Condition == "invulnerability");
			icExt.GrantCondition(house, house, 30);
			var houseHpBeforeIc = house.Trait<Health>().HP;
			house.InflictDamage(tank, new Damage(200));
			Assert.That(house.Trait<Health>().HP, Is.EqualTo(houseHpBeforeIc),
				"Iron Curtain must protect a garrisoned civilian building from damage.");
			Assert.That(house.Trait<Garrisonable>().OccupantCount, Is.EqualTo(3),
				"Iron Curtain on a garrisoned building must not kill occupants inside.");
			sim.Tick(31);

			// 6. C4 destruction of a garrisoned building evacuates surviving occupants alive (KillOccupants never called by C4)
			var c4Bunker = sim.Spawn("nabnkr", sim.Soviets, sim.Cell(24, 16));
			var con1 = sim.Spawn("e2", sim.Soviets, sim.Cell(23, 16));
			var con2 = sim.Spawn("e2", sim.Soviets, sim.Cell(23, 17));
			sim.GarrisonImmediately(c4Bunker, con1, con2);
			var tanya = sim.Spawn("tany", sim.Allies, sim.Cell(26, 16));
			c4Bunker.Kill(tanya, new BitSet<DamageType>("C4Death"));
			sim.Tick(3);
			Assert.That(c4Bunker.IsDead, Is.True);
			Assert.That(con1.IsDead || con2.IsDead, Is.False,
				"C4 blowing up an occupied Battle Bunker must evacuate occupants alive.");
			Assert.That(con1.IsInWorld && con2.IsInWorld, Is.True);
		}

		[TestCase(TestName = "Rules (RA2 & YR): All garrisonable buildings and Battle Bunkers auto-target structures and occupy weapons target buildings/yarefn")]
		public void Rules_GarrisonedBuildingsTargetStructuresAndDeployedSlaveMiner()
		{
			foreach (var (label, rules) in new[] { ("RA2", ra2ModData.DefaultRules), ("YR", yrModData.DefaultRules) })
			{
				var structureTargetType = new BitSet<TargetableType>("Structure");
				var checkedBuildings = 0;

				foreach (var kv in rules.Actors)
				{
					var info = kv.Value;
					if (kv.Key.StartsWith('^') || !info.HasTraitInfo<AttackGarrisonInfo>())
						continue;

					checkedBuildings++;
					Assert.That(info.HasTraitInfo<AutoTargetInfo>(), Is.True,
						$"{label} garrisonable building '{kv.Key}' must have AutoTarget.");
					var targetsStructures = info.TraitInfos<AutoTargetPriorityInfo>()
						.Any(p => p.ValidTargets.Overlaps(structureTargetType) && !p.InvalidTargets.Overlaps(structureTargetType));
					Assert.That(targetsStructures, Is.True,
						$"{label} garrisonable building '{kv.Key}' must have an AutoTargetPriority covering Structure.");
				}

				Assert.That(checkedBuildings, Is.GreaterThan(50), $"{label} should have >50 garrisonable buildings.");
			}

			var yrRules = yrModData.DefaultRules;
			var yarefnTargetTypes = yrRules.Actors["yarefn"].TraitInfos<TargetableInfo>()
				.First(t => t.RequiresCondition == null).TargetTypes;
			var napowrTargetTypes = yrRules.Actors["napowr"].TraitInfos<TargetableInfo>()
				.First(t => t.RequiresCondition == null).TargetTypes;
			Assert.That(yarefnTargetTypes.Contains("Ground") && yarefnTargetTypes.Contains("Structure"), Is.True,
				"Deployed Slave Miner (yarefn) must expose Ground and Structure target types.");

			foreach (var weaponName in new[] { "AlliedOccupyW", "AlliedOccupyWE", "SovietOccupyW", "SovietOccupyWE", "YuriOccupyW", "YuriOccupyWE" })
			{
				var w = yrRules.Weapons[weaponName.ToLowerInvariant()];
				Assert.That(w.IsValidTarget(napowrTargetTypes), Is.True, $"{weaponName} must be valid against regular buildings (napowr).");
				Assert.That(w.IsValidTarget(yarefnTargetTypes), Is.True, $"{weaponName} must be valid against deployed Slave Miners (yarefn).");
			}
		}

		[TestCase(TestName = "Simulation (RA2 & YR): Garrisoned buildings & Battle Bunkers attack buildings and deployed Slave Miners")]
		public void Sim_GarrisonAttacksBuildingsAndDeployedSlaveMiner()
		{
			// 0. Classic RA2: Garrisoned civilian building vs enemy Power Plant (napowr) and enemy garrisoned building
			using (var ra2Sim = new GarrisonSim(ra2ModData, ra2MapDir))
			{
				var ra2House = ra2Sim.Spawn("cahse07", ra2Sim.Neutral, ra2Sim.Cell(14, 16));
				var ra2Gi = ra2Sim.Spawn("e1", ra2Sim.Allies, ra2Sim.Cell(13, 16));
				ra2Sim.GarrisonImmediately(ra2House, ra2Gi);

				var ra2PowerPlant = ra2Sim.Spawn("napowr", ra2Sim.Soviets, ra2Sim.Cell(16, 16));
				ra2Sim.Tick(1);
				AssertCanIssueManualAttack(ra2House, ra2PowerPlant, "attack",
					"Classic RA2 garrisoned building must allow manual Attack order on enemy Power Plant.");

				var ra2PpHpBefore = ra2PowerPlant.Trait<Health>().HP;
				ra2Sim.Tick(25);
				Assert.That(ra2PowerPlant.Trait<Health>().HP, Is.LessThan(ra2PpHpBefore),
					"Classic RA2 garrisoned building must auto-target and damage an enemy Power Plant.");
				var ra2PpDmg = ra2PpHpBefore - ra2PowerPlant.Trait<Health>().HP;
				Assert.That(ra2PpDmg % 22, Is.EqualTo(0),
					$"Classic RA2 GI vs Wood Power Plant must deal multiples of 22 dmg (got {ra2PpDmg}).");
			}

			using var sim = new GarrisonSim(yrModData, yrMapDir);

			// 1. Garrisoned civilian building (Allied GI) vs Enemy Power Plant, edge-of-range 4x4 ConYard, Enemy Garrisoned Building, and Deployed Slave Miner
			var house = sim.Spawn("cahse07", sim.Neutral, sim.Cell(14, 16));
			var gi = sim.Spawn("e1", sim.Allies, sim.Cell(13, 16));
			sim.GarrisonImmediately(house, gi);

			var attack = house.Trait<AttackGarrison>();
			var autoTarget = house.Trait<AutoTarget>();
			Assert.That(autoTarget.Stance, Is.EqualTo(UnitStance.Defend));

			// 1a. Enemy Power Plant (napowr, Wood armor): manual Attack cursor, AutoTarget, exact damage (30 * 1.2 * 75% = 27)
			var powerPlant = sim.Spawn("napowr", sim.Soviets, sim.Cell(16, 16));
			sim.Tick(1);
			AssertCanIssueManualAttack(house, powerPlant, "attack",
				"Garrisoned building must allow manual Attack order on enemy Power Plant.");

			var ppHpBefore = powerPlant.Trait<Health>().HP;
			sim.Tick(25);
			Assert.That(powerPlant.Trait<Health>().HP, Is.LessThan(ppHpBefore),
				"Garrisoned building in Defend stance must auto-target and damage an enemy Power Plant.");
			var ppDmgPerShot = ppHpBefore - powerPlant.Trait<Health>().HP;
			Assert.That(ppDmgPerShot % 27, Is.EqualTo(0),
				$"Garrisoned YR GI vs Wood Power Plant must deal multiples of 27 dmg (got {ppDmgPerShot}).");

			sim.World.AddFrameEndTask(w => w.Remove(powerPlant));
			sim.Tick(2);

			// 1b. Edge-of-range large building (4x4 gacnst): center > 6c0 away, nearest footprint cell within 6c0
			var conYard = sim.Spawn("gacnst", sim.Soviets, sim.Cell(14, 24));
			sim.Tick(1);
			var centerDist = (conYard.CenterPosition - house.CenterPosition).HorizontalLength;
			Assert.That(centerDist, Is.GreaterThan(WDist.FromCells(6).Length),
				"Test setup: 4x4 ConYard center must be beyond 6c0 to verify footprint-edge targeting.");
			AssertCanIssueManualAttack(house, conYard, "attack",
				"Garrisoned building must allow manual Attack on a large building whose edge cell is within range.");

			var cyHpBefore = conYard.Trait<Health>().HP;
			sim.Tick(25);
			Assert.That(conYard.Trait<Health>().HP, Is.LessThan(cyHpBefore),
				"Garrisoned building must auto-target and damage a large building whose footprint edge is within 6c0.");

			sim.World.AddFrameEndTask(w => w.Remove(conYard));
			sim.Tick(2);

			// 1c. Enemy Deployed Slave Miner (yarefn, Medium armor): manual Attack cursor, AutoTarget, exact damage (30 * 1.2 * 25% = 9), threat redirect
			var slaveMine = sim.Spawn("yarefn", sim.Yuri, sim.Cell(16, 16));
			sim.Tick(1);
			AssertCanIssueManualAttack(house, slaveMine, "attack",
				"Garrisoned building must allow manual Attack order on enemy deployed Slave Miner (yarefn).");

			var smHpBefore = slaveMine.Trait<Health>().HP;
			sim.Tick(25);
			Assert.That(slaveMine.Trait<Health>().HP, Is.LessThan(smHpBefore),
				"Garrisoned building in Defend stance must auto-target and damage an enemy deployed Slave Miner (yarefn).");
			var smDmg = smHpBefore - slaveMine.Trait<Health>().HP;
			Assert.That(smDmg % 9, Is.EqualTo(0),
				$"Garrisoned YR GI vs Medium yarefn must deal multiples of 9 dmg (got {smDmg}).");
			Assert.That(slaveMine.Trait<SlaveMiner>().CurrentThreat, Is.EqualTo(house),
				"Deployed Slave Miner damaged by a garrisoned building must resolve threat to the containing building.");

			// Explicit manual Attack order on deployed Slave Miner also works & deals damage in HoldFire stance
			autoTarget.SetStance(house, UnitStance.HoldFire);
			house.CancelActivity();
			sim.Tick(15);
			var smHpManualBefore = slaveMine.Trait<Health>().HP;
			((IResolveOrder)attack).ResolveOrder(house, new Order("Attack", house, Target.FromActor(slaveMine), false));
			sim.Tick(15);
			Assert.That(slaveMine.Trait<Health>().HP, Is.LessThan(smHpManualBefore),
				"Explicit manual Attack order from garrisoned building onto deployed Slave Miner (yarefn) must fire and deal damage.");

			sim.World.AddFrameEndTask(w =>
			{
				w.Remove(slaveMine);
				slaveMine.Dispose();
			});
			sim.Tick(2);

			// 1d. Garrisoned building attacking another enemy garrisoned building (both manual Attack and AutoTarget)
			var enemyHouse = sim.Spawn("cahse07", sim.Neutral, sim.Cell(14, 20));
			var enemyConscript = sim.Spawn("e2", sim.Soviets, sim.Cell(13, 20));
			sim.GarrisonImmediately(enemyHouse, enemyConscript);
			AssertCanIssueManualAttack(house, enemyHouse, "attack",
				"Garrisoned building must allow manual Attack order on an enemy garrisoned building.");

			var ehHpBefore = enemyHouse.Trait<Health>().HP;
			((IResolveOrder)attack).ResolveOrder(house, new Order("Attack", house, Target.FromActor(enemyHouse), false));
			sim.Tick(15);
			Assert.That(enemyHouse.Trait<Health>().HP, Is.LessThan(ehHpBefore),
				"Garrisoned building must damage another enemy garrisoned building via manual Attack order.");

			// Verify AutoTarget also engages enemy garrisoned building once returned to Defend stance
			house.CancelActivity();
			autoTarget.SetStance(house, UnitStance.Defend);
			var ehHpAutoBefore = enemyHouse.Trait<Health>().HP;
			sim.Tick(25);
			Assert.That(enemyHouse.Trait<Health>().HP, Is.LessThan(ehHpAutoBefore),
				"Garrisoned building in Defend stance must auto-target and damage another enemy garrisoned building.");

			// 1e. Yuri Initiate (YuriOccupyW) in a garrisoned building attacking an enemy deployed Slave Miner (yarefn) and enemy Power Plant
			var yuriHouse = sim.Spawn("cahse07", sim.Neutral, sim.Cell(14, 34));
			var initiate = sim.Spawn("init", sim.Yuri, sim.Cell(13, 34));
			sim.GarrisonImmediately(yuriHouse, initiate);

			var alliedSlaveMine = sim.Spawn("yarefn", sim.Allies, sim.Cell(16, 34));
			sim.Tick(1);
			AssertCanIssueManualAttack(yuriHouse, alliedSlaveMine, "attack",
				"Yuri Initiate garrisoned building must allow manual Attack order on enemy deployed Slave Miner.");

			var asmHpBefore = alliedSlaveMine.Trait<Health>().HP;
			sim.Tick(25);
			Assert.That(alliedSlaveMine.Trait<Health>().HP, Is.LessThan(asmHpBefore),
				"Yuri Initiate garrisoned building must auto-target and damage an enemy deployed Slave Miner.");

			// 1f. Live-deployed Slave Miner (smin -> yarefn) attacked by Soviet Battle Bunker (nabnkr) with Conscript (6 dmg/shot vs Medium)
			var bunker = sim.Spawn("nabnkr", sim.Soviets, sim.Cell(24, 16));
			var conscript = sim.Spawn("e2", sim.Soviets, sim.Cell(23, 16));
			sim.GarrisonImmediately(bunker, conscript);

			var mobileMiner = sim.Spawn("smin", sim.Yuri, sim.Cell(26, 16));
			mobileMiner.Trait<Transforms>().DeployTransform(false);
			sim.Tick(35);
			var deployedMiner = sim.World.Actors.FirstOrDefault(a => a.Info.Name == "yarefn" && a.Owner == sim.Yuri && !a.IsDead);
			Assert.That(deployedMiner, Is.Not.Null, "Mobile Slave Miner (smin) must deploy into yarefn.");
			AssertCanIssueManualAttack(bunker, deployedMiner, "attack",
				"Soviet Battle Bunker must allow manual Attack order on live-deployed Slave Miner.");

			var dmHpBefore = deployedMiner.Trait<Health>().HP;
			sim.Tick(35);
			Assert.That(deployedMiner.Trait<Health>().HP, Is.LessThan(dmHpBefore),
				"Soviet Battle Bunker must auto-target and damage a live-deployed Slave Miner (yarefn).");
			var dmDmg = dmHpBefore - deployedMiner.Trait<Health>().HP;
			Assert.That(dmDmg % 6, Is.EqualTo(0),
				$"Battle Bunker Conscript vs Medium yarefn must deal multiples of 6 dmg (got {dmDmg}).");

			// Finishing off yarefn from a Battle Bunker liberates Slaves to the Bunker's owner (Soviets)
			var dmHealth = deployedMiner.Trait<Health>();
			dmHealth.InflictDamage(deployedMiner, bunker, new Damage(dmHealth.HP - 4), true);
			sim.Tick(25);
			Assert.That(deployedMiner.IsDead, Is.True, "Battle Bunker must be able to destroy the deployed Slave Miner.");
			var freedSlaves = sim.World.Actors.Count(a => a.Info.Name == "slav" && a.Owner == sim.Soviets && !a.IsDead);
			Assert.That(freedSlaves, Is.GreaterThan(0),
				"Destroying a deployed Slave Miner with a garrisoned Battle Bunker must liberate its Slaves to the bunker owner.");
		}

		static void AssertCanIssueManualAttack(Actor attacker, Actor target, string expectedCursor, string message)
		{
			var targetObj = Target.FromActor(target);
			var modifiers = TargetModifiers.None;
			string cursor = null;
			var matched = false;
			foreach (var issue in attacker.TraitsImplementing<IIssueOrder>())
			{
				foreach (var orderTargeter in issue.Orders)
				{
					if (orderTargeter.OrderID == "Attack" && orderTargeter.CanTarget(attacker, targetObj, ref modifiers, ref cursor))
					{
						matched = true;
						break;
					}
				}

				if (matched)
					break;
			}

			Assert.That(matched, Is.True, message);
			Assert.That(cursor, Is.EqualTo(expectedCursor), $"{message} (unexpected cursor '{cursor}').");
		}
	}
}
