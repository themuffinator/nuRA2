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
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRA.FileFormats;
using OpenRA.FileSystem;
using OpenRA.GameRules;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.FileFormats;
using OpenRA.Mods.Cnc.FileSystem;
using OpenRA.Mods.Cnc.SpriteLoaders;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.HitShapes;
using OpenRA.Mods.Common.Pathfinder;
using OpenRA.Mods.Common.SpriteLoaders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.BotModules.Squads;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.RA2.Traits.SupportPowers;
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

		[TestCase(TestName = "VideoSubtitleTrack finds long overlapping cues via prefix max and rejects non-finite timestamps")]
		public void VideoSubtitleTrackOverlappingAndNonFiniteTimes()
		{
			var cues = new List<VideoSubtitleCue>
			{
				new(0.0, 120.0, "Long spanning cue")
			};

			for (var i = 0; i < 40; i++)
				cues.Add(new VideoSubtitleCue(1.0 + i * 2.0, 1.5 + i * 2.0, $"Short cue {i}"));

			var track = new VideoSubtitleTrack(cues.ToArray());

			Assert.That(track.GetTextAt(double.NaN), Is.Null);
			Assert.That(track.GetTextAt(double.PositiveInfinity), Is.Null);
			Assert.That(track.GetTextAt(double.NegativeInfinity), Is.Null);
			Assert.That(track.GetTextAt(-5.0), Is.Null);

			// At t = 78.75s (well past 30s and after 39 short cues), the spanning cue must still be found
			Assert.That(track.GetTextAt(78.75), Is.EqualTo("Long spanning cue"));
			Assert.That(track.GetTextAt(125.0), Is.Null);
		}

		[TestCase(TestName = "BinkVideo rejects malformed headers, out-of-bounds frame tables, and zero audio sample rate")]
		public void BinkVideoRejectsMalformedHeadersAndZeroSampleRate()
		{
			// Craft minimal 44-byte BIKi header with configurable dimensions/FPS/audio sample rate
			static byte[] MakeBinkHeader(uint frameCount, uint width, uint height, uint fpsNum, uint fpsDen, uint audioTracks, ushort sampleRate = 22050)
			{
				using var ms = new MemoryStream();
				using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);
				bw.Write(Encoding.ASCII.GetBytes("BIKi"));
				bw.Write(128u); // fileSize
				bw.Write(frameCount);
				bw.Write(64u); // largestFrameSize
				bw.Write(frameCount); // numFrames2
				bw.Write(width);
				bw.Write(height);
				bw.Write(fpsNum);
				bw.Write(fpsDen);
				bw.Write(0u); // videoFlags
				bw.Write(audioTracks);
				for (var i = 0; i < audioTracks; i++)
					bw.Write(1024u); // maxInMem
				for (var i = 0; i < audioTracks; i++)
				{
					bw.Write(sampleRate);
					bw.Write((ushort)0); // flags
				}

				for (var i = 0; i < audioTracks; i++)
					bw.Write(0u); // trackId

				// Frame index table: frameCount + 1 offsets
				var tableEnd = (uint)(ms.Position + (frameCount + 1) * 4);
				for (var i = 0; i <= frameCount; i++)
					bw.Write(tableEnd + (uint)i * 4);

				// Dummy frame bytes
				bw.Write(new byte[16]);
				return ms.ToArray();
			}

			// Zero audio sample rate must be rejected with InvalidDataException
			var badAudio = MakeBinkHeader(1, 16, 16, 15, 1, audioTracks: 1, sampleRate: 0);
			Assert.That(BinkVideo.TryReadHeader(new MemoryStream(badAudio), out _), Is.False);
			Assert.That(() => new BinkVideo(new MemoryStream(badAudio), false), Throws.InstanceOf<InvalidDataException>());

			// Zero / absurd dimensions rejected cleanly
			var zeroDim = MakeBinkHeader(1, 0, 16, 15, 1, audioTracks: 0);
			Assert.That(() => new BinkVideo(new MemoryStream(zeroDim), false), Throws.InstanceOf<InvalidDataException>());

			var hugeDim = MakeBinkHeader(1, 16384, 16384, 15, 1, audioTracks: 0);
			Assert.That(() => new BinkVideo(new MemoryStream(hugeDim), false), Throws.InstanceOf<InvalidDataException>());

			// Zero FPS denominator rejected cleanly
			var badFps = MakeBinkHeader(1, 16, 16, 15, 0, audioTracks: 0);
			Assert.That(() => new BinkVideo(new MemoryStream(badFps), false), Throws.InstanceOf<InvalidDataException>());

			// Valid header succeeds TryReadHeader
			var validHeader = MakeBinkHeader(1, 16, 16, 15, 1, audioTracks: 1, sampleRate: 22050);
			Assert.That(BinkVideo.TryReadHeader(new MemoryStream(validHeader), out var header), Is.True);
			Assert.That(header.AudioTracks.Length, Is.EqualTo(1));
			Assert.That(header.AudioTracks[0].SampleRate, Is.EqualTo(22050));
		}

		[TestCase(TestName = "Server save path resolver blocks traversal while allowing clean save filenames")]
		public void ServerSavePathTraversalGuard()
		{
			var tryResolve = typeof(Server.Server).GetMethod("TryResolveSafeSavePath", BindingFlags.Static | BindingFlags.NonPublic);
			Assert.That(tryResolve, Is.Not.Null, "Expected Server.TryResolveSafeSavePath helper.");

			var saveRoot = Path.Combine(Path.GetTempPath(), "nura2-save-root-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(saveRoot);
			try
			{
				bool Invoke(string candidate, out string sanitized, out string resolved)
				{
					var args = new object[] { saveRoot, candidate, null, null };
					var ok = (bool)tryResolve.Invoke(null, args);
					sanitized = (string)args[2];
					resolved = (string)args[3];
					return ok;
				}

				var fullRoot = Path.GetFullPath(saveRoot);
				Assert.That(Invoke("quicksave.orasav", out var cleanName, out var cleanPath), Is.True);
				Assert.That(cleanName, Is.EqualTo("quicksave.orasav"));
				Assert.That(Path.GetDirectoryName(cleanPath), Is.EqualTo(fullRoot));

				// Traversal attempts either fail outright or are neutralized into direct children inside saveRoot
				foreach (var attack in new[] { "../escape.orasav", "..\\escape.orasav", "sub/nested.orasav", Path.Combine(Path.GetTempPath(), "abs.orasav") })
				{
					if (Invoke(attack, out _, out var resolved))
						Assert.That(Path.GetDirectoryName(resolved), Is.EqualTo(fullRoot), $"Resolved path escaped save root for '{attack}'.");
				}

				Assert.That(Invoke(".", out _, out _), Is.False);
				Assert.That(Invoke("..", out _, out _), Is.False);
				Assert.That(Invoke("", out _, out _), Is.False);
				Assert.That(Invoke("   ", out _, out _), Is.False);
			}
			finally
			{
				if (Directory.Exists(saveRoot))
					Directory.Delete(saveRoot, true);
			}
		}

		[TestCase(TestName = "Round 2 RA2 invariants: Iron Curtain blocks temporal/parasite/MC, Engineer self-defuse blocked, Chronoshift batch keeps formation")]
		public void Round2RA2GameplayInvariants()
		{
			var engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null);

			var previousEngineDir = Platform.SetEngineDirForTests(engineDir);
			var tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-r2-support-" + Guid.NewGuid().ToString("N"));
			var previousSupportDir = Platform.SetSupportDirForTests(tempSupportDir);
			var mapDir = Path.Combine(Path.GetTempPath(), "nura2-r2-map-" + Guid.NewGuid().ToString("N"));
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
				var map = new Map(modData, terrainInfo, new Size(28, 28))
				{
					Title = "Round2InvariantsMap",
					Author = "nuRA2 Tests",
					Bounds = new Rectangle(1, 1, 26, 26),
					RequiresMod = modData.Manifest.Id
				};
				var mapPlayers = new MapPlayers(map.Rules, 2);
				map.PlayerDefinitions = mapPlayers.ToMiniYaml();
				var spawn0 = new MPos(5, 5).ToCPos(map);
				var spawn1 = new MPos(22, 22).ToCPos(map);
				map.ActorDefinitions =
				[
					new MiniYamlNode("Actor0", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn0.X},{spawn0.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor1", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn1.X},{spawn1.Y}"), new MiniYamlNode("Owner", "Neutral")]))
				];
				map.RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData,
					["world", "player", "mpspawn", "cleg", "yuri", "mtnk", "dron", "engineer", "gacsph", "nairon"]));
				Directory.CreateDirectory(mapDir);
				using (var folder = new Folder(mapDir))
					map.Save(folder);

				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Test map custom rules failed: {reloaded.InvalidCustomRulesException}");
				using var orderManager = new OrderManager(new EchoConnection());
				gameOrderManagerField.SetValue(null, orderManager);
				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 456;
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
				p0.Shroud.ExploreAll();
				p1.Shroud.ExploreAll();

				// 1. Iron Curtained tank must reject TemporalErasable, Parasiteable, and MindController
				var tankCell = new MPos(10, 10).ToCPos(world.Map);
				var tank = world.CreateActor("mtnk", [new OwnerInit(p0), new LocationInit(tankCell), new FacingInit(WAngle.Zero)]);
				var cleg = world.CreateActor("cleg", [new OwnerInit(p1), new LocationInit(new MPos(22, 10).ToCPos(world.Map)), new FacingInit(WAngle.Zero)]);
				var drone = world.CreateActor("dron", [new OwnerInit(p1), new LocationInit(new MPos(22, 11).ToCPos(world.Map)), new FacingInit(WAngle.Zero)]);
				var yuri = world.CreateActor("yuri", [new OwnerInit(p1), new LocationInit(new MPos(22, 12).ToCPos(world.Map)), new FacingInit(WAngle.Zero)]);
				tank.TraitOrDefault<AutoTarget>()?.SetStance(tank, UnitStance.HoldFire);
				cleg.TraitOrDefault<AutoTarget>()?.SetStance(cleg, UnitStance.HoldFire);
				drone.TraitOrDefault<AutoTarget>()?.SetStance(drone, UnitStance.HoldFire);
				yuri.TraitOrDefault<AutoTarget>()?.SetStance(yuri, UnitStance.HoldFire);
				world.Tick();

				var icToken = tank.GrantCondition("invulnerability");
				world.Tick();

				var temporal = tank.Trait<TemporalErasable>();
				temporal.ApplyTemporalBeam(cleg, 10, 20);
				Assert.That(temporal.IsFrozen, Is.False, "Iron Curtained tank must not be frozen by Chrono Legionnaire.");

				var parasiteable = tank.Trait<Parasiteable>();
				Assert.That(parasiteable.AttachParasite(drone, "TerrorDrone", 25, 25, 100, false, false, default, null, null, null, null, null, null, null),
					Is.False, "Iron Curtained tank must reject Terror Drone.");
				Assert.That(parasiteable.IsParasitized, Is.False);

				var mc = yuri.Trait<MindController>();
				var mcArmament = yuri.TraitsImplementing<Armament>().First(a => mc.Info.ArmamentNames.Contains(a.Info.Name));
				((INotifyAttack)mc).Attacking(yuri, Target.FromActor(tank), mcArmament, null);
				world.Tick();
				Assert.That(mc.SlaveCount, Is.EqualTo(0), "Iron Curtained tank must not be mind-controlled.");
				Assert.That(tank.Owner, Is.EqualTo(p0));

				tank.RevokeCondition(icToken);
				world.Tick();

				// 2. Engineer cannot defuse a Crazy Ivan bomb attached to itself
				var eng = world.CreateActor("engineer", [new OwnerInit(p0), new LocationInit(new MPos(15, 10).ToCPos(world.Map)), new FacingInit(WAngle.Zero)]);
				world.Tick();
				var bombable = eng.Trait<IvanBombable>();
				var defuser = eng.Trait<DefusesIvanBomb>();
				var bombWeapon = world.Map.Rules.Weapons.Values.First();
				Assert.That(bombable.AttachBomb(cleg, bombWeapon, 100), Is.True);
				Assert.That(bombable.HasBomb, Is.True);

				var orderTargeter = ((IIssueOrder)defuser).Orders.First();
				var modsFlags = TargetModifiers.None;
				string cursor = null;
				Assert.That(orderTargeter.CanTarget(eng, Target.FromActor(eng), ref modsFlags, ref cursor), Is.False,
					"Engineer must not be able to target itself for Ivan bomb defusal.");

				((IResolveOrder)defuser).ResolveOrder(eng, new Order(DefusesIvanBomb.DefuseOrderID, eng, Target.FromActor(eng), false));
				world.Tick();
				Assert.That(bombable.HasBomb, Is.True, "Forged self-defuse order must not disarm the Engineer's own bomb.");

				// 3. Overlapping Chronosphere batch shift must preserve exact relative formation regardless of ActorID order
				var sphere = world.CreateActor("gacsph", [new OwnerInit(p0), new LocationInit(new MPos(4, 18).ToCPos(world.Map))]);
				var baseCell = new MPos(12, 16).ToCPos(world.Map);
				var step = new CVec(1, 0);

				// Spawn rear tank FIRST (lowest ActorID) and front tank LAST (highest ActorID) to trigger the classic ActorID-order collision bug
				var rearTank = world.CreateActor("mtnk", [new OwnerInit(p0), new LocationInit(baseCell), new FacingInit(WAngle.Zero)]);
				var midTank = world.CreateActor("mtnk", [new OwnerInit(p0), new LocationInit(baseCell + step), new FacingInit(WAngle.Zero)]);
				var frontTank = world.CreateActor("mtnk", [new OwnerInit(p0), new LocationInit(baseCell + step + step), new FacingInit(WAngle.Zero)]);
				rearTank.TraitOrDefault<AutoTarget>()?.SetStance(rearTank, UnitStance.HoldFire);
				midTank.TraitOrDefault<AutoTarget>()?.SetStance(midTank, UnitStance.HoldFire);
				frontTank.TraitOrDefault<AutoTarget>()?.SetStance(frontTank, UnitStance.HoldFire);
				world.Tick();

				var chronoPower = sphere.Trait<RA2ChronoshiftPower>();
				var spm = p0.PlayerActor.Trait<SupportPowerManager>();
				var srcCenter = baseCell + step;
				var dstCenter = srcCenter + step; // Overlap by 2 cells!
				chronoPower.Activate(sphere, new Order("Chronoshift", sphere, Target.FromCell(world, dstCenter), false) { ExtraLocation = srcCenter }, spm);
				world.Tick();
				world.Tick();

				Assert.That(rearTank.Location, Is.EqualTo(baseCell + step), "Rear tank must shift cleanly into mid tank's vacated cell without scattering.");
				Assert.That(midTank.Location, Is.EqualTo(baseCell + step + step), "Mid tank must shift cleanly into front tank's vacated cell.");
				Assert.That(frontTank.Location, Is.EqualTo(baseCell + step + step + step), "Front tank must shift cleanly to the new front cell.");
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

		sealed class DummyEditorAction : IEditorAction
		{
			public int DoCount { get; private set; }
			public int UndoCount { get; private set; }
			public string Text => "Dummy";
			public void Execute() { DoCount++; }
			public void Do() { DoCount++; }
			public void Undo() { UndoCount++; }
		}

		[TestCase(TestName = "Round 3: HitShapes include vertical Z distance and SpreadDamageWarhead falloff handles 1-element and inner Range cleanly")]
		public void Round3HitShapeAndFalloffInvariants()
		{
			var rect = new RectangleShape(new int2(-512, -512), new int2(512, 512));
			rect.Initialize();
			Assert.That(rect.DistanceFromEdge(new WVec(0, 0, 0)), Is.EqualTo(WDist.Zero));
			Assert.That(rect.DistanceFromEdge(new WVec(0, 0, 1024)), Is.EqualTo(new WDist(1024)));
			Assert.That(rect.DistanceFromEdge(new WVec(1536, 0, 1024)).Length, Is.GreaterThan(1024));

			var capsule = new CapsuleShape(new int2(-512, 0), new int2(512, 0), new WDist(256));
			capsule.Initialize();
			Assert.That(capsule.DistanceFromEdge(new WVec(0, 0, 0)), Is.EqualTo(WDist.Zero));
			Assert.That(capsule.DistanceFromEdge(new WVec(0, 0, 1024)), Is.EqualTo(new WDist(1024)));

			var getFalloff = typeof(SpreadDamageWarhead).GetMethod("GetDamageFalloff", BindingFlags.Instance | BindingFlags.NonPublic);
			Assert.That(getFalloff, Is.Not.Null);

			var singleRange = new SpreadDamageWarhead();
			FieldLoader.Load(singleRange, new MiniYaml("", MiniYaml.FromString("Range: 512\nFalloff: 80, 0", "test")));
			((IRulesetLoaded<WeaponInfo>)singleRange).RulesetLoaded(null, null);
			Assert.That((int)getFalloff.Invoke(singleRange, [0]), Is.EqualTo(80));
			Assert.That((int)getFalloff.Invoke(singleRange, [512]), Is.EqualTo(80));
			Assert.That((int)getFalloff.Invoke(singleRange, [513]), Is.EqualTo(0));

			var nonZeroInner = new SpreadDamageWarhead();
			FieldLoader.Load(nonZeroInner, new MiniYaml("", MiniYaml.FromString("Range: 256, 1024\nFalloff: 100, 0", "test")));
			((IRulesetLoaded<WeaponInfo>)nonZeroInner).RulesetLoaded(null, null);
			Assert.That((int)getFalloff.Invoke(nonZeroInner, [0]), Is.EqualTo(100));
			Assert.That((int)getFalloff.Invoke(nonZeroInner, [256]), Is.EqualTo(100));
			Assert.That((int)getFalloff.Invoke(nonZeroInner, [640]), Is.EqualTo(50));
			Assert.That((int)getFalloff.Invoke(nonZeroInner, [1024]), Is.EqualTo(0));
		}

		[TestCase(TestName = "Round 3: EditorActionManager terminates Rewind/Forward on missing IDs and loaders reject malformed bounds cleanly")]
		public void Round3EditorAndLoaderHardening()
		{
			var manager = new EditorActionManager();
			Assert.That(manager.HasUnsavedItems(), Is.False);
			manager.Rewind(999);
			manager.Forward(999);

			var root = new DummyEditorAction();
			var action1 = new DummyEditorAction();
			var action2 = new DummyEditorAction();
			manager.Add(root);
			manager.Add(action1);
			manager.Add(action2);

			// Missing target ID must unwind cleanly and terminate without looping
			manager.Rewind(999);
			Assert.That(manager.HasUndos(), Is.False);
			Assert.That(manager.HasRedos(), Is.True);
			Assert.That(action1.UndoCount, Is.EqualTo(1));
			Assert.That(action2.UndoCount, Is.EqualTo(1));

			manager.Forward(999);
			Assert.That(manager.HasRedos(), Is.False);
			Assert.That(action1.DoCount, Is.EqualTo(2));
			Assert.That(action2.DoCount, Is.EqualTo(2));

			// Truncated archive streams must return false instead of throwing EndOfStreamException
			IPackageLoader bigLoader = new BigLoader();
			IPackageLoader megLoader = new MegV3Loader();
			using (var tiny = new MemoryStream([1, 2, 3]))
			{
				Assert.That(bigLoader.TryParsePackage(tiny, "tiny.big", null, out _), Is.False);
				tiny.Position = 0;
				Assert.That(megLoader.TryParsePackage(tiny, "tiny.meg", null, out _), Is.False);
			}

			// Malformed TMP TS with excessive extra bounds must throw InvalidDataException
			using (var badTmp = new MemoryStream())
			{
				using (var bw = new BinaryWriter(badTmp, Encoding.ASCII, leaveOpen: true))
				{
					bw.Write(1u); // templateWidth
					bw.Write(1u); // templateHeight
					bw.Write(48u); // sx
					bw.Write(24u); // sy
					bw.Write(20u); // offset[0] -> byte 20
					bw.Write(0); // x
					bw.Write(0); // y
					bw.Write(0); // extraOffset
					bw.Write(48 * 24 / 2 + 52); // zOffset signature checked by IsTmpTS
					bw.Write(0); // extraZOffset
					bw.Write(0); // extraX
					bw.Write(0); // extraY
					bw.Write(5000); // extraWidth (> 4096 cap)
					bw.Write(5000); // extraHeight
					bw.Write(1u); // flags = hasExtra
					bw.Write(new byte[12]); // rest of 52-byte tile header
				}

				badTmp.Position = 0;
				var tmpLoader = new TmpTSLoader();
				Assert.Throws<InvalidDataException>(() => tmpLoader.TryParseSprite(badTmp, "bad.tem", out _, out _));
			}

			// Valid 60x30 RA2 isometric TMP tile (whose final row j=29 has width == 0) must unpack cleanly
			using (var validRa2Tmp = new MemoryStream())
			{
				using (var bw = new BinaryWriter(validRa2Tmp, Encoding.ASCII, leaveOpen: true))
				{
					bw.Write(1u); // templateWidth
					bw.Write(1u); // templateHeight
					bw.Write(60u); // sx
					bw.Write(30u); // sy
					bw.Write(20u); // offset[0] -> byte 20
					bw.Write(0); // x
					bw.Write(0); // y
					bw.Write(0); // extraOffset
					bw.Write(60 * 30 / 2 + 52); // zOffset signature checked by IsTmpTS
					bw.Write(0); // extraZOffset
					bw.Write(0); // extraX
					bw.Write(0); // extraY
					bw.Write(0); // extraWidth
					bw.Write(0); // extraHeight
					bw.Write(0u); // flags
					bw.Write(new byte[12]); // rest of 52-byte tile header
					bw.Write(new byte[60 * 30 / 2]); // tile color data (900 bytes)
					bw.Write(new byte[60 * 30 / 2]); // tile depth data (900 bytes)
				}

				validRa2Tmp.Position = 0;
				var tmpLoader = new TmpTSLoader();
				Assert.That(tmpLoader.TryParseSprite(validRa2Tmp, "valid60x30.tem", out var frames, out _), Is.True);
				Assert.That(frames.Length, Is.EqualTo(2));
				Assert.That(frames[0].Size, Is.EqualTo(new Size(60, 30)));
			}

			// Malformed SHP TS Format 3 scanline exceeding stream length must throw InvalidDataException
			using (var badShp = new MemoryStream())
			{
				using (var bw = new BinaryWriter(badShp, Encoding.ASCII, leaveOpen: true))
				{
					bw.Write((ushort)0); // reserved
					bw.Write((ushort)4); // width
					bw.Write((ushort)4); // height
					bw.Write((ushort)1); // imageCount
					bw.Write((ushort)0); // x
					bw.Write((ushort)0); // y
					bw.Write((ushort)4); // frame width
					bw.Write((ushort)4); // frame height
					bw.Write((byte)3); // Format 3 (RLE-zero)
					bw.Write(new byte[11]);
					bw.Write(32u); // FileOffset -> byte 32
					bw.Write((ushort)500); // scanline length claiming 498 bytes when stream ends here
				}

				badShp.Position = 0;
				var shpLoader = new ShpTSLoader();
				Assert.Throws<InvalidDataException>(() => shpLoader.TryParseSprite(badShp, "bad.shp", out _, out _));
			}
		}

		[TestCase(TestName = "Round 4 SharedFileSegmentStream supports slicing, ref-counted disposal, and concurrent lock-free reads")]
		public void Round4SharedFileSegmentStreamConcurrentReadsAndSlicing()
		{
			var tempFile = Path.Combine(Path.GetTempPath(), "nura2-r4-seg-" + Guid.NewGuid().ToString("N") + ".bin");
			try
			{
				const int FileSize = 65536;
				var expected = new byte[FileSize];
				for (var i = 0; i < expected.Length; i++)
					expected[i] = (byte)((i * 31 + 17) & 0xFF);

				File.WriteAllBytes(tempFile, expected);

				SharedFileSegmentStream outerSlice;
				SharedFileSegmentStream nestedSlice;
				using (var handle = new SharedFileHandle(tempFile))
				{
					outerSlice = new SharedFileSegmentStream(handle, 1024, 32768);
					nestedSlice = outerSlice.CreateSlice(512, 8192);
				}

				// Both slices must remain readable after the owner handle released its own reference.
				using (outerSlice)
				using (nestedSlice)
				{
					// Small buffered reads + ReadByte
					Assert.That(outerSlice.ReadByte(), Is.EqualTo(expected[1024]));
					var small = new byte[128];
					Assert.That(outerSlice.Read(small, 0, small.Length), Is.EqualTo(128));
					Assert.That(small, Is.EqualTo(expected.AsSpan(1025, 128).ToArray()));

					// Bulk direct RandomAccess.Read (>= 4096 bytes)
					outerSlice.Seek(2000, SeekOrigin.Begin);
					var bulk = new byte[12000];
					Assert.That(outerSlice.Read(bulk, 0, bulk.Length), Is.EqualTo(12000));
					Assert.That(bulk, Is.EqualTo(expected.AsSpan(1024 + 2000, 12000).ToArray()));

					// Nested slice verifies relative offset + parallel multi-thread reads
					var tasks = new Task[8];
					for (var t = 0; t < tasks.Length; t++)
					{
						var sliceIndex = t;
						tasks[t] = Task.Run(() =>
						{
							using var worker = nestedSlice.CreateSlice(sliceIndex * 1024, 1024);
							var buf = new byte[1024];
							var read = worker.Read(buf, 0, buf.Length);
							Assert.That(read, Is.EqualTo(1024));
							Assert.That(buf, Is.EqualTo(expected.AsSpan(1024 + 512 + sliceIndex * 1024, 1024).ToArray()));
						});
					}

					Task.WaitAll(tasks);
				}
			}
			finally
			{
				if (File.Exists(tempFile))
					File.Delete(tempFile);
			}
		}

		[TestCase(TestName = "Round 4 ScreenShaker ignores non-positive parameters and ticks safely without a WorldRenderer")]
		public void Round4ScreenShakerGuardsAndNullRenderer()
		{
			var shaker = new ScreenShaker(new ScreenShakerInfo());
			shaker.AddEffect(0, WPos.Zero, 10);
			shaker.AddEffect(-5, WPos.Zero, 10);
			shaker.AddEffect(10, WPos.Zero, 0);
			shaker.AddEffect(10, WPos.Zero, -4);
			shaker.AddEffect(3, WPos.Zero, 15);

			Assert.DoesNotThrow(() =>
			{
				for (var i = 0; i < 6; i++)
					((ITick)shaker).Tick(null);
			});
		}

		[TestCase(TestName = "Round 4 engine/common invariants: LazyTerrain, Map.Resize, Shroud, ActorMap, ExternalCondition, Refinery, Fuzzy AI, GridPathGraph")]
		public void Round4CoreEngineAndCommonTraitInvariants()
		{
			var engineDir = FindEngineDirectory();
			Assert.That(engineDir, Is.Not.Null);

			var previousEngineDir = Platform.SetEngineDirForTests(engineDir);
			var tempSupportDir = Path.Combine(Path.GetTempPath(), "nura2-r4-support-" + Guid.NewGuid().ToString("N"));
			var previousSupportDir = Platform.SetSupportDirForTests(tempSupportDir);
			var mapDir = Path.Combine(Path.GetTempPath(), "nura2-r4-map-" + Guid.NewGuid().ToString("N"));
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

				// 1. LazyTerrainDictionary loads tilesets on demand without failing on unknown keys.
				Assert.That(modData.DefaultTerrainInfo.ContainsKey("TEMPERATE"), Is.True);
				Assert.That(modData.DefaultTerrainInfo.TryGetValue("TEMPERATE", out var terrainInfo), Is.True);
				Assert.That(terrainInfo, Is.Not.Null);
				Assert.That(modData.DefaultTerrainInfo.TryGetValue("NONEXISTENT_TILESET", out _), Is.False);

				// 2. Map.Resize safely resizes CustomTerrain, clears caches, and refreshes AllEdgeCells.
				var resizable = new Map(modData, terrainInfo, new Size(16, 16));
				resizable.Resize(24, 20);
				Assert.That(resizable.MapSize, Is.EqualTo(new Size(24, 20)));
				Assert.That(resizable.CustomTerrain.Size, Is.EqualTo(new Size(24, 20)));
				Assert.That(resizable.AllEdgeCells.Count, Is.GreaterThan(0));
				Assert.DoesNotThrow(() => resizable.GetTerrainIndex(new MPos(22, 18)));

				// Build a lightweight headless RA2 world for runtime trait invariants.
				var map = new Map(modData, terrainInfo, new Size(28, 28))
				{
					Title = "Round4InvariantsMap",
					Author = "nuRA2 Tests",
					Bounds = new Rectangle(1, 1, 26, 26),
					RequiresMod = modData.Manifest.Id
				};
				var mapPlayers = new MapPlayers(map.Rules, 2);
				map.PlayerDefinitions = mapPlayers.ToMiniYaml();
				var spawn0 = new MPos(5, 5).ToCPos(map);
				var spawn1 = new MPos(22, 22).ToCPos(map);
				map.ActorDefinitions =
				[
					new MiniYamlNode("Actor0", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn0.X},{spawn0.Y}"), new MiniYamlNode("Owner", "Neutral")])),
					new MiniYamlNode("Actor1", new MiniYaml("mpspawn", [new MiniYamlNode("Location", $"{spawn1.X},{spawn1.Y}"), new MiniYamlNode("Owner", "Neutral")]))
				];
				map.RuleDefinitions = new MiniYaml("", BuildHeadlessRules(modData,
					["world", "player", "mpspawn", "mtnk", "e1", "garefn", "gapowr"]));
				Directory.CreateDirectory(mapDir);
				using (var folder = new Folder(mapDir))
					map.Save(folder);

				var reloaded = new Map(modData, new Folder(mapDir));
				Assert.That(reloaded.InvalidCustomRules, Is.False,
					$"Test map custom rules failed: {reloaded.InvalidCustomRulesException}");
				using var orderManager = new OrderManager(new EchoConnection());
				gameOrderManagerField.SetValue(null, orderManager);
				var lobbyInfo = orderManager.LobbyInfo;
				lobbyInfo.GlobalSettings.RandomSeed = 789;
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

				// 3. Shroud updates Hash and Explored state even with zero OnShroudChanged subscribers.
				var shroudHashBefore = p0.Shroud.Hash;
				var revealCell = new MPos(14, 14).ToCPos(world.Map);
				p0.Shroud.AddSource(this, Shroud.SourceType.Visibility, world.Map.ProjectedCellsCovering(revealCell.ToMPos(world.Map)).ToArray());
				world.Tick();
				Assert.That(p0.Shroud.IsExplored(revealCell), Is.True,
					"Shroud must flush dirty explored cells even when no OnShroudChanged listeners exist.");
				Assert.That(p0.Shroud.Hash, Is.Not.EqualTo(shroudHashBefore));
				p0.Shroud.RemoveSource(this);

				// 4. ActorMap.RemovePosition on the same tick as UpdatePosition must not re-add the actor on Tick().
				var actorMap = (ActorMap)world.ActorMap;
				var tankCell = new MPos(10, 10).ToCPos(world.Map);
				var tank = world.CreateActor("mtnk", [new OwnerInit(p0), new LocationInit(tankCell), new FacingInit(WAngle.Zero)]);
				world.Tick();
				actorMap.UpdatePosition(tank, tank.Trait<IPositionable>());
				actorMap.RemovePosition(tank, tank.Trait<IPositionable>());
				world.Tick();
				Assert.That(actorMap.ActorsInBox(tank.CenterPosition - new WVec(512, 512, 0), tank.CenterPosition + new WVec(512, 512, 0)),
					Does.Not.Contain(tank), "Same-tick UpdatePosition + RemovePosition must not leak the actor back into proximity bins.");
				actorMap.AddPosition(tank, tank.Trait<IPositionable>());

				// 5. ExternalCondition revoking a timed token after same-source permanent grant must work cleanly.
				var extCond = tank.TraitsImplementing<ExternalCondition>().FirstOrDefault();
				if (extCond != null)
				{
					var src = new object();
					var permToken = extCond.GrantCondition(tank, src);
					var timedToken = extCond.GrantCondition(tank, src, duration: 50);
					Assert.That(permToken, Is.Not.EqualTo(Actor.InvalidConditionToken));
					Assert.That(timedToken, Is.Not.EqualTo(Actor.InvalidConditionToken));
					Assert.That(extCond.TryRevokeCondition(tank, src, timedToken), Is.True,
						"Revoking a timed token when the same source also holds a permanent token must succeed.");
					Assert.That(extCond.TryRevokeCondition(tank, src, permToken), Is.True);
				}

				// 6. AttackOrFleeFuzzy handles 0-damage & 0-speed actors (0/0) without NaN or exceptions.
				var powr0 = world.CreateActor("gapowr", [new OwnerInit(p0), new LocationInit(new MPos(6, 12).ToCPos(world.Map))]);
				var powr1 = world.CreateActor("gapowr", [new OwnerInit(p1), new LocationInit(new MPos(18, 12).ToCPos(world.Map))]);
				world.Tick();
				Assert.DoesNotThrow(() => AttackOrFleeFuzzy.Default.CanAttack([powr0], [powr1]));

				// 7. GridPathGraph isolates layer 0 from custom movement layer indices without aliasing.
				var locomotor = world.WorldActor.TraitsImplementing<Locomotor>().First();
				var grid = new Grid(new CPos(4, 4), new CPos(8, 8), false);
				using var graph = new GridPathGraph(locomotor, tank, world, BlockedByActor.None, null, null, false, false, grid);
				var layer0Cell = new CPos(5, 5, 0);
				graph[layer0Cell] = new CellInfo(CellStatus.Closed, 10, 20, layer0Cell);
				Assert.That(graph[layer0Cell].Status, Is.EqualTo(CellStatus.Closed));
				if (locomotor.EnabledCustomMovementLayers.Length > 0)
				{
					var customLayer = locomotor.EnabledCustomMovementLayers[0].Index;
					var customCell = new CPos(5, 5, customLayer);
					Assert.That(graph[customCell].Status, Is.EqualTo(CellStatus.Unvisited),
						"Setting layer 0 CellInfo must not alias onto a custom movement layer.");
				}

				// 8. Move with a delegate path avoids redundant BlockedByActor.Stationary detour searches when All path is direct,
				// and aborts cleanly instead of repathing every tick when EvalPath repeatedly returns an un-enterable/non-adjacent next cell.
				var directCalls = 0;
				var directTarget = tank.Location + new CVec(1, 0);
				var directMove = new Move(tank, check =>
				{
					directCalls++;
					return (false, [directTarget]);
				});
				tank.QueueActivity(false, directMove);
				world.Tick();
				Assert.That(directCalls, Is.EqualTo(1),
					"Direct delegate Move paths must not run a redundant BlockedByActor.Stationary detour pathfind.");
				tank.CancelActivity();
				for (var i = 0; i < 20 && !tank.IsIdle; i++)
					world.Tick();

				var stuckCalls = 0;
				var nonAdjacentCell = tank.Location + new CVec(5, 5);
				tank.QueueActivity(false, new Move(tank, check =>
				{
					stuckCalls++;
					return (false, [nonAdjacentCell]);
				}));
				for (var i = 0; i < 10 && !tank.IsIdle; i++)
					world.Tick();
				Assert.That(tank.IsIdle, Is.True,
					"Move must abort instead of spinning indefinitely when EvalPath repeatedly returns a non-adjacent cell.");
				Assert.That(stuckCalls, Is.LessThanOrEqualTo(3),
					"Move must not call EvalPath every tick in an infinite repath loop.");
			}
			finally
			{
				gameOrderManagerField.SetValue(null, previousOrderManager);
				Platform.SetEngineDirForTests(previousEngineDir);
				Platform.SetSupportDirForTests(previousSupportDir);
				if (Directory.Exists(mapDir))
					Directory.Delete(mapDir, true);
				if (Directory.Exists(tempSupportDir))
					Directory.Delete(tempSupportDir, true);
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
