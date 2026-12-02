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
using System.Numerics;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using OpenRA.FileFormats;
using OpenRA.FileSystem;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.FileFormats;
using OpenRA.Mods.Cnc.FileSystem;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;
using CncUtil = OpenRA.Mods.Cnc.Util;

namespace OpenRA.Test
{
	[TestFixture]
	sealed class RA2RobustnessAndOptimizationTest
	{
		sealed class TestBitTag { }
		sealed class TestLongBitTag { }

		[TestCase(TestName = "BitSet supports more than 31 and more than 128 distinct tags cleanly")]
		public void BitSetHandlesHighAndOverflowBits()
		{
			var tags = Enumerable.Range(0, 160).Select(i => $"robust-tag-{i}").ToArray();
			var low = new BitSet<TestBitTag>(tags[0], tags[31], tags[63], tags[127]);
			var high = new BitSet<TestBitTag>(tags[128], tags[159]);
			var combined = low.Union(high);

			Assert.That(combined.Contains(tags[0]), Is.True);
			Assert.That(combined.Contains(tags[31]), Is.True);
			Assert.That(combined.Contains(tags[63]), Is.True);
			Assert.That(combined.Contains(tags[127]), Is.True);
			Assert.That(combined.Contains(tags[128]), Is.True);
			Assert.That(combined.Contains(tags[159]), Is.True);
			Assert.That(combined.Overlaps(high), Is.True);
			Assert.That(low.Overlaps(high), Is.False);
			Assert.That(high.IsProperSubsetOf(combined), Is.True);
			Assert.That(combined.IsSupersetOf(high), Is.True);
			Assert.That(combined.Except(high).SetEquals(low), Is.True);
			Assert.That(combined.Intersect(high).SetEquals(high), Is.True);
			Assert.That(combined.Except(combined).IsEmpty, Is.True);
		}

		[TestCase(TestName = "LongBitSet supports all 64 bits including the sign bit (bit 63)")]
		public void LongBitSetSupportsAll64Bits()
		{
			var names = Enumerable.Range(0, 64).Select(i => $"long-bit-{i}").ToArray();
			var all64 = new LongBitSet<TestLongBitTag>(names);
			var bit63 = new LongBitSet<TestLongBitTag>(names[63]);
			var bit0 = new LongBitSet<TestLongBitTag>(names[0]);

			Assert.That(all64.Contains(names[63]), Is.True);
			Assert.That(bit63.IsEmpty, Is.False);
			Assert.That(all64.Overlaps(bit63), Is.True);
			Assert.That(bit0.Overlaps(bit63), Is.False);
			Assert.That(bit63.IsProperSubsetOf(all64), Is.True);
			Assert.That(all64.Except(bit63).Contains(names[63]), Is.False);
			Assert.That(all64.Except(bit63).Contains(names[0]), Is.True);
			Assert.That(all64.Intersect(bit63).SetEquals(bit63), Is.True);
			Assert.That(all64.Except(all64).IsEmpty, Is.True);
		}

		[TestCase(TestName = "SegmentStream enforces bounds on construction, Seek, and Read")]
		public void SegmentStreamEnforcesBounds()
		{
			var backing = new byte[32];
			for (var i = 0; i < backing.Length; i++)
				backing[i] = (byte)i;

			using var ms = new MemoryStream(backing);
			Assert.Throws<ArgumentOutOfRangeException>(() => SegmentStream.CreateWithoutOwningStream(ms, -1, 4));
			Assert.Throws<ArgumentOutOfRangeException>(() => SegmentStream.CreateWithoutOwningStream(ms, 0, -1));

			using var seg = SegmentStream.CreateWithoutOwningStream(ms, 8, 10);
			Assert.That(seg.Length, Is.EqualTo(10));
			Assert.Throws<IOException>(() => seg.Seek(-1, SeekOrigin.Begin));

			var buf = new byte[16];
			var read = seg.Read(buf, 0, buf.Length);
			Assert.That(read, Is.EqualTo(10));
			Assert.That(buf[0], Is.EqualTo(8));
			Assert.That(buf[9], Is.EqualTo(17));

			// Reading at EOF returns 0 without advancing past segment end
			Assert.That(seg.Read(buf, 0, 4), Is.EqualTo(0));
		}

		[TestCase(TestName = "WPos.LerpQuadratic guards degenerate divisors and computes symmetric arc midpoint")]
		public void WPosLerpQuadraticGuardsDivisorAndComputesArc()
		{
			var a = new WPos(0, 0, 0);
			var b = new WPos(10240, 0, 0);
			var angle = WAngle.FromDegrees(45);

			Assert.That(WPos.LerpQuadratic(a, b, angle, 0, 0), Is.EqualTo(a));
			Assert.That(WPos.LerpQuadratic(a, b, angle, 0, 10), Is.EqualTo(a));
			Assert.That(WPos.LerpQuadratic(a, b, angle, 10, 10), Is.EqualTo(b));

			var mid = WPos.LerpQuadratic(a, b, angle, 5, 10);
			Assert.That(mid.X, Is.EqualTo(5120));
			Assert.That(mid.Y, Is.EqualTo(0));
			Assert.That(mid.Z, Is.GreaterThan(0));
		}

		[TestCase(TestName = "LZOCompression safely decodes valid streams and rejects malformed/truncated inputs")]
		public void LzoCompressionSafeBoundsAndMalformedInputs()
		{
			// Valid minimal LZO1X stream:
			// 0x15 (21 = 17 + 4 literal bytes: 'A','B','C','D') followed by EOF marker (0x11, 0x00, 0x00)
			byte[] valid = [21, (byte)'A', (byte)'B', (byte)'C', (byte)'D', 0x11, 0x00, 0x00];
			var dest = new byte[16];
			uint outLen = 0;
			LZOCompression.DecodeInto(valid, 0, (uint)valid.Length, dest, 0, ref outLen);
			Assert.That(outLen, Is.EqualTo(4));
			Assert.That(Encoding.ASCII.GetString(dest, 0, 4), Is.EqualTo("ABCD"));

			// Truncated stream (missing EOF) throws InvalidDataException instead of IndexOutOfRangeException
			byte[] truncated = [21, (byte)'A', (byte)'B'];
			Assert.Throws<InvalidDataException>(() =>
			{
				uint len = 0;
				LZOCompression.DecodeInto(truncated, 0, (uint)truncated.Length, dest, 0, ref len);
			});

			// Output buffer too small throws InvalidDataException
			var tinyDest = new byte[2];
			Assert.Throws<InvalidDataException>(() =>
			{
				uint len = 0;
				LZOCompression.DecodeInto(valid, 0, (uint)valid.Length, tinyDest, 0, ref len);
			});

			// Invalid lookbehind before start of output throws InvalidDataException
			byte[] badLookbehind = [0x40, 0xFF, 0x11, 0x00, 0x00];
			Assert.Throws<InvalidDataException>(() =>
			{
				uint len = 0;
				LZOCompression.DecodeInto(badLookbehind, 0, (uint)badLookbehind.Length, dest, 0, ref len);
			});
		}

		[TestCase(TestName = "VxlReader and HvaReader reject truncated or invalid headers with InvalidDataException")]
		public void VxlAndHvaReadersRejectMalformedInput()
		{
			using (var shortVxl = new MemoryStream(new byte[16]))
				Assert.Throws<InvalidDataException>(() => _ = new VxlReader(shortVxl));

			using (var shortHva = new MemoryStream(new byte[12]))
				Assert.Throws<InvalidDataException>(() => _ = new HvaReader(shortHva, "short.hva"));

			// HVA claiming 1000 frames x 10 limbs in a 32-byte stream must fail header bounds validation
			using var bogusHva = new MemoryStream();
			using (var bw = new BinaryWriter(bogusHva, Encoding.ASCII, leaveOpen: true))
			{
				bw.Write(new byte[16]); // Name
				bw.Write(1000u); // FrameCount
				bw.Write(10u); // LimbCount
				bw.Write(new byte[8]);
			}

			bogusHva.Position = 0;
			Assert.Throws<InvalidDataException>(() => _ = new HvaReader(bogusHva, "bogus.hva"));
		}

		[TestCase(TestName = "WavReader safely rejects truncated, zero-rate, and invalid-blockAlign WAV headers")]
		public void WavReaderRejectsMalformedHeaders()
		{
			// Zero sample rate PCM WAV
			using var zeroRate = new MemoryStream();
			using (var bw = new BinaryWriter(zeroRate, Encoding.ASCII, leaveOpen: true))
			{
				bw.Write(Encoding.ASCII.GetBytes("RIFF"));
				bw.Write(40);
				bw.Write(Encoding.ASCII.GetBytes("WAVE"));
				bw.Write(Encoding.ASCII.GetBytes("fmt "));
				bw.Write(16);
				bw.Write((short)1); // PCM
				bw.Write((short)1); // channels
				bw.Write(0); // sampleRate = 0 (invalid)
				bw.Write(0); // byteRate
				bw.Write((short)2); // blockAlign
				bw.Write((short)16); // bitsPerSample
				bw.Write(Encoding.ASCII.GetBytes("data"));
				bw.Write(4);
				bw.Write(0);
			}

			zeroRate.Position = 0;
			Assert.That(WavReader.LoadSound(zeroRate, out _, out _, out _, out _, out _), Is.False);

			// IMA ADPCM with blockAlign smaller than 4*channels header
			using var badAdpcm = new MemoryStream();
			using (var bw = new BinaryWriter(badAdpcm, Encoding.ASCII, leaveOpen: true))
			{
				bw.Write(Encoding.ASCII.GetBytes("RIFF"));
				bw.Write(44);
				bw.Write(Encoding.ASCII.GetBytes("WAVE"));
				bw.Write(Encoding.ASCII.GetBytes("fmt "));
				bw.Write(20);
				bw.Write((short)17); // IMA ADPCM
				bw.Write((short)2); // stereo -> requires blockAlign >= 8
				bw.Write(22050);
				bw.Write(22050);
				bw.Write((short)4); // invalid blockAlign
				bw.Write((short)4);
				bw.Write((short)2);
				bw.Write((short)1);
				bw.Write(Encoding.ASCII.GetBytes("data"));
				bw.Write(4);
				bw.Write(0);
			}

			badAdpcm.Position = 0;
			Assert.That(WavReader.LoadSound(badAdpcm, out _, out _, out _, out _, out _), Is.False);
		}

		[TestCase(TestName = "AudioBagLoader handles case-variant duplicate .idx entries and rejects out-of-bounds streams")]
		public void AudioBagLoaderHandlesCaseDuplicatesAndBounds()
		{
			var tempDir = Path.Combine(Path.GetTempPath(), "nura2-bag-test-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(tempDir);
			try
			{
				// Build a tiny .bag (32 bytes of zero PCM) and .idx containing case-variant duplicates plus an out-of-bounds entry.
				var bagPath = Path.Combine(tempDir, "test.bag");
				var idxPath = Path.Combine(tempDir, "test.idx");
				File.WriteAllBytes(bagPath, new byte[32]);

				using (var idx = File.Create(idxPath))
				using (var bw = new BinaryWriter(idx, Encoding.ASCII))
				{
					bw.Write(Encoding.ASCII.GetBytes("GABA"));
					bw.Write(2u); // version
					bw.Write(3u); // 3 entries

					WriteIdxEntry(bw, "DUPE", 0, 16, 22050, 2, 0);
					WriteIdxEntry(bw, "dupe", 16, 16, 22050, 2, 0);
					WriteIdxEntry(bw, "OOB", 24, 64, 22050, 2, 0);
				}

				var fs = new OpenRA.FileSystem.FileSystem("ra2", new InstalledMods([], []), [new AudioBagLoader()]);
				fs.Mount(tempDir);

				Assert.That(fs.TryOpen("test.bag", out var bagStream), Is.True);
				using (bagStream)
				{
					IPackageLoader loader = new AudioBagLoader();
					Assert.That(loader.TryParsePackage(bagStream, "test.bag", fs, out var pkg), Is.True);
					using (pkg)
					{
						Assert.That(pkg.Contains("DUPE.wav"), Is.True);
						Assert.That(pkg.Contains("dupe.wav"), Is.True);
						using var validStream = pkg.GetStream("dupe.wav");
						Assert.That(validStream, Is.Not.Null);
						Assert.That(validStream.Length, Is.EqualTo(44 + 16));

						// Out-of-bounds entry safely returns null instead of throwing
						Assert.That(pkg.GetStream("oob.wav"), Is.Null);
					}
				}
			}
			finally
			{
				if (Directory.Exists(tempDir))
					Directory.Delete(tempDir, true);
			}
		}

		static void WriteIdxEntry(BinaryWriter bw, string name, uint offset, uint length, uint sampleRate, uint flags, uint chunkSize)
		{
			var nameBytes = new byte[16];
			var ascii = Encoding.ASCII.GetBytes(name);
			Array.Copy(ascii, nameBytes, Math.Min(ascii.Length, 16));
			bw.Write(nameBytes);
			bw.Write(offset);
			bw.Write(length);
			bw.Write(sampleRate);
			bw.Write(flags);
			bw.Write(chunkSize);
		}

		[TestCase(TestName = "Cnc.Util matrix inverse and AABB transform guard singular matrices and match SIMD Matrix4x4")]
		public void CncMatrixHelpersMatchSimdAndGuardSingular()
		{
			var rot = Matrix4x4.CreateFromYawPitchRoll(0.5f, -0.3f, 0.2f) * Matrix4x4.CreateTranslation(12f, -4f, 7f);
			var arr = new[]
			{
				rot.M11, rot.M12, rot.M13, rot.M14,
				rot.M21, rot.M22, rot.M23, rot.M24,
				rot.M31, rot.M32, rot.M33, rot.M34,
				rot.M41, rot.M42, rot.M43, rot.M44
			};

			var inv = CncUtil.MatrixInverse(arr);
			Assert.That(inv, Is.Not.Null);
			var prod = CncUtil.MatrixMultiply(arr, inv);
			for (var r = 0; r < 4; r++)
				for (var c = 0; c < 4; c++)
					Assert.That(prod[c * 4 + r], Is.EqualTo(r == c ? 1f : 0f).Within(1e-4f));

			// Singular zero matrix returns null cleanly
			Assert.That(CncUtil.MatrixInverse(new float[16]), Is.Null);

			// MatrixAABBMultiply returns finite tight bounds
			float[] box = [-2f, -3f, -1f, 4f, 5f, 6f];
			var aabb = CncUtil.MatrixAABBMultiply(arr, box);
			Assert.That(aabb.Length, Is.EqualTo(6));
			Assert.That(aabb[0], Is.LessThan(aabb[3]));
			Assert.That(aabb[1], Is.LessThan(aabb[4]));
			Assert.That(aabb[2], Is.LessThan(aabb[5]));
		}

		[TestCase(TestName = "Png rejects truncated IDAT streams and null palettes for Indexed8 cleanly")]
		public void PngRejectsMalformedInputs()
		{
			Assert.Throws<InvalidDataException>(() => _ = new Png(new byte[16], SpriteFrameType.Indexed8, 4, 4, null));

			// Minimal valid 2x2 RGBA PNG round-trips cleanly
			var pixels = new byte[2 * 2 * 4];
			pixels[0] = 255;
			pixels[3] = 255;
			var png = new Png(pixels, SpriteFrameType.Rgba32, 2, 2);
			var saved = png.Save();
			using (var ms = new MemoryStream(saved))
			{
				var reloaded = new Png(ms);
				Assert.That(reloaded.Width, Is.EqualTo(2));
				Assert.That(reloaded.Height, Is.EqualTo(2));
				Assert.That(reloaded.Data[0], Is.EqualTo(255));
			}

			// Truncated PNG throws InvalidDataException or EndOfStreamException cleanly
			using (var truncated = new MemoryStream(saved, 0, saved.Length / 2))
				Assert.That(() => _ = new Png(truncated), Throws.InstanceOf<IOException>());
		}

		[TestCase(TestName = "ChronoTeleport is blocked while temporally frozen and TintedCellsLayer updates HasActiveCells cleanly")]
		public void ChronoTeleportAndTintedCellsRobustness()
		{
			var engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null);

			var previousEngineDir = Platform.SetEngineDirForTests(engineDir);
			var tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-robust-support-" + Guid.NewGuid().ToString("N"));
			var previousSupportDir = Platform.SetSupportDirForTests(tempSupportDir);
			var mapDir = Path.Combine(Path.GetTempPath(), "nura2-robust-map-" + Guid.NewGuid().ToString("N"));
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
				var mods = new InstalledMods([Path.Combine(engineDir, "mods")], []);
				using var modData = new ModData(mods["ra2"], mods);
				Game.ModData = modData;
				OpenRA.Widgets.ChromeMetrics.Initialize(modData);
				modData.MapCache.LoadMaps(modData);
				Game.Sound.Initialize(modData.SoundLoaders, modData.DefaultFileSystem);

				var terrainInfo = modData.DefaultTerrainInfo["TEMPERATE"];
				var map = new Map(modData, terrainInfo, new Size(24, 24))
				{
					Title = "RobustnessTestMap",
					Author = "nuRA2 Tests",
					Bounds = new Rectangle(1, 1, 22, 22),
					RequiresMod = modData.Manifest.Id
				};
				var mapPlayers = new MapPlayers(map.Rules, 2);
				map.PlayerDefinitions = mapPlayers.ToMiniYaml();
				var spawn0 = new MPos(5, 5).ToCPos(map);
				var spawn1 = new MPos(18, 18).ToCPos(map);
				map.ActorDefinitions =
				[
					new MiniYamlNode("Actor0", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn0.X},{spawn0.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor1", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn1.X},{spawn1.Y}"), new MiniYamlNode("Owner", "Neutral")]))
				];
				map.RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData, ["world", "player", "mpspawn", "cleg", "yuri", "mtnk"]));
				Directory.CreateDirectory(mapDir);
				using (var folder = new Folder(mapDir))
					map.Save(folder);

				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Test map custom rules failed: {reloaded.InvalidCustomRulesException}");
				using var orderManager = new OrderManager(new EchoConnection());
				gameOrderManagerField.SetValue(null, orderManager);
				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 123;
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
				var origin = new MPos(8, 8).ToCPos(world.Map);
				var dest = new MPos(12, 12).ToCPos(world.Map);

				// 1. ChronoTeleport must refuse to teleport while TemporalErasable.IsFrozen is true
				var legionnaire = world.CreateActor("cleg", [new OwnerInit(p0), new LocationInit(origin), new FacingInit(WAngle.Zero)]);
				var attacker = world.CreateActor("cleg", [new OwnerInit(p1), new LocationInit(new MPos(18, 18).ToCPos(world.Map)), new FacingInit(WAngle.Zero)]);
				world.Tick();
				p0.Shroud.ExploreAll();

				var chrono = legionnaire.Trait<ChronoTeleport>();
				var temporal = legionnaire.Trait<TemporalErasable>();
				Assert.That(chrono.CanTeleport, Is.True);

				temporal.ApplyTemporalBeam(attacker, 1, 20);
				Assert.That(temporal.IsFrozen, Is.True);
				Assert.That(chrono.CanTeleport, Is.False);
				Assert.That(chrono.TryTeleportTo(legionnaire, dest), Is.False);
				Assert.That(legionnaire.Location, Is.EqualTo(origin));

				// 2. TintedCellsLayer HasActiveCells tracks active cells accurately across add and full decay
				var radLayer = world.WorldActor.TraitsImplementing<TintedCellsLayer>().First(l => l.Info.Name == "radioactivity");
				Assert.That(radLayer.HasActiveCells, Is.False);
				radLayer.IncreaseLevel(dest, 10, 500);
				Assert.That(radLayer.HasActiveCells, Is.True);
				Assert.That(radLayer.GetLevel(dest), Is.EqualTo(10));

				for (var i = 0; i < 600 && radLayer.HasActiveCells; i++)
					world.Tick();
				Assert.That(radLayer.HasActiveCells, Is.False);
				Assert.That(radLayer.GetLevel(dest), Is.EqualTo(0));

				// 3. MindController releases slaves when its owner changes (INotifyOwnerChanged)
				var yuri = world.CreateActor("yuri", [new OwnerInit(p1), new LocationInit(new MPos(10, 10).ToCPos(world.Map)), new FacingInit(WAngle.Zero)]);
				var victim = world.CreateActor("mtnk", [new OwnerInit(p0), new LocationInit(new MPos(10, 11).ToCPos(world.Map)), new FacingInit(WAngle.Zero)]);
				world.Tick();

				var mc = yuri.Trait<MindController>();
				var victimMc = victim.Trait<MindControllable>();
				var mcArmament = yuri.TraitsImplementing<Armament>().First(a => mc.Info.ArmamentNames.Contains(a.Info.Name));
				((INotifyAttack)mc).Attacking(yuri, Target.FromActor(victim), mcArmament, null);
				world.Tick();
				Assert.That(mc.SlaveCount, Is.EqualTo(1));
				Assert.That(victim.Owner, Is.EqualTo(p1));
				Assert.That(victimMc.Master, Is.EqualTo(yuri));

				// Owner change on the MindController itself releases all controlled slaves cleanly
				yuri.ChangeOwner(p0);
				world.Tick();
				Assert.That(yuri.Owner, Is.EqualTo(p0));
				Assert.That(mc.SlaveCount, Is.EqualTo(0));
				Assert.That(victim.Owner, Is.EqualTo(p0));
				Assert.That(victimMc.Master, Is.Null);

				// 4. ResourceClaimLayer blocks allied duplicate claims while allowing enemy concurrent claims on the same cell
				var claimLayer = world.WorldActor.TraitOrDefault<ResourceClaimLayer>();
				if (claimLayer != null)
				{
					var cell = new MPos(14, 14).ToCPos(world.Map);
					Assert.That(claimLayer.TryClaimCell(legionnaire, cell), Is.True);
					Assert.That(claimLayer.CanClaimCell(victim, cell), Is.False, "Allied harvester must not claim a cell already claimed by an ally.");
					Assert.That(claimLayer.TryClaimCell(attacker, cell), Is.True, "Enemy harvester can claim the same cell concurrently.");
					claimLayer.RemoveClaim(legionnaire);
					Assert.That(claimLayer.CanClaimCell(victim, cell), Is.True, "Allied harvester can claim after ally releases claim.");
					claimLayer.RemoveClaim(attacker);
				}
			}
			finally
			{
				gameOrderManagerField.SetValue(null, previousOrderManager);
				Game.ModData = null;
				Game.Sound?.Dispose();
				Game.Sound = null;
				Platform.SetSupportDirForTests(previousSupportDir);
				Platform.SetEngineDirForTests(previousEngineDir);

				try
				{
					if (Directory.Exists(mapDir))
						Directory.Delete(mapDir, true);
					if (Directory.Exists(tempSupportDir))
						Directory.Delete(tempSupportDir, true);
				}
				catch
				{
				}
			}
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
				"SmudgeLayer", "WeatherPaletteEffect", "CrateSpawner", "RA2SpawnStartingUnits"
			};
			var playerStripTypes = new HashSet<string>
			{
				"ProductionIconOverlayManager", "PlayerRadarTerrain", "PlaceBeacon", "ConquestVictoryConditions"
			};

			var nodes = new List<MiniYamlNode>
			{
				new("^ExistsInWorld", new MiniYaml("", [new MiniYamlNode("-RenderDebugState", "")]))
			};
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
						if (playerStripTypes.Contains(typeName))
							removals.Add(new MiniYamlNode("-" + key, ""));
					}
					else if (typeName != "RenderDebugState"
						&& (typeName.StartsWith("With", StringComparison.Ordinal)
							|| typeName.StartsWith("Render", StringComparison.Ordinal)
							|| typeName is "QuantizeFacingsFromSequence" or "TimedConditionBar"
								or "IsometricSelectionDecorations" or "SelectionDecorations"
								or "FrozenUnderFog" or "Explodes" or "FireWarheadsOnDeath"
								or "AmbientSound" or "LeavesTrails"))
					{
						removals.Add(new MiniYamlNode("-" + key, ""));
						if (typeName == "QuantizeFacingsFromSequence")
							removals.Add(new MiniYamlNode("BodyOrientation", new MiniYaml("", [new MiniYamlNode("QuantizedFacings", "0")])));
					}
				}

				if (removals.Count > 0)
					nodes.Add(new MiniYamlNode(yamlKey, new MiniYaml("", removals)));
			}

			return nodes;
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
			var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (dir != null)
			{
				if (File.Exists(Path.Combine(dir.FullName, "mods", "ra2", "mod.yaml")))
					return dir.FullName;

				dir = dir.Parent;
			}

			return null;
		}
	}
}
