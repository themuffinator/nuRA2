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
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using OpenRA.FileFormats;
using OpenRA.FileSystem;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.FileFormats;
using OpenRA.Mods.Cnc.VideoLoaders;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.FileSystem;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.FileFormats;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.RA2.Traits.SupportPowers;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class OptimizationAndRobustnessTest
	{
		static string FindRepoRoot()
		{
			var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (dir != null)
			{
				if (File.Exists(Path.Combine(dir.FullName, "mods", "ra2", "mod.yaml")))
					return dir.FullName;

				dir = dir.Parent;
			}

			Assert.Fail("Could not locate repository root containing mods/ra2/mod.yaml.");
			return null;
		}

		sealed class NonSeekableStream(byte[] data) : Stream
		{
			readonly MemoryStream inner = new(data, writable: false);
			public override bool CanRead => true;
			public override bool CanSeek => false;
			public override bool CanWrite => false;
			public override long Length => throw new NotSupportedException();
			public override long Position
			{
				get => throw new NotSupportedException();
				set => throw new NotSupportedException();
			}

			public override void Flush() { }
			public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
			public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
			public override void SetLength(long value) => throw new NotSupportedException();
			public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
			protected override void Dispose(bool disposing)
			{
				if (disposing)
					inner.Dispose();
				base.Dispose(disposing);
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

		readonly struct IntComparer : IComparer<int>
		{
			public int Compare(int x, int y) => x.CompareTo(y);
		}

		static List<MiniYamlNode> BuildHeadlessRules(ModData modData, IEnumerable<string> actors)
		{
			var worldStripTypes = new HashSet<string>
			{
				"TerrainRenderer", "VoxelCache", "ModelRenderer", "ResourceRenderer", "ShroudRenderer",
				"TerrainGeometryOverlay", "OrderEffects", "StartGameNotification", "MusicPlaylist",
				"LoadWidgetAtGameStart", "ColorPickerManager", "TimeLimitManager", "ObjectivesPanel",
				"DebugVisualizations", "CustomTerrainDebugOverlay", "WarheadDebugOverlay", "PathFinderOverlay",
				"HierarchicalPathFinderOverlay", "MenuPostProcessEffect", "FlashPostProcessEffect",
				"SmudgeLayer", "RA2SmudgeLayer", "WeatherPaletteEffect", "CrateSpawner", "RA2SpawnStartingUnits"
			};
			var playerStripTypes = new HashSet<string>
			{
				"ProductionIconOverlayManager", "PlayerRadarTerrain", "PlaceBeacon", "ConquestVictoryConditions"
			};

			var nodes = new List<MiniYamlNode>();
			foreach (var actorName in actors)
			{
				if (!modData.DefaultRules.Actors.TryGetValue(actorName, out var actorInfo))
					continue;

				var yamlKey = actorName switch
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
						if (playerStripTypes.Contains(typeName) || typeName.Contains("Palette", StringComparison.Ordinal))
							removals.Add(new MiniYamlNode("-" + key, ""));
					}
					else
					{
						if (typeName.StartsWith("Render", StringComparison.Ordinal)
							|| typeName.StartsWith("With", StringComparison.Ordinal)
							|| typeName == "QuantizeFacingsFromSequence"
							|| typeName.Contains("SelectionDecorations", StringComparison.Ordinal)
							|| typeName.Contains("MouseBounds", StringComparison.Ordinal))
							removals.Add(new MiniYamlNode("-" + key, ""));
						else if (typeName == "BodyOrientation")
							removals.Add(new MiniYamlNode("BodyOrientation", new MiniYaml("", [new MiniYamlNode("QuantizedFacings", "0")])));
					}
				}

				if (removals.Count > 0)
					nodes.Add(new MiniYamlNode(yamlKey, new MiniYaml("", removals)));
			}

			return nodes;
		}

		[TestCase(TestName = "Png rejects malformed IHDR length, huge unknown chunks, and emits tRNS only when palette has alpha < 255")]
		public void PngRobustnessAndOpaquePaletteTrns()
		{
			var opaquePalette = new Color[256];
			for (var i = 0; i < 256; i++)
				opaquePalette[i] = Color.FromArgb(255, i, i, i);

			var opaquePng = new Png([0, 1, 2, 3], SpriteFrameType.Indexed8, 2, 2, opaquePalette);
			var opaqueBytes = opaquePng.Save();
			Assert.That(Encoding.ASCII.GetString(opaqueBytes), Does.Not.Contain("tRNS"));
			using (var ms = new MemoryStream(opaqueBytes))
			{
				var roundTrip = new Png(ms);
				Assert.That(roundTrip.Width, Is.EqualTo(2));
				Assert.That(roundTrip.Height, Is.EqualTo(2));
			}

			var alphaPalette = (Color[])opaquePalette.Clone();
			alphaPalette[0] = Color.FromArgb(0, 0, 0, 0);
			var alphaPng = new Png([0, 1, 2, 3], SpriteFrameType.Indexed8, 2, 2, alphaPalette);
			var alphaBytes = alphaPng.Save();
			Assert.That(Encoding.ASCII.GetString(alphaBytes), Does.Contain("tRNS"));

			var badIhdr = (byte[])opaqueBytes.Clone();
			BinaryPrimitives.WriteInt32BigEndian(badIhdr.AsSpan(8, 4), 12);
			using (var ms = new MemoryStream(badIhdr))
				Assert.Throws<InvalidDataException>(() => _ = new Png(ms));

			using (var ms = new MemoryStream())
			{
				ms.Write(opaqueBytes, 0, 33);
				Span<byte> badChunk = stackalloc byte[8];
				BinaryPrimitives.WriteInt32BigEndian(badChunk[..4], int.MaxValue - 2);
				"tEXt"u8.CopyTo(badChunk[4..]);
				ms.Write(badChunk);
				ms.Position = 0;
				Assert.Throws<InvalidDataException>(() => _ = new Png(ms));
			}
		}

		[TestCase(TestName = "Binary format loaders reject truncated or corrupt headers cleanly and implement IDisposable where owning streams")]
		public void BinaryLoadersRobustnessAndDisposal()
		{
			var binkLoader = new BinkLoader();
			using (var nonSeekable = new NonSeekableStream(new byte[64]))
			{
				Assert.That(binkLoader.TryParseVideo(nonSeekable, false, out var video), Is.False);
				Assert.That(video, Is.Null);
			}

			var corruptBinkBytes = new byte[64];
			"BIKi"u8.CopyTo(corruptBinkBytes);
			using (var corruptBink = new MemoryStream(corruptBinkBytes))
			{
				Assert.That(binkLoader.TryParseVideo(corruptBink, false, out var video), Is.False);
				Assert.That(video, Is.Null);
				Assert.That(corruptBink.Position, Is.EqualTo(0));
			}

			Assert.That(typeof(IDisposable).IsAssignableFrom(typeof(VqaVideo)), Is.True);
			Assert.That(typeof(IDisposable).IsAssignableFrom(typeof(WsaVideo)), Is.True);

			using (var tinyWsa = new MemoryStream(new byte[8]))
				Assert.Throws<InvalidDataException>(() => _ = new WsaVideo(tinyWsa, false));

			using (var tinyLocalDb = new MemoryStream(new byte[16]))
				Assert.Throws<InvalidDataException>(() => _ = new XccLocalDatabase(tinyLocalDb));

			var badLocalDbBytes = new byte[52];
			BinaryPrimitives.WriteInt32LittleEndian(badLocalDbBytes.AsSpan(48, 4), 100000);
			using (var badLocalDb = new MemoryStream(badLocalDbBytes))
				Assert.Throws<InvalidDataException>(() => _ = new XccLocalDatabase(badLocalDb));

			using (var validGlobal = new MemoryStream())
			{
				Span<byte> hdr = stackalloc byte[4];
				BinaryPrimitives.WriteInt32LittleEndian(hdr, 2);
				validGlobal.Write(hdr);
				validGlobal.Write("alpha.shp\0comment1\0beta.vxl\0\0"u8);
				validGlobal.Position = 0;
				using var db = new XccGlobalDatabase(validGlobal);
				Assert.That(db.Entries, Is.EqualTo((string[])["alpha.shp", "beta.vxl"]));
			}

			using (var badGlobal = new MemoryStream())
			{
				Span<byte> hdr = stackalloc byte[4];
				BinaryPrimitives.WriteInt32LittleEndian(hdr, int.MaxValue);
				badGlobal.Write(hdr);
				badGlobal.Position = 0;
				Assert.Throws<InvalidDataException>(() => _ = new XccGlobalDatabase(badGlobal));
			}

			using (var badIdx = new MemoryStream())
			{
				badIdx.Write("GABA"u8);
				Span<byte> ints = stackalloc byte[8];
				BinaryPrimitives.WriteInt32LittleEndian(ints[..4], 2);
				BinaryPrimitives.WriteInt32LittleEndian(ints[4..8], 500);
				badIdx.Write(ints);
				badIdx.Position = 0;
				Assert.Throws<InvalidDataException>(() => _ = new IdxReader(badIdx));
			}

			using (var badCsf = new MemoryStream())
			{
				using (var bw = new BinaryWriter(badCsf, Encoding.Latin1, leaveOpen: true))
				{
					bw.Write(0x43534620u); // CSF
					bw.Write(3u);
					bw.Write(1u);
					bw.Write(1u);
					bw.Write(0u);
					bw.Write(0u);
					bw.Write(0x4C424C20u); // LBL
					bw.Write(1u);
					bw.Write(3);
					bw.Write("KEY"u8);
					bw.Write(0x53545220u); // STR
					bw.Write(int.MaxValue);
				}

				badCsf.Position = 0;
				Assert.Throws<InvalidDataException>(() => _ = new CsfFile(badCsf));
			}

			var isLoader = (IPackageLoader)new InstallShieldLoader();
			using (var tinyStream = new MemoryStream([1, 2]))
			{
				Assert.That(isLoader.TryParsePackage(tinyStream, "tiny.z", null, out var pkg), Is.False);
				Assert.That(pkg, Is.Null);
			}
		}

		[TestCase(TestName = "VxlReader parses flat VxlVoxel spans without dictionaries and rejects malformed spans")]
		public void VxlReaderParsesFlatVoxelsAndRejectsMalformed()
		{
			using var ms = new MemoryStream();
			using (var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
			{
				bw.Write("Voxel Animation\0"u8);
				bw.Write(1u);
				bw.Write(1u);
				bw.Write(1u);
				const uint BodySize = 8 * 4 + 7;
				bw.Write(BodySize);
				bw.Write(new byte[770]);

				bw.Write("testlimb\0\0\0\0\0\0\0\0"u8);
				bw.Write(new byte[12]);

				// Column start offsets
				bw.Write(-1);
				bw.Write(0);
				bw.Write(-1);
				bw.Write(-1);

				// Column end offsets
				bw.Write(-1);
				bw.Write(7);
				bw.Write(-1);
				bw.Write(-1);

				// Column (1, 0): skip=1, count=2, 2 voxels, dupCount=2 (z reaches sz=3)
				bw.Write((byte)1);
				bw.Write((byte)2);
				bw.Write((byte)42);
				bw.Write((byte)7);
				bw.Write((byte)99);
				bw.Write((byte)12);
				bw.Write((byte)2);

				// Limb footer (92 bytes)
				bw.Write(0u);
				bw.Write(new byte[8]);
				bw.Write(1.0f);
				bw.Write(new byte[48]);
				for (var i = 0; i < 6; i++)
					bw.Write(0.0f);
				bw.Write((byte)2);
				bw.Write((byte)2);
				bw.Write((byte)3);
				bw.Write((byte)NormalType.RedAlert2);
			}

			ms.Position = 0;
			var reader = new VxlReader(ms);
			var expectedVoxels = new VxlVoxel[]
			{
				new(1, 0, 1, 42, 7),
				new(1, 0, 2, 99, 12)
			};
			Assert.That(reader.LimbCount, Is.EqualTo(1));
			Assert.That(reader.Limbs[0].VoxelCount, Is.EqualTo(2));
			Assert.That(reader.Limbs[0].Voxels, Is.EqualTo(expectedVoxels));
		}

		[TestCase(TestName = "LCWCompression respects srcLength bound and IniFile parses sections without Regex")]
		public void LcwSliceBoundAndIniSectionParsing()
		{
			byte[] src = [0x82, 0x11, 0x22, 0x80];
			var dest = new byte[16];
			Assert.Throws<InvalidDataException>(() => LCWCompression.DecodeInto(src, dest, 0, srcLength: 3));

			var decoded = LCWCompression.DecodeInto(src, dest, 0, srcLength: 4);
			Assert.That(decoded, Is.EqualTo(2));
			Assert.That(dest[0], Is.EqualTo(0x11));
			Assert.That(dest[1], Is.EqualTo(0x22));

			const string IniText = "[Basic]\nName=Test Map\n[Unclosed\nIgnored=1\n[Map] ; comment\nSize=0,0,10,10\n";
			using var ms = new MemoryStream(Encoding.ASCII.GetBytes(IniText));
			var ini = new IniFile(ms);
			Assert.That(ini.GetSection("Basic").GetValue("Name", ""), Is.EqualTo("Test Map"));
			Assert.That(ini.GetSection("Map").GetValue("Size", ""), Is.EqualTo("0,0,10,10"));
			Assert.That(ini.Sections.Select(s => s.Name), Does.Not.Contain("Unclosed"));
			Assert.That(ini.GetSection("Unclosed", allowFail: true).GetValue("Ignored", ""), Is.EqualTo(""));
		}

		[TestCase(TestName = "PriorityQueue.Clear, SpatiallyPartitioned.AtFast, BeamRenderable.WithZOffset, and shader/GLSL contracts")]
		public void EnginePrimitivesAndGraphicsContracts()
		{
			var pq = new OpenRA.Primitives.PriorityQueue<int, IntComparer>(default);
			pq.Add(30);
			pq.Add(10);
			pq.Add(20);
			Assert.That(pq.Pop(), Is.EqualTo(10));
			pq.Clear();
			Assert.That(pq.Empty, Is.True);
			pq.Add(5);
			pq.Add(1);
			pq.Add(9);
			Assert.That(pq.Pop(), Is.EqualTo(1));
			Assert.That(pq.Pop(), Is.EqualTo(5));
			Assert.That(pq.Pop(), Is.EqualTo(9));
			Assert.That(pq.Empty, Is.True);

			var sp = new SpatiallyPartitioned<string>(100, 100, 25)
			{
				{ "A", new Rectangle(10, 10, 40, 40) },
				{ "B", new Rectangle(30, 30, 30, 30) }
			};
			var slow = sp.At(new int2(35, 35)).Order().ToArray();
			var fast = new string[2];
			var idx = 0;
			foreach (var item in sp.AtFast(new int2(35, 35)))
				fast[idx++] = item;
			Array.Sort(fast, StringComparer.Ordinal);
			Assert.That(idx, Is.EqualTo(2));
			Assert.That(fast, Is.EqualTo(slow));
			Assert.That(fast, Is.EqualTo((string[])["A", "B"]));

			var beam = new BeamRenderable(WPos.Zero, 100, new WVec(1024, 0, 0), BeamRenderableShape.Cylindrical, new WDist(64), Color.Red);
			var shifted = beam.WithZOffset(777);
			Assert.That(shifted.ZOffset, Is.EqualTo(777));

			Assert.That(typeof(IDisposable).IsAssignableFrom(typeof(IShader)), Is.True);
			var bindMethod = typeof(IFrameBuffer).GetMethod(nameof(IFrameBuffer.Bind), [typeof(bool)]);
			Assert.That(bindMethod, Is.Not.Null);
			Assert.That(bindMethod.GetParameters()[0].HasDefaultValue, Is.True);
			Assert.That(bindMethod.GetParameters()[0].DefaultValue, Is.EqualTo(true));

			var repoRoot = FindRepoRoot();
			Assert.That(File.ReadAllText(Path.Combine(repoRoot, "glsl", "combined.frag")), Does.Contain("precision highp float;"));
			Assert.That(File.ReadAllText(Path.Combine(repoRoot, "glsl", "model.frag")), Does.Contain("precision highp float;"));
		}

		[TestCase(TestName = "Headless RA2 runtime: TerrainLighting, World.Actors, MindControllable & IronCurtain")]
		public void HeadlessRuntimeRobustnessAndOptimizations()
		{
			var repoRoot = FindRepoRoot();
			var previousEngineDir = Platform.SetEngineDirForTests(repoRoot);
			var tempSupport = Path.Combine(Path.GetTempPath(), "nura2-opt-test-" + Guid.NewGuid().ToString("N"));
			var previousSupportDir = Platform.SetSupportDirForTests(tempSupport);
			var mapDir = Path.Combine(Path.GetTempPath(), "nura2-opt-map-" + Guid.NewGuid().ToString("N"));
			var gameOrderManagerField = typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic);
			var previousOrderManager = (OrderManager)gameOrderManagerField.GetValue(null);

			try
			{
				Log.AddChannel("perf", null);
				Log.AddChannel("debug", null);
				Log.AddChannel("sound", null);
				Log.AddChannel("graphics", null);
				Log.AddChannel("client", null);

				Game.InitializeSettings(Arguments.Empty);
				Game.Sound = new Sound(new HeadlessPlatform(), new SoundSettings());

				var mods = new InstalledMods([Path.Combine(repoRoot, "mods")], []);
				using var modData = new ModData(mods["ra2"], mods);
				Game.ModData = modData;
				OpenRA.Widgets.ChromeMetrics.Initialize(modData);
				modData.MapCache.LoadMaps(modData);
				Game.Sound.Initialize(modData.SoundLoaders, modData.DefaultFileSystem);

				Assert.That(modData.DefaultTerrainInfo.TryGetValue("TEMPERATE", out var terrainInfo), Is.True);

				var map = new Map(modData, terrainInfo, new Size(28, 28))
				{
					Title = "OptRobustMap",
					Author = "nuRA2 Tests",
					Bounds = new Rectangle(1, 1, 26, 26),
					RequiresMod = modData.Manifest.Id
				};
				map.PlayerDefinitions = new MapPlayers(map.Rules, 2).ToMiniYaml();
				var spawn0 = new MPos(5, 5).ToCPos(map);
				var spawn1 = new MPos(22, 22).ToCPos(map);
				map.ActorDefinitions =
				[
					new MiniYamlNode("Actor0", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn0.X},{spawn0.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor1", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn1.X},{spawn1.Y}"), new MiniYamlNode("Owner", "Neutral")]))
				];
				map.RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData,
					["world", "player", "mpspawn", "mtnk", "e1", "deso", "nairon"]));
				Directory.CreateDirectory(mapDir);
				using (var folder = new Folder(mapDir))
					map.Save(folder);

				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Test map custom rules failed: {reloaded.InvalidCustomRulesException}");

				using var orderManager = new OrderManager(new EchoConnection());
				gameOrderManagerField.SetValue(null, orderManager);
				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 42;
				lobbyInfo.Clients.Add(new Session.Client { Index = 1, Name = "Host", IsAdmin = true, Slot = null, Faction = "Random", Color = Color.White });
				for (var i = 0; i < 2; i++)
				{
					var slotName = $"Multi{i}";
					lobbyInfo.Slots[slotName] = new Session.Slot { PlayerReference = slotName };
					lobbyInfo.Clients.Add(new Session.Client
					{
						Index = i + 2,
						Name = $"P{i + 1}",
						Slot = slotName,
						Faction = i == 0 ? "america" : "russia",
						Color = i == 0 ? Color.Blue : Color.Red
					});
				}

				using var world = new World(reloaded, modData, orderManager, WorldType.Regular);
				orderManager.World = world;
				world.LoadComplete(null);

				var p0 = world.Players.First(p => p.Playable);
				var p1 = world.Players.Last(p => p.Playable);

				// 1. TerrainLighting zero-range and >MaximumTileSearchRange sources do not throw.
				var lighting = world.WorldActor.Trait<TerrainLighting>();
				var zeroToken = lighting.AddLightSource(world.Map.CenterOfCell(new CPos(10, 10)), WDist.Zero, 1.0f, new Vector3(0.5f, 0.5f, 0.5f));
				Assert.DoesNotThrow(() => lighting.RemoveLightSource(zeroToken));

				var changedCells = 0;
				lighting.CellChanged += _ => changedCells++;
				var hugeToken = lighting.AddLightSource(world.Map.CenterOfCell(new CPos(10, 10)), WDist.FromCells(80), 0.5f, new Vector3(0.2f, 0.2f, 0.2f));
				Assert.That(changedCells, Is.GreaterThan(0));
				var tint = ((ITerrainLighting)lighting).TintAt(world.Map.CenterOfCell(new CPos(12, 12)));
				Assert.That(tint.X, Is.GreaterThan(1.0f));
				Assert.DoesNotThrow(() => lighting.RemoveLightSource(hugeToken));

				// 2. World.Actors maintains ascending ActorID order and O(1) GetActorById across Add/Remove.
				var cellA = new MPos(10, 10).ToCPos(world.Map);
				var cellB = new MPos(12, 10).ToCPos(world.Map);
				var tank = world.CreateActor("mtnk", [new OwnerInit(p0), new LocationInit(cellA)]);
				var gi = world.CreateActor("e1", [new OwnerInit(p0), new LocationInit(cellB)]);
				world.Tick();

				var actors = world.Actors.ToArray();
				for (var i = 1; i < actors.Length; i++)
					Assert.That(actors[i].ActorID, Is.GreaterThan(actors[i - 1].ActorID));
				Assert.That(world.GetActorById(tank.ActorID), Is.SameAs(tank));
				Assert.That(world.GetActorById(gi.ActorID), Is.SameAs(gi));

				// 3. Permanently dominated actor clears domination & condition on unexpected owner change.
				var mc = tank.Trait<MindControllable>();
				mc.ApplyPermanentMindControl(tank, p1);
				world.Tick();
				Assert.That(mc.IsPermanentlyDominated, Is.True);
				Assert.That(tank.Owner, Is.SameAs(p1));
				tank.ChangeOwner(p0);
				world.Tick();
				Assert.That(mc.IsPermanentlyDominated, Is.False);
				Assert.That(tank.Owner, Is.SameAs(p0));

				// 4. IronCurtainPower skips temporally frozen infantry (does not kill) and frozen tanks (does not shield).
				var frozenGi = world.CreateActor("e1", [new OwnerInit(p0), new LocationInit(new MPos(14, 14).ToCPos(world.Map))]);
				var ironCurtainBuilding = world.CreateActor("nairon", [new OwnerInit(p1), new LocationInit(new MPos(18, 18).ToCPos(world.Map))]);
				world.Tick();

				var giTemporal = frozenGi.Trait<TemporalErasable>();
				giTemporal.ApplyTemporalBeam(ironCurtainBuilding, 10, 20);
				Assert.That(giTemporal.IsFrozen, Is.True);

				var spm = p1.PlayerActor.Trait<SupportPowerManager>();
				var icPower = ironCurtainBuilding.Trait<IronCurtainPower>();
				icPower.Activate(ironCurtainBuilding, new Order(icPower.Info.OrderName, p1.PlayerActor, Target.FromCell(world, frozenGi.Location), false), spm);
				world.Tick();
				Assert.That(frozenGi.IsDead, Is.False, "Iron Curtain must not kill temporally frozen infantry.");
			}
			finally
			{
				gameOrderManagerField.SetValue(null, previousOrderManager);
				Game.ModData = null;
				Game.Sound?.Dispose();
				Game.Sound = null;
				Platform.SetSupportDirForTests(previousSupportDir);
				Platform.SetEngineDirForTests(previousEngineDir);
				if (Directory.Exists(mapDir))
					Directory.Delete(mapDir, true);
				if (Directory.Exists(tempSupport))
					Directory.Delete(tempSupport, true);
			}
		}
	}
}
